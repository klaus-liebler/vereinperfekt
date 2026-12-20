using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.IO.Compression;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using VereinPerfekt.Application.Turniere;
using VereinPerfekt.Domain.Gemeinsam;

namespace VereinPerfekt.Application.Live;

/// <summary>Woher der Verteiler den Stand der Turniere und Läufe bekommt; je Aufruf ein eigener Datenbankkontext.</summary>
public interface ILivequelle
{
    /// <summary>Alles, wozu es eine Live-Seite gibt.</summary>
    Task<IReadOnlyList<Guid>> IdsAsync(CancellationToken abbruch);

    Task<Livedaten> LadenAsync(Guid id, CancellationToken abbruch);
}

/// <summary>Der ganze öffentliche Stand, fertig geschnitten.</summary>
/// <param name="Oeffentlich">Was nur mit Erlaubnis zu sehen ist (Namen, Ranglisten). Fehlt davon beim nächsten Mal etwas, verschwindet es ohne Rücksicht auf den Takt (FA-912).</param>
public sealed record Livedaten(int TaktSekunden, IReadOnlySet<string> Oeffentlich, IReadOnlyDictionary<string, byte[]> Pakete);

/// <summary>Ein fertiges Datenpaket, einmal erzeugt und komprimiert für alle Zuschauer.</summary>
public sealed record Livepaket(string Version, byte[] Inhalt, byte[] Gzip, byte[] Brotli, DateTimeOffset Ab);

/// <summary>
/// Hält je Turnier oder Lauf die Datenpakete der Live-Seite (FA-907 bis FA-909). Ein Paket bekommt nur dann eine neue Version, wenn sich sein Inhalt
/// ändert: die erste Änderung nach einer Ruhephase sofort, danach je Paket höchstens alle N Sekunden; der letzte Stand kommt immer an.
/// Die Arbeit hängt nicht von der Zahl der Zuschauer ab. Alles steht nur im Arbeitsspeicher und entsteht nach einem Neustart neu, deshalb
/// enthält die Version eine Kennung des Serverlaufs. Singleton wie <see cref="Turnierereignisse"/>.
/// </summary>
public sealed class LiveVerteiler : IDisposable
{
    /// <summary>So oft meldet sich der Kanal auch ohne Neues; die Seite erkennt daran eine tote Verbindung.</summary>
    public static readonly TimeSpan Puls = TimeSpan.FromSeconds(20);

    /// <summary>Spätestens dann wird neu gerechnet, falls eine Änderung (z. B. des Namens) keine Meldung ausgelöst hat.</summary>
    private static readonly TimeSpan Auffrischen = TimeSpan.FromSeconds(60);

    private static readonly TimeSpan CodesGelten = TimeSpan.FromSeconds(10);

    private readonly ILivequelle quelle;
    private readonly Turnierereignisse ereignisse;
    private readonly TimeProvider zeit;
    private readonly string lauf = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(4));
    private readonly ConcurrentDictionary<Guid, Livestand> staende = [];
    private readonly SemaphoreSlim codesperre = new(1);
    private (DateTimeOffset Am, ImmutableDictionary<string, Guid> Karte) codes = (DateTimeOffset.MinValue, ImmutableDictionary<string, Guid>.Empty);
    private long zaehler;

    public LiveVerteiler(ILivequelle quelle, Turnierereignisse ereignisse, TimeProvider zeit)
    {
        ArgumentNullException.ThrowIfNull(ereignisse);
        (this.quelle, this.ereignisse, this.zeit) = (quelle, ereignisse, zeit);
        ereignisse.Geaendert += Geaendert;
    }

    /// <summary>Ein Fehler beim Erzeugen im Hintergrund (fürs Protokoll); der alte Stand bleibt stehen und wird beim nächsten Puls erneut versucht.</summary>
    public event Action<Exception>? Fehler;

    /// <summary>
    /// Kurzer, dauerhafter Code für Link und QR-Code (NFA-16). Kein Geheimnis: Die Seite zeigt nur, was ohnehin öffentlich ist. Deshalb lässt er
    /// sich jederzeit wieder anzeigen und drucken.
    /// </summary>
    public static string Code(Guid id) => Convert.ToHexStringLower(SHA256.HashData(id.ToByteArray()))[..10];

    /// <summary>Aktueller Stand zum Code, sonst null.</summary>
    public async Task<Livestand?> OeffnenAsync(string code, CancellationToken abbruch = default)
    {
        if (await IdAsync(code, abbruch) is not { } id)
        {
            return null;
        }

        var stand = staende.GetOrAdd(id, i => new Livestand(i));
        try
        {
            await AktualisierenAsync(stand, abbruch);
        }
        catch (FachlicherFehler)
        {
            staende.TryRemove(id, out _);   // inzwischen gelöscht
            return null;
        }

        return stand;
    }

    /// <summary>
    /// Meldekanal eines Zuschauers: zuerst und nach jeder Änderung die Versionen der gewünschten Pakete (samt Teilen), sonst im Takt von
    /// <see cref="Puls"/> null als Lebenszeichen.
    /// </summary>
    public async IAsyncEnumerable<IReadOnlyDictionary<string, string>?> MeldungenAsync(Livestand stand, IReadOnlyCollection<string> pakete,
        [EnumeratorCancellation] CancellationToken abbruch = default)
    {
        ArgumentNullException.ThrowIfNull(stand);
        Interlocked.Increment(ref stand.Zuschauer);
        try
        {
            IReadOnlyDictionary<string, string>? zuletzt = null;
            while (true)
            {
                await ImHintergrundAsync(stand);
                var signal = stand.Signal.Task;   // vor dem Lesen merken, damit keine Änderung verloren geht
                var jetzt = stand.Versionen(pakete);
                var neu = zuletzt is null || zuletzt.Count != jetzt.Count || jetzt.Any(p => zuletzt.GetValueOrDefault(p.Key) != p.Value);
                if (neu)
                {
                    yield return zuletzt = jetzt;
                }

                if (await Task.WhenAny(signal, Task.Delay(Puls, zeit, abbruch)) != signal)
                {
                    abbruch.ThrowIfCancellationRequested();
                    yield return null;
                }
            }
        }
        finally
        {
            Interlocked.Decrement(ref stand.Zuschauer);
        }
    }

    public void Dispose()
    {
        ereignisse.Geaendert -= Geaendert;
        codesperre.Dispose();
    }

    private void Geaendert(Guid id)
    {
        if (staende.TryGetValue(id, out var stand))
        {
            stand.Veraltet = true;
            if (Volatile.Read(ref stand.Zuschauer) > 0)   // sonst rechnet erst der nächste Aufruf
            {
                _ = Task.Run(() => ImHintergrundAsync(stand));
            }
        }
    }

    private async Task ImHintergrundAsync(Livestand stand)
    {
        try
        {
            await AktualisierenAsync(stand, CancellationToken.None);
        }
#pragma warning disable CA1031 // Ein Fehler hier darf weder den Meldekanal noch die Erfassung stören
        catch (Exception f)
#pragma warning restore CA1031
        {
            Fehler?.Invoke(f);
        }
    }

    private async Task AktualisierenAsync(Livestand stand, CancellationToken abbruch)
    {
        if (!Noetig(stand))
        {
            return;
        }

        await stand.Sperre.WaitAsync(abbruch);
        try
        {
            if (!Noetig(stand))   // hat gerade jemand anders erledigt
            {
                return;
            }

            stand.Veraltet = false;   // vor dem Laden: was währenddessen geschieht, zählt wieder als neu
            Livedaten daten;
            try
            {
                daten = await quelle.LadenAsync(stand.Id, abbruch);
            }
            catch
            {
                stand.Veraltet = true;
                throw;
            }

            Uebernehmen(stand, daten);
        }
        finally
        {
            stand.Sperre.Release();
        }
    }

    private bool Noetig(Livestand stand)
    {
        var jetzt = zeit.GetUtcNow();
        return stand.Veraltet || jetzt >= stand.Faellig || jetzt - stand.Berechnet >= Auffrischen;
    }

    private void Uebernehmen(Livestand stand, Livedaten daten)
    {
        var jetzt = zeit.GetUtcNow();
        var takt = TimeSpan.FromSeconds(daten.TaktSekunden);
        var erster = stand.Pakete.Count == 0;
        var sofort = !erster && !stand.Oeffentlich.IsSubsetOf(daten.Oeffentlich);
        var faellig = DateTimeOffset.MaxValue;
        var neu = ImmutableDictionary.CreateBuilder<string, Livepaket>();
        var geaendert = false;
        foreach (var (name, inhalt) in daten.Pakete)
        {
            var alt = stand.Pakete.GetValueOrDefault(name);
            if (alt is not null && (alt.Inhalt.AsSpan().SequenceEqual(inhalt) || (!sofort && alt.Ab + takt > jetzt)))
            {
                neu[name] = alt;
                if (!alt.Inhalt.AsSpan().SequenceEqual(inhalt) && alt.Ab + takt < faellig)
                {
                    faellig = alt.Ab + takt;
                }

                continue;
            }

            neu[name] = new($"{lauf}-{Interlocked.Increment(ref zaehler)}", inhalt, Packen(inhalt, s => new GZipStream(s, CompressionLevel.Optimal, true)),
                Packen(inhalt, s => new BrotliStream(s, CompressionLevel.Optimal, true)), erster ? DateTimeOffset.MinValue : jetzt);
            geaendert = true;
        }

        geaendert |= stand.Pakete.Keys.Any(k => !neu.ContainsKey(k));
        (stand.Oeffentlich, stand.Takt, stand.Berechnet, stand.Pakete) = (daten.Oeffentlich, daten.TaktSekunden, jetzt, neu.ToImmutable());
        stand.Faellig = faellig;
        if (faellig != DateTimeOffset.MaxValue && Volatile.Read(ref stand.Zuschauer) > 0)
        {
            _ = SpaeterAsync(stand, faellig - jetzt);
        }

        if (geaendert)
        {
            stand.Melden();
        }
    }

    private async Task SpaeterAsync(Livestand stand, TimeSpan nach)
    {
        await Task.Delay(nach, zeit);
        await ImHintergrundAsync(stand);
    }

    private async Task<Guid?> IdAsync(string code, CancellationToken abbruch)
    {
        if (codes.Karte.TryGetValue(code, out var id))
        {
            return id;
        }

        await codesperre.WaitAsync(abbruch);
        try
        {
            if (zeit.GetUtcNow() - codes.Am >= CodesGelten)   // geratene Codes fragen die Datenbank höchstens alle 10 s
            {
                codes = (zeit.GetUtcNow(), (await quelle.IdsAsync(abbruch)).ToImmutableDictionary(Code));
            }

            return codes.Karte.TryGetValue(code, out id) ? id : null;
        }
        finally
        {
            codesperre.Release();
        }
    }

    private static byte[] Packen(byte[] inhalt, Func<Stream, Stream> packer)
    {
        using var ziel = new MemoryStream();
        using (var strom = packer(ziel))
        {
            strom.Write(inhalt);
        }

        return ziel.ToArray();
    }
}

/// <summary>Veröffentlichter Stand eines Turniers oder Laufs; Pakete werden als Ganzes ausgetauscht und lassen sich ohne Sperre lesen.</summary>
public sealed class Livestand(Guid id)
{
    internal int Zuschauer;
    internal volatile bool Veraltet = true;

    public Guid Id { get; } = id;

    public ImmutableDictionary<string, Livepaket> Pakete { get; internal set; } = ImmutableDictionary<string, Livepaket>.Empty;

    /// <summary>N in Sekunden: so oft fragt die Seite nach, wenn der Meldekanal nicht geht.</summary>
    public int Takt { get; internal set; }

    internal SemaphoreSlim Sperre { get; } = new(1);

    internal IReadOnlySet<string> Oeffentlich { get; set; } = ImmutableHashSet<string>.Empty;

    internal DateTimeOffset Berechnet { get; set; } = DateTimeOffset.MinValue;

    internal DateTimeOffset Faellig { get; set; } = DateTimeOffset.MaxValue;

    internal TaskCompletionSource Signal { get; private set; } = NeuesSignal();

    /// <summary>Versionen der genannten Pakete samt ihren Teilen (<c>spielplan~2</c>); ohne Angabe aller.</summary>
    public IReadOnlyDictionary<string, string> Versionen(IReadOnlyCollection<string>? namen = null) =>
        Pakete.Where(p => namen is null || namen.Contains(p.Key.Split('~')[0])).OrderBy(p => p.Key, StringComparer.Ordinal).ToDictionary(p => p.Key, p => p.Value.Version);

    internal void Melden()
    {
        var alt = Signal;
        Signal = NeuesSignal();
        alt.TrySetResult();
    }

    private static TaskCompletionSource NeuesSignal() => new(TaskCreationOptions.RunContinuationsAsynchronously);
}

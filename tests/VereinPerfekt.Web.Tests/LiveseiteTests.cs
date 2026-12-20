using System.Security.Cryptography;
using System.Text;

namespace VereinPerfekt.Web.Tests;

/// <summary>Die gebaute Live-Seite ist eingecheckt; sie muss zur Quelle in <c>web/</c> und zum Webschutz passen.</summary>
public class LiveseiteTests
{
    private static string Wurzel()
    {
        var ordner = new DirectoryInfo(AppContext.BaseDirectory);
        while (ordner is not null && !File.Exists(Path.Combine(ordner.FullName, "VereinPerfekt.slnx")))
        {
            ordner = ordner.Parent;
        }

        return ordner.ShouldNotBeNull().FullName;
    }

    [Fact]
    public void Gebaute_Seite_passt_zur_Quelle()
    {
        var web = Path.Combine(Wurzel(), "web");
        var dateien = new[] { "index.html", "package.json", "vite.config.ts" }
            .Concat(Directory.EnumerateFiles(Path.Combine(web, "src"), "*", SearchOption.AllDirectories).Where(d => Path.GetExtension(d) is ".ts" or ".css" or ".html")
                .Select(d => Path.GetRelativePath(web, d).Replace('\\', '/')))
            .Order(StringComparer.Ordinal);
        var text = string.Concat(dateien.Select(d => $"{d}\n{File.ReadAllText(Path.Combine(web, d)).ReplaceLineEndings("\n")}\n"));
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)))
            .ShouldBe(File.ReadAllText(Path.Combine(web, "gebaut.sha256")).Trim(), "Quelle geändert: in web/ „npm run build“ ausführen und das Ergebnis mit einchecken.");
    }

    [Fact]
    public void Medienpult_hat_keine_Inline_Skripte()
    {
        var seite = File.ReadAllText(Path.Combine(Wurzel(), "src", "VereinPerfekt.Web", "wwwroot", "regie", "index.html"));
        seite.Split("<script").Skip(1).ShouldAllBe(s => s.Contains("src=\"./assets/") && s.Contains("></script>"));
        seite.ShouldNotContain("<style");
    }

    [Fact]
    public void Gebaute_Seite_hat_keine_Inline_Skripte_und_bleibt_klein()
    {
        var live = Path.Combine(Wurzel(), "src", "VereinPerfekt.Web", "wwwroot", "live");
        var seite = File.ReadAllText(Path.Combine(live, "index.html"));
        seite.Split("<script").Skip(1).ShouldAllBe(s => s.Contains("src=\"./assets/") && s.Contains("></script>"));
        seite.ShouldNotContain("<style");
        using var gepackt = new MemoryStream();
        using (var strom = new System.IO.Compression.GZipStream(gepackt, System.IO.Compression.CompressionLevel.Optimal, true))
        {
            foreach (var d in Directory.EnumerateFiles(live, "*.js", SearchOption.AllDirectories))
            {
                strom.Write(File.ReadAllBytes(d));
            }
        }

        gepackt.Length.ShouldBeLessThan(30 * 1024);   // NFA-19
    }
}

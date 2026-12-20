namespace VereinPerfekt.Domain.Regie;

/// <summary>Schneidet ein Stück aus einer MP3-Datei, ohne neu zu rechnen: Ganze Rahmen (je etwa 25 Millisekunden) werden übernommen.</summary>
public static class Mp3
{
    private static readonly int[] Bitraten = [0, 32, 40, 48, 56, 64, 80, 96, 112, 128, 160, 192, 224, 256, 320];
    private static readonly int[] Abtastraten = [44100, 48000, 32000];

    /// <returns>Leer, wenn die Datei an der Stelle keine lesbaren Rahmen (MPEG 1, Layer III) hat.</returns>
    public static byte[] Ausschnitt(ReadOnlySpan<byte> datei, double ab, double laenge)
    {
        var i = datei.Length > 10 && datei.StartsWith("ID3"u8) ? 10 + ((datei[6] << 21) | (datei[7] << 14) | (datei[8] << 7) | datei[9]) : 0;
        var (zeit, anfang) = (0.0, -1);
        while (i + 4 <= datei.Length && zeit < ab + laenge)
        {
            if (Rahmen(datei[i..]) is not var (bytes, sekunden))
            {
                if (zeit > 0)
                {
                    break;   // Ende der Musik, dahinter stehen nur noch Angaben zum Stück
                }

                i++;
                continue;
            }

            if (i + bytes > datei.Length)
            {
                break;
            }

            if (anfang < 0 && zeit >= ab)
            {
                anfang = i;
            }

            i += bytes;
            zeit += sekunden;
        }

        return anfang < 0 ? [] : datei[anfang..i].ToArray();
    }

    private static (int Bytes, double Sekunden)? Rahmen(ReadOnlySpan<byte> k)
    {
        if (k[0] != 0xFF || (k[1] & 0xFE) != 0xFA || (k[2] >> 4) is 0 or 15 || ((k[2] >> 2) & 3) == 3)
        {
            return null;
        }

        var rate = Abtastraten[(k[2] >> 2) & 3];
        return ((144_000 * Bitraten[k[2] >> 4] / rate) + ((k[2] >> 1) & 1), 1152.0 / rate);
    }
}

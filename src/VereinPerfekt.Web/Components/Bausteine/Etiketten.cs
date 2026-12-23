using Microsoft.AspNetCore.Components;
using CorePerfect.Oberflaeche.Ressourcen;

namespace VereinPerfekt.Web.Components.Bausteine;

/// <summary>Etikett mit QR-Code auf die öffentliche Seite <c>/o/{code}</c>.</summary>
internal static class Etiketten
{
    public static Etikett Neu(NavigationManager navigation, string titel, string text, string code) =>
        new(titel, text, code, CorePerfect.Sicherheit.QrCode.SvgDatenUri(navigation.ToAbsoluteUri($"o/{code}").AbsoluteUri));
}

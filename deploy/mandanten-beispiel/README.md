# Zwei erfundene Vereine für die Entwicklung

`dotnet run --project src/VereinPerfekt.Web --launch-profile mandanten` startet beide in einem Prozess, jeden mit eigener Datenbank:

| Datei | Adresse | Inhalt |
|---|---|---|
| `sc26-greven.json` | <http://localhost:5310/v/sc26-greven/> | Demodaten des erfundenen SC26 Greven, Klick-Anmeldung |
| `musikverein-auental.json` | <http://localhost:5310/v/musikverein-auental/> | leere Datenbank: Ersteinrichtung mit dem Code `AUENTAL2026` |

Der Dateiname ist die Kennung des Vereins. Was in einer Datei stehen darf: [Mehrere Vereine](../../docs/mehrere-vereine.md).

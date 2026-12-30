# Modul 13 – Satzung, Ordnungen und Beschlusssammlung

Modul 13 der [Anforderungen](../README.md). Anwendungsfälle (UC-13nn) und funktionale Anforderungen (FA-13nn).

## Anwendungsfälle

Jeder Anwendungsfall nennt den Folgeschritt, den das System danach anbietet.

| ID | Anwendungsfall | Hauptakteur | Angebotener Folgeschritt | Phase |
| --- | --- | --- | --- | --- |
| UC-1301 | Satzung, Beitragsordnung, Jugendordnung, Hallenordnung, Ehrenordnung, Schutzkonzept als Fassungen pflegen | Vorstand | Fassung zur Abstimmung in Versammlung geben | 1 |
| UC-1302 | Neue Fassung tritt mit Beschluss bzw. Registereintrag in Kraft; alte Fassung bleibt abrufbar | System | Mitglieder informieren | 1 |
| UC-1303 | Mitglied fragt „Was gilt?“ – Volltextsuche über geltende Fassungen und Beschlusslage | Mitglied | – | 1 |
| UC-1304 | Beschlusslage: alle Beschlüsse von Versammlungen und Vorstand mit Status (gilt, erledigt, aufgehoben, ersetzt) und Verweisen | Vorstand | ✅ Aufgabe zur Umsetzung anlegen (30.12.2026, `BeschlussaufgabenDienst`): eine gewöhnliche Aufgabe mit Verweis auf den Beschluss. Anlegen darf, wer den Beschluss pflegt; der Verweis nennt den Wortlaut nicht, weil der Beschluss vertraulich sein kann | 1 |

## Funktionale Anforderungen

| ID | Anforderung | Prio | Phase |
| --- | --- | --- | --- |
| FA-1301 | Ordnungen in Fassungen (bitemporal: beschlossen am, gültig ab, eingetragen am), Vergleich zweier Fassungen (Diff) | Muss | 1 |
| FA-1302 | Strukturierte Regeln aus der Satzung (Fristen, Mehrheiten, Stimmrecht, Kündigungsfrist, Beitragsfälligkeit) mit Verweis auf den Paragraphen; Module lesen diese Regeln | Muss | 1 |
| FA-1303 | Beschluss mit Wortlaut, Gremium, Datum, Abstimmungsergebnis, Bezug (Ordnung, Antrag, Aufgabe) | Muss | 1 |
| FA-1304 | Volltextsuche (PostgreSQL tsvector, Muster Wiki aus FraktionPerfekt) | Muss | 1 |
| FA-1305 | Beschlüsse eines Gremiums lesen alle Mitglieder mit Wortlaut, Datum und Stand, ohne Stimmenzahl, Sitzung und Gründe. Vertrauliche sehen nur das Gremium, Vorstand und Geschäftsführung; Mitglieder erfahren nicht, dass es sie gibt. Von selbst vertraulich ist, was eine Person oder Organisation verknüpft, ein persönliches Thema hat (Personal, Vertrag, Ausschluss, Härtefall, Mahnung, Ehrung vor der Bekanntgabe) oder als Wahl in einem Gremium beschlossen wurde. Das Thema steht schon am Tagesordnungspunkt oder Umlauf. Aufheben nur mit Begründung, protokolliert | Muss | 1 |

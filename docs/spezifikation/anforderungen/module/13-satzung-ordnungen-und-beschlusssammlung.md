# Modul 13 – Satzung, Ordnungen und Beschlusssammlung

Modul 13 der [Anforderungen](../README.md). Anwendungsfälle (UC-13nn) und funktionale Anforderungen (FA-13nn).

## Anwendungsfälle

Jeder Anwendungsfall nennt den Folgeschritt, den das System danach anbietet.

| ID | Anwendungsfall | Hauptakteur | Angebotener Folgeschritt | Phase |
| --- | --- | --- | --- | --- |
| UC-1301 | Satzung, Beitragsordnung, Jugendordnung, Hallenordnung, Ehrenordnung, Schutzkonzept als Fassungen pflegen | Vorstand | Fassung zur Abstimmung in Versammlung geben | 1 |
| UC-1302 | Neue Fassung tritt mit Beschluss bzw. Registereintrag in Kraft; alte Fassung bleibt abrufbar | System | Mitglieder informieren | 1 |
| UC-1303 | Mitglied fragt „Was gilt?“ – Volltextsuche über geltende Fassungen und Beschlusslage | Mitglied | – | 1 |
| UC-1304 | Beschlusslage: alle Beschlüsse von Versammlungen und Vorstand mit Status (gilt, erledigt, aufgehoben, ersetzt) und Verweisen | Vorstand | Umsetzungsaufgabe anlegen | 1 |

## Funktionale Anforderungen

| ID | Anforderung | Prio | Phase |
| --- | --- | --- | --- |
| FA-1301 | Ordnungen in Fassungen (bitemporal: beschlossen am, gültig ab, eingetragen am), Vergleich zweier Fassungen (Diff) | Muss | 1 |
| FA-1302 | Strukturierte Regeln aus der Satzung (Fristen, Mehrheiten, Stimmrecht, Kündigungsfrist, Beitragsfälligkeit) mit Verweis auf den Paragraphen; Module lesen diese Regeln | Muss | 1 |
| FA-1303 | Beschluss mit Wortlaut, Gremium, Datum, Abstimmungsergebnis, Bezug (Ordnung, Antrag, Aufgabe) | Muss | 1 |
| FA-1304 | Volltextsuche (PostgreSQL tsvector, Muster Wiki aus FraktionPerfekt) | Muss | 1 |
| FA-1305 | Beschlüsse eines Gremiums sehen nur das Gremium, Vorstand und Geschäftsführung (Klaus, 20.12.2026). Vorstand und Geschäftsführung können einzelne für alle Mitglieder veröffentlichen; diese sehen dann Wortlaut, Datum und Stand, nicht Stimmenzahl, Sitzung und Gründe | Muss | 1 |

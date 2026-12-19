# Modul 22 – Kassenprüfung

Modul 22 der [Anforderungen](../README.md). Anwendungsfälle (UC-22nn) und funktionale Anforderungen (FA-22nn).

## Anwendungsfälle

Jeder Anwendungsfall nennt den Folgeschritt, den das System danach anbietet.

| ID | Anwendungsfall | Hauptakteur | Angebotener Folgeschritt | Phase |
| --- | --- | --- | --- | --- |
| UC-2201 | Versammlung wählt Kassenprüfer; System vergibt ihnen befristet Leserecht auf das zu prüfende Geschäftsjahr (alle Abteilungen, Belege, Kassen) | System | Prüfer einladen | 1 |
| UC-2202 | Prüfer arbeiten eine Prüfliste ab (Kassenbestand, Bankabgleich, Belegvollständigkeit, Beschlussdeckung von Ausgaben, Freibeträge, Spendenbestätigungen, Zweckbindung) | Kassenprüfung | Feststellungen erfassen | 1 |
| UC-2203 | Stichprobe: System zieht zufällig (protokollierter Startwert) Buchungen, Prüfer hakt Beleg und Freigabe ab | Kassenprüfung | – | 1 |
| UC-2204 | Auffälligkeiten-Bericht automatisch: Buchungen ohne Beleg, ohne Freigabe, Selbstfreigaben, Barbeträge über Grenze, Rundbeträge, Lücken in Nummern, Stornos, Buchungen nach Abschluss | System | Rückfrage an Kassenwart | 1 |
| UC-2205 | Rückfrage an Kassenwart direkt an der Buchung; Antwort und Nachreichung des Belegs werden dokumentiert | Kassenprüfung | Feststellung erledigen | 1 |
| UC-2206 | Prüfbericht für die Versammlung mit Empfehlung zur Entlastung; geht als Unterlage in den TOP „Entlastung“ (Modul 12) | Kassenprüfung | Bericht signieren | 1 |
| UC-2207 | Unterjährige Kassenprüfung (Abendkasse, Turnierkasse) mit Zählprotokoll | Kassenprüfung | – | 2 |

## Funktionale Anforderungen

| ID | Anforderung | Prio | Phase |
| --- | --- | --- | --- |
| FA-2201 | Rolle „Kassenprüfung“: nur lesend, befristet, auf ein Geschäftsjahr begrenzt; jeder Zugriff protokolliert | Muss | 1 |
| FA-2202 | Prüfliste als Vorlage (änderbar je Verein), Feststellungen mit Status, Bezug zu Buchung/Beleg | Muss | 1 |
| FA-2203 | Prüfregeln deterministisch (keine KI-Entscheidung), Schwellen als Regel; KI darf nur Auffälligkeiten erklären | Muss | 1 |
| FA-2204 | Geschäftsjahr abschließen: danach nur Storno/Nachtrag im Folgejahr (GoBD), Prüfvermerk am Abschluss | Muss | 1 |
| FA-2205 | Export aller Belege und Buchungen eines Jahres als ZIP mit Inhaltsverzeichnis (Prüfung offline) | Soll | 2 |
| FA-2206 | Prüfbericht als PDF aus Vorlage, Signatur der Prüfer | Muss | 1 |

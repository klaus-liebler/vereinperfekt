# Modul 20 – Fundbüro

Modul 20 der [Anforderungen](../README.md). Anwendungsfälle (UC-20nn) und funktionale Anforderungen (FA-20nn).

## Anwendungsfälle

Jeder Anwendungsfall nennt den Folgeschritt, den das System danach anbietet.

| ID | Anwendungsfall | Hauptakteur | Angebotener Folgeschritt | Phase |
| --- | --- | --- | --- | --- |
| UC-2001 | Übungsleitung, Helfer oder Hallenwart erfassen eine Fundsache am Handy: Foto, Ort (Halle, Feld, Umkleide), Termin/Turnier, Aufbewahrungsort | Finder | Fundsache in Gruppe/Turnier bekanntgeben | 1 |
| UC-2002 | System schlägt Besitzer vor: Teilnehmende des Trainings/Turniers zum Fundzeitpunkt, die Nachricht geht nur an diese Gruppe (bzw. deren Eltern) | System | Besitzer meldet sich „Gehört mir“ | 1 |
| UC-2003 | Verlustmeldung: Mitglied oder Gast (ohne Konto, Link vom Turnier) meldet etwas als verloren mit Beschreibung; Abgleich mit Fundsachen | Mitglied / Gast | Treffer zeigen | 1 |
| UC-2004 | Übergabe dokumentieren (an wen, wann, wer hat ausgegeben) | Fundbüro-Verantwortliche | – | 1 |
| UC-2005 | Fundsachen auf dem Turnier-Monitor als Hinweisfolie zeigen (Foto ohne Personen) | Turnierleitung | – | 2 |
| UC-2006 | Nach Frist (z. B. 3 Monate, Vereinsregel) Fundsachen spenden, verwerten oder entsorgen; Wertsachen an das städtische Fundbüro abgeben ⚑ § 965 ff. BGB | System | Liste für Abgabe erzeugen | 2 |

## Funktionale Anforderungen

| ID | Anforderung | Prio | Phase |
| --- | --- | --- | --- |
| FA-2001 | Fundsache mit Foto (verkleinert im Browser), Kategorie (Kleidung, Trinkflasche, Schmuck, Elektronik, Ausrüstung), Fundort, Fundzeit, Bezug zu Termin/Turnier/Veranstaltung | Muss | 1 |
| FA-2002 | Sichtbarkeit: Fotos nur für Mitglieder bzw. Turnierteilnehmende, Wertsachen (Schmuck, Handy, Geld) ohne Foto und nur mit Beschreibung durch den Anfragenden herausgegeben | Muss | 1 |
| FA-2003 | Öffentliche Verlustmeldung für Gäste ohne Konto mit Datensparsamkeit (Name, Kontakt) und Löschung nach Frist | Muss | 1 |
| FA-2004 | Fristen und Verbleib als Regel des Vereins; Wertgrenze für Abgabe an das städtische Fundbüro ⚑ | Soll | 2 |
| FA-2005 | Gefundene Vereinsgegenstände (Ball mit Inventar-QR) werden direkt dem Inventar zugeordnet (Modul 16) | Kann | 2 |

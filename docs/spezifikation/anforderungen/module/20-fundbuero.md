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
| FA-2001 | Fundsache mit Foto (verkleinert im Browser), Kategorie (Kleidung, Trinkflasche, Schuhe, Ausrüstung, Brille, Hilfsmittel, Schmuck, Elektronik, Geld, Schlüssel, Sonstiges), Fundort, Fundzeit, Bezug zu Termin/Turnier/Veranstaltung | Muss | 1 |
| FA-2002 | Sichtbarkeit: Fotos nur für Mitglieder bzw. Turnierteilnehmende, Wertsachen (Schmuck, Handy, Geld, Schlüssel) und Hilfsmittel ohne Foto und Beschreibung (Mitglieder sehen nur die Kategorie) und nur mit Beschreibung durch den Anfragenden herausgegeben | Muss | 1 |
| FA-2003 | Öffentliche Verlustmeldung für Gäste ohne Konto mit Datensparsamkeit (Name, Kontakt) und Löschung nach Frist | Muss | 1 |
| FA-2004 | Fristen und Verbleib als Regel des Vereins; Wertgrenze für Abgabe an das städtische Fundbüro ⚑. Stand 20.12.2026: Fristen im Vereinsprofil änderbar, Vorgabe 90 Tage, Wertsachen und Hilfsmittel 14 Tage (Klaus, 20.12.2026; ⚑ prüfen, rechtlich ungeprüft, § 965 ff. BGB); Verbleib und Wertgrenze je Verein noch offen | Soll | 2 |
| FA-2005 | Gefundene Vereinsgegenstände (Ball mit Inventar-QR) werden direkt dem Inventar zugeordnet (Modul 16) | Kann | 2 |
| FA-2006 | Hilfsmittel (Hörgerät, Orthese, Insulinpumpe) und Brillen sind dringend: Verlustmeldungen dazu stehen beim Fundbüro oben und sind markiert (Inklusion, Modul 6) | Muss | 1 |
| FA-2008 | Fundsachen-Folie auf dem Turnier-Monitor (UC-2005): nur unkritische Sachen dieses Turniers mit Kategorie und Beschreibung, ohne Fundort und Aufbewahrungsort; bei Wertsachen und Hilfsmitteln nur der Hinweis, dass etwas abgegeben wurde. Die Turnierleitung nimmt die Folie bewusst in den Folienplan auf | Soll | 2 |
| FA-2007 | Abgleich Verlust ↔ Fund nur als Vorschlag mit Begründung: gleiche Kategorie, Fund ab einen Tag vor bis 30 Tage nach dem Verlust, gemeinsame Wörter (ohne Füllwörter), zeitliche Nähe, gleiches Turnier. Gäste sehen keine Fundsachen, nur ob es mögliche Treffer gibt | Muss | 1 |

## Umsetzung (I2 Teil 7, 19.12.2026)

- `FundbueroDienst`: Fundbüro sind alle mit einer Funktion im Verein; Mitglieder sehen Fundsachen (Wertsachen nur als Kategorie) und ihre eigenen Verlustmeldungen.
- Seiten `/fundbuero` (Befehl 80) und `/fundbuero/verlust` (Befehl 81, öffentlich, `?turnier=` vom Link auf der Live-Ansicht).
- Übergabe mit „an wen“, bei Wertsachen Pflicht-Nachweis; eine Übergabe je Fundsache, sie erledigt die zugehörige Verlustmeldung.
- Automatik `TaeglichesAufraeumen` löscht täglich Name und Kontakt von Gästen nach 90 Tagen ⚑ (fest, noch nicht im Vereinsprofil).
- Seit 20.12.2026 (I2 Teil 12): Fundsachen-Folie (FA-2008, `Folienart.Fundsachen`, aktualisiert sich bei Erfassung und Ausgabe) und Abgabe
  nach Frist (UC-2006): Liste „Abzugeben“ unter `/fundbuero`, Verbleib gespendet, entsorgt oder städtisches Fundbüro. Frist aus dem Vereinsprofil (FA-2004), Vorgabe 90 Tage,
  Wertsachen und Hilfsmittel 14 Tage und nur an das städtische Fundbüro ⚑ (§ 965 ff. BGB prüfen). Eine passende offene
  Verlustmeldung sperrt die Abgabe.
- Noch offen: Fotos (Bildablage, dann auch auf der Folie), UC-2002, Verbleib und Wertgrenze je Verein (FA-2004), FA-2005.

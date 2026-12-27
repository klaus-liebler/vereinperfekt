# Modul 16 – Inventar, Ausleihe und Wartung

Modul 16 der [Anforderungen](../README.md). Anwendungsfälle (UC-16nn) und funktionale Anforderungen (FA-16nn).

## Anwendungsfälle

Jeder Anwendungsfall nennt den Folgeschritt, den das System danach anbietet.

| ID | Anwendungsfall | Hauptakteur | Angebotener Folgeschritt | Phase |
| --- | --- | --- | --- | --- |
| UC-1601 | Gerätewart erfasst Gegenstände mit Foto, Inventarnummer und QR-Etikett (Instrument, Ballmaschine, Schachbrett und -uhr, Kostüm, Trikotsatz, Notensatz) | Gerätewart | Etiketten drucken | 2 |
| UC-1602 | Mitglied leiht Instrument aus (Leihvertrag, Kaution, Versicherung) | Notenwart / Gerätewart | Rückgabedatum vormerken | 2 |
| UC-1603 | Gegenstand per QR scannen: Standort, Zustand, Ausleiher, Mangel melden | Mitglied | Wartung beauftragen | 2 |
| UC-1604 | Wartung und Prüffristen (Defibrillator, Elektrogeräte DGUV V3 ⚑, Tore Kippsicherung) | System | Wartung erinnern | 2 |
| UC-1605 | Notenarchiv: Stücke, Stimmen, Besetzung, GEMA-relevante Aufführungen melden ⚑ (seit 26.12.2026 ausführlich in [Modul 27](27-repertoire-auffuehrungen-und-rechte.md)) | Notenwart | Aufführungsliste exportieren | 3 |
| UC-1606 | Mangel an Raum oder Gegenstand melden, mit Fotos und Dringlichkeit; Zuständige bearbeiten ihn oder geben ihn weiter (Klaus, 21.12.2026) ✅ | Mitglied | Raum sperren | 2 |
| UC-1607 | QR-Etikett an Raum oder Gegenstand scannen (`/o/{code}`): ohne Anmeldung Name, Ort und „Mangel melden“, angemeldet auch alle Angaben und Reservieren (Klaus, 21.12.2026) ✅ | Gast, Mitglied | Mangel melden | 2 |

## Funktionale Anforderungen

| ID | Anforderung | Prio | Phase |
| --- | --- | --- | --- |
| FA-1601 | Gegenstände mit Kategorie, Merkmalen je Kategorie, Standort, Wert, Abschreibung (Anlagevermögen in Finanzen) | Muss | 2 |
| FA-1602 | Ausleihe an Personen oder Gruppen, Reservierung für Termine (Ballmaschine für Training Di) | Muss | 2 |
| FA-1603 | Austritt prüft offene Ausleihen (UC-204) | Muss | 2 |
| FA-1604 | **Mängelmeldung einheitlich für Räume, Plätze und Gegenstände** (Klaus, 21.12.2026) ✅: Text, Dringlichkeit, bis zu drei Fotos (am Handy direkt aufgenommen); Ablauf gemeldet, in Arbeit, weitergegeben (z. B. an die Kommune als Träger der Halle), behoben oder abgelehnt; die meldende Person erfährt das Ergebnis. Ein Mangel verweist auf genau einen Raum oder einen Gegenstand | Muss | 2 |
| FA-1605 | **Reservieren berücksichtigt Sperren** (Klaus, 21.12.2026) ✅: Was wegen Mangel oder Prüfung gesperrt ist, lässt sich nicht reservieren; Prüffristen auch für Räume und fest eingebaute Anlagen, auf Wunsch mit festem Stichtag | Muss | 2 |
| FA-1606 | **Zuständige** (Klaus, 21.12.2026) ✅: je Raum oder Gegenstand, sonst je Raumart oder Inventarkategorie, sonst die Rolle „Räume und Inventar (Facility Management)“ (bei Gegenständen auch Gerätewart), zuletzt Geschäftsführung und Vorstand. Sie werden bei jedem Mangel benachrichtigt und bearbeiten Mängel und Prüfungen; bei „Gefahr“ erfahren es Rolle, Geschäftsführung und Vorstand zusätzlich | Muss | 2 |
| FA-1607 | **Melden ohne Anmeldung** (Klaus, 21.12.2026) ✅: Bot-Schutz ohne Drittanbieter (Honigtopf, Rechenaufgabe, höchstens zehn Meldungen je Stunde und Adresse, fünf offene anonyme Meldungen je Objekt). Fotos werden im Browser verkleinert, der Server entfernt Aufnahmeort und Kameradaten. Kontakt freiwillig, nur für Zuständige sichtbar; er wird wie die Fotos nach der Frist der Ausleihen gelöscht | Muss | 2 |

## Stand der Umsetzung (20.12.2026)

Umgesetzt: Bestand unter `/inventar` mit Suche, Foto, Nummer, Standort, Wert und Restwert, Bestandsliste als CSV; Etiketten mit QR-Code (3 × 8 auf A4), der Code führt auf die öffentliche Seite zum
Gegenstand, dort melden auch Gäste einen Mangel (UC-1607); Ausgabe an Mitglieder und Gruppen mit Rückgabetag, Kaution und Leihvertrag zum Ausdrucken (bei Minderjährigen unterschreiben die Eltern), Erinnerung einmal
drei Tage vor der Rückgabe; Reservierung für einen Regeltermin oder einen Zeitraum mit Prüfung auf Überschneidungen; Prüffristen mit Nachweis; der Austritt nennt, was noch ausgeliehen ist.

Regeln: Pflegen dürfen Gerätewart/Notenwart, Vorstand und Geschäftsführung; reservieren auch die Leitung der Gruppe. Wer etwas geliehen hat, sehen nur diese, die Person selbst und ihre Eltern;
Ausleihen von Gruppen sehen alle. Eine nicht bestandene Prüfung sperrt den Gegenstand und lässt die Prüfung fällig. Zurückgegebene Ausleihen werden nach 365 Tagen gelöscht (Vereinsprofil).

Entschieden mit Empfehlung: feste Felder (Modell, Größe, Seriennummer, Teile) statt frei wählbarer Merkmale je Kategorie (FA-1601), das hält das Datenmodell einfach. Die Kaution wird vermerkt, aber nicht
gebucht. Abschreibung linear nach Monaten ⚑, ohne Buchung im Jahresabschluss.

Einzelne Stimmen und Textbücher aus einem Satz lassen sich seit 27.12.2026 ausgeben (FA-2705); der Gegenstand ist dann „teilweise verliehen“.

Offen: Notenarchiv (UC-1605, jetzt Modul 27, im Bau); Leihvertrag rechtlich prüfen ⚑; übliche Prüffristen ⚑.

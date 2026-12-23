# Modul 12 – Versammlungen, Abstimmungen und Protokoll ★

Modul 12 der [Anforderungen](../README.md). Anwendungsfälle (UC-12nn) und funktionale Anforderungen (FA-12nn).

## Anwendungsfälle

Jeder Anwendungsfall nennt den Folgeschritt, den das System danach anbietet.

| ID | Anwendungsfall | Hauptakteur | Angebotener Folgeschritt | Phase |
| --- | --- | --- | --- | --- |
| UC-1201 | Vorstand beruft Mitgliederversammlung ein: Termin, Ort/hybrid/virtuell, Tagesordnung; System prüft Einladungsfrist und -form nach Satzung | Vorstand | Einladung versenden (Mail, Post für Mitglieder ohne Mail) | 1 |
| UC-1202 | Mitglieder reichen Anträge zur Tagesordnung bis zur Satzungsfrist ein | Mitglied | Vorstand nimmt Anträge in die Tagesordnung auf | 1 |
| UC-1203 | Anwesenheit bei der Versammlung per QR-Check-in; Stimmberechtigte und Beschlussfähigkeit werden laufend angezeigt; Vollmachten/Stimmrechtsübertragung, wenn Satzung erlaubt | Versammlungsleitung | Versammlung eröffnen | 1 |
| UC-1204 | Abstimmung offen (Handzeichen gezählt) oder elektronisch, geheim mit Stimmzettel ohne Personenbezug, Prüfcode und Nachzählung | Versammlungsleitung | Ergebnis ins Protokoll übernehmen | 1 |
| UC-1205 | Wahlen (Einzelwahl, Blockwahl, Listenwahl, Stichwahl, Quoten/Parität nach Statut ⚑), Annahme der Wahl erfassen | Wahlleitung | Ämter und Rollen ab Datum setzen | 1 |
| UC-1206 | Protokoll live mitschreiben entlang der Tagesordnung; Beschlüsse mit Wortlaut und Ergebnis | Schriftführung | Protokoll zur Unterschrift (Versammlungsleitung, Protokollführung) | 1 |
| UC-1207 | Beschlüsse in die Beschlusssammlung übernehmen; Satzungsänderung → Anmeldung zum Vereinsregister vorbereiten | System | Registeranmeldung (Notar) vorbereiten | 1 |
| UC-1208 | Vorstandssitzungen und Abteilungsversammlungen mit gleichem Ablauf, Umlaufbeschluss per App | Vorstand | – | 1 |
| UC-1209 | Parteiverein: Aufstellungsversammlung mit Wahlvorschlägen, Niederschrift nach Wahlrecht ⚑ | Vorstand | Unterlagen für Wahlamt erzeugen | 3 |
| UC-1210 | Fällige Wahlen beim Vorbereiten einer Versammlung vorgeschlagen bekommen (umgesetzt 21.12.2026) | Vorstand, Abteilungsleitung | Vorschläge abwählen, umformulieren, ergänzen | 1 |

## Funktionale Anforderungen

| ID | Anforderung | Prio | Phase |
| --- | --- | --- | --- |
| FA-1201 | Regeln aus der Satzung (Modul 13): Einladungsfrist, -form, Beschlussfähigkeit, Mehrheiten (einfach, 2/3, 3/4 für Satzung/Zweck ⚑ § 33 BGB), Stimmrecht, Vollmachten, hybride/virtuelle Versammlung (§ 32 Abs. 2 BGB ⚑) | Muss | 1 |
| FA-1202 | Geheime Abstimmung am Handy mit technischer Trennung von Person und Stimme (WK-1121, 23.12.2026): Der Server unterschreibt eine verdeckte Nummer des Handys (RFC 9474) und vermerkt nur, wer einen Stimmzettel bekommen hat; die Stimme kommt ohne Anmeldung zurück. Prüfcode je Stimme: Die Liste aller Prüfcodes (ohne die Stimme) sehen nach dem Ende alle, die da oder vertreten waren. Die Leitung kann nachzählen und die Stimmzettel als Datei holen, die `werkzeuge/stimmen-nachzaehlen.mjs` ohne VereinPerfekt prüft. Das Protokoll nennt Verfahren, ausgegebene und abgegebene Stimmzettel. Aufbewahrung: Frist „Stimmzettel“ im Vereinsprofil, Vorgabe 365 Tage (Klaus, 23.12.2026) ⚑. Am Handy erst ab 5 Stimmen: Sind beim Eröffnen weniger im Saal, geht nur Papier; kommen am Ende weniger zusammen, bleiben die Zahlen geheim und die Abstimmung gilt nicht. Punktart „Aufstellung für eine öffentliche Wahl“ (nur bei Parteien): nur mit Stimmzetteln aus Papier ⚑ (Klaus, 23.12.2026). Was sich nicht ausschließen lässt, steht am Stimmzettel und in der [Architektur](../../architektur.md) | Muss | 1 |
| FA-1203 | Tagesordnung mit Vorlagen (Berichte, Entlastung, Wahlen, Anträge), Unterlagen je TOP, vertagte TOPs wandern in die nächste Einladung | Muss | 1 |
| FA-1204 | Versammlungsleitung-Ansicht am Beamer (Modul 9): aktueller TOP, Abstimmungsfrage, Ergebnis | Soll | 2 |
| FA-1205 | Protokoll als PDF mit Signatur der Unterzeichnenden (Signatur im Browser, Muster SchulPerfekt FA-2107) | Soll | 2 |
| FA-1206 | 30-Minuten-Korrekturregel und Rückfrage vor Folgenreichem (aus FraktionPerfekt) | Muss | 1 |
| FA-1207 | **Versammlung als Programmpunkt einer Veranstaltung** (Klaus, 20.12.2026, FA-1408): Jede Versammlung hängt an einer Veranstaltung (Modul 14); Ladungsfrist, Tagesordnung, Anwesenheit, Stimmrecht, Beschlussfähigkeit, Abstimmungen und Protokoll gehören nur zum Programmpunkt Versammlung. Ein Rahmenprogramm (Ehrungen, Imbiss, Geselliges) ändert weder Frist noch Quorum; das Protokoll umfasst nur den Versammlungsteil, Ehrungen können als Tagesordnungspunkt darauf verweisen | Muss | 1 |
| FA-1208 | ✅ **Wahlvorschläge aus Amtszeiten** (Klaus, 21.12.2026): Aus den Ämtern im Programm, dem Tag der letzten Wahl (auch einer Wiederwahl in einer Abstimmung) und der Amtszeit in den Satzungsregeln (Vorstand, Kassenprüfung, weitere Ämter) berechnet das Programm, welche Wahlen anstehen. Angekreuzt ist, was bis sechs Monate nach der Versammlung endet oder als Pflichtamt unbesetzt ist; was bis zwölf Monate danach endet, steht nicht angekreuzt dabei. Fehlt die Amtszeit, sagt der Assistent das und verweist auf die Satzungsregeln. Es bleibt ein Vorschlag, die Satzung geht vor ⚑ prüfen | Muss | 1 |

# Modul 7 – Training, Proben, Räume und Plätze

Modul 7 der [Anforderungen](../README.md). Anwendungsfälle (UC-7nn) und funktionale Anforderungen (FA-7nn).

## Anwendungsfälle

Jeder Anwendungsfall nennt den Folgeschritt, den das System danach anbietet.

| ID | Anwendungsfall | Hauptakteur | Angebotener Folgeschritt | Phase |
| --- | --- | --- | --- | --- |
| UC-701 | Abteilungsleitung plant die Saison: Gruppen, Übungsleitung, Regeltermine, Hallenzeiten/Plätze/Proberäume | Abteilungsleitung | Gruppen informieren, Kalender veröffentlichen | 1 |
| UC-702 | Ausfall (Halle gesperrt, Übungsleitung krank) melden; Betroffene werden informiert, Ersatz vorgeschlagen | Übungsleitung | Vertretung anfragen | 1 |
| UC-703 | Anwesenheit im Training per Handy abhaken (Vorbelegung aus Zusagen; Beobachtung vor Ort geht vor) | Übungsleitung | Stunden für Übungsleiterabrechnung bestätigen | 1 |
| UC-704 | Regisseur/Dirigent plant Probenplan nach Szenen/Stücken; nur benötigte Personen werden eingeladen | Regie / Dirigat | Probenplan veröffentlichen | 1 |
| UC-705 | Rollen und Zweitbesetzungen (Theater), Stimmen und Register (Musik), Kader (Sport) pflegen | Regie / Dirigat / Trainer | Konflikte mit Abwesenheiten anzeigen | 2 |
| UC-706 | Halle/Platz/Raum stundenweise buchen, Konflikte erkennen, Belegungsplan am Monitor im Vereinsheim zeigen | Abteilungsleitung | Buchung bestätigen | 1 |
| UC-707 | Externe Belegung (kommunale Halle) importieren und mit eigenen Plätzen zusammenführen | Geschäftsführung | Konflikte prüfen | 2 |
| UC-708 | Raum oder Platz ohne Gruppentermin reservieren (Sitzung, Feier eines Mitglieds): nach Zeit, Personenzahl und Ausstattung suchen (Klaus, 21.12.2026) | Leitung direkt, Mitglied mit Freigabe | Belegungsplan ansehen | 2 |
| UC-709 | Abwesenheit einmal melden, für sich oder die eigenen Kinder: Termine absagen, Vertretungen fragen, Aufgaben umleiten (22.12.2026) | Mitglied, Eltern, Leitung | Stand der Vertretungssuche ansehen | 1 |

## Funktionale Anforderungen

| ID | Anforderung | Prio | Phase |
| --- | --- | --- | --- |
| FA-701 | Ressourcen (Halle, Hallenteil, Platz, Feld, Bahn, Proberaum, Bühne) hierarchisch; Teilbelegung (z. B. Drittelhalle) | Muss | 1 |
| FA-702 | Regeltermine mit Serien, Ferienkalender (Schulferien aus hochgeladener Kalenderdatei, mit Vorschau und ohne Dubletten bei Wiederholung), Ausnahmen; Änderungen nur für die Zukunft | Muss | 1 |
| FA-703 | Anwesenheit für Teilnehmende und Übungsleitung getrennt; Übungsleiterstunden als Grundlage für Abrechnung (FA-304) | Muss | 1 |
| FA-704 | Szenen-/Stückplanung: Probe lädt nur Personen ein, deren Rollen/Stimmen in den geprobten Szenen/Stücken vorkommen | Soll | 2 |
| FA-705 | Zweitbesetzung/Vertretung: bei Absage der Erstbesetzung automatisch Hinweis an Zweitbesetzung | Soll | 2 |
| FA-706 | Belegungsplan Raum × Woche mit Teilflächen, Überschneidungen, Ausfällen, Sperren, Feiertagen, druckbar (Baustein `Wochenplan` aus coreperfect, Klaus, 21.12.2026) ✅; als öffentliche/halböffentliche Ansicht und als Monitoransicht (Baustein von Modul 9) | Soll | 2 |
| FA-707 | Anwesenheitsquoten je Person nur für die Leitung; nie öffentlich ranglistenartig | Muss | 1 |
| FA-708 | **Raumreservierung** (Klaus, 21.12.2026) ✅: Zeitraum, Zweck und verantwortliche Person; erscheint im Belegungsplan und prüft Teilflächen, Raumsperren, Termine und andere Reservierungen. Trainings bleiben Termine der Gruppe und werden nicht zusätzlich als Reservierung gespeichert. Offen: Verweis auf eine Veranstaltung | Soll | 2 |
| FA-709 | **Kapazität und Ausstattung** (Klaus, 21.12.2026) ✅: Personenzahl je Nutzung (Training, Sitzreihen …) und ein eigener Merkmalskatalog je Verein (ja/nein, Auswahl, Zahl, Text), auf Wunsch auch für Teilflächen; die Suche nach einem Raum nutzt beides und nennt Unbekanntes als „nicht bekannt“ | Muss | 2 |
| FA-710 | **Raum beenden** (22.12.2026) ✅: Auf der Raumseite beendet, wer Räume pflegt, einen Raum mit letztem Tag (frühestens gestern), z. B. nach Abriss oder Aufgabe des Probenraums. Teilflächen, spätere Regeltermine, einzelne Termine und Reservierungen müssen vorher weg (HAT_TEILE, HAT_TERMINE mit Verweis auf den Belegungsplan); Betreuungen und Prüffristen enden mit; Inventar dort und offene Mängel erscheinen als Folgeschritte | Muss | 1 |
| FA-711 | **Abwesenheit** (22.12.2026, WK-1118) ✅: Zeitraum ohne Grund melden, vorher alle betroffenen Termine sehen. Training, Auswärtsturniere und Einladungen werden abgesagt; für geleitete Termine fragt das System die gewählten Personen nacheinander (nach Absage sofort, sonst nach einem Tag, kurz vor dem Termin schneller); offene Aufgaben sieht so lange auch die gewählte Vertretung. Termine, die erst nach der Meldung angelegt werden, sagt eine Automatik tagsüber ab, außer jemand hat dafür schon selbst geantwortet (23.12.2026). „Doch da“ nimmt alles zurück (`AbwesenheitDienst`, `Vertretungssuche`, `/abwesenheit`) | Muss | 1 |

## Regeln (umgesetzt in I4)

- **Wer darf was:** Termine plant die Übungs-, Jugend- oder Abteilungsleitung der Gruppe, der Vorstand oder die Geschäftsführung. Räume
  pflegen und sperren Abteilungsleitung, Vorstand und Geschäftsführung. Ferien trägt ein, wer die Einheit leitet; Ferien des Vereins oder
  einer Abteilung gelten auch für die Gruppen darunter.
- **Ausfall:** Der Grund ist Pflicht. Die Nachricht an die Gruppe samt Eltern ist vorausgewählt und abwählbar; die Seite bittet, keine
  Krankheiten zu nennen. Den Grund sehen nur die Gruppe, ihre Familien und die Leitung, alle anderen nur „fällt aus“.
- **Ferien und Raumsperren sind getrennt** (Klaus, 21.12.2026): Ferien gehören zu Gruppen (`Ferienzeit`, `/training/ferien`), Sperren zu Räumen (`Raumsperre`, `/raeume`).
  Regeltermine fallen in den Ferien aus, außer sie finden „auch in den Ferien“ statt. Zusatztermine und auf einen
  Ferientag verlegte Termine finden statt, weil sie jemand bewusst dorthin gelegt hat. Eine Raumsperre trifft jeden Termin in diesem Raum,
  seinen Teilen und dem Ganzen.
- **Schulferien aus Kalenderdatei** (Klaus, 20.12.2026; Baustein `CorePerfect.Kalender` für alle xPerfekt-Systeme): Der Verein lädt eine
  iCal-Datei (.ics) hoch, z. B. die Ferientermine der KMK für sein Bundesland; VereinPerfekt ruft selbst nichts aus dem Internet ab. Eine Vorschau zeigt je Zeitraum, ob er neu
  ist, schon eingetragen ist, einen Eintrag ändert oder schon einmal aufgehoben wurde, und wie viele Termine ausfallen. Eingetragen wird
  nur die Auswahl. Dieselbe Datei noch einmal ergibt keine Dubletten; gleiche Kennung (UID) oder gleicher Name mit überschneidendem
  Zeitraum ändert den vorhandenen Eintrag. Wiederholte Termine (RRULE) werden genannt, aber nicht übernommen. Bewegliche Ferientage legt jede
  Schule fest; sie und einzelne freie Tage lassen sich von Hand eintragen.
- **Gesetzliche Feiertage** berechnet derselbe Baustein aus dem Bundesland im Vereinsprofil (⚑ Sonderfälle prüfen). Sie stehen am Termin,
  sagen ihn aber nicht ab; ob Training ist, entscheidet die Leitung.
- **Rückmeldung** (Klaus, 20.12.2026): Alle Mitglieder der Gruppe gelten als dabei, bis sie sich abmelden. Die Leitung kann ihre Gruppe ab
  heute auf Zusagepflicht umstellen; dann gilt ohne Antwort niemand als dabei. Antworten dürfen Eltern mit Befugnis „An- und Abmeldung“,
  Begleitpersonen, Volljährige selbst und die Leitung, bis der Termin beginnt; die letzte Antwort gilt. Der Hinweis dazu ist freiwillig.
- **Anwesenheit** (FA-703): ab dem Tag des Termins, getrennt für Gruppe, Begleitpersonen und Leitung. Die Liste ist aus den Rückmeldungen
  vorausgefüllt, gespeichert wird erst mit dem Knopf; was vor Ort zu sehen ist, geht vor. Begleitpersonen und Vertretungen sind nicht
  vorbelegt. Die Leitung bekommt Minuten (Vorgabe: Dauer des Termins) als Grundlage der Übungsleiterabrechnung (FA-304).
- **Gäste und Probetraining** (UC-206): Wer im Mitgliedsantrag „erst Probetraining“ gewählt hat, steht von selbst bei den Terminen der gewünschten Gruppe,
  mit Alter und Telefon, aber ohne die Angabe zur Unterstützung (die sieht nur die Geschäftsführung). Spontane Gäste trägt die Leitung mit Namen und
  freiwilliger Notfallnummer ein. Ab dem dritten Besuch erinnert die Seite daran, nach einer Mitgliedschaft zu fragen. Ist über den Antrag entschieden,
  verschwindet die Person aus der Gästeliste. Gäste zählen in keiner Quote und für keinen Beitrag; sehen kann sie nur die Leitung oder Vertretung.
  Gelöscht wird 90 Tage nach dem letzten Besuch (Vorgabe, je Verein änderbar; Klaus, 20.12.2026). ⚑ prüfen: Versicherungsschutz von Nichtmitgliedern.
- **Termine über Mitternacht:** Liegt das Ende vor dem Beginn, endet der Termin am nächsten Tag, höchstens 12 Stunden nach dem Beginn (Schutz vor
  Tippfehlern). Er gehört zum Tag, an dem er beginnt; Ferien und Raumsperren prüfen nur diesen Tag. Doppelbelegung, Kalender-Abo, „Heute“ und der Zugriff
  einer Vertretung rechnen bis zum wirklichen Ende.
- **Beitrag je besuchter Probe** (UC-311): Grundlage ist die Zahl der Termine, an denen ein Mitglied der Gruppe als „da“ eingetragen ist.
  Begleitpersonen und Leitung zählen nicht. Die Abrechnung je Quartal legt eigene Belege mit allen Tagen an; Regeln in [Modul 3](03-beitraege-und-finanzen.md).
- **Vertretung** (UC-702): Die Leitung fragt am Termin eine oder mehrere Personen. Gefragt werden können Volljährige, die im Verein eine Gruppe
  oder Abteilung leiten; wer zur selben Zeit selbst eine Gruppe leitet, ist markiert. Wer zuerst zusagt, vertritt, die übrigen offenen Anfragen
  erledigen sich. Bis zum Beginn kann die Leitung zurückziehen und die Vertretung wieder absagen; beide erfahren es per Mail und Mitteilung.
  Die Vertretung sieht für diesen einen Termin Rückmeldungen und Anwesenheit (bis 28 Tage danach), aber weder Übersicht noch andere
  Termine, und kann nicht absagen oder verlegen. Teilhabeprofile sieht sie nur, wo die Familie es ausdrücklich freigibt (FA-601). Nach einem Grund
  fragt das System nie. Fällt der Termin aus oder ändert er sich, erfährt es die Vertretung immer.
- **Abwesenheit** (UC-709): Melden kann, wer auch einzelne Termine absagen darf. Leitet eine zweite Person die Gruppe mit und ist da, wird niemand
  gefragt. Übersprungen wird, wer selbst abwesend ist oder zur selben Zeit eine Gruppe leitet; vorgeschlagen wird zuerst, wer die Gruppe schon vertreten hat.
  Hat am Ende niemand zugesagt, erfahren es die Leitung und die Abteilungsleitung einmal per Mail und Mitteilung und sehen es auf „Heute“. Zugesagte
  Schichten, eigene Vertretungen und geleitete Auswärtsturniere nennt die Vorschau zum Selbstklären. Gelöscht wird mit der Frist der Anwesenheit.
- **Kurzfristige Abmeldung:** weniger als 24 Stunden vor Beginn geht eine Mitteilung aufs Handy an die Vertretung, sonst an die Leitung; ohne
  Namen, keine Mail.
- **Besetzung** (UC-705): Die Leitung legt je Gruppe Rollen, Stimmen oder Positionen an (Begriff je Vereinsart) und besetzt sie mit Mitgliedern
  der Gruppe, auch mehrfach und als Zweitbesetzung. Ebenso Szenen, Stücke oder Übungen und wer darin vorkommt. Die ganze Besetzung sieht
  nur die Leitung. Geplant: Stücke und Rollen aus dem Repertoire übernehmen (FA-2706, [Modul 27](27-repertoire-auffuehrungen-und-rechte.md)).
- **Probenplan** (UC-704, FA-704): Am Termin wählt die Leitung aus, was geprobt wird. Eingeladen sind dann nur Erst- und Zweitbesetzung der
  gebrauchten Posten; bei den anderen steht der Termin weder auf „Heute“ noch im Kalender-Abo. Im Zweifel sind alle eingeladen: ohne
  Auswahl, wenn ein Abschnitt keine Posten nennt oder noch niemand besetzt ist. Nachrichten gehen weiter an die ganze Gruppe.
- **Zweitbesetzung** (FA-705): Sagt eine Erstbesetzung ab, bekommen die Zweitbesetzungen der gebrauchten Posten Mail und Mitteilung, bei
  Minderjährigen die Eltern; ohne den Namen der absagenden Person. Die Leitung sieht am Termin, welche Posten betroffen oder unbesetzt sind.
- **Übersicht** (FA-707): nur für die Leitung, alphabetisch, ohne Rangfolge. Familien sehen nur den Stand der eigenen Personen.
- **Löschfrist:** Anwesenheit, Rückmeldungen und Vertretungsanfragen werden ein Jahr nach dem Termin gelöscht (je Verein änderbar, ⚑ prüfen).
- **Doppelbelegung:** Das System lehnt sie ab und nennt die andere Gruppe und den Tag. Wer „Raum teilen“ ankreuzt, darf ihn gemeinsam nutzen;
  das steht im Vorgang. Geprüft wird ein Jahr voraus.
- **Barrierefreiheit:** Jeder Raum nennt stufenlosen Zugang und Rollstuhl-WC mit „ja“, „nein“ oder „nicht bekannt“; die Angabe steht schon bei
- **Reservieren** (UC-708, `/raeume/reservieren`): Leitungen aller Art, Vorstand und Geschäftsführung reservieren direkt, andere Mitglieder fragen an; die Anfrage hält den Raum
  schon frei. Freigeben, ablehnen (mit Grund) und für andere Mitglieder reservieren dürfen Abteilungsleitung, Vorstand und Geschäftsführung; die Person bekommt Bescheid.
  Höchstens 14 Tage am Stück und ein Jahr voraus. Im Belegungsplan steht der Zweck nur für die Person selbst und die Raumverwaltung, sonst „reserviert“. Vergangene
  Reservierungen werden mit der Frist der Ausleihen gelöscht.
- **Mängel und Prüfungen an Räumen** laufen wie beim Inventar (Modul 16, UC-1606, UC-1607). Eine Meldung sperrt einen Raum nie von selbst; Zuständige können vom Mangel aus
  sperren, und die Sperre endet, wenn er behoben ist. Nach einer nicht bestandenen Prüfung sind keine neuen Reservierungen möglich, Trainings sagt nur eine Raumsperre ab.
  der Raumauswahl und am Termin. Teilflächen übernehmen Anschrift und Angaben des ganzen Raums.

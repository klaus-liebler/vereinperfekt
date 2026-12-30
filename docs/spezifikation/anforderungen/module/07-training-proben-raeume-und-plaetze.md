# Modul 7 – Training, Proben, Räume und Plätze

Modul 7 der [Anforderungen](../README.md). Anwendungsfälle (UC-7nn) und funktionale Anforderungen (FA-7nn). Im Menü heißt der Bereich „Termine und Ressourcen“; wie die
regelmäßigen Termine heißen („Training“, „Proben“ …), bestimmen Verein, Abteilung und Gruppe (FA-235). In dieser Spezifikation steht „Training“ oder „Probe“ für beides.

## Anwendungsfälle

Jeder Anwendungsfall nennt den Folgeschritt, den das System danach anbietet.

| ID | Anwendungsfall | Hauptakteur | Angebotener Folgeschritt | Phase |
| --- | --- | --- | --- | --- |
| UC-701 | Abteilungsleitung plant die Saison: Gruppen, Übungsleitung, Regeltermine, Hallenzeiten/Plätze/Proberäume | Abteilungsleitung | Gruppen informieren, Kalender veröffentlichen | 1 |
| UC-702 | Ausfall (Halle gesperrt, Übungsleitung krank) melden; Betroffene werden informiert, Ersatz vorgeschlagen | Übungsleitung | Vertretung anfragen | 1 |
| UC-703 | Anwesenheit im Training per Handy abhaken, auch ohne Netz (Vorbelegung aus Zusagen; Beobachtung vor Ort geht vor) | Übungsleitung | Stunden für Übungsleiterabrechnung bestätigen | 1 |
| UC-704 | Regisseur/Dirigent plant Probenplan nach Szenen/Stücken; nur benötigte Personen werden eingeladen | Regie / Dirigat | Probenplan veröffentlichen | 1 |
| UC-705 | Rollen und Zweitbesetzungen (Theater), Stimmen und Register (Musik), Kader (Sport) pflegen | Regie / Dirigat / Trainer | Konflikte mit Abwesenheiten anzeigen | 2 |
| UC-706 | Halle/Platz/Raum stundenweise buchen, Konflikte erkennen, Belegungsplan am Monitor im Vereinsheim zeigen | Abteilungsleitung | Buchung bestätigen | 1 |
| UC-707 | Externe Belegung (kommunale Halle) importieren und mit eigenen Plätzen zusammenführen | Geschäftsführung | Konflikte prüfen | 2 |
| UC-708 | Raum oder Platz ohne Gruppentermin reservieren (Sitzung, Feier eines Mitglieds): nach Zeit, Personenzahl und Ausstattung suchen (Klaus, 21.12.2026) | Leitung direkt, Mitglied mit Freigabe | Belegungsplan ansehen | 2 |
| UC-709 | Abwesenheit einmal melden, für sich, die eigenen Kinder oder als Leitung für ein Mitglied der Gruppe: Termine absagen, Vertretungen fragen, Aufgaben umleiten (22.12.2026) | Mitglied, Eltern, Leitung | Stand der Vertretungssuche ansehen | 1 |
| UC-710 | ✅ Zu Proben und Aufführungen einladen: einen oder mehrere Termine auswählen, je Person geht eine Mail hinaus (Klaus, 27.12.2026) | Regie / Dirigat | Offene Antworten ansehen, erinnern | 2 |
| UC-711 | ✅ Einladung mit einem einzigen Klick in der Mail beantworten, ohne Anmeldung: zusagen, zusagen mit Kalenderdatei oder absagen; später über denselben Link ändern (Klaus, 27.12.2026) | Mitglied, Eltern, Aushilfe | In den Kalender übernehmen, übrige Termine beantworten | 2 |
| UC-712 | ✅ Besetzung eines Termins prüfen: Sind alle Rollen oder Stimmen gut besetzt, wer kann einspringen? (Klaus, 27.12.2026) | Regie / Dirigat | Mögliche Vertretung oder Aushilfe einladen | 2 |
| UC-713 | ✅ Mögliche Rollen oder Stimmen zuweisen, allgemein oder nur für ein Stück (Klaus, 27.12.2026) | Regie / Dirigat | Besetzung prüfen | 2 |
| UC-714 | ✅ Selbst wählen, wie Einladungen kommen: Mitteilung der App, Mail oder beides (Klaus, 27.12.2026) | Mitglied, Eltern | Gerät einschalten, Testmitteilung | 2 |
| UC-715 | Vorab fragen, ob genug Leute können, bevor der Verein einem Veranstalter zusagt; danach zusagen oder ablehnen (Klaus, 27.12.2026) | Trainer / Dirigat / Regie | Beim Veranstalter zusagen, alle informieren | 2 |
| UC-716 | Zu Spielen und Turnieren einladen und sehen, ob der Kader vollständig ist (Klaus, 27.12.2026) | Trainer | Offene erinnern, Aushilfe einladen, Kader melden | 2 |

## Funktionale Anforderungen

| ID | Anforderung | Prio | Phase |
| --- | --- | --- | --- |
| FA-701 | Ressourcen (Halle, Hallenteil, Platz, Feld, Bahn, Proberaum, Bühne) hierarchisch; Teilbelegung (z. B. Drittelhalle) | Muss | 1 |
| FA-702 | Regeltermine mit Serien, Ferienkalender (Schulferien aus hochgeladener Kalenderdatei, mit Vorschau und ohne Dubletten bei Wiederholung), Ausnahmen; Änderungen nur für die Zukunft | Muss | 1 |
| FA-703 | Anwesenheit für Teilnehmende und Übungsleitung getrennt; Übungsleiterstunden als Grundlage für Abrechnung (FA-304) | Muss | 1 |
| FA-704 | Szenen-/Stückplanung: Probe lädt nur Personen ein, deren Rollen/Stimmen in den geprobten Szenen/Stücken vorkommen | Soll | 2 |
| FA-705 | Zweitbesetzung/Vertretung: bei Absage der Erstbesetzung automatisch Hinweis an Zweitbesetzung | Soll | 2 |
| FA-706 | Belegungsplan Raum × Woche mit Teilflächen, Überschneidungen, Ausfällen, Sperren, Feiertagen, druckbar (Baustein `Wochenplan` aus coreperfect, Klaus, 21.12.2026) ✅; als Ansicht für den Bildschirm im Vereinsheim (30.12.2026) ✅: je Bildschirm eine sperrbare Adresse für alle Räume oder einen Raum samt Teilen, ohne Anmeldung, zeigt was jetzt läuft und was heute noch kommt, nie den Zweck einer Reservierung (`BelegungsmonitorDienst`, `/belegung/{code}`) | Soll | 2 |
| FA-707 | Anwesenheitsquoten je Person nur für die Leitung; nie öffentlich ranglistenartig | Muss | 1 |
| FA-708 | **Raumreservierung** (Klaus, 21.12.2026) ✅: Zeitraum, Zweck und verantwortliche Person; erscheint im Belegungsplan und prüft Teilflächen, Raumsperren, Termine und andere Reservierungen. Trainings bleiben Termine der Gruppe und werden nicht zusätzlich als Reservierung gespeichert. Optional für eine Veranstaltung, die man leitet (30.12.2026): Ihre Seite nennt die Räume, der Belegungsplan ihren Namen, soweit alle sie sehen; wird sie verlegt oder abgesagt, erinnert die Meldung an die Räume, sie wandern nicht von selbst | Soll | 2 |
| FA-709 | **Kapazität und Ausstattung** (Klaus, 21.12.2026) ✅: Personenzahl je Nutzung (Training, Sitzreihen …) und ein eigener Merkmalskatalog je Verein (ja/nein, Auswahl, Zahl, Text), auf Wunsch auch für Teilflächen; die Suche nach einem Raum nutzt beides und nennt Unbekanntes als „nicht bekannt“ | Muss | 2 |
| FA-710 | **Raum beenden** (22.12.2026) ✅: Auf der Raumseite beendet, wer Räume pflegt, einen Raum mit letztem Tag (frühestens gestern), z. B. nach Abriss oder Aufgabe des Probenraums. Teilflächen, spätere Regeltermine, einzelne Termine und Reservierungen müssen vorher weg (HAT_TEILE, HAT_TERMINE mit Verweis auf den Belegungsplan); Betreuungen und Prüffristen enden mit; Inventar dort und offene Mängel erscheinen als Folgeschritte | Muss | 1 |
| FA-711 | **Abwesenheit** (22.12.2026, WK-1118) ✅: Zeitraum ohne Grund melden, vorher alle betroffenen Termine sehen. Training, Auswärtsturniere und Einladungen werden abgesagt; für geleitete Termine fragt das System die gewählten Personen nacheinander (nach Absage sofort, sonst nach einem Tag, kurz vor dem Termin schneller); offene Aufgaben sieht so lange auch die gewählte Vertretung. Termine, die erst nach der Meldung angelegt werden, sagt eine Automatik tagsüber ab, außer jemand hat dafür schon selbst geantwortet (23.12.2026). Wird ein Termin aus dem Zeitraum hinaus verlegt, ist die Frage wieder offen und die Person bzw. Familie bekommt Bescheid. Die Leitung kann ein Mitglied für einen Zeitraum von ihrer Gruppe abmelden, z. B. nach einem Anruf; Mitglied oder Eltern bekommen Bescheid und können es selbst zurücknehmen (30.12.2026). „Doch da“ nimmt alles zurück (`AbwesenheitDienst`, `Abwesenheitsverlegung`, `Vertretungssuche`, `/abwesenheit`, `/regeltermin/gruppe/{id}`) | Muss | 1 |
| FA-712 | **Einladen** zu Proben und zu Aufführungen (Programmpunkt Konzert oder Vorstellung, Modul 14) (27.12.2026) ✅: Termine ankreuzen, Text und Antwortfrist angeben; je Person eine Mail mit allen Terminen, darin Tag, Zeit, Ort, Barrierefreiheit, Stücke oder Szenen und die eigene Rolle oder Stimme. Auf Wunsch lädt die Gruppe von selbst eine feste Zahl von Tagen vor jeder Probe ein. Wer später dazukommt, wird nachträglich eingeladen | Muss | 2 |
| FA-713 | **Ein Klick genügt** (27.12.2026) ✅: Je Termin stehen in der Mail „Zusagen“, „Zusagen und in den Kalender“ und „Absagen“. Der Klick öffnet eine Seite, die die Antwort sofort einträgt und bestätigt. Keine Anmeldung, kein Konto, kein zweiter Faktor, keine Rückfrage | Muss | 2 |
| FA-714 | **Schutz vor automatischen Aufrufen** (27.12.2026) ✅: Mailprogramme und Virenscanner, die Links vorab öffnen, sollen nichts zu- oder absagen; Regeln unter „Einladung und Antwort-Link“ | Muss | 2 |
| FA-715 | **Antwort ändern** (27.12.2026) ✅: Derselbe Link zeigt bis zum Beginn des Termins die geltende Antwort und eine Schaltfläche für die andere. Die letzte Antwort gilt. Nach der Antwortfrist und bei jeder Absage nach einer Zusage zu einer Aufführung erfährt es die Leitung | Muss | 2 |
| FA-716 | **Kalenderdatei** (.ics) je Termin (27.12.2026) ✅: startet nach „Zusagen und in den Kalender“ von selbst und steht zusätzlich als Schaltfläche auf der Seite. Gleiche Kennung wie im Kalender-Abo (FA-403) | Muss | 2 |
| FA-717 | **Bedarf je Rolle oder Stimme** (27.12.2026) ✅: Mindestzahl (Vorgabe 1) und auf Wunsch Wunschzahl je Posten, für ein Stück oder eine Szene abweichend | Muss | 2 |
| FA-718 | **Mögliche Rollen und Stimmen** (27.12.2026) ✅: Neben Erst- und Zweitbesetzung gibt es „kann übernehmen“, allgemein oder nur für ein Stück. Auch eine feste Besetzung kann nur für ein Stück gelten und ersetzt dort die allgemeine dieser Person | Muss | 2 |
| FA-719 | **Besetzungsprüfung je Termin** (27.12.2026) ✅: je Stück oder Szene alle Posten mit „gut besetzt“, „knapp“ oder „fehlt“, dazu Zusagen, Absagen, offene Antworten und Vorschläge zum Einspringen. Übersicht über mehrere Termine: Zeilen Posten, Spalten Termine. Nur für die Leitung | Muss | 2 |
| FA-720 | **Erinnern** (27.12.2026) ✅: einmal vor der Antwortfrist an alle ohne Antwort, auf Knopfdruck jederzeit; vor Aufführungen zusätzlich eine Mail mit der geltenden Antwort und dem Link zum Ändern | Muss | 2 |
| FA-721 | **Aushilfen einladen** (27.12.2026) ✅: eine einzelne Person mit Mailadresse, auch ohne Mitgliedschaft, für einen Termin und einen Posten; sie antwortet über denselben Link | Soll | 2 |
| FA-722 | **Weg der Einladung wählen** (27.12.2026) ✅: jede Person für sich unter `/mitteilungen`: „Mitteilung in der App“, „Mail“ oder „beides“ (Vorgabe). Gilt für Einladungen und Erinnerungen zu Terminen. Ohne eingeschaltetes Gerät geht immer eine Mail | Muss | 2 |
| FA-723 | **Ersatz durch Mail** (27.12.2026) ✅: Wer nur Mitteilungen gewählt hat, bekommt trotzdem eine Mail, wenn kein Gerät mehr erreichbar ist oder eine Antwort ausbleibt; Regeln unter „Mitteilung, Mail oder beides“ | Muss | 2 |
| FA-724 | **Antworten aus der Mitteilung** (27.12.2026) ✅: „Zusagen“ und „Absagen“ als Schaltflächen in der Mitteilung, wo das Gerät sie anbietet, sonst öffnet Antippen die Antwortseite ohne Anmeldung | Muss | 2 |
| FA-725 | ✅ **Vorabanfrage oder fester Termin**: Jede Einladung zeigt unübersehbar, ob der Verein nur vorfühlt oder dem Veranstalter schon zugesagt hat; Regeln unter „Vorabanfrage und fester Termin“ (Klaus, 27.12.2026) | Muss | 2 |
| FA-726 | ✅ **Entscheiden**: Aus der Vorabanfrage wird mit einem Klick ein fester Termin oder eine Ablehnung. Antworten bleiben erhalten, alle Gefragten erfahren das Ergebnis | Muss | 2 |
| FA-727 | ✅ **Einladung mit einem Klick zu Spielen**: Auswärtsturniere, eigene Turniere und Ligaspiele nutzen Antwort-Link, Kalenderdatei, Zustellwahl und Erinnerung aus FA-712 bis FA-724 | Muss | 2 |
| FA-728 | ✅ **Kaderprüfung**: Mindest- und Wunschzahl für die ganze Mannschaft und je Position (z. B. Torwart 1), für einzelne Spiele abweichend; Regeln unter „Kader bei Spielen“ | Muss | 2 |
| FA-729 | **Anwesenheit ohne Netz** (30.12.2026) ✅: Die Leitung nimmt die Liste bis zu 7 Tage vor dem Termin aufs Gerät mit; fehlt das Netz erst beim Speichern, bleibt die Eingabe ebenso dort. Gesendet wird von selbst, sobald die App wieder Netz hat. Hat inzwischen jemand anderes etwas anderes eingetragen, zeigt die App beides und fragt | Muss | 1 |

## Regeln (umgesetzt in I4)

- **Wer darf was:** Termine plant die Übungs-, Jugend- oder Abteilungsleitung der Gruppe, der Vorstand oder die Geschäftsführung. Räume
  pflegen und sperren Abteilungsleitung, Vorstand und Geschäftsführung. Ferien trägt ein, wer die Einheit leitet; Ferien des Vereins oder
  einer Abteilung gelten auch für die Gruppen darunter.
- **Ausfall:** Der Grund ist Pflicht. Die Nachricht an die Gruppe samt Eltern ist vorausgewählt und abwählbar; die Seite bittet, keine
  Krankheiten zu nennen. Den Grund sehen nur die Gruppe, ihre Familien und die Leitung, alle anderen nur „fällt aus“.
- **Ferien und Raumsperren sind getrennt** (Klaus, 21.12.2026): Ferien gehören zu Gruppen (`Ferienzeit`, `/verwaltung/ferien`, seit 30.12.2026 im Menübereich „Verwaltung“), Sperren zu Räumen (`Raumsperre`, `/raeume`).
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
- **Ohne Netz** (FA-729): Auf dem Gerät liegen nur Namen, Rolle und Stand der einen Gruppe, höchstens bis 7 Tage nach dem Termin; Abmelden (mit Warnung, falls etwas nicht gesendet ist) und die Anmeldung
  einer anderen Person löschen sie. Das Mitnehmen steht im Ausgabeprotokoll. Gäste trägt die Leitung danach mit Netz ein (`wwwroot/anwesenheit.js`, `Anwesenheitsschnittstelle`).
- **Gäste und Probetraining** (UC-206): Wer im Mitgliedsantrag „erst Probetraining“ gewählt hat, steht von selbst bei den Terminen der gewünschten Gruppe,
  mit Alter und Telefon, aber ohne die Angabe zur Unterstützung (die sieht nur die Geschäftsführung). Spontane Gäste trägt die Leitung mit Namen und
  freiwilliger Notfallnummer ein. Ab dem dritten Besuch (Vorgabe, im Vereinsprofil änderbar) erinnert die Seite daran, nach einer Mitgliedschaft zu fragen. Ist über den Antrag entschieden,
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
- **Abwesenheit** (UC-709): Melden kann, wer auch einzelne Termine absagen darf; die Leitung nur für ihre Gruppe (`Abwesenheit.EinheitId`), andere Gruppen, Aufgaben und Vertretungen bleiben davon unberührt. Sie sieht dort nur, was die Leitung eingetragen hat, nicht die selbst gemeldeten Zeiträume. Hat eine Vertretung schon zugesagt, bleibt sie nach einer Verlegung bestehen, bis die Leitung es anders regelt. Leitet eine zweite Person die Gruppe mit und ist da, wird niemand
  gefragt. Übersprungen wird, wer selbst abwesend ist oder zur selben Zeit eine Gruppe leitet; vorgeschlagen wird zuerst, wer die Gruppe schon vertreten hat.
  Hat am Ende niemand zugesagt, erfahren es die Leitung und die Abteilungsleitung einmal per Mail und Mitteilung und sehen es auf „Heute“. Zugesagte
  Schichten, eigene Vertretungen und geleitete Auswärtsturniere nennt die Vorschau zum Selbstklären. Gelöscht wird mit der Frist der Anwesenheit.
- **Kurzfristige Abmeldung:** weniger als 24 Stunden vor Beginn geht eine Mitteilung aufs Handy an die Vertretung, sonst an die Leitung; ohne
  Namen, keine Mail.
- **Besetzung** (UC-705): Die Leitung legt je Gruppe Rollen, Stimmen oder Positionen an (Begriff nach der Prägung der Gruppe, FA-237) und besetzt sie mit Mitgliedern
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

## Einladung und Antwort-Link (UC-710 bis UC-714)

Stand: 27.12.2026, umgesetzt. Die Leitung lädt unter `/regeltermin/zusagen/{gruppe}` ein und sieht dort die Besetzung über mehrere Termine; `/regeltermin/zusagen/{gruppe}/{termin}` zeigt
Antworten, Lücken und Vorschläge zu einem Termin (`ZusagenDienst`). Gäste und Mitglieder antworten unter `/antwort/{code}` (`AntwortDienst`, `Antwortschnittstelle`), die Nachrichten baut `Einladungspost`.
Offen sind nur die Prüfungen mit echten Postfächern und Handys ([Fahrplan](../../fahrplan.md#vor-dem-ersten-release-nachholen)).

### So läuft der Klick

1. Die Mail enthält je Termin zuerst einen neutralen Link „Termin ansehen“, dann die drei Antworten.
2. Der Klick öffnet die Antwortseite. Der Abruf allein (GET, HEAD) ändert nie etwas. Die Seite sendet die Antwort beim Laden selbst ab (POST aus einer eigenen Skriptdatei, CSP) und zeigt:
   „Danke, Ihre Zusage ist eingetragen.“ Ohne JavaScript steht dort stattdessen eine Schaltfläche; nur dann ist ein zweiter Klick nötig.
3. Darunter stehen „Doch absagen“ bzw. „Doch zusagen“, die Kalenderdatei, ein freiwilliger Hinweis an die Leitung und die übrigen Termine derselben Mail mit „Allen offenen zusagen“.

### Schutz vor automatischen Aufrufen (FA-714)

Automatische Prüfer rufen Links aus Mails oft ohne Zutun des Menschen auf, und der Absender kann beides technisch nicht sicher unterscheiden ([RFC 8058, Abschnitt 1](https://www.rfc-editor.org/rfc/rfc8058.html#section-1)).
Einzelne Prüfer führen dabei auch JavaScript aus und lösen so das Absenden beim Laden aus ([Suped](https://www.suped.com/knowledge/email-deliverability/technical/why-are-email-security-filters-auto-clicking-links-in-opt-in-emails-with-javascript-and-how-can-), Anbieterangabe);
in einem anderen Fall wurde offenbar immer der erste Link der Mail geöffnet ([Microsoft-Forum](https://techcommunity.microsoft.com/discussions/microsoftdefenderforoffice365/possible-major-problem-with-ms-defender-scanningclicking-links/3874918), Einzelbericht).
Eine Bestätigungsseite mit Schaltfläche wäre sicherer, kostet aber den zweiten Klick und scheidet damit aus. Stattdessen:

- **Erste Antwort sofort, Änderung nur auf der Seite.** Gibt es schon eine Antwort, ändert ein Link aus der Mail nichts mehr. Die Seite zeigt den Stand und die Schaltfläche zum Ändern. Ein späterer Prüflauf kann also nichts umwerfen.
- **Widerspruch zählt nicht.** Wird die erste Antwort direkt aus der Mail eingetragen und innerhalb von zwei Minuten auch der Link für die Gegenantwort derselben Einladung geöffnet, war es vermutlich ein Prüfer.
  Die Antwort wird wieder „offen“, und die Seite bittet, noch einmal zu wählen. Das kostet einen Menschen, der sich in der Mail vertippt, einen Klick mehr. Eine auf der Seite gedrückte Antwort nimmt diese Regel nie zurück.
- **Der erste Link ist harmlos** („Termin ansehen“), falls nur dieser geöffnet wird.
- **Rückfall durch die Erinnerung:** Vor Aufführungen steht die geltende Antwort noch einmal in der Mail (FA-720).

**Verbleibendes Risiko:** Ein Prüfer, der JavaScript ausführt und nur einen der Antwort-Links öffnet, kann eine falsche erste Antwort eintragen. Ganz ausschließen lässt sich das bei einem einzigen Klick nicht.
⚑ Vor dem Einsatz mit echten Postfächern prüfen (Outlook/Microsoft 365, Gmail, GMX, Web.de, T-Online, iCloud).

### Regeln

- **Was der Link darf:** nur für diese Person die Termine dieser einen Mail beantworten. Er öffnet keine Sitzung und zeigt weder andere Personen noch deren Antworten noch die Besetzung. Der Code ist zufällig, nur als Hash
  gespeichert, widerrufbar und endet mit dem Beginn des Termins (WK-1507). Wer die Mail weiterleitet, gibt auch die Antwort aus der Hand; das steht in der Mail.
- **Rechte beim Klick:** Geprüft wird beim Antworten, nicht nur beim Versand. Nach Austritt, Ende der Befugnis „An- und Abmeldung“ oder einer Auskunfts- oder Kontaktsperre gilt der Link nicht mehr. Fällt der Termin aus, sagt die Seite das.
- **Kinder:** Eltern mit Befugnis bekommen je Kind eigene Links. Hat ein Elternteil schon geantwortet, sieht der andere den Stand ohne Namen und kann ihn auf der Seite ändern.
- **Ohne Antwort:** Bei Proben gilt die Einstellung der Gruppe (Abmelden oder Zusagepflicht) unverändert. Bei Aufführungen gilt ohne Antwort niemand als dabei (Vorschlag).
- **Verlegt:** Ändern sich Tag oder Beginn, schlägt das Programm vor, neu zu fragen. Antworten, die älter sind als die jüngste Einladung derselben Gruppe zum selben Termin, gelten dann als offen.
- **Kalenderdatei:** Sie ist eine Momentaufnahme und ändert sich nach einer Verlegung oder Absage nicht von selbst; darauf weist die Seite hin und verlinkt das Kalender-Abo (FA-403, mit Anmeldung). Wer es schon hat, findet den Termin dort. ⚑ Verhalten auf iPhone und Android prüfen.
- **Auch in der App:** „Heute“ zeigt dieselben Termine mit denselben Antworten. Ohne Mailadresse trägt die Leitung die Antwort ein.
- **Barrierefrei** (Q-21 ff.): Antworten als Text, nie nur als Farbe oder Symbol, große Flächen, Mail auch als reiner Text; Begleitpersonen antworten mit eigener Befugnis (FA-604).
- **Löschfrist:** Einladungen und Antwort-Links wie Rückmeldungen ein Jahr nach dem Termin.

### Mitteilung, Mail oder beides (FA-722 bis FA-724)

Die Wahl steht unter `/mitteilungen` über der Geräteliste (`Zustellwunsch`).

- **Vorgabe „beides“:** Die Mitteilung fällt sofort auf, die Mail lässt sich wiederfinden und trägt die Antwort auch auf dem iPhone mit einem Klick ein. Wer nur eins möchte, stellt es um. Beim Einschalten eines Geräts fragt die Seite einmal danach.
- **Je Person, nicht je Familie:** Jeder Elternteil wählt für sich. Wer keinen Zugang zur App hat (Aushilfen, manche Eltern), bekommt Mails.
- **Ausfall und Verlegung** gehen unabhängig von der Wahl auf beiden Wegen hinaus, weil sonst jemand vor verschlossener Tür steht (Vorschlag).

Wer **nur Mitteilungen** gewählt hat, bekommt eine Mail,

1. sofort, wenn beim Versand kein Gerät eingeschaltet ist,
2. sobald der Versand an alle Geräte endgültig gescheitert ist, z. B. weil die App gelöscht wurde und der Push-Dienst das Gerät als verschwunden meldet,
3. als Erinnerung, wenn 24 Stunden nach der Mitteilung keine Antwort da ist. Der Push-Dienst meldet nämlich nur die Annahme, nicht, ob jemand die Mitteilung gesehen hat. Beginnt der Termin in weniger als 48 Stunden, geht die Mail gleich mit.

Nach Fall 1 oder 2 zeigt „Heute“ den Hinweis „Mitteilungen kommen auf keinem Gerät an“. Fehlt auch eine Mailadresse, sieht die Leitung die Person als „nicht erreichbar“.

**Antworten aus der Mitteilung:**

| Gerät | Ablauf |
| --- | --- |
| Android und Computer mit Chrome, Edge oder Firefox | Schaltflächen „Zusagen“ und „Absagen“ direkt in der Mitteilung: **ein Tipp**, die App öffnet sich nicht. Danach steht dort „Zugesagt. Zum Ändern antippen“ |
| iPhone, iPad und Safari | Safari zeigt in Mitteilungen von Web-Apps keine eigenen Schaltflächen ([Browserdaten von MDN](https://github.com/mdn/browser-compat-data), Stand 27.12.2026 ⚑ auf echten Geräten prüfen). Antippen öffnet die Antwortseite, dort genügt ein Tipp: **zusammen zwei** |

- Die Antwort läuft über denselben `Zugangslink` wie in der Mail, also auch, wenn die Anmeldung in der App abgelaufen ist. Mail-Prüfer sehen die Mitteilung nicht; eine Schaltfläche in der Mitteilung zählt deshalb wie eine auf der Antwortseite und ändert auch eine frühere Antwort sofort.
- Gibt es gerade kein Netz, steht in der Mitteilung „Noch nicht eingetragen“, mit Antippen zum Wiederholen. Nie erscheint eine Zusage, die nicht gespeichert ist.
- Mitteilungen erscheinen auf dem gesperrten Bildschirm: Tag, Uhrzeit und Gruppe, aber keine Namen, Rollen oder Stimmen (FA-402). Bei Einladungen für ein Kind oder für mehrere Termine gibt es deshalb keine Schaltflächen; Antippen öffnet die Liste.
- „In den Kalender“ steht auf der Antwortseite, nicht in der Mitteilung.
- Wer schon geantwortet hat, bekommt keine Erinnerung, gleich auf welchem Weg die Antwort kam. Ältere Mitteilungen auf anderen Geräten bleiben stehen und zeigen beim Antippen den aktuellen Stand.

### Besetzungsprüfung (FA-717 bis FA-719)

Beispiel für ein Stück, Mindestzahl 2 und Wunschzahl 3 je Stimme:

| Stimme | Zugesagt | Offen | Abgesagt | Ergebnis | Vorschlag |
| --- | --- | --- | --- | --- | --- |
| 1. Trompete | 3 | 0 | 0 | gut besetzt | – |
| 2. Trompete | 1 | 1 | 1 | fehlt | Eine 1. Trompete kann übernehmen, dort bleiben 2 |
| 1. Klarinette | 2 | 2 | 0 | knapp | Offene erinnern |

- **Ergebnis:** „fehlt“ unter der Mindestzahl, „knapp“ ab der Mindestzahl, aber unter der Wunschzahl, sonst „gut besetzt“. Gezählt wird, wer als dabei gilt. Daneben steht, wie es aussähe, wenn alle Offenen kämen.
- **Feste Besetzung zuerst.** Wer mehrere Rollen fest hat (Doppelrolle), zählt in jeder. Die Zweitbesetzung zählt, wenn die Erstbesetzung abgesagt hat.
- **„Kann übernehmen“ zählt nie von selbst**, sondern erscheint als Vorschlag. Dabei wird jede Person je Stück oder Szene nur einmal verplant, und ihr eigener Posten fällt nicht unter die Mindestzahl. Übernimmt die Leitung den Vorschlag, entsteht eine feste Besetzung nur für dieses Stück.
- **Geprüft wird,** was am Termin dran ist: die Abschnitte im Probenplan, bei Aufführungen die Programmfolge (Modul 27). Fehlt beides, gelten alle Posten der Gruppe.
- **Ohne Rangfolge:** Die Prüfung bewertet Stimmen und Rollen, nicht Menschen. „Kann übernehmen“ sieht nur die Leitung und die Person selbst.

Datenmodell: [Architektur](../../architektur.md#einladungen-antwort-link-und-besetzungsprüfung-modul-7).

## Vorabanfrage und fester Termin (UC-715)

Stand: 27.12.2026, gebaut. Entschieden wird auf der Seite des Auswärtsturniers oder der Veranstaltung im Abschnitt „Zusage an den Veranstalter“. Anlass (Klaus, 27.12.2026): Es muss klar sein, ob erst geprüft wird, ob der Verein zusagen kann, oder ob der Termin gegenüber dem Veranstalter schon verbindlich ist.
**Vorschlag, Klaus kann widersprechen:** die Regeln darunter im Einzelnen.

| | Vorabanfrage | Fester Termin |
| --- | --- | --- |
| **Bedeutung** | Der Verein hat noch nicht zugesagt und möchte wissen, wer könnte | Der Verein hat zugesagt und verlässt sich auf die Antworten |
| **Betreff und Mitteilung** | „Vorabanfrage: Auental-Cup am 14.03.“ | „Einladung: Auental-Cup am 14.03.“ |
| **Erster Satz in Mail und Antwortseite** | „Noch nicht zugesagt: Wir entscheiden bis zum 01.03., ob wir teilnehmen.“ | „Fester Termin: Wir haben dem Veranstalter zugesagt.“ |
| **Schaltflächen** | „Ich könnte“, „Ich kann nicht“ | „Zusagen“, „Zusagen und in den Kalender“, „Absagen“ |
| **Kalender** | Eintrag „Vorabanfrage: …“ mit Status „vorläufig“ (`STATUS:TENTATIVE`) im Kalender-Abo; keine Kalenderdatei, weil sie veralten würde | Eintrag mit Status „bestätigt“, dazu die Kalenderdatei |
| **Absage** | zählt nur, keine eilige Meldung | Leitung erfährt eine Absage nach einer Zusage sofort, mit dem neuen Stand des Kaders |

- **Überall dasselbe Wort:** „Vorabanfrage“ steht auch in „Heute“, in der Terminliste und auf der Seite der Leitung, immer als Text, nie nur als Farbe (Q-21 ff.).
- **Beim Anlegen** eines fremden Termins fragt das Programm: „Hat der Verein schon zugesagt?“ Eine Vorauswahl gibt es nicht. Training, Proben und Ligaspiele sind immer feste Termine; eigene Feste und Aufführungen auch,
  solange niemand sie als Vorabanfrage anlegt, z. B. der Auftritt auf dem Fest eines anderen Vereins.
- **Entscheidungsfrist:** Zur Vorabanfrage gehört der Tag, bis zu dem der Verein antworten will. Die Antwortfrist der Mitglieder liegt davor (Vorgabe zwei Tage). Am Entscheidungstag steht „Dem Veranstalter antworten“ unter den Aufgaben der Leitung, samt Stand des Kaders.
- **Zusagen** (Vorabanfrage wird fest):
  - Der Verein sagt dem Veranstalter selbst zu; das Programm bietet Meldeweg, Kaderexport und einen Text zum Kopieren an. Die Leitung bestätigt dann „Wir haben zugesagt“. Fehlt jemand, warnt das Programm, sperrt aber nicht.
  - Wer „Ich könnte“ geantwortet hat, gilt als Zusage und bekommt die Nachricht: „Der Termin steht fest, Sie sind dabei. Geht es doch nicht, genügt ein Klick.“ Bis zu einer eigenen Antwort auf den festen Termin sieht die Leitung „zugesagt (aus Vorabanfrage)“.
  - Wer abgesagt hat, wird nicht noch einmal gefragt, kann aber über seinen Link doch zusagen. Wer nicht geantwortet hat, bekommt die Einladung zum festen Termin.
  - Haben sich Tag oder Beginn geändert, gelten die Antworten als offen, und alle werden neu gefragt (wie bei einer Verlegung).
- **Ablehnen:** Der Termin ist abgesagt. Alle, die nicht abgesagt hatten, bekommen „Wir nehmen nicht teil“, auf beiden Wegen. Links zeigen das an und nehmen keine Antwort mehr, Mitfahrten enden, der Eintrag im Kalender-Abo verschwindet.
- **Alte Links:** Wer in einer alten Mail „Ich könnte“ anklickt, nachdem der Verein zugesagt hat, sagt damit nicht zu. Die Seite zeigt den neuen Stand und fragt noch einmal.
- **Doch wieder absagen:** Ein fester Termin wird nie wieder zur Vorabanfrage. Zieht der Verein zurück, sagt die Leitung ihn ab; das Programm erinnert daran, den Veranstalter zu informieren.

**Abgrenzung zur Terminfindung** (UC-407): Die Umfrage klärt, *welcher* von mehreren Tagen passt. Die Vorabanfrage klärt zu *einem* vorgegebenen Termin, ob genug Leute können. Legt eine Umfrage den Tag fest und entsteht daraus ein Termin,
lädt die Leitung ganz normal ein; Antworten aus der Umfrage werden nicht übernommen, weil sie zu mehreren Tagen „passt“ sagen konnten und anonym sein können.

## Kader bei Spielen (UC-716)

Stand: 27.12.2026, gebaut. Eingeladen wird unter „Einladen und Zusagen“ der Mannschaft; dort stehen auch die Zahl der Mannschaft und der Stand je Spiel. **Vorschlag, Klaus kann widersprechen:** die Regeln darunter im Einzelnen.

- **Eine Grundlage:** Alle Spiele nutzen dieselbe Einladung, dieselbe Antwort und dieselbe Prüfung wie Proben und Aufführungen. Die eigene Einladungsmail der Auswärtsturniere (FA-1004) entfällt.
- **Gezählt wird nur, wer zugesagt hat,** bei einer Vorabanfrage, wer könnte. Schweigen gilt nie als Zusage, auch wenn die Gruppe beim Training nur Abmeldungen verlangt.
- **Mannschaft und Positionen:** „Vollständig“ heißt: Die Mindestzahl der Mannschaft ist erreicht und jede Position hat ihre Mindestzahl, z. B. „9 von 7, aber kein Torwart“. Jede Person zählt für die Mannschaft einmal, auch mit zwei Positionen.
  Ohne Positionen genügt die Zahl der Mannschaft. Kinder ohne Position zählen mit.
- **Abweichung je Spiel:** Die Leitung kann die Zahl der Mannschaft für einen Termin ändern, z. B. beim Kleinfeldturnier.
- **Kader:** Aufnehmen und Herausnehmen bleiben wie in UC-1002. Wer trotz Zusage nicht im Kader ist, zählt nicht. Betreuende zählen nicht zur Mannschaft.
- **Ligaspiele** kommen aus der fremden Quelle. Verlegt die Liga ein Spiel, gelten Antworten als offen, und die Leitung bekommt den Vorschlag, neu zu fragen. Von selbst geht dabei nichts an die Mannschaft. Ein Spiel bleibt beim erneuten Abruf derselbe Datensatz.
- **Eigene Turniere:** Eingeladen wird je eigener Mannschaft im Turnier.

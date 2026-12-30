# Modul 4 – Mitglieder-App und Kommunikation

Modul 4 der [Anforderungen](../README.md). Anwendungsfälle (UC-4nn) und funktionale Anforderungen (FA-4nn).

## Anwendungsfälle

Jeder Anwendungsfall nennt den Folgeschritt, den das System danach anbietet.

| ID | Anwendungsfall | Hauptakteur | Angebotener Folgeschritt | Phase |
| --- | --- | --- | --- | --- |
| UC-401 | Mitglied installiert die App vom Startbildschirm-Hinweis (PWA) und meldet sich mit Passkey an | Mitglied | Benachrichtigungen erlauben | 0 |
| UC-402 | Startseite „Heute“ zeigt nächste Termine mit Ein-Tipp-Zu-/Absage, offene Abstimmungen, eigene Schichten. Stand 20.12.2026: Auswärtsturniere mit Zu-/Absage je Kind, eigene Turniere, Aufgaben der Verwaltung (Anträge, Fundsachen); Training, Abstimmungen und Schichten folgen mit ihren Modulen | Mitglied | – | 0 |
| UC-403 | Übungsleitung schreibt eine Nachricht an die Gruppe inkl. Eltern. Stand 20.12.2026: umgesetzt unter `/nachrichten` (App, Mail, Mitteilung aufs Handy); die Leitung sieht je Mitglied, wer gelesen hat und für wen niemand erfasst ist | Übungsleitung | Lesebestätigung verfolgen | 0 |
| UC-404 | Mitglied abonniert seinen Vereinskalender in der Kalender-App (webcal) | Mitglied | – | 0 |
| UC-405 | Vorstand verschickt Rundbrief an Abteilung oder ganzen Verein mit Abmeldelink | Vorstand | Zustellstatistik ansehen | 1 |
| UC-406 | Rundschreiben an mehrere Teams/Gruppen zugleich (z. B. alle Jugendmannschaften, D- und E-Jugend, Orchester + Jugendorchester), wahlweise nur Spieler, nur Eltern, nur Trainer oder alle; jede Person bekommt es nur einmal | Vorstand / Abteilungs- oder Jugendleitung | Lesestand je Team ansehen, Nichtleser erinnern | 1 |
| UC-407 | Umfrage starten oder gemeinsam einen Termin finden; Mitglieder antworten mit einem Fingertipp, Eltern für ihre Kinder | Leitung der Gruppe, in Gremien jedes Mitglied | Termin festlegen, Veranstaltung dafür anlegen | 2 |
## Funktionale Anforderungen

| ID | Anforderung | Prio | Phase |
| --- | --- | --- | --- |
| FA-401 | PWA mit Manifest, Service Worker, Offline-Seite, App-Shortcuts (aus FraktionPerfekt); Handy-Seiten ab 360 px, wo möglich statisch gerendert (Nachrichten seit 21.12.2026 interaktiv wegen der einheitlichen Tabellen, Q-34). Stand 20.12.2026: installierbar mit Offline-Seite; Seiten kommen nie aus dem Cache (geteilte Geräte, Rechte). Eingaben ohne Netz werden noch nicht gepuffert | Muss | 0 |
| FA-402 | Web Push (VAPID) und Mail über den Postausgang; Inhalte auf dem Sperrbildschirm ohne vertrauliche Angaben. Stand 20.12.2026: Web Push umgesetzt unter `/mitteilungen` (höchstens 10 Geräte je Person, jederzeit abmeldbar, Testmitteilung); Anlässe: neue Einladung zum Auswärtsturnier (zusätzlich zur Mail), Mitfahrt bestätigt oder ausgefallen (nur Push); nie mit Namen von Personen. Gesperrte Zugänge bekommen nichts. Mail weiterhin nur scheinbar (Mock). Geplant: Weg der Einladungen je Person wählen und aus der Mitteilung antworten (FA-722 bis FA-724, Modul 7) | Muss | 0 |
| FA-403 | Persönliches Kalender-Abo mit widerrufbarem Token (nur als Hash gespeichert). Stand 20.12.2026: umgesetzt unter `/kalender`; je Person gilt ein Link, ein neuer ersetzt den alten; endet mit Widerruf oder gesperrtem Zugang; enthält Vornamen und Rückmeldung, aber keine Bemerkungen, abgesagte Termine fehlen | Muss | 0 |
| FA-404 | Nachrichten an Gruppen mit Rollenfilter; keine privaten 1:1-Chats zwischen Erwachsenen und Kindern ohne Eltern (Kinderschutz, FA-505). Stand 20.12.2026: Filter alle / nur Eltern und Betreuende / nur Leitung; ein Kind bekommt die Nachricht nur mit eigenem Zugang und nur, wenn auch eine vertretende Person sie bekommt; bei rechtlicher Betreuung liest die betreuende Person mit; keine Antwortfunktion. Gelesen gilt erst mit dem Knopf „Gelesen“, nicht schon beim Öffnen. Ein Jahr nach dem Versand löscht die tägliche Automatik Nachricht, Empfänger, Lesebestätigungen und die Kopien im Postausgang mit Protokoll; je Verein im Vereinsprofil änderbar (⚑ prüfen: Frist rechtlich ungeprüft) | Muss | 1 |
| FA-405 | Mehrsprachige Oberfläche nach coreperfect (de, en, es, ar, uk) und Leichte Sprache als eigene Sprachvariante (FA-607) | Soll | 1 |
| FA-406 | Optionale Hülle für App Stores (Capacitor) erst nach Bedarf | Kann | 3 |
| FA-407 | Empfängerauswahl aus beliebig vielen Gruppen, Abteilungen, Rollen und Merkmalen mit Vorschau „erreicht N Personen in M Familien“, Dubletten entfernt, Eltern statt Kind bei Minderjährigen; gespeicherte Verteiler; Vorlagen mit Platzhaltern (Name, Team, Termin); Anhänge; zeitversetzter Versand; Kanäle App/Push, Mail, Brief für Mitglieder ohne digitale Erreichbarkeit; Leichte Sprache und Übersetzungslink optional (Q-21 ff.); Versand nur über den Postausgang mit Protokoll. ◐ Umgesetzt (22.12.2026, `RundschreibenDienst`, `/rundschreiben`): Einheiten samt allem darunter, Mitglieder, Leitungen oder beide, einzelne Personen aus jeder Liste; gestalteter Text mit Bildern (sie bleiben nach der Löschfrist, solange eine Textvorlage sie zeigt), Anrede je Person (neutral, freundlich, förmlich, gemeinsam), Vorschau an der ersten Person mit Zahl der Empfänger und Namen der Unerreichbaren, Archiv mit „Als Vorlage nehmen“. Wer es bekommen hat, liest es auch in der App. Offen: Merkmale, gespeicherte Verteiler, Anhänge, zeitversetzter Versand, Brief. Abteilungsleitungen schreiben an ihre Abteilung und deren Gruppen, auch an einzelne Personen daraus, und sehen im Archiv nur, was sie selbst gesendet haben (23.12.2026). Nach der Frist im Vereinsprofil (Vorgabe 730 Tage, ⚑ prüfen) löscht die Automatik Rundschreiben samt Kopien im Postausgang und Bildern; ein Bild bleibt, solange ein jüngeres Rundschreiben es zeigt. Im Protokoll steht dann nur noch, wer wann an wie viele geschrieben hat | Muss | 1 |
| FA-408 | **Formulare und Umfragen** (Abgleich Webling, 19.12.2026): einfache Formulare aus Bausteinen (Ja/Nein, Auswahl, Text, Datum) für Rückmeldungen, Helferabfragen und Umfragen; an Gruppen versenden (FA-407) oder öffentlich einbetten (FA-211); Antworten je Person auswertbar, Eltern antworten für Kinder; anonyme Umfragen ohne Personenbezug. Stand 22.12.2026: Umfragen und Terminfindung (UC-407) unter `/umfragen` umgesetzt (Baustein WK-1120). Gefragt sind die Mitglieder der Einheit samt Untergruppen, in Gremien die Amtsinhaber; Mail und Mitteilung zum Start, Erinnerung am Vortag der Frist, Auszählung nach der Frist von selbst. Namen sieht nur, wer in der Einheit fragen darf, alle anderen sehen Zahlen. Anonym: derselbe Stimmzettel wie bei geheimen Abstimmungen (FA-1202, ohne Prüfcode und Nachzählung), gespeichert ist nur, wer einen bekommen hat; Ergebnis erst nach dem Ende und erst ab 5 Antworten. Gelöscht wird nach der Frist für Gruppennachrichten. Keine verbindlichen Beschlüsse (dafür Modul 12). Für Mitglieder, die weder selbst noch über die Eltern einen Zugang haben, trägt die Leitung ein, bei anonymen Umfragen nicht. ✅ 30.12.2026 **Freie Formulare** (`FormularDienst`, `/formulare`): bis zu 30 Fragen als kurzer oder langer Text, Zahl, Datum, Ja/Nein, eine oder mehrere Antworten aus einer Liste, jede freiwillig oder Pflicht. Rechte, Mail zum Start, Erinnerung am Vortag und Löschfrist wie bei Umfragen; Antworten mit Namen sieht nur die Leitung, mit Zusammenfassung und Ausgabe als Tabelle (im Protokoll, FA-225). Fragen lassen sich ändern, solange niemand geantwortet hat, Titel und Frist jederzeit. Auf Wunsch zusätzlich oder nur ohne Anmeldung über Link, QR-Code oder `<verein-formular>` auf der Website (`/formular/CODE`): Rechenaufgabe und Honigtopf gegen Automaten, Grenze je Adresse (WK-203), höchstens 2.000 Antworten; gespeichert wird keine Internetadresse. Angaben zur Gesundheit gehören nicht in ein Formular, das sagt der Dialog | Soll | 2 |
| FA-409 | ⏸ **Zurückgestellt (Klaus, 20.12.2026), Versand über SMTP (FA-412).** **Mailversand über Brevo** (Klaus, 20.12.2026): Adapter `Brevo` hinter dem vorhandenen Port `IZustellung`, über die REST-Schnittstelle für Transaktionsmails (`HttpClient`, kein neues Paket). Der API-Schlüssel kommt nur aus der Serverkonfiguration. Je Empfänger eine eigene Mail, keine Kontaktlisten bei Brevo. Im Log steht nur die Ausgangs-Id. Jede Anfrage trägt die Ausgangs-Id als Kennzeichen (`tags`) | Muss | 1 |
| FA-410 | ⏸ **Zurückgestellt (Klaus, 20.12.2026), Versand über SMTP (FA-412).** **Rückmeldungen von Brevo** (Webhook): zugestellt, weich oder hart abgewiesen, blockiert, Spam-Beschwerde, abgemeldet. Sie stehen am Zustellversuch. Nach einer harten Abweisung zeigt der Kontaktweg „unzustellbar, bitte prüfen“; gelöscht wird nichts, eine neue Adresse hebt den Hinweis auf. Jede Meldung wirkt höchstens einmal, auch doppelt oder in falscher Reihenfolge | Muss | 1 |
| FA-411 | ⏸ **Zurückgestellt (Klaus, 20.12.2026), Versand über SMTP (FA-412).** **Tageskontingent je Verein:** Der Versand läuft in Paketen bis zum eingestellten Kontingent; der Rest geht am Folgetag hinaus und steht im Postausgang als „wartet auf Kontingent“. Vorrang haben Anmeldung, Absagen und Fristen vor Rundschreiben | Muss | 1 |
| FA-412 | ✅ **Weitere Wege:** Mock für Entwicklung und Tests; Umleitung aller Mails an eine Testadresse (wie SchulPerfekt); allgemeiner SMTP-Adapter als Rückfall, auch für das SMTP-Relay von Brevo. SMTP nutzt das Paket MailKit (freigegeben von Klaus, 20.12.2026) | Muss | 1 |

## Regeln zum Testmodus und SMTP (umgesetzt 20.12.2026)

- **Umleitung** (Klaus, 20.12.2026): Ist `Mail:Umleitung` gesetzt, geht jede Mail an diese eine Adresse, gleich über welchen Anbieter. Der Betreff beginnt mit
  „[Test → Person …]“, der Text nennt oben die eigentliche Adresse. Der Postausgang zeigt den Testmodus deutlich an.
- **Antwortadresse:** `Mail:AntwortAn` gilt für alle Mails, leer = keine.
- **Sicherheitsnetz:** Ohne Umleitung wird nur in der Produktion und nur mit `Mail:Echtbetrieb=true` verschickt. Sonst bleibt es beim Mock, auch wenn ein Mailserver
  eingetragen ist. So schreibt auch ein Testserver, der als Produktion läuft, nie versehentlich echte Mitglieder an.
- Adressen, Servernamen und Kennwörter stehen nie im Repository, nie im Log und nie in der Oberfläche. Ungültige Angaben verhindern den Start.

## Regeln zum Mailversand über Brevo (zurückgestellt, Klaus 20.12.2026)

Stand der Recherche 20.12.2026 aus der Dokumentation von Brevo, ⚑ vor dem Einsatz mit einem Testkonto prüfen:

- **Webhook absichern:** Brevo dokumentiert keine Signatur der Meldungen. Deshalb ein langes zufälliges Token, das beim Anlegen des Webhooks als
  Bearer-Token hinterlegt wird, dazu wenn möglich die veröffentlichten IP-Bereiche. Eine Meldung ohne passendes Token wird verworfen. Eine Meldung ändert
  nur den Zustellstand einer bekannten Mail, sonst nichts.
- **Doppelte Meldungen:** Eine eindeutige Ereignis-Id ist nicht dokumentiert. Schlüssel ist deshalb Nachrichten-Id, Ereignis und Zeitpunkt.
- **Doppelter Versand:** Ein Idempotenzschlüssel beim Senden ist nicht dokumentiert. Bleibt die Antwort aus, wartet das System auf die Rückmeldung und
  sendet nicht blind noch einmal; nach einer Frist entscheidet ein Mensch.
- **Klickverfolgung:** Wie man sie je Mail abschaltet, ist nicht dokumentiert. Umgeschriebene Links wären ein Datenschutzproblem, und persönliche Links
  (Kaderlink, Kalender) liefen über Brevo. Einsatz erst, wenn die Verfolgung im Konto nachweislich aus ist ⚑.
- **Kontingent:** Der Gratistarif erlaubt 300 Mails am Tag; nach Testberichten gemeinsam für alle Mailarten und mit einem Brevo-Hinweis am Ende jeder
  Mail ⚑. Das Kontingent ist deshalb eine Einstellung. Läuft es über, gilt die Mail als wartend, nicht als Fehlversuch.
- **Absender:** Das Vereinsprofil erklärt SPF, DKIM und DMARC für die Absenderdomäne. Ohne bestätigte Domäne bleibt der echte Versand gesperrt.
- **Datenschutz:** Brevo ist Auftragsverarbeiter; Vertrag, Speicherort und Aufbewahrung der Protokolle bei Brevo ⚑ prüfen. Gesundheitsangaben stehen nie in
  einer Mail, nur der Link ins System.
- **Datenmodell:** Der `Zustellversuch` bekommt die Nachrichten-Id des Anbieters, jede Rückmeldung ist eine eigene Zeile daran. „Unzustellbar“ wird aus
  der letzten harten Abweisung und der Adresse berechnet, nicht am Kontaktweg gespeichert.

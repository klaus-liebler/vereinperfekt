# Querschnittsanforderungen

Diese Regeln gelten in allen Modulen. Sie stammen überwiegend aus VhsPerfekt, SchulPerfekt und FraktionPerfekt.

## Bedienung

| ID | Regel |
| --- | --- |
| Q-01 | **Folgeschritte anbieten:** nach jeder Aktion `NaechsteSchritte` mit markiertem Hauptschritt. |
| Q-02 | **Gesperrte Aktionen erklären:** `BegruendeterButton` mit Grund im Tooltip („Bitte zuerst …“). |
| Q-03 | **Startseite „Heute“:** nur, was jetzt zu tun ist, mit Ein-Tipp-Antworten; „Heute automatisch erledigt“ gruppiert. |
| Q-04 | **„+ … hinzufügen“** öffnet einen kleinen Dialog; OK nennt fehlende Pflichtangaben. Löschen, Stornieren, Abstimmung schließen nur nach Rückfrage mit Objekt und Folge. |
| Q-05 | **Befehlssuche und Alt+Nummer** aus coreperfect; fehlertolerante Alles-Suche streng nach Leserecht. Ein Suchfeld findet Ansichten **und** Daten: Personen (mit Anschrift als Unterscheidung), Rechnungen und Beiträge, Turniere und Auswärtsturniere, Fundsachen, Inventar, Dokumente, Beschlüsse; „mehr Treffer“ zeigt alle Treffer einer Art (Abgleich Webling, 19.12.2026). ✅ Feld im Kopf jeder Seite (Strg+K, „/“, Pfeiltasten), gruppiert nach Art; Tippfehler, Umlaute und ähnlich klingende Namen findet der Baustein `CorePerfect.Suche`, auch in den Listen (Mitglieder, Inventar, Karten, Lauf, Gruppen, Shop, Veranstaltungen); gelesen wird nur über die Listen der Fachdienste, ohne Leserecht gibt es weder Treffer noch eine Anzahl. Bewusst nicht durchsucht: Teilhabeprofile, Nachrichten, Spenden einzelner Personen; Beträge erscheinen nie. |
| Q-06 | **Zurück zur Liste:** Filter in der URL, Detailseiten führen zur gefilterten Liste zurück. |
| Q-07 | **30-Minuten-Korrekturregel** für eigene Einträge, ausdrücklich nicht für Kassenbuchungen. |
| Q-28 | **Zwei Oberflächen, eine Gestaltung** (Klaus, 20.12.2026): Wer eine Funktion im Verein hat, arbeitet wie in den anderen xPerfekt-Systemen mit gruppiertem Seitenmenü links (nur Punkte der eigenen Rollen; die übrigen stehen seit 22.12.2026 zusammengeklappt am Ende mit den zuständigen Rollen), Suche oben, Kennzahlen auf Übersichten und Aktionen rechts neben der Überschrift; auf dem Handy liegt das Menü hinter „Menü“. Mitglieder, Eltern und öffentliche Seiten bleiben mobile first mit einer Leiste unten (Heute, Training, Nachrichten, Beiträge, Mehr). Grün ist die Hauptfarbe, Gold steht nur für Hinweise. ✅ |
| Q-29 | ✅ **Rückfrage vor Folgenreichem** (aus VhsPerfekt, 21.12.2026): Was sich nicht mit einem Klick zurücknehmen lässt oder viele benachrichtigt, wird vorher bestätigt. Der Dialog nennt die Folge, die Schaltfläche heißt wie die Aktion („Veranstaltung absagen“, nicht „OK“), Esc bricht ab. Alltägliches fragt nicht nach. Baustein in coreperfect (`data-coreperfect-rueckfrage`, `BegruendeterButton` mit `Rueckfrage`); geschützt wird weiter im Dienst. |
| Q-30 | ✅ **Zurück zur Liste an dieselbe Stelle** (aus VhsPerfekt, 21.12.2026): Filter, Suchtext und Bildlauf stehen wieder da, die zuletzt geöffnete Zeile ist hervorgehoben. Suchtexte nach Personen stehen nie in der Adresse, nur im Browserfenster, und werden bei der Anmeldung gelöscht. |
| Q-31 | ✅ **Personen durch Tippen wählen** (aus VhsPerfekt, 21.12.2026): Wo alle Mitglieder zur Wahl stehen, gibt es statt einer langen Klappliste ein Feld, das Tippfehler verzeiht und mit Tastatur und Vorleseprogramm bedienbar ist (`Auswahlfeld` aus coreperfect). Bei gleichen Namen wird nie geraten. |
| Q-32 | ✅ **Dialoge statt Klapp-Formulare** (Klaus, 21.12.2026, Muster VhsPerfekt): Anlegen und Bearbeiten öffnet immer einen Dialog (`Dialogfenster` aus coreperfect), nie ein ausklappbares Formular. Fehler stehen im Dialog, der mit allen Eingaben offen bleibt; nach dem Speichern schließt er und die Erfolgsmeldung steht auf der Seite. Esc, „Abbrechen“ und ✕ brechen ab. Hierarchien stehen in einer Baumtabelle (Q-33), seltenere Aktionen einer Zeile im `Aktionsmenue`. Aufklappen darf nur noch, was man bloß liest (Einzelposten, QR-Codes). |
| Q-33 | ✅ **Eine Tabelle für alles** (Klaus, 21.12.2026): Jede Verwaltungsliste ist eine `Datentabelle` aus coreperfect, auch mit Ebenen (Baumtabelle). Filtern mit Mehrfachauswahl und entfernbaren Badges, fehlertolerante Suche, Sortieren nach jeder Spalte (weitere mit Umschalttaste), Nachladen bei langen Tabellen, alle Treffer anhaken und einzeln dazunehmen oder weglassen, Aktionen für die Angehakten, Ausgabe als CSV und Excel. Häkchen überdauern einen Filterwechsel. Der Dienst prüft Rechte und Regeln je Zeile; was nicht geht, wird mit Grund genannt und bleibt angehakt, das Übrige gilt. „Löschen“ heißt beenden, austreten oder zurücknehmen nach den Löschregeln und nennt vorher Anzahl und Folgen. Personennamen und Suchtexte stehen nie in der Adresse. Ausgaben mit Personendaten werden als Vorgang festgehalten. |
| Q-34 | ✅ **Fünf Ansichtsarten** (Klaus, 21.12.2026): Verwaltungsseiten sind Tabelle, Baumtabelle, Panels, Kalender oder Formular; Hinzufügen, Ändern und Ansehen sehen überall gleich aus. Zuordnung aller Seiten und die bestätigten Ausnahmen: [ansichten.md](../ansichten.md). |

## Daten

| ID | Regel |
| --- | --- |
| Q-11 | **Bitemporal:** Stammdaten, Rollen, Mitgliedschaften, Beitragsgruppen, Vergütungssätze werden nie überschrieben („ab Datum“ vs. „Korrektur“ mit Grund). |
| Q-12 | **Normalisiert:** keine Kopien, keine JSON-Spalten für Listen, abgeleitete Werte zur Laufzeit. Ids `uuid` (UUIDv7), Tage `date`, Zeitpunkte `timestamptz` UTC. |
| Q-13 | **Automatik mit Protokoll** (Pseudonyme), alles nach außen über den Postausgang, Demo-Schutz. |
| Q-14 | **Robust gegen fehlerhafte Daten:** Beobachtung vor Ort geht vor Datenstand; Widersprüche anzeigen, nie stillschweigend auflösen (SchulPerfekt NFA-21). |
| Q-15 | **Rechtliches als Regel** im Vereinsprofil bzw. aus der Satzung, mit Gültigkeit; Unverifiziertes „⚑ prüfen“. |
| Q-16 | **KI schlägt nur vor;** Zulässigkeit, Losentscheid, Tabellen und Prüfregeln rechnet deterministischer Code. |

## Inklusion und Barrierefreiheit

Auftrag Klaus (19.12.2026). Ergänzt [Modul 6](module/06-inklusion-und-besondere-beduerfnisse.md).

| ID | Regel |
| --- | --- |
| Q-21 | Oberfläche nach WCAG 2.2 AA in allen Modulen, auch Monitor, Kasse und öffentliche Seiten; Bildschirmleser- und Tastaturtest gehören zur Browserprüfung. |
| Q-22 | Jede Terminart (Training, Probe, Turnier, Versammlung, Veranstaltung) zeigt Barrierefreiheitsmerkmale des Ortes und erlaubt eine Begleitperson. |
| Q-23 | Jede Anmeldung (Turnier, Veranstaltung, Auswärtsfahrt, Ticket) fragt optional „Brauchst du Unterstützung?“ und leitet die Antwort nur an die Zuständigen. |
| Q-24 | Keine Funktion setzt Schrift, Hören oder Feinmotorik voraus: große Ziele (mind. 44 px), Symbole mit Text, Vorlesen über Systemfunktionen, keine Zeitdruck-Dialoge. |
| Q-25 | Ranglisten, Anwesenheitsquoten und Leistungsdaten sind nie öffentlich ohne Einwilligung; Leistungsgruppen statt Ausschluss. |
| Q-26 | Kosten dürfen nicht ausschließen: Ermäßigungen und Zuschüsse diskret (nur Kasse sieht den Grund). |
| Q-27 | Wer nur vorübergehend zuständig ist (Vertretung, Aushilfe), sieht besonders geschützte Angaben nur mit ausdrücklicher Freigabe der Familie, nur für die Dauer der Aufgabe und protokolliert (Klaus, 20.12.2026). Notfallkontakte sieht sie in dieser Zeit immer (Grundsatz 4, Modul 6). |

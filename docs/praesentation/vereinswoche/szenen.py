#!/usr/bin/env python3
"""Drehbuch „Eine turbulente Woche beim SC26 Greven“ als Daten: erzeugt folien.json und drehbuch.md.

Aufruf aus dem Repo-Wurzelverzeichnis:  py -3 docs/praesentation/vereinswoche/szenen.py
Bilder: bilder/<name>.jpg aus den Bildschirmfotos von werkzeuge/app-bilder.mjs (aufnahmen.json).
"""
import json
from pathlib import Path

ORDNER = Path(__file__).resolve().parent
TITEL = 'Eine turbulente Woche beim SC26 Greven'
FUSS = 'Eine turbulente Woche beim SC26 Greven · echte Bildschirmfotos mit erfundenen Daten'

# Was noch fehlt (Ausblick-Folie): Titel, Text
OFFEN = [
    ('Bezahlen im Netz', 'PayPal und Karte sind über Mollie angebunden, bisher aber nur mit einer Testkasse geprüft.'),
    ('Probe mit der Bank', 'Die Lastschriftdatei folgt dem Bankformat. Der erste echte Einzug beginnt mit einer Probedatei.'),
    ('Rechtliche Durchsicht', 'Bescheinigungen, Kassenregeln und Musikrechte sind mit einem Prüfzeichen markiert.'),
]

# (Tag, Titel, Einleitung, Szenen); Szene: (Zeit, Wer, Titel, Text, Bild[er], Module, Nutzen-Marke, Nutzen-Satz, Sprechernotiz)
TAGE = [
    ('Vor der Woche', 'Die Einladung geht raus', 'In gut zwei Wochen ist Jahreshauptversammlung. Zwei Dinge müssen vorher stimmen: die Frist und die Kasse.', [
        ('13. April', 'Vorstand · Ute Hoffmann', 'Einladen, bevor die Frist abläuft',
         'Ute stellt die Tagesordnung zusammen und hängt den Entwurf der neuen Satzung an den passenden Punkt. VereinPerfekt kennt die Ladungsfrist aus der Satzung des Vereins.',
         'p-einladung', ['12', '13'], 'Für den Vorstand', 'Kein Beschluss scheitert daran, dass die Einladung zu spät kam.',
         'Die Frist von 14 Tagen ist im Verein hinterlegt, mit Fundstelle in der Satzung. Punkte, die nach Ablauf der Frist dazukommen, sind als „nicht rechtzeitig angekündigt“ markiert. Eingeladen wird per Mail, wer keine Adresse hat, bekommt einen Brief.'),
        ('13. April', 'Kasse · Bernd Albers', 'Das alte Jahr abschließen',
         'Einnahmen und Ausgaben stehen nach Bereichen getrennt da. Was noch fehlt, steht ganz oben: sieben Ausgaben ohne Beleg.',
         'p-jahr', ['03', '22'], 'Für die Kasse', 'Offene Punkte fallen vor der Prüfung auf, nicht währenddessen.',
         'Die Trennung in ideellen Bereich, Vermögensverwaltung, Zweckbetrieb und wirtschaftlichen Geschäftsbetrieb ergibt sich aus der Buchungskategorie. Die Vorgaben der Kategorien sollte die Steuerberatung einmal ansehen.'),
    ]),
    ('Samstag, 24. April', 'Hallencup', 'Acht Mannschaften, zwei Felder, eine volle Halle. Und in Gruppe A spielt das Inklusionsteam ganz selbstverständlich mit.', [
        ('10:50', 'Mutter · Anna Brinkmann', 'Was steht heute an?',
         'Die Startseite zeigt Anna ihre Aufgaben und die Termine der ganzen Familie. Mats kann sie hier auch gleich vom Training abmelden.',
         'sa-heute', ['04', '05'], 'Für die Familien', 'Ein Blick aufs Handy statt fünf Chatgruppen.',
         'Die App wird über den Browser installiert, ohne App-Store. Eltern sehen die Termine ihrer Kinder, weil die Familie im Mitgliederbestand hinterlegt ist.'),
        ('10:50', 'Schiedsrichtertisch, ohne Konto', 'Ein Tor, ein Tipp',
         'Am Feld hängt ein QR-Code. Wer zählt, tippt Tore am Handy. Den Endstand meldet man erst nach dem Abpfiff.',
         'sa-feld', ['08'], 'Für die Helfenden', 'Niemand braucht ein Konto oder eine Einweisung.',
         'Der Link gilt nur für dieses Feld und dieses Turnier. Fällt das Netz in der Halle aus, merkt sich das Handy die Eingaben und schickt sie später. Widersprechen sich zwei Meldungen, entscheidet die Turnierleitung.'),
        ('10:50', 'Mannschaften an Feld 1', 'Groß genug für die letzte Reihe',
         'Jedes Feld hat seinen eigenen Monitor: Wappen, Spielstand, Spieluhr. Tabelle und nächste Spiele schieben sich nur an den Rand, der Spielstand bleibt immer sichtbar.',
         'sa-feldmonitor', ['09', '08'], 'Für die Kinder', 'Das eigene Wappen neben dem eigenen Spielstand.',
         'Die Adresse ist kurz genug zum Abtippen und bleibt während des Turniers gleich. Die Spieluhr läuft ab dem Anpfiff am Feld, der Plan zeigt nur, wann es geplant war. Funktioniert auch auf hochkant hängenden Bildschirmen.'),
        ('10:50', 'Halle', 'Der Monitor am Eingang',
         'Tabellen und nächste Spiele wechseln sich ab, dazwischen Hinweise des Vereins, zum Beispiel auf den Kuchenstand. Aktualisiert wird von selbst.',
         'sa-monitor', ['09', '08'], 'Für alle in der Halle', 'Niemand steht mehr vor einem Zettel an der Wand.',
         'Ein beliebiger Bildschirm mit Browser genügt; man tippt nur eine kurze Adresse ein. Die Turnierleitung bestimmt, welche Folien laufen.'),
        ('10:50', 'Oma zu Hause', 'Live dabei, auch von zu Hause',
         'Zuschauende öffnen einen Link und sehen Spielstände, Tabellen und Endrunde. Die eigene Mannschaft lässt sich merken. Auch der Abendlauf vom Vortag ist noch da.',
         ('sa-live', 'sa-lauf-suche'), ['08', '23'], 'Für die Familien', 'Mitfiebern ohne Anmeldung und ohne Daten preiszugeben.',
         'Die Seite lädt nur nach, was sich geändert hat. Die gemerkte Mannschaft bleibt auf dem Gerät. Namen von Läuferinnen und Läufern erscheinen nur mit Einwilligung.'),
        ('10:50', 'Turnierleitung · Jonas Brinkmann', 'Die Brille hinter dem Tor',
         'Eine Kinder-Sportbrille wird abgegeben. VereinPerfekt schlägt die passende Verlustmeldung von gestern Abend vor. Jonas prüft und gibt sie zurück.',
         'sa-fund', ['20'], 'Für die Kinder', 'Die Brille ist schneller zurück als das nächste Spiel angepfiffen.',
         'Hilfsmittel wie Brillen und Hörgeräte gelten als dringend. Wertsachen werden in der Liste nicht genau beschrieben, damit nur die richtige Person sie bekommt.'),
        ('10:54', 'Halle, Feld 1', 'Tor!',
         'Ein Tipp am Schiedsrichtertisch, und auf dem Feldmonitor bebt das Netz: mit Wappen, Schlachtruf und neuem Spielstand.',
         'sa-tor', ['26', '09', '08'], 'Für die Kinder', 'Dieser Moment gehört ihnen, und die ganze Halle sieht ihn.',
         'Die Animation läuft wenige Sekunden, dann kommt der Spielstand zurück. Wer am Gerät weniger Bewegung eingestellt hat, sieht ein ruhiges Bild. Tore der Gegner werden genauso gefeiert.'),
        ('10:54', 'Hallenregie · Jonas Brinkmann', 'Ein Pult für den guten Ton',
         'Der Torjingle kommt von selbst, Musik läuft in den Pausen. Für Durchsagen wird sie leiser, und der Text steht gleichzeitig auf den Monitoren.',
         'sa-pult', ['26', '09'], 'Für die Halle', 'Wer Durchsagen nicht hört, liest sie.',
         'Das Pult läuft auf jedem Tablet, das an der Hallenanlage hängt. Eine Obergrenze für die Lautstärke und eine Ruhezeit lassen sich einstellen. Die mitgelieferten Klänge sind selbst erzeugt oder frei lizenziert. ⚑ GEMA je nach Musik prüfen'),
        ('15:10', 'Zuschauende', 'Finale unter Freunden',
         'Verzögerungen haben sich von selbst durch den Plan gezogen, die Endrunde ergab sich aus den Tabellen. Im Finale schlägt SC26 Greven I die eigene zweite Mannschaft mit 2:1.',
         'sa-endstand', ['08'], 'Für die Turnierleitung', 'Zeiten, Tabellen, Gleichstände und Endrunde rechnet das Programm, nachvollziehbar.',
         'Ein Spiel endet erst nach einer Rückfrage, und nur die Turnierleitung korrigiert danach. Bei Gleichstand gilt die Reihenfolge der Kriterien aus der Ausschreibung. Muss gelost werden, steht das im Losprotokoll.'),
    ]),
    ('Sonntag, 25. April', 'Post am Küchentisch', 'Das Turnier macht Lust auf Verein. Abends wird am Küchentisch geschrieben, organisiert und vertraut.', [
        ('19:30', 'Familie Vogt', 'Leni möchte mitspielen',
         'Das Formular steht auf der Website des Vereins. Es fragt freundlich, was hilft: Leni trägt Hörgeräte. Erst einmal möchte sie zum Probetraining kommen.',
         'so-antrag', ['02', '06'], 'Für die Kinder', 'Der Verein weiß vorher, wie das erste Training gut wird.',
         'Das Formular lässt sich in TYPO3 und WordPress einbetten. Die Frage nach Unterstützung ist freiwillig. Bei Minderjährigen stimmt ein Elternteil zu.'),
        ('20:00', 'Mutter · Derya Yilmaz', 'Was Emir hilft',
         'Derya beschreibt, was ihrem Sohn guttut: Ankündigungen, kurze Sätze, seine Bezugsperson Tim. Sie bestimmt selbst, wer das lesen darf, auch für Vertretungen.',
         ('so-profil', 'so-profil-freigabe'), ['06', '01', '05'], 'Für die Kinder', 'Unterstützung statt Diagnose. Und die Familie behält die Hoheit über die Daten.',
         'Nach Diagnosen wird nicht gefragt. Ohne Häkchen sieht die Übungsleitung nichts. Derya sieht, wer das Profil wann geöffnet hat, und kann die Freigabe jederzeit zurücknehmen.'),
        ('20:15', 'Mutter · Anna Brinkmann', 'Wer fährt mit zum Auental-Cup?',
         'Anna bietet drei Plätze an, Noah braucht einen Platz mit Kindersitz. Ein Tipp, und beide wissen Bescheid.',
         'so-mitfahren', ['10', '05'], 'Für die Familien', 'Jedes Kind kommt hin, auch ohne eigenes Auto in der Familie.',
         'Die Mitfahrbörse gehört zum Auswärtsturnier, samt Zusage, Kader und Treffpunkt. Adressen sehen nur die Beteiligten.'),
        ('20:30', 'Trainer · Jonas Brinkmann', 'Wie haben die anderen gespielt?',
         'Die Tabelle der Hallenkreisliga steht in VereinPerfekt, die eigene Mannschaft ist hervorgehoben. Die nächsten Spiele stehen gleich darunter.',
         'so-ergebnisse', ['11'], 'Für die Mannschaften', 'Ergebnisse von auswärts, ohne Suche auf fünf Websites.',
         'Jonas kopiert die Tabelle des Verbands und fügt sie ein; das Programm erkennt Plätze, Punkte und Spiele. Wo ein Anbieter eine offene Schnittstelle hat, geht es automatisch. Seiten, die das nicht erlauben, werden nicht ausgelesen.'),
    ]),
    ('Montag, 26. April', 'Krank, und die Halle steht unter Wasser', 'Um 7:40 Uhr ist klar: Die Sporthalle ist gesperrt, und die Übungsleiterin des Inklusionsteams hat Grippe.', [
        ('7:40', 'Geschäftsführung · Jonas Brinkmann', 'Ein Wasserschaden, ein Eintrag',
         'Jonas sperrt die Halle für eine Woche. Alle betroffenen Termine fallen aus, mit Grund. Das Inklusionsteam zieht auf den Kunstrasenplatz um.',
         'mo-training', ['07'], 'Für das Trainerteam', 'Einmal eintragen statt zwanzig Anrufe.',
         'Der Terminplan wird aus Regelterminen, Sperrungen und Ausnahmen berechnet. Beim Verlegen zeigt VereinPerfekt, ob der Platz frei und stufenlos erreichbar ist.'),
        ('7:45', 'Trainerin · Lena Kemper', 'Kannst du einspringen?',
         'Nina Rolfes ist krank und fragt Lena und Petra an. Auf Lenas Startseite steht die Anfrage ganz oben, mit Ort, Barrierefreiheit und Ninas Hinweisen.',
         ('mo-mitteilung', 'mo-vertretung'), ['07', '06'], 'Für die Übungsleitung', 'Krank sein dürfen, ohne dass das Training platzt.',
         'Wer zuerst zusagt, übernimmt; die anderen erfahren es. Mit Einwilligung kommt die Anfrage als Mitteilung aufs Handy.'),
        ('8:00', 'Geschäftsführung · Jonas Brinkmann', 'Zwei neue Anträge',
         'Lenis Antrag ist da, und der von Tobias Kröger. Der Hinweis zu den Hörgeräten steht gut sichtbar dabei. Annehmen legt das Mitglied an, ohne Abtippen.',
         'mo-antraege', ['02', '06'], 'Für die Geschäftsstelle', 'Aus dem Formular wird mit einem Klick ein Mitglied.',
         'Einwilligungen und Zustimmung der Eltern werden mit Zeitpunkt übernommen. Über die Aufnahme entscheidet immer ein Mensch.'),
        ('8:20', 'Geschäftsführung · Jonas Brinkmann', 'Familie Yilmaz zieht um',
         'Derya meldet die neue Adresse zum 15. Mai. Jonas trägt sie einmal ein, für den ganzen Haushalt. Bis dahin geht Post noch an die alte Anschrift.',
         'mo-umzug', ['02', '01'], 'Für die Geschäftsstelle', 'Einmal ändern, und jeder Brief kommt an.',
         'Jede Änderung hat ein Datum, ab dem sie gilt. Mit „Stand am“ lässt sich nachsehen, was an einem beliebigen Tag galt oder gelten wird. Abteilungswechsel, Kontaktdaten und Austritt funktionieren genauso.'),
        ('18:30', 'Trainer · Jonas Brinkmann', 'Training fällt aus: Wer weiß es schon?',
         'Eine Nachricht an die E-Jugend erreicht auch die Eltern. Der Lesestand zeigt, wen Jonas besser persönlich anspricht.',
         'mo-gelesen', ['04', '05'], 'Für die Kinder', 'Am Dienstag steht kein Kind vor verschlossener Halle.',
         'Bei Kindern genügt es, wenn ein Elternteil bestätigt. Fehlt eine Kontaktperson, sagt VereinPerfekt das offen, statt still nichts zu schicken.'),
        ('18:50', 'Mutter · Kerstin Overbeck', 'Dieselbe Nachricht am Handy',
         'Kerstin ist selbst kein Mitglied, aber Noahs Mutter. Sie liest die Nachricht und bestätigt mit einem Tipp.',
         'mo-nachricht', ['04', '05'], 'Für die Familien', 'Wichtiges geht nicht zwischen Geburtstagsgrüßen unter.',
         'Konten von Eltern hängen an der Familie, nicht an einer eigenen Mitgliedschaft. Nachrichten werden nach einer einstellbaren Frist gelöscht.'),
    ]),
    ('Dienstag, 27. April', 'Geldsachen und ein gutes Training', 'Vormittags Einzug und Beiträge, mittags eine schöne Überraschung auf dem Konto, abends Fußball auf dem Kunstrasen.', [
        ('10:30', 'Kasse · Bernd Albers', 'Der Buchungslauf',
         'Heute werden die nicht geleisteten Pflichtstunden eingezogen. Sechs Lastschriften, eine Datei für die Bank, ein Klick zum Verbuchen.',
         'di-einzug', ['03', '14'], 'Für die Kasse', 'Kein Abtippen von Kontonummern, kein Betrag geht verloren.',
         'Eingezogen wird nur, was vorher freigegeben wurde und wofür ein Mandat vorliegt. Die Datei hat das Format pain.008, das Banken im Online-Banking annehmen. Kontonummern sind auf dem Bildschirm verkürzt.'),
        ('11:00', 'Kasse · Bernd Albers, Vorstand · Ute Hoffmann', 'Vier Augen für die Beiträge',
         'Bernd legt den Beitragslauf vor, Ute gibt ihn frei. Vorher sieht sie jede Forderung und auch, für wen keine entsteht und warum.',
         'di-freigabe', ['03'], 'Für den Vorstand', 'Niemand verschickt allein Rechnungen an den ganzen Verein.',
         'Familienhöchstbetrag und Ermäßigungen rechnet das Programm nach der Beitragsordnung. Ändert sich nach dem Vorlegen etwas, muss neu vorgelegt werden. Gründe für Ermäßigungen sehen nur die Zuständigen.'),
        ('11:30', 'Mutter · Derya Yilmaz', 'Bezahlen mit der Banking-App',
         'Jeder Posten der Familie ist aufgeschlüsselt. Den QR-Code scannt die Banking-App, Betrag und Verwendungszweck stehen schon drin.',
         'di-beitrag', ['03', '04'], 'Für die Familien', 'Eine Rechnung für alle in der Familie, ohne Zahlendreher.',
         'Wer ein SEPA-Mandat erteilt hat, muss nichts tun. Auf der Seite steht auch: Passt der Betrag gerade nicht, bitte melden, das bleibt vertraulich.'),
        ('13:00', 'Kasse · Bernd Albers', 'Der Kontoauszug sortiert sich',
         'Bernd liest die Datei der Bank ein. Vier Zahlungen sind eindeutig zugeordnet, er bestätigt sie mit einem Klick.',
         'di-auszug', ['03'], 'Für die Kasse', 'Ehrenamt ist zu schade zum Abhaken von Listen.',
         'Eingelesen wird das Bankformat CAMT.053. Eindeutig heißt: Verwendungszweck und Betrag passen. Alles andere bleibt offen und wird von Hand entschieden.'),
        ('13:10', 'Kasse · Bernd Albers', '500 Euro für zwei Sporträder',
         'Die Tischlerei Holtkamp hat für das Inklusionsteam gespendet. Der Dankesbrief ist am selben Tag fertig.',
         'di-spende', ['21', '06'], 'Für die Spendenden', 'Ein Dank, der noch am selben Tag kommt, bleibt in Erinnerung.',
         'Der Verein merkt sich Zweck und ob die Firma genannt werden darf. Den Text der Zuwendungsbestätigung muss vor dem ersten Einsatz die Steuerberatung oder das Finanzamt prüfen; das steht auch im Programm.'),
        ('14:00', 'Kassenprüfung · Günter Bußmann', 'Prüfen am eigenen Schreibtisch',
         'Günter geht die Prüfliste durch, zieht zufällige Stichproben und hält fest, was fehlt: der Beleg für die Tontechnik der Weihnachtsfeier.',
         'di-pruefung', ['22'], 'Für die Mitglieder', 'Eine Prüfung, die man nachlesen kann. Das schafft Vertrauen.',
         'Günter darf alles ansehen und nichts ändern. Das Programm weist nur nach festen Regeln auf Auffälligkeiten hin. Bernd beantwortet die Rückfrage direkt dort.'),
        ('17:40', 'Vertretung · Lena Kemper', 'Das Training, als wäre Nina da',
         'Lena sieht heute, was Emir hilft, weil Derya das für Vertretungen freigegeben hat. Anwesend ist auch Tim, Emirs Begleitperson.',
         ('di-hinweise', 'di-anwesenheit'), ['06', '07', '05'], 'Für die Kinder', 'Emir muss sich nicht erklären. Er kann einfach Fußball spielen.',
         'Lena sieht die Hinweise nur am Tag des Termins, den sie leitet. Notfallangaben öffnet sie nur im Notfall. Begleitpersonen gehören dazu und stehen in der Liste.'),
        ('19:15', 'Trainerin · Lena Kemper', 'Wo steht die Ballmaschine?',
         'Lena scannt den Aufkleber am Gerät. Standort, Zubehör und der gemeldete Mangel stehen sofort da: Das Fangnetz hat ein Loch.',
         'di-inventar', ['16'], 'Für das Trainerteam', 'Nichts verschwindet im Geräteraum, und Kaputtes wird gemeldet.',
         'Das Inventar gilt für Ballmaschinen genauso wie für Instrumente, Noten und Schachbretter. Ausleihen haben ein Rückgabedatum und erinnern von selbst; bei Kindern unterschreiben die Eltern den Leihvertrag.'),
    ]),
    ('Mittwoch, 28. April', 'Feste planen', 'In einem Monat ist Sommerfest, im Juni der Sonnenwendlauf. Beides lebt davon, dass viele ein bisschen helfen.', [
        ('19:00', 'Mutter · Derya Yilmaz', 'Wobei kann ich helfen?',
         'Derya übernimmt den Aufbau. Bei jeder Schicht steht, was man wissen muss: Uhrzeit, Alter, Nachweise. Und: „Geht auch im Sitzen.“',
         'mi-schichten', ['14', '06'], 'Für alle, die helfen wollen', 'Jede und jeder findet eine Aufgabe, die passt.',
         'Altersgrenzen und Hygienebelehrung prüft VereinPerfekt beim Eintragen. Wer verhindert ist, sucht mit einem Tipp Ersatz und bleibt so lange eingetragen.'),
        ('19:10', 'Organisation · Anna Brinkmann', 'Vier Plätze sind noch frei',
         'Anna sieht, wo noch jemand fehlt und wem ein Nachweis fehlt, und fragt den Verein gezielt an.',
         'mi-plan', ['14'], 'Für das Organisationsteam', 'Lücken sind vier Wochen vorher sichtbar, nicht am Morgen des Festes.',
         'Geleistete Schichten können auf die Pflichtstunden zählen, wenn der Verein welche beschlossen hat.'),
        ('19:20', 'Organisation · Anna Brinkmann', 'Die Checkliste denkt mit',
         'Aus der Vorlage des letzten Jahres sind Aufgaben mit Fristen geworden. Überfälliges steht oben.',
         'mi-aufgaben', ['18', '14'], 'Für das Organisationsteam', 'Das Wissen bleibt im Verein, auch wenn das Team wechselt.',
         'Fristen sind als Tage vor dem Fest hinterlegt und rechnen sich beim Duplizieren neu aus. ⚑ Ob und wie ein Ausschank anzuzeigen ist, klärt der Verein mit der Gemeinde.'),
        ('19:30', 'Läufer · Hauke Evers', 'Gemeinsam zehn Kilometer',
         'Hauke meldet sich zum Sonnenwendlauf an, seine Begleitläuferin Maike gleich mit. Sie zahlt kein Startgeld. Die Barrierefreiheit steht auf der Seite.',
         ('mi-lauf', 'mi-startplatz'), ['23', '06'], 'Für alle, die laufen wollen', 'Mit Guide, im Rollstuhl oder walkend: Alle starten im selben Lauf.',
         'Anmelden geht ohne Konto, der persönliche Link genügt. Ob der Name in der Ergebnisliste steht, entscheidet jede Person selbst.'),
        ('19:40', 'Laufleitung · Jonas Brinkmann', 'Startnummern kommen von selbst',
         'Sobald das Startgeld da ist, vergibt VereinPerfekt die Nummer. Die Liste für die Zeitnahme ist ein Klick.',
         'mi-lauf-leitung', ['23', '03'], 'Für die Laufleitung', 'Keine Tabelle mehr, die drei Leute gleichzeitig pflegen.',
         'Wettbewerbe ohne Startgeld bekommen die Nummer sofort. Nach dem Lauf werden die Zeiten eingelesen, Urkunden druckt man selbst.'),
        ('20:00', 'Geschäftsführung · Jonas Brinkmann', 'Jetzt schon an Weihnachten denken',
         'Letztes Jahr war der Saal zu klein. Jonas lädt alle Mitglieder früh zur Weihnachtsfeier ein. Die ersten Antworten sind schon da, samt Begleitung und Wünschen fürs Essen.',
         'mi-weihnachtsfeier', ['14', '04'], 'Für alle', 'Wer kommt, wer bringt jemanden mit, was gibt es zu beachten: eine Liste.',
         'Eingeladen wird der ganze Verein oder eine Gruppe, per Mail oder aufs Handy, bei Kindern über die Eltern. Bemerkungen zu Essen und Unterstützung liest nur die Leitung der Veranstaltung.'),
        ('20:15', 'Oma zu Hause', 'Zwei Plätze nebeneinander, bitte',
         'Für das Konzert mit dem Musikverein wählt Emirs Oma ihre Plätze im Saalplan. Rollstuhlplätze samt Begleitplatz sind gekennzeichnet.',
         'mi-karten', ['15', '06'], 'Für die Gäste', 'Sitzplatz gewählt, bezahlt, Karte auf dem Handy.',
         'Das geht auch ohne den Plan: Das Programm schlägt gute Plätze vor. Am Einlass wird der QR-Code gescannt, auch ohne Netz. Reservieren und an der Abendkasse zahlen ist ebenfalls möglich. ⚑ Kassenrecht (TSE) klären'),
        ('20:30', 'Mutter · Anna Brinkmann', 'Das neue Heimtrikot',
         'Sammelbestellung bis zum 8. Mai, mit Name und Rückennummer. Mitglieder sehen gleich ihren Preis.',
         'mi-shop', ['25'], 'Für die Familien', 'Keine Bestellzettel mehr in der Sporttasche.',
         'Ab 20 Stück wird bestellt; kommt die Menge nicht zusammen, kostet es niemanden etwas. Bezahlt wird wie beim Beitrag, abgeholt an der Ausgabe.'),
    ]),
    ('Donnerstag, 29. April', 'Der Vorstand entscheidet', 'Mittags eine eilige Frage, abends eine geordnete Sitzung. Beides landet in derselben Sammlung.', [
        ('9:30', 'Kasse · Bernd Albers', 'Eine Lastschrift kommt zurück',
         'Elifs altes Konto gibt es nicht mehr. Bernd bucht die Rückgabe, die Forderung ist wieder offen, und eine freundliche Erinnerung mit neuer Frist ist unterwegs.',
         'do-ruecklaeufer', ['03'], 'Für Mitglied und Kasse', 'Ein Versehen bleibt ein Versehen. Kein Mahnschreiben, keine Suche.',
         'Das alte Mandat wird für den nächsten Einzug gesperrt, damit nicht noch einmal Gebühren anfallen. Bankkosten kann der Verein weitergeben, muss er aber nicht. Wer Hilfe beim Beitrag braucht, meldet sich vertraulich.'),
        ('12:30', 'Kasse · Bernd Albers', 'Schnell, aber richtig beschlossen',
         'Die Halle bleibt zu, der Verein braucht eine Ausweichhalle. Ute startet einen Umlaufbeschluss, Bernd stimmt in der Mittagspause ab.',
         'do-umlauf', ['12'], 'Für den Vorstand', 'Eilige Beschlüsse stehen mit allen Stimmen in der Sammlung, nicht im Chat.',
         'Im Umlauf müssen alle zustimmen; so ist es in diesem Verein eingestellt. Für eingetragene Vereine ist § 32 BGB maßgeblich, abweichend nur nach Satzung. ⚑ prüfen'),
        ('17:00', 'Geschäftsführung · Jonas Brinkmann', 'Eine Nadel für den Kassenwart',
         'Bernd hat sich die Verdienstnadel für seine Kassenführung verdient. Das Programm hat es bemerkt, bevor es jemand vergisst. Die Urkunde ist vorbereitet.',
         'do-ehrungen', ['17', '02'], 'Für die Ehrenamtlichen', 'Danke sagen, bevor jemand fragen muss.',
         'Welche Ehrung wann fällig ist, legt der Verein fest: nach Jahren der Mitgliedschaft oder in einem Amt. Auch die Meldung an die Verbände entsteht aus denselben Daten.'),
        ('17:30', 'Trainerin · Lena Kemper', 'Stunden abrechnen am Handy',
         'Aus Lenas geleiteten Trainings ist die Abrechnung entstanden. Sie sieht, was freigegeben ist und wie viel vom steuerfreien Betrag schon genutzt ist.',
         'do-abrechnung', ['19'], 'Für die Übungsleitung', 'Kein Stundenzettel, keine Zettelwirtschaft am Jahresende.',
         'Grundlage sind die Termine mit Anwesenheit. Vergütung von anderen Vereinen gibt Lena selbst an, damit der Freibetrag stimmt. ⚑ Beträge und Verträge einmal mit der Steuerberatung prüfen'),
        ('18:00', 'Vorstand · Ute Hoffmann', 'Versprochen ist versprochen',
         'Der Vertrag mit der Bäckerei Ährengold läuft im Juni aus. Ute sieht, welche Gegenleistungen noch offen sind, bevor sie zum Gespräch geht.',
         'do-sponsoren', ['24'], 'Für die Partner des Vereins', 'Wer hilft, bekommt, was vereinbart war.',
         'Logo auf Monitor und Aushang, Bande, Durchsage: Jede Gegenleistung lässt sich abhaken, und ein Bericht zeigt dem Partner, was er bekommen hat. ⚑ Steuerliche Einordnung prüfen'),
        ('20:00', 'Vorstand · Ute Hoffmann', 'Eine Sitzung, die pünktlich endet',
         'Tagesordnung, Abstimmung, Protokoll auf einer Seite. Die neue Ballmaschine ist beschlossen, die Wahl der Jugendleitung auf morgen vertagt.',
         'do-sitzung', ['12'], 'Für den Vorstand', 'Das Protokoll ist fertig, wenn die Sitzung zu Ende ist.',
         'Vertagte Punkte schlägt VereinPerfekt für die nächste Sitzung vor. Beschlüsse gehen mit Wortlaut in die Sammlung.'),
        ('21:15', 'Mitglied · Anna Brinkmann', 'Nachlesen, was gilt',
         'Beschlüsse des Vorstands sind für alle Mitglieder sichtbar, wenn sie nicht vertraulich sind. Die Satzung zeigt, was sich zwischen zwei Fassungen geändert hat.',
         ('do-beschluesse', 'do-satzung'), ['13'], 'Für die Mitglieder', 'Offenheit ist die Voreinstellung.',
         'Personen und Verträge bleiben vertraulich, der Grund steht beim Beschluss. Gelöscht wird nichts: Aufgehobene Beschlüsse bleiben mit Verweis auf den Nachfolger lesbar.'),
    ]),
    ('Freitag, 30. April', 'Jahreshauptversammlung', 'Der Saal ist voll, einige sind zugeschaltet. Heute entscheiden alle: Bekommt die Jugend Sitz und Stimme im Vorstand?', [
        ('19:15', 'Vorstand · Ute Hoffmann', 'Einlass ohne Schlange',
         'Der QR-Code hängt an der Tür. Ute sieht laufend, wie viele Stimmen im Saal sind und ob die Versammlung beschlussfähig ist.',
         'fr-einlass', ['12'], 'Für den Vorstand', 'Die Anwesenheitsliste schreibt sich selbst.',
         'Wer kein Handy dabei hat, wird am Tisch eingetragen. Online kann teilnehmen, wer dafür angemeldet ist. Stimmrecht und Vollmachten folgen den Regeln des Vereins.'),
        ('19:20', 'Mitglied · Anna Brinkmann', 'Ich bin da',
         'Code scannen, „Ich bin da“ tippen, Platz nehmen. Die Tagesordnung ist gleich mit auf dem Handy.',
         'fr-check-in', ['12', '04'], 'Für die Mitglieder', 'In zehn Sekunden angemeldet.',
         'Die Anmeldung im Saal verlangt den Code aus dem Raum. Derya ist heute online dabei.'),
        ('20:10', 'Mitglied · Anna Brinkmann', 'Geheim abstimmen, im Sitzen',
         '§ 12 der Satzung: Die Jugend erhält Sitz und Stimme im Vorstand. Alle stimmen gleichzeitig ab, große Knöpfe, ein Satz Erklärung.',
         'fr-stimme', ['12', '13'], 'Für die Mitglieder', 'Auch leise Stimmen zählen. Und niemand muss die Hand heben.',
         'Bei Annas Namen steht nur, dass sie einen Stimmzettel bekommen hat. Die Stimme kommt ohne Anmeldung an, und der Prüfcode zeigt nach dem Ende, dass sie mitgezählt wurde. Ganz ausschließen lässt sich eine Zuordnung nicht: Wer den Server betreibt und dabei mitliest, könnte sie an Uhrzeit und Internetadresse erkennen. Wer lieber auf Papier oder per Handzeichen abstimmen lässt, trägt die Zahlen ein.'),
        ('20:40', 'Vorstand · Ute Hoffmann', 'Neun zu eins',
         'Die nötigen zwei Drittel sind erreicht, die Änderung ist angenommen. Das Protokoll ist fertig, die Beschlüsse stehen in der Sammlung.',
         'fr-ergebnis', ['12', '13'], 'Für die Jugend', 'Ab jetzt reden die Jüngsten mit.',
         'Ob die Mehrheit reicht, rechnet VereinPerfekt nach der Satzung. Wirksam wird die Änderung erst mit der Eintragung im Vereinsregister (§ 71 BGB); erst dann setzt der Verein die neue Fassung in Kraft.'),
        ('21:00', 'Mutter · Derya Yilmaz', 'Und nächste Woche?',
         'Derya schaut noch einmal aufs Handy. Dienstag ist wieder Training in der Halle. Emir ist dabei.',
         'fr-heute', ['04', '06'], 'Für die Kinder', 'Nach einer turbulenten Woche geht es einfach weiter.',
         'Guter Moment für eine Pause und Fragen aus dem Publikum.'),
    ]),
]


def bauen():
    folien = [{
        'id': 'titel', 'hintergrund': 'dunkel', 'logo': 'bilder/logo.png', 'eyebrow': 'VereinPerfekt im Alltag', 'h1': TITEL.replace('SC26 ', 'SC26\u00a0'),
        'lead': 'Im Verein beginnt die Woche am Samstag. VereinPerfekt hält den Rücken frei für das, worum es geht: zusammen etwas erleben.',
        'fuss': 'SC26 Greven ist ein erfundener Verein · echte Bildschirmfotos, erfundene Personen', 'fuss_rechts': '[Datum · Vortragende/r]',
        'notiz': 'Wir begleiten den SC26 Greven durch eine Woche. Alle Bilder sind echte Bildschirmfotos der laufenden Anwendung; Verein, Personen und Inhalte sind erfunden. '
                 'Jedes Kapitel ist ein Tag, man kann Tage überspringen.'}]
    folien.append({'id': 'figuren', 'hintergrund': 'hell', 'eyebrow': 'Die Hauptpersonen', 'h2': 'Wer in dieser Woche mitspielt', 'fuss': FUSS,
                   'karten': [{'marke': 'Vorstand', 'titel': 'Ute Hoffmann, Bernd Albers', 'text': 'Vorsitz und Kasse. Günter Bußmann prüft die Kasse.'},
                              {'marke': 'Training', 'titel': 'Jonas Brinkmann, Lena Kemper, Nina Rolfes', 'text': 'Jonas ist Geschäftsführer, Trainer und Vater. Nina leitet das Inklusionsteam.'},
                              {'marke': 'Familien', 'titel': 'Anna Brinkmann, Derya Yilmaz, Kerstin Overbeck', 'text': 'Mütter von Mats, Emir und Noah'},
                              {'marke': 'Mittendrin', 'titel': 'Emir, Tim und Leni', 'text': 'Emir spielt im Inklusionsteam, Tim begleitet ihn. Leni kommt neu dazu.'}],
                   'lead': 'Alle Personen und Vereine sind erfunden.',
                   'notiz': 'Die Figuren tauchen immer wieder auf; ein Ereignis zieht das nächste nach sich.'})
    zuordnung = {}
    drehbuch = [f'# Drehbuch „{TITEL}“', '',
                'Echte Bildschirmfotos der laufenden Anwendung mit den Demodaten des erfundenen SC26 Greven. Die Ereignisse entstehen über die echten Dienste',
                '(`src/VereinPerfekt.Web/Startdaten/Vereinswoche.cs`), die Fotos mit `werkzeuge/app-bilder.mjs` nach `aufnahmen.json`. Diese Datei und `folien.json` erzeugt `szenen.py`.', '']
    for tag, titel, lead, szenen in TAGE:
        folien.append({'id': 'kapitel-' + tag.split(',')[0].lower().replace(' ', '-'), 'hintergrund': 'tief', 'eyebrow': tag, 'kapitel': titel, 'lead': lead, 'szenen': [s[2] for s in szenen],
                       'fuss': FUSS, 'notiz': f'{lead} Zum Überspringen bis zum nächsten Kapiteltrenner weiterklicken.'})
        drehbuch += [f'## {tag}: {titel}', '', lead, '', '| Zeit | Wer | Szene | Module | Bild |', '| --- | --- | --- | --- | --- |']
        for zeit, wer, h2, text, bild, module, marke, satz, notiz in szenen:
            bilder = (bild,) if isinstance(bild, str) else bild
            kurz = tag.split(',')[0]
            folie = {'id': bilder[0], 'hintergrund': 'hell', 'eyebrow': f'{zeit if kurz.startswith("Vor") else kurz + " " + zeit} · {wer}', 'h2': h2, 'text': text,
                     'bild': f'bilder/{bilder[0]}.jpg', 'module': module, 'gewinn': {'marke': marke, 'satz': satz}, 'fuss': FUSS, 'notiz': notiz}
            if len(bilder) > 1:
                folie['bild2'] = f'bilder/{bilder[1]}.jpg'
            folien.append(folie)
            for m in module:
                zuordnung.setdefault(m, []).append(len(folien))
            drehbuch.append(f'| {zeit} | {wer} | {h2} | {", ".join(module)} | {", ".join(f"`{b}.jpg`" for b in bilder)} |')
        drehbuch.append('')
        for s in szenen:
            drehbuch += [f'**{s[2]}.** {s[3]}', '', f'- {s[6]}: {s[7]}', f'- Sprechernotiz: {s[8]}', '']
    folien.append({'id': 'ausblick', 'hintergrund': 'minze', 'eyebrow': 'Ehrlich gesagt', 'h2': 'Was vor dem echten Einsatz noch fehlt', 'fuss': FUSS,
                   'karten': [{'marke': f'Offen {nr}', 'titel': name, 'text': t} for nr, (name, t) in enumerate(OFFEN, 1)],
                   'lead': 'Alle 26 Module haben einen Bildschirm. Als Nächstes kommt das Notenarchiv für Musikvereine.',
                   'notiz': 'Alles Gezeigte läuft, aber mit erfundenen Daten. Bezahlen, Lastschrift und Recht brauchen vor dem ersten echten Verein eine Probe mit echten Partnern.'})
    folien.append({'id': 'uebersicht', 'hintergrund': 'hell', 'eyebrow': 'Zum Nachschlagen', 'h2': 'Welche Folie zeigt welches Modul', 'fuss': FUSS,
                   'zuordnung': zuordnung, 'notiz': 'Für Rückfragen: direkt zur passenden Folie springen.'})
    folien.append({'id': 'schluss', 'hintergrund': 'tief', 'eyebrow': 'Eine Woche, ein Verein', 'fuss': FUSS,
                   'aussage': [{'text': 'Ein Verein ist, was Menschen füreinander tun. '}, {'text': 'Den Rest übernimmt VereinPerfekt.', 'gelb': True}],
                   'pillen': ['Alle können mitmachen', 'Einmal eintragen genügt', 'Menschen entscheiden, das Programm rechnet', 'Offene Software, selbst betrieben'],
                   'notiz': 'Zusammenfassung: Jedes Ereignis der Woche hat das nächste ausgelöst, ohne doppelte Eingaben. Und niemand musste um eine Sonderbehandlung bitten.'})
    for f in folien:
        for b in ('bild', 'bild2', 'logo'):
            if b in f and not (ORDNER / f[b]).exists():
                print('Bild fehlt:', f[b])
    for name, inhalt in (('folien.json', json.dumps({'titel': TITEL, 'folien': folien}, ensure_ascii=False, indent=1) + '\n'),
                         ('drehbuch.md', '\n'.join(drehbuch + ['## Vor dem echten Einsatz', ''] + [f'- {n}: {t}' for n, t in OFFEN] + ['']))):
        (ORDNER / name).write_text(inhalt, encoding='utf-8', newline='\n')
    fehlend = sorted(set(f'{i:02d}' for i in range(1, 27)) - set(zuordnung))
    print(f'{len(folien)} Folien; Module ohne Folie: {fehlend or "keine"}')


if __name__ == '__main__':
    bauen()

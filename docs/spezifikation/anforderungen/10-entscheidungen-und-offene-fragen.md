# Entscheidungen und offene Fragen

| Thema | Frage | Stand |
| --- | --- | --- |
| Projekt-Repository | Wo liegt VereinPerfekt? | **Entschieden (Klaus, 19.12.2026):** `klaus-liebler/vereinperfekt`, Ideen aus webkern, SchulPerfekt, VhsPerfekt und FraktionPerfekt übernehmen |
| Technik | Stack der Familie übernehmen? | **Übernommen (Vorschlag, folgt dem Auftrag):** .NET 11, Blazor Server + Radzen, EF Core + PostgreSQL 17, Quartz.NET, Serilog, webkern als Submodul |
| Inklusion | Welchen Stellenwert hat Inklusion? | **Entschieden (Klaus, 19.12.2026):** Kinder mit besonderen Bedürfnissen und Inklusion ausdrücklich im Blick → eigenes Modul 6 und Querschnitt Q-21 ff. |
| Zusatzmodule | Welche Module kommen über das Startziel hinaus dazu? | **Entschieden (Klaus, 19.12.2026):** Fundbüro (Modul 20), Entgeltabrechnung für Trainer (Modul 19), Spendenverwaltung mit Bescheinigung und Dankesbrief (Modul 21), Kassenprüfungs-Unterstützung (Modul 22) |
| Lizenz | EUPL-1.2 wie die Geschwister? | **Entschieden (Klaus, 19.12.2026):** EUPL-1.2 |
| Pilot | Mit welchem Verein beginnen? | Vorschlag SC09 Greven – ⚑ Entscheidung Klaus |
| Demodaten | Erfundene Vereine statt echter? | Erfunden (Regel aus SchulPerfekt/VhsPerfekt, öffentliches Repository); **Demo-Sportverein heißt SC26 Greven (Klaus, 19.12.2026)** |
| Git-Arbeitsweise | Direkt auf `main`? Pushen nur nach Freigabe? | Wie in SchulPerfekt: direkt auf `main`, keine Feature-Branches; Erstanlage am 19.12.2026 gepusht, weil der Auftrag das leere Repository befüllen sollte |
| Datenbank | Migrationen oder `EnsureCreated`? | Entwicklungsphase wie VhsPerfekt ohne Migrationen; vor erstem Produktivbetrieb EF-Migrationen |
| Partei | Mitgliederdaten der Partei führen oder nur abgleichen? | offen, ⚑ Schnittstelle und Datenschutz der Partei prüfen |
| Kasse | Braucht die Abendkasse eine TSE (KassenSichV)? | offen, ⚑ steuerlich prüfen (Zweckbetrieb, offene Ladenkasse) |
| Fremdergebnisse | Welche Quellen erlauben Abruf? | offen, ⚑ je Quelle Nutzungsbedingungen prüfen, offizielle APIs bevorzugen |
| Zahlungsanbieter | Nur PayPal oder auch weitere? | PayPal zuerst (Auftrag), Adapter offen für weitere |
| Familienmodell und Rollen | Familien wie in SchulPerfekt? Mehrere Rollen je Person? | **Entschieden (Klaus, 19.12.2026):** Familienmodell aus SchulPerfekt FK-02 übernehmen; eine Person hat beliebig viele Rollen parallel (Mitglied, Trainer/in, Elternteil, Funktionär/in) – FA-209, FA-210 |
| Veranstaltungsmodell | Wie hängen Turnier, Lauf, Konzert, Vorstellung zusammen? Wiederkehrende Veranstaltungen? | **Entschieden (Klaus, 19.12.2026):** Rahmen mit Ebenen Organisation, Helfer, Catering, Finanzen und art-abhängiger Programmebene; Vorlagen bzw. „Duplizieren ohne Live-Daten“ (FA-1404 bis FA-1407). **Ergänzt (Klaus, 20.12.2026):** Veranstaltung ist der Rahmen, Versammlung ein Programmpunkt darin; eine Veranstaltung hat einen oder mehrere Programmpunkte (z. B. Hauptversammlung mit Ehrungen und Geselligem), das Formale (Frist, Quorum, Protokoll) hängt nur am Versammlungsteil (FA-1408, FA-1207, UC-1408) |
| Website-Einbindung und Shop | Wie kommen Mitgliedsantrag und Verkauf auf die Vereinswebsite? | **Entschieden (Klaus, 19.12.2026):** Mitgliedsantrag einbettbar in übliche Websysteme wie bei VhsPerfekt (FA-211); Shop für Fanartikel und Karten als Modul 25 mit gemeinsamem Warenkorb. Reihenfolge (Klaus, 19.12.2026): **zuerst TYPO3-Extension**, danach WordPress, iframe für Baukästen und die übrigen |
| Hallenregie | Soll VereinPerfekt Musik und Jingles bei Sportveranstaltungen steuern? | **Aufgenommen (Wunsch Klaus, 19.12.2026):** Modul 26, Mischpult im Browser, gekoppelt an Live-Erfassung und Monitor. Offen: ⚑ GEMA-Meldung bzw. LSB-Pauschalvertrag je Zielverein |
| Abgleich Webling | Welche Webling-Funktionen fehlen? (Klaus, 19.12.2026, Menü-Screenshot) | **Abgeglichen 19.12.2026:** schon spezifiziert waren Mitglieder/Gruppenbaum (Modul 2), Buchhaltung (3), Kalender (4, 7), Präsenzlisten (7), Material (16), Dokumente (18), Geburtstage und Jubiläen (17), Import (FA-207), globale Suche (Q-05, jetzt mit Datenquellen präzisiert). Neu aufgenommen: Listenansichten und gespeicherte Suchen (FA-213), eigene Merkmale (FA-214), Organigramm (FA-215), Letzte Änderungen (FA-216), Drucken/Etiketten/Serienbrief (FA-217), Formulare und Umfragen (FA-408). |

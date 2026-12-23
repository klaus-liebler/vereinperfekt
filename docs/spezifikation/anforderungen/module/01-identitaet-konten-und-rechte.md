# Modul 1 – Identität, Konten und Rechte

Modul 1 der [Anforderungen](../README.md). Anwendungsfälle (UC-1nn) und funktionale Anforderungen (FA-1nn).

## Anwendungsfälle

Jeder Anwendungsfall nennt den Folgeschritt, den das System danach anbietet.

| ID | Anwendungsfall | Hauptakteur | Angebotener Folgeschritt | Phase |
| --- | --- | --- | --- | --- |
| UC-101 | Mitglied erhält nach Aufnahme automatisch einen Zugangslink und richtet Passkey oder Passwort ein | System | App installieren (PWA) | 0 |
| UC-102 | Erziehungsberechtigte registrieren sich einmal und sehen alle ihre Kinder, auch in mehreren Abteilungen | Eltern | Benachrichtigungen wählen | 0 |
| UC-103 | Vorstand vergibt eine Rolle befristet für einen Bereich (Turnierleitung Pfingstturnier, Abteilungsleitung Tennis) | Vorstand | betroffene Person informieren | 0 |
| UC-104 | Helfer am Turniertag erfassen Ergebnisse mit einem Einmal-Link für ein Feld, ohne Konto | Turnierleitung | QR-Code für das Feld drucken | 1 |
| UC-105 | Konto bei Austritt sperren, Daten nach Aufbewahrungsfrist löschen | System | Löschprotokoll prüfen | 1 |

## Funktionale Anforderungen

| ID | Anforderung | Prio | Phase |
| --- | --- | --- | --- |
| FA-101 | Anmeldung mit dem Baustein `CorePerfect.Sicherheit`: Passkey, Passwort + TOTP, Zugangslink, optional SAML/OIDC; zweiter Faktor Pflicht für Vorstand, Geschäftsführung, Kasse, Systemverwaltung, Inklusions- und Kinderschutzbeauftragte. Umgesetzt in I1: Zugang je Person (Kennung), aktiv nur mit Rolle im Verein (Mitgliedschaft, Funktion oder Sorge für ein Mitglied), Klick-Anmeldung nur in der Entwicklung | Muss | 0 |
| FA-102 | Rollen sind Rolle × Bereich (Verein, Abteilung, Gruppe, Veranstaltung, Turnier) mit Gültigkeit von/bis, bitemporal historisiert | Muss | 0 |
| FA-103 | Familienkonto: ein Konto verwaltet mehrere Personen (Kinder, betreute Erwachsene) mit je eigenem Recht (Sorgerecht, Vollmacht, Assistenz) | Muss | 0 |
| FA-104 | Zweckgebundene Einmal-Links mit Ablauf (Ergebniserfassung, Schichteintrag, Kassenplatz) ohne Zugriff auf Personendaten | Muss | 1 |
| FA-105 | Rechteprüfung im Dienst; Rollen-Rechte-Matrix wird aus dem Code erzeugt (coreperfect WK-607) | Muss | 0 |
| FA-106 | Befehlssuche und Tastenkürzel aus `CorePerfect.Oberflaeche`; jede Ansicht mit fester Nummer | Muss | 0 |

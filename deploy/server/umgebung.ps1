<#
.SYNOPSIS
    Eigene Werte (Mail, Vereinsadressen, Mitteilungen …) aus deploy\<server>.env auf den Server übertragen. Die Datei ist nicht im Repository.
    Übernommen werden nur ausgefüllte Zeilen; Platzhalter <bitte-eintragen>, die Datenbankverbindung und alles, was das Kit setzt, bleiben außen vor.
    Danach startet die Anwendung neu; antwortet sie nicht, gelten wieder die vorigen Werte. Ziel wie bei deploy.ps1.
.EXAMPLE
    .\deploy\server\umgebung.ps1                                   # deploy\<Name des Ziels>.env
.EXAMPLE
    .\deploy\server\umgebung.ps1 -Datei C:\privat\verein.env -Server admin@test.example.org
#>
param([string] $Datei = "", [string] $Server = "")
$ErrorActionPreference = "Stop"
trap { Write-Host ("✗ " + $_.Exception.Message) -ForegroundColor Red; exit 1 }

$konfig = @{}
$lokal = Join-Path $PSScriptRoot "konfiguration.lokal.env"
if (Test-Path $lokal) {
    [IO.File]::ReadAllLines($lokal, [Text.Encoding]::UTF8) | ForEach-Object { if ($_ -match '^\s*([A-Z_]+)="([^"]*)"') { $konfig[$Matches[1]] = $Matches[2] } }
}
$ziel = if ($Server) { $Server } else { $konfig["SERVER"] }
if (-not $ziel) { throw "Ziel fehlt: SERVER=`"admin@host`" in deploy\server\konfiguration.lokal.env eintragen oder -Server angeben." }
if ($ziel -notmatch '^([A-Za-z0-9._-]+@)?[A-Za-z0-9.-]+$') { throw "-Server: benutzer@host bzw. Name aus .ssh\config erwartet, nicht '$ziel'." }
if (-not $Datei) { $Datei = Join-Path $PSScriptRoot ("..\" + ($ziel -replace '^.*@', '') + ".env") }
if (-not (Test-Path $Datei)) { throw "$Datei fehlt. Vorlage: deploy\server\umgebung.beispiel." }

$ssh = @(); $optionen = @{ Schritt = "umgebung" }
if ($konfig["SSH_SCHLUESSEL"]) { $ssh = @("-i", (Join-Path $env:USERPROFILE ".ssh\$($konfig["SSH_SCHLUESSEL"])")) }
if ($Server) { $optionen["Server"] = $Server }

# erst leer mit engen Rechten anlegen, dann füllen: So kann auf dem Server zu keinem Zeitpunkt jemand anderes mitlesen
ssh @ssh $ziel "install -m 600 /dev/null vereinperfekt-umgebung.neu"
if ($LASTEXITCODE -ne 0) { throw "Keine Verbindung zu $ziel." }
scp @ssh $Datei "${ziel}:vereinperfekt-umgebung.neu"
if ($LASTEXITCODE -ne 0) { throw "Hochladen fehlgeschlagen." }
& (Join-Path $PSScriptRoot "deploy.ps1") @optionen
if (-not $?) { exit 1 }

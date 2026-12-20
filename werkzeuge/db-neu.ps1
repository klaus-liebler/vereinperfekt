<#
.SYNOPSIS
  Legt die lokale Entwicklungsdatenbank von VereinPerfekt neu an (alle Daten darin sind danach weg) und startet die Anwendung.
.DESCRIPTION
  Startet bei Bedarf PostgreSQL im Docker-Container (deploy/docker-compose.yml), löscht dort die Datenbank „vereinperfekt“ und startet die
  Anwendung; sie legt Schema und Demodaten beim Start an. Schlüsseldateien (src/VereinPerfekt.Web/data/schluessel) bleiben unverändert.
.PARAMETER NurLeeren
  Nur löschen, die Anwendung nicht starten (z. B. vor einem Start aus Visual Studio).
#>
param([switch]$NurLeeren)

$ErrorActionPreference = 'Stop'
$wurzel = Split-Path $PSScriptRoot -Parent
$compose = Join-Path $wurzel 'deploy\docker-compose.yml'

if (-not (Get-Command docker -ErrorAction SilentlyContinue)) { throw 'Docker fehlt. Bitte Docker Desktop installieren und starten.' }
docker compose -f $compose up -d --wait
if ($LASTEXITCODE -ne 0) { throw 'PostgreSQL startet nicht. Läuft Docker Desktop, und ist der Port 5432 frei?' }

# WITH (FORCE) trennt auch eine noch laufende Anwendung; die muss danach neu gestartet werden.
docker compose -f $compose exec -T db psql -q -U vereinperfekt -d postgres -c 'DROP DATABASE IF EXISTS vereinperfekt WITH (FORCE)'
if ($LASTEXITCODE -ne 0) { throw 'Die Datenbank ließ sich nicht löschen.' }
Write-Host 'Datenbank gelöscht. Beim nächsten Start entstehen Schema und Demodaten neu.'

if (-not $NurLeeren) {
    dotnet run --project (Join-Path $wurzel 'src\VereinPerfekt.Web') --launch-profile http
}

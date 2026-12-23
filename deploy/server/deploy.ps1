<#
.SYNOPSIS
    Ausrollen auf einen Linux-Server mit dem Deploy-Kit aus coreperfect (extern/coreperfect/deploy/server). Alle Optionen und Beispiele:
    Get-Help .\extern\coreperfect\deploy\server\deploy.ps1 -Detailed bzw. extern/coreperfect/deploy/server/README.md.
    In diesem Ordner liegt nur, was die Anwendung ausmacht (konfiguration.env, umgebung.kit, umgebung.beispiel, nginx/locations.conf …).
.EXAMPLE
    .\deploy\server\deploy.ps1 -NurPruefen     # Ziel: SERVER="admin@host" in deploy\server\konfiguration.lokal.env (nicht im Repository)
.EXAMPLE
    .\deploy\server\deploy.ps1 -Server admin@test.example.org -NurPruefen     # einmalig ein anderes Ziel
#>
$kit = Join-Path $PSScriptRoot "..\..\extern\coreperfect\deploy\server\deploy.ps1"
if (-not (Test-Path $kit)) {
    Write-Host "✗ Deploy-Kit fehlt (Submodul extern/coreperfect) – erst: git submodule update --init --recursive" -ForegroundColor Red
    exit 1
}
try {
    & $kit -Anwendung $PSScriptRoot @args
} catch {
    # z. B. unbekannte Option oder ungültiger Wert: klare Meldung statt PowerShell-Fehlerblock
    Write-Host ("✗ " + $_.Exception.Message) -ForegroundColor Red
    exit 1
}
if (-not $?) { exit 1 }

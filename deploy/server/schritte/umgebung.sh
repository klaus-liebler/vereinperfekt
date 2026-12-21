#!/usr/bin/env bash
# Werte aus deploy/<server>.env in /etc/vereinperfekt/vereinperfekt.env übernehmen (Aufruf über deploy\server\umgebung.ps1, die Datei liegt
# dann im Heimatordner des SSH-Benutzers und wird hier gelöscht). Jede genannte Zeile ersetzt die vorhandene, alles Übrige bleibt.
# Ausgegeben werden nur die Namen, nie die Werte.
source "$(dirname "$0")/gemeinsam.sh"
als_root

QUELLE="$(getent passwd "${SUDO_USER:-root}" | cut -d: -f6)/$DIENST-umgebung.neu"
[[ -f "$QUELLE" ]] || fehler "$QUELLE fehlt – bitte über deploy\\server\\umgebung.ps1 aufrufen. Nichts geändert."
trap 'rm -f "$QUELLE"' EXIT
[[ -f "$UMGEBUNG" ]] || fehler "$UMGEBUNG fehlt – erst ausrollen (deploy.ps1). Nichts geändert."
! grep -qE "$VERBOTEN_MUSTER" "$QUELLE" || fehler "Verbotener Schalter in den Werten: $(grep -oE "$VERBOTEN_MUSTER" "$QUELLE" | head -1). Nichts geändert."

NEU=$(mktemp); chmod 0600 "$NEU"; cp "$UMGEBUNG" "$NEU"
geaendert=0
while IFS= read -r zeile || [[ -n "$zeile" ]]; do
    zeile="${zeile%$'\r'}"
    [[ "$zeile" =~ ^([A-Za-z][A-Za-z0-9_]*)=(.*)$ ]] || continue
    name="${BASH_REMATCH[1]}"; wert="${BASH_REMATCH[2]}"
    if [[ "$name" == ConnectionStrings__* || "$name" == ASPNETCORE_* ]] || grep -qE "^((nativ|docker):)?$name=" "$KIT/umgebung.kit"; then
        info "übersprungen: $name (setzt das Kit)"; continue
    fi
    if [[ -z "$wert" || "$wert" == *"<bitte-eintragen>"* ]]; then warn "übersprungen: $name (noch kein Wert)"; continue; fi
    if grep -qxF "$zeile" "$NEU"; then continue; fi
    sed -i "/^[[:space:]]*$name=/d" "$NEU"
    printf '%s\n' "$zeile" >> "$NEU"
    ok "gesetzt: $name"; geaendert=1
done < "$QUELLE"

if (( ! geaendert )); then rm -f "$NEU"; ok "$UMGEBUNG ist schon auf diesem Stand"; exit 0; fi
sichern "$UMGEBUNG"
install -o root -g "$DIENST" -m 0640 "$NEU" "$UMGEBUNG"; rm -f "$NEU"
if [[ "$MODUS" == docker ]]; then ok "Übernommen. Jetzt neu starten: deploy.ps1 -Neustart"; exit 0; fi
if systemctl is-active --quiet "$DIENST"; then
    systemctl restart "$DIENST"
    if gesund 90; then ok "$SYSTEM läuft mit den neuen Werten"; exit 0; fi
    journalctl -u "$DIENST" -n 30 --no-pager | sed 's/^/   /'
    install -o root -g "$DIENST" -m 0640 "$SICHERUNG$UMGEBUNG" "$UMGEBUNG"; systemctl restart "$DIENST"
    gesund 90 || fehler "$SYSTEM antwortet auch mit den vorigen Werten nicht."
    fehler "Mit den neuen Werten startet $SYSTEM nicht (Meldung oben); die vorigen gelten wieder."
fi
ok "Übernommen; $DIENST läuft gerade nicht."

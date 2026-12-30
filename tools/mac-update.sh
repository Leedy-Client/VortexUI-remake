#!/bin/bash
# Prüft auf einem echten Mac, ob VortexUI sich selbst aktualisiert. Aufruf in mac.yml: bash tools/mac-update.sh <Intel|Apple-Chip> <x64|arm64>
# Dafür entsteht eine ältere Fassung mit einem Schlüssel, den es nur für diesen Lauf gibt. Ihr erstes Update startet nicht, die alte Fassung muss
# also zurückkommen. Das zweite ist das Paket, das vorher in dist gebaut wurde.
set -euo pipefail
package="VortexUI-Mac-$1.zip" cpu=$2
app="$HOME/Applications/VortexUI.app" data="$HOME/Library/Application Support/VortexUI"
log="$data/logs/vortexui.log" work=$(mktemp -d)
mkdir -p ergebnis "$work"/{neu,alt,kaputt}
trap 'cp "$log" ergebnis/update.log 2>/dev/null || true' EXIT

fehler() { echo "FEHLT: $1"; cat "$log" || true; ls -la "$HOME/Applications" "$data/updates" || true; exit 1; }
warte() { for ((i = 0; i < $2; i++)); do if grep -qF "$1" "$log" 2>/dev/null; then return; fi; sleep 1; done; fehler "$1"; }
starte() { open -n "$app" --args --activate; }
beende() { pkill -x VortexUI || true; while pgrep -x VortexUI > /dev/null; do sleep 0.2; done; }
version() { plutil -extract CFBundleShortVersionString raw "$1/Contents/Info.plist"; }
liste() { dotnet run --project tools/ReleaseGen -c Release -- add "$work/liste-$1" "$work/privat.pem" "$work/oeffentlich.pem" "$2" "$1" "$3"; }
# Ohne Eingaben installiert VortexUI sofort. Hält es den Mac für benutzt, beim nächsten Start.
installiere() { warte "Update $1 geladen und geprüft" "$2"; sleep 3; if grep -qF "Update $1 wartet" "$log"; then beende; starte; fi; }

beende
new=$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' Directory.Build.props)
old=$(python3 -c "import json; print(json.load(open('src/VortexUI.App/versionen.json', encoding='utf-8-sig'))[1]['Version'])")
mv "dist/$package" "$work/neu/"
dotnet run --project tools/ReleaseGen -c Release -- key "$work/privat.pem" "$work/oeffentlich.pem"

cp "$work/oeffentlich.pem" src/VortexUI.App/update-schluessel.pem
sed -i '' "s:<Version>$new</Version>:<Version>$old</Version>:" Directory.Build.props
pwsh ./build.ps1 -Mac "$cpu" -SkipTests
mv "dist/$package" "$work/alt/"
git checkout -- src/VortexUI.App/update-schluessel.pem Directory.Build.props
cp "$work/neu/$package" dist/

ditto -x -k "$work/neu/$package" "$work/kaputt"
printf '#!/bin/sh\nexit 1\n' > "$work/kaputt/VortexUI.app/Contents/MacOS/VortexUI"
(cd "$work/kaputt" && zip -qry "$package" VortexUI.app)
echo '[{ "Version": "99.0.0", "Date": "2099-01-01", "Kind": "Fix", "Title": "Startet nicht", "Changes": [] }]' > "$work/kaputt.json"
liste 99.0.0 "$work/kaputt.json" "$work/kaputt/$package"
liste "$new" src/VortexUI.App/versionen.json "$work/neu/$package"

rm -rf "$app" "$data"
ditto -x -k "$work/alt/$package" "$HOME/Applications"
mkdir -p "$data"
echo '{ "Updates": { "AskBeforeInstall": false } }' > "$data/settings.json"
echo "{ \"Source\": \"$work/quelle\" }" > "$data/updates.json"
mv "$work/liste-99.0.0" "$work/quelle"
starte
installiere 99.0.0 90
mv "$work/quelle" "$work/zurueckgezogen"; mv "$work/liste-$new" "$work/quelle"
installiere "$new" 240
[ "$(grep -cF "VortexUI $old startet" "$log")" -ge 2 ] || fehler "Rückkehr zu $old"
grep -qF 99.0.0 "$data/updates.json" || fehler "99.0.0 als fehlgeschlagen vermerkt"
warte "Update von $old auf $new erfolgreich" 120
sleep 5
screencapture -x ergebnis/update.png || true
[ "$(version "$app")" = "$new" ] || fehler "$new in Info.plist"
[ "$(version "$data/updates/vorher/VortexUI.app")" = "$old" ] || fehler "$old als vorherige Version aufgehoben"
[ ! -e "$app.alt" ] || fehler "aufgeräumter Programme-Ordner"
codesign --verify --deep --strict "$app"
pgrep -x VortexUI > /dev/null || fehler "laufendes VortexUI $new"
! grep -F "[FEHLER]" "$log" || fehler "Protokoll ohne Fehler"
grep -E "startet|Update" "$log"
echo "Selbst-Update in Ordnung: 99.0.0 zurückgenommen, danach $old auf $new."

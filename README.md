# VortexUI-remake

Veränderte Fassung von [VortexUI](https://github.com/nomsko111-crypto/VortexUI) von nomsko111-crypto, einer Desktop-Umgebung für Windows 11 mit eigenem Desktop, eigener Taskleiste und eigenem Startmenü. Diese Fassung läuft auch auf dem Mac ab macOS 11 (Big Sur). Grundlage ist VortexUI 0.7.0, geändert ab dem 28.12.2026.

Fragen zu VortexUI-remake? Komm auf den Discord-Server Vortex-Tools: [discord.gg/vortextools](https://discord.gg/vortextools)

## Änderungen gegenüber dem Original

- Neue Oberfläche: neutrale Grautöne, einfarbige Akzentflächen, Einstellungen in Gruppen und durchgehend deutsch
- Dock mit Wellen- und Hüpfeffekt und eine obere Leiste, einzuschalten unter „Einstellungen → Taskleiste“
- Fassung für den Mac mit Desktop, Widgets, Startmenü, Dock und Widget-Builder
- Weltuhr, „Tage bis …“, Verlauf der Zwischenablage, Themes nach Tageszeit und aktive Ecken (nur Windows)
- Import der Daten einer Originalversion unter „Einstellungen → Updates“
- Fehlerbehebungen, aufgelistet in [versionen.json](src/VortexUI.App/versionen.json)
- Updates aus den Releases dieses Repositorys, signiert mit einem eigenen Schlüssel
- Öffentliche Nutzerzahlen auf [vortextools.de/zahlen](https://vortextools.de/zahlen). VortexUI fragt einmal, ob es dafür mitzählen darf, und sendet ohne Zustimmung nichts

## Installation

Im [neuesten Release](https://github.com/zqmv3/VortexUI-remake/releases/latest) liegen `VortexUI-<Version>.exe` (ohne Installation) und `VortexUI-<Version>.msi` (Installer). Beide haben kein Windows-Zertifikat, SmartScreen kann deshalb beim ersten Start warnen.

Offiziell ist zurzeit Version 0.9.3. [Version 0.9.4](https://github.com/zqmv3/VortexUI-remake/releases/tag/v0.9.4) ist eine Vorabversion. Neu ist darin die Frage nach den Nutzerzahlen, dazu kommen Fehlerbehebungen in der Update-Funktion. Installierte Versionen bieten sie nicht als Update an.

### Umstieg vom Original

Das Original sucht Updates nur im Repository seines Entwicklers und findet VortexUI-remake nicht von selbst. Wechseln kannst du so:

- **Original als einzelne EXE:** Lass es laufen und starte `VortexUI-<Version>.exe`. VortexUI fragt, ob es das Original an seinem Platz ersetzen soll.
- **Original mit dem Installer eingerichtet:** Starte `VortexUI-<Version>.msi`, der Installer ersetzt es.

Beide benutzen denselben Datenordner (`%APPDATA%\VortexUI`), Einstellungen, Widgets und Layouts bleiben also erhalten. Danach kommen Updates aus diesem Repository.

### Mac

`VortexUI-<Version>-Mac-Intel.zip` ist für Macs mit Intel-Prozessor, `VortexUI-<Version>-Mac-Apple-Chip.zip` für Macs mit M1 oder neuer.

1. ZIP öffnen und VortexUI in den Ordner „Programme“ ziehen.
2. Beim ersten Mal mit Rechtsklick auf VortexUI und „Öffnen“ starten. Das Programm ist nicht von Apple beglaubigt, ein Doppelklick wird deshalb abgelehnt. Ab macOS 15 steht die Freigabe unter „Systemeinstellungen → Datenschutz & Sicherheit → Dennoch öffnen“.
3. „VortexUI aktivieren“ legt den Desktop über den Schreibtisch und blendet das Dock von macOS aus. Beim Beenden ist alles wie vorher.

macOS fragt einmal nach, wenn VortexUI Spotify oder Apple Music steuern oder Ordner wie „Schreibtisch“ und „Downloads“ lesen will. Video- und Webhintergründe, App-Designs, Fensteranimationen und die Lautstärke einzelner Programme gibt es nur unter Windows.

Zum Entfernen „Beim Anmelden starten“ ausschalten, VortexUI beenden und in den Papierkorb legen. Einstellungen und Protokolle liegen in `~/Library/Application Support/VortexUI`.

## Bauen

Mit dem .NET SDK 10. Die Mac-Pakete entstehen auch unter Windows:

```powershell
.\build.ps1 -SingleFile
.\build.ps1 -Mac x64,arm64
```

`build.ps1` führt vorher die Tests aus. `tests/VortexUI.Mac.Tests` bedient die Mac-Oberfläche ohne sichtbare Fenster und läuft auf jedem System. Was nur macOS selbst beantworten kann, prüft der Ablauf [mac.yml](.github/workflows/mac.yml) auf den Macs von GitHub, darunter ein Selbst-Update.

## Neue Version veröffentlichen

1. Nummer in `Directory.Build.props` erhöhen und die Änderungen oben in `src/VortexUI.App/versionen.json` eintragen.
2. Bauen und signieren. Der Release-Ordner bleibt zwischen den Versionen erhalten, aus den alten EXE-Dateien darin entstehen die kleinen Teil-Updates:

   ```powershell
   .\build.ps1 -Release <Release-Ordner> -KeyFile <release-privat.pem>
   ```

3. Den Quellcode committen und pushen, dann auf GitHub einen Release `v<Version>` mit allen Dateien anlegen, die `build.ps1` am Ende nennt.

## Rechtliches

VortexUI: Copyright © 2026 nomsko111-crypto. Änderungen seit dem 28.12.2026: Copyright © 2026 zqmv3.

VortexUI-remake steht wie das Original unter der [GNU General Public License, Version 3](LICENSE). Du darfst es unter den Bedingungen dieser Lizenz weitergeben und verändern. Es gibt keine Gewährleistung, soweit das Gesetz das zulässt (Abschnitte 15 bis 17 der Lizenz).

Die fertige EXE enthält .NET, WPF und WebView2 von Microsoft. Deren Lizenzen stehen in [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt). Die Mac-Fassung enthält .NET, Avalonia, Skia, HarfBuzz, die Schrift Inter und Symbole aus den Fluent UI System Icons, die Lizenzen dazu stehen in [THIRD-PARTY-NOTICES-MAC.txt](THIRD-PARTY-NOTICES-MAC.txt).

- Nutzerzahlen: Wer zustimmt, meldet sich höchstens einmal am Tag bei vortextools.de. Es gilt die [Datenschutzerklärung von vortextools.de](https://vortextools.de/datenschutz).
- Wetterdaten: [Open-Meteo.com](https://open-meteo.com/), Lizenz [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/deed.de). Der kostenlose Zugang gilt nur für nicht kommerzielle Nutzung.
- YouTube-Videos als Hintergrund laufen über die YouTube API Services. Wer sie benutzt, stimmt den [Nutzungsbedingungen von YouTube](https://www.youtube.com/t/terms) zu. Es gilt die [Datenschutzerklärung von Google](https://policies.google.com/privacy).
- Website-Widgets und Internetvideos laufen in Microsoft WebView2 mit eingeschaltetem Microsoft Defender SmartScreen. Dieser Schutz überträgt Daten an Microsoft, siehe [Datenschutzerklärung von Microsoft](https://aka.ms/privacy).
- Windows, macOS, Discord, Steam, Spotify, YouTube und andere genannte Namen und Logos sind Marken ihrer Inhaber. VortexUI-remake gehört zu keinem dieser Unternehmen und wird von keinem unterstützt.

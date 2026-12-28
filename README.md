# VortexUI-remake

Veränderte Fassung von [VortexUI](https://github.com/nomsko111-crypto/VortexUI) von nomsko111-crypto, einer Desktop-Umgebung für Windows 11 mit eigenem Desktop, eigener Taskleiste und eigenem Startmenü. Grundlage ist VortexUI 0.7.0, geändert ab dem 28.12.2026.

## Änderungen gegenüber dem Original

- Neue Oberfläche: neutrale Grautöne, einfarbige Akzentflächen, Einstellungen in Gruppen und durchgehend deutsch
- Import der Daten einer Originalversion unter „Einstellungen → Updates“
- Fehlerbehebungen, aufgelistet in [versionen.json](src/VortexUI.App/versionen.json)
- Updates aus den Releases dieses Repositorys, signiert mit einem eigenen Schlüssel

## Installation

Im [neuesten Release](https://github.com/Leedy-Client/VortexUI-remake/releases/latest) liegen `VortexUI-<Version>.exe` (ohne Installation) und `VortexUI-<Version>.msi` (Installer). Beide haben kein Windows-Zertifikat, SmartScreen kann deshalb beim ersten Start warnen.

VortexUI-remake benutzt denselben Datenordner wie das Original (`%APPDATA%\VortexUI`) und läuft nicht gleichzeitig mit ihm. Der Installer ersetzt ein installiertes Original.

## Bauen

Mit dem .NET SDK 10:

```powershell
.\build.ps1 -SingleFile
```

## Neue Version veröffentlichen

1. Nummer in `Directory.Build.props` erhöhen und die Änderungen oben in `src/VortexUI.App/versionen.json` eintragen.
2. Bauen und signieren. Der Release-Ordner bleibt zwischen den Versionen erhalten, aus den alten EXE-Dateien darin entstehen die kleinen Teil-Updates:

   ```powershell
   .\build.ps1 -Release <Release-Ordner> -KeyFile <release-privat.pem>
   ```

3. Den Quellcode committen und pushen, dann auf GitHub einen Release `v<Version>` mit allen Dateien anlegen, die `build.ps1` am Ende nennt.

## Lizenz

GPLv3 wie das Original, siehe [LICENSE](LICENSE).

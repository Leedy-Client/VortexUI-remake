<#
  Baut VortexUI reproduzierbar: Tests, dann die startfertige EXE nach dist\VortexUI.
  Voraussetzung: .NET SDK 10. Beim ersten Lauf lädt NuGet Pakete von Microsoft (Windows-SDK-Projektion, Laufzeit, WebView2).

  .\build.ps1 -Installer           zusätzlich der Windows-Installer: dist\VortexUI Setup.msi
  .\build.ps1 -Release <Ordner> -KeyFile <privat.pem>
                                   EXE und Installer bauen, in den Release-Ordner legen und die Release-Liste signieren.
                                   Die Änderungen der Version stehen in src\VortexUI.App\versionen.json, die Nummer in Directory.Build.props.
  .\build.ps1 -UpdateSource <https-Adresse>
                                   andere Release-Quelle fest einbauen. Ohne Angabe gelten die Releases von VortexUI-remake auf GitHub.
  .\build.ps1 -DiscordClientId <Anwendungs-ID>
                                   Anwendungs-ID für das Discord-Widget fest einbauen. Sie ist öffentlich, ein Client Secret gehört nie hinein.
  .\build.ps1 -SingleFile          alles in einer einzigen Datei: dist\VortexUI.exe
  .\build.ps1                      eigenständige EXE mit Begleitdateien, .NET muss auf dem Zielrechner nicht installiert sein
  .\build.ps1 -FrameworkDependent  kleine EXE, benötigt die .NET 10 Desktop Runtime
  .\build.ps1 -SkipTests           ohne Tests
  .\build.ps1 -Mac x64,arm64       Programmpakete für den Mac ab macOS 11, Intel und Apple-Chips: dist\VortexUI-Mac-Intel.zip, dist\VortexUI-Mac-Apple-Chip.zip.
                                   Geht auch unter macOS mit PowerShell 7. -Release baut sie von selbst mit.
#>
param([switch]$Installer, [switch]$SingleFile, [switch]$FrameworkDependent, [switch]$SkipTests, [ValidateSet('x64', 'arm64')][string[]]$Mac, [string]$Release, [string]$KeyFile, [string]$DiscordClientId, [string]$UpdateSource = 'https://github.com/Leedy-Client/VortexUI-remake/releases/latest/download/')

$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$dist = Join-Path $root 'dist\VortexUI'
$self = if ($FrameworkDependent) { 'false' } else { 'true' }

# Angaben der Form -p:Name=Wert immer in Anführungszeichen, PowerShell 7 zerlegt sie sonst beim Doppelpunkt.
function Invoke-Dotnet {
    & dotnet @args
    if ($LASTEXITCODE -ne 0) { throw "dotnet $($args[0]) ist fehlgeschlagen (Code $LASTEXITCODE)." }
}

if ($Release) {
    if (-not $KeyFile -or -not (Test-Path $KeyFile)) { throw 'Zum Signieren fehlt der private Schlüssel: -KeyFile <Pfad zu release-privat.pem>' }
    $Installer = $true
    $Mac = 'x64', 'arm64'
}
$version = ([xml](Get-Content (Join-Path $root 'Directory.Build.props') -Raw)).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
if ($UpdateSource -and $UpdateSource -notmatch '^https://') { throw 'Die Release-Quelle muss mit https:// beginnen.' }

if ($DiscordClientId -and $DiscordClientId -notmatch '^\d{17,20}$') { throw 'Die Discord-Anwendungs-ID besteht aus 17 bis 20 Ziffern.' }

if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) { throw 'Das .NET SDK 10 wurde nicht gefunden: https://dotnet.microsoft.com/download' }

$packages = @()
if ($Mac) {
    if (-not $SkipTests) { Invoke-Dotnet run --project (Join-Path $root 'tests/VortexUI.Mac.Tests') -c Release }
    foreach ($cpu in $Mac) {
        $temp = Join-Path $root "dist/mac-$cpu"
        if (Test-Path $temp) { Remove-Item $temp -Recurse -Force }
        Invoke-Dotnet publish (Join-Path $root 'src/VortexUI.Mac/VortexUI.Mac.csproj') -c Release -r "osx-$cpu" --self-contained -o $temp '-p:PublishSingleFile=true' '-p:PublishReadyToRun=true' "-p:VortexUpdateSource=$UpdateSource" "-p:VortexDiscordClientId=$DiscordClientId" '-p:DebugType=none' -v minimal
        Get-ChildItem $temp -Recurse -File -Filter *.pdb | Remove-Item -Force
        $package = Join-Path $root "dist/VortexUI-Mac-$(@{ x64 = 'Intel'; arm64 = 'Apple-Chip' }[$cpu]).zip"
        Invoke-Dotnet run --project (Join-Path $root 'tools/MacGen') -c Release -- $temp (Join-Path $root 'src/VortexUI.Mac/Assets/Mac/VortexUI.icns') $version $package
        Remove-Item $temp -Recurse -Force
        $packages += $package
    }
    if (-not $Release) { return }
}

$running = Get-Process VortexUI, VortexGuard -ErrorAction SilentlyContinue | Where-Object { $_.Path -like "$dist\*" }
if ($running) { throw 'VortexUI läuft noch aus dem Zielordner. Bitte zuerst beenden.' }

if (-not $SkipTests) { Invoke-Dotnet run --project (Join-Path $root 'tests\VortexUI.Tests') -c Release }

if ($SingleFile -or $Installer) {
    $exe = Join-Path $root 'dist\VortexUI.exe'
    if (Get-Process VortexUI -ErrorAction SilentlyContinue | Where-Object Path -eq $exe) { throw "$exe läuft noch. Bitte zuerst beenden." }
    $temp = Join-Path $root 'dist\einzeln'
    if (Test-Path $temp) { Remove-Item $temp -Recurse -Force }
    Invoke-Dotnet publish (Join-Path $root 'src\VortexUI.App\VortexUI.App.csproj') -c Release -o $temp '-p:VortexSingleFile=true' "-p:VortexSelfContained=$self" "-p:VortexUpdateSource=$UpdateSource" "-p:VortexDiscordClientId=$DiscordClientId" '-p:DebugType=none' -v minimal
    # Nach einem gewöhnlichen Build (z. B. in Visual Studio) legt dotnet dessen Debug-Dateien mit dazu.
    Get-ChildItem $temp -Recurse -File -Filter *.pdb | Remove-Item -Force
    $files = @(Get-ChildItem $temp -Recurse -File)
    if ($files.Count -ne 1) { throw "Erwartet war genau eine Datei, entstanden sind: $($files.Name -join ', ')" }
    Move-Item $files[0].FullName $exe -Force
    Remove-Item $temp -Recurse -Force
    Write-Host ("Fertig: {0} ({1:n0} MB)" -f $exe, ((Get-Item $exe).Length / 1MB))
    if ($Installer) {
        Invoke-Dotnet run --project (Join-Path $root 'tools\SetupGen') -c Release -- $exe (Join-Path $root 'src\VortexUI.App\Assets') (Join-Path $root 'dist\VortexUI Setup.msi')
    }
    if ($Release) {
        $app = Join-Path $root 'src\VortexUI.App'
        Invoke-Dotnet run --project (Join-Path $root 'tools\ReleaseGen') -c Release -- add $Release $KeyFile (Join-Path $app 'update-schluessel.pem') (Join-Path $app 'versionen.json') $version $exe (Join-Path $root 'dist\VortexUI Setup.msi') @packages
    }
    return
}

if (Test-Path $dist) { Remove-Item $dist -Recurse -Force }
foreach ($project in 'VortexUI.Guard', 'VortexUI.App') {
    Invoke-Dotnet publish (Join-Path $root "src\$project\$project.csproj") -c Release -o $dist "-p:VortexSelfContained=$self" '-p:DebugType=none' -v minimal
}
Copy-Item (Join-Path $root 'Windows-Taskleiste wiederherstellen.cmd') $dist

foreach ($file in 'VortexUI.exe', 'VortexGuard.exe', 'Assets\Wallpapers\mondnacht.jpg', 'Assets\Legal\LICENSE.txt', 'Assets\Legal\THIRD-PARTY-NOTICES.txt') {
    if (-not (Test-Path (Join-Path $dist $file))) { throw "Im Ergebnis fehlt $file." }
}
$size = (Get-ChildItem $dist -Recurse -File | Measure-Object Length -Sum).Sum / 1MB
Write-Host ("Fertig: {0} ({1:n0} MB)" -f (Join-Path $dist 'VortexUI.exe'), $size)
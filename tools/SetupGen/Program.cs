using System.Diagnostics;
using VortexUI.SetupGen;

// Aufruf: SetupGen <VortexUI.exe> <Assets-Ordner> <Ziel.msi>
if (args.Length != 3) { Console.Error.WriteLine("Aufruf: SetupGen <VortexUI.exe> <Assets-Ordner> <Ziel.msi>"); return 2; }
var (exe, assets, target) = (Path.GetFullPath(args[0]), Path.GetFullPath(args[1]), Path.GetFullPath(args[2]));
var version = Version.Parse(FileVersionInfo.GetVersionInfo(exe).FileVersion!).ToString(3);
var temp = Directory.CreateTempSubdirectory("vxsetup").FullName;
try
{
    Artwork.Save(assets, Path.Combine(temp, "bild.jpg"));
    Cabinet(exe, temp);
    if (File.Exists(target)) File.Delete(target);
    using (var db = new MsiDatabase(target)) Build(db, exe, version, temp, Path.Combine(assets, "vortex.ico"));
    Console.WriteLine($"{target} ({new FileInfo(target).Length / 1048576.0:n0} MB, Version {version})");
    return 0;
}
finally { Directory.Delete(temp, true); }

static void Cabinet(string exe, string temp)
{
    File.WriteAllLines(Path.Combine(temp, "app.ddf"),
    [
        ".OPTION EXPLICIT", ".Set CabinetNameTemplate=app.cab", $".Set DiskDirectory1=\"{temp}\"", ".Set Cabinet=on", ".Set Compress=on",
        ".Set CompressionType=LZX", ".Set CompressionMemory=21", ".Set MaxDiskSize=0", ".Set RptFileName=nul", ".Set InfFileName=nul", $"\"{exe}\" \"VortexUI.exe\"",
    ]);
    using var process = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "makecab.exe"), ["/F", Path.Combine(temp, "app.ddf")]) { WorkingDirectory = temp, RedirectStandardOutput = true, UseShellExecute = false })!;
    var output = process.StandardOutput.ReadToEnd();
    process.WaitForExit();
    if (process.ExitCode != 0 || !File.Exists(Path.Combine(temp, "app.cab"))) throw new InvalidOperationException("makecab: " + output);
}

static void Build(MsiDatabase db, string exe, string version, string temp, string icon)
{
    // Bleibt für immer gleich, daran erkennt Windows frühere Versionen.
    const string UpgradeCode = "{5C0E7A34-9B1D-4F62-A8C7-2D3E91F4B6A8}";
    const string Stopped = "Läuft VortexUI gerade, wird es vorher beendet";
    db.SetCodepage(1252, temp);

    db.Table("Property", 1, "Property CHAR(72) NOT NULL", "Value LONGCHAR NOT NULL LOCALIZABLE");
    db.Table("Directory", 1, "Directory CHAR(72) NOT NULL", "Directory_Parent CHAR(72)", "DefaultDir CHAR(255) NOT NULL LOCALIZABLE");
    db.Table("Component", 1, "Component CHAR(72) NOT NULL", "ComponentId CHAR(38)", "Directory_ CHAR(72) NOT NULL", "Attributes SHORT NOT NULL", "Condition CHAR(255)", "KeyPath CHAR(72)");
    db.Table("File", 1, "File CHAR(72) NOT NULL", "Component_ CHAR(72) NOT NULL", "FileName CHAR(255) NOT NULL LOCALIZABLE", "FileSize LONG NOT NULL", "Version CHAR(72)", "Language CHAR(20)", "Attributes SHORT", "Sequence LONG NOT NULL");
    db.Table("Media", 1, "DiskId SHORT NOT NULL", "LastSequence LONG NOT NULL", "DiskPrompt CHAR(64) LOCALIZABLE", "Cabinet CHAR(255)", "VolumeLabel CHAR(32)", "Source CHAR(72)");
    db.Table("Feature", 1, "Feature CHAR(38) NOT NULL", "Feature_Parent CHAR(38)", "Title CHAR(64) LOCALIZABLE", "Description CHAR(255) LOCALIZABLE", "Display SHORT", "Level SHORT NOT NULL", "Directory_ CHAR(72)", "Attributes SHORT NOT NULL");
    db.Table("FeatureComponents", 2, "Feature_ CHAR(38) NOT NULL", "Component_ CHAR(72) NOT NULL");
    db.Table("Shortcut", 1, "Shortcut CHAR(72) NOT NULL", "Directory_ CHAR(72) NOT NULL", "Name CHAR(128) NOT NULL LOCALIZABLE", "Component_ CHAR(72) NOT NULL", "Target CHAR(72) NOT NULL", "Arguments CHAR(255)", "Description CHAR(255) LOCALIZABLE", "Hotkey SHORT", "Icon_ CHAR(72)", "IconIndex SHORT", "ShowCmd SHORT", "WkDir CHAR(72)");
    db.Table("Registry", 1, "Registry CHAR(72) NOT NULL", "Root SHORT NOT NULL", "Key CHAR(255) NOT NULL LOCALIZABLE", "Name CHAR(255) LOCALIZABLE", "Value LONGCHAR LOCALIZABLE", "Component_ CHAR(72) NOT NULL");
    db.Table("RemoveFile", 1, "FileKey CHAR(72) NOT NULL", "Component_ CHAR(72) NOT NULL", "FileName CHAR(255) LOCALIZABLE", "DirProperty CHAR(72) NOT NULL", "InstallMode SHORT NOT NULL");
    db.Table("Icon", 1, "Name CHAR(72) NOT NULL", "Data OBJECT NOT NULL");
    db.Table("Binary", 1, "Name CHAR(72) NOT NULL", "Data OBJECT NOT NULL");
    db.Table("Upgrade", 5, "UpgradeCode CHAR(38) NOT NULL", "VersionMin CHAR(20)", "VersionMax CHAR(20)", "Language CHAR(255)", "Attributes LONG NOT NULL", "Remove CHAR(255)", "ActionProperty CHAR(72) NOT NULL");
    db.Table("AppSearch", 2, "Property CHAR(72) NOT NULL", "Signature_ CHAR(72) NOT NULL");
    db.Table("RegLocator", 1, "Signature_ CHAR(72) NOT NULL", "Root SHORT NOT NULL", "Key CHAR(255) NOT NULL", "Name CHAR(255)", "Type SHORT");
    db.Table("Signature", 1, "Signature CHAR(72) NOT NULL", "FileName CHAR(255) NOT NULL", "MinVersion CHAR(20)", "MaxVersion CHAR(20)", "MinSize LONG", "MaxSize LONG", "MinDate LONG", "MaxDate LONG", "Languages CHAR(255)");
    db.Table("LaunchCondition", 1, "Condition CHAR(255) NOT NULL", "Description CHAR(255) NOT NULL LOCALIZABLE");
    db.Table("CustomAction", 1, "Action CHAR(72) NOT NULL", "Type SHORT NOT NULL", "Source CHAR(72)", "Target CHAR(255)", "ExtendedType LONG");
    db.Table("Dialog", 1, "Dialog CHAR(72) NOT NULL", "HCentering SHORT NOT NULL", "VCentering SHORT NOT NULL", "Width SHORT NOT NULL", "Height SHORT NOT NULL", "Attributes LONG", "Title CHAR(128) LOCALIZABLE", "Control_First CHAR(50) NOT NULL", "Control_Default CHAR(50)", "Control_Cancel CHAR(50)");
    db.Table("Control", 2, "Dialog_ CHAR(72) NOT NULL", "Control CHAR(50) NOT NULL", "Type CHAR(20) NOT NULL", "X SHORT NOT NULL", "Y SHORT NOT NULL", "Width SHORT NOT NULL", "Height SHORT NOT NULL", "Attributes LONG", "Property CHAR(50)", "Text LONGCHAR LOCALIZABLE", "Control_Next CHAR(50)", "Help CHAR(50) LOCALIZABLE");
    db.Table("ControlEvent", 5, "Dialog_ CHAR(72) NOT NULL", "Control_ CHAR(50) NOT NULL", "Event CHAR(50) NOT NULL", "Argument CHAR(255) NOT NULL", "Condition CHAR(255)", "Ordering SHORT");
    db.Table("ControlCondition", 4, "Dialog_ CHAR(72) NOT NULL", "Control_ CHAR(50) NOT NULL", "Action CHAR(50) NOT NULL", "Condition CHAR(255) NOT NULL");
    db.Table("EventMapping", 3, "Dialog_ CHAR(72) NOT NULL", "Control_ CHAR(50) NOT NULL", "Event CHAR(50) NOT NULL", "Attribute CHAR(50) NOT NULL");
    db.Table("CheckBox", 1, "Property CHAR(72) NOT NULL", "Value CHAR(64)");
    db.Table("TextStyle", 1, "TextStyle CHAR(72) NOT NULL", "FaceName CHAR(32) NOT NULL", "Size SHORT NOT NULL", "Color LONG", "StyleBits SHORT");
    db.Table("ActionText", 1, "Action CHAR(72) NOT NULL", "Description CHAR(64) LOCALIZABLE", "Template CHAR(128) LOCALIZABLE");
    foreach (var name in new[] { "InstallExecuteSequence", "InstallUISequence", "AdminExecuteSequence", "AdvtExecuteSequence" })
        db.Table(name, 1, "Action CHAR(72) NOT NULL", "Condition CHAR(255)", "Sequence SHORT");

    foreach (var (name, value) in new (string, string)[]
    {
        // Ohne ALLUSERS installiert Windows nur für das angemeldete Konto. Adminrechte sind dann nicht nötig.
        ("UpgradeCode", UpgradeCode), ("ProductCode", Guid.NewGuid().ToString("B").ToUpperInvariant()), ("ProductName", "VortexUI"), ("ProductVersion", version),
        ("ProductLanguage", "1031"), ("Manufacturer", "VortexUI"), ("MSIINSTALLPERUSER", "1"), ("DESKTOPLINK", "1"), ("JETZTOEFFNEN", "1"), ("MODUS", "neu"),
    // Immer überschreiben: Hat VortexUI sich inzwischen selbst aktualisiert, hielte der Installer die vorhandene EXE sonst für aktuell genug und ließe sie nach dem Entfernen der alten Version weg.
    ("REINSTALLMODE", "amus"),
        ("SecureCustomProperties", "ALTEVERSION;NEUEREVERSION;DESKTOPLINK"), ("ARPPRODUCTICON", "app.ico"), ("ARPNOMODIFY", "1"), ("ARPCOMMENTS", "Desktop-Umgebung für Windows 11"),
        ("DefaultUIFont", "Normal"), ("ErrorDialog", "FehlerDlg"),
    }) db.Row("Property", name, value);

    db.Row("Directory", "TARGETDIR", null, "SourceDir");
    db.Row("Directory", "LocalAppDataFolder", "TARGETDIR", ".");
    db.Row("Directory", "ProgrammeOrdner", "LocalAppDataFolder", "Programs");
    db.Row("Directory", "INSTALLDIR", "ProgrammeOrdner", "VortexUI");
    db.Row("Directory", "DesktopFolder", "TARGETDIR", ".");
    db.Row("Directory", "ProgramMenuFolder", "TARGETDIR", ".");

    // 256 = 64-Bit, 4 = der Registrierungswert zählt als Nachweis.
    db.Row("Component", "App", "{E1B7C6D2-3A58-4C0F-9D41-7F20A6C5B913}", "INSTALLDIR", 256, null, "VortexUI.exe");
    db.Row("Component", "Desktopsymbol", "{48D9F0A7-6C2E-4B85-8E13-B5A47D90C2F6}", "INSTALLDIR", 260, "DESKTOPLINK", "regDesktop");
    db.Row("Feature", "Alles", null, "VortexUI", null, 1, 1, null, 0);
    db.Row("FeatureComponents", "Alles", "App");
    db.Row("FeatureComponents", "Alles", "Desktopsymbol");
    db.Row("File", "VortexUI.exe", "App", "VortexUI.exe", checked((int)new FileInfo(exe).Length), version + ".0", "0", 512, 1);
    db.Row("Media", 1, 1, null, "#app.cab");
    db.Stream("app.cab", Path.Combine(temp, "app.cab"));
    db.Row("RemoveFile", "ordner", "App", null, "INSTALLDIR", 2);
    db.Row("Registry", "regDesktop", 1, @"Software\VortexUI\Installer", "Desktopsymbol", "#1", "Desktopsymbol");
    db.Row("Icon", "app.ico", new FileInfo(icon));
    db.Row("Binary", "bild", new FileInfo(Path.Combine(temp, "bild.jpg")));
    db.Row("Shortcut", "Startmenue", "ProgramMenuFolder", "VortexUI", "App", "[#VortexUI.exe]", null, "Desktop-Umgebung für Windows 11", null, null, null, 1, "INSTALLDIR");
    db.Row("Shortcut", "Desktop", "DesktopFolder", "VortexUI", "Desktopsymbol", "[#VortexUI.exe]", null, "Desktop-Umgebung für Windows 11", null, null, null, 1, "INSTALLDIR");

    db.Row("Upgrade", UpgradeCode, version, null, null, 2, null, "NEUEREVERSION");
    db.Row("Upgrade", UpgradeCode, "0.0.0", version, null, 768, null, "ALTEVERSION");
    db.Row("AppSearch", "WINBUILD", "sucheBuild");
    db.Row("RegLocator", "sucheBuild", 2, @"SOFTWARE\Microsoft\Windows NT\CurrentVersion", "CurrentBuildNumber", 18);
    db.Row("LaunchCondition", "Installed OR NOT NEUEREVERSION", "Auf diesem PC ist schon eine neuere Version von VortexUI installiert.");
    db.Row("LaunchCondition", "Installed OR WINBUILD >= 22000", "VortexUI braucht Windows 11.");

    // 50 = Programm aus einer Eigenschaft starten, 51 = Eigenschaft setzen, 64 = Ergebnis ignorieren, 128 = nicht warten.
    db.Row("CustomAction", "PfadSetzen", 51, "VORTEXEXE", "[INSTALLDIR]VortexUI.exe");
    db.Row("CustomAction", "VortexBeenden", 50 + 64, "VORTEXEXE", "--setup-stop");
    db.Row("CustomAction", "VortexAufraeumen", 50 + 64, "VORTEXEXE", "--setup-remove");
    db.Row("CustomAction", "VortexOeffnen", 50 + 64 + 128, "VORTEXEXE", "");

    void Sequence(string table, params (string Action, string? Condition, int At)[] steps) { foreach (var (action, condition, at) in steps) db.Row(table, action, condition, at); }
    Sequence("InstallExecuteSequence", ("FindRelatedProducts", null, 25), ("AppSearch", null, 50), ("LaunchConditions", null, 100), ("CostInitialize", null, 800), ("FileCost", null, 900), ("CostFinalize", null, 1000),
        ("PfadSetzen", null, 1010), ("VortexBeenden", "(Installed OR ALTEVERSION) AND (NOT REMOVE=\"ALL\" OR UPGRADINGPRODUCTCODE)", 1350), ("VortexAufraeumen", "REMOVE=\"ALL\" AND NOT UPGRADINGPRODUCTCODE", 1360),
        ("InstallValidate", null, 1400), ("RemoveExistingProducts", null, 1450), ("InstallInitialize", null, 1500), ("ProcessComponents", null, 1600), ("UnpublishFeatures", null, 1800),
        ("RemoveRegistryValues", null, 2600), ("RemoveShortcuts", null, 3200), ("RemoveFiles", null, 3500), ("InstallFiles", null, 4000), ("CreateShortcuts", null, 4500), ("WriteRegistryValues", null, 5000),
        ("RegisterUser", null, 6000), ("RegisterProduct", null, 6100), ("PublishFeatures", null, 6300), ("PublishProduct", null, 6400), ("InstallFinalize", null, 6600));
    Sequence("InstallUISequence", ("FehlgeschlagenDlg", null, -3), ("AbgebrochenDlg", null, -2), ("FertigDlg", null, -1), ("FindRelatedProducts", null, 25), ("AppSearch", null, 50), ("LaunchConditions", null, 100),
        ("CostInitialize", null, 800), ("FileCost", null, 900), ("CostFinalize", null, 1000), ("PfadSetzen", null, 1010), ("StartDlg", "NOT Installed", 1230), ("WartungDlg", "Installed AND NOT RESUME AND NOT Preselected", 1250),
        ("FortschrittDlg", null, 1280), ("ExecuteAction", null, 1300));
    Sequence("AdminExecuteSequence", ("CostInitialize", null, 800), ("FileCost", null, 900), ("CostFinalize", null, 1000), ("InstallValidate", null, 1400), ("InstallInitialize", null, 1500), ("InstallAdminPackage", null, 3900), ("InstallFiles", null, 4000), ("InstallFinalize", null, 6600));
    Sequence("AdvtExecuteSequence", ("CostInitialize", null, 800), ("CostFinalize", null, 1000), ("InstallValidate", null, 1400), ("InstallInitialize", null, 1500), ("PublishFeatures", null, 6300), ("PublishProduct", null, 6400), ("InstallFinalize", null, 6600));

    foreach (var (action, text) in new[]
    {
        ("VortexBeenden", "Beende das laufende VortexUI"), ("VortexAufraeumen", "Beende VortexUI und räume auf"), ("InstallValidate", "Prüfe den Speicherplatz"), ("RemoveExistingProducts", "Entferne die alte Version"),
        ("RemoveShortcuts", "Entferne die Symbole"), ("RemoveFiles", "Entferne VortexUI"), ("InstallFiles", "Kopiere VortexUI"), ("CreateShortcuts", "Lege die Symbole an"),
        ("WriteRegistryValues", "Trage VortexUI in Windows ein"), ("RegisterProduct", "Melde VortexUI bei Windows an"), ("InstallFinalize", "Schließe ab"),
    }) db.Row("ActionText", action, text);

    // ---------------------------------------------------------------- Fenster

    // Farben stehen in der Reihenfolge Blau, Grün, Rot.
    db.Row("TextStyle", "Normal", "Segoe UI", 9, null, 0);
    db.Row("TextStyle", "Text", "Segoe UI", 10, 0xF0CFDA, 0);
    db.Row("TextStyle", "Titel", "Segoe UI", 18, 0xFFFFFF, 1);
    db.Row("CheckBox", "DESKTOPLINK", "1");
    db.Row("CheckBox", "JETZTOEFFNEN", "1");

    const int Plain = 3, OnImage = 3 + 0x10000 + 0x20000;
    void Dialog(string name, string title, string text, string first, string cancel, int attributes = 3)
    {
        db.Row("Dialog", name, 50, 50, 420, 270, attributes, "[ProductName]", first, first, cancel);
        db.Row("Control", name, "Bild", "Bitmap", 0, 0, 420, 234, 1, null, "bild");
        db.Row("Control", name, "Linie", "Line", 0, 234, 420, 0, 1);
        db.Row("Control", name, "Titel", "Text", 184, 54, 226, 28, OnImage, null, @"{\Titel}" + title);
        db.Row("Control", name, "Text", "Text", 184, 88, 222, 140, OnImage, null, @"{\Text}" + text);
    }
    void Button(string dialog, string name, string text, int x, int width, string? next, params (string Event, string Argument, string Condition)[] events)
    {
        db.Row("Control", dialog, name, "PushButton", x, 243, width, 18, Plain, null, text, next);
        for (var i = 0; i < events.Length; i++) db.Row("ControlEvent", dialog, name, events[i].Event, events[i].Argument, events[i].Condition, i + 1);
    }

    Dialog("StartDlg", "VortexUI", "So geht es:\r\n1. Klick unten auf „Installieren“.\r\n2. Öffne VortexUI.\r\n3. Klick dort auf „VortexUI aktivieren“.\r\n\r\nBeim Installieren bleibt Windows, wie es ist. Adminrechte sind nicht nötig.", "Los", "Ende");
    db.Row("Control", "StartDlg", "Ersetzen", "Text", 184, 88, 222, 140, OnImage - 1, null, @"{\Text}Eine frühere Installation wird durch Version " + version + " ersetzt. Deine Einstellungen und Layouts bleiben erhalten.\r\n\r\n" + Stopped + ".");
    db.Row("ControlCondition", "StartDlg", "Text", "Hide", "ALTEVERSION");
    db.Row("ControlCondition", "StartDlg", "Ersetzen", "Show", "ALTEVERSION");
    db.Row("Control", "StartDlg", "Haken", "CheckBox", 12, 245, 200, 14, Plain, "DESKTOPLINK", "Symbol auf dem Desktop anlegen", "Los");
    Button("StartDlg", "Los", "Installieren", 268, 76, "Ende", ("EndDialog", "Return", "1"));
    Button("StartDlg", "Ende", "Abbrechen", 348, 62, "Haken", ("EndDialog", "Exit", "1"));

    Dialog("WartungDlg", "Schon installiert", "„Reparieren“ stellt das Programm wieder her, „Entfernen“ deinstalliert es.\r\n\r\n" + Stopped + " und die Windows-Taskleiste kommt zurück. Deine Einstellungen und Layouts bleiben erhalten.", "Neu", "Ende");
    Button("WartungDlg", "Neu", "Reparieren", 200, 70, "Weg", ("ReinstallMode", "amus", "1"), ("Reinstall", "ALL", "1"), ("EndDialog", "Return", "1"));
    Button("WartungDlg", "Weg", "Entfernen", 274, 70, "Ende", ("[MODUS]", "weg", "1"), ("Remove", "ALL", "1"), ("EndDialog", "Return", "1"));
    Button("WartungDlg", "Ende", "Abbrechen", 348, 62, "Neu", ("EndDialog", "Exit", "1"));

    Dialog("FortschrittDlg", "Einen Moment …", "Windows ist gleich fertig.", "Ende", "Ende", 1 + 4);
    db.Row("Control", "FortschrittDlg", "Schritt", "Text", 184, 126, 222, 14, OnImage, null, @"{\Text}");
    db.Row("Control", "FortschrittDlg", "Balken", "ProgressBar", 184, 144, 222, 9, 1 + 0x10000, null, "Fortschritt");
    db.Row("EventMapping", "FortschrittDlg", "Schritt", "ActionText", "Text");
    db.Row("EventMapping", "FortschrittDlg", "Balken", "SetProgress", "Progress");
    Button("FortschrittDlg", "Ende", "Abbrechen", 348, 62, null, ("SpawnDialog", "FrageDlg", "1"));

    Dialog("FertigDlg", "Fertig!", "So startest du:\r\n1. Öffne VortexUI, zum Beispiel über das Startmenü.\r\n2. Klick auf „VortexUI aktivieren“.\r\n\r\nZurück zu Windows geht es immer mit\r\nStrg + Alt + Umschalt + F12.\r\n\r\nLäuft noch eine andere VortexUI-Version, wird sie beim Öffnen abgelöst.", "Ende", "Ende");
    db.Row("Control", "FertigDlg", "Weg", "Text", 184, 88, 222, 140, OnImage - 1, null, @"{\Text}VortexUI ist entfernt." + "\r\n\r\nDeine Einstellungen und Layouts liegen noch im Ordner %APPDATA%\\VortexUI. Lösche ihn, wenn du sie nicht mehr brauchst.");
    db.Row("ControlCondition", "FertigDlg", "Text", "Hide", "MODUS=\"weg\"");
    db.Row("ControlCondition", "FertigDlg", "Weg", "Show", "MODUS=\"weg\"");
    db.Row("Control", "FertigDlg", "Haken", "CheckBox", 12, 245, 200, 14, Plain, "JETZTOEFFNEN", "VortexUI jetzt öffnen", "Ende");
    db.Row("ControlCondition", "FertigDlg", "Haken", "Hide", "MODUS=\"weg\"");
    Button("FertigDlg", "Ende", "Schließen", 348, 62, "Haken", ("DoAction", "VortexOeffnen", "JETZTOEFFNEN=\"1\" AND NOT MODUS=\"weg\""), ("EndDialog", "Return", "1"));

    Dialog("AbgebrochenDlg", "Abgebrochen", "Es wurde nichts verändert. Du kannst die Installation jederzeit neu starten.", "Ende", "Ende");
    Button("AbgebrochenDlg", "Ende", "Schließen", 348, 62, null, ("EndDialog", "Exit", "1"));
    Dialog("FehlgeschlagenDlg", "Das hat nicht geklappt", "Windows hat alles wieder auf den Stand von vorher gebracht. Beende VortexUI, falls es noch läuft, und versuch es noch einmal.", "Ende", "Ende");
    Button("FehlgeschlagenDlg", "Ende", "Schließen", 348, 62, null, ("EndDialog", "Exit", "1"));

    db.Row("Dialog", "FrageDlg", 50, 50, 230, 76, 3, "[ProductName]", "Nein", "Nein", "Nein");
    db.Row("Control", "FrageDlg", "Text", "Text", 16, 16, 200, 24, Plain, null, "Möchtest du wirklich abbrechen?");
    db.Row("Control", "FrageDlg", "Ja", "PushButton", 60, 48, 52, 18, Plain, null, "Ja", "Nein");
    db.Row("Control", "FrageDlg", "Nein", "PushButton", 118, 48, 52, 18, Plain, null, "Nein", "Ja");
    db.Row("ControlEvent", "FrageDlg", "Ja", "EndDialog", "Exit", "1", 1);
    db.Row("ControlEvent", "FrageDlg", "Nein", "EndDialog", "Return", "1", 1);

    // Von Windows vorgeschrieben: Namen und Tasten des Fehlerfensters.
    db.Row("Dialog", "FehlerDlg", 50, 10, 290, 104, 65539, "[ProductName]", "ErrorText");
    db.Row("Control", "FehlerDlg", "ErrorText", "Text", 16, 14, 258, 56, Plain + 0x20000, null, "Meldung");
    foreach (var (key, text, result) in new[] { ("O", "OK", "ErrorOk"), ("C", "Abbrechen", "ErrorCancel"), ("A", "Abbrechen", "ErrorAbort"), ("R", "Wiederholen", "ErrorRetry"), ("I", "Ignorieren", "ErrorIgnore"), ("Y", "Ja", "ErrorYes"), ("N", "Nein", "ErrorNo") })
    {
        db.Row("Control", "FehlerDlg", key, "PushButton", 110, 78, 62, 18, Plain, null, text);
        db.Row("ControlEvent", "FehlerDlg", key, "EndDialog", result, "1", 1);
    }

    // 15: 2 = Dateien liegen gepackt im Paket, 8 = keine erhöhten Rechte nötig.
    db.Summary(new Dictionary<uint, object>
    {
        [1] = (short)1252, [2] = "Installation Database", [3] = "VortexUI", [4] = "VortexUI", [5] = "Installer", [6] = "Installiert VortexUI für das angemeldete Konto.", [7] = "x64;1031",
        [9] = Guid.NewGuid().ToString("B").ToUpperInvariant(), [12] = DateTime.UtcNow, [13] = DateTime.UtcNow, [14] = 500, [15] = 2 + 8, [18] = "VortexUI SetupGen", [19] = 2,
    });
    db.Commit();
}

using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using static System.Buffers.Binary.BinaryPrimitives;

// MacGen <Ordner aus dotnet publish> <Symbol.icns> <Version> <Ziel.zip>
//   Baut VortexUI.app, versiegelt es und packt es mit den Dateirechten von macOS in ein ZIP.
//   Die Signatur ist eine Ad-hoc-Signatur wie von „codesign --sign -“: Sie zeigt jede nachträgliche Änderung an, nennt aber keinen Entwickler.
//   Für mehr wäre ein bezahltes Entwicklerkonto bei Apple nötig. Aufbau: Apple Technical Note TN2206 und cs_blobs.h aus dem XNU-Quelltext.
Console.OutputEncoding = Encoding.UTF8;
if (args is not [var published, var icon, var version, var target]) { Console.Error.WriteLine("Aufruf: MacGen <Ordner aus dotnet publish> <Symbol.icns> <Version> <Ziel.zip>"); return 2; }

const string id = "io.github.leedy-client.vortexui", app = "VortexUI";
var main = File.ReadAllBytes(Path.Combine(published, app));
var cpu = MachO.Cpu(main);

// Alles unterhalb von „Contents“. Programme und Bibliotheken bekommen das Recht zum Ausführen.
var files = new SortedDictionary<string, byte[]>(StringComparer.Ordinal) { ["Info.plist"] = Encoding.UTF8.GetBytes(Info()), ["PkgInfo"] = "APPL????"u8.ToArray(), [$"Resources/{app}.icns"] = File.ReadAllBytes(icon) };
var seals = new SortedDictionary<string, string>(StringComparer.Ordinal);
foreach (var path in Directory.GetFiles(published, "*", SearchOption.AllDirectories))
{
    var name = Path.GetRelativePath(published, path).Replace('\\', '/');
    if (name == app) continue;
    if (name.StartsWith("Assets/", StringComparison.Ordinal)) files["Resources/" + name] = File.ReadAllBytes(path);
    else if (name.EndsWith(".dylib", StringComparison.Ordinal))
    {
        var (library, hash) = MachO.Sign(MachO.Thin(File.ReadAllBytes(path), cpu), Path.GetFileNameWithoutExtension(name), null, null);
        files["MacOS/" + name] = library;
        seals["MacOS/" + name] = $"<dict><key>cdhash</key><data>{Convert.ToBase64String(hash)}</data><key>requirement</key><string>cdhash H\"{Convert.ToHexString(hash).ToLowerInvariant()}\"</string></dict>";
    }
    else throw new InvalidOperationException($"Unerwartete Datei: {name}");
}
files["_CodeSignature/CodeResources"] = Encoding.UTF8.GetBytes(Resources());
files["MacOS/" + app] = MachO.Sign(main, id, files["Info.plist"], files["_CodeSignature/CodeResources"]).File;
Pack();
Console.WriteLine($"{Path.GetFileName(target)}: {files.Count} Dateien, {files.Sum(f => (long)f.Value.Length) / 1e6:0} MB, gepackt {new FileInfo(target).Length / 1e6:0} MB, {(cpu == MachO.Arm64 ? "Apple-Chips" : "Intel")}");
return 0;

string Info() => $"""
    <?xml version="1.0" encoding="UTF-8"?>
    <!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
    <plist version="1.0">
    <dict>
    	<key>CFBundleDevelopmentRegion</key><string>de</string>
    	<key>CFBundleDisplayName</key><string>{app}</string>
    	<key>CFBundleExecutable</key><string>{app}</string>
    	<key>CFBundleIconFile</key><string>{app}</string>
    	<key>CFBundleIdentifier</key><string>{id}</string>
    	<key>CFBundleInfoDictionaryVersion</key><string>6.0</string>
    	<key>CFBundleLocalizations</key><array><string>de</string></array>
    	<key>CFBundleName</key><string>{app}</string>
    	<key>CFBundlePackageType</key><string>APPL</string>
    	<key>CFBundleShortVersionString</key><string>{version}</string>
    	<key>CFBundleSupportedPlatforms</key><array><string>MacOSX</string></array>
    	<key>CFBundleVersion</key><string>{version}</string>
    	<key>LSApplicationCategoryType</key><string>public.app-category.utilities</string>
    	<key>LSMinimumSystemVersion</key><string>11.0</string>
    	<key>LSUIElement</key><true/>
    	<key>NSAppleEventsUsageDescription</key><string>VortexUI zeigt und steuert damit die Musik in Spotify und Apple Music, leert auf Wunsch den Papierkorb und führt „Abmelden“, „Neu starten“ und „Ausschalten“ aus.</string>
    	<key>NSDesktopFolderUsageDescription</key><string>Das Widget „Desktop-Dateien“ zeigt, was auf deinem Schreibtisch liegt.</string>
    	<key>NSDocumentsFolderUsageDescription</key><string>VortexUI öffnet Dateien und Ordner, die du im Schnellzugriff oder in der Suche auswählst.</string>
    	<key>NSDownloadsFolderUsageDescription</key><string>Das Dock zeigt auf Rechtsklick die neuesten Downloads.</string>
    	<key>NSHighResolutionCapable</key><true/>
    	<key>NSHumanReadableCopyright</key><string>Copyright © 2026 nomsko111-crypto, Änderungen © 2026 Leedy-Client. GNU GPL, Version 3.</string>
    	<key>NSPrincipalClass</key><string>NSApplication</string>
    	<key>NSSupportsAutomaticGraphicsSwitching</key><true/>
    </dict>
    </plist>

    """;

// Verzeichnis aller Prüfsummen. Die Regeln sind die Vorgaben von codesign.
string Resources()
{
    var sealed1 = files.Where(f => f.Key.StartsWith("Resources/", StringComparison.Ordinal)).ToList();
    var old = string.Concat(sealed1.Select(f => $"<key>{f.Key}</key><data>{Convert.ToBase64String(SHA1.HashData(f.Value))}</data>\n"));
    foreach (var (name, content) in sealed1) seals[name] = $"<dict><key>hash2</key><data>{Convert.ToBase64String(SHA256.HashData(content))}</data></dict>";
    static string Rule(string pattern, string? flag, int weight) => $"<key>{pattern}</key><dict>{(flag is null ? "" : $"<key>{flag}</key><true/>")}<key>weight</key><real>{weight}</real></dict>\n";
    var shared = Rule(@"^Resources/.*\.lproj/", "optional", 1000) + Rule(@"^Resources/.*\.lproj/locversion.plist$", "omit", 1100) + Rule(@"^Resources/Base\.lproj/", null, 1010);
    return $"""
        <?xml version="1.0" encoding="UTF-8"?>
        <!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
        <plist version="1.0">
        <dict>
        <key>files</key><dict>
        {old}</dict>
        <key>files2</key><dict>
        {string.Concat(seals.Select(s => $"<key>{s.Key}</key>{s.Value}\n"))}</dict>
        <key>rules</key><dict>
        <key>^Resources/</key><true/>
        {shared}<key>^version.plist$</key><true/>
        </dict>
        <key>rules2</key><dict>
        {Rule(@".*\.dSYM($|/)", null, 11)}{Rule(@"^(.*/)?\.DS_Store$", "omit", 2000)}{Rule("^(Frameworks|SharedFrameworks|PlugIns|Plug-ins|XPCServices|Helpers|MacOS|Library/(Automator|Spotlight|LoginItems))/", "nested", 10)}<key>^.*</key><true/>
        {Rule(@"^Info\.plist$", "omit", 20)}{Rule("^PkgInfo$", "omit", 20)}{Rule("^Resources/", null, 20)}{shared}{Rule("^[^/]+$", "nested", 10)}{Rule(@"^embedded\.provisionprofile$", null, 20)}{Rule(@"^version\.plist$", null, 20)}</dict>
        </dict>
        </plist>

        """;
}

void Pack()
{
    File.Delete(target);
    using (var zip = ZipFile.Open(target, ZipArchiveMode.Create))
    {
        void Add(string name, int mode, byte[]? content)
        {
            var entry = zip.CreateEntry(name, CompressionLevel.SmallestSize);
            entry.ExternalAttributes = unchecked(mode << 16) | (content is null ? 0x10 : 0);
            if (content is null) return;
            using var stream = entry.Open();
            stream.Write(content);
        }
        var folders = files.Keys.SelectMany(name => Enumerable.Range(0, name.Length).Where(i => name[i] == '/').Select(i => name[..(i + 1)])).Distinct().Order(StringComparer.Ordinal);
        foreach (var folder in folders.Prepend("").Select(f => $"{app}.app/Contents/{f}").Prepend($"{app}.app/")) Add(folder, 0x41ED, null); // Ordner, rwxr-xr-x
        foreach (var (name, content) in files) Add($"{app}.app/Contents/{name}", name.StartsWith("MacOS/", StringComparison.Ordinal) ? 0x81ED : 0x81A4, content); // rwxr-xr-x oder rw-r--r--
    }
    // Unter Windows trägt .NET „Windows“ als Herkunft ein, und macOS überliest dann die Dateirechte. Ohne sie startet das Programm nicht.
    var data = File.ReadAllBytes(target);
    var end = data.AsSpan().LastIndexOf("PK\u0005\u0006"u8);
    int at = (int)ReadUInt32LittleEndian(data.AsSpan(end + 16));
    for (var i = ReadUInt16LittleEndian(data.AsSpan(end + 10)); i > 0; i--)
    {
        data[at + 5] = 3; // Unix
        at += 46 + ReadUInt16LittleEndian(data.AsSpan(at + 28)) + ReadUInt16LittleEndian(data.AsSpan(at + 30)) + ReadUInt16LittleEndian(data.AsSpan(at + 32));
    }
    File.WriteAllBytes(target, data);
}

/// <summary>Programme und Bibliotheken von macOS: auf eine Prozessorart kürzen und ad hoc signieren.</summary>
static class MachO
{
    public const uint Arm64 = 0x0100000C;

    public static uint Cpu(byte[] file) => ReadUInt32LittleEndian(file.AsSpan(4));

    /// <summary>Viele Bibliotheken enthalten beide Prozessorarten. Übrig bleibt die gesuchte, das halbiert den Download.</summary>
    public static byte[] Thin(byte[] file, uint cpu)
    {
        uint Big(int at) => ReadUInt32BigEndian(file.AsSpan(at));
        if (Big(0) != 0xCAFEBABE) return Cpu(file) == cpu ? file : throw new InvalidOperationException("Bibliothek für eine andere Prozessorart.");
        for (var i = 0; i < Big(4); i++)
            if (Big(8 + 20 * i) == cpu) return file.AsSpan((int)Big(16 + 20 * i), (int)Big(20 + 20 * i)).ToArray();
        throw new InvalidOperationException("Die Prozessorart fehlt in der Bibliothek.");
    }

    /// <summary>Ersetzt die vorhandene Signatur. Für das Hauptprogramm bindet sie auch Info.plist und das Verzeichnis der Prüfsummen ein.</summary>
    /// <returns>Die neue Datei und die Kennung ihrer Signatur.</returns>
    public static (byte[] File, byte[] Hash) Sign(byte[] file, string identifier, byte[]? info, byte[]? resources)
    {
        uint Little(int at) => ReadUInt32LittleEndian(file.AsSpan(at));
        if (Little(0) != 0xFEEDFACF) throw new InvalidOperationException($"{identifier} ist kein 64-Bit-Programm für macOS.");
        int signature = 0, linkedit = 0, at = 32;
        ulong textStart = 0, textSize = 0;
        for (var i = Little(16); i > 0; at += (int)Little(at + 4), i--)
        {
            if (Little(at) == 0x1D /* LC_CODE_SIGNATURE */) signature = at;
            if (Little(at) != 0x19 /* LC_SEGMENT_64 */) continue;
            var name = Encoding.ASCII.GetString(file, at + 8, 16).TrimEnd('\0');
            if (name == "__LINKEDIT") linkedit = at;
            if (name == "__TEXT") (textStart, textSize) = (ReadUInt64LittleEndian(file.AsSpan(at + 40)), ReadUInt64LittleEndian(file.AsSpan(at + 48)));
        }
        if (signature == 0 || linkedit == 0) throw new InvalidOperationException($"{identifier} hat keinen Platz für eine Signatur.");

        const int hash = 32, header = 88;
        var limit = (int)Little(signature + 8);
        int pageBits = Cpu(file) == Arm64 ? 14 : 12, page = 1 << pageBits, pages = (limit + page - 1) / page, special = resources is null ? 2 : 3;
        var name8 = Encoding.UTF8.GetBytes(identifier + "\0");
        byte[] requirements = [0xFA, 0xDE, 0x0C, 0x01, 0, 0, 0, 12, 0, 0, 0, 0], unsigned = [0xFA, 0xDE, 0x0B, 0x01, 0, 0, 0, 8];
        var directory = new byte[header + name8.Length + (special + pages) * hash];
        const int directoryAt = 12 + 3 * 8;
        var size = (directoryAt + directory.Length + requirements.Length + unsigned.Length + 15) / 16 * 16;

        // Erst die Größen im Kopf der Datei, denn auch der Kopf wird mit unterschrieben.
        Array.Resize(ref file, limit + size);
        file.AsSpan(limit).Clear();
        WriteUInt32LittleEndian(file.AsSpan(signature + 12), (uint)size);
        var length = (ulong)file.Length - ReadUInt64LittleEndian(file.AsSpan(linkedit + 40));
        WriteUInt64LittleEndian(file.AsSpan(linkedit + 48), length);
        WriteUInt64LittleEndian(file.AsSpan(linkedit + 32), (length + 0x3FFF) / 0x4000 * 0x4000);

        // CodeDirectory, Fassung 0x20400
        var hashes = header + name8.Length + special * hash;
        uint[] fields = [0xFADE0C02, (uint)directory.Length, 0x20400, 2 /* ad hoc */, (uint)hashes, header, (uint)special, (uint)pages, (uint)limit];
        for (var i = 0; i < fields.Length; i++) WriteUInt32BigEndian(directory.AsSpan(4 * i), fields[i]);
        (directory[36], directory[37], directory[39]) = (hash, 2 /* SHA-256 */, (byte)pageBits);
        WriteUInt64BigEndian(directory.AsSpan(64), textStart);
        WriteUInt64BigEndian(directory.AsSpan(72), textSize);
        WriteUInt64BigEndian(directory.AsSpan(80), resources is null ? 0u : 1u /* Hauptprogramm */);
        name8.CopyTo(directory, header);
        void Slot(int number, byte[] content) => SHA256.HashData(content).CopyTo(directory, hashes + number * hash);
        if (info is not null) Slot(-1, info);
        Slot(-2, requirements);
        if (resources is not null) Slot(-3, resources);
        for (var i = 0; i < pages; i++) SHA256.HashData(file.AsSpan(i * page, Math.Min(page, limit - i * page)), directory.AsSpan(hashes + i * hash));

        // Umschlag mit drei Teilen: Verzeichnis, Anforderungen (keine) und Unterschrift (leer)
        var blob = file.AsSpan(limit);
        int second = directoryAt + directory.Length, third = second + requirements.Length;
        uint[] index = [0xFADE0CC0, (uint)(third + unsigned.Length), 3, 0, directoryAt, 2, (uint)second, 0x10000, (uint)third];
        for (var i = 0; i < index.Length; i++) WriteUInt32BigEndian(blob[(4 * i)..], index[i]);
        directory.CopyTo(blob[directoryAt..]);
        requirements.CopyTo(blob[second..]);
        unsigned.CopyTo(blob[third..]);
        return (file, SHA256.HashData(directory)[..20]);
    }
}

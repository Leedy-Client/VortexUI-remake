using System.Runtime.InteropServices;

namespace VortexUI.SetupGen;

/// <summary>Schmale Hülle um msi.dll: Datenbank anlegen, Tabellen füllen, Kopfdaten schreiben.</summary>
internal sealed class MsiDatabase : IDisposable
{
    private readonly uint _db;

    public MsiDatabase(string path) => Check(MsiOpenDatabaseW(path, 3 /* CREATE */, out _db), "Datenbank anlegen");

    /// <summary>Umlaute und deutsche Anführungszeichen liegen in 1252. Die Codepage lässt sich nur über eine Importdatei setzen.</summary>
    public void SetCodepage(int codepage, string tempFolder)
    {
        File.WriteAllText(Path.Combine(tempFolder, "codepage.idt"), $"\r\n\r\n{codepage}\t_ForceCodepage\r\n");
        Check(MsiDatabaseImportW(_db, tempFolder, "codepage.idt"), "Codepage");
    }

    public void Run(string sql, params object?[] values)
    {
        Check(MsiDatabaseOpenViewW(_db, sql, out var view), sql);
        uint record = 0;
        try
        {
            if (values.Length > 0)
            {
                record = MsiCreateRecord((uint)values.Length);
                for (uint i = 0; i < values.Length; i++)
                    switch (values[i])
                    {
                        case null: break;
                        case int number: Check(MsiRecordSetInteger(record, i + 1, number), sql); break;
                        case FileInfo file: Check(MsiRecordSetStreamW(record, i + 1, file.FullName), file.FullName); break;
                        case var text: Check(MsiRecordSetStringW(record, i + 1, text.ToString()!), sql); break;
                    }
            }
            Check(MsiViewExecute(view, record), sql + " | " + string.Join(" | ", values));
        }
        finally { if (record != 0) MsiCloseHandle(record); MsiCloseHandle(view); }
    }

    /// <summary>Legt eine Tabelle an. Spalten in der Schreibweise "Name TYP", die ersten <paramref name="keys"/> bilden den Schlüssel.</summary>
    public void Table(string name, int keys, params string[] columns)
    {
        var names = columns.Select(c => c[..c.IndexOf(' ')]).ToArray();
        Run($"CREATE TABLE `{name}` ({string.Join(", ", columns.Select(c => $"`{c[..c.IndexOf(' ')]}` {c[(c.IndexOf(' ') + 1)..]}"))} PRIMARY KEY {string.Join(", ", names.Take(keys).Select(n => $"`{n}`"))})");
        _columns[name] = names;
    }

    private readonly Dictionary<string, string[]> _columns = [];

    public void Row(string table, params object?[] values)
    {
        var names = _columns[table];
        if (values.Length > names.Length) throw new ArgumentException($"{table}: zu viele Werte");
        Run($"INSERT INTO `{table}` ({string.Join(", ", names.Take(values.Length).Select(n => $"`{n}`"))}) VALUES ({string.Join(", ", values.Select(_ => "?"))})", values);
    }

    public void Stream(string name, string file) => Run("INSERT INTO `_Streams` (`Name`, `Data`) VALUES (?, ?)", name, new FileInfo(file));

    public void Summary(IReadOnlyDictionary<uint, object> values)
    {
        Check(MsiGetSummaryInformationW(_db, null, 20, out var info), "Kopfdaten");
        foreach (var (id, value) in values)
        {
            var time = value is DateTime d ? d.ToFileTimeUtc() : 0;
            var type = value switch { short => 2u, int => 3u, DateTime => 64u, _ => 30u };
            Check(MsiSummaryInfoSetPropertyW(info, id, type, value switch { short s => s, int i => i, _ => 0 }, ref time, value as string), "Kopfdaten " + id);
        }
        Check(MsiSummaryInfoPersist(info), "Kopfdaten speichern");
        MsiCloseHandle(info);
    }

    public void Commit() => Check(MsiDatabaseCommit(_db), "Speichern");
    public void Dispose() => MsiCloseHandle(_db);

    private static void Check(uint error, string what) { if (error != 0) throw new InvalidOperationException($"MSI-Fehler {error}: {what}"); }

    [DllImport("msi.dll", CharSet = CharSet.Unicode)] private static extern uint MsiOpenDatabaseW(string path, nint mode, out uint db);
    [DllImport("msi.dll", CharSet = CharSet.Unicode)] private static extern uint MsiDatabaseImportW(uint db, string folder, string file);
    [DllImport("msi.dll", CharSet = CharSet.Unicode)] private static extern uint MsiDatabaseOpenViewW(uint db, string sql, out uint view);
    [DllImport("msi.dll")] private static extern uint MsiViewExecute(uint view, uint record);
    [DllImport("msi.dll")] private static extern uint MsiCreateRecord(uint count);
    [DllImport("msi.dll")] private static extern uint MsiRecordSetInteger(uint record, uint field, int value);
    [DllImport("msi.dll", CharSet = CharSet.Unicode)] private static extern uint MsiRecordSetStringW(uint record, uint field, string value);
    [DllImport("msi.dll", CharSet = CharSet.Unicode)] private static extern uint MsiRecordSetStreamW(uint record, uint field, string file);
    [DllImport("msi.dll")] private static extern uint MsiDatabaseCommit(uint db);
    [DllImport("msi.dll")] private static extern uint MsiCloseHandle(uint handle);
    [DllImport("msi.dll", CharSet = CharSet.Unicode)] private static extern uint MsiGetSummaryInformationW(uint db, string? path, uint updates, out uint info);
    [DllImport("msi.dll", CharSet = CharSet.Unicode)] private static extern uint MsiSummaryInfoSetPropertyW(uint info, uint id, uint type, int number, ref long time, string? text);
    [DllImport("msi.dll")] private static extern uint MsiSummaryInfoPersist(uint info);
}

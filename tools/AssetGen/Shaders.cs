using System.Runtime.InteropServices;
using System.Text;

namespace VortexUI.AssetGen;

/// <summary>Übersetzt HLSL mit dem in Windows enthaltenen Compiler (d3dcompiler_47.dll) in .ps-Dateien für WPF.</summary>
public static class Shaders
{
    public static int Compile(string folder)
    {
        // "GlassBar" ist dieselbe Quelle wie "Glass", nur mit eingeschalteter Verformung für die Taskleiste.
        foreach (var (name, file, define, profile) in new[] { ("Glass", "Glass", "", "ps_3_0"), ("GlassBar", "Glass", "#define BAR\n", "ps_3_0"), ("Adjust", "Adjust", "", "ps_2_0") })
        {
            var source = Encoding.UTF8.GetBytes(define + File.ReadAllText(Path.Combine(folder, file + ".hlsl")));
            var result = D3DCompile(source, source.Length, name, 0, 0, "main", profile, 1 << 15 /* OPTIMIZATION_LEVEL3 */, 0, out var code, out var errors);
            if (errors is not null) Console.WriteLine(Encoding.UTF8.GetString(Read(errors)).TrimEnd('\0', '\n'));
            if (result != 0 || code is null) { Console.Error.WriteLine($"{name}: Fehler 0x{result:X8}"); return 1; }
            var bytes = Read(code);
            File.WriteAllBytes(Path.Combine(folder, name + ".ps"), bytes);
            Console.WriteLine($"{name}.ps: {bytes.Length} Byte ({profile})");
        }
        return 0;
    }

    private static byte[] Read(ID3DBlob blob)
    {
        var data = new byte[(int)blob.GetBufferSize()];
        Marshal.Copy(blob.GetBufferPointer(), data, 0, data.Length);
        return data;
    }

    [ComImport, Guid("8BA5FB08-5195-40e2-AC58-0D989C3A0102"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ID3DBlob
    {
        [PreserveSig] IntPtr GetBufferPointer();
        [PreserveSig] UIntPtr GetBufferSize();
    }

    [DllImport("d3dcompiler_47.dll")]
    private static extern int D3DCompile(byte[] source, nint size, [MarshalAs(UnmanagedType.LPStr)] string name, nint defines, nint include,
        [MarshalAs(UnmanagedType.LPStr)] string entry, [MarshalAs(UnmanagedType.LPStr)] string target, uint flags1, uint flags2, out ID3DBlob? code, out ID3DBlob? errors);
}

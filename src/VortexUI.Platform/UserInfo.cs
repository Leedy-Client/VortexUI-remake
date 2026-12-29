using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32;

namespace VortexUI.Platform;

public static class UserInfo
{
    [DllImport("secur32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetUserNameExW")]
    private static extern bool GetUserNameEx(int format, StringBuilder name, ref uint size);

    public static string DisplayName { get; } = ReadName();
    /// <summary>Bilddatei des Kontos oder null.</summary>
    public static string? PicturePath { get; } = ReadPicture();

    private static string ReadName()
    {
        uint size = 256;
        var text = new StringBuilder((int)size);
        return GetUserNameEx(3 /* NameDisplay */, text, ref size) && text.Length > 0 ? text.ToString() : Environment.UserName is { Length: > 0 } user ? user : "Benutzer";
    }

    private static string? ReadPicture()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey($@"SOFTWARE\Microsoft\Windows\CurrentVersion\AccountPicture\Users\{WindowsIdentity.GetCurrent().User?.Value}");
            foreach (var name in new[] { "Image96", "Image192", "Image64" })
                if (key?.GetValue(name) is string path && File.Exists(path)) return path;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException) { }
        return null;
    }
}

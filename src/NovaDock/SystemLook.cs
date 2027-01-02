using System.Runtime.InteropServices;

namespace NovaDock;

/// <summary>The light and the dark mode of Windows itself. NovaDock changes it only when the user asks for it.</summary>
static class SystemLook
{
    const string Key = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
    public static bool Dark => SN.SystemDark();

    public static void Set(bool dark)
    {
        try
        {
            Microsoft.Win32.Registry.SetValue(Key, "AppsUseLightTheme", dark ? 0 : 1, Microsoft.Win32.RegistryValueKind.DWord);
            Microsoft.Win32.Registry.SetValue(Key, "SystemUsesLightTheme", dark ? 0 : 1, Microsoft.Win32.RegistryValueKind.DWord);
        }
        catch { return; }
        Task.Run(() => SendMessageTimeout(0xFFFF, 0x1A, IntPtr.Zero, "ImmersiveColorSet", 2, 300, out _)); // everyone repaints; a program that hangs is skipped
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "SendMessageTimeoutW")] static extern IntPtr SendMessageTimeout(IntPtr h, int msg, IntPtr w, string l, int flags, int ms, out IntPtr res);
}

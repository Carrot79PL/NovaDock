using System.Runtime.InteropServices;

namespace NovaDock;

/// <summary>
/// The Windows key, pressed and released alone, opens our Start menu. With any other key it stays what it was (Win+E, Win+L, Win+arrows...): the key goes to Windows as it comes, only its lonely release is
/// answered differently. Instead of it Windows gets a key that does not exist (0xE8) together with Win, which is registered as a shortcut of the dock: so the menu of Windows stays closed, and the dock is
/// allowed to take the keyboard. Nothing that is typed is kept or looked at beyond "was it another key".
/// </summary>
static class WinKey
{
    public const int Id = 0xB100; const int Nothing = 0xE8; static readonly IntPtr Mark = 0x4E6F7661; // our own key presses are let through
    /// <summary>False during games, while the dock is hidden or has no Start icon: then the key belongs to Windows.</summary>
    public static volatile bool On; static bool running, alone; static Proc proc; static IntPtr hook;

    public static void Listen(IntPtr dock)
    {
        if (running || !RegisterHotKey(dock, Id, 0x8 | 0x4000, Nothing)) return; running = true; // taken: another dock is running
        new Thread(() =>
        {
            proc = Hook; var me = GetModuleHandle(null); hook = SetWindowsHookEx(13, proc, me, 0); SetTimer(IntPtr.Zero, IntPtr.Zero, 300_000, IntPtr.Zero);
            while (GetMessage(out var m, IntPtr.Zero, 0, 0) > 0) if (m.msg == 0x113 && !alone) { UnhookWindowsHookEx(hook); hook = SetWindowsHookEx(13, proc, me, 0); } // Windows drops a listener that was once too slow, without a word
        }) { IsBackground = true, Name = "Windows key", Priority = ThreadPriority.Highest }.Start();
    }

    static IntPtr Hook(int code, IntPtr w, ref KEY k)
    {
        if (code == 0 && k.extra != Mark)
        {
            bool up = (k.flags & 0x80) != 0, win = k.vk is 0x5B or 0x5C;
            if (Feed(k.vk, up, On, win && !up && Down(k.vk), win && !up && (Down(0x10) || Down(0x11) || Down(0x12))))
            {
                keybd_event(Nothing, 0, 0, Mark); keybd_event(Nothing, 0, 2, Mark); keybd_event((byte)k.vk, 0, 1 | 2, Mark); return 1;
            }
        }
        return CallNextHookEx(hook, code, w, ref k);
    }
    /// <summary>True: this is the release of a Windows key that was pressed alone.</summary>
    internal static bool Feed(int vk, bool up, bool on, bool repeat, bool others)
    {
        if (vk is 0x5B or 0x5C) { if (!up) { if (!repeat) alone = on && !others; return false; } bool yes = alone && on; alone = false; return yes; }
        if (!up) alone = false; return false;
    }
    static bool Down(int vk) => (GetAsyncKeyState(vk) & 0x8000) != 0;
    /// <summary>The menu of Windows itself, past our own listening.</summary>
    public static void Original() { keybd_event(0x5B, 0, 1, Mark); keybd_event(0x5B, 0, 1 | 2, Mark); }

    delegate IntPtr Proc(int code, IntPtr w, ref KEY k);
    [StructLayout(LayoutKind.Sequential)] struct KEY { public int vk, scan, flags, time; public IntPtr extra; } [StructLayout(LayoutKind.Sequential)] struct MSG { public IntPtr h; public int msg; public IntPtr w, l; public int time, x, y; }
    [DllImport("user32.dll", EntryPoint = "SetWindowsHookExW")] static extern IntPtr SetWindowsHookEx(int id, Proc p, IntPtr mod, int thread); [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr h);
    [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr h, int code, IntPtr w, ref KEY k); [DllImport("user32.dll", EntryPoint = "GetMessageW")] static extern int GetMessage(out MSG m, IntPtr h, int a, int b);
    [DllImport("user32.dll")] static extern IntPtr SetTimer(IntPtr h, IntPtr id, int ms, IntPtr f); [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vk); [DllImport("user32.dll")] static extern void keybd_event(byte vk, byte scan, int flags, IntPtr extra);
    [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr h, int id, int mods, int vk); [DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetModuleHandleW")] static extern IntPtr GetModuleHandle(string n);
}

using System.Runtime.InteropServices;

namespace NovaDock;

/// <summary>On a screen in HDR mode Windows shows the white of ordinary programs brighter than 1.0; this tells how much (1 = 80 nits).</summary>
static class SdrWhite
{
    public static float Of(string gdiName)
    {
        try
        {
            if (GetDisplayConfigBufferSizes(2, out int np, out int nm) != 0) return 1;
            var paths = new byte[np * 72]; var modes = new byte[nm * 64];
            if (QueryDisplayConfig(2, ref np, paths, ref nm, modes, IntPtr.Zero) != 0) return 1;
            for (int i = 0; i < np; i++)
            {
                int o = i * 72; // DISPLAYCONFIG_PATH_INFO: source adapter (8), source id (4), mode (4), flags (4), target adapter (8), target id (4) ...
                var n = new SourceName { type = 1, size = Marshal.SizeOf<SourceName>(), adapter = BitConverter.ToInt64(paths, o), id = BitConverter.ToInt32(paths, o + 8) };
                if (DisplayConfigGetDeviceInfo(ref n) != 0 || n.name != gdiName) continue;
                var w = new WhiteLevel { type = 11, size = Marshal.SizeOf<WhiteLevel>(), adapter = BitConverter.ToInt64(paths, o + 20), id = BitConverter.ToInt32(paths, o + 28) };
                if (DisplayConfigGetDeviceInfo(ref w) == 0 && w.level > 0) return w.level / 1000f;
            }
        }
        catch { }
        return 1;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4, CharSet = CharSet.Unicode)] struct SourceName { public int type, size; public long adapter; public int id; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string name; }
    [StructLayout(LayoutKind.Sequential, Pack = 4)] struct WhiteLevel { public int type, size; public long adapter; public int id; public int level; }
    [DllImport("user32.dll")] static extern int GetDisplayConfigBufferSizes(int flags, out int paths, out int modes);
    [DllImport("user32.dll")] static extern int QueryDisplayConfig(int flags, ref int paths, [Out] byte[] p, ref int modes, [Out] byte[] m, IntPtr topology);
    [DllImport("user32.dll")] static extern int DisplayConfigGetDeviceInfo(ref SourceName n);
    [DllImport("user32.dll")] static extern int DisplayConfigGetDeviceInfo(ref WhiteLevel w);
}

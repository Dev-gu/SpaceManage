using System.Runtime.InteropServices;

namespace SpaceManage.Core;

/// <summary>Windows Recycle Bin (shell API). On macOS/Linux the Trash is a normal folder location in the catalog.</summary>
public static class RecycleBin
{
    public static (long Bytes, long Items) Query()
    {
        var info = new Native.SHQUERYRBINFO { cbSize = Marshal.SizeOf<Native.SHQUERYRBINFO>() };
        int hr = Native.SHQueryRecycleBin(null, ref info);
        return hr == 0 ? (info.i64Size, info.i64NumItems) : (0, 0);
    }

    public static bool Empty()
    {
        int hr = Native.SHEmptyRecycleBin(IntPtr.Zero, null,
            Native.SHERB_NOCONFIRMATION | Native.SHERB_NOPROGRESSUI | Native.SHERB_NOSOUND);
        return hr == 0 || hr == unchecked((int)0x8000FFFF); // E_UNEXPECTED = already empty
    }
}

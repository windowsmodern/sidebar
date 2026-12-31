using System;
using System.Runtime.InteropServices;

namespace DesktopInit
{
    internal static class NativeMethods
    {
        internal const int SHCNE_UPDATEDIR = 0x00001000;
        internal const int SHCNE_ASSOCCHANGED = 0x08000000;
        internal const uint SHCNF_PATHW = 0x0005;

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        internal static extern void SHChangeNotify(int eventId, uint flags, string item1, IntPtr item2);
    }
}

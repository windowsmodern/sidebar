using System;
using System.Runtime.InteropServices;

namespace WindowsModern.UserTile
{
    /// <summary>
    /// Locks the current interactive session, matching the Win+L experience while keeping
    /// the user signed in. On Windows XP this opens the Welcome screen when Fast User
    /// Switching is enabled; on Vista/7 it locks the workstation and offers account switching;
    /// on Windows 8 and later it enters the lock screen. The session is never disconnected,
    /// so display mode, DPI and the user's running applications are left undisturbed.
    /// </summary>
    public static class UserSwitchHelper
    {
        private const byte VK_LWIN = 0x5B;
        private const byte VK_L = 0x4C;
        private const uint KEYEVENTF_EXTENDEDKEY = 0x0001;
        private const uint KEYEVENTF_KEYUP = 0x0002;

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool LockWorkStation();

        [DllImport("user32.dll", SetLastError = true)]
        private static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, UIntPtr dwExtraInfo);

        /// <summary>
        /// Locks the workstation exactly like pressing Win+L. Returns true when the Windows
        /// lock API accepted the request, or when the synthetic Win+L fallback was sent.
        /// Deliberately does not call WTSDisconnectSession or WTSLogoffSession: disconnecting
        /// tears down the console display and causes the slow black-screen/mode-change.
        /// </summary>
        public static bool SwitchUser()
        {
            if (TryLockWorkStation()) return true;
            return TrySendWinL();
        }

        private static bool TryLockWorkStation()
        {
            try
            {
                if (LockWorkStation()) return true;
            }
            catch (DllNotFoundException) { }
            catch (EntryPointNotFoundException) { }
            catch (Exception) { }
            return false;
        }

        /// <summary>Compatibility fallback for restricted builds where LockWorkStation is unavailable.</summary>
        private static bool TrySendWinL()
        {
            try
            {
                keybd_event(VK_LWIN, 0, KEYEVENTF_EXTENDEDKEY, UIntPtr.Zero);
                keybd_event(VK_L, 0, KEYEVENTF_EXTENDEDKEY, UIntPtr.Zero);
                keybd_event(VK_L, 0, KEYEVENTF_KEYUP | KEYEVENTF_EXTENDEDKEY, UIntPtr.Zero);
                keybd_event(VK_LWIN, 0, KEYEVENTF_KEYUP | KEYEVENTF_EXTENDEDKEY, UIntPtr.Zero);
                return true;
            }
            catch (DllNotFoundException) { }
            catch (EntryPointNotFoundException) { }
            catch (Exception) { }
            return false;
        }
    }
}

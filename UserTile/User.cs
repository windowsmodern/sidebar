using System;
using System.Security.Principal;

namespace WindowsModern.UserTile
{
    public class UserUtils
    {
        public static string GetUserName()
        {
            return Environment.UserName;
        }

        public static string GetUser()
        {
            try
            {
                WindowsIdentity identity = WindowsIdentity.GetCurrent();
                if (identity != null) return identity.Name;
            }
            catch { }
            return Environment.UserDomainName + "\\" + Environment.UserName;
        }

        public static string GetUserSid()
        {
            using (WindowsIdentity identity = WindowsIdentity.GetCurrent())
                return identity.User.Value;
        }

        /// <summary>
        /// Gets the best existing account picture for the current user (Vista/7/8/10 compatible).
        /// Returns null when no picture file can be found; callers provide the stock user artwork.
        /// </summary>
        public static string GetAccountPicturePath(string sid = null)
        {
            return UserPictureResolver.GetAccountPicturePath(null, null, sid);
        }

        public static byte [] GetAccountPictureBytes(string sid = null)
        {
            return UserPictureResolver.GetAccountPictureBytes(null, null, sid);
        }
    }
}

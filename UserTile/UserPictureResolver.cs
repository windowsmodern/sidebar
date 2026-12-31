using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Xml;
using Microsoft.Win32;

namespace WindowsModern.UserTile
{
    /// <summary>
    /// Resolves the current user's persistent account picture on Windows Vista, 7, 8/8.1 and 10+.
    /// On Vista/7 the authoritative UserTile photo is embedded in the user's Windows Contact;
    /// the generated %TEMP%\&lt;user&gt;.bmp file is only a disposable cache and is never used.
    /// </summary>
    public static class UserPictureResolver
    {
        private const string ContactNamespace = "http://schemas.microsoft.com/Contact";
        private const string UserTileLabel = "UserTile";

        private static readonly string[] AccountPictureValueNames = new[]
        {
            "Source", "Image240", "Image200", "Image176", "Image96", "Image64", "Image48", "Image32"
        };

        private static readonly string[] ImageExtensions = new[] { ".bmp", ".png", ".jpg", ".jpeg" };

        [DllImport("shell32.dll", EntryPoint = "#261", CharSet = CharSet.Unicode, PreserveSig = false)]
        private static extern void NativeGetUserTilePath(string username, uint flags, StringBuilder path, int maxLength);

        /// <summary>
        /// Returns the best persistent account picture as a filesystem path when one is available.
        /// Vista/7 UserTile photos are stored inside a contact file and are obtained via GetAccountPictureBytes.
        /// </summary>
        public static string GetAccountPicturePath(string userName = null, string domainName = null, string sid = null)
        {
            foreach (string candidate in GetCandidatePaths(userName, domainName, sid))
                return candidate;
            return null;
        }

        /// <summary>
        /// Returns the persistent account picture image bytes, or null when no usable picture exists.
        /// Never reads the disposable Temp bitmap cache.
        /// </summary>
        public static byte[] GetAccountPictureBytes(string userName = null, string domainName = null, string sid = null)
        {
            // Windows Vista and Windows 7 save the real user tile (including custom pictures) as a
            // Base64 BMP in %USERPROFILE%\Contacts\*.contact, in the photo labelled "UserTile".
            // This is also the source of %LOCALAPPDATA%\Temp\<user>.bmp, but survives Temp cleanup
            // and profile picture changes.
            if (IsVistaOr7())
            {
                byte[] embedded = GetContactsUserTileBytes(userName);
                if (embedded != null) return embedded;
            }

            foreach (string path in GetCandidatePaths(userName, domainName, sid))
            {
                try
                {
                    byte[] bytes = File.ReadAllBytes(path);
                    if (IsSupportedImage(bytes)) return bytes;
                }
                catch { }
            }

            return null;
        }

        /// <summary>Returns existing, non-empty persistent picture file candidates in preference order.</summary>
        public static IList<string> GetCandidatePaths(string userName = null, string domainName = null, string sid = null)
        {
            if (string.IsNullOrWhiteSpace(userName)) userName = Environment.UserName;
            if (string.IsNullOrWhiteSpace(domainName)) domainName = Environment.UserDomainName;
            List<string> candidates = new List<string>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            Action<string> add = delegate(string value)
            {
                string path = NormalizeExistingFile(value);
                if (path != null && !IsTransientPath(path) && seen.Add(path)) candidates.Add(path);
            };

            string currentSid = string.IsNullOrWhiteSpace(sid) ? GetCurrentSid() : sid;

            // Windows 8/8.1/10 per-SID picture store. Source is the originally selected image;
            // Image240..Image32 are shell-generated square pictures, largest first.
            if (!string.IsNullOrWhiteSpace(currentSid))
            {
                foreach (RegistryView view in GetRegistryViews())
                {
                    try
                    {
                        using (RegistryKey baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view))
                        using (RegistryKey key = baseKey.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\AccountPicture\Users\" + currentSid))
                        {
                            if (key == null) continue;
                            foreach (string valueName in AccountPictureValueNames)
                            {
                                object value = key.GetValue(valueName);
                                string text = value as string;
                                if (!string.IsNullOrWhiteSpace(text)) add(text);
                            }
                        }
                    }
                    catch { }
                }
            }

            // Account picture hints used by Windows Live and some configurations.
            string[] hintNames = new[] { userName, domainName + Path.DirectorySeparatorChar + userName, currentSid };
            foreach (RegistryView view in GetRegistryViews())
            {
                try
                {
                    using (RegistryKey baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view))
                    {
                        foreach (string hintName in hintNames)
                        {
                            if (string.IsNullOrWhiteSpace(hintName)) continue;
                            try
                            {
                                using (RegistryKey key = baseKey.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Hints\" + hintName))
                                {
                                    if (key == null) continue;
                                    foreach (string valueName in new[] { "PictureSource", "Source" })
                                    {
                                        object value = key.GetValue(valueName);
                                        string text = value as string;
                                        if (!string.IsNullOrWhiteSpace(text)) add(text);
                                    }
                                }
                            }
                            catch { }
                        }
                    }
                }
                catch { }
            }

            // Shell user-tile path (Vista/7). Never call ordinal 261 on XP. Its normal result is the
            // transient Temp cache, which Normalize/IsTransientPath rejects. Any non-temporary path is kept.
            if (Environment.OSVersion.Version.Major >= 6)
            {
                string[] shellNames = new[] { userName, domainName + Path.DirectorySeparatorChar + userName };
                foreach (string requestedName in shellNames)
                {
                    try
                    {
                        StringBuilder buffer = new StringBuilder(1024);
                        NativeGetUserTilePath(requestedName, 0x80000000u, buffer, buffer.Capacity);
                        add(buffer.ToString());
                    }
                    catch { }
                }
            }

            // Persistent account picture files (Windows 8+ and a few Vista/7 configurations).
            string commonData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
            string commonPictures = Path.Combine(commonData, @"Microsoft\User Account Pictures");
            foreach (string extension in ImageExtensions) add(Path.Combine(commonPictures, userName + extension));
            add(Path.Combine(commonPictures, userName.ToLowerInvariant() + ".bmp"));

            // Some .dat files contain an embedded path to the original persistent picture.
            foreach (string datName in new[] { userName + ".dat", domainName + "+" + userName + ".dat" })
            {
                try
                {
                    string datPath = Path.Combine(commonPictures, datName);
                    if (File.Exists(datPath)) add(ExtractPicturePathFromDat(datPath));
                }
                catch { }
            }

            // Windows 8/10 per-user account picture folders. Newest image first.
            string localData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string[] perUserFolders = new[]
            {
                Path.Combine(localData, @"Microsoft\Account Pictures"),
                Path.Combine(localData, @"Microsoft\Windows\AccountPictures")
            };
            foreach (string folder in perUserFolders)
            {
                try
                {
                    if (!Directory.Exists(folder)) continue;
                    foreach (string file in Directory.GetFiles(folder).OrderByDescending(f => File.GetLastWriteTimeUtc(f)))
                    {
                        string extension = Path.GetExtension(file);
                        if (ImageExtensions.Any(e => string.Equals(e, extension, StringComparison.OrdinalIgnoreCase))) add(file);
                    }
                }
                catch { }
            }

            // Windows 8+ public account pictures (used by some upgraded/default accounts).
            try
            {
                string publicParent = Path.GetDirectoryName(Environment.GetFolderPath(Environment.SpecialFolder.CommonDocuments));
                if (!string.IsNullOrWhiteSpace(publicParent))
                {
                    string publicPictures = Path.Combine(publicParent, "Account Pictures");
                    foreach (string extension in ImageExtensions) add(Path.Combine(publicPictures, userName + extension));
                }
            }
            catch { }

            return candidates;
        }

        private static bool IsVistaOr7()
        {
            Version version = Environment.OSVersion.Version;
            return version.Major == 6 && version.Minor <= 1;
        }

        private static RegistryView[] GetRegistryViews()
        {
            // No compiler-generated iterators: Windows 7's original .NET 4.0 runtime lacks
            // Environment.CurrentManagedThreadId used by newer Roslyn iterator lowering.
            return new[] { RegistryView.Default, RegistryView.Registry64, RegistryView.Registry32 };
        }

        private static byte[] GetContactsUserTileBytes(string requestedUserName)
        {
            try
            {
                string currentUserName = Environment.UserName;
                string userName = requestedUserName;
                if (!string.IsNullOrWhiteSpace(userName))
                {
                    int slash = userName.LastIndexOf('\\');
                    if (slash >= 0) userName = userName.Substring(slash + 1);
                    int at = userName.IndexOf('@');
                    if (at >= 0) userName = userName.Substring(0, at);
                }
                // This is the signed-in user's self contact. Do not return that photo for a different account.
                if (!string.IsNullOrWhiteSpace(userName) && !string.Equals(userName, currentUserName, StringComparison.OrdinalIgnoreCase))
                    return null;

                string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                if (string.IsNullOrWhiteSpace(profile)) return null;
                string contactsDirectory = Path.Combine(profile, "Contacts");
                if (!Directory.Exists(contactsDirectory)) return null;

                // The self contact is normally named after the signed-in user. If the profile was
                // renamed, fall back to other .contact files in this user's own Contacts folder.
                string preferred = Path.Combine(contactsDirectory, currentUserName + ".contact");
                if (File.Exists(preferred))
                {
                    byte[] bytes = ReadUserTilePhotoFromContact(preferred);
                    if (bytes != null) return bytes;
                }

                string[] files = Directory.GetFiles(contactsDirectory, "*.contact");
                Array.Sort(files, delegate(string left, string right)
                {
                    DateTime leftTime = File.GetLastWriteTimeUtc(left);
                    DateTime rightTime = File.GetLastWriteTimeUtc(right);
                    return rightTime.CompareTo(leftTime);
                });
                foreach (string file in files)
                {
                    if (string.Equals(file, preferred, StringComparison.OrdinalIgnoreCase)) continue;
                    byte[] bytes = ReadUserTilePhotoFromContact(file);
                    if (bytes != null) return bytes;
                }
            }
            catch { }
            return null;
        }

        private static byte[] ReadUserTilePhotoFromContact(string contactPath)
        {
            try
            {
                XmlReaderSettings settings = new XmlReaderSettings();
                settings.DtdProcessing = DtdProcessing.Prohibit;
                settings.XmlResolver = null;
                settings.IgnoreComments = true;
                XmlDocument document = new XmlDocument();
                document.XmlResolver = null;
                using (FileStream stream = new FileStream(contactPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (XmlReader reader = XmlReader.Create(stream, settings))
                    document.Load(reader);

                XmlNodeList photos = document.GetElementsByTagName("Photo", ContactNamespace);
                foreach (XmlNode photo in photos)
                {
                    bool isUserTile = false;
                    XmlNode valueNode = null;
                    foreach (XmlNode child in photo.ChildNodes)
                    {
                        if (child.NodeType != XmlNodeType.Element) continue;
                        if (child.LocalName == "Value" && child.NamespaceURI == ContactNamespace)
                            valueNode = child;
                        else if (child.LocalName == "Label" && child.NamespaceURI == ContactNamespace &&
                                 string.Equals(child.InnerText.Trim(), UserTileLabel, StringComparison.OrdinalIgnoreCase))
                            isUserTile = true;
                        else if (child.LocalName == "LabelCollection" && child.NamespaceURI == ContactNamespace)
                        {
                            foreach (XmlNode label in child.ChildNodes)
                            {
                                if (label.NodeType == XmlNodeType.Element && label.LocalName == "Label" &&
                                    label.NamespaceURI == ContactNamespace &&
                                    string.Equals(label.InnerText.Trim(), UserTileLabel, StringComparison.OrdinalIgnoreCase))
                                {
                                    isUserTile = true;
                                    break;
                                }
                            }
                        }
                    }
                    if (!isUserTile || valueNode == null) continue;
                    try
                    {
                        byte[] image = Convert.FromBase64String(valueNode.InnerText);
                        if (IsSupportedImage(image)) return image;
                    }
                    catch { }
                }
            }
            catch { }
            return null;
        }

        private static bool IsSupportedImage(byte[] data)
        {
            if (data == null || data.Length < 4) return false;
            // BMP ("BM")
            if (data[0] == 0x42 && data[1] == 0x4D) return data.Length >= 26;
            // PNG
            if (data[0] == 0x89 && data[1] == 0x50 && data[2] == 0x4E && data[3] == 0x47) return data.Length >= 24;
            // JPEG
            if (data[0] == 0xFF && data[1] == 0xD8 && data[2] == 0xFF) return data.Length >= 4;
            // GIF87a / GIF89a
            if (data[0] == 0x47 && data[1] == 0x49 && data[2] == 0x46 && data[3] == 0x38) return data.Length >= 14;
            // TIFF little/big endian
            if ((data[0] == 0x49 && data[1] == 0x49 && data[2] == 0x2A && data[3] == 0x00) ||
                (data[0] == 0x4D && data[1] == 0x4D && data[2] == 0x00 && data[3] == 0x2A)) return data.Length >= 8;
            return false;
        }

        private static string GetCurrentSid()
        {
            try
            {
                using (WindowsIdentity identity = WindowsIdentity.GetCurrent())
                {
                    if (identity.User != null) return identity.User.Value;
                }
            }
            catch { }
            return null;
        }

        private static bool IsTransientPath(string fullPath)
        {
            try
            {
                string localTemp = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Temp");
                foreach (string temp in new[] { Path.GetTempPath(), Environment.GetEnvironmentVariable("TEMP"), localTemp })
                {
                    if (string.IsNullOrWhiteSpace(temp)) continue;
                    string directory = Path.GetFullPath(temp).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
                    if (fullPath.StartsWith(directory, StringComparison.OrdinalIgnoreCase)) return true;
                }
            }
            catch { }
            return false;
        }

        private static string NormalizeExistingFile(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return null;
            try
            {
                string expanded = Environment.ExpandEnvironmentVariables(value.Trim().Trim('"'));
                if (expanded.Length == 0) return null;
                string fullPath = Path.GetFullPath(expanded);
                FileInfo info = new FileInfo(fullPath);
                return info.Exists && info.Length > 0 ? info.FullName : null;
            }
            catch { return null; }
        }

        private static string ExtractPicturePathFromDat(string datPath)
        {
            try
            {
                byte[] data = File.ReadAllBytes(datPath);
                if (data.Length == 0) return null;
                byte[] pattern = new byte[] { 0x62, 0, 0x6d, 0, 0x70, 0 }; // UTF-16LE "bmp"
                int start = 0;
                while (start >= 0 && start < data.Length)
                {
                    int position = IndexOf(data, pattern, start);
                    if (position < 0 || position + 16 > data.Length) return null;
                    int byteLength = BitConverter.ToInt32(data, position + 12) - 2;
                    if (byteLength > 0 && byteLength <= 32768 && position + 16 + byteLength <= data.Length)
                    {
                        string path = Encoding.Unicode.GetString(data, position + 16, byteLength).Trim(new char[] { ' ', '\0', '\r', '\n' });
                        string existing = NormalizeExistingFile(path);
                        if (existing != null) return existing;
                    }
                    start = position + 1;
                }
            }
            catch { }
            return null;
        }

        private static int IndexOf(byte[] data, byte[] pattern, int start)
        {
            int max = data.Length - pattern.Length;
            for (int i = start; i <= max; i++)
            {
                bool match = true;
                for (int j = 0; j < pattern.Length; j++)
                {
                    if (data[i + j] != pattern[j]) { match = false; break; }
                }
                if (match) return i;
            }
            return -1;
        }
    }
}

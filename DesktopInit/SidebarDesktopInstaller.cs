using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace DesktopInit
{
    public sealed class SidebarDesktopInitResult
    {
        public string DesktopIniPath { get; internal set; }
        public string DirectoryPath { get; internal set; }
        public int ManagedEntryCount { get; internal set; }
        public bool RemovedFile { get; internal set; }
        public bool AlreadyAbsent { get; internal set; }
    }

    /// <summary>
    /// Installs or removes the desktop.ini layout used by the Sidebar installer.
    /// The localized names come from native RC string resources in Resources.dll.
    /// </summary>
    public static class SidebarDesktopInstaller
    {
        public const string ShellClassInfoSection = ".ShellClassInfo";
        public const string LocalizedFileNamesSection = "LocalizedFileNames";
        public const string StateSection = "Sidebar.DesktopInit";
        public const string LocalizedResourceNameKey = "LocalizedResourceName";
        public const string DefaultResourceReference = "Resources.dll";
        public const int FolderResourceId = 101;

        private sealed class ResourceName
        {
            public string FileName;
            public int StringId;
            public ResourceName(string fileName, int stringId) { FileName = fileName; StringId = stringId; }
        }

        // Setup Factory installs these executables and shortcuts. Including both sets is harmless:
        // [LocalizedFileNames] only affects entries that exist in the directory holding desktop.ini.
        private static readonly ResourceName[] Names = new[]
        {
            new ResourceName("Sidebar.exe", 101),
            new ResourceName("SGStore.exe", 102),
            new ResourceName("SGPkgMgr.exe", 103),
            new ResourceName("TileManager.exe", 104),
            new ResourceName("SGInstall.exe", 105),
            new ResourceName("uninstall.exe", 106),
            new ResourceName("Sidebar.lnk", 101),
            new ResourceName("Gadget Store.lnk", 102),
            new ResourceName("Package Manager.lnk", 103),
            new ResourceName("Tile Manager.lnk", 104),
            new ResourceName("Gadget Installer.lnk", 105),
            new ResourceName("Sidebar Gadget Installer.lnk", 105),
            new ResourceName("Uninstall Sidebar.lnk", 106),
            new ResourceName("Uninstall.lnk", 106)
        };

        public static int ManagedEntryCount { get { return Names.Length; } }

        private static string ResourceValue(string resourceReference, int stringId)
        {
            // Forward slashes address the same module but avoid Explorer reusing a stale
            // language choice cached for an installed backslash path (for example after upgrade).
            string moduleReference = resourceReference.Replace('\\', '/');
            return "@" + moduleReference + ",-" + stringId.ToString(CultureInfo.InvariantCulture);
        }

        public static string NormalizeResourceReference(string resourceReference)
        {
            if (string.IsNullOrWhiteSpace(resourceReference))
                return DefaultResourceReference;
            string normalized = resourceReference.Trim();
            if (normalized.StartsWith("@"))
                normalized = normalized.Substring(1);
            while (normalized.StartsWith("\""))
                normalized = normalized.Substring(1);
            while (normalized.EndsWith("\""))
                normalized = normalized.Substring(0, normalized.Length - 1);
            if (normalized.Length == 0)
                throw new ArgumentException("The resource reference cannot be empty.");
            if (normalized.IndexOfAny(new[] { '\r', '\n' }) >= 0)
                throw new ArgumentException("The resource reference cannot contain line breaks.");
            return normalized;
        }

        private static string ResolveResource(string directory, string resourceReference)
        {
            string normalized = NormalizeResourceReference(resourceReference);
            string expanded = Environment.ExpandEnvironmentVariables(normalized.Replace('/', Path.DirectorySeparatorChar));
            string candidate = Path.IsPathRooted(expanded) ? expanded : Path.Combine(directory, expanded);
            string resolved = Path.GetFullPath(candidate);
            if (!File.Exists(resolved))
                throw new FileNotFoundException("Resource module not found: " + resolved + ". Build Resources.dll or pass --resources <reference>.", resolved);
            // SHLoadIndirectString/Explorer expects a module path in @module,-resource. Store the
            // resolved absolute path so desktop.ini does not depend on the process working directory.
            return resolved;
        }

        private static void NotifyDirectory(string directory)
        {
            try
            {
                NativeMethods.SHChangeNotify(NativeMethods.SHCNE_UPDATEDIR, NativeMethods.SHCNF_PATHW, directory, IntPtr.Zero);
                NativeMethods.SHChangeNotify(NativeMethods.SHCNE_ASSOCCHANGED, 0, null, IntPtr.Zero);
            }
            catch
            {
                // Explorer notification is best effort; the files on disk are already updated.
            }
        }

        private static bool ParseBool(string value)
        {
            return string.Equals(value, "1", StringComparison.Ordinal) || string.Equals(value, "true", StringComparison.OrdinalIgnoreCase);
        }

        private static int ParseInt(string value)
        {
            int result;
            if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out result))
                return 0;
            return result;
        }

        public static SidebarDesktopInitResult Install(string directory, string resourceReference)
        {
            if (string.IsNullOrWhiteSpace(directory))
                throw new ArgumentException("Install directory is required.");
            string target = Path.GetFullPath(directory);
            if (!Directory.Exists(target))
                throw new DirectoryNotFoundException("Install directory not found: " + target);
            string resource = ResolveResource(target, resourceReference);

            string iniPath = Path.Combine(target, "desktop.ini");
            bool iniExisted = File.Exists(iniPath);
            FileAttributes iniAttributes = iniExisted ? File.GetAttributes(iniPath) : FileAttributes.Normal;
            DesktopIniDocument document = iniExisted ? DesktopIniDocument.Load(iniPath) : DesktopIniDocument.CreateNew();
            bool alreadyManaged = ParseBool(document.Get(StateSection, "Managed"));

            if (!alreadyManaged)
            {
                document.Set(StateSection, "Managed", "1");
                document.Set(StateSection, "IniExisted", iniExisted ? "1" : "0");
                document.Set(StateSection, "OriginalIniAttributes", ((int)iniAttributes).ToString(CultureInfo.InvariantCulture));
                document.Set(StateSection, "FolderAttributesAdded", "0");
            }

            document.Set(StateSection, "ResourceReference", resource);
            document.Set(ShellClassInfoSection, LocalizedResourceNameKey, ResourceValue(resource, FolderResourceId));
            foreach (ResourceName entry in Names)
                document.Set(LocalizedFileNamesSection, entry.FileName, ResourceValue(resource, entry.StringId));

            // Explorer requires desktop.ini to be hidden + system. The desktopini reference
            // marks the customized parent folder as System; only add bits and remember
            // which ones we added so uninstall can restore the original attributes.
            FileAttributes folderAttributes = File.GetAttributes(target);
            int addedMask = 0;
            if (alreadyManaged)
                addedMask = ParseInt(document.Get(StateSection, "FolderAttributesAdded"));
            FileAttributes desired = FileAttributes.System;
            FileAttributes missing = desired & ~folderAttributes;
            if (missing != (FileAttributes)0)
            {
                addedMask |= (int)missing;
                File.SetAttributes(target, folderAttributes | missing);
            }
            document.Set(StateSection, "FolderAttributesAdded", addedMask.ToString(CultureInfo.InvariantCulture));

            document.Save(iniPath);
            FileAttributes writtenAttributes = File.GetAttributes(iniPath);
            FileAttributes wanted = writtenAttributes | FileAttributes.Hidden | FileAttributes.System;
            wanted = (FileAttributes)((int)wanted & ~(int)FileAttributes.Normal);
            if (wanted != writtenAttributes)
                File.SetAttributes(iniPath, wanted);

            NotifyDirectory(target);
            return new SidebarDesktopInitResult
            {
                DesktopIniPath = iniPath,
                DirectoryPath = target,
                ManagedEntryCount = Names.Length,
                RemovedFile = false,
                AlreadyAbsent = false
            };
        }

        public static SidebarDesktopInitResult Uninstall(string directory)
        {
            if (string.IsNullOrWhiteSpace(directory))
                throw new ArgumentException("Install directory is required.");
            string target = Path.GetFullPath(directory);
            if (!Directory.Exists(target))
                throw new DirectoryNotFoundException("Install directory not found: " + target);
            string iniPath = Path.Combine(target, "desktop.ini");
            if (!File.Exists(iniPath))
            {
                return new SidebarDesktopInitResult
                {
                    DesktopIniPath = iniPath,
                    DirectoryPath = target,
                    ManagedEntryCount = 0,
                    RemovedFile = false,
                    AlreadyAbsent = true
                };
            }

            DesktopIniDocument document = DesktopIniDocument.Load(iniPath);
            if (!ParseBool(document.Get(StateSection, "Managed")))
                throw new InvalidOperationException("desktop.ini is not managed by Sidebar DesktopInit: " + iniPath);

            string resource = NormalizeResourceReference(document.Get(StateSection, "ResourceReference"));
            foreach (ResourceName entry in Names)
                document.Remove(LocalizedFileNamesSection, entry.FileName);
            string folderName = document.Get(ShellClassInfoSection, LocalizedResourceNameKey);
            if (folderName != null && string.Equals(folderName.Trim().Replace('\\', '/'), ResourceValue(resource, FolderResourceId), StringComparison.OrdinalIgnoreCase))
                document.Remove(ShellClassInfoSection, LocalizedResourceNameKey);

            bool iniExisted = ParseBool(document.Get(StateSection, "IniExisted"));
            int originalIniAttributes = ParseInt(document.Get(StateSection, "OriginalIniAttributes"));
            int addedMask = ParseInt(document.Get(StateSection, "FolderAttributesAdded"));
            document.RemoveSection(StateSection);

            bool removedFile = false;
            // If DesktopInit created the file and removed its last entry, remove the file too.
            // A pre-existing desktop.ini is kept even when empty; unknown user content is never discarded.
            if (document.IsEmpty && !iniExisted)
            {
                File.SetAttributes(iniPath, FileAttributes.Normal);
                File.Delete(iniPath);
                removedFile = true;
            }
            else
            {
                document.Save(iniPath);
                if (iniExisted)
                    File.SetAttributes(iniPath, (FileAttributes)originalIniAttributes);
            }

            if (addedMask != 0)
            {
                FileAttributes folderAttributes = File.GetAttributes(target);
                FileAttributes cleared = (FileAttributes)((int)folderAttributes & ~addedMask);
                if (cleared != folderAttributes)
                    File.SetAttributes(target, cleared);
            }

            NotifyDirectory(target);
            return new SidebarDesktopInitResult
            {
                DesktopIniPath = iniPath,
                DirectoryPath = target,
                ManagedEntryCount = Names.Length,
                RemovedFile = removedFile,
                AlreadyAbsent = false
            };
        }
    }
}

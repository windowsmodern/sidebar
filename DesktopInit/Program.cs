using System;
using System.IO;
using System.Reflection;
using System.Text;
using Microsoft.Win32.Init;

namespace DesktopInit
{
    internal sealed class UsageException : Exception
    {
        public UsageException(string message) : base(message) { }
    }

    class Program
    {
        private const int ExitSuccess = 0;
        private const int ExitUsage = 1;
        private const int ExitFailure = 2;

        static int Main(string[] args)
        {
            try { return Run(args); }
            catch (UsageException ex)
            {
                Console.Error.WriteLine("DesktopInit: " + ex.Message);
                Console.Error.WriteLine("Run DesktopInit.exe --help for usage.");
                return ExitUsage;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("DesktopInit: " + ex.Message);
                return ExitFailure;
            }
        }

        private static string DefaultDirectory()
        {
            string location = Assembly.GetExecutingAssembly().Location;
            string directory = Path.GetDirectoryName(location);
            if (string.IsNullOrEmpty(directory)) directory = AppDomain.CurrentDomain.BaseDirectory;
            return directory;
        }

        private static int Run(string[] args)
        {
            if (args.Length == 0) return RunInstall(new string[0]);
            string command = args[0].ToLowerInvariant();
            if (command == "--help" || command == "-h" || command == "/?" || command == "help")
            {
                PrintUsage();
                return ExitSuccess;
            }
            if (command == "install" || command == "init" || command == "apply") return RunInstall(Slice(args, 1));
            if (command == "uninstall" || command == "clean") return RunUninstall(Slice(args, 1));
            if (command == "set") return RunSet(Slice(args, 1));
            if (command == "delete-key") return RunDeleteKey(Slice(args, 1));
            if (command == "show") return RunShow(Slice(args, 1));
            // Setup Factory SetDesktopInit calls: DesktopInit.exe "<inipath>" "<section>" "<key>" "<value>".
            if (args.Length == 4) return RunRawSet(args);
            // Convenience for installer command lines: DesktopInit.exe "%AppFolder%".
            return RunInstall(args);
        }

        private static string[] Slice(string[] args, int start)
        {
            string[] result = new string[args.Length - start];
            Array.Copy(args, start, result, 0, result.Length);
            return result;
        }

        private static int RunInstall(string[] args)
        {
            string directory = null;
            string resources = SidebarDesktopInstaller.DefaultResourceReference;
            bool quiet = false;
            for (int i = 0; i < args.Length; i ++)
            {
                string arg = args[i];
                if (arg == "--quiet" || arg == "-q") quiet = true;
                else if (arg == "--resources")
                {
                    if (i + 1 >= args.Length) throw new UsageException("--resources requires a value.");
                    resources = args[++ i];
                }
                else if (arg.StartsWith("--resources=")) resources = arg.Substring("--resources=".Length);
                else if (arg.StartsWith("-")) throw new UsageException("Unknown option: " + arg);
                else if (directory == null) directory = arg;
                else throw new UsageException("Unexpected argument: " + arg);
            }
            if (directory == null) directory = DefaultDirectory();
            SidebarDesktopInitResult result = SidebarDesktopInstaller.Install(directory, resources);
            if (!quiet) Console.WriteLine("DesktopInit: installed Sidebar desktop.ini at {0} ({1} localized names).", result.DesktopIniPath, result.ManagedEntryCount);
            return ExitSuccess;
        }

        private static int RunUninstall(string[] args)
        {
            string directory = null;
            bool quiet = false;
            foreach (string arg in args)
            {
                if (arg == "--quiet" || arg == "-q") quiet = true;
                else if (arg.StartsWith("-")) throw new UsageException("Unknown option: " + arg);
                else if (directory == null) directory = arg;
                else throw new UsageException("Unexpected argument: " + arg);
            }
            if (directory == null) directory = DefaultDirectory();
            SidebarDesktopInitResult result = SidebarDesktopInstaller.Uninstall(directory);
            if (!quiet)
            {
                if (result.AlreadyAbsent) Console.WriteLine("DesktopInit: no desktop.ini found in {0}; nothing to remove.", result.DirectoryPath);
                else if (result.RemovedFile) Console.WriteLine("DesktopInit: removed {0}.", result.DesktopIniPath);
                else Console.WriteLine("DesktopInit: removed Sidebar entries from {0}; other content was preserved.", result.DesktopIniPath);
            }
            return ExitSuccess;
        }

        private static DesktopIniDocument OpenForEditing(string directory, out string iniPath)
        {
            if (string.IsNullOrWhiteSpace(directory)) throw new UsageException("A directory is required.");
            string target = Path.GetFullPath(directory);
            if (!Directory.Exists(target)) throw new DirectoryNotFoundException("Directory not found: " + target);
            iniPath = Path.Combine(target, "desktop.ini");
            return File.Exists(iniPath) ? DesktopIniDocument.Load(iniPath) : DesktopIniDocument.CreateNew();
        }

        private static void MarkDesktopIni(string path)
        {
            FileAttributes attributes = File.GetAttributes(path);
            FileAttributes wanted = (FileAttributes)(((int)(attributes | FileAttributes.Hidden | FileAttributes.System)) & ~(int)FileAttributes.Normal);
            if (wanted != attributes) File.SetAttributes(path, wanted);
        }

        private static void MarkDirectorySystem(string directory)
        {
            // Explorer recognizes a customized folder when it carries System (the reference
            // desktopini tool sets this on the parent) or ReadOnly. Preserve all other attributes.
            FileAttributes attributes = File.GetAttributes(directory);
            if ((attributes & FileAttributes.System) == 0)
                File.SetAttributes(directory, attributes | FileAttributes.System);
        }

        private static FileAttributes MakeWritable(string path)
        {
            FileAttributes original = File.GetAttributes(path);
            FileAttributes writable = (FileAttributes)((int)original & ~((int)(FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReadOnly)));
            if ((int)writable == 0) writable = FileAttributes.Normal;
            File.SetAttributes(path, writable);
            return original;
        }

        private static string ResolveRawIniPath(string input)
        {
            if (string.IsNullOrWhiteSpace(input)) throw new UsageException("desktop.ini path is required.");
            string full = Path.GetFullPath(input);
            if (Directory.Exists(full)) return Path.Combine(full, "desktop.ini");
            if (File.Exists(full))
            {
                // Like desktopini.exe: an existing file selects desktop.ini in its directory.
                string directory = Path.GetDirectoryName(full);
                if (string.IsNullOrEmpty(directory)) throw new DirectoryNotFoundException("Directory not found for " + full);
                return string.Equals(Path.GetFileName(full), "desktop.ini", StringComparison.OrdinalIgnoreCase)
                    ? full
                    : Path.Combine(directory, "desktop.ini");
            }
            if (input.EndsWith("\\") || input.EndsWith("/"))
                throw new DirectoryNotFoundException("Directory not found: " + full);
            string parent = Path.GetDirectoryName(full);
            if (string.Equals(Path.GetFileName(full), "desktop.ini", StringComparison.OrdinalIgnoreCase))
            {
                // Preserve the original four-argument form when inipath does not exist yet.
                if (string.IsNullOrEmpty(parent) || !Directory.Exists(parent))
                    throw new DirectoryNotFoundException("Directory not found: " + parent);
                return full;
            }
            throw new DirectoryNotFoundException("Directory not found: " + full);
        }

        private static string NormalizeIndirectString(string value)
        {
            if (string.IsNullOrEmpty(value) || value[0] != '@') return value;
            int comma = value.IndexOf(',');
            if (comma <= 1) return value;
            string module = value.Substring(1, comma - 1);
            if (module.IndexOf('\\') < 0) return value;
            // Explorer can keep a stale language choice for an already-cached backslash module path.
            // Forward slashes identify the same resource module but avoid that stale MUI cache.
            return "@" + module.Replace('\\', '/') + value.Substring(comma);
        }

        private static int SetIniValue(string iniPath, string section, string key, string value, bool quiet)
        {
            if (string.IsNullOrWhiteSpace(section)) throw new UsageException("Section name is required.");
            if (string.IsNullOrWhiteSpace(key)) throw new UsageException("Key name is required.");
            value = NormalizeIndirectString(value);
            bool existed = File.Exists(iniPath);
            FileAttributes original = existed ? MakeWritable(iniPath) : 0;
            bool ok;
            try
            {
                // Native exposes this Win32 INI helper as Microsoft.Win32.Init.InitConfig.
                InitConfig config = new InitConfig(iniPath);
                ok = config.Set(section, key, value);
            }
            finally
            {
                if (existed && File.Exists(iniPath)) File.SetAttributes(iniPath, original);
            }
            if (!ok) throw new IOException("WritePrivateProfileString failed for " + iniPath);
            MarkDesktopIni(iniPath);
            string directory = Path.GetDirectoryName(iniPath);
            if (!string.IsNullOrEmpty(directory))
            {
                MarkDirectorySystem(directory);
                try
                {
                    NativeMethods.SHChangeNotify(NativeMethods.SHCNE_UPDATEDIR, NativeMethods.SHCNF_PATHW, directory, IntPtr.Zero);
                }
                catch
                {
                    // Explorer refresh is best effort; the INI and attributes are already on disk.
                }
            }
            if (!quiet) Console.WriteLine("DesktopInit: updated {0}[{1}] {2}.", iniPath, section, key);
            return ExitSuccess;
        }

        /// <summary>Installer-compatible form: DesktopInit.exe "inipath" "section" "key" "value".</summary>
        private static int RunRawSet(string[] args)
        {
            string iniPath = ResolveRawIniPath(args[0]);
            return SetIniValue(iniPath, args[1], args[2], args[3], true);
        }

        private static int RunSet(string[] args)
        {
            if (args.Length != 4) throw new UsageException("Usage: DesktopInit.exe set <directory> <section> <key> <value>");
            string iniPath;
            OpenForEditing(args[0], out iniPath);
            return SetIniValue(iniPath, args[1], args[2], args[3], false);
        }

        private static int RunDeleteKey(string[] args)
        {
            if (args.Length != 3) throw new UsageException("Usage: DesktopInit.exe delete-key <directory> <section> <key>");
            string target = Path.GetFullPath(args[0]);
            string iniPath = Path.Combine(target, "desktop.ini");
            if (!File.Exists(iniPath))
            {
                Console.WriteLine("DesktopInit: no desktop.ini found in {0}.", target);
                return ExitSuccess;
            }
            FileAttributes original = MakeWritable(iniPath);
            bool ok;
            try
            {
                InitConfig config = new InitConfig(iniPath);
                InitKey entry = config.GetKey(args[1], args[2]);
                ok = entry.DeleteKey();
            }
            finally
            {
                if (File.Exists(iniPath)) File.SetAttributes(iniPath, original);
            }
            if (!ok) throw new IOException("WritePrivateProfileString failed for " + iniPath);
            if (DesktopIniDocument.Load(iniPath).IsEmpty)
            {
                FileAttributes attributes = File.GetAttributes(iniPath);
                File.SetAttributes(iniPath, FileAttributes.Normal);
                File.Delete(iniPath);
            }
            Console.WriteLine("DesktopInit: removed {0}[{1}] {2}.", iniPath, args[1], args[2]);
            return ExitSuccess;
        }

        private static int RunShow(string[] args)
        {
            if (args.Length > 1) throw new UsageException("Usage: DesktopInit.exe show [directory]");
            string target = Path.GetFullPath(args.Length == 1 ? args[0] : DefaultDirectory());
            string iniPath = Path.Combine(target, "desktop.ini");
            if (!File.Exists(iniPath))
            {
                Console.WriteLine("DesktopInit: no desktop.ini in {0}.", target);
                return ExitSuccess;
            }
            Console.OutputEncoding = Encoding.UTF8;
            InitConfig config = new InitConfig(iniPath);
            foreach (string section in config.GetAllSections())
            {
                Console.WriteLine("[" + section + "]");
                foreach (string key in config.GetSection(section).GetAllKeys())
                    Console.WriteLine(key + "=" + config.Get(section, key));
            }
            return ExitSuccess;
        }

        private static void PrintUsage()
        {
            Console.WriteLine("Sidebar DesktopInit - desktop.ini editor and installer helper");
            Console.WriteLine();
            Console.WriteLine("Usage:");
            Console.WriteLine("  DesktopInit.exe \"<filepath|directory>\" \"<section>\" \"<key>\" \"<value>\"");
            Console.WriteLine("      Write a key to the containing directory's desktop.ini (silent, installer-compatible).");
            Console.WriteLine("  DesktopInit.exe [install] [directory] [--resources <reference>] [--quiet]");
            Console.WriteLine("      Apply Sidebar localized names. Default directory is the folder containing DesktopInit.exe.");
            Console.WriteLine("      --resources defaults to Resources.dll (relative to the target folder).");
            Console.WriteLine("  DesktopInit.exe uninstall [directory] [--quiet]");
            Console.WriteLine("      Remove only entries owned by DesktopInit and restore modified attributes.");
            Console.WriteLine("  DesktopInit.exe set <directory> <section> <key> <value>");
            Console.WriteLine("  DesktopInit.exe delete-key <directory> <section> <key>");
            Console.WriteLine("  DesktopInit.exe show [directory]");
            Console.WriteLine();
            Console.WriteLine("Typical Setup Factory post-install action:");
            Console.WriteLine("  \"%AppFolder%\\DesktopInit.exe\" \"%AppFolder%\" --quiet");
            Console.WriteLine("Typical uninstall action (run before files are deleted):");
            Console.WriteLine("  \"%AppFolder%\\DesktopInit.exe\" uninstall \"%AppFolder%\" --quiet");
        }
    }
}

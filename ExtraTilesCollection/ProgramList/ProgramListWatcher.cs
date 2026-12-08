using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace WindowsModern.ProgramList
{
	#region 数据模型

	/// <summary>
	/// 常用程序（开始菜单快捷方式或 Windows 8+ 的 Modern 应用）。
	/// 计数取自目标 exe（快捷方式）或 AUMID（Modern 应用）的 UserAssist 记录。
	/// </summary>
	public sealed class CommonProgram: IEquatable<CommonProgram>
	{
		/// <summary>快捷方式路径（.lnk），Modern 应用则是 AUMID。</summary>
		public string Path { get; private set; }

		/// <summary>快捷方式指向的目标（exe），Modern 应用为 null。</summary>
		public string TargetPath { get; internal set; }

		/// <summary>显示名称（开始菜单里的名字）。</summary>
		public string DisplayName { get; internal set; }

		/// <summary>是否为 Modern（Store/AppsFolder）应用。</summary>
		public bool IsModernApp { get; internal set; }

		public int RunCount { get; internal set; }
		public DateTime LastRunTime { get; internal set; }
		public int FocusCount { get; internal set; }
		public int FocusTimeMs { get; internal set; }

		public CommonProgram (string path)
		{
			Path = path;
		}

		// ========================================================
		// 懒加载：标题 / 图标
		// ========================================================
		private string _toolTip;
		private bool _toolTipResolved;
		private readonly object _toolTipLock = new object ();

		public string ToolTip
		{
			get
			{
				if (_toolTipResolved) return _toolTip;
				lock (_toolTipLock)
				{
					if (!_toolTipResolved)
					{
						_toolTip = !string.IsNullOrEmpty (DisplayName)
							? DisplayName
							: (ShellIcon.GetDisplayName (Path) ?? Path);
						_toolTipResolved = true;
					}
				}
				return _toolTip;
			}
		}

		public string Title
		{
			get { return ToolTip; }
		}

		private ImageSource _icon;
		private bool _iconResolved;
		private readonly object _iconLock = new object ();

		public ImageSource Icon
		{
			get
			{
				if (_iconResolved) return _icon;
				lock (_iconLock)
				{
					if (!_iconResolved)
					{
						_icon = ShellIcon.GetProgramIcon (this);
						_iconResolved = true;
					}
				}
				return _icon;
			}
		}

		// ========================================================
		// 交互
		// ========================================================

		/// <summary>左键：启动程序。失败返回 false。</summary>
		public bool OnLeftClick ()
		{
			if (string.IsNullOrEmpty (Path)) return false;
			try
			{
				if (IsModernApp)
				{
					Process.Start (new ProcessStartInfo ("explorer.exe", "shell:AppsFolder\\" + Path)
					{
						UseShellExecute = true
					});
					return true;
				}

				if (File.Exists (Path) || Directory.Exists (Path))
				{
					Process.Start (new ProcessStartInfo (Path) { UseShellExecute = true });
					return true;
				}
			}
			catch
			{
				// UAC 取消、文件被删除等
			}
			return false;
		}

		/// <summary>右键：在鼠标位置弹出 Shell 上下文菜单。</summary>
		public bool OnRightClick ()
		{
			return OnRightClick (IntPtr.Zero);
		}

		/// <summary>右键：指定 owner 窗口。</summary>
		public bool OnRightClick (IntPtr ownerWindow)
		{
			return ShellContextMenu.Show (this, ownerWindow);
		}

		// ========================================================
		// 相等性（不含 Icon / ToolTip）
		// ========================================================
		public bool HasSameUsageState (CommonProgram other)
		{
			if (other == null) return false;
			return RunCount == other.RunCount
				&& LastRunTime == other.LastRunTime
				&& FocusCount == other.FocusCount
				&& FocusTimeMs == other.FocusTimeMs;
		}

		public bool Equals (CommonProgram other)
		{
			if (ReferenceEquals (this, other)) return true;
			if (other == null) return false;
			return string.Equals (Path, other.Path, StringComparison.OrdinalIgnoreCase)
				&& HasSameUsageState (other);
		}

		public override bool Equals (object obj)
		{
			return Equals (obj as CommonProgram);
		}

		public override int GetHashCode ()
		{
			return Path == null ? 0 : StringComparer.OrdinalIgnoreCase.GetHashCode (Path);
		}

		public override string ToString ()
		{
			return string.Format ("{0} (Run={1}, Last={2:yyyy-MM-dd HH:mm:ss})",
				DisplayName ?? System.IO.Path.GetFileName (Path), RunCount, LastRunTime);
		}
	}

	public enum MFUListChangeType { Added, Removed, Updated }

	public sealed class MFUListChange
	{
		public MFUListChangeType ChangeType { get; private set; }
		public CommonProgram Program { get; private set; }
		public CommonProgram PreviousState { get; private set; }

		internal MFUListChange (MFUListChangeType type, CommonProgram program, CommonProgram prev)
		{
			ChangeType = type;
			Program = program;
			PreviousState = prev;
		}
	}

	public sealed class MFUListChangedEventArgs: EventArgs
	{
		public IList<MFUListChange> Changes { get; private set; }
		public ReadOnlyCollection<CommonProgram> CurrentSnapshot { get; private set; }

		internal MFUListChangedEventArgs (IList<MFUListChange> changes, ReadOnlyCollection<CommonProgram> snapshot)
		{
			Changes = changes;
			CurrentSnapshot = snapshot;
		}
	}

	#endregion

	#region 快捷方式解析

	internal static class ShortcutReader
	{
		/// <summary>读取 .lnk 的目标路径（LinkInfo 的本地路径，优先 Unicode）。</summary>
		public static string GetTargetPath (string lnkPath)
		{
			string comTarget = ShellLinkCom.GetTargetPath (lnkPath);
			if (!string.IsNullOrEmpty (comTarget)) return comTarget;

			return GetTargetPathFromLinkInfo (lnkPath);
		}

		public static string GetTargetPathFromLinkInfo (string lnkPath)
		{
			try
			{
				byte [] data = File.ReadAllBytes (lnkPath);
				if (data.Length < 0x4C || BitConverter.ToUInt32 (data, 0) != 0x4C)
					return null;

				uint flags = BitConverter.ToUInt32 (data, 0x14);
				int offset = 0x4C;

				if ((flags & 0x01) != 0)
				{
					if (offset + 2 > data.Length) return null;
					offset += 2 + BitConverter.ToUInt16 (data, offset);
				}

				if ((flags & 0x02) == 0 || offset + 4 > data.Length)
					return null;

				int linkInfo = offset;
				int linkInfoSize = (int)BitConverter.ToUInt32 (data, linkInfo);
				if (linkInfoSize <= 0 || linkInfo + linkInfoSize > data.Length)
					return null;

				int headerSize = (int)BitConverter.ToUInt32 (data, linkInfo + 4);
				if (headerSize < 0x1C) return null;

				int localBase = (int)BitConverter.ToUInt32 (data, linkInfo + 16);
				int commonSuffix = (int)BitConverter.ToUInt32 (data, linkInfo + 24);

				int localBaseUnicode = headerSize >= 0x24 ? (int)BitConverter.ToUInt32 (data, linkInfo + 28) : 0;
				int commonSuffixUnicode = headerSize >= 0x24 ? (int)BitConverter.ToUInt32 (data, linkInfo + 32) : 0;

				string basePath = null;
				string suffix = null;

				if (localBaseUnicode > 0)
					basePath = ReadUnicodeZ (data, linkInfo + localBaseUnicode, linkInfo + linkInfoSize);
				if (basePath == null && localBase > 0)
					basePath = ReadAnsiZ (data, linkInfo + localBase, linkInfo + linkInfoSize);

				if (commonSuffixUnicode > 0)
					suffix = ReadUnicodeZ (data, linkInfo + commonSuffixUnicode, linkInfo + linkInfoSize);
				if (suffix == null && commonSuffix > 0)
					suffix = ReadAnsiZ (data, linkInfo + commonSuffix, linkInfo + linkInfoSize);

				if (basePath == null) return null;
				string result = basePath + (suffix ?? string.Empty);
				result = Environment.ExpandEnvironmentVariables (result);
				return result;
			}
			catch
			{
				return null;
			}
		}

		/// <summary>读取 .lnk 的 IconLocation（可能形如 "path,index"）。</summary>
		public static string GetIconLocation (string lnkPath)
		{
			string comIcon = ShellLinkCom.GetIconLocation (lnkPath);
			if (!string.IsNullOrEmpty (comIcon)) return comIcon;

			try
			{
				byte [] data = File.ReadAllBytes (lnkPath);
				if (data.Length < 0x4C || BitConverter.ToUInt32 (data, 0) != 0x4C)
					return null;

				uint flags = BitConverter.ToUInt32 (data, 0x14);
				int offset = 0x4C;

				if ((flags & 0x01) != 0)
					offset += 2 + BitConverter.ToUInt16 (data, offset);
				if ((flags & 0x02) != 0)
					offset += (int)BitConverter.ToUInt32 (data, offset);
				if ((flags & 0x04) != 0) offset = SkipCountedString (data, offset);
				if ((flags & 0x08) != 0) offset = SkipCountedString (data, offset);
				if ((flags & 0x10) != 0) offset = SkipCountedString (data, offset);
				if ((flags & 0x20) != 0) offset = SkipCountedString (data, offset);
				if ((flags & 0x40) == 0) return null;

				if (offset + 2 > data.Length) return null;
				int count = BitConverter.ToUInt16 (data, offset);
				offset += 2;
				if (count == 0 || offset + count * 2 > data.Length) return null;
				return Encoding.Unicode.GetString (data, offset, count * 2);
			}
			catch
			{
				return null;
			}
		}

		private static int SkipCountedString (byte [] data, int offset)
		{
			if (offset + 2 > data.Length) return data.Length;
			return offset + 2 + BitConverter.ToUInt16 (data, offset) * 2;
		}

		private static string ReadAnsiZ (byte [] data, int start, int limit)
		{
			if (start <= 0 || start >= limit) return null;
			int end = start;
			while (end < limit && data [end] != 0) end++;
			if (end <= start) return null;
			return Encoding.Default.GetString (data, start, end - start);
		}

		private static string ReadUnicodeZ (byte [] data, int start, int limit)
		{
			if (start <= 0 || start >= limit) return null;
			int end = start;
			while (end + 1 < limit && !(data [end] == 0 && data [end + 1] == 0)) end += 2;
			if (end <= start) return null;
			return Encoding.Unicode.GetString (data, start, end - start);
		}
	}

	#endregion

	#region UserAssist 读取

	internal sealed class UsageInfo
	{
		public int RunCount;
		public DateTime LastRunTime;
		public int FocusCount;
		public int FocusTimeMs;
	}

	internal static class UserAssistReader
	{
		public const string RootPath = @"Software\Microsoft\Windows\CurrentVersion\Explorer\UserAssist";

		public static Dictionary<string, UsageInfo> ReadAll ()
		{
			var byPath = new Dictionary<string, UsageInfo> (StringComparer.OrdinalIgnoreCase);
			try
			{
				using (RegistryKey root = Registry.CurrentUser.OpenSubKey (RootPath))
				{
					if (root == null) return byPath;

					foreach (string guidName in root.GetSubKeyNames ())
					{
						using (RegistryKey guidKey = root.OpenSubKey (guidName))
						{
							if (guidKey == null) continue;
							using (RegistryKey countKey = guidKey.OpenSubKey ("Count"))
							{
								if (countKey == null) continue;
								ReadCountKey (countKey, byPath);
							}
						}
					}
				}
			}
			catch
			{
			}
			return byPath;
		}

		private static void ReadCountKey (RegistryKey countKey, Dictionary<string, UsageInfo> result)
		{
			foreach (string valueName in countKey.GetValueNames ())
			{
				try
				{
					string decoded = Rot13 (valueName);
					if (decoded.IndexOf ("UEME_CTLSESSION", StringComparison.OrdinalIgnoreCase) >= 0)
						continue;

					byte [] data = countKey.GetValue (valueName) as byte [];
					if (data == null) continue;

					UsageInfo info = null;
					if (data.Length == 16) info = ParseLegacy (data);
					else if (data.Length == 72) info = ParseModern (data);
					if (info == null || info.RunCount <= 0) continue;

					string key = decoded;
					if (key.StartsWith ("UEME_RUNPATH:", StringComparison.OrdinalIgnoreCase))
						key = key.Substring ("UEME_RUNPATH:".Length);
					else if (key.StartsWith ("UEME_RUNPIDL:", StringComparison.OrdinalIgnoreCase))
						key = key.Substring ("UEME_RUNPIDL:".Length);

					UsageInfo existing;
					if (!result.TryGetValue (key, out existing))
					{
						result [key] = info;
					}
					else
					{
						if (info.RunCount > existing.RunCount) existing.RunCount = info.RunCount;
						if (info.LastRunTime > existing.LastRunTime) existing.LastRunTime = info.LastRunTime;
						if (info.FocusCount > existing.FocusCount) existing.FocusCount = info.FocusCount;
						if (info.FocusTimeMs > existing.FocusTimeMs) existing.FocusTimeMs = info.FocusTimeMs;
					}
				}
				catch
				{
				}
			}
		}

		private static UsageInfo ParseLegacy (byte [] data)
		{
			var info = new UsageInfo ();
			info.RunCount = BitConverter.ToInt32 (data, 4);
			long ft = BitConverter.ToInt64 (data, 8);
			if (ft > 0) info.LastRunTime = DateTime.FromFileTimeUtc (ft).ToLocalTime ();
			return info;
		}

		private static UsageInfo ParseModern (byte [] data)
		{
			var info = new UsageInfo ();
			info.RunCount = BitConverter.ToInt32 (data, 4);
			info.FocusCount = BitConverter.ToInt32 (data, 8);
			info.FocusTimeMs = BitConverter.ToInt32 (data, 12);
			long ft = BitConverter.ToInt64 (data, 60);
			if (ft > 0) info.LastRunTime = DateTime.FromFileTimeUtc (ft).ToLocalTime ();
			return info;
		}

		private static string Rot13 (string input)
		{
			var sb = new StringBuilder (input.Length);
			foreach (char c in input)
			{
				if (c >= 'a' && c <= 'z') sb.Append ((char)((c - 'a' + 13) % 26 + 'a'));
				else if (c >= 'A' && c <= 'Z') sb.Append ((char)((c - 'A' + 13) % 26 + 'A'));
				else sb.Append (c);
			}
			return sb.ToString ();
		}

		public static UsageInfo Find (Dictionary<string, UsageInfo> map, string path)
		{
			if (string.IsNullOrEmpty (path)) return null;

			UsageInfo info;
			if (map.TryGetValue (path, out info)) return info;

			string fileName = null;
			try { fileName = System.IO.Path.GetFileName (path); }
			catch { }
			if (string.IsNullOrEmpty (fileName)) return null;

			UsageInfo best = null;
			foreach (var kv in map)
			{
				string name = null;
				try { name = System.IO.Path.GetFileName (kv.Key); }
				catch { }
				if (!string.Equals (name, fileName, StringComparison.OrdinalIgnoreCase))
					continue;
				if (best == null || kv.Value.RunCount > best.RunCount)
					best = kv.Value;
			}
			return best;
		}
	}

	#endregion

	#region Shell 图标与显示名

	internal static class ShellIcon
	{
		private const uint SHGFI_ICON = 0x100;
		private const uint SHGFI_LARGEICON = 0x0;
		private const uint SHGFI_DISPLAYNAME = 0x200;
		private const uint SHGFI_PIDL = 0x8;

		[StructLayout (LayoutKind.Sequential, CharSet = CharSet.Unicode)]
		private struct SHFILEINFO
		{
			public IntPtr hIcon;
			public int iIcon;
			public uint dwAttributes;
			[MarshalAs (UnmanagedType.ByValTStr, SizeConst = 260)]
			public string szDisplayName;
			[MarshalAs (UnmanagedType.ByValTStr, SizeConst = 80)]
			public string szTypeName;
		}

		[DllImport ("shell32.dll", CharSet = CharSet.Unicode)]
		private static extern IntPtr SHGetFileInfo (string pszPath, uint dwFileAttributes, ref SHFILEINFO psfi, uint cbFileInfo, uint uFlags);

		[DllImport ("shell32.dll", CharSet = CharSet.Unicode)]
		private static extern IntPtr SHGetFileInfo (IntPtr pidl, uint dwFileAttributes, ref SHFILEINFO psfi, uint cbFileInfo, uint uFlags);

		[DllImport ("shell32.dll", CharSet = CharSet.Unicode)]
		private static extern int SHParseDisplayName ([MarshalAs (UnmanagedType.LPWStr)] string pszName, IntPtr pbc, out IntPtr ppidl, uint sfgaoIn, out uint psfgaoOut);

		[DllImport ("shell32.dll")]
		private static extern void ILFree (IntPtr pidl);

		[DllImport ("user32.dll")]
		private static extern bool DestroyIcon (IntPtr hIcon);

		public static string GetDisplayName (string path)
		{
			if (string.IsNullOrEmpty (path)) return null;
			try
			{
				var info = new SHFILEINFO ();
				uint flags = SHGFI_DISPLAYNAME;
				if (!File.Exists (path) && !Directory.Exists (path))
					flags |= 0x10; // SHGFI_USEFILEATTRIBUTES
				IntPtr result = SHGetFileInfo (path, 0, ref info, (uint)Marshal.SizeOf (typeof (SHFILEINFO)), flags);
				if (result != IntPtr.Zero && !string.IsNullOrEmpty (info.szDisplayName))
					return info.szDisplayName;
			}
			catch
			{
			}
			try { return System.IO.Path.GetFileNameWithoutExtension (path); }
			catch { return path; }
		}

		[DllImport ("shell32.dll", CharSet = CharSet.Unicode)]
		private static extern uint ExtractIconEx (string lpszFile, int nIconIndex, IntPtr [] phiconLarge, IntPtr [] phiconSmall, uint nIcons);

		/// <summary>快捷方式优先用自身的 IconLocation（desktop.ini/自定义图标），再退回目标 exe。</summary>
		public static ImageSource GetProgramIcon (CommonProgram program)
		{
			if (program == null) return null;
			if (program.IsModernApp) return GetIcon (program.Path, true);

			string iconLocation = ShortcutReader.GetIconLocation (program.Path);
			if (!string.IsNullOrEmpty (iconLocation))
			{
				string file = iconLocation;
				int index = 0;
				int comma = iconLocation.LastIndexOf (',');
				if (comma > 0)
				{
					file = iconLocation.Substring (0, comma).Trim ().Trim ('"');
					int.TryParse (iconLocation.Substring (comma + 1).Trim (), out index);
				}
				file = Environment.ExpandEnvironmentVariables (file);

				if (!string.IsNullOrEmpty (file) && File.Exists (file))
				{
					var buffer = new IntPtr [1];
					try
					{
						if (ExtractIconEx (file, index, buffer, null, 1) > 0 && buffer [0] != IntPtr.Zero)
						{
							ImageSource source = FromHIcon (buffer [0]);
							if (source != null) return source;
						}
					}
					finally
					{
						if (buffer [0] != IntPtr.Zero) DestroyIcon (buffer [0]);
					}
				}
			}

			ImageSource icon = GetIcon (program.TargetPath, false);
			if (icon != null) return icon;
			return GetIcon (program.Path, false);
		}

		private static ImageSource FromHIcon (IntPtr hIcon)
		{
			try
			{
				BitmapSource source = Imaging.CreateBitmapSourceFromHIcon (hIcon, Int32Rect.Empty,
					BitmapSizeOptions.FromEmptyOptions ());
				if (source != null) source.Freeze ();
				return source;
			}
			catch
			{
				return null;
			}
		}

		public static ImageSource GetIcon (string path, bool modernApp)
		{
			if (string.IsNullOrEmpty (path)) return null;

			try
			{
				IntPtr hIcon = IntPtr.Zero;
				IntPtr pidl = IntPtr.Zero;

				if (modernApp)
				{
					uint attributes;
					string parse = "shell:AppsFolder\\" + path;
					if (SHParseDisplayName (parse, IntPtr.Zero, out pidl, 0, out attributes) == 0 && pidl != IntPtr.Zero)
					{
						var info = new SHFILEINFO ();
						if (SHGetFileInfo (pidl, 0, ref info, (uint)Marshal.SizeOf (typeof (SHFILEINFO)),
								SHGFI_PIDL | SHGFI_ICON | SHGFI_LARGEICON) != IntPtr.Zero)
							hIcon = info.hIcon;
					}
				}
				else
				{
					var info = new SHFILEINFO ();
					uint attributes = File.Exists (path) || Directory.Exists (path) ? 0u : 0x80u;
					if (SHGetFileInfo (path, attributes, ref info, (uint)Marshal.SizeOf (typeof (SHFILEINFO)),
							SHGFI_ICON | SHGFI_LARGEICON) != IntPtr.Zero)
						hIcon = info.hIcon;
				}

				if (hIcon != IntPtr.Zero)
				{
					try
					{
						BitmapSource source = Imaging.CreateBitmapSourceFromHIcon (hIcon, Int32Rect.Empty,
							BitmapSizeOptions.FromEmptyOptions ());
						if (source != null) source.Freeze ();
						return source;
					}
					finally
					{
						DestroyIcon (hIcon);
					}
				}

				if (pidl != IntPtr.Zero) ILFree (pidl);
			}
			catch
			{
			}
			return null;
		}
	}

	#endregion

	#region 开始菜单快捷方式扫描

	internal static class StartMenuScanner
	{
		public static List<CommonProgram> Scan (Dictionary<string, UsageInfo> usage)
		{
			var result = new List<CommonProgram> ();
			var seenTargets = new HashSet<string> (StringComparer.OrdinalIgnoreCase);

			foreach (string dir in GetStartMenuFolders ())
			{
				if (string.IsNullOrEmpty (dir) || !Directory.Exists (dir)) continue;

				var files = new List<string> ();
				CollectShortcuts (dir, files);

				foreach (string lnk in files)
				{
					// 与开始菜单一致：只按目标 exe 的计数匹配；目标解析不出来（如坏快捷方式）就不列入。
					string target = ShortcutReader.GetTargetPath (lnk);
					if (string.IsNullOrEmpty (target)) continue;

					UsageInfo info = UserAssistReader.Find (usage, target);
					if (info == null || info.RunCount <= 0) continue;

					string key = (target ?? lnk).ToLowerInvariant ();
					if (!seenTargets.Add (key)) continue;

					// 用 Shell 的显示名，才能取到 desktop.ini 的 [LocalizedFileNames]（如 记事本）
					string name = ShellIcon.GetDisplayName (lnk);

					var program = new CommonProgram (lnk);
					program.TargetPath = target;
					program.DisplayName = name;
					program.RunCount = info.RunCount;
					program.LastRunTime = info.LastRunTime;
					program.FocusCount = info.FocusCount;
					program.FocusTimeMs = info.FocusTimeMs;
					result.Add (program);
				}
			}

			return result;
		}

		private static void CollectShortcuts (string dir, List<string> files)
		{
			try { files.AddRange (Directory.GetFiles (dir, "*.lnk")); }
			catch { }

			try
			{
				foreach (string sub in Directory.GetDirectories (dir))
				{
					try
					{
						FileAttributes attributes = File.GetAttributes (sub);
						if ((attributes & FileAttributes.ReparsePoint) != 0) continue;
					}
					catch { continue; }

					CollectShortcuts (sub, files);
				}
			}
			catch { }
		}

		private static IEnumerable<string> GetStartMenuFolders ()
		{
			yield return Environment.GetFolderPath (Environment.SpecialFolder.StartMenu);
			yield return Environment.GetFolderPath (Environment.SpecialFolder.CommonStartMenu);
		}
	}

	#endregion

	#region Modern 应用扫描（shell:AppsFolder）

	internal static class ModernAppScanner
	{
		[ComImport]
		[Guid ("43826d1e-e718-42ee-bc55-a1e261c37bfe")]
		[InterfaceType (ComInterfaceType.InterfaceIsIUnknown)]
		private interface IShellItem
		{
			[PreserveSig]
			int BindToHandler (IntPtr pbc, ref Guid bhid, ref Guid riid, out IntPtr ppv);
			[PreserveSig]
			int GetParent (out IShellItem ppsi);
			[PreserveSig]
			int GetDisplayName (uint sigdnName, out IntPtr ppszName);
			[PreserveSig]
			int GetAttributes (uint sfgaoMask, out uint psfgaoAttribs);
			[PreserveSig]
			int Compare (IShellItem psi, uint hint, out int piOrder);
		}

		[ComImport]
		[Guid ("70629033-e363-4a28-a567-0db78006e6d7")]
		[InterfaceType (ComInterfaceType.InterfaceIsIUnknown)]
		private interface IEnumShellItems
		{
			[PreserveSig]
			int Next (uint celt, out IShellItem rgelt, out uint pceltFetched);
			[PreserveSig]
			int Skip (uint celt);
			[PreserveSig]
			int Reset ();
			[PreserveSig]
			int Clone (out IEnumShellItems ppenum);
		}

		private static readonly Guid BHID_EnumItems = new Guid ("94f60519-2850-4924-aa5a-d15e84868039");
		private static readonly Guid IID_IEnumShellItems = new Guid ("70629033-e363-4a28-a567-0db78006e6d7");

		[DllImport ("shell32.dll", CharSet = CharSet.Unicode)]
		private static extern int SHCreateItemFromParsingName (string pszPath, IntPtr pbc, ref Guid riid,
			[MarshalAs (UnmanagedType.Interface)] out object ppv);

		[DllImport ("ole32.dll")]
		private static extern void CoTaskMemFree (IntPtr pv);

		public static List<CommonProgram> Scan (Dictionary<string, UsageInfo> usage)
		{
			var result = new List<CommonProgram> ();

			try
			{
				Guid iidItem = typeof (IShellItem).GUID;
				object folderObject;
				if (SHCreateItemFromParsingName ("shell:AppsFolder", IntPtr.Zero, ref iidItem, out folderObject) != 0
					|| folderObject == null)
					return result;

				var folder = (IShellItem)folderObject;
				Guid iidEnum = IID_IEnumShellItems;
				Guid bhid = BHID_EnumItems;
				IntPtr enumPtr;
				folder.BindToHandler (IntPtr.Zero, ref bhid, ref iidEnum, out enumPtr);
				if (enumPtr == IntPtr.Zero) return result;

				var enumerator = (IEnumShellItems)Marshal.GetObjectForIUnknown (enumPtr);
				Marshal.Release (enumPtr);

				while (true)
				{
					IShellItem item;
					uint fetched;
					if (enumerator.Next (1, out item, out fetched) != 0 || fetched != 1 || item == null)
						break;

					string name = GetName (item, 0x00000000);
					string aumid = GetName (item, 0x80018001);
					// 只保留真正的打包应用（AUMID 形如 PackageFamilyName!App）；
					// 桌面程序在 AppsFolder 里的 AUMID 不含 "!"，由开始菜单快捷方式负责。
					if (!string.IsNullOrEmpty (aumid) && aumid.IndexOf ('!') >= 0)
					{
						UsageInfo info = UserAssistReader.Find (usage, aumid);
						if (info != null && info.RunCount > 0)
						{
							var program = new CommonProgram (aumid);
							program.DisplayName = name;
							program.IsModernApp = true;
							program.RunCount = info.RunCount;
							program.LastRunTime = info.LastRunTime;
							program.FocusCount = info.FocusCount;
							program.FocusTimeMs = info.FocusTimeMs;
							result.Add (program);
						}
					}

					Marshal.ReleaseComObject (item);
				}

				Marshal.ReleaseComObject (enumerator);
			}
			catch
			{
			}

			return result;
		}

		private static string GetName (IShellItem item, uint sigdn)
		{
			IntPtr ptr;
			try
			{
				if (item.GetDisplayName (sigdn, out ptr) != 0 || ptr == IntPtr.Zero)
					return null;
			}
			catch
			{
				return null;
			}
			try
			{
				return Marshal.PtrToStringUni (ptr);
			}
			finally
			{
				CoTaskMemFree (ptr);
			}
		}
	}

	#endregion

	#region Shell 上下文菜单

	internal static class ShellContextMenu
	{
		private const uint TPM_RETURNCMD = 0x0100;
		private const uint TPM_RIGHTBUTTON = 0x0002;
		private const uint WM_NULL = 0x0000;
		private const int SW_SHOWNORMAL = 1;

		[StructLayout (LayoutKind.Sequential)]
		private struct POINT
		{
			public int X;
			public int Y;
		}

		[StructLayout (LayoutKind.Sequential)]
		private struct CMINVOKECOMMANDINFO
		{
			public int cbSize;
			public int fMask;
			public IntPtr hwnd;
			public IntPtr lpVerb;
			public IntPtr lpParameters;
			public IntPtr lpDirectory;
			public int nShow;
			public int dwHotKey;
			public IntPtr hIcon;
		}

		[ComImport]
		[Guid ("000214E6-0000-0000-C000-000000000046")]
		[InterfaceType (ComInterfaceType.InterfaceIsIUnknown)]
		private interface IShellFolder
		{
			[PreserveSig]
			int ParseDisplayName (IntPtr hwnd, IntPtr pbc, [MarshalAs (UnmanagedType.LPWStr)] string pszDisplayName,
				out uint pchEaten, out IntPtr ppidl, ref uint pdwAttributes);
			[PreserveSig]
			int EnumObjects (IntPtr hwnd, uint grfFlags, out IntPtr ppenumIDList);
			[PreserveSig]
			int BindToObject (IntPtr pidl, IntPtr pbc, ref Guid riid, out IntPtr ppv);
			[PreserveSig]
			int BindToStorage (IntPtr pidl, IntPtr pbc, ref Guid riid, out IntPtr ppv);
			[PreserveSig]
			int CompareIDs (IntPtr lParam, IntPtr pidl1, IntPtr pidl2);
			[PreserveSig]
			int CreateViewObject (IntPtr hwnd, ref Guid riid, out IntPtr ppv);
			[PreserveSig]
			int GetAttributesOf (uint cidl, [MarshalAs (UnmanagedType.LPArray)] IntPtr [] apidl, ref uint rgfInOut);
			[PreserveSig]
			int GetUIObjectOf (IntPtr hwnd, uint cidl, [MarshalAs (UnmanagedType.LPArray)] IntPtr [] apidl,
				ref Guid riid, IntPtr rgfReserved, out IntPtr ppv);
			[PreserveSig]
			int GetDisplayNameOf (IntPtr pidl, uint uFlags, IntPtr pName);
			[PreserveSig]
			int SetNameOf (IntPtr hwnd, IntPtr pidl, [MarshalAs (UnmanagedType.LPWStr)] string pszName,
				uint uFlags, out IntPtr ppidlOut);
		}

		[ComImport]
		[Guid ("000214E4-0000-0000-C000-000000000046")]
		[InterfaceType (ComInterfaceType.InterfaceIsIUnknown)]
		private interface IContextMenu
		{
			[PreserveSig]
			int QueryContextMenu (IntPtr hmenu, uint indexMenu, int idCmdFirst, int idCmdLast, uint uFlags);
			[PreserveSig]
			int InvokeCommand (IntPtr pici);
			[PreserveSig]
			int GetCommandString (IntPtr idCmd, uint uType, IntPtr pReserved, IntPtr pszName, uint cchMax);
		}

		[DllImport ("shell32.dll", CharSet = CharSet.Unicode)]
		private static extern int SHParseDisplayName ([MarshalAs (UnmanagedType.LPWStr)] string pszName,
			IntPtr pbc, out IntPtr ppidl, uint sfgaoIn, out uint psfgaoOut);

		[DllImport ("shell32.dll")]
		private static extern int SHBindToParent (IntPtr pidl, ref Guid riid, out IntPtr ppv, out IntPtr ppidlLast);

		[DllImport ("user32.dll")]
		private static extern IntPtr CreatePopupMenu ();

		[DllImport ("user32.dll")]
		private static extern bool DestroyMenu (IntPtr hMenu);

		[DllImport ("user32.dll")]
		private static extern int TrackPopupMenuEx (IntPtr hMenu, uint uFlags, int x, int y, IntPtr hwnd, IntPtr lptpm);

		[DllImport ("user32.dll")]
		private static extern bool GetCursorPos (out POINT pt);

		[DllImport ("user32.dll")]
		private static extern IntPtr GetForegroundWindow ();

		[DllImport ("user32.dll")]
		private static extern bool SetForegroundWindow (IntPtr hWnd);

		[DllImport ("user32.dll")]
		private static extern bool PostMessage (IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

		[DllImport ("ole32.dll")]
		private static extern void CoTaskMemFree (IntPtr pv);

		public static bool Show (CommonProgram program, IntPtr ownerWindow)
		{
			if (program == null || string.IsNullOrEmpty (program.Path)) return false;

			string parsePath = program.Path;
			if (!File.Exists (parsePath) && !Directory.Exists (parsePath))
			{
				if (program.IsModernApp)
					parsePath = "shell:AppsFolder\\" + program.Path;
				else
					return false;
			}

			IntPtr pidl;
			uint attributes;
			if (SHParseDisplayName (parsePath, IntPtr.Zero, out pidl, 0, out attributes) != 0 || pidl == IntPtr.Zero)
				return false;

			IntPtr pidlChild = IntPtr.Zero;
			IntPtr folderPtr = IntPtr.Zero;
			IContextMenu contextMenu = null;
			IntPtr hMenu = IntPtr.Zero;

			try
			{
				Guid iidFolder = typeof (IShellFolder).GUID;
				if (SHBindToParent (pidl, ref iidFolder, out folderPtr, out pidlChild) != 0 || folderPtr == IntPtr.Zero)
					return false;

				var folder = (IShellFolder)Marshal.GetObjectForIUnknown (folderPtr);
				Marshal.Release (folderPtr);
				folderPtr = IntPtr.Zero;

				Guid iidMenu = typeof (IContextMenu).GUID;
				IntPtr menuPtr;
				int hr = folder.GetUIObjectOf (ownerWindow, 1, new IntPtr [] { pidlChild }, ref iidMenu, IntPtr.Zero, out menuPtr);
				Marshal.ReleaseComObject (folder);
				if (hr != 0 || menuPtr == IntPtr.Zero) return false;

				contextMenu = (IContextMenu)Marshal.GetObjectForIUnknown (menuPtr);
				Marshal.Release (menuPtr);

				hMenu = CreatePopupMenu ();
				if (hMenu == IntPtr.Zero) return false;
				if (contextMenu.QueryContextMenu (hMenu, 0, 1, 0x7FFF, 0) < 0) return false;

				POINT pt;
				GetCursorPos (out pt);
				IntPtr owner = ownerWindow != IntPtr.Zero ? ownerWindow : GetForegroundWindow ();
				SetForegroundWindow (owner);

				int command = TrackPopupMenuEx (hMenu, TPM_RETURNCMD | TPM_RIGHTBUTTON, pt.X, pt.Y, owner, IntPtr.Zero);
				PostMessage (owner, WM_NULL, IntPtr.Zero, IntPtr.Zero);

				if (command > 0)
				{
					var info = new CMINVOKECOMMANDINFO ();
					info.cbSize = Marshal.SizeOf (typeof (CMINVOKECOMMANDINFO));
					info.hwnd = owner;
					info.lpVerb = (IntPtr)(command - 1);
					info.nShow = SW_SHOWNORMAL;

					IntPtr pici = Marshal.AllocHGlobal (info.cbSize);
					try
					{
						Marshal.StructureToPtr (info, pici, false);
						contextMenu.InvokeCommand (pici);
					}
					finally
					{
						Marshal.FreeHGlobal (pici);
					}
				}

				return true;
			}
			catch
			{
				return false;
			}
			finally
			{
				if (hMenu != IntPtr.Zero) DestroyMenu (hMenu);
				if (contextMenu != null) Marshal.ReleaseComObject (contextMenu);
				if (folderPtr != IntPtr.Zero) Marshal.Release (folderPtr);
				if (pidl != IntPtr.Zero) CoTaskMemFree (pidl);
			}
		}
	}

	#endregion

	#region 设置

	internal static class StartMenuSettings
	{
		public const string AdvancedKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";
		public const string MfuProgramsValue = "Start_MinMFU";

		/// <summary>限制至少为 5，避免注册表里出现 0/1 时列表只剩一项。</summary>
		public const int MinimumMfuCount = 5;

		/// <summary>Windows 8 及以上在没有 Start_MinMFU 时默认按 8 项截断。</summary>
		public const int Windows8DefaultMfuCount = 8;

		public static bool IsWindows8OrGreater
		{
			get { return Environment.OSVersion.Version >= new Version (6, 2); }
		}

		/// <summary>
		/// 最终用于截断的数量：值为空时，Win8+ 返回 8，旧系统返回 null（无限制）；
		/// 有值时返回 max(值, 5)。
		/// </summary>
		public static int? GetMfuLimit ()
		{
			int raw;
			if (TryGetMfuProgramCount (out raw))
				return Math.Max (raw, MinimumMfuCount);

			// 没有这个值时按系统默认，才能和真实开始菜单一致：
			// XP = 6，Vista/7 = 9，Win8+ = 8。
			Version version = Environment.OSVersion.Version;
			if (version.Major == 5 && version.Minor == 1) return 6;
			if (version.Major == 6 && (version.Minor == 0 || version.Minor == 1)) return 9;
			return Windows8DefaultMfuCount;
		}

		/// <summary>读取 Start_MinMFU 原始值；返回 false 表示不存在。</summary>
		public static bool TryGetMfuProgramCount (out int value)
		{
			value = 0;
			try
			{
				object raw = Registry.GetValue (@"HKEY_CURRENT_USER\" + AdvancedKeyPath, MfuProgramsValue, null);
				if (raw == null) return false;
				value = Convert.ToInt32 (raw);
				return true;
			}
			catch
			{
				return false;
			}
		}
	}

	#endregion

	/// <summary>
	/// 监视“常用程序”列表：数据来自开始菜单快捷方式（按目标 exe 的运行次数排序）
	/// 与 Windows 8+ 的 Modern 应用（shell:AppsFolder），并通过注册表通知自动刷新。
	/// </summary>
	public sealed class MFUListWatcher: IDisposable
	{
		private readonly object _sync = new object ();
		private readonly object _refreshLock = new object ();

		private Dictionary<string, CommonProgram> _current =
			new Dictionary<string, CommonProgram> (StringComparer.OrdinalIgnoreCase);

		private ReadOnlyCollection<CommonProgram> _snapshot =
			new ReadOnlyCollection<CommonProgram> (new CommonProgram [0]);

		private ReadOnlyCollection<CommonProgram> _mfuList =
			new ReadOnlyCollection<CommonProgram> (new CommonProgram [0]);

		private readonly int _debounceMs;
		private Timer _debounceTimer;

		private volatile bool _running;
		private Thread _notifyThread;
		private IntPtr _hNotifyKey = IntPtr.Zero;
		private IntPtr _hEvent = IntPtr.Zero;

		public event EventHandler<MFUListChangedEventArgs> ListChanged;

		public MFUListWatcher (int debounceMilliseconds = 1500)
		{
			_debounceMs = Math.Max (50, debounceMilliseconds);
		}

		/// <summary>全部匹配到的常用程序（不受 Start_MinMFU 限制）。</summary>
		public ReadOnlyCollection<CommonProgram> CurrentPrograms
		{
			get { lock (_sync) return _snapshot; }
		}

		/// <summary>
		/// 按 Start_MinMFU 截断后的列表：值不存在表示无限制；值存在时至少保留 5 项。
		/// </summary>
		public ReadOnlyCollection<CommonProgram> MFUList
		{
			get { lock (_sync) return _mfuList; }
		}

		public void Start ()
		{
			if (_running) return;

			var initial = BuildMap ();
			var snapshot = BuildSnapshot (initial);
			lock (_sync)
			{
				_current = initial;
				_snapshot = snapshot;
				_mfuList = BuildMfuList (snapshot);
			}

			_running = true;
			StartRegistryMonitor ();
			StartSettingsMonitor ();
		}

		public void Stop ()
		{
			if (!_running) return;
			_running = false;

			StopRegistryMonitor ();
			StopSettingsMonitor ();

			lock (_sync)
			{
				if (_debounceTimer != null)
				{
					_debounceTimer.Dispose ();
					_debounceTimer = null;
				}
			}
		}

		public void Refresh ()
		{
			lock (_refreshLock)
			{
				Dictionary<string, CommonProgram> oldMap;
				lock (_sync) oldMap = _current;

				var newMap = BuildMap ();
				var changes = new List<MFUListChange> ();
				var merged = new Dictionary<string, CommonProgram> (StringComparer.OrdinalIgnoreCase);

				foreach (var kv in newMap)
				{
					CommonProgram oldProg;
					if (oldMap.TryGetValue (kv.Key, out oldProg))
					{
						if (oldProg.HasSameUsageState (kv.Value))
						{
							merged [kv.Key] = oldProg;
						}
						else
						{
							var updated = new CommonProgram (oldProg.Path);
							CopyState (kv.Value, updated);
							merged [kv.Key] = updated;
							changes.Add (new MFUListChange (MFUListChangeType.Updated, updated, oldProg));
						}
					}
					else
					{
						merged [kv.Key] = kv.Value;
						changes.Add (new MFUListChange (MFUListChangeType.Added, kv.Value, null));
					}
				}

				foreach (var kv in oldMap)
				{
					if (!newMap.ContainsKey (kv.Key))
						changes.Add (new MFUListChange (MFUListChangeType.Removed, kv.Value, null));
				}

				var newSnapshot = BuildSnapshot (merged);
				var newMfu = BuildMfuList (newSnapshot);

				bool mfuChanged;
				lock (_sync) mfuChanged = !SameList (_mfuList, newMfu);

				if (changes.Count == 0 && !mfuChanged) return;

				lock (_sync)
				{
					_current = merged;
					_snapshot = newSnapshot;
					_mfuList = newMfu;
				}

				var handler = ListChanged;
				if (handler != null)
				{
					try { handler (this, new MFUListChangedEventArgs (changes, newSnapshot)); }
					catch { }
				}
			}
		}

		private static void CopyState (CommonProgram from, CommonProgram to)
		{
			to.DisplayName = from.DisplayName;
			to.TargetPath = from.TargetPath;
			to.IsModernApp = from.IsModernApp;
			to.RunCount = from.RunCount;
			to.LastRunTime = from.LastRunTime;
			to.FocusCount = from.FocusCount;
			to.FocusTimeMs = from.FocusTimeMs;
		}

		private static Dictionary<string, CommonProgram> BuildMap ()
		{
			var map = new Dictionary<string, CommonProgram> (StringComparer.OrdinalIgnoreCase);
			try
			{
				Dictionary<string, UsageInfo> usage = UserAssistReader.ReadAll ();

				foreach (CommonProgram program in StartMenuScanner.Scan (usage))
				{
					if (!map.ContainsKey (program.Path)) map [program.Path] = program;
				}

				foreach (CommonProgram program in ModernAppScanner.Scan (usage))
				{
					if (!map.ContainsKey (program.Path)) map [program.Path] = program;
				}
			}
			catch
			{
			}
			return map;
		}

		private static ReadOnlyCollection<CommonProgram> BuildSnapshot (Dictionary<string, CommonProgram> map)
		{
			var list = map.Values
				.OrderByDescending (p => p.RunCount)
				.ThenByDescending (p => p.LastRunTime)
				.ThenBy (p => p.ToolTip, StringComparer.CurrentCultureIgnoreCase)
				.ToList ();

			return new ReadOnlyCollection<CommonProgram> (list);
		}

		private static ReadOnlyCollection<CommonProgram> BuildMfuList (ReadOnlyCollection<CommonProgram> all)
		{
			int? limit = StartMenuSettings.GetMfuLimit ();
			if (!limit.HasValue) return all; // 旧系统且没有这个值 = 无限制

			if (all.Count <= limit.Value) return all;

			return new ReadOnlyCollection<CommonProgram> (all.Take (limit.Value).ToList ());
		}

		private static bool SameList (ReadOnlyCollection<CommonProgram> a, ReadOnlyCollection<CommonProgram> b)
		{
			if (ReferenceEquals (a, b)) return true;
			if (a == null || b == null || a.Count != b.Count) return false;
			for (int i = 0; i < a.Count; i++)
			{
				if (!string.Equals (a [i].Path, b [i].Path, StringComparison.OrdinalIgnoreCase))
					return false;
			}
			return true;
		}

		private void OnRegistryChanged ()
		{
			lock (_sync)
			{
				if (!_running) return;
				if (_debounceTimer != null) _debounceTimer.Dispose ();
				_debounceTimer = new Timer (DebouncedRefresh, null, _debounceMs, Timeout.Infinite);
			}
		}

		private void DebouncedRefresh (object state)
		{
			if (!_running) return;
			try { Refresh (); }
			catch { }
		}

		// ---------------------------------------------------------
		// 注册表通知
		// ---------------------------------------------------------
		private const int HKEY_CURRENT_USER = unchecked((int)0x80000001);
		private const int KEY_NOTIFY = 0x0010;
		private const int REG_NOTIFY_CHANGE_NAME = 0x1;
		private const int REG_NOTIFY_CHANGE_LAST_SET = 0x4;
		private const uint WAIT_OBJECT_0 = 0;
		private const uint INFINITE = 0xFFFFFFFF;

		[DllImport ("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
		private static extern int RegOpenKeyEx (IntPtr hKey, string lpSubKey, int ulOptions, int samDesired, out IntPtr phkResult);

		[DllImport ("advapi32.dll", SetLastError = true)]
		private static extern int RegNotifyChangeKeyValue (IntPtr hKey, bool bWatchSubtree, int dwNotifyFilter, IntPtr hEvent, bool fAsynchronous);

		[DllImport ("advapi32.dll", SetLastError = true)]
		private static extern int RegCloseKey (IntPtr hKey);

		[DllImport ("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
		private static extern IntPtr CreateEvent (IntPtr lpEventAttributes, bool bManualReset, bool bInitialState, string lpName);

		[DllImport ("kernel32.dll", SetLastError = true)]
		private static extern bool SetEvent (IntPtr hEvent);

		[DllImport ("kernel32.dll", SetLastError = true)]
		private static extern uint WaitForSingleObject (IntPtr hHandle, uint dwMilliseconds);

		[DllImport ("kernel32.dll", SetLastError = true)]
		private static extern bool CloseHandle (IntPtr hObject);

		private void StartRegistryMonitor ()
		{
			int rc = RegOpenKeyEx ((IntPtr)HKEY_CURRENT_USER, UserAssistReader.RootPath, 0, KEY_NOTIFY, out _hNotifyKey);
			if (rc != 0) return;

			_hEvent = CreateEvent (IntPtr.Zero, false, false, null);
			if (_hEvent == IntPtr.Zero)
			{
				RegCloseKey (_hNotifyKey);
				_hNotifyKey = IntPtr.Zero;
				return;
			}

			_notifyThread = new Thread (MonitorLoop);
			_notifyThread.IsBackground = true;
			_notifyThread.Name = "MFUListWatcher.RegNotify";
			_notifyThread.Start ();
		}

		private void MonitorLoop ()
		{
			while (_running)
			{
				int rc = RegNotifyChangeKeyValue (_hNotifyKey, true,
					REG_NOTIFY_CHANGE_NAME | REG_NOTIFY_CHANGE_LAST_SET, _hEvent, true);
				if (rc != 0) break;

				uint r = WaitForSingleObject (_hEvent, INFINITE);
				if (!_running) break;
				if (r != WAIT_OBJECT_0) break;

				OnRegistryChanged ();
			}
		}

		private void StopRegistryMonitor ()
		{
			if (_hEvent != IntPtr.Zero) SetEvent (_hEvent);

			Thread t = _notifyThread;
			if (t != null)
			{
				t.Join (2000);
				_notifyThread = null;
			}

			if (_hNotifyKey != IntPtr.Zero)
			{
				RegCloseKey (_hNotifyKey);
				_hNotifyKey = IntPtr.Zero;
			}
			if (_hEvent != IntPtr.Zero)
			{
				CloseHandle (_hEvent);
				_hEvent = IntPtr.Zero;
			}
		}

		// ---------------------------------------------------------
		// Start_MinMFU 监视
		// ---------------------------------------------------------
		private IntPtr _hSettingsKey = IntPtr.Zero;
		private IntPtr _hSettingsEvent = IntPtr.Zero;
		private Thread _settingsThread;

		private void StartSettingsMonitor ()
		{
			int rc = RegOpenKeyEx ((IntPtr)HKEY_CURRENT_USER, StartMenuSettings.AdvancedKeyPath, 0, KEY_NOTIFY, out _hSettingsKey);
			if (rc != 0) return;

			_hSettingsEvent = CreateEvent (IntPtr.Zero, false, false, null);
			if (_hSettingsEvent == IntPtr.Zero)
			{
				RegCloseKey (_hSettingsKey);
				_hSettingsKey = IntPtr.Zero;
				return;
			}

			_settingsThread = new Thread (SettingsMonitorLoop);
			_settingsThread.IsBackground = true;
			_settingsThread.Name = "MFUListWatcher.SettingsNotify";
			_settingsThread.Start ();
		}

		private void SettingsMonitorLoop ()
		{
			while (_running)
			{
				int rc = RegNotifyChangeKeyValue (_hSettingsKey, false,
					REG_NOTIFY_CHANGE_NAME | REG_NOTIFY_CHANGE_LAST_SET, _hSettingsEvent, true);
				if (rc != 0) break;

				uint r = WaitForSingleObject (_hSettingsEvent, INFINITE);
				if (!_running) break;
				if (r != WAIT_OBJECT_0) break;

				OnSettingsChanged ();
			}
		}

		private void OnSettingsChanged ()
		{
			try
			{
				lock (_refreshLock)
				{
					ReadOnlyCollection<CommonProgram> snapshot;
					lock (_sync) snapshot = _snapshot;

					ReadOnlyCollection<CommonProgram> newMfu = BuildMfuList (snapshot);
					bool changed;
					lock (_sync) changed = !SameList (_mfuList, newMfu);
					if (!changed) return;

					lock (_sync) _mfuList = newMfu;

					var handler = ListChanged;
					if (handler != null)
						handler (this, new MFUListChangedEventArgs (new List<MFUListChange> (), snapshot));
				}
			}
			catch
			{
			}
		}

		private void StopSettingsMonitor ()
		{
			if (_hSettingsEvent != IntPtr.Zero) SetEvent (_hSettingsEvent);

			Thread t = _settingsThread;
			if (t != null)
			{
				t.Join (2000);
				_settingsThread = null;
			}

			if (_hSettingsKey != IntPtr.Zero)
			{
				RegCloseKey (_hSettingsKey);
				_hSettingsKey = IntPtr.Zero;
			}
			if (_hSettingsEvent != IntPtr.Zero)
			{
				CloseHandle (_hSettingsEvent);
				_hSettingsEvent = IntPtr.Zero;
			}
		}

		public void Dispose () { Stop (); }
	}
}

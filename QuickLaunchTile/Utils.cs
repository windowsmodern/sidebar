using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using IWshRuntimeLibrary;
namespace WindowsModern.QuickLaunchTile
{
	public class ShortcutInfo
	{
		public string Target { get; set; }
		public string LinkPath { get; set; }
		public string Path { get; set; }
		public string Arguments { get; set; }
		public string Description { get; set; }
		public string HotKey { get; set; }
		public int ShowCommand { get; set; }
		public string WorkingDirectory { get; set; }
		public Tuple <string, int> Icon { get; set; }
		/// <summary>IDList 的 DESKTOPABSOLUTEPARSING（普通程序为目标路径，shell 项为 ::{GUID}）。</summary>
		public string ShellTarget { get; set; }
		/// <summary>IDList 的 NORMALDISPLAY（shell 项的本地化显示名，如「文件资源管理器」）。</summary>
		public string ShellDisplayName { get; set; }
		/// <summary>是否为 Metro/UWP 应用（shell:AppsFolder）。</summary>
		public bool IsUwp { get; set; }
		public string Aumid { get; set; }
		public override bool Equals (object obj)
		{
			if (obj is ShortcutInfo) return Sidebar.StringNormalize.NEquals (LinkPath, (obj as ShortcutInfo)?.LinkPath);
			return base.Equals (obj);
		}
		public override int GetHashCode ()
		{
			return Sidebar.StringNormalize.NNormalize (LinkPath)?.GetHashCode () ?? base.GetHashCode ();
		}
	}
	// 用于存储 SCF（Shell Command File，INI 格式）解析后的信息
	public class ScfInfo
	{
		public string FilePath { get; set; }        // SCF 文件自身的完整路径
		public string Title { get; set; }           // 从文件名推断的标题，如“显示桌面”
		public string CommandType { get; set; }     // [Taskbar] Command（如 ToggleDesktop/Explorer）；没有时保留 [Shell] Command
		public string IconPath { get; set; }        // IconFile 的文件部分（已去引号，保留环境变量待使用处展开）
		public int IconIndex { get; set; }          // IconFile 的索引；缺省或非法时为 0，支持负数资源 ID
	}

	/// <summary>
	/// SCF 解析：按 Windows INI 习惯处理大小写无关的节/键、注释、引号与重复键；
	/// 支持带 BOM 的 UTF-8/UTF-16 LE/BE/UTF-32、无 BOM 的 UTF-16 以及系统 ANSI（本地化中文路径）。
	/// IconFile 支持 "path,index"、带引号且含逗号的路径、整串带引号的形式、纯路径和负数索引。
	/// </summary>
	public static class ScfParser
	{
		private static readonly Encoding StrictUtf8 = new UTF8Encoding (false, true);

		public static ScfInfo Parse (string filePath)
		{
			if (string.IsNullOrWhiteSpace (filePath) || !System.IO.File.Exists (filePath))
				return null;

			var info = new ScfInfo {
				FilePath = filePath,
				// 假设文件名为“显示桌面.scf”，则Title为“显示桌面”
				Title = System.IO.Path.GetFileNameWithoutExtension (filePath)
			};

			try
			{
				string text = DecodeBytes (System.IO.File.ReadAllBytes (filePath));
				string currentSection = string.Empty;

				foreach (var line in text.Split (new char [] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
				{
					var trimmedLine = line.Trim ('\uFEFF', '\0', ' ', '\t');
					if (trimmedLine.Length == 0 || trimmedLine [0] == ';' || trimmedLine [0] == '#')
						continue;

					// Section Header：[Shell]；允许节名周围空格及右括号后的 ; 注释。
					if (trimmedLine [0] == '[')
					{
						int close = trimmedLine.IndexOf (']');
						if (close > 1)
						{
							currentSection = trimmedLine.Substring (1, close - 1).Trim ().ToLowerInvariant ();
							continue;
						}
					}

					int eq = trimmedLine.IndexOf ('=');
					if (eq <= 0) continue;
					string key = trimmedLine.Substring (0, eq).Trim ();
					string value = trimmedLine.Substring (eq + 1).Trim ('\0', ' ', '\t');
					if (key.Length == 0) continue;

					if (string.Equals (currentSection, "Shell", StringComparison.OrdinalIgnoreCase))
					{
						if (string.Equals (key, "Command", StringComparison.OrdinalIgnoreCase))
						{
							string command = Unquote (value);
							if (!string.IsNullOrEmpty (command)) info.CommandType = command;
						}
						else if (string.Equals (key, "IconFile", StringComparison.OrdinalIgnoreCase))
						{
							string iconPath; int iconIndex;
							ParseIconLocation (value, out iconPath, out iconIndex);
							info.IconPath = iconPath;
							info.IconIndex = iconIndex;
						}
					}
					else if (string.Equals (currentSection, "Taskbar", StringComparison.OrdinalIgnoreCase))
					{
						// Taskbar 命令代表实际 shell 动作（例如 ToggleDesktop）；空值不覆盖 Shell.Command。
						if (string.Equals (key, "Command", StringComparison.OrdinalIgnoreCase))
						{
							string command = Unquote (value);
							if (!string.IsNullOrEmpty (command)) info.CommandType = command;
						}
					}
				}
			}
			catch
			{
				// 解析失败时保留 FilePath/Title；未识别的字段保持默认，界面可据此忽略或回退 Shell 图标。
			}

			return info;
		}

		/// <summary>解码 SCF 字节。处理 BOM、无 BOM UTF-16 与 ANSI 回退，避免非 UTF-8 本地化路径乱码。</summary>
		internal static string DecodeBytes (byte [] data)
		{
			if (data == null || data.Length == 0) return string.Empty;
			int offset = 0;
			Encoding encoding = null;

			if (data.Length >= 4 && data [0] == 0xFF && data [1] == 0xFE && data [2] == 0x00 && data [3] == 0x00)
			{
				encoding = Encoding.UTF32; offset = 4;
			}
			else if (data.Length >= 4 && data [0] == 0x00 && data [1] == 0x00 && data [2] == 0xFE && data [3] == 0xFF)
			{
				encoding = new UTF32Encoding (true, true); offset = 4;
			}
			else if (data.Length >= 3 && data [0] == 0xEF && data [1] == 0xBB && data [2] == 0xBF)
			{
				encoding = Encoding.UTF8; offset = 3;
			}
			else if (data.Length >= 2 && data [0] == 0xFF && data [1] == 0xFE)
			{
				encoding = Encoding.Unicode; offset = 2;
			}
			else if (data.Length >= 2 && data [0] == 0xFE && data [1] == 0xFF)
			{
				encoding = Encoding.BigEndianUnicode; offset = 2;
			}
			else
			{
				// 无 BOM：SCF 的节名/键名/换行等 ASCII 字符在 UTF-16 中每隔一个字节为 0，可据此判定字节序。
				if ((data.Length & 1) == 0)
				{
					int pairs = data.Length / 2;
					int zerosEven = 0, zerosOdd = 0;
					for (int i = 0; i < data.Length; i += 2)
					{
						if (data [i] == 0) zerosEven++;
						if (data [i + 1] == 0) zerosOdd++;
					}
					if (pairs > 0 && zerosOdd > pairs / 4 && zerosOdd > zerosEven * 4) encoding = Encoding.Unicode;
					else if (pairs > 0 && zerosEven > pairs / 4 && zerosEven > zerosOdd * 4) encoding = Encoding.BigEndianUnicode;
				}
				if (encoding == null)
				{
					try
					{
						// 严格校验 UTF-8；不合法则按系统 ANSI 代码页解码（GBK 等本地化 SCF）。
						StrictUtf8.GetString (data);
						encoding = StrictUtf8;
					}
					catch (DecoderFallbackException)
					{
						encoding = Encoding.Default;
					}
				}
			}
			string text = encoding.GetString (data, offset, data.Length - offset);
			if (text.Length > 0 && text [0] == '\uFEFF') text = text.Substring (1);
			return text;
		}

		/// <summary>去掉 Windows INI 值外层成对的 ASCII 双引号（不改动单引号或路径中的逗号）。</summary>
		internal static string Unquote (string value)
		{
			if (value == null) return null;
			value = value.Trim ();
			if (value.Length >= 2 && value [0] == '"' && value [value.Length - 1] == '"')
				value = value.Substring (1, value.Length - 2).Trim ();
			return value;
		}

		/// <summary>
		/// 拆 IconFile：只把“引号外最后一个逗号且其后为整数”当索引。
		/// 支持纯路径、带逗号文件名、整串引号 ""path,index""、空格与 +/- 索引；非法索引按纯路径处理。
		/// </summary>
		internal static void ParseIconLocation (string raw, out string iconPath, out int iconIndex)
		{
			iconPath = null;
			iconIndex = 0;
			if (string.IsNullOrWhiteSpace (raw)) return;

			string value = raw.Trim ();
			// 整个 "path,index" 被一对引号包住时先剥外层，里面逗号才可被识别。
			if (value.Length >= 2 && value [0] == '"' && value [value.Length - 1] == '"')
				value = value.Substring (1, value.Length - 2).Trim ();
			if (value.Length == 0) return;

			int comma = LastCommaOutsideQuotes (value);
			// 容忍不配对的引号："C:\path\app.exe,3 仍可按最后一个逗号拆出索引。
			if (comma < 0 && value.IndexOf ('"') >= 0) comma = value.LastIndexOf (',');
			if (comma >= 0)
			{
				string left = value.Substring (0, comma).Trim ().Trim ('"').Trim ();
				string right = value.Substring (comma + 1).Trim ().Trim ('"').Trim ();
				int parsed;
				if (right.Length > 0 && int.TryParse (right, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out parsed))
				{
					iconIndex = parsed;
					iconPath = left.Length == 0 ? null : left;
					return;
				}
			}

			iconPath = value.Trim ().Trim ('"').Trim ();
			if (iconPath.Length == 0) iconPath = null;
		}

		private static int LastCommaOutsideQuotes (string value)
		{
			bool inQuotes = false;
			int last = -1;
			for (int i = 0; i < value.Length; i++)
			{
				char c = value [i];
				if (c == '"') inQuotes = !inQuotes;
				else if (c == ',' && !inQuotes) last = i;
			}
			return last;
		}
	}

	/// <summary>用 COM IShellLink 读取 IDList 的 DESKTOPABSOLUTE 名称（用于 shell 项的身份/去重）。</summary>
	internal static class ShellLinkInfo
	{
		[ComImport]
		[Guid ("00021401-0000-0000-C000-000000000046")]
		private class ShellLinkCoClass
		{
		}

		[ComImport]
		[Guid ("000214F9-0000-0000-C000-000000000046")]
		[InterfaceType (ComInterfaceType.InterfaceIsIUnknown)]
		private interface IShellLinkW
		{
			[PreserveSig]
			int GetPath ([MarshalAs (UnmanagedType.LPWStr)] StringBuilder pszFile, int cch, IntPtr pfd, uint fFlags);
			void GetIDList (out IntPtr ppidl);
			void SetIDList (IntPtr pidl);
			void GetDescription (StringBuilder pszName, int cch);
			void SetDescription ([MarshalAs (UnmanagedType.LPWStr)] string pszName);
			void GetWorkingDirectory (StringBuilder pszDir, int cch);
			void SetWorkingDirectory ([MarshalAs (UnmanagedType.LPWStr)] string pszDir);
			void GetArguments (StringBuilder pszArgs, int cch);
			void SetArguments ([MarshalAs (UnmanagedType.LPWStr)] string pszArgs);
			void GetHotkey (out ushort pwHotkey);
			void SetHotkey (ushort wHotkey);
			void GetShowCmd (out int piShowCmd);
			void SetShowCmd (int iShowCmd);
			void GetIconLocation (StringBuilder pszIconPath, int cch, out int piIcon);
			void SetIconLocation ([MarshalAs (UnmanagedType.LPWStr)] string pszIconPath, int iIcon);
			void SetRelativePath ([MarshalAs (UnmanagedType.LPWStr)] string pszPathRel, uint dwReserved);
			void Resolve (IntPtr hwnd, uint fFlags);
			void SetPath ([MarshalAs (UnmanagedType.LPWStr)] string pszFile);
		}

		[ComImport]
		[Guid ("0000010b-0000-0000-C000-000000000046")]
		[InterfaceType (ComInterfaceType.InterfaceIsIUnknown)]
		private interface IPersistFile
		{
			void GetClassID (out Guid pClassID);
			[PreserveSig]
			int IsDirty ();
			void Load ([MarshalAs (UnmanagedType.LPWStr)] string pszFileName, uint dwMode);
			void Save ([MarshalAs (UnmanagedType.LPWStr)] string pszFileName, bool fRemember);
			void SaveCompleted ([MarshalAs (UnmanagedType.LPWStr)] string pszFileName);
			void GetCurFile ([MarshalAs (UnmanagedType.LPWStr)] out string ppszFileName);
		}

		[DllImport ("shell32.dll", CharSet = CharSet.Unicode)]
		private static extern int SHGetNameFromIDList (IntPtr pidl, int sigdnName, out IntPtr ppszName);

		[DllImport ("shell32.dll")]
		private static extern void ILFree (IntPtr pidl);

		[DllImport ("ole32.dll")]
		private static extern void CoTaskMemFree (IntPtr pv);

		private const int SIGDN_NORMALDISPLAY = 0x00000000;
		private const int SIGDN_DESKTOPABSOLUTEPARSING = unchecked((int)0x80028000);

		public static string GetDesktopAbsolute (string lnkPath)
		{
			return GetName (lnkPath, SIGDN_DESKTOPABSOLUTEPARSING);
		}

		public static string GetNormalDisplay (string lnkPath)
		{
			return GetName (lnkPath, SIGDN_NORMALDISPLAY);
		}

		private static string GetName (string lnkPath, int sigdn)
		{
			IntPtr pidl = IntPtr.Zero;
			IShellLinkW link = null;
			try
			{
				link = (IShellLinkW)new ShellLinkCoClass ();
				((IPersistFile)link).Load (lnkPath, 0);
				link.GetIDList (out pidl);
				if (pidl == IntPtr.Zero) return null;

				IntPtr namePtr;
				if (SHGetNameFromIDList (pidl, sigdn, out namePtr) != 0 || namePtr == IntPtr.Zero)
					return null;

				try { return Marshal.PtrToStringUni (namePtr); }
				finally { CoTaskMemFree (namePtr); }
			}
			catch
			{
				return null;
			}
			finally
			{
				if (pidl != IntPtr.Zero) ILFree (pidl);
				if (link != null) Marshal.ReleaseComObject (link);
			}
		}
	}

	/// <summary>Shell 显示名与图标（desktop.ini 本地化名、按目标 exe 取图标）。</summary>
	internal static class ShellInterop
	{
		public const uint SHGFI_ICON = 0x100;
		public const uint SHGFI_LARGEICON = 0x0;
		public const uint SHGFI_DISPLAYNAME = 0x200;
		public const uint SHGFI_USEFILEATTRIBUTES = 0x10;

		[StructLayout (LayoutKind.Sequential, CharSet = CharSet.Unicode)]
		public struct SHFILEINFO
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
		public static extern IntPtr SHGetFileInfo (string pszPath, uint dwFileAttributes,
			ref SHFILEINFO psfi, uint cbFileInfo, uint uFlags);

		[DllImport ("user32.dll")]
		public static extern bool DestroyIcon (IntPtr hIcon);

		public const uint SHGFI_PIDL = 0x8;

		[DllImport ("shell32.dll", CharSet = CharSet.Unicode)]
		public static extern int SHParseDisplayName ([MarshalAs (UnmanagedType.LPWStr)] string pszName,
			IntPtr pbc, out IntPtr ppidl, uint sfgaoIn, out uint psfgaoOut);

		[DllImport ("shell32.dll", CharSet = CharSet.Unicode)]
		public static extern IntPtr SHGetFileInfo (IntPtr pidl, uint dwFileAttributes,
			ref SHFILEINFO psfi, uint cbFileInfo, uint uFlags);

		[DllImport ("shell32.dll")]
		public static extern void ILFree (IntPtr pidl);

		public static string GetAppsFolderName (string aumid)
		{
			if (string.IsNullOrEmpty (aumid)) return null;
			IntPtr pidl;
			uint attributes;
			if (SHParseDisplayName ("shell:AppsFolder\\" + aumid, IntPtr.Zero, out pidl, 0, out attributes) != 0
				|| pidl == IntPtr.Zero)
				return null;

			try
			{
				var info = new SHFILEINFO ();
				IntPtr result = SHGetFileInfo (pidl, 0, ref info,
					(uint)Marshal.SizeOf (typeof (SHFILEINFO)), SHGFI_DISPLAYNAME | SHGFI_PIDL);
				return result != IntPtr.Zero && !string.IsNullOrEmpty (info.szDisplayName)
					? info.szDisplayName
					: null;
			}
			finally
			{
				ILFree (pidl);
			}
		}

		[ComImport]
		[Guid ("bcc18b79-ba16-442f-80c4-8a59c30c463b")]
		[InterfaceType (ComInterfaceType.InterfaceIsIUnknown)]
		private interface IShellItemImageFactory
		{
			[PreserveSig]
			int GetImage (SIZE size, int flags, out IntPtr phbm);
		}

		[StructLayout (LayoutKind.Sequential)]
		private struct SIZE
		{
			public int cx;
			public int cy;
			public SIZE (int width, int height) { cx = width; cy = height; }
		}

		private const int SIIGBF_ICONONLY = 0x4;

		[DllImport ("shell32.dll", CharSet = CharSet.Unicode)]
		private static extern int SHCreateItemFromParsingName (string pszPath, IntPtr pbc, ref Guid riid,
			[MarshalAs (UnmanagedType.Interface)] out object ppv);

		[DllImport ("gdi32.dll")]
		private static extern bool DeleteObject (IntPtr hObject);

		/// <summary>
		/// 用 IShellItemImageFactory 取 Metro/UWP 的“磁贴图标”：带应用自己的彩色/图片背景，
		/// 与任务栏/开始菜单显示一致（SHGetFileInfo 只有透明 logo）。
		/// </summary>
		public static ImageSource GetAppsFolderTileIcon (string aumid)
		{
			// IShellItemImageFactory 的图标处理器要求 STA；MTA 下会返回通用文件图标
			if (Thread.CurrentThread.GetApartmentState () != ApartmentState.STA)
			{
				ImageSource result = null;
				var thread = new Thread (() => { result = GetAppsFolderTileIconCore (aumid); });
				thread.SetApartmentState (ApartmentState.STA);
				thread.IsBackground = true;
				thread.Start ();
				thread.Join ();
				return result;
			}
			return GetAppsFolderTileIconCore (aumid);
		}

		private static ImageSource GetAppsFolderTileIconCore (string aumid)
		{
			if (string.IsNullOrEmpty (aumid)) return null;
			try
			{
				Guid iid = typeof (IShellItemImageFactory).GUID;
				object factoryObject;
				if (SHCreateItemFromParsingName ("shell:AppsFolder\\" + aumid, IntPtr.Zero, ref iid, out factoryObject) != 0
					|| factoryObject == null)
					return null;

				var factory = (IShellItemImageFactory)factoryObject;
				IntPtr hBitmap;
				int hr = factory.GetImage (new SIZE (32, 32), SIIGBF_ICONONLY, out hBitmap);
				Marshal.ReleaseComObject (factory);

				if (hr != 0 || hBitmap == IntPtr.Zero) return null;
				try
				{
					BitmapSource source = Imaging.CreateBitmapSourceFromHBitmap (hBitmap, IntPtr.Zero,
						Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions ());
					if (source != null) source.Freeze ();
					return source;
				}
				finally
				{
					DeleteObject (hBitmap);
				}
			}
			catch
			{
				return null;
			}
		}

		public static ImageSource GetAppsFolderIcon (string aumid)
		{
			if (string.IsNullOrEmpty (aumid)) return null;
			IntPtr pidl;
			uint attributes;
			if (SHParseDisplayName ("shell:AppsFolder\\" + aumid, IntPtr.Zero, out pidl, 0, out attributes) != 0
				|| pidl == IntPtr.Zero)
				return null;

			try
			{
				var info = new SHFILEINFO ();
				IntPtr result = SHGetFileInfo (pidl, 0, ref info,
					(uint)Marshal.SizeOf (typeof (SHFILEINFO)), SHGFI_ICON | SHGFI_LARGEICON | SHGFI_PIDL);
				if (result == IntPtr.Zero || info.hIcon == IntPtr.Zero) return null;

				try
				{
					ImageSource source = Imaging.CreateBitmapSourceFromHIcon (info.hIcon,
						Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions ());
					if (source != null) source.Freeze ();
					return source;
				}
				finally
				{
					DestroyIcon (info.hIcon);
				}
			}
			finally
			{
				ILFree (pidl);
			}
		}

		public static string GetDisplayName (string path)
		{
			if (string.IsNullOrEmpty (path)) return null;
			try
			{
				var info = new SHFILEINFO ();
				uint flags = SHGFI_DISPLAYNAME;
				if (!System.IO.File.Exists (path) && !System.IO.Directory.Exists (path))
					flags |= SHGFI_USEFILEATTRIBUTES;

				IntPtr result = SHGetFileInfo (path, 0, ref info,
					(uint)Marshal.SizeOf (typeof (SHFILEINFO)), flags);
				if (result != IntPtr.Zero && !string.IsNullOrEmpty (info.szDisplayName))
					return info.szDisplayName;
			}
			catch
			{
			}
			try { return System.IO.Path.GetFileNameWithoutExtension (path); }
			catch { return path; }
		}

		public static ImageSource GetIcon (string path)
		{
			if (string.IsNullOrEmpty (path)) return null;
			try
			{
				var info = new SHFILEINFO ();
				uint flags = SHGFI_ICON | SHGFI_LARGEICON;
				if (!System.IO.File.Exists (path) && !System.IO.Directory.Exists (path))
					flags |= SHGFI_USEFILEATTRIBUTES;

				IntPtr result = SHGetFileInfo (path, 0, ref info,
					(uint)Marshal.SizeOf (typeof (SHFILEINFO)), flags);
				if (result == IntPtr.Zero || info.hIcon == IntPtr.Zero) return null;

				try
				{
					ImageSource source = Imaging.CreateBitmapSourceFromHIcon (info.hIcon,
						Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions ());
					if (source != null) source.Freeze ();
					return source;
				}
				finally
				{
					DestroyIcon (info.hIcon);
				}
			}
			catch
			{
				return null;
			}
		}
	}

	public static class Utils
	{
		public static string GetQuickLaunchFolder ()
		{
			return Path.Combine (Environment.GetFolderPath (Environment.SpecialFolder.ApplicationData), @"Microsoft\Internet Explorer\Quick Launch");
		}
		/// <summary>直接读 .lnk 的 IconLocation（WshShortcut.IconLocation 经常为空）。</summary>
		public static string ReadLnkIconLocation (string lnkPath)
		{
			try
			{
				byte [] data = System.IO.File.ReadAllBytes (lnkPath);
				if (data.Length < 0x4C || BitConverter.ToUInt32 (data, 0) != 0x4C) return null;

				uint flags = BitConverter.ToUInt32 (data, 0x14);
				int offset = 0x4C;
				if ((flags & 0x01) != 0) offset += 2 + BitConverter.ToUInt16 (data, offset);
				if ((flags & 0x02) != 0) offset += (int)BitConverter.ToUInt32 (data, offset);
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

		public static IEnumerable<ShortcutInfo> EnumShortcutLinks (string folder)
		{
			var result = new List<ShortcutInfo> ();
			if (!System.IO.Directory.Exists (folder)) return result;

			foreach (string lnkPath in System.IO.Directory.GetFiles (folder, "*.lnk"))
			{
				var info = CreateShortcutInfo (lnkPath);
				if (info != null) result.Add (info);
			}
			return result;
		}

		/// <summary>创建单个快捷方式的描述信息。</summary>
		public static ShortcutInfo CreateShortcutInfo (string lnkPath)
		{
			WshShell shell = null;
			IWshShortcut shortcut = null;
			try
			{
				shell = new WshShell ();
				shortcut = (IWshShortcut)shell.CreateShortcut (lnkPath);

				string iconPath = "";
				int iconIndex = 0;
				string iconLoc = shortcut.IconLocation;
				if (!string.IsNullOrEmpty (iconLoc))
				{
					int commaIndex = iconLoc.LastIndexOf (',');
					if (commaIndex >= 0)
					{
						iconPath = iconLoc.Substring (0, commaIndex);
						int.TryParse (iconLoc.Substring (commaIndex + 1), out iconIndex);
					}
					else
					{
						iconPath = iconLoc;
					}
				}

				var info = new ShortcutInfo
				{
					Target = shortcut.TargetPath,
					LinkPath = lnkPath,
					Path = shortcut.TargetPath,
					Arguments = shortcut.Arguments ?? "",
					Description = shortcut.Description ?? "",
					HotKey = shortcut.Hotkey,
					ShowCommand = (int)shortcut.WindowStyle,
					WorkingDirectory = shortcut.WorkingDirectory ?? "",
					Icon = new Tuple<string, int> (iconPath, iconIndex)
				};
				info.ShellTarget = ShellLinkInfo.GetDesktopAbsolute (lnkPath);
				if (string.IsNullOrEmpty (info.Path))
					info.ShellDisplayName = ShellLinkInfo.GetNormalDisplay (lnkPath);
				return info;
			}
			catch
			{
				return null;
			}
			finally
			{
				if (shortcut != null) Marshal.ReleaseComObject (shortcut);
				if (shell != null) Marshal.ReleaseComObject (shell);
			}
		}

		// =====================================================
		// Win7+ 固定到任务栏
		// =====================================================
		public static string GetPinnedTaskbarFolder ()
		{
			return Path.Combine (Environment.GetFolderPath (Environment.SpecialFolder.ApplicationData),
				@"Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar");
		}

		/// <summary>从 Taskband\FavoritesResolve 提取固定项顺序（ANSI 路径）。</summary>
		public static List<string> GetPinnedOrder ()
		{
			var order = new List<string> ();
			try
			{
				using (var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey (
					@"Software\Microsoft\Windows\CurrentVersion\Explorer\Taskband"))
				{
					var bytes = key?.GetValue ("FavoritesResolve") as byte [];
					if (bytes == null) return order;

					string text = Encoding.GetEncoding (1252).GetString (bytes);
					foreach (Match match in Regex.Matches (text, @"[A-Za-z]:\\[ -~]{3,260}?\.lnk"))
					{
						string value = match.Value;
						if (!order.Contains (value, StringComparer.OrdinalIgnoreCase))
							order.Add (value);
					}
				}
			}
			catch
			{
			}
			return order;
		}

		/// <summary>
		/// 按任务栏顺序返回固定项。FavoritesResolve 里的路径不一定在 User Pinned 目录
		/// （例如 Windows Store 固定的是 Start Menu\Programs\Windows Store.lnk）。
		/// </summary>
		public static IEnumerable<ShortcutInfo> EnumPinnedTaskbarShortcuts ()
		{
			var result = new List<ShortcutInfo> ();
			var seen = new HashSet<string> (StringComparer.OrdinalIgnoreCase);

			// 1) Taskband 顺序：路径可能存在任意位置
			foreach (string pinnedPath in GetPinnedOrder ())
			{
				if (!System.IO.File.Exists (pinnedPath)) continue;
				if (!seen.Add (pinnedPath)) continue;

				var info = CreateShortcutInfo (pinnedPath);
				if (info != null) result.Add (info);
			}

			// 2) User Pinned 目录里剩余的 .lnk
			string folder = GetPinnedTaskbarFolder ();
			if (System.IO.Directory.Exists (folder))
			{
				foreach (string lnkPath in System.IO.Directory.GetFiles (folder, "*.lnk"))
				{
					if (!seen.Add (lnkPath)) continue;

					var info = CreateShortcutInfo (lnkPath);
					if (info != null) result.Add (info);
				}
			}

			return result;
		}

		/// <summary>从 Taskband\Favorites 提取 UWP AUMID（UTF-16，形如 Package!App）。</summary>
		public static List<string> GetPinnedUwpAumids ()
		{
			var result = new List<string> ();
			try
			{
				using (var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey (
					@"Software\Microsoft\Windows\CurrentVersion\Explorer\Taskband"))
				{
					var bytes = key?.GetValue ("Favorites") as byte [];
					if (bytes == null) return result;

					var seen = new HashSet<string> (StringComparer.OrdinalIgnoreCase);
					foreach (int offset in new int [] { 0, 1 })
					{
						if (offset >= bytes.Length) continue;
						string text = Encoding.Unicode.GetString (bytes, offset, bytes.Length - offset);
						foreach (Match match in Regex.Matches (text, @"[A-Za-z0-9._-]+![A-Za-z0-9._-]+"))
						{
							if (seen.Add (match.Value))
								result.Add (match.Value);
						}
					}
				}
			}
			catch
			{
			}
			return result;
		}

		/// <summary>固定到任务栏的 UWP 应用（没有 .lnk 路径，从 Taskband 的 AUMID 还原）。</summary>
		public static IEnumerable<ShortcutInfo> EnumPinnedUwpApps ()
		{
			var result = new List<ShortcutInfo> ();
			foreach (string aumid in GetPinnedUwpAumids ())
			{
				string name = ShellInterop.GetAppsFolderName (aumid);
				result.Add (new ShortcutInfo
				{
					LinkPath = "uwp:" + aumid,
					Path = aumid,
					ShellTarget = "shell:AppsFolder\\" + aumid,
					ShellDisplayName = name,
					Description = name ?? aumid,
					IsUwp = true,
					Aumid = aumid,
					Icon = new Tuple<string, int> ("", 0)
				});
			}
			return result;
		}

		public static IEnumerable<ScfInfo> EnumScfLinks (string folder)
		{
			var result = new List<ScfInfo> ();

			if (!Directory.Exists (folder))
				return result;

			string [] scfFiles = Directory.GetFiles (folder, "*.scf");
			foreach (string scfPath in scfFiles)
			{
				var info = ScfParser.Parse (scfPath);
				if (info != null)
					result.Add (info);
			}
			return result;
		}
	}
	public class QuickLaunchMonitor: IDisposable
	{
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

		private readonly string _folderPath;
		private readonly string _pinnedFolderPath;
		private readonly Dispatcher _dispatcher;
		private FileSystemWatcher _watcher;
		private FileSystemWatcher _pinnedWatcher;
		private Timer _refreshTimer;
		private bool _isDisposed;

		private Thread _taskbandThread;
		private IntPtr _taskbandKey = IntPtr.Zero;
		private IntPtr _taskbandEvent = IntPtr.Zero;

		public ObservableCollection<QuickLaunchItemViewModel> Items { get; private set; }

		public QuickLaunchMonitor (string folderPath, Dispatcher dispatcher)
		{
			if (folderPath == null)
				throw new ArgumentNullException ("folderPath");
			if (dispatcher == null)
				throw new ArgumentNullException ("dispatcher");

			_folderPath = folderPath;
			_pinnedFolderPath = Utils.GetPinnedTaskbarFolder ();
			_dispatcher = dispatcher;
			Items = new ObservableCollection<QuickLaunchItemViewModel> ();

			RefreshItems ();
			StartWatching ();
		}

		private void RefreshItems ()
		{
			if (_dispatcher.CheckAccess ())
				DoRefresh ();
			else
				_dispatcher.Invoke (new Action (DoRefresh));
		}

		private void DoRefresh ()
		{
			var newItems = new List<QuickLaunchItemViewModel> ();
			var seen = new HashSet<string> (StringComparer.OrdinalIgnoreCase);

			try
			{
				// 固定到任务栏的项优先，按任务栏顺序
				foreach (var link in Utils.EnumPinnedTaskbarShortcuts ())
					AddShortcut (link, newItems, seen);
			}
			catch (Exception ex)
			{
				System.Diagnostics.Debug.WriteLine ("加载固定项失败: " + ex.Message);
			}

			try
			{
				// UWP/Metro 固定项：Taskband 里只有 AUMID，没有 .lnk
				foreach (var app in Utils.EnumPinnedUwpApps ())
				{
					string key = "uwp|" + app.Aumid;
					if (!seen.Add (key)) continue;
					newItems.Add (new QuickLaunchItemViewModel (app));
				}
			}
			catch (Exception ex)
			{
				System.Diagnostics.Debug.WriteLine ("加载 UWP 固定项失败: " + ex.Message);
			}

			try
			{
				foreach (var link in Utils.EnumShortcutLinks (_folderPath))
					AddShortcut (link, newItems, seen);
			}
			catch (Exception ex)
			{
				System.Diagnostics.Debug.WriteLine ("加载 LNK 失败: " + ex.Message);
			}

			try
			{
				foreach (var scf in Utils.EnumScfLinks (_folderPath))
				{
					string key = "scf|" + (scf.FilePath ?? "");
					if (!seen.Add (key)) continue;
					newItems.Add (new QuickLaunchItemViewModel (scf));
				}
			}
			catch (Exception ex)
			{
				System.Diagnostics.Debug.WriteLine ("加载 SCF 失败: " + ex.Message);
			}

			Items.Clear ();
			foreach (var item in newItems)
				Items.Add (item);
		}

		/// <summary>按目标路径去重，只保留第一次出现的项（固定项优先）；不用快捷方式路径去重。</summary>
		private static void AddShortcut (ShortcutInfo info, List<QuickLaunchItemViewModel> items, HashSet<string> seen)
		{
			if (info == null) return;

			// 普通程序用目标路径；shell 项（File Explorer 等）用 IDList 的 DESKTOPABSOLUTE
			string identity = !string.IsNullOrEmpty (info.Path) ? info.Path : info.ShellTarget;
			if (!string.IsNullOrEmpty (identity))
			{
				if (!seen.Add ("id|" + identity)) return;
			}

			items.Add (new QuickLaunchItemViewModel (info));
		}

		private void StartWatching ()
		{
			_watcher = CreateWatcher (_folderPath);
			_pinnedWatcher = CreateWatcher (_pinnedFolderPath);
			StartTaskbandMonitor ();
		}

		private FileSystemWatcher CreateWatcher (string folder)
		{
			if (string.IsNullOrEmpty (folder) || !Directory.Exists (folder)) return null;

			var watcher = new FileSystemWatcher (folder)
			{
				NotifyFilter = NotifyFilters.FileName |
							   NotifyFilters.LastWrite |
							   NotifyFilters.Size |
							   NotifyFilters.CreationTime,
				IncludeSubdirectories = false,
				EnableRaisingEvents = true
			};

			watcher.Created += OnFileSystemChanged;
			watcher.Deleted += OnFileSystemChanged;
			watcher.Changed += OnFileSystemChanged;
			watcher.Renamed += OnFileSystemChanged;
			return watcher;
		}

		private void OnFileSystemChanged (object sender, FileSystemEventArgs e)
		{
			string ext = Path.GetExtension (e.FullPath)?.ToLower ();
			if (ext != ".lnk" && ext != ".scf")
				return;

			QueueRefresh ();
		}

		private void StartTaskbandMonitor ()
		{
			int rc = RegOpenKeyEx ((IntPtr)HKEY_CURRENT_USER,
				@"Software\Microsoft\Windows\CurrentVersion\Explorer\Taskband",
				0, KEY_NOTIFY, out _taskbandKey);
			if (rc != 0) return;

			_taskbandEvent = CreateEvent (IntPtr.Zero, false, false, null);
			if (_taskbandEvent == IntPtr.Zero)
			{
				RegCloseKey (_taskbandKey);
				_taskbandKey = IntPtr.Zero;
				return;
			}

			_taskbandThread = new Thread (TaskbandLoop);
			_taskbandThread.IsBackground = true;
			_taskbandThread.Name = "QuickLaunchMonitor.TaskbandNotify";
			_taskbandThread.Start ();
		}

		private void TaskbandLoop ()
		{
			while (!_isDisposed)
			{
				int rc = RegNotifyChangeKeyValue (_taskbandKey, false,
					REG_NOTIFY_CHANGE_NAME | REG_NOTIFY_CHANGE_LAST_SET, _taskbandEvent, true);
				if (rc != 0) break;

				uint r = WaitForSingleObject (_taskbandEvent, INFINITE);
				if (_isDisposed || r != WAIT_OBJECT_0) break;

				QueueRefresh ();
			}
		}

		private void QueueRefresh ()
		{
			if (_isDisposed) return;
			try
			{
				lock (this)
				{
					if (_refreshTimer != null) _refreshTimer.Dispose ();
					_refreshTimer = new Timer (RefreshTimerCallback, null, 300, Timeout.Infinite);
				}
			}
			catch
			{
			}
		}

		private void RefreshTimerCallback (object state)
		{
			if (_isDisposed) return;
			try { RefreshItems (); }
			catch { }
		}

		public void Dispose ()
		{
			if (_isDisposed) return;
			_isDisposed = true;

			if (_watcher != null)
			{
				_watcher.EnableRaisingEvents = false;
				_watcher.Dispose ();
				_watcher = null;
			}
			if (_pinnedWatcher != null)
			{
				_pinnedWatcher.EnableRaisingEvents = false;
				_pinnedWatcher.Dispose ();
				_pinnedWatcher = null;
			}

			lock (this)
			{
				if (_refreshTimer != null)
				{
					_refreshTimer.Dispose ();
					_refreshTimer = null;
				}
			}

			if (_taskbandEvent != IntPtr.Zero) SetEvent (_taskbandEvent);
			if (_taskbandThread != null)
			{
				_taskbandThread.Join (2000);
				_taskbandThread = null;
			}
			if (_taskbandKey != IntPtr.Zero)
			{
				RegCloseKey (_taskbandKey);
				_taskbandKey = IntPtr.Zero;
			}
			if (_taskbandEvent != IntPtr.Zero)
			{
				CloseHandle (_taskbandEvent);
				_taskbandEvent = IntPtr.Zero;
			}
		}
	}

	public class QuickLaunchItemViewModel
	{
		public string FilePath { get; private set; }
		public ShortcutInfo Data { get; private set; }
		public ImageSource IconSource { get; private set; }
		public string Description { get; private set; }
		public string Title { get; private set; }
		public ICommand LeftClickCommand { get; private set; }
		public QuickLaunchItemViewModel (ShortcutInfo info)
		{
			FilePath = info?.LinkPath;
			Data = info;
			// shell 项（File Explorer 等）优先用 IDList 的 NORMALDISPLAY，
			// 普通程序仍用 .lnk 的 Shell 显示名（desktop.ini 本地化名）。
			if (info != null && info.IsUwp)
				Title = info.ShellDisplayName ?? info.Aumid;
			else if (info != null && string.IsNullOrEmpty (info.Path) && !string.IsNullOrEmpty (info.ShellDisplayName))
				Title = info.ShellDisplayName;
			else
				Title = ShellInterop.GetDisplayName (info.LinkPath);

			// ToolTip 格式统一为：
			//   info.Description 为空/纯空白 -> "<Name>"
			//   否则                      -> "<Name>\n<Description>"
			// 经典快捷方式与 Modern/UWP 共用同一规则；不回退显示 info.Aumid。
			Description = Title ?? string.Empty;
			if (info != null && !string.IsNullOrWhiteSpace (info.Description))
				Description += "\n" + info.Description;

			LeftClickCommand = new RelayCommand (() => {
				try
				{
					if (info.IsUwp)
					{
						Process.Start (new ProcessStartInfo ("explorer.exe", "shell:AppsFolder\\" + info.Aumid)
						{
							UseShellExecute = true
						});
					}
					else
					{
						Process.Start (new ProcessStartInfo (info.LinkPath) {
							WorkingDirectory = info.WorkingDirectory,
							Arguments = info.Arguments,
							UseShellExecute = true
						});
					}
				}
				catch (Exception ex)
				{
					System.Diagnostics.Debug.WriteLine ("启动失败：" + ex.Message);
				}
			});

			IconSource = ExtractIcon (info);
		}
		private ImageSource ExtractIcon (ShortcutInfo info)
		{
			if (info.IsUwp)
			{
				// Win10+ 任务栏默认用 unplated（不带背景）资产；没有时才退回 plated 磁贴
				return ShellInterop.GetAppsFolderIcon (info.Aumid) ?? ShellInterop.GetAppsFolderTileIcon (info.Aumid);
			}

			// 1) WshShortcut 给出的 IconLocation
			if (info.Icon != null && !string.IsNullOrEmpty (info.Icon.Item1))
			{
				var explicitIcon = ExtractIconFromFile (info.Icon.Item1, info.Icon.Item2);
				if (explicitIcon != null) return explicitIcon;
			}

			// 2) 直接读 .lnk 的 IconLocation（desktop.ini/自定义图标，通常 WshShortcut 读不到）
			string iconLocation = Utils.ReadLnkIconLocation (info.LinkPath);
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

				var locationIcon = ExtractIconFromFile (file, index);
				if (locationIcon != null) return locationIcon;
			}

			// 3) 目标 exe 的 Shell 图标（不带快捷方式箭头）
			if (!string.IsNullOrEmpty (info.Path))
			{
				var targetIcon = ShellInterop.GetIcon (info.Path);
				if (targetIcon != null) return targetIcon;
			}

			// 4) 快捷方式自身（坏快捷方式兜底）
			return ShellInterop.GetIcon (info.LinkPath);
		}
		/// <summary>
		/// 从指定文件中提取指定索引的图标，并转换为 WPF ImageSource
		/// </summary>
		private ImageSource ExtractIconFromFile (string filePath, int index)
		{
			try
			{
				// 展开可能存在的环境变量
				string expandedPath = Environment.ExpandEnvironmentVariables (filePath);
				if (!System.IO.File.Exists (expandedPath) && !Directory.Exists (expandedPath))
					return null;

				IntPtr [] iconHandles = new IntPtr [1];
				// 使用 ExtractIconEx 可以获取指定索引的大图标或小图标
				// 参数：文件路径、索引、大图标数组、小图标数组、要提取的图标数量
				int count = NativeMethods.ExtractIconEx (expandedPath, index, null, iconHandles, 1);
				if (count > 0 && iconHandles [0] != IntPtr.Zero)
				{
					try
					{
						return Imaging.CreateBitmapSourceFromHIcon (
							iconHandles [0],
							Int32Rect.Empty,
							BitmapSizeOptions.FromEmptyOptions ());
					}
					finally
					{
						NativeMethods.DestroyIcon (iconHandles [0]);
					}
				}

				// 如果 ExtractIconEx 失败，交给 Shell（支持 .msc/.cpl/.ico 等复杂类型）
				return ShellInterop.GetIcon (expandedPath);
			}
			catch
			{
				return null;
			}
		}
		public bool OnRightClick (IntPtr ownerWindow)
		{
			ShortcutInfo info = Data;
			if (info != null && info.IsUwp)
				return ShellContextMenu.Show ("shell:AppsFolder\\" + info.Aumid, ownerWindow);

			return ShellContextMenu.Show (FilePath, ownerWindow);
		}

		// 在你的 QuickLaunchItemViewModel 或某个工厂方法中
		public QuickLaunchItemViewModel (ScfInfo info)
		{
			FilePath = info?.FilePath;
			Data = null; // ScfInfo 不是 ShortcutInfo
			Title = ShellInterop.GetDisplayName (info.FilePath);
			// 与其它 QuickLaunch 项统一：Description 空白时 ToolTip 只有 Name；否则为 Name\nDescription。
			Description = Title ?? string.Empty;
			if (info != null && !string.IsNullOrWhiteSpace (info.CommandType))
				Description += "\n" + info.CommandType;
			IconSource = ExtractIconFromSCF (info);

			//LeftClickCommand = new RelayCommand (() => {
			//	try
			//	{
			//		switch (info.CommandType?.ToLower ())
			//		{
			//			case "toggledesktop":
			//				// 模拟显示桌面的操作（最小化所有窗口）
			//				// 需要引用 COM 组件 "Microsoft Shell Controls and Automation" (Shell32)
			//				Shell32.Shell shell = new Shell32.Shell ();
			//				shell.MinimizeAll ();
			//				Marshal.ReleaseComObject (shell);
			//				break;
			//			case "explorer":
			//				Process.Start ("explorer.exe");
			//				break;
			//			// 可以继续添加其他命令的处理
			//			default:
			//				// 对未知命令，可以尝试直接启动该文件，让Windows自己处理
			//				Process.Start (new ProcessStartInfo (info.FilePath) { UseShellExecute = true });
			//				break;
			//		}
			//	}
			//	catch (Exception ex)
			//	{
			//		System.Diagnostics.Debug.WriteLine ("启动失败：" + ex.Message);
			//	}
			//});
			LeftClickCommand = new RelayCommand (() => {
				try
				{
					Process.Start (new ProcessStartInfo (info.FilePath) {
						UseShellExecute = true
					});
				}
				catch (Exception ex)
				{
					System.Diagnostics.Debug.WriteLine ("启动失败：" + ex.Message);
				}
			});
		}
		private ImageSource ExtractIconFromSCF (ScfInfo info)
		{
			// 第一优先级：使用 IconFile 指定的路径和索引（解析器已处理引号/逗号/负数索引及编码）。
			string iconPath = info.IconPath != null ? info.IconPath : null;
			int iconIndex = info.IconIndex;

			if (!string.IsNullOrEmpty (iconPath))
			{
				// 经典 SCF 常写裸文件名 IconFile=explorer.exe,3：相对路径按当前目录找不到时到 Windows/System32 解析。
				string expanded = Environment.ExpandEnvironmentVariables (iconPath);
				if (!System.IO.File.Exists (expanded) && !System.IO.Path.IsPathRooted (expanded) && expanded.IndexOf ('\\') < 0 && expanded.IndexOf ('/') < 0)
				{
					string windows = Environment.GetFolderPath (Environment.SpecialFolder.Windows);
					string system32 = Environment.GetFolderPath (Environment.SpecialFolder.System);
					foreach (string dir in new string [] { windows, system32 })
					{
						if (string.IsNullOrEmpty (dir)) continue;
						string candidate = System.IO.Path.Combine (dir, expanded);
						if (System.IO.File.Exists (candidate)) { iconPath = candidate; break; }
					}
				}
				var result = ExtractIconFromFile (iconPath, iconIndex);
				if (result != null)
					return result;
			}

			// 第二优先级：SCF 文件自身的 Shell 图标
			if (!string.IsNullOrEmpty (info.FilePath))
			{
				return ShellInterop.GetIcon (info.FilePath);
			}

			return null;
		}
	}
	internal static class NativeMethods
	{
		[DllImport ("shell32.dll", CharSet = CharSet.Auto)]
		public static extern int ExtractIconEx (string lpszFile, int nIconIndex,
			IntPtr [] phiconLarge, IntPtr [] phiconSmall, int nIcons);
		[DllImport ("user32.dll", SetLastError = true)]
		public static extern bool DestroyIcon (IntPtr hIcon);
	}
	/// <summary>弹出资源管理器风格的 Shell 上下文菜单（与 Program List 一致）。</summary>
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

		public static bool Show (string path, IntPtr ownerWindow)
		{
			bool shellItem = path.StartsWith ("shell:", StringComparison.OrdinalIgnoreCase)
				|| path.StartsWith ("::{", StringComparison.Ordinal);
			if (string.IsNullOrEmpty (path) || (!shellItem && !System.IO.File.Exists (path) && !System.IO.Directory.Exists (path)))
				return false;

			IntPtr pidl;
			uint attributes;
			if (SHParseDisplayName (path, IntPtr.Zero, out pidl, 0, out attributes) != 0 || pidl == IntPtr.Zero)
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

	public class RelayCommand: ICommand
	{
		private readonly Action _execute;
		private readonly Func<bool> _canExecute;
		public RelayCommand (Action execute, Func<bool> canExecute = null)
		{
			_execute = execute;
			_canExecute = canExecute;
		}
		public bool CanExecute (object parameter)
		{
			return _canExecute == null || _canExecute ();
		}
		public event EventHandler CanExecuteChanged
		{
			add { CommandManager.RequerySuggested += value; }
			remove { CommandManager.RequerySuggested -= value; }
		}
		public void Execute (object parameter)
		{
			_execute ();
		}
	}
}
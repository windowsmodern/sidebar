using System;
using System.Runtime.InteropServices;
using System.Text;

namespace WindowsModern.ProgramList
{
	/// <summary>
	/// 用 COM IShellLinkW / IPersistFile 读取传统 .lnk 的目标与图标位置。
	/// 目标依次尝试：解析后的路径 → 原始路径 → 仅 IDList 时的文件系统路径。
	/// 注意：Win10 打包 Modern/UWP 应用不是传统 .lnk（其图标由 Shell 的 shell:AppsFolder\&lt;AUMID&gt; 命名空间解析），
	/// 应走 ProgramListWatcher.cs 中的 ShellIcon.GetIcon(..., true)，不要用包内 stub exe 的 ExtractIcon。
	/// </summary>
	internal static class ShellLinkCom
	{
		private const uint SLGP_RAWPATH = 0x4;
		private const int SIGDN_FILESYSPATH = unchecked ((int)0x80058000);
		private const int PathCapacity = 32768;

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
			[PreserveSig]
			int GetIDList (out IntPtr ppidl);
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
			[PreserveSig]
			int GetIconLocation (StringBuilder pszIconPath, int cch, out int piIcon);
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
			[PreserveSig]
			int Load ([MarshalAs (UnmanagedType.LPWStr)] string pszFileName, uint dwMode);
			void Save ([MarshalAs (UnmanagedType.LPWStr)] string pszFileName, bool fRemember);
			void SaveCompleted ([MarshalAs (UnmanagedType.LPWStr)] string pszFileName);
			void GetCurFile ([MarshalAs (UnmanagedType.LPWStr)] out string ppszFileName);
		}

		[DllImport ("shell32.dll", CharSet = CharSet.Unicode)]
		private static extern int SHGetNameFromIDList (IntPtr pidl, int sigdnName, out IntPtr ppszName);

		[DllImport ("shell32.dll")]
		private static extern void ILFree (IntPtr pidl);

		public static string GetTargetPath (string lnkPath)
		{
			if (string.IsNullOrEmpty (lnkPath)) return null;
			IShellLinkW link = null;
			try
			{
				link = (IShellLinkW)new ShellLinkCoClass ();
				if (((IPersistFile)link).Load (lnkPath, 0) != 0) return null;

				string target = GetPath (link, 0u);
				if (string.IsNullOrEmpty (target)) target = GetPath (link, SLGP_RAWPATH);
				if (string.IsNullOrEmpty (target)) target = GetPathFromIDList (link);
				if (string.IsNullOrEmpty (target)) return null;
				return Environment.ExpandEnvironmentVariables (target);
			}
			catch
			{
				return null;
			}
			finally
			{
				if (link != null)
				{
					try { Marshal.FinalReleaseComObject (link); }
					catch { }
				}
			}
		}

		private static string GetPath (IShellLinkW link, uint flags)
		{
			var buffer = new StringBuilder (PathCapacity);
			if (link.GetPath (buffer, buffer.Capacity, IntPtr.Zero, flags) != 0) return null;
			return buffer.Length == 0 ? null : buffer.ToString ();
		}

		private static string GetPathFromIDList (IShellLinkW link)
		{
			IntPtr pidl = IntPtr.Zero;
			IntPtr name = IntPtr.Zero;
			try
			{
				if (link.GetIDList (out pidl) != 0 || pidl == IntPtr.Zero) return null;
				// SIGDN_FILESYSPATH 把 PIDL 解析为 Win32 文件系统路径（Vista+）；仅含 PIDL 的快捷方式在这里兜底。
				if (SHGetNameFromIDList (pidl, SIGDN_FILESYSPATH, out name) != 0 || name == IntPtr.Zero) return null;
				return Marshal.PtrToStringUni (name);
			}
			catch
			{
				return null;
			}
			finally
			{
				if (name != IntPtr.Zero) Marshal.FreeCoTaskMem (name);
				if (pidl != IntPtr.Zero) ILFree (pidl);
			}
		}

		public static string GetIconLocation (string lnkPath)
		{
			if (string.IsNullOrEmpty (lnkPath)) return null;
			IShellLinkW link = null;
			try
			{
				link = (IShellLinkW)new ShellLinkCoClass ();
				if (((IPersistFile)link).Load (lnkPath, 0) != 0) return null;

				var buffer = new StringBuilder (PathCapacity);
				int index;
				if (link.GetIconLocation (buffer, buffer.Capacity, out index) != 0 || buffer.Length == 0) return null;

				string text = buffer.ToString ();
				if (text.IndexOf (',') < 0) text = text + "," + index;
				return Environment.ExpandEnvironmentVariables (text);
			}
			catch
			{
				return null;
			}
			finally
			{
				if (link != null)
				{
					try { Marshal.FinalReleaseComObject (link); }
					catch { }
				}
			}
		}
	}
}

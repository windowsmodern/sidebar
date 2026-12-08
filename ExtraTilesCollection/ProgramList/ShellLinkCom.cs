using System;
using System.Runtime.InteropServices;
using System.Text;

namespace WindowsModern.ProgramList
{
	/// <summary>用 COM IShellLink 读取快捷方式目标与图标位置（兼容仅含 IDList 的 .lnk）。</summary>
	internal static class ShellLinkCom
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

		public static string GetTargetPath (string lnkPath)
		{
			try
			{
				var link = (IShellLinkW)new ShellLinkCoClass ();
				((IPersistFile)link).Load (lnkPath, 0);

				var buffer = new StringBuilder (1024);
				if (link.GetPath (buffer, buffer.Capacity, IntPtr.Zero, 0) == 0 && buffer.Length > 0)
					return Environment.ExpandEnvironmentVariables (buffer.ToString ());
			}
			catch
			{
			}
			return null;
		}

		public static string GetIconLocation (string lnkPath)
		{
			try
			{
				var link = (IShellLinkW)new ShellLinkCoClass ();
				((IPersistFile)link).Load (lnkPath, 0);

				var buffer = new StringBuilder (1024);
				int index;
				link.GetIconLocation (buffer, buffer.Capacity, out index);
				if (buffer.Length == 0) return null;

				string text = buffer.ToString ();
				if (text.IndexOf (',') < 0) text = text + "," + index;
				return Environment.ExpandEnvironmentVariables (text);
			}
			catch
			{
				return null;
			}
		}
	}
}

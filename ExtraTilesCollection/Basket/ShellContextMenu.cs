using System;
using System.IO;
using System.Runtime.InteropServices;
namespace WindowsModern.Basket
{
	/// <summary>
	/// 提供调出原生 Shell 文件右键菜单的功能（源自 ProgramListWatcher 的稳健实现）。
	/// </summary>
	public static class ShellContextMenu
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
		/// <summary>
		/// 显示原生 Shell 右键菜单。
		/// </summary>
		/// <param name="path">文件或文件夹路径。</param>
		/// <param name="ownerWindow">父窗口句柄。</param>
		/// <returns>是否成功调出菜单。</returns>
		public static bool Show (string path, IntPtr ownerWindow)
		{
			if (string.IsNullOrEmpty (path)) return false;
			string parsePath = path;
			if (!File.Exists (parsePath) && !Directory.Exists (parsePath))
			{
				// 如果是 Modern App 的 AUMID（以 ! 结尾或包含 !）
				if (parsePath.IndexOf ('!') > 0)
					parsePath = "shell:AppsFolder\\" + parsePath;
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
}
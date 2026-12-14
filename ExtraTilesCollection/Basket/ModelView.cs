using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Data;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Sidebar;
namespace WindowsModern.Basket
{
	/// <summary>
	/// Basket 磁贴的视图模型。
	/// </summary>
	public class BasketViewModel: INotifyPropertyChanged, IDisposable
	{
		private readonly ITileConfig _config;
		private string _firstItem;
		private bool _disposed;
		/// <summary>
		/// 篮子中的路径集合。
		/// </summary>
		public PathList Items { get; private set; }
		/// <summary>
		/// 篮子中的第一个文件路径，用于主磁贴预览。
		/// </summary>
		public string FirstItem
		{
			get { return _firstItem; }
			private set
			{
				if (_firstItem != value)
				{
					_firstItem = value;
					OnPropertyChanged ("FirstItem");
				}
			}
		}
		/// <summary>
		/// 篮子中的文件总数。
		/// </summary>
		public int Count
		{
			get { return Items.Count; }
		}
		/// <summary>
		/// 篮子是否为空。
		/// </summary>
		public bool IsEmpty
		{
			get { return Items.Count == 0; }
		}
		/// <summary>
		/// 初始化 <see cref="BasketViewModel"/> 实例。
		/// </summary>
		/// <param name="config">磁贴配置。</param>
		public BasketViewModel (ITileConfig config)
		{
			_config = config;
			var section = _config.Xml.GetSection ("Data/Basket");
			Items = section.Get<PathList> ("Paths", new PathList ());
			Items.CollectionChanged += OnItemsChanged;
			UpdateFirstItem ();
		}
		/// <summary>
		/// 添加文件路径到篮子中。
		/// </summary>
		/// <param name="path">文件路径。</param>
		public void Add (string path)
		{
			if (!string.IsNullOrEmpty (path))
			{
				Items.Add (path);
				Save ();
			}
		}
		/// <summary>
		/// 从篮子中移除文件路径。
		/// </summary>
		/// <param name="path">文件路径。</param>
		public void Remove (string path)
		{
			if (Items.Remove (path))
			{
				Save ();
			}
		}
		/// <summary>
		/// 清空篮子。
		/// </summary>
		public void Empty ()
		{
			Items.Clear ();
			Save ();
		}
		private void OnItemsChanged (object sender, NotifyCollectionChangedEventArgs e)
		{
			UpdateFirstItem ();
			OnPropertyChanged ("Count");
			OnPropertyChanged ("IsEmpty");
		}
		private void UpdateFirstItem ()
		{
			FirstItem = Items.FirstOrDefault ();
		}
		private void Save ()
		{
			var section = _config.Xml.GetSection ("Data/Basket");
			section.Set ("Paths", Items);
		}
		/// <summary>
		/// 属性变更事件。
		/// </summary>
		public event PropertyChangedEventHandler PropertyChanged;
		/// <summary>
		/// 触发属性变更事件。
		/// </summary>
		/// <param name="propertyName">属性名称。</param>
		protected void OnPropertyChanged (string propertyName)
		{
			var handler = PropertyChanged;
			if (handler != null)
			{
				handler (this, new PropertyChangedEventArgs (propertyName));
			}
		}
		/// <summary>
		/// 释放资源并清理事件。
		/// </summary>
		public void Dispose ()
		{
			Dispose (true);
			GC.SuppressFinalize (this);
		}
		/// <summary>
		/// 释放资源并清理事件。
		/// </summary>
		/// <param name="disposing">是否由 Dispose 调用。</param>
		protected virtual void Dispose (bool disposing)
		{
			if (_disposed)
			{
				return;
			}
			if (disposing)
			{
				if (Items != null)
				{
					Items.CollectionChanged -= OnItemsChanged;
					Items.Dispose ();
				}
				PropertyChanged = null;
			}
			_disposed = true;
		}
	}
	/// <summary>
	/// 提供从 Shell 获取文件图标和缩略图的功能，并兼容 Windows XP。
	/// </summary>
	public static class ShellIconLoader
	{
		private static readonly Dictionary<string, ImageSource> _cache = new Dictionary<string, ImageSource> ();
		private static readonly object _cacheLock = new object ();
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
		[StructLayout (LayoutKind.Sequential)]
		private struct SIZE
		{
			public int cx;
			public int cy;
			public SIZE (int cx, int cy)
			{
				this.cx = cx;
				this.cy = cy;
			}
		}
		[Flags]
		private enum SIIGBF
		{
			SIIGBF_RESIZETOFIT = 0x00,
			SIIGBF_BIGGERSIZEOK = 0x01,
			SIIGBF_MEMORYONLY = 0x02,
			SIIGBF_ICONONLY = 0x04,
			SIIGBF_THUMBNAILONLY = 0x08,
			SIIGBF_INCACHEONLY = 0x10
		}
		[ComImport]
		[Guid ("bcc18b79-ba16-442f-80c4-8a59c30c463b")]
		[InterfaceType (ComInterfaceType.InterfaceIsIUnknown)]
		private interface IShellItemImageFactory
		{
			[PreserveSig]
			int GetImage (SIZE size, SIIGBF flags, out IntPtr phbm);
		}
		[ComImport]
		[Guid ("46EB5926-582E-4017-9FDF-E8998DAA0950")]
		[InterfaceType (ComInterfaceType.InterfaceIsIUnknown)]
		private interface IImageList
		{
			[PreserveSig]
			int Add (IntPtr hbmImage, IntPtr hbmMask, ref int pi);
			[PreserveSig]
			int ReplaceIcon (int i, IntPtr hicon, ref int pi);
			[PreserveSig]
			int SetOverlayImage (int iImage, int iOverlay);
			[PreserveSig]
			int Replace (int i, IntPtr hbmImage, IntPtr hbmMask);
			[PreserveSig]
			int AddMasked (IntPtr hbmImage, int crMask, ref int pi);
			[PreserveSig]
			int Draw (IntPtr pimldp);
			[PreserveSig]
			int Remove (int i);
			[PreserveSig]
			int GetIcon (int i, int flags, ref IntPtr picon);
		}
		[DllImport ("shell32.dll", CharSet = CharSet.Unicode)]
		private static extern IntPtr SHGetFileInfo (string pszPath, uint dwFileAttributes, ref SHFILEINFO psfi, uint cbFileInfo, uint uFlags);
		[DllImport ("shell32.dll", CharSet = CharSet.Unicode)]
		private static extern int SHCreateItemFromParsingName (string pszPath, IntPtr pbc, ref Guid riid, out IShellItemImageFactory ppv);
		[DllImport ("comctl32.dll")]
		private static extern int SHGetImageList (int iImageList, ref Guid riid, out IImageList ppv);
		[DllImport ("user32.dll", SetLastError = true)]
		private static extern bool DestroyIcon (IntPtr hIcon);
		[DllImport ("gdi32.dll")]
		private static extern bool DeleteObject (IntPtr hObject);
		private const uint SHGFI_ICON = 0x000000100;
		private const uint SHGFI_LARGEICON = 0x000000000;
		private const uint SHGFI_SYSICONINDEX = 0x000004000;
		private const int SHIL_JUMBO = 0x4;
		private const int ILD_TRANSPARENT = 0x1;
		/// <summary>
		/// 获取指定路径的系统图标或缩略图。
		/// </summary>
		/// <param name="path">文件路径。</param>
		/// <returns>图像源。</returns>
		public static ImageSource GetPreview (string path)
		{
			if (string.IsNullOrEmpty (path))
			{
				return null;
			}
			lock (_cacheLock)
			{
				if (_cache.ContainsKey (path))
				{
					return _cache [path];
				}
			}
			ImageSource result = null;
			string ext = Path.GetExtension (path).ToLowerInvariant ();
			if (ext == ".png" || ext == ".jpg" || ext == ".jpeg" || ext == ".bmp" || ext == ".gif")
			{
				try
				{
					var bmp = new BitmapImage ();
					bmp.BeginInit ();
					bmp.CacheOption = BitmapCacheOption.OnLoad;
					bmp.UriSource = new Uri (path);
					bmp.DecodePixelWidth = 256;
					bmp.EndInit ();
					bmp.Freeze ();
					result = bmp;
				}
				catch
				{
				}
			}
			if (result == null && Environment.OSVersion.Version.Major >= 6)
			{
				result = GetShellThumbnail (path);
			}
			if (result == null)
			{
				result = GetSystemIcon (path, true);
			}
			if (result == null)
			{
				result = GetSystemIcon (path, false);
			}
			if (result != null)
			{
				lock (_cacheLock)
				{
					_cache [path] = result;
				}
			}
			return result;
		}
		private static ImageSource GetShellThumbnail (string path)
		{
			try
			{
				Guid iid = new Guid ("bcc18b79-ba16-442f-80c4-8a59c30c463b");
				IShellItemImageFactory factory;
				int hr = SHCreateItemFromParsingName (path, IntPtr.Zero, ref iid, out factory);
				if (hr == 0 && factory != null)
				{
					IntPtr hBitmap;
					hr = factory.GetImage (new SIZE (256, 256), SIIGBF.SIIGBF_THUMBNAILONLY, out hBitmap);
					if (hr == 0 && hBitmap != IntPtr.Zero)
					{
						try
						{
							ImageSource source = Imaging.CreateBitmapSourceFromHBitmap (hBitmap, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions ());
							source.Freeze ();
							return source;
						}
						finally
						{
							DeleteObject (hBitmap);
						}
					}
				}
			}
			catch
			{
			}
			return null;
		}
		private static ImageSource GetSystemIcon (string path, bool tryJumbo)
		{
			if (tryJumbo && Environment.OSVersion.Version.Major >= 6)
			{
				try
				{
					SHFILEINFO shfi = new SHFILEINFO ();
					IntPtr result = SHGetFileInfo (path, 0, ref shfi, (uint)Marshal.SizeOf (shfi), SHGFI_SYSICONINDEX);
					if (result != IntPtr.Zero)
					{
						Guid iidImageList = new Guid ("46EB5926-582E-4017-9FDF-E8998DAA0950");
						IImageList imageList;
						int hr = SHGetImageList (SHIL_JUMBO, ref iidImageList, out imageList);
						if (hr == 0 && imageList != null)
						{
							IntPtr hIcon = IntPtr.Zero;
							hr = imageList.GetIcon (shfi.iIcon, ILD_TRANSPARENT, ref hIcon);
							if (hr == 0 && hIcon != IntPtr.Zero)
							{
								try
								{
									ImageSource source = Imaging.CreateBitmapSourceFromHIcon (hIcon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions ());
									source.Freeze ();
									return source;
								}
								finally
								{
									DestroyIcon (hIcon);
								}
							}
						}
					}
				}
				catch
				{
				}
			}
			try
			{
				SHFILEINFO shfi = new SHFILEINFO ();
				IntPtr result = SHGetFileInfo (path, 0, ref shfi, (uint)Marshal.SizeOf (shfi), SHGFI_ICON | SHGFI_LARGEICON);
				if (result != IntPtr.Zero)
				{
					try
					{
						ImageSource source = Imaging.CreateBitmapSourceFromHIcon (shfi.hIcon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions ());
						source.Freeze ();
						return source;
					}
					finally
					{
						DestroyIcon (shfi.hIcon);
					}
				}
			}
			catch
			{
			}
			return null;
		}
	}
	/// <summary>
	/// 用于监听指定文件夹 Shell 变更的监视器。
	/// </summary>
	public sealed class ShellChangeMonitor: IDisposable
	{
		private const uint SHCNE_CREATE = 0x00000002;
		private const uint SHCNE_DELETE = 0x00000004;
		private const uint SHCNE_RENAME = 0x00000008;
		private const uint SHCNE_UPDATEDIR = 0x00001000;
		private const uint SHCNRF_InterruptLevel = 0x0001;
		private const uint SHCNRF_ShellLevel = 0x0002;
		private const int WM_SHNOTIFY = 0x0401;
		[StructLayout (LayoutKind.Sequential)]
		private struct SHChangeNotifyEntry
		{
			public IntPtr pIdl;
			[MarshalAs (UnmanagedType.Bool)]
			public bool fRecursive;
		}
		[DllImport ("shell32.dll", CharSet = CharSet.Unicode)]
		private static extern uint SHChangeNotifyRegister (IntPtr hWnd, uint fSources, uint fEvents, uint wMsg, int cEntries, [MarshalAs (UnmanagedType.LPArray)] SHChangeNotifyEntry [] pshcne);
		[DllImport ("shell32.dll")]
		private static extern bool SHChangeNotifyDeregister (uint hNotify);
		[DllImport ("shell32.dll", CharSet = CharSet.Unicode)]
		private static extern IntPtr ILCreateFromPath (string pszPath);
		[DllImport ("shell32.dll")]
		private static extern void ILFree (IntPtr pidl);
		private readonly HwndSource _hwndSource;
		private uint _notifyId;
		private IntPtr _pidl;
		private bool _disposed;
		/// <summary>
		/// 当监视的文件夹发生变化时发生。
		/// </summary>
		public event EventHandler Changed;
		/// <summary>
		/// 初始化 <see cref="ShellChangeMonitor"/> 实例。
		/// </summary>
		/// <param name="folderPath">要监视的文件夹路径。</param>
		public ShellChangeMonitor (string folderPath)
		{
			var parameters = new HwndSourceParameters ("BasketShellMonitor") {
				WindowStyle = 0,
				Width = 0,
				Height = 0
			};
			_hwndSource = new HwndSource (parameters);
			_hwndSource.AddHook (WndProc);
			_pidl = ILCreateFromPath (folderPath);
			if (_pidl != IntPtr.Zero)
			{
				var entry = new SHChangeNotifyEntry { pIdl = _pidl, fRecursive = true };
				_notifyId = SHChangeNotifyRegister (
					_hwndSource.Handle,
					SHCNRF_InterruptLevel | SHCNRF_ShellLevel,
					SHCNE_CREATE | SHCNE_DELETE | SHCNE_RENAME | SHCNE_UPDATEDIR,
					WM_SHNOTIFY,
					1,
					new [] { entry });
			}
		}
		private IntPtr WndProc (IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
		{
			if (msg == WM_SHNOTIFY)
			{
				var handler = Changed;
				if (handler != null)
				{
					handler (this, EventArgs.Empty);
				}
				handled = true;
			}
			return IntPtr.Zero;
		}
		/// <summary>
		/// 释放资源并清理事件。
		/// </summary>
		public void Dispose ()
		{
			if (_disposed)
			{
				return;
			}
			if (_notifyId != 0)
			{
				SHChangeNotifyDeregister (_notifyId);
				_notifyId = 0;
			}
			if (_pidl != IntPtr.Zero)
			{
				ILFree (_pidl);
				_pidl = IntPtr.Zero;
			}
			if (_hwndSource != null)
			{
				_hwndSource.RemoveHook (WndProc);
				_hwndSource.Dispose ();
			}
			Changed = null;
			_disposed = true;
		}
	}
	/// <summary>
	/// 将路径转换为 Shell 图标或图片预览。
	/// </summary>
	public class PathToPreviewConverter: IValueConverter
	{
		/// <summary>
		/// 转换方法。
		/// </summary>
		public object Convert (object value, Type targetType, object parameter, CultureInfo culture)
		{
			string path = value as string;
			if (string.IsNullOrEmpty (path))
			{
				return null;
			}
			return ShellIconLoader.GetPreview (path);
		}
		/// <summary>
		/// 反向转换。
		/// </summary>
		public object ConvertBack (object value, Type targetType, object parameter, CultureInfo culture)
		{
			throw new NotImplementedException ();
		}
	}
	/// <summary>
	/// 将布尔值取反后转为可见性。
	/// </summary>
	public class InverseBoolToVisibilityConverter: IValueConverter
	{
		/// <summary>
		/// 转换方法。
		/// </summary>
		public object Convert (object value, Type targetType, object parameter, CultureInfo culture)
		{
			if (value is bool && (bool)value)
			{
				return Visibility.Collapsed;
			}
			return Visibility.Visible;
		}
		/// <summary>
		/// 反向转换。
		/// </summary>
		public object ConvertBack (object value, Type targetType, object parameter, CultureInfo culture)
		{
			throw new NotImplementedException ();
		}
	}
	/// <summary>
	/// 将字符串路径转为显示名称。
	/// </summary>
	public class PathToNameConverter: IValueConverter
	{
		/// <summary>
		/// 转换方法。
		/// </summary>
		public object Convert (object value, Type targetType, object parameter, CultureInfo culture)
		{
			string path = value as string;
			if (string.IsNullOrEmpty (path))
			{
				return string.Empty;
			}
			return Path.GetFileName (path);
		}
		/// <summary>
		/// 反向转换。
		/// </summary>
		public object ConvertBack (object value, Type targetType, object parameter, CultureInfo culture)
		{
			throw new NotImplementedException ();
		}
	}
	/// <summary>
	/// 将数量转换为布尔值（用于判断是否多选）。
	/// </summary>
	public class CountToBoolConverter: IValueConverter
	{
		/// <summary>
		/// 转换器单例。
		/// </summary>
		public static readonly CountToBoolConverter Instance = new CountToBoolConverter ();
		/// <summary>
		/// 转换方法。
		/// </summary>
		public object Convert (object value, Type targetType, object parameter, CultureInfo culture)
		{
			if (value is int)
			{
				int count = (int)value;
				return count > 1;
			}
			return false;
		}
		/// <summary>
		/// 反向转换。
		/// </summary>
		public object ConvertBack (object value, Type targetType, object parameter, CultureInfo culture)
		{
			throw new NotImplementedException ();
		}
	}
}
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace WindowsModern.NotificationHistoryTile
{
	public static class IconHelper
	{
		[DllImport ("user32.dll", SetLastError = true)]
		private static extern bool DestroyIcon (IntPtr hIcon);
		/// <summary>
		/// Decodes an original multi-resolution ICO (all frames preserved). The largest frame is chosen for display
		/// and frozen so WPF can scale it down cleanly; history persistence keeps the original ICO bytes instead.
		/// </summary>
		public static ImageSource FromIconIco (byte [] icoBytes)
		{
			if (icoBytes == null || icoBytes.Length == 0) return null;
			try
			{
				using (var stream = new MemoryStream (icoBytes, false))
				{
					var decoder = new IconBitmapDecoder (stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
					BitmapFrame best = null;
					long bestArea = -1;
					foreach (BitmapFrame frame in decoder.Frames)
					{
						long area = (long)frame.PixelWidth * frame.PixelHeight;
						if (area > bestArea) { best = frame; bestArea = area; }
					}
					if (best == null) return null;
					if (best.CanFreeze && !best.IsFrozen) best.Freeze ();
					return best;
				}
			}
			catch { return null; }
		}

		/// <summary>Decodes the fallback PNG bitmap transported with a captured notification. The stream is copied on load and the result is frozen for UI use.</summary>
		public static ImageSource FromIconPng (byte [] pngBytes)
		{
			if (pngBytes == null || pngBytes.Length == 0) return null;
			try
			{
				using (var stream = new MemoryStream (pngBytes, false))
				{
					var bitmap = new BitmapImage ();
					bitmap.BeginInit ();
					bitmap.CacheOption = BitmapCacheOption.OnLoad;
					bitmap.StreamSource = stream;
					bitmap.EndInit ();
					bitmap.Freeze ();
					return bitmap;
				}
			}
			catch { return null; }
		}

		/// <summary>
		/// Resolves the icon to render for a captured notification: original multi-resolution ICO first,
		/// then the rendered PNG fallback, then legacy HICON / InfoType fallbacks for old hook versions.
		/// </summary>
		public static ImageSource FromNotification (NotificationData notification)
		{
			if (notification == null) return null;
			var ico = FromIconIco (notification.IconIco);
			if (ico != null) return ico;
			var embedded = FromIconPng (notification.IconPng);
			if (embedded != null) return embedded;
			var legacy = FromHIcon (notification.HIcon);
			if (legacy != null) return legacy;
			return FromInfoType (notification.InfoType);
		}

		public static ImageSource FromInfoType (NotifyIconInfoType infoType)
		{
			return FromHIcon (GetSystemIconHandle (infoType));
		}

		/// <summary>Returns a shared system HICON for NIIF_INFO/WARNING/ERROR; never destroy this handle.</summary>
		public static IntPtr GetSystemIconHandle (NotifyIconInfoType infoType)
		{
			try
			{
				switch (infoType)
				{
					case NotifyIconInfoType.Info: return SystemIcons.Information.Handle;
					case NotifyIconInfoType.Warning: return SystemIcons.Warning.Handle;
					case NotifyIconInfoType.Error: return SystemIcons.Error.Handle;
					default: return IntPtr.Zero;
				}
			}
			catch { return IntPtr.Zero; }
		}

		public static ImageSource FromHIcon (IntPtr hIcon)
		{
			if (hIcon == IntPtr.Zero) return null;

			try
			{
				// 关键一步：把 HICON 转成 BitmapSource
				BitmapSource bs = Imaging.CreateBitmapSourceFromHIcon (
					hIcon,
					Int32Rect.Empty,
					BitmapSizeOptions.FromEmptyOptions ());

				// 冻结，方便跨线程使用，也提升渲染性能
				bs.Freeze ();
				return bs;
			}
			catch { return null; }
			finally
			{
				// 如果这个 HICON 是你自己 new 出来的（比如 ExtractIcon 返回的），
				// 用完必须销毁，否则 GDI 句柄泄漏。
				// 如果 HICON 来自系统/别处、不属于你，就不要在这里销毁。
				//DestroyIcon (hIcon);
			}
		}
	}
	public static class Native
	{
		[DllImport ("user32.dll")]
		public static extern bool PostMessage (IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);
	}
}

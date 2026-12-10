using System;
using System.IO;
using System.Windows.Media.Imaging;

namespace WindowsModern.SlideshowTile
{
	/// <summary>
	/// 按目标显示宽度解码图片，避免把原始分辨率整张解进内存。
	/// </summary>
	internal static class ImageLoader
	{
		public static BitmapImage Load (string file, int decodeWidth)
		{
			if (string.IsNullOrEmpty (file)) return null;
			if (decodeWidth <= 0) decodeWidth = 1;

			using (var stream = new FileStream (file, FileMode.Open, FileAccess.Read, FileShare.Read))
			{
				var bitmap = new BitmapImage ();
				bitmap.BeginInit ();
				bitmap.StreamSource = stream;
				bitmap.CacheOption = BitmapCacheOption.OnLoad;   // 解码后立即释放流，不锁文件
				bitmap.DecodePixelWidth = decodeWidth;           // 必须在 EndInit 之前
				bitmap.EndInit ();
				bitmap.Freeze ();
				return bitmap;
			}
		}
	}
}

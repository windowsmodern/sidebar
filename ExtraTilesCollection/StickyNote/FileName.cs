using System;
using System.IO;
using System.Globalization;

namespace WindowsModern.StickyNote
{
	public static class FileNameHelper
	{
		private const int MaxFileNameLength = 200;
		/// <summary>
		/// 生成符合 Windows 规范且长度安全的时间文件名
		/// </summary>
		public static string GenerateSafeFileName (DateTime dateTime, bool includeMilliseconds = false, string extension = ".stickynote")
		{
			string baseName = dateTime.ToString ("F", CultureInfo.CurrentCulture);
			if (includeMilliseconds)
			{
				baseName += dateTime.ToString (".fff", CultureInfo.CurrentCulture);
			}
			foreach (char c in Path.GetInvalidFileNameChars ())
			{
				baseName = baseName.Replace (c, '-');
			}
			baseName = baseName.TrimEnd ('.', ' ');
			int maxBaseLength = MaxFileNameLength - extension.Length - 5;
			if (baseName.Length > maxBaseLength)
			{
				baseName = baseName.Substring (0, maxBaseLength);
			}
			return baseName + extension;
		}
		/// <summary>
		/// 生成带重名后缀的安全文件名，例如 "Name (2).stickynote"
		/// </summary>
		public static string GenerateUniqueFileName (string directory, string baseName, string extension)
		{
			string fullPath = Path.Combine (directory, baseName + extension);
			if (!File.Exists (fullPath)) return fullPath;
			int maxBaseLength = MaxFileNameLength - extension.Length - 8;
			if (baseName.Length > maxBaseLength)
			{
				baseName = baseName.Substring (0, maxBaseLength);
			}
			int count = 2;
			while (true)
			{
				string suffix = " (" + count + ")";
				string newName = baseName + suffix + extension;
				fullPath = Path.Combine (directory, newName);
				if (!File.Exists (fullPath))
				{
					return fullPath;
				}
				count++;
			}
		}
	}
}
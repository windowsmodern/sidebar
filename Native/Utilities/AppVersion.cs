using System.Diagnostics;
using System.Reflection;

namespace Sidebar
{
	public static class AppVersionHelper
	{
		public static string GetMainExeFileVersion ()
		{
			string exePath = null;
			var entryAssembly = Assembly.GetEntryAssembly ();
			if (entryAssembly != null)
			{
				exePath = entryAssembly.Location;
			}
			if (string.IsNullOrEmpty (exePath))
			{
				var mainModule = Process.GetCurrentProcess ().MainModule;
				if (mainModule != null)
				{
					exePath = mainModule.FileName;
				}
			}
			if (string.IsNullOrEmpty (exePath)) return string.Empty;
			return FileVersionInfo.GetVersionInfo (exePath).FileVersion ?? string.Empty;
		}
	}
}

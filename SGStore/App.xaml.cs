using System;
using System.Collections.Generic;
using System.Configuration;
using System.Data;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;

namespace Sidebar
{
	/// <summary>
	/// App.xaml 的交互逻辑
	/// </summary>
	public partial class App: Application
	{
		public static ProgramFolder AppRoot { get; private set; }
		public static ProgramFolder AppData { get; private set; }
		internal static Mutex GlobalMutex = null;
		internal const string AppIdentity = "WindowsModern.Sidebar!Store";
		private void Application_Startup (object sender, StartupEventArgs e)
		{
			AppRoot = ProgramFolder.GlobalFolder;
			AppData = ProgramFolder.CurrentUserFolder;
			OnlyRemainProgramResources (AppRoot?.StringResources);
			OnlyRemainProgramResources (AppData?.StringResources);
			AppRoot?.StringResources?.CleanRedundantValues ();
			AppRoot?.FileResources?.CleanRedundantValues ();
			AppData?.StringResources?.CleanRedundantValues ();
			AppData?.FileResources?.CleanRedundantValues ();
			try
			{
				// XP 的 SChannel 不支持 TLS 1.2；SGStore 走 BouncyCastle 托管 TLS，
				// 只有 Vista 及以上才需要继续设置全局协议。
				if (Environment.OSVersion.Version.Major >= 6)
				{
					ServicePointManager.SecurityProtocol |= (SecurityProtocolType)192;   // TLS 1.0
					ServicePointManager.SecurityProtocol |= (SecurityProtocolType)768;   // TLS 1.1
					ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072;  // TLS 1.2
				}
			}
			catch (Exception ex)
			{
				MessageBox.Show (ex.Message, AppRoot.StringResources.SuitableResource ("STORE_ERRORTITLE"), MessageBoxButton.OK, MessageBoxImage.Error);
			}
			SetTheme ("aero", "normalcolor");
			PackageCache.StartMaintenance ();
			bool createdNew = false;
			GlobalMutex = new Mutex (true, AppIdentity, out createdNew);
			if (!createdNew)
			{
				Shutdown ();
				return;
			}
			ReleaseLargeResourcesAsync ();
		}
		private static void SetTheme (string themeName, string themeColor)
		{
			const BindingFlags staticNonPublic = BindingFlags.Static | BindingFlags.NonPublic;
			var presentationFrameworkAsm = Assembly.GetAssembly (typeof (Window));
			var themeWrapper = presentationFrameworkAsm?.GetType ("MS.Win32.UxThemeWrapper");
			if (themeWrapper == null) return;
			var isActiveField = themeWrapper.GetField ("_isActive", staticNonPublic);
			var themeColorField = themeWrapper.GetField ("_themeColor", staticNonPublic);
			var themeNameField = themeWrapper.GetField ("_themeName", staticNonPublic);
			isActiveField?.SetValue (null, true);
			themeColorField?.SetValue (null, themeColor);
			themeNameField?.SetValue (null, themeName);
		}
		private static void OnlyRemainProgramResources (ILocaleResources lr)
		{
			if (lr == null) return;
			var deletekeys = new List<string> ();
			foreach (var kv in lr)
			{
				var nord = kv.Key.Trim ().ToUpperInvariant ();
				if (nord.StartsWith ("STORE_")) continue;
				else deletekeys.Add (kv.Key);
			}
			foreach (var i in deletekeys)
			{
				lr?.Remove (i);
			}
		}
		internal static void ReleaseLargeResourcesAsync () => Utilities.ReleaseLargeResourcesAsync ();
		private static void ReleaseLargeResources () => Utilities.ReleaseLargeResources ();
	}
}
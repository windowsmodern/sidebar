using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;

namespace WindowsModern.UserTile
{
	/// <summary>
	/// FlyoutPanel.xaml 的交互逻辑
	/// </summary>
	public partial class FlyoutPanel: UserControl
	{
		public FlyoutPanel ()
		{
			InitializeComponent ();
			InitStrings ();
		}
		private void InitStrings ()
		{
			var sr = Tile.Instance.Region.StringResources;
			UserFolderButton.Content = sr.SuitableResource ("FLYOUT_USERFOLDER");
			UserSettingsButton.Content = sr.SuitableResource ("FLYOUT_USERSETTINGS");
			UserSwitchButton.Content = sr.SuitableResource ("FLYOUT_SWITCHUSER");
		}
		private void UserFolderButton_Click (object sender, RoutedEventArgs e)
		{
			if (Environment.OSVersion.Version.Major < 6) Process.Start ("explorer.exe", "shell:Profile");
			else Process.Start ("explorer.exe", "shell:UsersFilesFolder");
		}
		private void UserSettingsButton_Click (object sender, RoutedEventArgs e)
		{
			Process.Start ("control.exe", "userpasswords");
		}
		private void UserSwitchButton_Click (object sender, RoutedEventArgs e)
		{
			UserSwitchHelper.SwitchUser ();
		}
	}
}

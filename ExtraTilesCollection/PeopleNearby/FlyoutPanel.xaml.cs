using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Navigation;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace WindowsModern.PeopleNearby
{
	/// <summary>
	/// FlyoutPanel.xaml 的交互逻辑
	/// </summary>
	public partial class FlyoutPanel: UserControl
	{
		private DispatcherTimer changeTimer = new DispatcherTimer ();
		public FlyoutPanel ()
		{
			InitializeComponent ();
			var inst = Tile.Instance;
			var sr = inst?.Region?.StringResources;
			TextPeopleSeeMeAs.Text = sr.SuitableResource ("TILE_PEOPLENEARBY_SEEMEAS");
			InputJoinAtLogin.Content = sr.SuitableResource ("TILE_PEOPLENEARBY_LOGINJOIN");
			changeTimer.Interval = TimeSpan.FromMilliseconds (300);
		}
		private void TextNickname_TextChanged (object sender, TextChangedEventArgs e)
		{
			changeTimer.Stop ();
			changeTimer.Start ();
		}
		private void UserControl_Loaded (object sender, RoutedEventArgs e)
		{
			TextNickname.Text = Tile.Instance.NickName ?? Environment.UserName;
			changeTimer.Tick -= ChangeTimer_Tick;
			changeTimer.Tick += ChangeTimer_Tick;
			InputJoinAtLogin.IsChecked = Tile.Instance.JoinAtLogin;
			InputJoinAtLogin.Checked -= InputJoinAtLogin_CheckedChanged;
			InputJoinAtLogin.Unchecked -= InputJoinAtLogin_CheckedChanged;
			InputJoinAtLogin.Checked += InputJoinAtLogin_CheckedChanged;
			InputJoinAtLogin.Unchecked += InputJoinAtLogin_CheckedChanged;
		}
		private void InputJoinAtLogin_CheckedChanged (object sender, RoutedEventArgs e)
		{
			Tile.Instance.JoinAtLogin = InputJoinAtLogin.IsChecked ?? false;
		}
		private void ChangeTimer_Tick (object sender, EventArgs e)
		{
			changeTimer.Stop ();
			Tile.Instance.NickName = TextNickname.Text;
		}
		private void UserControl_Unloaded (object sender, RoutedEventArgs e)
		{
			changeTimer.Stop ();
			changeTimer.Tick -= ChangeTimer_Tick;
			if (Tile.Instance != null) Tile.Instance.NickName = TextNickname.Text;
			InputJoinAtLogin.Checked -= InputJoinAtLogin_CheckedChanged;
			InputJoinAtLogin.Unchecked -= InputJoinAtLogin_CheckedChanged;
		}
	}
}

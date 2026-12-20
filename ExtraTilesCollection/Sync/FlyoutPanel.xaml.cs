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

namespace WindowsModern.Sync
{
	/// <summary>
	/// FlyoutPanel.xaml 的交互逻辑
	/// </summary>
	public partial class FlyoutPanel: UserControl
	{
		public FlyoutPanel ()
		{
			InitializeComponent ();
		}
		private void SyncAllButton_Click (object sender, RoutedEventArgs e)
		{
			var syncmgr = DataContext as SyncCenterViewModel;
			syncmgr?.SyncAll ();
		}
		private void StopAllButton_Click (object sender, RoutedEventArgs e)
		{
			var syncmgr = DataContext as SyncCenterViewModel;
			syncmgr?.StopAll ();
		}
		private void SyncMgrButton_Click (object sender, RoutedEventArgs e)
		{
			var syncmgr = DataContext as SyncCenterViewModel;
			syncmgr?.OpenSystemUI ();
		}
	}
}

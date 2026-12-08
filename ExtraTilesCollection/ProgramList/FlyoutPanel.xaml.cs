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
using Sidebar;

namespace WindowsModern.ProgramList
{
	/// <summary>TilePanel.xaml 的交互逻辑</summary>
	public partial class FlyoutPanel: UserControl, IDisposable
	{
		private readonly MFUListWatcher _watcher;

		public FlyoutPanel ()
		{
			InitializeComponent ();

			_watcher = Tile.Instance.Watcher;
			if (_watcher == null) return;

			ItemContainer.ItemsSource = _watcher.MFUList;
			_watcher.ListChanged += OnListChanged;
			Unloaded += delegate { _watcher.ListChanged -= OnListChanged; };
		}

		private void OnListChanged (object sender, MFUListChangedEventArgs e)
		{
			MFUListWatcher watcher = Tile.Instance != null ? Tile.Instance.Watcher : null;
			if (watcher == null) return;

			Dispatcher.BeginInvoke (new Action (delegate
			{
				if (Tile.Instance != null && Tile.Instance.Watcher == watcher)
					ItemContainer.ItemsSource = watcher.MFUList;
			}));
		}
		private void Button_Click (object sender, RoutedEventArgs e)
		{
			var btn = sender as Button;
			var data = btn?.Tag as CommonProgram;
			data?.OnLeftClick ();
		}
		public void Dispose ()
		{
			ItemContainer.ItemsSource = null;
		}
		private void Button_RightClick (object sender, RightClickEventArgs e)
		{
			var btn = sender as Button;
			var data = btn?.Tag as CommonProgram;
			data?.OnRightClick ();
		}
	}
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using Sidebar;

namespace WindowsModern.Basket
{
	public class Tile: TileBaseEx
	{
		public static Tile Instance { get; set; }
		private TilePanel _tilePanel;
		private FlyoutPanel _flyout;
		private BasketViewModel _vm;
		private ShellChangeMonitor _monitor;
		private MenuItem _emptyItem;
		public override void Initialize ()
		{
			Instance = this;
			_vm = new BasketViewModel (Config);
			_tilePanel = new TilePanel { DataContext = _vm };
			ContentArea.Children.Add (_tilePanel);
			SetupContextMenu ();
			string basketFolder = Path.Combine (UserRegion.FolderPath, "Items");
			if (!Directory.Exists (basketFolder))
			{
				Directory.CreateDirectory (basketFolder);
			}
			_monitor = new ShellChangeMonitor (basketFolder);
			_monitor.Changed += OnMonitorChanged;
			var initialFiles = Directory.GetFiles (basketFolder);
			foreach (var file in initialFiles)
			{
				_vm.Add (file);
			}
			Region?.StringResources?.CleanRedundantValues ();
			Utilities.ReleaseLargeResourcesAsync ();
		}
		public override void Destroy ()
		{
			try
			{
				if (_monitor != null)
				{
					_monitor.Changed -= OnMonitorChanged;
					_monitor.Dispose ();
					_monitor = null;
				}
				if (_emptyItem != null)
				{
					_emptyItem.Click -= OnEmptyItemClick;
					_emptyItem = null;
				}
			(_tilePanel?.Parent as Panel)?.Children?.Clear ();
				if (_vm != null)
				{
					_vm.Dispose ();
					_vm = null;
				}
			}
			finally
			{
				Instance = null;
			}
		}
		public override void Flyout_Initialize (object sender, FlyoutAboutEventArgs e)
		{
			(_flyout?.Parent as Panel)?.Children?.Clear ();
			if (_flyout == null) _flyout = new FlyoutPanel ();
			_flyout.DataContext = _vm;
			e.ClientArea.Children.Add (_flyout);
		}
		public override void Flyout_Closed (object sender, EventArgs e)
		{
			(_flyout?.Parent as Panel)?.Children?.Clear ();
			_flyout.DataContext = null;
		}
		private void OnMonitorChanged (object sender, EventArgs e)
		{
			System.Windows.Application.Current.Dispatcher.BeginInvoke (new Action (() => {
				if (_vm == null)
				{
					return;
				}
				string basketFolder = Path.Combine (UserRegion.FolderPath, "Items");
				if (!Directory.Exists (basketFolder))
				{
					return;
				}
				_vm.Items.Clear ();
				var files = Directory.GetFiles (basketFolder);
				foreach (var file in files)
				{
					_vm.Add (file);
				}
			}));
		}
		private void OnEmptyItemClick (object sender, RoutedEventArgs e)
		{
			if (_vm != null)
			{
				_vm.Empty ();
			}
		}
		private void SetupContextMenu ()
		{
			var menu = new ContextMenu ();
			_emptyItem = new MenuItem { Header = Region.StringResources.SuitableResource ("TILE_BASKET_EMPTY") };
			_emptyItem.Click += OnEmptyItemClick;
			menu.Items.Add (_emptyItem);
			this.ContextMenu = menu;
		}
	}
}

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Windows.Controls;
using Sidebar;

namespace WindowsModern.Sync
{
	public class Tile: TileBaseEx
	{
		public static Tile Instance { get; set; } = null;
		private TilePanel tilePanel;
		private FlyoutPanel flyoutPanel;
		private SyncCenterViewModel syncCenter;
		private ContextMenu tileContextMenu;
		private MenuItem itemStartAll;
		private MenuItem itemStopAll;
		private MenuItem itemMgr;
		public override void Initialize ()
		{
			Instance = this;
			syncCenter = new SyncCenterViewModel ();
			tilePanel = new TilePanel ();
			tilePanel.DataContext = syncCenter;
			ContentArea.Children.Add (tilePanel);
			InitContextMenu ();
			Region?.StringResources?.CleanRedundantValues ();
			Utilities.ReleaseLargeResourcesAsync ();
		}
		public string GetStringValue (string resourceId)
		{
			return Region?.StringResources?.SuitableResource (resourceId);
		}
		private void InitContextMenu ()
		{
			var contextMenu = new ContextMenu ();
			itemStartAll = new MenuItem () { Header = GetStringValue ("TILE_SYNC_STARTSYNCEVERY") };
			itemStopAll = new MenuItem () { Header = GetStringValue ("TILE_SYNC_STOPALLSYNC") };
			itemMgr = new MenuItem () { Header = GetStringValue ("TILE_SYNC_OPENSYNCMANAGER") };
			itemStartAll.Click += ItemStartAll_Click;
			itemStopAll.Click += ItemStopAll_Click;
			itemMgr.Click += ItemMgr_Click;
			contextMenu.Items.Add (itemStartAll);
			contextMenu.Items.Add (itemStopAll);
			contextMenu.Items.Add (itemMgr);
			tileContextMenu = contextMenu;
			ContextMenu = tileContextMenu;
		}
		private void ItemMgr_Click (object sender, System.Windows.RoutedEventArgs e)
		{
			syncCenter.OpenSystemUI ();
		}
		private void ItemStopAll_Click (object sender, System.Windows.RoutedEventArgs e)
		{
			syncCenter.StopAll ();
		}
		private void ItemStartAll_Click (object sender, System.Windows.RoutedEventArgs e)
		{
			syncCenter.SyncAll ();
		}
		public override void Destroy ()
		{
			try
			{
				tileContextMenu.Items.Clear ();
				itemStartAll.Click -= ItemStartAll_Click;
				itemStopAll.Click -= ItemStopAll_Click;
				itemMgr.Click -= ItemMgr_Click;
				if (tilePanel != null) tilePanel.DataContext = null;
				(tilePanel?.Parent as Panel)?.Children?.Clear ();
				syncCenter?.Dispose ();
			}
			finally
			{
				Instance = null;
			}
		}
		public override void Flyout_Initialize (object sender, FlyoutAboutEventArgs e)
		{
			(flyoutPanel?.Parent as Panel)?.Children?.Clear ();
			if (flyoutPanel == null) flyoutPanel = new FlyoutPanel ();
			flyoutPanel.DataContext = syncCenter;
			e.ClientArea.MinWidth = e.ClientArea.Width;
			e.ClientArea.Width = double.NaN;
			e.ClientArea.MaxWidth = 500;
			e.Window.SizeToContent = System.Windows.SizeToContent.Width;
			e.ClientArea.Children.Add (flyoutPanel);
		}
		public override void Flyout_Closed (object sender, EventArgs e)
		{
			if (flyoutPanel != null) flyoutPanel.DataContext = null;
			(flyoutPanel?.Parent as Panel)?.Children?.Clear ();
		}
	}
}

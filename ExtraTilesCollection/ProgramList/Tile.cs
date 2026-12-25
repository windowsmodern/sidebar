using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using Sidebar;
namespace WindowsModern.ProgramList
{
	public class Tile: TileBaseEx
	{
		public static Tile Instance { get; private set; }
		private MFUListWatcher watcher = new MFUListWatcher ();
		public MFUListWatcher Watcher => watcher;
		private TilePanel tilePanel;
		private FlyoutPanel flyoutPanel;
		public override void Initialize ()
		{
			Instance = this;
			watcher.Start ();
			tilePanel = new TilePanel ();
			ContentArea.Children.Add (tilePanel);
			Region?.StringResources?.CleanRedundantValues ();
			Utilities.ReleaseLargeResourcesAsync ();
		}
		public override void Destroy ()
		{
			try
			{
				(tilePanel?.Parent as Panel)?.Children?.Clear ();
				flyoutPanel?.Dispose ();
				tilePanel?.Dispose ();
				watcher?.Stop ();
				watcher?.Dispose ();
				watcher = null;
			}
			finally
			{
				Instance = null;
			}
		}
		private IFlyoutToolMembers flyoutWindow = null;
		public override void Flyout_Initialize (object sender, FlyoutAboutEventArgs e)
		{
			flyoutWindow = e.FlyoutWindowFeatures;
			(flyoutPanel?.Parent as Panel)?.Children?.Clear ();
			if (flyoutPanel == null) flyoutPanel = new FlyoutPanel ();
			e.ClientArea.Width = double.NaN;
			e.ClientArea.Height = double.NaN;
			e.ClientArea.MaxWidth = 600;
			e.ClientArea.MaxHeight = 400;
			e.Window.SizeToContent = System.Windows.SizeToContent.WidthAndHeight;
			e.ClientArea.Children.Add (flyoutPanel);
		}
		public override void Flyout_SizeChanged (object sender, Sidebar.SizeChangedEventArgs e)
		{
			flyoutWindow.FixPosition ();
		}
		public override void Flyout_Closed (object sender, EventArgs e)
		{
			(flyoutPanel?.Parent as Panel)?.Children?.Clear ();
			flyoutWindow = null;
		}
	}
}

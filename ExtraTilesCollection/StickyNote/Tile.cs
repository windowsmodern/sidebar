using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using Sidebar;

namespace WindowsModern.StickyNote
{
	public class Tile: TileBaseEx
	{
		public static Tile Instance { get; private set; }
		public static StickyNoteManager DataManager { get; private set; }
		public static NoteContentPanel ScreenshotGetter { get; private set; }
		public static List<StickyNoteBubble> Bubbles { get; private set; } = new List<StickyNoteBubble> ();
		public static Config TileConfig { get; private set; }
		private static Window contentScreenshotContainer = null;
		private TilePanel tilePanel = null;
		private FlyoutPanel flyoutPanel = null;
		public override void Initialize ()
		{
			Instance = this;
			DataManager = new StickyNoteManager (Path.Combine (UserRegion.FolderPath, "My Notes"));
			{
				ScreenshotGetter = new NoteContentPanel ();
				ScreenshotGetter.IsReadOnly = true;
				ScreenshotGetter.HorizontalAlignment = HorizontalAlignment.Left;
				ScreenshotGetter.VerticalAlignment = VerticalAlignment.Top;
				ScreenshotGetter.HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden;
				ScreenshotGetter.VerticalScrollBarVisibility = ScrollBarVisibility.Hidden;
				if (true) // 单纯方便大纲显示折叠
				{
					contentScreenshotContainer = new Window ();
					var interopHelper = new WindowInteropHelper (contentScreenshotContainer);
					contentScreenshotContainer.Content = ScreenshotGetter;
					contentScreenshotContainer.Closed += ContentScreenshotContainer_Closed;
					contentScreenshotContainer.ShowActivated = false;
					contentScreenshotContainer.Visibility = Visibility.Hidden;
					//contentScreenshotContainer.WindowState = WindowState.Minimized;
					contentScreenshotContainer.ShowInTaskbar = false;
					contentScreenshotContainer.ResizeMode = ResizeMode.NoResize;
					contentScreenshotContainer.WindowStyle = WindowStyle.None;
					contentScreenshotContainer.SizeToContent = SizeToContent.WidthAndHeight;
					contentScreenshotContainer.WindowStartupLocation = WindowStartupLocation.Manual;
					//contentScreenshotContainer.Left = -contentScreenshotContainer.ActualWidth;
					//contentScreenshotContainer.Top = -contentScreenshotContainer.ActualHeight;
					//contentScreenshotContainer.Width = 0;
					//contentScreenshotContainer.Height = 0;
					contentScreenshotContainer.Show ();
					var contentWndHwnd = ((HWND)interopHelper.Handle);
					contentWndHwnd.Visibility = false;
				}
			}
			TileConfig?.Dispose ();
			TileConfig = new Config (Config);
			foreach (var kv in DataManager.Files)
			{
				if (kv.Value?.IsShow ?? false)
				{
					var bubble = new StickyNoteBubble () {
						NoteStoreData = kv.Value
					};
					Bubbles.Add (bubble);
					bubble.Show ();
				}
			}
			ContentArea.Children.Add (tilePanel = new TilePanel ());
			Region?.StringResources?.CleanRedundantValues ();
			Utilities.ReleaseLargeResourcesAsync ();
		}
		private void ContentScreenshotContainer_Closed (object sender, EventArgs e)
		{
			contentScreenshotContainer.Closed -= ContentScreenshotContainer_Closed;
			ScreenshotGetter.ContentData = null;
			ScreenshotGetter = null;
			contentScreenshotContainer = null;
			foreach (var bubble in Bubbles)
			{
				try { bubble?.Close (); } catch { }
			}
			Bubbles?.Clear ();
		}
		public override void Destroy ()
		{
			try
			{
				(tilePanel?.Parent as Panel)?.Children?.Clear ();
				contentScreenshotContainer.Close ();
				TileConfig?.Dispose ();
				TileConfig = null;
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
			e.ClientArea.Children.Add (flyoutPanel);
		}
		public override void Flyout_Closed (object sender, EventArgs e)
		{
			(flyoutPanel?.Parent as Panel)?.Children?.Clear ();
		}
		public void SetTilePanelData (StickyNoteStoreData snsdata)
		{
			if (tilePanel != null)
			{
				tilePanel.StoreData = snsdata;
			}
		}
	}
}

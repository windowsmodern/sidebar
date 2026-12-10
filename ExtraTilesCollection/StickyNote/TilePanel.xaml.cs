using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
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

namespace WindowsModern.StickyNote
{
	/// <summary>
	/// TilePanel.xaml 的交互逻辑
	/// </summary>
	public partial class TilePanel: UserControl
	{
		private StickyNoteStoreData storeData = null;
		public StickyNoteStoreData StoreData
		{
			get { return storeData; }
			set
			{
				if (storeData != null) storeData.PropertyChanged -= StoreData_PropertyChanged;
				storeData = value;
				if (storeData != null) storeData.PropertyChanged += StoreData_PropertyChanged;
				{
					var defObj = TryFindResource ("TileStickyNoteFillDefault");
					Color background = defObj == null ? Color.FromRgb (0xFB, 0xF7, 0xCB) : (Color)defObj;
					NoteContentContainer.Background = new SolidColorBrush ((storeData?.BackgroundColor)?.ToMediaColor () ?? background);
				}
				if (storeData?.Content != null)
				{
					Tile.ScreenshotGetter.Width = storeData.Size.Width;
					Tile.ScreenshotGetter.Height = storeData.Size.Height;
					Tile.ScreenshotGetter.UpdateLayout ();
					Tile.ScreenshotGetter.ContentData = storeData.Content;
					ContentScreenshot.Source = Tile.ScreenshotGetter.GetThumbnail (Math.Max ((int)Math.Round (NoteContentContainer.ActualWidth), 30), (int)Math.Round (NoteContentContainer.ActualHeight));
				}
			}
		}
		private void StoreData_PropertyChanged (object sender, System.ComponentModel.PropertyChangedEventArgs e)
		{
			switch (e.PropertyName)
			{
				case nameof (storeData.BackgroundColor):
					var defObj = TryFindResource ("TileStickyNoteFillDefault");
					Color background = defObj == null ? Color.FromRgb (0xFB, 0xF7, 0xCB) : (Color)defObj;
					NoteContentContainer.Background = new SolidColorBrush ((storeData?.BackgroundColor)?.ToMediaColor () ?? background);
					break;
				case nameof (storeData.Content):
				case nameof (storeData.Size):
					screenshotUpdateTimer?.Stop ();
					screenshotUpdateTimer?.Start ();
					break;
				case nameof (storeData.NoteDateTime):
					Tile.TileConfig.CurrentDisplayNote = storeData.NoteDateTime;
					break;
			}
		}
		private DispatcherTimer screenshotUpdateTimer = new DispatcherTimer ();
		public TilePanel ()
		{
			InitializeComponent ();
			screenshotUpdateTimer.Interval = TimeSpan.FromMilliseconds (100);
			screenshotUpdateTimer.Tick += ScreenshotUpdateTimer_Tick;
			if (Tile.TileConfig.CurrentDisplayNote != null)
			{
				var nsd = Tile.DataManager.GetData (Tile.TileConfig.CurrentDisplayNote.Value);
				StoreData = nsd;
			}
		}
		private void ScreenshotUpdateTimer_Tick (object sender, EventArgs e)
		{
			screenshotUpdateTimer?.Stop ();
			if (storeData?.Content != null || Tile.ScreenshotGetter.ContentData != null)
			{
				Tile.ScreenshotGetter.Width = storeData.Size.Width;
				Tile.ScreenshotGetter.Height = storeData.Size.Height;
				Tile.ScreenshotGetter.UpdateLayout ();
				Tile.ScreenshotGetter.ContentData = storeData.Content;
				ContentScreenshot.Source = Tile.ScreenshotGetter.GetThumbnail (Math.Max ((int)Math.Round (NoteContentContainer.ActualWidth), 30), (int)Math.Round (NoteContentContainer.ActualHeight));
			}
		}
		private void UserControl_Loaded (object sender, RoutedEventArgs e)
		{
			screenshotUpdateTimer.Tick -= ScreenshotUpdateTimer_Tick;
			screenshotUpdateTimer.Tick += ScreenshotUpdateTimer_Tick;
		}
		private void UserControl_Unloaded (object sender, RoutedEventArgs e)
		{
			screenshotUpdateTimer?.Stop ();
			screenshotUpdateTimer.Tick -= ScreenshotUpdateTimer_Tick;
		}
		private void ControlContentContainer_SizeChanged (object sender, SizeChangedEventArgs e)
		{
			var actualHeight = ControlContentContainer.ActualHeight;
			double top = NewButton.Margin.Top + NewButton.ActualHeight + NewButton.Margin.Bottom;
			var mergeTop = top + SnipButton.ActualHeight + SnipButton.Margin.Top + SnipButton.Margin.Bottom + FolderButtonHidden.Margin.Top + FolderButtonHidden.Margin.Bottom + FolderButtonHidden.ActualHeight;
			FolderButton.Visibility = actualHeight >= mergeTop ? Visibility.Visible : Visibility.Collapsed;
		}
		private void NewButton_OptionsButtonClick (object sender, RoutedEventArgs e)
		{
			SnipButtonPopup.IsOpen = false;
			NewButtonPopup.IsOpen = true;
		}
		private void SnipButton_OptionsButtonClick (object sender, RoutedEventArgs e)
		{
			NewButtonPopup.IsOpen = false;
			SnipButtonPopup.IsOpen = true;
		}
		private void NewButton_CommandButtonClick (object sender, RoutedEventArgs e)
		{
			var defObj = TryFindResource ("TileStickyNoteFillDefault");
			Color background = defObj == null ? Color.FromRgb (0xFB, 0xF7, 0xCB) : (Color)defObj;
			if (sender == NewButton) { }
			else if (sender == NewButtonBlue)
			{
				var colorObj = TryFindResource ("TileStickyNoteFillBlue");
				background = colorObj == null ? Color.FromRgb (0xC3, 0xDC, 0xF7) : (Color)colorObj;
			}
			else if (sender == NewButtonGreen)
			{
				var colorObj = TryFindResource ("TileStickyNoteFillGreen");
				background = colorObj == null ? Color.FromRgb (0xD6, 0xF7, 0xD5) : (Color)colorObj;
			}
			else if (sender == NewButtonRed)
			{
				var colorObj = TryFindResource ("TileStickyNoteFillRed");
				background = colorObj == null ? Color.FromRgb (0xF5, 0xB7, 0xBD) : (Color)colorObj;
			}
			else if (sender == NewButtonWhite)
			{
				var colorObj = TryFindResource ("TileStickyNoteFillWhite");
				background = colorObj == null ? Color.FromRgb (0xFB, 0xFB, 0xFF) : (Color)colorObj;
			}
			else if (sender == NewButtonYellow)
			{
				var colorObj = TryFindResource ("TileStickyNoteFillYellow");
				background = colorObj == null ? Color.FromRgb (0xFB, 0xF7, 0xCB) : (Color)colorObj;

			}
			var bubble = new StickyNoteBubble ();
			var storeData = new StickyNoteStoreData ();
			var contentData = new StickyNoteContent ();
			storeData.Content = contentData;
			storeData.BackgroundColor = background.ToDrawingColor ().Value;
			NoteContentContainer.Background = new SolidColorBrush (background);
			bubble.NoteStoreData = storeData;
			Tile.Bubbles.Add (bubble);
			bubble.Show ();
			StoreData = storeData;
			NewButtonPopup.IsOpen = false;
		}
		private void SnipButton_CommandButtonClick (object sender, RoutedEventArgs e)
		{
			SnipButtonPopup.IsOpen = false;
			SnipMethod method = SnipMethod.Marquee; // 默认矩形
			if (sender == SnipButtonFreeform) method = SnipMethod.Lasso;
			else if (sender == SnipButtonRect) method = SnipMethod.Marquee;
			else if (sender == SnipButtonWindow) method = SnipMethod.ActiveWindow;
			else if (sender == SnipButtonFull) method = SnipMethod.FullScreen;
			StartSnip (method);
		}
		[DllImport ("gdi32.dll")]
		private static extern bool DeleteObject (IntPtr hObject);
		private void StartSnip (SnipMethod method)
		{
			Dispatcher.BeginInvoke (new Action (() =>
			{
				if (method == SnipMethod.FullScreen)
				{
					using (var bmp = new System.Drawing.Bitmap (System.Windows.Forms.Screen.PrimaryScreen.Bounds.Width, System.Windows.Forms.Screen.PrimaryScreen.Bounds.Height))
					{
						using (var g = System.Drawing.Graphics.FromImage (bmp))
						{
							g.CopyFromScreen (0, 0, 0, 0, bmp.Size);
						}
						IntPtr hBitmap = bmp.GetHbitmap ();
						try
						{
							BitmapSource bs = System.Windows.Interop.Imaging.CreateBitmapSourceFromHBitmap (
								hBitmap, IntPtr.Zero, Int32Rect.Empty, System.Windows.Media.Imaging.BitmapSizeOptions.FromEmptyOptions ());
							bs.Freeze ();
							CopyToClipboard (bs);
							CreateSnipStickyNote (bs);
						}
						finally
						{
							DeleteObject (hBitmap);
						}
					}
					return;
				}
				SnippingForm snipForm = new SnippingForm (method);
				try
				{
					System.Windows.Forms.DialogResult result = snipForm.ShowDialog ();
					if (result == System.Windows.Forms.DialogResult.OK && snipForm.CroppedImage != null)
					{
						IntPtr hBitmap = IntPtr.Zero;
						try
						{
							hBitmap = snipForm.CroppedImage.GetHbitmap ();
							BitmapSource bs = System.Windows.Interop.Imaging.CreateBitmapSourceFromHBitmap (
								hBitmap, IntPtr.Zero, Int32Rect.Empty, System.Windows.Media.Imaging.BitmapSizeOptions.FromEmptyOptions ());
							bs.Freeze ();
							CopyToClipboard (bs);
							CreateSnipStickyNote (bs);
						}
						finally
						{
							if (hBitmap != IntPtr.Zero) DeleteObject (hBitmap);
						}
					}
				}
				catch (Exception ex)
				{
					MessageBox.Show ("Snipped Error: " + ex.Message);
				}
				finally
				{
					snipForm.Dispose ();
				}
			}), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
		}
		private void CopyToClipboard (BitmapSource image)
		{
			if (image == null) return;
			try
			{
				var data = new DataObject ();
				// 兼容只认 BITMAP 的程序（会丢失透明通道）
				data.SetImage (image);

				// 同时写入 PNG，保留透明通道
				var encoder = new PngBitmapEncoder ();
				encoder.Frames.Add (BitmapFrame.Create (image));
				using (var stream = new System.IO.MemoryStream ())
				{
					encoder.Save (stream);
					stream.Position = 0;
					data.SetData ("PNG", stream, false);
					Clipboard.SetDataObject (data, true);
				}
			}
			catch (Exception ex)
			{
				System.Diagnostics.Debug.WriteLine ("Write clipboard error: " + ex.Message);
			}
		}
		private void CreateSnipStickyNote (BitmapSource croppedImage)
		{
			var bubble = new StickyNoteBubble ();
			var storeData = new StickyNoteStoreData ();
			var contentData = new StickyNoteContent ();
			contentData.Screenshot = croppedImage;
			storeData.Content = contentData;
			double targetWidth = Math.Max (croppedImage.Width + 20, 306);
			double targetHeight = Math.Max (croppedImage.Height + 70, 231);
			storeData.Size = new Size (targetWidth, targetHeight);
			var defObj = TryFindResource ("TileStickyNoteFillDefault");
			Color background = defObj == null ? Color.FromRgb (0xFB, 0xF7, 0xCB) : (Color)defObj;
			storeData.BackgroundColor = background.ToDrawingColor ().Value;
			bubble.NoteStoreData = storeData;
			Tile.Bubbles.Add (bubble);
			RoutedEventHandler loadedHandler = null;
			loadedHandler = (s, ee) => {
				bubble.Loaded -= loadedHandler;
				storeData.Size = new Size (bubble.Width, bubble.Height);
				storeData.Position = new Point (bubble.Left, bubble.Top);
				Tile.DataManager.SaveData (storeData);
			};
			bubble.Loaded += loadedHandler;
			bubble.Show ();
			StoreData = storeData;
			
		}
		private void NoteContentContainer_SizeChanged (object sender, SizeChangedEventArgs e)
		{
			screenshotUpdateTimer?.Stop ();
			screenshotUpdateTimer?.Start ();
		}
		private void FolderButton_Click (object sender, RoutedEventArgs e)
		{
			try
			{
				Process.Start ("explorer.exe", $"\"{Tile.DataManager.BaseDirectory}\"");
			}
			catch { }
		}
	}
	public enum SnipMethod
	{
		Lasso = 1,      // 自由/套索 (当前先以矩形框选代替)
		Marquee,        // 矩形框选
		FullScreen,     // 全屏截图
		ActiveWindow    // 活动窗口
	}
}

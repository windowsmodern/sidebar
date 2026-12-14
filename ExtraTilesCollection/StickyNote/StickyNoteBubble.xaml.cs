using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Ink;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Navigation;
using System.Windows.Shapes;
using System.Windows.Threading;
using Sidebar;
using Win32Mapi;

namespace WindowsModern.StickyNote
{
	/// <summary>
	/// StickyNoteBubble.xaml 的交互逻辑
	/// </summary>
	public partial class StickyNoteBubble: Window, IWin32WindowInterop, IWindowInterop
	{
		bool layeredTransparency = false;
		AudioRecordPlay recoder;
		private DispatcherTimer updateContentTimer = new DispatcherTimer ();
		bool deletingNote = false;
		public StickyNoteBubble ()
		{
			layeredTransparency = DWMAPI.IsElderWindows () && !(Tile.Instance?.Features?.Config?.ForceTransparency ?? false);
			InitializeComponent ();
			if (layeredTransparency) AllowsTransparency = false;
			updateContentTimer.Interval = TimeSpan.FromMilliseconds (250);
			updateContentTimer.Tick += UpdateContentTimer_Tick;
			InteropHelper = new WindowInteropHelper (this);
			recoder = new AudioRecordPlay ();
			var colorObj = TryFindResource ("TileStickyNoteFillDefault");
			if (colorObj == null) colorObj = Color.FromRgb (0xFB, 0xF7, 0xCB);
			var initStoreData = new StickyNoteStoreData () {
				BackgroundColor = ((Color)colorObj).ToDrawingColor () ?? System.Drawing.Color.FromArgb (0xFB, 0xF7, 0xCB)
			};
			NoteStoreData = initStoreData;
			PlayButton.IsEnabled = RecordButton.IsEnabled = recoder.IsRecordingSupported;
			recoder.PositionChanged += Recoder_PositionChanged;
			recoder.PropertyChanged += Recoder_PropertyChanged;
			recoder.StatusChanged += Recoder_StatusChanged;
			PlayButton.IsEnabled = recoder.RecordedAudio != null;
			RecordAudioSlider.IsEnabled = !(recoder.AudioMode == AudioMode.Record || recoder.State == AudioPlayState.Stopped || recoder.AudioMode == AudioMode.None);
		}
		private void Recoder_StatusChanged (object sender, EventArgs e)
		{
			var playBtnStyle = "TileStickyNoteBubblePlayButton";
			var recordBtnStyle = "TileStickyNoteBubbleRecordButton";
			var playBtnTooltip = "TILE_STICKYNOTE_BUBBLE_TOOLTIP_PLAY";
			var recordBtnTooltip = "TILE_STICKYNOTE_BUBBLE_TOOLTIP_RECORD";
			RecordAudioSlider.IsEnabled = !(recoder.AudioMode == AudioMode.Record || recoder.State == AudioPlayState.Stopped || recoder.AudioMode == AudioMode.None);
			PlayButton.IsEnabled = recoder.RecordedAudio != null;
			if (recoder.State == AudioPlayState.Playing)
			{
				RecordAudioSlider.Maximum = recoder.TotalLength.TotalSeconds;
			}
			else if (recoder.State == AudioPlayState.Recording)
			{
				RecordAudioSlider.Maximum = 15;
			}
			switch (recoder.State)
			{
				case AudioPlayState.Recording:
				case AudioPlayState.Playing:
					playBtnStyle = "TileStickyNoteBubblePauseButton";
					recordBtnStyle = "TileStickyNoteBubbleStopButton";
					playBtnTooltip = "TILE_STICKYNOTE_BUBBLE_TOOLTIP_PAUSE";
					recordBtnTooltip = "TILE_STICKYNOTE_BUBBLE_TOOLTIP_STOP";
					break;
				case AudioPlayState.Paused:
					recordBtnStyle = "TileStickyNoteBubbleStopButton";
					recordBtnTooltip = "TILE_STICKYNOTE_BUBBLE_TOOLTIP_STOP";
					break;
				case AudioPlayState.Stopped:
					break;
			}
			PlayButton.SetResourceReference (StyleProperty, playBtnStyle);
			RecordButton.SetResourceReference (StyleProperty, recordBtnStyle);
			ResetRecordButtonImagesColoredStatus (PlayButton, RecordButton);
			UpdateRecordButtonImages (PlayButton, RecordButton);
			PlayButton.ToolTip = Tile.Instance?.Region?.StringResources?.SuitableResource (playBtnTooltip);
			RecordButton.ToolTip = Tile.Instance?.Region?.StringResources?.SuitableResource (recordBtnTooltip);
		}
		private void Recoder_PropertyChanged (object sender, System.ComponentModel.PropertyChangedEventArgs e)
		{
		}
		private void UpdateContentTimer_Tick (object sender, EventArgs e)
		{
			updateContentTimer?.Stop ();
			SaveStoreDataImmediately ();
		}
		public void OnThemeChanged ()
		{
			ResetMenuImageItemsColordStatus (DeleteItem, RecordItem, KbdPenItem);
			ResetRecordButtonImagesColoredStatus (RecordButton, PlayButton);
			UpdateImages ();
		}
		private StickyNoteStoreData noteStoreData;
		public StickyNoteStoreData NoteStoreData
		{
			get { return noteStoreData; }
			set
			{
				if (noteStoreData != null) noteStoreData.PropertyChanged -= NoteStoreData_PropertyChanged;
				noteStoreData = value;
				ContentPanel.ContentData = noteStoreData?.Content;
				recoder.RecordedAudio = noteStoreData?.Record;
				PlayButton.IsEnabled = recoder.RecordedAudio != null;
				UpdateImages ();
				UpdateDisplay ();
				if (noteStoreData != null) noteStoreData.PropertyChanged += NoteStoreData_PropertyChanged;
			}
		}
		private void UpdateDisplay ()
		{
			if (noteStoreData != null) noteStoreData.IsShow = true;
			if (noteStoreData?.NoteDateTime == null)
			{
				NoteTitle.Text = null;
				Title = Tile.Instance.Region.StringResources.SuitableResource ("TILE_STICKYNOTE_BUBBLE_NEWSTICKY");
			}
			else
			{
				NoteTitle.Text = noteStoreData.NoteDateTime.Value.ToLocalTime ().ToString ("g", CultureInfo.CurrentCulture.DateTimeFormat);
				Title = Tile.DataManager.GetDataFileName (noteStoreData);
				Left = noteStoreData.Position.X;
				Top = noteStoreData.Position.Y;
				Width = noteStoreData.Size.Width;
				Height = noteStoreData.Size.Height;
				if ((noteStoreData.Record?.Length ?? 0) > 0)
					RecordItem.IsChecked = true;
			}
			Topmost = noteStoreData?.Topmost ?? false;
			ToolItemTopmost.IsChecked = Topmost;
		}
		private void NoteStoreData_PropertyChanged (object sender, System.ComponentModel.PropertyChangedEventArgs e)
		{
			switch (e.PropertyName)
			{
				case nameof (noteStoreData.NoteDateTime):
					if (noteStoreData.NoteDateTime == null)
					{
						NoteTitle.Text = null;
						Title = Tile.Instance.Region.StringResources.SuitableResource ("TILE_STICKYNOTE_BUBBLE_NEWSTICKY");
					}
					else
					{
						NoteTitle.Text = noteStoreData.NoteDateTime.Value.ToLocalTime ().ToString ("g", CultureInfo.CurrentCulture.DateTimeFormat);
						Title = Tile.DataManager.GetDataFileName (noteStoreData) ?? Tile.Instance.Region.StringResources.SuitableResource ("TILE_STICKYNOTE_BUBBLE_NEWSTICKY");
					}
					break;
				case nameof (noteStoreData.Topmost):
					Topmost = noteStoreData.Topmost;
					ToolItemTopmost.IsChecked = Topmost;
					break;
				case nameof (noteStoreData.BackgroundColor):
					ResetMenuImageItemsColordStatus (DeleteItem, RecordItem, KbdPenItem);
					ResetRecordButtonImagesColoredStatus (PlayButton, RecordButton);
					UpdateImages ();
					break;
				case nameof (noteStoreData.IsFlat):
					UpdateImages ();
					break;
				case nameof (noteStoreData.Size):
					if (issizing) return;
					Width = noteStoreData.Size.Width;
					Height = noteStoreData.Size.Height;
					break;
			}
			switch (e.PropertyName)
			{
				case nameof (noteStoreData.Position):
				case nameof (noteStoreData.Size):
					break;
				default:
					if (!deletingNote) SaveStoreData ();
					break;
			}
		}
		public HWND HWnd => Handle;
		public WindowInteropHelper InteropHelper { get; private set; }
		public IntPtr Handle => InteropHelper?.Handle ?? IntPtr.Zero;
		public IntPtr WndOwner => InteropHelper?.Owner ?? IntPtr.Zero;
		public void UpdateBackground ()
		{
			var drawingColor = noteStoreData?.BackgroundColor ?? System.Drawing.Color.FromArgb (0xFB, 0xF7, 0xCB);
			var grayBackImage = TryFindResource ((noteStoreData?.IsFlat ?? false) ? "TileStickyNoteBubbleBackgroundFlatSticky" : "TileStickyNoteBubbleBackgroundSticky");
			var colorBackImage = ImageColorMapper.MapImageColors (grayBackImage as ImageSource, drawingColor);
			NoteBackground.Source = colorBackImage;
			UpdateMask ();
		}
		public void UpdateImages ()
		{
			var drawingColor = noteStoreData?.BackgroundColor ?? System.Drawing.Color.FromArgb (0xFB, 0xF7, 0xCB);
			UpdateBackground ();
			var grayDiveder = TryFindResource ("TileStickyNoteBubbleMenuItemDividerImage") as ImageSource;
			var colorDivider = ImageColorMapper.MapImageColors (grayDiveder, drawingColor);
			DividerItem.Header = colorDivider;
			var grayRecordTray = TryFindResource ("TileStickyNoteBubbleRecordTrayImage") as ImageSource;
			var colorRecordTray = ImageColorMapper.MapImageColors (grayRecordTray, drawingColor);
			RecordButtonTray.Source = colorRecordTray;
			UpdateMenuImageItems (DeleteItem, RecordItem, KbdPenItem);
			UpdateRecordButtonImages (PlayButton, RecordButton);
			if (RecordAudioSlider != null)
			{
				RecordAudioSlider.ApplyTemplate (); 
				var thumb = RecordAudioSlider.Template.FindName ("PART_Track", RecordAudioSlider) as System.Windows.Controls.Primitives.Track;
				if (thumb != null)
				{
					var thumbControl = thumb.Thumb;
					if (thumbControl != null)
					{
						thumbControl.ApplyTemplate ();
						var hackBtn = thumbControl.Template.FindName ("PART_ThumbImage", thumbControl) as HackButton;
						if (hackBtn != null)
						{
							hackBtn.NormalSource = ImageColorMapper.MapImageColors (GetResourceImageSource ("TileStickyNoteBubbleRecordAudioSliderHandleImageNormal"), drawingColor);
							hackBtn.HoverSource = ImageColorMapper.MapImageColors (GetResourceImageSource ("TileStickyNoteBubbleRecordAudioSliderHandleImageHover"), drawingColor);
						}
					}
				}
			}
		}
		public ImageSource GetResourceImageSource (object reskey)
		{
			try
			{
				var obj = TryFindResource (reskey);
				if (obj is ImageSource) return obj as ImageSource;
				else return null;
			}
			catch
			{
				return null;
			}
		}
		private void UpdateMenuImageItems (params MenuItem [] mis)
		{
			var drawingColor = noteStoreData?.BackgroundColor ?? System.Drawing.Color.FromArgb (0xFB, 0xF7, 0xCB);
			foreach (var mi in mis)
			{
				mi?.ApplyTemplate ();
				var background = mi?.Template?.FindName ("PART_Background", mi) as HackButton;
				var toggleBackground = mi?.Template?.FindName ("PART_Background", mi) as HackToggleButton;
				var foreground = mi?.Template?.FindName ("PART_Foreground", mi) as HackButton;
				var toggleForeground = mi?.Template?.FindName ("PART_Foreground", mi) as HackToggleButton;
				if (background != null)
				{
					background.NormalSource = ImageColorMapper.MapImageColors (GetResourceImageSource ("TileStickyNoteBubbleMenuItemImageItemNormalImage"), drawingColor);
					background.HoverSource = ImageColorMapper.MapImageColors (GetResourceImageSource ("TileStickyNoteBubbleMenuItemImageItemHoverImage"), drawingColor);
					background.ActiveSource = ImageColorMapper.MapImageColors (GetResourceImageSource ("TileStickyNoteBubbleMenuItemImageItemActiveImage"), drawingColor);
					background.FocusSource = ImageColorMapper.MapImageColors (GetResourceImageSource ("TileStickyNoteBubbleMenuItemImageItemFocusImage"), drawingColor);
					background.DisabledSource = ImageColorMapper.MapImageColors (GetResourceImageSource ("TileStickyNoteBubbleMenuItemImageItemDisabledImage"), drawingColor);
				}
				if (toggleBackground != null)
				{
					toggleBackground.Tag = true;
					toggleBackground.NormalSource = ImageColorMapper.MapImageColors (GetResourceImageSource ("TileStickyNoteBubbleMenuItemImageItemNormalImage"), drawingColor);
					toggleBackground.HoverSource = ImageColorMapper.MapImageColors (GetResourceImageSource ("TileStickyNoteBubbleMenuItemImageItemHoverImage"), drawingColor);
					toggleBackground.ActiveSource = ImageColorMapper.MapImageColors (GetResourceImageSource ("TileStickyNoteBubbleMenuItemImageItemActiveImage"), drawingColor);
					toggleBackground.FocusSource = ImageColorMapper.MapImageColors (GetResourceImageSource ("TileStickyNoteBubbleMenuItemImageItemFocusImage"), drawingColor);
					toggleBackground.DisabledSource = ImageColorMapper.MapImageColors (GetResourceImageSource ("TileStickyNoteBubbleMenuItemImageItemDisabledImage"), drawingColor);
					toggleBackground.CheckedNormalSource = ImageColorMapper.MapImageColors (GetResourceImageSource ("TileStickyNoteBubbleMenuItemImageItemCheckedNormalImage"), drawingColor);
					toggleBackground.CheckedHoverSource = ImageColorMapper.MapImageColors (GetResourceImageSource ("TileStickyNoteBubbleMenuItemImageItemCheckedHoverImage"), drawingColor);
					toggleBackground.CheckedActiveSource = ImageColorMapper.MapImageColors (GetResourceImageSource ("TileStickyNoteBubbleMenuItemImageItemCheckedActiveImage"), drawingColor);
					toggleBackground.CheckedFocusSource = ImageColorMapper.MapImageColors (GetResourceImageSource ("TileStickyNoteBubbleMenuItemImageItemCheckedFocusImage"), drawingColor);
					toggleBackground.CheckedDisabledSource = ImageColorMapper.MapImageColors (GetResourceImageSource ("TileStickyNoteBubbleMenuItemImageItemCheckedDisabledImage"), drawingColor);
				}
				if (foreground != null)
				{
					var itemstr = foreground.Tag as string;
					foreground.NormalSource = ImageColorMapper.MapImageColors (GetResourceImageSource ($"TileStickyNoteBubbleMenuItemImageItem{itemstr}ForegroundNormalImage"), drawingColor);
				}
				if (toggleForeground != null)
				{
					var itemstr = toggleForeground.Tag as string;
					toggleForeground.NormalSource = ImageColorMapper.MapImageColors (GetResourceImageSource ($"TileStickyNoteBubbleMenuItemImageItem{itemstr}ForegroundNormalImage"), drawingColor);
				}
			}
		}
		private void ResetMenuImageItemsColordStatus (params MenuItem [] mis)
		{
		}
		private void UpdateRecordButtonImages (params Button [] btns)
		{
			var drawingColor = noteStoreData?.BackgroundColor ?? System.Drawing.Color.FromArgb (0xFB, 0xF7, 0xCB);
			foreach (var btn in btns)
			{
				btn?.ApplyTemplate ();
				var background = btn?.Template?.FindName ("PART_Background", btn) as Image;
				var foreground = btn?.Template?.FindName ("PART_Foreground", btn) as HackButton;
				if (background != null)
				{
					var sizestr = background.Tag as string;
					background.Source = ImageColorMapper.MapImageColors (GetResourceImageSource ($"TileStickyNoteBubbleRecordButtonsBackground{sizestr}Image"), drawingColor);
				}
				if (foreground != null)
				{
					var typestr = foreground.Tag as string;
					foreground.DisabledSource = ImageColorMapper.MapImageColors (GetResourceImageSource ($"TileStickyNoteBubble{typestr}ButtonForegroundDisabledImage"), drawingColor);
				}
			}
		}
		private void ResetRecordButtonImagesColoredStatus (params Button [] btns)
		{
		}
		private void NoteHeaderThumb_DragDelta (object sender, System.Windows.Controls.Primitives.DragDeltaEventArgs e)
		{
			Left += e.HorizontalChange;
			Top += e.VerticalChange;
		}
		private void CloseButton_Click (object sender, RoutedEventArgs e)
		{
			if (noteStoreData?.NoteDateTime != null) noteStoreData.IsShow = false;
			try { Close (); } catch { }
		}
		private void ThumbSizeChanger_DragDelta (object sender, System.Windows.Controls.Primitives.DragDeltaEventArgs e)
		{
			var minW = double.IsNaN (MinWidth) ? 0 : MinWidth;
			var minH = double.IsNaN (MinHeight) ? 0 : MinHeight;
			var maxW = double.IsNaN (MaxWidth) ? double.PositiveInfinity : MaxWidth;
			var maxH = double.IsNaN (MaxHeight) ? double.PositiveInfinity : MaxHeight;
			Width = Range (Width + e.HorizontalChange, 0, minW, maxW);
			Height = Range (Height + e.VerticalChange, 0, minH, maxH);
		}
		private void UpdateMinHeight ()
		{
			MinHeight = Math.Max (NoteControlPart.ActualHeight + NoteHeader.ActualHeight + NoteSizer.ActualHeight, 0);
		}
		private static double Range (double value, params double [] edge)
		{
			var min = edge.Min ();
			var max = edge.Max ();
			if (min == max) throw new ArgumentException ("Invalid params: the maximun number equals the minimun number.", nameof (edge));
			return Math.Min (Math.Max (value, min), max);
		}
		private void Window_Loaded (object sender, RoutedEventArgs e)
		{
			UpdateImages ();
		}
		private void Window_Closed (object sender, EventArgs e)
		{
			if (recoder.AudioMode == AudioMode.Play)
			{
				recoder.StopPlaying ();
			}
			else if (recoder.AudioMode == AudioMode.Record)
			{
				recoder.StopRecording ();
			}
			recoder?.Dispose ();
			recoder = null;
			ContentPanel.ContentData = null;
			updateContentTimer.Tick -= UpdateContentTimer_Tick;
			updateContentTimer.Stop ();
			if (noteStoreData?.NoteDateTime != null)
			{
				SaveStoreDataImmediately ();
			}
			InteropHelper = null;
			Utilities.ReleaseLargeResourcesAsync ();
		}
		private void Window_SourceInitialized (object sender, EventArgs e)
		{
			var hwnd = HWnd;
			if (hwnd.IsValid)
			{
				hwnd.Styles &= Sidebar.Win32.WindowStyles.WS_BORDER;
				//hwnd.StylesEx |= Sidebar.Win32.ExtendedWindowStyles.WS_EX_LAYERED;
			}
		}
		private Dictionary<string, MaskRegionHelper.MaskRectData> _maskCache = new Dictionary<string, MaskRegionHelper.MaskRectData> ();
		private bool? _lastIsFlat = null;
		private void UpdateMask ()
		{
			if (!layeredTransparency) return;
			if (!IsLoaded || Handle == IntPtr.Zero) return;
			double dpiX = 1.0;
			double dpiY = 1.0;
			var source = PresentationSource.FromVisual (this);
			if (source != null && source.CompositionTarget != null)
			{
				dpiX = source.CompositionTarget.TransformToDevice.M11;
				dpiY = source.CompositionTarget.TransformToDevice.M22;
			}
			bool isFlat = noteStoreData?.IsFlat ?? false;
			bool isFlatChanged = _lastIsFlat != isFlat;
			_lastIsFlat = isFlat;
			string cacheKey = "Mask_" + isFlat + "_" + dpiX.ToString ("F2") + "_" + dpiY.ToString ("F2");
			MaskRegionHelper.MaskRectData maskData;
			if (!_maskCache.TryGetValue (cacheKey, out maskData))
			{
				var prefix = isFlat ? "TileStickyNoteBubbleWindowFlatMask" : "TileStickyNoteBubbleWindowMask";
				var maskLT = ConvertToBgra32 (TryFindResource (prefix + "LT") as ImageSource);
				var maskRT = ConvertToBgra32 (TryFindResource (prefix + "RT") as ImageSource);
				var maskLB = ConvertToBgra32 (TryFindResource (prefix + "LB") as ImageSource);
				var maskRB = ConvertToBgra32 (TryFindResource (prefix + "RB") as ImageSource);
				maskData = new MaskRegionHelper.MaskRectData ();
				if (maskLT != null) maskData.Corners.Add (MaskRegionHelper.ExtractRects (maskLT, dpiX, dpiY, 0));
				if (maskRT != null) maskData.Corners.Add (MaskRegionHelper.ExtractRects (maskRT, dpiX, dpiY, 1));
				if (maskLB != null) maskData.Corners.Add (MaskRegionHelper.ExtractRects (maskLB, dpiX, dpiY, 2));
				if (maskRB != null) maskData.Corners.Add (MaskRegionHelper.ExtractRects (maskRB, dpiX, dpiY, 3));
				_maskCache [cacheKey] = maskData;
			}
			int w = (int)Math.Round (ActualWidth * dpiX);
			int h = (int)Math.Round (ActualHeight * dpiY);
			if (w <= 0 || h <= 0) return;
			var finalRects = new List<MaskRegionHelper.RECT> ();
			foreach (var corner in maskData.Corners)
			{
				int offsetX = 0;
				int offsetY = 0;
				switch (corner.Alignment)
				{
					case 0:
						offsetX = 0;
						offsetY = 0;
						break;
					case 1:
						offsetX = w - corner.Width;
						offsetY = 0;
						break;
					case 2:
						offsetX = 0;
						offsetY = h - corner.Height;
						break;
					case 3:
						offsetX = w - corner.Width;
						offsetY = h - corner.Height;
						break;
				}
				foreach (var r in corner.Rects)
				{
					finalRects.Add (new MaskRegionHelper.RECT {
						Left = r.Left + offsetX,
						Top = r.Top + offsetY,
						Right = r.Right + offsetX,
						Bottom = r.Bottom + offsetY
					});
				}
			}
			IntPtr mainRgn = IntPtr.Zero;
			if (finalRects.Count > 0)
			{
				IntPtr cornerRgn = MaskRegionHelper.CreateRegionFromRects (finalRects);
				if (cornerRgn != IntPtr.Zero)
				{
					mainRgn = MaskRegionHelper.CreateRectRgn (0, 0, w, h);
					if (mainRgn != IntPtr.Zero)
					{
						MaskRegionHelper.CombineRgn (mainRgn, mainRgn, cornerRgn, MaskRegionHelper.RGN_DIFF);
					}
					MaskRegionHelper.DeleteObject (cornerRgn);
				}
			}
			if (mainRgn == IntPtr.Zero)
			{
				mainRgn = MaskRegionHelper.CreateRectRgn (0, 0, w, h);
			}
			if (mainRgn != IntPtr.Zero)
			{
				if (MaskRegionHelper.SetWindowRgn (Handle, mainRgn, true) == 0)
				{
					MaskRegionHelper.DeleteObject (mainRgn);
				}
				else if (isFlatChanged)
				{
					InvalidateVisual ();
				}
			}
		}
		private BitmapSource ConvertToBgra32 (ImageSource imageSource)
		{
			if (imageSource == null) return null;
			var bitmapSource = imageSource as BitmapSource;
			if (bitmapSource == null) return null;
			if (bitmapSource.Format == PixelFormats.Bgra32) return bitmapSource;
			var formatted = new FormatConvertedBitmap ();
			formatted.BeginInit ();
			formatted.Source = bitmapSource;
			formatted.DestinationFormat = PixelFormats.Bgra32;
			formatted.EndInit ();
			formatted.Freeze ();
			return formatted;
		}
		private void Window_SizeChanged (object sender, System.Windows.SizeChangedEventArgs e)
		{
			if (noteStoreData != null) noteStoreData.Size = e.NewSize;
			UpdateMask ();
		}
		private BitmapSource ScaleMask (BitmapSource mask, double dpiX, double dpiY)
		{
			if (Math.Abs (dpiX - 1.0) < 0.001 && Math.Abs (dpiY - 1.0) < 0.001) return mask;
			var transformed = new TransformedBitmap ();
			transformed.BeginInit ();
			transformed.Source = mask;
			transformed.Transform = new ScaleTransform (dpiX, dpiY);
			transformed.EndInit ();
			transformed.Freeze ();
			if (transformed.Format == PixelFormats.Bgra32) return transformed;
			var formatted = new FormatConvertedBitmap ();
			formatted.BeginInit ();
			formatted.Source = transformed;
			formatted.DestinationFormat = PixelFormats.Bgra32;
			formatted.EndInit ();
			formatted.Freeze ();
			return formatted;
		}
		private DispatcherTimer _dimTimer;
		private void Window_Deactivated (object sender, EventArgs e)
		{
			var fade = new DoubleAnimation { To = 0.65, Duration = TimeSpan.FromSeconds (0.3), FillBehavior = FillBehavior.HoldEnd };
			BeginAnimation (Window.OpacityProperty, fade);
			//if (_dimTimer != null) { _dimTimer.Stop (); _dimTimer = null; }
			//_dimTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds (30) };
			//_dimTimer.Tick += (s, args) =>
			//{
			//	((DispatcherTimer)s).Stop ();
			//	_dimTimer = null;
			//	var fade = new DoubleAnimation { To = 0.65, Duration = TimeSpan.FromSeconds (0.3), FillBehavior = FillBehavior.HoldEnd };
			//	BeginAnimation (Window.OpacityProperty, fade);
			//};
			//_dimTimer.Start ();
		}
		private void Window_Activated (object sender, EventArgs e)
		{
			if (_dimTimer != null) { _dimTimer.Stop (); _dimTimer = null; }
			BeginAnimation (Window.OpacityProperty, null);
			Opacity = 1.0;
		}
		private void DeleteItem_Click (object sender, RoutedEventArgs e)
		{
			if (noteStoreData == null) return;

			// 与 Longhorn 的便笺一致：删除只清空数据，窗口继续保留
			deletingNote = true;
			try
			{
				updateContentTimer?.Stop ();
				updateContentTimer.Tick -= UpdateContentTimer_Tick;
				ContentPanel.ContentData = null;

				Tile.DataManager.DeleteData (noteStoreData);

				noteStoreData.Content = null;
				noteStoreData.NoteDateTime = null;
			}
			catch (Exception ex)
			{
				MessageBox.Show ("Delete sticky note error: " + ex.Message);
			}
			finally
			{
				updateContentTimer?.Stop ();
				updateContentTimer.Tick += UpdateContentTimer_Tick;
				deletingNote = false;
			}
		}
		private void RecordItem_Click (object sender, RoutedEventArgs e)
		{

		}
		private void KbdPenItem_Click (object sender, RoutedEventArgs e)
		{
			ResetMenuImageItemsColordStatus (KbdPenItem);
			if (ContentPanel.ContentMode == NoteContentMode.Text)
			{
				ContentPanel.ContentMode = NoteContentMode.Ink;
				KbdPenItem.SetResourceReference (StyleProperty, "TileStickyNoteBubbleMenuItemImageItemPen");
				UpdateMenuImageItems (KbdPenItem);
				KbdPenItem.ToolTip = Tile.Instance?.Region?.StringResources?.SuitableResource ("TILE_STICKYNOTE_BUBBLE_TOOLTIP_PEN");
			}
			else
			{
				ContentPanel.ContentMode = NoteContentMode.Text;
				KbdPenItem.SetResourceReference (StyleProperty, "TileStickyNoteBubbleMenuItemImageItemKeyboard");
				UpdateMenuImageItems (KbdPenItem);
				KbdPenItem.ToolTip = Tile.Instance?.Region?.StringResources?.SuitableResource ("TILE_STICKYNOTE_BUBBLE_TOOLTIP_TEXT");
			}
		}
		private void ContentPanel_ContentChanged (object sender, EventArgs e)
		{
			if (deletingNote) return;
			if (noteStoreData?.Content == null)
			{
				noteStoreData.Content = ContentPanel.ContentData;
				SaveStoreData ();
			}
		}
		private void SaveStoreData ()
		{
			if (noteStoreData == null) return;
			if (noteStoreData.NoteDateTime == null) Tile.DataManager.SaveData (noteStoreData);
			else
			{
				updateContentTimer?.Stop ();
				updateContentTimer?.Start ();
			}
		}
		private void SaveStoreDataImmediately ()
		{
			if (!IsLoaded)
			{
				noteStoreData.Position = new Point (Left, Top);
				noteStoreData.Size = new Size (Width, Height);
			}
			Tile.DataManager.SaveData (noteStoreData);
			Title = Tile.DataManager.GetDataFileName (noteStoreData) ?? Tile.Instance.Region.StringResources.SuitableResource ("TILE_STICKYNOTE_BUBBLE_NEWSTICKY");
		}
		private void Window_LocationChanged (object sender, EventArgs e)
		{
			if (noteStoreData != null) noteStoreData.Position = new Point (Left, Top);
		}
		private void RecordItem_CheckedChanged (object sender, RoutedEventArgs e)
		{
			NoteRecordPart.Visibility = RecordItem.IsChecked ? Visibility.Visible : Visibility.Collapsed;
			if (!RecordItem.IsChecked)
			{
				if (recoder.AudioMode == AudioMode.Play)
				{
					recoder.StopPlaying ();
				}
				else if (recoder.AudioMode == AudioMode.Record)
				{
					recoder.StopRecording ();
				}
			}
		}
		private void AttachButton_MouseDoubleClick (object sender, MouseButtonEventArgs e)
		{
			if (noteStoreData != null) noteStoreData.IsFlat = !noteStoreData.IsFlat;
			UpdateMask ();
		}
		private void PlayButton_Click (object sender, RoutedEventArgs e)
		{
			switch (recoder.State)
			{
				case AudioPlayState.Stopped:
					recoder.StartPlaying ();
					break;
				case AudioPlayState.Playing:
					recoder.PausePlaying ();
					break;
				case AudioPlayState.Recording:
					recoder.PauseRecording ();
					break;
				case AudioPlayState.Paused:
					if (recoder.AudioMode == AudioMode.Play) recoder.StartPlaying ();
					else recoder.StartRecording ();
					break;
			}
		}
		private void RecordButton_Click (object sender, RoutedEventArgs e)
		{
			switch (recoder.State)
			{
				case AudioPlayState.Stopped:
					recoder.StartRecording ();
					break;
				case AudioPlayState.Playing:
					recoder.StopPlaying ();
					break;
				case AudioPlayState.Recording:
					recoder.StopRecording ();
					noteStoreData.Record = recoder.RecordedAudio;
					SaveStoreData ();
					break;
				case AudioPlayState.Paused:
					if (recoder.AudioMode == AudioMode.Play) recoder.StopPlaying ();
					else
					{
						recoder.StopRecording ();
						noteStoreData.Record = recoder.RecordedAudio;
						SaveStoreData ();
					}
					break;
			}
		}
		private bool isDraggingSlider = false;
		private void RecordAudioSlider_PreviewMouseLeftButtonDown (object sender, MouseButtonEventArgs e)
		{
			isDraggingSlider = true;
		}
		private void RecordAudioSlider_PreviewMouseLeftButtonUp (object sender, MouseButtonEventArgs e)
		{
			if (isDraggingSlider)
			{
				isDraggingSlider = false;
				SeekToSliderValue ();
			}
		}
		private void SeekToSliderValue ()
		{
			if (recoder != null && recoder.RecordedAudio != null)
			{
				var newPosition = TimeSpan.FromSeconds (RecordAudioSlider.Value);
				recoder.ChangePlayPosition (newPosition);
				RecordAudioInfo.Text = newPosition.ToString (@"mm\:ss");
			}
		}
		private void Recoder_PositionChanged (object sender, EventArgs e)
		{
			if (!this.Dispatcher.CheckAccess ())
			{
				this.Dispatcher.BeginInvoke (new Action (() => Recoder_PositionChanged (sender, e)));
				return;
			}

			if (isDraggingSlider) return;

			RecordAudioSlider.Value = recoder.CurrentPosition.TotalSeconds;
			RecordAudioInfo.Text = recoder.CurrentPosition.ToString (@"mm\:ss");
		}
		#region Tools
		private const string CustomCAFFormat = "StickyNoteContent_CAF";
		private const string InkSerializedFormat = "Ink Serialized Format";
		private void ToolItemCopy_Click (object sender, RoutedEventArgs e)
		{
			DataObject data = new DataObject ();
			if (ContentPanel.TextContent != null && ContentPanel.TextContent.Document != null)
			{
				TextRange textRange = new TextRange (ContentPanel.TextContent.Document.ContentStart, ContentPanel.TextContent.Document.ContentEnd);
				if (!string.IsNullOrWhiteSpace (textRange.Text))
				{
					data.SetData (DataFormats.UnicodeText, textRange.Text);
					using (MemoryStream ms = new MemoryStream ())
					{
						textRange.Save (ms, DataFormats.Rtf);
						ms.Position = 0;
						using (StreamReader sr = new StreamReader (ms))
						{
							data.SetData (DataFormats.Rtf, sr.ReadToEnd ());
						}
					}
				}
			}
			if (ContentPanel.InkContent != null && ContentPanel.InkContent.Strokes.Count > 0)
			{
				using (MemoryStream ms = new MemoryStream ())
				{
					ContentPanel.InkContent.Strokes.Save (ms);
					data.SetData (InkSerializedFormat, ms.ToArray ());
				}
			}
			if (ContentPanel.ContentData != null)
			{
				BitmapSource bitmap = ContentPanel.ContentData.Screenshot as BitmapSource;
				if (bitmap != null)
				{
					data.SetData (DataFormats.Bitmap, bitmap);
				}
				data.SetData (CustomCAFFormat, ContentPanel.ContentData);
			}
			try
			{
				Clipboard.SetDataObject (data, true);
			}
			catch (Exception ex)
			{
				System.Diagnostics.Debug.WriteLine ("Copy failed: " + ex.Message);
			}
		}
		private void ToolItemPaste_Click (object sender, RoutedEventArgs e)
		{
			if (!Clipboard.ContainsData (DataFormats.UnicodeText) &&
		!Clipboard.ContainsData (InkSerializedFormat) &&
		!Clipboard.ContainsData (DataFormats.Bitmap) &&
		!Clipboard.ContainsData (CustomCAFFormat))
			{
				return;
			}
			IDataObject dataObject = Clipboard.GetDataObject ();
			if (dataObject == null) return;
			if (ContentPanel.ContentMode == NoteContentMode.Text)
			{
				if (dataObject.GetDataPresent (DataFormats.Rtf))
				{
					string rtf = dataObject.GetData (DataFormats.Rtf) as string;
					if (!string.IsNullOrEmpty (rtf))
					{
						ContentPanel.TextContent.Focus ();
						TextRange textRange = new TextRange (ContentPanel.TextContent.Selection.Start, ContentPanel.TextContent.Selection.End);
						using (MemoryStream ms = new MemoryStream (System.Text.Encoding.UTF8.GetBytes (rtf)))
						{
							textRange.Load (ms, DataFormats.Rtf);
						}
						return;
					}
				}
				else if (dataObject.GetDataPresent (DataFormats.UnicodeText))
				{
					string text = dataObject.GetData (DataFormats.UnicodeText) as string;
					if (!string.IsNullOrEmpty (text))
					{
						ContentPanel.TextContent.Focus ();
						ContentPanel.TextContent.Selection.Text = text;
						return;
					}
				}
				else if (dataObject.GetDataPresent (DataFormats.Bitmap))
				{
					object bitmapObj = dataObject.GetData (DataFormats.Bitmap);
					BitmapSource bitmap = bitmapObj as BitmapSource;
					if (bitmap != null)
					{
						Image image = new Image ();
						image.Source = bitmap;
						image.Stretch = System.Windows.Media.Stretch.Uniform;
						if (image.Source.Width > 300)
						{
							image.Width = 300;
							image.Height = (300 / image.Source.Width) * image.Source.Height;
						}
						ContentPanel.TextContent.Focus ();
						Paragraph para = ContentPanel.TextContent.CaretPosition.Paragraph;
						if (para != null)
						{
							para.Inlines.Add (image);
						}
						else
						{
							Paragraph p = new Paragraph ();
							p.Inlines.Add (image);
							ContentPanel.TextContent.Document.Blocks.Add (p);
						}
						return;
					}
				}
			}
			if (ContentPanel.ContentMode == NoteContentMode.Ink)
			{
				if (dataObject.GetDataPresent (InkSerializedFormat))
				{
					byte [] inkData = dataObject.GetData (InkSerializedFormat) as byte [];
					if (inkData != null)
					{
						try
						{
							StrokeCollection strokes = new StrokeCollection (new MemoryStream (inkData));
							ContentPanel.InkContent.Strokes.Add (strokes);
						}
						catch
						{
						}
						return;
					}
				}
				else if (dataObject.GetDataPresent (DataFormats.UnicodeText))
				{
					string text = dataObject.GetData (DataFormats.UnicodeText) as string;
					if (!string.IsNullOrEmpty (text))
					{
						ContentPanel.TextContent.Document.Blocks.Add (new Paragraph (new Run (text)));
						return;
					}
				}
			}
		}
		private void ToolItemTopmost_Click (object sender, RoutedEventArgs e)
		{
			if (noteStoreData == null) return;
			noteStoreData.Topmost = !noteStoreData.Topmost;
		}
		private void ToolItemColor_Click (object sender, RoutedEventArgs e)
		{
			if (noteStoreData == null) return;
			using (System.Windows.Forms.ColorDialog dialog = new System.Windows.Forms.ColorDialog ())
			{
				dialog.FullOpen = true;
				dialog.Color = noteStoreData.BackgroundColor;
				System.Windows.Forms.DialogResult result = dialog.ShowDialog ();
				if (result == System.Windows.Forms.DialogResult.OK)
				{
					noteStoreData.BackgroundColor = dialog.Color;
				}
			}
		}
		private void ToolItemSearchable_Click (object sender, RoutedEventArgs e)
		{

		}
		private void ToolItemMail_Click (object sender, RoutedEventArgs e)
		{
			SaveStoreDataImmediately ();
			if (noteStoreData == null) return;
			string noteFilePath = noteStoreData.FilePath;
			string noteFileName = System.IO.Path.GetFileName (noteFilePath); 
			string tempFolder = System.IO.Path.Combine (System.IO.Path.GetTempPath (), Guid.NewGuid ().ToString ());
			Directory.CreateDirectory (tempFolder);
			string tempImagePath = System.IO.Path.Combine (tempFolder, "stickynote.png"); 
			try
			{
				var thumbnail = ContentPanel.GetThumbnail (Math.Max ((int)ContentPanel.ActualWidth, 4), Math.Max ((int)ContentPanel.ActualHeight, 3));
				if (thumbnail != null)
				{
					using (FileStream fs = new FileStream (tempImagePath, FileMode.Create))
					{
						PngBitmapEncoder encoder = new PngBitmapEncoder ();
						encoder.Frames.Add (BitmapFrame.Create (thumbnail));
						encoder.Save (fs);
					}
				}
				var mapi = new SimpleMapi ();
				if (File.Exists (tempImagePath))
				{
					mapi.Attach (filepath: tempImagePath);
				}
				if (File.Exists (noteFilePath))
				{
					mapi.Attach (filepath: noteFilePath);
				}
				mapi.Send (
					subject: Tile.Instance.Region.StringResources.SuitableResource ("TILE_STICKYNOTE_BUBBLE_MAIL_THEME"),
					noteText: "",
					ShowDialog: true
				);
				if (mapi.ErrorValue != 0)
				{
					throw new Exception (mapi.Error ());
				}
			}
			catch (Exception ex)
			{
				string title = Tile.Instance.Region.StringResources.SuitableResource ("TILE_STICKYNOTE_BUBBLE_MAIL_EXCEPTION", "Mail Error");
				string contentFormat = Tile.Instance.Region.StringResources.SuitableResource ("TILE_STICKYNOTE_BUBBLE_MAIL_EXCEPTION_CONTENT", "Failed to launch default email client:\n{0}");
				string content = string.Format (contentFormat, ex.Message);
				MessageBox.Show (content, title, MessageBoxButton.OK, MessageBoxImage.Warning);
			}
			finally
			{
				try
				{
					if (Directory.Exists (tempFolder))
					{
						Directory.Delete (tempFolder, true);
					}
				}
				catch { }
			}
		}
		private void ToolItemOptions_Click (object sender, RoutedEventArgs e)
		{

		}
		private void ToolItemHelp_Click (object sender, RoutedEventArgs e)
		{

		}
		#endregion
		#region Text Font...
		private void ToolItemBold_Click (object sender, RoutedEventArgs e)
		{
			ContentPanel.TextContent.Focus ();
			EditingCommands.ToggleBold.Execute (null, ContentPanel.TextContent);
		}
		private void ToolItemItalic_Click (object sender, RoutedEventArgs e)
		{
			ContentPanel.TextContent.Focus ();
			EditingCommands.ToggleItalic.Execute (null, ContentPanel.TextContent);
		}
		private void ToolItemUnderline_Click (object sender, RoutedEventArgs e)
		{
			ContentPanel.TextContent.Focus ();
			EditingCommands.ToggleUnderline.Execute (null, ContentPanel.TextContent);
		}
		private void ToolItemAlignLeft_Click (object sender, RoutedEventArgs e)
		{
			ContentPanel.TextContent.Focus ();
			EditingCommands.AlignLeft.Execute (null, ContentPanel.TextContent);
		}
		private void ToolItemAlignCenter_Click (object sender, RoutedEventArgs e)
		{
			ContentPanel.TextContent.Focus ();
			EditingCommands.AlignCenter.Execute (null, ContentPanel.TextContent);
		}

		private void ToolItemAlignRight_Click (object sender, RoutedEventArgs e)
		{
			ContentPanel.TextContent.Focus ();
			EditingCommands.AlignRight.Execute (null, ContentPanel.TextContent);
		}
		private void ToolItemFontColor_Click (object sender, RoutedEventArgs e)
		{
			using (System.Windows.Forms.ColorDialog dialog = new System.Windows.Forms.ColorDialog ())
			{
				dialog.FullOpen = true;
				if (dialog.ShowDialog () == System.Windows.Forms.DialogResult.OK)
				{
					ContentPanel.TextContent.Focus ();
					Color wpfColor = Color.FromArgb (dialog.Color.A, dialog.Color.R, dialog.Color.G, dialog.Color.B);
					SolidColorBrush brush = new SolidColorBrush (wpfColor);
					ContentPanel.TextContent.Selection.ApplyPropertyValue (TextElement.ForegroundProperty, brush);
				}
			}
		}
		#endregion
		#region Ink
		private void ToolItemInkPen_Click (object sender, RoutedEventArgs e)
		{
			ContentPanel.ContentMode = NoteContentMode.Ink;
			ContentPanel.InkContent.EditingMode = InkCanvasEditingMode.Ink;
			ToolItemInkPen.IsChecked = true;
			ToolItemInkEraser.IsChecked = false;
			ToolItemInkSelect.IsChecked = false;
		}
		private void ToolItemInkEraser_Click (object sender, RoutedEventArgs e)
		{
			ContentPanel.ContentMode = NoteContentMode.Ink;
			ContentPanel.InkContent.EditingMode = InkCanvasEditingMode.EraseByStroke;
			ToolItemInkPen.IsChecked = false;
			ToolItemInkEraser.IsChecked = true;
			ToolItemInkSelect.IsChecked = false;
		}
		private void ToolItemInkSelect_Click (object sender, RoutedEventArgs e)
		{
			ContentPanel.ContentMode = NoteContentMode.Ink;
			ContentPanel.InkContent.EditingMode = InkCanvasEditingMode.Select;
			ToolItemInkPen.IsChecked = false;
			ToolItemInkEraser.IsChecked = false;
			ToolItemInkSelect.IsChecked = true;
		}
		private void ToolItemInkSizeThin_Click (object sender, RoutedEventArgs e)
		{
			ContentPanel.InkContent.DefaultDrawingAttributes.Width = 2;
			ContentPanel.InkContent.DefaultDrawingAttributes.Height = 2;
			ToolItemInkSizeThin.IsChecked = true;
			ToolItemInkSizeMedium.IsChecked = false;
			ToolItemInkSizeThick.IsChecked = false;
		}
		private void ToolItemInkSizeMedium_Click (object sender, RoutedEventArgs e)
		{
			ContentPanel.InkContent.DefaultDrawingAttributes.Width = 4;
			ContentPanel.InkContent.DefaultDrawingAttributes.Height = 4;
			ToolItemInkSizeThin.IsChecked = false;
			ToolItemInkSizeMedium.IsChecked = true;
			ToolItemInkSizeThick.IsChecked = false;
		}
		private void ToolItemInkSizeThick_Click (object sender, RoutedEventArgs e)
		{
			ContentPanel.InkContent.DefaultDrawingAttributes.Width = 8;
			ContentPanel.InkContent.DefaultDrawingAttributes.Height = 8;
			ToolItemInkSizeThin.IsChecked = false;
			ToolItemInkSizeMedium.IsChecked = false;
			ToolItemInkSizeThick.IsChecked = true;
		}
		private void ToolItemInkColor_Click (object sender, RoutedEventArgs e)
		{
			using (System.Windows.Forms.ColorDialog dialog = new System.Windows.Forms.ColorDialog ())
			{
				dialog.FullOpen = true;
				System.Drawing.Color currentColor = System.Drawing.Color.Black;
				System.Windows.Media.Color wpfCurrent = ContentPanel.InkContent.DefaultDrawingAttributes.Color;
				currentColor = System.Drawing.Color.FromArgb (wpfCurrent.A, wpfCurrent.R, wpfCurrent.G, wpfCurrent.B);
				dialog.Color = currentColor;
				if (dialog.ShowDialog () == System.Windows.Forms.DialogResult.OK)
				{
					System.Windows.Media.Color wpfColor = System.Windows.Media.Color.FromArgb (dialog.Color.A, dialog.Color.R, dialog.Color.G, dialog.Color.B);
					ContentPanel.InkContent.DefaultDrawingAttributes.Color = wpfColor;
					if (ContentPanel.InkContent.GetSelectedStrokes ().Count > 0)
					{
						foreach (var stroke in ContentPanel.InkContent.GetSelectedStrokes ())
						{
							stroke.DrawingAttributes.Color = wpfColor;
						}
					}
					ContentPanel.ContentMode = NoteContentMode.Ink;
					ContentPanel.InkContent.EditingMode = InkCanvasEditingMode.Ink;
					ToolItemInkPen.IsChecked = true;
					ToolItemInkEraser.IsChecked = false;
					ToolItemInkSelect.IsChecked = false;
				}
			}
		}
		#endregion
		private bool issizing = false;
		private void ThumbSizeChanger_DragStarted (object sender, System.Windows.Controls.Primitives.DragStartedEventArgs e)
		{
			issizing = true;
		}
		private void ThumbSizeChanger_DragCompleted (object sender, System.Windows.Controls.Primitives.DragCompletedEventArgs e)
		{
			issizing = false;
		}
	}
}

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Navigation;
using System.Windows.Shapes;
using System.Windows.Threading;
using Sidebar;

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
					break;
				case AudioPlayState.Paused:
					recordBtnStyle = "TileStickyNoteBubbleStopButton";
					break;
				case AudioPlayState.Stopped:
					break;
			}
			PlayButton.SetResourceReference (StyleProperty, playBtnStyle);
			RecordButton.SetResourceReference (StyleProperty, recordBtnStyle);
			ResetRecordButtonImagesColoredStatus (PlayButton, RecordButton);
			UpdateRecordButtonImages (PlayButton, RecordButton);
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
			noteStoreData.IsShow = true;
			if (noteStoreData.NoteDateTime == null)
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
			Topmost = noteStoreData.Topmost;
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
					break;
				case nameof (noteStoreData.BackgroundColor):
					UpdateImages ();
					break;
				case nameof (noteStoreData.IsFlat):
					UpdateImages ();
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
		}
		private void UpdateMenuImageItems (params MenuItem [] mis)
		{
			var drawingColor = noteStoreData?.BackgroundColor ?? System.Drawing.Color.FromArgb (0xFB, 0xF7, 0xCB);
			foreach (var mi in mis)
			{
				var background = mi?.Template?.FindName ("PART_Background", mi) as HackButton;
				var toggleBackground = mi?.Template?.FindName ("PART_Background", mi) as HackToggleButton;
				var foreground = mi?.Template?.FindName ("PART_Foreground", mi) as HackButton;
				var toggleForeground = mi?.Template?.FindName ("PART_Foreground", mi) as HackToggleButton;
				if (background != null)
				{
					var isColored = background.Tag is bool && (bool)background.Tag;
					if (!isColored)
					{
						background.Tag = true;
						background.NormalSource = ImageColorMapper.MapImageColors (background.NormalSource, drawingColor);
						background.HoverSource = ImageColorMapper.MapImageColors (background.HoverSource, drawingColor);
						background.ActiveSource = ImageColorMapper.MapImageColors (background.ActiveSource, drawingColor);
						background.FocusSource = ImageColorMapper.MapImageColors (background.FocusSource, drawingColor);
						background.DisabledSource = ImageColorMapper.MapImageColors (background.DisabledSource, drawingColor);
					}
				}
				if (toggleBackground != null)
				{
					var isColored = toggleBackground.Tag is bool && (bool)toggleBackground.Tag;
					if (!isColored)
					{
						toggleBackground.Tag = true;
						toggleBackground.NormalSource = ImageColorMapper.MapImageColors (toggleBackground.NormalSource, drawingColor);
						toggleBackground.HoverSource = ImageColorMapper.MapImageColors (toggleBackground.HoverSource, drawingColor);
						toggleBackground.ActiveSource = ImageColorMapper.MapImageColors (toggleBackground.ActiveSource, drawingColor);
						toggleBackground.FocusSource = ImageColorMapper.MapImageColors (toggleBackground.FocusSource, drawingColor);
						toggleBackground.DisabledSource = ImageColorMapper.MapImageColors (toggleBackground.DisabledSource, drawingColor);
						toggleBackground.CheckedNormalSource = ImageColorMapper.MapImageColors (toggleBackground.CheckedNormalSource, drawingColor);
						toggleBackground.CheckedHoverSource = ImageColorMapper.MapImageColors (toggleBackground.CheckedHoverSource, drawingColor);
						toggleBackground.CheckedActiveSource = ImageColorMapper.MapImageColors (toggleBackground.CheckedActiveSource, drawingColor);
						toggleBackground.CheckedFocusSource = ImageColorMapper.MapImageColors (toggleBackground.CheckedFocusSource, drawingColor);
						toggleBackground.CheckedDisabledSource = ImageColorMapper.MapImageColors (toggleBackground.CheckedDisabledSource, drawingColor);
					}
				}
				if (foreground != null)
				{
					var isColored = foreground.Tag is bool && (bool)foreground.Tag;
					if (!isColored)
					{
						foreground.Tag = true;
						foreground.NormalSource = ImageColorMapper.MapImageColors (foreground.NormalSource, drawingColor);
					}
				}
				if (toggleForeground != null)
				{
					var isColored = toggleForeground.Tag is bool && (bool)toggleForeground.Tag;
					if (!isColored)
					{
						toggleForeground.Tag = true;
						toggleForeground.NormalSource = ImageColorMapper.MapImageColors (toggleForeground.NormalSource, drawingColor);
					}
				}
			}
		}
		private void ResetMenuImageItemsColordStatus (params MenuItem [] mis)
		{
			var drawingColor = noteStoreData?.BackgroundColor ?? System.Drawing.Color.FromArgb (0xFB, 0xF7, 0xCB);
			foreach (var mi in mis)
			{
				var background = mi?.Template?.FindName ("PART_Background", mi) as HackButton;
				var toggleBackground = mi?.Template?.FindName ("PART_Background", mi) as HackToggleButton;
				var foreground = mi?.Template?.FindName ("PART_Foreground", mi) as HackButton;
				var toggleForeground = mi?.Template?.FindName ("PART_Foreground", mi) as HackToggleButton;
				if (background != null)
				{
					background.Tag = null;
				}
				if (toggleBackground != null)
				{
					toggleBackground.Tag = null;
				}
				if (foreground != null)
				{
					foreground.Tag = null;
				}
				if (toggleForeground != null)
				{
					toggleForeground.Tag = null;
				}
			}
		}
		private void UpdateRecordButtonImages (params Button [] btns)
		{
			var drawingColor = noteStoreData?.BackgroundColor ?? System.Drawing.Color.FromArgb (0xFB, 0xF7, 0xCB);
			foreach (var btn in btns)
			{
				var background = btn?.Template?.FindName ("PART_Background", btn) as Image;
				var foreground = btn?.Template?.FindName ("PART_Foreground", btn) as HackButton;
				if (background != null)
				{
					var isColored = background.Tag is bool && (bool)background.Tag;
					if (!isColored)
					{
						background.Tag = true;
						background.Source = ImageColorMapper.MapImageColors (background.Source, drawingColor);
					}
				}
				if (foreground != null)
				{
					var isColored = foreground.Tag is bool && (bool)foreground.Tag;
					if (!isColored)
					{
						foreground.Tag = true;
						foreground.DisabledSource = ImageColorMapper.MapImageColors (foreground.DisabledSource, drawingColor);
					}
				}
			}
		}
		private void ResetRecordButtonImagesColoredStatus (params Button [] btns)
		{
			var drawingColor = noteStoreData?.BackgroundColor ?? System.Drawing.Color.FromArgb (0xFB, 0xF7, 0xCB);
			foreach (var btn in btns)
			{
				var background = btn?.Template?.FindName ("PART_Background", btn) as Image;
				var foreground = btn?.Template?.FindName ("PART_Foreground", btn) as HackButton;
				if (background != null)
				{
					background.Tag = null;
				}
				if (foreground != null)
				{
					foreground.Tag = null;
				}
			}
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
			try
			{
				deletingNote = true;
				updateContentTimer?.Stop ();
				updateContentTimer.Tick -= UpdateContentTimer_Tick;
				ContentPanel.ContentData = null;
				Tile.DataManager.DeleteData (noteStoreData);
				noteStoreData.Content = null;
				noteStoreData.NoteDateTime = null;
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
			}
			else
			{
				ContentPanel.ContentMode = NoteContentMode.Text;
				KbdPenItem.SetResourceReference (StyleProperty, "TileStickyNoteBubbleMenuItemImageItemKeyboard");
				UpdateMenuImageItems (KbdPenItem);
			}
		}
		private void ContentPanel_ContentChanged (object sender, EventArgs e)
		{
			if (noteStoreData.Content == null)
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
	}
}

using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Ink;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using WindowsModern.StickyNote;
namespace WindowsModern.StickyNote
{
	public class NoteContentPanel: Grid
	{
		public static readonly DependencyProperty HorizontalScrollBarVisibilityProperty = DependencyProperty.Register (nameof (HorizontalScrollBarVisibility), typeof (ScrollBarVisibility), typeof (NoteContentPanel), new PropertyMetadata (ScrollBarVisibility.Disabled, OnScrollBarVisibilityChanged));
		public static readonly DependencyProperty VerticalScrollBarVisibilityProperty = DependencyProperty.Register (nameof (VerticalScrollBarVisibility), typeof (ScrollBarVisibility), typeof (NoteContentPanel), new PropertyMetadata (ScrollBarVisibility.Auto, OnScrollBarVisibilityChanged));
		public static readonly DependencyProperty IsReadOnlyProperty = DependencyProperty.Register (nameof (IsReadOnly), typeof (bool), typeof (NoteContentPanel), new PropertyMetadata (false, OnIsReadOnlyChanged));
		public static readonly DependencyProperty ScreenshotVisibilityProperty = DependencyProperty.Register (nameof (ScreenshotVisibility), typeof (Visibility), typeof (NoteContentPanel), new PropertyMetadata (Visibility.Visible, OnVisibilityChanged));
		public static readonly DependencyProperty TextBoxVisibilityProperty = DependencyProperty.Register (nameof (TextBoxVisibility), typeof (Visibility), typeof (NoteContentPanel), new PropertyMetadata (Visibility.Visible, OnVisibilityChanged));
		public static readonly DependencyProperty InkCanvasVisibilityProperty = DependencyProperty.Register (nameof (InkCanvasVisibility), typeof (Visibility), typeof (NoteContentPanel), new PropertyMetadata (Visibility.Visible, OnVisibilityChanged));
		public static readonly DependencyProperty TextBoxFontSizeProperty = DependencyProperty.Register (nameof (TextBoxFontSize), typeof (double?), typeof (NoteContentPanel), new PropertyMetadata (null, OnTextStyleChanged));
		public static readonly DependencyProperty TextBoxFontWeightProperty = DependencyProperty.Register (nameof (TextBoxFontWeight), typeof (FontWeight?), typeof (NoteContentPanel), new PropertyMetadata (null, OnTextStyleChanged));
		public static readonly DependencyProperty TextBoxFontFamilyProperty = DependencyProperty.Register (nameof (TextBoxFontFamily), typeof (FontFamily), typeof (NoteContentPanel), new PropertyMetadata (null, OnTextStyleChanged));
		internal readonly Image ScreenshotContent;
		internal readonly RichTextBox TextContent;
		internal readonly InkCanvas InkContent;
		private StickyNoteContent stickyNoteContent;
		private NoteContentMode contentMode;
		private bool isSyncing;
		private bool isInitializing = true;
		public NoteContentPanel ()
		{
			ScreenshotContent = new Image {
				Stretch = Stretch.Uniform,
				HorizontalAlignment = HorizontalAlignment.Left,
				VerticalAlignment = VerticalAlignment.Top,
				IsHitTestVisible = false,
				Margin = new Thickness (2)
			};
			InkContent = new InkCanvas {
				Background = Brushes.Transparent,
				EditingMode = InkCanvasEditingMode.Ink,
				Margin = new Thickness (2)
			};
			TextContent = new RichTextBox {
				Background = Brushes.Transparent,
				BorderThickness = new Thickness (0),
				AcceptsReturn = true,
				AcceptsTab = true,
				Document = CreateDefaultDocument (),
				Padding = new Thickness (3),
				Margin = new Thickness (2),
				Style = null
			};
			TextContent.HorizontalScrollBarVisibility = HorizontalScrollBarVisibility;
			TextContent.VerticalScrollBarVisibility = VerticalScrollBarVisibility;
			Children.Add (ScreenshotContent);
			Children.Add (InkContent);
			Children.Add (TextContent);
			TextContent.TextChanged += TextContent_TextChanged;
			InkContent.StrokeCollected += InkContent_StrokeCollected;
			ContentMode = NoteContentMode.Text;
			UpdateReadOnlyState ();
			ScreenshotContent.Visibility = ScreenshotVisibility;
			TextContent.Visibility = TextBoxVisibility;
			InkContent.Visibility = InkCanvasVisibility;
			isInitializing = false;
		}
		public ScrollBarVisibility HorizontalScrollBarVisibility
		{
			get { return (ScrollBarVisibility)GetValue (HorizontalScrollBarVisibilityProperty); }
			set { SetValue (HorizontalScrollBarVisibilityProperty, value); }
		}
		public ScrollBarVisibility VerticalScrollBarVisibility
		{
			get { return (ScrollBarVisibility)GetValue (VerticalScrollBarVisibilityProperty); }
			set { SetValue (VerticalScrollBarVisibilityProperty, value); }
		}
		public bool IsReadOnly
		{
			get { return (bool)GetValue (IsReadOnlyProperty); }
			set { SetValue (IsReadOnlyProperty, value); }
		}
		public Visibility ScreenshotVisibility
		{
			get { return (Visibility)GetValue (ScreenshotVisibilityProperty); }
			set { SetValue (ScreenshotVisibilityProperty, value); }
		}
		public Visibility TextBoxVisibility
		{
			get { return (Visibility)GetValue (TextBoxVisibilityProperty); }
			set { SetValue (TextBoxVisibilityProperty, value); }
		}
		public Visibility InkCanvasVisibility
		{
			get { return (Visibility)GetValue (InkCanvasVisibilityProperty); }
			set { SetValue (InkCanvasVisibilityProperty, value); }
		}
		public double TextBoxFontSize
		{
			get { return (double?)GetValue (TextBoxFontSizeProperty) ?? TextContent.FontSize; }
			set { SetValue (TextBoxFontSizeProperty, value); }
		}
		public FontWeight TextBoxFontWeight
		{
			get { return (FontWeight?)GetValue (TextBoxFontWeightProperty) ?? TextContent.FontWeight; }
			set { SetValue (TextBoxFontWeightProperty, value); }
		}
		public FontFamily TextBoxFontFamily
		{
			get { return (FontFamily)GetValue (TextBoxFontFamilyProperty) ?? TextContent.FontFamily; }
			set { SetValue (TextBoxFontFamilyProperty, value); }
		}
		public event EventHandler ContentChanged;
		public StickyNoteContent ContentData
		{
			get { return stickyNoteContent; }
			set
			{
				if (ReferenceEquals (stickyNoteContent, value)) return;
				if (stickyNoteContent != null) stickyNoteContent.PropertyChanged -= StickyNoteContent_PropertyChanged;
				stickyNoteContent = value;
				if (stickyNoteContent != null) stickyNoteContent.PropertyChanged += StickyNoteContent_PropertyChanged;
				SyncFromContentData ();
			}
		}
		public object Content { get; set; }
		public NoteContentMode ContentMode
		{
			get { return contentMode; }
			set
			{
				contentMode = value;
				UpdateHitTestAndEditingMode ();
			}
		}
		public BitmapSource GetThumbnail (int radioWidth = 4, int radioHeight = 3)
		{
			double actualWidth = this.ActualWidth;
			double actualHeight = this.ActualHeight;
			if (actualWidth <= 0 || actualHeight <= 0) return null;
			double maxBottom = 0;
			if (ScreenshotContent.Visibility == Visibility.Visible && ScreenshotContent.Source != null)
			{
				maxBottom = Math.Max (maxBottom, ScreenshotContent.ActualHeight + ScreenshotContent.Margin.Top + ScreenshotContent.Margin.Bottom);
			}
			if (InkContent.Visibility == Visibility.Visible && InkContent.Strokes.Count > 0)
			{
				Rect inkBounds = InkContent.Strokes.GetBounds ();
				maxBottom = Math.Max (maxBottom, inkBounds.Bottom + InkContent.Margin.Top + InkContent.Margin.Bottom);
			}
			if (TextContent.Visibility == Visibility.Visible && TextContent.Document != null)
			{
				TextPointer end = TextContent.Document.ContentEnd;
				if (end != null)
				{
					Rect endRect = end.GetCharacterRect (LogicalDirection.Backward);
					if (!endRect.IsEmpty)
					{
						maxBottom = Math.Max (maxBottom, endRect.Bottom + TextContent.Margin.Top + TextContent.Margin.Bottom + TextContent.Padding.Top + TextContent.Padding.Bottom);
					}
				}
			}
			if (maxBottom <= 0)
			{
				maxBottom = actualHeight;
			}
			double constraintHeight = actualWidth * ((double)radioHeight / radioWidth);
			double finalHeight = actualHeight;
			if (actualHeight > constraintHeight)
			{
				finalHeight = Math.Min (actualHeight, maxBottom);
			}
			if (finalHeight <= 0)
			{
				finalHeight = Math.Min (actualHeight, constraintHeight);
			}
			int pixelWidth = (int)Math.Ceiling (actualWidth);
			int pixelHeight = (int)Math.Ceiling (finalHeight);
			int stride = pixelWidth * 4;
			int bufferSize = pixelHeight * stride;
			RenderTargetBitmap rtb = new RenderTargetBitmap (pixelWidth, pixelHeight, 96, 96, PixelFormats.Pbgra32);
			DrawingVisual dv = new DrawingVisual ();
			using (DrawingContext dc = dv.RenderOpen ())
			{
				VisualBrush vb = new VisualBrush (this);
				vb.Viewbox = new Rect (0, 0, actualWidth, finalHeight);
				vb.ViewboxUnits = BrushMappingMode.Absolute;
				vb.Stretch = Stretch.Fill;
				dc.DrawRectangle (vb, null, new Rect (0, 0, actualWidth, finalHeight));
			}
			rtb.Render (dv);
			IntPtr unmanagedBuffer = Marshal.AllocHGlobal (bufferSize);
			try
			{
				rtb.CopyPixels (Int32Rect.Empty, unmanagedBuffer, bufferSize, stride);
				BitmapSource bitmap = BitmapSource.Create (pixelWidth, pixelHeight, 96, 96, PixelFormats.Pbgra32, null, unmanagedBuffer, bufferSize, stride);
				bitmap.Freeze ();
				return bitmap;
			}
			finally
			{
				Marshal.FreeHGlobal (unmanagedBuffer);
			}
		}
		private static void OnScrollBarVisibilityChanged (DependencyObject d, DependencyPropertyChangedEventArgs e)
		{
			var panel = d as NoteContentPanel;
			if (panel == null) return;
			if (e.Property == HorizontalScrollBarVisibilityProperty)
			{
				panel.TextContent.HorizontalScrollBarVisibility = (ScrollBarVisibility)e.NewValue;
			}
			else if (e.Property == VerticalScrollBarVisibilityProperty)
			{
				panel.TextContent.VerticalScrollBarVisibility = (ScrollBarVisibility)e.NewValue;
			}
		}
		private static void OnIsReadOnlyChanged (DependencyObject d, DependencyPropertyChangedEventArgs e)
		{
			var panel = d as NoteContentPanel;
			if (panel == null) return;
			panel.UpdateReadOnlyState ();
		}
		private static void OnVisibilityChanged (DependencyObject d, DependencyPropertyChangedEventArgs e)
		{
			var panel = d as NoteContentPanel;
			if (panel == null) return;
			if (e.Property == ScreenshotVisibilityProperty)
			{
				panel.ScreenshotContent.Visibility = (Visibility)e.NewValue;
			}
			else if (e.Property == TextBoxVisibilityProperty)
			{
				panel.TextContent.Visibility = (Visibility)e.NewValue;
			}
			else if (e.Property == InkCanvasVisibilityProperty)
			{
				panel.InkContent.Visibility = (Visibility)e.NewValue;
			}
		}
		private static void OnTextStyleChanged (DependencyObject d, DependencyPropertyChangedEventArgs e)
		{
			var panel = d as NoteContentPanel;
			if (panel == null) return;
			if (e.Property == TextBoxFontSizeProperty)
			{
				if (e.NewValue != null)
					panel.TextContent.FontSize = (double)e.NewValue;
				else
					panel.TextContent.ClearValue (Control.FontSizeProperty);
			}
			else if (e.Property == TextBoxFontWeightProperty)
			{
				if (e.NewValue != null)
					panel.TextContent.FontWeight = (FontWeight)e.NewValue;
				else
					panel.TextContent.ClearValue (Control.FontWeightProperty);
			}
			else if (e.Property == TextBoxFontFamilyProperty)
			{
				if (e.NewValue != null)
					panel.TextContent.FontFamily = (FontFamily)e.NewValue;
				else
					panel.TextContent.ClearValue (Control.FontFamilyProperty);
			}
		}
		private void UpdateReadOnlyState ()
		{
			TextContent.IsReadOnly = IsReadOnly;
			UpdateHitTestAndEditingMode ();
		}
		private void UpdateHitTestAndEditingMode ()
		{
			bool isTextMode = ContentMode == NoteContentMode.Text;
			TextContent.IsHitTestVisible = isTextMode;
			InkContent.IsHitTestVisible = !isTextMode;
			InkContent.EditingMode = IsReadOnly ? InkCanvasEditingMode.None : InkCanvasEditingMode.Ink;
		}
		private FlowDocument CreateDefaultDocument ()
		{
			var doc = new FlowDocument ();
			//var docstyle = new Style (typeof (Paragraph));
			//docstyle.Setters.Add (new Setter (Block.MarginProperty, new Thickness (0)));
			//doc.Resources.Add (typeof (Paragraph), docstyle);
			return doc;
		}
		private static FlowDocument CloneFlowDocument (FlowDocument original)
		{
			if (original == null) return new FlowDocument ();
			using (MemoryStream ms = new MemoryStream ())
			{
				TextRange range = new TextRange (original.ContentStart, original.ContentEnd);
				range.Save (ms, DataFormats.XamlPackage);
				ms.Position = 0;
				FlowDocument clone = new FlowDocument ();
				TextRange cloneRange = new TextRange (clone.ContentStart, clone.ContentEnd);
				cloneRange.Load (ms, DataFormats.XamlPackage);
				return clone;
			}
		}
		private void SyncFromContentData ()
		{
			isSyncing = true;
			try
			{
				if (stickyNoteContent == null)
				{
					ScreenshotContent.Source = null;
					TextContent.Document = CreateDefaultDocument ();
					SetInk (new StrokeCollection ());
				}
				else
				{
					ScreenshotContent.Source = stickyNoteContent.Screenshot;
					if (stickyNoteContent.RickTextNote != null)
					{
						TextContent.Document = CloneFlowDocument (stickyNoteContent.RickTextNote);
					}
					else
					{
						var doc = CreateDefaultDocument ();
						stickyNoteContent.RickTextNote = CloneFlowDocument (doc);
						TextContent.Document = doc;
					}
					if (stickyNoteContent.Ink == null)
					{
						var ink = new StrokeCollection ();
						stickyNoteContent.Ink = ink.Clone ();
						SetInk (ink);
					}
					else
					{
						SetInk (stickyNoteContent.Ink.Clone ());
					}
				}
			}
			finally
			{
				isSyncing = false;
			}
		}
		private void SetInk (StrokeCollection ink)
		{
			if (ink == null) ink = new StrokeCollection ();
			if (ReferenceEquals (InkContent.Strokes, ink)) return;
			InkContent.Strokes = ink;
		}
		private StickyNoteContent EnsureContentData ()
		{
			if (stickyNoteContent == null)
			{
				stickyNoteContent = new StickyNoteContent ();
				stickyNoteContent.PropertyChanged += StickyNoteContent_PropertyChanged;
			}
			return stickyNoteContent;
		}
		private void TextContent_TextChanged (object sender, TextChangedEventArgs e)
		{
			if (isInitializing || isSyncing || IsReadOnly) return;
			var data = EnsureContentData ();
			isSyncing = true;
			try
			{
				data.RickTextNote = CloneFlowDocument (TextContent.Document);
				if (data.Ink == null) data.Ink = InkContent.Strokes.Clone ();
			}
			finally
			{
				isSyncing = false;
			}
			OnContentChanged ();
		}
		private void InkContent_StrokeCollected (object sender, InkCanvasStrokeCollectedEventArgs e)
		{
			if (isInitializing || isSyncing || IsReadOnly) return;
			var data = EnsureContentData ();
			isSyncing = true;
			try
			{
				data.Ink = InkContent.Strokes.Clone ();
				if (data.RickTextNote == null) data.RickTextNote = CloneFlowDocument (TextContent.Document);
			}
			finally
			{
				isSyncing = false;
			}
			OnContentChanged ();
		}
		private void StickyNoteContent_PropertyChanged (object sender, PropertyChangedEventArgs e)
		{
			if (isInitializing || isSyncing) return;
			isSyncing = true;
			try
			{
				if (e.PropertyName == nameof (StickyNoteContent.Screenshot))
				{
					ScreenshotContent.Source = stickyNoteContent.Screenshot;
				}
				else if (e.PropertyName == nameof (StickyNoteContent.RickTextNote))
				{
					if (stickyNoteContent.RickTextNote != null)
					{
						TextContent.Document = CloneFlowDocument (stickyNoteContent.RickTextNote);
					}
				}
				else if (e.PropertyName == nameof (StickyNoteContent.Ink))
				{
					if (stickyNoteContent.Ink != null)
					{
						SetInk (stickyNoteContent.Ink.Clone ());
					}
				}
			}
			finally
			{
				isSyncing = false;
			}
		}
		private void OnContentChanged ()
		{
			ContentChanged?.Invoke (this, EventArgs.Empty);
		}
	}
	public enum NoteContentMode
	{
		Text,
		Ink
	}
}
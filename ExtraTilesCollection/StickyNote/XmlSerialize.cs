using System;
using System.IO;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Ink;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Xml.Serialization;
using DrawingColor = System.Drawing.Color;
namespace WindowsModern.StickyNote
{
	public static class StickyNoteSerializationHelper
	{
		public static string FlowDocumentToBase64 (FlowDocument doc)
		{
			if (doc == null) return null;
			using (MemoryStream ms = new MemoryStream ())
			{
				TextRange range = new TextRange (doc.ContentStart, doc.ContentEnd);
				range.Save (ms, DataFormats.XamlPackage);
				return Convert.ToBase64String (ms.ToArray ());
			}
		}
		public static FlowDocument Base64ToFlowDocument (string base64)
		{
			FlowDocument doc = new FlowDocument ();
			if (string.IsNullOrEmpty (base64)) return doc;
			using (MemoryStream ms = new MemoryStream (Convert.FromBase64String (base64)))
			{
				TextRange range = new TextRange (doc.ContentStart, doc.ContentEnd);
				range.Load (ms, DataFormats.XamlPackage);
			}
			return doc;
		}
		public static string StrokeCollectionToBase64 (StrokeCollection ink)
		{
			if (ink == null || ink.Count == 0) return null;
			using (MemoryStream ms = new MemoryStream ())
			{
				ink.Save (ms);
				return Convert.ToBase64String (ms.ToArray ());
			}
		}
		public static StrokeCollection Base64ToStrokeCollection (string base64)
		{
			StrokeCollection ink = new StrokeCollection ();
			if (string.IsNullOrEmpty (base64)) return ink;
			using (MemoryStream ms = new MemoryStream (Convert.FromBase64String (base64)))
			{
				ink = new StrokeCollection (ms);
			}
			return ink;
		}
		public static string ImageSourceToBase64 (ImageSource image)
		{
			if (image == null) return null;
			PngBitmapEncoder encoder = new PngBitmapEncoder ();
			encoder.Frames.Add (BitmapFrame.Create ((BitmapSource)image));
			using (MemoryStream ms = new MemoryStream ())
			{
				encoder.Save (ms);
				return Convert.ToBase64String (ms.ToArray ());
			}
		}
		public static ImageSource Base64ToImageSource (string base64)
		{
			if (string.IsNullOrEmpty (base64)) return null;
			using (MemoryStream ms = new MemoryStream (Convert.FromBase64String (base64)))
			{
				BitmapDecoder decoder = BitmapDecoder.Create (ms, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
				return decoder.Frames [0];
			}
		}
	}
	[XmlRoot ("StickyNoteContent")]
	public class StickyNoteContentDto
	{
		public string ScreenshotBase64 { get; set; }
		public string RickTextNoteBase64 { get; set; }
		public string InkBase64 { get; set; }
	}
	[XmlRoot ("StickyNoteStoreData")]
	public class StickyNoteStoreDataDto
	{
		public string FilePath { get; set; }
		[XmlElement ("Content")]
		public StickyNoteContentDto Content { get; set; }
		public DateTime? NoteDateTime { get; set; }
		public int BackgroundColorArgb { get; set; }
		public bool IsFlat { get; set; }
		public double PosX { get; set; }
		public double PosY { get; set; }
		public double Width { get; set; }
		public double Height { get; set; }
		public byte [] Record { get; set; }
		public bool Topmost { get; set; }
		public bool IsShow { get; set; }
	}
	public static class StickyNoteDataSerializer
	{
		public static void SaveToFile (StickyNoteStoreData data, string filePath)
		{
			StickyNoteStoreDataDto dto = new StickyNoteStoreDataDto ();
			dto.FilePath = data.FilePath;
			dto.NoteDateTime = data.NoteDateTime;
			dto.BackgroundColorArgb = data.BackgroundColor.ToArgb ();
			dto.IsFlat = data.IsFlat;
			dto.PosX = data.Position.X;
			dto.PosY = data.Position.Y;
			dto.Width = data.Size.Width;
			dto.Height = data.Size.Height;
			dto.Record = data.Record;
			dto.Topmost = data.Topmost;
			dto.IsShow = data.IsShow;
			if (data.Content != null)
			{
				dto.Content = new StickyNoteContentDto ();
				dto.Content.ScreenshotBase64 = StickyNoteSerializationHelper.ImageSourceToBase64 (data.Content.Screenshot);
				dto.Content.RickTextNoteBase64 = StickyNoteSerializationHelper.FlowDocumentToBase64 (data.Content.RickTextNote);
				dto.Content.InkBase64 = StickyNoteSerializationHelper.StrokeCollectionToBase64 (data.Content.Ink);
			}
			XmlSerializer serializer = new XmlSerializer (typeof (StickyNoteStoreDataDto));
			using (StreamWriter writer = new StreamWriter (filePath))
			{
				serializer.Serialize (writer, dto);
			}
		}
		public static StickyNoteStoreData LoadFromFile (string filePath)
		{
			if (!File.Exists (filePath)) return null;
			XmlSerializer serializer = new XmlSerializer (typeof (StickyNoteStoreDataDto));
			StickyNoteStoreDataDto dto;
			using (StreamReader reader = new StreamReader (filePath))
			{
				dto = (StickyNoteStoreDataDto)serializer.Deserialize (reader);
			}
			StickyNoteStoreData data = new StickyNoteStoreData ();
			data.FilePath = dto.FilePath;
			data.NoteDateTime = dto.NoteDateTime;
			data.BackgroundColor = DrawingColor.FromArgb (dto.BackgroundColorArgb);
			data.IsFlat = dto.IsFlat;
			data.Position = new Point (dto.PosX, dto.PosY);
			data.Size = new Size (dto.Width, dto.Height);
			data.Record = dto.Record;
			data.Topmost = dto.Topmost;
			data.IsShow = dto.IsShow;
			if (dto.Content != null)
			{
				data.Content = new StickyNoteContent ();
				data.Content.Screenshot = StickyNoteSerializationHelper.Base64ToImageSource (dto.Content.ScreenshotBase64);
				data.Content.RickTextNote = StickyNoteSerializationHelper.Base64ToFlowDocument (dto.Content.RickTextNoteBase64);
				data.Content.Ink = StickyNoteSerializationHelper.Base64ToStrokeCollection (dto.Content.InkBase64);
			}
			return data;
		}
	}
}
using System;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace WindowsModern.StickyNote
{
	public partial class FlyoutPanel: UserControl
	{
		private int curr = -1;
		public FlyoutPanel ()
		{
			InitializeComponent ();
			var currnote = Tile.DataManager.GetData (Tile.TileConfig.CurrentDisplayNote ?? default (DateTime));
			if (currnote != null && Tile.DataManager.Files != null)
			{
				var list = Tile.DataManager.Files.Values.ToList ();
				curr = list.IndexOf (currnote);
			}
			UpdateUI ();
		}
		private void PrevButton_Click (object sender, RoutedEventArgs e)
		{
			Navigate (-1);
		}
		private void NextButton_Click (object sender, RoutedEventArgs e)
		{
			Navigate (1);
		}
		private void Navigate (int step)
		{
			var notes = Tile.DataManager.Files;
			if (notes == null || notes.Count == 0)
			{
				curr = -1;
				UpdateUI ();
				return;
			}
			curr = (curr + step + notes.Count) % notes.Count;
			var targetNote = notes.Values.ElementAt (curr);
			NoteBubble.NoteStoreData = targetNote;
			if (targetNote != null && targetNote.NoteDateTime != null)
			{
				Tile.TileConfig.CurrentDisplayNote = targetNote.NoteDateTime.Value;
			}
			else
			{
				Tile.TileConfig.CurrentDisplayNote = null;
			}
			UpdateUI ();
		}
		private void UpdateUI ()
		{
			var notes = Tile.DataManager.Files;
			int total = notes?.Count ?? 0;

			if (total == 0)
			{
				NoteBubble.NoteStoreData = null;
				Tile.Instance.SetTilePanelData (null);
				CurrentPage.Text = "0/0";
			}
			else
			{
				if (curr >= total || curr < 0) curr = 0;
				CurrentPage.Text = $"{curr + 1}/{total}";
				NoteBubble.NoteStoreData = notes.Values.ElementAt (curr);
				Tile.Instance.SetTilePanelData (NoteBubble.NoteStoreData);
			}
		}
		private void PlaceOnDesktopButton_Click (object sender, RoutedEventArgs e)
		{
			var list = Tile.DataManager.Files.Values.ToList ();
			try
			{
				var currnote = list.ElementAt (curr);
				if (!(currnote?.IsShow ?? false))
				{
					var bubble = new StickyNoteBubble ();
					bubble.NoteStoreData = currnote;
					Tile.Bubbles.Add (bubble);
					bubble.Show ();
				}
			}
			catch
			{
				var colorObj = TryFindResource ("TileStickyNoteFillDefault");
				if (colorObj == null) colorObj = Color.FromRgb (0xFB, 0xF7, 0xCB);
				NoteBubble.NoteStoreData = new StickyNoteStoreData () {
					BackgroundColor = ((Color)colorObj).ToDrawingColor () ?? System.Drawing.Color.FromArgb (0xFB, 0xF7, 0xCB)
				};
				var bubble = new StickyNoteBubble ();
				bubble.NoteStoreData = NoteBubble.NoteStoreData;
				Tile.Bubbles.Add (bubble);
				bubble.Show ();
			}
		}
		private void ViewAllStickyNoteButton_Click (object sender, RoutedEventArgs e)
		{
			try
			{
				Process.Start ("explorer.exe", $"\"{Tile.DataManager.BaseDirectory}\"");
			}
			catch { }
		}
	}
}
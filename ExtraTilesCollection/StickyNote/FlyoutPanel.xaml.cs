using System;
using System.Collections.Specialized;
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
		private void UserControl_Loaded (object sender, RoutedEventArgs e)
		{
			// 先取消再订阅，避免重复进入时挂多个处理器
			Tile.DataManager.CollectionChanged -= DataManager_CollectionChanged;
			Tile.DataManager.CollectionChanged += DataManager_CollectionChanged;
			UpdateUI ();
		}

		private void UserControl_Unloaded (object sender, RoutedEventArgs e)
		{
			Tile.DataManager.CollectionChanged -= DataManager_CollectionChanged;
		}

		private void DataManager_CollectionChanged (object sender, NotifyCollectionChangedEventArgs e)
		{
			if (!Dispatcher.CheckAccess ())
			{
				Dispatcher.BeginInvoke (new Action (() => DataManager_CollectionChanged (sender, e)));
				return;
			}

			// 尽量保持当前显示的便笺；它被删除时再回退到有效位置
			var list = Tile.DataManager.Files.Values.ToList ();
			var current = NoteBubble.NoteStoreData;
			int index = current == null ? -1 : list.IndexOf (current);

			if (index >= 0)
				curr = index;
			else if (curr >= list.Count)
				curr = list.Count - 1;
			else if (curr < 0)
				curr = 0;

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
		private StickyNoteStoreData defaultStoreData;

		private StickyNoteStoreData GetDefaultStoreData ()
		{
			if (defaultStoreData != null) return defaultStoreData;

			var colorObj = TryFindResource ("TileStickyNoteFillDefault");
			if (colorObj == null) colorObj = Color.FromRgb (0xFB, 0xF7, 0xCB);

			defaultStoreData = new StickyNoteStoreData () {
				BackgroundColor = ((Color)colorObj).ToDrawingColor () ?? System.Drawing.Color.FromArgb (0xFB, 0xF7, 0xCB)
			};
			return defaultStoreData;
		}

		private void UpdateUI ()
		{
			var notes = Tile.DataManager.Files;
			int total = notes?.Count ?? 0;

			if (total == 0)
			{
				// 没有便笺时也显示一张默认空白便笺（与 StickyNoteBubble 构造函数一致）
				var initData = GetDefaultStoreData ();
				NoteBubble.NoteStoreData = initData;
				Tile.Instance.SetTilePanelData (initData);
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
using System;
using System.Collections.ObjectModel;
using System.Collections.Generic;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Newtonsoft.Json;
using Sidebar;
namespace WindowsModern.FeedTile
{
	public class FeedData
	{
		public string Title { get; set; }
		public string Description { get; set; }
		public string Link { get; set; }
		public string Url { get; set; }
		public int UnreadCount { get; set; }
		public string Path { get; set; } = "";
		[JsonIgnore]
		public List<FeedItemData> Items { get; } = new List<FeedItemData> ();
		public override bool Equals (object obj)
		{
			if (obj is FeedData) return Path.NEquals ((obj as FeedData).Path);
			return base.Equals (obj);
		}
		public override int GetHashCode ()
		{
			return Path.GetHashCode ();
		}
	}
	public class FeedItemData
	{
		public string Title { get; set; }
		public string Description { get; set; }
		public string Link { get; set; }
		public string LocalId { get; set; }
		public bool IsRead { get; set; }
		public DateTime PublishDate { get; set; } = DateTime.MinValue;
		public FeedData Parent { get; set; }
	}

	public sealed class ResponsiveFeedList: ObservableCollection<FeedItemData>
	{
		private readonly HashSet<string> _keys = new HashSet<string> (StringComparer.OrdinalIgnoreCase);

		public int Capacity { get; private set; } = 300;
		public int DisplayCount { get; private set; } = 100;

		/// <summary>levelIndex: 0..4 -> 20/40/60/80/100，容量为挡位 * 3。</summary>
		public void Configure (int levelIndex)
		{
			int level = Math.Max (1, Math.Min (5, levelIndex));
			DisplayCount = level * 20;
			Capacity = DisplayCount * 3;
			TrimToCapacity ();
		}

		public static string MakeKey (FeedItemData item)
		{
			if (item == null) return null;
			string source = item.Parent != null ? (item.Parent.Title ?? "") : "";
			string link = string.IsNullOrEmpty (item.Link)
				? (item.LocalId ?? item.Title ?? "")
				: item.Link;
			return source + "|" + link;
		}

		public void AddRange (IEnumerable<FeedItemData> items)
		{
			if (items == null) return;
			foreach (var item in items)
				AddItem (item);
		}

		/// <summary>排序插入 + 唯一键 + 容量淘汰。</summary>
		public bool AddItem (FeedItemData item)
		{
			if (item == null) return false;
			string key = MakeKey (item);
			if (string.IsNullOrEmpty (key) || _keys.Contains (key)) return false;

			int index = FindInsertIndex (item.PublishDate);
			Insert (index, item);
			TrimToCapacity ();
			return true;
		}

		private int FindInsertIndex (DateTime date)
		{
			int lo = 0, hi = Count;
			while (lo < hi)
			{
				int mid = (lo + hi) / 2;
				if (this [mid].PublishDate >= date) lo = mid + 1;
				else hi = mid;
			}
			return lo;
		}

		private void TrimToCapacity ()
		{
			while (Count > Capacity)
				RemoveAt (Count - 1);
		}

		protected override void InsertItem (int index, FeedItemData item)
		{
			base.InsertItem (index, item);
			string key = MakeKey (item);
			if (!string.IsNullOrEmpty (key)) _keys.Add (key);
		}

		protected override void RemoveItem (int index)
		{
			string key = MakeKey (this [index]);
			if (!string.IsNullOrEmpty (key)) _keys.Remove (key);
			base.RemoveItem (index);
		}

		protected override void SetItem (int index, FeedItemData item)
		{
			string oldKey = MakeKey (this [index]);
			if (!string.IsNullOrEmpty (oldKey)) _keys.Remove (oldKey);
			base.SetItem (index, item);
			string newKey = MakeKey (item);
			if (!string.IsNullOrEmpty (newKey)) _keys.Add (newKey);
		}

		protected override void ClearItems ()
		{
			_keys.Clear ();
			base.ClearItems ();
		}
	}
}

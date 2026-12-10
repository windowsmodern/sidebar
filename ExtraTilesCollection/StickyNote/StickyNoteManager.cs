using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.IO;
using System.Linq;
using System.Text;

namespace WindowsModern.StickyNote
{
	public class StickyNoteManager
	{
		private string baseDir;
		public string BaseDirectory => baseDir;
		public Dictionary<string, StickyNoteStoreData> Files { get; } = new Dictionary<string, StickyNoteStoreData> (Sidebar.NormalizedStringComparer.Instance);

		/// <summary>Files 集合发生变化时触发（新增/删除）。</summary>
		public event NotifyCollectionChangedEventHandler CollectionChanged;

		private void OnCollectionChanged (NotifyCollectionChangedAction action, StickyNoteStoreData item)
		{
			var handler = CollectionChanged;
			if (handler != null)
			{
				handler (this, new NotifyCollectionChangedEventArgs (action, item));
			}
		}
		public StickyNoteManager (string basedir)
		{
			if (!Directory.Exists (basedir)) Directory.CreateDirectory (basedir);
			foreach (var fn in Directory.EnumerateFiles (baseDir = basedir, "*.stickynote", SearchOption.TopDirectoryOnly))
			{
				try
				{
					Files [Path.GetFileName (fn)] = StickyNoteDataSerializer.LoadFromFile (fn);
				}
				catch { }
			}
		}
		public StickyNoteStoreData GetData (string filename)
		{
			if (string.IsNullOrWhiteSpace (filename)) return null;
			StickyNoteStoreData ret = null;
			if (Files.TryGetValue (filename, out ret)) Files.TryGetValue (filename + ".stickynote", out ret);
			return ret;
		}
		public StickyNoteStoreData GetData (DateTime dateTime)
		{
			foreach (var kv in Files)
			{
				if (kv.Value == null) continue;
				if (kv.Value.NoteDateTime == dateTime) return kv.Value;
			}
			return null;
		}
		public string GetDataFileName (StickyNoteStoreData sndata)
		{
			if (sndata == null) return null;
			foreach (var kv in Files)
			{
				if (kv.Value.NoteDateTime == sndata.NoteDateTime)
					return kv.Key;
			}
			return null;
		}
		public bool IsDataStored (StickyNoteStoreData sndata)
		{
			var fn = GetDataFileName (sndata);
			if (String.IsNullOrWhiteSpace (fn)) return false;
			return File.Exists (Path.Combine (baseDir, fn));
		}
		public void SaveData (StickyNoteStoreData sndata)
		{
			var dataFileName = GetDataFileName (sndata);
			if (String.IsNullOrWhiteSpace (dataFileName))
			{
				if (sndata.NoteDateTime == null)
					sndata.NoteDateTime = DateTime.UtcNow;
				var fn = FileNameHelper.GenerateUniqueFileName (baseDir, FileNameHelper.GenerateSafeFileName (sndata.NoteDateTime.Value.ToLocalTime (), false, ""), ".stickynote");
				sndata.FilePath = fn;
				Files [Path.GetFileName (fn)] = sndata;
				StickyNoteDataSerializer.SaveToFile (sndata, fn);
				OnCollectionChanged (NotifyCollectionChangedAction.Add, sndata);
			}
			else
			{
				StickyNoteDataSerializer.SaveToFile (sndata, Path.Combine (baseDir, dataFileName));
			}
		}
		public void DeleteData (StickyNoteStoreData sndata)
		{
			var fn = GetDataFileName (sndata);
			if (String.IsNullOrWhiteSpace (fn)) return;
			var fullpath = Path.Combine (baseDir, fn);
			if (File.Exists (fullpath)) Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile (fullpath, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
			if (Files.Remove (fn))
			{
				OnCollectionChanged (NotifyCollectionChangedAction.Remove, sndata);
			}
		}
	}
}

using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.ComponentModel;

namespace WindowsModern.SlideshowTile
{
	/// <summary>
	/// 用连续 char 缓冲区 + offset/length 存路径，避免每条路径一个 string 对象。
	/// 仍实现 IList<string> / INotifyCollectionChanged，枚举时按需生成字符串。
	/// </summary>
	public sealed class ImagePathCollection : IList<string>, INotifyCollectionChanged, INotifyPropertyChanged
	{
		private char [] _buffer = new char [256];
		private int _bufferLength;
		private int [] _offsets = new int [8];
		private int [] _lengths = new int [8];
		private int _count;
		private int _deadChars;

		public event NotifyCollectionChangedEventHandler CollectionChanged;
		public event PropertyChangedEventHandler PropertyChanged;

		public int Count { get { return _count; } }
		public bool IsReadOnly { get { return false; } }

		public string this [int index]
		{
			get
			{
				CheckIndex (index);
				return new string (_buffer, _offsets [index], _lengths [index]);
			}
			set
			{
				if (value == null) throw new ArgumentNullException ("value");
				CheckIndex (index);
				int offset, length;
				AppendChars (value, out offset, out length);
				_deadChars += _lengths [index];
				_offsets [index] = offset;
				_lengths [index] = length;
				CompactIfNeeded ();
				RaisePropertyChanged ("Item[]");
				OnCollectionChanged (new NotifyCollectionChangedEventArgs (NotifyCollectionChangedAction.Replace, value, value, index));
			}
		}

		public void Add (string item) { Insert (_count, item); }

		public void Insert (int index, string item)
		{
			if (item == null) throw new ArgumentNullException ("item");
			if (index < 0 || index > _count) throw new ArgumentOutOfRangeException ("index");

			EnsureEntryCapacity (_count + 1);
			if (index < _count)
			{
				Array.Copy (_offsets, index, _offsets, index + 1, _count - index);
				Array.Copy (_lengths, index, _lengths, index + 1, _count - index);
			}

			int offset, length;
			AppendChars (item, out offset, out length);
			_offsets [index] = offset;
			_lengths [index] = length;
			_count++;

			RaisePropertyChanged ("Count");
			RaisePropertyChanged ("Item[]");
			OnCollectionChanged (new NotifyCollectionChangedEventArgs (NotifyCollectionChangedAction.Add, item, index));
		}

		/// <summary>按 Ordinal 排序插入；重复项直接返回 false。</summary>
		public bool TryAddSorted (string item)
		{
			if (item == null) return false;
			int index = FindInsertIndex (item);
			if (index < _count && CompareAt (index, item) == 0) return false;
			Insert (index, item);
			return true;
		}

		public int FindInsertIndex (string item)
		{
			int lo = 0, hi = _count;
			while (lo < hi)
			{
				int mid = (lo + hi) / 2;
				if (CompareAt (mid, item) < 0) lo = mid + 1;
				else hi = mid;
			}
			return lo;
		}

		public void RemoveAt (int index)
		{
			CheckIndex (index);
			string removed = this [index];
			_deadChars += _lengths [index];
			if (index < _count - 1)
			{
				Array.Copy (_offsets, index + 1, _offsets, index, _count - index - 1);
				Array.Copy (_lengths, index + 1, _lengths, index, _count - index - 1);
			}
			_count--;
			CompactIfNeeded ();

			RaisePropertyChanged ("Count");
			RaisePropertyChanged ("Item[]");
			OnCollectionChanged (new NotifyCollectionChangedEventArgs (NotifyCollectionChangedAction.Remove, removed, index));
		}

		public bool Remove (string item)
		{
			int index = IndexOf (item);
			if (index < 0) return false;
			RemoveAt (index);
			return true;
		}

		public void Clear ()
		{
			// 释放可能很大的缓冲区，避免静态集合在销毁后仍占内存
			_buffer = new char [256];
			_bufferLength = 0;
			_offsets = new int [8];
			_lengths = new int [8];
			_count = 0;
			_deadChars = 0;
			RaisePropertyChanged ("Count");
			RaisePropertyChanged ("Item[]");
			OnCollectionChanged (new NotifyCollectionChangedEventArgs (NotifyCollectionChangedAction.Reset));
		}

		public int IndexOf (string item)
		{
			if (item == null) return -1;
			int index = FindInsertIndex (item);
			if (index < _count && CompareAt (index, item) == 0) return index;
			return -1;
		}

		public bool Contains (string item) { return IndexOf (item) >= 0; }

		public void CopyTo (string [] array, int arrayIndex)
		{
			for (int i = 0; i < _count; i++)
				array [arrayIndex + i] = this [i];
		}

		public IEnumerator<string> GetEnumerator ()
		{
			for (int i = 0; i < _count; i++)
				yield return this [i];
		}

		IEnumerator IEnumerable.GetEnumerator () { return GetEnumerator (); }

		private int CompareAt (int index, string item)
		{
			int offset = _offsets [index];
			int length = _lengths [index];
			int common = Math.Min (length, item.Length);
			for (int i = 0; i < common; i++)
			{
				char a = _buffer [offset + i];
				char b = item [i];
				if (a != b) return a < b ? -1 : 1;
			}
			return length.CompareTo (item.Length);
		}

		private void AppendChars (string value, out int offset, out int length)
		{
			EnsureCharCapacity (_bufferLength + value.Length);
			value.CopyTo (0, _buffer, _bufferLength, value.Length);
			offset = _bufferLength;
			length = value.Length;
			_bufferLength += value.Length;
		}

		private void EnsureCharCapacity (int required)
		{
			if (_buffer.Length >= required) return;
			int size = _buffer.Length;
			while (size < required) size *= 2;
			Array.Resize (ref _buffer, size);
		}

		private void EnsureEntryCapacity (int required)
		{
			if (_offsets.Length >= required) return;
			int size = _offsets.Length;
			while (size < required) size *= 2;
			Array.Resize (ref _offsets, size);
			Array.Resize (ref _lengths, size);
		}

		private void CompactIfNeeded ()
		{
			// 删除/替换留下的死字符超过 1/3 且足够多时才压缩
			if (_deadChars < 4096 || _deadChars * 3 < _bufferLength) return;

			var newBuffer = new char [Math.Max (256, _bufferLength - _deadChars)];
			int pos = 0;
			for (int i = 0; i < _count; i++)
			{
				int offset = _offsets [i];
				int length = _lengths [i];
				Array.Copy (_buffer, offset, newBuffer, pos, length);
				_offsets [i] = pos;
				pos += length;
			}
			_buffer = newBuffer;
			_bufferLength = pos;
			_deadChars = 0;
		}

		private void CheckIndex (int index)
		{
			if (index < 0 || index >= _count) throw new ArgumentOutOfRangeException ("index");
		}

		private void OnCollectionChanged (NotifyCollectionChangedEventArgs args)
		{
			var handler = CollectionChanged;
			if (handler != null) handler (this, args);
		}

		private void RaisePropertyChanged (string name)
		{
			var handler = PropertyChanged;
			if (handler != null) handler (this, new PropertyChangedEventArgs (name));
		}
	}
}

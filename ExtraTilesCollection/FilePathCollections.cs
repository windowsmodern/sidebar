using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Xml;
using System.Xml.Schema;
using System.Xml.Serialization;
using Newtonsoft.Json;
namespace WindowsModern
{
	/// <summary>路径列表抽象基类，内部采用共享前缀的森林结构以降低内存占用，按 Windows 文件路径规则（大小写不敏感、反斜杠与正斜杠均可作分隔符、支持 UNC 与驱动器）进行索引与去重，遍历与索引均返回加入时的原始字符串</summary>
	[Serializable]
	public abstract class PathListBase: IList<string>, IList, INotifyCollectionChanged, IXmlSerializable, IDisposable
	{
		/// <summary>路径前缀树节点</summary>
		[Serializable]
		private sealed class Node
		{
			/// <summary>路径片段（用于字典索引，比较不区分大小写）</summary>
			public string Segment;
			/// <summary>父节点</summary>
			public Node Parent;
			/// <summary>子节点查找表</summary>
			public Dictionary<string, Node> Children;
			/// <summary>是否为已存储的叶子</summary>
			public bool IsLeaf;
			/// <summary>叶子在叶列表中的索引，非叶子为 -1</summary>
			public int LeafIndex = -1;
			/// <summary>加入时的原始路径字符串</summary>
			public string Original;
		}
		private static readonly string [] EmptySegments = new string [0];
		/// <summary>根节点</summary>
		private readonly Node _root = new Node ();
		/// <summary>按索引顺序存放的叶子节点</summary>
		private readonly List<Node> _leaves = new List<Node> ();
		/// <summary>是否已释放</summary>
		private bool _disposed;
		/// <summary>集合内容发生变更时触发</summary>
		public event NotifyCollectionChangedEventHandler CollectionChanged;
		/// <summary>初始化 <see cref="PathListBase"/> 实例</summary>
		protected PathListBase ()
		{
		}
		/// <summary>使用指定路径集合初始化 <see cref="PathListBase"/> 实例</summary>
		/// <param name="paths">初始路径集合</param>
		protected PathListBase (IEnumerable<string> paths)
		{
			if (paths == null) throw new ArgumentNullException ("paths");
			foreach (var p in paths) Add (p);
		}
		/// <summary>获取元素数量</summary>
		public int Count { get { return _leaves.Count; } }
		/// <summary>获取是否为只读</summary>
		public bool IsReadOnly { get { return false; } }
		bool IList.IsFixedSize { get { return false; } }
		object ICollection.SyncRoot { get { return this; } }
		bool ICollection.IsSynchronized { get { return false; } }
		/// <summary>获取指定索引处的路径（返回加入时的原始字符串）</summary>
		/// <param name="index">索引</param>
		/// <returns>原始路径字符串</returns>
		public string this [int index]
		{
			get
			{
				CheckDisposed ();
				CheckIndex (index);
				return _leaves [index].Original;
			}
			set
			{
				CheckDisposed ();
				CheckIndex (index);
				if (string.IsNullOrEmpty (value)) throw new ArgumentException ("路径不能为空。", "value");
				if (string.Equals (_leaves [index].Original, value, StringComparison.Ordinal)) return;
				RemoveAt (index);
				Insert (index, value);
			}
		}
		object IList.this [int index]
		{
			get { return this [index]; }
			set
			{
				if (!(value is string)) throw new ArgumentException ("值必须为字符串。", "value");
				this [index] = (string)value;
			}
		}
		/// <summary>向集合末尾添加路径</summary>
		/// <param name="item">要添加的路径</param>
		public void Add (string item)
		{
			Insert (_leaves.Count, item);
		}
		/// <summary>向集合指定索引处插入路径，Windows 规则下视为重复的路径将被忽略并保留首次加入时的原始字符串</summary>
		/// <param name="index">插入位置</param>
		/// <param name="item">要插入的路径</param>
		public virtual void Insert (int index, string item)
		{
			CheckDisposed ();
			if (string.IsNullOrEmpty (item)) throw new ArgumentException ("路径不能为空。", "item");
			CheckIndexForInsert (index);
			var segments = SplitWindowsPath (item);
			Node parent = _root;
			for (int i = 0; i < segments.Length; i++)
			{
				if (parent.Children == null) parent.Children = new Dictionary<string, Node> (StringComparer.OrdinalIgnoreCase);
				Node child;
				if (!parent.Children.TryGetValue (segments [i], out child))
				{
					child = new Node { Segment = segments [i], Parent = parent };
					parent.Children.Add (segments [i], child);
				}
				parent = child;
			}
			if (parent.IsLeaf) return;
			parent.IsLeaf = true;
			parent.Original = item;
			parent.LeafIndex = index;
			_leaves.Insert (index, parent);
			for (int i = index + 1; i < _leaves.Count; i++) _leaves [i].LeafIndex = i;
			OnAdded (item, index);
		}
		/// <summary>触发添加事件</summary>
		/// <param name="item">加入的原始路径</param>
		/// <param name="index">实际插入位置</param>
		protected virtual void OnAdded (string item, int index)
		{
			var handler = CollectionChanged;
			if (handler != null) handler (this, new NotifyCollectionChangedEventArgs (NotifyCollectionChangedAction.Add, item, index));
		}
		/// <summary>移除所有元素</summary>
		public void Clear ()
		{
			CheckDisposed ();
			if (_leaves.Count == 0) return;
			_leaves.Clear ();
			_root.Children = null;
			OnCleared ();
		}
		/// <summary>触发清空事件</summary>
		protected virtual void OnCleared ()
		{
			var handler = CollectionChanged;
			if (handler != null) handler (this, new NotifyCollectionChangedEventArgs (NotifyCollectionChangedAction.Reset));
		}
		/// <summary>确定集合是否包含指定路径（Windows 规则比较）</summary>
		/// <param name="item">要检查的路径</param>
		/// <returns>若包含则为 true</returns>
		public bool Contains (string item)
		{
			CheckDisposed ();
			var node = FindNode (item);
			return node != null && node.IsLeaf;
		}
		/// <summary>确定指定路径在集合中的索引（Windows 规则比较）</summary>
		/// <param name="item">要查找的路径</param>
		/// <returns>索引，未找到为 -1</returns>
		public int IndexOf (string item)
		{
			CheckDisposed ();
			var node = FindNode (item);
			return node != null && node.IsLeaf ? node.LeafIndex : -1;
		}
		/// <summary>从集合中移除指定路径</summary>
		/// <param name="item">要移除的路径</param>
		/// <returns>若成功移除则为 true</returns>
		public bool Remove (string item)
		{
			CheckDisposed ();
			int index = IndexOf (item);
			if (index < 0) return false;
			RemoveAt (index);
			return true;
		}
		/// <summary>移除指定索引处的路径</summary>
		/// <param name="index">要移除的索引</param>
		public void RemoveAt (int index)
		{
			CheckDisposed ();
			CheckIndex (index);
			var node = _leaves [index];
			string original = node.Original;
			node.IsLeaf = false;
			node.Original = null;
			node.LeafIndex = -1;
			_leaves.RemoveAt (index);
			for (int i = index; i < _leaves.Count; i++) _leaves [i].LeafIndex = i;
			PruneNode (node);
			OnRemoved (original, index);
		}
		/// <summary>触发移除事件</summary>
		/// <param name="item">被移除的原始路径</param>
		/// <param name="index">被移除的位置</param>
		protected virtual void OnRemoved (string item, int index)
		{
			var handler = CollectionChanged;
			if (handler != null) handler (this, new NotifyCollectionChangedEventArgs (NotifyCollectionChangedAction.Remove, item, index));
		}
		/// <summary>将集合元素复制到数组（保留原始字符串）</summary>
		/// <param name="array">目标数组</param>
		/// <param name="arrayIndex">目标数组起始索引</param>
		public void CopyTo (string [] array, int arrayIndex)
		{
			CheckDisposed ();
			if (array == null) throw new ArgumentNullException ("array");
			if (arrayIndex < 0) throw new ArgumentOutOfRangeException ("arrayIndex");
			if (array.Length - arrayIndex < _leaves.Count) throw new ArgumentException ("目标数组空间不足。", "array");
			for (int i = 0; i < _leaves.Count; i++) array [arrayIndex + i] = _leaves [i].Original;
		}
		/// <summary>返回遍历集合的枚举器，返回加入时的原始字符串</summary>
		/// <returns>路径枚举器</returns>
		public IEnumerator<string> GetEnumerator ()
		{
			CheckDisposed ();
			return EnumerateCore ();
		}
		private IEnumerator<string> EnumerateCore ()
		{
			for (int i = 0; i < _leaves.Count; i++) yield return _leaves [i].Original;
		}
		IEnumerator IEnumerable.GetEnumerator ()
		{
			return GetEnumerator ();
		}
		void ICollection.CopyTo (Array array, int index)
		{
			CheckDisposed ();
			if (array == null) throw new ArgumentNullException ("array");
			var strs = array as string [];
			if (strs != null)
			{
				CopyTo (strs, index);
				return;
			}
			for (int i = 0; i < _leaves.Count; i++) array.SetValue (_leaves [i].Original, index + i);
		}
		int IList.Add (object value)
		{
			if (!(value is string)) throw new ArgumentException ("值必须为字符串。", "value");
			Add ((string)value);
			return IndexOf ((string)value);
		}
		bool IList.Contains (object value)
		{
			return value is string && Contains ((string)value);
		}
		int IList.IndexOf (object value)
		{
			return value is string ? IndexOf ((string)value) : -1;
		}
		void IList.Insert (int index, object value)
		{
			if (!(value is string)) throw new ArgumentException ("值必须为字符串。", "value");
			Insert (index, (string)value);
		}
		void IList.Remove (object value)
		{
			if (value is string) Remove ((string)value);
		}
		/// <summary>返回 XML 架构，当前返回 null</summary>
		/// <returns>始终为 null</returns>
		public XmlSchema GetSchema ()
		{
			return null;
		}
		/// <summary>从 XML 读取集合内容</summary>
		/// <param name="reader">XML 读取器</param>
		public void ReadXml (XmlReader reader)
		{
			CheckDisposed ();
			if (reader == null) throw new ArgumentNullException ("reader");
			bool empty = reader.IsEmptyElement;
			reader.ReadStartElement ();
			if (empty) return;
			while (reader.NodeType != XmlNodeType.EndElement && !reader.EOF)
			{
				if (reader.NodeType == XmlNodeType.Element && reader.LocalName == "Path")
				{
					string value = reader.ReadElementContentAsString ();
					if (!string.IsNullOrEmpty (value)) Add (value);
				}
				else
				{
					reader.Skip ();
				}
			}
			reader.ReadEndElement ();
		}
		/// <summary>将集合内容写入 XML</summary>
		/// <param name="writer">XML 写入器</param>
		public void WriteXml (XmlWriter writer)
		{
			CheckDisposed ();
			if (writer == null) throw new ArgumentNullException ("writer");
			for (int i = 0; i < _leaves.Count; i++) writer.WriteElementString ("Path", _leaves [i].Original);
		}
		/// <summary>释放实例，清理所有事件订阅和内部数据</summary>
		public void Dispose ()
		{
			Dispose (true);
			GC.SuppressFinalize (this);
		}
		/// <summary>释放实例</summary>
		/// <param name="disposing">是否由 Dispose 调用</param>
		protected virtual void Dispose (bool disposing)
		{
			if (_disposed) return;
			if (disposing)
			{
				CollectionChanged = null;
				_leaves.Clear ();
				_root.Children = null;
			}
			_disposed = true;
		}
		/// <summary>检查实例是否已释放</summary>
		protected void CheckDisposed ()
		{
			if (_disposed) throw new ObjectDisposedException (GetType ().Name);
		}
		/// <summary>检查索引是否有效</summary>
		/// <param name="index">索引</param>
		protected void CheckIndex (int index)
		{
			if (index < 0 || index >= _leaves.Count) throw new ArgumentOutOfRangeException ("index");
		}
		/// <summary>检查插入索引是否有效</summary>
		/// <param name="index">索引</param>
		protected void CheckIndexForInsert (int index)
		{
			if (index < 0 || index > _leaves.Count) throw new ArgumentOutOfRangeException ("index");
		}
		/// <summary>获取指定索引处的原始路径字符串</summary>
		/// <param name="index">索引</param>
		/// <returns>原始路径字符串</returns>
		protected string GetOriginalAt (int index)
		{
			return _leaves [index].Original;
		}
		/// <summary>按原始字符串对叶子重排，并更新索引缓存</summary>
		/// <param name="direction">排序方向</param>
		protected void SortLeavesByOriginal (ListSortDirection direction)
		{
			_leaves.Sort ((a, b) => {
				int c = string.Compare (a.Original, b.Original, StringComparison.OrdinalIgnoreCase);
				return direction == ListSortDirection.Ascending ? c : -c;
			});
			for (int i = 0; i < _leaves.Count; i++) _leaves [i].LeafIndex = i;
		}
		/// <summary>在树中查找路径对应的节点（Windows 规则比较）</summary>
		/// <param name="path">路径</param>
		/// <returns>节点，未找到为 null</returns>
		private Node FindNode (string path)
		{
			if (string.IsNullOrEmpty (path)) return null;
			var segments = SplitWindowsPath (path);
			Node node = _root;
			for (int i = 0; i < segments.Length; i++)
			{
				if (node.Children == null) return null;
				Node child;
				if (!node.Children.TryGetValue (segments [i], out child)) return null;
				node = child;
			}
			return node;
		}
		/// <summary>清理不再使用的祖先节点</summary>
		/// <param name="node">起始节点</param>
		private void PruneNode (Node node)
		{
			while (node != _root && !node.IsLeaf)
			{
				if (node.Children != null && node.Children.Count > 0) break;
				var p = node.Parent;
				if (p.Children != null)
				{
					p.Children.Remove (node.Segment);
					if (p.Children.Count == 0) p.Children = null;
				}
				node = p;
			}
		}
		private static bool IsSep (char c)
		{
			return c == '\\' || c == '/';
		}
		private static bool IsDriveLetter (char c)
		{
			return (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z');
		}
		/// <summary>按 Windows 文件路径规则拆分路径为段；反斜杠与正斜杠均视为分隔符，空段被丢弃，UNC 服务器段以双反斜杠前缀标记，驱动器段保留为 "X:"</summary>
		/// <param name="path">路径字符串</param>
		/// <returns>路径段数组</returns>
		private static string [] SplitWindowsPath (string path)
		{
			if (string.IsNullOrEmpty (path)) return EmptySegments;
			int len = path.Length;
			var parts = new List<string> (8);
			int i = 0;
			bool unc = false;
			if (len >= 2 && IsSep (path [0]) && IsSep (path [1]))
			{
				unc = true;
				i = 2;
				while (i < len && IsSep (path [i])) i++;
			}
			else if (len >= 3 && IsDriveLetter (path [0]) && path [1] == ':' && IsSep (path [2]))
			{
				parts.Add (path.Substring (0, 2));
				i = 3;
			}
			else if (len == 2 && IsDriveLetter (path [0]) && path [1] == ':')
			{
				parts.Add (path.Substring (0, 2));
				return parts.ToArray ();
			}
			int start = i;
			if (unc)
			{
				int s = i;
				while (i < len && !IsSep (path [i])) i++;
				if (i > s) parts.Add ("\\\\" + path.Substring (s, i - s));
				start = i;
			}
			int segStart = start;
			for (; i <= len; i++)
			{
				if (i == len || IsSep (path [i]))
				{
					if (i > segStart) parts.Add (path.Substring (segStart, i - segStart));
					segStart = i + 1;
				}
			}
			return parts.Count == 0 ? EmptySegments : parts.ToArray ();
		}
	}
	/// <summary>有序的路径列表，按加入时原始字符串的 Windows 规则顺序进行排序与二分查找，支持 IBindingList 的全部排序能力</summary>
	[Serializable]
	[XmlRoot ("PathList")]
	[JsonConverter (typeof (PathListJsonConverter))]
	public class PathList: PathListBase, IBindingList
	{
		/// <summary>排序属性</summary>
		private PropertyDescriptor _sortProperty;
		/// <summary>排序方向</summary>
		private ListSortDirection _sortDirection = ListSortDirection.Ascending;
		/// <summary>是否已排序</summary>
		private bool _isSorted;
		/// <summary>列表结构或内容发生变更时触发</summary>
		public event ListChangedEventHandler ListChanged;
		/// <summary>初始化 <see cref="PathList"/> 实例</summary>
		public PathList ()
			: base ()
		{
		}
		/// <summary>使用指定路径集合初始化 <see cref="PathList"/> 实例</summary>
		/// <param name="paths">初始路径集合</param>
		public PathList (IEnumerable<string> paths)
			: base (paths)
		{
		}
		/// <summary>获取是否已排序</summary>
		public bool IsSorted { get { return _isSorted; } }
		/// <summary>获取是否支持变更通知</summary>
		public bool SupportsChangeNotification { get { return true; } }
		/// <summary>获取是否支持搜索</summary>
		public bool SupportsSearching { get { return true; } }
		/// <summary>获取是否支持排序</summary>
		public bool SupportsSorting { get { return true; } }
		/// <summary>获取是否允许编辑</summary>
		public bool AllowEdit { get { return true; } }
		/// <summary>获取是否允许新增</summary>
		public bool AllowNew { get { return false; } }
		/// <summary>获取是否允许移除</summary>
		public bool AllowRemove { get { return true; } }
		/// <summary>获取排序属性</summary>
		public PropertyDescriptor SortProperty { get { return _sortProperty; } }
		/// <summary>获取排序方向</summary>
		public ListSortDirection SortDirection { get { return _sortDirection; } }
		/// <summary>不支持通过 AddNew 创建新元素</summary>
		/// <returns>不返回</returns>
		public object AddNew ()
		{
			throw new NotSupportedException ("PathList 不支持通过 AddNew 创建新元素。");
		}
		/// <summary>排序索引注册，当前实现无操作</summary>
		/// <param name="property">属性描述符</param>
		public void AddIndex (PropertyDescriptor property)
		{
		}
		/// <summary>排序索引注销，当前实现无操作</summary>
		/// <param name="property">属性描述符</param>
		public void RemoveIndex (PropertyDescriptor property)
		{
		}
		/// <summary>按原始字符串对集合排序；已排序状态下后续插入会按二分查找定位以保持有序</summary>
		/// <param name="property">属性描述符，字符串元素仅支持按自身排序，参数仅记录</param>
		/// <param name="direction">排序方向</param>
		public void ApplySort (PropertyDescriptor property, ListSortDirection direction)
		{
			CheckDisposed ();
			_sortProperty = property;
			_sortDirection = direction;
			SortLeavesByOriginal (direction);
			_isSorted = true;
			RaiseListReset ();
		}
		/// <summary>在集合中查找指定键；已排序时按二分查找，未排序时线性查找，比较遵循 Windows 规则（大小写不敏感）</summary>
		/// <param name="property">属性描述符，字符串元素仅支持按自身查找，参数仅记录</param>
		/// <param name="key">查找键</param>
		/// <returns>匹配索引，未找到为 -1</returns>
		public int Find (PropertyDescriptor property, object key)
		{
			CheckDisposed ();
			if (key == null) return -1;
			string k = key as string ?? key.ToString ();
			if (!_isSorted)
			{
				for (int i = 0; i < Count; i++)
					if (string.Equals (GetOriginalAt (i), k, StringComparison.OrdinalIgnoreCase)) return i;
				return -1;
			}
			int lo = 0, hi = Count - 1;
			while (lo <= hi)
			{
				int mid = lo + ((hi - lo) >> 1);
				int c = string.Compare (GetOriginalAt (mid), k, StringComparison.OrdinalIgnoreCase);
				if (_sortDirection == ListSortDirection.Descending) c = -c;
				if (c == 0) return mid;
				if (c < 0) lo = mid + 1;
				else hi = mid - 1;
			}
			return -1;
		}
		/// <summary>移除排序状态</summary>
		public void RemoveSort ()
		{
			CheckDisposed ();
			_sortProperty = null;
			_sortDirection = ListSortDirection.Ascending;
			_isSorted = false;
			RaiseListReset ();
		}
		/// <summary>已排序状态下插入时按二分查找定位以保持有序，否则按指定索引插入</summary>
		/// <param name="index">插入位置</param>
		/// <param name="item">要插入的路径</param>
		public override void Insert (int index, string item)
		{
			if (_isSorted && !string.IsNullOrEmpty (item))
			{
				int pos = FindInsertPosition (item);
				base.Insert (pos, item);
			}
			else
			{
				base.Insert (index, item);
			}
		}
		/// <summary>触发添加事件</summary>
		/// <param name="item">加入的原始路径</param>
		/// <param name="index">实际插入位置</param>
		protected override void OnAdded (string item, int index)
		{
			base.OnAdded (item, index);
			var handler = ListChanged;
			if (handler != null) handler (this, new ListChangedEventArgs (ListChangedType.ItemAdded, index));
		}
		/// <summary>触发移除事件</summary>
		/// <param name="item">被移除的原始路径</param>
		/// <param name="index">被移除的位置</param>
		protected override void OnRemoved (string item, int index)
		{
			base.OnRemoved (item, index);
			var handler = ListChanged;
			if (handler != null) handler (this, new ListChangedEventArgs (ListChangedType.ItemDeleted, index));
		}
		/// <summary>触发清空事件</summary>
		protected override void OnCleared ()
		{
			base.OnCleared ();
			RaiseListReset ();
		}
		/// <summary>释放实例，清理 ListChanged 事件订阅</summary>
		/// <param name="disposing">是否由 Dispose 调用</param>
		protected override void Dispose (bool disposing)
		{
			if (disposing) ListChanged = null;
			base.Dispose (disposing);
		}
		/// <summary>触发 ListChanged 重置事件</summary>
		private void RaiseListReset ()
		{
			var handler = ListChanged;
			if (handler != null) handler (this, new ListChangedEventArgs (ListChangedType.Reset, -1));
		}
		/// <summary>在已排序视图中按二分查找确定插入位置</summary>
		/// <param name="item">要插入的原始路径</param>
		/// <returns>插入位置</returns>
		private int FindInsertPosition (string item)
		{
			int lo = 0, hi = Count - 1;
			while (lo <= hi)
			{
				int mid = lo + ((hi - lo) >> 1);
				int c = string.Compare (GetOriginalAt (mid), item, StringComparison.OrdinalIgnoreCase);
				if (_sortDirection == ListSortDirection.Descending) c = -c;
				if (c < 0) lo = mid + 1;
				else hi = mid - 1;
			}
			return lo;
		}
	}
	/// <summary>无序的路径列表，仅按加入顺序保存与遍历，不提供 IBindingList 排序能力；仍按 Windows 规则去重并保留首次加入时的原始字符串</summary>
	[Serializable]
	[XmlRoot ("UnorderedPathList")]
	[JsonConverter (typeof (PathListJsonConverter))]
	public class UnorderedPathList: PathListBase
	{
		/// <summary>初始化 <see cref="UnorderedPathList"/> 实例</summary>
		public UnorderedPathList ()
			: base ()
		{
		}
		/// <summary>使用指定路径集合初始化 <see cref="UnorderedPathList"/> 实例</summary>
		/// <param name="paths">初始路径集合</param>
		public UnorderedPathList (IEnumerable<string> paths)
			: base (paths)
		{
		}
	}
	/// <summary>为 <see cref="PathListBase"/> 及其子类提供 Newtonsoft.Json 序列化支持，采用字符串数组形式，保留原始路径字符串</summary>
	public sealed class PathListJsonConverter: JsonConverter
	{
		/// <summary>判断转换器是否处理指定类型</summary>
		/// <param name="objectType">目标类型</param>
		/// <returns>若为 <see cref="PathListBase"/> 或其子类则为 true</returns>
		public override bool CanConvert (Type objectType)
		{
			return typeof (PathListBase).IsAssignableFrom (objectType);
		}
		/// <summary>将路径列表写为 JSON 字符串数组</summary>
		/// <param name="writer">JSON 写入器</param>
		/// <param name="value">源对象</param>
		/// <param name="serializer">序列化器</param>
		public override void WriteJson (JsonWriter writer, object value, JsonSerializer serializer)
		{
			var list = (PathListBase)value;
			writer.WriteStartArray ();
			for (int i = 0; i < list.Count; i++) writer.WriteValue (list [i]);
			writer.WriteEndArray ();
		}
		/// <summary>从 JSON 字符串数组读取路径列表；若目标类型为抽象基类则创建 <see cref="PathList"/> 实例</summary>
		/// <param name="reader">JSON 读取器</param>
		/// <param name="objectType">目标类型</param>
		/// <param name="existingValue">现有实例</param>
		/// <param name="serializer">序列化器</param>
		/// <returns>读取到的路径列表实例</returns>
		public override object ReadJson (JsonReader reader, Type objectType, object existingValue, JsonSerializer serializer)
		{
			if (reader.TokenType == JsonToken.Null) return null;
			if (reader.TokenType != JsonToken.StartArray) throw new JsonSerializationException ("路径列表期望 JSON 数组。");
			PathListBase list = existingValue as PathListBase;
			if (list == null)
			{
				if (objectType == typeof (PathListBase) || objectType.IsAbstract) list = new PathList ();
				else list = (PathListBase)Activator.CreateInstance (objectType);
			}
			else
			{
				list.Clear ();
			}
			while (reader.Read ())
			{
				if (reader.TokenType == JsonToken.EndArray) break;
				if (reader.TokenType == JsonToken.String)
				{
					string s = (string)reader.Value;
					if (!string.IsNullOrEmpty (s)) list.Add (s);
				}
				else if (reader.TokenType != JsonToken.Null)
				{
					reader.Skip ();
				}
			}
			return list;
		}
	}
}
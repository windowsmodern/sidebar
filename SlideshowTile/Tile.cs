using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Controls;
using Sidebar;

namespace WindowsModern.SlideshowTile
{
	public class Tile: TileBase
	{
		public static Config TileOptions { get; private set; }
		public static Tile TileInstance { get; private set; }
		private TileBaseEventRouter router = null;
		public static ILocaleResources StringResources => TileInstance?.Region?.StringResources;
		private static readonly ImagePathCollection _imageFiles = new ImagePathCollection ();
		public static ImagePathCollection ImageFiles => _imageFiles;
		private TilePanel tilePanel = null;
		private bool _isRefreshing = false;
		private readonly object _refreshLock = new object ();
		private CancellationTokenSource _refreshCts = null;
		private Timer _debounceTimer = null;
		private readonly List<FileSystemWatcher> _watchers = new List<FileSystemWatcher> ();
		private readonly object _watcherLock = new object ();
		private volatile bool _isDestroyed = false;
		private const int DEBOUNCE_DELAY_MS = 500;
		private static readonly HashSet<string> SupportedExtensions = new HashSet<string> (StringComparer.OrdinalIgnoreCase)
		{
			".bmp", ".jpg", ".jpe", ".jpeg", ".png", ".wdp", ".tiff"
		};
		public override void OnInitialize ()
		{
			TileInstance = this;
			Region?.StringResources?.CleanRedundantValues ();
			UserRegion?.StringResources?.CleanRedundantValues ();
			TileOptions = new Config (Config);
			tilePanel = new TilePanel ();
			var panel = TileUI as Panel;
			panel.Children.Add (tilePanel);
			TileOptions.PropertyChanged += TileOptions_PropertyChanged;
			TileOptions.PictureSource.CollectionChanged += PictureSource_CollectionChanged;
			RefreshImageList ();
			router = new TileRouter (this, tilePanel);
		}
		private void TileOptions_PropertyChanged (object sender, PropertyChangedEventArgs e)
		{
			switch (e.PropertyName)
			{
				case nameof (TileOptions.IncludeSubFolder):
				case nameof (TileOptions.PictureSource):
					DebounceRefreshImageList ();
					break;
			}
		}
		private void PictureSource_CollectionChanged (object sender, NotifyCollectionChangedEventArgs e)
		{
			DebounceRefreshImageList ();
		}
		private void DebounceRefreshImageList ()
		{
			if (_isDestroyed) return;
			lock (_refreshLock)
			{
				if (_debounceTimer != null)
				{
					_debounceTimer.Dispose ();
					_debounceTimer = null;
				}

				_debounceTimer = new Timer (
					_ => RefreshImageList (),
					null,
					DEBOUNCE_DELAY_MS,
					Timeout.Infinite
				);
			}
		}
		private void RefreshImageList ()
		{
			if (_isDestroyed) return;
			RebuildWatchers ();

			CancellationToken cancellationToken;

			lock (_refreshLock)
			{
				if (_isRefreshing)
				{
					_refreshCts?.Cancel ();
					_refreshCts?.Dispose ();
				}

				_isRefreshing = true;
				_refreshCts = new CancellationTokenSource ();
				cancellationToken = _refreshCts.Token;
			}

			System.Threading.ThreadPool.QueueUserWorkItem (_ => {
				try
				{
					if (cancellationToken.IsCancellationRequested) return;

					// 使用 HashSet 替代 List，自动去重，避免多次 Distinct() 调用
					var imageSet = new HashSet<string> (StringComparer.OrdinalIgnoreCase);
					var folders = TileOptions.PictureSource.Distinct ().ToList ();
					bool includeSub = TileOptions.IncludeSubFolder;

					foreach (var folder in folders)
					{
						if (cancellationToken.IsCancellationRequested) return;
						if (!Directory.Exists (folder)) continue;
						CollectImages (folder, imageSet, includeSub, cancellationToken);
					}

					if (cancellationToken.IsCancellationRequested) return;

					// UI线程更新：先排序后批量更新
					System.Windows.Application.Current?.Dispatcher.Invoke (new Action (() => {
						if (_isDestroyed || cancellationToken.IsCancellationRequested) return;

						var orderedList = imageSet.OrderBy (x => x).ToList ();

						// 差异化更新：只插入新增、删除消失的项
						ApplyImageListDiff (orderedList);
					}));
				}
				catch (OperationCanceledException) { }
				catch (Exception ex)
				{
					System.Diagnostics.Debug.WriteLine ($"RefreshImageList error: {ex.Message}");
				}
				finally
				{
					lock (_refreshLock)
					{
						_isRefreshing = false;
						_refreshCts?.Dispose ();
						_refreshCts = null;
					}
				}
			});
		}
		private void CollectImages (string directory, HashSet<string> output, bool includeSubdirectories, CancellationToken cancellationToken)
		{
			try
			{
				// 改进：一次遍历，使用文件过滤而非多次扩展名查询
				var files = Directory.GetFiles (directory);
				foreach (var file in files)
				{
					if (cancellationToken.IsCancellationRequested) return;

					// 检查扩展名是否支持
					var ext = Path.GetExtension (file);
					if (SupportedExtensions.Contains (ext))
					{
						output.Add (file);  // HashSet 自动处理重复
					}
				}

				if (includeSubdirectories)
				{
					var subDirs = Directory.GetDirectories (directory);
					foreach (var subDir in subDirs)
					{
						if (cancellationToken.IsCancellationRequested) return;
						CollectImages (subDir, output, true, cancellationToken);
					}
				}
			}
			catch (UnauthorizedAccessException) { }
			catch (PathTooLongException) { }
		}
		private static bool IsImageFile (string path)
		{
			if (string.IsNullOrEmpty (path)) return false;
			return SupportedExtensions.Contains (Path.GetExtension (path));
		}

		/// <summary>把全量扫描结果合并进现有列表，保持排序且只做最小增删。</summary>
		private void ApplyImageListDiff (List<string> ordered)
		{
			var newSet = new HashSet<string> (ordered, StringComparer.OrdinalIgnoreCase);
			for (int i = _imageFiles.Count - 1; i >= 0; i--)
			{
				if (!newSet.Contains (_imageFiles [i]))
					_imageFiles.RemoveAt (i);
			}

			var existing = new HashSet<string> (_imageFiles, StringComparer.OrdinalIgnoreCase);
			foreach (var path in ordered)
			{
				if (existing.Contains (path)) continue;
				int index = 0;
				while (index < _imageFiles.Count &&
					string.Compare (_imageFiles [index], path, StringComparison.Ordinal) < 0)
					index++;
				_imageFiles.Insert (index, path);
				existing.Add (path);
			}
		}

		private void RebuildWatchers ()
		{
			lock (_watcherLock)
			{
				foreach (var watcher in _watchers)
				{
					try { watcher.EnableRaisingEvents = false; watcher.Dispose (); } catch { }
				}
				_watchers.Clear ();
			}

			if (TileOptions == null) return;

			bool includeSub = TileOptions.IncludeSubFolder;
			var folders = TileOptions.PictureSource
				.Distinct (StringComparer.OrdinalIgnoreCase)
				.Where (Directory.Exists)
				.ToList ();

			lock (_watcherLock)
			{
				foreach (var folder in folders)
				{
					try
					{
						var watcher = new FileSystemWatcher (folder) {
							// "*.*" 会过滤掉没有点的名字（包括目录），目录重命名/删除就收不到；
							// 用 "*" 接收所有名字，具体扩展名由 IsImageFile 过滤
							Filter = "*",
							IncludeSubdirectories = includeSub,
							NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName
						};
						watcher.Created += (s, e) => DispatchAdd (e.FullPath);
						watcher.Deleted += (s, e) => DispatchRemove (e.FullPath);
						watcher.Renamed += (s, e) => DispatchRename (e.OldFullPath, e.FullPath);
						watcher.Error += (s, e) => DebounceRefreshImageList ();
						watcher.EnableRaisingEvents = true;
						_watchers.Add (watcher);
					}
					catch { }
				}
			}
		}

		private void DispatchAdd (string path)
		{
			if (_isDestroyed || !IsImageFile (path)) return;
			// 等文件写完再解码
			ThreadPool.QueueUserWorkItem (_ =>
			{
				Thread.Sleep (300);
				System.Windows.Application.Current?.Dispatcher.BeginInvoke (new Action (() => AddImagePath (path)));
			});
		}

		private void DispatchRemove (string path)
		{
			if (_isDestroyed || !IsImageFile (path)) return;
			System.Windows.Application.Current?.Dispatcher.BeginInvoke (new Action (() => RemoveImagePath (path)));
		}

		private void DispatchRename (string oldPath, string newPath)
		{
			if (_isDestroyed) return;
			// 目录重命名会影响整个子树，直接全量校正
			if (!IsImageFile (oldPath) && !IsImageFile (newPath))
			{
				DebounceRefreshImageList ();
				return;
			}

			System.Windows.Application.Current?.Dispatcher.BeginInvoke (new Action (() =>
			{
				RemoveImagePath (oldPath);
				AddImagePath (newPath);
			}));
		}

		private void AddImagePath (string path)
		{
			if (_isDestroyed || !IsImageFile (path) || !File.Exists (path)) return;

			_imageFiles.TryAddSorted (path);
		}

		private void RemoveImagePath (string path)
		{
			if (_isDestroyed) return;
			_imageFiles.Remove (path);
		}

		public override void OnDestroy ()
		{
			_isDestroyed = true;

			lock (_refreshLock)
			{
				_debounceTimer?.Dispose ();
				_debounceTimer = null;
				_refreshCts?.Cancel ();
				_refreshCts?.Dispose ();
				_refreshCts = null;
			}

			lock (_watcherLock)
			{
				foreach (var watcher in _watchers)
				{
					try { watcher.EnableRaisingEvents = false; watcher.Dispose (); } catch { }
				}
				_watchers.Clear ();
			}

			router?.Dispose ();
			router = null;
			if (tilePanel != null)
			{
				(tilePanel.Parent as Panel)?.Children?.Clear ();
				tilePanel?.Dispose ();
				tilePanel = null;
			}

			// 静态集合会跨磁贴实例存活，必须清空并释放缓冲区
			_imageFiles.Clear ();
			if (TileOptions != null)
			{
				TileOptions.PropertyChanged -= TileOptions_PropertyChanged;
				TileOptions.PictureSource.CollectionChanged -= PictureSource_CollectionChanged;
				TileOptions.Dispose ();
				TileOptions = null;
			}
			TileInstance = null;
		}
		class TileRouter: TileBaseEventRouter
		{
			protected TilePanel TileContent = null;
			public TileRouter (TileBase tileBase, TilePanel tp) : base (tileBase)
			{
				TileContent = tp;
			}
			ConfigPanel confPanel = null;
			public override void PropertiesForm_Init (object sender, PropertiesAboutEventArgs e)
			{
				confPanel = new ConfigPanel ();
				e.ClientArea.Children.Add (confPanel);
				e.Window.SizeToContent = System.Windows.SizeToContent.WidthAndHeight;
			}
			public override void PropertiesForm_ClickOK (object sender, PropertiesAboutEventArgs e)
			{
				confPanel?.OnClickOK ();
			}
			public override void PropertiesForm_Closed (object sender, EventArgs e)
			{
				(confPanel?.Parent as Panel)?.Children?.Clear ();
				confPanel = null;
			}
			public override void FlyoutForm_Init (object sender, FlyoutAboutEventArgs e)
			{
				TileContent?.OnFlyoutInit (e);
			}
			public override void FlyoutForm_Closed (object sender, EventArgs e)
			{
				TileContent?.OnFlyoutClosed ();
			}
			public override void Router_WillDestroy ()
			{
				TileContent = null;
			}
		}
	}
}
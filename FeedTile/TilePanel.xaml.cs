using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Sidebar;
using WpfAnimatedGif;

namespace WindowsModern.FeedTile
{
	public partial class TilePanel: UserControl
	{
		private DispatcherTimer _timer;
		private int _currentStartIndex = 0;
		private int _itemsPerPage = 4;
		private bool _isAnimating = false;
		private bool _isLoad = false;
		private bool _dataChanged = false;
		private bool _fadeOutDone = false;
		private bool _fadeInDone = false;
		private bool _isFirstDataReceived = false;
		private DispatcherTimer _loadingTimeoutTimer;
		private bool _isTransitioning = false;
		private Panel _visiblePage;
		private bool _pendingRefresh;
		private DispatcherTimer _resizeDebounceTimer;

		public TilePanel ()
		{
			InitializeComponent ();
			var image = new BitmapImage ();
			image.BeginInit ();
			image.UriSource = new Uri (System.IO.Path.Combine (Tile.TileFolder.FolderPath, "Images\\Ring.gif"));
			image.EndInit ();
			ImageBehavior.SetAnimatedSource (LoadingImage, image);
			LoadingText.Text = Tile.TileFolder.StringResources.SuitableResource ("TILE_LOADING", "Loading...");
			NoItemsText.Text = Tile.TileFolder.StringResources.SuitableResource ("TILE_NOITEMS", "There's no items.");

			MouseEnter += (s, e) => StopTimer ();
			MouseLeave += (s, e) => StartTimer ();
		}

		private void UserControl_Loaded (object sender, RoutedEventArgs e)
		{
			_isLoad = true;

			// 初始状态：显示 Loading，隐藏内容容器和 NoItems
			LoadingPanel.Visibility = Visibility.Visible;
			LoadingPanel.Opacity = 1;
			NoItemsPanel.Visibility = Visibility.Collapsed;
			NoItemsPanel.Opacity = 1;
			FeedItemsContainerFront.Visibility = Visibility.Collapsed;
			FeedItemsContainerBehind.Visibility = Visibility.Collapsed;
			FeedItemsContainerFront.Opacity = 1;
			FeedItemsContainerBehind.Opacity = 0;

			Panel.SetZIndex (FeedItemsContainerFront, 1);
			Panel.SetZIndex (FeedItemsContainerBehind, 0);
			_visiblePage = FeedItemsContainerFront;

			Tile.AllItems.CollectionChanged += AllItems_CollectionChanged;
			Tile.Options.TileConfig.PropertyChanged += TileConfig_PropertyChanged;
			Tile.Options.PropertyChanged += Options_PropertyChanged;

			_loadingTimeoutTimer = new DispatcherTimer ();
			_loadingTimeoutTimer.Interval = TimeSpan.FromSeconds (30);
			_loadingTimeoutTimer.Tick += LoadingTimeoutTimer_Tick;
			_loadingTimeoutTimer.Start ();


			DependencyPropertyDescriptor.FromProperty (UIElement.OpacityProperty, typeof (UIElement))
				.AddValueChanged (FeedItemsContainerFront, OnOpacityChanged);
			DependencyPropertyDescriptor.FromProperty (UIElement.OpacityProperty, typeof (UIElement))
				.AddValueChanged (FeedItemsContainerBehind, OnOpacityChanged);
			DependencyPropertyDescriptor.FromProperty (UIElement.OpacityProperty, typeof (UIElement))
				.AddValueChanged (LoadingPanel, OnOpacityChanged);
			DependencyPropertyDescriptor.FromProperty (UIElement.OpacityProperty, typeof (UIElement))
				.AddValueChanged (NoItemsPanel, OnOpacityChanged);

			ApplyAutoSizeItemsPerPage ();
			StartTimer ();


			if (Tile.Options.TileConfig.AutoSize)
			{
				UpdateLayout ();
				Tile.SidebarFeatures.Request (new SidebarRequest (Tile.TileInstance) {
					RequestName = "ResizeIgnoreAutoSize",
					RequestDatas = Tile.Options.AutoSizeTile ? double.NaN : (Tile.TileInstance?.Application?.VisualElements?.Tile?.DefaultHeight ?? 97.0)
				});
			}
			RefreshDisplay (false);
		}

		private void LoadingTimeoutTimer_Tick (object sender, EventArgs e)
		{
			_loadingTimeoutTimer?.Stop ();
			if (!_isFirstDataReceived && (Tile.AllItems == null || Tile.AllItems.Count == 0))
			{
				LoadingPanel.Visibility = Visibility.Collapsed;
				NoItemsPanel.Visibility = Visibility.Visible;
			}
		}

		private void UpdateVisibility ()
		{
			if (!_isLoad || _isTransitioning) return;

			bool hasItems = (Tile.AllItems != null && Tile.AllItems.Count > 0);
			Panel targetStatePanel = null;
			bool showContent = false;

			if (hasItems)
			{
				showContent = true;
				targetStatePanel = null;
			}
			else
			{
				targetStatePanel = !_isFirstDataReceived ? LoadingPanel : NoItemsPanel;
				showContent = false;
			}

			Panel currentStatePanel = null;
			if (LoadingPanel.Visibility == Visibility.Visible && LoadingPanel.Opacity > 0)
				currentStatePanel = LoadingPanel;
			else if (NoItemsPanel.Visibility == Visibility.Visible && NoItemsPanel.Opacity > 0)
				currentStatePanel = NoItemsPanel;

			if (showContent)
			{
				// 只有第一次从 Loading/NoItems 切到内容时才淡入；
				// 内容已经可见时重复调用会把 Opacity 从 0 再拉一遍，造成持续闪烁
				if (FeedItemsContainerFront.Visibility != Visibility.Visible)
				{
					FeedItemsContainerFront.Visibility = Visibility.Visible;
					FeedItemsContainerBehind.Visibility = Visibility.Visible;
					FeedItemsContainerFront.Opacity = 0;
					FeedItemsContainerBehind.Opacity = 0;
					AnimateToContent (currentStatePanel);
				}
			}
			else
			{
				if (targetStatePanel != null)
				{
					if (currentStatePanel != null && currentStatePanel != targetStatePanel)
					{
						AnimateStatePanelSwitch (currentStatePanel, targetStatePanel);
					}
					else if (currentStatePanel == null && (FeedItemsContainerFront.Visibility == Visibility.Visible && FeedItemsContainerFront.Opacity > 0))
					{
						AnimateContentToStatePanel (targetStatePanel);
					}
					else if (currentStatePanel == null && targetStatePanel != null)
					{
						targetStatePanel.Visibility = Visibility.Visible;
						targetStatePanel.Opacity = 1;
						_loadingTimeoutTimer?.Stop ();
					}
				}
			}
		}

		private void AnimateToContent (Panel statePanelToFadeOut)
		{
			_isTransitioning = true;
			var storyboard = new Storyboard ();

			if (statePanelToFadeOut != null && statePanelToFadeOut.Visibility == Visibility.Visible)
			{
				var fadeOutState = new DoubleAnimation (1, 0, new Duration (TimeSpan.FromSeconds (0.3)));
				Storyboard.SetTarget (fadeOutState, statePanelToFadeOut);
				Storyboard.SetTargetProperty (fadeOutState, new PropertyPath (UIElement.OpacityProperty));
				storyboard.Children.Add (fadeOutState);
			}

			var fadeInContentFront = new DoubleAnimation (0, 1, new Duration (TimeSpan.FromSeconds (0.3)));
			Storyboard.SetTarget (fadeInContentFront, FeedItemsContainerFront);
			Storyboard.SetTargetProperty (fadeInContentFront, new PropertyPath (UIElement.OpacityProperty));
			storyboard.Children.Add (fadeInContentFront);

			var fadeInContentBehind = new DoubleAnimation (0, 0, new Duration (TimeSpan.FromSeconds (0.3)));
			Storyboard.SetTarget (fadeInContentBehind, FeedItemsContainerBehind);
			Storyboard.SetTargetProperty (fadeInContentBehind, new PropertyPath (UIElement.OpacityProperty));
			storyboard.Children.Add (fadeInContentBehind);

			storyboard.Completed += (s, e) => {
				if (statePanelToFadeOut != null)
					statePanelToFadeOut.Visibility = Visibility.Collapsed;
				FeedItemsContainerFront.Visibility = Visibility.Visible;
				FeedItemsContainerBehind.Visibility = Visibility.Visible;
				FeedItemsContainerFront.Opacity = 1;
				FeedItemsContainerBehind.Opacity = 0;
				_isTransitioning = false;
				_loadingTimeoutTimer?.Stop ();
			};
			storyboard.Begin ();
		}

		private void AnimateStatePanelSwitch (Panel from, Panel to)
		{
			_isTransitioning = true;
			var storyboard = new Storyboard ();

			var fadeOut = new DoubleAnimation (1, 0, new Duration (TimeSpan.FromSeconds (0.3)));
			Storyboard.SetTarget (fadeOut, from);
			Storyboard.SetTargetProperty (fadeOut, new PropertyPath (UIElement.OpacityProperty));
			storyboard.Children.Add (fadeOut);

			to.Visibility = Visibility.Visible;
			to.Opacity = 0;
			var fadeIn = new DoubleAnimation (0, 1, new Duration (TimeSpan.FromSeconds (0.3)));
			Storyboard.SetTarget (fadeIn, to);
			Storyboard.SetTargetProperty (fadeIn, new PropertyPath (UIElement.OpacityProperty));
			storyboard.Children.Add (fadeIn);

			storyboard.Completed += (s, e) => {
				from.Visibility = Visibility.Collapsed;
				from.Opacity = 1;
				_isTransitioning = false;
				if (to == LoadingPanel) _loadingTimeoutTimer?.Start ();
				else _loadingTimeoutTimer?.Stop ();
			};
			storyboard.Begin ();
		}

		private void AnimateContentToStatePanel (Panel targetStatePanel)
		{
			_isTransitioning = true;
			var storyboard = new Storyboard ();

			var fadeOutFront = new DoubleAnimation (1, 0, new Duration (TimeSpan.FromSeconds (0.3)));
			Storyboard.SetTarget (fadeOutFront, FeedItemsContainerFront);
			Storyboard.SetTargetProperty (fadeOutFront, new PropertyPath (UIElement.OpacityProperty));
			storyboard.Children.Add (fadeOutFront);

			var fadeOutBehind = new DoubleAnimation (0, 0, new Duration (TimeSpan.FromSeconds (0.3)));
			Storyboard.SetTarget (fadeOutBehind, FeedItemsContainerBehind);
			Storyboard.SetTargetProperty (fadeOutBehind, new PropertyPath (UIElement.OpacityProperty));
			storyboard.Children.Add (fadeOutBehind);

			targetStatePanel.Visibility = Visibility.Visible;
			targetStatePanel.Opacity = 0;
			var fadeIn = new DoubleAnimation (0, 1, new Duration (TimeSpan.FromSeconds (0.3)));
			Storyboard.SetTarget (fadeIn, targetStatePanel);
			Storyboard.SetTargetProperty (fadeIn, new PropertyPath (UIElement.OpacityProperty));
			storyboard.Children.Add (fadeIn);

			storyboard.Completed += (s, e) => {
				FeedItemsContainerFront.Visibility = Visibility.Collapsed;
				FeedItemsContainerBehind.Visibility = Visibility.Collapsed;
				FeedItemsContainerFront.Opacity = 1;
				FeedItemsContainerBehind.Opacity = 0;
				_isTransitioning = false;
				if (targetStatePanel == LoadingPanel) _loadingTimeoutTimer?.Start ();
				else _loadingTimeoutTimer?.Stop ();
			};
			storyboard.Begin ();
		}

		private void Options_PropertyChanged (object sender, PropertyChangedEventArgs e)
		{
			// 使用 Dispatcher.BeginInvoke 异步执行，确保在 UI 线程上运行
			Dispatcher.BeginInvoke (new Action (() =>
			{
				switch (e.PropertyName)
				{
					case nameof (Tile.Options.AutoSizeTile):
						ApplyAutoSizeItemsPerPage ();
						UpdateLayout ();
						if (Tile.Options.TileConfig.AutoSize)
						{
							Tile.SidebarFeatures.Request (new SidebarRequest (Tile.TileInstance) {
								RequestName = "ResizeIgnoreAutoSize",
								RequestDatas = Tile.Options.AutoSizeTile ? double.NaN : (Tile.TileInstance?.Application?.VisualElements?.Tile?.DefaultHeight ?? 97.0)
							});
						}
						break;
					case nameof (Tile.Options.ShowItemsCountWhenAutoSize):
						UpdateLayout ();
						if (Tile.Options.TileConfig.AutoSize && Tile.Options.AutoSizeTile)
						{
							Tile.SidebarFeatures.Request (new SidebarRequest (Tile.TileInstance) {
								RequestName = "ResizeIgnoreAutoSize",
								RequestDatas = Tile.Options.AutoSizeTile ? double.NaN : (Tile.TileInstance?.Application?.VisualElements?.Tile?.DefaultHeight ?? 97.0)
							});
						}
						ApplyAutoSizeItemsPerPage ();
						break;
				}
			}));
		}

		private void OnOpacityChanged (object sender, EventArgs e)
		{
			var panel = sender as Panel;
			if (panel == null) return;
			if (panel.Opacity <= 0)
				panel.Visibility = Visibility.Collapsed;
			else
				panel.Visibility = Visibility.Visible;
		}

		private void TileConfig_PropertyChanged (object sender, System.ComponentModel.PropertyChangedEventArgs e)
		{
			if (e.PropertyName == nameof (Tile.Options.TileConfig.AutoSize))
			{
				ApplyAutoSizeItemsPerPage ();
				UpdateLayout ();
				if (Tile.Options.TileConfig.AutoSize)
				{
					Tile.SidebarFeatures.Request (new SidebarRequest (Tile.TileInstance) {
						RequestName = "ResizeIgnoreAutoSize",
						RequestDatas = Tile.Options.AutoSizeTile ? double.NaN : (Tile.TileInstance?.Application?.VisualElements?.Tile?.DefaultHeight ?? 97.0)
					});
				}
			}
		}

		private void UserControl_Unloaded (object sender, RoutedEventArgs e)
		{
			_isLoad = false;
			StopTimer ();
			Tile.AllItems.CollectionChanged -= AllItems_CollectionChanged;
			_loadingTimeoutTimer?.Stop ();
			var descriptor = DependencyPropertyDescriptor.FromProperty (UIElement.OpacityProperty, typeof (UIElement));
			descriptor.RemoveValueChanged (FeedItemsContainerFront, OnOpacityChanged);
			descriptor.RemoveValueChanged (FeedItemsContainerBehind, OnOpacityChanged);
			descriptor.RemoveValueChanged (LoadingPanel, OnOpacityChanged);
			descriptor.RemoveValueChanged (NoItemsPanel, OnOpacityChanged);
		}

		private Panel GetVisibleContainer ()
		{
			return _visiblePage ?? FeedItemsContainerFront;
		}

		private Panel GetHiddenContainer ()
		{
			return ReferenceEquals (GetVisibleContainer (), FeedItemsContainerFront)
				? FeedItemsContainerBehind
				: FeedItemsContainerFront;
		}

		private void StartTimer ()
		{
			if (_timer == null)
			{
				_timer = new DispatcherTimer ();
				_timer.Interval = TimeSpan.FromSeconds (10);
				_timer.Tick += OnTimerTick;
			}
			_timer.Start ();
		}

		private void StopTimer ()
		{
			if (_timer != null)
				_timer.Stop ();
		}
		private int count = 0;
		private void OnTimerTick (object sender, EventArgs e)
		{
			if (_isAnimating) return;
			GoToNextPage ();
			if (++count >= 10)
			{
				count = 0;
				Utilities.ReleaseLargeResourcesAsync ();
			}
		}

		private void GoToNextPage ()
		{
			if (Tile.AllItems == null) return;
			int total = Math.Min (Tile.AllItems.Count, Tile.AllItems.DisplayCount);
			if (total <= _itemsPerPage) return;

			if (_dataChanged)
				_dataChanged = false;

			ClampStartIndex ();
			_currentStartIndex = (_currentStartIndex + _itemsPerPage) % total;
			PrepareNextPageAndAnimate ();
		}

		private void GoToPrevPage ()
		{
			if (Tile.AllItems == null) return;
			int total = Math.Min (Tile.AllItems.Count, Tile.AllItems.DisplayCount);
			if (total <= _itemsPerPage) return;

			if (_dataChanged)
				_dataChanged = false;

			_currentStartIndex = (_currentStartIndex - _itemsPerPage + total) % total;
			PrepareNextPageAndAnimate ();
		}

		private void PrepareNextPageAndAnimate ()
		{
			if (!(Tile.Options.TileConfig.AutoSize && Tile.Options.AutoSizeTile))
				_itemsPerPage = ComputeVisibleItemCount ();
			ClampStartIndex ();

			var items = BuildDisplayItems (_currentStartIndex);
			var hidden = GetHiddenContainer ();
			PopulateContainer (hidden, items);
			StartSwitchAnimation ();
		}

		private void StartSwitchAnimation ()
		{
			if (_isAnimating) return;
			_isAnimating = true;

			var oldPage = GetVisibleContainer ();
			var newPage = GetHiddenContainer ();

			oldPage.Visibility = Visibility.Visible;
			newPage.Visibility = Visibility.Visible;
			oldPage.Opacity = 1;
			newPage.Opacity = 0;
			Panel.SetZIndex (newPage, 1);
			Panel.SetZIndex (oldPage, 0);

			var fadeOut = new DoubleAnimation (1, 0, new Duration (TimeSpan.FromMilliseconds (500)));
			var fadeIn = new DoubleAnimation (0, 1, new Duration (TimeSpan.FromMilliseconds (500)));

			fadeOut.Completed += (s, e) =>
			{
				oldPage.BeginAnimation (UIElement.OpacityProperty, null);
				oldPage.Opacity = 0;
				oldPage.Visibility = Visibility.Collapsed;
				oldPage.Children.Clear ();
			};

			fadeIn.Completed += (s, e) =>
			{
				newPage.BeginAnimation (UIElement.OpacityProperty, null);
				newPage.Opacity = 1;
				newPage.Visibility = Visibility.Visible;
				_visiblePage = newPage;
				Panel.SetZIndex (newPage, 1);
				Panel.SetZIndex (oldPage, 0);
				_isAnimating = false;

				if (_pendingRefresh)
				{
					_pendingRefresh = false;
					RefreshDisplay (false);
				}
			};

			oldPage.BeginAnimation (UIElement.OpacityProperty, fadeOut);
			newPage.BeginAnimation (UIElement.OpacityProperty, fadeIn);
		}

		private void OnFadeOutCompleted (object sender, EventArgs e) { _fadeOutDone = true; CheckAnimationsComplete (); }
		private void OnFadeInCompleted (object sender, EventArgs e) { _fadeInDone = true; CheckAnimationsComplete (); }

		private void CheckAnimationsComplete ()
		{
			if (!_fadeInDone || !_fadeOutDone)
				return;

			var oldVisible = GetVisibleContainer ();
			var newVisible = GetHiddenContainer ();

			oldVisible.Opacity = 0;
			newVisible.Opacity = 1;
			Panel.SetZIndex (newVisible, 1);
			Panel.SetZIndex (oldVisible, 0);

			_isAnimating = false;
		}

		private void PopulateContainer (Panel container, List<FeedItemData> items)
		{
			container.Children.Clear ();
			if (items != null)
			{
				foreach (var item in items)
				{
					if (item == null) continue;
					var feedItem = new TileFeedItem ();
					feedItem.SetItemValue (item);
					container.Children.Add (feedItem);
				}
			}
		}

		private List<FeedItemData> BuildDisplayItems (int startIndex)
		{
			var result = new List<FeedItemData> ();
			if (Tile.AllItems == null) return result;
			int total = Math.Min (Tile.AllItems.Count, Tile.AllItems.DisplayCount);
			if (total == 0) return result;

			int count = Math.Min (_itemsPerPage, total);
			int start = ((startIndex % total) + total) % total;
			for (int i = 0; i < count; i++)
			{
				int idx = (start + i) % total;
				result.Add (Tile.AllItems [idx]);
			}
			return result;
		}

		/// <summary>按实际条目高度计算视口条数；不足 1px 不算，露出 1px 也算。</summary>
		private int ComputeVisibleItemCount ()
		{
			if (Tile.AllItems == null) return 1;
			int total = Math.Min (Tile.AllItems.Count, Tile.AllItems.DisplayCount);
			if (total <= 0) return 1;

			double width = ActualWidth - 14;
			if (double.IsNaN (width) || width <= 0) width = 300;
			double viewport = ActualHeight;
			if (double.IsNaN (viewport) || viewport <= 0)
				return Math.Min (4, total);

			double used = 0;
			int count = 0;
			for (int i = 0; i < total; i++)
			{
				var probe = new TileFeedItem ();
				probe.SetItemValue (Tile.AllItems [i]);
				probe.Measure (new Size (width, double.PositiveInfinity));
				double height = probe.DesiredSize.Height;
				if (height <= 0) height = 30;

				if (used >= viewport) break;
				used += height;
				count++;
			}
			return Math.Max (1, Math.Min (count, total));
		}

		private void ClampStartIndex ()
		{
			int total = Tile.AllItems == null ? 0 : Math.Min (Tile.AllItems.Count, Tile.AllItems.DisplayCount);
			if (total <= 0) { _currentStartIndex = 0; return; }
			if (_currentStartIndex >= total || _currentStartIndex < 0) _currentStartIndex = 0;
		}

		private void AdjustCurrentIndexAfterDataChange ()
		{
			if (Tile.AllItems == null || Tile.AllItems.Count == 0)
			{
				_currentStartIndex = 0;
				return;
			}
			var visible = GetVisibleContainer ();
			var displayedIds = visible.Children
				.OfType<TileFeedItem> ()
				.Select (x => x.GetLocalId ())
				.Where (x => !string.IsNullOrEmpty (x))
				.ToList ();

			if (displayedIds.Count == 0)
			{
				_currentStartIndex = 0;
				return;
			}

			int displayTotal = Math.Min (Tile.AllItems.Count, Tile.AllItems.DisplayCount);
			int newIndex = -1;
			for (int i = 0; i < displayTotal; i++)
			{
				if (displayedIds.Contains (Tile.AllItems [i].LocalId))
				{
					newIndex = i;
					break;
				}
			}
			if (newIndex < 0)
				newIndex = 0;
			_currentStartIndex = displayTotal > 0 ? newIndex % displayTotal : 0;
		}

		private void AllItems_CollectionChanged (object sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
		{
			try
			{
				if (!_isLoad) return;
				if (Tile.AllItems != null && Tile.AllItems.Count > 0 && !_isFirstDataReceived)
				{
					_isFirstDataReceived = true;
					// 立即刷新显示（无动画），确保内容容器被填充
					RefreshDisplay (false);
				}
				if (Tile.Options.TileConfig.AutoSize && !Tile.Options.AutoSizeTile)
				{
					UpdateLayout ();
					double targetHeight = Tile.TileInstance?.Application?.VisualElements?.Tile?.DefaultHeight ?? 97.0;
					Tile.SidebarFeatures.Request (new SidebarRequest (Tile.TileInstance) {
						RequestName = "ResizeIgnoreAutoSize",
						RequestDatas = targetHeight
					});
				}
				UpdateVisibility ();
				AdjustCurrentIndexAfterDataChange ();
				_dataChanged = true;
			}
			catch { }
		}

		public void RefreshDisplay (bool animate)
		{
			// 动画期间不要清空/重填：此时 _visiblePage 仍指向旧页，
			// 直接刷新会清掉正在淡入的新页（两个 Opacity=0 的清空互相打架）
			if (_isAnimating)
			{
				_pendingRefresh = true;
				return;
			}

			UpdateVisibility ();
			if (Tile.AllItems == null || Tile.AllItems.Count == 0)
			{
				FeedItemsContainerFront.Children.Clear ();
				FeedItemsContainerBehind.Children.Clear ();
				return;
			}

			FeedItemsContainerFront.Visibility = Visibility.Visible;
			FeedItemsContainerBehind.Visibility = Visibility.Visible;

			var items = BuildDisplayItems (_currentStartIndex);

			if (!animate)
			{
				var visible = GetVisibleContainer ();
				var hidden = GetHiddenContainer ();
				hidden.Children.Clear ();
				hidden.Opacity = 0;
				hidden.Visibility = Visibility.Collapsed;

				visible.Visibility = Visibility.Visible;
				visible.Children.Clear ();
				PopulateContainer (visible, items);
				visible.Opacity = 1;
				_visiblePage = visible;
			}
			else
			{
				var hidden = GetHiddenContainer ();
				hidden.Children.Clear ();
				PopulateContainer (hidden, items);
				StartSwitchAnimation ();
			}
		}

		public void SetItemsPerPage (int count)
		{
			if (count <= 0) return;
			if (count == _itemsPerPage) return;

			string anchorId = null;
			var visible = GetVisibleContainer ();
			var first = visible.Children.OfType<TileFeedItem> ().FirstOrDefault ();
			if (first != null)
				anchorId = first.GetLocalId ();

			_itemsPerPage = count;

			if (!string.IsNullOrEmpty (anchorId) && Tile.AllItems != null)
			{
				for (int i = 0; i < Tile.AllItems.Count; i++)
				{
					if (Tile.AllItems [i].LocalId == anchorId)
					{
						_currentStartIndex = i;
						break;
					}
				}
			}
			else
			{
				_currentStartIndex = 0;
			}

			RefreshDisplay (false);
		}

		private void ApplyAutoSizeItemsPerPage ()
		{
			if (Tile.Options.TileConfig.AutoSize && Tile.Options.AutoSizeTile)
			{
				int fixedCount = Tile.Options.ShowItemsCountWhenAutoSize;
				if (fixedCount != _itemsPerPage)
				{
					_itemsPerPage = fixedCount;
					_currentStartIndex = 0;
					RefreshDisplay (false);
				}
			}
			else
			{
				UpdateItemsPerPageByHeight ();
			}
		}

		private void UpdateItemsPerPageByHeight ()
		{
			if (double.IsNaN (this.ActualHeight) || this.ActualHeight <= 0)
				return;

			int count = ComputeVisibleItemCount ();
			if (count != _itemsPerPage)
			{
				_itemsPerPage = count;
				ClampStartIndex ();
				RefreshDisplay (false);
			}
		}

		private double GetItemEstimatedHeight ()
		{
			var tempItem = new TileFeedItem ();
			tempItem.SetItemValue (new FeedItemData { Title = "Test" });
			tempItem.Measure (new Size (double.PositiveInfinity, double.PositiveInfinity));
			double desiredHeight = tempItem.DesiredSize.Height;
			if (desiredHeight <= 0)
				desiredHeight = 30;
			return desiredHeight;
		}

		private void UserControl_SizeChanged (object sender, System.Windows.SizeChangedEventArgs e)
		{
			if (e.NewSize.Height == e.PreviousSize.Height) return;
			if (Tile.Options.TileConfig.AutoSize && Tile.Options.AutoSizeTile) return;
			if (_isAnimating) return;

			// 拖动改变高度时会连续触发 SizeChanged，防抖后再重算，避免每像素重建页面
			if (_resizeDebounceTimer == null)
			{
				_resizeDebounceTimer = new DispatcherTimer {
					Interval = TimeSpan.FromMilliseconds (150)
				};
				_resizeDebounceTimer.Tick += (s, args) =>
				{
					_resizeDebounceTimer.Stop ();
					UpdateItemsPerPageByHeight ();
				};
			}
			_resizeDebounceTimer.Stop ();
			_resizeDebounceTimer.Start ();
		}
	}
}
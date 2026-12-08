using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Navigation;
using System.Windows.Shapes;
using System.Windows.Threading;
using Microsoft.Feeds.Interop;
using System.Runtime.InteropServices;

namespace WindowsModern.FeedTile
{
	/// <summary>目录下拉项（public 属性，WPF 绑定需要属性而不是字段）。</summary>
	public sealed class FolderChoice
	{
		public string Path { get; set; }
		public string Display { get; set; }
		public override string ToString () { return Display; }
	}

	/// <summary>
	/// PropertiesPanel.xaml 的交互逻辑
	/// </summary>
	public partial class PropertiesPanel: UserControl
	{
		private DispatcherTimer _refreshStatusTimer;
		private DispatcherTimer _feedSelectionSyncTimer;
		private readonly System.Collections.ObjectModel.ObservableCollection<FeedData> _panelFeeds =
			new System.Collections.ObjectModel.ObservableCollection<FeedData> ();
		private bool _panelFeedsLoaded;

		public PropertiesPanel ()
		{
			InitializeComponent ();
			InitStrings ();
			SetFeedSourceSelectedItems (Tile.Options.FeedList);
			SelectShowItemsCount.ItemsSource = new int [] { 20, 40, 60, 80, 100 };
			SelectShowItemsWhenAutoSize.ItemsSource = new int [] { 1, 2, 3, 4, 5, 6, 7, 8 };
		}

		private void InitStrings ()
		{
			var sr = Tile.TileFolder.StringResources;
			FeedSourceGroup.Header = sr.SuitableResource ("OPTIONS_FEEDSRC");
			InputUseAll.Content = sr.SuitableResource ("OPTIONS_FEEDSRC_ALL");
			InputUseSelected.Content = sr.SuitableResource ("OPTIONS_FEEDSRC_SELECTED");
			LabelShowItemsCount.Text = sr.SuitableResource ("OPTIONS_SHOWITEMS");
			InputAutoSize.Content = sr.SuitableResource ("OPTIONS_AUTOSIZE");
			LabelShowItemsWhenAutoSize.Text = sr.SuitableResource ("OPTIONS_TITLELIMIT");
			ListFeedSources.ItemsSource = _panelFeeds;
			ListFeedSources.SelectionMode = SelectionMode.Extended;
			RefreshButton.Content = sr.SuitableResource ("OPTIONS_REFRESH");
			UpdateButton.Content = sr.SuitableResource ("OPTIONS_NETREFRESH");
			InputUseOwnUpdater.Content = sr.SuitableResource ("OPTIONS_USEOWNUPDATER");

			TabSettings.Header = sr.SuitableResource ("FEEDMGMT_TAB_SETTINGS", "Settings");
			TabManage.Header = sr.SuitableResource ("FEEDMGMT_TAB_MANAGE", "Feed Management");

			AddFeedButton.Content = sr.SuitableResource ("FEEDMGMT_ADDFEED", "Add Feed");
			AddFolderButton.Content = sr.SuitableResource ("FEEDMGMT_ADDFOLDER", "Add Folder");
			MoveNodeButton.Content = sr.SuitableResource ("FEEDMGMT_MOVE", "Move");
			DeleteNodeButton.Content = sr.SuitableResource ("FEEDMGMT_DELETE", "Delete");
			RefreshFeedTreeButton.Content = sr.SuitableResource ("FEEDMGMT_REFRESH", "Refresh");
		}

		private void InitValues ()
		{
			var opt = Tile.Options;
			InputUseAll.IsChecked = opt.SourceType == FeedSource.All;
			InputUseSelected.IsChecked = opt.SourceType == FeedSource.Selected;
			SelectShowItemsCount.SelectedItem = opt.ShowCountLimit;
			InputAutoSize.IsChecked = opt.AutoSizeTile;
			SelectShowItemsWhenAutoSize.SelectedItem = opt.ShowItemsCountWhenAutoSize;
			InputUseOwnUpdater.IsChecked = opt.UseOwnUpdater;
		}

		private void SetFeedSourceSelectedItems (IEnumerable <string> paths)
		{
			if (ListFeedSources.ItemsSource == null) return;
			var pathSet = new HashSet<string> (paths ?? Enumerable.Empty<string> ());
			ListFeedSources.SelectedItems.Clear ();
			foreach (FeedData feed in ListFeedSources.ItemsSource)
			{
				if (pathSet.Contains (feed.Path))
				{
					ListFeedSources.SelectedItems.Add (feed);
				}
			}
		}

		private IEnumerable <string> GetFeedSourceSelectedItems ()
		{
			return ListFeedSources.SelectedItems
				.Cast<FeedData> ()
				.Select (feed => feed.Path)
				.ToList ();
		}

		public void OnSave ()
		{
			var list = GetFeedSourceSelectedItems ();
			if (InputUseSelected.IsChecked == true && list.Count () < 1 && Tile.Feeds.Count >= 1)
			{
				throw new Exception (Tile.TileFolder.StringResources.SuitableResource ("ERROR_MOREITEMS"));
			}
			if (
				(InputUseAll.IsChecked ?? false) == (InputUseSelected.IsChecked ?? false) ||
				SelectShowItemsCount.SelectedItem == null ||
				SelectShowItemsWhenAutoSize.SelectedItem == null
				)
			{
				throw new InvalidOperationException (Tile.TileFolder.StringResources.SuitableResource ("ERROR_VALUES"));
			}
			var opt = Tile.Options;
			FeedSource fs;
			if (InputUseAll.IsChecked ?? false) fs = FeedSource.All;
			else fs = FeedSource.Selected;
			if (opt.SourceType != fs) opt.SourceType = fs;
			var newPaths = list.ToList ();
			opt.FeedList.Clear ();
			foreach (var path in newPaths) opt.FeedList.Add (path);
			var scl = (int)((int)SelectShowItemsCount.SelectedItem * 0.05 - 1);
			if (opt.ShowCountLevel != scl) opt.ShowCountLevel = scl;
			if (opt.AutoSizeTile != InputAutoSize.IsChecked) opt.AutoSizeTile = InputAutoSize.IsChecked ?? false;
			if (opt.ShowItemsCountWhenAutoSize != (int)SelectShowItemsWhenAutoSize.SelectedItem)
				opt.ShowItemsCountWhenAutoSize = (int)SelectShowItemsWhenAutoSize.SelectedItem;
			if (opt.UseOwnUpdater != (InputUseOwnUpdater.IsChecked ?? false))
				opt.UseOwnUpdater = InputUseOwnUpdater.IsChecked ?? false;
		}

		private void UserControl_Loaded (object sender, RoutedEventArgs e)
		{
			InitValues ();
			ReloadPanelFeeds ();
			SetFeedSourceSelectedItems (Tile.Options.FeedList);
			RebuildFeedTree ();
			if (_refreshStatusTimer == null)
			{
				_refreshStatusTimer = new DispatcherTimer {
					Interval = TimeSpan.FromSeconds (1)
				};
				_refreshStatusTimer.Tick += RefreshStatusTimer_Tick;
			}
			_refreshStatusTimer.Start ();
			UpdateRefreshButtonState ();
		}

		private void UserControl_Unloaded (object sender, RoutedEventArgs e)
		{
			_refreshStatusTimer?.Stop ();
			_refreshStatusTimer = null;
			_feedSelectionSyncTimer?.Stop ();
			_feedSelectionSyncTimer = null;
		}

		private void RefreshStatusTimer_Tick (object sender, EventArgs e)
		{
			UpdateRefreshButtonState ();
		}

		private void UpdateRefreshButtonState ()
		{
			bool disabled = Tile.IsUpdating || Tile.IsRefreshing;
			RefreshButton.IsEnabled = !disabled;
			UpdateButton.IsEnabled = !disabled;
		}

		private void RefreshButton_Click (object sender, RoutedEventArgs e)
		{
			UpdateRefreshButtonState ();
			var tile = Tile.TileInstance as Tile;
			tile?.RefreshFeeds ();
		}

		private void UpdateButton_Click (object sender, RoutedEventArgs e)
		{
			UpdateRefreshButtonState ();
			Tile.UpdateFeedsAsync ();
		}

		// ============================================================
		// Feed Management
		// ============================================================
		private sealed class FeedNode
		{
			public bool IsFolder;
			public string Path;
			public string Name;
		}

		private void RebuildFeedTree ()
		{
			if (FeedTree == null) return;
			FeedTree.Items.Clear ();
			if (Tile.FeedMgr == null)
			{
				FeedInfoText.Text = R ("FEEDMGMT_UNAVAILABLE", "Windows RSS platform is not available.");
				return;
			}

			IFeedFolder root = null;
			try
			{
				root = Tile.FeedMgr.RootFolder;
				FeedTree.Items.Add (CreateFolderNode (root, ""));
			}
			catch (Exception ex)
			{
				FeedInfoText.Text = ex.Message;
			}
			finally
			{
				Release (root);
			}
			UpdateFeedButtons ();
		}

		private TreeViewItem CreateFolderNode (IFeedFolder folder, string path)
		{
			string display = string.IsNullOrEmpty (path)
				? (string.IsNullOrEmpty (folder.Name) ? R ("FEEDMGMT_FEEDS", "Feeds") : folder.Name)
				: folder.Name;
			var item = new TreeViewItem {
				Header = display,
				Tag = new FeedNode { IsFolder = true, Path = path, Name = folder.Name },
				IsExpanded = true
			};

			IFeedsEnum feeds = null;
			try
			{
				feeds = (IFeedsEnum)folder.Feeds;
				for (int i = 0; i < feeds.Count; i++)
				{
					IFeed feed = null;
					try
					{
						feed = (IFeed)feeds.Item (i);
						if (feed == null) continue;
						string feedPath = string.IsNullOrEmpty (feed.Path) ? Combine (path, feed.Name) : feed.Path;
						item.Items.Add (new TreeViewItem {
							Header = feed.Name,
							Tag = new FeedNode { IsFolder = false, Path = feedPath, Name = feed.Name }
						});
					}
					catch { }
					finally { Release (feed); }
				}
			}
			catch { }
			finally { Release (feeds); }

			IFeedsEnum subs = null;
			try
			{
				subs = (IFeedsEnum)folder.Subfolders;
				for (int i = 0; i < subs.Count; i++)
				{
					IFeedFolder sub = null;
					try
					{
						sub = (IFeedFolder)subs.Item (i);
						if (sub == null) continue;
						item.Items.Add (CreateFolderNode (sub, Combine (path, sub.Name)));
					}
					catch { }
					finally { Release (sub); }
				}
			}
			catch { }
			finally { Release (subs); }

			return item;
		}

		private void FeedTree_SelectedItemChanged (object sender, RoutedPropertyChangedEventArgs<object> e)
		{
			UpdateFeedButtons ();
			FeedNode node = GetSelectedNode ();
			FeedInfoText.Text = node == null
				? string.Empty
				: R (node.IsFolder ? "FEEDMGMT_FOLDER_PREFIX" : "FEEDMGMT_FEED_PREFIX", node.IsFolder ? "Folder: " : "Feed: ") + node.Path;
		}

		private void UpdateFeedButtons ()
		{
			FeedNode node = GetSelectedNode ();
			bool hasNode = node != null;
			MoveNodeButton.IsEnabled = hasNode;
			DeleteNodeButton.IsEnabled = hasNode;
			AddFeedButton.IsEnabled = Tile.FeedMgr != null;
			AddFolderButton.IsEnabled = Tile.FeedMgr != null;
		}

		private FeedNode GetSelectedNode ()
		{
			var item = FeedTree != null ? FeedTree.SelectedItem as TreeViewItem : null;
			return item != null ? item.Tag as FeedNode : null;
		}

		private void RefreshFeedTreeButton_Click (object sender, RoutedEventArgs e)
		{
			RebuildFeedTree ();
		}

		private void AddFeedButton_Click (object sender, RoutedEventArgs e)
		{
			if (Tile.FeedMgr == null) return;

			string url;
			if (!ShowUrlDialog (out url)) return;
			url = (url ?? "").Trim ();
			if (url.Length == 0)
			{
				Error (R ("FEEDMGMT_ERR_URL", "Url is required."));
				return;
			}
			if (!url.StartsWith ("http://", StringComparison.OrdinalIgnoreCase) &&
				!url.StartsWith ("https://", StringComparison.OrdinalIgnoreCase))
			{
				Error (R ("FEEDMGMT_ERR_URL_SCHEME", "Url must start with http:// or https://"));
				return;
			}

			// 先网络请求，成功则用 feed 标题预填 Name；失败也继续弹添加对话框
			FetchResult fetch = FetchFeedTitleWithBusy (url);

			string name, folderPath;
			string finalUrl;
#if DEBUG
			string statusMessage = fetch.Message;
#else
			string statusMessage = null;
#endif
			if (!ShowAddFeedDialog (fetch.Title, url, statusMessage, out name, out finalUrl, out folderPath)) return;

			IFeedFolder folder = null;
			IFeed feed = null;
			try
			{
				folder = GetFolderByPath (folderPath);
				if (folder == null)
				{
					Error (R ("FEEDMGMT_ERR_TARGET", "Target folder does not exist."));
					return;
				}
				if (folder.ExistsFeed (name) || folder.ExistsSubfolder (name))
				{
					Error (R ("FEEDMGMT_ERR_SAME_NAME", "A feed or folder with the same name already exists in this folder."));
					return;
				}

				feed = folder.CreateFeed (name, finalUrl);
				AfterFeedStoreChanged ();
			}
			catch (Exception ex)
			{
				Error (R ("FEEDMGMT_ERR_ADD", "Failed to add feed: ") + ex.Message);
			}
			finally
			{
				Release (feed);
				Release (folder);
			}
		}

		private void AddFolderButton_Click (object sender, RoutedEventArgs e)
		{
			if (Tile.FeedMgr == null) return;

			string name, parentPath;
			if (!ShowAddFolderDialog (out name, out parentPath)) return;

			IFeedFolder parent = null;
			IFeedFolder created = null;
			try
			{
				parent = GetFolderByPath (parentPath);
				if (parent == null)
				{
					Error (R ("FEEDMGMT_ERR_TARGET", "Target folder does not exist."));
					return;
				}
				if (parent.ExistsFeed (name) || parent.ExistsSubfolder (name))
				{
					Error (R ("FEEDMGMT_ERR_SAME_NAME", "A feed or folder with the same name already exists in this folder."));
					return;
				}

				created = parent.CreateSubfolder (name);
				AfterFeedStoreChanged ();
			}
			catch (Exception ex)
			{
				Error (R ("FEEDMGMT_ERR_ADDFOLDER", "Failed to add folder: ") + ex.Message);
			}
			finally
			{
				Release (created);
				Release (parent);
			}
		}

		private void MoveNodeButton_Click (object sender, RoutedEventArgs e)
		{
			FeedNode node = GetSelectedNode ();
			if (node == null || Tile.FeedMgr == null) return;

			string targetFolder;
			if (!ShowMoveDialog (node, out targetFolder)) return;

			try
			{
				if (node.IsFolder)
				{
					if (targetFolder == node.Path ||
						(!string.IsNullOrEmpty (node.Path) && targetFolder.StartsWith (node.Path + "\\", StringComparison.OrdinalIgnoreCase)))
					{
						Error (R ("FEEDMGMT_ERR_MOVE_SELF", "Cannot move a folder into itself or its subfolder."));
						return;
					}

					IFeedFolder target = null;
					IFeedFolder folder = null;
					try
					{
						target = GetFolderByPath (targetFolder);
						if (target == null) { Error (R ("FEEDMGMT_ERR_TARGET", "Target folder does not exist.")); return; }
						if (target.ExistsFeed (node.Name) || target.ExistsSubfolder (node.Name))
						{
							Error (R ("FEEDMGMT_ERR_SAME_TARGET", "A feed or folder with the same name already exists in the target folder."));
							return;
						}

						folder = GetFolderByPath (node.Path);
						if (folder == null) { Error (R ("FEEDMGMT_ERR_SOURCE_FOLDER", "Source folder does not exist.")); return; }

						folder.Move (targetFolder);
						UpdateFeedListFolderMove (node.Path, Combine (targetFolder, node.Name));
					}
					finally
					{
						Release (target);
						Release (folder);
					}
				}
				else
				{
					IFeedFolder target = null;
					IFeed feed = null;
					try
					{
						target = GetFolderByPath (targetFolder);
						if (target == null) { Error (R ("FEEDMGMT_ERR_TARGET", "Target folder does not exist.")); return; }
						if (target.ExistsFeed (node.Name) || target.ExistsSubfolder (node.Name))
						{
							Error (R ("FEEDMGMT_ERR_SAME_TARGET", "A feed or folder with the same name already exists in the target folder."));
							return;
						}

						feed = Tile.FeedMgr.GetFeed (node.Path);
						if (feed == null) { Error (R ("FEEDMGMT_ERR_SOURCE_FEED", "Source feed does not exist.")); return; }

						feed.Move (targetFolder);
						UpdateFeedListPath (node.Path, Combine (targetFolder, node.Name));
					}
					finally
					{
						Release (target);
						Release (feed);
					}
				}

				AfterFeedStoreChanged ();
			}
			catch (Exception ex)
			{
				Error (R ("FEEDMGMT_ERR_MOVE", "Failed to move: ") + ex.Message);
			}
		}

		private void DeleteNodeButton_Click (object sender, RoutedEventArgs e)
		{
			FeedNode node = GetSelectedNode ();
			if (node == null || Tile.FeedMgr == null) return;

			string message = node.IsFolder
				? R ("FEEDMGMT_DELETE_FOLDER_Q", "Delete this folder together with all feeds inside it?")
				: R ("FEEDMGMT_DELETE_FEED_Q", "Delete this feed?");
			if (MessageBox.Show (message, R ("FEEDMGMT_TITLE", "Feed Management"), MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
				return;

			try
			{
				if (node.IsFolder)
				{
					IFeedFolder folder = null;
					try
					{
						folder = GetFolderByPath (node.Path);
						if (folder == null) { Error (R ("FEEDMGMT_ERR_FOLDER_MISSING", "Folder does not exist.")); return; }
						folder.Delete ();
						RemoveFeedListPaths (p => p == node.Path || p.StartsWith (node.Path + "\\", StringComparison.OrdinalIgnoreCase));
					}
					finally
					{
						Release (folder);
					}
				}
				else
				{
					IFeed feed = null;
					try
					{
						feed = Tile.FeedMgr.GetFeed (node.Path);
						if (feed == null) { Error (R ("FEEDMGMT_ERR_FEED_MISSING", "Feed does not exist.")); return; }
						feed.Delete ();
						RemoveFeedListPaths (p => p == node.Path);
					}
					finally
					{
						Release (feed);
					}
				}

				AfterFeedStoreChanged ();
			}
			catch (Exception ex)
			{
				Error (R ("FEEDMGMT_ERR_DELETE", "Failed to delete: ") + ex.Message);
			}
		}

		private void AfterFeedStoreChanged ()
		{
			ReloadPanelFeeds ();
			SetFeedSourceSelectedItems (Tile.Options.FeedList);
			RebuildFeedTree ();

			try
			{
				var tile = Tile.TileInstance as Tile;
				tile?.RequestRefresh (debounceDelayMs: 0);
			}
			catch { }

			ScheduleSelectionSync ();
		}

		private void ScheduleSelectionSync ()
		{
			_feedSelectionSyncTimer?.Stop ();
			_feedSelectionSyncTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds (800) };
			_feedSelectionSyncTimer.Tick += (s, e) =>
			{
				_feedSelectionSyncTimer?.Stop ();
				SetFeedSourceSelectedItems (Tile.Options.FeedList);
			};
			_feedSelectionSyncTimer.Start ();
		}

		private void ReloadPanelFeeds ()
		{
			_panelFeeds.Clear ();
			_panelFeedsLoaded = false;
			if (Tile.FeedMgr == null) return;

			IFeedFolder root = null;
			try
			{
				root = Tile.FeedMgr.RootFolder;
				CollectPanelFeeds (root);
				_panelFeedsLoaded = true;
			}
			catch { }
			finally { Release (root); }
		}

		private void CollectPanelFeeds (IFeedFolder folder)
		{
			IFeedsEnum feeds = null;
			try
			{
				feeds = (IFeedsEnum)folder.Feeds;
				for (int i = 0; i < feeds.Count; i++)
				{
					IFeed feed = null;
					try
					{
						feed = (IFeed)feeds.Item (i);
						if (feed == null) continue;
						_panelFeeds.Add (new FeedData {
							Title = feed.Name ?? "",
							Path = feed.Path ?? "",
							Url = feed.Url ?? "",
							Link = feed.Link ?? ""
						});
					}
					catch { }
					finally { Release (feed); }
				}
			}
			catch { }
			finally { Release (feeds); }

			IFeedsEnum subs = null;
			try
			{
				subs = (IFeedsEnum)folder.Subfolders;
				for (int i = 0; i < subs.Count; i++)
				{
					IFeedFolder sub = null;
					try
					{
						sub = (IFeedFolder)subs.Item (i);
						if (sub != null) CollectPanelFeeds (sub);
					}
					catch { }
					finally { Release (sub); }
				}
			}
			catch { }
			finally { Release (subs); }
		}

		private void UpdateFeedListPath (string oldPath, string newPath)
		{
			var list = Tile.Options.FeedList;
			for (int i = 0; i < list.Count; i++)
			{
				if (string.Equals (list[i], oldPath, StringComparison.OrdinalIgnoreCase))
					list[i] = newPath;
			}
		}

		private void UpdateFeedListFolderMove (string oldFolderPath, string newFolderPath)
		{
			var list = Tile.Options.FeedList;
			string prefix = oldFolderPath + "\\";
			for (int i = 0; i < list.Count; i++)
			{
				if (list[i].StartsWith (prefix, StringComparison.OrdinalIgnoreCase))
					list[i] = newFolderPath + list[i].Substring (oldFolderPath.Length);
			}
		}

		private void RemoveFeedListPaths (Func<string, bool> match)
		{
			var list = Tile.Options.FeedList;
			for (int i = list.Count - 1; i >= 0; i--)
			{
				if (match (list[i])) list.RemoveAt (i);
			}
		}

		// ------------------------------------------------------------
		// Dialogs / folder helpers
		// ------------------------------------------------------------
		private bool ShowUrlDialog (out string url)
		{
			url = null;

			var urlBox = new TextBox ();
			Button ok;
			Window win = CreateFormWindow (R ("FEEDMGMT_ADDFEED", "Add Feed"),
				new string [] { R ("FEEDMGMT_URL", "Url") },
				new UIElement [] { urlBox }, out ok);
			if (win.ShowDialog () != true) return false;

			url = (urlBox.Text ?? "").Trim ();
			if (url.Length == 0)
			{
				Error (R ("FEEDMGMT_ERR_URL", "Url is required."));
				return false;
			}
			return true;
		}

		private bool ShowAddFeedDialog (string initialName, string initialUrl, string statusMessage,
			out string name, out string url, out string folderPath)
		{
			name = url = folderPath = null;

			var folders = GetFolderChoices ();
			var nameBox = new TextBox { Text = initialName ?? "" };
			var urlBox = new TextBox { Text = initialUrl ?? "" };
			var folderList = CreateFolderList (folders);

#if DEBUG
			string footer = (statusMessage ?? "") + "\n" + R ("FEEDMGMT_FOLDERS", "Folders: ") + folders.Count;
#else
			string footer = statusMessage;
#endif

			Button ok;
			Window win = CreateFormWindow (R ("FEEDMGMT_ADDFEED", "Add Feed"),
				new string [] { R ("FEEDMGMT_NAME", "Name"), R ("FEEDMGMT_URL", "Url"), R ("FEEDMGMT_FOLDER_LABEL", "Folder") },
				new UIElement [] { nameBox, urlBox, folderList }, out ok, footer);
			if (win.ShowDialog () != true) return false;

			name = (nameBox.Text ?? "").Trim ();
			url = (urlBox.Text ?? "").Trim ();
			var choice = folderList.SelectedItem as FolderChoice;
			folderPath = choice != null ? choice.Path : "";

			if (name.Length == 0 || url.Length == 0)
			{
				Error (R ("FEEDMGMT_ERR_NAME_URL", "Name and Url are required."));
				return false;
			}
			return true;
		}

		private sealed class FetchResult
		{
			public string Title;
			public string Message;
		}

		private FetchResult FetchFeedTitleWithBusy (string url)
		{
			FetchResult result = null;
			Window win = CreateBusyWindow (R ("FEEDMGMT_FETCHING", "Fetching feed..."));

			var task = System.Threading.Tasks.Task.Factory.StartNew (() =>
			{
				result = TryFetchFeedTitle (url);
			});

			task.ContinueWith (t =>
			{
				Dispatcher.BeginInvoke (new Action (() =>
				{
					try
					{
						if (win.IsVisible) win.DialogResult = true;
						else win.Close ();
					}
					catch
					{
						try { win.Close (); } catch { }
					}
				}));
			});

			win.ShowDialog ();
			return result ?? new FetchResult { Title = null, Message = "Fetch canceled." };
		}

		private static FetchResult TryFetchFeedTitle (string url)
		{
			try
			{
				string xml = FeedUpdater.DownloadWithCache (url, null);
				if (string.IsNullOrWhiteSpace (xml))
					return new FetchResult { Title = null, Message = "Fetch failed: empty response." };

				// 服务器返回 HTML（防机器人验证页/错误页）时直接报告，不要按 XML 解析
				string head = xml.TrimStart ();
				if (head.StartsWith ("<!DOCTYPE html", StringComparison.OrdinalIgnoreCase) ||
					head.StartsWith ("<html", StringComparison.OrdinalIgnoreCase) ||
					head.IndexOf ("<html", 0, Math.Min (head.Length, 512), StringComparison.OrdinalIgnoreCase) >= 0)
				{
					string pageTitle = TryExtractTitleByRegex (xml);
					string message = "Server returned an HTML page";
					if (!string.IsNullOrEmpty (pageTitle))
						message += " (\"" + pageTitle + "\")";
					message += ", not an RSS/Atom feed. The site may be blocking automated requests.";
					return new FetchResult { Title = null, Message = message };
				}

				System.Xml.Linq.XDocument doc;
				try
				{
					doc = System.Xml.Linq.XDocument.Parse (SanitizeFeedXml (xml));
				}
				catch
				{
					string fallbackTitle = TryExtractTitleByRegex (xml);
					if (!string.IsNullOrEmpty (fallbackTitle))
						return new FetchResult { Title = fallbackTitle, Message = "Fetched title (fallback): " + fallbackTitle };
					throw;
				}

				var root = doc.Root;
				if (root == null)
					return new FetchResult { Title = null, Message = "Fetch failed: invalid XML." };

				System.Xml.Linq.XElement channel = root.Descendants ()
					.FirstOrDefault (x => x.Name.LocalName == "channel");
				System.Xml.Linq.XElement titleElement = null;
				if (channel != null)
					titleElement = channel.Elements ().FirstOrDefault (x => x.Name.LocalName == "title");
				if (titleElement == null)
					titleElement = root.Elements ().FirstOrDefault (x => x.Name.LocalName == "title");

				if (titleElement == null)
					return new FetchResult { Title = null, Message = "Fetched, but title not found." };

				string title = (titleElement.Value ?? "").Trim ();
				if (title.Length == 0)
					return new FetchResult { Title = null, Message = "Fetched, but title is empty." };

				return new FetchResult { Title = title, Message = "Fetched title: " + title };
			}
			catch (Exception ex)
			{
				return new FetchResult { Title = null, Message = "Fetch failed: " + ex.Message };
			}
		}

		private static string SanitizeFeedXml (string xml)
		{
			if (string.IsNullOrEmpty (xml)) return xml;

			// 非 XML 预定义实体（&nbsp; &mdash; 等）替换为空格
			xml = System.Text.RegularExpressions.Regex.Replace (xml,
				@"&(?!(lt|gt|amp|quot|apos|#\d+|#x[0-9a-fA-F]+);)[A-Za-z][A-Za-z0-9]*;", " ");

			// 裸 & 转义
			xml = System.Text.RegularExpressions.Regex.Replace (xml,
				@"&(?!(lt|gt|amp|quot|apos|#\d+|#x[0-9a-fA-F]+);)", "&amp;");

			return xml;
		}

		private static string TryExtractTitleByRegex (string xml)
		{
			try
			{
				var match = System.Text.RegularExpressions.Regex.Match (xml,
					@"<title[^>]*>(?<t>.*?)</title>",
					System.Text.RegularExpressions.RegexOptions.Singleline |
					System.Text.RegularExpressions.RegexOptions.IgnoreCase);
				if (!match.Success) return null;

				string title = System.Text.RegularExpressions.Regex.Replace (match.Groups ["t"].Value, "<.*?>", "");
				title = title.Trim ();
				return title.Length == 0 ? null : title;
			}
			catch
			{
				return null;
			}
		}

		private static ListBox CreateFolderList (List<FolderChoice> folders)
		{
			var list = new ListBox {
				ItemsSource = folders,
				DisplayMemberPath = "Display",
				Height = 96,
				Background = Brushes.White,
				Foreground = Brushes.Black,
				BorderBrush = Brushes.Gray
			};

			var itemStyle = new Style (typeof (ListBoxItem));
			itemStyle.Setters.Add (new Setter (Control.ForegroundProperty, Brushes.Black));
			itemStyle.Setters.Add (new Setter (Control.BackgroundProperty, Brushes.White));
			itemStyle.Setters.Add (new Setter (Control.PaddingProperty, new Thickness (2, 1, 2, 1)));
			list.ItemContainerStyle = itemStyle;

			if (folders.Count > 0) list.SelectedIndex = 0;
			return list;
		}

		private Window CreateBusyWindow (string message)
		{
			var win = new Window {
				Title = R ("FEEDMGMT_ADDFEED", "Add Feed"),
				Width = 340,
				SizeToContent = SizeToContent.Height,
				WindowStartupLocation = WindowStartupLocation.CenterOwner,
				Owner = Window.GetWindow (this),
				ResizeMode = ResizeMode.NoResize,
				ShowInTaskbar = false,
				Background = Brushes.White,
				Foreground = Brushes.Black
			};

			var panel = new StackPanel { Margin = new Thickness (14) };
			panel.Children.Add (new TextBlock {
				Text = message,
				Margin = new Thickness (0, 0, 0, 10)
			});
			panel.Children.Add (new ProgressBar { IsIndeterminate = true, Height = 16 });

			var cancel = new Button {
				Content = R ("FEEDMGMT_CANCEL", "Cancel"),
				MinWidth = 72,
				HorizontalAlignment = HorizontalAlignment.Right,
				Margin = new Thickness (0, 12, 0, 0),
				Background = Brushes.WhiteSmoke,
				Foreground = Brushes.Black
			};
			cancel.Click += (s, e) => win.Close ();
			panel.Children.Add (cancel);

			win.Content = panel;
			return win;
		}

		private bool ShowAddFolderDialog (out string name, out string parentPath)
		{
			name = parentPath = null;

			var folders = GetFolderChoices ();
			var nameBox = new TextBox ();
			var folderList = CreateFolderList (folders);

			Button ok;
			Window win = CreateFormWindow (R ("FEEDMGMT_ADDFOLDER", "Add Folder"),
				new string [] { R ("FEEDMGMT_NAME", "Name"), R ("FEEDMGMT_PARENT", "Parent Folder") },
				new UIElement [] { nameBox, folderList }, out ok);
			if (win.ShowDialog () != true) return false;

			name = (nameBox.Text ?? "").Trim ();
			var choice = folderList.SelectedItem as FolderChoice;
			parentPath = choice != null ? choice.Path : "";

			if (name.Length == 0)
			{
				Error (R ("FEEDMGMT_ERR_NAME", "Name is required."));
				return false;
			}
			return true;
		}

		private bool ShowMoveDialog (FeedNode node, out string targetFolder)
		{
			targetFolder = null;

			var folders = GetFolderChoices ();
			var folderList = CreateFolderList (folders);
			string parent = GetParentPath (node.Path);
			for (int i = 0; i < folders.Count; i++)
			{
				if (string.Equals (folders[i].Path, parent, StringComparison.OrdinalIgnoreCase))
				{
					folderList.SelectedIndex = i;
					break;
				}
			}
			if (folderList.SelectedIndex < 0 && folderList.Items.Count > 0) folderList.SelectedIndex = 0;

			Button ok;
			Window win = CreateFormWindow (R ("FEEDMGMT_MOVE", "Move"),
				new string [] { R ("FEEDMGMT_TARGET", "Target Folder") },
				new UIElement [] { folderList }, out ok);
			if (win.ShowDialog () != true) return false;

			var choice = folderList.SelectedItem as FolderChoice;
			targetFolder = choice != null ? choice.Path : "";

			if (string.Equals (targetFolder, parent, StringComparison.OrdinalIgnoreCase))
			{
				Error (R ("FEEDMGMT_ERR_SAME_FOLDER", "Target folder is the same as the current folder."));
				return false;
			}
			return true;
		}

		private Window CreateFormWindow (string title, string [] labels, UIElement [] fields, out Button okButton, string footer = null)
		{
			var win = new Window {
				Title = title,
				Width = 400,
				SizeToContent = SizeToContent.Height,
				WindowStartupLocation = WindowStartupLocation.CenterOwner,
				Owner = Window.GetWindow (this),
				ResizeMode = ResizeMode.NoResize,
				ShowInTaskbar = false,
				Background = Brushes.White,
				Foreground = Brushes.Black
			};

			var grid = new Grid { Margin = new Thickness (12) };
			for (int i = 0; i < labels.Length; i++)
			{
				grid.RowDefinitions.Add (new RowDefinition { Height = GridLength.Auto });
				grid.RowDefinitions.Add (new RowDefinition { Height = GridLength.Auto });
			}
			grid.RowDefinitions.Add (new RowDefinition { Height = GridLength.Auto });
			if (!string.IsNullOrEmpty (footer))
				grid.RowDefinitions.Add (new RowDefinition { Height = GridLength.Auto });

			for (int i = 0; i < labels.Length; i++)
			{
				var label = new TextBlock {
					Text = labels[i],
					Margin = new Thickness (0, i == 0 ? 0 : 10, 0, 3)
				};
				Grid.SetRow (label, i * 2);
				grid.Children.Add (label);

				fields[i].SetValue (FrameworkElement.MarginProperty, new Thickness (0));
				ApplyDialogInputStyle (fields[i]);
				Grid.SetRow (fields[i], i * 2 + 1);
				grid.Children.Add (fields[i]);
			}

			var buttons = new StackPanel {
				Orientation = Orientation.Horizontal,
				HorizontalAlignment = HorizontalAlignment.Right,
				Margin = new Thickness (0, 14, 0, 0)
			};

			okButton = new Button {
				Content = R ("FEEDMGMT_OK", "OK"),
				MinWidth = 72,
				IsDefault = true,
				Margin = new Thickness (0, 0, 6, 0),
				Background = Brushes.WhiteSmoke,
				Foreground = Brushes.Black
			};
			okButton.Click += (s, e) => { win.DialogResult = true; };

			var cancel = new Button {
				Content = R ("FEEDMGMT_CANCEL", "Cancel"),
				MinWidth = 72,
				IsCancel = true,
				Background = Brushes.WhiteSmoke,
				Foreground = Brushes.Black
			};

			buttons.Children.Add (okButton);
			buttons.Children.Add (cancel);

			int buttonsRow = labels.Length * 2;
			if (!string.IsNullOrEmpty (footer))
			{
				var footerBlock = new TextBlock {
					Text = footer,
					Foreground = Brushes.DimGray,
					TextWrapping = TextWrapping.Wrap,
					Margin = new Thickness (0, 12, 0, 0),
					MaxWidth = 360
				};
				Grid.SetRow (footerBlock, buttonsRow);
				grid.Children.Add (footerBlock);
				buttonsRow++;
			}

			Grid.SetRow (buttons, buttonsRow);
			grid.Children.Add (buttons);

			win.Content = grid;
			return win;
		}

		private static void ApplyDialogInputStyle (UIElement element)
		{
			var textBox = element as TextBox;
			if (textBox != null)
			{
				textBox.Background = Brushes.White;
				textBox.Foreground = Brushes.Black;
				textBox.BorderBrush = Brushes.Gray;
				textBox.Padding = new Thickness (3, 2, 3, 2);
				textBox.MinHeight = 22;
				return;
			}

			var listBox = element as ListBox;
			if (listBox != null)
			{
				listBox.Background = Brushes.White;
				listBox.Foreground = Brushes.Black;
				listBox.BorderBrush = Brushes.Gray;
				listBox.MinHeight = 60;
				return;
			}

			var comboBox = element as ComboBox;
			if (comboBox != null)
			{
				comboBox.Background = Brushes.White;
				comboBox.Foreground = Brushes.Black;
				comboBox.BorderBrush = Brushes.Gray;
				comboBox.MinHeight = 22;
				comboBox.MaxDropDownHeight = 240;

				var itemStyle = new Style (typeof (ComboBoxItem));
				itemStyle.Setters.Add (new Setter (Control.ForegroundProperty, Brushes.Black));
				itemStyle.Setters.Add (new Setter (Control.BackgroundProperty, Brushes.White));
				itemStyle.Setters.Add (new Setter (Control.PaddingProperty, new Thickness (2, 1, 2, 1)));
				comboBox.ItemContainerStyle = itemStyle;
			}
		}

		private List<FolderChoice> GetFolderChoices ()
		{
			var list = new List<FolderChoice> ();
			if (Tile.FeedMgr == null) return list;

			IFeedFolder root = null;
			try
			{
				root = Tile.FeedMgr.RootFolder;
				AddFolderChoices (root, "", list);
			}
			catch { }
			finally { Release (root); }

			if (list.Count == 0)
				list.Add (new FolderChoice { Path = "", Display = R ("FEEDMGMT_ROOT", "(Root)") });
			return list;
		}

		private void AddFolderChoices (IFeedFolder folder, string path, List<FolderChoice> list)
		{
			list.Add (new FolderChoice {
				Path = path,
				Display = string.IsNullOrEmpty (path) ? R ("FEEDMGMT_ROOT", "(Root)") : path
			});

			IFeedsEnum subs = null;
			try
			{
				subs = (IFeedsEnum)folder.Subfolders;
				for (int i = 0; i < subs.Count; i++)
				{
					IFeedFolder sub = null;
					try
					{
						sub = (IFeedFolder)subs.Item (i);
						if (sub == null) continue;
						AddFolderChoices (sub, Combine (path, sub.Name), list);
					}
					catch { }
					finally { Release (sub); }
				}
			}
			catch { }
			finally { Release (subs); }
		}

		private IFeedFolder GetFolderByPath (string path)
		{
			if (Tile.FeedMgr == null) return null;
			if (string.IsNullOrEmpty (path)) return Tile.FeedMgr.RootFolder;

			IFeedFolder current = Tile.FeedMgr.RootFolder;
			try
			{
				foreach (string segment in path.Split (new char [] { '\\' }, StringSplitOptions.RemoveEmptyEntries))
				{
					IFeedFolder next = current.GetSubfolder (segment);
					Release (current);
					current = next;
					if (current == null) return null;
				}
				return current;
			}
			catch
			{
				Release (current);
				return null;
			}
		}

		private static string GetParentPath (string path)
		{
			if (string.IsNullOrEmpty (path)) return "";
			int index = path.LastIndexOf ('\\');
			return index > 0 ? path.Substring (0, index) : "";
		}

		private static string Combine (string folderPath, string name)
		{
			if (string.IsNullOrEmpty (folderPath)) return name ?? "";
			if (string.IsNullOrEmpty (name)) return folderPath;
			return folderPath + "\\" + name;
		}

		private static void Release (object comObject)
		{
			if (comObject != null && Marshal.IsComObject (comObject))
				Marshal.ReleaseComObject (comObject);
		}

		private static string R (string key, string fallback)
		{
			try
			{
				return Tile.TileFolder?.StringResources?.SuitableResource (key, fallback) ?? fallback;
			}
			catch
			{
				return fallback;
			}
		}

		private static void Error (string message)
		{
			MessageBox.Show (message, R ("FEEDMGMT_TITLE", "Feed Management"), MessageBoxButton.OK, MessageBoxImage.Warning);
		}
	}
}

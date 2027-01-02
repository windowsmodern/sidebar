using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace Sidebar
{
	/// <summary>
	/// ConfigWindow.xaml 的交互逻辑
	/// </summary>
	public partial class ConfigWindow: Window
	{
		private bool initializingUpdateRange;
		private bool updateOperationActive;
		private bool configWindowClosed;
		private bool openSdkAfterCheck;
		private long displayedUpdateTaskId;
		private UpdateCheckResult lastUpdateCheckResult;
		private string pendingInstallerPath;
		public ConfigWindow ()
		{
			InitializeComponent ();
			InitStrings ();
			InitConfigValues ();
		}
		public void InitStrings ()
		{
			var sres = App.ProgramFolder.StringResources;
			LabelAutoRun.Text = sres.SuitableResource ("CONFIG_AUTORUN");
			LabelLock.Text = sres.SuitableResource ("CONFIG_LOCK");
			LabelAppBar.Text = sres.SuitableResource ("CONFIG_APPBAR");
			LabelTopmost.Text = sres.SuitableResource ("CONFIG_TOPMOST");
			LabelOverlap.Text = sres.SuitableResource ("CONFIG_OVERLAP");
			LabelLocation.Text = sres.SuitableResource ("CONFIG_SIDEBARLOC");
			LabelLocationLeft.Text = sres.SuitableResource ("CONFIG_LOCLEFT");
			LabelLocationRight.Text = sres.SuitableResource ("CONFIG_LOCRIGHT");
			LabelTheme.Text = sres.SuitableResource ("CONFIG_THEME");
			HeaderSettings.Header = sres.SuitableResource ("CONFIG_TITLE");
			HeaderAbout.Header = sres.SuitableResource ("ABOUT_TITLE");
			Title = sres.SuitableResource ("SIDEBAR_CONTEXTMENU_PROP");
			LabelScreen.Text = sres.SuitableResource ("CONFIG_SCREEN");
			GroupGeneral.Header = sres.SuitableResource ("CONFIG_GENERAL");
			GroupDisplay.Header = sres.SuitableResource ("CONFIG_APPEARANCE");
			LabelWidth.Text = sres.SuitableResource ("CONFIG_WIDTH");
			LabelAboutAppTitle.Text = sres.SuitableResource ("SIDEBAR_ABOUT_TITLE");
			var version = AppVersionHelper.GetMainExeFileVersion ();
			LabelAboutVersion.Text = String.Format (sres.SuitableResource ("SIDEBAR_ABOUT_VERSION"), version.ToString ());
			LabelIntroduction.Text = String.Format (sres.SuitableResource ("SIDEBAR_ABOUT_INTRODUCTION"), sres.SuitableResource ("SIDEBAR_ABOUT_TITLE"));
			LabelCopyright.Text = sres.SuitableResource ("SIDEBAR_ABOUT_COPYRIGHT");
			LabelProject.Text = sres.SuitableResource ("SIDEBAR_ABOUT_PROJECT");
			LabelLicense.Text = sres.SuitableResource ("SIDEBAR_ABOUT_LICENSE");
			LabelCanScroll.Text = sres.SuitableResource ("CONFIG_CANSCROLL");
			HeaderTheme.Header = sres.SuitableResource ("CONFIG_THEME_HEADER");
			LabelInstalledThemes.Text = sres.SuitableResource ("CONFIG_INSTALLEDTHEME");
			HeaderExperience.Header = sres.SuitableResource ("CONFIG_EXPERIENCE");
			LabelFocusTransparency.Text = sres.SuitableResource ("CONFIG_FOCUSTRANSPARENCY");
			LabelDescFocusTransparency.Text = sres.SuitableResource ("CONFIG_FOCUSTRANSPARENCY_DESC");
			GroupDisplayEx.Header = sres.SuitableResource ("CONFIG_APPEARANCE");
			TextUpdateCurrVerText.Text = String.Format (sres.SuitableResource ("CONFIG_UPDATE_CURRVER"), version.ToString ());
			InputAutoCheckUpdate.Content = sres.SuitableResource ("CONFIG_UPDATE_AUTOCHECK");
			LabelAutoCheckRange.Text = sres.SuitableResource ("CONFIG_UPDATE_AUTOCHECKRANGE");
			ButtonCheckUpdate.Content = sres.SuitableResource ("CONFIG_UPDATE_CHKVER");
			ButtonUpdate.Content = sres.SuitableResource ("CONFIG_UPDATE_UPDATE");
			ButtonUpdateCancel.Content = sres.SuitableResource ("CONFIG_UPDATE_CANCEL");
			LabelDownloadSDK.Text = sres.SuitableResource ("CONFIG_UPDATE_DOWNLOADSDK");
			HeaderUpdate.Header = sres.SuitableResource ("CONFIG_UPDATE");
			LabelReleasePage.Text = sres.SuitableResource ("CONFIG_UPDATE_RELEASEPAGE");
			TextNewUpdateState.Text = sres.SuitableResource ("CONFIG_UPDATE_NEEDUPDATE");
			TextUpdateState.Text = string.Empty;
		}
		public void InitConfigValues ()
		{
			var cc = App.CurrentUserConfig;
			InputAutoRun.IsChecked = cc.AutoRun;
			InputLock.IsChecked = cc.Locked;
			InputAppBar.IsChecked = cc.OccupyWorkingArea;
			InputTopmost.IsChecked = cc.Topmost;
			InputOverlap.IsChecked = cc.OverlapTaskbar;
			InputLeft.IsChecked = cc.Direction == SidebarDirection.Left;
			InputRight.IsChecked = cc.Direction == SidebarDirection.Right;
			InputCanScroll.IsChecked = cc.CanScroll;
			InputAutoCheckUpdate.IsChecked = cc.AutoCheckUpdate;
			SelectAutoCheckRange.IsEnabled = App.CurrentUserConfig.AutoCheckUpdate;
			RefreshThemeSelect ();
			RefreshScreenSelect ();
			InputFocusTransparency.IsChecked = App.CurrentUserConfig.ForceTransparency;
			InputFocusTransparency.IsEnabled = DWMAPI.IsElderWindows ();
			{
				var loc = App.ProgramFolder.StringResources;
				string smallText = loc.SuitableResource ("CONFIG_SMALL", "Small");
				string mediumText = loc.SuitableResource ("CONFIG_MEDIUM", "Medium");
				string largeText = loc.SuitableResource ("CONFIG_LARGE", "Large");
				string customText = loc.SuitableResource ("CONFIG_CUSTOM", "Custom");
				var items = new List<KeyValuePair<string, string>>
				{
					new KeyValuePair<string, string>("Small", smallText),
					new KeyValuePair<string, string>("Medium", mediumText),
					new KeyValuePair<string, string>("Large", largeText),
					new KeyValuePair<string, string>("Custom", customText)
				};
				SelectWidth.ItemsSource = items;
				SelectWidth.DisplayMemberPath = "Value";
				SelectWidth.SelectedValuePath = "Key";
				var widthText = "";
				switch (cc.Width.ToString ())
				{
					case "100": widthText = "Small"; break;
					case "150": widthText = "Medium"; break;
					case "200": widthText = "Large"; break;
					default: widthText = "Custom"; break;
				}
				InputWidth.Value = (decimal)cc.Width;
				SelectWidth.SelectedValue = widthText;
				InputWidth.Enabled = (widthText == "Custom");
			}
			{

			}
			InitUpdateRangeSelect ();
		}
		private string GetUpdateResource (string key)
		{
			try { return App.ProgramFolder.StringResources.SuitableResource (key, key); } catch { return key; }
		}
		private void InitUpdateRangeSelect ()
		{
			initializingUpdateRange = true;
			try
			{
				const ulong day = 86400000UL;
				var items = new List<KeyValuePair<ulong, string>> ();
				items.Add (new KeyValuePair<ulong, string> (day, string.Format (GetUpdateResource ("CONFIG_UPDATE_DAY"), 1)));
				items.Add (new KeyValuePair<ulong, string> (day * 3, string.Format (GetUpdateResource ("CONFIG_UPDATE_DAY"), 3)));
				items.Add (new KeyValuePair<ulong, string> (day * 7, string.Format (GetUpdateResource ("CONFIG_UPDATE_WEEK"), 1)));
				items.Add (new KeyValuePair<ulong, string> (day * 14, string.Format (GetUpdateResource ("CONFIG_UPDATE_WEEK"), 2)));
				items.Add (new KeyValuePair<ulong, string> (day * 30, string.Format (GetUpdateResource ("CONFIG_UPDATE_MONTH"), 1)));
				items.Add (new KeyValuePair<ulong, string> (day * 90, string.Format (GetUpdateResource ("CONFIG_UPDATE_MONTH"), 3)));
				SelectAutoCheckRange.DisplayMemberPath = "Value";
				SelectAutoCheckRange.SelectedValuePath = "Key";
				SelectAutoCheckRange.ItemsSource = items;
				ulong current = App.CurrentUserConfig.UpdateCheckInterval;
				KeyValuePair<ulong, string> nearest = items [items.Count - 1];
				ulong bestDistance = ulong.MaxValue;
				foreach (var item in items)
				{
					ulong distance = item.Key >= current ? item.Key - current : current - item.Key;
					if (distance < bestDistance) { bestDistance = distance; nearest = item; }
				}
				SelectAutoCheckRange.SelectedValue = nearest.Key;
			}
			finally { initializingUpdateRange = false; }
		}
		private void RefreshThemeSelect ()
		{
			ListTheme.SelectionChanged -= ListTheme_SelectionChanged;
			ListTheme.ItemsSource = App.ThemeMgr.ValidThemes;
			string currentThemeName = App.ThemeMgr.CurrentUserTheme?.ThemeName;
			if (!string.IsNullOrWhiteSpace (currentThemeName))
			{
				ListTheme.SelectedValuePath = "ThemeName";
				ListTheme.SelectedValue = currentThemeName;
				var currTheme = App.ThemeMgr.CurrentUserTheme;
				LabelCurrentThemeText.Text = currTheme?.DisplayName;
				ImageCurrentThemeLogo.Source = currTheme?.LogoImage;
			}
			ListTheme.SelectionChanged -= ListTheme_SelectionChanged;
			ListTheme.SelectionChanged += ListTheme_SelectionChanged;
		}
		private void RefreshScreenSelect ()
		{
			SelectScreen.SelectionChanged -= SelectScreen_SelectionChanged;
			var items = new List<KeyValuePair<string, string>>
			{
				new KeyValuePair<string, string>("Primary",
					App.ProgramFolder.StringResources.SuitableResource("CONFIG_SCREEN_PRIMARY", "Primary Screen"))
			};
			items.AddRange (
				System.Windows.Forms.Screen.AllScreens.Select (screen => {
					// XP's Screen.DeviceName is padded with garbage after its NUL. Use the sanitized id for both the
					// dropdown key (persisted config) and its displayed text, and query the friendly name from that id.
					string deviceName = ScreenHelper.GetScreenDeviceName (screen);
					string friendlyName = ScreenHelper.GetScreenFriendlyName (screen);
					if (string.IsNullOrEmpty (friendlyName))
						friendlyName = deviceName;
					return new KeyValuePair<string, string> (
						deviceName,
						$"{friendlyName} ({deviceName})"
					);
				})
			);
			SelectScreen.DisplayMemberPath = "Value";
			SelectScreen.SelectedValuePath = "Key";
			SelectScreen.ItemsSource = items;
			string current = App.CurrentUserConfig.Screen ?? "Primary";
			SelectScreen.SelectedValue = current;
			if (SelectScreen.SelectedIndex < 0) SelectScreen.SelectedIndex = 0;
			SelectScreen.SelectionChanged -= SelectScreen_SelectionChanged;
			SelectScreen.SelectionChanged += SelectScreen_SelectionChanged;
		}
		public void RegisterEvents ()
		{
			UnregisterEvents ();
			InputAutoRun.Checked += InputAutoRun_CheckChanged;
			InputAutoRun.Unchecked += InputAutoRun_CheckChanged;
			InputTopmost.Checked += InputTopmost_CheckChanged;
			InputTopmost.Unchecked += InputTopmost_CheckChanged;
			InputAppBar.Checked += InputAppBar_CheckChanged;
			InputAppBar.Unchecked += InputAppBar_CheckChanged;
			InputOverlap.Checked += InputOverlap_CheckChanged;
			InputOverlap.Unchecked += InputOverlap_CheckChanged;
			SelectScreen.SelectionChanged += SelectScreen_SelectionChanged;
			InputLock.Checked += InputLock_CheckChanged;
			InputLock.Unchecked += InputLock_CheckChanged;
			InputCanScroll.Checked += InputCanScroll_CheckChanged;
			InputCanScroll.Unchecked += InputCanScroll_CheckChanged;
			SelectWidth.SelectionChanged += SelectWidth_SelectionChanged;
			InputWidth.ValueChanged += InputWidth_ValueChanged;
			InputLeft.Checked += InputLeft_Checked;
			InputRight.Checked += InputRight_Checked;
			ListTheme.SelectionChanged += ListTheme_SelectionChanged;
			InputFocusTransparency.Checked += InputFocusTransparency_CheckedChanged;
			InputFocusTransparency.Unchecked += InputFocusTransparency_CheckedChanged;
			InputAutoCheckUpdate.Checked += InputAutoCheckUpdate_CheckedChanged;
			InputAutoCheckUpdate.Unchecked += InputAutoCheckUpdate_CheckedChanged;
			SelectAutoCheckRange.SelectionChanged += SelectAutoCheckRange_SelectionChanged;
			ButtonCheckUpdate.Click += ButtonCheckUpdate_Click;
			ButtonUpdate.Click += ButtonUpdate_Click;
			ButtonUpdateCancel.Click += ButtonUpdateCancel_Click;
			UpdateHelper.UpdateTaskChanged += UpdateHelper_UpdateTaskChanged;
			SyncUpdateUiFromService ();
		}
		private void SelectAutoCheckRange_SelectionChanged (object sender, SelectionChangedEventArgs e)
		{
			if (initializingUpdateRange) return;
			if (SelectAutoCheckRange.SelectedItem is KeyValuePair<ulong, string>)
			{
				var selected = (KeyValuePair<ulong, string>) SelectAutoCheckRange.SelectedItem;
				App.CurrentUserConfig.UpdateCheckInterval = selected.Key;
				UpdateHelper.RefreshAutoCheckSchedule ();
			}
		}
		private void InputFocusTransparency_CheckedChanged (object sender, RoutedEventArgs e)
		{
			App.CurrentUserConfig.ForceTransparency = InputFocusTransparency.IsChecked ?? false;
		}
		private void InputRight_Checked (object sender, RoutedEventArgs e)
		{
			var cc = App.CurrentUserConfig;
			cc.Direction = SidebarDirection.Right;
		}
		private void InputLeft_Checked (object sender, RoutedEventArgs e)
		{
			var cc = App.CurrentUserConfig;
			cc.Direction = SidebarDirection.Left;
		}
		private void InputWidth_ValueChanged (object sender, EventArgs e)
		{
			var cc = App.CurrentUserConfig;
			if (SelectWidth.SelectedValue as string == "Custom")
			{
				cc.Width = (double)InputWidth.Value;
			}
		}
		private void SelectWidth_SelectionChanged (object sender, SelectionChangedEventArgs e)
		{
			var cc = App.CurrentUserConfig;
			string selectedKey = SelectWidth.SelectedValue as string;
			bool isCustom = (selectedKey == "Custom");
			InputWidth.Enabled = isCustom;
			switch (selectedKey)
			{
				case "Large":
					cc.Width = 200;
					break;
				default:
				case "Medium":
					cc.Width = 150;
					break;
				case "Small":
					cc.Width = 100;
					break;
				case "Custom":
					cc.Width = (double)InputWidth.Value;
					break;
			}
		}
		private void InputCanScroll_CheckChanged (object sender, RoutedEventArgs e)
		{
			App.CurrentUserConfig.CanScroll = InputCanScroll.IsChecked ?? false;
		}
		private void InputLock_CheckChanged (object sender, RoutedEventArgs e)
		{
			App.CurrentUserConfig.Locked = InputLock.IsChecked ?? false;
		}
		private void SelectScreen_SelectionChanged (object sender, SelectionChangedEventArgs e)
		{
			if (SelectScreen.SelectedItem == null) return;
			var selected = (KeyValuePair<string, string>)SelectScreen.SelectedItem;
			string screenId = selected.Key;
			if (App.CurrentUserConfig.Screen != screenId)
			{
				App.CurrentUserConfig.Screen = screenId;
			}
		}
		private void InputOverlap_CheckChanged (object sender, RoutedEventArgs e)
		{
			App.CurrentUserConfig.OverlapTaskbar = InputOverlap.IsChecked ?? false;
		}
		private void InputAppBar_CheckChanged (object sender, RoutedEventArgs e)
		{
			App.CurrentUserConfig.OccupyWorkingArea = InputAppBar.IsChecked ?? false;
		}
		private void InputTopmost_CheckChanged (object sender, RoutedEventArgs e)
		{
			App.CurrentUserConfig.Topmost = InputTopmost.IsChecked ?? false;
		}
		private void InputAutoRun_CheckChanged (object sender, RoutedEventArgs e)
		{
			App.CurrentUserConfig.AutoRun = InputAutoRun.IsChecked ?? false;
		}
		public void UnregisterEvents ()
		{
			InputAutoRun.Checked -= InputAutoRun_CheckChanged;
			InputAutoRun.Unchecked -= InputAutoRun_CheckChanged;
			InputTopmost.Checked -= InputTopmost_CheckChanged;
			InputTopmost.Unchecked -= InputTopmost_CheckChanged;
			InputAppBar.Checked -= InputAppBar_CheckChanged;
			InputAppBar.Unchecked -= InputAppBar_CheckChanged;
			InputOverlap.Checked -= InputOverlap_CheckChanged;
			InputOverlap.Unchecked -= InputOverlap_CheckChanged;
			SelectScreen.SelectionChanged -= SelectScreen_SelectionChanged;
			InputLock.Checked -= InputLock_CheckChanged;
			InputLock.Unchecked -= InputLock_CheckChanged;
			InputCanScroll.Checked -= InputCanScroll_CheckChanged;
			InputCanScroll.Unchecked -= InputCanScroll_CheckChanged;
			SelectWidth.SelectionChanged -= SelectWidth_SelectionChanged;
			InputWidth.ValueChanged -= InputWidth_ValueChanged;
			InputLeft.Checked -= InputLeft_Checked;
			InputRight.Checked -= InputRight_Checked;
			ListTheme.SelectionChanged -= ListTheme_SelectionChanged;
			InputAutoCheckUpdate.Checked -= InputAutoCheckUpdate_CheckedChanged;
			InputAutoCheckUpdate.Unchecked -= InputAutoCheckUpdate_CheckedChanged;
			SelectAutoCheckRange.SelectionChanged -= SelectAutoCheckRange_SelectionChanged;
			ButtonCheckUpdate.Click -= ButtonCheckUpdate_Click;
			ButtonUpdate.Click -= ButtonUpdate_Click;
			ButtonUpdateCancel.Click -= ButtonUpdateCancel_Click;
			UpdateHelper.UpdateTaskChanged -= UpdateHelper_UpdateTaskChanged;
		}
		private void Window_Loaded (object sender, RoutedEventArgs e)
		{
			RegisterEvents ();
			Utilities.ReleaseLargeResourcesAsync ();
		}
		private void Window_Closed (object sender, EventArgs e)
		{
			configWindowClosed = true;
			UnregisterEvents ();
			Utilities.ReleaseLargeResourcesAsync ();
		}
		private void TabControl_SelectionChanged (object sender, SelectionChangedEventArgs e)
		{
			Utilities.ReleaseLargeResourcesAsync ();
		}
		private void LinkProject_Click (object sender, RoutedEventArgs e)
		{
			Process.Start ("https://github.com/windowsmodern/sidebar");
		}
		private void LinkLicense_Click (object sender, RoutedEventArgs e)
		{
			Process.Start (System.IO.Path.Combine (App.ProgramFolder.FolderPath, App.ProgramFolder.StringResources.SuitableResource ("SIDEBAR_LICENSEFILE")));
		}
		private void ListTheme_SelectionChanged (object sender, SelectionChangedEventArgs e)
		{
			if (ListTheme.SelectedItem is Theme)
			{
				var selectedTheme = ListTheme.SelectedItem as Theme;
				LabelCurrentThemeText.Text = selectedTheme?.DisplayName;
				ImageCurrentThemeLogo.Source = selectedTheme?.LogoImage;
				App.ThemeMgr.SetCurrentUserTheme (selectedTheme);
				ThemeManager.Apply (selectedTheme);
			}
		}
		private void InputAutoCheckUpdate_CheckedChanged (object sender, RoutedEventArgs e)
		{
			App.CurrentUserConfig.AutoCheckUpdate = InputAutoCheckUpdate.IsChecked ?? false;
			SelectAutoCheckRange.IsEnabled = App.CurrentUserConfig.AutoCheckUpdate;
			UpdateHelper.RefreshAutoCheckSchedule ();
		}

		#region Update
		public void ShowUpdateTab (bool startUpdate)
		{
			if (configWindowClosed) return;
			HeaderUpdate.IsSelected = true;
			try { Activate (); } catch { }
			// A Notification only guides the user here. Updating always remains an explicit action in this window.
			SyncUpdateUiFromService ();
		}
		private void SyncUpdateUiFromService ()
		{
			var state = UpdateHelper.CurrentUpdateTask;
			if (state != null) ApplyUpdateTaskState (state, false);
		}
		private void UpdateHelper_UpdateTaskChanged (object sender, UpdateTaskChangedEventArgs e)
		{
			if (configWindowClosed || e == null || e.State == null) return;
			if (Dispatcher.CheckAccess ()) ApplyUpdateTaskState (e.State, true);
			else
			{
				try
				{
					Dispatcher.BeginInvoke (new Action (() => {
						if (!configWindowClosed) ApplyUpdateTaskState (e.State, true);
					}));
				}
				catch { }
			}
		}
		private void ApplyUpdateTaskState (UpdateTaskState state, bool liveEvent)
		{
			if (state == null || configWindowClosed) return;
			if (state.TaskId < displayedUpdateTaskId) return;
			bool isNewTask = state.TaskId != displayedUpdateTaskId;
			if (isNewTask)
			{
				displayedUpdateTaskId = state.TaskId;
				pendingInstallerPath = null;
				if (state.Kind == UpdateTaskKind.Check)
				{
					lastUpdateCheckResult = null;
					BlockUpdateInfoPart.Visibility = Visibility.Collapsed;
				}
			}
			if (state.Result != null && state.Kind == UpdateTaskKind.Download) lastUpdateCheckResult = state.Result;
			updateOperationActive = state.IsActive;
			if (state.IsActive)
			{
				// During any active update task only BlockUpdatingPart is shown.
				BlockUpdateInfoPart.Visibility = Visibility.Collapsed;
				BlockUpdatingPart.Visibility = Visibility.Visible;
				if (state.Kind == UpdateTaskKind.Check)
				{
					if (isNewTask)
					{
						ProgressUpdate.IsIndeterminate = true;
						ProgressUpdate.Value = 0;
						TextUpdateState.Text = GetUpdateResource ("CONFIG_UPDATE_STATUS_FETCHING");
					}
				}
				else if (state.Kind == UpdateTaskKind.Download)
				{
					if (state.Phase == UpdateTaskPhase.Canceling)
					{
						ProgressUpdate.IsIndeterminate = true;
						TextUpdateState.Text = GetUpdateResource ("CONFIG_UPDATE_STATUS_CANCELING");
					}
					else
					{
						OnUpdateProgress (new UpdateDownloadProgress {
							Stage = state.Phase == UpdateTaskPhase.Verifying ? UpdateProgressStage.Verifying : UpdateProgressStage.Downloading,
							AssetName = state.AssetName,
							BytesReceived = state.BytesReceived,
							TotalBytes = state.TotalBytes,
							SpeedBytesPerSecond = state.SpeedBytesPerSecond,
							Elapsed = state.Elapsed,
							EstimatedRemaining = state.EstimatedRemaining
						});
					}
				}
				RefreshUpdateButtons ();
				return;
			}
			if (state.Kind == UpdateTaskKind.Check)
			{
				BlockUpdatingPart.Visibility = Visibility.Collapsed;
				if (state.Phase == UpdateTaskPhase.Failed)
				{
					if (liveEvent)
					{
						openSdkAfterCheck = false;
						ShowUpdateError (GetUpdateResource ("CONFIG_UPDATE_ERROR_CHECK_TITLE"), state.Error);
					}
				}
				else if (state.Result != null)
				{
					try { ApplyUpdateCheckResult (state.Result); }
					catch (Exception ex) { if (liveEvent) ShowUpdateError (GetUpdateResource ("CONFIG_UPDATE_ERROR_CHECK_TITLE"), ex); }
					if (openSdkAfterCheck && state.Result != null)
					{
						openSdkAfterCheck = false;
						RefreshUpdateButtons ();
						OpenLatestSdkDownload ();
						return;
					}
				}
				RefreshUpdateButtons ();
				return;
			}
			if (state.Kind == UpdateTaskKind.Download)
			{
				if (state.Phase == UpdateTaskPhase.InstallerReady)
				{
					pendingInstallerPath = state.InstallerPath;
					ProgressUpdate.IsIndeterminate = false;
					ProgressUpdate.Value = 100;
					// The downloaded update is ready to install: show only the update status until installation begins.
					BlockUpdateInfoPart.Visibility = Visibility.Collapsed;
					BlockUpdatingPart.Visibility = Visibility.Visible;
					TextUpdateState.Text = GetUpdateResource ("CONFIG_UPDATE_STATUS_SHUTDOWN");
					RefreshUpdateButtons ();
					// UpdateHelper shows the downloaded notification; installation only continues when the user presses Update.
				}
				else if (state.Phase == UpdateTaskPhase.Canceled)
				{
					pendingInstallerPath = null;
					BlockUpdateInfoPart.Visibility = Visibility.Collapsed;
					BlockUpdatingPart.Visibility = Visibility.Collapsed;
					RefreshUpdateButtons ();
				}
				else if (state.Phase == UpdateTaskPhase.Failed)
				{
					BlockUpdatingPart.Visibility = Visibility.Collapsed;
					if (liveEvent) ShowUpdateError (GetUpdateResource ("CONFIG_UPDATE_ERROR_DOWNLOAD_TITLE"), state.Error);
					RefreshUpdateButtons ();
				}
				return;
			}
			RefreshUpdateButtons ();
		}
		private void RefreshUpdateButtons ()
		{
			if (ButtonUpdate == null) return;
			ButtonCheckUpdate.IsEnabled = !updateOperationActive && !configWindowClosed;
			LinkDownloadSDK.IsEnabled = !updateOperationActive && !configWindowClosed;
			LinkReleasePage.IsEnabled = !updateOperationActive && !configWindowClosed;
			bool updateReady = lastUpdateCheckResult != null && lastUpdateCheckResult.IsUpdateAvailable;
			bool installerWaiting = !string.IsNullOrEmpty (pendingInstallerPath) && File.Exists (pendingInstallerPath);
			ButtonUpdate.IsEnabled = !updateOperationActive && !configWindowClosed && (updateReady || installerWaiting);
			var task = UpdateHelper.CurrentUpdateTask;
			bool cancelActiveDownload = !configWindowClosed && task.IsActive && task.Kind == UpdateTaskKind.Download;
			bool cancelReadyUpdate = !configWindowClosed && !task.IsActive && task.Kind == UpdateTaskKind.Download && task.Phase == UpdateTaskPhase.InstallerReady;
			ButtonUpdateCancel.Visibility = (cancelActiveDownload || cancelReadyUpdate) ? Visibility.Visible : Visibility.Collapsed;
			ButtonUpdateCancel.IsEnabled = (cancelActiveDownload || cancelReadyUpdate) && task.Phase != UpdateTaskPhase.Canceling;
		}
		private void OnUpdateProgress (UpdateDownloadProgress progress)
		{
			if (configWindowClosed || progress == null) return;
			BlockUpdatingPart.Visibility = Visibility.Visible;
			if (progress.Stage == UpdateProgressStage.Verifying)
			{
				ProgressUpdate.IsIndeterminate = true;
				TextUpdateState.Text = GetUpdateResource ("CONFIG_UPDATE_STATUS_VERIFYING");
				return;
			}
			string format = GetUpdateResource ("CONFIG_UPDATE_STATUS_DOWNLOADING");
			string speed = FormatSpeed (progress.SpeedBytesPerSecond);
			string received = FormatByteCount (progress.BytesReceived).Replace (" ", string.Empty);
			if (progress.TotalBytes > 0)
			{
				ProgressUpdate.IsIndeterminate = false;
				ProgressUpdate.Value = progress.Percentage;
				string total = FormatByteCount (progress.TotalBytes);
				string detail = string.Format (CultureInfo.InvariantCulture, GetUpdateResource ("CONFIG_UPDATE_DOWNLOAD_DETAIL"),
					progress.Percentage.ToString ("0", CultureInfo.InvariantCulture), speed, received, total);
				TextUpdateState.Text = string.Format (format, detail);
			}
			else
			{
				ProgressUpdate.IsIndeterminate = true;
				TextUpdateState.Text = string.Format (format, speed + ", " + received);
			}
		}
		private static string FormatSpeed (double bytesPerSecond)
		{
			if (double.IsNaN (bytesPerSecond) || double.IsInfinity (bytesPerSecond) || bytesPerSecond <= 0) return "-- B/s";
			if (bytesPerSecond >= 1073741824.0) return (bytesPerSecond / 1073741824.0).ToString ("0.00", CultureInfo.InvariantCulture) + " GB/s";
			if (bytesPerSecond >= 1048576.0) return (bytesPerSecond / 1048576.0).ToString ("0.00", CultureInfo.InvariantCulture) + " MB/s";
			if (bytesPerSecond >= 1024.0) return (bytesPerSecond / 1024.0).ToString ("0.0", CultureInfo.InvariantCulture) + " KB/s";
			return bytesPerSecond.ToString ("0", CultureInfo.InvariantCulture) + " B/s";
		}
		private static string FormatByteCount (long bytes)
		{
			if (bytes < 0) bytes = 0;
			if (bytes >= 1048576) return (bytes / 1048576.0).ToString ("0.0", CultureInfo.InvariantCulture) + " MB";
			if (bytes >= 1024) return (bytes / 1024.0).ToString ("0.0", CultureInfo.InvariantCulture) + " KB";
			return bytes.ToString (CultureInfo.InvariantCulture) + " B";
		}
		private void ApplyUpdateCheckResult (UpdateCheckResult result)
		{
			if (result == null || result.LatestMain == null) throw new UpdateHelperException (GetUpdateResource ("CONFIG_UPDATE_ERROR_NO_MAIN_RELEASE"));
			lastUpdateCheckResult = result;
			pendingInstallerPath = null;
			BlockUpdatingPart.Visibility = Visibility.Collapsed;
			BlockUpdateInfoPart.Visibility = Visibility.Visible;
			TextNewUpdateState.Text = result.IsUpdateAvailable
				? GetUpdateResource ("CONFIG_UPDATE_NEEDUPDATE")
				: GetUpdateResource ("CONFIG_UPDATE_NONEEDUPDATE");
			TextLastestUpdateVersion.Text = string.Format (GetUpdateResource ("CONFIG_UPDATE_LASTESTVER"), result.LatestMain.DisplayVersion);
			string date = result.LatestMain.PublishedAt == DateTime.MinValue
				? string.Empty
				: result.LatestMain.PublishedAt.ToLocalTime ().ToString ("yyyy.MM.dd HH:mm:ss", CultureInfo.InvariantCulture);
			TextLastestReleaseDate.Text = string.Format (GetUpdateResource ("CONFIG_UPDATE_RELEASEDATE"), date);
			try { MarkdownRelease.Markdown = result.LatestMain.Body ?? string.Empty; } catch { }
			RefreshUpdateButtons ();
		}
		private void ShowUpdateError (string title, Exception ex)
		{
			string message = ex == null ? string.Empty : ex.Message;
			if (ex != null && ex.InnerException != null && !string.IsNullOrEmpty (ex.InnerException.Message) &&
				(message ?? string.Empty).IndexOf (ex.InnerException.Message, StringComparison.Ordinal) < 0)
				message += "\n" + ex.InnerException.Message;
			try { MessageBox.Show (this, message + string.Format (GetUpdateResource ("CONFIG_UPDATE_ERROR_RELEASEPAGE"), UpdateHelper.ReleasesPageUrl), title, MessageBoxButton.OK, MessageBoxImage.Error); } catch { }
		}
		private void RunUpdateCheckAsync ()
		{
			if (configWindowClosed || UpdateHelper.IsUpdateTaskActive) return;
			openSdkAfterCheck = false;
			// The shared helper silently drops the request if a background task grabbed the slot first.
			UpdateHelper.TryStartCheck (false);
		}
		private void ButtonCheckUpdate_Click (object sender, RoutedEventArgs e)
		{
			RunUpdateCheckAsync ();
		}
		private void ButtonUpdate_Click (object sender, RoutedEventArgs e)
		{
			RunUpdateDownloadAsync ();
		}
		private void ButtonUpdateCancel_Click (object sender, RoutedEventArgs e)
		{
			if (configWindowClosed) return;
			// Active download/verification: cancel it. Ready update: discard the downloaded installer and its version record.
			UpdateHelper.TryCancelUpdate ();
		}
		private void RunUpdateDownloadAsync ()
		{
			if (configWindowClosed || UpdateHelper.IsUpdateTaskActive) return;
			if (string.IsNullOrEmpty (pendingInstallerPath) || !File.Exists (pendingInstallerPath))
			{
				// A verified download survives restarts; recover its actual file before offering to install it again.
				string readyPath;
				DownloadedUpdateRecord readyRecord;
				if (UpdateHelper.TryGetReadyUpdateInstaller (out readyPath, out readyRecord))
					pendingInstallerPath = readyPath;
			}
			if (!string.IsNullOrEmpty (pendingInstallerPath) && File.Exists (pendingInstallerPath))
			{
				ConfirmAndInstallUpdate ();
				return;
			}
			var result = lastUpdateCheckResult;
			if (result == null || !result.IsUpdateAvailable || result.LatestMain == null) return;
			var release = result.LatestMain;
			var asset = UpdateHelper.FindMainAsset (release);
			if (asset == null)
			{
				ShowUnsupportedArchitecture (release);
				return;
			}
			// Download/verification runs in UpdateHelper and survives closing this window. A second request is dropped.
			UpdateHelper.TryStartDownloadMain ();
		}
		private void ShowUnsupportedArchitecture (UpdateReleaseInfo release)
		{
			string unknown = GetUpdateResource ("CONFIG_UPDATE_ARCH_UNKNOWN");
			string architecture = UpdateHelper.GetNativeArchitecture () ?? unknown;
			string expected = UpdateHelper.GetExpectedMainAssetName () ?? unknown;
			string url = release != null && !string.IsNullOrWhiteSpace (release.HtmlUrl) ? release.HtmlUrl : UpdateHelper.ReleasesPageUrl;
			string message = string.Format (GetUpdateResource ("CONFIG_UPDATE_UNSUPPORTED_ARCH"), architecture, expected, url);
			var answer = MessageBox.Show (this, message, GetUpdateResource ("CONFIG_UPDATE"), MessageBoxButton.YesNo, MessageBoxImage.Warning);
			if (answer == MessageBoxResult.Yes) TryOpenUrl (url);
		}
		private void ConfirmAndInstallUpdate ()
		{
			string path = pendingInstallerPath;
			if (string.IsNullOrWhiteSpace (path) || !File.Exists (path))
			{
				pendingInstallerPath = null;
				RefreshUpdateButtons ();
				return;
			}
			string message = GetUpdateResource ("CONFIG_UPDATE_CONFIRM_INSTALL_CONTENT");
			var answer = MessageBox.Show (this, message, GetUpdateResource ("CONFIG_UPDATE_CONFIRM_INSTALL_TITLE"), MessageBoxButton.YesNo, MessageBoxImage.Question);
			if (answer != MessageBoxResult.Yes) return;
			try
			{
				UpdateHelper.StartInstaller (path);
				configWindowClosed = true;
				Close ();
				if (Application.Current != null) Application.Current.Shutdown ();
			}
			catch (Exception ex)
			{
				configWindowClosed = false;
				ShowUpdateError (GetUpdateResource ("CONFIG_UPDATE_ERROR_START_INSTALLER_TITLE"), ex);
			}
		}
		private void TryOpenUrl (string url)
		{
			try { UpdateHelper.OpenUrl (url); }
			catch (Exception ex) { ShowUpdateError (GetUpdateResource ("CONFIG_UPDATE_ERROR_OPEN_URL_TITLE"), ex); }
		}
		private void LinkDownloadSDK_Click (object sender, RoutedEventArgs e)
		{
			if (configWindowClosed || updateOperationActive || UpdateHelper.IsUpdateTaskActive) return;
			if (lastUpdateCheckResult == null || lastUpdateCheckResult.LatestSdk == null)
			{
				openSdkAfterCheck = true;
				if (!UpdateHelper.TryStartCheck (false)) openSdkAfterCheck = false;
				return;
			}
			OpenLatestSdkDownload ();
		}
		private void OpenLatestSdkDownload ()
		{
			if (configWindowClosed || updateOperationActive || UpdateHelper.IsUpdateTaskActive) return;
			var result = lastUpdateCheckResult;
			if (result == null || result.LatestSdk == null)
			{
				if (result != null) ShowUpdateError (GetUpdateResource ("CONFIG_UPDATE_ERROR_SDK_TITLE"), new UpdateHelperException (GetUpdateResource ("CONFIG_UPDATE_ERROR_SDK_NOT_FOUND")));
				return;
			}
			var release = result.LatestSdk;
			var asset = UpdateHelper.FindSdkAsset (release);
			string url = asset != null && !string.IsNullOrWhiteSpace (asset.BrowserDownloadUrl)
				? asset.BrowserDownloadUrl
				: release.HtmlUrl;
			if (string.IsNullOrWhiteSpace (url)) url = UpdateHelper.ReleasesPageUrl;
			// The SDK is a developer archive: let the default browser handle the download.
			TryOpenUrl (url);
		}
		private void LinkReleasePage_Click (object sender, RoutedEventArgs e)
		{
			string url = UpdateHelper.ReleasesPageUrl;
			if (lastUpdateCheckResult != null && lastUpdateCheckResult.LatestMain != null && !string.IsNullOrWhiteSpace (lastUpdateCheckResult.LatestMain.HtmlUrl))
				url = lastUpdateCheckResult.LatestMain.HtmlUrl;
			TryOpenUrl (url);
		}
		#endregion
	}
}

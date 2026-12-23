using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Win32.SyncCenter;

namespace WindowsModern.Sync
{
    /// <summary>
    /// 响应式的同步项视图模型。
    /// 表示同步中心根节点下的直接子节点（同步处理器，例如“脱机文件”“脱机 Web 页”）。
    /// </summary>
    public sealed class SyncItemViewModel : INotifyPropertyChanged, IDisposable
    {
        private string _name;
        private ImageSource _icon;
        private ImageSource _icon32;
        private string _statusType;
        private string _statusText;
        private string _detail;
        private double _progress;
        private bool _isSyncing;
        private bool _isShowingResult;
        private SyncSeverity _lastSeverity = SyncSeverity.None;
        private Visibility _errorImageVisibility = Visibility.Collapsed;
        private Visibility _warnImageVisibility = Visibility.Collapsed;
        private string _lastSyncText;
        private Visibility _lastSyncTextVisibility = Visibility.Collapsed;
        private string _handlerName;
        private bool _isModern;
        private string _typeLabel;
        private string _comment;
        private bool _disposed;
        private HandlerSnapshot _handler;
        private readonly SyncCenterViewModel _owner;
        private readonly RelayCommand _command;
        private ContextMenu _tileContextMenu;
        private ContextMenu _flyoutContextMenu;

        public event PropertyChangedEventHandler PropertyChanged;

        internal SyncItemViewModel(SyncCenterViewModel owner, HandlerSnapshot handler)
        {
            if (handler == null) throw new ArgumentNullException("handler");
            _owner = owner;
            _command = new RelayCommand(ExecutePrimaryCommand, CanExecutePrimaryCommand);
            HandlerKey = !string.IsNullOrEmpty(handler.HandlerKey) ? handler.HandlerKey : handler.Clsid.ToString("D");
            Key = HandlerKey;
            _handler = handler;
            ApplyHandlerSnapshot(handler, true);
        }

        public string Key { get; private set; }
        public string HandlerKey { get; private set; }

        public string HandlerName
        {
            get { return _handlerName; }
            private set { SetField(ref _handlerName, value ?? "", "HandlerName"); }
        }

        public string Name
        {
            get { return _name; }
            private set { SetField(ref _name, value ?? "", "Name"); }
        }

        public ImageSource Icon
        {
            get { return _icon; }
            private set
            {
                if (SetField(ref _icon, value, "Icon") && _icon32 == null) OnPropertyChanged("Icon32");
            }
        }

        public ImageSource Icon32
        {
            get { return _icon32 ?? _icon; }
        }

        public bool IsModern
        {
            get { return _isModern; }
            private set { SetField(ref _isModern, value, "IsModern"); }
        }

        public string TypeLabel
        {
            get { return _typeLabel; }
            private set { SetField(ref _typeLabel, value ?? "", "TypeLabel"); }
        }

        public string Comment
        {
            get { return _comment; }
            private set { SetField(ref _comment, value ?? "", "Comment"); }
        }

        public string StatusType
        {
            get { return _statusType; }
            private set { SetField(ref _statusType, value ?? "", "StatusType"); }
        }

        public string StatusText
        {
            get { return _statusText; }
            private set { SetField(ref _statusText, value ?? "", "StatusText"); }
        }

        public string Detail
        {
            get { return _detail; }
            private set { SetField(ref _detail, value ?? "", "Detail"); }
        }

        public double Progress
        {
            get { return _progress; }
            private set { SetField(ref _progress, value, "Progress"); }
        }

        public bool IsSyncing
        {
            get { return _isSyncing; }
            private set
            {
                if (SetField(ref _isSyncing, value, "IsSyncing"))
                {
                    OnPropertyChanged("FlyoutProgressBarVisibility");
                    OnPropertyChanged("CommandButtonText");
                    if (_command != null) _command.RaiseCanExecuteChanged();
                }
            }
        }

        public string CommandButtonText
        {
            get { return GetLocalizedString(_isSyncing ? "TILE_SYNC_STOP" : "TILE_SYNC_START"); }
        }

        public ICommand Command
        {
            get { return _command; }
        }

        public object CommandParameter
        {
            get { return this; }
        }

        public ContextMenu TileContextMenu
        {
            get
            {
                if (_disposed) return null;
                if (_tileContextMenu == null) _tileContextMenu = CreateContextMenu();
                return _tileContextMenu;
            }
        }

        public ContextMenu FlyoutContextMenu
        {
            get
            {
                if (_disposed) return null;
                if (_flyoutContextMenu == null) _flyoutContextMenu = CreateContextMenu();
                return _flyoutContextMenu;
            }
        }

        public Visibility FlyoutProgressBarVisibility
        {
            get { return (_isSyncing || _isShowingResult) ? Visibility.Visible : Visibility.Collapsed; }
        }

        public Visibility ErrorImageVisibility
        {
            get { return _errorImageVisibility; }
            private set { SetField(ref _errorImageVisibility, value, "ErrorImageVisibility"); }
        }

        public Visibility WarnImageVisibility
        {
            get { return _warnImageVisibility; }
            private set { SetField(ref _warnImageVisibility, value, "WarnImageVisibility"); }
        }

        public string LastSyncText
        {
            get { return _lastSyncText; }
            private set
            {
                if (SetField(ref _lastSyncText, value ?? "", "LastSyncText")) RefreshDisplayState();
            }
        }

        public Visibility LastSyncTextVisibility
        {
            get { return _lastSyncTextVisibility; }
            private set { SetField(ref _lastSyncTextVisibility, value, "LastSyncTextVisibility"); }
        }

        public bool IsDisposed
        {
            get { return _disposed; }
        }

        internal HandlerSnapshot Handler { get { return _handler; } }

        internal void UpdateSnapshot(HandlerSnapshot handler)
        {
            if (_disposed || handler == null) return;
            _handler = handler;
            ApplyHandlerSnapshot(handler, false);
        }

        private void ApplyHandlerSnapshot(HandlerSnapshot handler, bool initialize)
        {
            if (handler == null) return;

            HandlerName = handler.Name ?? "";
            IsModern = handler.IsModern;
            TypeLabel = handler.TypeLabel;
            Comment = handler.Comment;

            string name = handler.Name;
            if (string.IsNullOrEmpty(name)) name = handler.ComHandlerName;
            if (string.IsNullOrEmpty(name)) name = handler.HandlerId;
            if (string.IsNullOrEmpty(name)) name = handler.Clsid.ToString("B");
            Name = name;

            ImageSource icon = ToImageSource(handler.Icon);
            if (icon == null && handler.Items != null)
            {
                foreach (ItemSnapshot child in handler.Items)
                {
                    if (child == null || child.Icon == null) continue;
                    icon = ToImageSource(child.Icon);
                    if (icon != null) break;
                }
            }
            // Prefer the largest available handler bitmap so WPF can downscale it
            // cleanly at 32 DIP on high-DPI Windows 8.1/10 displays.
            ImageSource icon32 = ToImageSource(handler.IconHighRes) ?? ToImageSource(handler.Icon32);
            if (icon == null && icon32 == null)
            {
                try { icon = ToImageSource(IconUtil.GetFallbackBitmap(16)); }
                catch { icon = null; }
                try { icon32 = ToImageSource(IconUtil.GetFallbackBitmap(32)); }
                catch { icon32 = null; }
            }
            if (icon != null || initialize) Icon = icon;
            SetIcon32(icon32);

            LastSyncText = GetLastSyncText(handler);
            RefreshDisplayState();
        }

        private static string GetLastSyncText(HandlerSnapshot handler)
        {
            DateTime? timestamp = GetLastSyncTimestamp(handler);
            if (!timestamp.HasValue) return "";

            string value;
            try
            {
                value = SyncTimeFormatter.Format(timestamp.Value, LookupLocalizedResource);
            }
            catch
            {
                try { value = timestamp.Value.ToLocalTime().ToString("g", CultureInfo.CurrentCulture); }
                catch { value = timestamp.Value.ToString("g", CultureInfo.CurrentCulture); }
            }
            if (string.IsNullOrEmpty(value)) return "";

            string prefixTemplate = LookupLocalizedResource("TILE_SYNC_LASTSYNC");
            if (!string.IsNullOrEmpty(prefixTemplate))
            {
                try { return string.Format(CultureInfo.CurrentCulture, prefixTemplate, value); }
                catch (FormatException) { }
            }
            return value;
        }

        private void SetIcon32(ImageSource value)
        {
            if (ReferenceEquals(_icon32, value)) return;
            _icon32 = value;
            OnPropertyChanged("Icon32");
        }

        private static DateTime? GetLastSyncTimestamp(HandlerSnapshot handler)
        {
            if (handler == null) return null;
            if (handler.LastSyncUtc.HasValue) return handler.LastSyncUtc;

            DateTime? latestUtc = null;
            if (handler.Items != null)
            {
                foreach (ItemSnapshot item in handler.Items)
                {
                    if (item == null || !item.LastUpdateUtc.HasValue) continue;
                    if (!latestUtc.HasValue || item.LastUpdateUtc.Value > latestUtc.Value) latestUtc = item.LastUpdateUtc;
                }
            }
            return latestUtc;
        }

        private static string LookupLocalizedResource(string resourceId)
        {
            try
            {
                string value = Tile.Instance?.GetStringValue(resourceId);
                if (!string.IsNullOrEmpty(value) && !string.Equals(value, resourceId, StringComparison.Ordinal)) return value;
            }
            catch
            {
            }
            return null;
        }

        internal void RefreshLastSyncText()
        {
            if (_disposed || _handler == null) return;
            LastSyncText = GetLastSyncText(_handler);
        }

        internal void BeginSyncing()
        {
            if (_disposed) return;
            ApplyAggregateState("PENDING", "等待同步", "", 0, false, SyncSeverity.None);
        }

        internal void ApplyAggregateState(string statusType, string statusText, string detail, double progressPercent, bool isTerminal, SyncSeverity severity)
        {
            if (_disposed) return;
            StatusType = statusType ?? "";
            StatusText = statusText ?? "";
            Detail = detail ?? "";

            double value = progressPercent;
            if (double.IsNaN(value) || double.IsInfinity(value)) value = 0;
            if (value < 0) value = 0;
            if (value > 100) value = 100;
            Progress = value;
            _lastSeverity = severity;
            if (isTerminal)
            {
                _isShowingResult = true;
                IsSyncing = false;
            }
            else
            {
                _isShowingResult = false;
                IsSyncing = true;
            }
            RefreshDisplayState();
        }

        internal void MarkTerminalFallback(string statusType, string statusText, SyncSeverity severity)
        {
            if (_disposed) return;
            StatusType = statusType ?? "UNKNOWN";
            StatusText = statusText ?? "";
            Progress = 100;
            _lastSeverity = severity;
            _isShowingResult = true;
            IsSyncing = false;
            RefreshDisplayState();
        }

        internal void EndResultDisplay()
        {
            if (_disposed) return;
            if (_isSyncing || !_isShowingResult) return;
            _isShowingResult = false;
            RefreshDisplayState();
        }

        private void RefreshDisplayState()
        {
            if (_disposed) return;
            if (_isSyncing)
            {
                LastSyncTextVisibility = Visibility.Collapsed;
                ErrorImageVisibility = Visibility.Hidden;
                WarnImageVisibility = Visibility.Hidden;
            }
            else if (_isShowingResult)
            {
                LastSyncTextVisibility = Visibility.Collapsed;
                ErrorImageVisibility = _lastSeverity == SyncSeverity.Error ? Visibility.Visible : Visibility.Hidden;
                WarnImageVisibility = _lastSeverity == SyncSeverity.Warning ? Visibility.Visible : Visibility.Hidden;
            }
            else
            {
                LastSyncTextVisibility = string.IsNullOrEmpty(_lastSyncText) ? Visibility.Collapsed : Visibility.Visible;
                ErrorImageVisibility = Visibility.Collapsed;
                WarnImageVisibility = Visibility.Collapsed;
            }
            OnPropertyChanged("FlyoutProgressBarVisibility");
        }

        private static ImageSource ToImageSource(Bitmap bitmap)
        {
            if (bitmap == null) return null;
            try
            {
                using (var stream = new MemoryStream())
                {
                    bitmap.Save(stream, ImageFormat.Png);
                    stream.Position = 0;
                    var image = new BitmapImage();
                    image.BeginInit();
                    image.CacheOption = BitmapCacheOption.OnLoad;
                    image.StreamSource = stream;
                    image.EndInit();
                    image.Freeze();
                    return image;
                }
            }
            catch
            {
                return null;
            }
        }

        internal void RaiseCommandStateChanged()
        {
            if (_disposed) return;
            if (_command != null) _command.RaiseCanExecuteChanged();
        }

        private bool CanExecutePrimaryCommand(object parameter)
        {
            if (_disposed || _owner == null) return false;
            return _isSyncing ? _owner.CanStopItem(this) : _owner.CanSyncItem(this);
        }

        private void ExecutePrimaryCommand(object parameter)
        {
            if (_disposed || _owner == null) return;
            if (_isSyncing) _owner.StopItem(this);
            else _owner.SyncItem(this);
        }

        private static string GetLocalizedString(string resourceId)
        {
            try
            {
                string value = Tile.Instance?.GetStringValue(resourceId);
                if (!string.IsNullOrEmpty(value)) return value;
            }
            catch
            {
            }
            return resourceId;
        }

        private ContextMenu CreateContextMenu()
        {
            var menu = new ContextMenu();
            AddMenuItem(menu, "TILE_SYNC_OPEN", "OpenItem", delegate(object sender, RoutedEventArgs e)
            {
                if (_owner != null) _owner.OpenItem(this);
            });
            AddMenuItem(menu, "TILE_SYNC_EXPLORE", "ExploreItem", delegate(object sender, RoutedEventArgs e)
            {
                if (_owner != null) _owner.ExploreItem(this);
            });
            AddMenuItem(menu, "TILE_SYNC_SYNCHRONIZE", "SynchronizeItem", delegate(object sender, RoutedEventArgs e)
            {
                if (_owner != null) _owner.SyncItem(this);
            });
            AddMenuItem(menu, "TILE_SYNC_STOPSYNCHRONIZING", "StopItem", delegate(object sender, RoutedEventArgs e)
            {
                if (_owner != null) _owner.StopItem(this);
            });
            AddMenuItem(menu, "TILE_SYNC_STARTSYNCEVERY", "SyncAll", delegate(object sender, RoutedEventArgs e)
            {
                if (_owner != null) _owner.SyncAll();
            });
            AddMenuItem(menu, "TILE_SYNC_STOPALLSYNC", "StopAll", delegate(object sender, RoutedEventArgs e)
            {
                if (_owner != null) _owner.StopAll();
            });
            AddMenuItem(menu, "TILE_SYNC_OPENSYNCMANAGER", "OpenSyncManager", delegate(object sender, RoutedEventArgs e)
            {
                if (_owner != null) _owner.OpenSystemUI();
            });
            menu.Opened += OnContextMenuOpened;
            return menu;
        }

        private static void AddMenuItem(ContextMenu menu, string resourceId, string action, RoutedEventHandler click)
        {
            var item = new MenuItem();
            item.Header = GetLocalizedString(resourceId);
            item.Tag = action;
            if (action == "OpenItem") item.FontWeight = FontWeights.Bold;
            item.Click += click;
            menu.Items.Add(item);
        }

        private void OnContextMenuOpened(object sender, RoutedEventArgs e)
        {
            var menu = sender as ContextMenu;
            if (menu == null) return;
            foreach (object obj in menu.Items)
            {
                var item = obj as MenuItem;
                if (item == null) continue;
                string action = item.Tag as string;
                bool enabled = false;
                if (!_disposed && _owner != null)
                {
                    switch (action)
                    {
                        case "OpenItem": enabled = _owner.CanOpenItem(this); break;
                        case "ExploreItem": enabled = _owner.CanExploreItem(this); break;
                        case "SynchronizeItem": enabled = _owner.CanSyncItem(this); break;
                        case "StopItem": enabled = _owner.CanStopItem(this); break;
                        case "SyncAll": enabled = _owner.CanSyncAll(); break;
                        case "StopAll": enabled = _owner.CanStopAll(); break;
                        case "OpenSyncManager": enabled = !_owner.IsDisposed; break;
                    }
                }
                item.IsEnabled = enabled;
            }
        }

        private bool SetField<T>(ref T field, T value, string propertyName)
        {
            if (EqualityComparer<T>.Default.Equals(field, value)) return false;
            field = value;
            OnPropertyChanged(propertyName);
            return true;
        }

        private void OnPropertyChanged(string propertyName)
        {
            if (_disposed) return;
            PropertyChangedEventHandler handler = PropertyChanged;
            if (handler != null)
            {
                handler(this, new PropertyChangedEventArgs(propertyName));
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            DisposeContextMenu(ref _tileContextMenu);
            DisposeContextMenu(ref _flyoutContextMenu);
            PropertyChanged = null;
            _handler = null;
            _icon = null;
            _icon32 = null;
        }

        private void DisposeContextMenu(ref ContextMenu menu)
        {
            if (menu == null) return;
            try
            {
                menu.Opened -= OnContextMenuOpened;
                menu.IsOpen = false;
                menu.Items.Clear();
            }
            catch
            {
            }
            menu = null;
        }

        private sealed class RelayCommand : ICommand
        {
            private readonly Action<object> _execute;
            private readonly Func<object, bool> _canExecute;

            public RelayCommand(Action<object> execute, Func<object, bool> canExecute)
            {
                _execute = execute;
                _canExecute = canExecute;
            }

            public event EventHandler CanExecuteChanged;

            public bool CanExecute(object parameter)
            {
                return _canExecute == null || _canExecute(parameter);
            }

            public void Execute(object parameter)
            {
                if (_execute != null) _execute(parameter);
            }

            public void RaiseCanExecuteChanged()
            {
                EventHandler handler = CanExecuteChanged;
                if (handler != null) handler(this, EventArgs.Empty);
            }
        }
    }
}

using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Threading;
using Win32.SyncCenter;
using SyncCenterApi = Win32.SyncCenter.SyncCenter;

namespace WindowsModern.Sync
{
    /// <summary>
    /// 响应式同步中心视图模型。
    /// 提供全部同步项列表和正在同步项列表，并自动适配 XP 旧后端与 Vista+ 现代后端。
    /// </summary>
    public sealed class SyncCenterViewModel : INotifyPropertyChanged, IDisposable
    {
        private sealed class SyncOperation
        {
            public bool IsModern;
            public List<SyncItemViewModel> Handlers = new List<SyncItemViewModel>();
            public List<HandlerSyncState> States = new List<HandlerSyncState>();
            public Dictionary<string, LeafSyncState> LeafLookup = new Dictionary<string, LeafSyncState>(StringComparer.Ordinal);
            public HashSet<SyncItemViewModel> TerminalHandlers = new HashSet<SyncItemViewModel>();
            public SyncRunner LegacyRunner;
            public ModernSyncRunner ModernRunner;
            public Timer PollTimer;
            public volatile bool IsFinished;
        }

        private sealed class HandlerSyncState
        {
            public SyncItemViewModel Handler;
            public string HandlerName;
            public List<LeafSyncState> Leaves = new List<LeafSyncState>();
            public int TerminalCount;
            public bool IsCompleted;
            public SyncSeverity Severity = SyncSeverity.None;
        }

        private sealed class LeafSyncState
        {
            public HandlerSyncState Owner;
            public string Key;
            public string Name;
            public string StatusType = "PENDING";
            public string StatusText = "等待同步";
            public string Detail = "";
            public bool IsTerminal;
            public double Progress;
            public SyncRunStatus Status = SyncRunStatus.Pending;
            public SyncSeverity Severity = SyncSeverity.None;
        }

        private sealed class ExternalHandlerState
        {
            public string StatusType = "UPDATING";
            public string StatusText = "正在同步";
            public string Detail = "";
            public double Progress;
            public int TotalRows;
            public int SuccessRows;
            public int ErrorRows;
            public int WarningRows;
            public int ActiveRows;
        }

        private readonly SynchronizationContext _syncContext;
        private readonly IntPtr _ownerHwnd;
        private readonly DisposableObservableCollection<SyncItemViewModel> _allItems;
        private readonly DisposableObservableCollection<SyncItemViewModel> _syncingItems;
        private readonly Dictionary<string, SyncItemViewModel> _handlersByKey;
        private readonly Dictionary<SyncItemViewModel, DateTime> _removalDeadlines;
        private readonly Timer _removalTimer;
        private readonly Timer _lastSyncTextTimer;
        private readonly Timer _externalSyncTimer;
        private readonly Dictionary<SyncItemViewModel, ExternalHandlerState> _externalHandlers;
        private int _externalPollInProgress;
        private SyncOperation _currentOperation;
        private bool _disposed;
        private bool _isSyncing;
        private bool _isRefreshing;
        private int _refreshInProgress;
        private string _backendName;

        public event PropertyChangedEventHandler PropertyChanged;
        public event Action<string> Log;

        public SyncCenterViewModel() : this(IntPtr.Zero)
        {
        }

        public SyncCenterViewModel(IntPtr ownerHwnd)
        {
            _syncContext = CaptureSynchronizationContext();
            _ownerHwnd = ownerHwnd;
            _allItems = new DisposableObservableCollection<SyncItemViewModel>();
            _syncingItems = new DisposableObservableCollection<SyncItemViewModel>();
            _handlersByKey = new Dictionary<string, SyncItemViewModel>(StringComparer.OrdinalIgnoreCase);
            _removalDeadlines = new Dictionary<SyncItemViewModel, DateTime>();
            _removalTimer = new Timer(OnRemovalTimer, null, Timeout.Infinite, Timeout.Infinite);
            _lastSyncTextTimer = new Timer(OnLastSyncTextTimer, null, 15000, 15000);
            _externalHandlers = new Dictionary<SyncItemViewModel, ExternalHandlerState>();
            _syncingItems.CollectionChanged += OnSyncingItemsChanged;

            try
            {
                _backendName = SyncCenterApi.BackendName;
            }
            catch
            {
                _backendName = "";
            }

            if (SyncCenterApi.IsLegacy)
            {
                _externalSyncTimer = new Timer(OnExternalSyncTimer, null, 350, 350);
            }

            Refresh();
        }

        public DisposableObservableCollection<SyncItemViewModel> AllItems
        {
            get { return _allItems; }
        }

        public DisposableObservableCollection<SyncItemViewModel> SyncingItems
        {
            get { return _syncingItems; }
        }

        public string BackendName
        {
            get { return _backendName; }
        }

        public bool IsSyncing
        {
            get { return _isSyncing; }
            private set
            {
                if (SetField(ref _isSyncing, value, "IsSyncing")) NotifyItemCommandStates();
            }
        }

        public bool IsRefreshing
        {
            get { return _isRefreshing; }
            private set { SetField(ref _isRefreshing, value, "IsRefreshing"); }
        }

        public bool HasSyncingItems
        {
            get { return _syncingItems.Count > 0; }
        }

        public bool IsDisposed
        {
            get { return _disposed; }
        }

        /// <summary>
        /// 重新枚举系统中的同步处理器与同步项。
        /// </summary>
        public void Refresh()
        {
            if (_disposed) return;
            if (Interlocked.CompareExchange(ref _refreshInProgress, 1, 0) != 0) return;

            PostToUi(delegate
            {
                if (!_disposed) IsRefreshing = true;
            });

            var worker = new Thread(delegate()
            {
                List<HandlerSnapshot> snapshots = null;
                try
                {
                    snapshots = SyncCenterApi.EnumerateAll(ForwardLog);
                }
                catch (Exception ex)
                {
                    ForwardLog("枚举同步项失败: " + ex.Message);
                }

                PostToUi(delegate
                {
                    try
                    {
                        if (!_disposed)
                        {
                            if (snapshots != null)
                            {
                                try
                                {
                                    ApplySnapshots(snapshots);
                                }
                                catch (Exception ex)
                                {
                                    ForwardLog("应用同步项列表失败: " + ex.Message);
                                }
                            }
                            IsRefreshing = false;
                        }
                    }
                    finally
                    {
                        Interlocked.Exchange(ref _refreshInProgress, 0);
                    }
                });
            });
            worker.SetApartmentState(ApartmentState.STA);
            worker.IsBackground = true;
            worker.Name = "WindowsModern.Sync.Enumerate";
            worker.Start();
        }

        /// <summary>
        /// 同步全部同步项。
        /// </summary>
        public bool SyncAll()
        {
            if (_disposed || _isSyncing) return false;
            List<SyncItemViewModel> items = _allItems.ToList();
            if (items.Count == 0) return false;
            return StartSync(items);
        }

        /// <summary>
        /// 同步单个同步项。
        /// </summary>
        public bool SyncItem(SyncItemViewModel item)
        {
            if (_disposed || _isSyncing || item == null || item.IsDisposed) return false;
            if (!_allItems.Contains(item)) return false;
            return StartSync(new List<SyncItemViewModel> { item });
        }

        /// <summary>
        /// 同步指定的同步项集合。
        /// </summary>
        public bool SyncItems(IEnumerable<SyncItemViewModel> items)
        {
            if (_disposed || _isSyncing || items == null) return false;
            return StartSync(items);
        }

        /// <summary>
        /// 请求停止当前全部同步。
        /// </summary>
        public void StopAll()
        {
            if (_disposed) return;
            SyncOperation op = _currentOperation;
            if (op == null) return;
            try
            {
                if (op.IsModern)
                {
                    if (op.ModernRunner != null) op.ModernRunner.RequestCancelAll();
                }
                else
                {
                    if (op.LegacyRunner != null) op.LegacyRunner.RequestCancelAll();
                }
            }
            catch (Exception ex)
            {
                ForwardLog("停止同步失败: " + ex.Message);
            }
        }

        /// <summary>
        /// 请求停止单个同步项。
        /// </summary>
        public void StopItem(SyncItemViewModel item)
        {
            if (_disposed || item == null) return;
            SyncOperation op = _currentOperation;
            if (op == null) return;
            try
            {
                if (item.Handler == null || item.Handler.Items == null) return;
                if (op.IsModern)
                {
                    if (op.ModernRunner != null)
                    {
                        foreach (ItemSnapshot child in item.Handler.Items)
                        {
                            if (child != null) op.ModernRunner.RequestCancelItem(item.HandlerKey, child.Key);
                        }
                    }
                }
                else
                {
                    if (op.LegacyRunner != null)
                    {
                        foreach (ItemSnapshot child in item.Handler.Items)
                        {
                            if (child != null) op.LegacyRunner.RequestCancelItem(child.ItemId);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                ForwardLog("停止同步项失败: " + ex.Message);
            }
        }

        /// <summary>
        /// 打开系统自带的同步中心/同步管理器界面。
        /// </summary>
        public bool OpenSystemUI()
        {
            if (_disposed) return false;
            return SyncCenterApi.OpenSystemUI(ForwardLog);
        }

        /// <summary>
        /// 判断当前是否可以开始同步全部同步项。
        /// </summary>
        public bool CanSyncAll()
        {
            if (_disposed || _isSyncing || _externalHandlers.Count > 0) return false;
            foreach (SyncItemViewModel item in _allItems)
            {
                if (IsSyncableItem(item)) return true;
            }
            return false;
        }

        /// <summary>
        /// 判断指定同步项当前是否可以开始同步。
        /// </summary>
        public bool CanSyncItem(SyncItemViewModel item)
        {
            if (_disposed || _isSyncing || _externalHandlers.Count > 0) return false;
            if (item == null || item.IsDisposed || !_allItems.Contains(item)) return false;
            return IsSyncableItem(item);
        }

        /// <summary>
        /// 判断当前是否可以停止全部同步。
        /// </summary>
        public bool CanStopAll()
        {
            return !_disposed && _currentOperation != null;
        }

        /// <summary>
        /// 判断指定同步项当前是否可以停止。
        /// </summary>
        public bool CanStopItem(SyncItemViewModel item)
        {
            if (_disposed || item == null || item.IsDisposed) return false;
            SyncOperation op = _currentOperation;
            return op != null && op.Handlers.Contains(item) && item.IsSyncing;
        }

        /// <summary>
        /// 判断指定同步项是否可以在资源管理器中打开。
        /// </summary>
        public bool CanOpenItem(SyncItemViewModel item)
        {
            return CanBrowseSyncItem(item);
        }

        /// <summary>
        /// 判断指定同步项是否可以在资源管理器中浏览。
        /// </summary>
        public bool CanExploreItem(SyncItemViewModel item)
        {
            return CanBrowseSyncItem(item);
        }

        private bool CanBrowseSyncItem(SyncItemViewModel item)
        {
            if (_disposed || item == null || item.IsDisposed || !_allItems.Contains(item) || item.Handler == null) return false;
            HandlerSnapshot handler = item.Handler;
            if (handler.IsModern) return true;
            return TryResolveLegacySyncFolder(handler) != null;
        }

        /// <summary>
        /// 打开同步项对应的资源管理器文件夹（默认 Open 动作）。
        /// </summary>
        public bool OpenItem(SyncItemViewModel item)
        {
            if (!CanOpenItem(item)) return false;
            return LaunchSyncFolder(item.Handler, false);
        }

        /// <summary>
        /// 打开同步项对应的资源管理器文件夹，并显示文件夹树（Explore 动作）。
        /// </summary>
        public bool ExploreItem(SyncItemViewModel item)
        {
            if (!CanExploreItem(item)) return false;
            return LaunchSyncFolder(item.Handler, true);
        }

        private bool LaunchSyncFolder(HandlerSnapshot handler, bool explore)
        {
            if (handler == null) return false;
            if (handler.IsModern)
            {
                try
                {
                    var worker = new Thread(delegate()
                    {
                        try
                        {
                            if (!OpenModernSyncFolder(handler, explore))
                            {
                                OpenSyncCenterShellFolder(explore);
                            }
                        }
                        catch (Exception ex)
                        {
                            ForwardLog((explore ? "浏览同步文件夹失败: " : "打开同步文件夹失败: ") + ex.Message);
                            try { OpenSyncCenterShellFolder(explore); } catch { }
                        }
                    });
                    worker.SetApartmentState(ApartmentState.STA);
                    worker.IsBackground = true;
                    worker.Name = explore ? "WindowsModern.Sync.ExploreFolder" : "WindowsModern.Sync.OpenFolder";
                    worker.Start();
                    return true;
                }
                catch (Exception ex)
                {
                    ForwardLog("启动资源管理器失败: " + ex.Message);
                    return false;
                }
            }

            string path = TryResolveLegacySyncFolder(handler);
            if (string.IsNullOrEmpty(path)) return false;
            try
            {
                OpenExplorerPath(path, explore);
                return true;
            }
            catch (Exception ex)
            {
                ForwardLog("打开同步文件夹失败: " + ex.Message);
                return false;
            }
        }

        private static readonly Guid OfflineWebPagesHandlerClsid = new Guid("7fc0b86e-5fa7-11d1-bc7c-00c04fd929db");
        private static readonly Guid OfflineFilesHandlerClsid = new Guid("750fdf10-2a26-11d1-a3ea-080036587f03");

        private static string TryResolveLegacySyncFolder(HandlerSnapshot handler)
        {
            if (handler == null) return null;
            string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            if (string.IsNullOrEmpty(windows)) windows = Environment.GetEnvironmentVariable("windir");
            if (string.IsNullOrEmpty(windows)) return null;

            string path = null;
            Guid clsid = handler.Clsid;
            if (clsid == OfflineWebPagesHandlerClsid) path = Path.Combine(windows, "Offline Web Pages");
            else if (clsid == OfflineFilesHandlerClsid) path = Path.Combine(windows, "CSC");
            if (string.IsNullOrEmpty(path) || !Directory.Exists(path)) return null;
            return path;
        }

        private static void OpenExplorerPath(string path, bool explore)
        {
            var startInfo = new ProcessStartInfo("explorer.exe");
            startInfo.Arguments = explore ? "/e,\"" + path + "\"" : "\"" + path + "\"";
            startInfo.UseShellExecute = true;
            Process.Start(startInfo);
        }

        private static void OpenSyncCenterShellFolder(bool explore)
        {
            const string syncCenterFolder = "shell:::{9c73f5e5-7ae7-4e32-a8e8-8d23b85255bf}";
            var startInfo = new ProcessStartInfo("explorer.exe");
            startInfo.Arguments = explore ? "/e," + syncCenterFolder : syncCenterFolder;
            startInfo.UseShellExecute = true;
            Process.Start(startInfo);
        }

        private static bool OpenModernSyncFolder(HandlerSnapshot handler, bool explore)
        {
            Type shellType = Type.GetTypeFromProgID("Shell.Application");
            if (shellType == null) return false;
            object shell = null;
            object folder = null;
            object items = null;
            object match = null;
            try
            {
                shell = Activator.CreateInstance(shellType);
                folder = shellType.InvokeMember("NameSpace", BindingFlags.InvokeMethod, null, shell, new object[] { "shell:::{9c73f5e5-7ae7-4e32-a8e8-8d23b85255bf}" });
                if (folder == null) return false;
                items = folder.GetType().InvokeMember("Items", BindingFlags.InvokeMethod, null, folder, null);
                if (items == null) return false;
                int count = Convert.ToInt32(items.GetType().InvokeMember("Count", BindingFlags.GetProperty, null, items, null));
                string handlerName = NormalizeShellName(handler.Name);
                string comName = NormalizeShellName(handler.ComHandlerName);
                for (int i = 0; i < count; i++)
                {
                    object item = items.GetType().InvokeMember("Item", BindingFlags.InvokeMethod, null, items, new object[] { i });
                    if (item == null) continue;
                    string name = "";
                    try { name = NormalizeShellName(Convert.ToString(item.GetType().InvokeMember("Name", BindingFlags.GetProperty, null, item, null))); }
                    catch { }
                    if (name.Length > 0 && (string.Equals(name, handlerName, StringComparison.OrdinalIgnoreCase) || (comName.Length > 0 && string.Equals(name, comName, StringComparison.OrdinalIgnoreCase))))
                    {
                        match = item;
                        break;
                    }
                    ReleaseComObject(item);
                }
                if (match == null) return false;

                string path = null;
                try { path = Convert.ToString(match.GetType().InvokeMember("Path", BindingFlags.GetProperty, null, match, null)); }
                catch { }
                if (!string.IsNullOrEmpty(path) && Directory.Exists(path))
                {
                    OpenExplorerPath(path, explore);
                    return true;
                }
                match.GetType().InvokeMember("InvokeVerb", BindingFlags.InvokeMethod, null, match, new object[] { explore ? "explore" : "open" });
                return true;
            }
            catch
            {
                return false;
            }
            finally
            {
                if (match != null) ReleaseComObject(match);
                if (items != null) ReleaseComObject(items);
                if (folder != null) ReleaseComObject(folder);
                if (shell != null) ReleaseComObject(shell);
            }
        }

        private static string NormalizeShellName(string value)
        {
            return string.IsNullOrEmpty(value) ? "" : value.Trim();
        }

        private static void ReleaseComObject(object value)
        {
            try
            {
                if (value != null && Marshal.IsComObject(value)) Marshal.FinalReleaseComObject(value);
            }
            catch
            {
            }
        }

        private bool IsSyncableItem(SyncItemViewModel item)
        {
            if (item == null || item.IsDisposed || item.Handler == null) return false;
            List<ItemSnapshot> children = item.Handler.Items;
            return children != null && children.Count > 0;
        }

        private void NotifyItemCommandStates()
        {
            if (_disposed) return;
            foreach (SyncItemViewModel item in _allItems)
            {
                if (item != null) item.RaiseCommandStateChanged();
            }
        }


        private static SynchronizationContext CaptureSynchronizationContext()
        {
            SynchronizationContext context = SynchronizationContext.Current;
            if (context != null) return context;
            try
            {
                Dispatcher dispatcher = System.Windows.Application.Current != null
                    ? System.Windows.Application.Current.Dispatcher
                    : Dispatcher.FromThread(Thread.CurrentThread);
                if (dispatcher != null)
                {
                    return new DispatcherSynchronizationContext(dispatcher);
                }
            }
            catch
            {
            }
            return null;
        }

        private bool StartSync(IEnumerable<SyncItemViewModel> requestedItems)
        {
            if (_disposed || _isSyncing || _externalHandlers.Count > 0 || requestedItems == null) return false;

            var requestedHandlers = new List<SyncItemViewModel>();
            var seenKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (SyncItemViewModel item in requestedItems)
            {
                if (item == null || item.IsDisposed || item.Handler == null) continue;
                if (!_allItems.Contains(item)) continue;
                if (!seenKeys.Add(item.Key)) continue;
                if (item.Handler.Items == null || item.Handler.Items.Count == 0) continue;
                requestedHandlers.Add(item);
            }
            if (requestedHandlers.Count == 0) return false;

            var op = new SyncOperation();
            op.IsModern = SyncCenterApi.IsModern;
            var jobs = new List<SyncJob>();

            foreach (SyncItemViewModel handlerVm in requestedHandlers)
            {
                HandlerSnapshot handler = handlerVm.Handler;
                var state = new HandlerSyncState();
                state.Handler = handlerVm;
                state.HandlerName = handler.Name ?? "";
                var job = new SyncJob();
                job.Handler = handler;

                foreach (ItemSnapshot child in handler.Items)
                {
                    if (child == null) continue;
                    var leaf = new LeafSyncState();
                    leaf.Owner = state;
                    leaf.Name = child.Name ?? "";
                    leaf.Key = op.IsModern
                        ? MakeModernResultKey(state.HandlerName, child.Key)
                        : MakeLegacyResultKey(state.HandlerName, child.ItemId);
                    state.Leaves.Add(leaf);
                    job.Items.Add(child);
                    op.LeafLookup[leaf.Key] = leaf;
                }
                if (state.Leaves.Count == 0) continue;

                op.Handlers.Add(handlerVm);
                op.States.Add(state);
                jobs.Add(job);
            }
            if (op.Handlers.Count == 0) return false;

            foreach (SyncItemViewModel handlerVm in op.Handlers)
            {
                _removalDeadlines.Remove(handlerVm);
                handlerVm.BeginSyncing();
                if (!_syncingItems.Contains(handlerVm)) _syncingItems.Add(handlerVm);
            }
            UpdateRemovalTimer();

            try
            {
                if (op.IsModern)
                {
                    op.ModernRunner = new ModernSyncRunner(jobs, _ownerHwnd);
                    op.ModernRunner.Log += ForwardLog;
                }
                else
                {
                    op.LegacyRunner = new SyncRunner(jobs, _ownerHwnd);
                    op.LegacyRunner.Log += ForwardLog;
                }
            }
            catch (Exception ex)
            {
                ForwardLog("创建同步执行器失败: " + ex.Message);
                foreach (SyncItemViewModel handlerVm in op.Handlers)
                {
                    handlerVm.ApplyAggregateState("FAILED", "启动同步失败", "", 100, true, SyncSeverity.Error);
                    handlerVm.EndResultDisplay();
                    _syncingItems.Remove(handlerVm);
                }
                return false;
            }

            _currentOperation = op;
            IsSyncing = true;
            op.PollTimer = new Timer(OnPollTimer, op, 250, 250);

            var thread = new Thread(delegate() { RunSyncOperation(op); });
            thread.SetApartmentState(ApartmentState.STA);
            thread.IsBackground = true;
            thread.Name = "WindowsModern.Sync.SyncCenter";
            try
            {
                thread.Start();
            }
            catch (Exception ex)
            {
                ForwardLog("启动同步线程失败: " + ex.Message);
                DetachRunner(op);
                CompleteSyncOperation(op, null, null);
                return false;
            }

            return true;
        }

        private void RunSyncOperation(SyncOperation op)
        {
            try
            {
                if (op.IsModern) op.ModernRunner.Run();
                else op.LegacyRunner.Run();
            }
            catch (Exception ex)
            {
                ForwardLog("同步线程异常: " + ex.Message);
            }
            finally
            {
                List<SyncRunItemResult> results = null;
                ProgressSnapshot progress = null;
                try
                {
                    if (op.IsModern)
                    {
                        results = op.ModernRunner.GetResults();
                    }
                    else
                    {
                        results = op.LegacyRunner.GetResults();
                        progress = op.LegacyRunner.CurrentProgress;
                    }
                }
                catch
                {
                }

                DetachRunner(op);
                List<SyncRunItemResult> finalResults = results;
                ProgressSnapshot finalProgress = progress;
                PostToUi(delegate { CompleteSyncOperation(op, finalResults, finalProgress); });
            }
        }

        private void DetachRunner(SyncOperation op)
        {
            if (op == null) return;
            op.IsFinished = true;
            try
            {
                if (op.PollTimer != null)
                {
                    op.PollTimer.Dispose();
                    op.PollTimer = null;
                }
            }
            catch
            {
            }
            try
            {
                if (op.IsModern)
                {
                    if (op.ModernRunner != null) op.ModernRunner.Log -= ForwardLog;
                }
                else
                {
                    if (op.LegacyRunner != null) op.LegacyRunner.Log -= ForwardLog;
                }
            }
            catch
            {
            }
        }

        private void OnPollTimer(object state)
        {
            SyncOperation op = state as SyncOperation;
            if (op == null || op.IsFinished || _disposed) return;

            List<SyncRunItemResult> results = null;
            ProgressSnapshot progress = null;
            try
            {
                if (op.IsModern)
                {
                    results = op.ModernRunner.GetResults();
                }
                else
                {
                    results = op.LegacyRunner.GetResults();
                    progress = op.LegacyRunner.CurrentProgress;
                }
            }
            catch
            {
                return;
            }

            List<SyncRunItemResult> polledResults = results;
            ProgressSnapshot polledProgress = progress;
            PostToUi(delegate
            {
                if (_disposed || op.IsFinished) return;
                ApplyOperationProgress(op, polledResults, polledProgress);
            });
        }

        private void ApplyOperationProgress(SyncOperation op, List<SyncRunItemResult> results, ProgressSnapshot progress)
        {
            if (_disposed || op == null || op != _currentOperation) return;

            if (!op.IsModern && progress != null)
            {
                LeafSyncState progressLeaf;
                if (op.LeafLookup.TryGetValue(MakeLegacyResultKey(progress.HandlerName, progress.ItemId), out progressLeaf))
                {
                    if (!progressLeaf.IsTerminal && progressLeaf.Owner != null)
                    {
                        if (progress.HasProgressValue && progress.HasProgressMax && progress.ProgressMax > 0)
                        {
                            double p = (double)progress.ProgressValue * 100.0 / progress.ProgressMax;
                            if (p < 0) p = 0;
                            if (p > 100) p = 100;
                            progressLeaf.Progress = p;
                        }
                        if (progress.HasStatusText && !string.IsNullOrEmpty(progress.StatusText))
                        {
                            progressLeaf.StatusText = progress.StatusText;
                        }
                        RecomputeHandlerState(progressLeaf.Owner);
                    }
                }
            }

            if (results != null)
            {
                var affected = new HashSet<HandlerSyncState>();
                foreach (SyncRunItemResult result in results)
                {
                    if (result == null) continue;
                    string key = op.IsModern
                        ? MakeModernResultKey(result.HandlerName, result.ItemIdText)
                        : MakeLegacyResultKey(result.HandlerName, result.ItemId);
                    LeafSyncState leaf;
                    if (!op.LeafLookup.TryGetValue(key, out leaf)) continue;
                    HandlerSyncState state = leaf.Owner;
                    if (state == null || state.Handler == null || state.Handler.IsDisposed) continue;
                    if (leaf.IsTerminal && !result.IsTerminal) continue;

                    ApplyLeafResult(leaf, result);
                    if (result.IsTerminal && !leaf.IsTerminal)
                    {
                        leaf.IsTerminal = true;
                        leaf.Progress = 100;
                        state.TerminalCount++;
                    }
                    affected.Add(state);
                }

                foreach (HandlerSyncState state in affected)
                {
                    RecomputeHandlerState(state);
                    if (!state.IsCompleted && state.Leaves.Count > 0 && state.TerminalCount >= state.Leaves.Count)
                    {
                        state.IsCompleted = true;
                        if (state.Handler != null && !op.TerminalHandlers.Contains(state.Handler))
                        {
                            op.TerminalHandlers.Add(state.Handler);
                            QueueRemoval(state.Handler);
                        }
                    }
                }
            }
        }

        private static void ApplyLeafResult(LeafSyncState leaf, SyncRunItemResult result)
        {
            if (!string.IsNullOrEmpty(result.StatusType)) leaf.StatusType = result.StatusType;
            if (!string.IsNullOrEmpty(result.StatusText)) leaf.StatusText = result.StatusText;
            else if (!string.IsNullOrEmpty(result.StatusType)) leaf.StatusText = GetStatusDisplay(result.StatusType);
            leaf.Detail = result.Detail ?? "";
            leaf.Status = result.Status;
            leaf.Severity = result.Status == SyncRunStatus.Failed ? SyncSeverity.Error : result.Severity;
        }

        private void RecomputeHandlerState(HandlerSyncState state)
        {
            if (state == null || state.Handler == null || state.Handler.IsDisposed) return;
            int total = state.Leaves.Count;
            if (total == 0) return;

            bool allTerminal = state.TerminalCount >= total;
            double progressSum = 0;
            SyncSeverity severity = SyncSeverity.None;
            bool anyFailed = false;
            bool anyStopped = false;
            bool anySkipped = false;
            bool anySucceeded = false;
            var detail = new StringBuilder();

            foreach (LeafSyncState leaf in state.Leaves)
            {
                double p = leaf.IsTerminal ? 100 : leaf.Progress;
                if (p < 0) p = 0;
                if (p > 100) p = 100;
                progressSum += p;

                severity = SyncStatus.Max(severity, leaf.Severity);

                if (leaf.IsTerminal)
                {
                    if (leaf.Status == SyncRunStatus.Failed) anyFailed = true;
                    else if (leaf.Status == SyncRunStatus.Stopped) anyStopped = true;
                    else if (leaf.Status == SyncRunStatus.Skipped) anySkipped = true;
                    else if (leaf.Status == SyncRunStatus.Succeeded) anySucceeded = true;
                }

                if (!string.IsNullOrEmpty(leaf.Detail))
                {
                    if (detail.Length > 0) detail.Append(" | ");
                    detail.Append(leaf.Detail);
                    if (detail.Length > 2000) detail.Length = 2000;
                }
            }

            double progress = progressSum / total;
            string statusType;
            string statusText;
            if (allTerminal)
            {
                progress = 100;
                if (anyFailed) { statusType = "FAILED"; statusText = "失败"; }
                else if (anyStopped) { statusType = "STOPPED"; statusText = "已停止"; }
                else if (anySkipped && !anySucceeded) { statusType = "SKIPPED"; statusText = "已跳过"; }
                else if (severity == SyncSeverity.Error) { statusType = "FAILED"; statusText = "失败"; }
                else if (severity == SyncSeverity.Warning) { statusType = "SUCCEEDED"; statusText = "完成（有警告）"; }
                else { statusType = "SUCCEEDED"; statusText = "成功"; }
            }
            else
            {
                statusType = "UPDATING";
                statusText = "正在同步";
            }

            state.Severity = severity;
            state.Handler.ApplyAggregateState(statusType, statusText, detail.ToString(), progress, allTerminal, severity);
        }

        private void CompleteSyncOperation(SyncOperation op, List<SyncRunItemResult> results, ProgressSnapshot progress)
        {
            if (_disposed) return;
            if (op != _currentOperation) return;

            ApplyOperationProgress(op, results, progress);

            foreach (HandlerSyncState state in op.States)
            {
                if (state.IsCompleted || state.Handler == null || state.Handler.IsDisposed) continue;
                state.IsCompleted = true;
                state.Handler.MarkTerminalFallback("UNKNOWN", "同步结束", state.Severity);
                if (!op.TerminalHandlers.Contains(state.Handler))
                {
                    op.TerminalHandlers.Add(state.Handler);
                    QueueRemoval(state.Handler);
                }
            }

            _currentOperation = null;
            IsSyncing = _externalHandlers.Count > 0;
            Refresh();
        }

        private void OnExternalSyncTimer(object state)
        {
            if (_disposed || !SyncCenterApi.IsLegacy) return;
            if (Interlocked.CompareExchange(ref _externalPollInProgress, 1, 0) != 0) return;
            try
            {
                if (_disposed || _currentOperation != null) return;
                ExternalSyncState external = ExternalSyncMonitor.Poll();
                PostToUi(delegate
                {
                    try
                    {
                        ApplyExternalSyncState(external);
                    }
                    catch (Exception ex)
                    {
                        ForwardLog("应用外部同步状态失败: " + ex.Message);
                    }
                });
            }
            catch (Exception ex)
            {
                ForwardLog("轮询外部同步状态失败: " + ex.Message);
            }
            finally
            {
                Interlocked.Exchange(ref _externalPollInProgress, 0);
            }
        }

        private void ApplyExternalSyncState(ExternalSyncState state)
        {
            if (_disposed || _currentOperation != null) return;

            bool isProgressWindow = state != null && state.Found && state.ListControlId == 1015;
            bool isFinal = !isProgressWindow || state.IsCompletion;

            if (isFinal)
            {
                if (_externalHandlers.Count == 0) return;

                var active = new List<KeyValuePair<SyncItemViewModel, ExternalHandlerState>>(_externalHandlers);
                _externalHandlers.Clear();

                Dictionary<SyncItemViewModel, List<ExternalSyncRow>> finalMap = null;
                if (isProgressWindow && state.Rows != null && state.Rows.Count > 0)
                {
                    try { finalMap = MapExternalRows(state.Rows); }
                    catch { finalMap = null; }
                }

                foreach (KeyValuePair<SyncItemViewModel, ExternalHandlerState> pair in active)
                {
                    SyncItemViewModel handler = pair.Key;
                    ExternalHandlerState summary = pair.Value;
                    List<ExternalSyncRow> rows;
                    if (finalMap != null && finalMap.TryGetValue(handler, out rows) && rows != null && rows.Count > 0)
                    {
                        ExternalHandlerState fresh = BuildExternalSummary(rows, state, true, 1);
                        if (string.IsNullOrEmpty(fresh.Detail)) fresh.Detail = summary.Detail;
                        summary = fresh;
                    }
                    else
                    {
                        MakeTerminalExternalSummary(summary);
                    }
                    FinishExternalHandler(handler, summary);
                }

                IsSyncing = false;
                UpdateRemovalTimer();
                Refresh();
                return;
            }

            Dictionary<SyncItemViewModel, List<ExternalSyncRow>> map = MapExternalRows(state.Rows);
            if (map.Count == 0) return;

            bool anyStarted = false;
            foreach (KeyValuePair<SyncItemViewModel, List<ExternalSyncRow>> pair in map)
            {
                SyncItemViewModel handler = pair.Key;
                if (handler == null || handler.IsDisposed) continue;

                bool alreadyActive = _externalHandlers.ContainsKey(handler);
                if (!alreadyActive)
                {
                    _removalDeadlines.Remove(handler);
                    handler.BeginSyncing();
                    if (!_syncingItems.Contains(handler)) _syncingItems.Add(handler);
                    _externalHandlers[handler] = new ExternalHandlerState();
                    ForwardLog("检测到外部同步: " + handler.Name);
                    anyStarted = true;
                }

                ExternalHandlerState summary = BuildExternalSummary(pair.Value, state, false, map.Count);
                handler.ApplyAggregateState(summary.StatusType, summary.StatusText, summary.Detail, summary.Progress, false, GetExternalSeverity(summary));
                _externalHandlers[handler] = summary;
            }

            if (anyStarted)
            {
                IsSyncing = true;
                UpdateRemovalTimer();
            }
        }

        private Dictionary<SyncItemViewModel, List<ExternalSyncRow>> MapExternalRows(List<ExternalSyncRow> rows)
        {
            var map = new Dictionary<SyncItemViewModel, List<ExternalSyncRow>>();
            if (rows == null) return map;
            foreach (ExternalSyncRow row in rows)
            {
                if (row == null) continue;
                string rowName = NormalizeExternalName(row.Item);
                if (rowName.Length == 0) continue;

                SyncItemViewModel handler = FindHandlerForExternalRow(rowName);
                if (handler == null) continue;

                List<ExternalSyncRow> list;
                if (!map.TryGetValue(handler, out list))
                {
                    list = new List<ExternalSyncRow>();
                    map[handler] = list;
                }
                list.Add(row);
            }
            return map;
        }

        private SyncItemViewModel FindHandlerForExternalRow(string rowName)
        {
            SyncItemViewModel childMatch = null;
            foreach (SyncItemViewModel handler in _allItems)
            {
                if (handler == null || handler.IsDisposed) continue;
                if (NormalizeExternalName(handler.Name) == rowName) return handler;

                HandlerSnapshot snapshot = handler.Handler;
                if (snapshot == null || snapshot.Items == null) continue;
                foreach (ItemSnapshot child in snapshot.Items)
                {
                    if (child == null) continue;
                    if (NormalizeExternalName(child.Name) == rowName)
                    {
                        if (childMatch == null) childMatch = handler;
                        break;
                    }
                }
            }
            return childMatch;
        }

        private static string NormalizeExternalName(string value)
        {
            if (string.IsNullOrEmpty(value)) return "";
            var sb = new StringBuilder(value.Length);
            bool pendingSpace = false;
            foreach (char ch in value.Trim())
            {
                if (char.IsWhiteSpace(ch))
                {
                    pendingSpace = sb.Length > 0;
                }
                else
                {
                    if (pendingSpace)
                    {
                        sb.Append(' ');
                        pendingSpace = false;
                    }
                    sb.Append(ch);
                }
            }
            return sb.ToString();
        }

        private static SyncSeverity GetExternalSeverity(ExternalHandlerState summary)
        {
            if (summary == null) return SyncSeverity.None;
            if (summary.ErrorRows > 0) return SyncSeverity.Error;
            if (summary.WarningRows > 0) return SyncSeverity.Warning;
            return SyncSeverity.None;
        }

        private static ExternalHandlerState BuildExternalSummary(List<ExternalSyncRow> rows, ExternalSyncState state, bool terminal, int mappedHandlerCount)
        {
            var summary = new ExternalHandlerState();
            var detail = new StringBuilder();
            if (rows != null)
            {
                foreach (ExternalSyncRow row in rows)
                {
                    if (row == null) continue;
                    summary.TotalRows++;
                    switch (row.State)
                    {
                        case ExternalSyncRowState.Succeeded: summary.SuccessRows++; break;
                        case ExternalSyncRowState.Error: summary.ErrorRows++; break;
                        case ExternalSyncRowState.Warning: summary.WarningRows++; break;
                        default: summary.ActiveRows++; break;
                    }

                    string rowDetail = (row.Detail ?? "").Trim();
                    if (rowDetail.Length > 0 && detail.Length < 2000)
                    {
                        if (detail.Length > 0) detail.Append(" | ");
                        detail.Append(rowDetail);
                    }
                }
            }
            summary.Detail = detail.Length > 2000 ? detail.ToString(0, 2000) : detail.ToString();

            if (terminal)
            {
                summary.Progress = 100;
                ApplyTerminalExternalStatus(summary);
            }
            else
            {
                summary.StatusType = "UPDATING";
                summary.StatusText = "正在同步";
                double progress = 0;
                if (mappedHandlerCount == 1 && state != null && state.HasProgress && state.ProgressMax > state.ProgressMin)
                {
                    double range = (double)state.ProgressMax - state.ProgressMin;
                    if (range > 0) progress = (state.ProgressValue - state.ProgressMin) * 100.0 / range;
                }
                else if (summary.TotalRows > 0)
                {
                    int done = summary.SuccessRows + summary.ErrorRows + summary.WarningRows;
                    progress = done * 100.0 / summary.TotalRows;
                }
                if (progress < 0) progress = 0;
                if (progress > 100) progress = 100;
                summary.Progress = progress;
            }
            return summary;
        }

        private static void MakeTerminalExternalSummary(ExternalHandlerState summary)
        {
            if (summary == null) return;
            summary.Progress = 100;
            ApplyTerminalExternalStatus(summary);
        }

        private static void ApplyTerminalExternalStatus(ExternalHandlerState summary)
        {
            if (summary.ErrorRows > 0)
            {
                summary.StatusType = "FAILED";
                summary.StatusText = "失败";
            }
            else if (summary.WarningRows > 0)
            {
                summary.StatusType = "SUCCEEDED";
                summary.StatusText = "完成（有警告）";
            }
            else if (summary.SuccessRows > 0 && summary.ActiveRows == 0)
            {
                summary.StatusType = "SUCCEEDED";
                summary.StatusText = "成功";
            }
            else if (summary.SuccessRows > 0)
            {
                summary.StatusType = "SUCCEEDED";
                summary.StatusText = "部分完成";
            }
            else
            {
                summary.StatusType = "UNKNOWN";
                summary.StatusText = "同步结束";
            }
        }

        private void FinishExternalHandler(SyncItemViewModel handler, ExternalHandlerState summary)
        {
            if (handler == null || handler.IsDisposed) return;
            string statusType = summary != null ? summary.StatusType : "UNKNOWN";
            string statusText = summary != null ? summary.StatusText : "同步结束";
            string detail = summary != null ? summary.Detail : "";
            double progress = summary != null ? summary.Progress : 100;
            handler.ApplyAggregateState(statusType, statusText, detail, progress, true, GetExternalSeverity(summary));
            QueueRemoval(handler);
            ForwardLog("外部同步结束: " + handler.Name + " - " + statusText);
        }

        private static string GetStatusDisplay(string statusType)
        {
            if (string.IsNullOrEmpty(statusType)) return "";
            switch (statusType.Trim().ToUpperInvariant())
            {
                case "PENDING": return "等待";
                case "UPDATING": return "正在同步";
                case "UPDATING_INDETERMINATE": return "正在同步";
                case "SUCCEEDED": return "成功";
                case "FAILED": return "失败";
                case "SKIPPED": return "已跳过";
                case "STOPPED": return "已停止";
                case "PAUSED": return "已暂停";
                case "RESUMING": return "恢复中";
                case "DELETED": return "已删除";
                case "UNKNOWN": return "未完成";
                default: return statusType;
            }
        }

        private static string MakeModernResultKey(string handlerName, string itemKey)
        {
            return (handlerName ?? "") + "\0" + (itemKey ?? "");
        }

        private static string MakeLegacyResultKey(string handlerName, Guid itemId)
        {
            return (handlerName ?? "") + "\0" + itemId.ToString("D");
        }

        private static string BuildHandlerKey(HandlerSnapshot handler)
        {
            return !string.IsNullOrEmpty(handler.HandlerKey) ? handler.HandlerKey : handler.Clsid.ToString("D");
        }

        private void ApplySnapshots(List<HandlerSnapshot> handlers)
        {
            if (_disposed) return;

            var desired = new List<SyncItemViewModel>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            if (handlers != null)
            {
                foreach (HandlerSnapshot handler in handlers)
                {
                    if (handler == null) continue;
                    string key = BuildHandlerKey(handler);
                    if (!seen.Add(key)) continue;

                    SyncItemViewModel vm;
                    if (!_handlersByKey.TryGetValue(key, out vm))
                    {
                        vm = new SyncItemViewModel(this, handler);
                        _handlersByKey[key] = vm;
                        _allItems.Add(vm);
                    }
                    else
                    {
                        vm.UpdateSnapshot(handler);
                    }
                    desired.Add(vm);
                }
            }

            var desiredSet = new HashSet<SyncItemViewModel>(desired);
            for (int i = _allItems.Count - 1; i >= 0; i--)
            {
                SyncItemViewModel vm = _allItems[i];
                if (desiredSet.Contains(vm)) continue;
                if (vm.IsSyncing || _removalDeadlines.ContainsKey(vm)) continue;
                _allItems.RemoveAt(i);
                _handlersByKey.Remove(vm.Key);
                _syncingItems.Remove(vm);
                vm.Dispose();
            }
        }

        private void QueueRemoval(SyncItemViewModel item)
        {
            if (_disposed || item == null) return;
            _removalDeadlines[item] = DateTime.UtcNow.AddSeconds(5);
            UpdateRemovalTimer();
        }

        private void UpdateRemovalTimer()
        {
            if (_disposed) return;
            try
            {
                if (_removalDeadlines.Count == 0)
                {
                    _removalTimer.Change(Timeout.Infinite, Timeout.Infinite);
                    return;
                }

                DateTime earliest = DateTime.MaxValue;
                foreach (KeyValuePair<SyncItemViewModel, DateTime> pair in _removalDeadlines)
                {
                    if (pair.Value < earliest) earliest = pair.Value;
                }

                TimeSpan remaining = earliest - DateTime.UtcNow;
                int delayMs = remaining <= TimeSpan.Zero ? 0 : (int)Math.Min(int.MaxValue, Math.Ceiling(remaining.TotalMilliseconds));
                _removalTimer.Change(delayMs, Timeout.Infinite);
            }
            catch (ObjectDisposedException)
            {
            }
        }

        private void OnRemovalTimer(object state)
        {
            if (_disposed) return;
            PostToUi(ProcessRemovalDeadlines);
        }

        private void OnLastSyncTextTimer(object state)
        {
            if (_disposed) return;
            PostToUi(delegate
            {
                if (_disposed) return;
                foreach (SyncItemViewModel item in _allItems)
                {
                    if (item != null) item.RefreshLastSyncText();
                }
            });
        }

        private void ProcessRemovalDeadlines()
        {
            if (_disposed) return;
            var due = new List<SyncItemViewModel>();
            DateTime now = DateTime.UtcNow;
            foreach (KeyValuePair<SyncItemViewModel, DateTime> pair in _removalDeadlines)
            {
                if (pair.Value <= now) due.Add(pair.Key);
            }
            foreach (SyncItemViewModel item in due)
            {
                _removalDeadlines.Remove(item);
                if (item.IsDisposed || item.IsSyncing) continue;
                item.EndResultDisplay();
                _syncingItems.Remove(item);
            }
            UpdateRemovalTimer();
        }

        private void OnSyncingItemsChanged(object sender, NotifyCollectionChangedEventArgs e)
        {
            if (_disposed) return;
            OnPropertyChanged("HasSyncingItems");
        }

        private void PostToUi(Action action)
        {
            if (action == null || _disposed) return;
            SynchronizationContext context = _syncContext;
            if (context == null || ReferenceEquals(SynchronizationContext.Current, context))
            {
                action();
                return;
            }
            try
            {
                context.Post(delegate
                {
                    if (!_disposed) action();
                }, null);
            }
            catch
            {
            }
        }

        private void ForwardLog(string message)
        {
            if (string.IsNullOrEmpty(message) || _disposed) return;
            if (Log == null) return;

            PostToUi(delegate
            {
                if (_disposed) return;
                Action<string> handler = Log;
                if (handler == null) return;
                try
                {
                    handler(message);
                }
                catch
                {
                }
            });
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

            SyncOperation op = _currentOperation;
            _currentOperation = null;
            if (op != null)
            {
                try
                {
                    if (op.IsModern)
                    {
                        if (op.ModernRunner != null) op.ModernRunner.RequestCancelAll();
                    }
                    else
                    {
                        if (op.LegacyRunner != null) op.LegacyRunner.RequestCancelAll();
                    }
                }
                catch
                {
                }
                DetachRunner(op);
            }

            try
            {
                if (_externalSyncTimer != null) _externalSyncTimer.Dispose();
            }
            catch
            {
            }
            _externalHandlers.Clear();

            try { _removalTimer.Dispose(); }
            catch
            {
            }
            try { _lastSyncTextTimer.Dispose(); }
            catch
            {
            }
            _removalDeadlines.Clear();

            try { _syncingItems.CollectionChanged -= OnSyncingItemsChanged; }
            catch
            {
            }
            try { _syncingItems.Dispose(); }
            catch
            {
            }
            try { _allItems.Dispose(); }
            catch
            {
            }
            _handlersByKey.Clear();

            PropertyChanged = null;
            Log = null;
        }
    }
}

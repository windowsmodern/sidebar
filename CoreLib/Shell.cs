// This file contains code derived from the LongBar project, licensed under the Microsoft Public License (Ms-PL).
// Original copyright belongs to the LongBar authors.
// As required by the Ms-PL, this derivative work retains the original copyright notice
// and is distributed under the terms of the Ms-PL license.
// Modification history:
// - 2026-05-09: Bruce adapted and modified the code for use with taskbar overlay functionality.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Sidebar.Win32;
using static Sidebar.Win32WindowNative;
using System.Windows.Forms;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows;
using System.Windows.Threading;
using Shell32;

namespace Sidebar
{
	public static class ExplorerShell
	{
		/// <summary>
		/// 获取任务栏的屏幕坐标矩形（位置和尺寸）。[Windows XP: 兼容]
		/// </summary>
		/// <returns>任务栏矩形（屏幕坐标），若获取失败则返回 <see cref="Win32.RECT"/> 的空实例（所有字段为 0）。</returns>
		public static Win32.RECT GetTaskbarRect ()
		{
			Win32.APPBARDATA data = Win32.APPBARDATA.Create ();
			data.hWnd = IntPtr.Zero; // ABM_GETTASKBARPOS 忽略 hWnd
			int result = Win32WindowNative.SHAppBarMessage ((int)Win32.AppBarMessage.GetTaskBarPos, ref data);
			if (result == 0)
			{
				return new Win32.RECT (0, 0, 0, 0);
			}
			return data.rc;
		}
		/// <summary>
		/// 获取任务栏的停靠边缘。[Windows XP: 兼容]
		/// </summary>
		/// <returns>任务栏停靠的边缘（Left, Top, Right, Bottom）。</returns>
		public static Win32.AppBarEdge GetTaskbarEdge ()
		{
			Win32.APPBARDATA data = Win32.APPBARDATA.Create ();
			data.hWnd = IntPtr.Zero;
			Win32WindowNative.SHAppBarMessage ((int)Win32.AppBarMessage.GetTaskBarPos, ref data);
			return (Win32.AppBarEdge)data.uEdge;
		}
		/// <summary>
		/// 获取任务栏的位置信息（矩形 + 边缘）。[Windows XP: 兼容]
		/// </summary>
		/// <param name="rect">任务栏矩形</param>
		/// <param name="edge">任务栏停靠边缘</param>
		/// <returns>是否成功获取（总是成功，除非系统异常）。</returns>
		public static bool GetTaskbarInfo (out Win32.RECT rect, out Win32.AppBarEdge edge)
		{
			Win32.APPBARDATA data = Win32.APPBARDATA.Create ();
			data.hWnd = IntPtr.Zero;
			int result = Win32WindowNative.SHAppBarMessage ((int)Win32.AppBarMessage.GetTaskBarPos, ref data);
			rect = data.rc;
			edge = (Win32.AppBarEdge)data.uEdge;
			return result != 0;
		}
		/// <summary>
		/// 任务栏位置改变时触发（位置、大小、停靠边缘变化）。
		/// </summary>
		public static event EventHandler TaskbarPositionChanged;
		private static readonly object _monitorLock = new object ();
		private static TaskbarMonitorWindow _monitorWindow;
		private static int _monitorRefCount;
		/// <summary>
		/// 当前是否正在监听任务栏位置改变。
		/// </summary>
		public static bool IsTaskbarMonitoring
		{
			get { lock (_monitorLock) return _monitorWindow != null; }
		}
		/// <summary>
		/// 当前注册计数。为 0 表示未监听，大于 0 表示已监听且记录着有效注册次数。
		/// </summary>
		public static int TaskbarMonitoringRefCount
		{
			get { lock (_monitorLock) return _monitorRefCount; }
		}
		/// <summary>
		/// 开始监听任务栏位置改变（计次）。
		/// 必须在 UI 线程上调用（例如窗体加载完成时）。
		/// 与 <see cref="StopTaskbarMonitoring"/> 一一对应；
		/// 只有全部 Stop 之后才会真正注销。
		/// </summary>
		public static void StartTaskbarMonitoring ()
		{
			lock (_monitorLock)
			{
				_monitorRefCount++;
				if (_monitorWindow != null) return;
				var wnd = new TaskbarMonitorWindow ();
				wnd.TaskbarPosChanged += OnTaskbarPosChanged;
				try
				{
					wnd.CreateHandle (); // 创建隐藏窗口并开始接收消息
				}
				catch
				{
					wnd.TaskbarPosChanged -= OnTaskbarPosChanged;
					try { wnd.DestroyHandle (); } catch { }
					_monitorRefCount--;
					throw;
				}
				_monitorWindow = wnd;
			}
		}
		/// <summary>
		/// 停止监听任务栏位置改变（计次）。
		/// 只有注册计数归零时才会真正注销。
		/// </summary>
		public static void StopTaskbarMonitoring ()
		{
			lock (_monitorLock)
			{
				if (_monitorRefCount > 0)
					_monitorRefCount--;
				if (_monitorRefCount > 0) return;
				DetachLocked ();
			}
		}
		/// <summary>
		/// 无条件完全注销：清空所有注册次数并真正停止监听。
		/// </summary>
		public static void StopAllTaskbarMonitoring ()
		{
			lock (_monitorLock)
			{
				_monitorRefCount = 0;
				DetachLocked ();
			}
		}
		private static void DetachLocked ()
		{
			if (_monitorWindow == null) return;
			_monitorWindow.TaskbarPosChanged -= OnTaskbarPosChanged;
			try { _monitorWindow.DestroyHandle (); }
			catch { }
			_monitorWindow = null;
		}
		private static void OnTaskbarPosChanged (object sender, EventArgs e)
		{
			TaskbarPositionChanged?.Invoke (null, EventArgs.Empty);
		}
		[DllImport ("user32.dll")]
		private static extern void keybd_event (byte virtualKey, byte scanCode, uint flags, UIntPtr extraInfo);
		private const byte VK_LWIN = 0x5B;
		private const uint KEYEVENTF_KEYUP = 0x0002;
		/// <summary>
		/// Opens the native Start menu / Start screen. Used only when the Vista/7 standalone Start orb had to be hidden
		/// behind a left expanded Sidebar. Tapping the Windows key invokes Explorer's registered shell hotkey directly,
		/// so it does not require temporarily showing or clicking the hidden orb window.
		/// </summary>
		public static bool ShowStartMenu ()
		{
			try
			{
				keybd_event (VK_LWIN, 0, 0, UIntPtr.Zero);
				try { System.Threading.Thread.Sleep (20); }
				finally { keybd_event (VK_LWIN, 0, KEYEVENTF_KEYUP, UIntPtr.Zero); }
				return true;
			}
			catch { return false; }
		}
		// Taskbar 无关，显示桌面。
		public static void ToggleDesktop ()
		{
			try
			{
				var shell = new Shell ();
				((IShellDispatch4)shell).ToggleDesktop ();
			}
			catch { }
		}
	}
	/// <summary>
	/// 内部隐藏窗口，用于接收系统广播消息。
	/// </summary>
	internal class TaskbarMonitorWindow: NativeWindow
	{
		private const int WM_SETTINGCHANGE = 0x001A;
		public event EventHandler TaskbarPosChanged;
		public void CreateHandle ()
		{
			CreateParams cp = new CreateParams ();
			cp.ExStyle = 0;
			cp.Style = unchecked((int)Win32.WindowStyles.WS_POPUP);
			cp.X = 0;
			cp.Y = 0;
			cp.Width = 0;
			cp.Height = 0;
			cp.Caption = "SidebarTaskbarMonitor";
			cp.Parent = IntPtr.Zero;
			base.CreateHandle (cp);
		}
		protected override void WndProc (ref Message m)
		{
			if (m.Msg == WM_SETTINGCHANGE)
			{
				if (m.LParam != IntPtr.Zero)
				{
					string setting = Marshal.PtrToStringAuto (m.LParam);
					if (string.Equals (setting, "TaskbarPos", StringComparison.OrdinalIgnoreCase))
					{
						TaskbarPosChanged?.Invoke (this, EventArgs.Empty);
					}
				}
			}
			base.WndProc (ref m);
		}
	}
	/// <summary>
	/// 任务栏覆盖辅助类，用于为侧边栏腾出屏幕边缘空间。
	/// 侧边栏在右侧时覆盖并裁剪任务栏右端；侧边栏在左侧且展开时，把任务栏内容向右平移侧边栏的物理像素宽度，
	/// 像左侧的 LH 侧边栏一样隐藏托盘区并填充剩余宽度。左侧 Sidebar 最小化后先恢复原生任务栏，再采用与右侧侧边栏
	/// 相同的最小化覆盖方式，让最小化的 Sidebar 占用任务栏右端。
	/// 第一次修改前保存任务栏及子窗口的原始几何信息，恢复时使用快照而不是已被修改的当前状态。
	/// </summary>
	public class TaskbarOverlapHelper: IDisposable
	{
		private enum AppliedLayout { None, OverlayOnRight, ShiftRightOfSidebar }
		private sealed class TaskbarChildSnapshot
		{
			public IntPtr Handle;
			public Win32.RECT ClientRect;
			public bool IsTray;
			public bool IsRebar;
			public bool IsStandaloneStart;
			public bool HiddenByOverlay;
			// Last rect written by our overlay. If Explorer changes it while covered (for example when a new
			// notification icon makes TrayNotifyWnd wider), that new rect is the native layout to keep.
			public Win32.RECT AppliedClientRect;
			public bool HasAppliedClientRect;
		}
		[DllImport ("user32.dll", CharSet = CharSet.Unicode)]
		private static extern int GetClassName (IntPtr hWnd, StringBuilder className, int maxCount);
		[DllImport ("user32.dll")]
		private static extern bool IsWindowVisible (IntPtr hWnd);
		private delegate bool EnumWindowsProc (IntPtr hwnd, IntPtr lParam);
		[DllImport ("user32.dll")]
		private static extern bool EnumWindows (EnumWindowsProc callback, IntPtr lParam);
		[DllImport ("user32.dll")]
		private static extern IntPtr GetWindow (IntPtr hwnd, uint command);
		[DllImport ("user32.dll")]
		private static extern IntPtr GetParent (IntPtr hwnd);
		private const uint GW_OWNER = 4;
		[DllImport ("user32.dll")]
		private static extern bool ShowWindow (IntPtr hWnd, int nCmdShow);
		private const int SW_HIDE = 0;
		private const int SW_SHOW = 5;
		private HWND hw = IntPtr.Zero;
		private HwndSource hs = null;
		private Window wpfw = null;
		private DispatcherTimer timer = new DispatcherTimer ();
		private SidebarDirection direction;
		private bool isMinimized;
		public Screen CurrentScreen { get; set; }
		/// <summary>
		/// True while the Sidebar is minimized into the taskbar strip. Longhorn restores the native taskbar first and
		/// then uses the same right-end overlay for both sidebar directions; only the expanded left sidebar shifts content.
		/// </summary>
		public bool IsMinimized
		{
			get { return isMinimized; }
			set
			{
				if (isMinimized == value && !IsRegistered) return;
				isMinimized = value;
				// Re-evaluate even when the value was pre-initialized before registration: minimized layout changes the Sidebar width.
				if (IsRegistered && Overlapped) Timer_Tick (null, null);
			}
		}
		public SidebarDirection Direction
		{
			get { return direction; }
			set
			{
				if (direction == value) return;
				direction = value;
				if (IsRegistered && Overlapped) Timer_Tick (null, null);
			}
		}
		public bool Overlapped { get; private set; }
		/// <summary>
		/// True only while the Vista/7 standalone Start orb is actually hidden because a left expanded Sidebar could not
		/// move it. Used by the Sidebar context menu to offer its Start command only in that exact state.
		/// </summary>
		public bool IsStandaloneStartButtonHidden
		{
			get
			{
				foreach (TaskbarChildSnapshot child in originalChildren)
					if (child.IsStandaloneStart && child.HiddenByOverlay) return true;
				return false;
			}
		}
		public bool IsRegistered { get; private set; } = false;
		private AppliedLayout appliedLayout = AppliedLayout.None;
		private IntPtr originalTaskbarHandle = IntPtr.Zero;
		private IntPtr originalTrayHandle = IntPtr.Zero;
		private IntPtr originalRebarHandle = IntPtr.Zero;
		private Win32.RECT originalTaskbarRect;
		private Win32.RECT originalTrayRect;
		private Win32.RECT originalRebarRect;
		private readonly List<TaskbarChildSnapshot> originalChildren = new List<TaskbarChildSnapshot> ();
		public TaskbarOverlapHelper (Window w)
		{
			wpfw = w;
			var interop = new WindowInteropHelper (w);
			hw = interop.Handle;
			hs = HwndSource.FromHwnd (hw);
			timer.Tick += Timer_Tick;
			timer.Interval = TimeSpan.FromMilliseconds (500);
		}
		public void Register ()
		{
			if (IsRegistered) return;
			if (CurrentScreen != Screen.PrimaryScreen) return;
			if (Overlapped) RestoreLayout ();
			IsRegistered = true;
			timer?.Start ();
			Timer_Tick (null, null);
		}
		public void Unregister ()
		{
			if (timer != null) timer.Stop ();
			IsRegistered = false;
			if (Overlapped) RestoreLayout ();
		}
		private void Timer_Tick (object sender, EventArgs e)
		{
			try
			{
				if (CurrentScreen != Screen.PrimaryScreen)
				{
					if (Overlapped) RestoreLayout ();
					return;
				}
				HWND taskbarHwnd = FindWindowEx (IntPtr.Zero, IntPtr.Zero, "Shell_TrayWnd", null);
				if (taskbarHwnd == IntPtr.Zero)
				{
					if (Overlapped) RestoreLayout ();
					return;
				}
				// Explorer restarted: the old taskbar window is gone, so its snapshot is no longer restorable.
				if (Overlapped && originalTaskbarHandle != (IntPtr) taskbarHwnd) ClearOriginalLayout ();
				Win32.AppBarEdge taskbarEdge = ExplorerShell.GetTaskbarEdge ();
				bool isHorizontal = taskbarEdge == Win32.AppBarEdge.Top || taskbarEdge == Win32.AppBarEdge.Bottom;
				Win32.RECT currentTaskbarRect;
				bool hasTaskbarRect = GetWindowRect (taskbarHwnd, out currentTaskbarRect);
				if (!hasTaskbarRect || (Overlapped && !IsAppliedTaskbarAtExpectedRect (currentTaskbarRect)))
				{
					// Explorer re-docked or resized the native taskbar. Drop our region/child adjustments without moving the
					// taskbar back to the obsolete position; the new native geometry is captured below (or on the next tick).
					if (Overlapped) ReleaseAfterNativeLayoutChange ();
					if (!hasTaskbarRect) return;
				}
				if (!isHorizontal || currentTaskbarRect.Width <= currentTaskbarRect.Height)
				{
					if (Overlapped) RestoreLayout ();
					return;
				}
				// Use the Sidebar's actual screen rectangle in physical pixels. WPF ActualWidth is in DIPs and GetPixelWidth
				// truncates the scaled value, which under-reserves fractional-DPI widths (for example 125% / 150% scaling).
				int sidebarWidth = GetSidebarPhysicalWidth ();
				if (sidebarWidth <= 0 || sidebarWidth >= currentTaskbarRect.Width)
				{
					if (Overlapped) RestoreLayout ();
					return;
				}
				// Minimized Sidebar always lives at the taskbar's right end, even when it was docked on the left before minimizing.
				// In that state the native taskbar must first return to its original layout, then be overlaid on the right.
				AppliedLayout desiredLayout = Direction == SidebarDirection.Left && !IsMinimized ? AppliedLayout.ShiftRightOfSidebar : AppliedLayout.OverlayOnRight;
				if (Overlapped && appliedLayout != desiredLayout) RestoreLayout ();
				if (!Overlapped)
				{
					if (!CaptureOriginalLayout (taskbarHwnd)) return;
					appliedLayout = desiredLayout;
				}
				bool applied = appliedLayout == AppliedLayout.OverlayOnRight
					? ApplyOverlayOnRight (taskbarHwnd, sidebarWidth)
					: ApplyShiftRightOfSidebar (taskbarHwnd, sidebarWidth);
				if (applied) Overlapped = true;
				else RestoreLayout ();
			}
			catch
			{
				if (Overlapped) RestoreLayout ();
			}
		}
		/// <summary>Captures the untouched Explorer taskbar and child layout once, before the first modification.</summary>
		private bool CaptureOriginalLayout (HWND taskbarHwnd)
		{
			ClearOriginalLayout ();
			Win32.RECT taskbarRect;
			if (!GetWindowRect (taskbarHwnd, out taskbarRect) || taskbarRect.Width <= 0 || taskbarRect.Height <= 0) return false;
			originalTaskbarHandle = (IntPtr) taskbarHwnd;
			originalTaskbarRect = taskbarRect;
			// Explorer keeps Shell_TrayWnd itself anchored even when MoveWindow reports success, so the horizontal
			// relocation is applied to its visible child windows while the outer window gets a right-side clipping region.
			for (IntPtr child = FindWindowEx (taskbarHwnd, IntPtr.Zero, null, null); child != IntPtr.Zero; child = FindWindowEx (taskbarHwnd, child, null, null))
			{
				if (!IsWindowVisible (child)) continue;
				Win32.RECT clientRect = GetChildRectInParentClient (taskbarHwnd, child);
				if (clientRect.Width <= 0 || clientRect.Height <= 0) continue;
				var className = new StringBuilder (128);
				GetClassName (child, className, className.Capacity);
				string cls = className.ToString ();
				bool isTray = string.Equals (cls, "TrayNotifyWnd", StringComparison.OrdinalIgnoreCase);
				bool isRebar = string.Equals (cls, "RebarWindow32", StringComparison.OrdinalIgnoreCase);
				originalChildren.Add (new TaskbarChildSnapshot { Handle = child, ClientRect = clientRect, IsTray = isTray, IsRebar = isRebar });
				if (isTray)
				{
					originalTrayHandle = child;
					originalTrayRect = clientRect;
				}
				else if (isRebar)
				{
					originalRebarHandle = child;
					originalRebarRect = clientRect;
				}
			}
			CaptureStandaloneStartButton (taskbarHwnd, taskbarRect);
			return true;
		}
		/// <summary>
		/// Vista and Windows 7 host the Start orb in a separate top-level Button window owned/parented by Shell_TrayWnd,
		/// rather than as a child enumerated by FindWindowEx. It must be part of the snapshot so a left expanded Sidebar
		/// shifts the orb together with the taskbar contents, and so restore/minimize puts it back at the native edge.
		/// Windows 8+ already exposes Start as a regular taskbar child and is captured by the loop above.
		/// </summary>
		private void CaptureStandaloneStartButton (HWND taskbarHwnd, Win32.RECT taskbarRect)
		{
			IntPtr startHandle = IntPtr.Zero;
			EnumWindows ((h, l) =>
			{
				if (!IsWindowVisible (h)) return true;
				if (GetWindow (h, GW_OWNER) != taskbarHwnd && GetParent (h) != taskbarHwnd) return true;
				var className = new StringBuilder (128);
				GetClassName (h, className, className.Capacity);
				string cls = className.ToString ();
				if (!string.Equals (cls, "Button", StringComparison.OrdinalIgnoreCase) &&
					!string.Equals (cls, "Start", StringComparison.OrdinalIgnoreCase)) return true;
				Win32.RECT orbRect;
				if (!GetWindowRect (h, out orbRect) || orbRect.Width <= 0 || orbRect.Height <= 0) return true;
				// The orb straddles the taskbar edge vertically (Vista: top is above the taskbar). Require horizontal overlap
				// with the taskbar so unrelated owned buttons cannot enter the layout snapshot.
				if (orbRect.Right <= taskbarRect.Left || orbRect.Left >= taskbarRect.Right) return true;
				startHandle = h;
				return false;
			}, IntPtr.Zero);
			if (startHandle == IntPtr.Zero) return;
			Win32.RECT orbClientRect = GetChildRectInParentClient (taskbarHwnd, startHandle);
			if (orbClientRect.Width <= 0 || orbClientRect.Height <= 0) return;
			foreach (TaskbarChildSnapshot existing in originalChildren)
				if (existing.Handle == startHandle) return;
			originalChildren.Add (new TaskbarChildSnapshot { Handle = startHandle, ClientRect = orbClientRect, IsStandaloneStart = true });
		}
		private int GetSidebarPhysicalWidth ()
		{
			try
			{
				Win32.RECT sidebarRect;
				if (hw != IntPtr.Zero && GetWindowRect (hw, out sidebarRect))
				{
					int width = sidebarRect.Right - sidebarRect.Left;
					if (width > 0) return width;
				}
			}
			catch { }
			return wpfw.GetPixelWidth ();
		}
		/// <summary>Returns a child window rectangle in its parent's client coordinates.</summary>
		private static Win32.RECT GetChildRectInParentClient (HWND parentHwnd, HWND childHwnd)
		{
			Win32.RECT screenRect;
			if (!GetWindowRect (childHwnd, out screenRect)) return new Win32.RECT (0, 0, 0, 0);
			var topLeft = new Win32.POINT (screenRect.Left, screenRect.Top);
			if (!ScreenToClient (parentHwnd, ref topLeft)) return new Win32.RECT (0, 0, 0, 0);
			int width = screenRect.Right - screenRect.Left;
			int height = screenRect.Bottom - screenRect.Top;
			return new Win32.RECT (topLeft.X, topLeft.Y, topLeft.X + width, topLeft.Y + height);
		}
		private static bool SameRect (Win32.RECT a, Win32.RECT b)
		{
			return a.Left == b.Left && a.Top == b.Top && a.Right == b.Right && a.Bottom == b.Bottom;
		}
		private void RememberAppliedRect (IntPtr handle)
		{
			if (handle == IntPtr.Zero || originalTaskbarHandle == IntPtr.Zero) return;
			foreach (TaskbarChildSnapshot child in originalChildren)
			{
				if (child.Handle != handle) continue;
				child.AppliedClientRect = GetChildRectInParentClient (originalTaskbarHandle, handle);
				child.HasAppliedClientRect = true;
				return;
			}
		}
		/// <summary>
		/// Explorer owns the notification area contents. While the Sidebar covers the taskbar a new tray icon can make
		/// Explorer re-layout TrayNotifyWnd and ReBarWindow32. Detect that drift from our last MoveWindow and adopt the
		/// natively calculated rectangle as the new baseline, otherwise restoring the stale pre-overlay width clips the
		/// WinXP clock (the tray contents no longer fit inside it).
		/// </summary>
		private void AdoptNativeGeometryIfChanged (IntPtr handle)
		{
			if (handle == IntPtr.Zero || originalTaskbarHandle == IntPtr.Zero) return;
			foreach (TaskbarChildSnapshot child in originalChildren)
			{
				if (child.Handle != handle || !child.HasAppliedClientRect) continue;
				Win32.RECT current = GetChildRectInParentClient (originalTaskbarHandle, handle);
				if (current.Width <= 0 || current.Height <= 0 || SameRect (current, child.AppliedClientRect)) return;
				child.ClientRect = current;
				child.HasAppliedClientRect = false;
				if (child.IsTray) originalTrayRect = current;
				else if (child.IsRebar) originalRebarRect = current;
				return;
			}
		}

		/// <summary>Right sidebar: keep the taskbar in place and clip/hide only the end covered by the Sidebar.</summary>
		private bool ApplyOverlayOnRight (HWND taskbarHwnd, int sidebarWidth)
		{
			int visibleWidth = originalTaskbarRect.Width - sidebarWidth;
			if (visibleWidth <= 0) return false;
			AdoptNativeGeometryIfChanged (originalTrayHandle);
			AdoptNativeGeometryIfChanged (originalRebarHandle);
			if (originalTrayHandle != IntPtr.Zero)
			{
				MoveWindow (originalTrayHandle, originalTrayRect.Left, originalTrayRect.Top, 0, originalTrayRect.Height, true);
				RememberAppliedRect (originalTrayHandle);
			}
			if (originalRebarHandle != IntPtr.Zero)
			{
				int rebarWidth = visibleWidth - originalRebarRect.Left;
				if (rebarWidth < 0) rebarWidth = 0;
				MoveWindow (originalRebarHandle, originalRebarRect.Left, originalRebarRect.Top, rebarWidth, originalRebarRect.Height, true);
				RememberAppliedRect (originalRebarHandle);
			}
			if (!ApplyTaskbarRegion (taskbarHwnd, 0, 0, visibleWidth, originalTaskbarRect.Height)) return false;
			RefreshTaskbarWindows ();
			return true;
		}
		/// <summary>
		/// Left sidebar with a top/bottom taskbar: mirror the right-side overlay across the screen.
		/// Explorer pins Shell_TrayWnd to the left edge, so keep the outer window anchored and clip it to
		/// [sidebarWidth, width]. Hide the tray just as Longhorn does on either side, move the remaining
		/// visible children right by sidebarWidth, and let the rebar fill up to the screen's right edge.
		/// </summary>
		private bool ApplyShiftRightOfSidebar (HWND taskbarHwnd, int sidebarWidth)
		{
			int originalWidth = originalTaskbarRect.Width;
			int visibleWidth = originalWidth - sidebarWidth;
			if (visibleWidth <= 0) return false;
			if (originalChildren.Count == 0) return false;
			AdoptNativeGeometryIfChanged (originalTrayHandle);
			AdoptNativeGeometryIfChanged (originalRebarHandle);
			// Longhorn never shows the notification/tray area when its Sidebar overlaps the taskbar, including on the left.
			if (originalTrayHandle != IntPtr.Zero)
			{
				MoveWindow (originalTrayHandle, originalTrayRect.Left, originalTrayRect.Top, 0, originalTrayRect.Height, true);
				RememberAppliedRect (originalTrayHandle);
			}
			// Vista/7 Start is an owned top-level window that Explorer anchors: MoveWindow reports success but leaves it at
			// the native left edge. Try to move it with the rest; if Explorer refuses, hide the orb while the left Sidebar
			// covers its place and let the remaining taskbar fill the freed inset from the Sidebar edge instead of leaving
			// a Start-button-sized hole. Win8+ has a regular child Start window, which moves normally.
			int hiddenAnchoredOrbWidth = 0;
			foreach (TaskbarChildSnapshot child in originalChildren)
			{
				if (!child.IsStandaloneStart) continue;
				int orbLeft = child.ClientRect.Left + sidebarWidth;
				MoveWindow (child.Handle, orbLeft, child.ClientRect.Top, child.ClientRect.Width, child.ClientRect.Height, true);
				Win32.RECT actual = GetChildRectInParentClient (originalTaskbarHandle, child.Handle);
				if (Math.Abs (actual.Left - orbLeft) > 1)
				{
					ShowWindow (child.Handle, SW_HIDE);
					child.HiddenByOverlay = !IsWindowVisible (child.Handle);
					if (child.HiddenByOverlay)
						hiddenAnchoredOrbWidth = Math.Max (hiddenAnchoredOrbWidth, child.ClientRect.Width);
				}
				else
				{
					child.HiddenByOverlay = false;
				}
			}
			int contentShift = sidebarWidth - hiddenAnchoredOrbWidth;
			foreach (TaskbarChildSnapshot child in originalChildren)
			{
				if (child.IsTray || child.IsStandaloneStart) continue;
				int newLeft = child.ClientRect.Left + contentShift;
				int newWidth;
				if (child.IsRebar)
				{
					// With the tray hidden, the rebar fills the whole remaining width after its shifted left edge.
					newWidth = originalWidth - newLeft;
				}
				else
				{
					newWidth = child.ClientRect.Width;
				}
				if (newWidth < 0) newWidth = 0;
				MoveWindow (child.Handle, newLeft, child.ClientRect.Top, newWidth, child.ClientRect.Height, true);
				if (child.IsRebar) RememberAppliedRect (child.Handle);
			}
			if (!ApplyTaskbarRegion (taskbarHwnd, sidebarWidth, 0, originalWidth, originalTaskbarRect.Height)) return false;
			RefreshTaskbarWindows ();
			return true;
		}
		private bool IsAppliedTaskbarAtExpectedRect (Win32.RECT currentTaskbarRect)
		{
			if (originalTaskbarHandle == IntPtr.Zero) return false;
			// The outer Shell_TrayWnd is never moved; only its region and children are changed.
			return currentTaskbarRect.Left == originalTaskbarRect.Left && currentTaskbarRect.Top == originalTaskbarRect.Top &&
				currentTaskbarRect.Width == originalTaskbarRect.Width && currentTaskbarRect.Height == originalTaskbarRect.Height;
		}
		/// <summary>Releases our region after Explorer itself changed the taskbar layout; Explorer owns the new child layout.</summary>
		private void ReleaseAfterNativeLayoutChange ()
		{
			try
			{
				if (originalTaskbarHandle != IntPtr.Zero) SetWindowRgn (originalTaskbarHandle, IntPtr.Zero, true);
			}
			finally { ClearOriginalLayout (); }
		}
		private static bool ApplyTaskbarRegion (HWND taskbarHwnd, int left, int top, int right, int bottom)
		{
			if (right <= left || bottom <= top) return false;
			IntPtr region = CreateRectRgn (left, top, right, bottom);
			if (region == IntPtr.Zero) return false;
			// On success the system owns the region handle; it must not be deleted here.
			if (SetWindowRgn (taskbarHwnd, region, true) == 0)
			{
				DeleteObject (region);
				return false;
			}
			return true;
		}
		private void RefreshTaskbarWindows ()
		{
			// Vista's composited taskbar can leave the formerly clipped/zero-width area blank after geometry and the
			// window region are restored: UpdateWindow only paints when a paint region already exists. Invalidate the
			// frame and all descendants and paint synchronously, both while overlaying and (most importantly) on restore.
			const uint RDW_INVALIDATE = 0x0001;
			const uint RDW_ERASE = 0x0004;
			const uint RDW_ALLCHILDREN = 0x0080;
			const uint RDW_UPDATENOW = 0x0100;
			const uint RDW_FRAME = 0x0400;
			uint flags = RDW_INVALIDATE | RDW_ERASE | RDW_ALLCHILDREN | RDW_UPDATENOW | RDW_FRAME;
			try
			{
				if (originalTaskbarHandle != IntPtr.Zero)
				{
					RedrawWindow (originalTaskbarHandle, IntPtr.Zero, IntPtr.Zero, flags);
					((HWND) originalTaskbarHandle).Update ();
				}
			}
			catch { }
			foreach (TaskbarChildSnapshot child in originalChildren)
			{
				if (child.HiddenByOverlay) continue;
				try
				{
					RedrawWindow (child.Handle, IntPtr.Zero, IntPtr.Zero, flags);
					((HWND) child.Handle).Update ();
				}
				catch { }
			}
		}
		private void ClearOriginalLayout ()
		{
			originalTaskbarHandle = IntPtr.Zero;
			originalTrayHandle = IntPtr.Zero;
			originalRebarHandle = IntPtr.Zero;
			originalTaskbarRect = new Win32.RECT (0, 0, 0, 0);
			originalTrayRect = new Win32.RECT (0, 0, 0, 0);
			originalRebarRect = new Win32.RECT (0, 0, 0, 0);
			originalChildren.Clear ();
			appliedLayout = AppliedLayout.None;
			Overlapped = false;
		}
		/// <summary>Restores the taskbar region and every moved child window from the original snapshot. Safe to call repeatedly.</summary>
		public void RestoreLayout ()
		{
			if (!Overlapped && originalTaskbarHandle == IntPtr.Zero) return;
			try
			{
				if (originalTaskbarHandle != IntPtr.Zero)
				{
					SetWindowRgn (originalTaskbarHandle, IntPtr.Zero, true);
					// Explorer may have re-laid out the tray while it was covered (for example after a new icon was
					// registered). Keep that native geometry instead of overwriting it with the stale snapshot.
					AdoptNativeGeometryIfChanged (originalTrayHandle);
					AdoptNativeGeometryIfChanged (originalRebarHandle);
					foreach (TaskbarChildSnapshot child in originalChildren)
					{
						// An anchored Vista/7 orb was hidden rather than moved while the left Sidebar covered it. Show it again
						// before restoring geometry/repainting so minimize, direction changes and closing all return the orb.
						if (child.HiddenByOverlay)
						{
							ShowWindow (child.Handle, SW_SHOW);
							child.HiddenByOverlay = false;
						}
						MoveWindow (child.Handle, child.ClientRect.Left, child.ClientRect.Top, child.ClientRect.Width, child.ClientRect.Height, true);
					}
					RefreshTaskbarWindows ();
				}
			}
			finally { ClearOriginalLayout (); }
		}
		public void Dispose ()
		{
			Unregister ();
			timer = null;
			hs?.Dispose ();
			wpfw = null;
			CurrentScreen = null;
		}
	}
}

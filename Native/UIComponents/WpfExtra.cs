using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;
namespace Sidebar
{
	/// <summary>
	/// Right-click event args. IsTouch=true indicates touch long-press; false indicates mouse right-click.
	/// 右键事件参数。IsTouch=true 表示触屏长按；false 表示鼠标右键。
	/// </summary>
	public sealed class RightClickEventArgs: RoutedEventArgs
	{
		/// <summary>true = touch long-press; false = mouse right-click. true = 触屏长按；false = 鼠标右键。</summary>
		public bool IsTouch { get; private set; }
		public RightClickEventArgs (bool isTouch) : base () { this.IsTouch = isTouch; }
		protected override void InvokeEventHandler (Delegate genericHandler, object genericTarget)
		{
			var handler = genericHandler as EventHandler<RightClickEventArgs>;
			if (handler != null) handler (genericTarget, this);
		}
	}
	/// <summary>
	/// Attached properties and attached RoutedEvent for right-click on any UIElement.
	/// 给任意 UIElement 添加右键能力的附加属性 + 附加路由事件。
	/// local:RightClick.Command="{Binding RightClickCommand}"
	/// local:RightClick.CommandParameter="{Binding}"
	/// local:RightClick.SuppressContextMenu="True"
	/// local:RightClick.RightClick="OnXxxRightClick"
	/// </summary>
	public static class RightClick
	{
		private sealed class ElementState
		{
			public DateTime LastHandled;
			public DateTime LastStylusHandled;
		}
		private static readonly ConditionalWeakTable<DependencyObject, ElementState> _states = new ConditionalWeakTable<DependencyObject, ElementState> ();
		private static ElementState GetState (DependencyObject d) { return _states.GetValue (d, k => new ElementState ()); }
		public static readonly RoutedEvent RightClickEvent = EventManager.RegisterRoutedEvent ("RightClick", RoutingStrategy.Bubble, typeof (EventHandler<RightClickEventArgs>), typeof (RightClick));
		public static readonly DependencyProperty CommandProperty = DependencyProperty.RegisterAttached ("Command", typeof (ICommand), typeof (RightClick), new FrameworkPropertyMetadata (null));
		public static ICommand GetCommand (DependencyObject d) { return (ICommand)d.GetValue (CommandProperty); }
		public static void SetCommand (DependencyObject d, ICommand value) { d.SetValue (CommandProperty, value); }
		public static readonly DependencyProperty CommandParameterProperty = DependencyProperty.RegisterAttached ("CommandParameter", typeof (object), typeof (RightClick), new FrameworkPropertyMetadata (null));
		public static object GetCommandParameter (DependencyObject d) { return d.GetValue (CommandParameterProperty); }
		public static void SetCommandParameter (DependencyObject d, object value) { d.SetValue (CommandParameterProperty, value); }
		public static readonly DependencyProperty SuppressContextMenuProperty = DependencyProperty.RegisterAttached ("SuppressContextMenu", typeof (bool), typeof (RightClick), new FrameworkPropertyMetadata (true));
		public static bool GetSuppressContextMenu (DependencyObject d) { return (bool)d.GetValue (SuppressContextMenuProperty); }
		public static void SetSuppressContextMenu (DependencyObject d, bool value) { d.SetValue (SuppressContextMenuProperty, value); }
		static RightClick ()
		{
			EventManager.RegisterClassHandler (typeof (UIElement), UIElement.PreviewMouseRightButtonUpEvent, new MouseButtonEventHandler (OnPreviewMouseRightButtonUp), true);
			EventManager.RegisterClassHandler (typeof (UIElement), UIElement.PreviewStylusSystemGestureEvent, new StylusSystemGestureEventHandler (OnPreviewStylusSystemGesture), true);
		}
		public static void AddRightClickHandler (DependencyObject d, EventHandler<RightClickEventArgs> handler)
		{
			var element = d as UIElement;
			if (element == null || handler == null) return;
			element.AddHandler (RightClickEvent, handler);
		}
		public static void RemoveRightClickHandler (DependencyObject d, EventHandler<RightClickEventArgs> handler)
		{
			var element = d as UIElement;
			if (element == null || handler == null) return;
			element.RemoveHandler (RightClickEvent, handler);
		}
		private static void OnPreviewMouseRightButtonUp (object sender, MouseButtonEventArgs e) { Handle (sender, e, false); }
		private static void OnPreviewStylusSystemGesture (object sender, StylusSystemGestureEventArgs e)
		{
			if (e.SystemGesture != SystemGesture.RightTap) return;
			Handle (sender, e, true);
		}
		private static void Handle (object sender, RoutedEventArgs args, bool isTouch)
		{
			var element = sender as UIElement;
			if (element == null) return;
			if (!ReferenceEquals (element, args.OriginalSource)) return;
			bool suppress = FindSuppressContextMenu (element);
			if (suppress) args.Handled = true;
			if (!isTouch)
			{
				var mbe = args as MouseButtonEventArgs;
				if (mbe != null && mbe.StylusDevice != null)
				{
					var st = GetState (element);
					if ((DateTime.UtcNow - st.LastStylusHandled).TotalMilliseconds < 1000) return;
				}
			}
			var state = GetState (element);
			var now = DateTime.UtcNow;
			if ((now - state.LastHandled).TotalMilliseconds < 400) return;
			state.LastHandled = now;
			if (isTouch) state.LastStylusHandled = now;
			DependencyObject current = element;
			while (current != null)
			{
				if (current.ReadLocalValue (CommandProperty) != DependencyProperty.UnsetValue)
				{
					var command = GetCommand (current);
					if (command != null)
					{
						object parameter = GetCommandParameter (current);
						if (parameter == null) { var fe = current as FrameworkElement; if (fe != null) parameter = fe.DataContext; }
						if (command.CanExecute (parameter)) command.Execute (parameter);
					}
					break;
				}
				current = GetParent (current);
			}
			element.RaiseEvent (new RightClickEventArgs (isTouch) { RoutedEvent = RightClickEvent });
		}
		private static bool FindSuppressContextMenu (DependencyObject element)
		{
			var current = element;
			while (current != null)
			{
				if (current.ReadLocalValue (SuppressContextMenuProperty) != DependencyProperty.UnsetValue)
					return GetSuppressContextMenu (current);
				current = GetParent (current);
			}
			return false;
		}
		private static DependencyObject GetParent (DependencyObject d)
		{
			if (d is Visual || d is Visual3D) return VisualTreeHelper.GetParent (d);
			return LogicalTreeHelper.GetParent (d);
		}
	}
	public sealed class DoubleClickEventArgs: RoutedEventArgs
	{
		public MouseButton Button { get; private set; }
		public bool IsTouch { get; private set; }
		public DoubleClickEventArgs (MouseButton button, bool isTouch) : base () { this.Button = button; this.IsTouch = isTouch; }
		protected override void InvokeEventHandler (Delegate genericHandler, object genericTarget)
		{
			var handler = genericHandler as EventHandler<DoubleClickEventArgs>;
			if (handler != null) handler (genericTarget, this);
		}
	}
	/// <summary>
	/// Attached RoutedEvents for left/right double-click on any UIElement, adapted for mouse, touch and stylus.
	/// 给任意 UIElement 添加左键/右键双击能力的附加路由事件，适配鼠标、触屏、触屏笔。
	/// local:DoubleClick.LeftDoubleClick="OnXxxLeftDoubleClick"
	/// local:DoubleClick.RightDoubleClick="OnXxxRightDoubleClick"
	/// </summary>
	public static class DoubleClick
	{
		[DllImport ("user32.dll")]
		private static extern uint GetDoubleClickTime ();
		[DllImport ("user32.dll")]
		private static extern int GetSystemMetrics (int nIndex);
		private const int SM_CXDOUBLECLK = 36;
		private const int SM_CYDOUBLECLK = 37;
		private sealed class ElementState
		{
			public DateTime LastLeftDownTime;
			public Point LastLeftDownPos;
			public DateTime LastRightDownTime;
			public Point LastRightDownPos;
		}
		private static readonly ConditionalWeakTable<DependencyObject, ElementState> _states = new ConditionalWeakTable<DependencyObject, ElementState> ();
		private static ElementState GetState (DependencyObject d) { return _states.GetValue (d, k => new ElementState ()); }
		public static readonly RoutedEvent LeftDoubleClickEvent = EventManager.RegisterRoutedEvent ("LeftDoubleClick", RoutingStrategy.Bubble, typeof (EventHandler<DoubleClickEventArgs>), typeof (DoubleClick));
		public static readonly RoutedEvent RightDoubleClickEvent = EventManager.RegisterRoutedEvent ("RightDoubleClick", RoutingStrategy.Bubble, typeof (EventHandler<DoubleClickEventArgs>), typeof (DoubleClick));
		static DoubleClick ()
		{
			EventManager.RegisterClassHandler (typeof (UIElement), UIElement.PreviewMouseLeftButtonDownEvent, new MouseButtonEventHandler (OnPreviewMouseLeftButtonDown), true);
			EventManager.RegisterClassHandler (typeof (UIElement), UIElement.PreviewMouseRightButtonDownEvent, new MouseButtonEventHandler (OnPreviewMouseRightButtonDown), true);
			EventManager.RegisterClassHandler (typeof (UIElement), UIElement.PreviewStylusDownEvent, new StylusDownEventHandler (OnPreviewStylusDown), true);
			EventManager.RegisterClassHandler (typeof (UIElement), UIElement.PreviewStylusSystemGestureEvent, new StylusSystemGestureEventHandler (OnPreviewStylusSystemGesture), true);
		}
		public static void AddLeftDoubleClickHandler (DependencyObject d, EventHandler<DoubleClickEventArgs> handler) { var element = d as UIElement; if (element == null || handler == null) return; element.AddHandler (LeftDoubleClickEvent, handler); }
		public static void RemoveLeftDoubleClickHandler (DependencyObject d, EventHandler<DoubleClickEventArgs> handler) { var element = d as UIElement; if (element == null || handler == null) return; element.RemoveHandler (LeftDoubleClickEvent, handler); }
		public static void AddRightDoubleClickHandler (DependencyObject d, EventHandler<DoubleClickEventArgs> handler) { var element = d as UIElement; if (element == null || handler == null) return; element.AddHandler (RightDoubleClickEvent, handler); }
		public static void RemoveRightDoubleClickHandler (DependencyObject d, EventHandler<DoubleClickEventArgs> handler) { var element = d as UIElement; if (element == null || handler == null) return; element.RemoveHandler (RightDoubleClickEvent, handler); }
		private static void OnPreviewMouseLeftButtonDown (object sender, MouseButtonEventArgs e)
		{
			var element = sender as UIElement;
			if (element == null || !ReferenceEquals (element, e.OriginalSource)) return;
			if (e.StylusDevice != null) return;
			HandleLeft (element, e.GetPosition (element), DateTime.UtcNow, false);
		}
		private static void OnPreviewMouseRightButtonDown (object sender, MouseButtonEventArgs e)
		{
			var element = sender as UIElement;
			if (element == null || !ReferenceEquals (element, e.OriginalSource)) return;
			if (e.StylusDevice != null) return;
			HandleRight (element, e.GetPosition (element), DateTime.UtcNow, false);
		}
		private static void OnPreviewStylusDown (object sender, StylusDownEventArgs e)
		{
			var element = sender as UIElement;
			if (element == null || !ReferenceEquals (element, e.OriginalSource)) return;
			if (e.StylusDevice == null || e.StylusDevice.TabletDevice == null) return;
			if (e.StylusDevice.TabletDevice.Type != TabletDeviceType.Touch && e.StylusDevice.TabletDevice.Type != TabletDeviceType.Stylus) return;
			HandleLeft (element, e.GetPosition (element), DateTime.UtcNow, true);
		}
		private static void OnPreviewStylusSystemGesture (object sender, StylusSystemGestureEventArgs e)
		{
			if (e.SystemGesture != SystemGesture.RightTap) return;
			var element = sender as UIElement;
			if (element == null || !ReferenceEquals (element, e.OriginalSource)) return;
			HandleRight (element, e.GetPosition (element), DateTime.UtcNow, true);
		}
		private static void HandleLeft (UIElement element, Point pos, DateTime now, bool isTouch)
		{
			var state = GetState (element);
			if (IsDouble (state.LastLeftDownTime, state.LastLeftDownPos, now, pos, MouseButton.Left, isTouch))
			{
				state.LastLeftDownTime = DateTime.MinValue;
				element.RaiseEvent (new DoubleClickEventArgs (MouseButton.Left, isTouch) { RoutedEvent = LeftDoubleClickEvent });
			}
			else
			{
				state.LastLeftDownTime = now;
				state.LastLeftDownPos = pos;
			}
		}
		private static void HandleRight (UIElement element, Point pos, DateTime now, bool isTouch)
		{
			var state = GetState (element);
			if (IsDouble (state.LastRightDownTime, state.LastRightDownPos, now, pos, MouseButton.Right, isTouch))
			{
				state.LastRightDownTime = DateTime.MinValue;
				element.RaiseEvent (new DoubleClickEventArgs (MouseButton.Right, isTouch) { RoutedEvent = RightDoubleClickEvent });
			}
			else
			{
				state.LastRightDownTime = now;
				state.LastRightDownPos = pos;
			}
		}
		private static bool IsDouble (DateTime last, Point lastPos, DateTime now, Point pos, MouseButton button, bool isTouch)
		{
			if (last == DateTime.MinValue) return false;
			double threshold = GetDoubleClickTime ();
			if (isTouch && button == MouseButton.Right) threshold = Math.Max (threshold, 1000);
			if ((now - last).TotalMilliseconds > threshold) return false;
			if (Math.Abs (lastPos.X - pos.X) > GetSystemMetrics (SM_CXDOUBLECLK)) return false;
			if (Math.Abs (lastPos.Y - pos.Y) > GetSystemMetrics (SM_CYDOUBLECLK)) return false;
			return true;
		}
	}
}
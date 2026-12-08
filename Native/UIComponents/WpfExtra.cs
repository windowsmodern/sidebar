using System;
using System.Runtime.CompilerServices;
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
}
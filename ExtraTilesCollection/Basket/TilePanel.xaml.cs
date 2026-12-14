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
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Navigation;
using System.Windows.Shapes;

namespace WindowsModern.Basket
{
	/// <summary>
	/// TilePanel.xaml 的交互逻辑
	/// </summary>
	public partial class TilePanel: UserControl
	{
		public TilePanel ()
		{
			InitializeComponent ();
			DataContextChanged -= TilePanel_DataContextChanged;
			DataContextChanged += TilePanel_DataContextChanged;
		}

		private void UserControl_DragOver (object sender, DragEventArgs e)
		{
			e.Effects = e.Data.GetDataPresent (DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
			e.Handled = true;
		}
		private void UserControl_Drop (object sender, DragEventArgs e)
		{
			var paths = e.Data.GetData (DataFormats.FileDrop) as string [];
			if (paths != null)
			{
				var vm = DataContext as BasketViewModel;
				if (vm != null)
				{
					foreach (var path in paths)
					{
						vm.Add (path);
					}
				}
			}
			e.Handled = true;
		}
		private void UserControl_Loaded (object sender, RoutedEventArgs e)
		{
			DataContextChanged -= TilePanel_DataContextChanged;
			DataContextChanged += TilePanel_DataContextChanged;
		}
		private BasketViewModel _vm;
		private void TilePanel_DataContextChanged (object sender, DependencyPropertyChangedEventArgs e)
		{
			if (_vm != null)
			{
				_vm.PropertyChanged -= _vm_PropertyChanged;
			}
			_vm = DataContext as BasketViewModel;
			if (_vm != null)
			{
				_vm.PropertyChanged -= _vm_PropertyChanged;
				_vm.PropertyChanged += _vm_PropertyChanged;
			}
		}
		private void _vm_PropertyChanged (object sender, System.ComponentModel.PropertyChangedEventArgs e)
		{
			if (e.PropertyName == "IsEmpty")
			{
				if (_vm.IsEmpty)
				{
					var sb = TryFindResource ("WatermarkFadeInStoryboard") as Storyboard;
					if (sb != null)
					{
						sb.Begin (this);
					}
				}
				else
				{
					var sb = TryFindResource ("WatermarkFadeOutStoryboard") as Storyboard;
					if (sb != null)
					{
						sb.Begin (this);
					}
				}
			}
			else if (e.PropertyName == "Count")
			{
				// 先清除旧动画并重置透明度，防止连续快速拖放时动画不触发
				CountShow.BeginAnimation (UIElement.OpacityProperty, null);
				CountShow.Opacity = 1;
				var sb = TryFindResource ("CountFadeOutStoryboard") as Storyboard;
				if (sb != null)
				{
					sb.Begin (this);
				}
			}
		}
		private void UserControl_Unloaded (object sender, RoutedEventArgs e)
		{
			DataContextChanged -= TilePanel_DataContextChanged;
		}
	}
}

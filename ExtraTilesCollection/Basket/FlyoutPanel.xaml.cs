using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Navigation;
using System.Windows.Shapes;

namespace WindowsModern.Basket
{
	/// <summary>
	/// FlyoutPanel.xaml 的交互逻辑
	/// </summary>
	public partial class FlyoutPanel: UserControl
	{
		public FlyoutPanel ()
		{
			InitializeComponent ();
			RemoveButton.ToolTip = Tile.Instance.Region.StringResources.SuitableResource ("TILE_BASKET_REMOVE");
			RemoveButton.IsEnabled = false;
		}
		private void FileList_SelectionChanged (object sender, SelectionChangedEventArgs e)
		{
			RemoveButton.IsEnabled = FileList.SelectedItem != null;
		}
		private void RemoveButton_Click (object sender, RoutedEventArgs e)
		{
			var _vm = DataContext as BasketViewModel;
			string [] arr = new string [FileList.SelectedItems?.Count ?? 0];
			for (int i = 0; i < (FileList.SelectedItems?.Count ?? 0); i ++)
			{
				arr [i] = FileList.SelectedItems [i] as string;
			}
			foreach (string item in arr)
			{
				_vm.Remove (item);
			}
		}
		private void FileList_LeftDoubleClick (object sender, Sidebar.DoubleClickEventArgs e)
		{
			if (e.Button != System.Windows.Input.MouseButton.Left)
			{
				return;
			}
			string path = GetPathFromOriginalSource (e.OriginalSource);
			if (!string.IsNullOrEmpty (path))
			{
				try
				{
					Process.Start (new ProcessStartInfo (path) { UseShellExecute = true });
				}
				catch
				{
				}
			}
		}
		private void FileList_RightClick (object sender, Sidebar.RightClickEventArgs e)
		{
			string path = GetPathFromOriginalSource (e.OriginalSource);
			if (string.IsNullOrEmpty (path))
			{
				return;
			}
			var source = e.OriginalSource as DependencyObject;
			while (source != null && !(source is ListViewItem))
			{
				source = VisualTreeHelper.GetParent (source);
			}
			if (source != null)
			{
				FileList.SelectedItem = (source as ListViewItem).DataContext;
			}
			IntPtr hwnd = new WindowInteropHelper (Window.GetWindow (this)).Handle;
			ShellContextMenu.Show (path, hwnd);
		}
		private string GetPathFromOriginalSource (object originalSource)
		{
			var source = originalSource as DependencyObject;
			while (source != null && !(source is ListViewItem))
			{
				source = VisualTreeHelper.GetParent (source);
			}
			if (source != null)
			{
				return (source as ListViewItem).DataContext as string;
			}
			return null;
		}
	}
}

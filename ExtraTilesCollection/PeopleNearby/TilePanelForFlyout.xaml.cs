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
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Navigation;
using System.Windows.Shapes;

namespace WindowsModern.PeopleNearby
{
	/// <summary>
	/// TilePanel.xaml 的交互逻辑
	/// </summary>
	public partial class TilePanelForFlyout: UserControl
	{
		private Tile inst => Tile.Instance;
		public TilePanelForFlyout ()
		{
			InitializeComponent ();
			UpdateStatusDisplay ();
			UpdatePeopleCount ();
		}
		public void UpdateStatusDisplay ()
		{
			ImageState.SetResourceReference (ContentProperty, (inst?.IsAlreadyJoined ?? false) ? "TilePeopleNearbyOnImage" : "TilePeopleNearbyOffImage");
			string resname = null;
			switch (inst?.Status ?? PeopleNearbyState.NoJoin)
			{
				default:
				case PeopleNearbyState.NoJoin:
					resname = "TILE_PEOPLENEARBY_JOIN"; break;
				case PeopleNearbyState.Standby:
					resname = "TILE_PEOPLENEARBY_STANDBY"; break;
				case PeopleNearbyState.Joined:
					resname = "TILE_PEOPLENEARBY_LEAVE"; break;
			}
			TextState.Content = inst?.Region?.StringResources?.SuitableResource (resname);
			TextNearby.Visibility = (inst?.IsAlreadyJoined ?? false) ? Visibility.Visible : Visibility.Hidden;
		}
		public void UpdatePeopleCount ()
		{
			TextNearby.Content = String.Format (inst?.Region?.StringResources?.SuitableResource ("TILE_PEOPLENEARBY_NEARBYCOUNT") ?? " ", inst?.PeopleCount ?? 0);
		}
		private void UserControl_Loaded (object sender, RoutedEventArgs e)
		{
			if (inst != null)
			{
				UpdateStatusDisplay ();
				UpdatePeopleCount ();
				inst.PropertyChanged -= Inst_PropertyChanged;
				inst.PropertyChanged += Inst_PropertyChanged;
			}
		}
		private void Inst_PropertyChanged (object sender, System.ComponentModel.PropertyChangedEventArgs e)
		{
			switch (e.PropertyName)
			{
				case nameof (inst.Status):
					UpdateStatusDisplay (); break;
				case nameof (inst.PeopleCount):
					UpdatePeopleCount (); break;
			}
		}
		private void UserControl_Unloaded (object sender, RoutedEventArgs e)
		{
			if (inst != null)
			{
				inst.PropertyChanged -= Inst_PropertyChanged;
			}
		}
		private void TextState_Click (object sender, RoutedEventArgs e)
		{
			if (inst != null) inst.DoJoinPeopleNearby = !inst.DoJoinPeopleNearby;
		}
		private void TextNearby_Click (object sender, RoutedEventArgs e)
		{
			Process.Start ("wab.exe");
		}
	}
}

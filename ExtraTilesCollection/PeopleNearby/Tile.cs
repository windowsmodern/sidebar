using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Sidebar;

namespace WindowsModern.PeopleNearby
{
	public enum PeopleNearbyState
	{
		NoJoin,
		Standby,
		Joined
	}
	public class Tile: TileBaseEx, INotifyPropertyChanged
	{
		public static Tile Instance { get; set; }
		private TilePanel tilePanel;
		private bool doJoinPeopleNearby = false;
		private ulong peopleCount = 0;
		private PeopleNearbyState joinState = PeopleNearbyState.NoJoin;
		private FlyoutPanel flyoutPanel;
		private PeopleNearbyModel nearbyModel;
		private bool isAlreadyJoined => joinState == PeopleNearbyState.Joined;
		private ImageSource defaultIcon;
		private PropertyChangedEventHandler propertyChanged = null;
		private string nickname = null;
		private bool joinAtLogin = false;
		public event PropertyChangedEventHandler PropertyChanged { add { propertyChanged += value; } remove { propertyChanged -= value; } }
		public bool DoJoinPeopleNearby
		{
			get { return doJoinPeopleNearby; }
			set
			{
				doJoinPeopleNearby = value;
				propertyChanged?.Invoke (this, new PropertyChangedEventArgs (nameof (DoJoinPeopleNearby)));
			}
		}
		public bool IsAlreadyJoined => isAlreadyJoined;
		public PeopleNearbyState Status
		{
			get { return joinState; }
			set
			{
				var lastValue = isAlreadyJoined;
				joinState = value;
				propertyChanged?.Invoke (this, new PropertyChangedEventArgs (nameof (Status)));
				if (lastValue != isAlreadyJoined)
				{
					propertyChanged?.Invoke (this, new PropertyChangedEventArgs (nameof (IsAlreadyJoined)));
				}
			}
		}
		public ulong PeopleCount
		{
			get { return peopleCount; }
			set
			{
				peopleCount = value;
				propertyChanged?.Invoke (this, new PropertyChangedEventArgs (nameof (PeopleCount)));
			}
		}
		public PeopleNearbyModel NearbyManager => nearbyModel;
		public string NickName
		{
			get { return nickname; }
			set
			{
				if (nickname == value) return;
				Config.Xml.Global.Set ("NickName", nickname = value);
				if (nearbyModel != null)
				{
					nearbyModel.DisplayName = nickname ?? nearbyModel.DisplayName ?? Environment.UserName;
				}
				propertyChanged?.Invoke (this, new PropertyChangedEventArgs (nameof (NickName)));
			}
		}
		public bool JoinAtLogin
		{
			get { return joinAtLogin; }
			set
			{
				Config.Xml.Global.Set ("JoinAtLogin", joinAtLogin = value);
				propertyChanged?.Invoke (this, new PropertyChangedEventArgs (nameof (JoinAtLogin)));
			}
		}
		public override void Initialize ()
		{
			Instance = this;
			tilePanel = new TilePanel ();
			ContentArea.Children.Add (tilePanel);
			var iconPath = Application.VisualElements.Logo;
			iconPath = Path.Combine (Region.FolderPath, Region.FileResources.SuitableResource (iconPath, iconPath) ?? iconPath);
			defaultIcon = new BitmapImage (new Uri (iconPath, UriKind.RelativeOrAbsolute));
			if (defaultIcon.CanFreeze) defaultIcon.Freeze ();
			Icon = isAlreadyJoined ? 
				(tilePanel.TryFindResource ("TilePeopleNearbyIcon") as ImageSource ?? defaultIcon) : 
				(tilePanel.TryFindResource ("TilePeopleNearbyIconDisconnect") as ImageSource ?? defaultIcon);
			PropertyChanged += Tile_PropertyChanged;
			nickname = Config.Xml.Global.Get <string> ("NickName");
			nearbyModel = new PeopleNearbyModel (new PeopleNearbyOptions {
				OwnerWindowHandle = IntPtr.Zero,
			});
			nearbyModel.DisplayName = nickname ?? nearbyModel.DisplayName ?? Environment.UserName;
			nearbyModel.PropertyChanged += NearbyModel_PropertyChanged;
			nearbyModel.NearbyPeopleChanged += NearbyModel_NearbyPeopleChanged;
			Status = nearbyModel.Status;
			PeopleCount = nearbyModel.PeopleCount;
			nearbyModel.SetTemporaryContactsEnabled (true);
			joinAtLogin = Config.Xml.Global.Get <bool> ("JoinAtLogin");
			doJoinPeopleNearby = joinAtLogin;
			if (doJoinPeopleNearby) nearbyModel.EnableNearbyAsync ();
			else nearbyModel.DisableNearbyAsync ();
			Region?.StringResources?.CleanRedundantValues ();
			Utilities.ReleaseLargeResourcesAsync ();
		}
		private void NearbyModel_NearbyPeopleChanged (object sender, NearbyPeopleChangedEventArgs e)
		{
			PeopleCount = (ulong)e.People.LongCount ();
		}
		private void NearbyModel_PropertyChanged (object sender, PropertyChangedEventArgs e)
		{
			switch (e.PropertyName)
			{
				case nameof (PeopleNearbyModel.Status):
				case nameof (PeopleNearbyModel.IsNearbyEnabled):
					Status = nearbyModel.Status; // NoJoin / Standby / Joined
					if (nearbyModel.Status == PeopleNearbyState.Joined && !doJoinPeopleNearby)
					{
						doJoinPeopleNearby = true;
						propertyChanged?.Invoke (this, new PropertyChangedEventArgs (nameof (DoJoinPeopleNearby)));
					}
					else if (nearbyModel.Status == PeopleNearbyState.NoJoin && doJoinPeopleNearby)
					{
						doJoinPeopleNearby = false;
						propertyChanged?.Invoke (this, new PropertyChangedEventArgs (nameof (DoJoinPeopleNearby)));
					}
					break;
				case nameof (PeopleNearbyModel.PeopleCount):
					PeopleCount = nearbyModel.PeopleCount;
					break;
			}
		}
		private void Tile_PropertyChanged (object sender, PropertyChangedEventArgs e)
		{
			switch (e.PropertyName)
			{
				case nameof (IsAlreadyJoined):
					Icon = isAlreadyJoined ? (tilePanel.TryFindResource ("TilePeopleNearbyIcon") as ImageSource ?? defaultIcon) : (tilePanel.TryFindResource ("TilePeopleNearbyIconDisconnect") as ImageSource ?? defaultIcon);
					break;
				case nameof (DoJoinPeopleNearby):
					if (doJoinPeopleNearby) nearbyModel.EnableNearbyAsync ();
					else nearbyModel.DisableNearbyAsync ();
					break;
			}
		}
		public override void Destroy ()
		{
			try
			{
				propertyChanged = null;
				(tilePanel?.Parent as Panel)?.Children?.Clear ();
				nearbyModel.DisableNearbyAsync ();
				nearbyModel.Dispose ();
				nearbyModel = null;
			}
			finally
			{
				Instance = null;
			}
		}
		public override void Flyout_Initialize (object sender, FlyoutAboutEventArgs e)
		{
			(flyoutPanel?.Parent as Panel)?.Children?.Clear ();
			if (flyoutPanel == null) flyoutPanel = new FlyoutPanel ();
			e.ClientArea.Children.Add (flyoutPanel);
		}
		public override void Flyout_Closed (object sender, EventArgs e)
		{
			(flyoutPanel?.Parent as Panel)?.Children?.Clear ();
		}
	}
}

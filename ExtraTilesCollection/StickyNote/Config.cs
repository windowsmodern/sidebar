using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Text;
using Sidebar;

namespace WindowsModern.StickyNote
{
	public class Config: INotifyPropertyChanged, IDisposable
	{
		public ITileConfig ConfigFile { get; private set; }
		public Config (ITileConfig itc)
		{
			ConfigFile = itc;
			InitValues ();
		}
		private void InitValues ()
		{
			currentDispNote = ConfigFile.Xml.Global.GetSection ("Settings").Get<DateTime?> ("CurrentDisplayNote");
		}
		private PropertyChangedEventHandler propertyChanged;
		public event PropertyChangedEventHandler PropertyChanged
		{
			add { propertyChanged += value; }
			remove { propertyChanged -= value; }
		}
		private void OnPropertyChanged (string propname)
		{
			propertyChanged?.Invoke (this, new PropertyChangedEventArgs (propname));
		}
		public void Dispose ()
		{
			propertyChanged = null;
		}
		private DateTime ?currentDispNote;
		public DateTime ?CurrentDisplayNote
		{
			get { return currentDispNote; }
			set
			{
				currentDispNote = value;
				ConfigFile.Xml.Global.GetSection ("Settings").Set<DateTime?> ("CurrentDisplayNote", currentDispNote);
				OnPropertyChanged (nameof (CurrentDisplayNote));
			}
		}
	}
}

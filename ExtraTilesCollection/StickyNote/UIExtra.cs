using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Windows.Data;

namespace WindowsModern.StickyNote
{
	public class StringResourceConverter: IValueConverter
	{
		public static IValueConverter Instance { get; private set; } = new StringResourceConverter ();
		public object Convert (object value, Type targetType, object parameter, CultureInfo culture)
		{
			if (value is string)
			{
				var ret = Tile.Instance?.Region?.StringResources?.SuitableResource (value as string, value as string) ?? value as string;
				if (ret == null) return value;
				else return ret;
			}
			else return value;
		}
		public object ConvertBack (object value, Type targetType, object parameter, CultureInfo culture)
		{
			throw new NotImplementedException ();
		}
	}
}

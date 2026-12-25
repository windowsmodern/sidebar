using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Navigation;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace ClockTile
{
	/// <summary>
	/// FlyoutPanel.xaml 的交互逻辑
	/// </summary>
	public partial class FlyoutPanel: UserControl
	{
		public FlyoutPanel ()
		{
			InitializeComponent ();
			AlarmRegulator.Cursor = Cursors.Hand;
			AlarmRegulator.DragStarted += AlarmRegulator_DragStarted;
			AlarmRegulator.DragDelta += AlarmRegulator_DragDelta;
			AlarmRegulator.DragCompleted += AlarmRegulator_DragCompleted;
			_dtFormat = Tile.TileFolder.StringResources.SuitableResource ("FORMAT_MD_HMT");
			DisplayCalendar.AutoUpdate = true;
			InitValues ();
			Tile.Options.PropertyChanged += Options_PropertyChanged;
		}
		private void InitValues ()
		{
			DisplayClock.TimeZoneId = Tile.Options.TimeZone;
			DisplayShortTime.TimeZoneId = Tile.Options.TimeZone;
			DisplayCalendar.TimeZoneId = Tile.Options.TimeZone;
			DisplayAlarm.Visibility = Tile.Options.EnableAlarm ? Visibility.Visible : Visibility.Hidden;
			UpdateAlarmRegulator ();
		}
		private void Options_PropertyChanged (object sender, System.ComponentModel.PropertyChangedEventArgs e)
		{
			switch (e.PropertyName)
			{
				case "EnableAlarm":
				case "AlarmTime":
					DisplayAlarm.Visibility = Tile.Options.EnableAlarm ? Visibility.Visible : Visibility.Hidden;
					UpdateNextAlarm ();
					UpdateAlarmRegulator ();
					break;
				case "TimeZone":
					DisplayClock.TimeZoneId = Tile.Options.TimeZone;
					DisplayShortTime.TimeZoneId = Tile.Options.TimeZone;
					DisplayCalendar.TimeZoneId = Tile.Options.TimeZone;
					UpdateCurrentTime ();
					UpdateNextAlarm ();
					UpdateAlarmRegulator ();
					break;
			}
		}
		private DispatcherTimer timer;
		private bool isLoaded = false;
		private string _dtFormat = "";
		private void OnLoaded (object sender, RoutedEventArgs e)
		{
			if (timer != null) return;
			int delay = 1000 - DateTime.UtcNow.Millisecond;
			timer = new DispatcherTimer ();
			timer.Interval = TimeSpan.FromSeconds (1);
			timer.Tick += Timer_Tick;
			timer.Start ();
			UpdateCurrentTime ();
			isLoaded = true;
		}
		private void OnUnloaded (object sender, RoutedEventArgs e)
		{
			if (timer != null)
			{
				timer.Stop ();
				timer = null;
			}
			isLoaded = false;
		}
		private void Timer_Tick (object sender, EventArgs e)
		{
			if (!isLoaded) return;
			UpdateCurrentTime ();
			UpdateNextAlarm ();
		}
		private void UpdateCurrentTime ()
		{
			DateTime nowUtc = DateTime.UtcNow;
			DisplayClock.CurrentTime = nowUtc;
			DisplayShortTime.CurrentTime = nowUtc;
		}
		private void UpdateNextAlarm ()
		{
			if (!Tile.Options.EnableAlarm)
			{
				DisplayAlarmTip.Text = "";
				return;
			}

			DateTime nowUtc = DateTime.UtcNow;
			// 只取时间部分，忽略 AlarmTime 中的日期
			TimeSpan alarmTimeOfDay = Tile.Options.AlarmTime.TimeOfDay;
			DateTime todayAlarm = new DateTime (nowUtc.Year, nowUtc.Month, nowUtc.Day,
											   alarmTimeOfDay.Hours, alarmTimeOfDay.Minutes, alarmTimeOfDay.Seconds,
											   DateTimeKind.Utc);
			DateTime nextUtc = todayAlarm > nowUtc ? todayAlarm : todayAlarm.AddDays (1);

			// 一次性闹钟响过后，由外部将 EnableAlarm 设为 false，这里无需区分 EveryDay
			DateTime localTime = ConvertUtcToTargetTimeZone (nextUtc, Tile.Options.TimeZone);
			DisplayAlarmTip.Text = FormatAlarmTime (localTime);
		}
		private const double AlarmRegulatorRadius = 101.0;
		private const double AlarmDialSize = 260.0;
		private bool isDraggingAlarm;
		private double dragAlarmAngle;
		private double dragAlarmLastPointerAngle;
		private bool dragAlarmInitialPM;

		private TimeZoneInfo GetAlarmTimeZone ()
		{
			if (string.IsNullOrWhiteSpace (Tile.Options.TimeZone))
				return TimeZoneInfo.Local;
			try
			{
				return TimeZoneInfo.FindSystemTimeZoneById (Tile.Options.TimeZone);
			}
			catch
			{
				return TimeZoneInfo.Local;
			}
		}
		private DateTime GetDisplayAlarmTime ()
		{
			// AlarmTime is stored in UTC; the dial, like DisplayClock, shows the selected time zone.
			DateTime alarmUtc = DateTime.SpecifyKind (Tile.Options.AlarmTime, DateTimeKind.Utc);
			return ConvertUtcToTargetTimeZone (alarmUtc, Tile.Options.TimeZone);
		}
		private static double AlarmTimeToAngle (DateTime alarmLocalTime)
		{
			// 12-hour dial: 12:00 is 0 degrees (top), 3:00 is 90 degrees (right).
			return ((alarmLocalTime.Hour % 12) + alarmLocalTime.Minute / 60.0) * 30.0;
		}
		private void SetAlarmRegulatorAngle (double angle)
		{
			double canvasWidth = RegulatorCanvas.ActualWidth > 0 ? RegulatorCanvas.ActualWidth : AlarmDialSize;
			double canvasHeight = RegulatorCanvas.ActualHeight > 0 ? RegulatorCanvas.ActualHeight : AlarmDialSize;
			double ballSize = AlarmRegulator.Width > 0 && !double.IsNaN (AlarmRegulator.Width) ? AlarmRegulator.Width : 13.0;
			double radians = angle * Math.PI / 180.0;
			Canvas.SetLeft (AlarmRegulator, canvasWidth / 2.0 + AlarmRegulatorRadius * Math.Sin (radians) - ballSize / 2.0);
			Canvas.SetTop (AlarmRegulator, canvasHeight / 2.0 - AlarmRegulatorRadius * Math.Cos (radians) - ballSize / 2.0);
		}
		private void UpdateAlarmRegulator ()
		{
			if (AlarmRegulator == null || Tile.Options == null) return;
			bool enabled = Tile.Options.EnableAlarm;
			AlarmRegulator.Visibility = enabled ? Visibility.Visible : Visibility.Collapsed;
			if (!enabled) return;

			DateTime localAlarm = GetDisplayAlarmTime ();
			bool isPM = localAlarm.Hour >= 12;
			string styleKey = isPM ? "TileClockFlyoutClockAlarmRegulatorPM" : "TileClockFlyoutClockAlarmRegulatorAM";
			var style = TryFindResource (styleKey) as Style;
			if (style != null && !ReferenceEquals (AlarmRegulator.Style, style))
				AlarmRegulator.Style = style;
			SetAlarmRegulatorAngle (AlarmTimeToAngle (localAlarm));
		}
		private double GetRegulatorPointerAngle (Point point)
		{
			double canvasWidth = RegulatorCanvas.ActualWidth > 0 ? RegulatorCanvas.ActualWidth : AlarmDialSize;
			double canvasHeight = RegulatorCanvas.ActualHeight > 0 ? RegulatorCanvas.ActualHeight : AlarmDialSize;
			double dx = point.X - canvasWidth / 2.0;
			double dy = point.Y - canvasHeight / 2.0;
			double angle = Math.Atan2 (dx, -dy) * 180.0 / Math.PI;
			return angle < 0 ? angle + 360.0 : angle;
		}
		private void AlarmRegulator_DragStarted (object sender, DragStartedEventArgs e)
		{
			isDraggingAlarm = false;
			if (Tile.Options == null || !Tile.Options.EnableAlarm) return;
			DateTime localAlarm = GetDisplayAlarmTime ();
			dragAlarmInitialPM = localAlarm.Hour >= 12;
			dragAlarmAngle = AlarmTimeToAngle (localAlarm);
			dragAlarmLastPointerAngle = GetRegulatorPointerAngle (Mouse.GetPosition (RegulatorCanvas));
			isDraggingAlarm = true;
		}
		private void AlarmRegulator_DragDelta (object sender, DragDeltaEventArgs e)
		{
			if (!isDraggingAlarm || Tile.Options == null || !Tile.Options.EnableAlarm) return;
			Point point = Mouse.GetPosition (RegulatorCanvas);
			double pointerAngle = GetRegulatorPointerAngle (point);
			double delta = pointerAngle - dragAlarmLastPointerAngle;
			if (delta > 180.0) delta -= 360.0;
			else if (delta < -180.0) delta += 360.0;
			dragAlarmLastPointerAngle = pointerAngle;
			dragAlarmAngle += delta;

			double normalized = dragAlarmAngle % 360.0;
			if (normalized < 0) normalized += 360.0;
			int minutesOnDial = (int)Math.Round (normalized * 2.0, MidpointRounding.AwayFromZero) % 720;
			int turns = (int)Math.Floor (dragAlarmAngle / 360.0);
			bool isPM = dragAlarmInitialPM;
			if ((Math.Abs (turns) % 2) == 1) isPM = !isPM;
			int hour12 = minutesOnDial / 60;
			int minute = minutesOnDial % 60;
			int hour24 = hour12 + (isPM ? 12 : 0);
			DateTime? alarmUtc = ConvertAlarmLocalTimeToUtc (hour24, minute);
			if (alarmUtc.HasValue && Tile.Options.AlarmTime != alarmUtc.Value)
				Tile.Options.AlarmTime = alarmUtc.Value;
		}
		private void AlarmRegulator_DragCompleted (object sender, DragCompletedEventArgs e)
		{
			isDraggingAlarm = false;
			UpdateAlarmRegulator ();
		}
		private DateTime? ConvertAlarmLocalTimeToUtc (int hour, int minute)
		{
			try
			{
				TimeZoneInfo tz = GetAlarmTimeZone ();
				DateTime localNow = TimeZoneInfo.ConvertTimeFromUtc (DateTime.UtcNow, tz);
				DateTime localAlarm = new DateTime (localNow.Year, localNow.Month, localNow.Day, hour, minute, 0, DateTimeKind.Unspecified);
				// A wall-clock time skipped by a daylight-saving transition is moved to the next valid minute.
				while (tz.IsInvalidTime (localAlarm)) localAlarm = localAlarm.AddMinutes (1);
				return TimeZoneInfo.ConvertTimeToUtc (localAlarm, tz);
			}
			catch
			{
				return null;
			}
		}
		private DateTime ConvertUtcToTargetTimeZone (DateTime utcTime, string timeZoneId)
		{
			if (string.IsNullOrWhiteSpace (timeZoneId))
				return utcTime.ToLocalTime ();
			try
			{
				var tz = TimeZoneInfo.FindSystemTimeZoneById (timeZoneId);
				return TimeZoneInfo.ConvertTimeFromUtc (utcTime, tz);
			}
			catch
			{
				return utcTime.ToLocalTime ();
			}
		}
		private string FormatAlarmTime (DateTime localTime)
		{
			string pattern = _dtFormat ?? "h:mm tt, MMMM d";
			try
			{
				return localTime.ToString (pattern, CultureInfo.CurrentCulture);
			}
			catch
			{
				return localTime.ToString (pattern, CultureInfo.InvariantCulture);
			}
		}
	}
}

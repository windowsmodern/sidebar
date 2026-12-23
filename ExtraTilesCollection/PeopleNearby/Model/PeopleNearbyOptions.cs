using System;

namespace WindowsModern.PeopleNearby
{
	/// <summary>Configuration for <see cref="PeopleNearbyModel"/>. Defaults are conservative.</summary>
	public sealed class PeopleNearbyOptions
	{
		public const int DefaultFallbackPort = 51914;

		public PeopleNearbyOptions ()
		{
			DisplayName = Environment.UserName;
			TemporaryContactsEnabled = true;
			AllowLightweightFallback = true;
			FallbackPort = DefaultFallbackPort;
			LeaseDuration = TimeSpan.FromMinutes (20);
			HeartbeatInterval = TimeSpan.FromMinutes (5);
			OwnerWindowHandle = IntPtr.Zero;
		}

		/// <summary>Initial display name for the lightweight backend; change at runtime with PeopleNearbyModel.DisplayName. Vista publishes its own system PNM nickname.</summary>
		public string DisplayName { get; set; }

		/// <summary>Initial state of temporary-contact exposure. Can be changed at runtime on the model.</summary>
		public bool TemporaryContactsEnabled { get; set; }

		/// <summary>If false, systems without PNM report no usable backend instead of using the UDP fallback.</summary>
		public bool AllowLightweightFallback { get; set; }

		/// <summary>Unprivileged private/dynamic UDP port. Must be in 49152..65535 (or 5353-like well-known ports are rejected).</summary>
		public int FallbackPort { get; set; }

		/// <summary>Lease lifetime of a lightweight presence announcement. Default 20 minutes, similar to lh 4093 TTL field.</summary>
		public TimeSpan LeaseDuration { get; set; }

		/// <summary>Periodic renewal while joined. Must be &gt;= 30 seconds and &lt;= LeaseDuration. Default 5 minutes with jitter.</summary>
		public TimeSpan HeartbeatInterval { get; set; }

		/// <summary>Owner window for the Vista People Near Me sign-in UI (optional; IntPtr.Zero is allowed).</summary>
		public IntPtr OwnerWindowHandle { get; set; }

		internal PeopleNearbyOptions CloneValidated ()
		{
			var clone = new PeopleNearbyOptions ();
			clone.DisplayName = DisplayNameRules.Sanitize (DisplayName, DisplayNameRules.FallbackName);
			clone.TemporaryContactsEnabled = TemporaryContactsEnabled;
			clone.AllowLightweightFallback = AllowLightweightFallback;
			clone.OwnerWindowHandle = OwnerWindowHandle;
			if (FallbackPort < 49152 || FallbackPort > 65535)
				throw new ArgumentOutOfRangeException ("FallbackPort", "FallbackPort must be an unprivileged dynamic/private UDP port (49152..65535).");
			clone.FallbackPort = FallbackPort;
			if (LeaseDuration < TimeSpan.FromSeconds (30) || LeaseDuration > TimeSpan.FromHours (24))
				throw new ArgumentOutOfRangeException ("LeaseDuration", "LeaseDuration must be between 30 seconds and 24 hours.");
			if (HeartbeatInterval < TimeSpan.FromSeconds (30) || HeartbeatInterval > LeaseDuration)
				throw new ArgumentOutOfRangeException ("HeartbeatInterval", "HeartbeatInterval must be at least 30 seconds and no longer than LeaseDuration.");
			clone.LeaseDuration = LeaseDuration;
			clone.HeartbeatInterval = HeartbeatInterval;
			return clone;
		}
	}
}

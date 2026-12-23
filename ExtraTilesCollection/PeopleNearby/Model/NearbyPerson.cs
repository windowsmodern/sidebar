using System;

namespace WindowsModern.PeopleNearby
{
	/// <summary>
	/// Immutable snapshot of a person who is currently nearby. Instances never expose
	/// the network endpoint/address of a peer to the UI layer.
	/// </summary>
	public sealed class NearbyPerson
	{
		public NearbyPerson (Guid id, string displayName, DateTime lastSeenUtc)
		{
			if (id == Guid.Empty) throw new ArgumentException ("A nearby person needs a non-empty id.", "id");
			Id = id;
			DisplayName = DisplayNameRules.Sanitize (displayName, "anonymous");
			LastSeenUtc = lastSeenUtc.Kind == DateTimeKind.Utc ? lastSeenUtc : lastSeenUtc.ToUniversalTime ();
		}

		/// <summary>Ephemeral peer/session identifier. It is not a stable account identity.</summary>
		public Guid Id { get; private set; }

		/// <summary>Sanitized, untrusted display text. Never interpret this as HTML or markup.</summary>
		public string DisplayName { get; private set; }

		public DateTime LastSeenUtc { get; private set; }

		public override string ToString ()
		{
			return DisplayName;
		}
	}
}

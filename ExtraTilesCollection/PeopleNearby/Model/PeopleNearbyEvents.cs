using System;
using System.Collections.Generic;

namespace WindowsModern.PeopleNearby
{
	public sealed class NearbyPeopleChangedEventArgs : EventArgs
	{
		public NearbyPeopleChangedEventArgs (IList<NearbyPerson> people)
		{
			People = people ?? new List<NearbyPerson> ();
		}

		/// <summary>Immutable snapshot list; items are immutable.</summary>
		public IList<NearbyPerson> People { get; private set; }
	}

	public sealed class PeopleNearbyErrorEventArgs : EventArgs
	{
		public PeopleNearbyErrorEventArgs (string operation, Exception error)
		{
			Operation = operation ?? string.Empty;
			Error = error;
		}

		public string Operation { get; private set; }
		public Exception Error { get; private set; }
	}

	/// <summary>Internal event payload passed by backends to the facade.</summary>
	internal sealed class BackendRosterEventArgs : EventArgs
	{
		internal BackendRosterEventArgs (Dictionary<Guid, NearbyPerson> roster)
		{
			Roster = roster ?? new Dictionary<Guid, NearbyPerson> ();
		}
		internal Dictionary<Guid, NearbyPerson> Roster { get; private set; }
	}

	internal sealed class BackendConnectionLostEventArgs : EventArgs
	{
		internal BackendConnectionLostEventArgs (Exception error) { Error = error; }
		internal Exception Error { get; private set; }
	}
}

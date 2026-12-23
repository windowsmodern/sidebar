using System;

namespace WindowsModern.PeopleNearby
{
	internal interface IPeopleNearbyBackend : IDisposable
	{
		PeopleNearbyBackendKind Kind { get; }
		bool IsJoined { get; }
		void Join ();
		void Leave ();
		/// <summary>Changes the local advertised name. Implementations without a mutable published name may no-op.</summary>
		void UpdateDisplayName (string displayName);
		event EventHandler<BackendRosterEventArgs> RosterChanged;
		event EventHandler<BackendConnectionLostEventArgs> ConnectionLost;
	}

	internal sealed class PeopleNearbyBackendException : Exception
	{
		internal PeopleNearbyBackendException (string message, int hresult)
			: base (message + " (HRESULT 0x" + hresult.ToString ("X8") + ")")
		{
			HResult = hresult;
		}

		internal PeopleNearbyBackendException (string message, Exception inner)
			: base (message, inner)
		{
		}
	}
}

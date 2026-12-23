namespace WindowsModern.PeopleNearby
{
	public enum PeopleNearbyBackendKind
	{
		/// <summary>Windows Vista Peer Collaboration / People Near Me (P2P.dll system API).</summary>
		VistaPeopleNearMe,
		/// <summary>Small, constrained UDP multicast compatibility backend for systems without PNM.</summary>
		LightweightLan
	}
}

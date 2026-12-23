using System;
using System.Runtime.InteropServices;

namespace WindowsModern.PeopleNearby
{
	/// <summary>
	/// P/Invoke declarations from the Windows SDK p2p.h (P2P.dll).
	/// Minimum supported client: Windows Vista. We never call these on older systems.
	/// </summary>
	internal static class PeerCollabNative
	{
		internal const int PeerSigninNearMe = 0x1;
		internal const int PeerEventPeopleNearMeChanged = 10;
		internal const int PeerChangeAdded = 0;
		internal const int PeerChangeDeleted = 1;
		internal const int PeerChangeUpdated = 2;
		internal const int CollabVersion10 = 0x0001; // MAKEWORD(1, 0)

		internal const int PeerENotInitialized = unchecked ((int)0x80630002);
		internal const int PeerENotSignedIn = unchecked ((int)0x80637003);
		internal const int PeerEServiceNotAvailable = unchecked ((int)0x806320A1);
		internal const int PeerEUnsupportedVersion = unchecked ((int)0x80632090);
		internal const int PeerSNoEventData = 0x00630002;
		internal const int PeerSNoConnectivity = 0x00630005;
		internal const int ErrorInsufficientBuffer = unchecked ((int)0x8007007A);

		[StructLayout (LayoutKind.Sequential)]
		internal struct PEER_COLLAB_EVENT_REGISTRATION
		{
			public int EventType;
			public IntPtr Instance;
		}

		// Native union member: PEER_EVENT_PEOPLE_NEAR_ME_CHANGED_DATA.
		// Kept as a nested struct so the pointer is aligned identically on x86 and x64.
		[StructLayout (LayoutKind.Sequential)]
		internal struct PEER_EVENT_PEOPLE_NEAR_ME_CHANGED_DATA
		{
			public int ChangeType;
			public IntPtr PeopleNearMe;
		}

		[StructLayout (LayoutKind.Sequential)]
		internal struct PEER_COLLAB_EVENT_DATA
		{
			public int EventType;
			// All members of the native union start at this same offset. Only the
			// PeopleNearMe member is read; its layout matches the first pointer fields.
			public PEER_EVENT_PEOPLE_NEAR_ME_CHANGED_DATA PeopleNearMeChanged;
		}

		[StructLayout (LayoutKind.Sequential)]
		internal struct PEER_ADDRESS
		{
			public uint Size;
			public ushort Family;
			public ushort Port;
			public uint FlowInfo;
			[MarshalAs (UnmanagedType.ByValArray, SizeConst = 16)]
			public byte[] AddressBytes;
			public uint ScopeId;
		}

		[StructLayout (LayoutKind.Sequential)]
		internal struct PEER_ENDPOINT
		{
			public PEER_ADDRESS Address;
			public IntPtr EndpointName;
		}

		[StructLayout (LayoutKind.Sequential)]
		internal struct PEER_PEOPLE_NEAR_ME
		{
			public IntPtr NickName;
			public PEER_ENDPOINT Endpoint;
			public Guid Id;
		}

		[DllImport ("P2P.dll", CallingConvention = CallingConvention.Winapi)]
		internal static extern int PeerCollabStartup (ushort versionRequested);

		[DllImport ("P2P.dll", CallingConvention = CallingConvention.Winapi)]
		internal static extern int PeerCollabShutdown ();

		[DllImport ("P2P.dll", CallingConvention = CallingConvention.Winapi)]
		internal static extern int PeerCollabSignin (IntPtr hwndParent, uint signinOptions);

		[DllImport ("P2P.dll", CallingConvention = CallingConvention.Winapi)]
		internal static extern int PeerCollabSignout (uint signinOptions);

		[DllImport ("P2P.dll", CallingConvention = CallingConvention.Winapi)]
		internal static extern int PeerCollabGetSigninOptions (out uint signinOptions);

		[DllImport ("P2P.dll", CallingConvention = CallingConvention.Winapi)]
		internal static extern int PeerCollabRegisterEvent (IntPtr hEvent, uint count, ref PEER_COLLAB_EVENT_REGISTRATION registrations, out IntPtr peerEvent);

		[DllImport ("P2P.dll", CallingConvention = CallingConvention.Winapi)]
		internal static extern int PeerCollabGetEventData (IntPtr peerEvent, out IntPtr eventData);

		[DllImport ("P2P.dll", CallingConvention = CallingConvention.Winapi)]
		internal static extern int PeerCollabUnregisterEvent (IntPtr peerEvent);

		[DllImport ("P2P.dll", CallingConvention = CallingConvention.Winapi)]
		internal static extern int PeerCollabEnumPeopleNearMe (out IntPtr peerEnum);

		[DllImport ("P2P.dll", CallingConvention = CallingConvention.Winapi)]
		internal static extern int PeerGetNextItem (IntPtr peerEnum, ref uint count, out IntPtr items);

		[DllImport ("P2P.dll", CallingConvention = CallingConvention.Winapi)]
		internal static extern int PeerEndEnumeration (IntPtr peerEnum);

		[DllImport ("P2P.dll", CallingConvention = CallingConvention.Winapi)]
		internal static extern void PeerFreeData (IntPtr data);

		/// <summary>
		/// Architecture-neutral guard. All native structs use IntPtr/Guid/auto alignment, so the same
		/// AnyCPU assembly works in x86 and x64 processes. Before the first P/Invoke, verify that the
		/// running process pointer width yields the layouts declared in p2p.h; otherwise fall back.
		/// </summary>
		internal static void ValidateProcessLayout ()
		{
			int ptr = IntPtr.Size;
			if (ptr != 4 && ptr != 8) throw new NotSupportedException ("Unsupported process pointer width for People Near Me interop.");
			bool x64 = ptr == 8;
			if (Marshal.SizeOf (typeof (PEER_COLLAB_EVENT_REGISTRATION)) != (x64 ? 16 : 8) ||
				Marshal.SizeOf (typeof (PEER_EVENT_PEOPLE_NEAR_ME_CHANGED_DATA)) != (x64 ? 16 : 8) ||
				Marshal.SizeOf (typeof (PEER_COLLAB_EVENT_DATA)) != (x64 ? 24 : 12) ||
				Marshal.SizeOf (typeof (PEER_ADDRESS)) != 32 ||
				Marshal.SizeOf (typeof (PEER_ENDPOINT)) != (x64 ? 40 : 36) ||
				Marshal.SizeOf (typeof (PEER_PEOPLE_NEAR_ME)) != (x64 ? 64 : 56))
				throw new NotSupportedException ("Unexpected native structure layout in this process; refusing unsafe interop.");
		}

		internal static string Describe (int hresult)
		{
			switch (hresult)
			{
				case PeerENotInitialized: return "Windows Peer infrastructure is not initialized.";
				case PeerENotSignedIn: return "The peer is not signed in to People Near Me.";
				case PeerEServiceNotAvailable: return "People Near Me is not available. The process may be elevated, or the Peer service is disabled/unavailable.";
				case PeerEUnsupportedVersion: return "This version of the Peer Collaboration infrastructure is not supported.";
				case PeerSNoConnectivity: return "Signed in, but no IPv6 addresses/connectivity are available for People Near Me.";
				default: return "Peer Collaboration call failed.";
			}
		}
	}
}

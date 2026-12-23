using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace WindowsModern.PeopleNearby
{
	/// <summary>
	/// Small compatibility backend for Windows versions without People Near Me.
	/// Security properties:
	///  - ordinary unprivileged UDP socket bound only while joined (never raw sockets/pcap/promiscuous);
	///  - fixed 256-byte frames on one private port; strict size/magic/version/type/UTF-8 validation;
	///  - only a bounded display name + random ephemeral GUID leave the machine; no paths, contacts,
	///    machine/user/domain names, endpoints of other peers, files or executable content;
	///  - IPv4 multicast, TTL=1 (single LAN hop), multicast loopback disabled;
	///  - only replies with an equal-sized unicast hello to a valid sender on our fixed port;
	///    per-source and global reply rate limits limit reflection/amplification;
	///  - bounded peers, bounded lists and inbound packet token bucket limit memory/CPU abuse;
	///  - socket closed, goodbye sent and timers stopped when disabled/disposed;
	///  - NEVER changes firewall rules, requires elevation, registers services, or touches the registry.
	/// </summary>
	internal sealed class LiteLanPresenceBackend : IPeopleNearbyBackend
	{
		internal static readonly IPAddress MulticastAddress = IPAddress.Parse ("239.255.73.80");
		internal const int DatagramLength = 256;
		internal const byte ProtocolVersion = 1;
		internal const byte TypeHello = 1;
		internal const byte TypeGoodbye = 2;
		internal const byte FlagWantsReply = 1;
		private const int HeaderLength = 32;
		private const int MaxNameLength = DisplayNameRules.MaxUtf8Bytes;
		private const int MaxPeers = 128;
		private const int MaxRepliesPerSecond = 8;
		private const int MaxInboundPerSecond = 64;
		private static readonly TimeSpan MinReplyIntervalPerAddress = TimeSpan.FromSeconds (30);
		private static readonly UTF8Encoding StrictUtf8 = new UTF8Encoding (false, true);

		private readonly object sync = new object ();
		private readonly int port;
		private readonly TimeSpan leaseDuration;
		private readonly TimeSpan heartbeatInterval;
		private string displayName;
		private readonly IPEndPoint multicastEndpoint;
		private readonly Random jitter;
		private bool disposed;
		private bool joined;
		private Guid sessionId;
		private Socket socket;
		private Thread receiveThread;
		private Timer timer;
		private bool stopReceive;
		private readonly Dictionary<Guid, NearbyPerson> roster = new Dictionary<Guid, NearbyPerson> ();
		private readonly Dictionary<Guid, IPAddress> peerAddresses = new Dictionary<Guid, IPAddress> ();
		private DateTime nextHeartbeatUtc;
		private DateTime lastAnnouncementUtc = DateTime.MinValue;
		private static readonly TimeSpan MinAnnouncementInterval = TimeSpan.FromSeconds (10);
		private DateTime nextExpiryUtc = DateTime.MaxValue;
		private DateTime inboundWindowStart = DateTime.MinValue;
		private int inboundWindowCount;
		private DateTime replyWindowStart = DateTime.MinValue;
		private int replyWindowCount;
		private readonly Dictionary<IPAddress, DateTime> lastReplyByAddress = new Dictionary<IPAddress, DateTime> ();

		internal sealed class LanDatagram
		{
			internal byte Type;
			internal bool WantsReply;
			internal Guid Id;
			internal string DisplayName;
		}

		internal LiteLanPresenceBackend (PeopleNearbyOptions options)
		{
			port = options.FallbackPort;
			leaseDuration = options.LeaseDuration;
			heartbeatInterval = options.HeartbeatInterval;
			displayName = DisplayNameRules.Sanitize (options.DisplayName, DisplayNameRules.FallbackName);
			multicastEndpoint = new IPEndPoint (MulticastAddress, port);
			jitter = new Random (Guid.NewGuid ().GetHashCode ());
		}

		public PeopleNearbyBackendKind Kind { get { return PeopleNearbyBackendKind.LightweightLan; } }

		public bool IsJoined
		{
			get { lock (sync) return joined; }
		}

		public event EventHandler<BackendRosterEventArgs> RosterChanged;
		public event EventHandler<BackendConnectionLostEventArgs> ConnectionLost;

		public void Join ()
		{
			lock (sync)
			{
				if (disposed) throw new ObjectDisposedException ("LiteLanPresenceBackend");
				if (joined) return;
				Socket created = CreateSocket ();
				sessionId = Guid.NewGuid ();
				roster.Clear ();
				peerAddresses.Clear ();
				nextExpiryUtc = DateTime.MaxValue;
				DateTime now = DateTime.UtcNow;
				nextHeartbeatUtc = now + NextHeartbeatDelay ();
				inboundWindowStart = DateTime.MinValue;
				replyWindowStart = DateTime.MinValue;
				lastReplyByAddress.Clear ();
				socket = created;
				joined = true;
				stopReceive = false;
				try
				{
					SendHelloLocked (FlagWantsReply, null);
				lastAnnouncementUtc = now;
				}
				catch (Exception ex)
				{
					joined = false;
					socket = null;
					try { created.Close (); } catch { }
					throw new PeopleNearbyBackendException ("Unable to send local presence announcement. The network may be unavailable or blocked by policy.", ex);
				}
				receiveThread = new Thread (ReceiveLoop);
				receiveThread.IsBackground = true;
				receiveThread.Name = "PeopleNearby.LiteLanReceive";
				receiveThread.Start (created);
				timer = new Timer (TimerTick, null, Timeout.Infinite, Timeout.Infinite);
				ScheduleLocked (now);
			}
		}

		public void Leave ()
		{
			Timer timerToDispose;
			Thread threadToJoin;
			Socket socketToClose;
			bool hadRoster;
			lock (sync)
			{
				if (!joined && socket == null) return;
				try { if (joined) SendGoodbyeLocked (); } catch { }
				joined = false;
				stopReceive = true;
				timerToDispose = timer;
				timer = null;
				threadToJoin = receiveThread;
				receiveThread = null;
				socketToClose = socket;
				socket = null;
				hadRoster = roster.Count > 0;
				roster.Clear ();
				peerAddresses.Clear ();
				nextExpiryUtc = DateTime.MaxValue;
				lastReplyByAddress.Clear ();
			}
			if (timerToDispose != null) { try { timerToDispose.Dispose (); } catch { } }
			if (socketToClose != null) { try { socketToClose.Close (); } catch { } }
			if (threadToJoin != null && threadToJoin != Thread.CurrentThread)
			{
				try { threadToJoin.Join (1500); } catch { }
			}
			if (hadRoster) RaiseRoster (new Dictionary<Guid, NearbyPerson> ());
		}

		/// <summary>
		/// Updates the name used by future announcements. If joined, one immediate hello is sent
		/// so peers can update the existing roster entry under the same ephemeral GUID. Rename
		/// bursts are limited to one announcement per 10 seconds by deferring to the normal
		/// scheduler; the latest name is always the one eventually announced.
		/// </summary>
		public void UpdateDisplayName (string newDisplayName)
		{
			lock (sync)
			{
				if (disposed) throw new ObjectDisposedException ("LiteLanPresenceBackend");
				if (newDisplayName == null || newDisplayName != newDisplayName.Trim () || !DisplayNameRules.IsSafe (newDisplayName))
					throw new ArgumentException ("Display name is not valid.", "newDisplayName");
				if (displayName == newDisplayName) return;
				displayName = newDisplayName;
				if (!joined) return;
				DateTime now = DateTime.UtcNow;
				DateTime earliest = lastAnnouncementUtc + MinAnnouncementInterval;
				if (now >= earliest)
				{
					try { SendHelloLocked (0, null); } catch { }
					lastAnnouncementUtc = now;
					nextHeartbeatUtc = now + NextHeartbeatDelay ();
				}
				else if (earliest < nextHeartbeatUtc)
				{
					nextHeartbeatUtc = earliest;
				}
				ScheduleLocked (now);
			}
		}

		private Socket CreateSocket ()
		{
			Socket s = new Socket (AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
			try
			{
				s.ExclusiveAddressUse = true;
				s.SetSocketOption (SocketOptionLevel.IP, SocketOptionName.MulticastTimeToLive, 1);
				s.SetSocketOption (SocketOptionLevel.IP, SocketOptionName.MulticastLoopback, 0);
				s.Bind (new IPEndPoint (IPAddress.Any, port));
				s.SetSocketOption (SocketOptionLevel.IP, SocketOptionName.AddMembership, new MulticastOption (MulticastAddress));
				return s;
			}
			catch (Exception ex)
			{
				try { s.Close (); } catch { }
				throw new PeopleNearbyBackendException ("Unable to open the local presence port. No firewall rules were changed; the port may be blocked or already in use.", ex);
			}
		}

		private TimeSpan NextHeartbeatDelay ()
		{
			double factor = 0.9 + (jitter.NextDouble () * 0.2);
			return TimeSpan.FromMilliseconds (heartbeatInterval.TotalMilliseconds * factor);
		}

		private void SendHelloLocked (byte flags, IPEndPoint unicastDestination)
		{
			byte[] packet = BuildDatagram (TypeHello, flags, sessionId, displayName);
			if (socket == null) throw new ObjectDisposedException ("LiteLanPresenceBackend");
			if (unicastDestination == null) socket.SendTo (packet, SocketFlags.None, multicastEndpoint);
			else socket.SendTo (packet, SocketFlags.None, unicastDestination);
		}

		private void SendGoodbyeLocked ()
		{
			byte[] packet = BuildDatagram (TypeGoodbye, 0, sessionId, displayName);
			if (socket != null) socket.SendTo (packet, SocketFlags.None, multicastEndpoint);
		}

		internal static byte[] BuildDatagram (byte type, byte flags, Guid id, string name)
		{
			if (id == Guid.Empty) throw new ArgumentException ("Empty presence id.", "id");
			if (type != TypeHello && type != TypeGoodbye) throw new ArgumentOutOfRangeException ("type");
			if ((flags & ~FlagWantsReply) != 0 || (type == TypeGoodbye && flags != 0)) throw new ArgumentOutOfRangeException ("flags");
			if (!DisplayNameRules.IsSafe (name)) throw new ArgumentException ("Display name is not valid.", "name");
			if (name != name.Trim ()) throw new ArgumentException ("Display name must already be trimmed.", "name");
			byte[] encoded = StrictUtf8.GetBytes (name);
			if (encoded.Length > MaxNameLength) throw new ArgumentException ("Display name is too long.", "name");
			byte[] packet = new byte[DatagramLength];
			packet[0] = (byte)'T'; packet[1] = (byte)'P'; packet[2] = (byte)'N'; packet[3] = (byte)'B';
			packet[4] = ProtocolVersion;
			packet[5] = type;
			packet[6] = flags;
			// bytes 7 and 25..31 stay zero reserved; bytes 32..255 are name + ignored zero padding.
			Buffer.BlockCopy (id.ToByteArray (), 0, packet, 8, 16);
			packet[24] = (byte)encoded.Length;
			Buffer.BlockCopy (encoded, 0, packet, HeaderLength, encoded.Length);
			return packet;
		}

		internal static bool TryParseDatagram (byte[] data, int length, out LanDatagram datagram)
		{
			datagram = null;
			if (data == null || length != DatagramLength || data.Length < DatagramLength) return false;
			if (data[0] != (byte)'T' || data[1] != (byte)'P' || data[2] != (byte)'N' || data[3] != (byte)'B') return false;
			if (data[4] != ProtocolVersion) return false;
			byte type = data[5];
			byte flags = data[6];
			if (type != TypeHello && type != TypeGoodbye) return false;
			if (data[7] != 0 || (flags & ~FlagWantsReply) != 0) return false;
			if (type == TypeGoodbye && flags != 0) return false;
			for (int i = 25; i < HeaderLength; i++) if (data[i] != 0) return false;
			int nameLength = data[24];
			if (nameLength < 1 || nameLength > MaxNameLength || HeaderLength + nameLength > DatagramLength) return false;
			byte[] idBytes = new byte[16];
			Buffer.BlockCopy (data, 8, idBytes, 0, 16);
			Guid id = new Guid (idBytes);
			if (id == Guid.Empty) return false;
			string name;
			try { name = StrictUtf8.GetString (data, HeaderLength, nameLength); }
			catch (DecoderFallbackException) { return false; }
			if (!DisplayNameRules.IsSafe (name)) return false;
			if (name != name.Trim ()) return false;
			datagram = new LanDatagram ();
			datagram.Type = type;
			datagram.WantsReply = (flags & FlagWantsReply) != 0;
			datagram.Id = id;
			datagram.DisplayName = name;
			return true;
		}

		private void ReceiveLoop (object state)
		{
			Socket s = (Socket)state;
			byte[] buffer = new byte[512];
			EndPoint any = new IPEndPoint (IPAddress.Any, 0);
			while (true)
			{
				lock (sync) { if (stopReceive || disposed) break; }
				int received;
				EndPoint remote;
				try
				{
					remote = any;
					received = s.ReceiveFrom (buffer, ref remote);
				}
				catch (ObjectDisposedException) { break; }
				catch (SocketException ex)
				{
					bool stopping;
					lock (sync) stopping = stopReceive || disposed;
					if (stopping) break;
					if (ex.SocketErrorCode == SocketError.ConnectionReset || ex.SocketErrorCode == SocketError.MessageSize ||
						ex.SocketErrorCode == SocketError.TimedOut || ex.SocketErrorCode == SocketError.Interrupted) continue;
					RaiseConnectionLost (ex);
					break;
				}
				catch (Exception ex)
				{
					bool stopping;
					lock (sync) stopping = stopReceive || disposed;
					if (!stopping) RaiseConnectionLost (ex);
					break;
				}
				ProcessDatagram (s, buffer, received, remote as IPEndPoint);
			}
		}

		private void ProcessDatagram (Socket sourceSocket, byte[] buffer, int received, IPEndPoint remote)
		{
			if (remote == null || remote.AddressFamily != AddressFamily.InterNetwork) return;
			if (remote.Port != port) return; // only peers using the fixed presence port; avoids reflecting to other services
			if (!IsAcceptablePeerAddress (remote.Address)) return;
			LanDatagram datagram;
			if (!TryParseDatagram (buffer, received, out datagram)) return;

			Dictionary<Guid, NearbyPerson> snapshot = null;
			lock (sync)
			{
				if (!joined || stopReceive || disposed || !ReferenceEquals(sourceSocket, socket)) return;
				DateTime now = DateTime.UtcNow;
				if (!AllowInboundLocked (now)) return;
				if (datagram.Id == sessionId) return; // own multicast echo / loopback
				bool changed = false;
				if (datagram.Type == TypeGoodbye)
				{
					IPAddress learnedAddress;
					// Only the address last observed for this id can withdraw it. This raises the
					// bar for off-path spoofed goodbyes; on-link spoofing is inherent to plain UDP.
					if (peerAddresses.TryGetValue (datagram.Id, out learnedAddress) && learnedAddress.Equals (remote.Address))
					{
						peerAddresses.Remove (datagram.Id);
						changed = roster.Remove (datagram.Id);
					}
				}
				else
				{
					NearbyPerson existing;
					if (roster.TryGetValue (datagram.Id, out existing))
					{
						if (existing.DisplayName != datagram.DisplayName) changed = true;
					}
					else
					{
						if (roster.Count < MaxPeers) changed = true;
						else return;
					}
					roster[datagram.Id] = new NearbyPerson (datagram.Id, datagram.DisplayName, now);
					peerAddresses[datagram.Id] = remote.Address;
					DateTime expiry = now + leaseDuration;
					if (expiry < nextExpiryUtc) nextExpiryUtc = expiry;
					if (datagram.WantsReply && CanReplyLocked (remote.Address, now))
					{
						try { SendHelloLocked (0, new IPEndPoint (remote.Address, remote.Port)); } catch { }
					}
				}
				if (changed) snapshot = new Dictionary<Guid, NearbyPerson> (roster);
			}
			if (snapshot != null) RaiseRoster (snapshot);
		}

		private static bool IsAcceptablePeerAddress (IPAddress address)
		{
			if (address == null) return false;
			byte[] bytes = address.GetAddressBytes ();
			if (bytes.Length != 4) return false;
			int first = bytes[0];
			if (first == 0 || first == 127 || first >= 224) return false; // unspecified/loopback/multicast/reserved/broadcast
			if (bytes[0] == 255) return false;
			return true;
		}

		private bool AllowInboundLocked (DateTime now)
		{
			if (inboundWindowStart == DateTime.MinValue || (now - inboundWindowStart).TotalSeconds >= 1.0)
			{
				inboundWindowStart = now;
				inboundWindowCount = 0;
			}
			if (inboundWindowCount >= MaxInboundPerSecond) return false;
			inboundWindowCount++;
			return true;
		}

		private bool CanReplyLocked (IPAddress address, DateTime now)
		{
			if (replyWindowStart == DateTime.MinValue || (now - replyWindowStart).TotalSeconds >= 1.0)
			{
				replyWindowStart = now;
				replyWindowCount = 0;
			}
			if (replyWindowCount >= MaxRepliesPerSecond) return false;
			DateTime last;
			if (lastReplyByAddress.TryGetValue (address, out last) && now - last < MinReplyIntervalPerAddress) return false;
			if (lastReplyByAddress.Count >= 256)
			{
				var stale = new List<IPAddress> ();
				foreach (var kv in lastReplyByAddress) if (now - kv.Value > TimeSpan.FromMinutes (2)) stale.Add (kv.Key);
				foreach (var key in stale) lastReplyByAddress.Remove (key);
				if (lastReplyByAddress.Count >= 256) lastReplyByAddress.Clear ();
			}
			lastReplyByAddress[address] = now;
			replyWindowCount++;
			return true;
		}

		private void TimerTick (object state)
		{
			Dictionary<Guid, NearbyPerson> snapshot = null;
			lock (sync)
			{
				if (!joined || disposed || stopReceive) return;
				try
				{
					DateTime now = DateTime.UtcNow;
					bool changed = false;
					DateTime earliest = DateTime.MaxValue;
					var expired = new List<Guid> ();
					foreach (var kv in roster)
					{
						DateTime expiry = kv.Value.LastSeenUtc + leaseDuration;
						if (expiry <= now) expired.Add (kv.Key);
						else if (expiry < earliest) earliest = expiry;
					}
					for (int i = 0; i < expired.Count; i++) { roster.Remove (expired[i]); peerAddresses.Remove (expired[i]); changed = true; }
					nextExpiryUtc = earliest;
					if (now >= nextHeartbeatUtc)
					{
						try { SendHelloLocked (0, null); } catch { }
						lastAnnouncementUtc = now;
						nextHeartbeatUtc = now + NextHeartbeatDelay ();
					}
					ScheduleLocked (now);
					if (changed) snapshot = new Dictionary<Guid, NearbyPerson> (roster);
				}
				catch
				{
					// Never let a timer callback terminate the process. A later tick retries.
				}
			}
			if (snapshot != null) RaiseRoster (snapshot);
		}

		private void ScheduleLocked (DateTime now)
		{
			if (timer == null) return;
			DateTime next = nextHeartbeatUtc < nextExpiryUtc ? nextHeartbeatUtc : nextExpiryUtc;
			double ms = (next - now).TotalMilliseconds;
			if (double.IsNaN (ms) || ms > int.MaxValue) ms = int.MaxValue;
			int due = ms < 1.0 ? 1 : (int)Math.Ceiling (ms);
			try { timer.Change (due, Timeout.Infinite); } catch (ObjectDisposedException) { }
		}

		private void RaiseRoster (Dictionary<Guid, NearbyPerson> snapshot)
		{
			var handler = RosterChanged;
			if (handler == null) return;
			try { handler (this, new BackendRosterEventArgs (snapshot)); } catch { }
		}

		private void RaiseConnectionLost (Exception error)
		{
			var handler = ConnectionLost;
			if (handler == null) return;
			try { handler (this, new BackendConnectionLostEventArgs (error)); } catch { }
		}

		public void Dispose ()
		{
			lock (sync)
			{
				if (disposed) return;
				disposed = true;
			}
			Leave ();
		}
	}
}

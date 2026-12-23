using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;

namespace WindowsModern.PeopleNearby
{
	/// <summary>
	/// Windows Vista People Near Me backend using the OS Peer Collaboration API.
	/// Network discovery, publication and privacy UI are owned by Windows; this class only
	/// signs in/out, enumerates the initial nearby snapshot and consumes OS change events.
	/// It never polls on a timer and never sends custom discovery packets.
	/// </summary>
	internal sealed class VistaPeopleNearbyBackend : IPeopleNearbyBackend
	{
		private readonly object sync = new object ();
		private readonly IntPtr ownerWindow;
		private bool startupSucceeded;
		private bool disposed;
		private bool joined;
		private bool signedInByUs;
		private IntPtr peerEventHandle;
		private AutoResetEvent nativeSignal;
		private ManualResetEvent stopSignal;
		private Thread eventThread;
		private Dictionary<Guid, NearbyPerson> roster = new Dictionary<Guid, NearbyPerson> ();

		internal VistaPeopleNearbyBackend (IntPtr ownerWindowHandle)
		{
			ownerWindow = ownerWindowHandle;
			PeerCollabNative.ValidateProcessLayout ();
			int hr = PeerCollabNative.PeerCollabStartup (PeerCollabNative.CollabVersion10);
			if (hr < 0)
				throw new PeopleNearbyBackendException ("PeerCollabStartup failed: " + PeerCollabNative.Describe (hr), hr);
			startupSucceeded = true;
		}

		/// <summary>Only actual Vista (6.0) is selected for PNM; later Windows use the constrained fallback.</summary>
		internal static bool IsSupportedOperatingSystem ()
		{
			try
			{
				Version v = Environment.OSVersion.Version;
				return v.Major == 6 && v.Minor == 0;
			}
			catch
			{
				return false;
			}
		}

		/// <summary>Runtime probe: only initializes when P2P.dll and PeerCollabStartup are really available.</summary>
		internal static VistaPeopleNearbyBackend TryCreate (IntPtr ownerWindowHandle)
		{
			if (!IsSupportedOperatingSystem ()) return null;
			try
			{
				return new VistaPeopleNearbyBackend (ownerWindowHandle);
			}
			catch (DllNotFoundException)
			{
				return null;
			}
			catch (EntryPointNotFoundException)
			{
				return null;
			}
			catch (BadImageFormatException)
			{
				return null;
			}
			catch (PeopleNearbyBackendException)
			{
				return null;
			}
			catch (NotSupportedException)
			{
				return null;
			}
		}

		public PeopleNearbyBackendKind Kind { get { return PeopleNearbyBackendKind.VistaPeopleNearMe; } }

		public bool IsJoined
		{
			get { lock (sync) return joined; }
		}

		public event EventHandler<BackendRosterEventArgs> RosterChanged;
		public event EventHandler<BackendConnectionLostEventArgs> ConnectionLost;

		public void Join ()
		{
			Dictionary<Guid, NearbyPerson> initialSnapshot = null;
			lock (sync)
			{
				if (disposed) throw new ObjectDisposedException ("VistaPeopleNearbyBackend");
				if (joined) return;

				EnsureEventRegistrationLocked ();
				bool initiatedNow = false;
				try
				{
					uint options;
					int optionsHr = PeerCollabNative.PeerCollabGetSigninOptions (out options);
					bool alreadySignedIn = optionsHr >= 0 && (options & PeerCollabNative.PeerSigninNearMe) != 0;
					if (!alreadySignedIn)
					{
						int hr = PeerCollabNative.PeerCollabSignin (ownerWindow, PeerCollabNative.PeerSigninNearMe);
						if (hr < 0)
							throw new PeopleNearbyBackendException ("People Near Me sign-in was not completed: " + PeerCollabNative.Describe (hr), hr);
						initiatedNow = true;
						signedInByUs = true;
					}

					Dictionary<Guid, NearbyPerson> snapshot = EnumeratePeopleNearMeLocked ();
					// Merge any events that raced with the snapshot. Events are idempotent by peer GUID.
					lock (sync)
					{
						foreach (var kv in roster) snapshot[kv.Key] = kv.Value;
					}
					roster = snapshot;
					joined = true;
					initialSnapshot = new Dictionary<Guid, NearbyPerson> (roster);
				}
				catch
				{
					if (initiatedNow || signedInByUs)
					{
						try { PeerCollabNative.PeerCollabSignout (PeerCollabNative.PeerSigninNearMe); } catch { }
						signedInByUs = false;
					}
					TeardownEventRegistrationLocked ();
					throw;
				}
			}
			if (initialSnapshot != null) RaiseRoster (initialSnapshot);
		}

		/// <summary>Windows controls the PNM nickname; the model keeps any edited value as a local label only.</summary>
		public void UpdateDisplayName (string displayName)
		{
			// Deliberately do not call PeerCollabSetEndpointName: that is a different, persistent
			// endpoint identifier (machine name by default), not the People Near Me nickname.
		}

		public void Leave ()
		{
			Thread threadToJoin;
			IntPtr peerEvent;
			ManualResetEvent stop;
			AutoResetEvent native;
			bool shouldSignOut;
			bool hadRoster;
			lock (sync)
			{
				if (!joined && peerEventHandle == IntPtr.Zero && !signedInByUs) return;
				joined = false;
				shouldSignOut = signedInByUs;
				signedInByUs = false;
				hadRoster = roster.Count > 0;
				roster.Clear ();
				threadToJoin = eventThread;
				eventThread = null;
				peerEvent = peerEventHandle;
				peerEventHandle = IntPtr.Zero;
				stop = stopSignal;
				stopSignal = null;
				native = nativeSignal;
				nativeSignal = null;
			}

			if (stop != null) stop.Set ();
			if (threadToJoin != null && threadToJoin != Thread.CurrentThread)
			{
				try { threadToJoin.Join (2500); } catch { }
			}
			if (peerEvent != IntPtr.Zero)
			{
				try { PeerCollabNative.PeerCollabUnregisterEvent (peerEvent); } catch { }
			}
			if (shouldSignOut)
			{
				try { PeerCollabNative.PeerCollabSignout (PeerCollabNative.PeerSigninNearMe); } catch { }
			}
			if (stop != null) stop.Close ();
			if (native != null) native.Close ();
			if (hadRoster) RaiseRoster (new Dictionary<Guid, NearbyPerson> ());
		}

		private void EnsureEventRegistrationLocked ()
		{
			if (peerEventHandle != IntPtr.Zero) return;
			nativeSignal = new AutoResetEvent (false);
			stopSignal = new ManualResetEvent (false);
			IntPtr handle;
			var registration = new PeerCollabNative.PEER_COLLAB_EVENT_REGISTRATION ();
			registration.EventType = PeerCollabNative.PeerEventPeopleNearMeChanged;
			registration.Instance = IntPtr.Zero;
			int hr;
			try
			{
				hr = PeerCollabNative.PeerCollabRegisterEvent (nativeSignal.SafeWaitHandle.DangerousGetHandle (), 1, ref registration, out handle);
			}
			catch
			{
				DisposeSignalsOnly ();
				throw;
			}
			if (hr < 0)
			{
				DisposeSignalsOnly ();
				throw new PeopleNearbyBackendException ("Unable to subscribe to People Near Me events: " + PeerCollabNative.Describe (hr), hr);
			}
			peerEventHandle = handle;
			eventThread = new Thread (EventLoop);
			eventThread.IsBackground = true;
			eventThread.Name = "PeopleNearby.PeerCollabEvents";
			eventThread.Start ();
		}

		private void TeardownEventRegistrationLocked ()
		{
			ManualResetEvent stop = stopSignal;
			stopSignal = null;
			AutoResetEvent native = nativeSignal;
			nativeSignal = null;
			IntPtr handle = peerEventHandle;
			peerEventHandle = IntPtr.Zero;
			Thread thread = eventThread;
			eventThread = null;
			joined = false;
			roster.Clear ();
			if (stop != null) stop.Set ();
			// The caller holds sync. The worker may be waiting for that lock, so release it is
			// not possible inside a helper called under lock. Unregister wakes the worker instead.
			if (handle != IntPtr.Zero)
			{
				try { PeerCollabNative.PeerCollabUnregisterEvent (handle); } catch { }
			}
			if (thread != null && thread != Thread.CurrentThread)
			{
				// Avoid deadlocking on sync: the worker only briefly takes sync. It is safe to wait
				// after nativeSignal is signalled; it cannot be blocked in WaitAny anymore.
				if (native != null) native.Set ();
				try { thread.Join (1500); } catch { }
			}
			if (stop != null) stop.Close ();
			if (native != null) native.Close ();
		}

		private void DisposeSignalsOnly ()
		{
			if (stopSignal != null) { stopSignal.Close (); stopSignal = null; }
			if (nativeSignal != null) { nativeSignal.Close (); nativeSignal = null; }
		}

		private void EventLoop ()
		{
			WaitHandle[] waits = new WaitHandle[] { stopSignal, nativeSignal };
			while (true)
			{
				int index;
				try { index = WaitHandle.WaitAny (waits); }
				catch (ObjectDisposedException) { break; }
				catch (ThreadAbortException) { break; }
				if (index == 0) break;
				bool changed = false;
				bool lost = false;
				try
				{
					while (true)
					{
						IntPtr dataPtr;
						int hr = PeerCollabNative.PeerCollabGetEventData (peerEventHandle, out dataPtr);
						if (hr != 0 || dataPtr == IntPtr.Zero) break;
						try
						{
							var data = (PeerCollabNative.PEER_COLLAB_EVENT_DATA)Marshal.PtrToStructure (dataPtr, typeof (PeerCollabNative.PEER_COLLAB_EVENT_DATA));
							if (data.EventType != PeerCollabNative.PeerEventPeopleNearMeChanged) continue;
							if (data.PeopleNearMeChanged.PeopleNearMe == IntPtr.Zero)
							{
								// Documentation: ADDED+null means local sign-in, DELETED+null means local sign-out.
								if (data.PeopleNearMeChanged.ChangeType == PeerCollabNative.PeerChangeDeleted)
								{
									lock (sync)
									{
										if (roster.Count > 0) { roster.Clear (); changed = true; }
									}
									lost = true;
								}
								continue;
							}
							var native = (PeerCollabNative.PEER_PEOPLE_NEAR_ME)Marshal.PtrToStructure (data.PeopleNearMeChanged.PeopleNearMe, typeof (PeerCollabNative.PEER_PEOPLE_NEAR_ME));
							Guid id = native.Id;
							if (id == Guid.Empty) continue;
							string display = DisplayNameRules.Sanitize (Marshal.PtrToStringUni (native.NickName), "anonymous");
							DateTime now = DateTime.UtcNow;
							lock (sync)
							{
								if (disposed || peerEventHandle == IntPtr.Zero) continue;
								bool updated = ApplyChangeLocked (data.PeopleNearMeChanged.ChangeType, id, display, now);
								changed |= updated;
							}
						}
						finally
						{
							PeerCollabNative.PeerFreeData (dataPtr);
						}
					}
				}
				catch (Exception ex)
				{
					RaiseConnectionLost (ex);
					return;
				}
				if (changed) RaiseCurrentRoster ();
				if (lost)
				{
					RaiseConnectionLost (new InvalidOperationException ("People Near Me session ended or became unavailable."));
					break;
				}
			}
		}

		private bool ApplyChangeLocked (int changeType, Guid id, string displayName, DateTime now)
		{
			if (changeType == PeerCollabNative.PeerChangeDeleted)
				return roster.Remove (id);
			if (changeType == PeerCollabNative.PeerChangeAdded || changeType == PeerCollabNative.PeerChangeUpdated)
			{
				bool changed = true;
				NearbyPerson existing;
				if (roster.TryGetValue (id, out existing) && existing.DisplayName == displayName) changed = false;
				roster[id] = new NearbyPerson (id, displayName, now);
				return changed;
			}
			return false;
		}

		private Dictionary<Guid, NearbyPerson> EnumeratePeopleNearMeLocked ()
		{
			IntPtr enumeration;
			int hr = PeerCollabNative.PeerCollabEnumPeopleNearMe (out enumeration);
			if (hr < 0)
				throw new PeopleNearbyBackendException ("Unable to enumerate nearby people: " + PeerCollabNative.Describe (hr), hr);
			var result = new Dictionary<Guid, NearbyPerson> ();
			try
			{
				while (true)
				{
					uint count = 1;
					IntPtr items;
					hr = PeerCollabNative.PeerGetNextItem (enumeration, ref count, out items);
					if (hr < 0)
						throw new PeopleNearbyBackendException ("Unable to read People Near Me entries: " + PeerCollabNative.Describe (hr), hr);
					if (count == 0 || items == IntPtr.Zero) break;
					try
					{
						for (uint i = 0; i < count; i++)
						{
							IntPtr item = Marshal.ReadIntPtr (items, checked ((int)i * IntPtr.Size));
							if (item == IntPtr.Zero) continue;
							var native = (PeerCollabNative.PEER_PEOPLE_NEAR_ME)Marshal.PtrToStructure (item, typeof (PeerCollabNative.PEER_PEOPLE_NEAR_ME));
							if (native.Id == Guid.Empty) continue;
							string name = DisplayNameRules.Sanitize (Marshal.PtrToStringUni (native.NickName), "anonymous");
							result[native.Id] = new NearbyPerson (native.Id, name, DateTime.UtcNow);
						}
					}
					finally
					{
						// PeerGetNextItem returns one allocated block containing the pointer array
						// and its items; pass the array pointer to PeerFreeData exactly once.
						PeerCollabNative.PeerFreeData (items);
					}
				}
			}
			finally
			{
				PeerCollabNative.PeerEndEnumeration (enumeration);
			}
			return result;
		}

		private void RaiseCurrentRoster ()
		{
			Dictionary<Guid, NearbyPerson> snapshot;
			lock (sync) snapshot = new Dictionary<Guid, NearbyPerson> (roster);
			RaiseRoster (snapshot);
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
			bool shutdown;
			lock (sync)
			{
				if (disposed) return;
				disposed = true;
				shutdown = startupSucceeded;
				startupSucceeded = false;
			}
			Leave ();
			if (shutdown)
			{
				try { PeerCollabNative.PeerCollabShutdown (); } catch { }
			}
		}
	}
}

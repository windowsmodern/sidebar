using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Threading;
using System.Threading.Tasks;

namespace WindowsModern.PeopleNearby
{
	/// <summary>
	/// Model for the People Nearby tile. The UI owns all WPF controls; this class owns only
	/// presence and the temporary nearby roster. It implements the user's scope:
	///  1. Turn "nearby people" on/off (Vista: PNM sign-in events; otherwise lightweight LAN).
	///  2. Turn "temporary contacts of nearby people" on/off independently.
	/// No file transfer, no Windows Contacts writes, no library:contact launch, no firewall changes.
	///
	/// Threading: create on the WPF UI thread. PropertyChanged/NearbyPeopleChanged/ErrorOccurred are
	/// posted back to the captured SynchronizationContext when one exists.
	/// </summary>
	public sealed class PeopleNearbyModel : INotifyPropertyChanged, IDisposable
	{
		private readonly object sync = new object ();
		private readonly SynchronizationContext eventContext;
		private readonly IPeopleNearbyBackend backend;
		private readonly PeopleNearbyBackendKind? backendKind;
		private bool disposed;
		private PeopleNearbyState status = PeopleNearbyState.NoJoin;
		private bool temporaryContactsEnabled;
		private Dictionary<Guid, NearbyPerson> discovered = new Dictionary<Guid, NearbyPerson> ();
		private List<NearbyPerson> exposedContacts = new List<NearbyPerson> ();
		private ulong exposedCount;
		private long operationVersion;
		private Task<bool> pendingEnable;
		private Exception lastError;
		private string displayName;

		public PeopleNearbyModel () : this (new PeopleNearbyOptions ())
		{
		}

		public PeopleNearbyModel (PeopleNearbyOptions options)
		{
			if (options == null) throw new ArgumentNullException ("options");
			PeopleNearbyOptions settings = options.CloneValidated ();
			eventContext = SynchronizationContext.Current;
			temporaryContactsEnabled = settings.TemporaryContactsEnabled;
			displayName = settings.DisplayName;

			IPeopleNearbyBackend created = null;
			if (VistaPeopleNearbyBackend.IsSupportedOperatingSystem ())
				created = VistaPeopleNearbyBackend.TryCreate (settings.OwnerWindowHandle);
			if (created == null && settings.AllowLightweightFallback)
				created = new LiteLanPresenceBackend (settings);

			backend = created;
			if (backend != null)
			{
				backendKind = backend.Kind;
				backend.RosterChanged += Backend_RosterChanged;
				backend.ConnectionLost += Backend_ConnectionLost;
			}
		}

		public event PropertyChangedEventHandler PropertyChanged;
		public event EventHandler<NearbyPeopleChangedEventArgs> NearbyPeopleChanged;
		public event EventHandler<PeopleNearbyErrorEventArgs> ErrorOccurred;

		/// <summary>NoJoin (off), Standby (sign-in/listen starting), Joined (visible/present).</summary>
		public PeopleNearbyState Status
		{
			get { lock (sync) return status; }
		}

		/// <summary>True only when presence is actually on. During sign-in Status is Standby.</summary>
		public bool IsNearbyEnabled
		{
			get { lock (sync) return status == PeopleNearbyState.Joined; }
		}

		/// <summary>
		/// Vista: PNM system list is only exposed as temporary contacts while this is on.
		/// Other systems: the lightweight backend already maintains the small roster; this gates
		/// exposure/count and never causes additional network traffic.
		/// </summary>
		public bool TemporaryContactsEnabled
		{
			get { lock (sync) return temporaryContactsEnabled; }
			set { SetTemporaryContactsEnabled (value); }
		}

		/// <summary>Null if no backend is available/allowed on this system.</summary>
		public PeopleNearbyBackendKind? BackendKind
		{
			get { return backendKind; }
		}

		public bool IsBackendAvailable
		{
			get { return backend != null; }
		}

		public bool IsVistaSystemBackend
		{
			get { return backendKind.HasValue && backendKind.Value == PeopleNearbyBackendKind.VistaPeopleNearMe; }
		}

		/// <summary>Number of active temporary nearby contacts. Zero while temporary contacts are disabled or presence is off.</summary>
		public ulong PeopleCount
		{
			get { lock (sync) return exposedCount; }
		}

		public Exception LastError
		{
			get { lock (sync) return lastError; }
		}

		/// <summary>Returns an immutable-style snapshot; callers cannot mutate model state through it.</summary>
		public IList<NearbyPerson> GetTemporaryContacts ()
		{
			lock (sync) return new List<NearbyPerson> (exposedContacts);
		}

		/// <summary>
		/// Local display-name preference, initialized from options.DisplayName and changeable at runtime.
		/// On the lightweight LAN backend this is the name announced to peers: if joined, changing it
		/// announces the new name immediately under the same ephemeral id (burst-limited to one
		/// announcement per 10 seconds; the latest value is always used at the next heartbeat).
		/// On Vista the published PNM nickname is controlled by Windows; this property is then only
		/// the tile's local label and changing it does not alter what People Near Me publishes.
		/// Invalid values throw ArgumentException; use TryUpdateDisplayName for non-throwing checks.
		/// </summary>
		public string DisplayName
		{
			get { return GetDisplayName (); }
			set { UpdateDisplayName (value); }
		}

		/// <summary>Returns the current display-name value (thread-safe explicit getter paired with UpdateDisplayName).</summary>
		public string GetDisplayName ()
		{
			lock (sync) return displayName;
		}

		/// <summary>True only on the lightweight backend, where changing DisplayName also changes what nearby peers see.</summary>
		public bool CanChangePublishedDisplayName
		{
			get { return backendKind.HasValue && backendKind.Value == PeopleNearbyBackendKind.LightweightLan; }
		}

		/// <summary>
		/// Validates and updates DisplayName at runtime. Returns false if the normalized value is unchanged.
		/// Throws ArgumentException for null/invalid names and ObjectDisposedException after disposal.
		/// </summary>
		public bool UpdateDisplayName (string newDisplayName)
		{
			string normalized = NormalizeRuntimeDisplayName (newDisplayName);
			bool changed;
			lock (sync)
			{
				ThrowIfDisposed ();
				if (displayName == normalized) return false;
				displayName = normalized;
				changed = true;
			}
			if (changed && backend != null)
			{
				try { backend.UpdateDisplayName (normalized); }
				catch (ObjectDisposedException) { }
			}
			if (changed) RaisePropertyChanged ("DisplayName");
			return changed;
		}

		/// <summary>Non-throwing validation variant: invalid input leaves the current name unchanged and returns false.</summary>
		public bool TryUpdateDisplayName (string newDisplayName)
		{
			try { return UpdateDisplayName (newDisplayName); }
			catch (ArgumentException) { return false; }
		}

		private static string NormalizeRuntimeDisplayName (string value)
		{
			if (value == null) throw new ArgumentNullException ("newDisplayName");
			string normalized = value.Trim ();
			if (!DisplayNameRules.IsSafe (normalized))
				throw new ArgumentException ("DisplayName must be 1..63 UTF-16 characters after trimming, valid Unicode without NUL/control/format characters, and at most 192 UTF-8 bytes.", "newDisplayName");
			return normalized;
		}

		/// <summary>Starts People Near Me / lightweight presence. Safe to call repeatedly; completion also observable through Status/PropertyChanged.</summary>
		public Task<bool> EnableNearbyAsync ()
		{
			Task<bool> result;
			bool raiseImmediateError = false;
			Exception unavailable = null;
			lock (sync)
			{
				ThrowIfDisposed ();
				if (status == PeopleNearbyState.Joined) return Completed (true);
				if (status == PeopleNearbyState.Standby && pendingEnable != null) return pendingEnable;
				if (backend == null)
				{
					unavailable = new InvalidOperationException ("No nearby-people backend is available on this system.");
					lastError = unavailable;
					raiseImmediateError = true;
					result = Completed (false);
				}
				else
				{
					operationVersion++;
					status = PeopleNearbyState.Standby;
					pendingEnable = BeginEnable (operationVersion);
					result = pendingEnable;
				}
			}
			if (raiseImmediateError)
			{
				if (unavailable != null) RaiseError ("Enable", unavailable);
			}
			else
			{
				RaisePropertyChanged ("Status");
				RaisePropertyChanged ("IsNearbyEnabled");
			}
			return result;
		}

		/// <summary>Stops presence and clears all temporary contacts/count. Safe while an enable is pending.</summary>
		public Task<bool> DisableNearbyAsync ()
		{
			bool wasActive;
			bool countChanged;
			bool contactsChanged;
			List<NearbyPerson> previousContacts;
			lock (sync)
			{
				ThrowIfDisposed ();
				wasActive = status != PeopleNearbyState.NoJoin || pendingEnable != null;
				operationVersion++;
				status = PeopleNearbyState.NoJoin;
				pendingEnable = null;
				countChanged = exposedCount != 0;
				previousContacts = exposedContacts;
				contactsChanged = previousContacts.Count != 0;
				discovered = new Dictionary<Guid, NearbyPerson> ();
				exposedContacts = new List<NearbyPerson> ();
				exposedCount = 0;
			}
			if (wasActive)
			{
				RaisePropertyChanged ("Status");
				RaisePropertyChanged ("IsNearbyEnabled");
			}
			if (countChanged) RaisePropertyChanged ("PeopleCount");
			if (contactsChanged) RaiseNearbyChanged (new List<NearbyPerson> ());
			return BeginDisable ();
		}

		/// <summary>Single switch used by a tile button/toggle: true joins, false leaves.</summary>
		public Task<bool> SetNearbyEnabledAsync (bool enabled)
		{
			return enabled ? EnableNearbyAsync () : DisableNearbyAsync ();
		}

		/// <summary>Fire-and-forget convenience for UI event handlers. Observe Status/ErrorOccurred for the outcome.</summary>
		public void ToggleNearby ()
		{
			bool enable;
			lock (sync)
			{
				ThrowIfDisposed ();
				enable = status == PeopleNearbyState.NoJoin;
			}
			if (enable) { var ignored = EnableNearbyAsync (); }
			else { var ignored2 = DisableNearbyAsync (); }
		}

		/// <summary>Vista: simply gates exposure of the system's temporary People Near Me list. No registry/system option is modified by this method.</summary>
		public void SetTemporaryContactsEnabled (bool enabled)
		{
			bool changed;
			bool countChanged;
			bool contactsChanged;
			ulong oldCount;
			List<NearbyPerson> replacement = null;
			lock (sync)
			{
				ThrowIfDisposed ();
				if (temporaryContactsEnabled == enabled) return;
				temporaryContactsEnabled = enabled;
				changed = true;
				oldCount = exposedCount;
				var oldContacts = exposedContacts;
				if (status == PeopleNearbyState.Joined)
				{
					if (enabled)
					{
						replacement = BuildSortedContactsLocked ();
						exposedContacts = replacement;
						exposedCount = (ulong)replacement.Count;
					}
					else
					{
						exposedContacts = new List<NearbyPerson> ();
						exposedCount = 0;
						if (oldContacts.Count != 0) replacement = new List<NearbyPerson> ();
					}
				}
				else
				{
					exposedContacts = new List<NearbyPerson> ();
					exposedCount = 0;
					if (oldContacts.Count != 0) replacement = new List<NearbyPerson> ();
				}
				countChanged = oldCount != exposedCount;
				contactsChanged = replacement != null;
			}
			if (changed) RaisePropertyChanged ("TemporaryContactsEnabled");
			if (countChanged) RaisePropertyChanged ("PeopleCount");
			if (contactsChanged && replacement != null) RaiseNearbyChanged (new List<NearbyPerson> (replacement));
		}

		private Task<bool> BeginEnable (long version)
		{
			var tcs = new TaskCompletionSource<bool> ();
			Task.Factory.StartNew (delegate
			{
				bool ok = false;
				Exception error = null;
				try
				{
					backend.Join ();
					ok = true;
				}
				catch (Exception ex)
				{
					error = ex;
				}
				CompleteEnable (version, ok, error, tcs);
			}, CancellationToken.None, TaskCreationOptions.None, TaskScheduler.Default);
			return tcs.Task;
		}

		private void CompleteEnable (long version, bool ok, Exception error, TaskCompletionSource<bool> completion)
		{
			bool stale = false;
			bool statusChanged = false;
			bool countChanged = false;
			bool contactsChanged = false;
			List<NearbyPerson> contacts = null;
			lock (sync)
			{
				if (disposed)
				{
					stale = true;
				}
				else if (version != operationVersion)
				{
					stale = true;
				}
				else if (ok)
				{
					status = PeopleNearbyState.Joined;
					pendingEnable = null;
					lastError = null;
					statusChanged = true;
					ulong oldCount = exposedCount;
					var oldContacts = exposedContacts;
					contacts = temporaryContactsEnabled ? BuildSortedContactsLocked () : new List<NearbyPerson> ();
					exposedContacts = contacts;
					exposedCount = (ulong)contacts.Count;
					countChanged = oldCount != exposedCount;
					contactsChanged = contacts.Count != 0;
				}
				else
				{
					status = PeopleNearbyState.NoJoin;
					pendingEnable = null;
					lastError = error ?? new InvalidOperationException ("Nearby people could not be enabled.");
					statusChanged = true;
					countChanged = exposedCount != 0;
					contactsChanged = exposedContacts.Count != 0;
					discovered = new Dictionary<Guid, NearbyPerson> ();
					exposedContacts = new List<NearbyPerson> ();
					exposedCount = 0;
				}
			}
			if (stale)
			{
				if (ok)
				{
					try { backend.Leave (); } catch { }
				}
				completion.TrySetResult (false);
				return;
			}
			if (error != null) RaiseError ("Enable", error);
			if (statusChanged)
			{
				RaisePropertyChanged ("Status");
				RaisePropertyChanged ("IsNearbyEnabled");
			}
			if (countChanged) RaisePropertyChanged ("PeopleCount");
			if (contactsChanged) RaiseNearbyChanged (contacts ?? new List<NearbyPerson> ());
			completion.TrySetResult (ok);
		}

		private Task<bool> BeginDisable ()
		{
			if (backend == null) return Completed (true);
			return Task.Factory.StartNew (delegate
			{
				try
				{
					backend.Leave ();
					return true;
				}
				catch (Exception ex)
				{
					lock (sync) { if (!disposed) lastError = ex; }
					RaiseError ("Disable", ex);
					return false;
				}
			}, CancellationToken.None, TaskCreationOptions.None, TaskScheduler.Default);
		}

		private void Backend_RosterChanged (object sender, BackendRosterEventArgs e)
		{
			bool notify = false;
			bool countChanged = false;
			List<NearbyPerson> contacts = null;
			lock (sync)
			{
				if (disposed) return;
				discovered = new Dictionary<Guid, NearbyPerson> (e.Roster);
				if (status == PeopleNearbyState.Joined && temporaryContactsEnabled)
				{
					ulong oldCount = exposedCount;
					contacts = BuildSortedContactsLocked ();
					exposedContacts = contacts;
					exposedCount = (ulong)contacts.Count;
					countChanged = oldCount != exposedCount;
					notify = true;
				}
				else if (status == PeopleNearbyState.Joined)
				{
					// Joined but temporary-contact exposure is disabled: remember the backend roster
					// privately without raising a UI notification storm. Toggling on publishes it.
					if (exposedCount != 0 || exposedContacts.Count != 0)
					{
						exposedContacts = new List<NearbyPerson> ();
						exposedCount = 0;
					}
				}
			}
			if (notify)
			{
				if (countChanged) RaisePropertyChanged ("PeopleCount");
				RaiseNearbyChanged (contacts);
			}
		}

		private void Backend_ConnectionLost (object sender, BackendConnectionLostEventArgs e)
		{
			bool handled = false;
			bool countChanged = false;
			bool contactsChanged = false;
			lock (sync)
			{
				if (disposed) return;
				if (status == PeopleNearbyState.NoJoin && pendingEnable == null) return;
				operationVersion++;
				status = PeopleNearbyState.NoJoin;
				pendingEnable = null;
				lastError = e.Error ?? new InvalidOperationException ("The nearby-people session ended.");
				countChanged = exposedCount != 0;
				contactsChanged = exposedContacts.Count != 0;
				discovered = new Dictionary<Guid, NearbyPerson> ();
				exposedContacts = new List<NearbyPerson> ();
				exposedCount = 0;
				handled = true;
			}
			if (!handled) return;
			RaisePropertyChanged ("Status");
			RaisePropertyChanged ("IsNearbyEnabled");
			if (countChanged) RaisePropertyChanged ("PeopleCount");
			if (contactsChanged) RaiseNearbyChanged (new List<NearbyPerson> ());
			if (e.Error != null) RaiseError ("Presence stopped", e.Error);
		}

		private List<NearbyPerson> BuildSortedContactsLocked ()
		{
			var list = new List<NearbyPerson> (discovered.Values);
			list.Sort (delegate (NearbyPerson a, NearbyPerson b)
			{
				int c = string.Compare (a.DisplayName, b.DisplayName, StringComparison.CurrentCultureIgnoreCase);
				return c != 0 ? c : a.Id.CompareTo (b.Id);
			});
			return list;
		}

		private static Task<bool> Completed (bool value)
		{
			var tcs = new TaskCompletionSource<bool> ();
			tcs.SetResult (value);
			return tcs.Task;
		}

		private void ThrowIfDisposed ()
		{
			if (disposed) throw new ObjectDisposedException ("PeopleNearbyModel");
		}

		private void RaisePropertyChanged (string propertyName)
		{
			Dispatch (delegate
			{
				var handler = PropertyChanged;
				if (handler != null) handler (this, new PropertyChangedEventArgs (propertyName));
			});
		}

		private void RaiseNearbyChanged (List<NearbyPerson> snapshot)
		{
			Dispatch (delegate
			{
				var handler = NearbyPeopleChanged;
				if (handler != null) handler (this, new NearbyPeopleChangedEventArgs (snapshot.AsReadOnly ()));
			});
		}

		private void RaiseError (string operation, Exception error)
		{
			Dispatch (delegate
			{
				var handler = ErrorOccurred;
				if (handler != null) handler (this, new PeopleNearbyErrorEventArgs (operation, error));
			});
		}

		private void Dispatch (Action action)
		{
			SynchronizationContext context = eventContext;
			if (context != null && !ReferenceEquals (SynchronizationContext.Current, context))
			{
				try { context.Post (delegate (object state) { action (); }, null); }
				catch { }
				return;
			}
			action ();
		}

		public void Dispose ()
		{
			bool wasJoined;
			bool hadContacts;
			lock (sync)
			{
				if (disposed) return;
				disposed = true;
				operationVersion++;
				wasJoined = status != PeopleNearbyState.NoJoin;
				hadContacts = exposedCount != 0;
				status = PeopleNearbyState.NoJoin;
				pendingEnable = null;
				discovered = new Dictionary<Guid, NearbyPerson> ();
				exposedContacts = new List<NearbyPerson> ();
				exposedCount = 0;
			}
			if (backend != null)
			{
				backend.RosterChanged -= Backend_RosterChanged;
				backend.ConnectionLost -= Backend_ConnectionLost;
				try { backend.Leave (); } catch { }
				try { backend.Dispose (); } catch { }
			}
			// Disposal normally happens while the UI is closing; do not post late events to a dead Dispatcher.
		}
	}
}

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Threading;

namespace NotifyServer.Client
{
	/// <summary>Flags for NotifyServer.exe -register-timeout (milliseconds).</summary>
	[Flags]
	public enum TimedRegistrationOptions
	{
		None = 0,
		/// <summary>Add one reference-counted lease. Each call adds its own reference; expiry decrements by one.</summary>
		AddReference = 1,
		/// <summary>On expiry shut down NotifyServer regardless of remaining references (highest priority).</summary>
		ExitOnTimeout = 2,
		/// <summary>On counted-lease expiry shut down only if decrementing reached zero and unregistered.</summary>
		ExitOnUnreferencedTimeout = 4
	}

	public sealed class TimedRegistrationReply
	{
		internal TimedRegistrationReply (string rawReply, Dictionary<string, string> values)
		{
			RawReply = rawReply ?? string.Empty;
			Values = values ?? new Dictionary<string, string> ();
			Success = values != null && values.ContainsKey ("TIMED_OK");
			ErrorCode = Get ("code");
			Mode = Get ("mode");
			Action = Get ("action");
			ExitMode = Get ("exit_mode");
			int parsedInt;
			if (int.TryParse (Get ("timeout_ms"), NumberStyles.Integer, CultureInfo.InvariantCulture, out parsedInt)) TimeoutMilliseconds = parsedInt;
			long parsedLong;
			if (long.TryParse (Get ("ref_count"), NumberStyles.Integer, CultureInfo.InvariantCulture, out parsedLong)) ReferenceCount = parsedLong;
			if (int.TryParse (Get ("active_refs"), NumberStyles.Integer, CultureInfo.InvariantCulture, out parsedInt)) ActiveTimedReferences = parsedInt;
			if (long.TryParse (Get ("lease_id"), NumberStyles.Integer, CultureInfo.InvariantCulture, out parsedLong)) LeaseId = parsedLong;
			if (string.IsNullOrEmpty (ErrorCode) && !Success && !string.IsNullOrEmpty (RawReply)) ErrorCode = "unexpected_reply";
			if (!Success && string.IsNullOrEmpty (ErrorCode)) ErrorCode = "unknown_error";
		}

		internal Dictionary<string, string> Values { get; private set; }
		public string RawReply { get; private set; }
		public bool Success { get; private set; }
		public string ErrorCode { get; private set; }
		public string Mode { get; private set; }
		public string Action { get; private set; }
		public int TimeoutMilliseconds { get; private set; }
		public long ReferenceCount { get; private set; }
		public int ActiveTimedReferences { get; private set; }
		public long? LeaseId { get; private set; }
		public string ExitMode { get; private set; }
		public bool IsCounted { get { return string.Equals (Mode, "counted", StringComparison.OrdinalIgnoreCase); } }

		private string Get (string key)
		{
			if (key == null || Values == null) return null;
			string value;
			return Values.TryGetValue (key, out value) ? value : null;
		}

		public override string ToString ()
		{
			return RawReply;
		}
	}

	public class NotifyServerConnectionException : Exception
	{
		public NotifyServerConnectionException (string message, Exception innerException = null) : base (message, innerException) { }
	}

	/// <summary>
	/// Managed client for the existing local NotifyHookInjectorPipe message-mode named pipe.
	/// One short connection is opened per request; no NotifyServer process is started or killed.
	/// Works on .NET Framework 4.0 / Windows XP SP3 and later; the same executable talks to Win32/x64 servers.
	/// </summary>
	public sealed class NotifyServerPipeClient
	{
		public const string DefaultPipeName = "NotifyHookInjectorPipe";
		public const string DefaultPipePath = @"\\.\pipe\NotifyHookInjectorPipe";
		public const int DefaultTimeoutMilliseconds = 30000;
		public const int MaxCommandCharacters = 2047; // PIPE_BUF_SIZE 4096 bytes includes terminator room

		private readonly string pipeName;
		private readonly string pipePath;
		private readonly int connectTimeoutMs;

		public NotifyServerPipeClient () : this (DefaultPipeName, 2000) { }

		public NotifyServerPipeClient (string pipeName, int connectTimeoutMs = 2000)
		{
			if (string.IsNullOrEmpty (pipeName)) throw new ArgumentException ("Pipe name is required.", "pipeName");
			if (connectTimeoutMs <= 0) throw new ArgumentOutOfRangeException ("connectTimeoutMs");
			this.pipeName = pipeName;
			this.pipePath = pipeName.StartsWith (@"\\.\", StringComparison.Ordinal) ? pipeName : @"\\.\pipe\" + pipeName;
			this.connectTimeoutMs = connectTimeoutMs;
		}

		public string PipePath { get { return pipePath; } }

		/// <summary>Sends one UTF-16LE text message and returns the raw UTF-16 reply. Throws NotifyServerConnectionException if unreachable.</summary>
		public string SendCommand (string command)
		{
			if (command == null) throw new ArgumentNullException ("command");
			if (command.Length == 0) throw new ArgumentException ("Command must not be empty.", "command");
			if (command.Length > MaxCommandCharacters) throw new ArgumentException ("Command is too long for the NotifyServer pipe buffer.", "command");
			if (command.IndexOf ('\0') >= 0) throw new ArgumentException ("Command must not contain NUL.", "command");

			NamedPipeClientStream pipe = OpenPipe ();
			try
			{
				byte [] request = Encoding.Unicode.GetBytes (command);
				pipe.Write (request, 0, request.Length);
				pipe.Flush ();

				using (var response = new MemoryStream ())
				{
					var buffer = new byte [4096];
					int read;
					while ((read = pipe.Read (buffer, 0, buffer.Length)) > 0)
						response.Write (buffer, 0, read);
					string reply = Encoding.Unicode.GetString (response.ToArray ());
					return reply.TrimEnd ('\0');
				}
			}
			catch (Exception ex)
			{
				if (ex is NotifyServerConnectionException) throw;
				throw new NotifyServerConnectionException ("NotifyServer pipe I/O failed: " + ex.Message, ex);
			}
			finally
			{
				pipe.Dispose ();
			}
		}

		private NamedPipeClientStream OpenPipe ()
		{
			Stopwatch watch = Stopwatch.StartNew ();
			Exception last = null;
			while (watch.ElapsedMilliseconds <= connectTimeoutMs)
			{
				int remaining = (int)Math.Max (1, connectTimeoutMs - watch.ElapsedMilliseconds);
				var pipe = new NamedPipeClientStream (".", pipeName, PipeDirection.InOut, PipeOptions.None);
				try
				{
					pipe.Connect (remaining);
					return pipe;
				}
				catch (TimeoutException ex) { last = ex; pipe.Dispose (); break; }
				catch (IOException ex)
				{
					last = ex;
					pipe.Dispose ();
					// Server recreates its single pipe instance between requests. Retry only within connect timeout.
					if (watch.ElapsedMilliseconds >= connectTimeoutMs) break;
					Thread.Sleep (25);
				}
				catch
				{
					pipe.Dispose ();
					throw;
				}
			}
			throw new NotifyServerConnectionException ("NotifyServer is not available on " + pipePath + ".", last);
		}

		/// <summary>
		/// Sends register-timeout with explicit milliseconds. Plain (no AddReference): each call renews and resets
		/// the same countdown. AddReference: each call adds one counted lease with its own countdown.
		/// </summary>
		public TimedRegistrationReply RegisterWithTimeout (int timeoutMilliseconds = DefaultTimeoutMilliseconds, TimedRegistrationOptions options = TimedRegistrationOptions.None)
		{
			if (timeoutMilliseconds < 1) throw new ArgumentOutOfRangeException ("timeoutMilliseconds", "Timeout must be at least 1 ms.");
			var command = new StringBuilder ();
			command.Append ("register-timeout ").Append (timeoutMilliseconds.ToString (CultureInfo.InvariantCulture));
			if ((options & TimedRegistrationOptions.AddReference) != 0) command.Append (" add-ref");
			if ((options & TimedRegistrationOptions.ExitOnTimeout) != 0) command.Append (" un-exit");
			if ((options & TimedRegistrationOptions.ExitOnUnreferencedTimeout) != 0) command.Append (" un-ref-exit");
			return ParseTimed (SendCommand (command.ToString ()));
		}

		/// <summary>Renews the plain timed registration, resetting its countdown to timeoutMilliseconds.</summary>
		public TimedRegistrationReply Renew (int timeoutMilliseconds = DefaultTimeoutMilliseconds)
		{
			return RegisterWithTimeout (timeoutMilliseconds, TimedRegistrationOptions.None);
		}

		public string GetState ()
		{
			return SendCommand ("show");
		}

		public string Unregister (bool counted = false, bool exitWhenUnregistered = false)
		{
			string command = counted ? "unregister-count" : "unregister";
			if (exitWhenUnregistered) command += "-exit";
			return SendCommand (command);
		}

		public string Shutdown ()
		{
			return SendCommand ("exit");
		}

		private static TimedRegistrationReply ParseTimed (string reply)
		{
			var values = new Dictionary<string, string> (StringComparer.Ordinal);
			string [] tokens = (reply ?? string.Empty).Split (new [] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
			if (tokens.Length > 0) values [tokens [0]] = tokens [0];
			for (int i = 1; i < tokens.Length; i++)
			{
				int eq = tokens [i].IndexOf ('=');
				if (eq <= 0) continue;
				values [tokens [i].Substring (0, eq)] = tokens [i].Substring (eq + 1);
			}
			return new TimedRegistrationReply (reply, values);
		}
	}
}

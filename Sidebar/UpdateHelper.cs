﻿using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Sidebar
{
	public enum UpdateReleaseKind
	{
		Unknown,
		Sdk,
		Main
	}

	public sealed class UpdateAsset
	{
		public long Id { get; set; }
		public string Name { get; set; }
		public string ContentType { get; set; }
		public long Size { get; set; }
		public string Digest { get; set; }
		public string BrowserDownloadUrl { get; set; }
	}

	public sealed class UpdateReleaseInfo
	{
		public long Id { get; set; }
		public string TagName { get; set; }
		public string Name { get; set; }
		public string Body { get; set; }
		public string HtmlUrl { get; set; }
		public DateTime PublishedAt { get; set; }
		public bool Draft { get; set; }
		public bool Prerelease { get; set; }
		public List<UpdateAsset> Assets { get; set; }
		public UpdateReleaseKind Kind { get; set; }
		public System.Version ParsedVersion { get; set; }
		public DateTime SdkDate { get; set; }
		public string DisplayVersion
		{
			get
			{
				if (Kind == UpdateReleaseKind.Main && ParsedVersion != null) return ParsedVersion.ToString ();
				return string.IsNullOrWhiteSpace (Name) ? TagName : Name;
			}
		}
	}

	public sealed class UpdateCheckResult
	{
		public IList<UpdateReleaseInfo> AllReleases { get; set; }
		public IList<UpdateReleaseInfo> MainReleases { get; set; }
		public IList<UpdateReleaseInfo> SdkReleases { get; set; }
		public UpdateReleaseInfo LatestMain { get; set; }
		public UpdateReleaseInfo LatestSdk { get; set; }
		public System.Version CurrentVersion { get; set; }
		public string CurrentVersionText { get; set; }
		public bool IsUpdateAvailable { get; set; }
	}

	public enum UpdateProgressStage
	{
		Downloading,
		Verifying
	}

	public sealed class UpdateDownloadProgress
	{
		public UpdateProgressStage Stage { get; set; }
		public long BytesReceived { get; set; }
		public long TotalBytes { get; set; }
		public string AssetName { get; set; }
		public double SpeedBytesPerSecond { get; set; }
		public TimeSpan Elapsed { get; set; }
		public TimeSpan? EstimatedRemaining { get; set; }
		public double Percentage
		{
			get
			{
				if (TotalBytes <= 0) return -1;
				return Math.Max (0.0, Math.Min (100.0, BytesReceived * 100.0 / TotalBytes));
			}
		}
	}

	public class UpdateHelperException: Exception
	{
		public UpdateHelperException (string message): base (message) { }
		public UpdateHelperException (string message, Exception inner): base (message, inner) { }
	}

	public sealed class UnsupportedUpdateArchitectureException: UpdateHelperException
	{
		public string Architecture { get; private set; }
		public string ExpectedAssetName { get; private set; }
		public UpdateReleaseInfo Release { get; private set; }
		public UnsupportedUpdateArchitectureException (string architecture, string expectedAssetName, UpdateReleaseInfo release)
			: base (UpdateHelper.GetUpdateText ("CONFIG_UPDATE_ERROR_UNSUPPORTED_ARCH"))
		{
			Architecture = architecture;
			ExpectedAssetName = expectedAssetName;
			Release = release;
		}
	}

	public enum UpdateTaskKind
	{
		None,
		Check,
		Download
	}

	public enum UpdateTaskPhase
	{
		Idle,
		Checking,
		Downloading,
		Verifying,
		Canceling,
		Canceled,
		InstallerReady,
		Failed
	}

	/// <summary>Immutable snapshot of the single update task owned by UpdateHelper.</summary>
	public sealed class UpdateTaskState
	{
		public long TaskId { get; private set; }
		public UpdateTaskKind Kind { get; private set; }
		public UpdateTaskPhase Phase { get; private set; }
		public bool IsActive { get; private set; }
		public UpdateCheckResult Result { get; private set; }
		public string InstallerPath { get; private set; }
		public string AssetName { get; private set; }
		public long BytesReceived { get; private set; }
		public long TotalBytes { get; private set; }
		public double SpeedBytesPerSecond { get; private set; }
		public TimeSpan Elapsed { get; private set; }
		public TimeSpan? EstimatedRemaining { get; private set; }
		public Exception Error { get; private set; }

		public double Percentage
		{
			get
			{
				if (TotalBytes <= 0) return -1;
				return Math.Max (0.0, Math.Min (100.0, BytesReceived * 100.0 / TotalBytes));
			}
		}

		internal UpdateTaskState (long taskId, UpdateTaskKind kind, UpdateTaskPhase phase, bool active,
			UpdateCheckResult result, string installerPath, string assetName, long received, long total, Exception error,
			double speedBytesPerSecond = 0, TimeSpan? elapsed = null, TimeSpan? estimatedRemaining = null)
		{
			TaskId = taskId;
			Kind = kind;
			Phase = phase;
			IsActive = active;
			Result = result;
			InstallerPath = installerPath;
			AssetName = assetName;
			BytesReceived = received;
			TotalBytes = total;
			SpeedBytesPerSecond = speedBytesPerSecond;
			Elapsed = elapsed ?? TimeSpan.Zero;
			EstimatedRemaining = estimatedRemaining;
			Error = error;
		}
	}

	public sealed class UpdateTaskChangedEventArgs: EventArgs
	{
		public UpdateTaskState State { get; private set; }
		public UpdateTaskChangedEventArgs (UpdateTaskState state) { State = state; }
	}

	/// <summary>Metadata persisted beside a verified installer so stale downloads can be removed after installation.</summary>
	public sealed class DownloadedUpdateRecord
	{
		public string Version { get; set; }
		public string FileName { get; set; }
		public long Length { get; set; }
		public string Digest { get; set; }
		public DateTime DownloadedAtUtc { get; set; }
	}

	public static class UpdateHelper
	{
		public const string RepositoryOwner = "windowsmodern";
		public const string RepositoryName = "sidebar";
		public const string ReleasesApiUrl = "https://api.github.com/repos/windowsmodern/sidebar/releases?per_page=100&page={0}";
		public const string ReleasesPageUrl = "https://github.com/windowsmodern/sidebar/releases";
		public const string ReleasesApiAccept = "application/vnd.github+json";
		private const int ReleasesPerPage = 100;
		private const int MaxReleasePages = 50;
		private const string PendingUpdateRecordFileName = "pending-update.json";

		private static volatile UpdateCheckResult lastCheckResult;

		public static UpdateCheckResult LastCheckResult
		{
			get { return lastCheckResult; }
			private set { lastCheckResult = value; }
		}

		#region Release list
		/// <summary>
		/// Retrieves every published release of windowsmodern/sidebar, including pre-releases.
		/// Drafts are not returned by the public GitHub API. Pagination is followed until the last page.
		/// </summary>
		public static List<UpdateReleaseInfo> GetAllReleases (CancellationToken token = default (CancellationToken))
		{
			var result = new List<UpdateReleaseInfo> ();
			var seenIds = new HashSet<long> ();
			var seenTags = new HashSet<string> (StringComparer.OrdinalIgnoreCase);
			for (int page = 1; page <= MaxReleasePages; page++)
			{
				token.ThrowIfCancellationRequested ();
				string json;
				try
				{
					json = BouncyCastleHttp.DownloadString (string.Format (CultureInfo.InvariantCulture, ReleasesApiUrl, page));
				}
				catch (Exception ex)
				{
					if (token.IsCancellationRequested) throw new OperationCanceledException (token);
					throw new UpdateHelperException (FormatUpdateText ("CONFIG_UPDATE_ERROR_FETCH_INFO", GetExceptionMessage (ex)), ex);
				}
				JArray array;
				try
				{
					array = JArray.Parse (json);
				}
				catch (Exception ex)
				{
					throw new UpdateHelperException (GetUpdateText ("CONFIG_UPDATE_ERROR_INVALID_RELEASE_DATA"), ex);
				}
				var pageReleases = ParseReleases (array);
				foreach (var release in pageReleases)
				{
					if (release.Draft) continue;
					bool isNew = release.Id > 0 ? seenIds.Add (release.Id) : seenTags.Add (release.TagName ?? string.Empty);
					if (!isNew) continue;
					if (release.Id <= 0) seenTags.Add (release.TagName ?? string.Empty);
					result.Add (release);
				}
				if (array.Count < ReleasesPerPage) break;
			}
			return result;
		}

		public static List<UpdateReleaseInfo> ParseReleases (string json)
		{
			return ParseReleases (JArray.Parse (json));
		}

		private static List<UpdateReleaseInfo> ParseReleases (JArray array)
		{
			var list = new List<UpdateReleaseInfo> ();
			foreach (JToken token in array)
			{
				var obj = token as JObject;
				if (obj == null) continue;
				var release = new UpdateReleaseInfo {
					Id = ReadLong (obj ["id"]),
					TagName = ReadString (obj ["tag_name"]).Trim (),
					Name = ReadString (obj ["name"]).Trim (),
					Body = ReadString (obj ["body"]),
					HtmlUrl = ReadString (obj ["html_url"]),
					PublishedAt = ReadDate (obj ["published_at"]),
					Draft = ReadBool (obj ["draft"]),
					Prerelease = ReadBool (obj ["prerelease"]),
					Assets = new List<UpdateAsset> ()
				};
				if (release.PublishedAt == DateTime.MinValue) release.PublishedAt = ReadDate (obj ["created_at"]);
				var assets = obj ["assets"] as JArray;
				if (assets != null)
				{
					foreach (JToken assetToken in assets)
					{
						var assetObj = assetToken as JObject;
						if (assetObj == null) continue;
						var asset = new UpdateAsset {
							Id = ReadLong (assetObj ["id"]),
							Name = ReadString (assetObj ["name"]),
							ContentType = ReadString (assetObj ["content_type"]),
							Size = ReadLong (assetObj ["size"]),
							Digest = ReadString (assetObj ["digest"]),
							BrowserDownloadUrl = ReadString (assetObj ["browser_download_url"])
						};
						if (!string.IsNullOrWhiteSpace (asset.Name)) release.Assets.Add (asset);
					}
				}
				ClassifyRelease (release);
				list.Add (release);
			}
			return list;
		}

		private static void ClassifyRelease (UpdateReleaseInfo release)
		{
			System.Version version;
			if (TryParseMainVersion (release, out version))
			{
				release.Kind = UpdateReleaseKind.Main;
				release.ParsedVersion = version;
				return;
			}
			if (IsSdkRelease (release))
			{
				release.Kind = UpdateReleaseKind.Sdk;
				release.SdkDate = GetSdkDate (release);
				return;
			}
			release.Kind = UpdateReleaseKind.Unknown;
		}

		private static bool TryParseMainVersion (UpdateReleaseInfo release, out System.Version version)
		{
			version = null;
			if (string.IsNullOrWhiteSpace (release.TagName) || string.IsNullOrWhiteSpace (release.Name)) return false;
			System.Version tagVersion;
			System.Version titleVersion;
			if (!System.Version.TryParse (release.TagName.Trim (), out tagVersion)) return false;
			if (!System.Version.TryParse (release.Name.Trim (), out titleVersion)) return false;
			version = tagVersion;
			return true;
		}

		private static bool IsSdkRelease (UpdateReleaseInfo release)
		{
			string tag = (release.TagName ?? string.Empty).Trim ();
			string title = (release.Name ?? string.Empty).Trim ();
			if (tag.StartsWith ("sdk", StringComparison.OrdinalIgnoreCase)) return true;
			if (title.StartsWith ("SDK ", StringComparison.OrdinalIgnoreCase)) return true;
			return false;
		}

		private static DateTime GetSdkDate (UpdateReleaseInfo release)
		{
			DateTime date;
			if (TryParseSdkDate (release.TagName, out date)) return date;
			if (TryParseSdkDate (release.Name, out date)) return date;
			return DateTime.MinValue;
		}

		private static bool TryParseSdkDate (string text, out DateTime date)
		{
			date = DateTime.MinValue;
			if (string.IsNullOrWhiteSpace (text)) return false;
			string value = text.Trim ();
			if (value.StartsWith ("SDK ", StringComparison.OrdinalIgnoreCase)) value = value.Substring (4).Trim ();
			else if (value.StartsWith ("SDK", StringComparison.OrdinalIgnoreCase))
			{
				value = value.Substring (3).TrimStart (' ', '-', '_');
				if (value.StartsWith ("-", StringComparison.OrdinalIgnoreCase)) value = value.Substring (1).TrimStart ();
			}
			string [] formats = new [] { "yyyy.M.d", "yyyyMMdd", "yyyy.M.d.H", "yyyyMMdd.H" };
			return DateTime.TryParseExact (value, formats, CultureInfo.InvariantCulture,
				DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out date);
		}

		public static UpdateCheckResult CheckForUpdates (CancellationToken token = default (CancellationToken))
		{
			var releases = GetAllReleases (token);
			var result = BuildCheckResult (releases, AppVersionHelper.GetMainExeFileVersion ());
			LastCheckResult = result;
			return result;
		}

		public static UpdateCheckResult BuildCheckResult (IList<UpdateReleaseInfo> releases, string currentVersionText)
		{
			if (releases == null) releases = new List<UpdateReleaseInfo> ();
			var main = releases.Where (r => r.Kind == UpdateReleaseKind.Main && !r.Draft)
				.OrderByDescending (r => r.ParsedVersion)
				.ThenByDescending (r => r.PublishedAt)
				.ToList ();
			var sdk = releases.Where (r => r.Kind == UpdateReleaseKind.Sdk && !r.Draft)
				.OrderByDescending (r => r.SdkDate)
				.ThenByDescending (r => r.PublishedAt)
				.ThenByDescending (r => r.TagName, StringComparer.OrdinalIgnoreCase)
				.ToList ();
			System.Version current = ParseVersionLoose (currentVersionText);
			var latestMain = main.FirstOrDefault ();
			var latestSdk = sdk.FirstOrDefault ();
			return new UpdateCheckResult {
				AllReleases = releases.ToList (),
				MainReleases = main,
				SdkReleases = sdk,
				LatestMain = latestMain,
				LatestSdk = latestSdk,
				CurrentVersion = current,
				CurrentVersionText = currentVersionText,
				IsUpdateAvailable = latestMain != null && current != null && latestMain.ParsedVersion > current
			};
		}

		private static System.Version ParseVersionLoose (string text)
		{
			if (string.IsNullOrWhiteSpace (text)) return null;
			System.Version version;
			if (System.Version.TryParse (text.Trim (), out version)) return version;
			var match = System.Text.RegularExpressions.Regex.Match (text, @"\d+(?:\.\d+){1,3}");
			if (match.Success && System.Version.TryParse (match.Value, out version)) return version;
			return null;
		}
		#endregion

		#region Architecture and assets
		/// <summary>Gets the native processor architecture, also when this process is running under WOW64.</summary>
		public static string GetNativeArchitecture ()
		{
			string architecture = NormalizeArchitecture (Environment.GetEnvironmentVariable ("PROCESSOR_ARCHITEW6432"));
			if (!string.IsNullOrEmpty (architecture)) return architecture;
			return NormalizeArchitecture (Environment.GetEnvironmentVariable ("PROCESSOR_ARCHITECTURE"));
		}

		private static string NormalizeArchitecture (string value)
		{
			if (string.IsNullOrWhiteSpace (value)) return null;
			switch (value.Trim ().ToUpperInvariant ())
			{
				case "AMD64":
				case "EM64T":
				case "X64":
					return "x64";
				case "X86":
				case "I386":
				case "I686":
					return "x86";
				case "ARM":
					return "arm";
				case "ARM64":
				case "AARCH64":
					return "arm64";
				case "IA64":
					return "ia64";
				default:
					return null;
			}
		}

		/// <summary>
		/// Returns the installer asset expected for the running native architecture, e.g. sidebar_x64.exe,
		/// or null when the architecture is unknown.
		/// </summary>
		public static string GetExpectedMainAssetName ()
		{
			string architecture = GetNativeArchitecture ();
			if (string.IsNullOrEmpty (architecture)) return null;
			return "sidebar_" + architecture + ".exe";
		}

		public static UpdateAsset FindMainAsset (UpdateReleaseInfo release)
		{
			if (release == null || release.Assets == null) return null;
			string expected = GetExpectedMainAssetName ();
			if (string.IsNullOrEmpty (expected)) return null;
			return release.Assets.FirstOrDefault (a => string.Equals (a.Name, expected, StringComparison.OrdinalIgnoreCase));
		}

		/// <summary>SDK releases distribute a 7z archive whose name normally starts with "sdk".</summary>
		public static UpdateAsset FindSdkAsset (UpdateReleaseInfo release)
		{
			if (release == null || release.Assets == null) return null;
			var archives = release.Assets.Where (a => !string.IsNullOrWhiteSpace (a.Name) &&
				a.Name.EndsWith (".7z", StringComparison.OrdinalIgnoreCase)).ToList ();
			var preferred = archives.FirstOrDefault (a => a.Name.StartsWith ("sdk", StringComparison.OrdinalIgnoreCase));
			if (preferred != null) return preferred;
			return archives.FirstOrDefault ();
		}
		#endregion

		#region Download and verify
		public static string GetUpdateDownloadFolder ()
		{
			string root = Environment.GetFolderPath (Environment.SpecialFolder.LocalApplicationData);
			if (string.IsNullOrEmpty (root)) root = Path.GetTempPath ();
			return Path.Combine (root, "Windows Modern", "Sidebar", "Updates");
		}

		public static string GetDownloadedUpdateRecordPath ()
		{
			return Path.Combine (GetUpdateDownloadFolder (), PendingUpdateRecordFileName);
		}

		/// <summary>Returns the verified installer record written by the background updater, or null when none exists.</summary>
		public static DownloadedUpdateRecord GetDownloadedUpdateRecord ()
		{
			try
			{
				string path = GetDownloadedUpdateRecordPath ();
				if (!File.Exists (path)) return null;
				var record = JsonConvert.DeserializeObject<DownloadedUpdateRecord> (File.ReadAllText (path, Encoding.UTF8));
				if (record == null || string.IsNullOrWhiteSpace (record.Version) || string.IsNullOrWhiteSpace (record.FileName)) return null;
				return record;
			}
			catch { return null; }
		}

		private static void SaveDownloadedUpdateRecord (UpdateCheckResult result, string installerPath, UpdateAsset asset, long length)
		{
			if (result == null || result.LatestMain == null) throw new InvalidOperationException (GetUpdateText ("CONFIG_UPDATE_ERROR_RECORD_VERSION"));
			if (string.IsNullOrWhiteSpace (installerPath) || !File.Exists (installerPath)) throw new FileNotFoundException (GetUpdateText ("CONFIG_UPDATE_ERROR_DOWNLOADED_FILE_MISSING"), installerPath);
			string version = result.LatestMain.ParsedVersion != null ? result.LatestMain.ParsedVersion.ToString () : result.LatestMain.TagName;
			if (string.IsNullOrWhiteSpace (version)) throw new InvalidOperationException (GetUpdateText ("CONFIG_UPDATE_ERROR_RECORD_VERSION"));
			string directory = GetUpdateDownloadFolder ();
			Directory.CreateDirectory (directory);
			var record = new DownloadedUpdateRecord {
				Version = version,
				FileName = Path.GetFileName (installerPath),
				Length = length,
				Digest = asset == null ? null : asset.Digest,
				DownloadedAtUtc = DateTime.UtcNow
			};
			string path = GetDownloadedUpdateRecordPath ();
			string temporary = path + ".tmp";
			File.WriteAllText (temporary, JsonConvert.SerializeObject (record, Formatting.Indented), new UTF8Encoding (false));
			try
			{
				if (File.Exists (path)) File.Delete (path);
				File.Move (temporary, path);
			}
			catch
			{
				TryDeleteFile (temporary);
				throw;
			}
		}

		/// <summary>Removes cached update files before a new download replaces them. Best effort; only the app-owned Updates folder is touched.</summary>
		private static void ClearDownloadedUpdateCache ()
		{
			try
			{
				string directory = GetUpdateDownloadFolder ();
				if (!Directory.Exists (directory)) return;
				string recordPath = Path.GetFullPath (GetDownloadedUpdateRecordPath ());
				foreach (string file in Directory.GetFiles (directory))
				{
					string full = Path.GetFullPath (file);
					if (string.Equals (full, recordPath, StringComparison.OrdinalIgnoreCase)) continue;
					try { File.Delete (file); } catch { }
				}
				try
				{
					if (!File.Exists (recordPath) || Directory.GetFiles (directory).All (f => string.Equals (Path.GetFullPath (f), recordPath, StringComparison.OrdinalIgnoreCase)))
						if (File.Exists (recordPath)) File.Delete (recordPath);
				}
				catch { }
				try { if (Directory.GetFileSystemEntries (directory).Length == 0) Directory.Delete (directory); } catch { }
			}
			catch { }
		}

		/// <summary>
		/// Removes cached update files that are no longer useful. This runs at startup and after update checks: an installer
		/// is kept only when the verified file matches its record, the running version is still older than that record, and
		/// (when a release list is available) the cached version is still the latest offered main release. Corrupt files,
		/// metadata without a usable installer, and packages superseded by a newer release are deleted immediately.
		/// </summary>
		public static bool CleanupDownloadedUpdateCache (string currentVersionText = null, string latestAvailableVersionText = null)
		{
			try
			{
				// Never race an in-progress download by deleting its partial destination file.
				var activeTask = currentUpdateTask;
				if (activeTask.IsActive && activeTask.Kind == UpdateTaskKind.Download) return false;
				string directory = GetUpdateDownloadFolder ();
				if (!Directory.Exists (directory)) return true;
				string recordPath = Path.GetFullPath (GetDownloadedUpdateRecordPath ());
				var record = GetDownloadedUpdateRecord ();
				string currentText = currentVersionText ?? AppVersionHelper.GetMainExeFileVersion ();
				System.Version current = ParseVersionLoose (currentText);
				System.Version recorded = record == null ? null : ParseVersionLoose (record.Version);
				System.Version latestAvailable = string.IsNullOrWhiteSpace (latestAvailableVersionText) ? null : ParseVersionLoose (latestAvailableVersionText);
				string recordedName = record == null ? null : Path.GetFileName (record.FileName ?? string.Empty);
				string recordedPath = string.IsNullOrEmpty (recordedName) ? null : Path.GetFullPath (Path.Combine (directory, recordedName));
				bool cachedFileValid = false;
				if (!string.IsNullOrEmpty (recordedPath) && File.Exists (recordedPath))
				{
					try
					{
						var cachedInfo = new FileInfo (recordedPath);
						cachedFileValid = cachedInfo.Length > 0 && (record == null || record.Length <= 0 || cachedInfo.Length == record.Length);
					}
					catch { cachedFileValid = false; }
				}
				// A verified download for any other release is stale as soon as a check sees a different latest main release.
				bool superseded = latestAvailable != null && recorded != null && recorded != latestAvailable;
				bool keepPending = record != null && current != null && recorded != null && current < recorded && cachedFileValid && !superseded;
				bool failedDeletion = false;
				bool keepRecord = keepPending;
				foreach (string file in Directory.GetFiles (directory))
				{
					string full = Path.GetFullPath (file);
					if (string.Equals (full, recordPath, StringComparison.OrdinalIgnoreCase)) continue;
					if (keepPending && string.Equals (full, recordedPath, StringComparison.OrdinalIgnoreCase)) continue;
					try { File.Delete (file); }
					catch
					{
						failedDeletion = true;
						// Keep the version record if the recorded installer itself is temporarily locked (for example by its installer).
						if (record != null && string.Equals (full, recordedPath, StringComparison.OrdinalIgnoreCase)) keepRecord = true;
					}
				}
				if (!keepRecord)
				{
					try { if (File.Exists (recordPath)) File.Delete (recordPath); }
					catch { failedDeletion = true; }
				}
				try
				{
					if (Directory.GetFileSystemEntries (directory).Length == 0) Directory.Delete (directory);
				}
				catch { }
				return !failedDeletion;
			}
			catch { return false; }
		}

		private static void CleanupDownloadedUpdateCacheAfterCheck (UpdateCheckResult result)
		{
			try
			{
				string current = result == null ? null : result.CurrentVersionText;
				string latest = result == null || result.LatestMain == null ? null : result.LatestMain.DisplayVersion;
				CleanupDownloadedUpdateCache (current, latest);
			}
			catch { }
		}

		public static string DownloadMainUpdate (UpdateReleaseInfo release, Action<UpdateDownloadProgress> progress = null, CancellationToken token = default (CancellationToken))
		{
			if (release == null) throw new ArgumentNullException ("release");
			if (release.Kind != UpdateReleaseKind.Main) throw new UpdateHelperException (GetUpdateText ("CONFIG_UPDATE_ERROR_NOT_MAIN_RELEASE"));
			var asset = FindMainAsset (release);
			if (asset == null)
			{
				string architecture = GetNativeArchitecture () ?? "unknown";
				throw new UnsupportedUpdateArchitectureException (architecture, GetExpectedMainAssetName () ?? ("sidebar_" + architecture + ".exe"), release);
			}
			string destination = PrepareDownloadPath (asset, GetUpdateDownloadFolder ());
			DownloadAsset (asset, destination, progress, token);
			VerifyDownloadedAsset (asset, destination, progress, token);
			return destination;
		}

		private static string PrepareDownloadPath (UpdateAsset asset, string directory)
		{
			if (asset == null) throw new UpdateHelperException (GetUpdateText ("CONFIG_UPDATE_ERROR_INVALID_RELEASE_DATA"));
			if (string.IsNullOrWhiteSpace (asset.BrowserDownloadUrl)) throw new UpdateHelperException (GetUpdateText ("CONFIG_UPDATE_ERROR_INVALID_RELEASE_DATA"));
			string name = Path.GetFileName ((asset.Name ?? string.Empty).Trim ());
			if (string.IsNullOrWhiteSpace (name)) name = "update.bin";
			foreach (char c in Path.GetInvalidFileNameChars ()) name = name.Replace (c, '_');
			if (!Directory.Exists (directory)) Directory.CreateDirectory (directory);
			return Path.Combine (directory, name);
		}

		private static void DownloadAsset (UpdateAsset asset, string destinationPath, Action<UpdateDownloadProgress> progress, CancellationToken token)
		{
			token.ThrowIfCancellationRequested ();
			if (progress != null)
				progress (new UpdateDownloadProgress { Stage = UpdateProgressStage.Downloading, AssetName = asset.Name, TotalBytes = asset.Size, BytesReceived = 0 });
			var totalWatch = Stopwatch.StartNew ();
			var transferWatch = new Stopwatch ();
			long lastSampleBytes = 0;
			double lastSampleSeconds = 0;
			double smoothedSpeed = 0;
			try
			{
				BouncyCastleHttp.DownloadFile (new Uri (asset.BrowserDownloadUrl), destinationPath, token, (received, total) => {
					long knownTotal = total > 0 ? total : asset.Size;
					if (received > 0)
					{
						if (!transferWatch.IsRunning)
						{
							// Start measuring at the first body bytes, excluding DNS/TLS/response-header latency.
							transferWatch.Start ();
							lastSampleBytes = received;
							lastSampleSeconds = 0;
						}
						else
						{
							double nowSeconds = transferWatch.Elapsed.TotalSeconds;
							double elapsedSeconds = nowSeconds - lastSampleSeconds;
							if (elapsedSeconds >= 0.15 && received >= lastSampleBytes)
							{
								double instantSpeed = (received - lastSampleBytes) / elapsedSeconds;
								smoothedSpeed = smoothedSpeed <= 0 ? instantSpeed : smoothedSpeed * 0.65 + instantSpeed * 0.35;
								lastSampleBytes = received;
								lastSampleSeconds = nowSeconds;
							}
						}
					}
					TimeSpan? remaining = null;
					if (smoothedSpeed > 1 && knownTotal > received)
					{
						double seconds = (knownTotal - received) / smoothedSpeed;
						if (seconds >= 0 && seconds < TimeSpan.MaxValue.TotalSeconds - 1) remaining = TimeSpan.FromSeconds (seconds);
					}
					if (progress != null)
						progress (new UpdateDownloadProgress {
							Stage = UpdateProgressStage.Downloading,
							AssetName = asset.Name,
							BytesReceived = received,
							TotalBytes = knownTotal,
							SpeedBytesPerSecond = smoothedSpeed,
							Elapsed = totalWatch.Elapsed,
							EstimatedRemaining = remaining
						});
				});
			}
			catch (OperationCanceledException)
			{
				TryDeleteFile (destinationPath);
				throw;
			}
			catch (Exception ex)
			{
				TryDeleteFile (destinationPath);
				throw new UpdateHelperException (FormatUpdateText ("CONFIG_UPDATE_ERROR_DOWNLOAD_FAILED", GetExceptionMessage (ex)), ex);
			}
			if (token.IsCancellationRequested)
			{
				TryDeleteFile (destinationPath);
				throw new OperationCanceledException (token);
			}
		}

		private static void VerifyDownloadedAsset (UpdateAsset asset, string path, Action<UpdateDownloadProgress> progress, CancellationToken token)
		{
			if (progress != null)
				progress (new UpdateDownloadProgress { Stage = UpdateProgressStage.Verifying, AssetName = asset.Name, TotalBytes = asset.Size, BytesReceived = asset.Size });
			try
			{
				token.ThrowIfCancellationRequested ();
				var info = new FileInfo (path);
				if (!info.Exists || info.Length <= 0) throw new UpdateHelperException (GetUpdateText ("CONFIG_UPDATE_ERROR_INVALID_DOWNLOADED_FILE"));
				if (asset.Size > 0 && info.Length != asset.Size)
					throw new UpdateHelperException (GetUpdateText ("CONFIG_UPDATE_ERROR_INVALID_DOWNLOADED_FILE"));
				if (!string.IsNullOrWhiteSpace (asset.Digest))
				{
					string digest = asset.Digest.Trim ();
					string algorithm = "sha256";
					int colon = digest.IndexOf (':');
					if (colon > 0)
					{
						algorithm = digest.Substring (0, colon).Trim ().ToLowerInvariant ();
						digest = digest.Substring (colon + 1).Trim ();
					}
					HashAlgorithm hasher = null;
					if (algorithm == "sha256") hasher = SHA256.Create ();
					else if (algorithm == "sha512") hasher = SHA512.Create ();
					if (hasher != null)
					{
						using (hasher)
						using (var stream = File.OpenRead (path))
						{
							string actual = ToHex (hasher.ComputeHash (stream));
							token.ThrowIfCancellationRequested ();
							if (!string.Equals (actual, digest, StringComparison.OrdinalIgnoreCase))
								throw new UpdateHelperException (GetUpdateText ("CONFIG_UPDATE_ERROR_INVALID_DOWNLOADED_FILE"));
						}
					}
				}
			}
			catch (OperationCanceledException)
			{
				TryDeleteFile (path);
				throw;
			}
			catch (UpdateHelperException)
			{
				TryDeleteFile (path);
				throw;
			}
			catch (Exception ex)
			{
				TryDeleteFile (path);
				throw new UpdateHelperException (GetUpdateText ("CONFIG_UPDATE_ERROR_INVALID_DOWNLOADED_FILE"), ex);
			}
		}

		private static string ToHex (byte [] bytes)
		{
			var sb = new StringBuilder (bytes.Length * 2);
			foreach (byte b in bytes) sb.Append (b.ToString ("x2", CultureInfo.InvariantCulture));
			return sb.ToString ();
		}

		private static void TryDeleteFile (string path)
		{
			try { if (!string.IsNullOrEmpty (path) && File.Exists (path)) File.Delete (path); } catch { }
		}

		/// <summary>Launches the downloaded installer with the shell. Call only after the user has confirmed.</summary>
		public static void StartInstaller (string installerPath)
		{
			if (string.IsNullOrWhiteSpace (installerPath) || !File.Exists (installerPath))
				throw new UpdateHelperException (GetUpdateText ("CONFIG_UPDATE_ERROR_INSTALLER_NOT_FOUND"));
			Process.Start (new ProcessStartInfo {
				FileName = installerPath,
				WorkingDirectory = Path.GetDirectoryName (installerPath),
				UseShellExecute = true
			});
			OnUpdateInstallStartedForReminders ();
		}

		public static void OpenUrl (string url)
		{
			if (string.IsNullOrWhiteSpace (url)) url = ReleasesPageUrl;
			Process.Start (new ProcessStartInfo { FileName = url, UseShellExecute = true });
		}
		#endregion

		#region Single background update task
		private static readonly object updateTaskLock = new object ();
		private static readonly UpdateTaskState idleUpdateTask = new UpdateTaskState (0, UpdateTaskKind.None, UpdateTaskPhase.Idle, false, null, null, null, 0, 0, null);
		private static UpdateTaskState currentUpdateTask = idleUpdateTask;
		private static long updateTaskSequence;
		private static CancellationTokenSource currentUpdateTaskCancellation;

		/// <summary>Raised when an update check/download starts, reports progress, completes, or fails. May be raised on a worker thread.</summary>
		public static event EventHandler<UpdateTaskChangedEventArgs> UpdateTaskChanged;

		/// <summary>Snapshot of the one and only update task. Never exposes a mutable shared object.</summary>
		public static UpdateTaskState CurrentUpdateTask
		{
			get { lock (updateTaskLock) return currentUpdateTask; }
		}

		public static bool IsUpdateTaskActive
		{
			get { lock (updateTaskLock) return currentUpdateTask.IsActive; }
		}

		private static void RaiseUpdateTaskChanged (UpdateTaskState state)
		{
			var handlers = UpdateTaskChanged;
			if (handlers == null) return;
			foreach (EventHandler<UpdateTaskChangedEventArgs> handler in handlers.GetInvocationList ())
			{
				try { handler (null, new UpdateTaskChangedEventArgs (state)); } catch { }
			}
		}

		/// <summary>
		/// Starts a release check in the background. If any update task is already active this request is discarded.
		/// notifyOnUpdate is used only by the periodic background check.
		/// </summary>
		public static bool TryStartCheck (bool notifyOnUpdate)
		{
			return TryStartCheckInternal (notifyOnUpdate, -1);
		}

		private static bool TryStartCheckInternal (bool notifyOnUpdate, int autoAttemptNumber)
		{
			UpdateTaskState state;
			lock (updateTaskLock)
			{
				if (currentUpdateTask.IsActive) return false;
				long id = ++updateTaskSequence;
				LastCheckResult = null;
				state = new UpdateTaskState (id, UpdateTaskKind.Check, UpdateTaskPhase.Checking, true, null, null, null, 0, 0, null);
				currentUpdateTask = state;
			}
			try
			{
				RaiseUpdateTaskChanged (state);
				Task.Factory.StartNew (() => RunBackgroundCheck (state.TaskId, notifyOnUpdate, autoAttemptNumber), TaskCreationOptions.LongRunning);
				return true;
			}
			catch (Exception ex)
			{
				CompleteUpdateTaskFailure (state.TaskId, UpdateTaskKind.Check, null, ex);
				if (autoAttemptNumber >= 0) OnAutoCheckAttemptFailed (autoAttemptNumber, ex);
				return false;
			}
		}

		private static void RunBackgroundCheck (long taskId, bool notifyOnUpdate, int autoAttemptNumber)
		{
			try
			{
				// Automatic maintenance: remove already-installed/corrupt cache even if this network request is slow or fails.
				if (autoAttemptNumber >= 0) CleanupDownloadedUpdateCache ();
				var result = CheckForUpdates ();
				// A completed check knows both the running version and the latest offered release, so superseded cache is removed now.
				CleanupDownloadedUpdateCacheAfterCheck (result);
				UpdateTaskState completed;
				lock (updateTaskLock)
				{
					if (currentUpdateTask.TaskId != taskId || !currentUpdateTask.IsActive) return;
					completed = new UpdateTaskState (taskId, UpdateTaskKind.Check, UpdateTaskPhase.Idle, false, result, null, null, 0, 0, null);
					currentUpdateTask = completed;
				}
				// Completion of an automatic attempt (success or failure) is recorded by the auto-check scheduler.
				if (autoAttemptNumber >= 0) OnAutoCheckAttemptSucceeded (autoAttemptNumber);
				RaiseUpdateTaskChanged (completed);
				HandleUpdateCheckCompletedForReminders (result, notifyOnUpdate);
			}
			catch (Exception ex)
			{
				// A failed check must not throw away a still-valid newer pending installer, but installed/corrupt leftovers are cleaned.
				CleanupDownloadedUpdateCache ();
				CompleteUpdateTaskFailure (taskId, UpdateTaskKind.Check, null, ex);
				if (autoAttemptNumber >= 0) OnAutoCheckAttemptFailed (autoAttemptNumber, ex);
			}
		}

		/// <summary>
		/// Starts downloading/verifying the latest main release installer in the background.
		/// Returns false without queueing when another update task is active or no newer release is known.
		/// </summary>
		public static bool TryStartDownloadMain ()
		{
			UpdateTaskState state;
			UpdateCheckResult result;
			CancellationTokenSource cancellation = new CancellationTokenSource ();
			lock (updateTaskLock)
			{
				if (currentUpdateTask.IsActive) { cancellation.Dispose (); return false; }
				result = LastCheckResult;
				if (result == null || !result.IsUpdateAvailable || result.LatestMain == null) { cancellation.Dispose (); return false; }
				var asset = FindMainAsset (result.LatestMain);
				if (asset == null) { cancellation.Dispose (); return false; }
				long id = ++updateTaskSequence;
				state = new UpdateTaskState (id, UpdateTaskKind.Download, UpdateTaskPhase.Downloading, true, result, null, asset.Name, 0, asset.Size > 0 ? asset.Size : 0, null);
				currentUpdateTask = state;
				currentUpdateTaskCancellation = cancellation;
			}
			// Suppress reminders first, then invalidate any older cached installer/version record.
			OnUpdateDownloadStartedForReminders ();
			ClearDownloadedUpdateCache ();
			try
			{
				RaiseUpdateTaskChanged (state);
				Task.Factory.StartNew (() => RunBackgroundDownload (state.TaskId, result, cancellation.Token), TaskCreationOptions.LongRunning);
				return true;
			}
			catch (Exception ex)
			{
				CompleteUpdateTaskFailure (state.TaskId, UpdateTaskKind.Download, result, ex);
				OnUpdateDownloadEndedForReminders ();
				return false;
			}
		}

		private static void RunBackgroundDownload (long taskId, UpdateCheckResult result, CancellationToken token)
		{
			UpdateTaskState snapshot = null;
			string installerPath = null;
			try
			{
				Action<UpdateDownloadProgress> progress = p => {
					if (p == null) return;
					UpdateTaskState changed;
					lock (updateTaskLock)
					{
						if (currentUpdateTask.TaskId != taskId || !currentUpdateTask.IsActive) return;
						if (currentUpdateTask.Phase == UpdateTaskPhase.Canceling) return;
						changed = new UpdateTaskState (taskId, UpdateTaskKind.Download,
							p.Stage == UpdateProgressStage.Verifying ? UpdateTaskPhase.Verifying : UpdateTaskPhase.Downloading,
							true, result, null, p.AssetName ?? currentUpdateTask.AssetName, p.BytesReceived, p.TotalBytes, null,
							p.SpeedBytesPerSecond, p.Elapsed, p.EstimatedRemaining);
						currentUpdateTask = changed;
					}
					RaiseUpdateTaskChanged (changed);
				};
				installerPath = DownloadMainUpdate (result.LatestMain, progress, token);
				token.ThrowIfCancellationRequested ();
				long length = 0;
				try { var info = new FileInfo (installerPath); if (info.Exists) length = info.Length; } catch { }
				var asset = FindMainAsset (result.LatestMain);
				// Record which version the verified installer belongs to. Startup cleanup uses this record to remove it
				// after that version (or a newer one) has actually been installed.
				try { SaveDownloadedUpdateRecord (result, installerPath, asset, length); }
				catch (Exception ex)
				{
					TryDeleteFile (installerPath);
					throw new UpdateHelperException (GetUpdateText ("CONFIG_UPDATE_ERROR_RECORD_VERSION"), ex);
				}
				bool canceledAfterSave = false;
				lock (updateTaskLock)
				{
					if (currentUpdateTask.TaskId != taskId || !currentUpdateTask.IsActive) return;
					if (currentUpdateTask.Phase == UpdateTaskPhase.Canceling || token.IsCancellationRequested) canceledAfterSave = true;
					else
					{
						snapshot = new UpdateTaskState (taskId, UpdateTaskKind.Download, UpdateTaskPhase.InstallerReady, false, result, installerPath,
							asset == null ? null : asset.Name, length, length, null);
						currentUpdateTask = snapshot;
						DisposeUpdateTaskCancellationLocked ();
					}
				}
				if (canceledAfterSave) throw new OperationCanceledException (token);
				RaiseUpdateTaskChanged (snapshot);
				// The verified installer is ready: send an install-ready tray notice now and re-arm every 5 minutes.
				OnInstallerReadyForReminders (installerPath, result);
			}
			catch (OperationCanceledException)
			{
				if (!string.IsNullOrEmpty (installerPath)) TryDeleteFile (installerPath);
				ClearDownloadedUpdateCache ();
				CompleteUpdateTaskCanceled (taskId, result);
				OnUpdateDownloadEndedForReminders ();
			}
			catch (Exception ex)
			{
				CompleteUpdateTaskFailure (taskId, UpdateTaskKind.Download, result, ex);
				OnUpdateDownloadEndedForReminders ();
			}
		}

		/// <summary>
		/// Cancels the one active download/verification. While the InstallerReady state is pending, the same UI action
		/// discards the downloaded installer and its version record instead. A canceled task releases the singleton slot.
		/// </summary>
		public static bool TryCancelUpdate ()
		{
			UpdateTaskState next = null;
			CancellationTokenSource cancellation = null;
			bool discardReady = false;
			lock (updateTaskLock)
			{
				var state = currentUpdateTask;
				if (state.Kind != UpdateTaskKind.Download) return false;
				if (state.IsActive)
				{
					if (state.Phase != UpdateTaskPhase.Downloading && state.Phase != UpdateTaskPhase.Verifying) return false;
					if (currentUpdateTaskCancellation == null) return false;
					cancellation = currentUpdateTaskCancellation;
					next = new UpdateTaskState (state.TaskId, UpdateTaskKind.Download, UpdateTaskPhase.Canceling, true,
						state.Result, null, state.AssetName, state.BytesReceived, state.TotalBytes, null,
						state.SpeedBytesPerSecond, state.Elapsed, state.EstimatedRemaining);
					currentUpdateTask = next;
				}
				else if (state.Phase == UpdateTaskPhase.InstallerReady)
				{
					discardReady = true;
					next = new UpdateTaskState (state.TaskId, UpdateTaskKind.Download, UpdateTaskPhase.Canceled, false,
						state.Result, null, null, 0, 0, null);
					currentUpdateTask = next;
				}
				else return false;
			}
			if (cancellation != null)
			{
				try { cancellation.Cancel (); } catch { }
			}
			if (discardReady)
			{
				OnReadyInstallerDiscardedForReminders ();
				ClearDownloadedUpdateCache ();
			}
			RaiseUpdateTaskChanged (next);
			return true;
		}

		private static void DisposeUpdateTaskCancellationLocked ()
		{
			if (currentUpdateTaskCancellation == null) return;
			try { currentUpdateTaskCancellation.Dispose (); } catch { }
			currentUpdateTaskCancellation = null;
		}

		private static void CompleteUpdateTaskCanceled (long taskId, UpdateCheckResult result)
		{
			UpdateTaskState canceled;
			lock (updateTaskLock)
			{
				if (currentUpdateTask.TaskId != taskId || !currentUpdateTask.IsActive) return;
				canceled = new UpdateTaskState (taskId, UpdateTaskKind.Download, UpdateTaskPhase.Canceled, false,
					result ?? currentUpdateTask.Result, null, null, 0, 0, null);
				currentUpdateTask = canceled;
				DisposeUpdateTaskCancellationLocked ();
			}
			RaiseUpdateTaskChanged (canceled);
		}

		private static void CompleteUpdateTaskFailure (long taskId, UpdateTaskKind kind, UpdateCheckResult result, Exception error)
		{
			UpdateTaskState failed;
			lock (updateTaskLock)
			{
				if (currentUpdateTask.TaskId != taskId || !currentUpdateTask.IsActive) return;
				failed = new UpdateTaskState (taskId, kind, UpdateTaskPhase.Failed, false, result ?? currentUpdateTask.Result,
					null, currentUpdateTask.AssetName, currentUpdateTask.BytesReceived, currentUpdateTask.TotalBytes, error);
				currentUpdateTask = failed;
				DisposeUpdateTaskCancellationLocked ();
			}
			RaiseUpdateTaskChanged (failed);
		}

		private static void ShowUpdateNotificationOnUiThread (UpdateCheckResult result)
		{
			var app = Application.Current;
			if (app == null) return;
			try { app.Dispatcher.BeginInvoke (new Action (() => ShowUpdateNotification (result))); } catch { }
		}

		#endregion

		#region Periodic tray reminders
		private const long UpdateAvailableReminderIntervalMs = 30L * 60L * 1000L;
		private const long UpdateReadyReminderIntervalMs = 5L * 60L * 1000L;
		private const long UpdateReminderMaxTimerDueMs = 24L * 60L * 60L * 1000L;

		private enum UpdateReminderKind
		{
			None,
			UpdateAvailable,
			InstallerReady
		}

		private static readonly object updateReminderLock = new object ();
		private static Timer updateReminderTimer;
		private static int updateReminderTickRunning;
		private static UpdateReminderKind updateReminderKind = UpdateReminderKind.None;
		private static DateTime updateReminderNextDueUtc = DateTime.MinValue;
		private static UpdateCheckResult updateReminderAvailableResult;
		private static DateTime updateReminderAvailableDueUtc = DateTime.MinValue;
		private static string updateReminderReadyInstallerPath;
		private static DateTime updateReminderReadyDueUtc = DateTime.MinValue;
		private const int StartupReminderHookRetryMs = 250;
		private const int StartupReminderHookStableMs = 500;
		private const int StartupReminderHookMaxWaitMs = 30000;
		private static bool updateReminderDownloading;
		private static bool updateReminderInstallStarted;
		private static bool updateReminderWaitingForStartupHook;
		private static DateTime updateReminderHookWaitStartedUtc;
		private static DateTime updateReminderHookReadySinceUtc;
		private static string updateAvailableReminderStatePathOverride;

		private sealed class PersistedAvailableUpdate
		{
			public string Version { get; set; }
			public string TagName { get; set; }
			public string Name { get; set; }
			public string HtmlUrl { get; set; }
			public long ReleaseId { get; set; }
			public long FoundUtcTicks { get; set; }
		}

		/// <summary>
		/// Returns the verified cached installer only when both its pending-update record and the actual
		/// non-empty file with the recorded length exist. Used before every install-ready tray reminder.
		/// </summary>
		public static bool TryGetReadyUpdateInstaller (out string installerPath, out DownloadedUpdateRecord record)
		{
			installerPath = null;
			record = null;
			try
			{
				var candidate = GetDownloadedUpdateRecord ();
				if (candidate == null) return false;
				string directory = GetUpdateDownloadFolder ();
				string fileName = Path.GetFileName (candidate.FileName ?? string.Empty);
				if (string.IsNullOrEmpty (fileName)) return false;
				string fullPath = Path.GetFullPath (Path.Combine (directory, fileName));
				if (!IsReadyInstallerFileAvailable (fullPath, candidate)) return false;
				installerPath = fullPath;
				record = candidate;
				return true;
			}
			catch { return false; }
		}

		private static bool IsReadyInstallerFileAvailable (string installerPath, DownloadedUpdateRecord record = null)
		{
			if (string.IsNullOrWhiteSpace (installerPath)) return false;
			try
			{
				var info = new FileInfo (installerPath);
				if (!info.Exists || info.Length <= 0) return false;
				if (record != null && record.Length > 0 && info.Length != record.Length) return false;
				return true;
			}
			catch { return false; }
		}

		private static void ShowReadyUpdateReminderOnUiThread ()
		{
			var app = Application.Current;
			if (app == null) return;
			try { app.Dispatcher.BeginInvoke (new Action (() => ShowReadyUpdateReminder ())); } catch { }
		}

		private static void ShowReadyUpdateReminder ()
		{
			try
			{
				// Reuse the existing downloaded-update wording; the reminder goes through the tray NotifyIcon.
				string title = GetUpdateText ("CONFIG_UPDATE_NOTICE_DOWNLOADED_TITLE");
				string content = GetUpdateText ("CONFIG_UPDATE_NOTICE_CONTENT");
				var app = Application.Current;
				var sidebar = app == null ? null : app.MainWindow as SidebarWindow;
				if (sidebar == null) return;
				sidebar.ShowUpdateAvailableNotification (title, content);
			}
			catch { }
		}

		private static void RecomputeUpdateReminderStateLocked ()
		{
			if (updateReminderInstallStarted)
			{
				updateReminderKind = UpdateReminderKind.None;
				updateReminderNextDueUtc = DateTime.MinValue;
				return;
			}
			if (!string.IsNullOrEmpty (updateReminderReadyInstallerPath))
			{
				if (IsReadyInstallerFileAvailable (updateReminderReadyInstallerPath))
				{
					updateReminderKind = UpdateReminderKind.InstallerReady;
					if (updateReminderReadyDueUtc == DateTime.MinValue)
						updateReminderReadyDueUtc = DateTime.UtcNow.AddMilliseconds (UpdateReadyReminderIntervalMs);
					updateReminderNextDueUtc = updateReminderReadyDueUtc;
					return;
				}
				updateReminderReadyInstallerPath = null;
				updateReminderReadyDueUtc = DateTime.MinValue;
				if (IsAvailableReminderCandidateLocked ())
					updateReminderAvailableDueUtc = DateTime.UtcNow.AddMilliseconds (UpdateAvailableReminderIntervalMs);
			}
			if (!updateReminderDownloading && IsAvailableReminderCandidateLocked ())
			{
				if (updateReminderAvailableDueUtc == DateTime.MinValue)
					updateReminderAvailableDueUtc = DateTime.UtcNow.AddMilliseconds (UpdateAvailableReminderIntervalMs);
				updateReminderKind = UpdateReminderKind.UpdateAvailable;
				updateReminderNextDueUtc = updateReminderAvailableDueUtc;
				return;
			}
			updateReminderKind = UpdateReminderKind.None;
			updateReminderNextDueUtc = DateTime.MinValue;
		}

		private static bool IsAvailableReminderCandidateLocked ()
		{
			var result = updateReminderAvailableResult;
			return result != null && result.IsUpdateAvailable && result.LatestMain != null;
		}

		private static void ScheduleUpdateReminderTimer ()
		{
			try
			{
				lock (updateReminderLock)
				{
					if (updateReminderTimer == null) return;
					RecomputeUpdateReminderStateLocked ();
					if (updateReminderKind == UpdateReminderKind.None || updateReminderNextDueUtc == DateTime.MinValue)
					{
						updateReminderTimer.Change (Timeout.Infinite, Timeout.Infinite);
						return;
					}
					double delay = (updateReminderNextDueUtc - DateTime.UtcNow).TotalMilliseconds;
					long dueMs = (long) Math.Min (UpdateReminderMaxTimerDueMs, Math.Max (0, Math.Ceiling (delay)));
					updateReminderTimer.Change (dueMs, Timeout.Infinite);
				}
			}
			catch { }
		}

		private static bool IsNotifyServerProcessRunning ()
		{
			try
			{
				foreach (Process process in Process.GetProcessesByName ("NotifyServer"))
				{
					try { if (!process.HasExited) return true; }
					finally { process.Dispose (); }
				}
			}
			catch { }
			return false;
		}

		/// <summary>
		/// Shows one periodic tray reminder when its absolute UTC deadline has arrived and advances the
		/// next deadline: 30 minutes while a newer release is known, 5 minutes while a verified cached
		/// installer exists. A missing cached file cancels install-ready reminders immediately.
		/// </summary>
		internal static bool RunUpdateReminderIfDue ()
		{
			UpdateCheckResult availableResult = null;
			bool showReady = false;
			UpdateReminderKind kind;
			lock (updateReminderLock)
			{
				RecomputeUpdateReminderStateLocked ();
				kind = updateReminderKind;
				if (kind == UpdateReminderKind.None) return false;
				DateTime now = DateTime.UtcNow;
				if (now < updateReminderNextDueUtc) return false;
				// A reminder restored from the previous process must go through the Notification Tile hook so its
				// tray icon is rendered. Wait briefly for NotifyServer (started later by the tile) instead of
				// letting the first balloon escape to the native shell before the hook is installed.
				if (updateReminderWaitingForStartupHook && string.IsNullOrEmpty (updateAvailableReminderStatePathOverride))
				{
					bool running = IsNotifyServerProcessRunning ();
					if (running && updateReminderHookReadySinceUtc == DateTime.MinValue) updateReminderHookReadySinceUtc = now;
					if (!running) updateReminderHookReadySinceUtc = DateTime.MinValue;
					bool stable = running && (now - updateReminderHookReadySinceUtc).TotalMilliseconds >= StartupReminderHookStableMs;
					bool graceExpired = (now - updateReminderHookWaitStartedUtc).TotalMilliseconds >= StartupReminderHookMaxWaitMs;
					if (!stable && !graceExpired)
					{
						DateTime retry = now.AddMilliseconds (StartupReminderHookRetryMs);
						if (kind == UpdateReminderKind.InstallerReady) updateReminderReadyDueUtc = retry;
						else updateReminderAvailableDueUtc = retry;
						updateReminderNextDueUtc = retry;
						return false;
					}
					updateReminderWaitingForStartupHook = false;
				}
				if (kind == UpdateReminderKind.InstallerReady)
				{
					if (!IsReadyInstallerFileAvailable (updateReminderReadyInstallerPath))
					{
						RecomputeUpdateReminderStateLocked ();
						return false;
					}
					updateReminderReadyDueUtc = now.AddMilliseconds (UpdateReadyReminderIntervalMs);
					updateReminderNextDueUtc = updateReminderReadyDueUtc;
					showReady = true;
				}
				else
				{
					availableResult = updateReminderAvailableResult;
					if (availableResult == null) return false;
					updateReminderAvailableDueUtc = now.AddMilliseconds (UpdateAvailableReminderIntervalMs);
					updateReminderNextDueUtc = updateReminderAvailableDueUtc;
				}
			}
			if (showReady) ShowReadyUpdateReminderOnUiThread ();
			else ShowUpdateNotificationOnUiThread (availableResult);
			return true;
		}

		private static void UpdateReminderTimerCallback (object state)
		{
			if (Interlocked.Exchange (ref updateReminderTickRunning, 1) != 0) return;
			try { RunUpdateReminderIfDue (); }
			catch { }
			finally
			{
				Interlocked.Exchange (ref updateReminderTickRunning, 0);
				ScheduleUpdateReminderTimer ();
			}
		}

		private static void RestoreReadyUpdateTask (string installerPath)
		{
			try
			{
				UpdateTaskState restored = null;
				long length = 0;
				var info = new FileInfo (installerPath);
				if (info.Exists) length = info.Length;
				lock (updateTaskLock)
				{
					if (currentUpdateTask.IsActive || currentUpdateTask.Kind != UpdateTaskKind.None) return;
					long id = ++updateTaskSequence;
					restored = new UpdateTaskState (id, UpdateTaskKind.Download, UpdateTaskPhase.InstallerReady, false,
						null, installerPath, Path.GetFileName (installerPath), length, length, null);
					currentUpdateTask = restored;
				}
				RaiseUpdateTaskChanged (restored);
			}
			catch { }
		}

		private static string GetAvailableUpdateReminderStatePath ()
		{
			if (!string.IsNullOrEmpty (updateAvailableReminderStatePathOverride)) return updateAvailableReminderStatePathOverride;
			return Path.Combine (App.CurrentUserFolder.FolderPath, "update-available.state");
		}

		/// <summary>Removes the persisted positive finding after a successful check confirms no newer version is offered.</summary>
		private static void ClearPersistedAvailableUpdate ()
		{
			try
			{
				string path = GetAvailableUpdateReminderStatePath ();
				if (File.Exists (path)) File.Delete (path);
			}
			catch { }
		}

		/// <summary>
		/// Remembers a successfully discovered newer main release so the next process start can announce it
		/// without waiting for (or forcing) another network check. Failures never call this method.
		/// </summary>
		private static void SavePersistedAvailableUpdate (UpdateCheckResult result)
		{
			try
			{
				if (result == null || !result.IsUpdateAvailable || result.LatestMain == null) return;
				var release = result.LatestMain;
				var parsed = release.ParsedVersion ?? ParseVersionLoose (release.DisplayVersion);
				if (parsed == null) return;
				var record = new PersistedAvailableUpdate {
					Version = parsed.ToString (),
					TagName = release.TagName,
					Name = release.Name,
					HtmlUrl = release.HtmlUrl,
					ReleaseId = release.Id,
					FoundUtcTicks = DateTime.UtcNow.Ticks
				};
				string path = GetAvailableUpdateReminderStatePath ();
				string directory = Path.GetDirectoryName (path);
				if (!string.IsNullOrEmpty (directory) && !Directory.Exists (directory)) Directory.CreateDirectory (directory);
				string temp = path + ".tmp";
				File.WriteAllText (temp, JsonConvert.SerializeObject (record, Formatting.None));
				if (File.Exists (path)) File.Delete (path);
				File.Move (temp, path);
			}
			catch { }
		}

		/// <summary>Loads the last successfully discovered offer, rejecting it when the installed version has caught up.</summary>
		private static UpdateCheckResult TryLoadPersistedAvailableUpdate ()
		{
			try
			{
				string path = GetAvailableUpdateReminderStatePath ();
				if (!File.Exists (path)) return null;
				var record = JsonConvert.DeserializeObject <PersistedAvailableUpdate> (File.ReadAllText (path));
				if (record == null || string.IsNullOrWhiteSpace (record.Version)) return null;
				var offered = ParseVersionLoose (record.Version);
				if (offered == null) return null;
				string currentText = AppVersionHelper.GetMainExeFileVersion ();
				var current = ParseVersionLoose (currentText);
				if (current != null && offered <= current)
				{
					ClearPersistedAvailableUpdate ();
					return null;
				}
				return new UpdateCheckResult {
					IsUpdateAvailable = true,
					CurrentVersion = current,
					CurrentVersionText = currentText,
					LatestMain = new UpdateReleaseInfo {
						Id = record.ReleaseId,
						Kind = UpdateReleaseKind.Main,
						TagName = record.TagName ?? record.Version,
						Name = record.Name ?? record.TagName ?? record.Version,
						HtmlUrl = record.HtmlUrl,
						ParsedVersion = offered
					}
				};
			}
			catch { return null; }
		}

		/// <summary>
		/// Starts the process-lifetime reminder timer and restores state from disk. The last successfully found
		/// newer release is announced immediately and then every 30 minutes; an already verified installer
		/// takes priority, is announced immediately, and repeats every 5 minutes.
		/// </summary>
		public static void BeginUpdateReminders ()
		{
			string restoredPath = null;
			bool restoredAvailable = false;
			lock (updateReminderLock)
			{
				if (updateReminderInstallStarted) return;
				if (updateReminderTimer == null)
				{
					updateReminderTimer = new Timer (UpdateReminderTimerCallback, null, Timeout.Infinite, Timeout.Infinite);
					var persistedAvailable = TryLoadPersistedAvailableUpdate ();
					if (persistedAvailable != null)
					{
						updateReminderAvailableResult = persistedAvailable;
						updateReminderAvailableDueUtc = DateTime.UtcNow;
						restoredAvailable = true;
					}
					string cachedPath;
					DownloadedUpdateRecord cachedRecord;
					if (TryGetReadyUpdateInstaller (out cachedPath, out cachedRecord))
					{
						updateReminderReadyInstallerPath = cachedPath;
						updateReminderReadyDueUtc = DateTime.UtcNow;
						updateReminderDownloading = false;
						restoredPath = cachedPath;
					}
					if (restoredPath != null || restoredAvailable)
					{
						updateReminderWaitingForStartupHook = true;
						updateReminderHookWaitStartedUtc = DateTime.UtcNow;
						updateReminderHookReadySinceUtc = DateTime.MinValue;
						RecomputeUpdateReminderStateLocked ();
					}
				}
			}
			if (restoredPath != null)
			{
				RestoreReadyUpdateTask (restoredPath);
				RunUpdateReminderIfDue ();
			}
			else if (restoredAvailable)
			{
				RunUpdateReminderIfDue ();
			}
			ScheduleUpdateReminderTimer ();
		}

		private static bool IsSameAvailableOffer (UpdateCheckResult previous, UpdateCheckResult current)
		{
			if (previous == null || current == null || previous.LatestMain == null || current.LatestMain == null) return false;
			if (previous.LatestMain.ParsedVersion != null && current.LatestMain.ParsedVersion != null)
				return previous.LatestMain.ParsedVersion == current.LatestMain.ParsedVersion;
			return string.Equals (previous.LatestMain.DisplayVersion, current.LatestMain.DisplayVersion, StringComparison.OrdinalIgnoreCase);
		}

		private static void HandleUpdateCheckCompletedForReminders (UpdateCheckResult result, bool notifyOnUpdate)
		{
			if (result == null) return;
			bool notifyAvailable = false;
			lock (updateReminderLock)
			{
				if (updateReminderInstallStarted) return;
				RecomputeUpdateReminderStateLocked ();
				if (result.IsUpdateAvailable && result.LatestMain != null)
				{
					bool readyActive = updateReminderKind == UpdateReminderKind.InstallerReady;
					bool alreadyAvailable = updateReminderKind == UpdateReminderKind.UpdateAvailable && updateReminderAvailableDueUtc != DateTime.MinValue;
					bool firstDiscovery = !alreadyAvailable || !IsSameAvailableOffer (updateReminderAvailableResult, result);
					updateReminderAvailableResult = result;
					updateReminderWaitingForStartupHook = false;
					SavePersistedAvailableUpdate (result);
					if (!readyActive && !updateReminderDownloading)
					{
						if (firstDiscovery)
							updateReminderAvailableDueUtc = DateTime.UtcNow.AddMilliseconds (UpdateAvailableReminderIntervalMs);
						RecomputeUpdateReminderStateLocked ();
						// Automatic success at the initial discovery keeps the existing immediate balloon.
						// Rechecking an already-known same version does not disturb the 30-minute cadence.
						notifyAvailable = notifyOnUpdate && firstDiscovery && updateReminderKind == UpdateReminderKind.UpdateAvailable;
					}
					else
					{
						RecomputeUpdateReminderStateLocked ();
					}
				}
				else
				{
					updateReminderAvailableResult = null;
					updateReminderAvailableDueUtc = DateTime.MinValue;
					updateReminderWaitingForStartupHook = false;
					ClearPersistedAvailableUpdate ();
					RecomputeUpdateReminderStateLocked ();
				}
			}
			ScheduleUpdateReminderTimer ();
			if (notifyAvailable) ShowUpdateNotificationOnUiThread (result);
		}

		private static void OnUpdateDownloadStartedForReminders ()
		{
			lock (updateReminderLock)
			{
				if (updateReminderInstallStarted) return;
				updateReminderDownloading = true;
				updateReminderWaitingForStartupHook = false;
				updateReminderReadyInstallerPath = null;
				updateReminderReadyDueUtc = DateTime.MinValue;
				RecomputeUpdateReminderStateLocked ();
			}
			ScheduleUpdateReminderTimer ();
		}

		private static void OnUpdateDownloadEndedForReminders ()
		{
			lock (updateReminderLock)
			{
				if (updateReminderInstallStarted) return;
				updateReminderDownloading = false;
				if (!IsReadyInstallerFileAvailable (updateReminderReadyInstallerPath))
				{
					updateReminderReadyInstallerPath = null;
					updateReminderReadyDueUtc = DateTime.MinValue;
				}
				if (updateReminderReadyInstallerPath == null && IsAvailableReminderCandidateLocked ())
					updateReminderAvailableDueUtc = DateTime.UtcNow.AddMilliseconds (UpdateAvailableReminderIntervalMs);
				RecomputeUpdateReminderStateLocked ();
			}
			ScheduleUpdateReminderTimer ();
		}

		private static void OnReadyInstallerDiscardedForReminders ()
		{
			lock (updateReminderLock)
			{
				if (updateReminderInstallStarted) return;
				updateReminderDownloading = false;
				updateReminderReadyInstallerPath = null;
				updateReminderReadyDueUtc = DateTime.MinValue;
				if (IsAvailableReminderCandidateLocked ())
					updateReminderAvailableDueUtc = DateTime.UtcNow.AddMilliseconds (UpdateAvailableReminderIntervalMs);
				RecomputeUpdateReminderStateLocked ();
			}
			ScheduleUpdateReminderTimer ();
		}

		private static void OnInstallerReadyForReminders (string installerPath, UpdateCheckResult result)
		{
			bool showReady = false;
			lock (updateReminderLock)
			{
				if (updateReminderInstallStarted) return;
				updateReminderDownloading = false;
				if (result != null) updateReminderAvailableResult = result;
				updateReminderReadyInstallerPath = installerPath;
				updateReminderReadyDueUtc = DateTime.UtcNow.AddMilliseconds (UpdateReadyReminderIntervalMs);
				RecomputeUpdateReminderStateLocked ();
				showReady = updateReminderKind == UpdateReminderKind.InstallerReady;
			}
			ScheduleUpdateReminderTimer ();
			if (showReady) ShowReadyUpdateReminderOnUiThread ();
		}

		private static void OnUpdateInstallStartedForReminders ()
		{
			lock (updateReminderLock)
			{
				updateReminderInstallStarted = true;
				updateReminderWaitingForStartupHook = false;
				updateReminderDownloading = false;
				updateReminderAvailableResult = null;
				updateReminderAvailableDueUtc = DateTime.MinValue;
				updateReminderReadyInstallerPath = null;
				updateReminderReadyDueUtc = DateTime.MinValue;
				updateReminderKind = UpdateReminderKind.None;
				updateReminderNextDueUtc = DateTime.MinValue;
			}
			ScheduleUpdateReminderTimer ();
		}
		#endregion

		#region Automatic checking
		// Six automatic attempts in one failure streak: the initial check plus at most five retries.
		private const int AutoCheckMaxAttempts = 6;
		private const int AutoCheckMaxRetries = AutoCheckMaxAttempts - 1;
		private const int AutoCheckStartupMinMs = 30000;
		private const int AutoCheckStartupMaxMs = 60000;
		private const long AutoCheckMaxTimerDueMs = 24L * 60 * 60 * 1000;
		private const long AutoCheckDisabledRecheckMs = 30000;
		private const long AutoCheckMinimumFailureCooldownMs = 24L * 60 * 60 * 1000;
		// Each retry draws an independent random millisecond delay from its window. The lower bound of later retries
		// is additionally clamped above the previous actual delay, so successive waits are strictly increasing.
		private static readonly int [] [] AutoCheckRetryDelayWindowsMs = new int [] [] {
			new int [] { 300000, 360000 },   // retry 1: 5-6 minutes
			new int [] { 300000, 480000 },   // retry 2: 5-8 minutes
			new int [] { 300000, 660000 },   // retry 3: 5-11 minutes
			new int [] { 300000, 900000 },   // retry 4: 5-15 minutes
			new int [] { 300000, 1200000 }   // retry 5: 5-20 minutes
		};
		private static readonly Random autoCheckRandom = new Random ();

		private sealed class AutoCheckStateRecord
		{
			public long LastAttemptUtcTicks { get; set; }
			public string LastResult { get; set; }
			public int ConsecutiveFailures { get; set; }
			public long NextRetryUtcTicks { get; set; }
			public long LastRetryDelayMs { get; set; }
			public string LastError { get; set; }
		}

		private static string GetAutoCheckMarkerPath ()
		{
			return Path.Combine (App.CurrentUserFolder.FolderPath, "update-check.state");
		}

		private static bool TryTicksToUtc (long ticks, out DateTime utc)
		{
			utc = DateTime.MinValue;
			if (ticks <= 0) return false;
			try { utc = new DateTime (ticks, DateTimeKind.Utc); return true; }
			catch { return false; }
		}

		private static AutoCheckStateRecord ReadAutoCheckStateRecord ()
		{
			try
			{
				string marker = GetAutoCheckMarkerPath ();
				if (!File.Exists (marker)) return null;
				string text = File.ReadAllText (marker).Trim ();
				if (text.StartsWith ("{"))
					return JsonConvert.DeserializeObject<AutoCheckStateRecord> (text);
				// Backward compatibility: older versions stored only the UTC ticks of the last accepted automatic check.
				long legacyTicks;
				if (long.TryParse (text, NumberStyles.Integer, CultureInfo.InvariantCulture, out legacyTicks))
					return new AutoCheckStateRecord { LastAttemptUtcTicks = legacyTicks, LastResult = "success", LastError = null };
				return null;
			}
			catch { return null; }
		}

		/// <summary>Persists the outcome of the most recent completed automatic check. Caller holds autoCheckTimerLock.</summary>
		private static void SaveAutoCheckStateLocked ()
		{
			try
			{
				string marker = GetAutoCheckMarkerPath ();
				string directory = Path.GetDirectoryName (marker);
				if (!string.IsNullOrEmpty (directory) && !Directory.Exists (directory)) Directory.CreateDirectory (directory);
				var record = new AutoCheckStateRecord {
					LastAttemptUtcTicks = autoCheckLastAttemptUtcTicks,
					LastResult = autoCheckLastResult,
					ConsecutiveFailures = autoCheckFailureCount,
					NextRetryUtcTicks = autoCheckFailureCount > 0 && autoCheckFailureCount < AutoCheckMaxAttempts ? autoCheckRetryDueUtc.Ticks : 0,
					LastRetryDelayMs = autoCheckLastRetryDelayMs,
					LastError = autoCheckLastError
				};
				string json = JsonConvert.SerializeObject (record, Formatting.None);
				string temp = marker + ".tmp";
				File.WriteAllText (temp, json);
				if (File.Exists (marker)) File.Delete (marker);
				File.Move (temp, marker);
			}
			catch { }
		}

		/// <summary>
		/// Restores the last recorded result. A failed streak resumes its pending retry after restart; an exhausted streak
		/// keeps its failure timestamp so the longer cooldown is still honored. Legacy tick-only markers count as success.
		/// </summary>
		private static void EnsureAutoCheckStateLoadedLocked ()
		{
			if (autoCheckStateLoaded) return;
			autoCheckStateLoaded = true;
			AutoCheckStateRecord record = ReadAutoCheckStateRecord ();
			if (record == null) return;
			DateTime last;
			if (!TryTicksToUtc (record.LastAttemptUtcTicks, out last)) return;
			autoCheckLastAttemptUtcTicks = last.Ticks;
			if (string.Equals (record.LastResult, "failed", StringComparison.OrdinalIgnoreCase))
			{
				int failures = Math.Max (1, Math.Min (AutoCheckMaxAttempts, record.ConsecutiveFailures));
				autoCheckLastResult = "failed";
				autoCheckLastError = record.LastError ?? string.Empty;
				autoCheckFailureCount = failures;
				autoCheckLastRetryDelayMs = Math.Max (0, record.LastRetryDelayMs);
				if (failures < AutoCheckMaxAttempts)
				{
					DateTime retryDue;
					if (TryTicksToUtc (record.NextRetryUtcTicks, out retryDue) && retryDue >= last)
						autoCheckRetryDueUtc = retryDue;
					else
					{
						// Malformed pending-retry data: do not hammer the network; use the minimum exhausted-streak cooldown.
						autoCheckFailureCount = AutoCheckMaxAttempts;
						autoCheckRetryDueUtc = DateTime.MinValue;
					}
				}
			}
			else
			{
				autoCheckLastResult = "success";
				autoCheckLastError = null;
			}
		}

		private static bool IsAutoCheckConfigured (out ulong intervalMs)
		{
			intervalMs = 0;
			try
			{
				if (!App.CurrentUserConfig.AutoCheckUpdate) return false;
				intervalMs = App.CurrentUserConfig.UpdateCheckInterval;
				return intervalMs != 0;
			}
			catch { return false; }
		}

		/// <summary>Cooldown after all six attempts failed: 3/4 of the configured check interval, never less than one day.</summary>
		internal static long GetAutoCheckFailureCooldownMs (ulong updateIntervalMs)
		{
			double quarter = (double) updateIntervalMs * 0.75;
			if (double.IsNaN (quarter) || quarter < (double) AutoCheckMinimumFailureCooldownMs) return AutoCheckMinimumFailureCooldownMs;
			if (quarter >= 9.0e15) return long.MaxValue;
			return (long) Math.Ceiling (quarter);
		}

		private static bool TryGetNextAutoCheckDueUtcLocked (out DateTime dueUtc)
		{
			dueUtc = DateTime.MinValue;
			ulong intervalMs;
			if (!IsAutoCheckConfigured (out intervalMs)) return false;
			if (autoCheckLastAttemptUtcTicks <= 0 || autoCheckLastResult == "none") return true;
			DateTime lastAttempt;
			if (!TryTicksToUtc (autoCheckLastAttemptUtcTicks, out lastAttempt)) return true;
			// Preserve the previous clock-rollback behavior: a success timestamp in the future makes the normal check due again.
			if (autoCheckFailureCount == 0 && DateTime.UtcNow < lastAttempt) return true;
			try
			{
				if (autoCheckFailureCount >= AutoCheckMaxAttempts)
				{
					double cooldown = (double) GetAutoCheckFailureCooldownMs (intervalMs);
					dueUtc = lastAttempt.AddMilliseconds (cooldown);
					return true;
				}
				if (autoCheckFailureCount > 0 && autoCheckRetryDueUtc != DateTime.MinValue)
				{
					dueUtc = autoCheckRetryDueUtc;
					return true;
				}
				dueUtc = lastAttempt.AddMilliseconds ((double) intervalMs);
				return true;
			}
			catch { dueUtc = DateTime.MaxValue; return true; }
		}

		public static bool IsAutoCheckDue ()
		{
			try
			{
				lock (autoCheckTimerLock)
				{
					EnsureAutoCheckStateLoadedLocked ();
					DateTime now = DateTime.UtcNow;
					if (now < autoCheckStartupAtUtc) return false;
					DateTime due;
					if (!TryGetNextAutoCheckDueUtcLocked (out due)) return false;
					return now >= due;
				}
			}
			catch { return false; }
		}

		private static readonly object autoCheckTimerLock = new object ();
		private static Timer autoCheckTimer;
		private static int autoCheckTickRunning;
		private static DateTime autoCheckStartupAtUtc = DateTime.MinValue;
		private static bool autoCheckStateLoaded;
		private static long autoCheckLastAttemptUtcTicks;
		private static string autoCheckLastResult = "none";
		private static string autoCheckLastError;
		private static int autoCheckFailureCount;
		private static DateTime autoCheckRetryDueUtc = DateTime.MinValue;
		private static long autoCheckLastRetryDelayMs;
		private static bool autoCheckAttemptInFlight;
		private static int autoCheckInFlightAttemptNumber = -1;

		private static int NextAutoCheckRandomMs (int minInclusive, int maxInclusive)
		{
			lock (autoCheckRandom) return autoCheckRandom.Next (minInclusive, maxInclusive + 1);
		}

		internal static TimeSpan PickAutoCheckStartupDelay ()
		{
			return TimeSpan.FromMilliseconds (NextAutoCheckRandomMs (AutoCheckStartupMinMs, AutoCheckStartupMaxMs));
		}

		/// <summary>Picks the randomized wait before the given 1-based retry. Result has millisecond precision and is strictly greater than the previous retry wait.</summary>
		internal static TimeSpan PickAutoCheckRetryDelay (int retryNumber, TimeSpan previousRetryDelay)
		{
			if (retryNumber < 1 || retryNumber > AutoCheckMaxRetries) throw new ArgumentOutOfRangeException ("retryNumber");
			int [] window = AutoCheckRetryDelayWindowsMs [retryNumber - 1];
			long minMs = window [0];
			long previousMs = (long) Math.Floor (previousRetryDelay.TotalMilliseconds);
			if (previousRetryDelay > TimeSpan.Zero && previousMs + 1 > minMs) minMs = previousMs + 1;
			// The previous delay is always below its own window's upper bound, which is below this window's upper bound.
			if (minMs > window [1]) minMs = window [1];
			return TimeSpan.FromMilliseconds (NextAutoCheckRandomMs ((int) minMs, window [1]));
		}

		private static void ResetAutoCheckRetryStateLocked ()
		{
			autoCheckRetryDueUtc = DateTime.MinValue;
			autoCheckFailureCount = 0;
			autoCheckLastRetryDelayMs = 0;
		}

		/// <summary>
		/// Executes one automatic attempt when its scheduled UTC time has arrived. The first check cannot run until the
		/// randomized startup settling window (30-60 s) has elapsed. A failed attempt records its outcome and schedules
		/// the next randomized retry; after six failures the next check waits max(1 day, 3/4 of the configured interval).
		/// If another update task occupies the singleton slot, this tick is discarded without consuming an attempt.
		/// </summary>
		public static bool RunAutoCheckIfDue ()
		{
			try
			{
				int attemptNumber;
				lock (autoCheckTimerLock)
				{
					EnsureAutoCheckStateLoadedLocked ();
					DateTime now = DateTime.UtcNow;
					if (now < autoCheckStartupAtUtc) return false;
					if (autoCheckAttemptInFlight) return false;
					DateTime due;
					if (!TryGetNextAutoCheckDueUtcLocked (out due)) return false;
					if (now < due) return false;
					bool pendingRetry = autoCheckFailureCount > 0 && autoCheckFailureCount < AutoCheckMaxAttempts && autoCheckRetryDueUtc != DateTime.MinValue;
					attemptNumber = pendingRetry ? autoCheckFailureCount : 0;
					autoCheckAttemptInFlight = true;
					autoCheckInFlightAttemptNumber = attemptNumber;
					if (attemptNumber == 0) autoCheckLastRetryDelayMs = 0;
				}
				if (!TryStartCheckInternal (true, attemptNumber))
				{
					lock (autoCheckTimerLock)
					{
						if (autoCheckAttemptInFlight && autoCheckInFlightAttemptNumber == attemptNumber) autoCheckAttemptInFlight = false;
					}
					ScheduleAutoCheckTimer ();
					return false;
				}
				return true;
			}
			catch { return false; }
		}

		private static void OnAutoCheckAttemptSucceeded (int autoAttemptNumber)
		{
			lock (autoCheckTimerLock)
			{
				if (autoCheckAttemptInFlight && autoCheckInFlightAttemptNumber == autoAttemptNumber) autoCheckAttemptInFlight = false;
				autoCheckLastAttemptUtcTicks = DateTime.UtcNow.Ticks;
				autoCheckLastResult = "success";
				autoCheckLastError = null;
				ResetAutoCheckRetryStateLocked ();
				SaveAutoCheckStateLocked ();
			}
			ScheduleAutoCheckTimer ();
		}

		private static void OnAutoCheckAttemptFailed (int autoAttemptNumber, Exception error)
		{
			lock (autoCheckTimerLock)
			{
				if (autoCheckAttemptInFlight && autoCheckInFlightAttemptNumber == autoAttemptNumber) autoCheckAttemptInFlight = false;
				DateTime now = DateTime.UtcNow;
				int failures = Math.Max (1, Math.Min (AutoCheckMaxAttempts, autoAttemptNumber + 1));
				autoCheckLastAttemptUtcTicks = now.Ticks;
				autoCheckLastResult = "failed";
				autoCheckFailureCount = failures;
				string errorText = error == null ? string.Empty : (error.Message ?? string.Empty);
				if (errorText.Length > 500) errorText = errorText.Substring (0, 500);
				autoCheckLastError = errorText;
				if (failures < AutoCheckMaxAttempts)
				{
					// After failure #1 next is retry 1 (5-6 min), after #2 retry 2 (5-8 min), ... after #5 retry 5 (5-20 min).
					TimeSpan delay = PickAutoCheckRetryDelay (failures, TimeSpan.FromMilliseconds (autoCheckLastRetryDelayMs));
					autoCheckLastRetryDelayMs = (long) delay.TotalMilliseconds;
					autoCheckRetryDueUtc = now + delay;
				}
				else
				{
					// Six failures exhausted: the regular-again check is derived dynamically from this failure timestamp.
					autoCheckRetryDueUtc = DateTime.MinValue;
				}
				SaveAutoCheckStateLocked ();
			}
			ScheduleAutoCheckTimer ();
		}

		private static long ComputeAutoCheckTimerDueMsLocked (DateTime now)
		{
			if (now < autoCheckStartupAtUtc)
			{
				double startupMs = (autoCheckStartupAtUtc - now).TotalMilliseconds;
				return (long) Math.Min (AutoCheckMaxTimerDueMs, Math.Max (0, Math.Ceiling (startupMs)));
			}
			DateTime due;
			if (!TryGetNextAutoCheckDueUtcLocked (out due)) return AutoCheckDisabledRecheckMs;
			if (autoCheckAttemptInFlight) return AutoCheckDisabledRecheckMs;
			if (due == DateTime.MinValue) return 0;
			double delayMs = (due - now).TotalMilliseconds;
			return (long) Math.Min (AutoCheckMaxTimerDueMs, Math.Max (0, Math.Ceiling (delayMs)));
		}

		private static void ScheduleAutoCheckTimer ()
		{
			try
			{
				lock (autoCheckTimerLock)
				{
					if (autoCheckTimer == null) return;
					long dueMs = ComputeAutoCheckTimerDueMsLocked (DateTime.UtcNow);
					autoCheckTimer.Change (dueMs, Timeout.Infinite);
				}
			}
			catch { }
		}

		private static void AutoCheckTimerCallback (object state)
		{
			if (Interlocked.Exchange (ref autoCheckTickRunning, 1) != 0) return;
			try { RunAutoCheckIfDue (); }
			catch { }
			finally
			{
				Interlocked.Exchange (ref autoCheckTickRunning, 0);
				ScheduleAutoCheckTimer ();
			}
		}

		/// <summary>Lets settings changes immediately re-arm or pause the one-shot scheduler.</summary>
		public static void RefreshAutoCheckSchedule ()
		{
			ScheduleAutoCheckTimer ();
		}

		/// <summary>
		/// Installs the process-lifetime automatic update scheduler. Its first attempt is armed for a random 30-60 seconds
		/// after Sidebar start so the UI is ready before a notification can appear. Retry and periodic deadlines are absolute
		/// UTC times on a one-shot timer, preserving exact randomized waits across sleep/resume and long uptime.
		/// </summary>
		public static void BeginAutoCheck ()
		{
			try
			{
				lock (autoCheckTimerLock)
				{
					EnsureAutoCheckStateLoadedLocked ();
					if (autoCheckTimer == null)
					{
						DateTime now = DateTime.UtcNow;
						autoCheckStartupAtUtc = now + PickAutoCheckStartupDelay ();
						autoCheckAttemptInFlight = false;
						autoCheckInFlightAttemptNumber = -1;
						autoCheckTimer = new Timer (AutoCheckTimerCallback, null, Timeout.Infinite, Timeout.Infinite);
						long dueMs = ComputeAutoCheckTimerDueMsLocked (now);
						autoCheckTimer.Change (dueMs, Timeout.Infinite);
					}
				}
			}
			catch { }
		}


		private static void ShowUpdateNotification (UpdateCheckResult result)
		{
			try
			{
				if (result == null || result.LatestMain == null) return;
				var app = Application.Current;
				var sidebar = app == null ? null : app.MainWindow as SidebarWindow;
				if (sidebar == null) return;
				string title = GetUpdateText ("CONFIG_UPDATE_NOTICE_TITLE");
				string format = GetUpdateText ("CONFIG_UPDATE_NOTICE_AVAILABLE_CONTENT");
				string content;
				try { content = string.Format (format, result.LatestMain.DisplayVersion, result.CurrentVersionText ?? string.Empty); }
				catch { content = format; }
				// Use SidebarWindow's own tray NotifyIcon directly instead of the custom Notification window.
				sidebar.ShowUpdateAvailableNotification (title, content);
			}
			catch { }
		}
		#endregion

		private static string ReadString (JToken token)
		{
			if (token == null || token.Type == JTokenType.Null) return string.Empty;
			return token.ToString ();
		}

		private static long ReadLong (JToken token)
		{
			if (token == null || token.Type == JTokenType.Null) return 0;
			long value;
			if (token.Type == JTokenType.Integer)
			{
				try { return token.Value<long> (); } catch { }
			}
			long.TryParse (token.ToString (), NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
			return value;
		}

		private static bool ReadBool (JToken token)
		{
			if (token == null || token.Type == JTokenType.Null) return false;
			try { return token.Value<bool> (); } catch { return false; }
		}

		private static DateTime ReadDate (JToken token)
		{
			if (token == null || token.Type == JTokenType.Null) return DateTime.MinValue;
			DateTime value;
			if (DateTime.TryParse (token.ToString (), CultureInfo.InvariantCulture,
				DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out value))
				return value;
			return DateTime.MinValue;
		}

		internal static string GetUpdateText (string key)
		{
			try { return App.ProgramFolder.StringResources.SuitableResource (key, key); }
			catch { return key; }
		}

		private static string FormatUpdateText (string key, params object [] args)
		{
			string format = GetUpdateText (key);
			try { return string.Format (format, args); }
			catch { return format; }
		}

		private static string GetExceptionMessage (Exception ex)
		{
			var messages = new List<string> ();
			var current = ex;
			while (current != null && messages.Count < 4)
			{
				if (!string.IsNullOrWhiteSpace (current.Message) && !messages.Contains (current.Message)) messages.Add (current.Message);
				current = current.InnerException;
			}
			return string.Join (" ", messages.ToArray ());
		}
	}
}

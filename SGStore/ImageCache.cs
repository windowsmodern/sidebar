using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Sidebar
{
	/// <summary>
	/// 商店图片缓存。GitHub Pages 不适合高频请求，所以：
	/// 1. 列表缓存由 WebAPI 负责（3 天）；
	/// 2. 图片首次下载后写入本地缓存，之后直接使用本地文件；
	/// 3. 并发下载限制为 3 个，避免一次打开商店就并发打满。
	/// </summary>
	internal static class ImageCache
	{
		private const int MaxConcurrentDownloads = 3;
		// 与 WebAPI 的 list.json 缓存共用同一个时长，避免图片比列表缓存更久。
		private static readonly TimeSpan MaxAge = WebAPI.ListCacheMaxAge;
		private static readonly SemaphoreSlim DownloadGate = new SemaphoreSlim (MaxConcurrentDownloads);
		private static readonly object SyncRoot = new object ();
		private static readonly Dictionary<string, Task<Uri>> Pending =
			new Dictionary<string, Task<Uri>> (StringComparer.OrdinalIgnoreCase);

		private static string CacheDirectory
		{
			get
			{
				string dir = Path.Combine (App.AppData.FolderPath, "Temp\\Store\\Images");
				try { Directory.CreateDirectory (dir); } catch { }
				return dir;
			}
		}

		public static Uri TryGetCached (Uri remote)
		{
			if (remote == null) return null;
			if (!IsRemote (remote)) return remote;

			string path = GetCachePath (remote);
			try
			{
				if (File.Exists (path) && DateTime.UtcNow - File.GetLastWriteTimeUtc (path) < MaxAge)
					return new Uri (path, UriKind.Absolute);
			}
			catch { }
			return null;
		}

		public static Task<Uri> GetAsync (Uri remote)
		{
			if (remote == null || !IsRemote (remote))
				return Completed (remote);

			string key = remote.AbsoluteUri;
			lock (SyncRoot)
			{
				Task<Uri> pending;
				if (Pending.TryGetValue (key, out pending)) return pending;

				pending = Task.Factory.StartNew (() => Download (remote), TaskCreationOptions.LongRunning);
				Pending [key] = pending;
				pending.ContinueWith (t => {
					lock (SyncRoot) Pending.Remove (key);
				});
				return pending;
			}
		}

		public static void CleanupExpired ()
		{
			try
			{
				string dir = CacheDirectory;
				foreach (var file in Directory.GetFiles (dir))
				{
					try
					{
						var info = new FileInfo (file);
						if (info.Extension.Equals (".tmp", StringComparison.OrdinalIgnoreCase))
						{
							if (DateTime.UtcNow - info.LastWriteTimeUtc > TimeSpan.FromHours (1))
								info.Delete ();
							continue;
						}
						if (DateTime.UtcNow - info.LastWriteTimeUtc > MaxAge)
							info.Delete ();
					}
					catch { }
				}
			}
			catch { }
		}

		public static Task PrefetchAsync (IEnumerable<Uri> remoteUris)
		{
			if (remoteUris == null) return CompletedTask ();
			var tasks = remoteUris
				.Where (u => u != null && IsRemote (u))
				.Select (GetAsync)
				.Distinct ()
				.ToArray ();
			if (tasks.Length == 0) return CompletedTask ();
			return Task.Factory.StartNew (() => {
				foreach (var task in tasks)
				{
					try { task.Wait (); } catch { }
				}
			});
		}

		private static Task<Uri> Completed (Uri value)
		{
			var tcs = new TaskCompletionSource<Uri> ();
			tcs.SetResult (value);
			return tcs.Task;
		}

		private static Task CompletedTask ()
		{
			var tcs = new TaskCompletionSource<object> ();
			tcs.SetResult (null);
			return tcs.Task;
		}

		private static Uri Download (Uri remote)
		{
			string path = GetCachePath (remote);
			string temp = path + "." + Guid.NewGuid ().ToString ("N") + ".tmp";
			DownloadGate.Wait ();
			try
			{
				byte [] data = BouncyCastleHttp.DownloadBytes (remote.AbsoluteUri);
				File.WriteAllBytes (temp, data);
				if (File.Exists (path)) File.Delete (path);
				File.Move (temp, path);
				return new Uri (path, UriKind.Absolute);
			}
			catch
			{
				try { if (File.Exists (temp)) File.Delete (temp); } catch { }
				// 下载失败时退回旧缓存，避免商店直接变成空白
				try
				{
					if (File.Exists (path)) return new Uri (path, UriKind.Absolute);
				}
				catch { }
				return null;
			}
			finally
			{
				DownloadGate.Release ();
			}
		}

		private static bool IsRemote (Uri uri)
		{
			return uri != null && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);
		}

		private static string GetCachePath (Uri remote)
		{
			string hash;
			using (var sha = SHA256.Create ())
			{
				hash = ToHex (sha.ComputeHash (Encoding.UTF8.GetBytes (remote.AbsoluteUri)));
			}
			string ext = Path.GetExtension (remote.AbsolutePath);
			if (string.IsNullOrEmpty (ext) || ext.Length > 8) ext = ".img";
			return Path.Combine (CacheDirectory, hash + ext);
		}

		private static string ToHex (byte [] bytes)
		{
			var sb = new StringBuilder (bytes.Length * 2);
			foreach (var b in bytes) sb.Append (b.ToString ("x2"));
			return sb.ToString ();
		}
	}
}
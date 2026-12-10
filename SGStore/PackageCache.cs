using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace Sidebar
{
	/// <summary>
	/// 包缓存：
	/// - 所有缓存包总大小不超过 50MB；
	/// - 超过时按最后写入时间从旧到新删除；
	/// - 单个包本身超过 50MB 时无法再清理，保留；
	/// - 使用前用云端 list.json 的 hash 校验，不匹配就删除重下；
	/// - 运行期间由定时器自动清理，不是访问时才清。
	/// </summary>
	internal static class PackageCache
	{
		private const long MaxTotalBytes = 50L * 1024 * 1024;
		private static readonly TimeSpan RecentProtection = TimeSpan.FromMinutes (10);
		private static readonly object SyncRoot = new object ();
		private static Timer maintenanceTimer;

		public static string CacheDirectory
		{
			get
			{
				string dir = Path.Combine (App.AppData.FolderPath, "Temp\\Store\\Packages");
				try { Directory.CreateDirectory (dir); } catch { }
				return dir;
			}
		}

		public static string GetCachedPath (TilePackageItem item)
		{
			if (item == null) return null;
			string key = item.SupportedNewestFileUri?.AbsoluteUri + "|" + item.SupportedNewestFileDigest;
			string hash;
			using (var sha = SHA256.Create ())
				hash = ToHex (sha.ComputeHash (Encoding.UTF8.GetBytes (key ?? "")));
			string ext = Path.GetExtension (item.SupportedNewestFileName ?? "");
			if (string.IsNullOrEmpty (ext)) ext = ".sgpkg";
			return Path.Combine (CacheDirectory, hash + ext);
		}

		public static string GetTempPath (TilePackageItem item)
		{
			return GetCachedPath (item) + "." + Guid.NewGuid ().ToString ("N") + ".tmp";
		}

		public static bool TryGetCached (TilePackageItem item, out string path)
		{
			path = GetCachedPath (item);
			if (string.IsNullOrEmpty (path) || !File.Exists (path)) return false;
			if (!Verify (path, item))
			{
				try { File.Delete (path); } catch { }
				return false;
			}
			try { File.SetLastWriteTimeUtc (path, DateTime.UtcNow); } catch { }
			return true;
		}

		public static bool Commit (string tempPath, TilePackageItem item)
		{
			if (!Verify (tempPath, item))
			{
				try { File.Delete (tempPath); } catch { }
				return false;
			}
			string path = GetCachedPath (item);
			try
			{
				if (File.Exists (path)) File.Delete (path);
				File.Move (tempPath, path);
			}
			catch
			{
				return false;
			}
			Cleanup ();
			return true;
		}

		public static void StartMaintenance ()
		{
			if (maintenanceTimer != null) return;
			Cleanup ();
			ImageCache.CleanupExpired ();
			maintenanceTimer = new Timer (_ => {
				try { Cleanup (); } catch { }
				try { ImageCache.CleanupExpired (); } catch { }
			}, null, TimeSpan.FromMinutes (5), TimeSpan.FromMinutes (5));
		}

		public static void Cleanup ()
		{
			lock (SyncRoot)
			{
				try
				{
					var files = Directory.GetFiles (CacheDirectory)
						.Select (f => new FileInfo (f))
						.OrderBy (f => f.LastWriteTimeUtc)
						.ToList ();

					// 先清掉超时的临时文件
					foreach (var stale in files.Where (f => f.Extension.Equals (".tmp", StringComparison.OrdinalIgnoreCase) &&
						DateTime.UtcNow - f.LastWriteTimeUtc > TimeSpan.FromHours (1)).ToList ())
					{
						try { stale.Delete (); files.Remove (stale); } catch { }
					}

					long total = files.Sum (f => f.Length);
					int remaining = files.Count;
					foreach (var file in files)
					{
						if (total <= MaxTotalBytes) break;
						// 只剩一个包时不再删除：例如单个包就有 60MB，
						// 删掉也无法把总大小压到 50MB 以下，保留它。
						if (remaining <= 1) break;
						// 最近下载/使用的包可能正被安装器使用，先保护
						if (DateTime.UtcNow - file.LastWriteTimeUtc < RecentProtection) continue;
						try
						{
							long len = file.Length;
							file.Delete ();
							total -= len;
							remaining--;
						}
						catch { }
					}
				}
				catch { }
			}
		}

		private static bool Verify (string path, TilePackageItem item)
		{
			if (string.IsNullOrEmpty (path) || !File.Exists (path)) return false;
			string digest = item?.SupportedNewestFileDigest;
			if (string.IsNullOrEmpty (digest)) return false;
			try { return FileHash.VerifyDigest (path, digest); }
			catch { return false; }
		}

		private static string ToHex (byte [] bytes)
		{
			var sb = new StringBuilder (bytes.Length * 2);
			foreach (var b in bytes) sb.Append (b.ToString ("x2"));
			return sb.ToString ();
		}
	}
}
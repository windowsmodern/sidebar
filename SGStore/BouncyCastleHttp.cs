using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Reflection;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Threading;
using Org.BouncyCastle.Crypto.Tls;
using Org.BouncyCastle.Security;
using BcCertificate = Org.BouncyCastle.X509.X509Certificate;
using BcCertificateParser = Org.BouncyCastle.X509.X509CertificateParser;

namespace Sidebar
{
	/// <summary>
	/// .NET 4.0 / Windows XP 没有 TLS 1.2，GitHub Pages 又只接受 TLS 1.2。
	/// 这里用 BouncyCastle 的托管 TLS 栈自己做 HTTPS GET，绕开 SChannel。
	/// </summary>
	internal static class BouncyCastleHttp
	{
		private static readonly X509Certificate2 [] PinnedRoots = LoadPinnedRoots ();

		private static X509Certificate2 [] LoadPinnedRoots ()
		{
			var roots = new List<X509Certificate2> ();
			foreach (var name in new [] {
				"Sidebar.Resources.isrg_root_yr.cer",
				"Sidebar.Resources.isrg_root_x1.cer",
				"Sidebar.Resources.usertrust_ecc_root.cer" })
			{
				using (var stream = Assembly.GetExecutingAssembly ().GetManifestResourceStream (name))
				{
					if (stream == null) continue;
					using (var ms = new MemoryStream ())
					{
						stream.CopyTo (ms);
						roots.Add (new X509Certificate2 (ms.ToArray ()));
					}
				}
			}
			return roots.ToArray ();
		}

		public static byte[] DownloadBytes (string url)
		{
			using (var response = Open (new Uri (url)))
			using (var ms = new MemoryStream ())
			{
				response.Body.CopyTo (ms);
				return ms.ToArray ();
			}
		}

		public static string DownloadString (string url)
		{
			return Encoding.UTF8.GetString (DownloadBytes (url));
		}

		public static void DownloadFile (Uri uri, string path, CancellationToken token, Action<long, long> progress)
		{
			using (var response = Open (uri))
			using (var file = File.Create (path))
			{
				long total = response.ContentLength;
				long received = 0;
				var buffer = new byte [81920];
				int read;
				while ((read = response.Body.Read (buffer, 0, buffer.Length)) > 0)
				{
					token.ThrowIfCancellationRequested ();
					file.Write (buffer, 0, read);
					received += read;
					if (progress != null) progress (received, total);
				}
			}
		}

		private static HttpResponse Open (Uri uri)
		{
			for (int redirect = 0; redirect < 5; redirect++)
			{
				var response = Send (uri);
				if (response.StatusCode == 301 || response.StatusCode == 302 ||
					response.StatusCode == 303 || response.StatusCode == 307 || response.StatusCode == 308)
				{
					string location = response.Location;
					response.Dispose ();
					if (string.IsNullOrEmpty (location))
						throw new WebException ("HTTP redirect without Location.");
					uri = new Uri (uri, location);
					continue;
				}
				if (response.StatusCode < 200 || response.StatusCode >= 300)
				{
					int status = response.StatusCode;
					response.Dispose ();
					throw new WebException ("HTTP " + status + " for " + uri);
				}
				return response;
			}
			throw new WebException ("Too many HTTP redirects.");
		}

		private static HttpResponse Send (Uri uri)
		{
			if (uri.Scheme != Uri.UriSchemeHttps)
				throw new NotSupportedException ("BouncyCastleHttp only supports HTTPS.");

			var client = new TcpClient ();
			client.Connect (uri.Host, uri.Port);
			client.NoDelay = true;
			var network = client.GetStream ();
			var tls = new TlsClientProtocol (network, new SecureRandom ());
			try
			{
				tls.Connect (new GithubTlsClient (uri.Host));

				string request =
					"GET " + uri.PathAndQuery + " HTTP/1.1\r\n" +
					"Host: " + uri.Host + "\r\n" +
					"User-Agent: Mozilla/5.0 (Windows NT 5.1; rv:52.0) Gecko/20100101 Firefox/52.0\r\n" +
					"Accept: */*\r\n" +
					"Accept-Encoding: gzip\r\n" +
					"Connection: close\r\n\r\n";
				var requestBytes = Encoding.ASCII.GetBytes (request);
				tls.Stream.Write (requestBytes, 0, requestBytes.Length);
				tls.Stream.Flush ();

				var input = new BufferedStream (tls.Stream);
				string statusLine = ReadLine (input);
				if (string.IsNullOrEmpty (statusLine))
					throw new WebException ("Empty HTTP response.");

				var statusParts = statusLine.Split (' ');
				int statusCode;
				if (statusParts.Length < 2 || !int.TryParse (statusParts [1], out statusCode))
					throw new WebException ("Invalid HTTP status: " + statusLine);

				var headers = new Dictionary<string, string> (StringComparer.OrdinalIgnoreCase);
				string line;
				while (!string.IsNullOrEmpty (line = ReadLine (input)))
				{
					int colon = line.IndexOf (':');
					if (colon <= 0) continue;
					headers [line.Substring (0, colon).Trim ()] = line.Substring (colon + 1).Trim ();
				}

				Stream body = input;
				string transferEncoding;
				if (headers.TryGetValue ("Transfer-Encoding", out transferEncoding) &&
					transferEncoding.IndexOf ("chunked", StringComparison.OrdinalIgnoreCase) >= 0)
				{
					body = new ChunkedStream (input);
				}
				else
				{
					long length;
					string contentLength;
					if (headers.TryGetValue ("Content-Length", out contentLength) &&
						long.TryParse (contentLength, out length) && length >= 0)
						body = new LimitedStream (input, length);
				}

				string contentEncoding;
				if (headers.TryGetValue ("Content-Encoding", out contentEncoding) &&
					contentEncoding.IndexOf ("gzip", StringComparison.OrdinalIgnoreCase) >= 0)
					body = new GZipStream (body, CompressionMode.Decompress);

				long totalLength = -1;
				string totalHeader;
				if (headers.TryGetValue ("Content-Length", out totalHeader))
					long.TryParse (totalHeader, out totalLength);

				string location;
				headers.TryGetValue ("Location", out location);

				return new HttpResponse (tls, client, body, statusCode, location, totalLength);
			}
			catch
			{
				tls.Close ();
				client.Close ();
				throw;
			}
		}

		private static string ReadLine (Stream stream)
		{
			var bytes = new List<byte> (128);
			while (true)
			{
				int b = stream.ReadByte ();
				if (b < 0) break;
				if (b == '\n') break;
				if (b != '\r') bytes.Add ((byte)b);
			}
			return Encoding.ASCII.GetString (bytes.ToArray ());
		}

		private sealed class HttpResponse: IDisposable
		{
			private readonly TlsClientProtocol tls;
			private readonly TcpClient client;
			public Stream Body { get; private set; }
			public int StatusCode { get; private set; }
			public string Location { get; private set; }
			public long ContentLength { get; private set; }

			public HttpResponse (TlsClientProtocol tls, TcpClient client, Stream body, int statusCode, string location, long contentLength)
			{
				this.tls = tls;
				this.client = client;
				Body = body;
				StatusCode = statusCode;
				Location = location;
				ContentLength = contentLength;
			}

			public void Dispose ()
			{
				try { Body.Dispose (); } catch { }
				try { tls.Close (); } catch { }
				try { client.Close (); } catch { }
			}
		}

		private sealed class GithubTlsClient: DefaultTlsClient
		{
			private readonly string host;
			public GithubTlsClient (string host) { this.host = host; }

			public override ProtocolVersion ClientVersion { get { return ProtocolVersion.TLSv12; } }
			public override ProtocolVersion MinimumVersion { get { return ProtocolVersion.TLSv12; } }

			public override int [] GetCipherSuites ()
			{
				return new [] {
					CipherSuite.TLS_ECDHE_ECDSA_WITH_AES_128_GCM_SHA256,
					CipherSuite.TLS_ECDHE_ECDSA_WITH_AES_256_GCM_SHA384,
					CipherSuite.TLS_ECDHE_RSA_WITH_AES_128_GCM_SHA256,
					CipherSuite.TLS_ECDHE_RSA_WITH_AES_256_GCM_SHA384
				};
			}

			public override IDictionary GetClientExtensions ()
			{
				var extensions = base.GetClientExtensions () ?? new Hashtable ();
				TlsExtensionsUtilities.AddServerNameExtension (extensions,
					new ServerNameList (new ArrayList { new ServerName (NameType.host_name, host) }));
				return extensions;
			}

			public override TlsAuthentication GetAuthentication ()
			{
				return new GithubTlsAuthentication (host);
			}
		}

		private sealed class GithubTlsAuthentication: TlsAuthentication
		{
			private readonly string host;
			public GithubTlsAuthentication (string host) { this.host = host; }

			public void NotifyServerCertificate (Certificate serverCertificate)
			{
				var structures = serverCertificate.GetCertificateList ();
				if (structures == null || structures.Length == 0)
					throw new TlsFatalAlert (AlertDescription.bad_certificate);

				var certificates = structures.Select (s => new X509Certificate2 (s.GetEncoded ())).ToArray ();
				var leaf = certificates [0];

				if (!HostMatches (leaf, host))
					throw new TlsFatalAlert (AlertDescription.bad_certificate);

				// .NET 4.0 X509Chain may not build modern ECDSA chains (especially on XP). Verify signatures
				// and validity with BouncyCastle itself, terminating only at our embedded trust anchors.
				if (ValidatePinnedCertificatePath (certificates)) return;

				var chain = new X509Chain ();
				try
				{
					chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
					chain.ChainPolicy.VerificationFlags = X509VerificationFlags.AllowUnknownCertificateAuthority;
					foreach (var root in PinnedRoots)
					{
						try { chain.ChainPolicy.ExtraStore.Add (root); } catch { }
					}
					foreach (var cert in certificates.Skip (1))
					{
						try { chain.ChainPolicy.ExtraStore.Add (cert); } catch { }
					}

					if (!chain.Build (leaf))
						throw new TlsFatalAlert (AlertDescription.bad_certificate);

					var last = chain.ChainElements [chain.ChainElements.Count - 1].Certificate;
					bool pinned = PinnedRoots.Any (r => string.Equals (last.Thumbprint, r.Thumbprint, StringComparison.OrdinalIgnoreCase));
					if (PinnedRoots.Length > 0 && !pinned)
					{
						// The pinned roots cover GitHub Pages/assets on XP. Other GitHub endpoints may use a
						// publicly trusted RSA/ECDSA chain whose root is present in the OS store instead.
						bool trustedByOs = false;
						var strict = new X509Chain ();
						try
						{
							strict.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
							foreach (var cert in certificates.Skip (1))
							{
								try { strict.ChainPolicy.ExtraStore.Add (cert); } catch { }
							}
							trustedByOs = strict.Build (leaf);
						}
						catch { }
						finally { try { strict.Reset (); } catch { } }
						if (!trustedByOs) throw new TlsFatalAlert (AlertDescription.bad_certificate);
					}
				}
				finally
				{
					chain.Reset ();
				}
			}

			public TlsCredentials GetClientCredentials (CertificateRequest certificateRequest)
			{
				return null;
			}

			private static bool ValidatePinnedCertificatePath (X509Certificate2 [] certificates)
			{
				try
				{
					if (certificates == null || certificates.Length == 0 || PinnedRoots.Length == 0) return false;
					var parser = new BcCertificateParser ();
					var chain = new List<BcCertificate> ();
					foreach (var cert in certificates)
					{
						var parsed = parser.ReadCertificate (cert.RawData);
						if (parsed != null) chain.Add (parsed);
					}
					if (chain.Count == 0) return false;
					var anchors = new List<BcCertificate> ();
					foreach (var root in PinnedRoots)
					{
						try
						{
							var parsed = parser.ReadCertificate (root.RawData);
							if (parsed != null) anchors.Add (parsed);
						}
						catch { }
					}
					if (anchors.Count == 0) return false;
					return VerifyCertificatePath (chain [0], chain, anchors.ToArray (), 0);
				}
				catch { return false; }
			}

			private static bool VerifyCertificatePath (BcCertificate certificate, IList<BcCertificate> serverChain, BcCertificate [] anchors, int depth)
			{
				if (certificate == null || depth > 12) return false;
				DateTime now = DateTime.UtcNow;
				if (now < certificate.NotBefore.ToUniversalTime () || now > certificate.NotAfter.ToUniversalTime ()) return false;

				foreach (var anchor in anchors)
				{
					if (!certificate.IssuerDN.Equivalent (anchor.SubjectDN)) continue;
					try
					{
						certificate.Verify (anchor.GetPublicKey ());
						return true;
					}
					catch { }
				}

				foreach (var issuer in serverChain)
				{
					if (object.ReferenceEquals (issuer, certificate)) continue;
					if (!certificate.IssuerDN.Equivalent (issuer.SubjectDN)) continue;
					try
					{
						certificate.Verify (issuer.GetPublicKey ());
					}
					catch { continue; }
					if (VerifyCertificatePath (issuer, serverChain, anchors, depth + 1)) return true;
				}
				return false;
			}

			private static bool HostMatches (X509Certificate2 certificate, string host)
			{
				// GetNameInfo(DnsName) 只返回 SAN 的第一项；GitHub 证书同时含
				// githubusercontent.com 等 SAN，所以还要检查 CN / SimpleName。
				var names = new List<string> ();
				try { names.Add (certificate.GetNameInfo (X509NameType.DnsName, false)); } catch { }
				try { names.Add (certificate.GetNameInfo (X509NameType.SimpleName, false)); } catch { }
				// GetNameInfo may return only one DNS SAN. Read every dNSName from the certificate
				// with BouncyCastle so multi-domain GitHub certificates match all of their hosts.
				try
				{
					var parsed = new BcCertificateParser ().ReadCertificate (certificate.RawData);
					var alternativeNames = parsed == null ? null : parsed.GetSubjectAlternativeNames ();
					if (alternativeNames != null)
					{
						foreach (System.Collections.IList entry in alternativeNames)
						{
							if (entry == null || entry.Count < 2) continue;
							if (entry [0] is int && (int) entry [0] == 2 && entry [1] is string)
								names.Add ((string) entry [1]);
						}
					}
				}
				catch { }
				string subject = certificate.Subject ?? "";
				int cn = subject.IndexOf ("CN=", StringComparison.OrdinalIgnoreCase);
				if (cn >= 0)
				{
					int end = subject.IndexOf (',', cn + 3);
					names.Add (end < 0 ? subject.Substring (cn + 3) : subject.Substring (cn + 3, end - cn - 3));
				}

				foreach (var name in names)
				{
					if (string.IsNullOrEmpty (name)) continue;
					if (string.Equals (name, host, StringComparison.OrdinalIgnoreCase)) return true;
					if (name.StartsWith ("*.", StringComparison.Ordinal))
					{
						string suffix = name.Substring (1);
						if (host.EndsWith (suffix, StringComparison.OrdinalIgnoreCase) &&
							host.Length > suffix.Length)
						{
							string prefix = host.Substring (0, host.Length - suffix.Length);
							if (prefix.Length > 0 && prefix.IndexOf ('.') < 0)
								return true;
						}
					}
				}
				return false;
			}
		}

		private sealed class LimitedStream: Stream
		{
			private readonly Stream inner;
			private long remaining;
			public LimitedStream (Stream inner, long length) { this.inner = inner; remaining = length; }
			public override bool CanRead { get { return true; } }
			public override bool CanSeek { get { return false; } }
			public override bool CanWrite { get { return false; } }
			public override long Length { get { throw new NotSupportedException (); } }
			public override long Position { get { throw new NotSupportedException (); } set { throw new NotSupportedException (); } }
			public override void Flush () { }
			public override int Read (byte [] buffer, int offset, int count)
			{
				if (remaining <= 0) return 0;
				int toRead = (int)Math.Min (count, remaining);
				int read = inner.Read (buffer, offset, toRead);
				if (read > 0) remaining -= read;
				return read;
			}
			public override long Seek (long offset, SeekOrigin origin) { throw new NotSupportedException (); }
			public override void SetLength (long value) { throw new NotSupportedException (); }
			public override void Write (byte [] buffer, int offset, int count) { throw new NotSupportedException (); }
		}

		private sealed class ChunkedStream: Stream
		{
			private readonly Stream inner;
			private long remaining;
			private bool finished;
			public ChunkedStream (Stream inner) { this.inner = inner; }
			public override bool CanRead { get { return true; } }
			public override bool CanSeek { get { return false; } }
			public override bool CanWrite { get { return false; } }
			public override long Length { get { throw new NotSupportedException (); } }
			public override long Position { get { throw new NotSupportedException (); } set { throw new NotSupportedException (); } }
			public override void Flush () { }
			public override int Read (byte [] buffer, int offset, int count)
			{
				if (finished) return 0;
				if (remaining == 0)
				{
					string line = ReadLine (inner);
					int semicolon = line.IndexOf (';');
					if (semicolon >= 0) line = line.Substring (0, semicolon);
					remaining = Convert.ToInt64 (line.Trim (), 16);
					if (remaining == 0)
					{
						while (!string.IsNullOrEmpty (ReadLine (inner))) { }
						finished = true;
						return 0;
					}
				}
				int toRead = (int)Math.Min (count, remaining);
				int read = inner.Read (buffer, offset, toRead);
				if (read > 0) remaining -= read;
				if (remaining == 0)
				{
					ReadLine (inner);
				}
				return read;
			}
			public override long Seek (long offset, SeekOrigin origin) { throw new NotSupportedException (); }
			public override void SetLength (long value) { throw new NotSupportedException (); }
			public override void Write (byte [] buffer, int offset, int count) { throw new NotSupportedException (); }
		}
	}
}
# HTTPS on Legacy Windows (SGStore)

This document explains how SGStore performs HTTPS requests on Windows XP and .NET Framework 4.0, why the normal `HttpWebRequest`/SChannel path is not sufficient there, and what the managed TLS implementation does and does not protect.

## Scope

The relevant code is in `SGStore/`:

- `BouncyCastleHttp.cs` — managed HTTPS client used by store downloads and image/package fetching.
- `App.xaml.cs` — platform setup for the regular .NET HTTP stack on Windows Vista and later.
- `App.config` — assembly binding configuration.
- `Lib/BouncyCastle.LICENSE.txt` — license for the managed TLS library.
- `Resources/isrg_root_x1.cer`, `Resources/isrg_root_yr.cer` — pinned ISRG certificates.

The client is used by code paths such as `Download.cs`, `ImageCache.cs`, and `WebAPI.cs`. It is not a general replacement for every HTTP request in the application.

## Why a managed TLS stack is needed

SGStore downloads packages and images from GitHub Pages. GitHub Pages requires TLS 1.2. Windows XP's SChannel implementation does not provide TLS 1.2, and .NET Framework 4.0 on XP cannot add it through `ServicePointManager`. Using the platform HTTPS stack therefore fails on XP even though the .NET API exists.

`BouncyCastleHttp` avoids SChannel and performs TLS itself using the managed TLS implementation from **Portable.BouncyCastle 1.9.0**.

## Protocol behavior

`BouncyCastleHttp` is deliberately narrow:

- Only `https://` URIs are accepted. `http://` throws `NotSupportedException`.
- The client and minimum protocol version are both TLS 1.2.
- The offered cipher suites are:
  - `TLS_ECDHE_RSA_WITH_AES_128_GCM_SHA256`
  - `TLS_ECDHE_RSA_WITH_AES_256_GCM_SHA384`
- SNI is sent with the requested host name.
- No client certificate is provided.
- Redirects are followed for HTTP 301, 302, 303, 307, and 308, up to five hops.
- Chunked transfer encoding, `Content-Length`, and gzip response bodies are handled.
- Requests are sent as a minimal HTTP/1.1 `GET`; this is a download client, not a general browser.

## Certificate and host validation

The client does not rely on the machine's certificate store as its only trust source. It validates the server certificate as follows:

1. The certificate host name must match the requested host.
   - DNS SAN, simple name, and the `CN=` value are checked.
   - A wildcard certificate matches only one label (for example, `*.example.com` matches `a.example.com`, not `a.b.example.com`).
2. The certificate chain is built with `X509Chain`.
3. The chain must terminate at one of the pinned ISRG certificates:
   - `isrg_root_x1.cer` — ISRG Root X1, a public root CA certificate.
   - `isrg_root_yr.cer` — ISRG Root YR, chained to ISRG Root X1.
4. If the chain cannot be built, or its final element does not match a pinned certificate thumbprint, the connection is aborted with `TlsFatalAlert` / `bad_certificate`.

This is certificate pinning at the trust-anchor level: the leaf certificate can rotate, but the chain must still end at the embedded ISRG trust anchors.

### Revocation

The chain is built with `X509RevocationMode.NoCheck`. Revocation status is therefore **not** checked by this code path. This is a deliberate compatibility trade-off for legacy Windows; it should be understood as a limitation, not as equivalent to a browser's full PKI validation.

## Transport behavior

- The client opens a direct TCP connection with `TcpClient` to the target host and port.
- The system HTTP proxy is **not** used. A machine that can only reach the internet through a proxy will not be able to use this path.
- DNS resolution and TCP connectivity are still provided by the operating system.
- The connection is closed after the response body is consumed or disposed.

## Platform behavior

`SGStore/App.xaml.cs` checks the OS major version:

- On Windows Vista or later (`Major >= 6`), it enables TLS 1.0, 1.1, and 1.2 on `ServicePointManager` for code paths that still use the platform HTTP stack.
- On Windows XP, it leaves the global setting alone because the managed TLS path is used for the store's GitHub requests.

This does not make XP's SChannel support TLS 1.2. It only avoids changing a global setting that XP cannot honor.

## Troubleshooting

- **Works on Windows 10, fails on XP** — confirm the request goes through `BouncyCastleHttp` and that the required ISRG roots are present as embedded resources.
- **Proxy-only network fails** — the managed client connects directly; configure a network path that allows direct TCP 443, or use a platform that supports the normal HTTPS stack.
- **Certificate errors after a CA change** — the pinned roots may need updating. Check the current GitHub Pages certificate chain and replace the embedded `.cer` files deliberately.
- **`BouncyCastle.Crypto.dll` missing at runtime** — restore `Portable.BouncyCastle` and make sure the assembly is deployed with SGStore.
- **Clock skew** — certificate validity depends on the system clock; correct the clock before diagnosing certificate failures.

## License

Portable.BouncyCastle is distributed under the Bouncy Castle Licence. The full text is in `SGStore/Lib/BouncyCastle.LICENSE.txt`; attribution is also recorded in the repository-root `NOTICE`.

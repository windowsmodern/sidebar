# 旧版 Windows 上的 HTTPS（SGStore）

本文说明 SGStore 在 Windows XP 和 .NET Framework 4.0 上如何完成 HTTPS 请求，为什么常规的 `HttpWebRequest`/SChannel 路径在那里不够用，以及这套托管 TLS 实现保护了什么、没有保护什么。

## 适用范围

相关代码位于 `SGStore/`：

- `BouncyCastleHttp.cs` — 商店下载、图片/包获取使用的托管 HTTPS 客户端。
- `App.xaml.cs` — Windows Vista 及以上常规 .NET HTTP 栈的平台设置。
- `App.config` — 程序集绑定配置。
- `Lib/BouncyCastle.LICENSE.txt` — 托管 TLS 库的许可证。
- `Resources/isrg_root_x1.cer`、`Resources/isrg_root_yr.cer` — 固定信任的 ISRG 证书。

该客户端被 `Download.cs`、`ImageCache.cs`、`WebAPI.cs` 等代码路径使用；它不是应用中所有 HTTP 请求的通用替代品。

## 为什么需要托管 TLS

SGStore 从 GitHub Pages 下载包和图片，而 GitHub Pages 要求 TLS 1.2。Windows XP 的 SChannel 实现不提供 TLS 1.2，XP 上的 .NET Framework 4.0 也无法通过 `ServicePointManager` 补上这一能力。因此，即使 .NET API 存在，使用平台 HTTPS 栈在 XP 上仍会失败。

`BouncyCastleHttp` 绕过 SChannel，使用 **Portable.BouncyCastle 1.9.0** 的托管 TLS 实现自行完成 TLS。

## 协议行为

`BouncyCastleHttp` 的适用范围是刻意收窄的：

- 只接受 `https://` 地址；`http://` 会抛出 `NotSupportedException`。
- 客户端版本和最低版本都固定为 TLS 1.2。
- 提供的密码套件为：
  - `TLS_ECDHE_RSA_WITH_AES_128_GCM_SHA256`
  - `TLS_ECDHE_RSA_WITH_AES_256_GCM_SHA384`
- 发送 SNI，并携带请求的主机名。
- 不提供客户端证书。
- 对 HTTP 301、302、303、307、308 跟随重定向，最多 5 跳。
- 支持 chunked 传输编码、`Content-Length` 和 gzip 响应体。
- 请求是精简的 HTTP/1.1 `GET`；这是下载客户端，不是通用浏览器。

## 证书与主机名校验

客户端不只依赖机器证书存储作为信任来源，而是按以下步骤校验服务器证书：

1. 证书主机名必须与请求的主机匹配。
   - 会检查 DNS SAN、简单名称和 `CN=` 值。
   - 通配符证书只匹配一个标签（例如 `*.example.com` 匹配 `a.example.com`，不匹配 `a.b.example.com`）。
2. 使用 `X509Chain` 构建证书链。
3. 证书链必须终止于固定的 ISRG 证书之一：
   - `isrg_root_x1.cer` — ISRG Root X1，公共根 CA 证书。
   - `isrg_root_yr.cer` — ISRG Root YR，链到 ISRG Root X1。
4. 如果证书链无法构建，或最终证书的指纹与固定证书不匹配，连接会以 `TlsFatalAlert` / `bad_certificate` 中止。

这是信任锚级别的证书固定：叶子证书可以轮换，但证书链最终仍必须落到内置的 ISRG 信任锚。

### 吊销检查

构建证书链时使用 `X509RevocationMode.NoCheck`，因此这条代码路径**不会**检查吊销状态。这是为兼容旧版 Windows 做出的取舍，应视为限制，而不是等同于浏览器的完整 PKI 校验。

## 传输行为

- 客户端使用 `TcpClient` 直接连接目标主机和端口。
- **不使用系统 HTTP 代理**。只能通过代理访问外网的环境无法使用这条路径。
- DNS 解析和 TCP 连通性仍由操作系统提供。
- 响应体读取完毕或释放后，连接会关闭。

## 平台行为

`SGStore/App.xaml.cs` 会检查操作系统主版本：

- Windows Vista 及以上（`Major >= 6`）：在 `ServicePointManager` 上启用 TLS 1.0、1.1、1.2，供仍使用平台 HTTP 栈的代码路径使用。
- Windows XP：不改全局设置，因为商店的 GitHub 请求走托管 TLS 路径。

这并不会让 XP 的 SChannel 支持 TLS 1.2，只是避免修改 XP 无法兑现的全局设置。

## 排查

- **Windows 10 正常，XP 失败** — 确认请求确实经过 `BouncyCastleHttp`，并确认所需的 ISRG 证书已作为嵌入资源存在。
- **只能走代理的网络失败** — 托管客户端直接连接；需要允许直连 TCP 443，或改用支持常规 HTTPS 栈的平台。
- **CA 变更后证书错误** — 固定根可能需要更新。检查 GitHub Pages 当前的证书链，并有意识地替换内置 `.cer` 文件。
- **运行时缺少 `BouncyCastle.Crypto.dll`** — 还原 `Portable.BouncyCastle`，并确认程序集已随 SGStore 部署。
- **系统时间偏差** — 证书有效期依赖系统时钟；排查证书失败前先校正时间。

## 许可

Portable.BouncyCastle 按 Bouncy Castle Licence 分发。完整文本见 `SGStore/Lib/BouncyCastle.LICENSE.txt`；仓库根目录的 `NOTICE` 也记录了归属信息。

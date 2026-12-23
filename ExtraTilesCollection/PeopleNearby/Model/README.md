# PeopleNearby · Model

面向 `ExtraTilesCollection` 的 `WindowsModern.PeopleNearby` 命名空间的纯模型/后端代码。UI 仍由 `PeopleNearby\Tile.cs` 等负责，本目录不改动 XAML/Tile，也不启动 `wab.exe` 或联系人入口。

## 文件

| 文件 | 作用 |
|---|---|
| `PeopleNearbyModel.cs` | 公共门面：开启/关闭附近的人、独立开关临时联系人、人数、临时联系人快照、PropertyChanged/ErrorOccurred |
| `PeopleNearbyOptions.cs` | 显示名、允许轻量回退、超时/心跳、窗口句柄等 |
| `NearbyPerson.cs` / `PeopleNearbyEvents.cs` / `PeopleNearbyBackendKind.cs` | 公共数据与事件类型 |
| `VistaPeopleNearbyBackend.cs` / `PeerCollabNative.cs` | Vista 系统 People Near Me（Peer Collaboration API）后端及 P/Invoke |
| `LiteLanPresenceBackend.cs` | 非 Vista 的轻量 UDP 局域网附近人后端 |
| `BackendContracts.cs` / `DisplayNameRules.cs` | 内部接口、异常、显示名校验/净化 |

所有 `.cs` 使用 C# 6 / VS2015 可编译的语法子集，不依赖 > .NET Framework 4.0 的 API；未用 `Microsoft.Bcl.Async`。旧式 `ExtraTilesCollection.csproj` 不会自动收集目录，需把这 10 个 `.cs` 加进项目的 Compile 项（项目文件不在本次授权写入范围）。

## 公共 API 速览

```csharp
var options = new PeopleNearbyOptions {
    OwnerWindowHandle = ownerHwnd,          // 可选：Vista PNM 登录 UI 的 owner
    DisplayName = "Bruce",                  // 仅轻量后端使用；Vista 用系统签发昵称
    TemporaryContactsEnabled = true,
    AllowLightweightFallback = true
};
using (var model = new PeopleNearbyModel (options)) {
    model.PropertyChanged += ...;            // Status / IsNearbyEnabled / PeopleCount / TemporaryContactsEnabled
    model.ErrorOccurred += ...;
    await model.EnableNearbyAsync ();        // 点击 Join：NoJoin -> Standby -> Joined
    string currentName = model.GetDisplayName (); // 显式 Get，对应 UpdateDisplayName
    model.DisplayName = "New Name";          // 运行中改名（净化校验；Vista 仅本地标签，见下）
    model.TemporaryContactsEnabled = false;  // 临时联系人总开关，不影响网络 packet 频率
    model.TemporaryContactsEnabled = true;   // Joined 时立即发布当前系统列表快照
    IList<NearbyPerson> people = model.GetTemporaryContacts ();
    ulong count = model.PeopleCount;         // host 的 Tile.PeopleCount 是 ulong
    await model.DisableNearbyAsync ();       // 点击 Leave：NoJoin，人数/临时联系人清零
}
```

- `Status` 直接复用 `Tile.cs` 已有的 `PeopleNearbyState { NoJoin, Standby, Joined }`，不重复定义枚举。
- `EnableNearbyAsync`/`DisableNearbyAsync` 返回 `Task<bool>`；`ToggleNearby()` 为 fire-and-forget 便捷调用，结果通过 Status/PropertyChanged/ErrorOccurred 观察。
- 事件默认 Post 回创建 `PeopleNearbyModel` 时捕获的 WPF `SynchronizationContext`；请像普通 Model 一样在 UI 线程构造。若在无同步上下文的线程构造，事件在调用线程直接触发，订阅方需自行 marshal。
- `DisplayName` 可在运行中读写，初值来自 `options.DisplayName`。`UpdateDisplayName(string)` 返回是否改变；`TryUpdateDisplayName(string)` 对无效输入返回 false；属性 setter 对无效输入抛 `ArgumentException`。规则：自动 Trim、非空、UTF-16 长度 ≤63、严格合法 Unicode、无 NUL/控制/格式/双向字符、UTF-8 ≤192B。
- `CanChangePublishedDisplayName`：仅 `LightweightLan` 为 true，此时改名会真正改变其他节点看到的名字。未加入时改名只写后端缓存，下次 Join 立即生效；Joined 时同一随机 GUID 立即补发一个 Hello，其他端更新原名册项而不新增。为防 UI 每键触发网络风暴，改名公告限速为 **每 10 秒最多一次公告**；10 秒窗口内的连续改名只更新本地值，到窗口结束时由定时器发送**最新**名字，随后恢复正常 5 分钟心跳。
- Vista 的 PNM 昵称由 Windows 子系统控制，模型不会调用 `PeerCollabSetEndpointName`（那是可持久化的端点/机器名，不等价于昵称）或改系统账号。Vista 上 `DisplayName` 是可修改的本地显示标签并发出 `PropertyChanged("DisplayName")`，但 **不会改变其他节点从 PNM 看到的昵称**；需要真实系统昵称的 UI 应参考 `IsVistaSystemBackend`，编辑按钮可绑定 `CanChangePublishedDisplayName`。
- 临时联系人只在 `Joined && TemporaryContactsEnabled` 时对外暴露和计数；关掉该开关不发网络包、不写系统 Contacts，重新打开立即显示后端已维护的当前列表。

## Vista 行为（系统支持优先）

- 仅当操作系统版本为 6.0 且 `P2P.dll` 可用时选择 `VistaPeopleNearbyBackend`；实际通过 `PeerCollabStartup(MAKEWORD(1,0))` 探测。
- 开启：`PeerCollabRegisterEvent(PEER_EVENT_PEOPLE_NEAR_ME_CHANGED)` → 必要时 `PeerCollabSignin(owner, PEER_SIGNIN_NEAR_ME)` → `PeerCollabEnumPeopleNearMe` 初始快照；以后由 OS 事件 ADDED/UPDATED/DELETED 增量更新，不轮询、不发私有发现报文，**不添加防火墙规则**。
- 关闭：停止事件线程、注销事件、清空名册/人数；若本次是应用发起的 sign-in 则 `PeerCollabSignout(PEER_SIGNIN_NEAR_ME)`。
- 注意系统 API 文档约束：PNM 登录会把显示名、计算机名和 IP 发布给同子网；登录可能需要系统 UI 并可能返回 `PEER_E_SERVICE_NOT_AVAILABLE`（例如进程提权）。显示名不保证唯一，本模型只把昵称作为不可信显示文本并在应用内保存为临时记录，不写 Windows Contacts。
- 多应用共享 PNM：如果进模型时 `PeerCollabGetSigninOptions` 显示已由系统/其他应用登录，模型只订阅，不把该会话当作自己创建；关闭时不会强制 signout 其他应用的会话。只有本次 sign-in 的会话才在关闭/销毁时 signout，这是 `PeerCollabSignout` 文档“不建议应用随便 signout”的折中。
- Vista 的“开启/关闭临时联系人”在此版本中表现为：PNM 已登录时由系统维护附近临时项，`TemporaryContactsEnabled` 控制是否把它们同步进本模型/计数；该开关本身不改注册表或系统安全选项。

## 非 Vista 轻量回退（XP / 7 / 8 / 8.1 / 10 / 11）

这些系统没有统一的局域网附近人 API。若 `AllowLightweightFallback=false`，则 `BackendKind=null`，开启返回 false + ErrorOccurred，不自行联网。若启用（默认）：仅使用 IPv4 UDP 普通 socket，无 raw socket、无抓包、无混杂模式、无驱动、无服务安装、无管理员权限、无注册表修改、**无任何防火墙 API/规则改动**。Windows 防火墙若拦截，由系统/用户决定；本模型直接报告开启失败。

### 协议（专用实现，不与真正的 Vista PNM 或 Longhorn 4074/4093 互通）

- 组播 `239.255.73.80:51914/UDP`（端口可在 `PeopleNearbyOptions.FallbackPort` 改到动态端口 49152–65535）；`TTL=1`、关闭 multicast loopback，限单跳本地子网；`ExclusiveAddressUse=true`；只在 Joined 期间绑定端口，禁用/销毁立即关闭。
- 固定 256 字节帧：`"TPNB"` magic(4)、version=1(1)、type(1 Hello /2 Goodbye)、flags(1，仅 Hello 可带 WantsReply)、保留零字节、随机会话 GUID(16，offset8)、UTF-8 名长度(1，offset24)、从 offset32 起的名字、其余零填充。
- 只广播：随机临时 session GUID + 净化后的显示名（UTF-16 ≤63 字符、UTF-8 ≤192 字节、不含 NUL/控制/格式/双向覆盖/私用/未分配字符）。**不发**机器名、用户名之外的系统名、文件、路径、联系人、其他 peer 地址、Longhorn GUID/file URI、任何可执行内容。
- 接收严格校验：必须正好 256B、正确 magic/version/type/flags/保留位、非空 GUID、严格 UTF-8、已 Trim、通过显示名校验；仅接受 IPv4 单播源、源端口必须为固定端口；每来源每秒入站 ≤64 包的 CPU 限额。异常/超长/伪造包静默丢弃，不记录原文。
- 名册按 GUID 去重，最多 128 个 peer；更新不增加内存。只接受来自该 id 最近来源 IP 的 Goodbye，防离路径伪造撤回；同网段 UDP 本身无认证，恶意主机仍可伪造 Hello/名称/离在线，故显示名仅作不可信文本、人数是尽力而为的 LAN presence，不用于身份/授权/安全决策。
- 加入：绑定后立即组播一个 `Hello(wantsReply)`，发现已有节点；正常心跳 `Hello` 无回复位，仅每 `HeartbeatInterval`（默认 5 分钟，±10% jitter）一次。收到有效 wantsReply 的 Hello 时只回一个等长 256B 单播 Hello；每来源 IP 至少隔 30 秒、全局每秒最多 8 个回复，避免反射放大/风暴。
- 租约：默认 `LeaseDuration=20 分钟`（贴近 lh 4093 TTL 字段）；租约到期的下一次惰性定时检查移除。关闭/正常销毁立即组播一次 Goodbye，然后关闭 socket/timer/线程，之后零包。崩溃/断网最多等 TTL。隐藏时不发送。
- 定时器只在加入期间存在；下一次触发时间 = min(下次心跳, 最近到期)，非轮询网络；网络错误在定时回调中吞掉并在后续心跳重试，不让后台线程异常终止应用。

## 验证与边界

- **架构中立 AnyCPU**：生产代码无 `#if x86/x64`、无固定平台目标、无本机编译 DLL；仅用 `IntPtr`/自动对齐结构体。P2P.dll 由系统按进程位数解析（32 位进程用 SysWOW64，64 位进程用 System32）；Vista 后端在任何 P/Invoke 前还会按 `IntPtr.Size` 校验原生结构体布局，不匹配则拒绝互操作并回退。
- 已用 .NET Framework 4.0 `csc` 编译通过（zero warnings），x64 与 x86 测试进程均 67 项基础自测通过；运行中 `DisplayName` 更新另通过 x64/x86 各 39 项专项测试（校验/异常、未加入缓存、Joined 后立即生效、10 秒突发限速、限速窗口结束后的正常心跳恢复、Disable/再启用保留最新名）。基础自测项：显示名/帧严格校验、已知畸形输入拒绝、P/Invoke 结构体原生布局往返、无后端优雅失败、实际轻量 socket 的 Enable→名册映射→临时联系人开关→Disable→再 Enable→Dispose。测试临时文件已清理。
- Vista 分支按本机 Windows SDK `p2p.h`/Microsoft Learn API 契约实现，并对 x86/x64 结构体对齐做了托管内存往返测试；当前机器不是 Vista，**未在真实 Vista 上做 Signin/EnumPeopleNearMe 实机联调**。
- 非 Vista 回退只在同网段 IPv4 多播可用时工作；多网卡/仅 IPv6/被防火墙阻断时可能只见自己（0 人）或开启失败，不应自动提权或改防火墙。XP 需要项目本身已有的 .NET4/WPF 可达环境（XP SP3 + .NET4）。

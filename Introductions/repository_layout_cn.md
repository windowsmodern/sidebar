# 仓库结构

本文说明 Sidebar 仓库的顶层目录结构以及主要项目的职责。这里只描述目录/项目级别的内容；具体磁贴和主题的开发细节请参阅对应的开发文档。

## 顶层目录

| 路径 | 用途 |
|---|---|
| `Sidebar/` | 主程序、XAML 样式、内置主题、图片和运行时资源。 |
| `CoreLib/` | Shell、磁贴宿主和商店共用的基础代码：配置、文件资源、自动启动、AppBar 和管道通信辅助。 |
| `Native/` | 原生互操作类型以及 UI/原生辅助代码。 |
| `NativeCompatible/` | 在没有原生实现时使用的托管兼容层。 |
| `TileManager/` | 磁贴管理器程序，以及磁贴呈现/视图基础设施。 |
| `TileClient/` | 磁贴侧客户端库，用于与 Shell 通信。 |
| `ClockTile/`、`FeedTile/`、`NotificationTile/`、`PowerTile/`、`QuickLaunchTile/`、`SearchTile/`、`SlideshowTile/`、`TrayTile/`、`UserTile/` | 内置磁贴项目。 |
| `ExtraTilesCollection/` | 可选磁贴和程序列表项，包括 Sticky Note。 |
| `SGStore/` | Sidebar Gadget Store 客户端：包浏览、下载、图片/包缓存，以及托管 TLS HTTP 客户端。 |
| `SGPkgMgr/` | 包管理器界面和包操作。 |
| `SGInstall/` | 包安装向导。 |
| `SGTheme/` | 主题部署和安装界面。 |
| `SGenWebRelease/` | 发布元数据和哈希生成工具。 |
| `SnowFall/` | Snowfall 主题程序集：自绘雪花层、宿主装饰器和配色提供者。 |
| `OtherSDKs/` | LongBar TileLib 和 Karl's Sidebar 磁贴 SDK 兼容层。 |
| `SDKCompatible/` | 受支持磁贴 SDK 的兼容垫片。 |
| `Documents/` | DOCX 格式的磁贴和主题开发文档。 |
| `Introductions/` | 仓库结构、构建和 HTTPS 文档（本目录）。 |

## 解决方案项目

`Sidebar.sln` 包含 Shell、共享库、磁贴项目、商店/安装器项目、可选的 Snowfall 主题程序集、SDK 兼容层和发布工具。主要分组如下：

- **Shell 与基础设施** — `Sidebar`、`CoreLib`、`Native`、`NativeCompatible`。
- **磁贴宿主** — `TileManager`、`TileClient`。
- **磁贴** — 内置 `*Tile` 项目以及 `ExtraTilesCollection`。
- **商店与包** — `SGStore`、`SGPkgMgr`、`SGInstall`、`SGTheme`、`SGenWebRelease`。
- **主题** — `Sidebar/Themes` 下的主题资源，以及可选的 `SnowFall` 程序集。
- **SDK 兼容** — `OtherSDKs/LongBarTileLib`、`OtherSDKs/KSideBarTileSDK`、`SDKCompatible`。

## 生成目录和本地目录

以下目录是构建输出或本机状态，不属于源码：

- `Debug/`、`Release/` — 构建输出。
- `packages/` — NuGet 包还原输出。
- `.vs/` — Visual Studio 本地状态。
- `Sidebar.VC.db` — Visual Studio 数据库。
- 各项目内的 `bin/`、`obj/`。

它们通常由 `.gitignore` 排除，不应作为项目结构的依据。

## 文档索引

- `repository_layout_en.md` / `repository_layout_cn.md` — 本文。
- `building_from_source_en.md` / `building_from_source_cn.md` — 构建前置条件和命令。
- `https_legacy_windows_en.md` / `https_legacy_windows_cn.md` — SGStore 在旧版 Windows 上的托管 TLS。
- `Documents/tile_develop_en.docx` / `Documents/tile_develop_cn.docx` — 磁贴开发。
- `Documents/theme_develop_en.docx` / `Documents/theme_develop_cn.docx` — 主题开发。

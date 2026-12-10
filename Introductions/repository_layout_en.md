# Repository Layout

This document describes the top-level layout of the Sidebar repository and the role of its main projects. It stays at directory/project level; individual tile and theme details belong in the tile and theme development guides.

## Top-level directories

| Path | Purpose |
|---|---|
| `Sidebar/` | Main shell application, XAML styles, built-in themes, images, and runtime resources. |
| `CoreLib/` | Shared infrastructure used by the shell, tile host, and store: configuration, file resources, auto-start, app-bar and pipe helpers. |
| `Native/` | Native interop types and UI/native helpers. |
| `NativeCompatible/` | Managed compatibility layer for code that has to run without the native implementation. |
| `TileManager/` | Tile-manager application and tile presentation/view infrastructure. |
| `TileClient/` | Tile-side client library for communication with the shell. |
| `ClockTile/`, `FeedTile/`, `NotificationTile/`, `PowerTile/`, `QuickLaunchTile/`, `SearchTile/`, `SlideshowTile/`, `TrayTile/`, `UserTile/` | Built-in tile projects. |
| `ExtraTilesCollection/` | Optional tiles and program-list entries, including Sticky Note. |
| `SGStore/` | Sidebar Gadget Store client: package browsing, download, image/package caches, and the managed TLS HTTP client. |
| `SGPkgMgr/` | Package manager UI and package operations. |
| `SGInstall/` | Package installation wizard. |
| `SGTheme/` | Theme deployment and installation UI. |
| `SGenWebRelease/` | Release metadata and hash generation utility. |
| `SnowFall/` | Snowfall theme assembly: custom snow overlay, host decorator, and palette provider. |
| `OtherSDKs/` | LongBar TileLib and Karl's Sidebar tile SDK compatibility layers. |
| `SDKCompatible/` | Compatibility shims for the supported tile SDKs. |
| `Documents/` | Tile and theme development guides in DOCX form. |
| `Introductions/` | Repository layout, build, and HTTPS documentation (this directory). |

## Solution projects

`Sidebar.sln` contains the shell, shared libraries, tile projects, store/installer projects, the optional Snowfall theme assembly, SDK compatibility layers, and release tooling. The main groups are:

- **Shell and infrastructure** — `Sidebar`, `CoreLib`, `Native`, `NativeCompatible`.
- **Tile hosting** — `TileManager`, `TileClient`.
- **Tiles** — the built-in `*Tile` projects and `ExtraTilesCollection`.
- **Store and packages** — `SGStore`, `SGPkgMgr`, `SGInstall`, `SGTheme`, `SGenWebRelease`.
- **Themes** — theme resources under `Sidebar/Themes` and the optional `SnowFall` assembly.
- **SDK compatibility** — `OtherSDKs/LongBarTileLib`, `OtherSDKs/KSideBarTileSDK`, `SDKCompatible`.

## Generated and local-only directories

These directories are outputs or machine-local state and are not source:

- `Debug/`, `Release/` — build outputs.
- `packages/` — NuGet package restore output.
- `.vs/` — Visual Studio local state.
- `Sidebar.VC.db` — Visual Studio database.
- `bin/`, `obj/` inside individual projects.

They are normally excluded by `.gitignore` and should not be used as the source of truth for project structure.

## Documentation map

- `repository_layout_en.md` / `repository_layout_cn.md` — this document.
- `building_from_source_en.md` / `building_from_source_cn.md` — build prerequisites and commands.
- `https_legacy_windows_en.md` / `https_legacy_windows_cn.md` — SGStore's managed TLS stack on legacy Windows.
- `Documents/tile_develop_en.docx` / `Documents/tile_develop_cn.docx` — tile development.
- `Documents/theme_develop_en.docx` / `Documents/theme_develop_cn.docx` — theme development.

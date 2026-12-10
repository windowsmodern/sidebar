# Building from Source

This document covers the prerequisites and the normal build flow for the Sidebar solution. It assumes a Windows development machine.

## Prerequisites

| Requirement | Notes |
|---|---|
| Visual Studio 2015 | The solution uses C# 6.0 and MSBuild 14. |
| .NET Framework 4.0 | Target framework for the shell, tiles, store, and support assemblies. |
| .NET Framework 3.0 (3.5 SP1) | Required by runtime components that still target the older framework. |
| NuGet package restore | The solution uses `packages.config`; restore before building. |
| Visual C++ 2015 Redistributable | Required to run the produced binaries. |

Visual Studio 2015's default installation includes the C# tooling and MSBuild 14. A matching Windows SDK is needed only if you build components that use it.

## Restore NuGet packages

Open `Sidebar.sln` in Visual Studio and let it restore packages, or run:

```bat
nuget restore Sidebar.sln
```

The solution uses packages such as:

- `Portable.BouncyCastle` 1.9.0 (SGStore)
- `Newtonsoft.Json` 13.0.4 (SGStore)
- `WpfAnimatedGif` 1.4.18 (SGStore)

`SGStore` will not build if `Portable.BouncyCastle` is missing. If restore fails, check the NuGet source configuration and the `packages` directory.

## Build

### Visual Studio

1. Open `Sidebar.sln`.
2. Select `Debug` or `Release` and the desired platform (`Any CPU`, `x86`, or `x64`).
3. Build the solution.

Build the whole solution rather than only `Sidebar.csproj` if you need the tiles, store, and support projects in the output.

### Command line

From a Developer Command Prompt for VS2015:

```bat
msbuild Sidebar.sln /p:Configuration=Debug
```

For Release:

```bat
msbuild Sidebar.sln /p:Configuration=Release
```

If `msbuild` is not on `PATH`, use the VS2015 MSBuild explicitly:

```bat
"C:\Program Files (x86)\MSBuild\14.0\Bin\MSBuild.exe" Sidebar.sln /p:Configuration=Debug
```

## Output

The main shell output is:

```text
Debug\Sidebar.exe
Release\Sidebar.exe
```

Tile, theme, SDK, and support assemblies are copied to the corresponding output folders by their projects. Theme content is copied under `Debug\Themes` or `Release\Themes`.

## Troubleshooting

- **NuGet restore fails** — verify the package source and network/proxy settings. `SGStore` needs `Portable.BouncyCastle` before it can compile.
- **MSBuild version mismatch** — use the VS2015 Developer Command Prompt or the MSBuild 14 path shown above. Newer MSBuild versions may not load the old project files correctly.
- **Missing runtime DLLs** — build the whole solution, not only the shell project.
- **Theme loads but the Snowfall assembly is missing** — build the `SnowFall` project as part of the solution and confirm `WindowsModern.SnowFall.dll` is in the theme output folder.
- **Store cannot reach the network on Windows XP** — see `https_legacy_windows_en.md`; XP uses the managed TLS path in SGStore.

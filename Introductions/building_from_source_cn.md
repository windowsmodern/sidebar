# 从源码构建

本文说明 Sidebar 解决方案的前置条件和常规构建流程，假设使用 Windows 开发环境。

## 前置条件

| 要求 | 说明 |
|---|---|
| Visual Studio 2015 | 解决方案使用 C# 6.0 和 MSBuild 14。 |
| .NET Framework 4.0 | Shell、磁贴、商店和支持程序集的目标框架。 |
| .NET Framework 3.0（3.5 SP1） | 仍面向旧框架的运行时组件需要它。 |
| NuGet 包还原 | 解决方案使用 `packages.config`，构建前需要还原。 |
| Visual C++ 2015 Redistributable | 运行生成的程序需要它。 |

Visual Studio 2015 的默认安装包含 C# 工具和 MSBuild 14。只有构建使用 Windows SDK 的组件时才需要对应的 SDK。

## 还原 NuGet 包

在 Visual Studio 中打开 `Sidebar.sln`，让 IDE 自动还原；也可以运行：

```bat
nuget restore Sidebar.sln
```

解决方案使用的主要包包括：

- `Portable.BouncyCastle` 1.9.0（SGStore）
- `Newtonsoft.Json` 13.0.4（SGStore）
- `WpfAnimatedGif` 1.4.18（SGStore）

如果缺少 `Portable.BouncyCastle`，`SGStore` 无法编译。还原失败时请检查 NuGet 源配置和 `packages` 目录。

## 构建

### Visual Studio

1. 打开 `Sidebar.sln`。
2. 选择 `Debug` 或 `Release`，以及目标平台（`Any CPU`、`x86` 或 `x64`）。
3. 构建整个解决方案。

如果需要输出中的磁贴、商店和支持项目，请构建整个解决方案，而不是只构建 `Sidebar.csproj`。

### 命令行

在 VS2015 的开发人员命令提示符中运行：

```bat
msbuild Sidebar.sln /p:Configuration=Debug
```

Release：

```bat
msbuild Sidebar.sln /p:Configuration=Release
```

如果 `msbuild` 不在 `PATH` 中，请显式使用 VS2015 的 MSBuild：

```bat
"C:\Program Files (x86)\MSBuild\14.0\Bin\MSBuild.exe" Sidebar.sln /p:Configuration=Debug
```

## 输出

主程序输出为：

```text
Debug\Sidebar.exe
Release\Sidebar.exe
```

磁贴、主题、SDK 和支持程序集由各自项目复制到对应的输出目录。主题内容位于 `Debug\Themes` 或 `Release\Themes`。

## 常见问题

- **NuGet 还原失败** — 检查包源和网络/代理设置。`SGStore` 编译前必须还原 `Portable.BouncyCastle`。
- **MSBuild 版本不匹配** — 使用 VS2015 开发人员命令提示符或上面给出的 MSBuild 14 路径；更高版本的 MSBuild 可能无法正确加载旧项目文件。
- **缺少运行时 DLL** — 构建整个解决方案，不要只构建 Shell 项目。
- **主题能加载但缺少 Snowfall 程序集** — 将 `SnowFall` 项目作为解决方案的一部分构建，并确认 `WindowsModern.SnowFall.dll` 位于主题输出目录。
- **Windows XP 上商店无法联网** — 参见 `https_legacy_windows_cn.md`；XP 使用 SGStore 的托管 TLS 路径。

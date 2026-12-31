# DesktopInit

`DesktopInit.exe` 是 DesktopInit 项目的输出，也是 Sidebar 的 `desktop.ini` 初始化和编辑工具，供 `Others/Sidebar.suf` 安装包调用。它为 AnyCPU .NET Framework 4.0 控制台程序。

## Setup Factory SetDesktopInit 调用格式

安装脚本可以直接使用四个位置参数，不需要 `set` 子命令。下面的 Lua 调用片段来自其他项目，仅用于说明调用格式；`DesktopInit.exe` 不硬编码示例中的文件名、节名、键名或资源 ID，文件名、节名、键名和资源 ID 都不会被硬编码；文本原样写入，资源引用的模块路径分隔符会自动规范为 `/`：

```lua
function SetDesktopInit(inipath, section, key, value)
    ret = File.Run(SessionVar.Expand ("%AppFolder%\\DesktopInit.exe"), "\"" .. inipath .. "\" \"" .. section .. "\" \"" .. key .. "\" \"" .. value .. "\"", "", SW_HIDE, true);
    return ret;
end

SetDesktopInit (desktopini, ".ShellClassInfo", "ConfirmFileOp", 0);
SetDesktopInit (desktopini, "LocalizedFileNames", "App Installer.lnk", SessionVar.Expand("@%AppFolder%\\appinstaller.exe,-300"));
SetDesktopInit (desktopini, "LocalizedFileNames", "Settings.lnk", SessionVar.Expand("@%AppFolder%\\settings.exe,-200"));
SetDesktopInit (desktopini, "LocalizedFileNames", "Update.lnk", SessionVar.Expand("@%AppFolder%\\reslib.dll,-103"));
SetDesktopInit (desktopini, "LocalizedFileNames", "Package Manager.lnk", SessionVar.Expand("@%AppFolder%\\reslib.dll,-228"));
SetDesktopInit (desktopini, "LocalizedFileNames", "Package Reader.lnk", SessionVar.Expand("@%AppFolder%\\reslib.dll,-229"));
SetDesktopInit (desktopini, "LocalizedFileNames", "Uninstall.lnk", SessionVar.Expand("@%AppFolder%\\reslib.dll,-131"));
SetDesktopInit (desktopini, ".ShellClassInfo", "LocalizedResourceName", SessionVar.Expand("@%AppFolder%\\appinstaller.exe,-300"));
```

对 `DesktopInit.exe` 而言等价于：

```text
DesktopInit.exe "<inipath>" "<section>" "<key>" "<value>"
```

- `inipath` 可以是完整的 `desktop.ini` 文件路径、已存在目录，或任意已存在文件：目录使用其中的 `desktop.ini`，现有文件则使用其所在目录的 `desktop.ini`（与参考工具 `desktopini.exe` 一致）。尚未创建的完整 `desktop.ini` 路径也继续兼容。
- `section`、`key` 和普通 `value` 原样写入，值可以是以 `@` 开头的资源引用、`0`、带空格的文本等。资源引用（例如 `@C:/Program Files/Sidebar/Resources.dll,-101`）会改写成 `@C:/Program Files/Sidebar/Resources.dll,-101`：两种写法指向同一模块，`/` 可避免 Explorer/MUI 对已安装的反斜杠路径复用旧的语言缓存。
- 此模式不输出控制台文本，进程退出码 `0` 表示写入成功，非 `0` 表示失败，适合 `File.Run(..., wait=true)` 判断。
- 写入后为 `desktop.ini` 加上 Hidden + System 属性，并为所在父目录补上 System 定制标记（已有属性全部保留，与参考工具 `desktopini.exe` 的属性处理一致），随后通知资源管理器刷新该目录。重复写入隐藏文件也能正常处理。
- 这种通用写入通过 `Native.dll` 中的 `Microsoft.Win32.Init.InitConfig` / `InitKey` 调用 `WritePrivateProfileStringW`，因此 `%AppFolder%` 中需要保留 Sidebar 发布输出的 `Native.dll` 及其依赖。

## Sidebar 安装布局

默认目标目录是 `DesktopInit.exe` 所在目录。工具会在该目录创建或更新 `desktop.ini`，将同目录的 `Resources.dll` 解析为绝对路径并写入资源引用（模块路径使用 `/` 分隔），后者通过 RC 字符串表提供本地化名称。

写入的内容包括：

```ini
[.ShellClassInfo]
LocalizedResourceName=@C:/Program Files/Sidebar/Resources.dll,-101

[LocalizedFileNames]
Sidebar.exe=@C:/Program Files/Sidebar/Resources.dll,-101
SGStore.exe=@C:/Program Files/Sidebar/Resources.dll,-102
SGPkgMgr.exe=@C:/Program Files/Sidebar/Resources.dll,-103
TileManager.exe=@C:/Program Files/Sidebar/Resources.dll,-104
SGInstall.exe=@C:/Program Files/Sidebar/Resources.dll,-105
uninstall.exe=@C:/Program Files/Sidebar/Resources.dll,-106
; 同时提供安装器快捷方式名称的映射：
Sidebar.lnk=@C:/Program Files/Sidebar/Resources.dll,-101
Gadget Store.lnk=@C:/Program Files/Sidebar/Resources.dll,-102
Package Manager.lnk=@C:/Program Files/Sidebar/Resources.dll,-103
Tile Manager.lnk=@C:/Program Files/Sidebar/Resources.dll,-104
Gadget Installer.lnk=@C:/Program Files/Sidebar/Resources.dll,-105
Sidebar Gadget Installer.lnk=@C:/Program Files/Sidebar/Resources.dll,-105
Uninstall Sidebar.lnk=@C:/Program Files/Sidebar/Resources.dll,-106
Uninstall.lnk=@C:/Program Files/Sidebar/Resources.dll,-106
```

实际写入时还包括 `[Sidebar.DesktopInit]` 私有状态段，用于卸载时只撤销自己修改过的内容。原有的其他段、键、注释和顺序会保留。

同时会：

- 给 `desktop.ini` 设置 Hidden + System 属性；
- 给目标目录增加 System 定制标记（参考 `desktopini.exe`，如果原先没有），记录新增属性以便卸载撤销；
- 调用 `SHChangeNotify` 通知资源管理器刷新。

## 命令行

```text
DesktopInit.exe [install] [directory] [--resources <reference>] [--quiet]
DesktopInit.exe uninstall [directory] [--quiet]
DesktopInit.exe set <directory> <section> <key> <value>
DesktopInit.exe delete-key <directory> <section> <key>
DesktopInit.exe show [directory]
DesktopInit.exe --help
```

- 省略 `directory` 时使用 `DesktopInit.exe` 所在目录。
- `--resources` 默认 `Resources.dll`；相对路径按目标目录解析，写入 desktop.ini 时保存为绝对路径。
- `uninstall` 只删除 DesktopInit 管理的键；如果 `desktop.ini` 是 DesktopInit 创建且已无剩余内容，则删除该文件；原本存在的文件和其他设置会保留。
- 退出码：`0` 成功；`1` 命令行参数错误；`2` 文件/运行错误。
- `set` / `delete-key` / `show` 复用 `Native.dll` 中的 `Microsoft.Win32.Init.InitConfig`、`InitKey`（`WritePrivateProfileStringW` 等）；调用这些通用编辑命令时需保留 Sidebar 发布目录中的 `Native.dll` 及其依赖。安装/卸载的 Sidebar 布局编辑由 DesktopInit 自身完成，只需要 `DesktopInit.exe` 和 `Resources.dll`。
- 原始四参数写入和 `set` 与参考工具一样会保留父目录原有属性并补上 System；通用写入模式不记录属性回滚。`install` 会记录自己新增的文件夹属性，`uninstall` 只撤销这些新增位。

## Setup Factory (`Sidebar.suf`) 调用方式

把以下文件安装到 `%AppFolder%`：

```text
DesktopInit.exe
Resources.dll
```

安装文件后运行（Working Directory 可设为 `%AppFolder%`）：

```text
"%AppFolder%DesktopInit.exe" "%AppFolder%" --resources Resources.dll --quiet
```

卸载时，在 `Uninstall.exe` / 卸载文件被删除前运行：

```text
"%AppFolder%DesktopInit.exe" uninstall "%AppFolder%" --quiet
```

注意：`Resources.dll` 必须包含 `NativeResources.rc` 中 ID 101–106 的原生字符串资源，并且要安装到 `DesktopInit.exe` 能解析到的目标目录中。DesktopInit 会把 `Resources.dll` 解析成绝对路径写入 desktop.ini，确保 Explorer 的 `SHLoadIndirectString` 能定位资源模块。

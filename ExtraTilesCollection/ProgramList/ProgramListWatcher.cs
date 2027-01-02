using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace WindowsModern.ProgramList
{
	#region 数据模型

	/// <summary>
	/// 常用程序（开始菜单快捷方式或 Windows 8+ 的 Modern 应用）。
	/// 计数取自目标 exe（快捷方式）或 AUMID（Modern 应用）的 UserAssist 记录。
	/// </summary>
	public sealed class CommonProgram: IEquatable<CommonProgram>
	{
		/// <summary>快捷方式路径（.lnk），Modern 应用则是 AUMID。</summary>
		public string Path { get; private set; }

		/// <summary>快捷方式指向的目标（exe），Modern 应用为 null。</summary>
		public string TargetPath { get; internal set; }

		/// <summary>显示名称（开始菜单里的名字）。</summary>
		public string DisplayName { get; internal set; }

		/// <summary>是否为 Modern（Store/AppsFolder）应用。</summary>
		public bool IsModernApp { get; internal set; }

		public int RunCount { get; internal set; }
		public DateTime LastRunTime { get; internal set; }
		public int FocusCount { get; internal set; }
		public int FocusTimeMs { get; internal set; }

		/// <summary>按当前系统真实/经验模型计算的排序键（只读派生值，不是注册表原始计数）。</summary>
		public double RankScore { get; internal set; }

		public CommonProgram (string path)
		{
			Path = path;
		}

		// ========================================================
		// 懒加载：标题 / 图标
		// ========================================================
		private string _toolTip;
		private bool _toolTipResolved;
		private readonly object _toolTipLock = new object ();

		public string ToolTip
		{
			get
			{
				if (_toolTipResolved) return _toolTip;
				lock (_toolTipLock)
				{
					if (!_toolTipResolved)
					{
						_toolTip = !string.IsNullOrEmpty (DisplayName)
							? DisplayName
							: (ShellIcon.GetDisplayName (Path) ?? Path);
						_toolTipResolved = true;
					}
				}
				return _toolTip;
			}
		}

		public string Title
		{
			get { return ToolTip; }
		}

		private ImageSource _icon;
		private bool _iconResolved;
		private readonly object _iconLock = new object ();

		public ImageSource Icon
		{
			get
			{
				if (_iconResolved) return _icon;
				lock (_iconLock)
				{
					if (!_iconResolved)
					{
						_icon = ShellIcon.GetProgramIcon (this);
						_iconResolved = true;
					}
				}
				return _icon;
			}
		}

		// ========================================================
		// 交互
		// ========================================================

		/// <summary>左键：启动程序。失败返回 false。</summary>
		public bool OnLeftClick ()
		{
			if (string.IsNullOrEmpty (Path)) return false;
			try
			{
				if (IsModernApp)
				{
					Process.Start (new ProcessStartInfo ("explorer.exe", "shell:AppsFolder\\" + Path)
					{
						UseShellExecute = true
					});
					return true;
				}

				if (File.Exists (Path) || Directory.Exists (Path))
				{
					Process.Start (new ProcessStartInfo (Path) { UseShellExecute = true });
					return true;
				}
			}
			catch
			{
				// UAC 取消、文件被删除等
			}
			return false;
		}

		/// <summary>右键：在鼠标位置弹出 Shell 上下文菜单。</summary>
		public bool OnRightClick ()
		{
			return OnRightClick (IntPtr.Zero);
		}

		/// <summary>右键：指定 owner 窗口。</summary>
		public bool OnRightClick (IntPtr ownerWindow)
		{
			return ShellContextMenu.Show (this, ownerWindow);
		}

		// ========================================================
		// 相等性（不含 Icon / ToolTip）
		// ========================================================
		public bool HasSameUsageState (CommonProgram other)
		{
			if (other == null) return false;
			return RunCount == other.RunCount
				&& LastRunTime == other.LastRunTime
				&& FocusCount == other.FocusCount
				&& FocusTimeMs == other.FocusTimeMs
				&& RankScore.Equals (other.RankScore);
		}

		public bool Equals (CommonProgram other)
		{
			if (ReferenceEquals (this, other)) return true;
			if (other == null) return false;
			return string.Equals (Path, other.Path, StringComparison.OrdinalIgnoreCase)
				&& HasSameUsageState (other);
		}

		public override bool Equals (object obj)
		{
			return Equals (obj as CommonProgram);
		}

		public override int GetHashCode ()
		{
			return Path == null ? 0 : StringComparer.OrdinalIgnoreCase.GetHashCode (Path);
		}

		public override string ToString ()
		{
			return string.Format ("{0} (Run={1}, Last={2:yyyy-MM-dd HH:mm:ss})",
				DisplayName ?? System.IO.Path.GetFileName (Path), RunCount, LastRunTime);
		}
	}

	public enum MFUListChangeType { Added, Removed, Updated }

	public sealed class MFUListChange
	{
		public MFUListChangeType ChangeType { get; private set; }
		public CommonProgram Program { get; private set; }
		public CommonProgram PreviousState { get; private set; }

		internal MFUListChange (MFUListChangeType type, CommonProgram program, CommonProgram prev)
		{
			ChangeType = type;
			Program = program;
			PreviousState = prev;
		}
	}

	public sealed class MFUListChangedEventArgs: EventArgs
	{
		public IList<MFUListChange> Changes { get; private set; }
		public ReadOnlyCollection<CommonProgram> CurrentSnapshot { get; private set; }

		internal MFUListChangedEventArgs (IList<MFUListChange> changes, ReadOnlyCollection<CommonProgram> snapshot)
		{
			Changes = changes;
			CurrentSnapshot = snapshot;
		}
	}

	#endregion

	#region 快捷方式解析

	internal static class ShortcutReader
	{
		/// <summary>读取 .lnk 的目标路径（LinkInfo 的本地路径，优先 Unicode）。</summary>
		public static string GetTargetPath (string lnkPath)
		{
			string comTarget = ShellLinkCom.GetTargetPath (lnkPath);
			if (!string.IsNullOrEmpty (comTarget)) return comTarget;

			return GetTargetPathFromLinkInfo (lnkPath);
		}

		public static string GetTargetPathFromLinkInfo (string lnkPath)
		{
			try
			{
				byte [] data = File.ReadAllBytes (lnkPath);
				if (data.Length < 0x4C || BitConverter.ToUInt32 (data, 0) != 0x4C)
					return null;

				uint flags = BitConverter.ToUInt32 (data, 0x14);
				int offset = 0x4C;

				if ((flags & 0x01) != 0)
				{
					if (offset + 2 > data.Length) return null;
					offset += 2 + BitConverter.ToUInt16 (data, offset);
				}

				if ((flags & 0x02) == 0 || offset + 4 > data.Length)
					return null;

				int linkInfo = offset;
				int linkInfoSize = (int)BitConverter.ToUInt32 (data, linkInfo);
				if (linkInfoSize <= 0 || linkInfo + linkInfoSize > data.Length)
					return null;

				int headerSize = (int)BitConverter.ToUInt32 (data, linkInfo + 4);
				if (headerSize < 0x1C) return null;

				int localBase = (int)BitConverter.ToUInt32 (data, linkInfo + 16);
				int commonSuffix = (int)BitConverter.ToUInt32 (data, linkInfo + 24);

				int localBaseUnicode = headerSize >= 0x24 ? (int)BitConverter.ToUInt32 (data, linkInfo + 28) : 0;
				int commonSuffixUnicode = headerSize >= 0x24 ? (int)BitConverter.ToUInt32 (data, linkInfo + 32) : 0;

				string basePath = null;
				string suffix = null;

				if (localBaseUnicode > 0)
					basePath = ReadUnicodeZ (data, linkInfo + localBaseUnicode, linkInfo + linkInfoSize);
				if (basePath == null && localBase > 0)
					basePath = ReadAnsiZ (data, linkInfo + localBase, linkInfo + linkInfoSize);

				if (commonSuffixUnicode > 0)
					suffix = ReadUnicodeZ (data, linkInfo + commonSuffixUnicode, linkInfo + linkInfoSize);
				if (suffix == null && commonSuffix > 0)
					suffix = ReadAnsiZ (data, linkInfo + commonSuffix, linkInfo + linkInfoSize);

				if (basePath == null) return null;
				string result = basePath + (suffix ?? string.Empty);
				result = Environment.ExpandEnvironmentVariables (result);
				return result;
			}
			catch
			{
				return null;
			}
		}

		/// <summary>读取 .lnk 的 IconLocation（可能形如 "path,index"）。</summary>
		public static string GetIconLocation (string lnkPath)
		{
			string comIcon = ShellLinkCom.GetIconLocation (lnkPath);
			if (!string.IsNullOrEmpty (comIcon)) return comIcon;

			try
			{
				byte [] data = File.ReadAllBytes (lnkPath);
				if (data.Length < 0x4C || BitConverter.ToUInt32 (data, 0) != 0x4C)
					return null;

				uint flags = BitConverter.ToUInt32 (data, 0x14);
				int offset = 0x4C;

				if ((flags & 0x01) != 0)
					offset += 2 + BitConverter.ToUInt16 (data, offset);
				if ((flags & 0x02) != 0)
					offset += (int)BitConverter.ToUInt32 (data, offset);
				if ((flags & 0x04) != 0) offset = SkipCountedString (data, offset);
				if ((flags & 0x08) != 0) offset = SkipCountedString (data, offset);
				if ((flags & 0x10) != 0) offset = SkipCountedString (data, offset);
				if ((flags & 0x20) != 0) offset = SkipCountedString (data, offset);
				if ((flags & 0x40) == 0) return null;

				if (offset + 2 > data.Length) return null;
				int count = BitConverter.ToUInt16 (data, offset);
				offset += 2;
				if (count == 0 || offset + count * 2 > data.Length) return null;
				return Encoding.Unicode.GetString (data, offset, count * 2);
			}
			catch
			{
				return null;
			}
		}

		private static int SkipCountedString (byte [] data, int offset)
		{
			if (offset + 2 > data.Length) return data.Length;
			return offset + 2 + BitConverter.ToUInt16 (data, offset) * 2;
		}

		private static string ReadAnsiZ (byte [] data, int start, int limit)
		{
			if (start <= 0 || start >= limit) return null;
			int end = start;
			while (end < limit && data [end] != 0) end++;
			if (end <= start) return null;
			return Encoding.Default.GetString (data, start, end - start);
		}

		private static string ReadUnicodeZ (byte [] data, int start, int limit)
		{
			if (start <= 0 || start >= limit) return null;
			int end = start;
			while (end + 1 < limit && !(data [end] == 0 && data [end + 1] == 0)) end += 2;
			if (end <= start) return null;
			return Encoding.Unicode.GetString (data, start, end - start);
		}
	}

	#endregion

	#region UserAssist 读取

	internal sealed class UsageInfo
	{
		/// <summary>d1：Win7 的 RunCount；Vista 的可衰减持久分；XP 的原始运行计数 c；Win8+ 的第一计数通道。</summary>
		public int RunCount;

		/// <summary>d2：Win7 的 FocusCount；Win8+ 的第二计数通道（8.1 实测最常使用排名会随它变化）。</summary>
		public int FocusCount;

		/// <summary>d3：Win7 的 FocusTimeMs；Win8+ 的第三计数通道。</summary>
		public int FocusTimeMs;

		public DateTime LastRunTime;

		/// <summary>16 字节 legacy 记录 offset 0：XP 的行为权重代次 a / Vista 的 epoch 戳 d0。</summary>
		public int LegacyStamp;

		/// <summary>归一化 GUID；现代记录计算 Win7 归一化分时需要对应会话总计。</summary>
		public string Guid;

		/// <summary>ROT13 解码后的原始值名（保留 UEME_ 前缀，用于匹配 RUNPIDL 快捷方式记录）。</summary>
		public string DecodedName;

		public bool IsLegacy;

		/// <summary>平台对应的排序分；只是排名键，不改变注册表原始计数。</summary>
		public double RankScore;

		/// <summary>Win10 v5 记录 offset+0x10 起的 10 个历史 float 样本；注册表中通常全为 -1（未使用）。</summary>
		internal float [] History;

		/// <summary>Win10 v5 记录 offset+0x38 的历史环形索引；注册表持久化记录通常为 -1。</summary>
		internal int HistoryIndex;

		public bool HasUsage
		{
			get { return RunCount > 0 || FocusCount > 0 || FocusTimeMs > 0; }
		}
	}

	internal sealed class UsageTotals
	{
		public int Run;
		public int Focus;
		public int TimeMs;

		public bool IsUsable
		{
			get { return Run > 0 && Focus > 0 && TimeMs > 0; }
		}
	}

	/// <summary>
	/// 平台模型，声明顺序即退回优先级：高版本 → 低版本。
	/// 某项算法对当前记录不适用（缺格式/缺上下文）才进入下一项，最后退回原始 d1。
	/// </summary>
	/// <summary>
	/// Win10 shell32 IShellUserAssist 原生 UEM 评分上下文。
	/// 来源：每个 UEM GUID 下的 ROT13 值 UEME_CTLSESSION（1612 字节）及 72 字节程序记录。
	/// 字段名是反编译含义命名，不是微软公开文档名：
	///   session+0x004 -> helper+0x0c = TotalD1（d1 归一化分母）
	///   session+0x008 -> helper+0x10 = TotalD2（d2 归一化分母）
	///   session+0x00c -> helper+0x14 = Clock（会话时钟/权重）
	///   session+0x438 起为第3个 0x214 字节快照槽 {d1,d2,d3,wchar[name]}，原生 getter 用其前三 DWORD 作基准。
	/// 公式来自 shell32 FUN_18005b5b0 -> FUN_1800b3d84 -> FUN_1800b3edc/FUN_1800b7358/FUN_1800b6284。
	/// </summary>
	internal sealed class Win10UemContext
	{
		public const int SessionLength = 1612;
		// b6284: (float)helperT / 172800000.0f，上限 1.0f（172,800,000 = 2天毫秒）。
		private const float ClockPeriodMs = 172800000.0f;
		private static readonly float [] HistoryWeights = { 0.95f, 0.9f, 0.8f, 0.7f, 0.6f, 0.5f, 0.4f, 0.3f, 0.2f, 0.1f };

		public uint TotalD1;
		public uint TotalD2;
		public uint Clock;
		public uint RefD1;
		public uint RefD2;
		public uint RefD3;

		public bool IsUsable
		{
			get
			{
				if (Clock == 0) return false;
				if (TotalD1 == 0 && TotalD2 == 0) return false;
				return RefD1 > 0 || RefD2 > 0 || RefD3 > 0;
			}
		}

		internal static Win10UemContext Parse (byte [] data)
		{
			if (data == null || data.Length != SessionLength) return null;
			var c = new Win10UemContext
			{
				TotalD1 = BitConverter.ToUInt32 (data, 4),
				TotalD2 = BitConverter.ToUInt32 (data, 8),
				Clock = BitConverter.ToUInt32 (data, 12),
				RefD1 = BitConverter.ToUInt32 (data, 0x438),
				RefD2 = BitConverter.ToUInt32 (data, 0x43c),
				RefD3 = BitConverter.ToUInt32 (data, 0x440)
			};
			return c.IsUsable ? c : null;
		}

		/// <summary>shell32 FUN_1800b7358：用会话时钟/累计分母把 (d1,d2,d3) 合成同一量纲的权重和（单精度逐步舍入）。</summary>
		internal float Weighted (uint d1, uint d2, uint d3)
		{
			uint tick = Clock >= 1u ? Clock : 1u;
			float t = (float)tick;
			float factorD1 = TotalD1 == 0u ? 0.0f : t / (float)TotalD1;
			float factorD2 = TotalD2 == 0u ? 0.0f : t / (float)TotalD2;
			float value = (float)d1 * factorD1;
			value += (float)d3;
			float term2 = (float)d2 * factorD2;
			value += term2;
			return value;
		}

		/// <summary>
		/// 原生 getter 的最终 float：当前记录加权和 / 会话第3快照加权和，封顶 1；
		/// 再乘 min(Clock/172800000,1) 的衰减权重并除以带 10 项历史权重的归一化分母（持久化记录通常无历史）。
		/// </summary>
		internal float NativeFinal (UsageInfo info)
		{
			float numerator = Weighted (unchecked ((uint)info.RunCount), unchecked ((uint)info.FocusCount), unchecked ((uint)info.FocusTimeMs));
			float denominator = Weighted (RefD1, RefD2, RefD3);
			float ratio = 0.0f;
			if (denominator != 0.0f)
				ratio = (float)((double)numerator / (double)denominator);
			if (ratio > 1.0f) ratio = 1.0f;

			float clockWeight = (float)Clock / ClockPeriodMs;
			if (clockWeight > 1.0f) clockWeight = 1.0f;
			float value = clockWeight * ratio;
			float divisor = 1.0f;
			if (info.HistoryIndex >= 0 && info.HistoryIndex < 10 && info.History != null)
			{
				int index = info.HistoryIndex;
				for (int j = 0; j < 10; j++)
				{
					float sample = info.History [index];
					if (sample < 0.0f) break;
					float w = HistoryWeights [j];
					divisor += w;
					value += w * sample;
					index--;
					if (index < 0) index = 9;
				}
			}
			return divisor != 0.0f ? value / divisor : value;
		}

		/// <summary>AppResolver FUN_1800478d0 的量化：int(finalFloat * 1000.0f)，排序用整数 points。</summary>
		internal double NativePoints (UsageInfo info)
		{
			float scaled = NativeFinal (info) * 1000.0f;
			return scaled <= 0.0f ? 0.0 : (double)(int)scaled;
		}
	}

	internal enum UsageRankingModel
	{
		Windows10AppResolver = 0,
		Windows81Heuristic = 1,
		Windows7Normalized = 2,
		WindowsVistaDecay = 3,
		WindowsXpWeighted = 4,
		RawFallback = 5
	}

	/// <summary>
	/// 读取并解释 UserAssist。按真实系统版本选择对应模型；模型不适用时严格从高版本向低版本退回
	/// （Win10 → Win8.1 → Win7 → Vista → XP → 原始 d1）。详见 MFUList/RE 下的各专项逆向报告。
	///
	///   Win10  : shell32 IShellUserAssist 原生 UEM 评分：d1/d2/d3 按同 GUID 的 1612 字节 UEME_CTLSESSION 归一化，
	///            乘会话时钟权重，返回 AppResolver 实际比较的 int(finalFloat*1000) points（NativePoints）。
	///            缺 1612 字节会话/上下文损坏时才退到 Win8.1 代理。
	///   Win8.1 : 72 字节多通道记录的经验代理分 d1 + 0.8*d2 + 0.000022*d3(ms)。这是拟合值不是微软公式。
	///   Win7   : 72 字节记录的归一化分 d1/totalRun + d2/totalFocus + d3/totalFocusTime，总计取同 GUID 的
	///            UEME_CTLSESSION。没有可用总计则继续向 Vista → XP 尝试（对 72 字节记录均不适用），最终原始 d1。
	///   Vista  : 16 字节 legacy 记录的只读年龄衰减 Decay(d1, epoch-d0)，扫描器再对同一程序项 exe/lnk 求和。
	///   XP     : 16 字节 legacy 记录的实测行为模型 floor(c * w(a))，a=offset0，c=offset4；不是裸计数。
	///   Fallback: 所有适配该记录格式/上下文的模型都不可用时，仅保留原始 d1，不跨到更高版本模型。
	/// 这些计算全部只读，不修改注册表。
	/// </summary>
	internal static class UserAssistReader
	{
		public const string RootPath = @"Software\Microsoft\Windows\CurrentVersion\Explorer\UserAssist";
		private const string XpExecutableGuid = "75048700-EF1F-11D0-9888-006097DEACF9";

		// Vista browseui.dll FUN_72ec113f/FUN_72ebb272 的三张真实表（SP2 x86）。
		private static readonly uint [] VistaThresholds = { 3u, 6u, 9u, 12u, 17u, 23u, 29u, 31u, UInt32.MaxValue };
		private static readonly int [] VistaPercents = { 0, 0, 0, 25, 25, 50, 75, 100, 100 };
		private static readonly int [] VistaMinimums = { 1, 1, 1, 2, 3, 4, 5, 0, 0 };

		[StructLayout (LayoutKind.Sequential, CharSet = CharSet.Unicode)]
		private struct OSVERSIONINFOW
		{
			public uint dwOSVersionInfoSize;
			public uint dwMajorVersion;
			public uint dwMinorVersion;
			public uint dwBuildNumber;
			public uint dwPlatformId;
			[MarshalAs (UnmanagedType.ByValTStr, SizeConst = 128)]
			public string szCSDVersion;
		}

		[DllImport ("ntdll.dll")]
		private static extern int RtlGetVersion (ref OSVERSIONINFOW versionInfo);

		/// <summary>
		/// 取真实 NT 版本。.NET 4 的 Environment.OSVersion 在 Win10 上实测会因兼容层返回 6.2.9200，
		/// 不足以为 Win10/Win8.1 分流；RtlGetVersion 不受 shim 影响，失败才退回 Environment.OSVersion。
		/// </summary>
		internal static Version OsVersion
		{
			get
			{
				try
				{
					var vi = new OSVERSIONINFOW ();
					vi.dwOSVersionInfoSize = (uint)Marshal.SizeOf (typeof (OSVERSIONINFOW));
					if (RtlGetVersion (ref vi) == 0 && vi.dwMajorVersion > 0)
						return new Version ((int)vi.dwMajorVersion, (int)vi.dwMinorVersion, (int)vi.dwBuildNumber);
				}
				catch
				{
				}
				return Environment.OSVersion.Version;
			}
		}

		/// <summary>当前系统可用的最高优先模型（退出的起点）。</summary>
		public static UsageRankingModel Model
		{
			get { return GetModel (OsVersion); }
		}

		private static UsageRankingModel GetModel (Version version)
		{
			if (version.Major >= 10) return UsageRankingModel.Windows10AppResolver;
			if (version.Major == 6 && version.Minor >= 3) return UsageRankingModel.Windows81Heuristic;
			// Win8.0(6.2) 没有单独实测出的原生权重；与 8.1 同为 72 字节多通道记录，暂共用 8.1 代理，不用 Win7 总计硬套。
			if (version.Major == 6 && version.Minor == 2) return UsageRankingModel.Windows81Heuristic;
			if (version.Major == 6 && version.Minor == 1) return UsageRankingModel.Windows7Normalized;
			if (version.Major == 6 && version.Minor == 0) return UsageRankingModel.WindowsVistaDecay;
			if (version.Major == 5 && version.Minor >= 1) return UsageRankingModel.WindowsXpWeighted;
			return UsageRankingModel.RawFallback;
		}

		public static Dictionary<string, UsageInfo> ReadAll ()
		{
			var raw = new List<UsageInfo> ();
			var totals = new Dictionary<string, UsageTotals> (StringComparer.OrdinalIgnoreCase);
			var uemContexts = new Dictionary<string, Win10UemContext> (StringComparer.OrdinalIgnoreCase);
			int vistaEpoch = -1;

			try
			{
				using (RegistryKey root = Registry.CurrentUser.OpenSubKey (RootPath))
				{
					if (root == null) return new Dictionary<string, UsageInfo> (StringComparer.OrdinalIgnoreCase);

					foreach (string guidName in root.GetSubKeyNames ())
					{
						using (RegistryKey guidKey = root.OpenSubKey (guidName))
						{
							if (guidKey == null) continue;
							using (RegistryKey countKey = guidKey.OpenSubKey ("Count"))
							{
								if (countKey == null) continue;
								ReadCountKey (countKey, NormalizeGuid (guidName), raw, totals, uemContexts, ref vistaEpoch);
							}
						}
					}
				}
			}
			catch
			{
			}

			UsageRankingModel model = GetModel (OsVersion);
			foreach (UsageInfo info in raw)
				info.RankScore = ComputeScore (info, totals, uemContexts, vistaEpoch, model);

			var result = new Dictionary<string, UsageInfo> (StringComparer.OrdinalIgnoreCase);
			foreach (UsageInfo info in raw)
			{
				if (!info.HasUsage || string.IsNullOrEmpty (info.DecodedName)) continue;
				string key = StripUsagePrefix (info.DecodedName);
				if (string.IsNullOrEmpty (key)) continue;

				UsageInfo existing;
				if (!result.TryGetValue (key, out existing))
				{
					result [key] = info;
				}
				else
				{
					if (info.RunCount > existing.RunCount) existing.RunCount = info.RunCount;
					if (info.LastRunTime > existing.LastRunTime) existing.LastRunTime = info.LastRunTime;
					if (info.FocusCount > existing.FocusCount) existing.FocusCount = info.FocusCount;
					if (info.FocusTimeMs > existing.FocusTimeMs) existing.FocusTimeMs = info.FocusTimeMs;
					if (info.RankScore > existing.RankScore) existing.RankScore = info.RankScore;
				}
			}
			return result;
		}

		private static void ReadCountKey (RegistryKey countKey, string guid, List<UsageInfo> raw,
			Dictionary<string, UsageTotals> totals, Dictionary<string, Win10UemContext> uemContexts, ref int vistaEpoch)
		{
			foreach (string valueName in countKey.GetValueNames ())
			{
				try
				{
					string decoded = Rot13 (valueName);
					byte [] data = countKey.GetValue (valueName, null, RegistryValueOptions.DoNotExpandEnvironmentNames) as byte [];
					if (data == null || data.Length < 8) continue;

					if (string.Equals (decoded, "UEME_CTLSESSION", StringComparison.OrdinalIgnoreCase))
					{
						// Vista 可执行 GUID 下的 8 字节会话值是 d0 的当前 epoch（高 DWORD）。
						if (data.Length == 8 && string.Equals (guid, XpExecutableGuid, StringComparison.OrdinalIgnoreCase))
							vistaEpoch = BitConverter.ToInt32 (data, 4);

						// Win7 的 16 字节会话总计；Win8+ 的头只是 1612 字节新结构的一部分，不能当 Win7 总计用。
						// Win10：1612 字节 UEME_CTLSESSION 同时承载原生 UEM 归一化上下文（按 GUID 独立）。
						if (data.Length == Win10UemContext.SessionLength && uemContexts != null)
						{
							Win10UemContext uem = Win10UemContext.Parse (data);
							if (uem != null) uemContexts [guid] = uem;
						}

						if (data.Length == 16)
						{
							var t = new UsageTotals
							{
								Run = BitConverter.ToInt32 (data, 4),
								Focus = BitConverter.ToInt32 (data, 8),
								TimeMs = BitConverter.ToInt32 (data, 12)
							};
							if (t.IsUsable) totals [guid] = t;
						}
						continue;
					}

					if (decoded.StartsWith ("UEME_CTLCUACount", StringComparison.OrdinalIgnoreCase))
						continue;

					UsageInfo info = null;
					if (data.Length == 16) info = ParseLegacy (data);
					else if (data.Length == 72) info = ParseModern (data);
					if (info == null || !info.HasUsage) continue;

					info.Guid = guid;
					info.DecodedName = decoded;
					raw.Add (info);
				}
				catch
				{
				}
			}
		}

		private static UsageInfo ParseLegacy (byte [] data)
		{
			var info = new UsageInfo ();
			info.IsLegacy = true;
			info.LegacyStamp = BitConverter.ToInt32 (data, 0);
			info.RunCount = BitConverter.ToInt32 (data, 4);
			long ft = BitConverter.ToInt64 (data, 8);
			if (ft > 0) info.LastRunTime = DateTime.FromFileTimeUtc (ft).ToLocalTime ();
			return info;
		}

		private static UsageInfo ParseModern (byte [] data)
		{
			var info = new UsageInfo ();
			info.IsLegacy = false;
			info.RunCount = BitConverter.ToInt32 (data, 4);
			info.FocusCount = BitConverter.ToInt32 (data, 8);
			info.FocusTimeMs = BitConverter.ToInt32 (data, 12);
			// Win10 原生评分把 offset+0x10 的 10 个 float 当历史样本；index 在 +0x38。
			info.HistoryIndex = BitConverter.ToInt32 (data, 0x38);
			if (info.HistoryIndex >= 0 && info.HistoryIndex < 10)
			{
				info.History = new float [10];
				for (int i = 0; i < 10; i++) info.History [i] = BitConverter.ToSingle (data, 0x10 + i * 4);
			}
			long ft = BitConverter.ToInt64 (data, 60);
			if (ft > 0) info.LastRunTime = DateTime.FromFileTimeUtc (ft).ToLocalTime ();
			return info;
		}

		/// <summary>按当前系统模型开始，逐级向低版本退回计算排序键。internal 以便于隔离测试。</summary>
		internal static double ComputeScore (UsageInfo info, Dictionary<string, UsageTotals> totals, int vistaEpoch, UsageRankingModel model)
		{
			return ComputeScore (info, totals, null, vistaEpoch, model);
		}

		internal static double ComputeScore (UsageInfo info, Dictionary<string, UsageTotals> totals, Dictionary<string, Win10UemContext> uemContexts,
			int vistaEpoch, UsageRankingModel model)
		{
			if (info == null || !info.HasUsage) return 0.0;
			for (int stage = (int)model; stage < (int)UsageRankingModel.RawFallback; stage++)
			{
				double score;
				if (TryScore ((UsageRankingModel)stage, info, totals, uemContexts, vistaEpoch, model, out score))
					return score;
			}
			return RawCountScore (info);
		}

		private static bool TryScore (UsageRankingModel stage, UsageInfo info, Dictionary<string, UsageTotals> totals,
			Dictionary<string, Win10UemContext> uemContexts, int vistaEpoch, UsageRankingModel ceiling, out double score)
		{
			switch (stage)
			{
				case UsageRankingModel.Windows10AppResolver:
					return TryScoreWin10 (info, uemContexts, out score);
				case UsageRankingModel.Windows81Heuristic:
					return TryScoreWin81 (info, out score);
				case UsageRankingModel.Windows7Normalized:
					return TryScoreWin7 (info, totals, out score);
				case UsageRankingModel.WindowsVistaDecay:
					return TryScoreVista (info, vistaEpoch, out score);
				case UsageRankingModel.WindowsXpWeighted:
					return TryScoreXp (info, ceiling, out score);
				default:
					score = 0.0;
					return false;
			}
		}

		/// <summary>
		/// Win10 原生模型：72 字节 UEM/UserAssist 记录 + 同 GUID 的 1612 字节会话上下文。
		/// 反编译 shell32 得到完整公式（见 WIN10-NATIVE-UEM-SCORING.md）：
		///   Weighted(d)=d1*(T/TotalD1)+d2*(T/TotalD2)+d3（单精度，T=max(1,Clock)）
		///   base=min(1, Weighted(record)/Weighted(sessionRef[2]))
		///   final=min(1,Clock/172800000)*base / historyNormalizer
		/// 返回 AppResolver 实际比较的整数 points=int(final*1000)；缺失/损坏会话上下文时返回 false，
		/// 由上层继续向 Win8.1 代理退回。只使用 T 为正、归一化基准非零的上下文。
		/// </summary>
		private static bool TryScoreWin10 (UsageInfo info, Dictionary<string, Win10UemContext> uemContexts, out double score)
		{
			score = 0.0;
			if (info == null || info.IsLegacy || uemContexts == null || string.IsNullOrEmpty (info.Guid)) return false;
			Win10UemContext ctx;
			if (!uemContexts.TryGetValue (info.Guid, out ctx) || ctx == null || !ctx.IsUsable) return false;
			if (ctx.Weighted (ctx.RefD1, ctx.RefD2, ctx.RefD3) == 0.0f) return false;
			score = ctx.NativePoints (info);
			return true;
		}

		/// <summary>Win8.1：72 字节多通道记录，使用 8.1 实测拟合的代理分；仅对现代格式适用。</summary>
		private static bool TryScoreWin81 (UsageInfo info, out double score)
		{
			if (info.IsLegacy)
			{
				score = 0.0;
				return false;
			}
			score = ModernHeuristicScore (info.RunCount, info.FocusCount, info.FocusTimeMs);
			return true;
		}

		/// <summary>Win7：只对同时具备 72 字节记录和同 GUID 可用会话总计的程序生效。</summary>
		private static bool TryScoreWin7 (UsageInfo info, Dictionary<string, UsageTotals> totals, out double score)
		{
			score = 0.0;
			if (info.IsLegacy || totals == null || string.IsNullOrEmpty (info.Guid)) return false;
			UsageTotals t;
			if (!totals.TryGetValue (info.Guid, out t) || t == null || !t.IsUsable) return false;
			score = (double)info.RunCount / t.Run + (double)info.FocusCount / t.Focus + (double)info.FocusTimeMs / t.TimeMs;
			return true;
		}

		/// <summary>Vista：16 字节 legacy 记录且读到可执行 GUID 的当前 epoch 才可衰减；衰减到 0 是有效结论，不再退到 XP。</summary>
		private static bool TryScoreVista (UsageInfo info, int vistaEpoch, out double score)
		{
			score = 0.0;
			if (!info.IsLegacy || vistaEpoch < 0) return false;
			score = DecayVista (info.RunCount, unchecked ((uint)(vistaEpoch - info.LegacyStamp)));
			return true;
		}

		/// <summary>
		/// XP：16 字节 legacy 记录。真实 XP 上 a=14+ 的未来代次是无有效分的合法结论；
		/// 但在更高版本系统上只是向下兼容旧记录时，epoch/代次不在 0..13 的 Vista 戳不应硬套 XP 权重，继续退到原始 d1。
		/// </summary>
		private static bool TryScoreXp (UsageInfo info, UsageRankingModel ceiling, out double score)
		{
			score = 0.0;
			if (!info.IsLegacy) return false;
			if (ceiling != UsageRankingModel.WindowsXpWeighted && (info.LegacyStamp < 0 || info.LegacyStamp > 13)) return false;
			score = XpWeightedScore (info.RunCount, info.LegacyStamp);
			return true;
		}

		/// <summary>最终退路：所有平台模型都不适用时保留原始运行计数 d1（非负），不再借用更高版本算法。</summary>
		internal static double RawCountScore (UsageInfo info)
		{
			return info == null ? 0.0 : Math.Max (0, info.RunCount);
		}

		/// <summary>
		/// XP 真实菜单的受控行为模型：score=floor(c*w(a))。权重是测量区间内的代表值，并非静态还原的精确常量。
		/// 新记录 a=13,c=6；a=14以上为无效未来代次（实测会被系统清理），不参与排名。
		/// </summary>
		internal static double XpWeightedScore (int count, int stamp)
		{
			if (count <= 0) return 0.0;
			double weight;
			if (stamp <= 1) weight = 1.0;
			else if (stamp <= 4) weight = 1.28;
			else if (stamp <= 7) weight = 1.375;
			else if (stamp <= 10) weight = 1.48;
			else if (stamp <= 13) weight = 1.61;
			else return 0.0;
			return Math.Floor (count * weight);
		}

		/// <summary>
		/// Vista SP2 browseui 的整数衰减循环。只读有效分；不 +1、无6分下限。
		/// </summary>
		internal static int DecayVista (int storedScore, uint age)
		{
			if (storedScore <= 0) return 0;
			long value = storedScore;
			for (int i = 0; i < VistaThresholds.Length; i++)
			{
				if (age < VistaThresholds [i]) break;
				long cut = ((long)VistaPercents [i] * value) / 100L;
				if (cut < VistaMinimums [i]) cut = VistaMinimums [i];
				value -= cut;
				if (value < 0) value = 0;
				if (value == 0) break;
			}
			return (int)value;
		}

		/// <summary>
		/// Win8.1 现代 Apps 的实测拟合代理（不是原生公式）：d1 + 约0.8*d2 + 约0.000022*d3(ms)。
		/// 用于避免 d1=0 但 d2/d3>0 的 Modern 记录全部消失；10 的原生扩展分不可得时也退到这一个较低版本模型。
		/// 它不能解释仅存于 F4/快捷方式的条目；UI 中不应把它标成精确系统分数。
		/// </summary>
		internal static double ModernHeuristicScore (int d1, int d2, int d3)
		{
			double a = Math.Max (0, d1);
			double b = Math.Max (0, d2);
			double c = Math.Max (0, d3);
			return a + 0.8 * b + 0.000022 * c;
		}

		private static string StripUsagePrefix (string decoded)
		{
			const string runPath = "UEME_RUNPATH:";
			const string runPidl = "UEME_RUNPIDL:";
			if (decoded.StartsWith (runPath, StringComparison.OrdinalIgnoreCase))
				return decoded.Substring (runPath.Length);
			if (decoded.StartsWith (runPidl, StringComparison.OrdinalIgnoreCase))
				return decoded.Substring (runPidl.Length);
			if (decoded.StartsWith ("UEME_", StringComparison.OrdinalIgnoreCase))
				return null; // 裸 UEME_RUNPATH/UEME_UISCUT 等内部汇总，不是程序项
			return decoded;
		}

		private static string NormalizeGuid (string guid)
		{
			return (guid ?? string.Empty).Trim ().Trim ('{', '}').ToUpperInvariant ();
		}

		private static string Rot13 (string input)
		{
			var sb = new StringBuilder (input.Length);
			foreach (char c in input)
			{
				if (c >= 'a' && c <= 'z') sb.Append ((char)((c - 'a' + 13) % 26 + 'a'));
				else if (c >= 'A' && c <= 'Z') sb.Append ((char)((c - 'A' + 13) % 26 + 'A'));
				else sb.Append (c);
			}
			return sb.ToString ();
		}

		private static UsageInfo PickBest (UsageInfo best, UsageInfo candidate)
		{
			if (candidate == null || !candidate.HasUsage) return best;
			if (best == null || candidate.RankScore > best.RankScore) return candidate;
			return best;
		}

		/// <summary>按解码后的完整应用标识精确匹配（不按文件名回退），供 Win10 AppUserModel.ID 映射使用。</summary>
		internal static UsageInfo FindExact (Dictionary<string, UsageInfo> map, string key)
		{
			if (map == null || string.IsNullOrEmpty (key)) return null;
			UsageInfo info;
			return map.TryGetValue (key, out info) && info != null && info.HasUsage ? info : null;
		}

		public static UsageInfo Find (Dictionary<string, UsageInfo> map, string path)
		{
			if (map == null || string.IsNullOrEmpty (path)) return null;

			UsageInfo info;
			if (map.TryGetValue (path, out info)) return info;

			string fileName = null;
			try { fileName = System.IO.Path.GetFileName (path); }
			catch { }
			if (string.IsNullOrEmpty (fileName)) return null;

			UsageInfo best = null;
			foreach (var kv in map)
			{
				string name = null;
				try { name = System.IO.Path.GetFileName (kv.Key); }
				catch { }
				if (!string.Equals (name, fileName, StringComparison.OrdinalIgnoreCase))
					continue;
				best = PickBest (best, kv.Value);
			}
			return best;
		}

		/// <summary>匹配 UEME_RUNPIDL 解码出的快捷方式记录（如 %csidl2%\...\Calculator.lnk），按 .lnk 文件名比较。</summary>
		public static UsageInfo FindShortcutRecord (Dictionary<string, UsageInfo> map, string lnkPath)
		{
			if (map == null || string.IsNullOrEmpty (lnkPath)) return null;
			UsageInfo exact;
			if (map.TryGetValue (lnkPath, out exact)) return exact;

			string fileName = null;
			try { fileName = System.IO.Path.GetFileName (lnkPath); }
			catch { }
			if (string.IsNullOrEmpty (fileName) || !fileName.EndsWith (".lnk", StringComparison.OrdinalIgnoreCase)) return null;

			UsageInfo best = null;
			foreach (var kv in map)
			{
				string name = null;
				try { name = System.IO.Path.GetFileName (kv.Key); }
				catch { }
				if (!string.Equals (name, fileName, StringComparison.OrdinalIgnoreCase)) continue;
				best = PickBest (best, kv.Value);
			}
			return best;
		}
	}

	#endregion

	#region Shell 图标与显示名

	internal static class ShellIcon
	{
		private const uint SHGFI_ICON = 0x100;
		private const uint SHGFI_LARGEICON = 0x0;
		private const uint SHGFI_DISPLAYNAME = 0x200;
		private const uint SHGFI_PIDL = 0x8;

		[StructLayout (LayoutKind.Sequential, CharSet = CharSet.Unicode)]
		private struct SHFILEINFO
		{
			public IntPtr hIcon;
			public int iIcon;
			public uint dwAttributes;
			[MarshalAs (UnmanagedType.ByValTStr, SizeConst = 260)]
			public string szDisplayName;
			[MarshalAs (UnmanagedType.ByValTStr, SizeConst = 80)]
			public string szTypeName;
		}

		[DllImport ("shell32.dll", CharSet = CharSet.Unicode)]
		private static extern IntPtr SHGetFileInfo (string pszPath, uint dwFileAttributes, ref SHFILEINFO psfi, uint cbFileInfo, uint uFlags);

		[DllImport ("shell32.dll", CharSet = CharSet.Unicode)]
		private static extern IntPtr SHGetFileInfo (IntPtr pidl, uint dwFileAttributes, ref SHFILEINFO psfi, uint cbFileInfo, uint uFlags);

		[DllImport ("shell32.dll", CharSet = CharSet.Unicode)]
		private static extern int SHParseDisplayName ([MarshalAs (UnmanagedType.LPWStr)] string pszName, IntPtr pbc, out IntPtr ppidl, uint sfgaoIn, out uint psfgaoOut);

		[DllImport ("shell32.dll")]
		private static extern void ILFree (IntPtr pidl);

		[DllImport ("user32.dll")]
		private static extern bool DestroyIcon (IntPtr hIcon);

		public static string GetDisplayName (string path)
		{
			if (string.IsNullOrEmpty (path)) return null;
			try
			{
				var info = new SHFILEINFO ();
				uint flags = SHGFI_DISPLAYNAME;
				if (!File.Exists (path) && !Directory.Exists (path))
					flags |= 0x10; // SHGFI_USEFILEATTRIBUTES
				IntPtr result = SHGetFileInfo (path, 0, ref info, (uint)Marshal.SizeOf (typeof (SHFILEINFO)), flags);
				if (result != IntPtr.Zero && !string.IsNullOrEmpty (info.szDisplayName))
					return info.szDisplayName;
			}
			catch
			{
			}
			try { return System.IO.Path.GetFileNameWithoutExtension (path); }
			catch { return path; }
		}

		[DllImport ("shell32.dll", CharSet = CharSet.Unicode)]
		private static extern uint ExtractIconEx (string lpszFile, int nIconIndex, IntPtr [] phiconLarge, IntPtr [] phiconSmall, uint nIcons);

		/// <summary>快捷方式优先用自身的 IconLocation（desktop.ini/自定义图标），再退回目标 exe。</summary>
		public static ImageSource GetProgramIcon (CommonProgram program)
		{
			if (program == null) return null;
			if (program.IsModernApp) return GetIcon (program.Path, true);

			string iconLocation = ShortcutReader.GetIconLocation (program.Path);
			if (!string.IsNullOrEmpty (iconLocation))
			{
				string file = iconLocation;
				int index = 0;
				int comma = iconLocation.LastIndexOf (',');
				if (comma > 0)
				{
					file = iconLocation.Substring (0, comma).Trim ().Trim ('"');
					int.TryParse (iconLocation.Substring (comma + 1).Trim (), out index);
				}
				file = Environment.ExpandEnvironmentVariables (file);

				if (!string.IsNullOrEmpty (file) && File.Exists (file))
				{
					var buffer = new IntPtr [1];
					try
					{
						if (ExtractIconEx (file, index, buffer, null, 1) > 0 && buffer [0] != IntPtr.Zero)
						{
							ImageSource source = FromHIcon (buffer [0]);
							if (source != null) return source;
						}
					}
					finally
					{
						if (buffer [0] != IntPtr.Zero) DestroyIcon (buffer [0]);
					}
				}
			}

			ImageSource icon = GetIcon (program.TargetPath, false);
			if (icon != null) return icon;
			return GetIcon (program.Path, false);
		}

		private static ImageSource FromHIcon (IntPtr hIcon)
		{
			try
			{
				BitmapSource source = Imaging.CreateBitmapSourceFromHIcon (hIcon, Int32Rect.Empty,
					BitmapSizeOptions.FromEmptyOptions ());
				if (source != null) source.Freeze ();
				return source;
			}
			catch
			{
				return null;
			}
		}

		public static ImageSource GetIcon (string path, bool modernApp)
		{
			if (string.IsNullOrEmpty (path)) return null;

			IntPtr hIcon = IntPtr.Zero;
			IntPtr pidl = IntPtr.Zero;
			try
			{
				if (modernApp)
				{
					// Win10 UWP：经 shell:AppsFolder PIDL 询问 Shell，返回的是系统渲染的现代应用图标
					// （包清单 Square44x44Logo 资源合成到主题色方板）；不直接 ExtractIconEx 包内 exe。
					uint attributes;
					string parse = "shell:AppsFolder\\" + path;
					if (SHParseDisplayName (parse, IntPtr.Zero, out pidl, 0, out attributes) == 0 && pidl != IntPtr.Zero)
					{
						var info = new SHFILEINFO ();
						if (SHGetFileInfo (pidl, 0, ref info, (uint)Marshal.SizeOf (typeof (SHFILEINFO)),
								SHGFI_PIDL | SHGFI_ICON | SHGFI_LARGEICON) != IntPtr.Zero)
							hIcon = info.hIcon;
					}
				}
				else
				{
					var info = new SHFILEINFO ();
					uint attributes = File.Exists (path) || Directory.Exists (path) ? 0u : 0x80u;
					if (SHGetFileInfo (path, attributes, ref info, (uint)Marshal.SizeOf (typeof (SHFILEINFO)),
							SHGFI_ICON | SHGFI_LARGEICON) != IntPtr.Zero)
						hIcon = info.hIcon;
				}

				if (hIcon != IntPtr.Zero)
					return FromHIcon (hIcon);
			}
			catch
			{
			}
			finally
			{
				if (hIcon != IntPtr.Zero) DestroyIcon (hIcon);
				if (pidl != IntPtr.Zero) ILFree (pidl);
			}
			return null;
		}
	}

	#endregion

	/// <summary>
	/// 读取 .lnk 的 System.AppUserModel.ID（PKEY_AppUserModel_ID = {9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3}, pid 5）。
	/// Win10 Start/AppResolver 用这个显式 AppID 关联 CEB UEM 原生使用统计；例如 Word.lnk -> Microsoft.Office.WINWORD.EXE.15，
	/// Chrome -> Chrome，Edge -> MSEdge。读取仅用于原生 Win10 适配，失败返回 null 继续走 exe 目标匹配。
	/// </summary>
	internal static class ShellLinkAppIdReader
	{
		[ComImport]
		[Guid ("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99")]
		[InterfaceType (ComInterfaceType.InterfaceIsIUnknown)]
		private interface IPropertyStore
		{
			[PreserveSig] int GetCount (out uint cProps);
			[PreserveSig] int GetAt (uint iProp, IntPtr pkey);
			[PreserveSig] int GetValue (IntPtr key, IntPtr pv);
			[PreserveSig] int SetValue (IntPtr key, IntPtr pv);
			[PreserveSig] int Commit ();
		}

		[DllImport ("shell32.dll", CharSet = CharSet.Unicode)]
		private static extern int SHGetPropertyStoreFromParsingName ([MarshalAs (UnmanagedType.LPWStr)] string pszPath, IntPtr pbc, uint flags, ref Guid riid,
			[MarshalAs (UnmanagedType.Interface)] out IPropertyStore store);

		[DllImport ("ole32.dll")]
		private static extern int PropVariantClear (IntPtr pv);

		private static readonly Guid AppUserModelFmtid = new Guid ("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3");

		public static string TryRead (string lnkPath)
		{
			if (string.IsNullOrEmpty (lnkPath)) return null;
			IPropertyStore store = null;
			IntPtr key = IntPtr.Zero;
			IntPtr pv = IntPtr.Zero;
			try
			{
				Guid riid = typeof (IPropertyStore).GUID;
				if (SHGetPropertyStoreFromParsingName (lnkPath, IntPtr.Zero, 0, ref riid, out store) != 0 || store == null) return null;
				key = Marshal.AllocHGlobal (24);
				pv = Marshal.AllocHGlobal (32);
				for (int i = 0; i < 24; i++) Marshal.WriteByte (key, i, 0);
				byte [] fmtid = AppUserModelFmtid.ToByteArray ();
				for (int i = 0; i < 16; i++) Marshal.WriteByte (key, i, fmtid [i]);
				Marshal.WriteInt32 (key, 16, 5); // pid 5 = PKEY_AppUserModel_ID
				for (int i = 0; i < 32; i++) Marshal.WriteByte (pv, i, 0);
				if (store.GetValue (key, pv) != 0) return null;
				short vt = Marshal.ReadInt16 (pv, 0);
				if (vt != 31) return null; // VT_LPWSTR
				IntPtr ptr = Marshal.ReadIntPtr (pv, 8);
				if (ptr == IntPtr.Zero) return null;
				string value = Marshal.PtrToStringUni (ptr);
				return string.IsNullOrWhiteSpace (value) ? null : value;
			}
			catch
			{
				return null;
			}
			finally
			{
				if (pv != IntPtr.Zero) { try { PropVariantClear (pv); } catch { } Marshal.FreeHGlobal (pv); }
				if (key != IntPtr.Zero) Marshal.FreeHGlobal (key);
				if (store != null) { try { Marshal.FinalReleaseComObject (store); } catch { } }
			}
		}
	}

	#region 开始菜单快捷方式扫描

	internal static class StartMenuScanner
	{
		public static List<CommonProgram> Scan (Dictionary<string, UsageInfo> usage)
		{
			var result = new List<CommonProgram> ();
			var seenTargets = new HashSet<string> (StringComparer.OrdinalIgnoreCase);
			UsageRankingModel model = UserAssistReader.Model;
			bool win10Native = model == UsageRankingModel.Windows10AppResolver;

			foreach (string dir in GetStartMenuFolders ())
			{
				if (string.IsNullOrEmpty (dir) || !Directory.Exists (dir)) continue;

				var files = new List<string> ();
				CollectShortcuts (dir, files);

				foreach (string lnk in files)
				{
					string target = ShortcutReader.GetTargetPath (lnk);
					UsageInfo exeInfo = null;

					if (win10Native)
					{
						// Win10 AppResolver 的原生统计键是 AppUserModel.ID（快捷方式属性），不是 .lnk 自身的使用次数。
						string appId = ShellLinkAppIdReader.TryRead (lnk);
						// 打包应用（AUMID 带 !）由 ModernAppScanner 经 AppsFolder 统一提供；这里跳过经典 UWP 跳板快捷方式避免重复。
						if (!string.IsNullOrEmpty (appId) && appId.IndexOf ('!') >= 0) continue;
						// AppID 必须精确匹配；不能用目标 explorer.exe 泛化，否则以 explorer.exe 打开文件夹的工具快捷方式会被误认成资源管理器。
						exeInfo = UserAssistReader.FindExact (usage, appId);

						// 没有显式 AppID 的记录（如 Notepad）再按目标 exe 精确/同名匹配 CEB 统计。
						if (exeInfo == null && !string.IsNullOrEmpty (target)) exeInfo = UserAssistReader.Find (usage, target);
					}
					else
					{
						if (string.IsNullOrEmpty (target)) continue;
						exeInfo = UserAssistReader.Find (usage, target);
					}
					if (exeInfo != null && !exeInfo.HasUsage) exeInfo = null;

					UsageInfo shortcutInfo = UserAssistReader.FindShortcutRecord (usage, lnk);
					if (shortcutInfo != null && !shortcutInfo.HasUsage) shortcutInfo = null;
					if (exeInfo == null && shortcutInfo == null) continue;

					UsageInfo info;
					double rankScore;
					int run, focus, focusMs;
					DateTime lastRun;

					if (model == UsageRankingModel.WindowsVistaDecay)
					{
						// Vista：同一开始菜单项的可执行文件记录与快捷方式记录，各自 Decay 后相加。
						info = exeInfo != null ? exeInfo : shortcutInfo;
						rankScore = (exeInfo != null ? exeInfo.RankScore : 0.0) + (shortcutInfo != null ? shortcutInfo.RankScore : 0.0);
						run = (exeInfo != null ? exeInfo.RunCount : 0) + (shortcutInfo != null ? shortcutInfo.RunCount : 0);
						focus = (exeInfo != null ? exeInfo.FocusCount : 0) + (shortcutInfo != null ? shortcutInfo.FocusCount : 0);
						focusMs = (exeInfo != null ? exeInfo.FocusTimeMs : 0) + (shortcutInfo != null ? shortcutInfo.FocusTimeMs : 0);
						lastRun = exeInfo != null ? exeInfo.LastRunTime : DateTime.MinValue;
						if (shortcutInfo != null && shortcutInfo.LastRunTime > lastRun) lastRun = shortcutInfo.LastRunTime;
					}
					else
					{
						// XP：每条记录独立加权，不把 exe/lnk 相加。Win7/现代：优先目标 exe；非原生现代若 lnk 可用分更高则取较高者。
						// Win10 原生：只认 AppUserModel.ID/CEB 目标记录；F4 RUNPIDL 只是快捷方式点击次数，不能盖过原生 AppResolver 分。
						info = exeInfo != null ? exeInfo : shortcutInfo;
						if (model != UsageRankingModel.Windows7Normalized && model != UsageRankingModel.Windows10AppResolver && shortcutInfo != null && (exeInfo == null || shortcutInfo.RankScore > exeInfo.RankScore))
							info = shortcutInfo;
						rankScore = info.RankScore;
						run = info.RunCount;
						focus = info.FocusCount;
						focusMs = info.FocusTimeMs;
						lastRun = info.LastRunTime;
					}
					if (rankScore <= 0.0) continue;

					string key = (target ?? lnk).ToLowerInvariant ();
					if (!seenTargets.Add (key)) continue;

					// 用 Shell 的显示名，才能取到 desktop.ini 的 [LocalizedFileNames]（如 记事本）
					string name = ShellIcon.GetDisplayName (lnk);

					var program = new CommonProgram (lnk);
					program.TargetPath = target;
					program.DisplayName = name;
					program.RunCount = run;
					program.LastRunTime = lastRun;
					program.FocusCount = focus;
					program.FocusTimeMs = focusMs;
					program.RankScore = rankScore;
					result.Add (program);
				}
			}

			return result;
		}

		private static void CollectShortcuts (string dir, List<string> files)
		{
			try { files.AddRange (Directory.GetFiles (dir, "*.lnk")); }
			catch { }

			try
			{
				foreach (string sub in Directory.GetDirectories (dir))
				{
					try
					{
						FileAttributes attributes = File.GetAttributes (sub);
						if ((attributes & FileAttributes.ReparsePoint) != 0) continue;
					}
					catch { continue; }

					CollectShortcuts (sub, files);
				}
			}
			catch { }
		}

		private static IEnumerable<string> GetStartMenuFolders ()
		{
			yield return Environment.GetFolderPath (Environment.SpecialFolder.StartMenu);
			yield return Environment.GetFolderPath (Environment.SpecialFolder.CommonStartMenu);
		}
	}

	#endregion

	#region Modern 应用扫描（shell:AppsFolder）

	internal static class ModernAppScanner
	{
		[ComImport]
		[Guid ("43826d1e-e718-42ee-bc55-a1e261c37bfe")]
		[InterfaceType (ComInterfaceType.InterfaceIsIUnknown)]
		private interface IShellItem
		{
			[PreserveSig]
			int BindToHandler (IntPtr pbc, ref Guid bhid, ref Guid riid, out IntPtr ppv);
			[PreserveSig]
			int GetParent (out IShellItem ppsi);
			[PreserveSig]
			int GetDisplayName (uint sigdnName, out IntPtr ppszName);
			[PreserveSig]
			int GetAttributes (uint sfgaoMask, out uint psfgaoAttribs);
			[PreserveSig]
			int Compare (IShellItem psi, uint hint, out int piOrder);
		}

		[ComImport]
		[Guid ("70629033-e363-4a28-a567-0db78006e6d7")]
		[InterfaceType (ComInterfaceType.InterfaceIsIUnknown)]
		private interface IEnumShellItems
		{
			[PreserveSig]
			int Next (uint celt, out IShellItem rgelt, out uint pceltFetched);
			[PreserveSig]
			int Skip (uint celt);
			[PreserveSig]
			int Reset ();
			[PreserveSig]
			int Clone (out IEnumShellItems ppenum);
		}

		private static readonly Guid BHID_EnumItems = new Guid ("94f60519-2850-4924-aa5a-d15e84868039");
		private static readonly Guid IID_IEnumShellItems = new Guid ("70629033-e363-4a28-a567-0db78006e6d7");

		[DllImport ("shell32.dll", CharSet = CharSet.Unicode)]
		private static extern int SHCreateItemFromParsingName (string pszPath, IntPtr pbc, ref Guid riid,
			[MarshalAs (UnmanagedType.Interface)] out object ppv);

		[DllImport ("ole32.dll")]
		private static extern void CoTaskMemFree (IntPtr pv);

		public static List<CommonProgram> Scan (Dictionary<string, UsageInfo> usage)
		{
			var result = new List<CommonProgram> ();

			try
			{
				Guid iidItem = typeof (IShellItem).GUID;
				object folderObject;
				if (SHCreateItemFromParsingName ("shell:AppsFolder", IntPtr.Zero, ref iidItem, out folderObject) != 0
					|| folderObject == null)
					return result;

				var folder = (IShellItem)folderObject;
				Guid iidEnum = IID_IEnumShellItems;
				Guid bhid = BHID_EnumItems;
				IntPtr enumPtr;
				folder.BindToHandler (IntPtr.Zero, ref bhid, ref iidEnum, out enumPtr);
				if (enumPtr == IntPtr.Zero) return result;

				var enumerator = (IEnumShellItems)Marshal.GetObjectForIUnknown (enumPtr);
				Marshal.Release (enumPtr);

				while (true)
				{
					IShellItem item;
					uint fetched;
					if (enumerator.Next (1, out item, out fetched) != 0 || fetched != 1 || item == null)
						break;

					string name = GetName (item, 0x00000000);
					string aumid = GetName (item, 0x80018001);
					// 只保留真正的打包应用（AUMID 形如 PackageFamilyName!App）；
					// 桌面程序在 AppsFolder 里的 AUMID 不含 "!"，由开始菜单快捷方式负责。
					if (!string.IsNullOrEmpty (aumid) && aumid.IndexOf ('!') >= 0)
					{
						UsageInfo info = UserAssistReader.Find (usage, aumid);
						// Win8.1/10 Modern 应用常见 d1=0 而 d2/d3>0（如首次启动 charmap/mspaint），不能再用 RunCount>0 过滤。
						if (info != null && info.HasUsage)
						{
							var program = new CommonProgram (aumid);
							program.DisplayName = name;
							program.IsModernApp = true;
							program.RunCount = info.RunCount;
							program.LastRunTime = info.LastRunTime;
							program.FocusCount = info.FocusCount;
							program.FocusTimeMs = info.FocusTimeMs;
							program.RankScore = info.RankScore;
							if (program.RankScore > 0.0) result.Add (program); // Win10 原生 points=0 不作为常用项
						}
					}

					Marshal.ReleaseComObject (item);
				}

				Marshal.ReleaseComObject (enumerator);
			}
			catch
			{
			}

			return result;
		}

		private static string GetName (IShellItem item, uint sigdn)
		{
			IntPtr ptr;
			try
			{
				if (item.GetDisplayName (sigdn, out ptr) != 0 || ptr == IntPtr.Zero)
					return null;
			}
			catch
			{
				return null;
			}
			try
			{
				return Marshal.PtrToStringUni (ptr);
			}
			finally
			{
				CoTaskMemFree (ptr);
			}
		}
	}

	#endregion

	#region Shell 上下文菜单

	internal static class ShellContextMenu
	{
		private const uint TPM_RETURNCMD = 0x0100;
		private const uint TPM_RIGHTBUTTON = 0x0002;
		private const uint WM_NULL = 0x0000;
		private const int SW_SHOWNORMAL = 1;

		[StructLayout (LayoutKind.Sequential)]
		private struct POINT
		{
			public int X;
			public int Y;
		}

		[StructLayout (LayoutKind.Sequential)]
		private struct CMINVOKECOMMANDINFO
		{
			public int cbSize;
			public int fMask;
			public IntPtr hwnd;
			public IntPtr lpVerb;
			public IntPtr lpParameters;
			public IntPtr lpDirectory;
			public int nShow;
			public int dwHotKey;
			public IntPtr hIcon;
		}

		[ComImport]
		[Guid ("000214E6-0000-0000-C000-000000000046")]
		[InterfaceType (ComInterfaceType.InterfaceIsIUnknown)]
		private interface IShellFolder
		{
			[PreserveSig]
			int ParseDisplayName (IntPtr hwnd, IntPtr pbc, [MarshalAs (UnmanagedType.LPWStr)] string pszDisplayName,
				out uint pchEaten, out IntPtr ppidl, ref uint pdwAttributes);
			[PreserveSig]
			int EnumObjects (IntPtr hwnd, uint grfFlags, out IntPtr ppenumIDList);
			[PreserveSig]
			int BindToObject (IntPtr pidl, IntPtr pbc, ref Guid riid, out IntPtr ppv);
			[PreserveSig]
			int BindToStorage (IntPtr pidl, IntPtr pbc, ref Guid riid, out IntPtr ppv);
			[PreserveSig]
			int CompareIDs (IntPtr lParam, IntPtr pidl1, IntPtr pidl2);
			[PreserveSig]
			int CreateViewObject (IntPtr hwnd, ref Guid riid, out IntPtr ppv);
			[PreserveSig]
			int GetAttributesOf (uint cidl, [MarshalAs (UnmanagedType.LPArray)] IntPtr [] apidl, ref uint rgfInOut);
			[PreserveSig]
			int GetUIObjectOf (IntPtr hwnd, uint cidl, [MarshalAs (UnmanagedType.LPArray)] IntPtr [] apidl,
				ref Guid riid, IntPtr rgfReserved, out IntPtr ppv);
			[PreserveSig]
			int GetDisplayNameOf (IntPtr pidl, uint uFlags, IntPtr pName);
			[PreserveSig]
			int SetNameOf (IntPtr hwnd, IntPtr pidl, [MarshalAs (UnmanagedType.LPWStr)] string pszName,
				uint uFlags, out IntPtr ppidlOut);
		}

		[ComImport]
		[Guid ("000214E4-0000-0000-C000-000000000046")]
		[InterfaceType (ComInterfaceType.InterfaceIsIUnknown)]
		private interface IContextMenu
		{
			[PreserveSig]
			int QueryContextMenu (IntPtr hmenu, uint indexMenu, int idCmdFirst, int idCmdLast, uint uFlags);
			[PreserveSig]
			int InvokeCommand (IntPtr pici);
			[PreserveSig]
			int GetCommandString (IntPtr idCmd, uint uType, IntPtr pReserved, IntPtr pszName, uint cchMax);
		}

		[DllImport ("shell32.dll", CharSet = CharSet.Unicode)]
		private static extern int SHParseDisplayName ([MarshalAs (UnmanagedType.LPWStr)] string pszName,
			IntPtr pbc, out IntPtr ppidl, uint sfgaoIn, out uint psfgaoOut);

		[DllImport ("shell32.dll")]
		private static extern int SHBindToParent (IntPtr pidl, ref Guid riid, out IntPtr ppv, out IntPtr ppidlLast);

		[DllImport ("user32.dll")]
		private static extern IntPtr CreatePopupMenu ();

		[DllImport ("user32.dll")]
		private static extern bool DestroyMenu (IntPtr hMenu);

		[DllImport ("user32.dll")]
		private static extern int TrackPopupMenuEx (IntPtr hMenu, uint uFlags, int x, int y, IntPtr hwnd, IntPtr lptpm);

		[DllImport ("user32.dll")]
		private static extern bool GetCursorPos (out POINT pt);

		[DllImport ("user32.dll")]
		private static extern IntPtr GetForegroundWindow ();

		[DllImport ("user32.dll")]
		private static extern bool SetForegroundWindow (IntPtr hWnd);

		[DllImport ("user32.dll")]
		private static extern bool PostMessage (IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

		[DllImport ("ole32.dll")]
		private static extern void CoTaskMemFree (IntPtr pv);

		public static bool Show (CommonProgram program, IntPtr ownerWindow)
		{
			if (program == null || string.IsNullOrEmpty (program.Path)) return false;

			string parsePath = program.Path;
			if (!File.Exists (parsePath) && !Directory.Exists (parsePath))
			{
				if (program.IsModernApp)
					parsePath = "shell:AppsFolder\\" + program.Path;
				else
					return false;
			}

			IntPtr pidl;
			uint attributes;
			if (SHParseDisplayName (parsePath, IntPtr.Zero, out pidl, 0, out attributes) != 0 || pidl == IntPtr.Zero)
				return false;

			IntPtr pidlChild = IntPtr.Zero;
			IntPtr folderPtr = IntPtr.Zero;
			IContextMenu contextMenu = null;
			IntPtr hMenu = IntPtr.Zero;

			try
			{
				Guid iidFolder = typeof (IShellFolder).GUID;
				if (SHBindToParent (pidl, ref iidFolder, out folderPtr, out pidlChild) != 0 || folderPtr == IntPtr.Zero)
					return false;

				var folder = (IShellFolder)Marshal.GetObjectForIUnknown (folderPtr);
				Marshal.Release (folderPtr);
				folderPtr = IntPtr.Zero;

				Guid iidMenu = typeof (IContextMenu).GUID;
				IntPtr menuPtr;
				int hr = folder.GetUIObjectOf (ownerWindow, 1, new IntPtr [] { pidlChild }, ref iidMenu, IntPtr.Zero, out menuPtr);
				Marshal.ReleaseComObject (folder);
				if (hr != 0 || menuPtr == IntPtr.Zero) return false;

				contextMenu = (IContextMenu)Marshal.GetObjectForIUnknown (menuPtr);
				Marshal.Release (menuPtr);

				hMenu = CreatePopupMenu ();
				if (hMenu == IntPtr.Zero) return false;
				if (contextMenu.QueryContextMenu (hMenu, 0, 1, 0x7FFF, 0) < 0) return false;

				POINT pt;
				GetCursorPos (out pt);
				IntPtr owner = ownerWindow != IntPtr.Zero ? ownerWindow : GetForegroundWindow ();
				SetForegroundWindow (owner);

				int command = TrackPopupMenuEx (hMenu, TPM_RETURNCMD | TPM_RIGHTBUTTON, pt.X, pt.Y, owner, IntPtr.Zero);
				PostMessage (owner, WM_NULL, IntPtr.Zero, IntPtr.Zero);

				if (command > 0)
				{
					var info = new CMINVOKECOMMANDINFO ();
					info.cbSize = Marshal.SizeOf (typeof (CMINVOKECOMMANDINFO));
					info.hwnd = owner;
					info.lpVerb = (IntPtr)(command - 1);
					info.nShow = SW_SHOWNORMAL;

					IntPtr pici = Marshal.AllocHGlobal (info.cbSize);
					try
					{
						Marshal.StructureToPtr (info, pici, false);
						contextMenu.InvokeCommand (pici);
					}
					finally
					{
						Marshal.FreeHGlobal (pici);
					}
				}

				return true;
			}
			catch
			{
				return false;
			}
			finally
			{
				if (hMenu != IntPtr.Zero) DestroyMenu (hMenu);
				if (contextMenu != null) Marshal.ReleaseComObject (contextMenu);
				if (folderPtr != IntPtr.Zero) Marshal.Release (folderPtr);
				if (pidl != IntPtr.Zero) CoTaskMemFree (pidl);
			}
		}
	}

	#endregion

	#region 设置

	internal static class StartMenuSettings
	{
		public const string AdvancedKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";
		public const string MfuProgramsValue = "Start_MinMFU";

		/// <summary>限制至少为 5，避免注册表里出现 0/1 时列表只剩一项。</summary>
		public const int MinimumMfuCount = 5;

		/// <summary>Win8.x 的经典 Start_MinMFU 实测不存在；8 仅保留为本 Sidebar 磁贴的显示上限。</summary>
		public const int Windows8DefaultMfuCount = 8;

		/// <summary>Win10 原生 Start“最常用”网格实测一屏显示6项（2027-01-02主机截图）；界面简洁成两行三列，不是从 Start_MinMFU 读取。</summary>
		public const int Windows10DefaultMfuCount = 6;

		public static bool IsWindows8OrGreater
		{
			get { return UserAssistReader.OsVersion >= new Version (6, 2); }
		}

		/// <summary>
		/// 最终用于截断的数量：值为空时，Win10 返回观察到的原生“最常用”显示数6，Win8.x返回8，旧系统返回默认；
		/// 有显式 Start_MinMFU 值时返回 max(值, 5)。
		/// </summary>
		public static int? GetMfuLimit ()
		{
			int raw;
			if (TryGetMfuProgramCount (out raw))
				return Math.Max (raw, MinimumMfuCount);

			// XP 实际默认6；Vista/7实际默认9。Win10 用原生 UEM 评分且“最常用”一屏显示6项；Win8.x 仍保留8项。
			Version version = UserAssistReader.OsVersion;
			if (version.Major == 5 && version.Minor == 1) return 6;
			if (version.Major == 6 && (version.Minor == 0 || version.Minor == 1)) return 9;
			if (version.Major >= 10) return Windows10DefaultMfuCount;
			return Windows8DefaultMfuCount;
		}

		/// <summary>读取 Start_MinMFU 原始值；返回 false 表示不存在。</summary>
		public static bool TryGetMfuProgramCount (out int value)
		{
			value = 0;
			try
			{
				object raw = Registry.GetValue (@"HKEY_CURRENT_USER\" + AdvancedKeyPath, MfuProgramsValue, null);
				if (raw == null) return false;
				value = Convert.ToInt32 (raw);
				return true;
			}
			catch
			{
				return false;
			}
		}
	}

	#endregion

	/// <summary>
	/// 监视“常用程序”列表：数据来自开始菜单快捷方式与 Windows 8+ Modern 应用（shell:AppsFolder）。
	/// 排序使用 CommonProgram.RankScore：XP加权计数 / Vista衰减后按程序项求和 / Win7真实归一化分 /
	/// Win8+明确标注的经验代理分；通过注册表通知自动刷新。
	/// </summary>
	public sealed class MFUListWatcher: IDisposable
	{
		private readonly object _sync = new object ();
		private readonly object _refreshLock = new object ();

		private Dictionary<string, CommonProgram> _current =
			new Dictionary<string, CommonProgram> (StringComparer.OrdinalIgnoreCase);

		private ReadOnlyCollection<CommonProgram> _snapshot =
			new ReadOnlyCollection<CommonProgram> (new CommonProgram [0]);

		private ReadOnlyCollection<CommonProgram> _mfuList =
			new ReadOnlyCollection<CommonProgram> (new CommonProgram [0]);

		private readonly int _debounceMs;
		private Timer _debounceTimer;

		private volatile bool _running;
		private Thread _notifyThread;
		private IntPtr _hNotifyKey = IntPtr.Zero;
		private IntPtr _hEvent = IntPtr.Zero;

		public event EventHandler<MFUListChangedEventArgs> ListChanged;

		public MFUListWatcher (int debounceMilliseconds = 1500)
		{
			_debounceMs = Math.Max (50, debounceMilliseconds);
		}

		/// <summary>全部匹配到的常用程序（不受 Start_MinMFU 限制）。</summary>
		public ReadOnlyCollection<CommonProgram> CurrentPrograms
		{
			get { lock (_sync) return _snapshot; }
		}

		/// <summary>
		/// 按 Start_MinMFU 截断后的列表：值不存在表示无限制；值存在时至少保留 5 项。
		/// </summary>
		public ReadOnlyCollection<CommonProgram> MFUList
		{
			get { lock (_sync) return _mfuList; }
		}

		public void Start ()
		{
			if (_running) return;

			var initial = BuildMap ();
			var snapshot = BuildSnapshot (initial);
			lock (_sync)
			{
				_current = initial;
				_snapshot = snapshot;
				_mfuList = BuildMfuList (snapshot);
			}

			_running = true;
			StartRegistryMonitor ();
			StartSettingsMonitor ();
		}

		public void Stop ()
		{
			if (!_running) return;
			_running = false;

			StopRegistryMonitor ();
			StopSettingsMonitor ();

			lock (_sync)
			{
				if (_debounceTimer != null)
				{
					_debounceTimer.Dispose ();
					_debounceTimer = null;
				}
			}
		}

		public void Refresh ()
		{
			lock (_refreshLock)
			{
				Dictionary<string, CommonProgram> oldMap;
				lock (_sync) oldMap = _current;

				var newMap = BuildMap ();
				var changes = new List<MFUListChange> ();
				var merged = new Dictionary<string, CommonProgram> (StringComparer.OrdinalIgnoreCase);

				foreach (var kv in newMap)
				{
					CommonProgram oldProg;
					if (oldMap.TryGetValue (kv.Key, out oldProg))
					{
						if (oldProg.HasSameUsageState (kv.Value))
						{
							merged [kv.Key] = oldProg;
						}
						else
						{
							var updated = new CommonProgram (oldProg.Path);
							CopyState (kv.Value, updated);
							merged [kv.Key] = updated;
							changes.Add (new MFUListChange (MFUListChangeType.Updated, updated, oldProg));
						}
					}
					else
					{
						merged [kv.Key] = kv.Value;
						changes.Add (new MFUListChange (MFUListChangeType.Added, kv.Value, null));
					}
				}

				foreach (var kv in oldMap)
				{
					if (!newMap.ContainsKey (kv.Key))
						changes.Add (new MFUListChange (MFUListChangeType.Removed, kv.Value, null));
				}

				var newSnapshot = BuildSnapshot (merged);
				var newMfu = BuildMfuList (newSnapshot);

				bool mfuChanged;
				lock (_sync) mfuChanged = !SameList (_mfuList, newMfu);

				if (changes.Count == 0 && !mfuChanged) return;

				lock (_sync)
				{
					_current = merged;
					_snapshot = newSnapshot;
					_mfuList = newMfu;
				}

				var handler = ListChanged;
				if (handler != null)
				{
					try { handler (this, new MFUListChangedEventArgs (changes, newSnapshot)); }
					catch { }
				}
			}
		}

		private static void CopyState (CommonProgram from, CommonProgram to)
		{
			to.DisplayName = from.DisplayName;
			to.TargetPath = from.TargetPath;
			to.IsModernApp = from.IsModernApp;
			to.RunCount = from.RunCount;
			to.LastRunTime = from.LastRunTime;
			to.FocusCount = from.FocusCount;
			to.FocusTimeMs = from.FocusTimeMs;
			to.RankScore = from.RankScore;
		}

		private static Dictionary<string, CommonProgram> BuildMap ()
		{
			var map = new Dictionary<string, CommonProgram> (StringComparer.OrdinalIgnoreCase);
			try
			{
				Dictionary<string, UsageInfo> usage = UserAssistReader.ReadAll ();

				foreach (CommonProgram program in StartMenuScanner.Scan (usage))
				{
					if (!map.ContainsKey (program.Path)) map [program.Path] = program;
				}

				foreach (CommonProgram program in ModernAppScanner.Scan (usage))
				{
					if (!map.ContainsKey (program.Path)) map [program.Path] = program;
				}
			}
			catch
			{
			}
			return map;
		}

		private static ReadOnlyCollection<CommonProgram> BuildSnapshot (Dictionary<string, CommonProgram> map)
		{
			var list = map.Values
				.OrderByDescending (p => p.RankScore)
				.ThenByDescending (p => p.LastRunTime)
				.ThenByDescending (p => p.RunCount)
				.ThenBy (p => p.ToolTip, StringComparer.CurrentCultureIgnoreCase)
				.ToList ();

			return new ReadOnlyCollection<CommonProgram> (list);
		}

		private static ReadOnlyCollection<CommonProgram> BuildMfuList (ReadOnlyCollection<CommonProgram> all)
		{
			int? limit = StartMenuSettings.GetMfuLimit ();
			if (!limit.HasValue) return all; // 旧系统且没有这个值 = 无限制

			if (all.Count <= limit.Value) return all;

			return new ReadOnlyCollection<CommonProgram> (all.Take (limit.Value).ToList ());
		}

		private static bool SameList (ReadOnlyCollection<CommonProgram> a, ReadOnlyCollection<CommonProgram> b)
		{
			if (ReferenceEquals (a, b)) return true;
			if (a == null || b == null || a.Count != b.Count) return false;
			for (int i = 0; i < a.Count; i++)
			{
				if (!string.Equals (a [i].Path, b [i].Path, StringComparison.OrdinalIgnoreCase))
					return false;
			}
			return true;
		}

		private void OnRegistryChanged ()
		{
			lock (_sync)
			{
				if (!_running) return;
				if (_debounceTimer != null) _debounceTimer.Dispose ();
				_debounceTimer = new Timer (DebouncedRefresh, null, _debounceMs, Timeout.Infinite);
			}
		}

		private void DebouncedRefresh (object state)
		{
			if (!_running) return;
			try { Refresh (); }
			catch { }
		}

		// ---------------------------------------------------------
		// 注册表通知
		// ---------------------------------------------------------
		private const int HKEY_CURRENT_USER = unchecked((int)0x80000001);
		private const int KEY_NOTIFY = 0x0010;
		private const int REG_NOTIFY_CHANGE_NAME = 0x1;
		private const int REG_NOTIFY_CHANGE_LAST_SET = 0x4;
		private const uint WAIT_OBJECT_0 = 0;
		private const uint INFINITE = 0xFFFFFFFF;

		[DllImport ("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
		private static extern int RegOpenKeyEx (IntPtr hKey, string lpSubKey, int ulOptions, int samDesired, out IntPtr phkResult);

		[DllImport ("advapi32.dll", SetLastError = true)]
		private static extern int RegNotifyChangeKeyValue (IntPtr hKey, bool bWatchSubtree, int dwNotifyFilter, IntPtr hEvent, bool fAsynchronous);

		[DllImport ("advapi32.dll", SetLastError = true)]
		private static extern int RegCloseKey (IntPtr hKey);

		[DllImport ("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
		private static extern IntPtr CreateEvent (IntPtr lpEventAttributes, bool bManualReset, bool bInitialState, string lpName);

		[DllImport ("kernel32.dll", SetLastError = true)]
		private static extern bool SetEvent (IntPtr hEvent);

		[DllImport ("kernel32.dll", SetLastError = true)]
		private static extern uint WaitForSingleObject (IntPtr hHandle, uint dwMilliseconds);

		[DllImport ("kernel32.dll", SetLastError = true)]
		private static extern bool CloseHandle (IntPtr hObject);

		private void StartRegistryMonitor ()
		{
			int rc = RegOpenKeyEx ((IntPtr)HKEY_CURRENT_USER, UserAssistReader.RootPath, 0, KEY_NOTIFY, out _hNotifyKey);
			if (rc != 0) return;

			_hEvent = CreateEvent (IntPtr.Zero, false, false, null);
			if (_hEvent == IntPtr.Zero)
			{
				RegCloseKey (_hNotifyKey);
				_hNotifyKey = IntPtr.Zero;
				return;
			}

			_notifyThread = new Thread (MonitorLoop);
			_notifyThread.IsBackground = true;
			_notifyThread.Name = "MFUListWatcher.RegNotify";
			_notifyThread.Start ();
		}

		private void MonitorLoop ()
		{
			while (_running)
			{
				int rc = RegNotifyChangeKeyValue (_hNotifyKey, true,
					REG_NOTIFY_CHANGE_NAME | REG_NOTIFY_CHANGE_LAST_SET, _hEvent, true);
				if (rc != 0) break;

				uint r = WaitForSingleObject (_hEvent, INFINITE);
				if (!_running) break;
				if (r != WAIT_OBJECT_0) break;

				OnRegistryChanged ();
			}
		}

		private void StopRegistryMonitor ()
		{
			if (_hEvent != IntPtr.Zero) SetEvent (_hEvent);

			Thread t = _notifyThread;
			if (t != null)
			{
				t.Join (2000);
				_notifyThread = null;
			}

			if (_hNotifyKey != IntPtr.Zero)
			{
				RegCloseKey (_hNotifyKey);
				_hNotifyKey = IntPtr.Zero;
			}
			if (_hEvent != IntPtr.Zero)
			{
				CloseHandle (_hEvent);
				_hEvent = IntPtr.Zero;
			}
		}

		// ---------------------------------------------------------
		// Start_MinMFU 监视
		// ---------------------------------------------------------
		private IntPtr _hSettingsKey = IntPtr.Zero;
		private IntPtr _hSettingsEvent = IntPtr.Zero;
		private Thread _settingsThread;

		private void StartSettingsMonitor ()
		{
			int rc = RegOpenKeyEx ((IntPtr)HKEY_CURRENT_USER, StartMenuSettings.AdvancedKeyPath, 0, KEY_NOTIFY, out _hSettingsKey);
			if (rc != 0) return;

			_hSettingsEvent = CreateEvent (IntPtr.Zero, false, false, null);
			if (_hSettingsEvent == IntPtr.Zero)
			{
				RegCloseKey (_hSettingsKey);
				_hSettingsKey = IntPtr.Zero;
				return;
			}

			_settingsThread = new Thread (SettingsMonitorLoop);
			_settingsThread.IsBackground = true;
			_settingsThread.Name = "MFUListWatcher.SettingsNotify";
			_settingsThread.Start ();
		}

		private void SettingsMonitorLoop ()
		{
			while (_running)
			{
				int rc = RegNotifyChangeKeyValue (_hSettingsKey, false,
					REG_NOTIFY_CHANGE_NAME | REG_NOTIFY_CHANGE_LAST_SET, _hSettingsEvent, true);
				if (rc != 0) break;

				uint r = WaitForSingleObject (_hSettingsEvent, INFINITE);
				if (!_running) break;
				if (r != WAIT_OBJECT_0) break;

				OnSettingsChanged ();
			}
		}

		private void OnSettingsChanged ()
		{
			try
			{
				lock (_refreshLock)
				{
					ReadOnlyCollection<CommonProgram> snapshot;
					lock (_sync) snapshot = _snapshot;

					ReadOnlyCollection<CommonProgram> newMfu = BuildMfuList (snapshot);
					bool changed;
					lock (_sync) changed = !SameList (_mfuList, newMfu);
					if (!changed) return;

					lock (_sync) _mfuList = newMfu;

					var handler = ListChanged;
					if (handler != null)
						handler (this, new MFUListChangedEventArgs (new List<MFUListChange> (), snapshot));
				}
			}
			catch
			{
			}
		}

		private void StopSettingsMonitor ()
		{
			if (_hSettingsEvent != IntPtr.Zero) SetEvent (_hSettingsEvent);

			Thread t = _settingsThread;
			if (t != null)
			{
				t.Join (2000);
				_settingsThread = null;
			}

			if (_hSettingsKey != IntPtr.Zero)
			{
				RegCloseKey (_hSettingsKey);
				_hSettingsKey = IntPtr.Zero;
			}
			if (_hSettingsEvent != IntPtr.Zero)
			{
				CloseHandle (_hSettingsEvent);
				_hSettingsEvent = IntPtr.Zero;
			}
		}

		public void Dispose () { Stop (); }
	}
}

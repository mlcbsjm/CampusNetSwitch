using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Management;
using System.Runtime.InteropServices;

namespace CampusNetSwitch
{
    internal sealed class Adapter
    {
        internal readonly Guid Id;
        internal readonly string Name;
        internal readonly string Description;
        internal readonly int Index;
        internal readonly bool Wireless;
        internal readonly bool Connected;
        internal readonly bool Disabled;

        internal Adapter(Guid id, string name, string description, int index, bool wireless, bool connected, bool disabled)
        {
            Id = id;
            Name = name;
            Description = description;
            Index = index;
            Wireless = wireless;
            Connected = connected;
            Disabled = disabled;
        }

        public override string ToString()
        {
            return Name + "  ·  " + Description;
        }
    }

    internal struct Metric
    {
        internal readonly bool Present;
        internal readonly bool Automatic;
        internal readonly int Value;

        internal Metric(bool automatic, int value) : this(true, automatic, value)
        {
        }

        internal Metric(bool present, bool automatic, int value)
        {
            Present = present;
            Automatic = automatic;
            Value = value;
        }

        internal static Metric Missing
        {
            get { return new Metric(false, true, 0); }
        }

        internal bool Matches(Metric other)
        {
            if (!Present)
                return true;
            return other.Present && Automatic == other.Automatic && (Automatic || Value == other.Value);
        }
    }

    internal static class WindowsNetwork
    {
        private const string CimScope = @"\\.\root\StandardCimv2";
        private const uint InternetOptionRefresh = 37;
        private const uint InternetOptionSettingsChanged = 39;
        private const uint InternetOptionPerConnectionOption = 75;
        private const uint InternetOptionProxySettingsChanged = 95;
        private const uint InternetPerConnFlags = 1;
        private const uint InternetPerConnFlagsUi = 10;
        private const uint ProxyTypeDirect = 0x00000001;
        private const uint ProxyTypeProxy = 0x00000002;
        private const uint ProxyTypeAutoDetect = 0x00000008;

        [StructLayout(LayoutKind.Sequential)]
        private struct InternetPerConnOption
        {
            public uint dwOption;
            public IntPtr Value;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct InternetPerConnOptionList
        {
            public uint dwSize;
            public IntPtr pszConnection;
            public uint dwOptionCount;
            public uint dwOptionError;
            public IntPtr pOptions;
        }

        private static readonly string SystemFolder = Environment.GetFolderPath(Environment.SpecialFolder.System);
        private static readonly string[] ExcludedNames = {
            "FastClient", "Meta", "Tunnel", "Wintun", "TAP", "TUN", "Clash", "Sing", "WireGuard",
            "WLAN", "Wi-Fi", "WiFi", "Wireless", "802.11", "无线", "Bluetooth", "蓝牙",
            "Hyper-V", "VMware", "Virtual", "Loopback", "Npcap", "WAN Miniport"
        };

        [DllImport("dnsapi.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool DnsFlushResolverCache();

        [DllImport("wininet.dll", EntryPoint = "InternetQueryOptionW", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool InternetQueryOptionList(
            IntPtr hInternet,
            uint dwOption,
            ref InternetPerConnOptionList lpBuffer,
            ref uint lpdwBufferLength);

        [DllImport("wininet.dll", EntryPoint = "InternetSetOptionW", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool InternetSetOptionList(
            IntPtr hInternet,
            uint dwOption,
            ref InternetPerConnOptionList lpBuffer,
            uint dwBufferLength);

        [DllImport("wininet.dll", EntryPoint = "InternetSetOptionW", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool InternetSetOptionNotify(
            IntPtr hInternet,
            uint dwOption,
            IntPtr lpBuffer,
            uint dwBufferLength);

        internal static List<Adapter> ReadAdapters()
        {
            List<Adapter> adapters = new List<Adapter>();
            using (ManagementObjectSearcher search = new ManagementObjectSearcher(CimScope,
                "SELECT Name, InterfaceDescription, InterfaceGuid, InterfaceIndex, InterfaceType, " +
                "NdisPhysicalMedium, HardwareInterface, Virtual, ConnectorPresent, Hidden, " +
                "EndPointInterface, MediaConnectState, InterfaceAdminStatus, State FROM MSFT_NetAdapter"))
            using (ManagementObjectCollection rows = search.Get())
            {
                foreach (ManagementObject row in rows)
                using (row)
                {
                    if (!Convert.ToBoolean(row["HardwareInterface"]) || Convert.ToBoolean(row["Virtual"]) ||
                        Convert.ToBoolean(row["Hidden"]) || Convert.ToBoolean(row["EndPointInterface"]))
                        continue;

                    string name = Convert.ToString(row["Name"]);
                    string description = Convert.ToString(row["InterfaceDescription"]);
                    int type = Convert.ToInt32(row["InterfaceType"]);
                    int medium = Convert.ToInt32(row["NdisPhysicalMedium"]);
                    bool wireless = type == 71 && (medium == 1 || medium == 9 || medium == 0);
                    bool wired = type == 6 && (medium == 14 || medium == 0) &&
                        Convert.ToBoolean(row["ConnectorPresent"]) && !HasExcludedName(name, description);
                    Guid id;
                    int index = Convert.ToInt32(row["InterfaceIndex"]);
                    if ((!wired && !wireless) || String.IsNullOrWhiteSpace(name) || index <= 0 ||
                        !Guid.TryParse(Convert.ToString(row["InterfaceGuid"]), out id) || id == Guid.Empty)
                        continue;

                    bool disabled = Convert.ToInt32(row["InterfaceAdminStatus"]) == 2 ||
                        Convert.ToInt32(row["State"]) == 3;
                    adapters.Add(new Adapter(id, name, description, index, wireless,
                        !disabled && Convert.ToInt32(row["MediaConnectState"]) == 1, disabled));
                }
            }
            adapters.Sort(delegate(Adapter left, Adapter right) {
                return StringComparer.CurrentCultureIgnoreCase.Compare(left.Name, right.Name);
            });
            return adapters;
        }

        private static bool HasExcludedName(string name, string description)
        {
            string combined = name + " " + description;
            foreach (string excluded in ExcludedNames)
                if (combined.IndexOf(excluded, StringComparison.OrdinalIgnoreCase) >= 0)
                    return true;
            return false;
        }

        internal static Adapter FindWired(List<Adapter> adapters, Guid id)
        {
            return adapters.Find(delegate(Adapter adapter) { return !adapter.Wireless && adapter.Id == id; });
        }

        internal static Adapter RequireWired(Guid id)
        {
            Adapter adapter = FindWired(ReadAdapters(), id);
            if (adapter == null)
                throw new InvalidOperationException("找不到原有线网卡。请确认该网卡仍存在，然后刷新。");
            return adapter;
        }

        internal static Metric[] ReadMetrics(int index)
        {
            string query = "SELECT AddressFamily, AutomaticMetric, InterfaceMetric FROM MSFT_NetIPInterface " +
                "WHERE InterfaceIndex = " + index.ToString(CultureInfo.InvariantCulture);
            Metric?[] metrics = new Metric?[2];
            using (ManagementObjectSearcher search = new ManagementObjectSearcher(CimScope, query))
            using (ManagementObjectCollection rows = search.Get())
            {
                foreach (ManagementObject row in rows)
                using (row)
                {
                    int family = Convert.ToInt32(row["AddressFamily"]);
                    if (family != 2 && family != 23)
                        continue;
                    int slot = family == 2 ? 0 : 1;
                    if (metrics[slot].HasValue)
                        throw new InvalidOperationException("系统返回了重复的 IP 接口配置。");
                    int automatic = Convert.ToInt32(row["AutomaticMetric"]);
                    if (automatic != 1 && automatic != 0)
                        throw new InvalidOperationException("无法识别系统的自动跃点状态。");
                    metrics[slot] = new Metric(automatic == 1, Convert.ToInt32(row["InterfaceMetric"]));
                }
            }
            if (!metrics[0].HasValue && !metrics[1].HasValue)
                throw new InvalidOperationException("该有线网卡当前无活动的 IPv4 或 IPv6 接口配置（若已在系统设置中禁用，请先将其启用）。");
            return new[] {
                metrics[0].HasValue ? metrics[0].Value : Metric.Missing,
                metrics[1].HasValue ? metrics[1].Value : Metric.Missing
            };
        }

        internal static void SetMetric(Guid id, int slot, Metric metric)
        {
            if (!metric.Present)
                return;
            Adapter adapter = RequireWired(id);
            if (adapter.Disabled || !ReadMetrics(adapter.Index)[slot].Present)
                return;
            string index = adapter.Index.ToString(CultureInfo.InvariantCulture);
            string family = slot == 0 ? "ipv4" : "ipv6";
            string value = metric.Automatic ? "automatic" : metric.Value.ToString(CultureInfo.InvariantCulture);
            bool usedNetsh = false;
            try
            {
                string netsh = Path.Combine(SystemFolder, "netsh.exe");
                string arguments = "interface " + family + " set interface " + index + " metric=" + value;
                Run(netsh, arguments + " store=persistent");
                if (!ReadMetrics(RequireWired(id).Index)[slot].Matches(metric))
                    Run(netsh, arguments + " store=active");
                usedNetsh = true;
            }
            catch (InvalidOperationException)
            {
                // netsh 在少数系统配置下可能不支持指定跃点写法，继续走下方 NetTCPIP 回退逻辑
            }

            if (!usedNetsh || !ReadMetrics(RequireWired(id).Index)[slot].Matches(metric))
            {
                string powershell = Path.Combine(SystemFolder, @"WindowsPowerShell\v1.0\powershell.exe");
                string psArgs = metric.Automatic
                    ? "-AutomaticMetric Enabled"
                    : ("-AutomaticMetric Disabled -InterfaceMetric " + value);
                Run(powershell, "-NoLogo -NoProfile -NonInteractive -Command " +
                    "\"$ErrorActionPreference='Stop'; Set-NetIPInterface -InterfaceIndex " + index +
                    " -AddressFamily " + family + " " + psArgs + " -PolicyStore PersistentStore; " +
                    "Set-NetIPInterface -InterfaceIndex " + index + " -AddressFamily " + family +
                    " " + psArgs + " -PolicyStore ActiveStore\"");
            }

            if (!ReadMetrics(RequireWired(id).Index)[slot].Matches(metric))
                throw new InvalidOperationException(family.ToUpperInvariant() + " 跃点写入后，系统读回的值与预期不符。");
        }

        internal static void FlushDns()
        {
            if (!DnsFlushResolverCache())
                throw new InvalidOperationException("Windows 未能清空系统 DNS 缓存。");
        }

        internal static bool TryQueryProxyFlags(out uint flags)
        {
            return TryQueryProxyFlagsOption(InternetPerConnFlagsUi, out flags) ||
                TryQueryProxyFlagsOption(InternetPerConnFlags, out flags);
        }

        private static bool TryQueryProxyFlagsOption(uint optionId, out uint flags)
        {
            flags = 0;
            int optSize = Marshal.SizeOf(typeof(InternetPerConnOption));
            int listSize = Marshal.SizeOf(typeof(InternetPerConnOptionList));
            IntPtr pOpt = Marshal.AllocHGlobal(optSize);
            try
            {
                InternetPerConnOption opt = new InternetPerConnOption {
                    dwOption = optionId,
                    Value = IntPtr.Zero
                };
                Marshal.StructureToPtr(opt, pOpt, false);

                InternetPerConnOptionList list = new InternetPerConnOptionList {
                    dwSize = (uint)listSize,
                    pszConnection = IntPtr.Zero,
                    dwOptionCount = 1,
                    dwOptionError = 0,
                    pOptions = pOpt
                };

                uint bufLen = (uint)listSize;
                if (!InternetQueryOptionList(IntPtr.Zero, InternetOptionPerConnectionOption, ref list, ref bufLen))
                    return false;

                InternetPerConnOption result = (InternetPerConnOption)Marshal.PtrToStructure(
                    pOpt, typeof(InternetPerConnOption));
                flags = (uint)(result.Value.ToInt64() & 0xFFFFFFFFL);
                return true;
            }
            finally
            {
                Marshal.FreeHGlobal(pOpt);
            }
        }

        /// <summary>
        /// 恢复系统代理到校园网正常通行状态：
        /// 自动打开“自动检测设置”(PROXY_TYPE_AUTO_DETECT)，并关闭可能残留的“手动使用代理服务器”(PROXY_TYPE_PROXY)。
        /// </summary>
        internal static void RestoreSystemProxy()
        {
            uint currentFlags;
            if (!TryQueryProxyFlags(out currentFlags))
                currentFlags = ProxyTypeDirect;

            uint targetFlags = (currentFlags & ~ProxyTypeProxy) | ProxyTypeDirect | ProxyTypeAutoDetect;
            int optSize = Marshal.SizeOf(typeof(InternetPerConnOption));
            int listSize = Marshal.SizeOf(typeof(InternetPerConnOptionList));
            IntPtr pOpt = Marshal.AllocHGlobal(optSize);
            try
            {
                InternetPerConnOption opt = new InternetPerConnOption {
                    dwOption = InternetPerConnFlags,
                    Value = new IntPtr(unchecked((int)targetFlags))
                };
                Marshal.StructureToPtr(opt, pOpt, false);

                InternetPerConnOptionList list = new InternetPerConnOptionList {
                    dwSize = (uint)listSize,
                    pszConnection = IntPtr.Zero,
                    dwOptionCount = 1,
                    dwOptionError = 0,
                    pOptions = pOpt
                };

                if (!InternetSetOptionList(IntPtr.Zero, InternetOptionPerConnectionOption, ref list, (uint)listSize))
                {
                    int err = Marshal.GetLastWin32Error();
                    throw new InvalidOperationException("恢复 Windows 系统代理设置失败（错误代码 " +
                        err.ToString(CultureInfo.InvariantCulture) + "）。");
                }
            }
            finally
            {
                Marshal.FreeHGlobal(pOpt);
            }

            InternetSetOptionNotify(IntPtr.Zero, InternetOptionProxySettingsChanged, IntPtr.Zero, 0);
            InternetSetOptionNotify(IntPtr.Zero, InternetOptionSettingsChanged, IntPtr.Zero, 0);
            InternetSetOptionNotify(IntPtr.Zero, InternetOptionRefresh, IntPtr.Zero, 0);
        }

        private static void Run(string path, string arguments)
        {
            using (Process process = new Process())
            {
                process.StartInfo = new ProcessStartInfo(path, arguments) {
                    UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true,
                    RedirectStandardError = true
                };
                process.OutputDataReceived += delegate { };
                process.ErrorDataReceived += delegate { };
                if (!process.Start())
                    throw new InvalidOperationException("无法启动 " + Path.GetFileName(path) + "。");
                process.BeginOutputReadLine();
                process.BeginErrorReadLine();
                if (!process.WaitForExit(20000))
                {
                    if (!process.HasExited)
                        process.Kill();
                    process.WaitForExit();
                    throw new InvalidOperationException(Path.GetFileName(path) + " 操作超时。");
                }
                process.WaitForExit();
                if (process.ExitCode != 0)
                    throw new InvalidOperationException(Path.GetFileName(path) + " 返回错误代码 " +
                        process.ExitCode.ToString(CultureInfo.InvariantCulture) + "。");
            }
        }
    }
}

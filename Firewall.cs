using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.InteropServices;
using System.ServiceProcess;
using System.Text;

namespace CampusNetSwitch
{
    internal sealed class RuleSpec
    {
        internal readonly string Key;
        internal readonly int Direction;
        internal readonly int Protocol;
        internal readonly string LocalPorts;
        internal readonly string RemotePorts;
        internal readonly bool IPv6;

        internal RuleSpec(string key, int direction, int protocol,
            string localPorts = "*", string remotePorts = "*", bool ipv6 = false)
        {
            Key = key;
            Direction = direction;
            Protocol = protocol;
            LocalPorts = localPorts;
            RemotePorts = remotePorts;
            IPv6 = ipv6;
        }
    }

    internal sealed class BlockState
    {
        internal const string Preparing = "preparing";
        internal const string Active = "active";
        internal const string Removing = "removing";

        internal Guid AdapterId;
        internal string Name;
        internal int Index;
        internal Metric[] Original;
        internal string Phase;
        internal bool HasRules;
        internal string Problem;

        internal string Encode()
        {
            // 注意：Windows 防火墙注册表序列化以 '|' 作为字段分隔符，Description 中绝对不能包含 '|'！
            // 因此此处统一使用 ';' 分隔，并将网卡名做 Base64 编码以确保纯 ASCII 安全字符。
            string nameB64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(Name ?? ""));
            return String.Join(";", "v1", Phase, AdapterId.ToString("D"),
                Index.ToString(CultureInfo.InvariantCulture), MetricText(Original[0]),
                MetricText(Original[1]), nameB64);
        }

        internal static bool TryRead(string description, BlockState state)
        {
            if (String.IsNullOrWhiteSpace(description))
                return false;
            string[] parts = description.Split(new[] { ';' }, 7);
            Guid id;
            int index;
            Metric ipv4, ipv6;
            if (parts.Length != 7 || parts[0] != "v1" ||
                (parts[1] != Preparing && parts[1] != Active && parts[1] != Removing) ||
                !Guid.TryParse(parts[2], out id) || id == Guid.Empty ||
                !Int32.TryParse(parts[3], NumberStyles.None, CultureInfo.InvariantCulture, out index) ||
                index <= 0 || !TryMetric(parts[4], out ipv4) || !TryMetric(parts[5], out ipv6) ||
                String.IsNullOrWhiteSpace(parts[6]))
                return false;

            string decodedName;
            try
            {
                decodedName = Encoding.UTF8.GetString(Convert.FromBase64String(parts[6]));
            }
            catch
            {
                return false;
            }
            if (String.IsNullOrWhiteSpace(decodedName))
                return false;

            state.Phase = parts[1];
            state.AdapterId = id;
            state.Index = index;
            state.Original = new[] { ipv4, ipv6 };
            state.Name = decodedName;
            return true;
        }

        private static string MetricText(Metric metric)
        {
            if (!metric.Present)
                return "none";
            return metric.Automatic ? "auto" : metric.Value.ToString(CultureInfo.InvariantCulture);
        }

        private static bool TryMetric(string text, out Metric metric)
        {
            if (text == "none")
            {
                metric = Metric.Missing;
                return true;
            }
            int value;
            bool numeric = Int32.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value);
            metric = new Metric(true, text == "auto", value);
            return text == "auto" || numeric;
        }
    }

    internal sealed class Firewall : IDisposable
    {
        private const int Inbound = 1;
        private const int Outbound = 2;
        private const int AllProfiles = 0x7FFFFFFF;
        private const string AllIPv6Remote = "::-::,::/127,::2-ffff:ffff:ffff:ffff:ffff:ffff:ffff:ffff";
        internal const string Group = "CampusNetSwitch.{95527C61-169D-4A35-94A9-803963610E7D}";
        private static readonly string Prefix = Group + ".";
        private static readonly Type RuleType = Type.GetTypeFromProgID("HNetCfg.FwRule", true);
        private static readonly RuleSpec[] Specs = BuildSpecs();
        private static readonly Metric BlockedMetric = new Metric(false, 9999);
        private static readonly Metric AutoMetric = new Metric(true, 0);

        private readonly dynamic policy;
        private readonly dynamic rules;

        internal Firewall()
        {
            policy = Activator.CreateInstance(Type.GetTypeFromProgID("HNetCfg.FwPolicy2", true));
            try { rules = policy.Rules; }
            catch { Release(policy); throw; }
        }

        public void Dispose()
        {
            Release(rules);
            Release(policy);
        }

        private static RuleSpec[] BuildSpecs()
        {
            List<RuleSpec> list = new List<RuleSpec> {
                new RuleSpec("TCP.Out", Outbound, 6),
                new RuleSpec("TCP.In", Inbound, 6),
                new RuleSpec("UDP.Out.Remote", Outbound, 17, "*", "1-66,68-65535"),
                new RuleSpec("UDP.Out.Local", Outbound, 17, "1-67,69-65535", "67"),
                new RuleSpec("UDP.In.Local", Inbound, 17, "1-67,69-65535", "*"),
                new RuleSpec("UDP.In.Remote", Inbound, 17, "68", "1-66,68-65535"),
                new RuleSpec("IPv6.All.Out", Outbound, 256, "*", "*", true),
                new RuleSpec("IPv6.All.In", Inbound, 256, "*", "*", true),
                new RuleSpec("ICMPv4.Out", Outbound, 1),
                new RuleSpec("IGMP.Out", Outbound, 2),
                new RuleSpec("IPv6Encap.Out", Outbound, 41),
                new RuleSpec("GRE.Out", Outbound, 47),
                new RuleSpec("ESP.Out", Outbound, 50),
                new RuleSpec("AH.Out", Outbound, 51),
                new RuleSpec("ICMPv6.Out", Outbound, 58),
                new RuleSpec("ICMPv6.In", Inbound, 58),
                new RuleSpec("SCTP.Out", Outbound, 132)
            };
            return list.ToArray();
        }

        internal void CheckPolicy(string adapterName)
        {
            using (ServiceController firewall = new ServiceController("MpsSvc"))
            using (ServiceController filtering = new ServiceController("BFE"))
                if (firewall.Status != ServiceControllerStatus.Running ||
                    filtering.Status != ServiceControllerStatus.Running)
                    throw new InvalidOperationException("Windows 防火墙或基础筛选引擎服务未运行。");

            int active = policy.CurrentProfileTypes;
            if ((active & 7) == 0)
                throw new InvalidOperationException("Windows 未报告当前活动的防火墙配置文件。");
            foreach (int profile in new[] { 1, 2, 4 })
            {
                string profileName = profile == 1 ? "域" : profile == 2 ? "专用" : "公用";
                if (!(bool)policy.FirewallEnabled[profile])
                    throw new InvalidOperationException(profileName + "网络的 Windows 防火墙已关闭。请启用后重试。");

                Array excluded = policy.ExcludedInterfaces[profile] as Array;
                if (excluded != null)
                    foreach (object name in excluded)
                        if (String.Equals((string)name, adapterName, StringComparison.OrdinalIgnoreCase))
                            throw new InvalidOperationException("目标网卡被排除在" + profileName + "网络的防火墙保护之外。");
            }

            if ((int)policy.LocalPolicyModifyState != 0)
                throw new InvalidOperationException("当前 Windows 防火墙策略可能会忽略本地规则。");
        }

        internal BlockState ReadState(List<Adapter> adapters)
        {
            BlockState state = new BlockState();
            Dictionary<string, object> owned = ReadOwned();
            try
            {
                state.HasRules = owned.Count != 0;
                if (!state.HasRules)
                    return state;

                object marker;
                if (!owned.TryGetValue(Prefix + Specs[0].Key, out marker) ||
                    !BlockState.TryRead((string)((dynamic)marker).Description, state))
                {
                    state.Problem = "防火墙里的封锁记录缺失或损坏。";
                    return state;
                }

                if (state.Phase != BlockState.Active)
                {
                    state.Problem = "上一次操作未完成，可以继续清理。";
                    return state;
                }

                Adapter adapter = WindowsNetwork.FindWired(adapters, state.AdapterId);
                if (adapter == null || !String.Equals(adapter.Name, state.Name, StringComparison.OrdinalIgnoreCase))
                {
                    state.Problem = "原有线网卡已移除或改名。";
                    return state;
                }

                if (owned.Count != Specs.Length)
                {
                    state.Problem = "部分防火墙规则缺失或存在多余规则。";
                    return state;
                }

                foreach (RuleSpec spec in Specs)
                {
                    object rule;
                    if (!owned.TryGetValue(Prefix + spec.Key, out rule) || !RuleMatches(rule, spec, state.Name))
                    {
                        state.Problem = "有防火墙规则被修改或禁用。";
                        return state;
                    }
                }

                try
                {
                    if (adapter.Disabled)
                    {
                        state.Problem = "目标有线网卡当前已在系统设置中禁用。";
                        return state;
                    }
                    CheckPolicy(state.Name);
                    Metric[] metrics = WindowsNetwork.ReadMetrics(adapter.Index);
                    if ((state.Original[0].Present && !metrics[0].Matches(BlockedMetric)) ||
                        (state.Original[1].Present && !metrics[1].Matches(BlockedMetric)))
                        state.Problem = "有线网卡的 IPv4 或 IPv6 跃点已变更。";
                }
                catch (Exception error)
                {
                    state.Problem = error.Message;
                }

                return state;
            }
            finally
            {
                ReleaseOwned(owned);
            }
        }

        internal void Enable(Guid adapterId)
        {
            Adapter adapter = WindowsNetwork.RequireWired(adapterId);
            if (adapter.Disabled)
                throw new InvalidOperationException("当前有线网卡「" + adapter.Name +
                    "」在系统中处于“已禁用”状态。请先在 Windows 网络设置中将其“启用”，之后直接用本软件一键封锁/解封即可（无需再手动禁用网卡）。");
            CheckPolicy(adapter.Name);
            Dictionary<string, object> existing = ReadOwned();
            try
            {
                if (existing.Count != 0)
                    throw new InvalidOperationException("已有封锁规则，请先解除封锁或清理规则。");
            }
            finally { ReleaseOwned(existing); }

            BlockState state = new BlockState {
                AdapterId = adapter.Id, Index = adapter.Index, Name = adapter.Name,
                Original = WindowsNetwork.ReadMetrics(adapter.Index), Phase = BlockState.Active
            };

            bool[] metricAttempted = new bool[2];
            string currentStep = "准备规则";
            try
            {
                foreach (RuleSpec spec in Specs)
                {
                    currentStep = "添加防火墙规则 " + spec.Key;
                    dynamic rule = CreateRule(spec, state.Name, spec == Specs[0] ? state.Encode() : null);
                    try { rules.Add(rule); }
                    finally { Release(rule); }
                }
                for (int slot = 0; slot < 2; slot++)
                {
                    if (!state.Original[slot].Present)
                        continue;
                    currentStep = "修改 " + (slot == 0 ? "IPv4" : "IPv6") + " 路由跃点";
                    metricAttempted[slot] = true;
                    WindowsNetwork.SetMetric(adapter.Id, slot, BlockedMetric);
                }
                currentStep = "刷新 DNS 缓存";
                WindowsNetwork.FlushDns();

                currentStep = "校验生效状态";
                BlockState result = ReadState(WindowsNetwork.ReadAdapters());
                if (!result.HasRules || result.Problem != null)
                    throw new InvalidOperationException(result.Problem ?? "系统未保留防火墙规则。");
            }
            catch (Exception error)
            {
                List<string> rollbackErrors = new List<string>();
                for (int slot = 0; slot < 2; slot++)
                    if (metricAttempted[slot])
                    {
                        int family = slot;
                        Try(delegate { WindowsNetwork.SetMetric(adapter.Id, family, state.Original[family]); },
                            rollbackErrors);
                    }
                Try(delegate { RemoveOwned(false); }, rollbackErrors);
                string detail = rollbackErrors.Count == 0 ? "已回滚。" :
                    "回滚未完成，可在主界面继续清理。\r\n" + String.Join("\r\n", rollbackErrors.ToArray());
                throw new InvalidOperationException("开启封锁失败（" + currentStep + "）：" + error.Message + "\r\n" + detail, error);
            }
        }

        internal void Disable()
        {
            BlockState state = ReadState(WindowsNetwork.ReadAdapters());
            if (!state.HasRules)
                return;

            if (state.AdapterId == Guid.Empty)
            {
                RemoveOwned(false);
                WindowsNetwork.FlushDns();
                try { WindowsNetwork.RestoreSystemProxy(); } catch { }
                throw new InvalidOperationException("已移除本软件的规则。封锁记录损坏，无法识别原网卡以恢复跃点。");
            }

            bool restoreOriginal = state.Phase == BlockState.Preparing;

            Adapter adapter = WindowsNetwork.FindWired(WindowsNetwork.ReadAdapters(), state.AdapterId);
            if (adapter != null && !adapter.Disabled)
                for (int slot = 0; slot < 2; slot++)
                    if (state.Original[slot].Present)
                        WindowsNetwork.SetMetric(adapter.Id, slot, restoreOriginal ? state.Original[slot] : AutoMetric);

            RemoveOwned(false);
            WindowsNetwork.FlushDns();
            WindowsNetwork.RestoreSystemProxy();
            if (adapter == null)
                throw new InvalidOperationException("已清理封锁规则。系统中找不到原有线网卡，无法恢复其跃点。");
        }

        private void RemoveOwned(bool keepMarker)
        {
            Dictionary<string, object> owned = ReadOwned();
            string marker = Prefix + Specs[0].Key;
            List<string> errors = new List<string>();
            try
            {
                foreach (string name in owned.Keys)
                    if (name != marker)
                        Try(delegate { rules.Remove(name); }, errors);
                if (!keepMarker && errors.Count == 0 && owned.ContainsKey(marker))
                    rules.Remove(marker);
            }
            finally { ReleaseOwned(owned); }

            if (errors.Count != 0)
                throw new InvalidOperationException("部分规则未能移除。\r\n" + String.Join("\r\n", errors.ToArray()));

            owned = ReadOwned();
            try
            {
                if (owned.Count != (keepMarker && owned.ContainsKey(marker) ? 1 : 0))
                    throw new InvalidOperationException("系统仍保留本软件的防火墙规则。");
            }
            finally { ReleaseOwned(owned); }
        }

        private Dictionary<string, object> ReadOwned()
        {
            Dictionary<string, object> result = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
            IEnumerator iterator = ((IEnumerable)rules).GetEnumerator();
            try
            {
                while (iterator.MoveNext())
                {
                    dynamic rule = iterator.Current;
                    bool retained = false;
                    try
                    {
                        string name = rule.Name;
                        if (name.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase) &&
                            String.Equals((string)rule.Grouping, Group, StringComparison.Ordinal))
                        {
                            result.Add(name, rule);
                            retained = true;
                        }
                    }
                    finally { if (!retained) Release(rule); }
                }
                return result;
            }
            catch { ReleaseOwned(result); throw; }
            finally { Release(iterator); }
        }

        private static object CreateRule(RuleSpec spec, string adapterName, string description)
        {
            dynamic rule = Activator.CreateInstance(RuleType);
            try
            {
                rule.Name = Prefix + spec.Key;
                if (!String.IsNullOrEmpty(description))
                    rule.Description = description;
                rule.Grouping = Group;
                rule.Protocol = spec.Protocol;
                rule.Direction = spec.Direction;
                rule.Profiles = AllProfiles;
                rule.Action = 0;
                rule.Interfaces = new object[] { adapterName };

                if (spec.Protocol == 17)
                {
                    if (spec.LocalPorts != "*")
                        rule.LocalPorts = spec.LocalPorts;
                    if (spec.RemotePorts != "*")
                        rule.RemotePorts = spec.RemotePorts;
                }
                if (spec.IPv6)
                {
                    rule.RemoteAddresses = AllIPv6Remote;
                }
                rule.Enabled = true;
                return rule;
            }
            catch { Release(rule); throw; }
        }

        private static bool RuleMatches(dynamic rule, RuleSpec spec, string adapterName)
        {
            Array interfaces = rule.Interfaces as Array;
            if (interfaces == null || interfaces.Rank != 1 || interfaces.Length != 1 ||
                !String.Equals(interfaces.GetValue(interfaces.GetLowerBound(0)) as string, adapterName,
                    StringComparison.OrdinalIgnoreCase))
                return false;

            string actualRemote = (string)rule.RemoteAddresses;
            bool remoteOk = spec.IPv6
                ? (!String.IsNullOrWhiteSpace(actualRemote) && actualRemote != "*")
                : MatchesScope(actualRemote, "*");
            int profiles = rule.Profiles;
            return (bool)rule.Enabled && (int)rule.Action == 0 && (int)rule.Direction == spec.Direction &&
                (int)rule.Protocol == spec.Protocol && (profiles & 7) == 7 &&
                String.IsNullOrEmpty((string)rule.ApplicationName) && String.IsNullOrEmpty((string)rule.ServiceName) &&
                String.Equals((string)rule.InterfaceTypes, "All", StringComparison.OrdinalIgnoreCase) &&
                MatchesScope((string)rule.LocalAddresses, "*") &&
                remoteOk &&
                ((spec.Protocol != 6 && spec.Protocol != 17) ||
                    (MatchesScope((string)rule.LocalPorts, spec.LocalPorts) &&
                     MatchesScope((string)rule.RemotePorts, spec.RemotePorts))) &&
                ((spec.Protocol != 1 && spec.Protocol != 58) ||
                    MatchesScope((string)rule.IcmpTypesAndCodes, "*"));
        }

        private static bool MatchesScope(string actual, string expected)
        {
            return String.Equals(actual, expected, StringComparison.OrdinalIgnoreCase) ||
                (expected == "*" && String.IsNullOrEmpty(actual));
        }

        private static void ReleaseOwned(Dictionary<string, object> owned)
        {
            foreach (object rule in owned.Values)
                Release(rule);
        }

        private static void Release(object value)
        {
            if (value != null && Marshal.IsComObject(value))
                Marshal.ReleaseComObject(value);
        }

        private static void Try(Action action, List<string> errors)
        {
            try { action(); }
            catch (Exception error) { errors.Add(error.Message); }
        }
    }
}

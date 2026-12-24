# 校园网封锁开关 (CampusNetSwitch)

[![AI Generated](https://img.shields.io/badge/AI%20Generated-100%25%20Vibe%20Coding-7C3AED?style=flat-square)](https://github.com/mlcbsjm/CampusNetSwitch)
[![Platform](https://img.shields.io/badge/Platform-Windows%2010%20%2F%2011%20(x64)-0078D6?style=flat-square)](https://github.com/mlcbsjm/CampusNetSwitch/releases)
[![License: MIT](https://img.shields.io/badge/License-MIT-16A34A?style=flat-square)](LICENSE)

> **透明声明（AI 生成说明）**：本项目的全部代码与文档均由个人需求驱动、通过 **AI 生成（AI-Generated / Vibe Coding）** 完成，并经过真机实网环境验证。源码完全公开且支持使用系统自带编译器一键构建，欢迎审阅代码或按需自行编译。

一款面向 **Windows 10 / 11** 的超轻量级双网卡分流与有线网络临时隔离开关（单文件约 **62.5 KB**，零第三方依赖）。

适用于电脑同时连接 **有线以太网（如校园网/企业网网页认证网络）** 与 **个人无线热点（Wi-Fi）** 的场景：在不拔出网线（避免物理接口磨损）、不在系统设置中禁用有线网卡（避免网页 Portal 认证掉线重输账号密码）的前提下，一键封锁有线网卡的外网通信并将系统流量无缝切换至无线网络；解除封锁后秒级恢复有线网络正常通行。

![软件界面预览](docs/preview.png)

---

## 核心特性

- **不断网线、不掉网页登录状态**
  保持有线网卡物理链路在线与二层 ARP 正常应答，在防火墙拦截规则中仅针对 **IPv4 系统 DHCP 续租（UDP 本地 68 ↔ 远端 67 端口）** 保留最小豁免通道，防止长时间切换期间有线 IP 租约过期导致网页认证被踢下线。
- **单网卡全协议硬隔离（IPv4 + IPv6 双栈防漏）**
  直接通过 Windows 原生防火墙接口（`HNetCfg.FwPolicy2`）对选定的物理有线网卡下发入站/出站拦截规则，覆盖 TCP、非 DHCP 的全部 UDP（含 DNS 53、QUIC 443 等）、全部 IPv6 流量及常见底层隧道协议。即使无线热点中途信号闪断，流量也绝不会回退到有线网络。
- **自动路由跃点切换、DNS 刷新与系统代理自动恢复**
  封锁时自动将有线网卡的 IPv4 / IPv6 路由跃点数（Interface Metric）降级为 `9999`，引导操作系统与虚拟网卡类网络工具自动绑定无线网卡作为第一顺位出口，并调用系统 `DnsFlushResolverCache` 秒级清空旧 DNS 缓存；解封时自动无痕恢复网卡原有跃点配置，并通过 `wininet.dll` 静默**重新开启 Windows 系统代理中的“自动检测设置”并关闭可能残留的“手动使用代理服务器”**，彻底避免因代理客户端未还原设置而导致的断网问题。
- **精准硬件级网卡识别**
  基于 `MSFT_NetAdapter` 硬件特征筛选物理有线以太网卡（即使当前未插网线或已禁用也可识别并提示状态），自动排除 `WLAN`、蓝牙以及 `TUN / TAP / Wintun / Meta / Hyper-V / VMware` 等虚拟网卡，绝不误伤无线网与虚拟隧道。
- **零后台内存占用 & 异常自动回滚**
  拦截规则由 Windows 内核筛选引擎（WFP）直接执行，封锁后即使关闭本软件窗口，防护状态依然保持生效；重新打开软件会自动从系统防火墙同步真实状态。若封锁过程中任意步骤异常，自动执行完整回滚清理。
- **极致轻量与透明构建**
  纯原生 C# 编写，仅调用 Windows 系统自带的 `.NET Framework 4.x` 编译运行，无需安装任何运行时或附带外部 DLL，支持 Windows 11 高分屏（100% ~ 200% DPI）清晰渲染。

---

## 快速使用

1. 前往本仓库右侧 **[Releases](../../releases)** 页面下载最新的 `校园网封锁开关.exe`（可放在桌面或任意位置，单文件直接运行）。
2. 双击运行 `校园网封锁开关.exe`，在弹出的 Windows 管理员权限（UAC）提示中点击 **“是”**。
3. **切换至无线热点隔离模式时**：
   - 自行确认电脑已连接个人 Wi-Fi 热点；
   - 点击软件中的 **【一键封锁】**，顶部状态变为红橙色 **`■ 校园网已封锁（防漏保护生效中）`**；
   - 再开启你需要通过无线热点运行的网络工具或虚拟专用网络客户端。
4. **恢复使用有线校园网时**：
   - 先关闭相关网络工具/客户端连接；
   - 点击软件中的 **【一键解除封锁】**，顶部状态变回绿色 **`● 校园网正常通行（未封锁）`**，即可直接使用有线网络，无需重新网页登录。

> **注意**：如果你此前在 Windows 系统设置中手动将“以太网”设为了“禁用”，请先在系统设置中将其重新“启用”，后续直接用本软件一键封锁/解封即可，无需再手动禁用网卡。

---

## 从源码自行编译

本项目不需要安装 Visual Studio 或额外的 SDK，直接调用每台 Windows 10 / 11 系统自带的 `.NET Framework 4.x` 编译器（`csc.exe`）即可在 1 秒内完成图标生成与单文件编译：

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1
```

编译产物位于 `.\build\CampusNetSwitch.exe`。

---

## 项目结构

| 文件 | 说明 |
| :--- | :--- |
| `Program.cs` | WinForms 高分屏自适应卡片界面、实时连接状态轮询与单实例控制 |
| `Firewall.cs` | Windows Defender 防火墙 COM 规则管理、一致性校验与故障自动回滚 |
| `WindowsNetwork.cs` | `MSFT_NetAdapter` 物理有线网卡识别、IPv4/IPv6 跃点数读写、DNS 缓存刷新与 `wininet.dll` 系统代理恢复 |
| `GenerateIcon.cs` | 构建期自动绘制并生成 `16 / 32 / 48 / 256` 四尺寸高清 `.ico` 应用图标 |
| `app.manifest` | Windows UAC 管理员权限请求与高 DPI 感知声明 |
| `build.ps1` | 零依赖一键构建脚本 |

---

## 开源许可

本项目基于 [MIT License](LICENSE) 开源。

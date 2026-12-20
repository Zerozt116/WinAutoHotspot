# WinAutoHotspot（Windows 自动热点助手）

[![Build & Release](https://github.com/Zerozt116/WinAutoHotspot/actions/workflows/build-and-release.yml/badge.svg)](https://github.com/Zerozt116/WinAutoHotspot/actions/workflows/build-and-release.yml)
[![Latest Release](https://img.shields.io/github/v/release/Zerozt116/WinAutoHotspot)](https://github.com/Zerozt116/WinAutoHotspot/releases/latest)
[![Platform](https://img.shields.io/badge/Platform-Windows%2010%20(2004%2B)%20%7C%20Windows%2011%20x64-0078D6)](https://github.com/Zerozt116/WinAutoHotspot/releases/latest)
[![.NET](https://img.shields.io/badge/.NET-8.0-512BD4)](https://dotnet.microsoft.com/)
[![License: MIT](https://img.shields.io/badge/License-MIT-green.svg)](LICENSE)

一款轻量、免安装、开箱即用的 **Windows 10/11 移动热点开机自启与防休眠常开守护工具**。

彻底解决 Windows 原生移动热点的三大痛点：
1. **开机网卡联网延迟**导致热点无法随开机自动拉起；
2. **无设备连接约 5 分钟后**被 Windows 默认节能策略自动关闭；
3. **电脑睡眠 / 休眠唤醒后**热点掉线不会自动恢复。

---

## 快速下载使用（免安装）

1. 前往 [Releases 页面](https://github.com/Zerozt116/WinAutoHotspot/releases/latest) 下载单文件可执行程序 **`WinAutoHotspot.exe`**（已内置所需运行时，无需安装 `.NET`）。
2. 将 `WinAutoHotspot.exe` 放到任意常用文件夹（例如 `D:\Tools\WinAutoHotspot.exe`），双击即可运行。
3. 首次启动默认自动开启热点并启用**「开机自动开启热点」**与**「热点常开守护」**：
   - 点击窗口右上角 `×` 会最小化到右下角系统托盘继续在后台守护；
   - 如需彻底退出，右键点击托盘图标选择**「退出程序」**；
   - 后台运行时再次双击桌面图标，会自动唤醒并置顶已有设置窗口（防止多开冲突）。

---

## 核心特性与技术亮点

- **原生 WinRT 进程内直调**：直接调用 Windows 10/11 原生 `NetworkOperatorTetheringManager` 与 `NetworkInformation` 接口，不依赖已废弃的 `netsh hostednetwork`，不拉起 PowerShell 子进程，无命令行黑框闪烁，后台常驻内存仅约 25 MB。
- **免 UAC 静默自启 + 便携路径自愈**：以普通用户权限（`asInvoker`）运行，避免 `HKCU\...\Run` 开机自启被系统 UAC 静默拦截；且每次启动会自动校验当前 `.exe` 路径，即使把便携程序移动到新目录，开机自启路径也会自动修复。
- **智能等待网络就绪**：开机阶段外网未就绪时自动静默等待，通过 `NetworkStatusChanged` 事件（1.5s 防抖）在联网瞬间自动拉起热点；瞬态异常按 `2s → 4s → 8s → 15s → 30s` 指数退避重试，确定性错误（如 Wi-Fi 开关关闭）给出明确中文提示并停止无效轮询。
- **常开守护与“手动关闭暂停”**：定期巡检热点状态并监听 `SystemEvents.PowerModeChanged` 睡眠唤醒事件，掉线自动重连；仅当用户主动点击「关闭热点」时暂停自动重开，直到再次手动开启或下次开机。
- **单页极简界面与动态托盘**：支持查看当前连接设备数、实时修改中英文热点名称（按 UTF-8 32 字节校验）、密码及广播频段（自动 / 2.4 GHz / 5 GHz）；4 色 GDI+ 动态矢量托盘图标直观区分运行中、等待网络、已关闭和异常状态。
- **干净便携的数据存储**：不在桌面或 `.exe` 同级目录产生杂乱文件，配置与 1 MB 滚动日志统一保存在 `%LOCALAPPDATA%\WinAutoHotspot\`，且日常不落盘明文热点密码。

```text
+----------------------------------------------------+
|  WinAutoHotspot - Windows 自动热点助手       [_][×] |
+----------------------------------------------------+
|  ┌──────────────────────────────────────────────┐  |
|  │ ● 热点已开启                                  │  |
|  │   已连接设备：2 / 8 台    频段：自动          │  |
|  └──────────────────────────────────────────────┘  |
|  热点名称 (SSID)                       13/32 字节  |
|  [ My-PC-Hotspot                                ]  |
|  热点密码 (8~63 位英文/数字/符号)                  |
|  [ ••••••••••••                         ] [显示]   |
|  广播频段                                          |
|  [ 自动 (推荐)          ▼ ]      [  保存配置  ]     |
|  [                   关闭热点                   ]  |
|  ────────────────────────────────────────────────  |
|  [✓] 开机自动开启热点（静默驻留右下角托盘）         |
|  [✓] 热点常开守护（断线 / 休眠 / 唤醒自动重开）     |
|                                         [查看日志] |
+----------------------------------------------------+
```

---

## 本地数据目录

- 配置文件：`%LOCALAPPDATA%\WinAutoHotspot\config.json`
- 运行日志：`%LOCALAPPDATA%\WinAutoHotspot\logs\app.log`（单文件上限 1 MB，自动滚动保留 1 份备份）

---

## 从源码构建与测试

环境要求：[.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)（支持在 **Windows** 原生编译，也支持在 **macOS / Linux** 上直接跑核心单元测试并交叉编译 Windows 单文件 `.exe`）。

```bash
# 1. 运行核心状态机、校验器与存储单元测试（跨平台）
dotnet test tests/WinAutoHotspot.Core.Tests/WinAutoHotspot.Core.Tests.csproj -c Release

# 2. 发布 Windows 64 位零依赖单文件 exe（macOS / Linux 可直接运行脚本）
./scripts/publish-win-x64.sh
```

在 Windows PowerShell 中直接发布：

```powershell
dotnet publish src/WinAutoHotspot.App/WinAutoHotspot.App.csproj `
  -c Release `
  -r win-x64 `
  --self-contained true `
  -p:PublishSingleFile=true `
  -p:IncludeNativeLibrariesForSelfExtract=true `
  -p:EnableCompressionInSingleFile=true `
  -p:ContinuousIntegrationBuild=true `
  -p:DebugType=none `
  -p:DebugSymbols=false `
  -o dist/win-x64
```

详细架构设计、状态机流转、WinRT 错误码转译及模块契约请参阅 [docs/开发文档.md](docs/开发文档.md)。

---

## 开源协议

本项目基于 [MIT License](LICENSE) 开源。

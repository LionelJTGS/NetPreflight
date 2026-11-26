# AI 网络环境自检 (`NetPreflight`)

一个免费、开源、跨平台（Windows + macOS）的本地桌面诊断工具，基于 **.NET 10 + Avalonia UI** 构建，用于在启动 **Claude 桌面版（默认）** 或 **Claude Code** 前自动检测当前网络出口、IP 风险、地区合规、DNS 泄漏、WebRTC/UDP 泄漏、代理设置与服务连通性，并以绿 / 黄 / 红三色提示风险。

> **声明**：本工具为非官方网络诊断工具，与 Anthropic 无关。

## 界面预览

| 环境检测仪表盘 | IP 变更历史时间线 | 后台监测弹窗提醒 |
| --- | --- | --- |
| ![主界面](docs/screenshots/main.png) | ![IP 历史](docs/screenshots/history.png) | ![监测弹窗](docs/screenshots/toast.png) |

## 下载与安装

下载地址：https://github.com/LionelJTGS/NetPreflight/releases

可在 GitHub Releases 页面下载对应平台的构建产物（无代码签名证书，首次运行按下方系统提示放行即可）：

### Windows (`win-x64`)
- **安装版**：`NetPreflight-<version>-win-x64-setup.exe`（默认安装到当前用户目录 `%LOCALAPPDATA%\Programs\NetPreflight`，无需管理员权限）。
- **便携绿色版**：`NetPreflight-<version>-win-x64-portable.zip`（解压后直接运行 `NetPreflight.App.exe`）。
- **SmartScreen 拦截提示**：由于未使用付费代码签名证书，Windows 可能弹出「Windows 已保护你的电脑」，点击 **「更多信息」→「仍要运行」** 即可。

### macOS (`osx-arm64` Apple Silicon / `osx-x64` Intel)
- 下载对应架构的 `NetPreflight-<version>-<arch>.dmg`，双击打开后将 **AI 网络环境自检** 拖入 `Applications` 文件夹。
- **Gatekeeper 首次放行**：因为仅作本地临时签名（ad-hoc），首次直接双击可能提示「无法验证开发者」或「已损坏」。请任选以下方式放行一次：
  1. 在「访达 → 应用程序」中 **右键点击应用 → 打开**，在弹窗中再次确认「打开」；
  2. 或在终端执行：
     ```bash
     xattr -dr com.apple.quarantine /Applications/NetPreflight.app
     ```

## 启动目标（Claude 桌面版 vs Claude Code）

- **Claude 桌面版 (`desktop`，默认)**：桌面版基于 Electron / Chromium，**跟随系统代理**（或 TUN），忽略 `HTTPS_PROXY` / `HTTP_PROXY` 环境变量；内嵌 Chromium 还会暴露时区、语言和 WebRTC。Windows 上自动探测安装路径 / StartApps AUMID / 开始菜单快捷方式；macOS 上自动探测 `/Applications/Claude.app` 与 `~/Applications/Claude.app`。若检测到桌面版已在运行，会弹窗询问是**重启以应用当前网络环境**还是仅切换窗口。
- **Claude Code (`code`)**：命令行客户端默认**忽略系统代理**，只读取 `HTTPS_PROXY` / `HTTP_PROXY` 环境变量；当系统代理已开启且 `injectSystemProxy` 为 `true` 时，工具会在检测与启动终端时自动注入环境变量。
- 在右上角分段切换开关选择启动目标，会自动保存状态并按新目标的代理规则重新检测。
- **IP 历史、健康分与系统托盘**：支持 10 项并发极速自检、0–100 环境健康评分与较上次对比、警告/失败项即时修复建议（支持一键打开系统时间/区域设置或配置文件）、单条 `Warn` 风险忽略、相邻同 IP/同国家历史自动合并时间线，以及系统托盘定时后台监测（当出口 IP/国家切换、切换至不支持地区或断网时在右下角弹出轻量提醒）；每次检测都会弹出出口国家国旗与世界地图飞线特效、检测中雷达扫描、卡片翻牌揭晓，检测完成后弹出健康分滚动与 S/A/B/C/D 等级盖章特效，支持切换时间线入场动画、「节点护照」集章标签页、4 种内置皮肤 + 跟随系统（右上角调色板按钮）以及托盘图标随健康分变色/异常闪烁，均可通过 `enableAnimations: false` 关闭动画。

## 10 项自检说明

1. **代理配置 (`proxy`)**：按所选目标（桌面版看系统代理，Code 看环境变量及自动注入）检查代理路径及 SOCKS 提醒。
2. **出口 IP (`ip`)**：优先通过 `claude.ai/cdn-cgi/trace` 获取 Anthropic 实际看到的出口 IP（依次回退 Cloudflare Trace / ipify），结合 `ip-api.com` 显示国家、城市、ISP、ASN，并对比通用出口 IP 是否分流不一致。
3. **地区支持 (`region`)**：交叉核对 Trace、`ip-api.com`、`ipapi.is`、`proxycheck.io` 国家代码是否在黑名单中，多库分歧时标黄。
4. **IP 类型 (`iptype`)**：结合 `ip-api.com`、`proxycheck.io` 与 `ipapi.is` 识别 Tor / 滥用 IP（红）、机房 / 数据中心 / VPN / 代理（黄）或住宅 / 移动宽带（绿）。
5. **IP 风险评分 (`risk`)**：读取 `proxycheck.io` 风险评分（`< 34` 绿、`34~66` 黄、`>= 67` 红）。
6. **时区与语言 (`locale`)**：比对系统时区偏移与出口 IP 时区，以及系统文化/地区设置是否在受限名单中（本项最高仅给黄灯）。
7. **DNS 泄漏 (`dns`)**：使用系统 DNS 查询 `whoami.akamai.net` 与 `o-o.myaddr.l.google.com`；命中 `198.18.0.0/15`（TUN/Fake-IP）视为代理接管直接通过，否则核查解析器属地。
8. **IP 变更历史 (`history`)**：对比本地 `history.json`（保留最近 200 条），检测 24 小时内跨国切换或 7 天内涉及 ≥3 个国家/地区。
9. **服务连通性 (`conn`)**：探测 `claude.ai/cdn-cgi/trace` 与 `api.anthropic.com/v1/models`（无 Key 返回 `401` 表示可达，`403` 或超时标红）。
10. **WebRTC/UDP 泄漏 (`webrtc`)**：向 STUN 服务器发送 RFC 5389 UDP Binding 请求并与 HTTPS 出口对比，提示桌面版或网页版潜在 WebRTC 泄漏，并展示本机网卡本地候选地址。

## 配置文件与数据目录

- **Windows**：`%APPDATA%\ClaudePreflight\`（与旧版 PowerShell 脚本目录保持兼容，原有历史记录自动继承）
- **macOS**：`~/Library/Application Support/NetPreflight/`

目录下包含 `config.json`、`state.json`、`history.json` 与 `log.txt`（可通过界面上的「打开配置」按钮直接编辑 `config.json`）：

| 配置项 | 默认值 | 说明 |
| --- | --- | --- |
| `launchTarget` | `"desktop"` | 默认启动目标：`"desktop"`（Claude 桌面版）或 `"code"`（Claude Code） |
| `claudeDesktopPath` | `""` | 可选，手动指定 Claude 桌面版路径（Windows `.exe`/`.lnk` 或 macOS `.app`） |
| `unsupportedCountries` | `["CN","HK","MO",...]` | 不支持国家/地区代码黑名单 |
| `autoLaunchOnPass` | `true` | 全部绿灯时是否倒计时自动启动 |
| `autoLaunchCountdownSec` | `3` | 自动启动倒计时秒数 |
| `injectSystemProxy` | `true` | 针对 Claude Code：未设代理环境变量时是否自动注入系统 HTTP 代理 |
| `useWindowsTerminal` | `true` | Windows 上启动 Claude Code 时是否优先使用 Windows Terminal (`wt.exe`) |
| `claudeCommand` | `"claude"` | Claude Code 可执行命令名或完整路径 |
| `claudeArgs` | `""` | 传递给 Claude Code 的附加参数 |
| `workDir` | `""` | Claude Code 默认工作目录 |
| `timeoutSec` | `8` | 单次 HTTP 请求超时（秒） |
| `riskWarn` / `riskFail` | `34` / `67` | IP 风险评分黄灯 / 红灯阈值 |
| `latencyWarnMs` | `1500` | 接口延迟黄灯阈值（毫秒） |
| `stunServers` | `["stun.l.google.com:19302", "stun.cloudflare.com:3478"]` | UDP/STUN 检测服务器列表 |
| `webrtcFailOnUnsupported` | `true` | UDP 泄漏到不支持地区 IP 时是否标红（设为 `false` 降级为黄灯） |
| `minimizeToTray` | `true` | 最小化窗口时是否隐藏到系统托盘 |
| `enableAnimations` | `true` | 检测特效（国旗弹出、健康分滚动、卡片动画等），设为 `false` 关闭 |
| `ignoredChecks` | `[]` | 已知风险并忽略的检查项 ID 列表（仅限 `Warn` 警告项，`Fail` 不可忽略） |
| `enableMonitor` | `true` | 是否开启后台轻量出口监测，异常或换节点时桌面弹窗提醒 |
| `monitorIntervalMin` | `5` | 后台监测探测间隔（分钟，最小 `1` 分钟） |
| `theme` | `"system"` | 界面皮肤：`system` / `light` / `dark` / `cyber`（赛博朋克）/ `terminal`（复古终端） |

## 隐私与第三方服务 / 资源

详见 [PRIVACY.md](PRIVACY.md)。本工具会访问以下免费公开服务（如接口限流或超时，对应单项会优雅降级为 `Skip`）：
- `claude.ai/cdn-cgi/trace`、`www.cloudflare.com/cdn-cgi/trace`、`api.ipify.org`、`api.anthropic.com`
- `ip-api.com`（**免费接口仅限非商业用途**）
- `api.ipapi.is`、`proxycheck.io`
- `stun.l.google.com:19302`、`stun.cloudflare.com:3478`
- 国旗图片来自 `flagcdn.com`（Flagpedia），世界地图矢量轮廓来自 [Natural Earth](https://www.naturalearthdata.com/)，均属公有领域（已预打包进应用资源，运行无需联网下载）。

## 从源码构建与发布

前置依赖：**.NET 10 SDK**。

```powershell
# 构建与单元测试
dotnet build NetPreflight.sln -c Release
dotnet test NetPreflight.sln -c Release

# 命令行检测（无需 GUI）
dotnet run --project src/NetPreflight.Cli -c Release -- --target desktop --nolaunch

# Windows 打包（生成便携 zip 与可选 Inno Setup 安装包）
./build/publish-win.ps1
```

在 macOS 上可通过 `./build/publish-mac.sh osx-arm64`（或 `osx-x64`）打包 `.app` 与 `.dmg`；向仓库推送 `v*` 标签（如 `git tag v1.0.0 && git push origin v1.0.0`）会自动触发 [release.yml](.github/workflows/release.yml) 生成 Windows 与 macOS 双端发行包并创建 GitHub Release。

> 说明：macOS 的 bundle identifier 在 [Info.plist](packaging/macos/Info.plist) 中默认配置为占位值 `io.github.netpreflight.app`，可按需修改。旧版零依赖 PowerShell 脚本保留在 `legacy-ps/` 目录供参考。

## 免责声明

- 本工具中的 `unsupportedCountries` 仅为本地参考黑名单，Anthropic 官方支持地区列表请以官方页面为准：<https://www.anthropic.com/supported-countries>。
- 本工具仅如实展示当前本地网络与系统环境特征，**无法保证账号绝对不会被封禁或触发风控**。
- Anthropic 服务条款明确禁止位于不受支持地区的个人或受限主体使用 Claude 服务，用户应自行了解并遵守适用条款与当地法律法规。

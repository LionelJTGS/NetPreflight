# 隐私说明

**AI 网络环境自检 (`NetPreflight`)** 是一款开源、离线的本地桌面诊断工具（非官方工具，与 Anthropic 无关）。本工具不包含任何开发者后台服务器、埋点统计或遥测功能，不会将你的任何信息回传给作者或第三方平台。

## 1. 发送到第三方查询接口的数据

为完成本地网络环境检测，程序在执行自检时会主动向以下公开服务发起实时探测，这些服务会收到来自你当前出口的网络请求及 IP 地址：

| 检测项目 | 请求的目标服务 | 传输的信息 | 用途 |
| --- | --- | --- | --- |
| 出口 IP 与连通性 | `claude.ai/cdn-cgi/trace`、`www.cloudflare.com/cdn-cgi/trace`、`api.ipify.org`、`api.anthropic.com/v1/models` | 当前有效代理出口下的 HTTPS 请求（无 API Key） | 获取当前出口 IP、机房节点及 API 可达性与延迟 |
| IP 归属地与属性 | `ip-api.com`、`api.ipapi.is`、`proxycheck.io` | 上一步测得的出口 IP 地址 | 查询国家/城市、ISP/ASN、IP 类型与公开风险评分 |
| DNS 泄漏检测 | 系统当前 DNS（解析 `whoami.akamai.net`、`o-o.myaddr.l.google.com`）与 `ip-api.com` | 域名解析请求及测得的解析器 IP | 判断 DNS 解析出口是否发生泄漏或跨区 |
| WebRTC / UDP 泄漏 | `stun.l.google.com:19302`、`stun.cloudflare.com:3478`（可在配置中自定义）与 `ip-api.com` | RFC 5389 STUN Binding UDP 数据包及测得的 UDP IP | 检测 UDP 方向是否绕过代理并对比归属地 |

> 提示：你可在软件配置 `config.json` 中自定义 `stunServers` 或 `timeoutSec`。所有第三方接口均适用各自服务条款与隐私政策（其中 `ip-api.com` 免费接口仅限非商业用途）。

## 2. 本地存储的数据

以下文件仅保存在你的本机用户目录下（Windows 为 `%APPDATA%\ClaudePreflight\`，macOS 为 `~/Library/Application Support/NetPreflight/`），不会离开你的设备：
- `config.json`：用户配置项（阈值、默认目标、代理注入开关等）。
- `state.json`：上次选择的启动目标与工作目录。
- `history.json`：最近 200 条出口 IP、国家代码、ASN 与检测时间记录，用于判断 IP 是否频繁跨区切换。
- `log.txt`：本地容错日志（仅记录读写或解析异常消息）。

你可以随时手动删除上述目录以彻底清除所有本地记录。

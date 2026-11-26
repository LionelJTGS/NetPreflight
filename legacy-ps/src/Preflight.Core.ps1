#Requires -Version 5.1
<#
.SYNOPSIS
    Claude Code 启动前环境自检核心逻辑（无 UI 依赖）。
#>

try {
    [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12 -bor 12288
} catch {
    [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
}

Add-Type -AssemblyName System.Net.Http

$script:PfHttpClients = @{}

function Get-PfDefaultConfig {
    <#
    .SYNOPSIS
        返回默认配置对象。
    #>
    [PSCustomObject]@{
        launchTarget            = 'desktop'
        claudeDesktopPath       = ''
        unsupportedCountries    = @('CN', 'HK', 'MO', 'RU', 'BY', 'IR', 'KP', 'SY', 'CU', 'VE', 'AF')
        autoLaunchOnPass       = $true
        autoLaunchCountdownSec = 3
        injectSystemProxy      = $true
        useWindowsTerminal     = $true
        claudeCommand          = 'claude'
        claudeArgs             = ''
        workDir                = ''
        timeoutSec             = 8
        riskWarn                = 34
        riskFail                = 67
        latencyWarnMs           = 1500
        stunServers             = @('stun.l.google.com:19302', 'stun.cloudflare.com:3478')
        webrtcFailOnUnsupported = $true
    }
}

function Get-PfConfig {
    <#
    .SYNOPSIS
        加载 config.json，不存在时写入默认配置，并补全缺失字段。
    #>
    param([string]$ConfigPath)
    $defaults = Get-PfDefaultConfig
    if ([string]::IsNullOrWhiteSpace($ConfigPath)) {
        $ConfigPath = Join-Path (Split-Path $PSScriptRoot -Parent) 'config.json'
    }

    if (-not (Test-Path -LiteralPath $ConfigPath)) {
        $json = $defaults | ConvertTo-Json -Depth 5
        [IO.File]::WriteAllText($ConfigPath, $json, (New-Object Text.UTF8Encoding $false))
        return $defaults
    }

    try {
        $raw = Get-Content -LiteralPath $ConfigPath -Raw -Encoding UTF8
        $loaded = $raw | ConvertFrom-Json
        foreach ($prop in $defaults.PSObject.Properties) {
            if ($null -eq $loaded.PSObject.Properties[$prop.Name]) {
                $loaded | Add-Member -NotePropertyName $prop.Name -NotePropertyValue $prop.Value
            }
        }
        return $loaded
    } catch {
        Write-PfLog "读取配置文件失败，已回退默认配置：$($_.Exception.Message)"
        return $defaults
    }
}

function Get-PfAppDataDir {
    <#
    .SYNOPSIS
        获取并确保 %APPDATA%\ClaudePreflight 目录存在。
    #>
    $dir = Join-Path $env:APPDATA 'ClaudePreflight'
    if (-not (Test-Path -LiteralPath $dir)) {
        $null = New-Item -ItemType Directory -Path $dir -Force
    }
    return $dir
}

function Write-PfLog {
    <#
    .SYNOPSIS
        写入日志到 %APPDATA%\ClaudePreflight\log.txt（静默容错）。
    #>
    param([string]$Message)
    try {
        $logPath = Join-Path (Get-PfAppDataDir) 'log.txt'
        $line = "[$(Get-Date -Format 'yyyy-MM-dd HH:mm:ss')] $Message"
        Add-Content -LiteralPath $logPath -Value $line -Encoding UTF8
    } catch {
        # 日志写入失败不应中断主流程
    }
}

function Get-PfState {
    <#
    .SYNOPSIS
        读取本地运行状态（如上次工作目录与启动目标）。
    #>
    try {
        $statePath = Join-Path (Get-PfAppDataDir) 'state.json'
        if (Test-Path -LiteralPath $statePath) {
            $loaded = Get-Content -LiteralPath $statePath -Raw -Encoding UTF8 | ConvertFrom-Json
            return [PSCustomObject]@{
                workDir      = [string](Get-PfProp $loaded 'workDir' '')
                launchTarget = [string](Get-PfProp $loaded 'launchTarget' '')
            }
        }
    } catch {
        Write-PfLog "读取 state.json 失败：$($_.Exception.Message)"
    }
    return [PSCustomObject]@{ workDir = ''; launchTarget = '' }
}

function Save-PfState {
    <#
    .SYNOPSIS
        保存本地运行状态（工作目录与启动目标，合并保留未传入字段）。
    #>
    param(
        [string]$WorkDir = $null,
        [string]$Target = $null
    )
    try {
        $statePath = Join-Path (Get-PfAppDataDir) 'state.json'
        $existing = Get-PfState
        $nextWorkDir = if ($PSBoundParameters.ContainsKey('WorkDir') -and $null -ne $WorkDir) { $WorkDir } else { [string]$existing.workDir }
        $nextTarget = if ($PSBoundParameters.ContainsKey('Target') -and -not [string]::IsNullOrWhiteSpace($Target)) { $Target } else { [string]$existing.launchTarget }

        $obj = [PSCustomObject]@{
            workDir      = $nextWorkDir
            launchTarget = $nextTarget
        }
        $json = $obj | ConvertTo-Json -Depth 3
        [IO.File]::WriteAllText($statePath, $json, (New-Object Text.UTF8Encoding $false))
    } catch {
        Write-PfLog "保存 state.json 失败：$($_.Exception.Message)"
    }
}

function Get-PfHistory {
    <#
    .SYNOPSIS
        读取历史出口 IP 记录。
    #>
    try {
        $histPath = Join-Path (Get-PfAppDataDir) 'history.json'
        if (Test-Path -LiteralPath $histPath) {
            $raw = Get-Content -LiteralPath $histPath -Raw -Encoding UTF8
            if ([string]::IsNullOrWhiteSpace($raw)) { return @() }
            $parsed = $raw | ConvertFrom-Json
            if ($null -eq $parsed) { return @() }
            return @($parsed)
        }
    } catch {
        Write-PfLog "读取 history.json 失败：$($_.Exception.Message)"
    }
    return @()
}

function Save-PfHistory {
    <#
    .SYNOPSIS
        保存历史出口 IP 记录（最多保留最近 200 条）。
    #>
    param([object[]]$History)
    try {
        $histPath = Join-Path (Get-PfAppDataDir) 'history.json'
        $items = @($History)
        if ($items.Count -gt 200) {
            $items = $items[($items.Count - 200)..($items.Count - 1)]
        }
        $json = ConvertTo-Json -InputObject @($items) -Depth 5
        [IO.File]::WriteAllText($histPath, $json, (New-Object Text.UTF8Encoding $false))
    } catch {
        Write-PfLog "保存 history.json 失败：$($_.Exception.Message)"
    }
}

function New-PfResult {
    <#
    .SYNOPSIS
        构造统一格式的单项检测结果对象。
    #>
    param(
        [Parameter(Mandatory = $true)][string]$Id,
        [Parameter(Mandatory = $true)][string]$Name,
        [Parameter(Mandatory = $true)][ValidateSet('Pass', 'Warn', 'Fail', 'Skip')][string]$Status,
        [Parameter(Mandatory = $true)][string]$Summary,
        [string]$Detail = ''
    )
    $colorMap = @{
        Pass = '#2E7D32'
        Warn = '#F9A825'
        Fail = '#C62828'
        Skip = '#9E9E9E'
    }
    [PSCustomObject]@{
        Id      = $Id
        Name    = $Name
        Status  = $Status
        Summary = $Summary
        Detail  = $Detail
        Color   = $colorMap[$Status]
        Icon    = '●'
    }
}

function Get-PfOverall {
    <#
    .SYNOPSIS
        汇总所有检测项，返回 Green / Yellow / Red（Skip 不影响评级）。
    #>
    param([object[]]$Results)
    $arr = @($Results)
    if (@($arr | Where-Object { $_.Status -eq 'Fail' }).Count -gt 0) { return 'Red' }
    if (@($arr | Where-Object { $_.Status -eq 'Warn' }).Count -gt 0) { return 'Yellow' }
    return 'Green'
}

function Get-PfProp {
    <#
    .SYNOPSIS
        空安全的多层属性读取辅助函数；指定 -Literal 时不按 '.' 拆分（用于 IP 等含点键名）。
    #>
    param(
        $Obj,
        [string]$Path,
        $Default = $null,
        [switch]$Literal
    )
    if ($null -eq $Obj -or [string]::IsNullOrWhiteSpace($Path)) { return $Default }
    $parts = if ($Literal) { @($Path) } else { $Path.Split('.') }
    $cur = $Obj
    foreach ($part in $parts) {
        if ($null -eq $cur) { return $Default }
        if ($cur -is [System.Collections.IDictionary]) {
            if ($cur.Contains($part)) {
                $cur = $cur[$part]
            } else {
                return $Default
            }
        } else {
            $prop = $cur.PSObject.Properties[$part]
            if ($null -ne $prop) {
                $cur = $prop.Value
            } else {
                return $Default
            }
        }
    }
    if ($null -eq $cur) { return $Default }
    return $cur
}

function ConvertFrom-PfProxyServer {
    <#
    .SYNOPSIS
        将 Windows ProxyServer 字符串或代理 URL 规范化为 HTTP(S) 代理 URI；纯 SOCKS 返回 $null。
    #>
    param([string]$ProxyServer)
    if ([string]::IsNullOrWhiteSpace($ProxyServer)) { return $null }
    $s = $ProxyServer.Trim()

    if ($s -match '=') {
        $map = @{}
        foreach ($entry in ($s -split ';')) {
            $item = $entry.Trim()
            if ($item -match '^([^=]+)=(.+)$') {
                $map[$matches[1].Trim().ToLowerInvariant()] = $matches[2].Trim()
            }
        }
        $picked = $null
        if ($map.ContainsKey('https') -and -not [string]::IsNullOrWhiteSpace($map['https'])) {
            $picked = $map['https']
        } elseif ($map.ContainsKey('http') -and -not [string]::IsNullOrWhiteSpace($map['http'])) {
            $picked = $map['http']
        } else {
            return $null
        }
        if ($picked -match '^(?i)socks') { return $null }
        if ($picked -match '^[a-zA-Z][a-zA-Z0-9+\-.]*://') { return $picked }
        return "http://$picked"
    }

    if ($s -match '^(?i)socks') { return $null }
    if ($s -match '^[a-zA-Z][a-zA-Z0-9+\-.]*://') { return $s }
    return "http://$s"
}

function Resolve-PfEffectiveProxy {
    <#
    .SYNOPSIS
        纯函数：根据目标类型（desktop / code）、环境变量与系统代理计算实际出口代理配置。
    #>
    param(
        [ValidateSet('desktop', 'code')][string]$Target = 'desktop',
        [string]$EnvProxy = '',
        [bool]$SystemEnabled = $false,
        [string]$SystemRaw = '',
        [bool]$InjectSystemProxy = $true
    )
    $envTrim = if ([string]::IsNullOrWhiteSpace($EnvProxy)) { $null } else { $EnvProxy.Trim() }
    $sysTrim = if ([string]::IsNullOrWhiteSpace($SystemRaw)) { '' } else { $SystemRaw.Trim() }
    $sysNormalized = if ($SystemEnabled -and -not [string]::IsNullOrWhiteSpace($sysTrim)) {
        ConvertFrom-PfProxyServer -ProxyServer $sysTrim
    } else {
        $null
    }

    $effective = $null
    $source = 'none'
    $inject = $false
    $socksUnsupported = $false

    if ($Target -eq 'desktop') {
        if ($SystemEnabled -and -not [string]::IsNullOrWhiteSpace($sysTrim)) {
            if (-not [string]::IsNullOrWhiteSpace($sysNormalized)) {
                $effective = $sysNormalized
                $source = 'system'
            } elseif ($sysTrim -match '(?i)socks') {
                $socksUnsupported = $true
            }
        }
    } else {
        if (-not [string]::IsNullOrWhiteSpace($envTrim)) {
            $source = 'env'
            if ($envTrim -match '^(?i)socks') {
                $effective = $null
                $socksUnsupported = $true
            } else {
                $effective = ConvertFrom-PfProxyServer -ProxyServer $envTrim
                if ($null -eq $effective) { $socksUnsupported = $true }
            }
        } elseif ($InjectSystemProxy -and $SystemEnabled) {
            if (-not [string]::IsNullOrWhiteSpace($sysNormalized)) {
                $effective = $sysNormalized
                $source = 'system'
                $inject = $true
            } elseif ($sysTrim -match '(?i)socks') {
                $socksUnsupported = $true
            }
        }
    }

    [PSCustomObject]@{
        Target             = $Target
        EnvProxy           = $envTrim
        SystemProxyEnabled = $SystemEnabled
        SystemProxyRaw     = $sysTrim
        SystemProxy        = $sysNormalized
        Effective          = $effective
        Source             = $source
        Inject             = $inject
        SocksUnsupported   = $socksUnsupported
    }
}

function Get-PfProxyInfo {
    <#
    .SYNOPSIS
        解析环境变量与 Windows 系统代理设置，确定目标应用实际使用的代理。
    #>
    param(
        $Config,
        [string]$Target = ''
    )
    $resolvedTarget = if ($Target -in @('desktop', 'code')) {
        $Target
    } else {
        $cfgTarget = [string](Get-PfProp $Config 'launchTarget' 'desktop')
        if ($cfgTarget -eq 'code') { 'code' } else { 'desktop' }
    }

    $envProxy = $null
    if (-not [string]::IsNullOrWhiteSpace($env:HTTPS_PROXY)) {
        $envProxy = $env:HTTPS_PROXY.Trim()
    } elseif (-not [string]::IsNullOrWhiteSpace($env:HTTP_PROXY)) {
        $envProxy = $env:HTTP_PROXY.Trim()
    }

    $sysEnabled = $false
    $sysRaw = ''
    try {
        $regPath = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Internet Settings'
        $reg = Get-ItemProperty -LiteralPath $regPath -ErrorAction SilentlyContinue
        if ($null -ne $reg) {
            if ($reg.ProxyEnable -eq 1 -and -not [string]::IsNullOrWhiteSpace($reg.ProxyServer)) {
                $sysEnabled = $true
                $sysRaw = [string]$reg.ProxyServer
            }
        }
    } catch {
        Write-PfLog "读取系统代理注册表失败：$($_.Exception.Message)"
    }

    $allowInject = [bool](Get-PfProp $Config 'injectSystemProxy' $true)
    return (Resolve-PfEffectiveProxy `
        -Target $resolvedTarget `
        -EnvProxy $envProxy `
        -SystemEnabled $sysEnabled `
        -SystemRaw $sysRaw `
        -InjectSystemProxy $allowInject)
}

function Test-PfFakeIp {
    <#
    .SYNOPSIS
        判断 IPv4 地址是否属于 198.18.0.0/15 (Fake-IP / 基准测试保留段)。
    #>
    param([string]$Ip)
    if ([string]::IsNullOrWhiteSpace($Ip)) { return $false }
    $addr = $null
    if (-not [System.Net.IPAddress]::TryParse($Ip.Trim(), [ref]$addr)) { return $false }
    if ($addr.AddressFamily -ne [System.Net.Sockets.AddressFamily]::InterNetwork) { return $false }
    $bytes = $addr.GetAddressBytes()
    return ($bytes[0] -eq 198) -and ($bytes[1] -eq 18 -or $bytes[1] -eq 19)
}

function Invoke-PfHttp {
    <#
    .SYNOPSIS
        使用 System.Net.Http.HttpClient 发送 HTTP 请求（按代理隔离缓存，永不抛出异常）。
    #>
    param(
        [Parameter(Mandatory = $true)][string]$Url,
        [ValidateSet('GET', 'POST')][string]$Method = 'GET',
        [string]$Body = $null,
        [string]$Proxy = $null,
        [int]$TimeoutSec = 8
    )
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    $req = $null
    $resp = $null
    $cts = $null
    try {
        $key = if ([string]::IsNullOrWhiteSpace($Proxy)) { '__DIRECT__' } else { $Proxy.Trim() }
        if (-not $script:PfHttpClients.ContainsKey($key)) {
            $handler = New-Object System.Net.Http.HttpClientHandler
            if ([string]::IsNullOrWhiteSpace($Proxy)) {
                $handler.UseProxy = $false
            } else {
                $handler.UseProxy = $true
                $handler.Proxy = New-Object System.Net.WebProxy($Proxy.Trim())
            }
            $client = New-Object System.Net.Http.HttpClient($handler)
            $client.Timeout = [TimeSpan]::FromSeconds(120)
            $script:PfHttpClients[$key] = $client
        }
        $client = $script:PfHttpClients[$key]

        $httpMethod = if ($Method -eq 'POST') { [System.Net.Http.HttpMethod]::Post } else { [System.Net.Http.HttpMethod]::Get }
        $req = New-Object System.Net.Http.HttpRequestMessage($httpMethod, $Url)
        $null = $req.Headers.TryAddWithoutValidation('User-Agent', 'Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/130.0.0.0 Safari/537.36')
        $null = $req.Headers.TryAddWithoutValidation('Accept', 'application/json, text/plain, */*')
        if ($Method -eq 'POST' -and $null -ne $Body) {
            $req.Content = New-Object System.Net.Http.StringContent($Body, [System.Text.Encoding]::UTF8, 'application/json')
        }

        if ($TimeoutSec -le 0) { $TimeoutSec = 8 }
        $cts = New-Object System.Threading.CancellationTokenSource([TimeSpan]::FromSeconds($TimeoutSec))
        $resp = $client.SendAsync($req, $cts.Token).GetAwaiter().GetResult()
        $respBody = $resp.Content.ReadAsStringAsync().GetAwaiter().GetResult()
        $sw.Stop()

        return [PSCustomObject]@{
            Ok         = [bool]$resp.IsSuccessStatusCode
            StatusCode = [int]$resp.StatusCode
            Body       = $respBody
            ElapsedMs  = [int]$sw.ElapsedMilliseconds
            Error      = $null
        }
    } catch {
        $sw.Stop()
        $msg = $_.Exception.Message
        if ($null -ne $_.Exception.InnerException) {
            $msg = "$msg ($($_.Exception.InnerException.Message))"
        }
        return [PSCustomObject]@{
            Ok         = $false
            StatusCode = 0
            Body       = ''
            ElapsedMs  = [int]$sw.ElapsedMilliseconds
            Error      = $msg
        }
    } finally {
        if ($null -ne $cts) { $cts.Dispose() }
        if ($null -ne $resp) { $resp.Dispose() }
        if ($null -ne $req) { $req.Dispose() }
    }
}

#region Pure Evaluation Functions (for unit testing and clean separation)

function Get-PfProxyVerdict {
    <#
    .SYNOPSIS
        根据目标应用类型（desktop / code）评估代理配置是否匹配。
    #>
    param(
        [Parameter(Mandatory = $true)]$ProxyInfo,
        [bool]$InjectSystemProxy = $true
    )
    $target = [string](Get-PfProp $ProxyInfo 'Target' 'code')
    if ($target -ne 'desktop' -and $target -ne 'code') { $target = 'code' }

    if ($target -eq 'desktop') {
        $detailLines = @(
            '目标：Claude 桌面版（Electron，跟随 Windows 系统代理）',
            "环境变量代理 (HTTPS_PROXY / HTTP_PROXY): $(if ($ProxyInfo.EnvProxy) { $ProxyInfo.EnvProxy } else { '未设置' })",
            "Windows 系统代理: $(if ($ProxyInfo.SystemProxyEnabled) { "已开启 ($($ProxyInfo.SystemProxyRaw))" } else { '未开启' })",
            "本次检测实际出口路径: $(if ($ProxyInfo.Effective) { "$($ProxyInfo.Effective) [来源: $($ProxyInfo.Source)]" } else { '直连 (或 TUN 全局接管)' })"
        )
        $detail = $detailLines -join "`r`n"

        if ($ProxyInfo.SocksUnsupported) {
            return (New-PfResult -Id 'proxy' -Name '代理配置' -Status 'Warn' `
                -Summary '系统代理为 SOCKS，.NET 检测可能与桌面版实际出口不一致' -Detail $detail)
        }
        if (-not [string]::IsNullOrWhiteSpace($ProxyInfo.EnvProxy) -and -not $ProxyInfo.SystemProxyEnabled) {
            return (New-PfResult -Id 'proxy' -Name '代理配置' -Status 'Warn' `
                -Summary '桌面版不使用 HTTPS_PROXY 环境变量，将直连（除非开启 TUN）' -Detail $detail)
        }
        if ($ProxyInfo.Source -eq 'system') {
            return (New-PfResult -Id 'proxy' -Name '代理配置' -Status 'Pass' `
                -Summary "桌面版将使用系统代理：$($ProxyInfo.Effective)" -Detail $detail)
        }
        return (New-PfResult -Id 'proxy' -Name '代理配置' -Status 'Pass' `
            -Summary '未开启系统代理（直连或 TUN 模式）' -Detail $detail)
    }

    $detailLines = @(
        '目标：Claude Code（仅识别 HTTPS_PROXY/HTTP_PROXY 环境变量）',
        "环境变量代理 (HTTPS_PROXY / HTTP_PROXY): $(if ($ProxyInfo.EnvProxy) { $ProxyInfo.EnvProxy } else { '未设置' })",
        "Windows 系统代理: $(if ($ProxyInfo.SystemProxyEnabled) { "已开启 ($($ProxyInfo.SystemProxyRaw))" } else { '未开启' })",
        "自动注入系统代理 (injectSystemProxy): $InjectSystemProxy",
        "本次检测实际出口路径: $(if ($ProxyInfo.Effective) { "$($ProxyInfo.Effective) [来源: $($ProxyInfo.Source)]" } else { '直连 (或 TUN 全局接管)' })"
    )
    $detail = $detailLines -join "`r`n"

    if ($ProxyInfo.SocksUnsupported) {
        return (New-PfResult -Id 'proxy' -Name '代理配置' -Status 'Warn' `
            -Summary '检测到 SOCKS 代理，.NET 检测可能与 Claude 实际出口不一致' -Detail $detail)
    }
    if ($ProxyInfo.SystemProxyEnabled -and [string]::IsNullOrWhiteSpace($ProxyInfo.EnvProxy) -and -not $InjectSystemProxy) {
        return (New-PfResult -Id 'proxy' -Name '代理配置' -Status 'Warn' `
            -Summary '系统代理已开启但未注入，Claude Code 不会使用系统代理' -Detail $detail)
    }
    if ($ProxyInfo.Source -eq 'env') {
        return (New-PfResult -Id 'proxy' -Name '代理配置' -Status 'Pass' `
            -Summary "使用环境变量代理：$($ProxyInfo.Effective)" -Detail $detail)
    }
    if ($ProxyInfo.Source -eq 'system' -and $ProxyInfo.Inject) {
        return (New-PfResult -Id 'proxy' -Name '代理配置' -Status 'Pass' `
            -Summary "已自动识别并将在启动时注入系统代理：$($ProxyInfo.Effective)" -Detail $detail)
    }
    return (New-PfResult -Id 'proxy' -Name '代理配置' -Status 'Pass' `
        -Summary '未配置 HTTP 代理（直连或 TUN 模式）' -Detail $detail)
}

function Get-PfRegionVerdict {
    <#
    .SYNOPSIS
        评估多来源归属国家是否在 Anthropic 支持地区范围内。
    #>
    param(
        [string]$TraceLoc,
        [string]$IpApiCC,
        [string]$IpapiIsCC,
        [string]$ProxyCheckCC = '',
        [string[]]$Unsupported = @()
    )
    $badSet = @($Unsupported | Where-Object { -not [string]::IsNullOrWhiteSpace($_) } | ForEach-Object { $_.Trim().ToUpperInvariant() })
    $entries = @()
    if (-not [string]::IsNullOrWhiteSpace($TraceLoc))     { $entries += [PSCustomObject]@{ Source = 'Cloudflare Trace'; Code = $TraceLoc.Trim().ToUpperInvariant() } }
    if (-not [string]::IsNullOrWhiteSpace($IpApiCC))      { $entries += [PSCustomObject]@{ Source = 'ip-api.com'; Code = $IpApiCC.Trim().ToUpperInvariant() } }
    if (-not [string]::IsNullOrWhiteSpace($IpapiIsCC))    { $entries += [PSCustomObject]@{ Source = 'ipapi.is'; Code = $IpapiIsCC.Trim().ToUpperInvariant() } }
    if (-not [string]::IsNullOrWhiteSpace($ProxyCheckCC)) { $entries += [PSCustomObject]@{ Source = 'proxycheck.io'; Code = $ProxyCheckCC.Trim().ToUpperInvariant() } }

    if ($entries.Count -eq 0) {
        return (New-PfResult -Id 'region' -Name '地区支持' -Status 'Skip' `
            -Summary '未能获取归属国家代码，跳过判断' -Detail 'Trace 与 GeoIP 均未返回有效国家代码。')
    }

    $detail = ($entries | ForEach-Object { "$($_.Source): $($_.Code)" }) -join "`r`n"
    $blocked = @($entries | Where-Object { $badSet -contains $_.Code })
    if ($blocked.Count -gt 0) {
        $codes = (@($blocked | ForEach-Object { $_.Code } | Select-Object -Unique)) -join ', '
        return (New-PfResult -Id 'region' -Name '地区支持' -Status 'Fail' `
            -Summary "当前出口位于不支持地区：$codes" `
            -Detail ($detail + "`r`n命中不支持列表：$codes`r`n官方支持列表见 https://www.anthropic.com/supported-countries"))
    }

    $distinct = @($entries | ForEach-Object { $_.Code } | Select-Object -Unique)
    if ($distinct.Count -gt 1) {
        return (New-PfResult -Id 'region' -Name '地区支持' -Status 'Warn' `
            -Summary ("多库地区不一致：" + ($distinct -join ' / ')) `
            -Detail ($detail + "`r`n不同 IP 库对当前出口归属判断存在分歧，请谨慎确认。"))
    }

    return (New-PfResult -Id 'region' -Name '地区支持' -Status 'Pass' `
        -Summary "出口地区 ($($distinct[0])) 不在受限名单中" `
        -Detail ($detail + "`r`n提示：本地配置为常见黑名单，请以官方支持地区列表为准。"))
}

function Get-PfIpTypeVerdict {
    <#
    .SYNOPSIS
        根据 ipapi.is 与 ip-api.com 字段评估 IP 类型（住宅 / 机房 / VPN / Tor / 滥用）。
    #>
    param(
        [bool]$IsTor = $false,
        [bool]$IsAbuser = $false,
        [bool]$IsDatacenter = $false,
        [bool]$IsHosting = $false,
        [bool]$IsProxy = $false,
        [bool]$IsVpn = $false,
        [bool]$IsMobile = $false,
        [string]$CompanyType = '',
        [string]$AsnType = '',
        [string]$AbuserScore = '',
        [string]$ProxyCheckType = '',
        [bool]$HasData = $true
    )
    if (-not $HasData) {
        return (New-PfResult -Id 'iptype' -Name 'IP 类型' -Status 'Skip' `
            -Summary '第三方 IP 类型接口不可用，已跳过' -Detail 'ipapi.is、proxycheck.io 与 ip-api.com 均未返回类型字段。')
    }

    $flags = @()
    if ($IsTor)        { $flags += 'Tor 节点' }
    if ($IsAbuser)     { $flags += '滥用/高危记录' }
    if ($IsDatacenter) { $flags += '数据中心(ipapi.is)' }
    if ($IsHosting)    { $flags += '机房托管(ip-api)' }
    if ($IsProxy)      { $flags += '代理特征' }
    if ($IsVpn)        { $flags += 'VPN 特征' }
    if ($IsMobile)     { $flags += '移动网络' }

    $detailLines = @(
        "标记特征: $(if ($flags.Count -gt 0) { $flags -join ', ' } else { '无特殊标记' })",
        "proxycheck.io Type: $(if ($ProxyCheckType) { $ProxyCheckType } else { 'N/A' })",
        "Company Type (ipapi.is): $(if ($CompanyType) { $CompanyType } else { 'N/A (免费版可能不返回)' })",
        "ASN Type (ipapi.is): $(if ($AsnType) { $AsnType } else { 'N/A (免费版可能不返回)' })",
        "Abuser Score (ipapi.is): $(if ($AbuserScore) { $AbuserScore } else { 'N/A' })"
    )
    $detail = $detailLines -join "`r`n"

    if ($IsTor -or $IsAbuser) {
        $reason = @()
        if ($IsTor) { $reason += 'Tor' }
        if ($IsAbuser) { $reason += 'Abuser' }
        return (New-PfResult -Id 'iptype' -Name 'IP 类型' -Status 'Fail' `
            -Summary "高危 IP 类型：$($reason -join ' / ')" -Detail $detail)
    }

    $compHosting = ($CompanyType -match '^(?i)hosting$')
    $asnHosting = ($AsnType -match '^(?i)hosting$')
    if ($IsDatacenter -or $IsHosting -or $IsProxy -or $IsVpn -or $compHosting -or $asnHosting) {
        $tags = @()
        if ($IsDatacenter -or $IsHosting -or $compHosting -or $asnHosting) { $tags += '机房/数据中心' }
        if ($IsVpn) { $tags += 'VPN' }
        if ($IsProxy) { $tags += '代理' }
        return (New-PfResult -Id 'iptype' -Name 'IP 类型' -Status 'Warn' `
            -Summary ("疑似非住宅出口：" + ($tags -join ' / ')) -Detail $detail)
    }

    $kind = if ($IsMobile) { '移动宽带' } elseif ($AsnType -eq 'isp' -or $CompanyType -eq 'isp') { '住宅/ISP 宽带' } else { '常规宽带/未见机房或代理特征' }
    return (New-PfResult -Id 'iptype' -Name 'IP 类型' -Status 'Pass' `
        -Summary $kind -Detail $detail)
}

function Get-PfRiskVerdict {
    <#
    .SYNOPSIS
        根据 proxycheck.io 风险分值及阈值评估 IP 风险等级。
    #>
    param(
        $Risk = $null,
        [int]$RiskWarn = 34,
        [int]$RiskFail = 67,
        [string]$ProxyFlag = '',
        [string]$ProxyType = '',
        [string]$AbuserScore = ''
    )
    if ($null -eq $Risk -or "$Risk" -notmatch '^\d+(\.\d+)?$') {
        $detail = if ($AbuserScore) { "proxycheck.io 未返回有效评分；ipapi.is abuser_score: $AbuserScore" } else { 'proxycheck.io 未返回风险评分。' }
        return (New-PfResult -Id 'risk' -Name 'IP 风险评分' -Status 'Skip' `
            -Summary '未能获取风险评分，已跳过' -Detail $detail)
    }

    $score = [double]$Risk
    $detailLines = @(
        "proxycheck.io Risk Score: $score (警告阈值 >= $RiskWarn，高危阈值 >= $RiskFail)",
        "proxycheck.io Proxy: $(if ($ProxyFlag) { $ProxyFlag } else { 'N/A' }) / Type: $(if ($ProxyType) { $ProxyType } else { 'N/A' })",
        "ipapi.is Abuser Score: $(if ($AbuserScore) { $AbuserScore } else { 'N/A' })"
    )
    $detail = $detailLines -join "`r`n"

    if ($score -lt $RiskWarn) {
        return (New-PfResult -Id 'risk' -Name 'IP 风险评分' -Status 'Pass' `
            -Summary "风险评分较低：$score / 100" -Detail $detail)
    }
    if ($score -lt $RiskFail) {
        return (New-PfResult -Id 'risk' -Name 'IP 风险评分' -Status 'Warn' `
            -Summary "存在中等风险评分：$score / 100" -Detail $detail)
    }
    return (New-PfResult -Id 'risk' -Name 'IP 风险评分' -Status 'Fail' `
        -Summary "高风险 IP 评分：$score / 100" -Detail $detail)
}

function Get-PfLocaleVerdict {
    <#
    .SYNOPSIS
        评估系统时区与区域/语言设置是否与出口匹配（本项最高仅给出 Warn）。
    #>
    param(
        [int]$SysOffset,
        $IpOffset = $null,
        [string]$CultureRegion = '',
        [string]$HomeRegion = '',
        [string[]]$Unsupported = @(),
        [string]$ExtraDetail = ''
    )
    $badSet = @($Unsupported | Where-Object { -not [string]::IsNullOrWhiteSpace($_) } | ForEach-Object { $_.Trim().ToUpperInvariant() })
    $warns = @()

    if ($null -ne $IpOffset) {
        $ipOffInt = [int]$IpOffset
        if ($SysOffset -ne $ipOffInt) {
            $sysHr = [Math]::Round($SysOffset / 3600.0, 2)
            $ipHr = [Math]::Round($ipOffInt / 3600.0, 2)
            $warns += "系统时区 (UTC$sysHr) 与出口 IP 时区 (UTC$ipHr) 不一致"
        }
    }
    if (-not [string]::IsNullOrWhiteSpace($CultureRegion)) {
        $cr = $CultureRegion.Trim().ToUpperInvariant()
        if ($badSet -contains $cr) {
            $warns += "当前系统区域语言地区 ($cr) 在不支持列表中"
        }
    }
    if (-not [string]::IsNullOrWhiteSpace($HomeRegion)) {
        $hr = $HomeRegion.Trim().ToUpperInvariant()
        if ($badSet -contains $hr) {
            $warns += "系统国家/地区位置 ($hr) 在不支持列表中"
        }
    }

    $detailLines = @(
        "系统 UTC 偏移(秒): $SysOffset",
        "出口 IP UTC 偏移(秒): $(if ($null -ne $IpOffset) { $IpOffset } else { '未知' })",
        "系统文化地区: $(if ($CultureRegion) { $CultureRegion } else { '未知' })",
        "系统主位置地区: $(if ($HomeRegion) { $HomeRegion } else { '未知' })"
    )
    if ($ExtraDetail) { $detailLines += $ExtraDetail }
    $detail = $detailLines -join "`r`n"

    if ($warns.Count -gt 0) {
        return (New-PfResult -Id 'locale' -Name '时区与语言' -Status 'Warn' `
            -Summary ($warns -join '；') -Detail $detail)
    }
    return (New-PfResult -Id 'locale' -Name '时区与语言' -Status 'Pass' `
        -Summary '系统时区与区域设置未见异常冲突' -Detail $detail)
}

function Get-PfDnsVerdict {
    <#
    .SYNOPSIS
        评估 DNS 解析器出口是否发生泄漏或属地不匹配。
    #>
    param(
        [string[]]$ResolverIps = @(),
        [string[]]$ResolverCountries = @(),
        [string]$ExitCountry = '',
        [string[]]$Unsupported = @()
    )
    $ips = @($ResolverIps | Where-Object { -not [string]::IsNullOrWhiteSpace($_) } | Select-Object -Unique)
    if ($ips.Count -eq 0) {
        return (New-PfResult -Id 'dns' -Name 'DNS 泄漏' -Status 'Skip' `
            -Summary '无法解析测试域名，已跳过' -Detail 'Resolve-DnsName 未返回有效 DNS 出口 IP。')
    }

    foreach ($rip in $ips) {
        if (Test-PfFakeIp -Ip $rip) {
            return (New-PfResult -Id 'dns' -Name 'DNS 泄漏' -Status 'Pass' `
                -Summary 'TUN / Fake-IP 模式，DNS 已由代理接管' `
                -Detail "检测到 Fake-IP 解析结果：$($ips -join ', ')")
        }
    }

    $countries = @($ResolverCountries | Where-Object { -not [string]::IsNullOrWhiteSpace($_) } | ForEach-Object { $_.Trim().ToUpperInvariant() } | Select-Object -Unique)
    $badSet = @($Unsupported | Where-Object { -not [string]::IsNullOrWhiteSpace($_) } | ForEach-Object { $_.Trim().ToUpperInvariant() })
    $detail = "DNS 出口解析器 IP: $($ips -join ', ')`r`n解析器地区: $(if ($countries.Count -gt 0) { $countries -join ', ' } else { '未知' })`r`n代理出口地区: $(if ($ExitCountry) { $ExitCountry.ToUpperInvariant() } else { '未知' })"

    if ($countries.Count -eq 0) {
        return (New-PfResult -Id 'dns' -Name 'DNS 泄漏' -Status 'Skip' `
            -Summary "已测得 DNS 出口 ($($ips -join ', '))，但无法确认其地区" -Detail $detail)
    }

    $badDns = @($countries | Where-Object { $badSet -contains $_ })
    if ($badDns.Count -gt 0) {
        return (New-PfResult -Id 'dns' -Name 'DNS 泄漏' -Status 'Warn' `
            -Summary "疑似 DNS 泄漏至不支持地区解析器：$($badDns -join ', ')" -Detail $detail)
    }

    if (-not [string]::IsNullOrWhiteSpace($ExitCountry)) {
        $ec = $ExitCountry.Trim().ToUpperInvariant()
        $mismatch = @($countries | Where-Object { $_ -ne $ec })
        if ($mismatch.Count -gt 0) {
            return (New-PfResult -Id 'dns' -Name 'DNS 泄漏' -Status 'Warn' `
                -Summary "DNS 解析器地区 ($($mismatch -join ', ')) 与代理出口 ($ec) 不一致" -Detail $detail)
        }
    }

    return (New-PfResult -Id 'dns' -Name 'DNS 泄漏' -Status 'Pass' `
        -Summary "DNS 出口地区 ($($countries -join ', ')) 与代理一致" -Detail $detail)
}

function Get-PfHistoryVerdict {
    <#
    .SYNOPSIS
        对比历史记录评估 IP 与归属地变更频率。
    #>
    param(
        [Parameter(Mandatory = $true)]$Current,
        [object[]]$History = @()
    )
    $currIp = [string](Get-PfProp $Current 'ip' '')
    $currCC = ([string](Get-PfProp $Current 'country' '')).Trim().ToUpperInvariant()
    $currAsn = [string](Get-PfProp $Current 'asn' '')
    $currTime = [DateTimeOffset]::Now
    $rawTime = Get-PfProp $Current 'time' $null
    if ($null -ne $rawTime) {
        if ($rawTime -is [DateTimeOffset]) {
            $currTime = $rawTime
        } else {
            [void][DateTimeOffset]::TryParse([string]$rawTime, [ref]$currTime)
        }
    }

    $histItems = @($History | Where-Object { $null -ne $_ -and -not [string]::IsNullOrWhiteSpace((Get-PfProp $_ 'ip' '')) })
    if ($histItems.Count -eq 0) {
        return (New-PfResult -Id 'history' -Name 'IP 变更历史' -Status 'Pass' `
            -Summary "首次记录出口 IP：$currIp ($currCC)" `
            -Detail '本地尚无历史记录，本次出口信息将在检测完成后写入历史。')
    }

    $parsed = foreach ($h in $histItems) {
        $t = [DateTimeOffset]::MinValue
        [void][DateTimeOffset]::TryParse([string](Get-PfProp $h 'time' ''), [ref]$t)
        [PSCustomObject]@{
            Time    = $t
            Ip      = [string](Get-PfProp $h 'ip' '')
            Country = ([string](Get-PfProp $h 'country' '')).Trim().ToUpperInvariant()
            Asn     = [string](Get-PfProp $h 'asn' '')
        }
    }
    $sorted = @($parsed | Sort-Object Time)
    $prev = $sorted[-1]

    $countries7d = New-Object System.Collections.Generic.HashSet[string]
    if (-not [string]::IsNullOrWhiteSpace($currCC)) { [void]$countries7d.Add($currCC) }
    foreach ($item in $sorted) {
        if (($currTime - $item.Time).TotalDays -le 7 -and -not [string]::IsNullOrWhiteSpace($item.Country)) {
            [void]$countries7d.Add($item.Country)
        }
    }

    $gapHours = [Math]::Round(($currTime - $prev.Time).TotalHours, 1)
    $detail = "上次记录: $($prev.Ip) / $($prev.Country) / $($prev.Asn) ($gapHours 小时前)`r`n本次出口: $currIp / $currCC / $currAsn`r`n近 7 天涉及国家/地区 ($($countries7d.Count)): $($countries7d -join ', ')"

    if (-not [string]::IsNullOrWhiteSpace($prev.Country) -and -not [string]::IsNullOrWhiteSpace($currCC) `
        -and $prev.Country -ne $currCC -and ($currTime - $prev.Time).TotalHours -lt 24) {
        return (New-PfResult -Id 'history' -Name 'IP 变更历史' -Status 'Warn' `
            -Summary "24 小时内出口国家变更：$($prev.Country) -> $currCC" -Detail $detail)
    }

    if ($countries7d.Count -ge 3) {
        return (New-PfResult -Id 'history' -Name 'IP 变更历史' -Status 'Warn' `
            -Summary "近 7 天内已切换 $($countries7d.Count) 个不同国家/地区" -Detail $detail)
    }

    if ($prev.Ip -eq $currIp) {
        return (New-PfResult -Id 'history' -Name 'IP 变更历史' -Status 'Pass' `
            -Summary "出口 IP 稳定未变 ($currIp)" -Detail $detail)
    }

    if ($prev.Country -eq $currCC -and -not [string]::IsNullOrWhiteSpace($currAsn) -and $prev.Asn -eq $currAsn) {
        return (New-PfResult -Id 'history' -Name 'IP 变更历史' -Status 'Pass' `
            -Summary "IP 已变更但同国家同 ASN ($currCC / $currAsn)" -Detail $detail)
    }

    return (New-PfResult -Id 'history' -Name 'IP 变更历史' -Status 'Pass' `
        -Summary "IP 已变更，未触发高频跨区告警" -Detail $detail)
}

function Get-PfApiVerdict {
    <#
    .SYNOPSIS
        评估 Anthropic API 连通性与延迟结果。
    #>
    param(
        [int]$StatusCode,
        [int]$ElapsedMs,
        [int]$LatencyWarnMs = 1500,
        [string]$ErrorMessage = ''
    )
    $detail = "api.anthropic.com/v1/models 状态码: $StatusCode，耗时: ${ElapsedMs} ms (延迟阈值: ${LatencyWarnMs} ms)"
    if ($ErrorMessage) { $detail += "`r`n错误信息: $ErrorMessage" }

    if ($StatusCode -eq 403) {
        return (New-PfResult -Id 'conn' -Name '服务连通性' -Status 'Fail' `
            -Summary 'API 拒绝当前地区或 IP (HTTP 403)' -Detail $detail)
    }
    if ($StatusCode -eq 0) {
        return (New-PfResult -Id 'conn' -Name '服务连通性' -Status 'Fail' `
            -Summary '无法连接 api.anthropic.com（超时或网络错误）' -Detail $detail)
    }
    if ($StatusCode -eq 401 -or ($StatusCode -ge 200 -and $StatusCode -lt 300)) {
        if ($ElapsedMs -gt $LatencyWarnMs) {
            return (New-PfResult -Id 'conn' -Name '服务连通性' -Status 'Warn' `
                -Summary "API 可达但延迟较高 (${ElapsedMs} ms)" -Detail $detail)
        }
        return (New-PfResult -Id 'conn' -Name '服务连通性' -Status 'Pass' `
            -Summary "API 可达，延迟 ${ElapsedMs} ms" -Detail $detail)
    }
    return (New-PfResult -Id 'conn' -Name '服务连通性' -Status 'Warn' `
        -Summary "API 返回状态码 HTTP $StatusCode (${ElapsedMs} ms)" -Detail $detail)
}

function New-PfStunRequest {
    <#
    .SYNOPSIS
        构造 RFC 5389 STUN Binding Request 报文（20 字节）。
    #>
    $txId = New-Object byte[] 12
    $rng = [System.Security.Cryptography.RandomNumberGenerator]::Create()
    try {
        $rng.GetBytes($txId)
    } finally {
        $rng.Dispose()
    }

    $bytes = New-Object byte[] 20
    $bytes[0] = 0x00; $bytes[1] = 0x01
    $bytes[2] = 0x00; $bytes[3] = 0x00
    $bytes[4] = 0x21; $bytes[5] = 0x12; $bytes[6] = 0xA4; $bytes[7] = 0x42
    [Array]::Copy($txId, 0, $bytes, 8, 12)

    return [PSCustomObject]@{
        Bytes         = [byte[]]$bytes
        TransactionId = [byte[]]$txId
    }
}

function ConvertFrom-PfStunResponse {
    <#
    .SYNOPSIS
        解析 STUN Binding Response 报文并返回映射后的 IPv4 地址（失败返回 $null，永不抛异常）。
    #>
    param(
        [byte[]]$Bytes,
        [byte[]]$TransactionId
    )
    try {
        if ($null -eq $Bytes -or $Bytes.Length -lt 20) { return $null }
        if ($null -eq $TransactionId -or $TransactionId.Length -ne 12) { return $null }
        if ($Bytes[0] -ne 0x01 -or $Bytes[1] -ne 0x01) { return $null }
        if ($Bytes[4] -ne 0x21 -or $Bytes[5] -ne 0x12 -or $Bytes[6] -ne 0xA4 -or $Bytes[7] -ne 0x42) { return $null }

        for ($i = 0; $i -lt 12; $i++) {
            if ($Bytes[8 + $i] -ne $TransactionId[$i]) { return $null }
        }

        $msgLen = ([int]$Bytes[2] * 256) + [int]$Bytes[3]
        $endOffset = [Math]::Min($Bytes.Length, 20 + $msgLen)
        $cookie = [byte[]]@(0x21, 0x12, 0xA4, 0x42)
        $mappedFallback = $null
        $offset = 20

        while (($offset + 4) -le $endOffset) {
            $attrType = ([int]$Bytes[$offset] * 256) + [int]$Bytes[$offset + 1]
            $attrLen = ([int]$Bytes[$offset + 2] * 256) + [int]$Bytes[$offset + 3]
            $valStart = $offset + 4
            if (($valStart + $attrLen) -gt $endOffset) { break }

            if ($attrType -eq 0x0020 -and $attrLen -ge 8 -and $Bytes[$valStart + 1] -eq 0x01) {
                $b0 = [byte]($Bytes[$valStart + 4] -bxor $cookie[0])
                $b1 = [byte]($Bytes[$valStart + 5] -bxor $cookie[1])
                $b2 = [byte]($Bytes[$valStart + 6] -bxor $cookie[2])
                $b3 = [byte]($Bytes[$valStart + 7] -bxor $cookie[3])
                return ('{0}.{1}.{2}.{3}' -f $b0, $b1, $b2, $b3)
            } elseif ($attrType -eq 0x0001 -and $attrLen -ge 8 -and $Bytes[$valStart + 1] -eq 0x01 -and $null -eq $mappedFallback) {
                $mappedFallback = ('{0}.{1}.{2}.{3}' -f $Bytes[$valStart + 4], $Bytes[$valStart + 5], $Bytes[$valStart + 6], $Bytes[$valStart + 7])
            }

            $pad = (4 - ($attrLen % 4)) % 4
            $offset = $valStart + $attrLen + $pad
        }

        return $mappedFallback
    } catch {
        return $null
    }
}

function Invoke-PfStunQuery {
    <#
    .SYNOPSIS
        向指定 STUN 服务器发送 UDP 探测请求并返回探测结果（永不抛异常）。
    #>
    param(
        [Parameter(Mandatory = $true)][string]$Server,
        [int]$TimeoutMs = 3000
    )
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    $udp = $null
    try {
        $idx = $Server.LastIndexOf(':')
        if ($idx -le 0 -or $idx -ge ($Server.Length - 1)) {
            $sw.Stop()
            return [PSCustomObject]@{ Server = $Server; Ip = $null; ElapsedMs = [int]$sw.ElapsedMilliseconds; Error = 'STUN 地址格式无效' }
        }
        $hostName = $Server.Substring(0, $idx).Trim()
        $port = 0
        if (-not [int]::TryParse($Server.Substring($idx + 1).Trim(), [ref]$port) -or $port -le 0) {
            $sw.Stop()
            return [PSCustomObject]@{ Server = $Server; Ip = $null; ElapsedMs = [int]$sw.ElapsedMilliseconds; Error = 'STUN 端口无效' }
        }

        $addrs = [System.Net.Dns]::GetHostAddresses($hostName) | Where-Object { $_.AddressFamily -eq [System.Net.Sockets.AddressFamily]::InterNetwork }
        $addr = $addrs | Select-Object -First 1
        if ($null -eq $addr) {
            $sw.Stop()
            return [PSCustomObject]@{ Server = $Server; Ip = $null; ElapsedMs = [int]$sw.ElapsedMilliseconds; Error = '未解析到 IPv4 地址' }
        }

        $udp = New-Object System.Net.Sockets.UdpClient([System.Net.Sockets.AddressFamily]::InterNetwork)
        $udp.Client.ReceiveTimeout = $TimeoutMs
        $req = New-PfStunRequest
        $ep = New-Object System.Net.IPEndPoint($addr, $port)
        $null = $udp.Send($req.Bytes, $req.Bytes.Length, $ep)
        $remote = New-Object System.Net.IPEndPoint([System.Net.IPAddress]::Any, 0)
        $respBytes = $udp.Receive([ref]$remote)
        $ip = ConvertFrom-PfStunResponse -Bytes $respBytes -TransactionId $req.TransactionId
        $sw.Stop()

        if ([string]::IsNullOrWhiteSpace($ip)) {
            return [PSCustomObject]@{ Server = $Server; Ip = $null; ElapsedMs = [int]$sw.ElapsedMilliseconds; Error = 'STUN 响应解析失败' }
        }
        return [PSCustomObject]@{ Server = $Server; Ip = $ip; ElapsedMs = [int]$sw.ElapsedMilliseconds; Error = $null }
    } catch [System.Net.Sockets.SocketException] {
        $sw.Stop()
        return [PSCustomObject]@{ Server = $Server; Ip = $null; ElapsedMs = [int]$sw.ElapsedMilliseconds; Error = 'UDP 超时或被拦截' }
    } catch {
        $sw.Stop()
        return [PSCustomObject]@{ Server = $Server; Ip = $null; ElapsedMs = [int]$sw.ElapsedMilliseconds; Error = $_.Exception.Message }
    } finally {
        if ($null -ne $udp) {
            try { $udp.Close() } catch {}
        }
    }
}

function Get-PfLocalIpSummary {
    <#
    .SYNOPSIS
        枚举本机网卡 IP（即 WebRTC 可能暴露的本地候选地址），供详情展示。
    #>
    try {
        $lines = New-Object System.Collections.Generic.List[string]
        $nicAddrs = $null
        try {
            $nicAddrs = Get-NetIPAddress -ErrorAction SilentlyContinue | Where-Object {
                $_.IPAddress -and ($_.IPAddress -notmatch '^(127\.|169\.254\.|::1$|fe80:)')
            }
        } catch {}

        if ($null -ne $nicAddrs -and @($nicAddrs).Count -gt 0) {
            foreach ($item in @($nicAddrs)) {
                $ipStr = [string]$item.IPAddress
                $tag = if ($ipStr -match '^[23]') { ' (公网 IPv6，WebRTC 可能暴露)' } else { '' }
                $lines.Add("$($item.InterfaceAlias): $ipStr$tag")
            }
        } else {
            $hostAddrs = [System.Net.Dns]::GetHostAddresses([System.Net.Dns]::GetHostName()) | Where-Object {
                $_.IPAddressToString -notmatch '^(127\.|169\.254\.|::1$|fe80:)'
            }
            foreach ($a in @($hostAddrs)) {
                $ipStr = $a.IPAddressToString
                $tag = if ($ipStr -match '^[23]') { ' (公网 IPv6，WebRTC 可能暴露)' } else { '' }
                $lines.Add("本机地址: $ipStr$tag")
            }
        }

        if ($lines.Count -eq 0) { return '未检测到有效本机地址' }
        return ($lines -join "`r`n")
    } catch {
        return '无法枚举本机地址'
    }
}

function Get-PfWebRtcVerdict {
    <#
    .SYNOPSIS
        根据 STUN 测得的 UDP 出口 IP 与 HTTPS 出口 IP 对比评估 WebRTC/UDP 泄漏风险。
    #>
    param(
        [string[]]$StunIps = @(),
        [string]$HttpExitIp = '',
        [string]$LeakCountry = '',
        [string[]]$Unsupported = @(),
        [bool]$FailOnUnsupported = $true,
        [string]$ExtraDetail = ''
    )
    $uniqueStun = @($StunIps | Where-Object { -not [string]::IsNullOrWhiteSpace($_) } | ForEach-Object { $_.Trim() } | Select-Object -Unique)
    $exitTrim = if ($null -ne $HttpExitIp) { $HttpExitIp.Trim() } else { '' }
    $cc = if ($null -ne $LeakCountry) { $LeakCountry.Trim().ToUpperInvariant() } else { '' }
    $badSet = @($Unsupported | Where-Object { -not [string]::IsNullOrWhiteSpace($_) } | ForEach-Object { $_.Trim().ToUpperInvariant() })

    $detailLines = @(
        '说明：此项影响基于 Chromium 的环境（Claude 桌面版、浏览器中的 claude.ai），WebRTC 走 UDP 可能绕过代理；Claude Code 命令行不使用 WebRTC。',
        "STUN 测得 UDP 出口 IP: $(if ($uniqueStun.Count -gt 0) { $uniqueStun -join ', ' } else { '无' })",
        "HTTPS 出口 IP: $(if ($exitTrim) { $exitTrim } else { '未知' })",
        "泄漏 IP 归属地区: $(if ($cc) { $cc } else { '无 / 未知' })"
    )
    if (-not [string]::IsNullOrWhiteSpace($ExtraDetail)) {
        $detailLines += $ExtraDetail
    }
    $detail = $detailLines -join "`r`n"

    if ($uniqueStun.Count -eq 0) {
        return (New-PfResult -Id 'webrtc' -Name 'WebRTC/UDP 泄漏' -Status 'Skip' `
            -Summary 'UDP/STUN 无响应（可能被拦截），无法判断' -Detail $detail)
    }
    if ([string]::IsNullOrWhiteSpace($exitTrim)) {
        return (New-PfResult -Id 'webrtc' -Name 'WebRTC/UDP 泄漏' -Status 'Skip' `
            -Summary '未获取到 HTTPS 出口 IP，无法对比' -Detail $detail)
    }

    $leaked = @($uniqueStun | Where-Object { $_ -ne $exitTrim })
    if ($leaked.Count -eq 0) {
        return (New-PfResult -Id 'webrtc' -Name 'WebRTC/UDP 泄漏' -Status 'Pass' `
            -Summary "UDP 出口与 HTTPS 出口一致（$exitTrim），WebRTC 不会泄漏真实 IP" -Detail $detail)
    }

    $leakedStr = $leaked -join ', '
    if (-not [string]::IsNullOrWhiteSpace($cc) -and ($badSet -contains $cc)) {
        $status = if ($FailOnUnsupported) { 'Fail' } else { 'Warn' }
        return (New-PfResult -Id 'webrtc' -Name 'WebRTC/UDP 泄漏' -Status $status `
            -Summary "UDP 直连泄漏真实 IP：$leakedStr ($cc)，浏览器 WebRTC 会暴露" -Detail $detail)
    }

    return (New-PfResult -Id 'webrtc' -Name 'WebRTC/UDP 泄漏' -Status 'Warn' `
        -Summary "UDP 出口 ($leakedStr) 与 HTTPS 出口 ($exitTrim) 不一致" -Detail $detail)
}

#endregion

function ConvertFrom-PfTraceText {
    param([string]$Body)
    $map = @{}
    if ([string]::IsNullOrWhiteSpace($Body)) { return $map }
    foreach ($line in ($Body -split "`r?`n")) {
        if ($line -match '^([^=]+)=(.*)$') {
            $map[$matches[1].Trim()] = $matches[2].Trim()
        }
    }
    return $map
}

function Get-PfGeoIdIsoMap {
    # 常见 Windows GeoId 到 ISO2 国家代码的内置映射（避免对系统本地 API 的硬依赖）
    @{
        45  = 'CN'; 104 = 'HK'; 151 = 'MO'; 237 = 'TW'; 244 = 'US'
        122 = 'JP'; 134 = 'KR'; 215 = 'SG'; 242 = 'GB'; 94  = 'DE'
        84  = 'FR'; 39  = 'CA'; 12  = 'AU'; 203 = 'RU'; 29  = 'BY'
        116 = 'IR'; 131 = 'KP'; 222 = 'SY'; 56  = 'CU'; 249 = 'VE'; 3 = 'AF'
    }
}

function Invoke-PfAllChecks {
    <#
    .SYNOPSIS
        按顺序执行全部 10 项环境自检，并在每项完成时回调 OnResult。
    #>
    param(
        [Parameter(Mandatory = $true)]$Config,
        [string]$Target = '',
        [scriptblock]$OnResult = $null
    )
    $results = New-Object System.Collections.Generic.List[object]
    $emit = {
        param($res)
        $results.Add($res)
        if ($null -ne $OnResult) {
            & $OnResult $res
        }
    }

    $timeout = [int](Get-PfProp $Config 'timeoutSec' 8)
    $unsupported = @((Get-PfProp $Config 'unsupportedCountries' @()))
    $resolvedTarget = if ($Target -in @('desktop', 'code')) { $Target } else {
        $cfgT = [string](Get-PfProp $Config 'launchTarget' 'desktop')
        if ($cfgT -eq 'code') { 'code' } else { 'desktop' }
    }
    $proxyInfo = Get-PfProxyInfo -Config $Config -Target $resolvedTarget
    $effProxy = $proxyInfo.Effective

    # 1. 代理配置
    try {
        $r1 = Get-PfProxyVerdict -ProxyInfo $proxyInfo -InjectSystemProxy ([bool](Get-PfProp $Config 'injectSystemProxy' $true))
    } catch {
        $r1 = New-PfResult -Id 'proxy' -Name '代理配置' -Status 'Skip' -Summary "检测异常：$($_.Exception.Message)" -Detail ($_ | Out-String)
    }
    & $emit $r1

    # 2. 出口 IP
    $exitIp = ''
    $traceLoc = ''
    $traceColo = ''
    $traceSource = ''
    $claudeTraceResp = $null
    $ipApiData = $null
    try {
        $claudeTraceResp = Invoke-PfHttp -Url 'https://claude.ai/cdn-cgi/trace' -Proxy $effProxy -TimeoutSec $timeout
        if ($claudeTraceResp.Ok) {
            $t = ConvertFrom-PfTraceText -Body $claudeTraceResp.Body
            if ($t.ContainsKey('ip') -and -not [string]::IsNullOrWhiteSpace($t['ip'])) {
                $exitIp = $t['ip']
                $traceLoc = if ($t.ContainsKey('loc')) { $t['loc'] } else { '' }
                $traceColo = if ($t.ContainsKey('colo')) { $t['colo'] } else { '' }
                $traceSource = 'claude.ai/cdn-cgi/trace'
            }
        }

        if ([string]::IsNullOrWhiteSpace($exitIp)) {
            $cfResp = Invoke-PfHttp -Url 'https://www.cloudflare.com/cdn-cgi/trace' -Proxy $effProxy -TimeoutSec $timeout
            if ($cfResp.Ok) {
                $t = ConvertFrom-PfTraceText -Body $cfResp.Body
                if ($t.ContainsKey('ip') -and -not [string]::IsNullOrWhiteSpace($t['ip'])) {
                    $exitIp = $t['ip']
                    $traceLoc = if ($t.ContainsKey('loc')) { $t['loc'] } else { '' }
                    $traceColo = if ($t.ContainsKey('colo')) { $t['colo'] } else { '' }
                    $traceSource = 'cloudflare.com/cdn-cgi/trace'
                }
            }
        }

        if ([string]::IsNullOrWhiteSpace($exitIp)) {
            $ipifyResp = Invoke-PfHttp -Url 'https://api.ipify.org?format=json' -Proxy $effProxy -TimeoutSec $timeout
            if ($ipifyResp.Ok) {
                $ipObj = $ipifyResp.Body | ConvertFrom-Json
                $exitIp = [string](Get-PfProp $ipObj 'ip' '')
                if ($exitIp) { $traceSource = 'api.ipify.org' }
            }
        }

        if ([string]::IsNullOrWhiteSpace($exitIp)) {
            $r2 = New-PfResult -Id 'ip' -Name '出口 IP' -Status 'Fail' `
                -Summary '无法获取出口 IP（所有探测源均不可达）' `
                -Detail "claude.ai trace: Status=$($claudeTraceResp.StatusCode) Error=$($claudeTraceResp.Error)"
        } else {
            $ipApiResp = Invoke-PfHttp -Url "http://ip-api.com/json/${exitIp}?fields=status,message,country,countryCode,regionName,city,timezone,offset,isp,org,as,asname,proxy,hosting,mobile,query" -Proxy $null -TimeoutSec $timeout
            if ($ipApiResp.Ok) {
                $parsedIpApi = $ipApiResp.Body | ConvertFrom-Json
                if ((Get-PfProp $parsedIpApi 'status' '') -eq 'success') {
                    $ipApiData = $parsedIpApi
                }
            }

            $generalIp = ''
            $genResp = Invoke-PfHttp -Url 'http://ip-api.com/json/?fields=query' -Proxy $effProxy -TimeoutSec $timeout
            if ($genResp.Ok) {
                try {
                    $genObj = $genResp.Body | ConvertFrom-Json
                    $generalIp = [string](Get-PfProp $genObj 'query' '')
                } catch {}
            }

            $country = [string](Get-PfProp $ipApiData 'country' '')
            $city = [string](Get-PfProp $ipApiData 'city' '')
            $isp = [string](Get-PfProp $ipApiData 'isp' '')
            $asnRaw = [string](Get-PfProp $ipApiData 'as' '')
            $asnCode = if ($asnRaw -match '^(AS\d+)') { $matches[1] } else { $asnRaw }

            $locText = (@($country, $city) | Where-Object { -not [string]::IsNullOrWhiteSpace($_) }) -join '/'
            $summaryParts = @($exitIp, $locText, $isp, $asnCode) | Where-Object { -not [string]::IsNullOrWhiteSpace($_) }
            $summary = $summaryParts -join ' · '

            $detailLines = @(
                "探测来源: $traceSource (Colo: $(if ($traceColo) { $traceColo } else { 'N/A' }), Trace Loc: $(if ($traceLoc) { $traceLoc } else { 'N/A' }))",
                "出口 IP: $exitIp",
                "通用出口 IP (ip-api): $(if ($generalIp) { $generalIp } else { '获取失败' })",
                "国家/城市: $country ($(Get-PfProp $ipApiData 'countryCode' '')) / $(Get-PfProp $ipApiData 'regionName' '') $city",
                "ISP / Org: $isp / $(Get-PfProp $ipApiData 'org' '')",
                "ASN: $asnRaw"
            )
            if (-not [string]::IsNullOrWhiteSpace($generalIp) -and $generalIp -ne $exitIp) {
                $r2 = New-PfResult -Id 'ip' -Name '出口 IP' -Status 'Warn' `
                    -Summary "$summary（提示：存在规则分流，通用出口为 $generalIp）" `
                    -Detail ($detailLines -join "`r`n")
            } else {
                $r2 = New-PfResult -Id 'ip' -Name '出口 IP' -Status 'Pass' `
                    -Summary $summary -Detail ($detailLines -join "`r`n")
            }
        }
    } catch {
        $r2 = New-PfResult -Id 'ip' -Name '出口 IP' -Status 'Skip' -Summary "检测异常：$($_.Exception.Message)" -Detail ($_ | Out-String)
    }
    & $emit $r2

    # 预先拉取 ipapi.is 与 proxycheck.io（供第 3、4、5 项共用，避免重复调用）
    $ipapiIsData = $null
    $pcObj = $null
    $pcIpNode = $null
    if (-not [string]::IsNullOrWhiteSpace($exitIp)) {
        try {
            $isResp = Invoke-PfHttp -Url "https://api.ipapi.is/?q=$exitIp" -Proxy $null -TimeoutSec $timeout
            if ($isResp.Ok -and -not [string]::IsNullOrWhiteSpace($isResp.Body)) {
                $ipapiIsData = $isResp.Body | ConvertFrom-Json
            }
        } catch {
            Write-PfLog "请求 ipapi.is 失败：$($_.Exception.Message)"
        }
        try {
            $pcResp = Invoke-PfHttp -Url "https://proxycheck.io/v2/${exitIp}?vpn=1&risk=1&asn=1" -Proxy $null -TimeoutSec $timeout
            if ($pcResp.Ok -and -not [string]::IsNullOrWhiteSpace($pcResp.Body)) {
                $pcObj = $pcResp.Body | ConvertFrom-Json
                $pcIpNode = Get-PfProp -Obj $pcObj -Path $exitIp -Default $null -Literal
            }
        } catch {
            Write-PfLog "请求 proxycheck.io 失败：$($_.Exception.Message)"
        }
    }

    $ipApiCC = [string](Get-PfProp $ipApiData 'countryCode' '')
    $ipapiIsCC = [string](Get-PfProp $ipapiIsData 'location.country_code' '')
    $pcCC = [string](Get-PfProp $pcIpNode 'isocode' '')
    $exitCountry = if ($traceLoc) { $traceLoc.ToUpperInvariant() } elseif ($ipApiCC) { $ipApiCC.ToUpperInvariant() } elseif ($ipapiIsCC) { $ipapiIsCC.ToUpperInvariant() } elseif ($pcCC) { $pcCC.ToUpperInvariant() } else { '' }

    # 3. 地区支持
    if ([string]::IsNullOrWhiteSpace($exitIp)) {
        $r3 = New-PfResult -Id 'region' -Name '地区支持' -Status 'Skip' -Summary '未获取到出口 IP，已跳过' -Detail ''
    } else {
        try {
            $r3 = Get-PfRegionVerdict -TraceLoc $traceLoc -IpApiCC $ipApiCC -IpapiIsCC $ipapiIsCC -ProxyCheckCC $pcCC -Unsupported $unsupported
        } catch {
            $r3 = New-PfResult -Id 'region' -Name '地区支持' -Status 'Skip' -Summary "检测异常：$($_.Exception.Message)" -Detail ($_ | Out-String)
        }
    }
    & $emit $r3

    # 4. IP 类型
    $abuserScore = [string](Get-PfProp $ipapiIsData 'company.abuser_score' '')
    $pcProxyStr = [string](Get-PfProp $pcIpNode 'proxy' '')
    $pcTypeStr = [string](Get-PfProp $pcIpNode 'type' '')
    if ([string]::IsNullOrWhiteSpace($exitIp)) {
        $r4 = New-PfResult -Id 'iptype' -Name 'IP 类型' -Status 'Skip' -Summary '未获取到出口 IP，已跳过' -Detail ''
    } else {
        try {
            $ipapiIsHasDetail = ($null -ne $ipapiIsData) -and (
                ($null -ne (Get-PfProp $ipapiIsData 'is_datacenter' $null)) -or
                ($null -ne (Get-PfProp $ipapiIsData 'company.type' $null))
            )
            $hasData = ($null -ne $ipApiData) -or ($null -ne $pcIpNode) -or $ipapiIsHasDetail
            $pcIsTor = ($pcTypeStr -match '(?i)^tor$')
            $pcIsProxy = ($pcProxyStr -match '(?i)^yes$')
            $pcIsVpn = ($pcTypeStr -match '(?i)vpn')
            $pcIsHosting = ($pcTypeStr -match '(?i)hosting|datacenter|server')

            $r4 = Get-PfIpTypeVerdict `
                -IsTor ([bool]((Get-PfProp $ipapiIsData 'is_tor' $false) -or $pcIsTor)) `
                -IsAbuser ([bool](Get-PfProp $ipapiIsData 'is_abuser' $false)) `
                -IsDatacenter ([bool](Get-PfProp $ipapiIsData 'is_datacenter' $false)) `
                -IsHosting ([bool]((Get-PfProp $ipApiData 'hosting' $false) -or $pcIsHosting)) `
                -IsProxy ([bool]((Get-PfProp $ipapiIsData 'is_proxy' $false) -or (Get-PfProp $ipApiData 'proxy' $false) -or $pcIsProxy)) `
                -IsVpn ([bool]((Get-PfProp $ipapiIsData 'is_vpn' $false) -or $pcIsVpn)) `
                -IsMobile ([bool]((Get-PfProp $ipapiIsData 'is_mobile' $false) -or (Get-PfProp $ipApiData 'mobile' $false))) `
                -CompanyType ([string](Get-PfProp $ipapiIsData 'company.type' '')) `
                -AsnType ([string](Get-PfProp $ipapiIsData 'asn.type' '')) `
                -AbuserScore $abuserScore `
                -ProxyCheckType $pcTypeStr `
                -HasData $hasData
        } catch {
            $r4 = New-PfResult -Id 'iptype' -Name 'IP 类型' -Status 'Skip' -Summary "检测异常：$($_.Exception.Message)" -Detail ($_ | Out-String)
        }
    }
    & $emit $r4

    # 5. IP 风险评分
    if ([string]::IsNullOrWhiteSpace($exitIp)) {
        $r5 = New-PfResult -Id 'risk' -Name 'IP 风险评分' -Status 'Skip' -Summary '未获取到出口 IP，已跳过' -Detail ''
    } else {
        try {
            $riskVal = Get-PfProp $pcIpNode 'risk' $null
            $r5 = Get-PfRiskVerdict -Risk $riskVal `
                -RiskWarn ([int](Get-PfProp $Config 'riskWarn' 34)) `
                -RiskFail ([int](Get-PfProp $Config 'riskFail' 67)) `
                -ProxyFlag $pcProxyStr -ProxyType $pcTypeStr -AbuserScore $abuserScore
        } catch {
            $r5 = New-PfResult -Id 'risk' -Name 'IP 风险评分' -Status 'Skip' -Summary "检测异常：$($_.Exception.Message)" -Detail ($_ | Out-String)
        }
    }
    & $emit $r5

    # 6. 时区与语言
    try {
        $sysOffset = [int][Math]::Round((Get-TimeZone).GetUtcOffset((Get-Date)).TotalSeconds)
        $ipOffset = Get-PfProp $ipApiData 'offset' $null
        $cultureName = (Get-Culture).Name
        $cultureRegion = ''
        try {
            $cultureRegion = ([System.Globalization.RegionInfo]::new($cultureName)).TwoLetterISORegionName
        } catch {
            if ($cultureName -match '-([A-Za-z]{2})$') { $cultureRegion = $matches[1].ToUpperInvariant() }
        }

        $sysLocaleName = ''
        try { $sysLocaleName = (Get-WinSystemLocale).Name } catch {}
        $homeDisplay = ''
        $homeRegion = ''
        try {
            $hl = Get-WinHomeLocation
            $homeDisplay = "$($hl.HomeLocation) (GeoId=$($hl.GeoId))"
            $geoMap = Get-PfGeoIdIsoMap
            if ($geoMap.ContainsKey([int]$hl.GeoId)) {
                $homeRegion = $geoMap[[int]$hl.GeoId]
            }
        } catch {}
        $langTags = ''
        try {
            $langTags = (@(Get-WinUserLanguageList | ForEach-Object { $_.LanguageTag })) -join ', '
        } catch {}

        $extra = "Get-Culture: $cultureName`r`n系统区域 (SystemLocale): $sysLocaleName`r`n系统主位置 (HomeLocation): $homeDisplay`r`n用户语言列表: $langTags"
        $r6 = Get-PfLocaleVerdict -SysOffset $sysOffset -IpOffset $ipOffset `
            -CultureRegion $cultureRegion -HomeRegion $homeRegion -Unsupported $unsupported -ExtraDetail $extra
    } catch {
        $r6 = New-PfResult -Id 'locale' -Name '时区与语言' -Status 'Skip' -Summary "检测异常：$($_.Exception.Message)" -Detail ($_ | Out-String)
    }
    & $emit $r6

    # 7. DNS 泄漏
    if ([string]::IsNullOrWhiteSpace($exitIp)) {
        $r7 = New-PfResult -Id 'dns' -Name 'DNS 泄漏' -Status 'Skip' -Summary '未获取到出口 IP，已跳过' -Detail ''
    } else {
        try {
            $resolverIps = New-Object System.Collections.Generic.List[string]
            try {
                $akamai = Resolve-DnsName -Name 'whoami.akamai.net' -Type A -DnsOnly -ErrorAction Stop
                foreach ($rec in @($akamai)) {
                    if ($rec.IPAddress -and $rec.IPAddress -match '^\d+\.\d+\.\d+\.\d+$') {
                        $resolverIps.Add($rec.IPAddress)
                    }
                }
            } catch {
                Write-PfLog "whoami.akamai.net 解析失败：$($_.Exception.Message)"
            }

            try {
                $googleTxt = Resolve-DnsName -Name 'o-o.myaddr.l.google.com' -Type TXT -DnsOnly -ErrorAction Stop
                foreach ($rec in @($googleTxt)) {
                    $txtJoined = (@($rec.Strings) -join ' ')
                    if ($txtJoined -match '\b((?:\d{1,3}\.){3}\d{1,3})\b') {
                        $resolverIps.Add($matches[1])
                    }
                }
            } catch {
                Write-PfLog "o-o.myaddr.l.google.com 解析失败：$($_.Exception.Message)"
            }

            $uniqueDnsIps = @($resolverIps | Select-Object -Unique)
            $hasFake = $false
            foreach ($dip in $uniqueDnsIps) {
                if (Test-PfFakeIp -Ip $dip) { $hasFake = $true; break }
            }

            $dnsCountries = @()
            if (-not $hasFake -and $uniqueDnsIps.Count -gt 0) {
                foreach ($dip in ($uniqueDnsIps | Select-Object -First 2)) {
                    $dResp = Invoke-PfHttp -Url "http://ip-api.com/json/${dip}?fields=status,countryCode" -Proxy $null -TimeoutSec $timeout
                    if ($dResp.Ok) {
                        $dObj = $dResp.Body | ConvertFrom-Json
                        if ((Get-PfProp $dObj 'status' '') -eq 'success') {
                            $cc = [string](Get-PfProp $dObj 'countryCode' '')
                            if ($cc) { $dnsCountries += $cc }
                        }
                    }
                }
            }

            $r7 = Get-PfDnsVerdict -ResolverIps $uniqueDnsIps -ResolverCountries $dnsCountries -ExitCountry $exitCountry -Unsupported $unsupported
        } catch {
            $r7 = New-PfResult -Id 'dns' -Name 'DNS 泄漏' -Status 'Skip' -Summary "检测异常：$($_.Exception.Message)" -Detail ($_ | Out-String)
        }
    }
    & $emit $r7

    # 8. IP 变更历史
    if ([string]::IsNullOrWhiteSpace($exitIp)) {
        $r8 = New-PfResult -Id 'history' -Name 'IP 变更历史' -Status 'Skip' -Summary '未获取到出口 IP，已跳过' -Detail ''
    } else {
        try {
            $asnRaw = [string](Get-PfProp $ipApiData 'as' '')
            if ([string]::IsNullOrWhiteSpace($asnRaw)) {
                $asnRaw = [string](Get-PfProp $ipapiIsData 'asn.asn' (Get-PfProp $ipapiIsData 'asn' ''))
            }
            $asnVal = if ($asnRaw -match '(AS\d+)') { $matches[1] } elseif ($asnRaw) { $asnRaw } else { [string](Get-PfProp $pcIpNode 'asn' '') }
            $currentRec = [PSCustomObject]@{
                time    = [DateTimeOffset]::Now.ToString('o')
                ip      = $exitIp
                country = $exitCountry
                asn     = $asnVal
            }
            $histList = @(Get-PfHistory)
            $r8 = Get-PfHistoryVerdict -Current $currentRec -History $histList
            $newHist = @($histList) + @($currentRec)
            Save-PfHistory -History $newHist
        } catch {
            $r8 = New-PfResult -Id 'history' -Name 'IP 变更历史' -Status 'Skip' -Summary "检测异常：$($_.Exception.Message)" -Detail ($_ | Out-String)
        }
    }
    & $emit $r8

    # 9. 服务连通性
    try {
        $latencyWarn = [int](Get-PfProp $Config 'latencyWarnMs' 1500)
        $apiResp = Invoke-PfHttp -Url 'https://api.anthropic.com/v1/models' -Proxy $effProxy -TimeoutSec $timeout
        $r9 = Get-PfApiVerdict -StatusCode $apiResp.StatusCode -ElapsedMs $apiResp.ElapsedMs -LatencyWarnMs $latencyWarn -ErrorMessage $apiResp.Error

        $traceSummary = if ($null -ne $claudeTraceResp) {
            "claude.ai/cdn-cgi/trace: HTTP $($claudeTraceResp.StatusCode), 耗时 $($claudeTraceResp.ElapsedMs) ms$(if ($claudeTraceResp.Error) { " ($($claudeTraceResp.Error))" })"
        } else {
            'claude.ai/cdn-cgi/trace: 未探测'
        }
        $combinedDetail = "$traceSummary`r`n$($r9.Detail)"
        if ($r9.Status -eq 'Pass' -and $null -ne $claudeTraceResp -and -not $claudeTraceResp.Ok) {
            $r9 = New-PfResult -Id 'conn' -Name '服务连通性' -Status 'Warn' `
                -Summary "API 可达 (${($apiResp.ElapsedMs)} ms)，但 claude.ai Trace 异常 (HTTP $($claudeTraceResp.StatusCode))" `
                -Detail $combinedDetail
        } elseif ($r9.Status -eq 'Pass' -and $null -ne $claudeTraceResp -and $claudeTraceResp.ElapsedMs -gt $latencyWarn) {
            $r9 = New-PfResult -Id 'conn' -Name '服务连通性' -Status 'Warn' `
                -Summary "API 正常但 claude.ai 延迟较高 ($($claudeTraceResp.ElapsedMs) ms)" `
                -Detail $combinedDetail
        } else {
            $r9 = New-PfResult -Id 'conn' -Name '服务连通性' -Status $r9.Status -Summary $r9.Summary -Detail $combinedDetail
        }
    } catch {
        $r9 = New-PfResult -Id 'conn' -Name '服务连通性' -Status 'Skip' -Summary "检测异常：$($_.Exception.Message)" -Detail ($_ | Out-String)
    }
    & $emit $r9

    # 10. WebRTC/UDP 泄漏
    try {
        $stunServers = @((Get-PfProp $Config 'stunServers' @('stun.l.google.com:19302', 'stun.cloudflare.com:3478')))
        $stunResults = @(foreach ($s in $stunServers) { Invoke-PfStunQuery -Server $s -TimeoutMs 3000 })
        $stunIps = @($stunResults | Where-Object { $_.Ip } | ForEach-Object { $_.Ip } | Select-Object -Unique)

        $leakCountry = ''
        $leakIp = @($stunIps | Where-Object { $_ -ne $exitIp }) | Select-Object -First 1
        if ($leakIp) {
            $leakResp = Invoke-PfHttp -Url "http://ip-api.com/json/${leakIp}?fields=status,countryCode" -Proxy $null -TimeoutSec $timeout
            if ($leakResp.Ok -and -not [string]::IsNullOrWhiteSpace($leakResp.Body)) {
                try {
                    $leakObj = $leakResp.Body | ConvertFrom-Json
                    if ((Get-PfProp $leakObj 'status' '') -eq 'success') {
                        $leakCountry = [string](Get-PfProp $leakObj 'countryCode' '')
                    }
                } catch {}
            }
        }

        $serverLines = @($stunResults | ForEach-Object {
            "$($_.Server): $(if ($_.Ip) { $_.Ip } else { $_.Error }) ($($_.ElapsedMs) ms)"
        })
        $extra = ($serverLines -join "`r`n") + "`r`n本机网卡地址 (WebRTC 本地候选):`r`n" + (Get-PfLocalIpSummary)

        $r10 = Get-PfWebRtcVerdict `
            -StunIps $stunIps `
            -HttpExitIp $exitIp `
            -LeakCountry $leakCountry `
            -Unsupported $unsupported `
            -FailOnUnsupported ([bool](Get-PfProp $Config 'webrtcFailOnUnsupported' $true)) `
            -ExtraDetail $extra
    } catch {
        $r10 = New-PfResult -Id 'webrtc' -Name 'WebRTC/UDP 泄漏' -Status 'Skip' -Summary "检测异常：$($_.Exception.Message)" -Detail ($_ | Out-String)
    }
    & $emit $r10

    return ,$results.ToArray()
}

function Format-PfReport {
    <#
    .SYNOPSIS
        生成可供复制或命令行输出的纯文本自检报告。
    #>
    param(
        [object[]]$Results,
        [string]$Overall
    )
    $overallLabel = switch ($Overall) {
        'Green'  { '环境良好 (Green)' }
        'Yellow' { '存在风险 (Yellow)' }
        'Red'    { '高风险 (Red)' }
        default  { $Overall }
    }
    $lines = New-Object System.Collections.Generic.List[string]
    $lines.Add("==== Claude Code 启动前环境自检报告 ====")
    $lines.Add("检测时间: $(Get-Date -Format 'yyyy-MM-dd HH:mm:ss')")
    $lines.Add("综合结论: $overallLabel")
    $lines.Add("")
    foreach ($r in @($Results)) {
        $lines.Add("[$($r.Status)] $($r.Name): $($r.Summary)")
        if (-not [string]::IsNullOrWhiteSpace($r.Detail)) {
            foreach ($dl in ($r.Detail -split "`r?`n")) {
                $lines.Add("    $dl")
            }
        }
    }
    return ($lines -join "`r`n")
}

function Find-PfClaude {
    <#
    .SYNOPSIS
        查找 Claude Code 可执行文件路径；找不到时返回 $null。
    #>
    param($Config)
    $cmdName = [string](Get-PfProp $Config 'claudeCommand' 'claude')
    if ([string]::IsNullOrWhiteSpace($cmdName)) { $cmdName = 'claude' }

    $cmd = Get-Command -Name $cmdName -ErrorAction SilentlyContinue
    if ($null -ne $cmd) {
        if (-not [string]::IsNullOrWhiteSpace($cmd.Source)) { return $cmd.Source }
        if (-not [string]::IsNullOrWhiteSpace($cmd.Definition)) { return $cmd.Definition }
    }

    $localFallback = Join-Path $env:USERPROFILE '.local\bin\claude.exe'
    if (Test-Path -LiteralPath $localFallback) {
        return $localFallback
    }
    return $null
}

function Start-PfClaude {
    <#
    .SYNOPSIS
        在指定工作目录和代理环境下启动 Claude Code（不注入分号）。
    #>
    param(
        [Parameter(Mandatory = $true)]$Config,
        [string]$WorkDir,
        $ProxyInfo
    )
    $claudePath = Find-PfClaude -Config $Config
    if ([string]::IsNullOrWhiteSpace($claudePath)) {
        return [PSCustomObject]@{
            Ok      = $false
            Message = '未找到 claude。请先安装 Claude Code（npm i -g @anthropic-ai/claude-code 或运行官方安装脚本）。'
        }
    }

    if ([string]::IsNullOrWhiteSpace($WorkDir) -or -not (Test-Path -LiteralPath $WorkDir -PathType Container)) {
        $WorkDir = $env:USERPROFILE
    }

    if ($null -eq $ProxyInfo) {
        $ProxyInfo = Get-PfProxyInfo -Config $Config
    }

    $parts = New-Object System.Collections.Generic.List[string]
    if ($ProxyInfo.Inject -and -not [string]::IsNullOrWhiteSpace($ProxyInfo.Effective)) {
        $proxyVal = $ProxyInfo.Effective.Replace('"', '')
        $parts.Add("set `"HTTPS_PROXY=$proxyVal`"")
        $parts.Add("set `"HTTP_PROXY=$proxyVal`"")
    }

    $claudeArgs = [string](Get-PfProp $Config 'claudeArgs' '')
    $claudeInvocation = if ([string]::IsNullOrWhiteSpace($claudeArgs)) {
        "`"$claudePath`""
    } else {
        "`"$claudePath`" $claudeArgs"
    }
    $parts.Add($claudeInvocation)
    $cmdStr = $parts -join ' && '

    try {
        $useWt = [bool](Get-PfProp $Config 'useWindowsTerminal' $true)
        $wt = if ($useWt) { Get-Command -Name 'wt.exe' -ErrorAction SilentlyContinue } else { $null }
        if ($null -ne $wt) {
            $wtArgs = "-w new new-tab -d `"$WorkDir`" cmd /k $cmdStr"
            Start-Process -FilePath $wt.Source -ArgumentList $wtArgs | Out-Null
        } else {
            Start-Process -FilePath 'cmd.exe' -ArgumentList "/k $cmdStr" -WorkingDirectory $WorkDir | Out-Null
        }
        return [PSCustomObject]@{
            Ok      = $true
            Message = "已启动 Claude Code（工作目录：$WorkDir）"
        }
    } catch {
        return [PSCustomObject]@{
            Ok      = $false
            Message = "启动 Claude Code 失败：$($_.Exception.Message)"
        }
    }
}

function Find-PfClaudeDesktop {
    <#
    .SYNOPSIS
        查找 Claude 桌面版安装位置（支持手动路径、Squirrel 默认安装、StartApps AUMID 与开始菜单快捷方式）。
    #>
    param($Config)

    # 1. 配置中手动指定的路径
    try {
        $manual = [string](Get-PfProp $Config 'claudeDesktopPath' '')
        if (-not [string]::IsNullOrWhiteSpace($manual)) {
            $manualTrim = $manual.Trim()
            if (Test-Path -LiteralPath $manualTrim) {
                $kind = if ($manualTrim -match '(?i)\.lnk$') { 'lnk' } else { 'exe' }
                return [PSCustomObject]@{ Kind = $kind; Value = $manualTrim; Display = $manualTrim }
            }
        }
    } catch {}

    # 2. Squirrel 默认安装路径
    try {
        $squirrel = Join-Path $env:LOCALAPPDATA 'AnthropicClaude\claude.exe'
        if (Test-Path -LiteralPath $squirrel) {
            return [PSCustomObject]@{ Kind = 'exe'; Value = $squirrel; Display = $squirrel }
        }
    } catch {}

    # 3. Get-StartApps (覆盖 MSIX/Store 及常规安装)
    try {
        $apps = @(Get-StartApps -ErrorAction SilentlyContinue)
        $exact = $apps | Where-Object { $_.Name -eq 'Claude' } | Select-Object -First 1
        if ($null -eq $exact) {
            $exact = $apps | Where-Object { $_.Name -like 'Claude*' -and $_.Name -notmatch '(?i)Code' } | Select-Object -First 1
        }
        if ($null -ne $exact -and -not [string]::IsNullOrWhiteSpace($exact.AppID)) {
            return [PSCustomObject]@{ Kind = 'aumid'; Value = $exact.AppID; Display = "$($exact.Name) ($($exact.AppID))" }
        }
    } catch {}

    # 4. 开始菜单快捷方式
    $startDirs = @(
        (Join-Path $env:APPDATA 'Microsoft\Windows\Start Menu\Programs'),
        (Join-Path $env:ProgramData 'Microsoft\Windows\Start Menu\Programs')
    )
    foreach ($dir in $startDirs) {
        try {
            if (Test-Path -LiteralPath $dir) {
                $lnk = Get-ChildItem -LiteralPath $dir -Recurse -Filter 'Claude*.lnk' -ErrorAction SilentlyContinue |
                    Where-Object { $_.Name -notmatch '(?i)Code' } |
                    Select-Object -First 1
                if ($null -ne $lnk) {
                    return [PSCustomObject]@{ Kind = 'lnk'; Value = $lnk.FullName; Display = $lnk.FullName }
                }
            }
        } catch {}
    }

    return $null
}

function Get-PfClaudeDesktopProcess {
    <#
    .SYNOPSIS
        获取正在运行的 Claude 桌面版进程（排除 Claude Code CLI）。
    #>
    $matched = @()
    foreach ($p in @(Get-Process -Name 'claude' -ErrorAction SilentlyContinue)) {
        try {
            $pPath = $p.Path
            if (-not [string]::IsNullOrWhiteSpace($pPath)) {
                if ($pPath -match '(?i)AnthropicClaude|WindowsApps\\Claude|\\Claude\\') {
                    $matched += $p
                }
            } elseif ($p.MainWindowTitle -match '(?i)^Claude(\s|$|-)') {
                $matched += $p
            }
        } catch {
            try {
                if ($p.MainWindowTitle -match '(?i)^Claude(\s|$|-)') {
                    $matched += $p
                }
            } catch {}
        }
    }
    return ,$matched
}

function Start-PfClaudeDesktop {
    <#
    .SYNOPSIS
        启动 Claude 桌面版；支持在已运行时先强制重启。
    #>
    param(
        [Parameter(Mandatory = $true)]$Config,
        [switch]$Restart
    )
    $found = Find-PfClaudeDesktop -Config $Config
    if ($null -eq $found) {
        return [PSCustomObject]@{
            Ok      = $false
            Message = '未找到 Claude 桌面版。请从 https://claude.ai/download 安装，或在 config.json 的 claudeDesktopPath 中指定路径。'
        }
    }

    if ($Restart) {
        try {
            Get-PfClaudeDesktopProcess | Stop-Process -Force -ErrorAction SilentlyContinue
            Start-Sleep -Milliseconds 1500
        } catch {}
    }

    try {
        switch ($found.Kind) {
            'aumid' {
                Start-Process -FilePath 'explorer.exe' -ArgumentList "shell:AppsFolder\$($found.Value)" | Out-Null
            }
            default {
                Start-Process -FilePath $found.Value | Out-Null
            }
        }
        return [PSCustomObject]@{
            Ok      = $true
            Message = "已启动 Claude 桌面版（$($found.Display)）"
        }
    } catch {
        return [PSCustomObject]@{
            Ok      = $false
            Message = "启动 Claude 桌面版失败：$($_.Exception.Message)"
        }
    }
}

function Start-PfTarget {
    <#
    .SYNOPSIS
        根据目标类型调度启动 Claude 桌面版或 Claude Code。
    #>
    param(
        [Parameter(Mandatory = $true)]$Config,
        [ValidateSet('desktop', 'code')][string]$Target = 'desktop',
        [string]$WorkDir = '',
        $ProxyInfo = $null,
        [switch]$Restart
    )
    if ($Target -eq 'code') {
        return (Start-PfClaude -Config $Config -WorkDir $WorkDir -ProxyInfo $ProxyInfo)
    }
    return (Start-PfClaudeDesktop -Config $Config -Restart:$Restart)
}

#Requires -Version 5.1
<#
.SYNOPSIS
    Preflight.Core.ps1 离线单元测试（无网络依赖）。
#>

$corePath = Join-Path (Split-Path $PSScriptRoot -Parent) 'src\Preflight.Core.ps1'
. $corePath

$script:Total = 0
$script:Failed = 0

function Assert-Eq {
    param(
        [Parameter(Mandatory = $true)][string]$Name,
        $Actual,
        $Expected
    )
    $script:Total++
    if ($Actual -eq $Expected) {
        Write-Host "[PASS] $Name" -ForegroundColor Green
    } else {
        $script:Failed++
        Write-Host "[FAIL] $Name : Expected='$Expected' Actual='$Actual'" -ForegroundColor Red
    }
}

$unsupported = @('CN', 'HK', 'MO', 'RU', 'BY', 'IR', 'KP', 'SY', 'CU', 'VE', 'AF')

# 1. Proxy parsing
Assert-Eq 'Proxy host:port -> http://' (ConvertFrom-PfProxyServer '127.0.0.1:7890') 'http://127.0.0.1:7890'
Assert-Eq 'Proxy http=a:1;https=b:2 -> http://b:2' (ConvertFrom-PfProxyServer 'http=a:1;https=b:2') 'http://b:2'
Assert-Eq 'Proxy socks=c:3 -> $null' (ConvertFrom-PfProxyServer 'socks=c:3') $null
Assert-Eq 'Proxy http://x:1 -> unchanged' (ConvertFrom-PfProxyServer 'http://x:1') 'http://x:1'

# 2. Region verdict
Assert-Eq 'Region US/US/US -> Pass' (Get-PfRegionVerdict -TraceLoc 'US' -IpApiCC 'US' -IpapiIsCC 'US' -Unsupported $unsupported).Status 'Pass'
Assert-Eq 'Region CN -> Fail' (Get-PfRegionVerdict -TraceLoc 'CN' -IpApiCC 'CN' -IpapiIsCC 'CN' -Unsupported $unsupported).Status 'Fail'
Assert-Eq 'Region US+HK -> Fail' (Get-PfRegionVerdict -TraceLoc 'US' -IpApiCC 'HK' -IpapiIsCC 'US' -Unsupported $unsupported).Status 'Fail'
Assert-Eq 'Region US+JP -> Warn' (Get-PfRegionVerdict -TraceLoc 'US' -IpApiCC 'JP' -IpapiIsCC 'US' -Unsupported $unsupported).Status 'Warn'

# 3. Risk verdict
Assert-Eq 'Risk 10 -> Pass' (Get-PfRiskVerdict -Risk 10 -RiskWarn 34 -RiskFail 67).Status 'Pass'
Assert-Eq 'Risk 50 -> Warn' (Get-PfRiskVerdict -Risk 50 -RiskWarn 34 -RiskFail 67).Status 'Warn'
Assert-Eq 'Risk 80 -> Fail' (Get-PfRiskVerdict -Risk 80 -RiskWarn 34 -RiskFail 67).Status 'Fail'

# 4. IP type verdict
Assert-Eq 'IPType tor -> Fail' (Get-PfIpTypeVerdict -IsTor $true).Status 'Fail'
Assert-Eq 'IPType datacenter -> Warn' (Get-PfIpTypeVerdict -IsDatacenter $true).Status 'Warn'
Assert-Eq 'IPType isp residential -> Pass' (Get-PfIpTypeVerdict -CompanyType 'isp' -AsnType 'isp').Status 'Pass'

# 5. Locale verdict
Assert-Eq 'Locale offset mismatch -> Warn' (Get-PfLocaleVerdict -SysOffset 28800 -IpOffset -18000 -CultureRegion 'US' -HomeRegion 'US' -Unsupported $unsupported).Status 'Warn'
Assert-Eq 'Locale culture CN -> Warn' (Get-PfLocaleVerdict -SysOffset 28800 -IpOffset 28800 -CultureRegion 'CN' -HomeRegion 'US' -Unsupported $unsupported).Status 'Warn'
Assert-Eq 'Locale match -> Pass' (Get-PfLocaleVerdict -SysOffset -18000 -IpOffset -18000 -CultureRegion 'US' -HomeRegion 'US' -Unsupported $unsupported).Status 'Pass'

# 6. DNS verdict
Assert-Eq 'DNS 198.18.0.5 -> Pass' (Get-PfDnsVerdict -ResolverIps @('198.18.0.5') -ResolverCountries @() -ExitCountry 'US' -Unsupported $unsupported).Status 'Pass'
Assert-Eq 'DNS resolver CN -> Warn' (Get-PfDnsVerdict -ResolverIps @('223.5.5.5') -ResolverCountries @('CN') -ExitCountry 'US' -Unsupported $unsupported).Status 'Warn'
Assert-Eq 'DNS resolver=exit -> Pass' (Get-PfDnsVerdict -ResolverIps @('1.1.1.1') -ResolverCountries @('US') -ExitCountry 'US' -Unsupported $unsupported).Status 'Pass'

# 7. History verdict
$now = [DateTimeOffset]::Now
$currSame = [PSCustomObject]@{ time = $now.ToString('o'); ip = '1.2.3.4'; country = 'US'; asn = 'AS100' }
$histSame = @([PSCustomObject]@{ time = $now.AddHours(-1).ToString('o'); ip = '1.2.3.4'; country = 'US'; asn = 'AS100' })
Assert-Eq 'History same IP -> Pass' (Get-PfHistoryVerdict -Current $currSame -History $histSame).Status 'Pass'

$curr2h = [PSCustomObject]@{ time = $now.ToString('o'); ip = '5.6.7.8'; country = 'JP'; asn = 'AS200' }
$hist2h = @([PSCustomObject]@{ time = $now.AddHours(-2).ToString('o'); ip = '1.2.3.4'; country = 'US'; asn = 'AS100' })
Assert-Eq 'History country changed 2h ago -> Warn' (Get-PfHistoryVerdict -Current $curr2h -History $hist2h).Status 'Warn'

$curr3d = [PSCustomObject]@{ time = $now.ToString('o'); ip = '5.6.7.8'; country = 'JP'; asn = 'AS200' }
$hist3d = @([PSCustomObject]@{ time = $now.AddDays(-3).ToString('o'); ip = '1.2.3.4'; country = 'US'; asn = 'AS100' })
Assert-Eq 'History country changed 3d ago (2 countries) -> Pass' (Get-PfHistoryVerdict -Current $curr3d -History $hist3d).Status 'Pass'

$curr3c = [PSCustomObject]@{ time = $now.ToString('o'); ip = '9.9.9.9'; country = 'SG'; asn = 'AS300' }
$hist3c = @(
    [PSCustomObject]@{ time = $now.AddDays(-5).ToString('o'); ip = '1.2.3.4'; country = 'US'; asn = 'AS100' },
    [PSCustomObject]@{ time = $now.AddDays(-2).ToString('o'); ip = '5.6.7.8'; country = 'JP'; asn = 'AS200' }
)
Assert-Eq 'History 3 countries in 7d -> Warn' (Get-PfHistoryVerdict -Current $curr3c -History $hist3c).Status 'Warn'
Assert-Eq 'History empty -> Pass' (Get-PfHistoryVerdict -Current $currSame -History @()).Status 'Pass'

# 8. API verdict
Assert-Eq 'API 401 -> Pass' (Get-PfApiVerdict -StatusCode 401 -ElapsedMs 250 -LatencyWarnMs 1500).Status 'Pass'
Assert-Eq 'API 403 -> Fail' (Get-PfApiVerdict -StatusCode 403 -ElapsedMs 250 -LatencyWarnMs 1500).Status 'Fail'
Assert-Eq 'API 401 3000ms -> Warn' (Get-PfApiVerdict -StatusCode 401 -ElapsedMs 3000 -LatencyWarnMs 1500).Status 'Warn'
Assert-Eq 'API StatusCode 0 -> Fail' (Get-PfApiVerdict -StatusCode 0 -ElapsedMs 8000 -LatencyWarnMs 1500).Status 'Fail'

# 9. Overall aggregation
$rPass = New-PfResult -Id 'a' -Name 'a' -Status 'Pass' -Summary 'ok'
$rSkip = New-PfResult -Id 'b' -Name 'b' -Status 'Skip' -Summary 'skip'
$rWarn = New-PfResult -Id 'c' -Name 'c' -Status 'Warn' -Summary 'warn'
$rFail = New-PfResult -Id 'd' -Name 'd' -Status 'Fail' -Summary 'fail'
Assert-Eq 'Overall Pass+Skip -> Green' (Get-PfOverall @($rPass, $rSkip)) 'Green'
Assert-Eq 'Overall contains Warn -> Yellow' (Get-PfOverall @($rPass, $rWarn, $rSkip)) 'Yellow'
Assert-Eq 'Overall contains Fail -> Red' (Get-PfOverall @($rPass, $rWarn, $rFail)) 'Red'

# 10. Fake-IP test
Assert-Eq 'Test-PfFakeIp 198.19.255.1 -> true' (Test-PfFakeIp '198.19.255.1') $true
Assert-Eq 'Test-PfFakeIp 198.20.0.1 -> false' (Test-PfFakeIp '198.20.0.1') $false

# 11. Dotted IP key lookup & proxycheck response parsing
$mockPc = '{"status":"ok","162.218.65.161":{"asn":"AS33651","isocode":"US","proxy":"no","type":"Business","risk":12}}' | ConvertFrom-Json
$mockNode = Get-PfProp -Obj $mockPc -Path '162.218.65.161' -Literal
Assert-Eq 'Get-PfProp -Literal reads dotted IP risk' (Get-PfProp $mockNode 'risk') 12
Assert-Eq 'Get-PfProp -Literal reads dotted IP isocode' (Get-PfProp $mockNode 'isocode') 'US'
Assert-Eq 'ProxyCheck Risk 12 -> Pass' (Get-PfRiskVerdict -Risk (Get-PfProp $mockNode 'risk') -RiskWarn 34 -RiskFail 67).Status 'Pass'

$mockIpapiFree = '{"ip":"162.218.65.161","company":"Comcast","asn":"AS33651 Comcast"}' | ConvertFrom-Json
Assert-Eq 'ipapi.is string company.type safe -> null' (Get-PfProp $mockIpapiFree 'company.type' $null) $null

# 12. WebRTC / STUN parsing & verdict
$req = New-PfStunRequest
Assert-Eq 'New-PfStunRequest length == 20' $req.Bytes.Length 20
Assert-Eq 'New-PfStunRequest type == 0x0001' ($req.Bytes[0] -eq 0 -and $req.Bytes[1] -eq 1) $true
Assert-Eq 'New-PfStunRequest magic cookie[0] == 0x21' $req.Bytes[4] 0x21

$txid = [byte[]]@(1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12)
$xorResp = [byte[]]@(
    0x01, 0x01, 0x00, 0x0C, 0x21, 0x12, 0xA4, 0x42
) + $txid + [byte[]]@(
    0x00, 0x20, 0x00, 0x08, 0x00, 0x01, 0x11, 0x2B,
    [byte](203 -bxor 0x21), [byte](0 -bxor 0x12), [byte](113 -bxor 0xA4), [byte](5 -bxor 0x42)
)
Assert-Eq 'STUN XOR-MAPPED-ADDRESS -> 203.0.113.5' (ConvertFrom-PfStunResponse -Bytes $xorResp -TransactionId $txid) '203.0.113.5'

$badTxid = [byte[]]@(9, 9, 9, 9, 5, 6, 7, 8, 9, 10, 11, 12)
Assert-Eq 'STUN mismatched txid -> $null' (ConvertFrom-PfStunResponse -Bytes $xorResp -TransactionId $badTxid) $null
Assert-Eq 'STUN short response -> $null' (ConvertFrom-PfStunResponse -Bytes ([byte[]]@(1, 2, 3)) -TransactionId $txid) $null

$mappedResp = [byte[]]@(
    0x01, 0x01, 0x00, 0x0C, 0x21, 0x12, 0xA4, 0x42
) + $txid + [byte[]]@(
    0x00, 0x01, 0x00, 0x08, 0x00, 0x01, 0x11, 0x2B,
    198, 51, 100, 7
)
Assert-Eq 'STUN MAPPED-ADDRESS -> 198.51.100.7' (ConvertFrom-PfStunResponse -Bytes $mappedResp -TransactionId $txid) '198.51.100.7'

Assert-Eq 'WebRTC STUN == exit -> Pass' (Get-PfWebRtcVerdict -StunIps @('1.2.3.4') -HttpExitIp '1.2.3.4' -Unsupported $unsupported -FailOnUnsupported $true).Status 'Pass'
Assert-Eq 'WebRTC differs CN FailOnUnsupported=true -> Fail' (Get-PfWebRtcVerdict -StunIps @('9.9.9.9') -HttpExitIp '1.2.3.4' -LeakCountry 'CN' -Unsupported $unsupported -FailOnUnsupported $true).Status 'Fail'
Assert-Eq 'WebRTC differs CN FailOnUnsupported=false -> Warn' (Get-PfWebRtcVerdict -StunIps @('9.9.9.9') -HttpExitIp '1.2.3.4' -LeakCountry 'CN' -Unsupported $unsupported -FailOnUnsupported $false).Status 'Warn'
Assert-Eq 'WebRTC differs US -> Warn' (Get-PfWebRtcVerdict -StunIps @('5.6.7.8') -HttpExitIp '1.2.3.4' -LeakCountry 'US' -Unsupported $unsupported -FailOnUnsupported $true).Status 'Warn'
Assert-Eq 'WebRTC empty StunIps -> Skip' (Get-PfWebRtcVerdict -StunIps @() -HttpExitIp '1.2.3.4' -Unsupported $unsupported).Status 'Skip'
Assert-Eq 'WebRTC empty HttpExitIp -> Skip' (Get-PfWebRtcVerdict -StunIps @('1.2.3.4') -HttpExitIp '' -Unsupported $unsupported).Status 'Skip'

# 13. Desktop vs Code proxy resolution & verdict
$pxDesktopSys = Resolve-PfEffectiveProxy -Target 'desktop' -EnvProxy 'http://x:1' -SystemEnabled $true -SystemRaw '127.0.0.1:7897' -InjectSystemProxy $true
Assert-Eq 'Desktop+Sys+Env -> Effective system' $pxDesktopSys.Effective 'http://127.0.0.1:7897'
Assert-Eq 'Desktop+Sys+Env -> Inject false' $pxDesktopSys.Inject $false
Assert-Eq 'Desktop+Sys verdict -> Pass' (Get-PfProxyVerdict -ProxyInfo $pxDesktopSys).Status 'Pass'

$pxDesktopEnvOnly = Resolve-PfEffectiveProxy -Target 'desktop' -EnvProxy 'http://x:1' -SystemEnabled $false -SystemRaw '' -InjectSystemProxy $true
Assert-Eq 'Desktop+SysOff+Env -> Effective $null' $pxDesktopEnvOnly.Effective $null
Assert-Eq 'Desktop+SysOff+Env -> Source none' $pxDesktopEnvOnly.Source 'none'
Assert-Eq 'Desktop+SysOff+Env verdict -> Warn' (Get-PfProxyVerdict -ProxyInfo $pxDesktopEnvOnly).Status 'Warn'

$pxDesktopSocks = Resolve-PfEffectiveProxy -Target 'desktop' -EnvProxy '' -SystemEnabled $true -SystemRaw 'socks=127.0.0.1:1080' -InjectSystemProxy $true
Assert-Eq 'Desktop+SOCKS -> SocksUnsupported true' $pxDesktopSocks.SocksUnsupported $true

$pxCodeSysInject = Resolve-PfEffectiveProxy -Target 'code' -EnvProxy '' -SystemEnabled $true -SystemRaw '127.0.0.1:7897' -InjectSystemProxy $true
Assert-Eq 'Code+SysOn+EnvEmpty -> Effective system' $pxCodeSysInject.Effective 'http://127.0.0.1:7897'
Assert-Eq 'Code+SysOn+EnvEmpty -> Inject true' $pxCodeSysInject.Inject $true

$pxCodeEnv = Resolve-PfEffectiveProxy -Target 'code' -EnvProxy 'http://x:1' -SystemEnabled $true -SystemRaw '127.0.0.1:7897' -InjectSystemProxy $true
Assert-Eq 'Code+Env -> Effective env' $pxCodeEnv.Effective 'http://x:1'
Assert-Eq 'Code+Env -> Source env' $pxCodeEnv.Source 'env'

Write-Host ""
Write-Host "总计: $($script:Total), 失败: $($script:Failed)" -ForegroundColor $(if ($script:Failed -eq 0) { 'Green' } else { 'Red' })
if ($script:Failed -gt 0) { exit 1 }
exit 0

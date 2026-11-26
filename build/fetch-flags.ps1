#Requires -Version 5.1
<#
.SYNOPSIS
    从 flagcdn.com 预下载两字母国家/地区国旗 PNG (w160) 与中文国家名称映射 countries.json。
#>
param(
    [string]$OutDir = (Join-Path (Split-Path $PSScriptRoot -Parent) 'src\NetPreflight.App\Assets\Flags')
)

$ErrorActionPreference = 'Stop'
try {
    [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12 -bor 12288
} catch {
    [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
}

Add-Type -AssemblyName System.Net.Http

if (-not (Test-Path -LiteralPath $OutDir)) {
    $null = New-Item -ItemType Directory -Path $OutDir -Force
}

$handler = New-Object System.Net.Http.HttpClientHandler
$client = New-Object System.Net.Http.HttpClient($handler)
$client.Timeout = [TimeSpan]::FromSeconds(15)
$null = $client.DefaultRequestHeaders.TryAddWithoutValidation('User-Agent', 'NetPreflight-FlagFetcher/1.0')

try {
    $enRaw = $client.GetStringAsync('https://flagcdn.com/en/codes.json').GetAwaiter().GetResult()
    $enObj = $enRaw | ConvertFrom-Json

    $codes = New-Object System.Collections.Generic.List[string]
    $enMap = @{}
    foreach ($prop in $enObj.PSObject.Properties) {
        $k = $prop.Name.Trim().ToLowerInvariant()
        if ($k -match '^[a-z]{2}$') {
            $codes.Add($k)
            $enMap[$k] = [string]$prop.Value
        }
    }

    $zhMap = @{}
    try {
        $zhRaw = $client.GetStringAsync('https://flagcdn.com/zh/codes.json').GetAwaiter().GetResult()
        $zhObj = $zhRaw | ConvertFrom-Json
        foreach ($prop in $zhObj.PSObject.Properties) {
            $zhMap[$prop.Name.Trim().ToLowerInvariant()] = [string]$prop.Value
        }
        Write-Output "Loaded zh/codes.json ($($zhMap.Count) entries)"
    } catch {
        Write-Warning "zh/codes.json unavailable, falling back to .NET RegionInfo: $($_.Exception.Message)"
    }

    $origCulture = [System.Globalization.CultureInfo]::CurrentUICulture
    $countries = [ordered]@{}
    foreach ($code in ($codes | Sort-Object)) {
        $name = $null
        if ($zhMap.ContainsKey($code) -and -not [string]::IsNullOrWhiteSpace($zhMap[$code])) {
            $name = $zhMap[$code]
        } else {
            try {
                [System.Globalization.CultureInfo]::CurrentUICulture = [System.Globalization.CultureInfo]::GetCultureInfo('zh-CN')
                $ri = New-Object System.Globalization.RegionInfo($code.ToUpperInvariant())
                if (-not [string]::IsNullOrWhiteSpace($ri.DisplayName)) {
                    $name = $ri.DisplayName
                }
            } catch {
            } finally {
                [System.Globalization.CultureInfo]::CurrentUICulture = $origCulture
            }
        }
        if ([string]::IsNullOrWhiteSpace($name)) {
            $name = $enMap[$code]
        }
        $countries[$code] = $name
    }

    $countriesJsonPath = Join-Path $OutDir 'countries.json'
    $jsonOut = $countries | ConvertTo-Json -Depth 3
    [IO.File]::WriteAllText($countriesJsonPath, $jsonOut, (New-Object Text.UTF8Encoding $false))

    # 并发分批下载 w160 PNG
    $downloaded = 0
    $failed = New-Object System.Collections.Generic.List[string]
    $batchSize = 12
    for ($i = 0; $i -lt $codes.Count; $i += $batchSize) {
        $end = [Math]::Min($i + $batchSize - 1, $codes.Count - 1)
        $batch = $codes[$i..$end]
        $tasks = @()
        foreach ($c in $batch) {
            $pngPath = Join-Path $OutDir "$c.png"
            if (Test-Path -LiteralPath $pngPath) {
                $downloaded++
                continue
            }
            $url = "https://flagcdn.com/w160/$c.png"
            $tasks += [PSCustomObject]@{
                Code = $c
                Path = $pngPath
                Task = $client.GetByteArrayAsync($url)
            }
        }

        foreach ($t in $tasks) {
            try {
                $bytes = $t.Task.GetAwaiter().GetResult()
                if ($bytes.Length -gt 100) {
                    [IO.File]::WriteAllBytes($t.Path, $bytes)
                    $downloaded++
                } else {
                    $failed.Add($t.Code)
                }
            } catch {
                $failed.Add($t.Code)
            }
        }
    }

    if ($failed.Count -gt 0) {
        Write-Warning "Retrying $($failed.Count) failed icons via curl.exe..."
        foreach ($c in @($failed)) {
            $pngPath = Join-Path $OutDir "$c.png"
            curl.exe -fsSL "https://flagcdn.com/w160/$c.png" -o $pngPath
            if ($LASTEXITCODE -eq 0 -and (Test-Path -LiteralPath $pngPath)) {
                $downloaded++
            } else {
                Write-Warning "Failed flag: $c"
            }
        }
    }

    Write-Output "Countries=$($countries.Count), FlagsReady=$downloaded"
} finally {
    $client.Dispose()
}

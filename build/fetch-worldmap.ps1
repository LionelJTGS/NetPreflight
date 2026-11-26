#Requires -Version 5.1
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Web.Extensions

$root = Split-Path $PSScriptRoot -Parent
$mapDir = Join-Path $root 'src\NetPreflight.App\Assets\Map'
New-Item -ItemType Directory -Force -Path $mapDir | Out-Null

$url110 = 'https://raw.githubusercontent.com/nvkelso/natural-earth-vector/master/geojson/ne_110m_admin_0_countries.geojson'
$url50  = 'https://raw.githubusercontent.com/nvkelso/natural-earth-vector/master/geojson/ne_50m_admin_0_countries.geojson'

$tmp110 = Join-Path $env:TEMP 'ne_110m_admin_0_countries.geojson'
$tmp50  = Join-Path $env:TEMP 'ne_50m_admin_0_countries.geojson'

Write-Host "Downloading Natural Earth 110m..."
curl.exe -fsSL $url110 -o $tmp110
if ($LASTEXITCODE -ne 0) { throw "Failed to download 110m geojson (exit $LASTEXITCODE)" }

Write-Host "Downloading Natural Earth 50m..."
curl.exe -fsSL $url50 -o $tmp50
if ($LASTEXITCODE -ne 0) { throw "Failed to download 50m geojson (exit $LASTEXITCODE)" }

$ser = New-Object System.Web.Script.Serialization.JavaScriptSerializer
$ser.MaxJsonLength = [int]::MaxValue

function Parse-GeoJson([string]$path) {
    $raw = [System.IO.File]::ReadAllText($path, [System.Text.Encoding]::UTF8)
    return $ser.DeserializeObject($raw)
}

function Get-Iso($props) {
    $raw = $null
    if ($props.ContainsKey('ISO_A2_EH')) { $raw = [string]$props['ISO_A2_EH'] }
    if ([string]::IsNullOrWhiteSpace($raw) -or $raw.Trim() -eq '-99') {
        $raw = if ($props.ContainsKey('ISO_A2')) { [string]$props['ISO_A2'] } else { '' }
    }
    if ([string]::IsNullOrWhiteSpace($raw) -or $raw.Trim() -eq '-99') { return $null }
    $code = $raw.Trim().ToUpperInvariant()
    if ($code -eq 'AQ' -or $code.Length -ne 2) { return $null }
    return $code
}

$inv = [System.Globalization.CultureInfo]::InvariantCulture

function Project-X([double]$lon) {
    return ($lon + 180.0) / 360.0 * 720.0
}

function Project-Y([double]$lat) {
    $y = (85.0 - $lat) / 145.0 * 290.0
    if ($y -lt 0.0) { $y = 0.0 }
    if ($y -gt 290.0) { $y = 290.0 }
    return $y
}

function Format-Ring($ring) {
    $pts = New-Object 'System.Collections.Generic.List[double[]]'
    $prevX = [double]::NaN
    $prevY = [double]::NaN
    foreach ($coord in $ring) {
        if ($null -eq $coord -or $coord.Count -lt 2) { continue }
        $lon = [double]$coord[0]
        $lat = [double]$coord[1]
        $x = Project-X $lon
        $y = Project-Y $lat
        if (-not [double]::IsNaN($prevX)) {
            $dx = $x - $prevX
            $dy = $y - $prevY
            if (($dx * $dx + $dy * $dy) -lt 0.25) { continue }
        }
        $pts.Add([double[]]@($x, $y))
        $prevX = $x
        $prevY = $y
    }
    if ($pts.Count -lt 3) { return $null }
    $sb = New-Object System.Text.StringBuilder
    for ($i = 0; $i -lt $pts.Count; $i++) {
        $px = [Math]::Round($pts[$i][0], 1).ToString('0.#', $inv)
        $py = [Math]::Round($pts[$i][1], 1).ToString('0.#', $inv)
        if ($i -eq 0) {
            [void]$sb.Append("M $px,$py")
        } else {
            [void]$sb.Append(" L $px,$py")
        }
    }
    [void]$sb.Append(' Z')
    return $sb.ToString()
}

$geo50  = Parse-GeoJson $tmp50
$geo110 = Parse-GeoJson $tmp110

$points = [ordered]@{}
$shapes = [ordered]@{}

# 1. Label points from 50m (includes SG, HK, MO, microstates)
foreach ($feat in $geo50['features']) {
    $props = $feat['properties']
    $iso = Get-Iso $props
    if ($null -eq $iso) { continue }
    if (-not $points.Contains($iso) -and $props.ContainsKey('LABEL_X') -and $props.ContainsKey('LABEL_Y')) {
        $lx = $props['LABEL_X']
        $ly = $props['LABEL_Y']
        if ($null -ne $lx -and $null -ne $ly) {
            $x = [Math]::Round((Project-X ([double]$lx)), 1)
            $y = [Math]::Round((Project-Y ([double]$ly)), 1)
            $points[$iso] = @($x, $y)
        }
    }
}

# 2. Shapes + missing label points from 110m
foreach ($feat in $geo110['features']) {
    $props = $feat['properties']
    $iso = Get-Iso $props
    if ($null -eq $iso) { continue }

    if (-not $points.Contains($iso) -and $props.ContainsKey('LABEL_X') -and $props.ContainsKey('LABEL_Y')) {
        $lx = $props['LABEL_X']
        $ly = $props['LABEL_Y']
        if ($null -ne $lx -and $null -ne $ly) {
            $x = [Math]::Round((Project-X ([double]$lx)), 1)
            $y = [Math]::Round((Project-Y ([double]$ly)), 1)
            $points[$iso] = @($x, $y)
        }
    }

    $geom = $feat['geometry']
    if ($null -eq $geom) { continue }
    $type = [string]$geom['type']
    $coords = $geom['coordinates']
    $ringStrings = New-Object 'System.Collections.Generic.List[string]'

    if ($type -eq 'Polygon') {
        foreach ($ring in $coords) {
            $s = Format-Ring $ring
            if ($null -ne $s) { $ringStrings.Add($s) }
        }
    } elseif ($type -eq 'MultiPolygon') {
        foreach ($poly in $coords) {
            foreach ($ring in $poly) {
                $s = Format-Ring $ring
                if ($null -ne $s) { $ringStrings.Add($s) }
            }
        }
    }

    if ($ringStrings.Count -gt 0) {
        $joined = $ringStrings -join ' '
        if ($shapes.Contains($iso)) {
            $shapes[$iso] = "$($shapes[$iso]) $joined"
        } else {
            $shapes[$iso] = $joined
        }
    }
}

$output = [ordered]@{
    w = 720
    h = 290
    shapes = $shapes
    points = $points
}

$jsonText = $ser.Serialize($output)
$outPath = Join-Path $mapDir 'worldmap.json'
[System.IO.File]::WriteAllText($outPath, $jsonText, (New-Object System.Text.UTF8Encoding($false)))

$kb = [Math]::Round((Get-Item -LiteralPath $outPath).Length / 1024.0, 1)
Write-Host "shapes=$($shapes.Count), points=$($points.Count), size=${kb}KB"

foreach ($req in @('US', 'JP', 'CN', 'SG', 'HK')) {
    if ($points.Contains($req)) {
        Write-Host "  $req -> $($points[$req] -join ', ')"
    } else {
        throw "Missing required country point: $req"
    }
}

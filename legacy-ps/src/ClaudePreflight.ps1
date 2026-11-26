#Requires -Version 5.1
<#
.SYNOPSIS
    Claude Code 启动前环境自检入口（支持 WPF 桌面窗口与 CLI 模式）。
#>
param(
    [switch]$NoGui,
    [switch]$NoLaunch,
    [switch]$ValidateXaml,
    [ValidateSet('desktop', 'code')][string]$Target
)

$corePath = Join-Path $PSScriptRoot 'Preflight.Core.ps1'
. $corePath

$configPath = Join-Path (Split-Path $PSScriptRoot -Parent) 'config.json'
$cfg = Get-PfConfig -ConfigPath $configPath

function Resolve-InitialTarget {
    param(
        $Config,
        [string]$ParamTarget = ''
    )
    if ($ParamTarget -in @('desktop', 'code')) { return $ParamTarget }
    $stateTarget = [string](Get-PfProp (Get-PfState) 'launchTarget' '')
    if ($stateTarget -in @('desktop', 'code')) { return $stateTarget }
    $cfgTarget = [string](Get-PfProp $Config 'launchTarget' 'desktop')
    if ($cfgTarget -eq 'code') { return 'code' }
    return 'desktop'
}

function Get-TargetDisplayName {
    param([string]$TargetName)
    if ($TargetName -eq 'code') { return 'Claude Code' }
    return 'Claude 桌面版'
}

function Resolve-InitialWorkDir {
    param($Config)
    $cfgDir = [string](Get-PfProp $Config 'workDir' '')
    if (-not [string]::IsNullOrWhiteSpace($cfgDir) -and (Test-Path -LiteralPath $cfgDir -PathType Container)) {
        return $cfgDir
    }
    $state = Get-PfState
    $stateDir = [string](Get-PfProp $state 'workDir' '')
    if (-not [string]::IsNullOrWhiteSpace($stateDir) -and (Test-Path -LiteralPath $stateDir -PathType Container)) {
        return $stateDir
    }
    return $env:USERPROFILE
}

#region CLI 模式
if ($NoGui) {
    $statusColor = @{
        Pass = 'Green'
        Warn = 'Yellow'
        Fail = 'Red'
        Skip = 'DarkGray'
    }

    $activeTarget = Resolve-InitialTarget -Config $cfg -ParamTarget $Target
    $targetDisplay = Get-TargetDisplayName -TargetName $activeTarget

    Write-Host "检测目标：$targetDisplay" -ForegroundColor Cyan
    Write-Host "正在检测运行环境..." -ForegroundColor Cyan
    $results = Invoke-PfAllChecks -Config $cfg -Target $activeTarget -OnResult {
        param($r)
        $fg = $statusColor[$r.Status]
        if (-not $fg) { $fg = 'Gray' }
        Write-Host ("[{0,-4}] {1,-8} : {2}" -f $r.Status, $r.Name, $r.Summary) -ForegroundColor $fg
    }

    $overall = Get-PfOverall -Results $results
    Write-Host ""
    switch ($overall) {
        'Green'  { Write-Host "综合结论：✔ 环境良好" -ForegroundColor Green }
        'Yellow' { Write-Host "综合结论：⚠ 存在风险" -ForegroundColor Yellow }
        'Red'    { Write-Host "综合结论：✖ 高风险" -ForegroundColor Red }
    }

    if (-not $NoLaunch) {
        $workDir = Resolve-InitialWorkDir -Config $cfg
        $proxyInfo = Get-PfProxyInfo -Config $cfg -Target $activeTarget
        $shouldLaunch = $false

        if ($overall -eq 'Green') {
            $shouldLaunch = $true
        } else {
            $ans = Read-Host "检测到风险项，是否仍要启动 ${targetDisplay}？(y/N)"
            if ($ans -match '^(?i)y(es)?$') {
                $shouldLaunch = $true
            }
        }

        if ($shouldLaunch) {
            $restartDesktop = $false
            if ($activeTarget -eq 'desktop' -and @(Get-PfClaudeDesktopProcess).Count -gt 0) {
                $rAns = Read-Host '桌面版已在运行，是否重启以应用当前网络环境？(y/N)'
                if ($rAns -match '^(?i)y(es)?$') {
                    $restartDesktop = $true
                }
            }
            $launchRes = Start-PfTarget -Config $cfg -Target $activeTarget -WorkDir $workDir -ProxyInfo $proxyInfo -Restart:$restartDesktop
            if ($launchRes.Ok) {
                Write-Host $launchRes.Message -ForegroundColor Green
            } else {
                Write-Host $launchRes.Message -ForegroundColor Red
            }
        }
    }

    $exitCode = switch ($overall) {
        'Green'  { 0 }
        'Yellow' { 1 }
        default  { 2 }
    }
    exit $exitCode
}
#endregion

#region WPF 界面加载与 XAML 校验
Add-Type -AssemblyName PresentationFramework
Add-Type -AssemblyName System.Windows.Forms

$xamlString = @"
<Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
        xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
        Title="Claude 启动前环境自检"
        Width="840" Height="620" MinWidth="740" MinHeight="520"
        WindowStartupLocation="CenterScreen"
        Background="#F5F7FA"
        FontFamily="Microsoft YaHei UI, Segoe UI">
    <Grid Margin="14">
        <Grid.RowDefinitions>
            <RowDefinition Height="Auto"/>
            <RowDefinition Height="*"/>
            <RowDefinition Height="130"/>
            <RowDefinition Height="Auto"/>
        </Grid.RowDefinitions>

        <!-- 顶部综合状态横幅 -->
        <Border x:Name="OverallBanner" Grid.Row="0" CornerRadius="8" Padding="14,10" Margin="0,0,0,10"
                Background="#ECEFF1" BorderBrush="#CFD8DC" BorderThickness="1">
            <DockPanel LastChildFill="True">
                <TextBlock x:Name="CountdownText" DockPanel.Dock="Right"
                           VerticalAlignment="Center" FontSize="13" Foreground="#455A64"
                           Margin="12,0,0,0" Text=""/>
                <TextBlock x:Name="OverallText" VerticalAlignment="Center"
                           FontSize="17" FontWeight="SemiBold" Foreground="#37474F"
                           Text="检测中…"/>
            </DockPanel>
        </Border>

        <!-- 中部检测结果列表 -->
        <ListView x:Name="ResultList" Grid.Row="1" Margin="0,0,0,10"
                  Background="White" BorderBrush="#CFD8DC" BorderThickness="1"
                  SelectionMode="Single" FontSize="13">
            <ListView.ItemContainerStyle>
                <Style TargetType="ListViewItem">
                    <Setter Property="Padding" Value="4,5"/>
                    <Setter Property="HorizontalContentAlignment" Value="Stretch"/>
                </Style>
            </ListView.ItemContainerStyle>
            <ListView.View>
                <GridView>
                    <GridViewColumn Header="状态" Width="54">
                        <GridViewColumn.CellTemplate>
                            <DataTemplate>
                                <TextBlock Text="{Binding Icon}" Foreground="{Binding Color}"
                                           FontSize="15" HorizontalAlignment="Center" VerticalAlignment="Center"/>
                            </DataTemplate>
                        </GridViewColumn.CellTemplate>
                    </GridViewColumn>
                    <GridViewColumn Header="检测项" Width="130" DisplayMemberBinding="{Binding Name}"/>
                    <GridViewColumn Header="结果摘要" Width="590" DisplayMemberBinding="{Binding Summary}"/>
                </GridView>
            </ListView.View>
        </ListView>

        <!-- 选中项详细说明 -->
        <TextBox x:Name="DetailBox" Grid.Row="2" Margin="0,0,0,10"
                 IsReadOnly="True" TextWrapping="Wrap" AcceptsReturn="True"
                 VerticalScrollBarVisibility="Auto" Padding="10"
                 Background="White" BorderBrush="#CFD8DC" BorderThickness="1"
                 FontFamily="Consolas, Microsoft YaHei UI" FontSize="12"
                 Foreground="#263238"
                 Text="点击上方检测项可查看详细诊断信息。"/>

        <!-- 底部操作栏 -->
        <Grid Grid.Row="3">
            <Grid.RowDefinitions>
                <RowDefinition Height="Auto"/>
                <RowDefinition Height="Auto"/>
            </Grid.RowDefinitions>

            <DockPanel Grid.Row="0" Margin="0,0,0,10">
                <TextBlock Text="启动目标：" VerticalAlignment="Center" FontSize="13" Foreground="#37474F" Margin="0,0,6,0"/>
                <ComboBox x:Name="TargetBox" Width="140" Height="28" VerticalContentAlignment="Center" Margin="0,0,14,0">
                    <ComboBoxItem Content="Claude 桌面版" Tag="desktop"/>
                    <ComboBoxItem Content="Claude Code" Tag="code"/>
                </ComboBox>
                <TextBlock Text="工作目录：" VerticalAlignment="Center" FontSize="13" Foreground="#37474F" Margin="0,0,6,0"/>
                <Button x:Name="BrowseBtn" DockPanel.Dock="Right" Content="浏览..." Width="74" Height="28" Margin="8,0,0,0"/>
                <TextBox x:Name="WorkDirBox" Height="28" VerticalContentAlignment="Center" Padding="6,0"
                         Background="White" BorderBrush="#CFD8DC" BorderThickness="1" FontSize="12"/>
            </DockPanel>

            <DockPanel Grid.Row="1">
                <StackPanel DockPanel.Dock="Left" Orientation="Horizontal">
                    <Button x:Name="RecheckBtn" Content="重新检测" Width="96" Height="34" Margin="0,0,8,0"/>
                    <Button x:Name="CopyBtn" Content="复制报告" Width="96" Height="34" Margin="0,0,8,0"/>
                    <Button x:Name="CancelAutoBtn" Content="取消自动启动" Width="110" Height="34" Visibility="Collapsed"/>
                </StackPanel>
                <Button x:Name="LaunchBtn" DockPanel.Dock="Right" Content="启动 Claude 桌面版"
                        Width="160" Height="34" FontWeight="SemiBold"
                        Background="#1565C0" Foreground="White" BorderThickness="0"
                        IsEnabled="False"/>
            </DockPanel>
        </Grid>
    </Grid>
</Window>
"@

[xml]$xamlXml = $xamlString
$reader = New-Object System.Xml.XmlNodeReader $xamlXml
$window = [Windows.Markup.XamlReader]::Load($reader)

$expectedControls = @(
    'OverallBanner', 'OverallText', 'CountdownText', 'ResultList',
    'DetailBox', 'TargetBox', 'WorkDirBox', 'BrowseBtn', 'RecheckBtn',
    'CopyBtn', 'CancelAutoBtn', 'LaunchBtn'
)

$controls = @{}
foreach ($ctrlName in $expectedControls) {
    $ctrl = $window.FindName($ctrlName)
    if ($null -eq $ctrl) {
        Write-Error "XAML 控件缺失：$ctrlName"
        exit 1
    }
    $controls[$ctrlName] = $ctrl
}

if ($ValidateXaml) {
    Write-Output "OK"
    exit 0
}
#endregion

#region GUI 状态与后台调度
$collection = New-Object System.Collections.ObjectModel.ObservableCollection[object]
$controls['ResultList'].ItemsSource = $collection
$controls['WorkDirBox'].Text = Resolve-InitialWorkDir -Config $cfg

$appState = [hashtable]@{
    Overall        = 'Green'
    Target         = (Resolve-InitialTarget -Config $cfg -ParamTarget $Target)
    Initializing   = $true
    Sync           = $null
    Runspace       = $null
    PsInstance     = $null
    PollTimer      = $null
    CountdownTimer = $null
    CountdownLeft  = 0
    AutoCancelled  = $false
}

function Sync-TargetUi {
    $isCode = ($appState.Target -eq 'code')
    $controls['WorkDirBox'].IsEnabled = $isCode
    $controls['BrowseBtn'].IsEnabled = $isCode
    $controls['LaunchBtn'].Content = if ($isCode) { '启动 Claude Code' } else { '启动 Claude 桌面版' }
}

$controls['TargetBox'].SelectedIndex = if ($appState.Target -eq 'code') { 1 } else { 0 }
Sync-TargetUi
$appState.Initializing = $false

function Set-BannerState {
    param(
        [string]$State
    )
    $brushConv = New-Object System.Windows.Media.BrushConverter
    switch ($State) {
        'Running' {
            $controls['OverallBanner'].Background = $brushConv.ConvertFromString('#ECEFF1')
            $controls['OverallBanner'].BorderBrush = $brushConv.ConvertFromString('#CFD8DC')
            $controls['OverallText'].Foreground = $brushConv.ConvertFromString('#37474F')
            $controls['OverallText'].Text = '检测中…'
        }
        'Green' {
            $controls['OverallBanner'].Background = $brushConv.ConvertFromString('#E8F5E9')
            $controls['OverallBanner'].BorderBrush = $brushConv.ConvertFromString('#A5D6A7')
            $controls['OverallText'].Foreground = $brushConv.ConvertFromString('#1B5E20')
            $controls['OverallText'].Text = '✔ 环境良好'
        }
        'Yellow' {
            $controls['OverallBanner'].Background = $brushConv.ConvertFromString('#FFF8E1')
            $controls['OverallBanner'].BorderBrush = $brushConv.ConvertFromString('#FFE082')
            $controls['OverallText'].Foreground = $brushConv.ConvertFromString('#E65100')
            $controls['OverallText'].Text = '⚠ 存在风险'
        }
        'Red' {
            $controls['OverallBanner'].Background = $brushConv.ConvertFromString('#FFEBEE')
            $controls['OverallBanner'].BorderBrush = $brushConv.ConvertFromString('#EF9A9A')
            $controls['OverallText'].Foreground = $brushConv.ConvertFromString('#B71C1C')
            $controls['OverallText'].Text = '✖ 高风险'
        }
    }
}

function Stop-ActiveRunspace {
    if ($null -ne $appState.PollTimer) {
        $appState.PollTimer.Stop()
        $appState.PollTimer = $null
    }
    if ($null -ne $appState.PsInstance) {
        try { $appState.PsInstance.Stop() } catch {}
        try { $appState.PsInstance.Dispose() } catch {}
        $appState.PsInstance = $null
    }
    if ($null -ne $appState.Runspace) {
        try { $appState.Runspace.Close() } catch {}
        try { $appState.Runspace.Dispose() } catch {}
        $appState.Runspace = $null
    }
}

function Stop-Countdown {
    if ($null -ne $appState.CountdownTimer) {
        $appState.CountdownTimer.Stop()
        $appState.CountdownTimer = $null
    }
    $controls['CancelAutoBtn'].Visibility = [System.Windows.Visibility]::Collapsed
    $controls['CountdownText'].Text = ''
}

function Invoke-GuiLaunch {
    param([bool]$FromAuto = $false)
    Stop-Countdown

    $activeTarget = $appState.Target
    $targetDisplay = Get-TargetDisplayName -TargetName $activeTarget
    $workDir = $controls['WorkDirBox'].Text.Trim()
    if ([string]::IsNullOrWhiteSpace($workDir)) { $workDir = $env:USERPROFILE }
    Save-PfState -WorkDir $workDir -Target $activeTarget

    $items = @($collection)
    $overall = $appState.Overall

    if ($overall -eq 'Yellow') {
        $warns = @($items | Where-Object { $_.Status -eq 'Warn' } | ForEach-Object { "• $($_.Name): $($_.Summary)" })
        $msg = "检测到以下风险提示：`r`n`r`n" + ($warns -join "`r`n") + "`r`n`r`n是否仍要启动 ${targetDisplay}？"
        $ans = [System.Windows.MessageBox]::Show($window, $msg, '存在风险提示', [System.Windows.MessageBoxButton]::YesNo, [System.Windows.MessageBoxImage]::Warning, [System.Windows.MessageBoxResult]::No)
        if ($ans -ne [System.Windows.MessageBoxResult]::Yes) { return }
    } elseif ($overall -eq 'Red') {
        $bads = @($items | Where-Object { $_.Status -in @('Fail', 'Warn') } | ForEach-Object { "• [$($_.Status)] $($_.Name): $($_.Summary)" })
        $msg = "检测到高风险项：`r`n`r`n" + ($bads -join "`r`n") + "`r`n`r`n继续使用可能导致账号受限或封禁，确定仍要启动 ${targetDisplay} 吗？"
        $ans = [System.Windows.MessageBox]::Show($window, $msg, '高风险警告 — 二次确认', [System.Windows.MessageBoxButton]::YesNo, [System.Windows.MessageBoxImage]::Warning, [System.Windows.MessageBoxResult]::No)
        if ($ans -ne [System.Windows.MessageBoxResult]::Yes) { return }
    }

    $restartDesktop = $false
    if ($activeTarget -eq 'desktop' -and @(Get-PfClaudeDesktopProcess).Count -gt 0) {
        $runMsg = "Claude 桌面版已在运行。`r`n是 = 重启以应用当前网络环境`r`n否 = 仅切换到已打开的窗口"
        $runAns = [System.Windows.MessageBox]::Show($window, $runMsg, '桌面版已在运行', [System.Windows.MessageBoxButton]::YesNoCancel, [System.Windows.MessageBoxImage]::Question, [System.Windows.MessageBoxResult]::Yes)
        if ($runAns -eq [System.Windows.MessageBoxResult]::Cancel) { return }
        if ($runAns -eq [System.Windows.MessageBoxResult]::Yes) { $restartDesktop = $true }
    }

    $proxyInfo = if ($null -ne $appState.Sync -and $null -ne $appState.Sync.ProxyInfo) {
        $appState.Sync.ProxyInfo
    } else {
        Get-PfProxyInfo -Config $cfg -Target $activeTarget
    }

    $launchRes = Start-PfTarget -Config $cfg -Target $activeTarget -WorkDir $workDir -ProxyInfo $proxyInfo -Restart:$restartDesktop
    if ($launchRes.Ok) {
        $controls['CountdownText'].Text = $launchRes.Message
    } else {
        [System.Windows.MessageBox]::Show($window, $launchRes.Message, '启动提示', [System.Windows.MessageBoxButton]::OK, [System.Windows.MessageBoxImage]::Information) | Out-Null
    }
}

function Start-BackgroundChecks {
    Stop-Countdown
    Stop-ActiveRunspace

    $collection.Clear()
    $controls['DetailBox'].Text = '正在执行环境自检，请稍候…'
    $controls['LaunchBtn'].IsEnabled = $false
    $controls['RecheckBtn'].IsEnabled = $false
    $appState.AutoCancelled = $false
    Set-BannerState -State 'Running'

    $sync = [hashtable]::Synchronized(@{
        Queue     = [System.Collections.Concurrent.ConcurrentQueue[object]]::new()
        Done      = $false
        ProxyInfo = $null
    })
    $appState.Sync = $sync

    $rs = [runspacefactory]::CreateRunspace()
    $rs.ApartmentState = 'STA'
    $rs.Open()
    $ps = [powershell]::Create()
    $ps.Runspace = $rs

    $bgScript = {
        param($CoreFile, $CfgFile, $SyncBag, $TargetArg)
        try {
            . $CoreFile
            $localCfg = Get-PfConfig -ConfigPath $CfgFile
            $SyncBag.ProxyInfo = Get-PfProxyInfo -Config $localCfg -Target $TargetArg
            $null = Invoke-PfAllChecks -Config $localCfg -Target $TargetArg -OnResult {
                param($res)
                $SyncBag.Queue.Enqueue($res)
            }
        } catch {
            $errMsg = $_.Exception.Message
            $errRes = [PSCustomObject]@{
                Id      = 'fatal'
                Name    = '检测异常'
                Status  = 'Fail'
                Summary = "后台检测发生未捕获异常：$errMsg"
                Detail  = ($_ | Out-String)
                Color   = '#C62828'
                Icon    = '●'
            }
            $SyncBag.Queue.Enqueue($errRes)
        } finally {
            $SyncBag.Done = $true
        }
    }

    $null = $ps.AddScript($bgScript).AddArgument($corePath).AddArgument($configPath).AddArgument($sync).AddArgument($appState.Target)
    $null = $ps.BeginInvoke()

    $appState.Runspace = $rs
    $appState.PsInstance = $ps

    $pollTimer = New-Object System.Windows.Threading.DispatcherTimer
    $pollTimer.Interval = [TimeSpan]::FromMilliseconds(200)
    $pollTimer.Add_Tick({
        $item = $null
        while ($appState.Sync.Queue.TryDequeue([ref]$item)) {
            $collection.Add($item)
            if ($collection.Count -eq 1) {
                $controls['ResultList'].SelectedIndex = 0
            }
        }

        if ($appState.Sync.Done -and $appState.Sync.Queue.IsEmpty) {
            Stop-ActiveRunspace
            $overall = Get-PfOverall -Results @($collection)
            $appState.Overall = $overall
            Set-BannerState -State $overall
            $controls['LaunchBtn'].IsEnabled = $true
            $controls['RecheckBtn'].IsEnabled = $true

            if ($overall -eq 'Green' -and [bool](Get-PfProp $cfg 'autoLaunchOnPass' $true) -and -not $NoLaunch -and -not $appState.AutoCancelled) {
                $sec = [int](Get-PfProp $cfg 'autoLaunchCountdownSec' 3)
                $targetName = Get-TargetDisplayName -TargetName $appState.Target
                if ($sec -le 0) {
                    Invoke-GuiLaunch -FromAuto $true
                } else {
                    $appState.CountdownLeft = $sec
                    $controls['CancelAutoBtn'].Visibility = [System.Windows.Visibility]::Visible
                    $controls['CountdownText'].Text = "将在 $sec 秒后自动启动 ${targetName}..."

                    $cdTimer = New-Object System.Windows.Threading.DispatcherTimer
                    $cdTimer.Interval = [TimeSpan]::FromSeconds(1)
                    $cdTimer.Add_Tick({
                        $appState.CountdownLeft = $appState.CountdownLeft - 1
                        $tn = Get-TargetDisplayName -TargetName $appState.Target
                        if ($appState.CountdownLeft -le 0) {
                            Invoke-GuiLaunch -FromAuto $true
                        } else {
                            $controls['CountdownText'].Text = "将在 $($appState.CountdownLeft) 秒后自动启动 ${tn}..."
                        }
                    })
                    $appState.CountdownTimer = $cdTimer
                    $cdTimer.Start()
                }
            }
        }
    })
    $appState.PollTimer = $pollTimer
    $pollTimer.Start()
}

$controls['ResultList'].Add_SelectionChanged({
    $sel = $controls['ResultList'].SelectedItem
    if ($null -ne $sel) {
        $text = "【$($sel.Name)】 ($($sel.Status))`r`n$($sel.Summary)"
        if (-not [string]::IsNullOrWhiteSpace($sel.Detail)) {
            $text += "`r`n`r`n$($sel.Detail)"
        }
        $controls['DetailBox'].Text = $text
    }
})

$controls['TargetBox'].Add_SelectionChanged({
    if ($appState.Initializing) { return }
    $selItem = $controls['TargetBox'].SelectedItem
    if ($null -eq $selItem) { return }
    $newTarget = [string]$selItem.Tag
    if ($newTarget -in @('desktop', 'code') -and $newTarget -ne $appState.Target) {
        $appState.Target = $newTarget
        Save-PfState -Target $newTarget
        Sync-TargetUi
        Start-BackgroundChecks
    }
})

$controls['BrowseBtn'].Add_Click({
    $dlg = New-Object System.Windows.Forms.FolderBrowserDialog
    $dlg.Description = '选择 Claude Code 启动工作目录'
    if (Test-Path -LiteralPath $controls['WorkDirBox'].Text -PathType Container) {
        $dlg.SelectedPath = $controls['WorkDirBox'].Text
    }
    if ($dlg.ShowDialog() -eq [System.Windows.Forms.DialogResult]::OK) {
        $controls['WorkDirBox'].Text = $dlg.SelectedPath
        Save-PfState -WorkDir $dlg.SelectedPath
    }
})

$controls['RecheckBtn'].Add_Click({
    $cfg = Get-PfConfig -ConfigPath $configPath
    Start-BackgroundChecks
})

$controls['CopyBtn'].Add_Click({
    $report = Format-PfReport -Results @($collection) -Overall $appState.Overall
    Set-Clipboard -Value $report
    $controls['CountdownText'].Text = '已复制报告到剪贴板'
})

$controls['CancelAutoBtn'].Add_Click({
    $appState.AutoCancelled = $true
    Stop-Countdown
    $controls['CountdownText'].Text = '已取消自动启动'
})

$controls['LaunchBtn'].Add_Click({
    Invoke-GuiLaunch -FromAuto $false
})

$window.Add_ContentRendered({
    Start-BackgroundChecks
})

$window.Add_Closing({
    Stop-Countdown
    Stop-ActiveRunspace
    $wd = $controls['WorkDirBox'].Text.Trim()
    if (-not [string]::IsNullOrWhiteSpace($wd)) {
        Save-PfState -WorkDir $wd -Target $appState.Target
    } else {
        Save-PfState -Target $appState.Target
    }
})

$null = $window.ShowDialog()
#endregion

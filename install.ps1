[CmdletBinding()]
param(
    [string]$PublishedDir,
    [switch]$NoBuild
)

$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot

if ([string]::IsNullOrWhiteSpace($PublishedDir)) {
    if (Test-Path -LiteralPath (Join-Path $root 'TaskbarProWakeRestart.exe')) {
        $PublishedDir = $root
    }
    else {
        $PublishedDir = Join-Path $root 'publish'
    }
}

$publishedExe = Join-Path $PublishedDir 'TaskbarProWakeRestart.exe'
if (-not (Test-Path -LiteralPath $publishedExe)) {
    if ($NoBuild) {
        throw "未找到已发布文件：$publishedExe"
    }

    $dotnet = Get-Command dotnet -ErrorAction SilentlyContinue
    if (-not $dotnet) {
        throw '未找到 dotnet。请安装 .NET 8 SDK，或下载 Release 压缩包后使用其中的 install.ps1。'
    }

    & $dotnet.Source publish $root -c Release -o $PublishedDir --no-self-contained
    if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath $publishedExe)) {
        throw 'dotnet publish 失败。'
    }
}

$installDir = Join-Path $env:LOCALAPPDATA 'TaskbarProWakeRestart'
New-Item -ItemType Directory -Path $installDir -Force | Out-Null

# 更新程序文件前，先关闭设置窗口；计划任务本身不受影响。
$runningProcesses = @(Get-Process -Name 'TaskbarProWakeRestart' -ErrorAction SilentlyContinue)
if ($runningProcesses.Count -gt 0) {
    $runningProcesses | Stop-Process -Force -ErrorAction SilentlyContinue
    for ($i = 0; $i -lt 50; $i++) {
        Start-Sleep -Milliseconds 100
        if (-not (Get-Process -Name 'TaskbarProWakeRestart' -ErrorAction SilentlyContinue)) {
            break
        }
    }
}

$runtimeFiles = @(
    'TaskbarProWakeRestart.exe',
    'TaskbarProWakeRestart.dll',
    'TaskbarProWakeRestart.runtimeconfig.json',
    'TaskbarProWakeRestart.deps.json'
)
foreach ($name in $runtimeFiles) {
    $source = Join-Path $PublishedDir $name
    $destination = Join-Path $installDir $name
    if (Test-Path -LiteralPath $source) {
        Copy-Item -LiteralPath $source -Destination $destination -Force
    }
    elseif ($name -ne 'TaskbarProWakeRestart.exe' -and (Test-Path -LiteralPath $destination)) {
        # 单文件自包含版不需要这些附属文件，顺手清理旧版遗留。
        Remove-Item -LiteralPath $destination -Force
    }
}

$installedExe = Join-Path $installDir 'TaskbarProWakeRestart.exe'
$iconPath = Join-Path $installDir 'TaskbarProWakeRestart.ico'
try {
    Add-Type -AssemblyName System.Drawing
    $package = Get-AppxPackage -Name 'XSKJToolApps.TaskbarTransparentPro' -ErrorAction Stop | Select-Object -First 1
    if ($package) {
        $taskbarExe = Join-Path $package.InstallLocation 'TaskbarPro.exe'
        $icon = [System.Drawing.Icon]::ExtractAssociatedIcon($taskbarExe)
        if ($icon) {
            $stream = [System.IO.File]::Create($iconPath)
            try {
                $icon.Save($stream)
            }
            finally {
                $stream.Dispose()
                $icon.Dispose()
            }
        }
    }
}
catch {
    $iconPath = $installedExe
}

if (-not (Test-Path -LiteralPath $iconPath)) {
    $iconPath = $installedExe
}

$shell = New-Object -ComObject WScript.Shell
$shortcutPaths = @(
    (Join-Path ([Environment]::GetFolderPath('Desktop')) 'TaskbarPro 休眠唤醒设置.lnk'),
    (Join-Path ([Environment]::GetFolderPath('Programs')) 'TaskbarPro 休眠唤醒设置.lnk')
)
foreach ($shortcutPath in $shortcutPaths) {
    $shortcut = $shell.CreateShortcut($shortcutPath)
    $shortcut.TargetPath = $installedExe
    $shortcut.WorkingDirectory = $installDir
    $shortcut.IconLocation = "$iconPath,0"
    $shortcut.Description = '设置 Taskbar Transparent Pro 在睡眠或休眠唤醒后自动重启'
    $shortcut.Save()
}

$existingTask = Get-ScheduledTask -TaskName 'TaskbarProWakeRestart' -ErrorAction SilentlyContinue
$wasDisabled = $existingTask -and $existingTask.State -eq 'Disabled'

$installProcess = Start-Process -FilePath $installedExe -ArgumentList '--install-task' -Wait -PassThru -WindowStyle Hidden
if ($installProcess.ExitCode -ne 0) {
    throw "创建计划任务失败（退出码 $($installProcess.ExitCode)）。请查看 ${installDir}\restart.log"
}

if ($wasDisabled) {
    & schtasks.exe /Change /TN '\TaskbarProWakeRestart' /DISABLE | Out-Null
}

Write-Host '安装完成。'
Write-Host "程序位置：$installedExe"
Write-Host '计划任务：\TaskbarProWakeRestart'
Write-Host '已创建桌面和开始菜单快捷方式：TaskbarPro 休眠唤醒设置'

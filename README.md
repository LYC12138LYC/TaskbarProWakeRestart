# TaskbarProWakeRestart

为 **Taskbar Transparent Pro** 增加“睡眠或休眠唤醒后自动重启”的 Windows 计划任务设置工具。

## 功能

- 睡眠、休眠或现代待机恢复后自动重启 Taskbar Transparent Pro。
- 提供独立设置窗口，可随时启用或停用。
- 支持“立即测试重启”、查看计划任务和日志。
- 使用当前用户的最小权限运行，不需要管理员权限，也不修改商店应用本体。

## 下载安装

普通用户可从 Releases 下载单文件自包含版 `TaskbarProWakeRestart-v1.0.0-win-x64-self-contained.zip`，解压后执行：

```powershell
powershell -ExecutionPolicy Bypass -File .\install.ps1
```

也提供体积更小的框架依赖版 `TaskbarProWakeRestart-v1.0.0-win-x64-framework-dependent.zip`，适合已经安装 .NET 8 Desktop Runtime 的电脑。

也可以克隆源码后直接安装（需要 .NET 8 SDK）：

```powershell
git clone https://github.com/LYC12138LYC/TaskbarProWakeRestart.git
cd TaskbarProWakeRestart
powershell -ExecutionPolicy Bypass -File .\install.ps1
```

安装完成后，桌面和开始菜单会生成 **TaskbarPro 休眠唤醒设置** 快捷方式。

> 单文件自包含版不需要额外安装 .NET 运行时；框架依赖版需要 .NET 8 Desktop Runtime。
> 如果只想在源码目录运行，可执行 `dotnet run -c Release`。

## 使用

双击 **TaskbarPro 休眠唤醒设置**：

- 勾选并保存：启用“睡眠或休眠唤醒后自动重启”。
- 取消勾选并保存：停用计划任务，不会卸载工具。
- **立即测试重启**：立即重启一次 Taskbar Transparent Pro，用来验证功能。
- **打开任务计划程序**：查看计划任务 `\TaskbarProWakeRestart`。
- **查看日志**：打开 `%LOCALAPPDATA%\TaskbarProWakeRestart\restart.log`。

## 工作方式

- 计划任务名称：`\TaskbarProWakeRestart`
- 触发事件：
  - `Microsoft-Windows-Power-Troubleshooter`，事件 ID `1`
  - `Microsoft-Windows-Kernel-Power`，事件 ID `107`
- 唤醒后延迟 2 秒执行。
- 先结束旧的 `TaskbarPro` 进程，再通过应用的 AppsFolder 入口重新启动。
- 启动时如果自动弹出设置窗口，会立刻发送 `WM_CLOSE` 将其隐藏，只保留托盘进程。
- 20 秒内重复触发会去重，避免同一次唤醒被两个事件重复处理。

## 安装位置

- 程序：`%LOCALAPPDATA%\TaskbarProWakeRestart\TaskbarProWakeRestart.exe`
- 日志：`%LOCALAPPDATA%\TaskbarProWakeRestart\restart.log`
- 最近一次结果：`%LOCALAPPDATA%\TaskbarProWakeRestart\last-result.json`
- 桌面/开始菜单快捷方式：`TaskbarPro 休眠唤醒设置.lnk`

## 构建

```powershell
dotnet publish -c Release -o publish --no-self-contained
```

## 移除

在 PowerShell 中执行：

```powershell
Disable-ScheduledTask -TaskName 'TaskbarProWakeRestart' -ErrorAction SilentlyContinue
Unregister-ScheduledTask -TaskName 'TaskbarProWakeRestart' -Confirm:$false -ErrorAction SilentlyContinue
Remove-Item "$env:LOCALAPPDATA\TaskbarProWakeRestart" -Recurse -Force -ErrorAction SilentlyContinue
Remove-Item "$([Environment]::GetFolderPath('Desktop'))\TaskbarPro 休眠唤醒设置.lnk" -ErrorAction SilentlyContinue
Remove-Item "$([Environment]::GetFolderPath('Programs'))\TaskbarPro 休眠唤醒设置.lnk" -ErrorAction SilentlyContinue
```

## 说明

本项目是独立的计划任务配套工具，不是 Taskbar Transparent Pro 官方组件。

using System.Diagnostics;
using System.Globalization;
using System.Security;
using System.Security.Principal;
using System.Text;
using System.Text.Json;

namespace TaskbarProWakeRestart;

internal static class TaskSchedulerService
{
    private static readonly string SchtasksPath = Path.Combine(Environment.SystemDirectory, "schtasks.exe");
    private static readonly string PowerShellPath = Path.Combine(
        Environment.SystemDirectory,
        "WindowsPowerShell",
        "v1.0",
        "powershell.exe");

    private const string EventQuery =
        "<QueryList><Query Id=\"0\" Path=\"System\"><Select Path=\"System\">" +
        "*[System[(Provider[@Name='Microsoft-Windows-Power-Troubleshooter'] and EventID=1) or " +
        "(Provider[@Name='Microsoft-Windows-Kernel-Power'] and EventID=107)]]" +
        "</Select></Query></QueryList>";

    public static async Task<CommandResult> InstallOrRepairAsync(bool? enabled = null, CancellationToken cancellationToken = default)
    {
        var exePath = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(exePath) || !exePath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            exePath = AppPaths.ExecutablePath;
        }

        var userSid = WindowsIdentity.GetCurrent().User?.Value
            ?? throw new InvalidOperationException("无法获取当前用户的 SID。");

        var xml = BuildTaskXml(exePath, userSid);
        var tempFile = Path.Combine(Path.GetTempPath(), $"TaskbarProWakeRestart-{Guid.NewGuid():N}.xml");

        try
        {
            File.WriteAllText(tempFile, xml, Encoding.Unicode);
            var create = await ProcessRunner.RunAsync(
                SchtasksPath,
                new[] { "/Create", "/TN", Constants.TaskFullName, "/XML", tempFile, "/F" },
                cancellationToken: cancellationToken).ConfigureAwait(false);

            if (!create.Success)
            {
                AppLog.Write($"创建计划任务失败（退出码 {create.ExitCode}）：{create.StandardOutput} {create.StandardError}", "ERROR");
                return create;
            }

            AppLog.Write($"已创建/更新计划任务 {Constants.TaskFullName}，启动程序：{exePath}", "SUCCESS");

            if (enabled.HasValue)
            {
                var toggle = await SetEnabledAsync(enabled.Value, cancellationToken).ConfigureAwait(false);
                if (!toggle.Success)
                {
                    return toggle;
                }
            }

            return create;
        }
        finally
        {
            try
            {
                if (File.Exists(tempFile))
                {
                    File.Delete(tempFile);
                }
            }
            catch
            {
                // 临时文件清理失败不影响结果。
            }
        }
    }

    public static async Task<CommandResult> SetEnabledAsync(bool enabled, CancellationToken cancellationToken = default)
    {
        var verb = enabled ? "/ENABLE" : "/DISABLE";
        var result = await ProcessRunner.RunAsync(
            SchtasksPath,
            new[] { "/Change", "/TN", Constants.TaskFullName, verb },
            cancellationToken: cancellationToken).ConfigureAwait(false);

        AppLog.Write(result.Success
            ? $"计划任务已{(enabled ? "启用" : "停用")}。"
            : $"{(enabled ? "启用" : "停用")}计划任务失败（退出码 {result.ExitCode}）：{result.StandardOutput} {result.StandardError}",
            result.Success ? "SUCCESS" : "ERROR");

        return result;
    }

    public static async Task<TaskStatusInfo> GetStatusAsync(CancellationToken cancellationToken = default)
    {
        var existsResult = await ProcessRunner.RunAsync(
            SchtasksPath,
            new[] { "/Query", "/TN", Constants.TaskFullName },
            cancellationToken: cancellationToken).ConfigureAwait(false);

        if (!existsResult.Success)
        {
            return new TaskStatusInfo(false, false, "未安装", null, null);
        }

        const string script = """
            [Console]::OutputEncoding=[System.Text.Encoding]::UTF8;
            $ErrorActionPreference='Stop';
            $t=Get-ScheduledTask -TaskName 'TaskbarProWakeRestart' -ErrorAction Stop;
            $i=$t | Get-ScheduledTaskInfo;
            $lastRun=$null;
            if($i.LastRunTime -and $i.LastRunTime.Year -gt 2000){$lastRun=$i.LastRunTime.ToString('o')};
            [pscustomobject]@{Exists=$true;Enabled=($t.State -ne 'Disabled');State=[string]$t.State;LastRunTime=$lastRun;LastTaskResult=[long]$i.LastTaskResult} | ConvertTo-Json -Compress
            """;

        var query = await ProcessRunner.RunAsync(
            PowerShellPath,
            new[] { "-NoLogo", "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-Command", script },
            timeoutMs: 15_000,
            cancellationToken: cancellationToken).ConfigureAwait(false);

        if (query.Success && !string.IsNullOrWhiteSpace(query.StandardOutput))
        {
            try
            {
                using var document = JsonDocument.Parse(query.StandardOutput.Trim());
                var root = document.RootElement;

                DateTime? lastRun = null;
                if (root.TryGetProperty("LastRunTime", out var lastRunElement) &&
                    lastRunElement.ValueKind == JsonValueKind.String)
                {
                    var raw = lastRunElement.GetString();
                    if (DateTime.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var parsed))
                    {
                        lastRun = parsed;
                    }
                }

                long? lastResult = null;
                if (root.TryGetProperty("LastTaskResult", out var resultElement) &&
                    resultElement.ValueKind == JsonValueKind.Number &&
                    resultElement.TryGetInt64(out var parsedResult))
                {
                    lastResult = parsedResult;
                }

                var enabled = root.TryGetProperty("Enabled", out var enabledElement) && enabledElement.GetBoolean();
                var state = root.TryGetProperty("State", out var stateElement) ? stateElement.GetString() ?? "Unknown" : "Unknown";
                return new TaskStatusInfo(true, enabled, state, lastRun, lastResult);
            }
            catch (Exception ex)
            {
                AppLog.Write($"解析计划任务状态失败：{ex.Message}", "WARN");
            }
        }

        return new TaskStatusInfo(true, true, "未知", null, null);
    }

    public static void OpenTaskScheduler()
    {
        try
        {
            Process.Start(new ProcessStartInfo("taskschd.msc") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            AppLog.Write($"打开任务计划程序失败：{ex.Message}", "WARN");
        }
    }

    public static void OpenLogLocation()
    {
        try
        {
            if (File.Exists(AppPaths.LogFile))
            {
                Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{AppPaths.LogFile}\"") { UseShellExecute = true });
            }
            else
            {
                Directory.CreateDirectory(AppPaths.InstallDirectory);
                Process.Start(new ProcessStartInfo("explorer.exe", $"\"{AppPaths.InstallDirectory}\"") { UseShellExecute = true });
            }
        }
        catch (Exception ex)
        {
            AppLog.Write($"打开日志位置失败：{ex.Message}", "WARN");
        }
    }

    private static string BuildTaskXml(string exePath, string userSid)
    {
        var escapedExe = SecurityElement.Escape(exePath) ?? exePath;
        var escapedSubscription = SecurityElement.Escape(EventQuery) ?? EventQuery;
        var escapedSid = SecurityElement.Escape(userSid) ?? userSid;
        var escapedDescription = SecurityElement.Escape(Constants.TaskDescription) ?? Constants.TaskDescription;

        var sb = new StringBuilder();
        sb.AppendLine("<?xml version=\"1.0\" encoding=\"UTF-16\"?>");
        sb.AppendLine("<Task version=\"1.4\" xmlns=\"http://schemas.microsoft.com/windows/2004/02/mit/task\">");
        sb.AppendLine("  <RegistrationInfo>");
        sb.AppendLine("    <Description>" + escapedDescription + "</Description>");
        sb.AppendLine("    <URI>" + Constants.TaskFullName + "</URI>");
        sb.AppendLine("  </RegistrationInfo>");
        sb.AppendLine("  <Triggers>");
        sb.AppendLine("    <EventTrigger>");
        sb.AppendLine("      <Enabled>true</Enabled>");
        sb.AppendLine("      <Subscription>" + escapedSubscription + "</Subscription>");
        sb.AppendLine("      <Delay>PT2S</Delay>");
        sb.AppendLine("    </EventTrigger>");
        sb.AppendLine("  </Triggers>");
        sb.AppendLine("  <Principals>");
        sb.AppendLine("    <Principal id=\"Author\">");
        sb.AppendLine("      <UserId>" + escapedSid + "</UserId>");
        sb.AppendLine("      <LogonType>InteractiveToken</LogonType>");
        sb.AppendLine("      <RunLevel>LeastPrivilege</RunLevel>");
        sb.AppendLine("    </Principal>");
        sb.AppendLine("  </Principals>");
        sb.AppendLine("  <Settings>");
        sb.AppendLine("    <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>");
        sb.AppendLine("    <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>");
        sb.AppendLine("    <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>");
        sb.AppendLine("    <AllowHardTerminate>true</AllowHardTerminate>");
        sb.AppendLine("    <StartWhenAvailable>false</StartWhenAvailable>");
        sb.AppendLine("    <RunOnlyIfNetworkAvailable>false</RunOnlyIfNetworkAvailable>");
        sb.AppendLine("    <IdleSettings>");
        sb.AppendLine("      <StopOnIdleEnd>false</StopOnIdleEnd>");
        sb.AppendLine("      <RestartOnIdle>false</RestartOnIdle>");
        sb.AppendLine("    </IdleSettings>");
        sb.AppendLine("    <AllowStartOnDemand>true</AllowStartOnDemand>");
        sb.AppendLine("    <Enabled>true</Enabled>");
        sb.AppendLine("    <Hidden>false</Hidden>");
        sb.AppendLine("    <RunOnlyIfIdle>false</RunOnlyIfIdle>");
        sb.AppendLine("    <WakeToRun>false</WakeToRun>");
        sb.AppendLine("    <ExecutionTimeLimit>PT2M</ExecutionTimeLimit>");
        sb.AppendLine("    <Priority>7</Priority>");
        sb.AppendLine("  </Settings>");
        sb.AppendLine("  <Actions Context=\"Author\">");
        sb.AppendLine("    <Exec>");
        sb.AppendLine("      <Command>" + escapedExe + "</Command>");
        sb.AppendLine("      <Arguments>--resume</Arguments>");
        sb.AppendLine("    </Exec>");
        sb.AppendLine("  </Actions>");
        sb.AppendLine("</Task>");
        return sb.ToString();
    }
}


using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace TaskbarProWakeRestart;

internal static class RestartService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        PropertyNameCaseInsensitive = true
    };

    public static async Task<RestartResult> RestartAsync(bool testMode, CancellationToken cancellationToken = default)
    {
        if (!testMode && TryGetRecentSuccess(out var recentTime))
        {
            var age = DateTimeOffset.UtcNow - recentTime;
            var skipped = new RestartResult(
                true,
                $"距离上次成功重启仅 {Math.Max(0, age.TotalSeconds):0.0} 秒，忽略本次重复的唤醒事件。",
                Array.Empty<int>(),
                null,
                DateTimeOffset.Now,
                Skipped: true);

            AppLog.Write(skipped.Message);
            return skipped;
        }

        AppLog.Write(testMode ? "开始手动测试重启 Taskbar Transparent Pro。" : "收到睡眠/休眠恢复事件，开始重启 Taskbar Transparent Pro。");

        try
        {
            if (!testMode)
            {
                // 给 Explorer 和任务栏一点恢复时间。
                await Task.Delay(1_200, cancellationToken).ConfigureAwait(false);
            }

            var oldPids = await StopExistingProcessesAsync(cancellationToken).ConfigureAwait(false);
            if (oldPids is null)
            {
                return SaveFailure("无法结束旧的 TaskbarPro 进程，已取消启动新进程以避免重复实例。", Array.Empty<int>());
            }

            await Task.Delay(testMode ? 350 : 700, cancellationToken).ConfigureAwait(false);

            int? newPid = null;
            Exception? lastLaunchError = null;

            for (var attempt = 1; attempt <= 3 && newPid is null; attempt++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    AppLog.Write($"正在通过应用入口启动 Taskbar Transparent Pro（第 {attempt} 次）。");
                    var psi = new ProcessStartInfo
                    {
                        FileName = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"),
                        Arguments = "shell:AppsFolder\\" + Constants.AppUserModelId,
                        UseShellExecute = true,
                        WindowStyle = ProcessWindowStyle.Normal
                    };

                    using var launcher = Process.Start(psi);
                }
                catch (Exception ex)
                {
                    lastLaunchError = ex;
                    AppLog.Write($"启动命令发送失败：{ex.Message}", "WARN");
                }

                for (var tick = 0; tick < 30 && newPid is null; tick++)
                {
                    await Task.Delay(500, cancellationToken).ConfigureAwait(false);
                    var launched = GetTaskbarProcesses();
                    if (launched.Count == 0)
                    {
                        continue;
                    }

                    var candidate = launched[0];
                    try
                    {
                        // 通过应用入口启动时，程序会顺带显示设置窗口。这里立即关闭它，
                        // 只保留托盘进程，避免每次休眠唤醒都弹窗。
                        var closedWindows = await CloseStartupWindowsAsync(candidate, cancellationToken).ConfigureAwait(false);
                        if (!candidate.HasExited)
                        {
                            newPid = candidate.Id;
                            AppLog.Write(closedWindows > 0
                                ? $"新进程已启动（PID {newPid}），并已自动关闭启动时弹出的设置窗口。"
                                : $"新进程已启动（PID {newPid}）。");
                        }
                    }
                    catch
                    {
                        // 进程可能已经退出，继续下一轮。
                    }
                    finally
                    {
                        foreach (var process in launched)
                        {
                            process.Dispose();
                        }
                    }
                }

                if (newPid is null)
                {
                    await Task.Delay(1_000, cancellationToken).ConfigureAwait(false);
                }
            }

            if (newPid is null)
            {
                var detail = lastLaunchError is null ? "应用入口没有产生 TaskbarPro 进程。" : $"应用入口报错：{lastLaunchError.Message}";
                return SaveFailure($"未能重新启动 Taskbar Transparent Pro。{detail}", oldPids);
            }

            var success = new RestartResult(
                true,
                $"已重启 Taskbar Transparent Pro，新进程 PID 为 {newPid}。",
                oldPids,
                newPid,
                DateTimeOffset.Now);

            AppLog.Write($"[成功] {success.Message} 旧进程：{(oldPids.Length == 0 ? "无" : string.Join(", ", oldPids))}", "SUCCESS");
            SaveLastSuccess(success.Time);
            SaveLastResult(success);
            return success;
        }
        catch (OperationCanceledException)
        {
            return SaveFailure("重启操作已取消或超时。", Array.Empty<int>());
        }
        catch (Exception ex)
        {
            AppLog.Write($"重启时发生异常：{ex}", "ERROR");
            return SaveFailure($"重启失败：{ex.Message}", Array.Empty<int>());
        }
    }

    private static async Task<int> CloseStartupWindowsAsync(Process process, CancellationToken cancellationToken)
    {
        var closedAny = 0;

        // 轮询约 7 秒，等 XAML 设置窗口出现后立即发送 WM_CLOSE。
        for (var i = 0; i < 70; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                if (process.HasExited)
                {
                    return closedAny;
                }
            }
            catch
            {
                return closedAny;
            }

            var closed = CloseVisibleWindows(process.Id);
            if (closed > 0)
            {
                closedAny += closed;
                await Task.Delay(350, cancellationToken).ConfigureAwait(false);
                // 再补一次，防止一次出现多个可见窗口。
                closedAny += CloseVisibleWindows(process.Id);
                await Task.Delay(600, cancellationToken).ConfigureAwait(false);
                return closedAny;
            }

            await Task.Delay(100, cancellationToken).ConfigureAwait(false);
        }

        return closedAny;
    }

    private static int CloseVisibleWindows(int processId)
    {
        var count = 0;
        EnumWindows((hWnd, _) =>
        {
            GetWindowThreadProcessId(hWnd, out var ownerPid);
            if (ownerPid == (uint)processId && IsWindowVisible(hWnd))
            {
                if (PostMessage(hWnd, WmClose, IntPtr.Zero, IntPtr.Zero))
                {
                    count++;
                }
            }

            return true;
        }, IntPtr.Zero);

        return count;
    }

    private const uint WmClose = 0x0010;

    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);
    private static async Task<int[]?> StopExistingProcessesAsync(CancellationToken cancellationToken)
    {
        var existing = GetTaskbarProcesses();
        if (existing.Count == 0)
        {
            AppLog.Write("当前没有正在运行的 TaskbarPro 进程，将直接启动它。");
            return Array.Empty<int>();
        }

        var pids = existing.Select(p => p.Id).ToArray();
        AppLog.Write($"发现 TaskbarPro 进程：{string.Join(", ", pids)}，正在结束旧进程。");

        foreach (var process in existing)
        {
            try
            {
                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                }
            }
            catch (Exception ex)
            {
                AppLog.Write($"结束进程 {process.Id} 失败：{ex.Message}", "WARN");
            }
            finally
            {
                process.Dispose();
            }
        }

        for (var i = 0; i < 20; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await Task.Delay(250, cancellationToken).ConfigureAwait(false);
            var remaining = GetTaskbarProcesses();
            if (remaining.Count == 0)
            {
                return pids;
            }

            foreach (var process in remaining)
            {
                process.Dispose();
            }
        }

        AppLog.Write("旧 TaskbarPro 进程在 5 秒内没有退出。", "ERROR");
        return null;
    }

    private static List<Process> GetTaskbarProcesses()
    {
        var result = new List<Process>();
        var currentSession = Process.GetCurrentProcess().SessionId;
        foreach (var process in Process.GetProcessesByName(Constants.AppProcessName))
        {
            try
            {
                if (process.SessionId == currentSession)
                {
                    result.Add(process);
                    continue;
                }
            }
            catch
            {
                // 无法读取会话信息时忽略该进程。
            }

            process.Dispose();
        }

        return result;
    }

    private static RestartResult SaveFailure(string message, int[] oldPids)
    {
        AppLog.Write($"[失败] {message}", "ERROR");
        var result = new RestartResult(false, message, oldPids, null, DateTimeOffset.Now);
        SaveLastResult(result);
        return result;
    }

    private static void SaveLastSuccess(DateTimeOffset time)
    {
        Directory.CreateDirectory(AppPaths.InstallDirectory);
        File.WriteAllText(AppPaths.LastSuccessFile, time.UtcTicks.ToString());
    }

    private static bool TryGetRecentSuccess(out DateTimeOffset time)
    {
        time = default;
        try
        {
            if (!File.Exists(AppPaths.LastSuccessFile))
            {
                return false;
            }

            var text = File.ReadAllText(AppPaths.LastSuccessFile).Trim();
            if (!long.TryParse(text, out var ticks))
            {
                return false;
            }

            time = new DateTimeOffset(ticks, TimeSpan.Zero);
            var age = DateTimeOffset.UtcNow - time;
            return age >= TimeSpan.Zero && age < TimeSpan.FromSeconds(Constants.DuplicateCooldownSeconds);
        }
        catch
        {
            return false;
        }
    }

    public static void SaveLastResult(RestartResult result)
    {
        try
        {
            Directory.CreateDirectory(AppPaths.InstallDirectory);
            File.WriteAllText(AppPaths.StateFile, JsonSerializer.Serialize(result, JsonOptions));
        }
        catch (Exception ex)
        {
            AppLog.Write($"保存最近结果失败：{ex.Message}", "WARN");
        }
    }

    public static RestartResult? GetLastResult()
    {
        try
        {
            if (!File.Exists(AppPaths.StateFile))
            {
                return null;
            }

            return JsonSerializer.Deserialize<RestartResult>(File.ReadAllText(AppPaths.StateFile), JsonOptions);
        }
        catch
        {
            return null;
        }
    }

    public static Process? GetRunningTaskbarProcess()
    {
        var processes = GetTaskbarProcesses();
        if (processes.Count == 0)
        {
            return null;
        }

        var first = processes[0];
        processes.RemoveAt(0);
        foreach (var other in processes)
        {
            other.Dispose();
        }

        return first;
    }
}




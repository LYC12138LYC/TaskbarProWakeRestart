using System.Text;

namespace TaskbarProWakeRestart;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

        if (args.Any(a => a.Equals("--resume", StringComparison.OrdinalIgnoreCase)))
        {
            return RunResumeAsync().GetAwaiter().GetResult();
        }

        if (args.Any(a => a.Equals("--install-task", StringComparison.OrdinalIgnoreCase)))
        {
            return RunInstallTaskAsync().GetAwaiter().GetResult();
        }

        ApplicationConfiguration.Initialize();
        Application.Run(new SettingsForm());
        return 0;
    }

    private static async Task<int> RunResumeAsync()
    {
        using var mutex = new Mutex(initiallyOwned: true, @"Local\TaskbarProWakeRestartAgent", out var createdNew);
        if (!createdNew)
        {
            AppLog.Write("已有重启任务正在执行，忽略本次重复唤醒。");
            return 0;
        }

        try
        {
            var result = await RestartService.RestartAsync(testMode: false).ConfigureAwait(false);
            return result.Success ? 0 : 1;
        }
        catch (Exception ex)
        {
            AppLog.Write($"重启代理发生未处理异常：{ex}", "ERROR");
            return 1;
        }
    }

    private static async Task<int> RunInstallTaskAsync()
    {
        try
        {
            var result = await TaskSchedulerService.InstallOrRepairAsync(enabled: true).ConfigureAwait(false);
            return result.Success ? 0 : 1;
        }
        catch (Exception ex)
        {
            AppLog.Write($"安装计划任务发生未处理异常：{ex}", "ERROR");
            return 1;
        }
    }
}

namespace TaskbarProWakeRestart;

internal static class AppPaths
{
    public static string InstallDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TaskbarProWakeRestart");

    public static string LogFile => Path.Combine(InstallDirectory, "restart.log");
    public static string StateFile => Path.Combine(InstallDirectory, "last-result.json");
    public static string LastSuccessFile => Path.Combine(InstallDirectory, "last-success.txt");
    public static string ExecutablePath => Path.Combine(InstallDirectory, "TaskbarProWakeRestart.exe");
}

namespace TaskbarProWakeRestart;

internal sealed record RestartResult(
    bool Success,
    string Message,
    int[] OldPids,
    int? NewPid,
    DateTimeOffset Time,
    bool Skipped = false);

internal sealed record TaskStatusInfo(
    bool Exists,
    bool Enabled,
    string State,
    DateTime? LastRunTime,
    long? LastTaskResult);

internal sealed record CommandResult(int ExitCode, string StandardOutput, string StandardError)
{
    public bool Success => ExitCode == 0;
}

using System.Drawing;
using System.Windows.Forms;

namespace TaskbarProWakeRestart;

internal sealed class SettingsForm : Form
{
    private static readonly Color Ink = Color.FromArgb(31, 41, 55);
    private static readonly Color Muted = Color.FromArgb(100, 116, 139);
    private static readonly Color Accent = Color.FromArgb(37, 99, 235);
    private static readonly Color Success = Color.FromArgb(22, 163, 74);
    private static readonly Color Warning = Color.FromArgb(217, 119, 6);
    private static readonly Color Danger = Color.FromArgb(220, 38, 38);

    private readonly CheckBox _enabledCheckBox;
    private readonly Label _taskStatusLabel;
    private readonly Label _taskLastRunLabel;
    private readonly Label _restartStatusLabel;
    private readonly Label _appStatusLabel;
    private readonly Label _feedbackLabel;
    private readonly Button _saveButton;
    private readonly Button _testButton;
    private readonly Button _taskButton;
    private readonly Button _logButton;
    private readonly Button _closeButton;

    private bool _loading;
    private bool _busy;
    private bool _taskExists;
    private bool _currentTaskEnabled;

    public SettingsForm()
    {
        Text = "Taskbar Transparent Pro - 休眠唤醒重启设置";
        ClientSize = new Size(640, 438);
        MinimumSize = new Size(656, 477);
        MaximumSize = new Size(656, 477);
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        MinimizeBox = true;
        ShowIcon = true;
        BackColor = Color.FromArgb(248, 250, 252);
        Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Regular, GraphicsUnit.Point);

        var header = new Panel
        {
            Dock = DockStyle.Top,
            Height = 88,
            BackColor = Color.FromArgb(23, 27, 36)
        };

        var titleLabel = new Label
        {
            AutoSize = true,
            Location = new Point(24, 15),
            Font = new Font("Microsoft YaHei UI", 16F, FontStyle.Bold, GraphicsUnit.Point),
            ForeColor = Color.White,
            Text = "休眠唤醒后自动重启"
        };

        var subtitleLabel = new Label
        {
            AutoSize = true,
            Location = new Point(26, 55),
            Font = new Font("Microsoft YaHei UI", 9.5F, FontStyle.Regular, GraphicsUnit.Point),
            ForeColor = Color.FromArgb(184, 192, 204),
            Text = "Taskbar Transparent Pro · Windows 计划任务设置"
        };

        header.Controls.Add(titleLabel);
        header.Controls.Add(subtitleLabel);
        Controls.Add(header);

        _enabledCheckBox = new CheckBox
        {
            AutoSize = false,
            Location = new Point(28, 108),
            Size = new Size(584, 30),
            Font = new Font("Microsoft YaHei UI", 10.5F, FontStyle.Bold, GraphicsUnit.Point),
            ForeColor = Ink,
            Text = "睡眠或休眠唤醒后自动重启 Taskbar Transparent Pro",
            UseVisualStyleBackColor = true
        };
        _enabledCheckBox.CheckedChanged += (_, _) => UpdateSaveButtonState();
        Controls.Add(_enabledCheckBox);

        var hintLabel = new Label
        {
            Location = new Point(30, 141),
            Size = new Size(580, 42),
            ForeColor = Color.FromArgb(71, 85, 105),
            Text = "启用后，Windows 从睡眠或休眠恢复约 2 秒后，计划任务会结束旧的 TaskbarPro 进程并重新启动它；如果程序当时未运行，也会直接启动。"
        };
        Controls.Add(hintLabel);

        var statusGroup = new GroupBox
        {
            Location = new Point(24, 190),
            Size = new Size(592, 132),
            Text = "运行状态",
            ForeColor = Ink
        };

        _taskStatusLabel = CreateStatusLabel(18, 25);
        _taskStatusLabel.Font = new Font("Microsoft YaHei UI", 9.5F, FontStyle.Bold, GraphicsUnit.Point);
        _taskLastRunLabel = CreateStatusLabel(18, 50);
        _restartStatusLabel = CreateStatusLabel(18, 75);
        _appStatusLabel = CreateStatusLabel(18, 100);

        statusGroup.Controls.Add(_taskStatusLabel);
        statusGroup.Controls.Add(_taskLastRunLabel);
        statusGroup.Controls.Add(_restartStatusLabel);
        statusGroup.Controls.Add(_appStatusLabel);
        Controls.Add(statusGroup);

        _feedbackLabel = new Label
        {
            AutoEllipsis = true,
            Location = new Point(28, 329),
            Size = new Size(584, 22),
            ForeColor = Accent,
            Text = string.Empty
        };
        Controls.Add(_feedbackLabel);

        _saveButton = CreateButton("保存设置", 24, 360, 122);
        _saveButton.BackColor = Accent;
        _saveButton.ForeColor = Color.White;
        _saveButton.FlatAppearance.BorderColor = Accent;
        _testButton = CreateButton("立即测试重启", 156, 360, 120);
        _taskButton = CreateButton("打开任务计划程序", 286, 360, 152);
        _logButton = CreateButton("查看日志", 448, 360, 82);
        _closeButton = CreateButton("关闭", 540, 360, 76);

        Controls.Add(_saveButton);
        Controls.Add(_testButton);
        Controls.Add(_taskButton);
        Controls.Add(_logButton);
        Controls.Add(_closeButton);

        _saveButton.Click += async (_, _) => await SaveSettingsAsync();
        _testButton.Click += async (_, _) => await TestRestartAsync();
        _taskButton.Click += (_, _) => TaskSchedulerService.OpenTaskScheduler();
        _logButton.Click += (_, _) => TaskSchedulerService.OpenLogLocation();
        _closeButton.Click += (_, _) => Close();

        Load += async (_, _) => await RefreshStatusAsync();
        FormClosing += (_, e) =>
        {
            if (_busy)
            {
                e.Cancel = true;
            }
        };
    }

    private static Label CreateStatusLabel(int x, int y)
    {
        return new Label
        {
            AutoEllipsis = true,
            Location = new Point(x, y),
            Size = new Size(554, 22),
            ForeColor = Ink,
            Text = "读取中..."
        };
    }

    private static Button CreateButton(string text, int x, int y, int width)
    {
        var button = new Button
        {
            Location = new Point(x, y),
            Size = new Size(width, 38),
            Text = text,
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.White,
            ForeColor = Ink,
            Cursor = Cursors.Hand
        };
        button.FlatAppearance.BorderColor = Color.FromArgb(203, 213, 225);
        button.FlatAppearance.BorderSize = 1;
        return button;
    }

    private async Task RefreshStatusAsync(string? feedback = null)
    {
        _loading = true;
        try
        {
            var status = await TaskSchedulerService.GetStatusAsync();
            _taskExists = status.Exists;
            _currentTaskEnabled = status.Enabled;
            _enabledCheckBox.Checked = status.Exists && status.Enabled;

            if (!status.Exists)
            {
                _taskStatusLabel.Text = "计划任务：未安装（点击“保存设置”可自动创建）";
                _taskStatusLabel.ForeColor = Warning;
                _taskLastRunLabel.Text = "计划任务上次运行：无";
            }
            else
            {
                _taskStatusLabel.Text = status.Enabled ? "计划任务：已启用" : "计划任务：已停用";
                _taskStatusLabel.ForeColor = status.Enabled ? Success : Warning;

                _taskLastRunLabel.Text = status.LastRunTime.HasValue
                    ? $"计划任务上次运行：{status.LastRunTime:yyyy-MM-dd HH:mm:ss} · {FormatTaskResult(status.LastTaskResult)}"
                    : "计划任务上次运行：尚未触发";
            }

            var lastResult = RestartService.GetLastResult();
            if (lastResult is null)
            {
                _restartStatusLabel.Text = "最近一次重启：尚未执行";
            }
            else
            {
                var state = lastResult.Skipped ? "已跳过" : (lastResult.Success ? "成功" : "失败");
                _restartStatusLabel.Text = $"最近一次重启：{lastResult.Time:yyyy-MM-dd HH:mm:ss} · {state} · {lastResult.Message}";
            }

            using var process = RestartService.GetRunningTaskbarProcess();
            _appStatusLabel.Text = process is null
                ? "Taskbar Transparent Pro：当前未运行"
                : $"Taskbar Transparent Pro：运行中（PID {process.Id}）";

            if (feedback is not null)
            {
                _feedbackLabel.Text = feedback;
            }
        }
        catch (Exception ex)
        {
            _taskStatusLabel.Text = "读取计划任务状态失败";
            _taskStatusLabel.ForeColor = Danger;
            _taskLastRunLabel.Text = ex.Message;
            AppLog.Write($"刷新设置界面失败：{ex}", "ERROR");
        }
        finally
        {
            _loading = false;
            UpdateSaveButtonState();
        }
    }

    private async Task SaveSettingsAsync()
    {
        SetBusy(true, "正在保存设置...");
        try
        {
            var desiredEnabled = _enabledCheckBox.Checked;
            var currentStatus = await TaskSchedulerService.GetStatusAsync();
            CommandResult result;

            if (!currentStatus.Exists)
            {
                result = await TaskSchedulerService.InstallOrRepairAsync(desiredEnabled);
            }
            else
            {
                result = await TaskSchedulerService.SetEnabledAsync(desiredEnabled);
            }

            if (!result.Success)
            {
                var details = string.IsNullOrWhiteSpace(result.StandardError) ? result.StandardOutput : result.StandardError;
                _feedbackLabel.Text = "保存失败，请查看日志或尝试以管理员身份运行。";
                MessageBox.Show(
                    this,
                    $"保存计划任务设置失败（退出码 {result.ExitCode}）。{Environment.NewLine}{details.Trim()}",
                    "保存失败",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
                return;
            }

            var feedback = desiredEnabled
                ? "已启用：睡眠或休眠唤醒后会自动重启 Taskbar Transparent Pro。"
                : "已停用：唤醒后不会再自动重启 Taskbar Transparent Pro。";

            SetBusy(false);
            await RefreshStatusAsync(feedback);
        }
        catch (Exception ex)
        {
            AppLog.Write($"保存设置时发生异常：{ex}", "ERROR");
            _feedbackLabel.Text = "保存设置时发生异常。";
            MessageBox.Show(this, ex.Message, "保存失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            if (_busy)
            {
                SetBusy(false);
            }
        }
    }

    private async Task TestRestartAsync()
    {
        SetBusy(true, "正在重启 Taskbar Transparent Pro，请稍候...");
        try
        {
            var result = await RestartService.RestartAsync(testMode: true);
            SetBusy(false);
            await RefreshStatusAsync(result.Success ? "测试成功：Taskbar Transparent Pro 已重启。" : "测试失败，详情已写入日志。");

            if (result.Success)
            {
                var oldText = result.OldPids.Length == 0 ? "之前未运行" : $"旧 PID {string.Join(", ", result.OldPids)}";
                MessageBox.Show(
                    this,
                    $"Taskbar Transparent Pro 已成功重启。{Environment.NewLine}{oldText}，新 PID {result.NewPid}。",
                    "测试成功",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
            }
            else
            {
                MessageBox.Show(this, result.Message, "测试失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
        catch (Exception ex)
        {
            AppLog.Write($"测试重启时发生异常：{ex}", "ERROR");
            MessageBox.Show(this, ex.Message, "测试失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            if (_busy)
            {
                SetBusy(false);
            }
        }
    }

    private void SetBusy(bool busy, string? feedback = null)
    {
        _busy = busy;
        _enabledCheckBox.Enabled = !busy;
        _saveButton.Enabled = !busy;
        _testButton.Enabled = !busy;
        _taskButton.Enabled = !busy;
        _logButton.Enabled = !busy;
        _closeButton.Enabled = !busy;
        Cursor = busy ? Cursors.WaitCursor : Cursors.Default;

        if (feedback is not null)
        {
            _feedbackLabel.Text = feedback;
        }

        if (!busy)
        {
            UpdateSaveButtonState();
        }
    }

    private void UpdateSaveButtonState()
    {
        if (_loading || _busy)
        {
            return;
        }

        _saveButton.Enabled = !_taskExists || _enabledCheckBox.Checked != _currentTaskEnabled;
    }

    private static string FormatTaskResult(long? result)
    {
        if (!result.HasValue)
        {
            return "结果未知";
        }

        return result.Value switch
        {
            0 => "成功",
            267009 => "正在运行",
            267011 => "尚未运行",
            _ => $"失败（0x{unchecked((uint)result.Value):X8}）"
        };
    }
}

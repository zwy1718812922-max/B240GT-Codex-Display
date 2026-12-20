using System.Diagnostics;

namespace B240GTControl;

internal sealed partial class DashboardControlForm
{
    private readonly ModernComboBox _frameRate = new() { Name = "FrameRateMode" };
    private readonly Label _fpsStatus = new();

    private Control BuildFrameSection()
    {
        var panel = NewSection(InspectorContentWidth, 123);
        panel.Controls.Add(MakeLabel("水冷屏帧率", 13F, FontStyle.Bold, 0, 0, 142, 30));
        _fpsStatus.SetBounds(140, 1, 250, 28);
        _fpsStatus.ForeColor = Cyan;
        _fpsStatus.TextAlign = ContentAlignment.MiddleRight;
        panel.Controls.Add(_fpsStatus);
        ConfigurePetCombo(_frameRate, 0, 38, InspectorControlWidth, 34);
        _frameRate.Items.AddRange(["智能调节", "节能 · 3 FPS", "动画增强 · 最高 20 FPS", "静态 · 仅变化和保活"]);
        var hint = MakeLabel("", 8.5F, FontStyle.Regular, 0, 79, InspectorControlWidth, 40);
        hint.ForeColor = MutedText;
        _frameRate.SelectedIndexChanged += (_, _) =>
        {
            var mode = (FrameRateMode)_frameRate.Items.IndexOf(_frameRate.SelectedItem!);
            hint.Text = mode switch
            {
                FrameRateMode.Efficient => "降低动画刷新频率，任务和额度仍按原频率读取。",
                FrameRateMode.Enhanced => "动画以 20 FPS 为目标。实际速度受渲染和 USB 传输影响。",
                FrameRateMode.Static => "暂停动画。画面变化时发送新帧，定期保活。",
                _ => "待机 3 FPS，普通状态 8 FPS，任务执行时 12–15 FPS。"
            };
            if (!_updatingControls && mode != _currentSettings.FrameRate && Enum.IsDefined(mode))
                SaveSettings(_currentSettings with { FrameRate = mode }, "已保存水冷屏帧率");
        };
        panel.Controls.Add(_frameRate);
        panel.Controls.Add(hint);
        return panel;
    }

    private async Task CheckForUpdatesAsync(RoundedButton button)
    {
        button.Enabled = false;
        button.Text = "正在检查…";
        try
        {
            var latest = await GitHubRelease.LatestAsync();
            if (_closing) return;
            if (latest <= Version.Parse(AppPaths.Version))
            {
                SetToast($"当前 v{AppPaths.Version} 已是最新版本", Green);
                return;
            }
            if (MessageBox.Show(this, $"发现 v{latest}，是否打开 GitHub 发布页下载安装包？",
                "检查更新", MessageBoxButtons.YesNo, MessageBoxIcon.Information) == DialogResult.Yes)
                Process.Start(new ProcessStartInfo(GitHubRelease.Page) { UseShellExecute = true });
        }
        catch (Exception error)
        {
            if (_closing) return;
            AppLog.Write(error, "check release");
            SetToast("暂时无法检查更新，请稍后再试", Red);
        }
        finally
        {
            if (!_closing) { button.Text = "检查更新"; button.Enabled = true; }
        }
    }
}

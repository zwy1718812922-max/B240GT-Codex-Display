using System.Reflection;
using B240GTControl;

internal static class ThemePreviewUiChecks
{
    public static void Run()
    {
        Exception? failure = null; var checks = 0;
        var thread = new Thread(() =>
        {
            try
            {
                Application.EnableVisualStyles();
                using var form = new ThemeAnimationPreviewForm(liveByDefault: false);
                form.StartPosition = FormStartPosition.Manual; form.Location = new Point(-20000, -20000);
                form.ShowInTaskbar = false; form.Show(); Application.DoEvents();
                const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
                T Field<T>(string name) => (T)typeof(ThemeAnimationPreviewForm).GetField(name, flags)!.GetValue(form)!;
                Field<System.Windows.Forms.Timer>("_timer").Stop();
                void Check(bool value, string name) { if (!value) throw new Exception(name); checks++; }
                var panel = form.Controls.OfType<FlowLayoutPanel>().Single();
                var buttons = panel.Controls.OfType<Button>().ToArray();
                buttons.Single(b => b.Text == "暂停动画").PerformClick();
                Check(Field<bool>("_paused"), "Pause stops the preview clock");
                buttons.Single(b => b.Text == "继续动画").PerformClick();
                Check(!Field<bool>("_paused"), "Resume restores the preview clock");
                buttons.Single(b => b.Text == "跳到运行 24 小时后").PerformClick();
                Check(Field<double>("_seconds") == 86400, "Jump renders the long-running state");
                buttons.Single(b => b.Text == "从头播放").PerformClick();
                Check(Field<double>("_seconds") == 0, "Reset restores time zero");
                var speed = Field<NumericUpDown>("_speed"); speed.Value = 2;
                Check(speed.Value == 2 && speed.Minimum == .5m, "Speed selector supports 0.5x to 2x");
                Check(speed.ForeColor.GetBrightness() < .25 && speed.BackColor.GetBrightness() > .8, "Speed text is readable");
                Check(buttons.All(b => b.ForeColor.GetBrightness() > .8 && b.BackColor.GetBrightness() < .3), "Buttons have visible light labels");
                var quota = Field<NumericUpDown>("_quota");
                Field<CheckBox>("_liveToggle").Checked = true;
                Check(!quota.Enabled, "Live data mode disables the demo quota control");
                Field<CheckBox>("_liveToggle").Checked = false;
                Check(quota.Enabled, "Demo mode restores the quota control");
                foreach (var value in new[] { 0, 100 })
                {
                    quota.Value = value;
                    typeof(ThemeAnimationPreviewForm).GetMethod("DrawFrame", flags)!.Invoke(form, null);
                    Check(Field<PictureBox>("_picture").Image is { Width: 480, Height: 480 }, $"Quota {value}% renders in the real window");
                }
                form.Close();
                using var gold = new ThemeAnimationPreviewForm(liveByDefault: false, theme: DashboardTheme.CelestialGold);
                gold.StartPosition = FormStartPosition.Manual; gold.Location = new Point(-20000, -20000);
                gold.ShowInTaskbar = false; gold.Show(); Application.DoEvents();
                T GoldField<T>(string name) => (T)typeof(ThemeAnimationPreviewForm).GetField(name, flags)!.GetValue(gold)!;
                GoldField<System.Windows.Forms.Timer>("_timer").Stop();
                var goldButtons = gold.Controls.OfType<FlowLayoutPanel>().Single().Controls.OfType<Button>();
                goldButtons.Single(b => b.Text == "预演思考 90 秒").PerformClick();
                Check(GoldField<DashboardRenderer>("_renderer").CelestialRotationSpeed > 3.9, "Celestial demo previews long-work acceleration");
                goldButtons.Single(b => b.Text == "从头播放").PerformClick();
                Check(GoldField<DashboardRenderer>("_renderer").CelestialRotationSpeed == 1, "Celestial replay resets its demo acceleration");
                gold.Close();
            }
            catch (Exception e) { failure = e; }
        });
        thread.SetApartmentState(ApartmentState.STA); thread.Start(); thread.Join();
        if (failure is not null) throw failure;
        Console.WriteLine($"PASS: {checks} native preview UI checks");
    }
}

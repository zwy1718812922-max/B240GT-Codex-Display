using System.Diagnostics;
using System.Reflection;
using B240GTControl;

internal static class CalibrationUiChecks
{
    public static void Run(string outputDirectory)
    {
        Directory.CreateDirectory(outputDirectory);
        var dataDirectory = AppPaths.DataFolder;
        Exception? failure = null;
        var count = 0;
        var thread = new Thread(() =>
        {
            try
            {
                Application.SetHighDpiMode(HighDpiMode.DpiUnaware);
                Application.EnableVisualStyles();
                var settings = new DashboardSettingsStore();
                settings.Save(new DashboardSettings(Theme: DashboardTheme.AzureMountains, PetAvatarId: "dewey", FollowCodexPet: false));
                using var form = new DashboardControlForm();
                form.StartPosition = FormStartPosition.Manual;
                form.Location = new Point(-20000, -20000);
                form.ShowInTaskbar = false;
                var type = form.GetType();
                const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
                T Field<T>(string name) => (T)type.GetField(name, flags)!.GetValue(form)!;
                void Set(string name, object value) => type.GetField(name, flags)!.SetValue(form, value);
                void Call(string name, params object?[] args) => type.GetMethod(name, flags)!.Invoke(form, args);
                void Switch(string name) => Call("SwitchWorkspacePage", Enum.Parse(type.GetNestedType("WorkspacePage", BindingFlags.NonPublic)!, name));
                void Check(bool condition, string name) { if (!condition) throw new Exception(name); count++; }
                void Pump()
                {
                    Application.DoEvents();
                    Field<System.Windows.Forms.Timer>("_previewTimer").Stop();
                    Field<System.Windows.Forms.Timer>("_healthTimer").Stop();
                    Thread.Sleep(10);
                }
                var snapshot = new CodexSnapshot(0, null, 72, DateTimeOffset.Now.AddDays(3), 186000, 1, CodexTaskState.Running, "", DateTimeOffset.Now,
                    PetActivity: PetActivityScene.Working, HasWeeklyQuota: true, RoundTokens: 12800, ChatTokenCount: 186000, OutputTokensPerSecond: 42, TaskName: "色彩校准预览");
                new CodexSnapshotStore().Save(snapshot);
                Set("_snapshot", snapshot); Set("_metrics", new SystemMetrics(0, 0, 0, 0, 0, TimeSpan.Zero));
                Set("_resolvedPetId", "dewey");
                form.Show();
                Pump();
                Switch("Calibration");
                NumericUpDown Number(string name) => (NumericUpDown)form.Controls.Find(name + "Value", true).Single();
                ModernSlider Slider(string name) => (ModernSlider)form.Controls.Find(name + "Slider", true).Single();
                void Button(string name) => ((Button)form.Controls.Find(name + "Calibration", true).Single()).PerformClick();
                void Shortcut(Keys key, Control? target = null)
                {
                    var handler = typeof(Control).GetMethod("ProcessCmdKey", flags)!;
                    object?[] arguments = [Message.Create((target ?? form).Handle, 0x100, (IntPtr)(int)key, IntPtr.Zero), Keys.Control | key];
                    Check((bool)handler.Invoke(target ?? form, arguments)!, "Calibration shortcut handled");
                }
                void Render()
                {
                    Set("_lastDataRefresh", DateTimeOffset.Now); Set("_lastPreviewRenderAt", DateTimeOffset.MinValue);
                    Call("PreviewTimerTick", null, EventArgs.Empty);
                    var watch = Stopwatch.StartNew();
                    while (Field<bool>("_rendering") && watch.Elapsed < TimeSpan.FromSeconds(10)) Pump();
                    Check(!Field<bool>("_rendering"), "Native render completes");
                }
                void Capture(string name)
                {
                    Render(); form.PerformLayout();
                    using var bitmap = new Bitmap(form.Width, form.Height);
                    form.DrawToBitmap(bitmap, new Rectangle(Point.Empty, form.Size));
                    bitmap.Save(Path.Combine(outputDirectory, name));
                }
                var receiver = new ColorCalibrationPreviewStore();
                Number("Blue").Value = 80;
                Check(Slider("Blue").Value == 80, "Numeric field updates slider");
                Call("PublishColorPreview");
                Check(receiver.Resolve(settings.Load().ColorCalibration, DateTimeOffset.UtcNow).Calibration.Blue == 80, "UI adjustment reaches device preview store");
                Check(settings.Load().ColorCalibration == ColorCalibration.Default, "UI draft remains unsaved");
                Capture("calibration-window-theme.png");
                var pattern = Field<ModernToggle>("_calibrationTestPattern");
                pattern.Checked = true; Call("PublishColorPreview"); Render();
                var preview = Field<PictureBox>("_preview");
                Check(((Bitmap)preview.Image!).GetPixel(5, 5).B == 204, "Corrected test pattern visibly reduces blue");
                Field<ModernToggle>("_calibrationOriginal").Checked = true; Render();
                Check(((Bitmap)preview.Image!).GetPixel(5, 5).B == 255, "Original-view toggle bypasses software correction");
                Check(receiver.Resolve(settings.Load().ColorCalibration, DateTimeOffset.UtcNow).Calibration.Blue == 80, "Original view does not bypass actual device correction");
                Field<ModernToggle>("_calibrationOriginal").Checked = false;
                Capture("calibration-window-test-pattern.png");
                Button("Save");
                Check(settings.Load().ColorCalibration?.Blue == 80, "Save persists parameters");
                Button("Collapse");
                Check(!Field<Panel>("_calibrationBody").Visible && Number("Blue").Value == 80 && pattern.Checked, "Collapse preserves draft, original-view setting and test pattern");
                Shortcut(Keys.Z);
                Check(Number("Blue").Value == 100 && receiver.Resolve(settings.Load().ColorCalibration, DateTimeOffset.UtcNow).Calibration.Blue == 100, "Ctrl+Z while collapsed immediately updates device draft");
                Shortcut(Keys.Y);
                Check(Number("Blue").Value == 80 && settings.Load().ColorCalibration?.Blue == 80, "Ctrl+Y restores draft without modifying saved settings");
                Capture("calibration-window-collapsed.png");
                Button("Collapse");
                Check(Field<Panel>("_calibrationBody").Visible && Number("Blue").Value == 80, "Expand restores controls without resetting values");
                Slider("Red").Value = 120;
                Check(Number("Red").Value == 120, "Slider updates numeric field");
                Shortcut(Keys.Z, Number("Red").Controls.OfType<TextBox>().First());
                Check(Number("Red").Value == 100 && Number("Blue").Value == 80, "Ctrl+Z works while numeric text editor has focus");
                Shortcut(Keys.Y, Number("Red").Controls.OfType<TextBox>().First());
                Check(Number("Red").Value == 120, "Ctrl+Y works through numeric editor routing");
                Button("Cancel");
                Check(Slider("Red").Value == 100 && Slider("Blue").Value == 80 && !pattern.Checked, "Cancel restores saved settings and current theme");
                var dragSlider = Slider("Blue");
                typeof(ModernSlider).GetMethod("OnMouseDown", flags)!.Invoke(dragSlider, [new MouseEventArgs(MouseButtons.Left, 1, 80, 15, 0)]);
                typeof(ModernSlider).GetMethod("OnMouseMove", flags)!.Invoke(dragSlider, [new MouseEventArgs(MouseButtons.Left, 0, 120, 15, 0)]);
                typeof(ModernSlider).GetMethod("OnMouseMove", flags)!.Invoke(dragSlider, [new MouseEventArgs(MouseButtons.Left, 0, 180, 15, 0)]);
                typeof(ModernSlider).GetMethod("OnMouseUp", flags)!.Invoke(dragSlider, [new MouseEventArgs(MouseButtons.Left, 1, 180, 15, 0)]);
                var dragValue = dragSlider.Value;
                Shortcut(Keys.Z);
                Check(dragValue != 80 && dragSlider.Value == 80 && !Field<RoundedButton>("_undoCalibration").Enabled, "Real slider mouse gesture is one undo step");
                Shortcut(Keys.Y);
                Check(dragSlider.Value == dragValue, "Redo restores actual mouse gesture end value");
                Button("Cancel");
                Button("Reset");
                Check(Slider("Blue").Value == 100 && settings.Load().ColorCalibration?.Blue == 80, "Restore default stays a draft until saved");
                Shortcut(Keys.Z);
                Check(Number("Blue").Value == 80, "Restore default can be undone as one operation");
                Number("Green").Value = 90;
                Check(!Field<RoundedButton>("_redoCalibration").Enabled, "New edit after undo disables redo");
                Switch("Themes");
                Check(receiver.Resolve(settings.Load().ColorCalibration, DateTimeOffset.UtcNow) == new ColorOutputOptions(new ColorCalibration(Blue: 80)), "Leaving calibration discards draft and test pattern");
                var referenceOptions = (ColorOutputOptions)type.GetMethod("PreviewColorOptions", flags)!.Invoke(form, null)!;
                Check(referenceOptions.Calibration == ColorCalibration.Default && !referenceOptions.TestPattern, "Theme preview always uses original colors after saving calibration");
                Render();
                using (var expectedRenderer = new DashboardRenderer())
                using (var expected = expectedRenderer.RenderBitmap(snapshot, new SystemMetrics(0, 0, 0, 0, 0, TimeSpan.Zero), DashboardTheme.AzureMountains, 0))
                    Check(((Bitmap)preview.Image!).GetPixel(5, 5) == expected.GetPixel(5, 5), "Actual theme preview pixels match uncorrected artwork");
                Capture("theme-preview-after-calibration-save.png");
                foreach (var page in new[] { "Overview", "Pet", "System" })
                {
                    Switch(page);
                    Check(((ColorOutputOptions)type.GetMethod("PreviewColorOptions", flags)!.Invoke(form, null)!).Calibration == ColorCalibration.Default, "Ordinary workspace preview stays uncorrected: " + page);
                }
                var modes = Field<ModernComboBox>("_frameRate");
                Check(modes.Items.Count == 4 && modes.SelectedItem == modes.Items[0], "Adaptive selected by default");
                Check(form.Controls.Find("CheckGitHubUpdate", true).Length == 1, "Manual GitHub check is available");
                foreach (var index in new[] { 1, 2, 3, 0 })
                {
                    modes.SelectedItem = modes.Items[index];
                    Check((int)new DashboardSettingsStore().Load().FrameRate == index, "Frame mode persists " + index);
                }
                Capture("system-frame-rate.png");
                Switch("Calibration");
                Check(Number("Blue").Value == 80, "Re-entering restores persisted controls");
                Number("Blue").Value = 60; pattern.Checked = true; Call("PublishColorPreview");
                form.Close();
                Check(receiver.Resolve(settings.Load().ColorCalibration, DateTimeOffset.UtcNow) == new ColorOutputOptions(new ColorCalibration(Blue: 80)), "Window close immediately restores saved output");
                Check(settings.Load().Theme == DashboardTheme.AzureMountains && settings.Load().PetAvatarId == "dewey", "Calibration UI preserves theme and pet selection");
                using var reopened = new DashboardControlForm(true);
                var blue = (NumericUpDown)reopened.Controls.Find("BlueValue", true).Single();
                Check(blue.Value == 80, "New control window restores saved calibration");
            }
            catch (Exception error) { failure = error; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start(); thread.Join();
        if (failure is not null) throw new Exception("Calibration UI checks failed", failure);
        Console.WriteLine($"PASS: {count} native calibration UI checks; isolated settings: {dataDirectory}");
    }
}

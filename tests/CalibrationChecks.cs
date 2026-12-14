using B240GTControl;

internal static class CalibrationChecks
{
    public static void Run(Action<bool, string> check, string? outputDirectory)
    {
        var processor = new ColorCalibrationProcessor();
        var history = new CalibrationHistory();
        history.Reset(ColorCalibration.Default);
        history.BeginGesture();
        history.Change(new ColorCalibration(Blue: 95));
        history.Change(new ColorCalibration(Blue: 85));
        history.Change(new ColorCalibration(Blue: 75));
        history.EndGesture();
        check(history.Undo() == ColorCalibration.Default && !history.CanUndo, "A full slider drag undoes in one step");
        check(history.Redo().Blue == 75, "Redo restores final drag value");
        history.Change(new ColorCalibration(Red: 120, Blue: 75));
        check(history.Undo() == new ColorCalibration(Blue: 75), "Undo restores all channels of prior state");
        history.Change(new ColorCalibration(Blue: 80));
        check(!history.CanRedo, "A new edit discards redo branch");
        history.Change(ColorCalibration.Default);
        check(history.Undo() == new ColorCalibration(Blue: 80), "Restore default can be undone");
        history.Reset(new ColorCalibration(Blue: 80));
        check(!history.CanUndo && !history.CanRedo, "Cancel and re-entry reset history baseline");
        history.Change(new ColorCalibration(Blue: 70)); history.Undo();
        history.BeginGesture(); history.Change(new ColorCalibration(Blue: 75)); history.Change(new ColorCalibration(Blue: 80)); history.EndGesture();
        check(history.CanRedo && !history.CanUndo, "No-op drag preserves prior redo history");
        using var image = new RasterImage(480, 480);
        ColorCalibrationProcessor.DrawTestPattern(image);
        var original = FrameEncoder.ToBgr565(image);
        processor.Apply(image, ColorCalibration.Default);
        check(original.SequenceEqual(FrameEncoder.ToBgr565(image)), "Default calibration preserves all bytes");
        using var adjusted = image.Clone();
        processor.Apply(adjusted, new ColorCalibration(Blue: 75));
        check(adjusted[5, 5] == new Rgba32(255, 255, 191), "Blue gain reduces blue without swapping channels");
        check(adjusted[0, 300] == image[0, 300], "Zero black remains black with gain-only correction");
        using var gray = image.Clone();
        processor.Apply(gray, new ColorCalibration(Saturation: 0));
        check(gray[80, 5].R == gray[80, 5].G && gray[80, 5].G == gray[80, 5].B, "Zero saturation produces neutral gray");
        using var gamma = image.Clone();
        processor.Apply(gamma, new ColorCalibration(Gamma: 180));
        check(gamma[240, 120].R > image[240, 120].R && gamma[0, 120].R == 0 && gamma[479, 120].R == 255, "Gamma lifts midtones while preserving endpoints");
        check(new ColorCalibration(-50, 500, 100, 900, -100, 900, 0).Normalize() == new ColorCalibration(0, 200, 100, 50, 50, 200, 50), "Calibration range validation");
        using var extreme = image.Clone();
        processor.Apply(extreme, new ColorCalibration(200, 0, 200, 50, 150, 200, 250));
        check(extreme[5, 5].G == 0 && extreme[5, 5].R == 255, "Extreme settings clamp without overflow");

        var directory = Path.Combine(Path.GetTempPath(), "b240gt-color-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var path = Path.Combine(directory, "settings.json");
            File.WriteAllText(path, "{\"Theme\":20,\"PetAvatarId\":\"custom:my-pet\",\"PetX\":210,\"PetY\":200,\"SettingsVersion\":4}");
            var store = new DashboardSettingsStore(path);
            var before = store.Load();
            check(before.ColorCalibration == ColorCalibration.Default && before.PetAvatarId == "custom:my-pet" && before.PetX == 210, "Old settings migrate with neutral colors and preserve custom pet");
            store.Save(before with { ColorCalibration = new ColorCalibration(Blue: 80) });
            var reloaded = new DashboardSettingsStore(path).Load();
            check(reloaded.ColorCalibration?.Blue == 80 && reloaded.PetY == 200 && reloaded.Theme == before.Theme, "Saved calibration survives reload without changing theme or pet");
            var previewPath = Path.Combine(directory, "preview.json");
            var sender = new ColorCalibrationPreviewStore(previewPath);
            var receiver = new ColorCalibrationPreviewStore(previewPath);
            var now = DateTimeOffset.UtcNow;
            sender.Publish("window-a", new(new ColorCalibration(Blue: 60), true), now);
            check(receiver.Resolve(reloaded.ColorCalibration, now) == new ColorOutputOptions(new ColorCalibration(Blue: 60), true), "Device reader observes unsaved preview and test pattern");
            check(store.Load().ColorCalibration?.Blue == 80, "Live adjustment does not save calibration");
            sender.Publish("window-a", new(new ColorCalibration(Blue: 65)), now);
            check(receiver.Resolve(reloaded.ColorCalibration, now).Calibration.Blue == 65, "Next frame observes latest slider value");
            check(receiver.Resolve(reloaded.ColorCalibration, now.AddSeconds(4)) == new ColorOutputOptions(reloaded.ColorCalibration!), "Crashed preview expires and restores saved theme output");
            sender.Clear("other-window");
            check(File.Exists(previewPath), "A different window cannot cancel preview");
            sender.Clear("window-a");
            check(receiver.Resolve(reloaded.ColorCalibration, now).Calibration.Blue == 80, "Cancel restores saved correction immediately");
            File.WriteAllText(previewPath, "{");
            check(receiver.Resolve(reloaded.ColorCalibration, now).Calibration.Blue == 80, "Malformed transient file safely falls back to saved correction");
        }
        finally { Directory.Delete(directory, true); }

        using var renderer = new DashboardRenderer();
        var snapshot = new CodexSnapshot(0, null, 72, DateTimeOffset.Now.AddDays(3), 100, 1, CodexTaskState.Running, "", DateTimeOffset.Now, HasWeeklyQuota: true);
        var metrics = new SystemMetrics(0, 0, 0, 0, 0, TimeSpan.Zero);
        var options = new ColorOutputOptions(new ColorCalibration(Red: 110, Blue: 80, Gamma: 110), true);
        var png = renderer.RenderPng(snapshot, metrics, DashboardTheme.WarmPaper, 0, output: options);
        using var rendered = RasterImage.Load(png);
        check(FrameEncoder.ToBgr565(rendered).SequenceEqual(renderer.Render(snapshot, metrics, DashboardTheme.WarmPaper, 0, output: options)), "PNG preview and USB output use identical correction before BGR565 quantization");
        var resetPng = renderer.RenderPng(snapshot, metrics, DashboardTheme.WarmPaper, 0, output: new(ColorCalibration.Default, true));
        using var reset = RasterImage.Load(resetPng);
        check(original.SequenceEqual(FrameEncoder.ToBgr565(reset)), "Returning to default does not accumulate previous corrections");
        using var bitmap = renderer.RenderBitmap(snapshot, metrics, DashboardTheme.WarmPaper, 0, output: options);
        var swatch = bitmap.GetPixel(5, 5);
        check(swatch.R == rendered[5, 5].R && swatch.G == rendered[5, 5].G && swatch.B == rendered[5, 5].B, "Windows preview bitmap has the same channel values as PNG/device path");
        if (outputDirectory is not null)
        {
            Directory.CreateDirectory(outputDirectory);
            image.SaveAsPng(Path.Combine(outputDirectory, "calibration-original.png"));
            File.WriteAllBytes(Path.Combine(outputDirectory, "calibration-corrected.png"), png);
        }
    }
}

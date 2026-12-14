using SixLabors.Fonts;
using System.Buffers;
using System.Globalization;
using System.Runtime.InteropServices;
using Color = B240GTControl.Ink;
using Font = SixLabors.Fonts.Font;
using FontFamily = SixLabors.Fonts.FontFamily;
using FontStyle = SixLabors.Fonts.FontStyle;
using SystemFonts = SixLabors.Fonts.SystemFonts;

namespace B240GTControl;

internal sealed partial class DashboardRenderer : IDisposable
{
    private readonly RasterImage _canvas = new(480, 480);
    private readonly Dictionary<(string AvatarId, int Row, int Column), RasterImage> _petFrames = new();
    private readonly Dictionary<(string AvatarId, int Row, int Column, int Scale), RasterImage>
        _scaledPetFrames = new();
    private readonly Dictionary<(string Path, int Width, int Height, string Fit), RasterImage>
        _themeImageCache = new();
    private readonly Dictionary<string, string> _loadedPetFingerprints =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, (string Fingerprint, DateTimeOffset RetryAfter)> _failedPetLoads =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Font> _customFontCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _renderLock = new();
    private readonly ColorCalibrationProcessor _colorProcessor = new();
    private string _lastMarqueeText = "";
    private double _marqueeStartedAt;
    private int _cachedPetScale = PetCatalog.DefaultScalePercent;

    public byte[] Render(
        CodexSnapshot codex, SystemMetrics system, DashboardTheme theme, double animationSeconds,
        CustomThemeDocument? customTheme = null, PetRenderOptions? pet = null, ColorOutputOptions? output = null)
    {
        var target = new byte[FrameEncoder.FrameByteCount];
        RenderInto(target, codex, system, theme, animationSeconds, customTheme, pet, output);
        return target;
    }

    public void RenderInto(
        byte[] target,
        CodexSnapshot codex, SystemMetrics system, DashboardTheme theme, double animationSeconds,
        CustomThemeDocument? customTheme = null, PetRenderOptions? pet = null, ColorOutputOptions? output = null)
    {
        lock (_renderLock)
        {
            var image = Compose(codex, system, theme, animationSeconds, customTheme, pet, output);
            FrameEncoder.ToBgr565(image, target);
        }
    }

    public byte[] RenderPng(
        CodexSnapshot codex, SystemMetrics system, DashboardTheme theme, double animationSeconds,
        CustomThemeDocument? customTheme = null, PetRenderOptions? pet = null, ColorOutputOptions? output = null)
    {
        lock (_renderLock)
        {
            var image = Compose(codex, system, theme, animationSeconds, customTheme, pet, output);
            using var stream = new MemoryStream();
            image.SaveAsPng(stream);
            return stream.ToArray();
        }
    }

    public System.Drawing.Bitmap RenderBitmap(
        CodexSnapshot codex, SystemMetrics system, DashboardTheme theme, double animationSeconds,
        CustomThemeDocument? customTheme = null, PetRenderOptions? pet = null, ColorOutputOptions? output = null)
    {
        lock (_renderLock)
        {
            var bitmap = new System.Drawing.Bitmap(480, 480,
                System.Drawing.Imaging.PixelFormat.Format24bppRgb);
            try
            {
                RenderBitmapIntoCore(bitmap, codex, system, theme, animationSeconds,
                    customTheme, pet, output);
            }
            catch
            {
                bitmap.Dispose();
                throw;
            }
            return bitmap;
        }
    }

    public void RenderBitmapInto(
        System.Drawing.Bitmap bitmap,
        CodexSnapshot codex, SystemMetrics system, DashboardTheme theme,
        double animationSeconds,
        CustomThemeDocument? customTheme = null, PetRenderOptions? pet = null, ColorOutputOptions? output = null)
    {
        ArgumentNullException.ThrowIfNull(bitmap);
        if (bitmap.Width != 480 || bitmap.Height != 480 ||
            bitmap.PixelFormat != System.Drawing.Imaging.PixelFormat.Format24bppRgb)
        {
            throw new ArgumentException(
                "Preview bitmap must be 480 × 480 Format24bppRgb.", nameof(bitmap));
        }

        lock (_renderLock)
            RenderBitmapIntoCore(bitmap, codex, system, theme, animationSeconds,
                customTheme, pet, output);
    }

    private void RenderBitmapIntoCore(
        System.Drawing.Bitmap bitmap,
        CodexSnapshot codex, SystemMetrics system, DashboardTheme theme,
        double animationSeconds,
        CustomThemeDocument? customTheme, PetRenderOptions? pet, ColorOutputOptions? output)
    {
        var image = Compose(codex, system, theme, animationSeconds, customTheme, pet, output);
        var data = bitmap.LockBits(new System.Drawing.Rectangle(0, 0, 480, 480),
            System.Drawing.Imaging.ImageLockMode.WriteOnly,
            System.Drawing.Imaging.PixelFormat.Format24bppRgb);
        var length = Math.Abs(data.Stride) * data.Height;
        var buffer = ArrayPool<byte>.Shared.Rent(length);
        try
        {
            Array.Clear(buffer, 0, length);
            image.ProcessPixelRows(rows =>
            {
                for (var y = 0; y < rows.Height; y++)
                {
                    var source = rows.GetRowSpan(y);
                    var targetOffset = y * Math.Abs(data.Stride);
                    for (var x = 0; x < source.Length; x++)
                    {
                        var offset = targetOffset + x * 3;
                        buffer[offset] = source[x].B;
                        buffer[offset + 1] = source[x].G;
                        buffer[offset + 2] = source[x].R;
                    }
                }
            });
            Marshal.Copy(buffer, 0, data.Scan0, length);
        }
        finally
        {
            bitmap.UnlockBits(data);
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    private RasterImage Compose(
        CodexSnapshot codex, SystemMetrics system, DashboardTheme theme, double t,
        CustomThemeDocument? customTheme, PetRenderOptions? pet, ColorOutputOptions? output)
    {
        var image = _canvas;
        image.Draw(context =>
        {
            context.Clear(Color.Black);
            if (theme == DashboardTheme.Custom && customTheme is not null)
                DrawCustom(context, codex, system, customTheme, t);
            else
                DrawModernTheme(context, codex, system, theme, t);

            if (pet is { Visible: true })
                DrawPetOverlay(context, codex, t, pet);
        });
        if (output?.TestPattern == true) ColorCalibrationProcessor.DrawTestPattern(image);
        if (output is not null) _colorProcessor.Apply(image, output.Calibration);
        return image;
    }

    private void CachePetAnimation(
        RasterImage sheet, string avatarId, int row, int frameCount)
    {
        const int sourceWidth = 192;
        const int sourceHeight = 208;
        const int displayWidth = 104;
        const int displayHeight = 113;
        for (var column = 0; column < frameCount; column++)
        {
            _petFrames[(avatarId, row, column)] = sheet.Resize(displayWidth, displayHeight,
                crop: new System.Drawing.Rectangle(column * sourceWidth, row * sourceHeight, sourceWidth, sourceHeight));
        }
    }

    private string? EnsurePetLoaded(string requestedId)
    {
        if (!PetCatalog.TryResolveAsset(requestedId, out var asset))
        {
            if (!string.IsNullOrWhiteSpace(requestedId))
                ClearPetCache(requestedId.Trim());
            return null;
        }
        var avatarId = asset.Id;
        if (_loadedPetFingerprints.TryGetValue(avatarId, out var loadedFingerprint) &&
            loadedFingerprint == asset.Fingerprint)
            return avatarId;
        if (_failedPetLoads.TryGetValue(avatarId, out var failure) &&
            failure.Fingerprint == asset.Fingerprint &&
            DateTimeOffset.UtcNow < failure.RetryAfter)
            return null;

        ClearPetCache(avatarId);
        try
        {
            if (asset.SpriteVersionNumber != 2)
                throw new InvalidDataException(
                    $"Unsupported pet sprite version {asset.SpriteVersionNumber}; version 2 is required");
            using var sheet = RasterImage.Load(asset.SpritesheetPath);
            if (sheet.Width != 1536 || sheet.Height != 2288)
                throw new InvalidDataException("Pet spritesheet must be 1536×2288");
            CachePetAnimation(sheet, avatarId, 0, 6);
            CachePetAnimation(sheet, avatarId, 1, 8);
            CachePetAnimation(sheet, avatarId, 2, 8);
            CachePetAnimation(sheet, avatarId, 3, 4);
            CachePetAnimation(sheet, avatarId, 4, 5);
            CachePetAnimation(sheet, avatarId, 5, 8);
            CachePetAnimation(sheet, avatarId, 6, 6);
            CachePetAnimation(sheet, avatarId, 7, 6);
            CachePetAnimation(sheet, avatarId, 8, 6);
            CachePetAnimation(sheet, avatarId, 9, 8);
            CachePetAnimation(sheet, avatarId, 10, 8);
            _loadedPetFingerprints[avatarId] = asset.Fingerprint;
            _failedPetLoads.Remove(avatarId);
            return avatarId;
        }
        catch (Exception error)
        {
            ClearPetCache(avatarId);
            _failedPetLoads[avatarId] = (
                asset.Fingerprint, DateTimeOffset.UtcNow.AddSeconds(5));
            AppLog.Write(error, $"pet asset load: {avatarId}");
            return null;
        }
    }

    private void ClearPetCache(string avatarId)
    {
        foreach (var key in _petFrames.Keys
                     .Where(key => key.AvatarId.Equals(avatarId, StringComparison.OrdinalIgnoreCase))
                     .ToArray())
        {
            _petFrames[key].Dispose();
            _petFrames.Remove(key);
        }
        foreach (var key in _scaledPetFrames.Keys
                     .Where(key => key.AvatarId.Equals(avatarId, StringComparison.OrdinalIgnoreCase))
                     .ToArray())
        {
            _scaledPetFrames[key].Dispose();
            _scaledPetFrames.Remove(key);
        }
        _loadedPetFingerprints.Remove(avatarId);
    }

    private void DrawPetOverlay(
        FrameCanvas c, CodexSnapshot codex, double t, PetRenderOptions pet)
    {
        var scene = codex.PetActivity;
        if (scene == PetActivityScene.NoTask &&
            pet.LowQuotaThresholdPercent > 0 &&
            codex.HasQuota && codex.ActiveRemaining <= pet.LowQuotaThresholdPercent)
            scene = PetActivityScene.LowQuota;

        var previewActive = pet.PreviewAction is not null &&
                            pet.PreviewUntilUtc is not null &&
                            pet.PreviewUntilUtc > DateTimeOffset.UtcNow;
        var requestedAction = previewActive
            ? pet.PreviewAction!.Value
            : pet.ActionMappings.For(scene);
        var animation = PetAnimationCatalog.Resolve(
            requestedAction, t, pet.AnimationSpeedPercent);
        var row = animation.Row;
        var frameIndex = animation.Column;
        var avatarId = EnsurePetLoaded(pet.AvatarId) ?? EnsurePetLoaded("codex");
        if (avatarId is null)
            return;
        if (!_petFrames.TryGetValue((avatarId, row, frameIndex), out var baseFrame) &&
            !_petFrames.TryGetValue(("codex", row, frameIndex), out baseFrame))
            return;

        var scale = PetCatalog.ClampScale(pet.ScalePercent);
        if (scale != _cachedPetScale)
        {
            foreach (var cachedFrame in _scaledPetFrames.Values)
                cachedFrame.Dispose();
            _scaledPetFrames.Clear();
            _cachedPetScale = scale;
        }
        var width = PetCatalog.DisplayWidth(scale);
        var height = PetCatalog.DisplayHeight(scale);
        var frame = baseFrame;
        if (scale != PetCatalog.DefaultScalePercent)
        {
            var key = (avatarId, row, frameIndex, scale);
            if (!_scaledPetFrames.TryGetValue(key, out frame))
            {
                frame = baseFrame.Resize(width, height);
                _scaledPetFrames[key] = frame;
            }
        }

        var x = PetCatalog.ClampX(pet.X, scale);
        var y = PetCatalog.ClampY(pet.Y, scale);
        if (animation.EffectiveAction == PetAction.Jump)
        {
            var speed = PetAnimationCatalog.ClampSpeed(pet.AnimationSpeedPercent) / 100d;
            var cycleSeconds = PetAnimationCatalog.CycleSeconds(PetAction.Jump) / speed;
            y = Math.Max(0, y - (int)Math.Round(
                Math.Abs(Math.Sin(t * Math.PI * 2 / cycleSeconds)) *
                Math.Max(4, 9 * scale / 100d)));
        }

        c.DrawImage(frame, new System.Drawing.Point(x, y), 1f);
    }

    private void DrawCustom(
        FrameCanvas c, CodexSnapshot codex, SystemMetrics system,
        CustomThemeDocument theme, double t)
    {
        c.Fill(ParseThemeColor(theme.Background));
        var hasStatusIcon = false;
        if (_lastMarqueeText != codex.TaskSummary || t < _marqueeStartedAt)
        {
            _lastMarqueeText = codex.TaskSummary;
            _marqueeStartedAt = t;
        }
        var elapsed = t - _marqueeStartedAt;
        (string First, string Second)? pairedLines = null;
        foreach (var element in theme.Elements)
        {
            var x = element.X;
            var y = element.Y;
            var animatedOpacity = element.Opacity;
            if (element.Animation is not null)
            {
                var wave = (float)Math.Sin(t * element.Animation.Speed * Math.PI * 2 + element.Animation.Phase);
                switch (element.Animation.Type.ToLowerInvariant())
                {
                    case "driftx":
                        x += wave * element.Animation.Amplitude;
                        break;
                    case "drifty":
                        y += wave * element.Animation.Amplitude;
                        break;
                    case "pulse":
                        animatedOpacity *= Math.Clamp(.72f + (wave + 1) * .14f, 0, 1);
                        break;
                }
            }

            var color = ParseThemeColor(element.Color).WithAlpha(Math.Clamp(animatedOpacity, 0, 1));
            var secondary = ParseThemeColor(element.SecondaryColor).WithAlpha(Math.Clamp(animatedOpacity, 0, 1));
            switch (element.Type.ToLowerInvariant())
            {
                case "image":
                    DrawThemeImage(c, theme, element, x, y,
                        Math.Clamp(animatedOpacity, 0, 1));
                    break;
                case "text":
                    {
                        var font = GetCustomFont(element.FontFamily, element.FontSize, element.FontWeight);
                        var text = ResolveCustomText(element.Text, codex, system);
                        if (element.Text.Contains("{taskSummaryLine", StringComparison.OrdinalIgnoreCase))
                        {
                            pairedLines ??= SummaryLines(theme, codex.TaskSummary, elapsed);
                            text = text.Replace("{taskSummaryLine1}", pairedLines.Value.First, StringComparison.OrdinalIgnoreCase)
                                .Replace("{taskSummaryLine2}", pairedLines.Value.Second, StringComparison.OrdinalIgnoreCase);
                        }
                        else if (element.Width > 0 && element.Text.Contains("{taskSummary}", StringComparison.OrdinalIgnoreCase))
                        {
                            text = MarqueeLines(text, elapsed,
                                s => FitCustomText(s, font, element.Width, "")).First;
                        }
                        if (element.Width > 0)
                            text = FitCustomText(text, font, element.Width);
                        if (element.Width > 0 && !element.Align.Equals("left", StringComparison.OrdinalIgnoreCase))
                        {
                            var measured = TextMeasurer.MeasureSize(text, new TextOptions(font));
                            if (element.Align.Equals("center", StringComparison.OrdinalIgnoreCase))
                                x += (element.Width - measured.Width) / 2;
                            else if (element.Align.Equals("right", StringComparison.OrdinalIgnoreCase))
                                x += element.Width - measured.Width;
                        }
                        c.DrawText(text, font, color, new PointF(x, y));
                        break;
                    }
                case "rect":
                    c.Fill(color, new RectangleF(x, y, element.Width, element.Height));
                    if (element.StrokeWidth > 0)
                        c.Draw(secondary, element.StrokeWidth,
                            new RectangleF(x, y, element.Width, element.Height));
                    break;
                case "line":
                    DrawLine(c, new PointF(x, y),
                        new PointF(x + element.Width, y + element.Height), color,
                        Math.Max(1, element.StrokeWidth));
                    break;
                case "ellipse":
                    {
                        var radiusX = element.Width > 0 ? element.Width / 2 : element.Radius;
                        var radiusY = element.Height > 0 ? element.Height / 2 : element.Radius;
                        var shape = new Oval(x, y, radiusX, radiusY);
                        c.Fill(color, shape);
                        if (element.StrokeWidth > 0)
                            c.Draw(secondary, element.StrokeWidth, shape);
                        break;
                    }
                case "progress":
                    {
                        var value = Math.Clamp(ResolveCustomValue(element.Value, codex, system), 0, 100);
                        c.Fill(secondary, new RectangleF(x, y, element.Width, element.Height));
                        c.Fill(color, new RectangleF(x, y,
                            element.Width * (float)(value / 100d), element.Height));
                        break;
                    }
                case "ring":
                    {
                        var value = Math.Clamp(ResolveCustomValue(element.Value, codex, system), 0, 100);
                        var radius = element.Radius > 0 ? element.Radius : Math.Min(element.Width, element.Height) / 2;
                        DrawArc(c, new PointF(x, y), radius, element.StartAngle,
                            element.SweepAngle, secondary, Math.Max(1, element.StrokeWidth));
                        DrawArc(c, new PointF(x, y), radius, element.StartAngle,
                            element.SweepAngle * value / 100d, color, Math.Max(1, element.StrokeWidth));
                        break;
                    }
                case "statusicon":
                    {
                        hasStatusIcon = true;
                        var radius = element.Radius > 0 ? element.Radius : Math.Max(8, element.Width / 2);
                        DrawTaskStatusIcon(c, new PointF(x, y), radius,
                            codex.TaskState, color, t);
                        break;
                    }
            }
        }
        if (!hasStatusIcon)
            DrawTaskStatusIcon(c, new PointF(450, 30), 10,
                codex.TaskState, Color.ParseHex("4DCBFF"), t);
    }

    private void DrawThemeImage(
        FrameCanvas context, CustomThemeDocument theme,
        CustomThemeElement element, float x, float y, float opacity)
    {
        if (string.IsNullOrWhiteSpace(theme.AssetRoot) ||
            string.IsNullOrWhiteSpace(element.Source))
            return;
        var root = System.IO.Path.GetFullPath(theme.AssetRoot);
        var path = System.IO.Path.GetFullPath(System.IO.Path.Combine(root,
            element.Source.Replace('/', System.IO.Path.DirectorySeparatorChar)));
        if (!path.StartsWith(root + System.IO.Path.DirectorySeparatorChar,
                StringComparison.OrdinalIgnoreCase) || !File.Exists(path))
            return;
        var width = Math.Max(1, (int)Math.Round(element.Width));
        var height = Math.Max(1, (int)Math.Round(element.Height));
        var fit = element.Fit.ToLowerInvariant();
        var key = (path, width, height, fit);
        if (!_themeImageCache.TryGetValue(key, out var prepared))
        {
            using var source = RasterImage.Load(path);
            prepared = source.Resize(width, height, fit);
            _themeImageCache[key] = prepared;
        }
        context.DrawImage(prepared,
            new System.Drawing.Point((int)Math.Round(x), (int)Math.Round(y)), opacity);
    }

    private Font GetCustomFont(string family, float size, string weight)
    {
        var key = $"{family}|{size:0.##}|{weight}";
        if (_customFontCache.TryGetValue(key, out var cached))
            return cached;
        var fontFamily = family.ToLowerInvariant() switch
        {
            "mono" => FindFont("Cascadia Mono", "Consolas", "Courier New", "Microsoft YaHei UI"),
            "condensed" => FindFont("Bahnschrift Condensed", "Impact", "Arial Narrow", "Microsoft YaHei UI"),
            _ => FindFont("Microsoft YaHei UI", "Microsoft YaHei", "Segoe UI", "Arial")
        };
        var style = weight.Equals("bold", StringComparison.OrdinalIgnoreCase)
            ? FontStyle.Bold
            : FontStyle.Regular;
        var font = fontFamily.CreateFont(size, style);
        _customFontCache[key] = font;
        return font;
    }

    private static string FitCustomText(string text, Font font, float maximumWidth, string suffix = "…")
    {
        var options = new TextOptions(font);
        if (TextMeasurer.MeasureAdvance(text, options).Width <= maximumWidth)
            return text;
        var starts = StringInfo.ParseCombiningCharacters(text);
        var low = 0;
        var high = starts.Length - 1;
        while (low < high)
        {
            var middle = (low + high + 1) / 2;
            var candidate = text[..starts[middle]] + suffix;
            if (TextMeasurer.MeasureAdvance(candidate, options).Width <= maximumWidth)
                low = middle;
            else
                high = middle - 1;
        }
        return low == 0 ? "" : text[..starts[low]] + suffix;
    }

    private static Color ParseThemeColor(string value) => Color.ParseHex(value.TrimStart('#'));

    private static string ResolveCustomText(
        string template, CodexSnapshot codex, SystemMetrics system)
    {
        var replacements = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["{fiveHourPercent}"] = WeeklyThemes.PercentText(codex.HasFiveHourQuota, codex.FiveHourRemaining),
            ["{weekPercent}"] = WeeklyThemes.PercentText(codex.HasWeeklyQuota, codex.WeeklyRemaining),
            ["{fiveHourReset}"] = ShortReset(codex.HasFiveHourQuota ? codex.FiveHourReset : null),
            ["{weekReset}"] = ShortReset(codex.HasWeeklyQuota ? codex.WeeklyReset : null),
            ["{cpuPercent}"] = $"{system.CpuPercent:0}%",
            ["{ramPercent}"] = $"{system.MemoryPercent:0}%",
            ["{codexMemoryMb}"] = $"{system.CodexMemoryMb}M",
            ["{memoryUsedMb}"] = $"{system.MemoryUsedMb}M",
            ["{memoryTotalMb}"] = $"{system.MemoryTotalMb}M",
            ["{taskState}"] = TaskStatusLong(codex.TaskState),
            ["{taskSummary}"] = codex.TaskSummary,
            ["{activeTasks}"] = codex.ActiveTasks.ToString(),
            ["{syncTime}"] = codex.UpdatedAt.ToString("HH:mm"),
            ["{syncTimeSeconds}"] = codex.UpdatedAt.ToString("HH:mm:ss"),
            ["{totalTokens}"] = codex.TotalTokens.ToString("N0"),
            ["{totalTokensShort}"] = FormatCompactNumber(codex.TotalTokens),
            ["{uptime}"] = $"{(int)system.Uptime.TotalHours}H {system.Uptime.Minutes}M"
        };
        var result = template;
        foreach (var replacement in replacements)
            result = result.Replace(replacement.Key, replacement.Value, StringComparison.OrdinalIgnoreCase);
        return result;
    }

    private static string FormatCompactNumber(long value) => value switch
    {
        >= 1_000_000_000 => $"{value / 1_000_000_000d:0.#}B",
        >= 1_000_000 => $"{value / 1_000_000d:0.#}M",
        >= 1_000 => $"{value / 1_000d:0.#}K",
        _ => value.ToString()
    };

    private static string TaskStatusLong(CodexTaskState state) => state switch
    {
        CodexTaskState.Running => "RUNNING",
        CodexTaskState.Waiting => "WAITING",
        CodexTaskState.Failed => "FAILED",
        CodexTaskState.Completed => "COMPLETED",
        _ => "NO TASK"
    };

    private static void DrawTaskStatusIcon(
        FrameCanvas c, PointF center, float radius,
        CodexTaskState state, Color runningAccent, double t)
    {
        var muted = Color.ParseHex("788493");
        var completed = Color.ParseHex("45E28B");
        switch (state)
        {
            case CodexTaskState.Running:
                DrawArc(c, center, radius, 0, 360, runningAccent.WithAlpha(.22f), Math.Max(2, radius * .22f));
                DrawArc(c, center, radius, -90 + t * 150, 235, runningAccent, Math.Max(2, radius * .22f));
                c.Fill(runningAccent, new Oval(center, Math.Max(1.5f, radius * .16f)));
                break;
            case CodexTaskState.Waiting:
            case CodexTaskState.Failed:
                var waiting = state == CodexTaskState.Waiting;
                var ink = Color.ParseHex(waiting ? "EBA83E" : "F15D64");
                var width = Math.Max(1, radius * .18f);
                c.Draw(ink, width, new Oval(center, radius));
                foreach (var sign in new[] { -1, 1 })
                {
                    var dx = radius * sign * (waiting ? .24f : .4f);
                    DrawLine(c, new PointF(center.X + dx, center.Y - radius * .4f),
                        new PointF(center.X + (waiting ? dx : -dx), center.Y + radius * .4f), ink, width);
                }
                break;
            case CodexTaskState.Completed:
                c.Fill(completed.WithAlpha(.16f), new Oval(center, radius + 2));
                c.Draw(completed, Math.Max(2, radius * .18f), new Oval(center, radius));
                DrawLine(c,
                    new PointF(center.X - radius * .48f, center.Y),
                    new PointF(center.X - radius * .12f, center.Y + radius * .38f),
                    completed, Math.Max(2, radius * .2f));
                DrawLine(c,
                    new PointF(center.X - radius * .12f, center.Y + radius * .38f),
                    new PointF(center.X + radius * .55f, center.Y - radius * .42f),
                    completed, Math.Max(2, radius * .2f));
                break;
            default:
                c.Draw(muted, Math.Max(2, radius * .16f), new Oval(center, radius));
                DrawLine(c,
                    new PointF(center.X - radius * .42f, center.Y),
                    new PointF(center.X + radius * .42f, center.Y),
                    muted, Math.Max(2, radius * .16f));
                break;
        }
    }

    private static double ResolveCustomValue(
        string value, CodexSnapshot codex, SystemMetrics system) =>
        value.ToLowerInvariant() switch
        {
            "fivehourremaining" => codex.HasFiveHourQuota ? codex.FiveHourRemaining : 0,
            "weeklyremaining" => codex.HasWeeklyQuota ? codex.WeeklyRemaining : 0,
            "cpupercent" => system.CpuPercent,
            "rampercent" => system.MemoryPercent,
            "activetasks" => Math.Clamp(codex.ActiveTasks * 25, 0, 100),
            _ => double.TryParse(value, out var parsed) ? parsed : 0
        };

    private static void DrawRoundedPanel(FrameCanvas c, float x, float y, float width, float height,
        float radius, Color fill, Color border) => c.RoundedPanel(x, y, width, height, radius, fill, border);

    private static void DrawArc(FrameCanvas c, PointF center, float radius,
        double startDegrees, double sweepDegrees, Color color, float width) =>
        c.Arc(center, radius, startDegrees % 360, sweepDegrees, color, width);

    private static void DrawLine(FrameCanvas c, PointF from, PointF to, Color color, float width) =>
        c.Line(from, to, color, width);

    private static FontFamily FindFont(params string[] preferred)
    {
        foreach (var name in preferred)
            if (SystemFonts.TryGet(name, out var family))
                return family;
        return SystemFonts.Families.First();
    }

    private static string ShortReset(DateTimeOffset? reset)
    {
        if (reset is null) return "--";
        var remaining = reset.Value - DateTimeOffset.Now;
        if (remaining <= TimeSpan.Zero) return "SOON";
        return remaining.TotalDays >= 1
            ? $"{remaining.Days}D {remaining.Hours}H"
            : $"{(int)remaining.TotalHours}H {remaining.Minutes}M";
    }

    private (string First, string Second) SummaryLines(CustomThemeDocument theme, string value, double elapsed)
    {
        Func<string, string>? Line(int index)
        {
            var token = "{taskSummaryLine" + index + "}";
            var element = theme.Elements.FirstOrDefault(e => e.Text.Contains(token, StringComparison.OrdinalIgnoreCase));
            if (element is null) return null;
            if (element.Width <= 0) return s => s;
            var font = GetCustomFont(element.FontFamily, element.FontSize, element.FontWeight);
            var prefix = element.Text.Replace(token, "", StringComparison.OrdinalIgnoreCase);
            var width = element.Width - TextMeasurer.MeasureAdvance(prefix, new TextOptions(font)).Width;
            return s => FitCustomText(s, font, width, "");
        }
        var first = Line(1);
        var second = Line(2);
        return MarqueeLines(value, elapsed, first ?? (_ => ""), second);
    }

    internal static (string First, string Second) MarqueeLines(string value, double elapsed,
        Func<string, string> first, Func<string, string>? second = null)
    {
        (string First, string Second) Split(string text)
        {
            var top = first(text);
            return (top, second?.Invoke(text[top.Length..]) ?? "");
        }

        var initial = Split(value);
        if (elapsed <= 2 || initial.First.Length + initial.Second.Length >= value.Length)
            return initial;

        // Advance complete text elements. Both rows share one stream, even for mixed-width glyphs.
        var sequence = value + "      ";
        var starts = StringInfo.ParseCombiningCharacters(sequence);
        var start = starts[(int)((elapsed - 2) * 3 % starts.Length)];
        return Split(sequence[start..] + sequence[..start]);
    }

    public void Dispose()
    {
        lock (_renderLock)
        {
            foreach (var art in _weeklyArt.Values) art.Dispose();
            _weeklyArt.Clear();
            foreach (var progress in _weeklyProgress.Values) progress.Mask.Dispose();
            _weeklyProgress.Clear();
            _canvas.Dispose();
            _jadeFlow.Dispose();
            _celestialMotion.Dispose();
            _celestialScene.Dispose();
            _neonMotion.Dispose();
            foreach (var frame in _petFrames.Values)
                frame.Dispose();
            _petFrames.Clear();
            foreach (var frame in _scaledPetFrames.Values)
                frame.Dispose();
            _scaledPetFrames.Clear();
            foreach (var image in _themeImageCache.Values)
                image.Dispose();
            _themeImageCache.Clear();
            _loadedPetFingerprints.Clear();
            _failedPetLoads.Clear();
        }
    }
}

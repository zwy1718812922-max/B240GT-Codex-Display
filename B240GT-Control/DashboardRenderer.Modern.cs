using SixLabors.Fonts;
using Color = B240GTControl.Ink;
using FontStyle = SixLabors.Fonts.FontStyle;

namespace B240GTControl;

internal sealed partial class DashboardRenderer
{
    private readonly Dictionary<string, RasterImage> _weeklyArt = new();
    private readonly Dictionary<string, SixLabors.Fonts.Font> _weeklyFonts = new();
    private readonly FontCollection _bundledThemeFonts = new();
    private readonly Dictionary<string, (int Amount, RasterImage Mask)> _weeklyProgress = new();
    private readonly TaskRotationClock _taskRotation = new();
    internal double CelestialRotationSpeed => _taskRotation.Speed;

    private void DrawModernTheme(FrameCanvas c, CodexSnapshot data,
        SystemMetrics metrics, DashboardTheme theme, double t)
    {
        var style = WeeklyThemes.Normalize(theme);
        var chinese = style is DashboardTheme.AzureMountains or DashboardTheme.CelestialGold;
        var light = style is DashboardTheme.WarmPaper or DashboardTheme.AzureMountains;
        var ring = style is DashboardTheme.NeonReactor or DashboardTheme.CelestialGold;
        var chrome = style == DashboardTheme.SolarChrome;
        var gold = style == DashboardTheme.CelestialGold;
        if (gold) t = _taskRotation.Advance(data, t);
        var art = style switch
        {
            DashboardTheme.NeonReactor => "neon",
            DashboardTheme.SolarChrome => "chrome",
            DashboardTheme.AzureMountains => "azure",
            DashboardTheme.CelestialGold => "celestial",
            _ => "paper"
        };
        var background = WeeklyArt(art + "-background.png");
        c.DrawImage(background, 1f);
        if (gold) DrawCelestialScene(c, background, t);
        var ink = Color.ParseHex(light ? "151C1D" : gold ? "FFF0B0" : "F0F8FF");
        var muted = Color.ParseHex(light ? "62615D" : gold ? "EFD99A" : "BDCBE2");
        var accent = Color.ParseHex(light ? "CA5340" : gold ? "F9CF62" : chrome ? "FF8B20" : "41DAFF");
        var available = WeeklyThemes.IsAvailable(data);
        var ratio = available ? Math.Clamp(data.WeeklyRemaining / 100, 0, 1) : 0;
        var quota = WeeklyThemes.PercentText(available, data.WeeklyRemaining);
        var reset = available ? WeeklyResetText(data.WeeklyReset) :
            data.HasFiveHourQuota ? "当前为5小时额度 · 此主题不可用" : "等待每周额度数据";
        var uiFamily = style == DashboardTheme.AzureMountains ? "LandscapeKai" : chinese ? "ThemeSerif" : "Microsoft YaHei UI";
        var numberFamily = style == DashboardTheme.AzureMountains ? "LandscapeKai" : chinese ? "Times New Roman" : "Arial";

        if (ring)
        {
            if (gold) DrawCelestialMotion(c, ratio, t);
            else DrawNeonMotion(c, ratio, t);
            if (gold)
            {
                Text(c, "C O D E X", 29, 29, 113, 12, "Arial", ink, true);
                c.Fill(Color.ParseHex("AF2D1D"), new RectangleF(147, 28, 10, 10));
                Text(c, "每周剩余额度", 180, 95, 180, 19, uiFamily, ink, true);
                Hero(c, quota, new RectangleF(146.5f, 123, 187, 84), "GoldDisplay", ink, accent, true);
                Text(c, reset, 171, 230, 165, 12, uiFamily, ink);
            }
            else
            {
                Text(c, "C O D E X", 192, 44, 101, 10, "Arial", ink, true);
                c.Fill(Color.ParseHex("F65355"), new RectangleF(275, 45, 9, 9));
                Text(c, "每周剩余额度", 171, 67, 194, 19, uiFamily, ink, true);
                Hero(c, quota, new RectangleF(122.5f, 102, 233, 96), numberFamily, ink, accent, true);
                Text(c, reset, 175, 213, 182, 14, uiFamily, ink, true);
            }
        }
        else
        {
            var x = style == DashboardTheme.AzureMountains ? 39 : 30;
            Text(c, "C O D E X", x, 28, 107, 12, chinese ? "LandscapeKai" : "Arial", ink, true);
            c.Fill(Color.ParseHex(chrome ? "FF6015" : "D6422E"), new RectangleF(x + 115, 28, 11, 11));
            Text(c, "每周剩余额度", x, 60, 232, 27, uiFamily, ink, true);
            var box = chrome ? new RectangleF(22, 105, 335, 121) :
                chinese ? new RectangleF(39, 101, 300, 118) : new RectangleF(25, 105, 314, 122);
            Hero(c, quota, box, chrome ? "ChromeDisplay" : chinese ? "JadeDisplay" : "Arial Black", ink, accent, chrome);
            if (chrome || style == DashboardTheme.AzureMountains)
            {
                if (ratio > 0 && chrome) DrawChromeProgress(c, ratio);
                if (style == DashboardTheme.AzureMountains && ratio > 0) DrawJadeFlow(c, ratio, t);
            }
            else if (ratio > 0)
                DrawRoundedPanel(c, 28, 239, 424 * (float)ratio, 13, 6, accent, Color.Transparent);
            Text(c, reset, chrome ? 29 : 30, 264, 400, 16, uiFamily, light && !chinese ? muted : ink, true);
        }

        var round = TokenText(data.RoundTokens);
        var total = TokenText(data.ChatTokenCount);
        var speed = data.OutputTokensPerSecond is { } rate && double.IsFinite(rate) ? $"{rate:0.#} tok/s" : "-- tok/s";
        if (chrome)
        {
            var labels = new[] { "本轮 Token", "聊天累计", "生成估速" };
            var values = new[] { round, total, speed };
            for (var i = 0; i < 3; i++)
            {
                var y = 308 + i * 52;
                Text(c, labels[i], 46, y, 100, 12, uiFamily, muted);
                Text(c, values[i], 149, y - 2, 99, 29, numberFamily, ink, true);
            }
            Text(c, "当前任务", 294, 309, 88, 11, uiFamily, muted);
            Text(c, data.TaskName ?? "等待新任务", 294, 325, 167, 19, uiFamily, ink, true);
            Status(c, data, 298, 352, uiFamily, accent, ink);
        }
        else
        {
            float labelY = style switch { DashboardTheme.WarmPaper => 310, DashboardTheme.AzureMountains => 299,
                DashboardTheme.CelestialGold => 311, _ => 289 };
            float valueY = labelY + 22;
            var xs = new[] { 29f, 185f, 332f };
            var labels = new[] { "本轮 Token", "聊天累计", "生成估速" };
            var values = new[] { round, total, speed };
            for (var i = 0; i < 3; i++)
            {
                Text(c, labels[i], xs[i], labelY, 120, 13, uiFamily, light && !chinese ? muted : ink, true);
                Text(c, values[i], xs[i] - 1, valueY, i == 2 ? 123 : 127, 30, numberFamily, ink, true);
            }
            var taskX = style == DashboardTheme.AzureMountains ? 73 : style == DashboardTheme.NeonReactor ? 39 : 29;
            var taskY = style == DashboardTheme.WarmPaper ? 395 : style == DashboardTheme.AzureMountains ? 380 : gold ? 390 : 377;
            Text(c, "当前任务", taskX, taskY, 120, 12, uiFamily, chinese ? ink : muted, true);
            Text(c, data.TaskName ?? "等待新任务", taskX, taskY + 19, style == DashboardTheme.NeonReactor ? 214 : 241,
                21, uiFamily, ink, true);
            Status(c, data, taskX + 6, taskY + 59, uiFamily, accent, ink);
        }
    }

    private void Status(FrameCanvas c, CodexSnapshot data, float x, float y,
        string family, Color accent, Color ink)
    {
        var (label, color) = data.TaskState switch
        {
            CodexTaskState.Running => ("执行中", Color.ParseHex("EF654A")),
            CodexTaskState.Waiting => ("等待确认", Color.ParseHex("D59A27")),
            CodexTaskState.Completed => ("已完成", Color.ParseHex("44B879")),
            CodexTaskState.Failed => ("已中止", Color.ParseHex("ED5959")),
            _ => ("准备就绪", accent)
        };
        c.Fill(color, new Oval(x, y, 5.7f));
        Text(c, label, x + 13, y - 7, 145, 15, family, color, true);
    }

    private void Hero(FrameCanvas c, string value, RectangleF box, string family,
        Color color, Color accent, bool glow)
    {
        var digits = value.TrimEnd('%');
        var template = WeeklyFontTemplate(family, true);
        var reference = TextMeasurer.MeasureBounds("88", new TextOptions(template));
        var number = TextMeasurer.MeasureBounds(digits, new TextOptions(template));
        var percent = TextMeasurer.MeasureBounds("%", new TextOptions(template));
        var numberScale = Math.Min(box.Width * .66f / reference.Width, box.Height / reference.Height);
        var percentScale = Math.Min(box.Width * .32f / percent.Width, box.Height * .7f / percent.Height);
        var numberWidth = number.Width * numberScale;
        var percentWidth = percent.Width * percentScale;
        var gap = box.Width * .02f;
        var fit = Math.Min(1, box.Width / (numberWidth + gap + percentWidth));
        numberWidth *= fit; percentWidth *= fit; gap *= fit;
        var numberHeight = (digits == "--" ? reference.Height : number.Height) * numberScale * fit;
        var percentHeight = percent.Height * percentScale * fit;
        var numberX = box.X + (box.Width - numberWidth - gap - percentWidth) / 2;
        var numberY = box.Bottom - numberHeight;
        var percentX = numberX + numberWidth + gap;
        var percentY = box.Bottom - percentHeight;
        if (glow)
        {
            Text(c, digits, numberX + 1, numberY + 2, numberWidth, numberHeight, family, accent.WithAlpha(.35f), true, true);
            Text(c, "%", percentX + 1, percentY + 2, percentWidth, percentHeight, family, accent.WithAlpha(.35f), true);
        }
        Text(c, digits, numberX, numberY, numberWidth, numberHeight, family, color, true, true);
        Text(c, "%", percentX, percentY, percentWidth, percentHeight, family, color, true);
    }

    // Fit actual glyph bounds, rather than a nominal font-size box, to the approved layout.
    private void Text(FrameCanvas c, string text, float x, float y, float width,
        float height, string family, Color color, bool bold = false, bool bottom = false)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        var fontStyle = family == "ChromeDisplay" ? FontStyle.BoldItalic : bold ? FontStyle.Bold : FontStyle.Regular;
        var metallic = family is "ChromeDisplay" or "GoldDisplay" or "JadeDisplay";
        var template = WeeklyFontTemplate(family, bold);
        // Long task names truncate, preserving readable type rather than shrinking to dust.
        var font = template.Family.CreateFont(height * 1.25f, fontStyle);
        if (text.Length > 14 && !text.Contains("重置") && !text.Contains("额度"))
            text = FitCustomText(text, font, width);
        var bounds = TextMeasurer.MeasureBounds(text, new TextOptions(template));
        var measuredHeight = text == "--" ? TextMeasurer.MeasureBounds("88", new TextOptions(template)).Height : bounds.Height;
        var scale = Math.Min(width / Math.Max(1, bounds.Width), height / Math.Max(1, measuredHeight));
        font = template.Family.CreateFont(100 * scale, fontStyle);
        bounds = TextMeasurer.MeasureBounds(text, new TextOptions(font));
        var offsetY = text == "--" ? (height - bounds.Height) / 2 : bottom ? height - bounds.Height : 0;
        var position = new PointF(x - bounds.X, y + offsetY - bounds.Y);
        if (metallic && color.A == 255)
        {
            var stops = family switch
            {
                "ChromeDisplay" => new[] { new ColorStop(0, Color.ParseHex("FAFEFF")), new ColorStop(.48f, Color.ParseHex("E4EAF2")), new ColorStop(.72f, Color.ParseHex("9A9EAA")), new ColorStop(.95f, Color.ParseHex("FFE3B1")), new ColorStop(1, Color.White) },
                "GoldDisplay" => new[] { new ColorStop(0, Color.ParseHex("FFF9D1")), new ColorStop(.45f, Color.ParseHex("FFEBA1")), new ColorStop(.8f, Color.ParseHex("E8B557")), new ColorStop(1, Color.ParseHex("FFF0AF")) },
                _ => new[] { new ColorStop(0, Color.ParseHex("10272B")), new ColorStop(.55f, Color.ParseHex("08191C")), new ColorStop(1, Color.ParseHex("195453")) }
            };
            c.DrawGradientText(text, font, position, y, y + height, stops);
        }
        else c.DrawText(text, font, color, position);
    }

    private SixLabors.Fonts.Font WeeklyFontTemplate(string family, bool bold)
    {
        var fontStyle = family == "ChromeDisplay" ? FontStyle.BoldItalic : bold ? FontStyle.Bold : FontStyle.Regular;
        var metallic = family is "ChromeDisplay" or "GoldDisplay" or "JadeDisplay";
        var key = family + ":" + bold;
        if (!_weeklyFonts.TryGetValue(key, out var template))
        {
            var fontFile = family is "LandscapeKai" or "JadeDisplay" ? "LXGWWenKai-Medium.ttf" :
                family == "ThemeSerif" ? "SourceHanSerifSC-Heavy.ttf" :
                family == "Microsoft YaHei UI" && bold ? "NotoSansSC-Bold.otf" : null;
            var fontFamily = fontFile is not null
                ? _bundledThemeFonts.Add(System.IO.Path.Combine(AppContext.BaseDirectory, "assets", "fonts", fontFile))
                : FindFont(family == "ChromeDisplay" ? "Arial" : metallic ? "Arial Black" : family, "Microsoft YaHei UI", "Arial");
            template = fontFamily.CreateFont(100, fontStyle);
            _weeklyFonts[key] = template;
        }
        return template;
    }

    private void DrawChromeProgress(FrameCanvas c, double ratio)
    {
        const string art = "chrome";
        var amount = (int)Math.Round(Math.Clamp(ratio, 0, 1) * 1000);
        if (!_weeklyProgress.TryGetValue(art, out var cached) || cached.Amount != amount)
        {
            cached.Mask?.Dispose();
            var mask = WeeklyArt(art + "-active.png").Clone();
            mask.ProcessPixelRows(rows =>
            {
                for (var y = 0; y < rows.Height; y++)
                {
                    var row = rows.GetRowSpan(y);
                    for (var x = 0; x < row.Length; x++)
                    {
                        if (y is < 237 or >= 255 || x < 23 || x >= 23 + 434 * ratio)
                            row[x] = default;
                    }
                }
            });
            _weeklyProgress[art] = cached = (amount, mask);
        }
        c.DrawImage(cached.Mask, 1f);
    }

    private RasterImage WeeklyArt(string name)
    {
        if (_weeklyArt.TryGetValue(name, out var image)) return image;
        var path = System.IO.Path.Combine(AppContext.BaseDirectory, "assets", "themes", name);
        using var original = RasterImage.Load(path);
        image = original.Resize(480, 480);
        _weeklyArt[name] = image;
        return image;
    }

    internal static string TokenText(long? tokens) => tokens is null ? "--" : tokens >= 1_000_000
        ? $"{tokens / 1_000_000d:0.##}M" : tokens >= 1000 ? $"{tokens / 1000d:0.#}K" : tokens.Value.ToString();

    private static string WeeklyResetText(DateTimeOffset? reset)
    {
        if (reset is null) return "重置时间未知";
        var left = reset.Value - DateTimeOffset.Now;
        if (left <= TimeSpan.Zero) return "等待额度刷新";
        return left.TotalDays >= 1 ? $"{left.Days}天 {left.Hours:00}小时后重置" :
            left.TotalHours >= 1 ? $"{(int)left.TotalHours}小时 {left.Minutes:00}分后重置" : $"{Math.Max(1, left.Minutes)}分钟后重置";
    }
}

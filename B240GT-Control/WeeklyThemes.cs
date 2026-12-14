namespace B240GTControl;

internal static class WeeklyThemes
{
    public static int RoundPercent(double remaining) => double.IsFinite(remaining)
        ? (int)Math.Round(Math.Clamp(remaining, 0, 100), MidpointRounding.AwayFromZero)
        : 0;

    public static string PercentText(bool available, double remaining) =>
        available && remaining is >= 0 and <= 100 ? $"{RoundPercent(remaining)}%" : "--%";

    public static DashboardTheme Normalize(DashboardTheme theme) =>
        BuiltInThemeCatalog.Contains(theme) ? theme : DashboardTheme.WarmPaper;

    public static bool IsAvailable(CodexSnapshot? snapshot) =>
        snapshot is { HasWeeklyQuota: true, HasFiveHourQuota: false };

    public static string AvailabilityText(CodexSnapshot? snapshot) => snapshot?.HasFiveHourQuota == true
        ? "检测到5小时额度，此每周主题不可用（5小时版后续提供）"
        : snapshot?.HasWeeklyQuota == true ? "已识别每周额度 · 可用" : "等待每周额度数据";
}

namespace B240GTControl;

// Numeric values are persisted in dashboard-settings.json, including old themes.
internal enum DashboardTheme
{
    Orbital,
    Editorial,
    Liquid,
    Midnight,
    Aurora,
    Terminal,
    Focus,
    Custom,
    WeeklyPoster,
    WeeklyMidnight,
    BentoMocha,
    GlanceAmber,
    PrimerPulse,
    SignalSlash,
    Obsidian,
    Paper,
    Tidal,
    WarmPaper,
    NeonReactor,
    SolarChrome,
    AzureMountains,
    CelestialGold
}

internal static class BuiltInThemeCatalog
{
    public static IReadOnlyList<(string Name, DashboardTheme Theme, string Description)> All { get; } =
    [
        ("暖白极简", DashboardTheme.WarmPaper, "暖白大数字主题 · 每周额度"),
        ("霓虹反应堆", DashboardTheme.NeonReactor, "蓝紫能量环与金属装甲 · 每周额度"),
        ("橙银流光", DashboardTheme.SolarChrome, "橙色分段进度与镜面金属 · 每周额度"),
        ("青绿山水", DashboardTheme.AzureMountains, "青绿山水、玉石进度与霞鹜文楷 · 每周额度"),
        ("玄金天象", DashboardTheme.CelestialGold, "金色浑天仪、星空与祥云 · 每周额度")
    ];

    public static int Count => All.Count;
    public static bool Contains(DashboardTheme theme)
    {
        for (var i = 0; i < Count; i++)
            if (All[i].Theme == theme) return true;
        return false;
    }
}

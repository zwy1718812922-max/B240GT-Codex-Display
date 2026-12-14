namespace B240GTControl;

internal static class QuotaStatus
{
    public static string Describe(CodexSnapshot? snapshot)
    {
        if (snapshot is not { HasQuota: true })
            return snapshot?.LastOnlineError is null ? "● 等待额度数据" : "● 在线刷新失败 · 暂无可用额度";
        var source = snapshot.UsingCachedQuota ? "沿用上次额度" : snapshot.QuotaSource ?? "额度";
        var suffix = snapshot.LastOnlineError is null ? "" : " · 在线刷新失败";
        return $"● {source} · {snapshot.UpdatedAt.ToLocalTime():MM-dd HH:mm:ss}{suffix}";
    }

    public static string Details(CodexSnapshot? snapshot)
    {
        static string Stamp(DateTimeOffset? time) => time?.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss") ?? "暂无";
        return string.Join(Environment.NewLine,
            $"最近会话事件　{Stamp(snapshot?.LastLogAt)}",
            $"额度采集时间　{Stamp(snapshot?.HasQuota == true ? snapshot.UpdatedAt : null)}",
            $"额度来源　{snapshot?.QuotaSource ?? "暂无"}",
            $"最近在线成功　{Stamp(snapshot?.LastOnlineSuccessAt)}",
            $"在线刷新错误　{snapshot?.LastOnlineError ?? "无"}");
    }
}


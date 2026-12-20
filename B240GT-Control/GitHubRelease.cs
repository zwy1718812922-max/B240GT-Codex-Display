using System.Text.Json;

namespace B240GTControl;

internal static class GitHubRelease
{
    private const string Repository = "zwy1718812922-max/B240GT-Codex-Display";
    internal const string Page = "https://github.com/" + Repository + "/releases/latest";
    private static readonly HttpClient Client = new() { Timeout = TimeSpan.FromSeconds(12) };

    internal static Version Parse(string json)
    {
        using var response = JsonDocument.Parse(json);
        var root = response.RootElement;
        if (root.GetProperty("draft").GetBoolean() || root.GetProperty("prerelease").GetBoolean() ||
            !Version.TryParse(root.GetProperty("tag_name").GetString()?.TrimStart('v', 'V'), out var version)
            || version.Build < 0) throw new InvalidDataException("无效的发布版本");
        return version;
    }

    public static async Task<Version> LatestAsync()
    {
        using var request = new HttpRequestMessage(HttpMethod.Get,
            "https://api.github.com/repos/" + Repository + "/releases/latest");
        request.Headers.UserAgent.ParseAdd("B240GT-Control/" + AppPaths.Version);
        using var response = await Client.SendAsync(request);
        response.EnsureSuccessStatusCode();
        return Parse(await response.Content.ReadAsStringAsync());
    }
}

using System.Net;
using System.Net.Http;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text.RegularExpressions;
using System.Threading;

namespace MinecraftTouch.Services;

[DataContract]
internal sealed class ReleaseInfo
{
    [DataMember(Name = "tag_name")] public string Tag { get; set; } = "";
    [DataMember(Name = "html_url")] public string Url { get; set; } = "";
    [DataMember(Name = "body")] public string Notes { get; set; } = "";
    [DataMember(Name = "draft")] public bool Draft { get; set; }
    [DataMember(Name = "prerelease")] public bool Prerelease { get; set; }
}
internal sealed record UpdateResult(bool Available, string Message, string? Url = null, string? Notes = null);
internal static class UpdateService
{
    public const string ReleasesUrl = "https://github.com/adorable0127/MinecraftTouch/releases";
    public const string ApiUrl = "https://api.github.com/repos/adorable0127/MinecraftTouch/releases/latest";
    private static readonly HttpClient Client = CreateClient();
    private static HttpClient CreateClient()
    {
        ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(15), MaxResponseContentBufferSize = 2 * 1024 * 1024 };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("MinecraftTouch/" + App.Version);
        client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        client.DefaultRequestHeaders.Add("X-GitHub-Api-Version", "2022-11-28");
        return client;
    }
    // Stable tags only; compare numeric components, never lexical strings (1.10 > 1.9).
    internal static Version? ParseStableVersion(string? tag)
    {
        var match = Regex.Match(tag?.Trim() ?? "", @"^[vV]?(\d+)\.(\d+)\.(\d+)(?:\.(\d+))?(?:\+[0-9A-Za-z.-]+)?$");
        if (!match.Success) return null;
        var values = new int[4];
        for (var i = 0; i < 4; i++)
            if (match.Groups[i + 1].Success && !int.TryParse(match.Groups[i + 1].Value, out values[i])) return null;
        return new Version(values[0], values[1], values[2], values[3]);
    }
    internal static bool IsReleaseUrl(string? url) => Uri.TryCreate(url, UriKind.Absolute, out var uri) &&
        uri.Scheme == "https" && uri.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase) &&
        uri.AbsolutePath.StartsWith("/adorable0127/MinecraftTouch/releases/", StringComparison.OrdinalIgnoreCase);
    public static async Task<UpdateResult> CheckAsync(CancellationToken token)
    {
        try
        {
            using var response = await Client.GetAsync(ApiUrl, token);
            if (response.StatusCode == HttpStatusCode.NotFound) return new(false, "尚无正式发行版，或仓库暂时不可访问。");
            if (response.StatusCode == HttpStatusCode.Forbidden || (int)response.StatusCode == 429)
                return new(false, "GitHub 暂时限制了请求，请稍后再试。");
            response.EnsureSuccessStatusCode();
            using var stream = await response.Content.ReadAsStreamAsync();
            var release = new DataContractJsonSerializer(typeof(ReleaseInfo)).ReadObject(stream) as ReleaseInfo;
            var version = ParseStableVersion(release?.Tag);
            if (release == null || release.Draft || release.Prerelease || version == null)
                return new(false, "发行版本号无法识别，请前往发布页查看。");
            if (version.CompareTo(ParseStableVersion(App.Version)) <= 0) return new(false, $"当前版本 {App.Version} 已是最新正式版。");
            return new(true, $"发现新版本 {release.Tag}，当前为 {App.Version}。",
                IsReleaseUrl(release.Url) ? release.Url : ReleasesUrl, release.Notes);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (OperationCanceledException) { return new(false, "检查更新超时，请检查网络后重试。"); }
        catch (Exception ex) { AppLog.Write("检查更新失败：" + ex); return new(false, "无法检查更新，请检查网络后重试。"); }
    }
}

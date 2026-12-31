using System.Net;
using System.Net.Http;

namespace InputHack;

/// <summary>
/// GitHub Releases API에서 릴리스 목록 JSON을 가져온다.
/// 실패 원인(오프라인·시간 초과·요청 한도 초과·HTTP 오류)은 화면에 바로 보여 줄 한국어 문구로 바꿔 던진다.
/// </summary>
internal static class ReleaseHistoryClient
{
    public const string ReleasesApiUrl = "https://api.github.com/repos/leehee16/input-hack/releases?per_page=20";
    public const string ReleasesPageUrl = "https://github.com/leehee16/input-hack/releases";

    private static readonly HttpClient Http = CreateHttpClient();

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("TabWindow");
        client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return client;
    }

    public static async Task<string> FetchReleasesJsonAsync(CancellationToken cancellationToken)
    {
        try
        {
            using HttpResponseMessage response = await Http.GetAsync(ReleasesApiUrl, cancellationToken)
                .ConfigureAwait(false);
            if (response.IsSuccessStatusCode)
                return await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);

            throw new ReleaseHistoryFetchException(IsRateLimited(response)
                ? "GitHub 요청 한도를 초과했습니다. 잠시 후 다시 시도하거나 GitHub 릴리스 페이지에서 확인해 주세요."
                : $"릴리스 정보를 불러오지 못했습니다. (HTTP {(int)response.StatusCode})");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            throw new ReleaseHistoryFetchException(
                "응답 시간이 초과되었습니다. 네트워크 상태를 확인한 뒤 다시 시도해 주세요.");
        }
        catch (HttpRequestException)
        {
            throw new ReleaseHistoryFetchException(
                "인터넷에 연결할 수 없어 릴리스 정보를 불러오지 못했습니다. 네트워크 상태를 확인해 주세요.");
        }
    }

    internal static bool IsRateLimited(HttpResponseMessage response)
    {
        if (response.StatusCode == HttpStatusCode.TooManyRequests)
            return true;
        if (response.StatusCode != HttpStatusCode.Forbidden)
            return false;
        if (response.Headers.TryGetValues("X-RateLimit-Remaining", out IEnumerable<string>? values))
            return string.Equals(values.FirstOrDefault()?.Trim(), "0", StringComparison.Ordinal);
        return response.Headers.Contains("Retry-After");
    }
}

internal sealed class ReleaseHistoryFetchException(string message) : Exception(message);

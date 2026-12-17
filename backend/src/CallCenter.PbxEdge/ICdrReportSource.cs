using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.Extensions.Options;

namespace CallCenter.PbxEdge;

/// <summary>
/// Fetches raw CDR report rows from 3CX. In-process now; a remote edge adapter
/// can serve the same contract from the PBX network when the ingest job runs
/// serverless.
/// </summary>
public interface ICdrReportSource
{
    Task<IReadOnlyList<JsonElement>> FetchRowsAsync(
        DateTime fromUtc,
        DateTime toUtc,
        int pageSize,
        int maxPages,
        CancellationToken ct);
}

public sealed class ThreeCxCdrReportSource(
    ThreeCxTokenProvider tokens,
    IHttpClientFactory httpClientFactory,
    IOptions<TelephonyOptions> telephony,
    ILogger<ThreeCxCdrReportSource> logger) : ICdrReportSource
{
    public async Task<IReadOnlyList<JsonElement>> FetchRowsAsync(
        DateTime fromUtc,
        DateTime toUtc,
        int pageSize,
        int maxPages,
        CancellationToken ct)
    {
        if (!telephony.Value.IsConfigured)
        {
            logger.LogWarning("CDR report source is not configured.");
            return [];
        }

        var token = await tokens.GetAsync(forceRefresh: false, ct);
        var all = new List<JsonElement>();
        var refreshed = false;
        var clampedPageSize = Math.Clamp(
            pageSize,
            AppLimits.ListPageSizeMinimum,
            AppLimits.CdrPageSizeMaximum);

        for (var page = 0; page < maxPages; page++)
        {
            var skip = page * clampedPageSize;
            var url =
                $"https://{telephony.Value.NormalizedHost}/xapi/v1/ReportCallLogData/" +
                $"Pbx.GetCallLogData(periodFrom={Utc(fromUtc)},periodTo={Utc(toUtc)}," +
                "sourceType=0,sourceFilter='',destinationType=0,destinationFilter=''," +
                "callsType=0,callTimeFilterType=0," +
                "callTimeFilterFrom='00:00:00',callTimeFilterTo='23:59:59',hidePcalls=true)" +
                $"?$top={clampedPageSize}&$skip={skip}";

            using var response = await SendAsync(url, token, ct);
            if (response.StatusCode == HttpStatusCode.Unauthorized && !refreshed)
            {
                logger.LogDebug("CDR report returned 401; refreshing the 3CX token and retrying once.");
                refreshed = true;
                all.Clear();
                token = await tokens.RefreshIfCurrentAsync(token, ct);
                page = -1;
                continue;
            }

            var body = await response.Content.ReadAsStringAsync(ct);
            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning(
                    "CDR report returned {Status}: {Body}",
                    (int)response.StatusCode,
                    body.Length > AppLimits.MaxErrorPreviewLength
                        ? body[..AppLimits.MaxErrorPreviewLength]
                        : body);
                return all;
            }

            using var document = JsonDocument.Parse(body);
            if (!document.RootElement.TryGetProperty("value", out var value)
                || value.ValueKind != JsonValueKind.Array)
            {
                return all;
            }

            var pageRows = 0;
            foreach (var item in value.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.Object)
                {
                    all.Add(item.Clone());
                    pageRows++;
                }
            }

            if (pageRows < clampedPageSize)
            {
                break;
            }
        }

        return all;
    }

    private async Task<HttpResponseMessage> SendAsync(
        string url,
        string token,
        CancellationToken ct)
    {
        using var client = httpClientFactory.CreateClient("threecx");
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        return await client.SendAsync(request, ct);
    }

    private static string Utc(DateTime value) =>
        value.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);
}

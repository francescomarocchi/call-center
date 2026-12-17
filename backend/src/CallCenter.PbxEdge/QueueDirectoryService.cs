using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using CallCenter.Contracts;
using Microsoft.Extensions.Options;

namespace CallCenter.PbxEdge;

/// <summary>An agent currently configured on a 3CX queue.</summary>
public sealed record PbxQueueAgent(string Number, string Name, string SkillGroup);

/// <summary>A 3CX queue together with its agent list, read live from XAPI.</summary>
public sealed record PbxQueue(string Id, string Number, string Name, IReadOnlyList<PbxQueueAgent> Agents);

/// <summary>An extension defined on the PBX (the participant pick list).</summary>
public sealed record PbxExtension(string Number, string Name);

/// <summary>One participant requested by the operator when saving a queue.</summary>
public sealed record QueueAgentSelection(string Number, string? SkillGroup = null);

public sealed class QueueNotFoundException(string queueNumber)
    : Exception($"Queue {queueNumber} was not found on the PBX.")
{
    public string QueueNumber { get; } = queueNumber;
}

public sealed class QueueAgentValidationException(IReadOnlyDictionary<string, string[]> errors)
    : Exception("The queue participants are not valid.")
{
    public IReadOnlyDictionary<string, string[]> Errors { get; } = errors;
}

public interface IQueueDirectoryService
{
    /// <summary>Queues with their agents, as currently configured on the PBX.</summary>
    Task<IReadOnlyList<PbxQueue>> ListQueuesAsync(CancellationToken ct);

    /// <summary>Extensions defined on the PBX, used as the participant pick list.</summary>
    Task<IReadOnlyList<PbxExtension>> ListExtensionsAsync(CancellationToken ct);

    /// <summary>
    /// Replaces the queue agent list on the PBX. XAPI has no add/remove
    /// operation: a collection PATCH must always carry the complete list.
    /// </summary>
    Task<PbxQueue> SetQueueAgentsAsync(
        string queueNumber,
        IReadOnlyList<QueueAgentSelection> agents,
        CancellationToken ct);
}

/// <summary>
/// Queue membership through 3CX XAPI. Every read goes to the PBX: the
/// configured list is never cached or stored locally, so the configuration
/// screen always shows what 3CX currently has.
/// </summary>
public sealed class QueueDirectoryService(
    ThreeCxTokenProvider tokens,
    IHttpClientFactory httpClientFactory,
    IOptions<TelephonyOptions> options,
    ILogger<QueueDirectoryService> logger) : IQueueDirectoryService
{
    // XAPI applies PATCH as a full replacement of the Agents collection, so
    // concurrent writes would silently drop each other's participants.
    private readonly SemaphoreSlim _writeLock = new(1, 1);

    public async Task<IReadOnlyList<PbxQueue>> ListQueuesAsync(CancellationToken ct)
    {
        var body = await SendAsync(
            HttpMethod.Get,
            "/xapi/v1/Queues?$expand=Agents&$select=Id,Number,Name,Agents",
            null,
            ct);

        using var document = JsonDocument.Parse(body);
        if (!document.RootElement.TryGetProperty("value", out var value)
            || value.ValueKind != JsonValueKind.Array)
        {
            throw new ThreeCxException("3CX returned an unexpected queue list.");
        }

        var queues = new List<PbxQueue>();
        foreach (var item in value.EnumerateArray())
        {
            queues.Add(ReadQueue(item, ReadAgents(item)));
        }

        return queues
            .OrderBy(x => x.Number, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public async Task<IReadOnlyList<PbxExtension>> ListExtensionsAsync(CancellationToken ct)
    {
        var filter = Uri.EscapeDataString("Type eq 'Extension'");
        var body = await SendAsync(
            HttpMethod.Get,
            $"/xapi/v1/Peers?$filter={filter}&$select=Number,Name",
            null,
            ct);

        using var document = JsonDocument.Parse(body);
        if (!document.RootElement.TryGetProperty("value", out var value)
            || value.ValueKind != JsonValueKind.Array)
        {
            throw new ThreeCxException("3CX returned an unexpected extension list.");
        }

        return value.EnumerateArray()
            .Select(item => new PbxExtension(
                ReadString(item, "Number"),
                ReadString(item, "Name")))
            .Where(x => !string.IsNullOrWhiteSpace(x.Number))
            .OrderBy(x => x.Number, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public async Task<PbxQueue> SetQueueAgentsAsync(
        string queueNumber,
        IReadOnlyList<QueueAgentSelection> agents,
        CancellationToken ct)
    {
        var normalizedNumber = queueNumber.Trim();
        if (normalizedNumber.Length == 0)
        {
            throw new QueueNotFoundException(queueNumber);
        }

        await _writeLock.WaitAsync(ct);
        try
        {
            var queue = await FindQueueAsync(normalizedNumber, ct)
                ?? throw new QueueNotFoundException(normalizedNumber);

            var extensions = await ListExtensionsAsync(ct);
            var known = extensions
                .ToDictionary(x => x.Number, x => x, StringComparer.OrdinalIgnoreCase);
            var current = await ReadQueueAgentsAsync(queue.Id, ct);
            var currentSkillGroups = current
                .ToDictionary(x => x.Number, x => x.SkillGroup, StringComparer.OrdinalIgnoreCase);

            var selections = new List<PbxQueueAgent>();
            var errors = new Dictionary<string, string[]>();
            foreach (var selection in agents)
            {
                var number = selection.Number.Trim();
                if (number.Length == 0)
                {
                    errors["agents"] = ["Participant numbers cannot be empty."];
                    break;
                }

                if (!known.ContainsKey(number))
                {
                    errors["agents"] =
                        [$"Extension {number} is not defined on the PBX."];
                    break;
                }

                if (selections.Any(x => string.Equals(x.Number, number, StringComparison.OrdinalIgnoreCase)))
                {
                    continue;
                }

                var skillGroup = !string.IsNullOrWhiteSpace(selection.SkillGroup)
                    ? selection.SkillGroup.Trim()
                    : currentSkillGroups.GetValueOrDefault(number, string.Empty);

                selections.Add(new PbxQueueAgent(
                    number,
                    known[number].Name,
                    skillGroup));
            }

            if (errors.Count > 0)
            {
                throw new QueueAgentValidationException(errors);
            }

            var payload = JsonSerializer.Serialize(new
            {
                Agents = selections.Select(x => new
                {
                    x.Number,
                    x.SkillGroup,
                }),
            });

            await SendAsync(
                HttpMethod.Patch,
                $"/xapi/v1/Queues({Uri.EscapeDataString(queue.Id)})",
                payload,
                ct);

            var updated = await ReadQueueAgentsAsync(queue.Id, ct);
            logger.LogInformation(
                "3CX queue {QueueNumber} ({QueueId}) agents set to [{Agents}].",
                queue.Number,
                queue.Id,
                string.Join(", ", updated.Select(x => x.Number)));

            return queue with { Agents = updated };
        }
        finally
        {
            _writeLock.Release();
        }
    }

    private async Task<PbxQueue?> FindQueueAsync(string queueNumber, CancellationToken ct)
    {
        var filter = Uri.EscapeDataString($"Number eq '{EscapeOData(queueNumber)}'");
        var body = await SendAsync(
            HttpMethod.Get,
            $"/xapi/v1/Queues?$filter={filter}&$select=Id,Number,Name&$top=1",
            null,
            ct);

        using var document = JsonDocument.Parse(body);
        if (!document.RootElement.TryGetProperty("value", out var value)
            || value.ValueKind != JsonValueKind.Array
            || value.GetArrayLength() == 0)
        {
            return null;
        }

        var item = value[0];
        return ReadQueue(item, []);
    }

    private async Task<IReadOnlyList<PbxQueueAgent>> ReadQueueAgentsAsync(
        string queueId,
        CancellationToken ct)
    {
        var body = await SendAsync(
            HttpMethod.Get,
            $"/xapi/v1/Queues({Uri.EscapeDataString(queueId)})/Agents",
            null,
            ct);

        using var document = JsonDocument.Parse(body);
        if (!document.RootElement.TryGetProperty("value", out var value)
            || value.ValueKind != JsonValueKind.Array)
        {
            throw new ThreeCxException("3CX returned an unexpected queue agent list.");
        }

        return value.EnumerateArray()
            .Select(ReadAgent)
            .Where(x => !string.IsNullOrWhiteSpace(x.Number))
            .ToList();
    }

    private async Task<string> SendAsync(
        HttpMethod method,
        string path,
        string? jsonBody,
        CancellationToken ct)
    {
        var telephony = options.Value;
        if (!telephony.IsConfigured)
        {
            throw new ThreeCxException("3CX is not configured.");
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromMilliseconds(telephony.RequestTimeoutMs));

        var token = await tokens.GetAsync(forceRefresh: false, timeout.Token);
        var response = await SendOnceAsync(
            method,
            path,
            jsonBody,
            token,
            telephony,
            timeout.Token);
        try
        {
            if (response.StatusCode == System.Net.HttpStatusCode.Unauthorized)
            {
                token = await tokens.RefreshIfCurrentAsync(token, timeout.Token);
                response.Dispose();
                response = await SendOnceAsync(
                    method,
                    path,
                    jsonBody,
                    token,
                    telephony,
                    timeout.Token);
            }

            var body = await response.Content.ReadAsStringAsync(timeout.Token);
            if (!response.IsSuccessStatusCode)
            {
                throw new ThreeCxException(
                    $"3CX XAPI {method} {path} failed ({(int)response.StatusCode})"
                    + Preview(body),
                    (int)response.StatusCode);
            }

            return body;
        }
        finally
        {
            response.Dispose();
        }
    }

    private async Task<HttpResponseMessage> SendOnceAsync(
        HttpMethod method,
        string path,
        string? jsonBody,
        string token,
        TelephonyOptions telephony,
        CancellationToken ct)
    {
        var client = httpClientFactory.CreateClient("threecx");
        using var request = new HttpRequestMessage(
            method,
            $"https://{telephony.NormalizedHost}{path}");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        if (jsonBody is not null)
        {
            request.Content = new StringContent(jsonBody, Encoding.UTF8, "application/json");
        }

        return await client.SendAsync(request, ct);
    }

    private static PbxQueue ReadQueue(JsonElement item, IReadOnlyList<PbxQueueAgent> agents) =>
        new(
            ReadId(item),
            ReadString(item, "Number"),
            ReadString(item, "Name"),
            agents);

    private static IReadOnlyList<PbxQueueAgent> ReadAgents(JsonElement item)
    {
        if (!item.TryGetProperty("Agents", out var agents)
            || agents.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        return agents.EnumerateArray()
            .Select(ReadAgent)
            .Where(x => !string.IsNullOrWhiteSpace(x.Number))
            .ToList();
    }

    private static PbxQueueAgent ReadAgent(JsonElement agent) =>
        new(
            ReadString(agent, "Number"),
            ReadString(agent, "Name"),
            ReadString(agent, "SkillGroup"));

    private static string ReadId(JsonElement item) =>
        item.TryGetProperty("Id", out var id)
            ? id.ValueKind == JsonValueKind.Number
                ? id.GetRawText()
                : id.GetString() ?? string.Empty
            : string.Empty;

    private static string ReadString(JsonElement item, string property) =>
        item.TryGetProperty(property, out var value)
            ? value.ToString()
            : string.Empty;

    private static string EscapeOData(string value) =>
        value.Replace("'", "''", StringComparison.Ordinal);

    private static string Preview(string body)
    {
        var trimmed = body.Trim();
        if (trimmed.Length == 0 || trimmed.StartsWith('<'))
        {
            return string.Empty;
        }

        return $": {trimmed[..Math.Min(trimmed.Length, AppLimits.MaxErrorPreviewLength)]}";
    }
}

#nullable disable
// 3CX Call Flow Designer (CFD) script for the incoming-call consent flow.
//
// This file is NOT part of the CallCenter.Core project: it compiles against the
// 3CX CallFlow/TCX assemblies on the PBX. It is kept next to the API because the
// two halves implement the same contract (see README.md in this folder).
//
// Deploy by pasting this file into the CFD project and rebuilding it; changing
// it here does not update a running PBX.
using CallFlow;
using System;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using TCX.Configuration;
using TCX.PBXAPI;

namespace CrmRouting
{
    public class SimpleRoute : ScriptBase<SimpleRoute>
    {
        // Temporary Cloudflare tunnel used by the current PBX flow. Replace only
        // the origin with the stable API host; the path stays /api/prompts.
        const string PromptUrl = "https://restrictions-illinois-rural-modified.trycloudflare.com/api/prompts";

        static readonly string[] Options = { "201", "202" };

        // Standard Call Queue used only as a fallback.
        // No DID, no inbound rule: the script routes to it internally.
        const string FallbackQueueDN = "805";

        const int PromptTimeoutMs = 30000;
        const int RouteTimeoutSeconds = 30;

        static readonly HttpClient Http = new HttpClient
        {
            Timeout = TimeSpan.FromMilliseconds(PromptTimeoutMs + 5000)
        };

        static string[] GetAvailableExtensions(PhoneSystem ps)
        {
            return ps.GetExtensions()
                .Where(dn => dn.IsRegistered)                 // only currently registered ones
                .Select(dn => dn.Number)
                .Where(number => !string.IsNullOrWhiteSpace(number))
                .Distinct()
                .OrderBy(number => number, StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }

        public override async void Start()
        {
            await Task.Run(async () =>
            {
                bool completed = true;
                using (var cts = new CancellationTokenSource())
                {
                    MyCall.OnTerminated += () => cts.Cancel();

                    try
                    {
                        var ps = MyCall.PS as PhoneSystem;
                        var caller = MyCall.Caller?.CallerID;
                        MyCall.Trace($"Incoming call from {caller} on {MyCall.DN}");
                        var extensions = GetAvailableExtensions(ps);

                        // Answer on the RoutePoint and play MOH while the
                        // operator chooses. The call is not in the queue yet.
                        await StartMusicOnHoldAsync(ps);

                        string answer = null;
                        try
                        {
                            answer = await AskForExtensionAsync(caller, extensions);
                        }
                        catch (OperationCanceledException)
                        {
                            MyCall.Trace("Caller hung up while waiting for the operator");
                            completed = false;
                            return;
                        }
                        catch (Exception ex)
                        {
                            MyCall.Error($"Prompt API error: {ex.Message}");
                        }

                        DN target = null;
                        if (!string.IsNullOrWhiteSpace(answer))
                        {
                            target = ps.GetDNByNumber(answer);
                            if (target == null)
                                MyCall.Error($"Extension {answer} not found");
                        }

                        if (target == null)
                        {
                            MyCall.Trace($"No valid answer, routing to fallback queue {FallbackQueueDN}");
                            target = ps.GetDNByNumber(FallbackQueueDN);
                        }

                        if (target == null)
                        {
                            MyCall.Error($"Fallback queue {FallbackQueueDN} not found");
                            completed = false;
                            return;
                        }

                        if (!await TryRouteAsync(target, RouteTimeoutSeconds))
                        {
                            // The chosen intern did not answer. Try the queue.
                            if (target.Number != FallbackQueueDN)
                            {
                                var queue = ps.GetDNByNumber(FallbackQueueDN);
                                completed = queue != null
                                    && await TryRouteAsync(queue, RouteTimeoutSeconds);
                            }
                            else
                            {
                                completed = false;
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        MyCall.Error($"Script error: {ex}");
                        completed = false;
                    }
                    finally
                    {
                        MyCall.Return(completed);
                    }
                }
            });
        }

        async Task StartMusicOnHoldAsync(PhoneSystem ps)
        {
            try
            {
                // Required to play audio: the RoutePoint answers the call.
                await MyCall.AssureMedia();

                var moh = ps.GetParameterValue("PARK_MOH_SOURCE");
                if (string.IsNullOrWhiteSpace(moh))
                    moh = ps.GetParameterValue("MUSICONHOLDFILE");

                if (!string.IsNullOrWhiteSpace(moh))
                    MyCall.SetBackgroundAudio(true, new[] { moh });
            }
            catch (Exception ex)
            {
                // Routing still works even if MOH cannot start.
                MyCall.Error($"Unable to start MOH: {ex.Message}");
            }
        }

        async Task<bool> TryRouteAsync(DN target, int timeoutSeconds)
        {
            try
            {
                var result = await MyCall.RouteToAsync(new RouteRequest
                {
                    RouteTarget = new DestinationStruct(target),
                    TimeOut = TimeSpan.FromSeconds(timeoutSeconds)
                });

                MyCall.Trace($"RouteTo {target.Number} result: {result}");
                return true;
            }
            catch (OperationFailed ex)
            {
                MyCall.Error($"Routing to {target.Number} failed: {ex.TheResult}");
                return false;
            }
        }

        async Task<string> AskForExtensionAsync(string caller, string[] extensions)
        {
            // Diagnostic only: try both documented/undocumented history ids.
            // Reflection keeps this script compiling even if a member does not exist.
            string chid = null;
            try
            {
                var callerObject = MyCall?.Caller;
                if (callerObject != null)
                {
                    var indexer = callerObject.GetType()
                        .GetProperties()
                        .FirstOrDefault(p => p.GetIndexParameters().Length == 1
                            && p.GetIndexParameters()[0].ParameterType == typeof(string));
                    if (indexer != null)
                        chid = indexer.GetValue(callerObject, new object[] { "chid" })?.ToString();
                }
            }
            catch { }

            string historyId = null;
            var historyProperties = new JObject();
            try
            {
                var myCall = MyCall;
                if (myCall != null)
                {
                    foreach (var property in myCall.GetType()
                        .GetProperties(BindingFlags.Public | BindingFlags.Instance)
                        .Where(p => p.Name.IndexOf("History", StringComparison.OrdinalIgnoreCase) >= 0))
                    {
                        object value = null;
                        try { value = property.GetValue(myCall); } catch { }
                        historyProperties[property.Name] = value?.ToString() ?? "<null>";
                        if (property.Name.Equals("HistoryID", StringComparison.OrdinalIgnoreCase))
                            historyId = value?.ToString();
                    }
                }
            }
            catch { }

            MyCall.Trace($"History ids: chid={chid ?? "<null>"} historyId={historyId ?? "<null>"} props={historyProperties.ToString(Formatting.None)}");

            var payload = new JObject
            {
                ["title"] = "Chiamata in ingresso",
                ["question"] = $"Da {caller}. A quale interno inoltro?",
                ["options"] = new JArray(extensions),
                ["timeoutMs"] = PromptTimeoutMs,
                ["meta"] = new JObject
                {
                    ["callId"] = Guid.NewGuid().ToString("N"),
                    ["caller"] = caller,
                    ["dn"] = MyCall.DN?.Number,
                    ["chid"] = chid,
                    ["historyId"] = historyId,
                    ["historyProperties"] = historyProperties
                }
            };

            using (var content = new StringContent(
                payload.ToString(Formatting.None), Encoding.UTF8, "application/json"))
            using (var response = await Http.PostAsync(PromptUrl, content))
            {
                var body = await response.Content.ReadAsStringAsync();

                if (!response.IsSuccessStatusCode)
                {
                    MyCall.Error($"Prompt API returned HTTP {(int)response.StatusCode}: {body}");
                    return null;
                }

                var json = JObject.Parse(body);
                var ok = (bool?)json["ok"] == true;
                var status = (string)json["status"];
                var answer = (string)json["answer"];

                MyCall.Trace($"Prompt result: ok={ok} status={status} answer={answer}");

                if (!ok || status != "answered")
                    return null;

                // Validate against the list we actually offered, not a static array.
                if (Array.IndexOf(extensions, answer) < 0)
                {
                    MyCall.Error($"Answer '{answer}' is not one of the offered extensions");
                    return null;
                }

                return answer;
            }
        }
    }
}

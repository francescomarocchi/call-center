# 3CX PBX script

`SimpleRoute.cs` is the **Call Flow Designer (CFD) C# script** that runs on the 3CX
PBX for an incoming call. It is not part of `CallCenter.Core` and is not compiled by
`dotnet build`; it targets the 3CX `CallFlow`/`TCX` assemblies available on the PBX.

It implements the PBX side of the consent flow documented in
[`../README.md`](../README.md#pbx-prompt-api-post-apiprompts):

1. The call reaches the RoutePoint, which answers and plays music on hold.
2. The script calls `POST /api/prompts` on this backend with the caller number,
   the currently registered extensions and a 30 s timeout.
3. The backend sends a blocking prompt to the operator who owns (or is in the
   pool of) a matching case.
4. If the operator accepts, the response is the extension to route to. The
   script routes the call there and keeps the API response as the source of
   truth for the call record.
5. On decline, timeout, API failure or an unanswered route attempt, the script
   falls back to the standard queue DN `805`.
6. If the case owner is busy and the call is routed to another operator or to
   `805`, the API sends the owner a `call-waiting` notice. The call is not held
   and this script does not need to change.
7. To show the blue live-call banner when queue `805` later delivers the call to
   an operator, add the operator extensions (`201`, `202`, …) to the 3CX API
   client's **Additional extensions to monitor** list under
   Admin → Integrations → API.

## Configuration

Edit the constants at the top of the script before deploying:

| Constant | Meaning |
|---|---|
| `PromptUrl` | Absolute URL of `POST /api/prompts`. Currently a temporary Cloudflare tunnel: replace the origin with the stable API host, keep the `/api/prompts` path. |
| `FallbackQueueDN` | Internal call queue used when the operator does not take the call (`805`). |
| `PromptTimeoutMs` | How long the operator has to answer the prompt (30 s). Must be lower than the HTTP client timeout. |
| `RouteTimeoutSeconds` | How long the chosen extension rings before the script falls back (30 s). |

`Options` is a leftover static list and is no longer used: the offered options are
the extensions registered at call time (`GetAvailableExtensions`). The backend
validates the answer against the options the script sent.

The prompt API token is optional. If `PROMPT_API_TOKEN` is set on the API, add
the same value as the `X-Api-Token` request header in `AskForExtensionAsync`;
without it the API accepts the request (dev default).

## Deploying

1. Open the 3CX Call Flow Designer project for this flow.
2. Replace its C# script with the contents of `SimpleRoute.cs`.
3. Rebuild/upload the flow from the CFD.
4. Attach the flow to the inbound DID/queue instead of routing directly to a
   queue.
5. Make sure `PBX_AUTOROUTE=false` on the API (`.env` in this repository), so
   the C# API listener does not route in parallel. The PBX script owns routing.

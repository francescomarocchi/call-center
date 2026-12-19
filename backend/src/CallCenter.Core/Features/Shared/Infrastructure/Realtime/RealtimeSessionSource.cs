using CallCenter.Contracts.Realtime;
using CallCenter.Core.Features.Auth;
using CallCenter.Core.Features.Auth.Infrastructure;
using CallCenter.Core.Features.Calls.Domain;
using CallCenter.Core.Features.Prompts.Infrastructure;
using CallCenter.Core.Features.Shared.Infrastructure.Persistence;
using CallCenter.Core.Features.Telephony.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace CallCenter.Core.Features.Shared.Infrastructure.Realtime;

/// <summary>
/// Builds the authoritative per-operator snapshot sent when a realtime
/// connection opens: identity, telephony status, waiting notices, pending
/// incoming calls/prompts and the active outbound call.
/// </summary>
public sealed class RealtimeSessionSource(
    CallCenterDbContext db,
    ICurrentUser user,
    IncomingCallRegistry registry,
    CallWaitingRegistry callWaiting,
    PromptManager prompts,
    ITelephonyStatusSource gateway,
    IOptions<TelephonyOptions> telephony) : IRealtimeSessionSource
{
    public async Task<RealtimeConnectionSession?> ResolveAsync(
        HttpContext context,
        CancellationToken ct)
    {
        var op = await OperatorContext.FindAsync(db, user.Sub, ct);
        if (op is null)
        {
            return null;
        }

        var messages = new List<object>();
        var me = await MeResponse.CreateAsync(db, op, ct);
        messages.Add(new { type = RealtimeMessageTypes.Hello, me });
        messages.Add(StatusMessage());

        // Calls that arrived while the operator was busy are informational
        // and survive a page reload until dismissed.
        foreach (var waiting in await callWaiting.ForAsync(op.Id, ct))
        {
            messages.Add(new
            {
                type = RealtimeMessageTypes.CallWaiting,
                call = waiting
            });
        }

        foreach (var call in await registry.ForAsync(op.Id, ct))
        {
            messages.Add(new
            {
                type = RealtimeMessageTypes.IncomingCall,
                call
            });
        }

        // A refreshed/reopened workstation must still see unanswered prompts.
        foreach (var prompt in await prompts.GetPendingAsync(op.Id, ct))
        {
            messages.Add(new
            {
                type = RealtimeMessageTypes.OperatorPrompt,
                prompt
            });
        }

        // Re-send the active outbound call (if any) so a reconnect does not
        // leave a stale card or lose the busy state.
        var activeOutbound = await db.CallRecords
            .AsNoTracking()
            .Where(x => x.OperatorId == op.Id
                && x.Direction == CallDirection.Outbound
                && x.Status != CallLifecycle.Ended
                && x.Status != CallLifecycle.Failed)
            .OrderByDescending(x => x.StartedAtUtc)
            .Select(x => new
            {
                RecordId = x.Id,
                x.CaseId,
                x.Phone,
                x.Extension,
                x.Status,
                x.StartedAtUtc,
                x.AnsweredAtUtc,
                ExternalRef = x.Case != null ? x.Case.ExternalRef : null,
                FirstName = x.Case != null ? x.Case.FirstName : null,
                LastName = x.Case != null ? x.Case.LastName : null
            })
            .FirstOrDefaultAsync(ct);

        if (activeOutbound is not null)
        {
            messages.Add(new
            {
                type = RealtimeMessageTypes.OutboundCall,
                call = new
                {
                    recordId = activeOutbound.RecordId,
                    caseId = activeOutbound.CaseId ?? 0,
                    externalRef = activeOutbound.ExternalRef,
                    firstName = activeOutbound.FirstName,
                    lastName = activeOutbound.LastName,
                    phone = activeOutbound.Phone,
                    extension = activeOutbound.Extension,
                    status = activeOutbound.Status.ToString(),
                    startedAtUtc = activeOutbound.StartedAtUtc,
                    answeredAtUtc = activeOutbound.AnsweredAtUtc
                }
            });
        }

        return new RealtimeConnectionSession(op.Id, op.DisplayName, messages);
    }

    private object StatusMessage()
    {
        var status = gateway.Status;
        return new
        {
            type = RealtimeMessageTypes.TelephonyStatus,
            status = new
            {
                enabled = status.Enabled && telephony.Value.IsConfigured,
                connected = status.Connected,
                appDn = status.AppDn,
                extension = status.Extension,
                lastError = status.LastError,
                updatedAtUtc = status.UpdatedAtUtc
            }
        };
    }
}

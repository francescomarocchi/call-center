using System.Collections.Concurrent;

namespace CallCenter.Api.Features.Telephony.Infrastructure;

public sealed record IncomingCallView(
    int ParticipantId,
    long CallId,
    string Phone,
    string CallerName,
    string Did,
    string Status,
    DateTime AtUtc,
    int? CaseId,
    string? ExternalRef,
    string? FirstName,
    string? LastName,
    string? TaxCode,
    int OperatorId,
    string OperatorName,
    string Extension,
    string Reason,
    Guid? InteractionId = null,
    long? RecordId = null);

/// <summary>
/// Last routed incoming call per operator, so a reconnecting browser still
/// receives the notification it missed.
/// </summary>
public sealed class IncomingCallRegistry
{
    private readonly ConcurrentDictionary<string, IncomingCallView> _calls = new();

    private static string Key(IncomingCallView call) =>
        call.InteractionId is Guid interactionId
            ? interactionId.ToString("N")
            : $"participant:{call.ParticipantId}";

    public void Set(IncomingCallView call) => _calls[Key(call)] = call;

    public void RemoveByParticipant(int participantId)
    {
        foreach (var entry in _calls)
        {
            if (entry.Value.ParticipantId == participantId)
            {
                _calls.TryRemove(entry.Key, out _);
            }
        }
    }

    public void RemoveByInteraction(Guid interactionId) =>
        _calls.TryRemove(interactionId.ToString("N"), out _);

    public void RemoveByOperator(int operatorId)
    {
        foreach (var entry in _calls)
        {
            if (entry.Value.OperatorId == operatorId)
            {
                _calls.TryRemove(entry.Key, out _);
            }
        }
    }

    public IReadOnlyList<IncomingCallView> For(int operatorId) =>
        _calls.Values.Where(x => x.OperatorId == operatorId).ToArray();
}

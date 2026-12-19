namespace CallCenter.Core.Features.Telephony.Infrastructure;

/// <summary>Read-only telephony status snapshot published by the PBX edge events.</summary>
public interface ITelephonyStatusSource
{
    TelephonyStatusSnapshot Status { get; }
}

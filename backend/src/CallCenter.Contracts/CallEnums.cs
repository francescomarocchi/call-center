namespace CallCenter.Contracts;

public enum CallDirection
{
    Inbound,
    Outbound
}

public enum CallLifecycle
{
    Dialing,
    Ringing,
    Active,
    Held,
    Ended,
    Failed
}

namespace DivCardTrader.Shared;

/// <summary>Wire contract shared by the DivCardTrader client and LocalExile Gateway mod.</summary>
public static class DivCardTraderProtocol
{
    public const string ModId = "divcardtrader";
    public const string ChannelName = "divcardtrader";
}

/// <summary>Client asks the Gateway to open or close Lilly's native Divination Card Trade window.</summary>
public sealed record DivCardTraderToggleRequest();

/// <summary>Gateway reports the result of the Lilly window operation.</summary>
public sealed record DivCardTraderStatus(bool IsOpen, string Message);

/// <summary>Starts or stops automatic reward routing for the current Lilly session.</summary>
public sealed record DivCardTraderTradeControlRequest(bool Start);

/// <summary>Reports the reward-routing state to the client UI.</summary>
public sealed record DivCardTraderTradeControlStatus(string State, string Message);

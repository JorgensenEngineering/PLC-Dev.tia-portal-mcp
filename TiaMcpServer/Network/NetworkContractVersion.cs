namespace TiaMcpServer.Network;

/// <summary>Version of the active Network read JSON contract; 1.1 fills engineeringError on failed items.</summary>
public static class NetworkContractVersion
{
    public const string Current = "1.1";
}

/// <summary>Version of the guarded Network write contract.</summary>
public static class NetworkWriteContractVersion
{
    public const string Current = "3.0";
}

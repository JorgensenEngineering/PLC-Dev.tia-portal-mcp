namespace TiaMcpServer.Contracts.Plc;

/// <summary>
/// The two kinds of PLC software unit. Every F-CPU has exactly one safety unit, which Openness can
/// neither create nor delete; standard units can be created and deleted.
/// </summary>
public static class SoftwareUnitKinds
{
    public const string Standard = "Standard";
    public const string Safety = "Safety";
}

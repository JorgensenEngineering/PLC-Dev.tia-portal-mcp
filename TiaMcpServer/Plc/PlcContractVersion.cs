namespace TiaMcpServer.Plc;

/// <summary>
/// Version of the active PLC read JSON contract; 1.1 adds list_software_units and the unitName selector, and
/// 1.2 fills engineeringError on failed items.
/// </summary>
public static class PlcContractVersion
{
    public const string Current = "1.2";
}

/// <summary>
/// Version of plc_write; 3.0 separates descriptive preview from ordered direct execution. 3.1 adds
/// observational tagState verification for update_tag (upstream) and, in this fork, the unitName selector
/// for tag operations, unitName in effect targets and the software-unit operations.
/// </summary>
public static class PlcWriteContractVersion
{
    public const string Current = "3.1";
}

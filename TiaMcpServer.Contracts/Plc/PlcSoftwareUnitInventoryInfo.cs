namespace TiaMcpServer.Contracts.Plc;

/// <summary>
/// The software units of one or more PLCs (plc_read list_software_units). <see cref="IsComplete"/> is
/// false when a PLC's units or a unit property could not be read; each such failure has one entry in
/// <see cref="Messages"/>.
/// </summary>
public class PlcSoftwareUnitInventoryInfo
{
    public bool IsComplete { get; set; } = true;

    public List<string> Messages { get; set; } = new List<string>();

    public List<PlcSoftwareUnitsPlcInfo> Plcs { get; set; } = new List<PlcSoftwareUnitsPlcInfo>();
}

public class PlcSoftwareUnitsPlcInfo
{
    public string PlcName { get; set; } = string.Empty;

    public string? DeviceName { get; set; }

    /// <summary>Standard units first, then the safety unit, each in native order.</summary>
    public List<SoftwareUnitInfo> Units { get; set; } = new List<SoftwareUnitInfo>();
}

/// <summary>One software unit. A property that could not be read is null with a message.</summary>
public class SoftwareUnitInfo
{
    public string Name { get; set; } = string.Empty;

    /// <summary><see cref="SoftwareUnitKinds.Standard"/> or <see cref="SoftwareUnitKinds.Safety"/>.</summary>
    public string Kind { get; set; } = string.Empty;

    public string? Author { get; set; }

    public string? NamespacePreset { get; set; }

    /// <summary>Per-culture comment texts in culture order; empty when the unit has no comment.</summary>
    public List<SoftwareUnitTextInfo>? Comment { get; set; } = new List<SoftwareUnitTextInfo>();

    /// <summary>The unit's relations in native order.</summary>
    public List<SoftwareUnitRelationInfo>? Relations { get; set; } =
        new List<SoftwareUnitRelationInfo>();
}

public class SoftwareUnitTextInfo
{
    public string Culture { get; set; } = string.Empty;

    public string Text { get; set; } = string.Empty;
}

public class SoftwareUnitRelationInfo
{
    /// <summary>The related unit or data block name as Portal stores it; Portal does not require it to exist.</summary>
    public string RelatedObject { get; set; } = string.Empty;

    /// <summary><c>SoftwareUnit</c>, <c>NonUnitDB</c> or <c>TODB</c>.</summary>
    public string RelationType { get; set; } = string.Empty;
}

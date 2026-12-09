namespace TiaMcpServer.Contracts.Plc;

/// <summary>
/// Result of one software-unit or unit-relation write. Names are the actual names Portal returned
/// or read back; inapplicable members are explicit nulls.
/// </summary>
public class SoftwareUnitMutationResultInfo
{
    public bool Success { get; set; } = true;

    public string Operation { get; set; } = string.Empty;

    public string? ProjectPath { get; set; }

    public string PlcName { get; set; } = string.Empty;

    /// <summary>The unit's actual name after the operation (the deleted unit's name for a delete).</summary>
    public string UnitName { get; set; } = string.Empty;

    /// <summary><see cref="SoftwareUnitKinds.Standard"/> or <see cref="SoftwareUnitKinds.Safety"/>.</summary>
    public string UnitKind { get; set; } = string.Empty;

    /// <summary>The relation's target name for relation operations; null otherwise.</summary>
    public string? RelatedObject { get; set; }

    /// <summary>The relation type for relation operations; null otherwise.</summary>
    public string? RelationType { get; set; }

    /// <summary>The unit properties set, in the order they were set (<c>name</c>, <c>author</c>, <c>namespacePreset</c>, <c>comment</c>).</summary>
    public List<string> AppliedProperties { get; set; } = new List<string>();
}

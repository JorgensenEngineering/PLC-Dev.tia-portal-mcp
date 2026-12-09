using System.Text.Json.Serialization;

namespace TiaMcpServer.Contracts.Plc;

public class TagTableInfo
{
    public string Name { get; set; } = string.Empty;

    public string FolderPath { get; set; } = string.Empty;

    /// <summary>The software unit that owns the table; absent for a table under the PLC root.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? UnitName { get; set; }

    public bool IsDefault { get; set; } = false;

    public List<TagInfo> Tags { get; set; } = new List<TagInfo>();

    public List<UserConstantInfo> UserConstants { get; set; } = new List<UserConstantInfo>();
}

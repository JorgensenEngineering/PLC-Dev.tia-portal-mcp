using System.Text.Json.Serialization;
using TiaMcpServer.Contracts.Plc;

namespace TiaMcpServer.Contracts.Block;

public class CompileCheckReport
{
    /// <summary><c>plc</c>, <c>block</c> or <c>unit</c>.</summary>
    public string Scope { get; set; } = "plc";

    public string? BlockPath { get; set; }

    /// <summary>The compiled software unit's actual name; present only for the <c>unit</c> scope.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? UnitName { get; set; }

    public List<PlcCompileInfo> Plcs { get; set; } = new List<PlcCompileInfo>();

    public int TotalErrorCount { get; set; }

    public int TotalWarningCount { get; set; }

    public string OverallState { get; set; } = "Success";
}

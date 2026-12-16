using System.Text.Json;
using TiaMcpServer.Contracts.Safety;
using TiaMcpServer.Tests.TestSupport;
using Xunit;

namespace TiaMcpServer.Tests.Plc;

/// <summary>The five software-unit writes through plc_write, preview and apply, against the FakeWorker fixture.</summary>
[Collection("Mcp protocol serial")]
public sealed class SoftwareUnitWriteMcpTests
{
    private const string Scenario = "plc-write-roundtrip";

    [Fact]
    public async Task DeletePreview_DescribesUnitContentsAndIncomingRelations()
    {
        using var audit = new TempAuditDirectory();
        await using var harness = await McpProtocolTestHarness.StartProductionSurfaceAsync(
            McpAccessMode.ReadWrite,
            audit.Path,
            Scenario
        );

        var reply = await harness.Client.CallToolAsync(
            "plc_write",
            new Dictionary<string, object?>
            {
                ["operations"] = new[]
                {
                    new
                    {
                        operationId = "delete",
                        operation = "delete_software_unit",
                        plcName = "Station_1",
                        unitName = "SafetyUnit",
                    },
                },
                ["dryRun"] = true,
            }
        );

        // The safety unit has no native delete: the preview refuses it like apply would.
        var root = CanonicalToolDocument.Read(reply);
        Assert.Equal(
            "target_kind_unsupported",
            root.GetProperty("error").GetProperty("category").GetString()
        );

        reply = await harness.Client.CallToolAsync(
            "plc_write",
            new Dictionary<string, object?>
            {
                ["operations"] = new[]
                {
                    new
                    {
                        operationId = "relate",
                        operation = "create_unit_relation",
                        plcName = "Station_1",
                        unitName = "SafetyUnit",
                        relatedObject = "Motion",
                        relationType = "SoftwareUnit",
                    },
                },
            }
        );
        Assert.True(CanonicalToolDocument.Read(reply).GetProperty("success").GetBoolean());

        reply = await harness.Client.CallToolAsync(
            "plc_write",
            new Dictionary<string, object?>
            {
                ["operations"] = new[]
                {
                    new
                    {
                        operationId = "delete",
                        operation = "delete_software_unit",
                        plcName = "Station_1",
                        unitName = "Motion",
                    },
                },
                ["dryRun"] = true,
            }
        );

        root = CanonicalToolDocument.Read(reply);
        Assert.True(root.GetProperty("success").GetBoolean(), root.GetRawText());
        Assert.Equal(
            new[] { "plc_deletes_unit_contents", "plc_unit_has_incoming_relations" },
            root.GetProperty("guards")
                .EnumerateArray()
                .Select(guard => guard.GetProperty("id").GetString())
                .Order()
        );
        var target = Assert
            .Single(root.GetProperty("effects").EnumerateArray())
            .GetProperty("effect")
            .GetProperty("target");
        Assert.Equal(
            ("SoftwareUnit", "Motion"),
            (target.GetProperty("kind").GetString(), target.GetProperty("name").GetString())
        );
    }

    [Fact]
    public async Task Apply_CreatesRelatesRenamesAndDeletesAUnitInOneCall()
    {
        using var audit = new TempAuditDirectory();
        await using var harness = await McpProtocolTestHarness.StartProductionSurfaceAsync(
            McpAccessMode.ReadWrite,
            audit.Path,
            Scenario
        );

        var reply = await harness.Client.CallToolAsync(
            "plc_write",
            new Dictionary<string, object?>
            {
                ["operations"] = new object[]
                {
                    new
                    {
                        operationId = "create",
                        operation = "create_software_unit",
                        plcName = "Station_1",
                        unitName = "Conveyor",
                        author = "Line team",
                        comment = new[] { new { culture = "en-US", text = "Belt" } },
                    },
                    new
                    {
                        operationId = "relate",
                        operation = "create_unit_relation",
                        plcName = "Station_1",
                        unitName = "Conveyor",
                        relatedObject = "Motion",
                        relationType = "SoftwareUnit",
                    },
                    new
                    {
                        operationId = "rename",
                        operation = "update_software_unit",
                        plcName = "Station_1",
                        unitName = "Conveyor",
                        newName = "Belt",
                    },
                    new
                    {
                        operationId = "unrelate",
                        operation = "delete_unit_relation",
                        plcName = "Station_1",
                        unitName = "Belt",
                        relatedObject = "motion",
                    },
                    new
                    {
                        operationId = "delete",
                        operation = "delete_software_unit",
                        plcName = "Station_1",
                        unitName = "Belt",
                    },
                },
            }
        );

        var root = CanonicalToolDocument.Read(reply);
        Assert.True(root.GetProperty("success").GetBoolean(), root.GetRawText());
        Assert.Equal("3.1", root.GetProperty("contractVersion").GetString());
        var items = root.GetProperty("batch").GetProperty("operations").EnumerateArray().ToArray();
        Assert.All(
            items,
            item => Assert.Equal("succeeded", item.GetProperty("status").GetString())
        );
        var created = items[0].GetProperty("result");
        Assert.Equal(
            ("Conveyor", "Standard"),
            (
                created.GetProperty("unitName").GetString(),
                created.GetProperty("unitKind").GetString()
            )
        );
        Assert.Equal(
            new[] { "author", "comment" },
            created.GetProperty("appliedProperties").EnumerateArray().Select(p => p.GetString())
        );
        Assert.Equal("Belt", items[2].GetProperty("result").GetProperty("unitName").GetString());
        Assert.Equal(
            "Motion",
            items[3].GetProperty("result").GetProperty("relatedObject").GetString()
        );

        // Each earlier item touched the unit the final delete removes, so all are superseded by it.
        var checks = root.GetProperty("verification")
            .GetProperty("operations")
            .EnumerateArray()
            .ToDictionary(
                check => check.GetProperty("operationId").GetString()!,
                check => check.GetProperty("check").GetString()
            );
        Assert.Equal("trusted", checks["delete"]);
        Assert.All(
            new[] { "create", "relate", "rename", "unrelate" },
            id => Assert.Equal("superseded", checks[id])
        );

        var units = await ReadUnitsAsync(harness);
        Assert.Equal(
            new[] { "Motion", "SafetyUnit" },
            units.EnumerateArray().Select(unit => unit.GetProperty("name").GetString())
        );
    }

    [Fact]
    public async Task Apply_ARefusedDuplicateRelationIsAFailedAppliedItem()
    {
        using var audit = new TempAuditDirectory();
        await using var harness = await McpProtocolTestHarness.StartProductionSurfaceAsync(
            McpAccessMode.ReadWrite,
            audit.Path,
            Scenario
        );

        var reply = await harness.Client.CallToolAsync(
            "plc_write",
            new Dictionary<string, object?>
            {
                ["operations"] = new[]
                {
                    new
                    {
                        operationId = "duplicate",
                        operation = "create_unit_relation",
                        plcName = "Station_1",
                        unitName = "Motion",
                        relatedObject = "SafetyUnit",
                        relationType = "SoftwareUnit",
                    },
                },
            }
        );

        var root = CanonicalToolDocument.Read(reply);
        Assert.False(reply.IsError == true);
        Assert.Equal("applied", root.GetProperty("phase").GetString());
        Assert.False(root.GetProperty("success").GetBoolean());
        var item = Assert.Single(
            root.GetProperty("batch").GetProperty("operations").EnumerateArray()
        );
        Assert.Equal(
            "engineering_rejected",
            item.GetProperty("failure").GetProperty("category").GetString()
        );
    }

    private static async Task<JsonElement> ReadUnitsAsync(McpProtocolTestHarness harness)
    {
        var read = await harness.Client.CallToolAsync(
            "plc_read",
            new Dictionary<string, object?>
            {
                ["operations"] = new[]
                {
                    new
                    {
                        operationId = "units",
                        operation = "list_software_units",
                        plcName = "Station_1",
                    },
                },
            }
        );
        return CanonicalToolDocument
            .Read(read)
            .GetProperty("batch")
            .GetProperty("operations")[0]
            .GetProperty("result")
            .GetProperty("plcs")[0]
            .GetProperty("units")
            .Clone();
    }
}

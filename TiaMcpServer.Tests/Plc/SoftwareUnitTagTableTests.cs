using System.Text.Json;
using Siemens.Engineering.HW;
using Siemens.Engineering.HW.Features;
using Siemens.Engineering.SW;
using Siemens.Engineering.SW.Tags;
using Siemens.Engineering.SW.Units;
using TiaMcpServer.Contracts.Json;
using TiaMcpServer.Contracts.Plc;
using TiaMcpServer.Contracts.Worker;
using TiaMcpServer.OpennessWorker.Openness.Plc;
using TiaMcpServer.OpennessWorker.Worker;
using TiaMcpServer.Plc;
using Xunit;
using SiemensProject = Siemens.Engineering.Project;

namespace TiaMcpServer.Tests.Plc;

/// <summary>
/// The optional unitName selector reads and writes the tag tables of one software unit, standard or
/// safety; without it writes stay at the PLC root and the inventory lists the root and every unit.
/// </summary>
public sealed class SoftwareUnitTagTableTests
{
    private sealed class Fixture
    {
        public SiemensProject Project { get; } = new() { Path = new FileInfo(@"C:\p\p.ap21_1") };
        public PlcSoftware Plc { get; } = new() { Name = "PLC_1" };
        public PlcUnit Motion { get; } = new() { Name = "Motion" };
        public PlcSafetyUnit Safety { get; } = new() { Name = "SafetyUnit" };
        public PlcTagTable RootTable { get; }
        public PlcTagTable MotionTable { get; }
        public PlcTagTable SafetyTable { get; }

        public Fixture()
        {
            var device = new Device { Name = "Device" };
            device.DeviceItems.Items.Add(
                new DeviceItem { Container = new SoftwareContainer { Software = Plc } }
            );
            Project.Devices.Items.Add(device);
            Plc.UnitProvider = new PlcUnitProvider();
            Plc.UnitProvider.UnitGroup.Units.Items.Add(Motion);
            Plc.UnitProvider.UnitGroup.SafetyUnits.Items.Add(Safety);

            // Portal keeps tag-table names unique across the root and all units; the double does
            // not, so these tests can show that the owner, not the name, selects the table.
            RootTable = Plc.TagTableGroup.TagTables.Create("Signals");
            MotionTable = Motion.TagTableGroup.TagTables.Create("Signals");
            SafetyTable = Safety.TagTableGroup.TagTables.Create("SafeSignals");
            RootTable.Tags.Create("Start", "Bool", "%I0.0");
            MotionTable.Tags.Create("Start", "Bool", "%I1.0");
        }
    }

    [Fact]
    public void Inventory_WithoutUnitName_ListsTheRootThenEveryUnitWithItsOwner()
    {
        var f = new Fixture();

        var inventory = TagTableReader.ReadInventory(f.Project, null);

        Assert.True(inventory.IsComplete);
        Assert.Equal(
            new (string?, string)[]
            {
                (null, "Signals"),
                ("Motion", "Signals"),
                ("SafetyUnit", "SafeSignals"),
            },
            Assert.Single(inventory.Plcs).Tables.Select(table => (table.UnitName, table.Name))
        );
    }

    [Fact]
    public void Inventory_WithUnitName_ListsOnlyThatUnitUnderItsActualName()
    {
        var f = new Fixture();

        var inventory = TagTableReader.ReadInventory(f.Project, null, unitName: "safetyunit");

        var table = Assert.Single(Assert.Single(inventory.Plcs).Tables);
        Assert.Equal(("SafetyUnit", "SafeSignals"), (table.UnitName, table.Name));
    }

    [Fact]
    public void Inventory_UnitNameNarrowsTogetherWithTableName()
    {
        var f = new Fixture();

        var inventory = TagTableReader.ReadInventory(
            f.Project,
            null,
            tableName: "signals",
            unitName: "Motion"
        );

        var table = Assert.Single(Assert.Single(inventory.Plcs).Tables);
        Assert.Equal("Motion", table.UnitName);
        Assert.Equal("%I1.0", Assert.Single(table.Tags).LogicalAddress);
    }

    [Fact]
    public void Inventory_UnknownUnitIsTargetNotFound()
    {
        var error = Assert.Throws<WorkerOperationException>(() =>
            TagTableReader.ReadInventory(new Fixture().Project, null, unitName: "Missing")
        );

        Assert.Equal(WorkerFailureCategories.TargetNotFound, error.FailureCategory);
        Assert.Contains("unitName 'Missing'", error.Message);
    }

    [Fact]
    public void Inventory_Json_OmitsUnitNameOnlyForRootTables()
    {
        var json = WorkerJson.SerializePayload(
            TagTableReader.ReadInventory(new Fixture().Project, null)
        );

        using var document = JsonDocument.Parse(json);
        var tables = document.RootElement.GetProperty("plcs")[0].GetProperty("tables");
        Assert.False(tables[0].TryGetProperty("unitName", out _));
        Assert.Equal("Motion", tables[1].GetProperty("unitName").GetString());
    }

    [Fact]
    public void Inventory_ReadAllForHardwareMatchingStaysAtTheRoot()
    {
        var f = new Fixture();

        var tables = TagTableReader.ReadAll(f.Plc, new List<string>());

        Assert.Null(Assert.Single(tables).UnitName);
    }

    [Fact]
    public void CreateTag_WithUnitName_WritesIntoTheUnitAndReportsItsOwner()
    {
        var f = new Fixture();
        using var scope = new PlcWriteExecutionScope("create_tag");

        var result = TagMutationService.CreateTag(
            f.Project,
            null,
            "signals",
            null,
            "Stop",
            "Bool",
            "%I1.1",
            unitName: "motion"
        );

        Assert.Contains(f.MotionTable.Tags.Items, tag => tag.Name == "Stop");
        Assert.DoesNotContain(f.RootTable.Tags.Items, tag => tag.Name == "Stop");
        Assert.Equal(
            ("Motion", "Signals", "/"),
            (result.UnitName, result.TableName, result.FolderPath)
        );
        var target = Assert.IsType<PlcWriteExecutionTargetInfo>(scope.Snapshot()!.Target);
        Assert.Equal(
            ("Tag", "Motion", "Signals", "Stop"),
            (target.Kind, target.UnitName, target.TableName, target.Name)
        );
    }

    [Fact]
    public void DeleteTag_WithoutUnitName_StaysAtTheRoot()
    {
        var f = new Fixture();
        using var scope = new PlcWriteExecutionScope("delete_tag");

        var result = TagMutationService.DeleteTag(f.Project, null, "Signals", null, "Start");

        Assert.Empty(f.RootTable.Tags.Items);
        Assert.Single(f.MotionTable.Tags.Items);
        Assert.Null(result.UnitName);
        Assert.Null(scope.Snapshot()!.Target!.UnitName);
    }

    [Fact]
    public void UpdateTag_WithUnitName_RenamesTheUnitTagOnly()
    {
        var f = new Fixture();
        using var scope = new PlcWriteExecutionScope("update_tag");

        var result = TagMutationService.UpdateTag(
            f.Project,
            null,
            "Signals",
            null,
            "Start",
            "Go",
            null,
            null,
            null,
            null,
            null,
            unitName: "Motion"
        );

        Assert.Equal("Go", Assert.Single(f.MotionTable.Tags.Items).Name);
        Assert.Equal("Start", Assert.Single(f.RootTable.Tags.Items).Name);
        Assert.Equal(("Motion", "Go"), (result.UnitName, result.TagName));
        Assert.Equal("Motion", scope.Snapshot()!.Target!.UnitName);
    }

    [Fact]
    public void CreateTagTable_InTheSafetyUnit_ReachesTheNativeCreate()
    {
        var f = new Fixture();
        using var scope = new PlcWriteExecutionScope("create_tag_table");

        var result = TagMutationService.CreateTagTable(
            f.Project,
            null,
            "SafeExtra",
            null,
            unitName: "SafetyUnit"
        );

        Assert.Contains(f.Safety.TagTableGroup.TagTables.Items, table => table.Name == "SafeExtra");
        Assert.Equal("SafetyUnit", result.UnitName);
        Assert.Equal(
            ("TagTable", "SafetyUnit"),
            (scope.Snapshot()!.Target!.Kind, scope.Snapshot()!.Target!.UnitName)
        );
    }

    [Fact]
    public void Write_UnknownUnitIsTargetNotFoundWithoutMutation()
    {
        var f = new Fixture();
        using var scope = new PlcWriteExecutionScope("create_tag");

        var error = Assert.Throws<WorkerOperationException>(() =>
            TagMutationService.CreateTag(
                f.Project,
                null,
                "Signals",
                null,
                "Stop",
                "Bool",
                null,
                unitName: "Missing"
            )
        );

        Assert.Equal(WorkerFailureCategories.TargetNotFound, error.FailureCategory);
        Assert.Equal(PlcWriteMutationStates.None, scope.Snapshot()!.MutationState);
        Assert.Null(scope.Snapshot()!.Target);
    }

    [Fact]
    public void Write_MissingTableNamesTheUnitItLookedIn()
    {
        var f = new Fixture();

        var error = Assert.Throws<WorkerOperationException>(() =>
            TagMutationService.DeleteTagTable(
                f.Project,
                null,
                "Signals",
                null,
                unitName: "SafetyUnit"
            )
        );

        Assert.Equal(WorkerFailureCategories.TargetNotFound, error.FailureCategory);
        Assert.Contains("software unit 'SafetyUnit'", error.Message);
    }

    [Fact]
    public void Preview_ResolvesTablesByOwnerAndCarriesTheUnitInTheTarget()
    {
        var state = PlcWorkingState.Create(PreviewInventory(), inventoryComplete: true, tree: null);

        var unit = state.Resolve(PreviewTag("unit", "update_tag", "motion"));
        var root = state.Resolve(PreviewTag("root", "update_tag", null));

        Assert.Equal("Motion", unit.Effect!.Target.UnitName);
        Assert.Equal(
            "%I1.0",
            unit.Effect.Changes.Single(change => change.Field == "logicalAddress").Current
        );
        Assert.Null(root.Effect!.Target.UnitName);
        Assert.Equal(
            "%I0.0",
            root.Effect.Changes.Single(change => change.Field == "logicalAddress").Current
        );
    }

    [Fact]
    public void Preview_UnitTableIsNotFoundAtTheRootOrInAnotherUnit()
    {
        var state = PlcWorkingState.Create(PreviewInventory(), inventoryComplete: true, tree: null);

        var item = PreviewTag("other", "update_tag", "SafetyUnit");
        var error = state.Resolve(item).Error;

        Assert.Equal(WorkerFailureCategories.TargetNotFound, error!.Category);
        Assert.Contains("software unit 'SafetyUnit'", error.Message);
    }

    [Fact]
    public void Preview_TableCreatedInAUnitIsUsableByALaterItemOfThatUnitOnly()
    {
        var state = PlcWorkingState.Create(PreviewInventory(), inventoryComplete: true, tree: null);
        var create = new PlcOperationRequest
        {
            OperationId = "table",
            Operation = "create_tag_table",
            TableName = "Extra",
            UnitName = "SafetyUnit",
        };

        Assert.Equal("SafetyUnit", state.Resolve(create).Effect!.Target.UnitName);
        state.Apply(create);

        var inUnit = new PlcOperationRequest
        {
            OperationId = "tag",
            Operation = "create_tag",
            TableName = "Extra",
            UnitName = "SafetyUnit",
            Name = "Lock",
            DataType = "Bool",
        };
        var atRoot = new PlcOperationRequest
        {
            OperationId = "root",
            Operation = "create_tag",
            TableName = "Extra",
            Name = "Lock",
            DataType = "Bool",
        };
        Assert.Null(state.Resolve(inUnit).Error);
        Assert.Equal(WorkerFailureCategories.TargetNotFound, state.Resolve(atRoot).Error!.Category);
    }

    [Fact]
    public void Catalog_UnitNameIsAcceptedForTagOperationsOnly()
    {
        var tag = new PlcOperationRequest
        {
            OperationId = "a",
            Operation = "list_tag_tables",
            UnitName = "Motion",
        };
        var block = new PlcOperationRequest
        {
            OperationId = "b",
            Operation = "get_block_content",
            BlockPath = "PLC_1/Main",
            UnitName = "Motion",
        };
        var blank = new PlcOperationRequest
        {
            OperationId = "c",
            Operation = "list_tag_tables",
            UnitName = " ",
        };

        Assert.True(PlcOperationCatalog.ValidateRead(new[] { tag }).IsValid);
        Assert.Contains(
            "'unitName' is not valid for get_block_content",
            PlcOperationCatalog.ValidateRead(new[] { block }).Error
        );
        Assert.Contains(
            "'unitName' must be nonblank",
            PlcOperationCatalog.ValidateRead(new[] { blank }).Error
        );
    }

    private static PlcTagInventoryPlcInfo PreviewInventory() =>
        new()
        {
            PlcName = "PLC_1",
            DeviceName = "Device",
            Tables =
            {
                new TagTableInfo
                {
                    Name = "Signals",
                    FolderPath = "/",
                    Tags =
                    {
                        new TagInfo
                        {
                            Name = "Start",
                            DataType = "Bool",
                            LogicalAddress = "%I0.0",
                        },
                    },
                },
                new TagTableInfo
                {
                    Name = "Signals",
                    FolderPath = "/",
                    UnitName = "Motion",
                    Tags =
                    {
                        new TagInfo
                        {
                            Name = "Start",
                            DataType = "Bool",
                            LogicalAddress = "%I1.0",
                        },
                    },
                },
            },
        };

    private static PlcOperationRequest PreviewTag(string id, string operation, string? unit) =>
        new()
        {
            OperationId = id,
            Operation = operation,
            TableName = "Signals",
            Name = "Start",
            UnitName = unit,
            LogicalAddress = "%I2.0",
        };
}

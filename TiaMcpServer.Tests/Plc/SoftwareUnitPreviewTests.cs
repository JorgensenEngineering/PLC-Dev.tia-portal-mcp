using TiaMcpServer.Contracts.Plc;
using TiaMcpServer.Contracts.Project;
using TiaMcpServer.Contracts.Worker;
using TiaMcpServer.Plc;
using TiaMcpServer.ProjectTree;
using Xunit;

namespace TiaMcpServer.Tests.Plc;

/// <summary>dryRun previews of the five software-unit and unit-relation writes in <see cref="PlcWorkingState"/>.</summary>
public sealed class SoftwareUnitPreviewTests
{
    private const string Device = "Station_1";
    private const string Plc = "PLC_1";

    [Fact]
    public void DeleteUnit_DescribesWhatItRemovesAndIncomingRelations()
    {
        var resolution = State().Resolve(Item("delete", "delete_software_unit", "motion"));

        Assert.Null(resolution.Error);
        Assert.Equal(
            new[]
            {
                PlcGuardDefinitions.DeletesUnitContents,
                PlcGuardDefinitions.UnitHasIncomingRelations,
            },
            resolution.Guards.Select(guard => guard.Id)
        );
        Assert.Contains(
            "removes 2 blocks, 1 block groups, 1 types, 1 tag tables (2 tags, 0 user constants) and 1 relations",
            resolution.Guards[0].Message
        );
        Assert.Contains("'SafetyUnit'", resolution.Guards[1].Message);
        var effect = resolution.Effect!;
        Assert.Equal(
            (PlcNameRules.SoftwareUnit, "Motion"),
            (effect.Target.Kind, effect.Target.Name)
        );
        Assert.Equal(2, effect.Removes!.TagCount);
        Assert.Equal(
            new[] { $"{Plc}/Units/Motion/Blocks/Axis", $"{Plc}/Units/Motion/Blocks/Sub/Helper" },
            effect.Removes.Blocks.Order()
        );
    }

    [Fact]
    public void DeleteUnit_TheSafetyUnitIsTargetKindUnsupported()
    {
        var error = State().Resolve(Item("delete", "delete_software_unit", "SafetyUnit")).Error;

        Assert.Equal(WorkerFailureCategories.TargetKindUnsupported, error!.Category);
    }

    [Fact]
    public void UpdateUnit_ReportsCurrentAndRequestedValues()
    {
        var item = Item("update", "update_software_unit", "Motion");
        item.NewName = "Axes";
        item.Author = "Drives team";
        item.Comment = new[]
        {
            new PlcUnitText { Culture = "en-US", Text = "Axes" },
        };

        var effect = State().Resolve(item).Effect!;

        Assert.Equal(
            new[]
            {
                ("name", "Motion", "Axes"),
                ("author", "Line team", "Drives team"),
                ("comment[en-US]", "Axis control", "Axes"),
            },
            effect.Changes.Select(change => (change.Field, change.Current, change.Requested))
        );
    }

    [Fact]
    public void UpdateUnit_AnUnreadablePropertyItSetsIsUnverifiable()
    {
        var units = Units();
        units.Units[0].Author = null;
        var item = Item("update", "update_software_unit", "Motion");
        item.Author = "Drives team";

        var resolution = State(units).Resolve(item);

        Assert.Contains(
            PlcGuardDefinitions.StateUnverifiable,
            resolution.Guards.Select(guard => guard.Id)
        );
    }

    [Fact]
    public void CreatedUnitTakesRelationsAndCanBeDeletedLaterInTheSameCall()
    {
        var state = State();
        var create = Item("create", "create_software_unit", "Conveyor");
        var relation = Item("relation", "create_unit_relation", "Conveyor");
        relation.RelatedObject = "Motion";
        relation.RelationType = "SoftwareUnit";
        var delete = Item("delete", "delete_software_unit", "Conveyor");

        var outcomes = new List<(PlcResolution Resolution, string? DependsOn)>();
        foreach (var item in new[] { create, relation, delete })
        {
            var resolution = state.Resolve(item);
            Assert.Null(resolution.Error);
            outcomes.Add((resolution, state.LastTouchedBy(resolution.Effect!.Target)));
            state.Apply(item);
        }

        Assert.Equal("create", outcomes[1].DependsOn);
        Assert.Equal(
            ("Conveyor", "Motion"),
            (
                outcomes[1].Resolution.Effect!.Target.UnitName,
                outcomes[1].Resolution.Effect.Target.Name
            )
        );
        Assert.DoesNotContain(
            PlcGuardDefinitions.StateUnverifiable,
            outcomes[2].Resolution.Guards.Select(guard => guard.Id)
        );
        Assert.Contains(
            PlcGuardDefinitions.DeletesUnitContents,
            outcomes[2].Resolution.Guards.Select(guard => guard.Id)
        );
    }

    [Fact]
    public void DeleteRelation_AMissingRelationIsTargetNotFound()
    {
        var item = Item("delete", "delete_unit_relation", "Motion");
        item.RelatedObject = "RecipeDb";

        Assert.Equal(WorkerFailureCategories.TargetNotFound, State().Resolve(item).Error!.Category);
    }

    [Fact]
    public void IncompleteUnitInventory_MakesAMissingUnitUnverifiableRatherThanAbsent()
    {
        var state = PlcWorkingState.Create(
            Inventory(),
            true,
            Tree(),
            Units(),
            unitsComplete: false
        );

        var resolution = state.Resolve(Item("update", "update_software_unit", "Hidden"));

        Assert.Null(resolution.Error);
        Assert.Contains(
            PlcGuardDefinitions.StateUnverifiable,
            resolution.Guards.Select(guard => guard.Id)
        );
    }

    private static PlcOperationRequest Item(string id, string operation, string unit) =>
        new()
        {
            OperationId = id,
            Operation = operation,
            UnitName = unit,
        };

    private static PlcWorkingState State(PlcSoftwareUnitsPlcInfo? units = null) =>
        PlcWorkingState.Create(Inventory(), true, Tree(), units ?? Units());

    private static PlcTagInventoryPlcInfo Inventory() =>
        new()
        {
            PlcName = Plc,
            DeviceName = Device,
            Tables =
            {
                new TagTableInfo
                {
                    Name = "Default tag table",
                    FolderPath = "/",
                    IsDefault = true,
                },
                new TagTableInfo
                {
                    Name = "Axes",
                    FolderPath = "/",
                    UnitName = "Motion",
                    Tags =
                    {
                        new TagInfo { Name = "Axis1", DataType = "Bool" },
                        new TagInfo { Name = "Axis2", DataType = "Bool" },
                    },
                },
            },
        };

    private static PlcSoftwareUnitsPlcInfo Units() =>
        new()
        {
            PlcName = Plc,
            DeviceName = Device,
            Units =
            {
                new SoftwareUnitInfo
                {
                    Name = "Motion",
                    Kind = SoftwareUnitKinds.Standard,
                    Author = "Line team",
                    NamespacePreset = "",
                    Comment =
                    {
                        new SoftwareUnitTextInfo { Culture = "en-US", Text = "Axis control" },
                    },
                    Relations =
                    {
                        new SoftwareUnitRelationInfo
                        {
                            RelatedObject = "SafetyUnit",
                            RelationType = "SoftwareUnit",
                        },
                    },
                },
                new SoftwareUnitInfo
                {
                    Name = "SafetyUnit",
                    Kind = SoftwareUnitKinds.Safety,
                    Author = "",
                    NamespacePreset = "",
                    Relations =
                    {
                        new SoftwareUnitRelationInfo
                        {
                            RelatedObject = "Motion",
                            RelationType = "SoftwareUnit",
                        },
                    },
                },
            },
        };

    private static ProjectTreeNode Node(
        string type,
        string name,
        params ProjectTreeNode[] children
    ) =>
        new()
        {
            NodeType = type,
            Name = name,
            Children = children.ToList(),
        };

    private static ProjectTreeObservation Tree() =>
        new(
            @"C:\Projects\Fake.ap21_1",
            new[]
            {
                Seg(ProjectTreeNodeTypes.Device, Device),
                Seg(ProjectTreeNodeTypes.PlcSoftware, Plc),
            },
            null,
            new[]
            {
                Node(
                    ProjectTreeNodeTypes.PlcSoftware,
                    Plc,
                    Node(ProjectTreeNodeTypes.BlockFolder, "Program blocks"),
                    Node(
                        ProjectTreeNodeTypes.SoftwareUnit,
                        "Motion",
                        Node(
                            ProjectTreeNodeTypes.BlockFolder,
                            "Program blocks",
                            Node(ProjectTreeNodeTypes.Fb, "Axis"),
                            Node(
                                ProjectTreeNodeTypes.BlockFolder,
                                "Sub",
                                Node(ProjectTreeNodeTypes.Fc, "Helper")
                            )
                        ),
                        Node(
                            ProjectTreeNodeTypes.TypeFolder,
                            "PLC data types",
                            Node(ProjectTreeNodeTypes.Type, "AxisData")
                        )
                    ),
                    Node(
                        ProjectTreeNodeTypes.SoftwareUnit,
                        "SafetyUnit",
                        Node(ProjectTreeNodeTypes.BlockFolder, "Program blocks")
                    )
                ),
            },
            Array.Empty<ProjectTreeSkippedNodeInfo>(),
            Array.Empty<string>()
        );

    private static ProjectTreeSelectorSegment Seg(string type, string name) =>
        new() { NodeType = type, Name = name };
}

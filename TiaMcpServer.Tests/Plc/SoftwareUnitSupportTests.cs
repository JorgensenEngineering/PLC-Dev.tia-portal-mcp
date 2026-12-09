using Siemens.Engineering.HW;
using Siemens.Engineering.HW.Features;
using Siemens.Engineering.SW;
using Siemens.Engineering.SW.Blocks;
using Siemens.Engineering.SW.Types;
using Siemens.Engineering.SW.Units;
using TiaMcpServer.Contracts.Block;
using TiaMcpServer.Contracts.Plc;
using TiaMcpServer.Contracts.Project;
using TiaMcpServer.Contracts.Worker;
using TiaMcpServer.OpennessWorker.Openness.Block;
using TiaMcpServer.OpennessWorker.Openness.Plc;
using TiaMcpServer.OpennessWorker.Openness.Project;
using TiaMcpServer.OpennessWorker.Worker;
using Xunit;

namespace TiaMcpServer.Tests.Plc;

/// <summary>Standard and safety software units resolve through the one <see cref="SoftwareUnitLocator"/>.</summary>
public class SoftwareUnitSupportTests
{
    [Fact]
    public void Enumerate_ListsStandardUnitsThenSafetyUnitsWithTheirKinds()
    {
        var plc = Plc(out _, out _);

        var units = SoftwareUnitLocator.Enumerate(plc).Select(entry => (entry.Unit.Name, entry.Kind)).ToArray();

        Assert.Equal(new[] { ("Motion", SoftwareUnitKinds.Standard), ("SafetyUnit", SoftwareUnitKinds.Safety) }, units);
    }

    [Fact]
    public void Enumerate_WithoutUnitProviderIsEmpty()
        => Assert.Empty(SoftwareUnitLocator.Enumerate(new PlcSoftware { Name = "PLC" }));

    [Theory]
    [InlineData("motion", SoftwareUnitKinds.Standard)]
    [InlineData("SAFETYUNIT", SoftwareUnitKinds.Safety)]
    public void Find_MatchesEitherKindIgnoringCase(string name, string kind)
        => Assert.Equal(kind, SoftwareUnitLocator.Find(Plc(out _, out _), name).Kind);

    [Fact]
    public void Find_UnknownUnitIsTargetNotFound()
    {
        var error = Assert.Throws<WorkerOperationException>(() => SoftwareUnitLocator.Find(Plc(out _, out _), "Missing"));
        Assert.Equal(WorkerFailureCategories.TargetNotFound, error.FailureCategory);
    }

    [Fact]
    public void Find_WithoutUnitProviderIsTargetNotFound()
    {
        var error = Assert.Throws<WorkerOperationException>(() => SoftwareUnitLocator.Find(new PlcSoftware { Name = "PLC" }, "Motion"));
        Assert.Equal(WorkerFailureCategories.TargetNotFound, error.FailureCategory);
        Assert.Contains("does not expose software units", error.Message);
    }

    [Fact]
    public void Find_SameNameInBothKindsIsRefusedAsAmbiguous()
    {
        var plc = Plc(out _, out _);
        plc.UnitProvider!.UnitGroup.SafetyUnits.Items.Add(new PlcSafetyUnit { Name = "Motion" });

        var error = Assert.Throws<WorkerOperationException>(() => SoftwareUnitLocator.Find(plc, "Motion"));
        Assert.Equal(WorkerFailureCategories.TargetAmbiguous, error.FailureCategory);
    }

    [Fact]
    public void BlockResolver_FindsABlockInTheSafetyUnitByPathAndByName()
    {
        var plc = Plc(out _, out var safety);
        safety.BlockGroup.Blocks.Items.Add(new FB { Name = "SafeMotor", Number = 7 });

        var byPath = BlockTargetResolver.ResolveForExport(plc, BlockAddress.Parse("PLC/Units/SafetyUnit/Blocks/SafeMotor"));
        var byName = BlockTargetResolver.ResolveForExport(plc, BlockAddress.Parse("SafeMotor"));

        Assert.Equal("SafeMotor", byPath.Block!.Name);
        Assert.Same(byPath.Block, byName.Block);
        Assert.Same(safety.ExternalSourceGroup, byPath.ExternalSourceGroup);
    }

    [Fact]
    public void TypeResolver_FindsATypeInTheSafetyUnit()
    {
        var plc = Plc(out _, out var safety);
        safety.TypeGroup.Types.Items.Add(new PlcType { Name = "SafeState" });

        var target = PlcTypeTargetResolver.ResolveForExport(Project(plc), PlcTypeAddress.Parse("PLC/Units/SafetyUnit/Types/SafeState"));

        Assert.Equal("SafeState", target.Type!.Name);
        Assert.Same(safety.ExternalSourceGroup, target.ExternalSourceGroup);
    }

    [Fact]
    public void Tree_ListsBothUnitKindsWithTheirDetails()
    {
        var plc = Plc(out var motion, out var safety);
        motion.Author = "Line team";
        motion.NamespacePreset = "Line.Motion";
        motion.BlockGroup.Blocks.Items.Add(new FB { Name = "Axis", Number = 3, Namespace = "Line.Motion" });
        safety.BlockGroup.Blocks.Items.Add(new FB { Name = "SafeMotor", Number = 7 });

        var roots = new ProjectTreeSnapshotWalker().WalkSnapshot(Project(plc), startSelector: null, depth: null).Roots;
        var nodes = Descendants(roots).ToList();

        var motionNode = nodes.Single(node => node.Name == "Motion");
        Assert.Equal(ProjectTreeNodeTypes.SoftwareUnit, motionNode.NodeType);
        Assert.Equal(new Dictionary<string, string>
        {
            ["UnitKind"] = SoftwareUnitKinds.Standard, ["Author"] = "Line team", ["NamespacePreset"] = "Line.Motion"
        }, motionNode.Details);

        var safetyNode = nodes.Single(node => node.Name == "SafetyUnit");
        Assert.Equal(new Dictionary<string, string> { ["UnitKind"] = SoftwareUnitKinds.Safety }, safetyNode.Details);
        Assert.Contains(Descendants(safetyNode.Children!), node => node.Name == "SafeMotor");

        var axis = nodes.Single(node => node.Name == "Axis");
        Assert.Equal("Motion", axis.Details!["SoftwareUnit"]);
        Assert.Equal("Line.Motion", axis.Details["Namespace"]);
        Assert.False(nodes.Single(node => node.Name == "SafeMotor").Details!.ContainsKey("Namespace"));
    }

    private static PlcSoftware Plc(out PlcUnit motion, out PlcSafetyUnit safety)
    {
        var plc = new PlcSoftware { Name = "PLC" };
        plc.BlockGroup.Name = "Program blocks";
        plc.TagTableGroup.Name = "PLC tags";
        plc.TypeGroup.Name = "PLC data types";
        motion = Unit(new PlcUnit { Name = "Motion" });
        safety = Unit(new PlcSafetyUnit { Name = "SafetyUnit" });
        plc.UnitProvider = new PlcUnitProvider();
        plc.UnitProvider.UnitGroup.Units.Items.Add(motion);
        plc.UnitProvider.UnitGroup.SafetyUnits.Items.Add(safety);
        return plc;
    }

    private static T Unit<T>(T unit) where T : PlcUnitBase
    {
        unit.BlockGroup.Name = "Program blocks";
        unit.TagTableGroup.Name = "PLC tags";
        unit.TypeGroup.Name = "PLC data types";
        return unit;
    }

    private static Siemens.Engineering.Project Project(PlcSoftware plc)
    {
        var project = new Siemens.Engineering.Project();
        var device = new Device { Name = "PLC_1" };
        device.DeviceItems.Items.Add(new DeviceItem { Container = new SoftwareContainer { Software = plc } });
        project.Devices.Items.Add(device);
        return project;
    }

    private static IEnumerable<ProjectTreeNode> Descendants(IEnumerable<ProjectTreeNode> roots)
    {
        foreach (var node in roots)
        {
            yield return node;
            foreach (var child in Descendants(node.Children ?? new List<ProjectTreeNode>()))
                yield return child;
        }
    }
}

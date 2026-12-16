using Siemens.Engineering;
using Siemens.Engineering.HW;
using Siemens.Engineering.HW.Features;
using Siemens.Engineering.SW;
using Siemens.Engineering.SW.Units;
using TiaMcpServer.Contracts.Plc;
using TiaMcpServer.Contracts.Worker;
using TiaMcpServer.OpennessWorker.Openness.Plc;
using TiaMcpServer.OpennessWorker.Worker;
using Xunit;
using SiemensProject = Siemens.Engineering.Project;

namespace TiaMcpServer.Tests.Plc;

/// <summary>
/// Software-unit management through <see cref="SoftwareUnitWriter"/>: native calls, evidence and the
/// safety unit's missing create/delete route.
/// </summary>
public sealed class SoftwareUnitWriterTests
{
    private sealed class Fixture
    {
        public SiemensProject Project { get; } = new() { Path = new FileInfo(@"C:\p\p.ap21_1") };
        public PlcSoftware Plc { get; } = new() { Name = "PLC_1" };
        public PlcUnit Motion { get; } =
            new()
            {
                Name = "Motion",
                Comment = new MultilingualText().With("en-US", "Axis control"),
            };
        public PlcSafetyUnit Safety { get; } =
            new() { Name = "SafetyUnit", Comment = new MultilingualText().With("en-US", "") };

        public Fixture()
        {
            var device = new Device { Name = "Device" };
            device.DeviceItems.Items.Add(
                new DeviceItem { Container = new SoftwareContainer { Software = Plc } }
            );
            Project.Devices.Items.Add(device);
            Project.LanguageSettings.ActiveLanguages.Add(Language.Of("en-US"));
            Plc.UnitProvider = new PlcUnitProvider();
            Units.Items.Add(Motion);
            Motion.Owner = Units;
            Plc.UnitProvider.UnitGroup.SafetyUnits.Items.Add(Safety);
            Units.CreateAction = name => new PlcUnit
            {
                Name = name,
                Comment = new MultilingualText().With("en-US", ""),
            };
        }

        public PlcUnitComposition Units => Plc.UnitProvider!.UnitGroup.Units;
    }

    private static readonly SoftwareUnitTextInfo[] EnglishComment =
    {
        new() { Culture = "en-us", Text = "Conveyor" },
    };

    [Fact]
    public void CreateUnit_CreatesAStandardUnitAndSetsItsProperties()
    {
        var f = new Fixture();
        using var scope = new PlcWriteExecutionScope("create_software_unit");

        var result = SoftwareUnitWriter.CreateUnit(
            f.Project,
            null,
            "Conveyor",
            "Line team",
            "Line.Conveyor",
            EnglishComment
        );

        var created = Assert.Single(f.Units.Items, unit => unit.Name == "Conveyor");
        Assert.Equal(
            ("Line team", "Line.Conveyor", "Conveyor"),
            (created.Author, created.NamespacePreset, created.Comment.Items.Items[0].Text)
        );
        Assert.Equal(("Conveyor", SoftwareUnitKinds.Standard), (result.UnitName, result.UnitKind));
        Assert.Equal(new[] { "author", "namespacePreset", "comment" }, result.AppliedProperties);
        var target = scope.Snapshot()!.Target!;
        Assert.Equal(
            (PlcNameRules.SoftwareUnit, "Conveyor", (string?)null),
            (target.Kind, target.Name, target.UnitName)
        );
        Assert.Equal(PlcWriteMutationStates.Possible, scope.Snapshot()!.MutationState);
    }

    [Fact]
    public void CreateUnit_ACommentCultureOutsideTheProjectLanguagesChangesNothing()
    {
        var f = new Fixture();
        using var scope = new PlcWriteExecutionScope("create_software_unit");

        var error = Assert.Throws<WorkerOperationException>(() =>
            SoftwareUnitWriter.CreateUnit(
                f.Project,
                null,
                "Conveyor",
                null,
                null,
                new[]
                {
                    new SoftwareUnitTextInfo { Culture = "de-DE", Text = "Band" },
                }
            )
        );

        Assert.Equal(WorkerFailureCategories.TargetNotFound, error.FailureCategory);
        Assert.Contains("Project languages: en-US", error.Message);
        Assert.DoesNotContain(f.Units.Items, unit => unit.Name == "Conveyor");
        Assert.Equal(PlcWriteMutationStates.None, scope.Snapshot()!.MutationState);
    }

    [Fact]
    public void UpdateUnit_RenamesFirstThenSetsProperties()
    {
        var f = new Fixture();
        using var scope = new PlcWriteExecutionScope("update_software_unit");

        var result = SoftwareUnitWriter.UpdateUnit(
            f.Project,
            null,
            "motion",
            "Axes",
            "Drives team",
            null,
            EnglishComment
        );

        Assert.Equal(
            ("Axes", "Drives team", "Conveyor"),
            (f.Motion.Name, f.Motion.Author, f.Motion.Comment.Items.Items[0].Text)
        );
        Assert.Equal(new[] { "name", "author", "comment" }, result.AppliedProperties);
        Assert.Equal("Axes", scope.Snapshot()!.Target!.Name);
    }

    [Fact]
    public void UpdateUnit_AnIgnoredRenameFailsBeforeOtherProperties()
    {
        var f = new Fixture();
        f.Motion.IgnoreNameWrites = true;
        using var scope = new PlcWriteExecutionScope("update_software_unit");

        var error = Assert.Throws<WorkerOperationException>(() =>
            SoftwareUnitWriter.UpdateUnit(
                f.Project,
                null,
                "Motion",
                "SafetyUnit",
                "Drives team",
                null,
                null
            )
        );

        Assert.Equal(WorkerFailureCategories.PostconditionFailed, error.FailureCategory);
        Assert.Equal(string.Empty, f.Motion.Author);
        Assert.Equal(
            ("Motion", PlcWriteMutationStates.Possible),
            (scope.Snapshot()!.Target!.Name, scope.Snapshot()!.MutationState)
        );
    }

    [Fact]
    public void UpdateUnit_AMissingCommentCultureIsRefusedBeforeAnySetter()
    {
        var f = new Fixture();
        using var scope = new PlcWriteExecutionScope("update_software_unit");

        var error = Assert.Throws<WorkerOperationException>(() =>
            SoftwareUnitWriter.UpdateUnit(
                f.Project,
                null,
                "Motion",
                null,
                "Drives team",
                null,
                new[]
                {
                    new SoftwareUnitTextInfo { Culture = "de-DE", Text = "Achsen" },
                }
            )
        );

        Assert.Equal(WorkerFailureCategories.TargetNotFound, error.FailureCategory);
        Assert.Equal(string.Empty, f.Motion.Author);
        Assert.Equal(PlcWriteMutationStates.None, scope.Snapshot()!.MutationState);
    }

    [Fact]
    public void UpdateUnit_TheSafetyUnitTakesPropertyChanges()
    {
        var f = new Fixture();

        var result = SoftwareUnitWriter.UpdateUnit(
            f.Project,
            null,
            "SafetyUnit",
            null,
            null,
            "Line.Safety",
            null
        );

        Assert.Equal("Line.Safety", f.Safety.NamespacePreset);
        Assert.Equal(SoftwareUnitKinds.Safety, result.UnitKind);
    }

    [Fact]
    public void DeleteUnit_RemovesAStandardUnit()
    {
        var f = new Fixture();
        using var scope = new PlcWriteExecutionScope("delete_software_unit");

        var result = SoftwareUnitWriter.DeleteUnit(f.Project, null, "MOTION");

        Assert.Empty(f.Units.Items);
        Assert.Equal("Motion", result.UnitName);
        Assert.Equal(
            ("Motion", PlcWriteMutationStates.Possible),
            (scope.Snapshot()!.Target!.Name, scope.Snapshot()!.MutationState)
        );
    }

    [Fact]
    public void DeleteUnit_TheSafetyUnitHasNoNativeDelete()
    {
        var f = new Fixture();
        using var scope = new PlcWriteExecutionScope("delete_software_unit");

        var error = Assert.Throws<WorkerOperationException>(() =>
            SoftwareUnitWriter.DeleteUnit(f.Project, null, "SafetyUnit")
        );

        Assert.Equal(WorkerFailureCategories.TargetKindUnsupported, error.FailureCategory);
        Assert.Contains("no delete", error.Message);
        Assert.Null(scope.Snapshot()!.Target);
        Assert.Equal(PlcWriteMutationStates.None, scope.Snapshot()!.MutationState);
    }

    [Fact]
    public void CreateRelation_AddsTheRelationOnEitherUnitKind()
    {
        var f = new Fixture();
        using var scope = new PlcWriteExecutionScope("create_unit_relation");

        var result = SoftwareUnitWriter.CreateRelation(
            f.Project,
            null,
            "SafetyUnit",
            "Motion",
            "SoftwareUnit"
        );

        var relation = Assert.Single(f.Safety.Relations.Items);
        Assert.Equal(
            ("Motion", UnitRelationType.SoftwareUnit),
            (relation.RelatedObject, relation.RelationType)
        );
        Assert.Equal(("Motion", "SoftwareUnit"), (result.RelatedObject, result.RelationType));
        var target = scope.Snapshot()!.Target!;
        Assert.Equal(
            (PlcNameRules.UnitRelation, "SafetyUnit", "Motion"),
            (target.Kind, target.UnitName, target.Name)
        );
    }

    [Fact]
    public void CreateRelation_PortalRefusalOfADuplicateReachesTheCaller()
    {
        var f = new Fixture();
        f.Motion.Relations.Create("RecipeDb", UnitRelationType.NonUnitDB);
        using var scope = new PlcWriteExecutionScope("create_unit_relation");

        Assert.Throws<EngineeringTargetInvocationException>(() =>
            SoftwareUnitWriter.CreateRelation(f.Project, null, "Motion", "RecipeDb", "NonUnitDB")
        );
        Assert.Equal(PlcWriteMutationStates.Possible, scope.Snapshot()!.MutationState);
    }

    [Fact]
    public void DeleteRelation_MatchesTheTargetIgnoringCase()
    {
        var f = new Fixture();
        f.Motion.Relations.Create("RecipeDb", UnitRelationType.NonUnitDB);

        var result = SoftwareUnitWriter.DeleteRelation(f.Project, null, "Motion", "recipedb");

        Assert.Empty(f.Motion.Relations.Items);
        Assert.Equal(("RecipeDb", "NonUnitDB"), (result.RelatedObject, result.RelationType));
    }

    [Fact]
    public void DeleteRelation_AMissingRelationIsTargetNotFound()
    {
        var error = Assert.Throws<WorkerOperationException>(() =>
            SoftwareUnitWriter.DeleteRelation(new Fixture().Project, null, "Motion", "Missing")
        );

        Assert.Equal(WorkerFailureCategories.TargetNotFound, error.FailureCategory);
    }

    [Fact]
    public void UnknownUnitIsTargetNotFoundForEveryUnitWrite()
    {
        var f = new Fixture();

        foreach (
            var write in new Action[]
            {
                () =>
                    SoftwareUnitWriter.UpdateUnit(
                        f.Project,
                        null,
                        "Missing",
                        "X",
                        null,
                        null,
                        null
                    ),
                () => SoftwareUnitWriter.DeleteUnit(f.Project, null, "Missing"),
                () =>
                    SoftwareUnitWriter.CreateRelation(
                        f.Project,
                        null,
                        "Missing",
                        "Motion",
                        "SoftwareUnit"
                    ),
                () => SoftwareUnitWriter.DeleteRelation(f.Project, null, "Missing", "Motion"),
            }
        )
        {
            Assert.Equal(
                WorkerFailureCategories.TargetNotFound,
                Assert.Throws<WorkerOperationException>(write).FailureCategory
            );
        }
    }
}

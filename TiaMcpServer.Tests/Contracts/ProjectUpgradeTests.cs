using TiaMcpServer.Contracts.Project;
using TiaMcpServer.Contracts.Worker;
using Xunit;

namespace TiaMcpServer.Tests.Contracts;

/// <summary>The naming and identity rules for open_project upgrade:true (ADR-0035, pre-V21 upgrade probe).</summary>
public class ProjectUpgradeTests
{
    private const string Source = @"C:\Plants\Old Line\Machine.ap20";

    [Fact]
    public void Prediction_IsNamedAfterTheSourceFolder()
    {
        Assert.Equal(@"C:\Plants\Old Line_V21_1", ProjectUpgrade.DestinationFolder(Source));
        Assert.Equal(
            @"C:\Plants\Old Line_V21_1\Old Line_V21_1.ap21_1",
            ProjectUpgrade.PredictedProjectPath(Source)
        );
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(@"C:\Machine.ap20")]
    public void Prediction_NeedsASourceFolderWithAParent(string? source)
    {
        Assert.Null(ProjectUpgrade.DestinationFolder(source));
        Assert.Null(ProjectUpgrade.PredictedProjectPath(source));
    }

    [Theory]
    [InlineData(@"C:\Plants\Old Line_V21_1\Old Line_V21_1.ap21_1")]
    [InlineData(@"C:\Plants\Old Line_V21_1_1\Old Line_V21_1_1.ap21_1")]
    [InlineData(@"c:\plants\OLD LINE_V21_1\Copy.AP21_1")]
    public void UpgradedCopy_IsASuffixedSiblingFolderWithACurrentProject(string upgraded) =>
        Assert.True(ProjectUpgrade.IsUpgradedCopyOf(Source, upgraded));

    [Theory]
    [InlineData(null)]
    [InlineData(@"C:\Plants\Old Line\Machine.ap20")]
    [InlineData(@"C:\Plants\Old Line\Old Line_V21_1.ap21_1")]
    [InlineData(@"C:\Plants\Old Line_V21_1\Old Line_V21_1.ap21")]
    [InlineData(@"C:\Plants\Other_V21_1\Other_V21_1.ap21_1")]
    [InlineData(@"C:\Elsewhere\Old Line_V21_1\Old Line_V21_1.ap21_1")]
    [InlineData(@"C:\Plants\Old Line_V21_1\Nested\Old Line_V21_1.ap21_1")]
    [InlineData(@"C:\Plants\Old Line_V21\Old Line_V21.ap21_1")]
    public void UpgradedCopy_RefusesAnyOtherProject(string? upgraded) =>
        Assert.False(ProjectUpgrade.IsUpgradedCopyOf(Source, upgraded));

    [Fact]
    public void Timeout_IsSixtyMinutesOnlyForAnUpgradingOpen()
    {
        var configured = TimeSpan.FromMinutes(5);
        Assert.Equal(
            TimeSpan.FromMinutes(60),
            ProjectUpgrade.TimeoutFor(
                new WorkerRequest { Method = "open_project", Upgrade = true },
                configured
            )
        );
        Assert.Equal(
            configured,
            ProjectUpgrade.TimeoutFor(new WorkerRequest { Method = "open_project" }, configured)
        );
        Assert.Equal(
            configured,
            ProjectUpgrade.TimeoutFor(
                new WorkerRequest { Method = "save_project", Upgrade = true },
                configured
            )
        );
        Assert.Equal(
            configured,
            ProjectUpgrade.TimeoutFor(new WorkerRequest { Method = "hello" }, configured)
        );
        Assert.Equal(
            TimeSpan.FromMinutes(60),
            ProjectUpgrade.TimeoutFor(
                new WorkerRequest { Method = "open_project", Upgrade = true },
                TimeSpan.FromMinutes(60)
            )
        );
    }
}

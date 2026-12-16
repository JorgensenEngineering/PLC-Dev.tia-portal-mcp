using TiaMcpServer.Contracts.Diagnostics;
using TiaMcpServer.Contracts.Paths;
using TiaMcpServer.Contracts.Project;
using Xunit;

namespace TiaMcpServer.Tests.Contracts;

/// <summary>
/// F-0008: engineering files are one family per kind (major 21 plus an optional minor), and the version rules
/// follow the minor of the TIA Portal installation in use. These tests pass the minor explicitly, so they never
/// change the process-wide <see cref="EngineeringFileExtensions.CurrentMinor"/>.
/// </summary>
public sealed class V21xFileFamilyTests
{
    [Theory]
    [InlineData(@"C:\P\Line.ap21", "ap", 0)]
    [InlineData(@"C:\P\Line.ap21_1", "ap", 1)]
    [InlineData(@"C:\P\Line.AP21_2", "ap", 2)]
    [InlineData(@"C:\P\Line.ap21_12", "ap", 12)]
    [InlineData(@"C:\P\Lib.al21_3", "al", 3)]
    [InlineData(@"C:\P\Lib.als21_2", "als", 2)]
    [InlineData(@"C:\P\Lib.amc21", "amc", 0)]
    [InlineData("Backup.zap21_2", "zap", 2)]
    [InlineData("Backup.zal21_1", "zal", 1)]
    public void TryGetMinor_ReadsEveryFamilyMember(string path, string stem, int expected)
    {
        Assert.True(EngineeringFileExtensions.TryGetMinor(path, stem, out var minor));
        Assert.Equal(expected, minor);
    }

    [Theory]
    [InlineData(@"C:\P\Line.ap21_", "ap")]
    [InlineData(@"C:\P\Line.ap21_0", "ap")]
    [InlineData(@"C:\P\Line.ap21_x", "ap")]
    [InlineData(@"C:\P\Line.ap21_1234", "ap")]
    [InlineData(@"C:\P\Line.ap22", "ap")]
    [InlineData(@"C:\P\Line.ap20", "ap")]
    [InlineData(@"C:\P\Line.ap211", "ap")]
    [InlineData(@"C:\P\Lib.als21", "al")]
    [InlineData(@"C:\P\Line", "ap")]
    [InlineData(null, "ap")]
    public void TryGetMinor_RejectsOtherExtensions(string? path, string stem) =>
        Assert.False(EngineeringFileExtensions.TryGetMinor(path, stem, out _));

    [Theory]
    [InlineData(@"C:\P\Line.ap21_2", true)]
    [InlineData(@"C:\P\Line.ap21_10", true)]
    [InlineData(@"C:\P\Line.ap22", false)]
    public void IsProject_AcceptsEveryV21xMember(string path, bool expected) =>
        Assert.Equal(expected, EngineeringFileExtensions.IsProject(path));

    [Theory]
    [InlineData(@"C:\P\Line.ap21", 1, true)]
    [InlineData(@"C:\P\Line.ap21_1", 1, false)]
    [InlineData(@"C:\P\Line.ap21", 2, true)]
    [InlineData(@"C:\P\Line.ap21_1", 2, true)]
    [InlineData(@"C:\P\Line.ap21_2", 2, false)]
    public void IsLegacyProject_IsOlderThanTheCurrentMinor(
        string path,
        int currentMinor,
        bool expected
    ) => Assert.Equal(expected, EngineeringFileExtensions.IsLegacyProject(path, currentMinor));

    [Theory]
    [InlineData(@"C:\P\Line.ap21", 2, @"C:\P\Line.ap21_2")]
    [InlineData(@"C:\P\Line.ap21_1", 2, @"C:\P\Line.ap21_2")]
    [InlineData(@"C:\P\Line.ap21_2", 2, null)]
    [InlineData(@"C:\P\Line.ap21", 1, @"C:\P\Line.ap21_1")]
    public void UpgradedProjectPath_TakesTheCurrentMinor(
        string path,
        int currentMinor,
        string? expected
    ) => Assert.Equal(expected, EngineeringFileExtensions.UpgradedProjectPath(path, currentMinor));

    [Theory]
    [InlineData(@"C:\L\Lib.al21_1", 2, @"C:\L\Lib.al21_2")]
    [InlineData(@"C:\L\Lib.al21", 1, @"C:\L\Lib.al21_1")]
    [InlineData(@"C:\L\Lib.al21_2", 2, null)]
    public void UpgradedLibraryPath_TakesTheCurrentMinor(
        string path,
        int currentMinor,
        string? expected
    ) => Assert.Equal(expected, EngineeringFileExtensions.UpgradedLibraryPath(path, currentMinor));

    [Theory]
    [InlineData("Line", 2, 2, "Line.zap21_2")]
    [InlineData("Line.zap21_1", 2, 2, "Line.zap21_1")]
    [InlineData("Line", 1, 2, "Line.zap21_1")]
    [InlineData("Line.zap21_2", 1, 2, "Line.zap21_1")]
    [InlineData("Line.zap21_2", 0, 2, "Line.zap21")]
    [InlineData("Line", 0, 1, "Line.zap21")]
    public void ProjectArchiveExtension_KeepsAnOlderSourceForm(
        string name,
        int sourceMinor,
        int currentMinor,
        string expected
    ) =>
        Assert.Equal(
            expected,
            EngineeringFileExtensions.EnsureProjectArchiveExtension(name, sourceMinor, currentMinor)
        );

    [Theory]
    [InlineData(0, "_V21")]
    [InlineData(1, "_V21_1")]
    [InlineData(2, "_V21_2")]
    public void UpgradeFolderSuffix_FollowsTheMinor(int minor, string expected) =>
        Assert.Equal(expected, ProjectUpgrade.FolderSuffixFor(minor));

    [Fact]
    public void PreV21Upgrade_OnV212_PredictsAndAcceptsTheV212Copy()
    {
        const string source = @"C:\Projects\Line\Line.ap20";

        Assert.Equal(
            @"C:\Projects\Line_V21_2\Line_V21_2.ap21_2",
            ProjectUpgrade.PredictedProjectPath(source, 2)
        );
        Assert.True(
            ProjectUpgrade.IsUpgradedCopyOf(
                source,
                @"C:\Projects\Line_V21_2_1\Line_V21_2_1.ap21_2",
                2
            )
        );
        Assert.False(
            ProjectUpgrade.IsUpgradedCopyOf(source, @"C:\Projects\Line_V21_1\Line_V21_1.ap21_1", 2)
        );
    }

    [Theory]
    [InlineData("21.1", 1)]
    [InlineData("21.2", 2)]
    [InlineData("21.12", 12)]
    [InlineData("21.0", null)]
    [InlineData("20.0", null)]
    [InlineData("21", null)]
    [InlineData("21.x", null)]
    [InlineData("AllowList", null)]
    public void InstallationMinor_AcceptsV21xKeysThatCanServeTheApi(string key, int? expected) =>
        Assert.Equal(expected, OpennessApiTarget.InstallationMinor(key));

    [Fact]
    public void OrderInstallationKeys_PutsTheNewestFirst() =>
        Assert.Equal(
            new[] { "21.3", "21.2", "21.1" },
            OpennessApiTarget.OrderInstallationKeys(
                new[] { "21.0", "21.1", "21.3", "AllowList", "21.2", null }
            )
        );

    [Theory]
    [InlineData(0, "V21")]
    [InlineData(1, "V21.1")]
    [InlineData(2, "V21.2")]
    public void PortalVersionName_NamesTheMinor(int minor, string expected) =>
        Assert.Equal(expected, OpennessApiTarget.PortalVersionName(minor));

    [Theory]
    [InlineData(
        @"C:\Program Files\Siemens\Automation\Portal V21.2\PublicAPI\V21.1\net48",
        @"C:\Program Files\Siemens\Automation\Portal V21.2"
    )]
    [InlineData(@"D:\TIA\PublicAPI\V21.1\net48\", @"D:\TIA")]
    [InlineData(@"D:\TIA\api", null)]
    [InlineData(null, null)]
    public void InstallationRootOf_ReadsTheRootAboveAnApiFolder(
        string? apiDirectory,
        string? expected
    ) => Assert.Equal(expected, OpennessApiTarget.InstallationRootOf(apiDirectory));

    [Theory]
    [InlineData(@"D:\TIA V21.2\Bin\Siemens.Automation.Portal.exe", @"D:\TIA V21.2", true)]
    [InlineData(@"D:\TIA V21.20\Bin\Siemens.Automation.Portal.exe", @"D:\TIA V21.2", false)]
    [InlineData(@"C:\Program Files\Siemens\Automation\Portal V21.1\Bin\x.exe", null, true)]
    [InlineData(@"C:\Program Files\Siemens\Automation\Portal V21\Bin\x.exe", null, false)]
    public void IsTargetPortalExecutable_UsesTheSelectedInstallationRoot(
        string path,
        string? root,
        bool expected
    ) => Assert.Equal(expected, OpennessApiTarget.IsTargetPortalExecutable(path, root));
}

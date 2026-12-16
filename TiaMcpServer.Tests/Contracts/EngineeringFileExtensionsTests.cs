using TiaMcpServer.Contracts.Paths;
using Xunit;

namespace TiaMcpServer.Tests.Contracts;

public class EngineeringFileExtensionsTests
{
    [Theory]
    [InlineData(@"C:\Projects\Line\Line.ap21_1")]
    [InlineData(@"C:\Projects\Line\Line.ap21")]
    [InlineData(@"C:\Projects\Line\Line.AP21_1")]
    [InlineData(@"\\server\share\Line.ap21_1")]
    [InlineData("C:/Projects/Line/Line.ap21_1")]
    [InlineData("Line.ap21_1")]
    public void IsProject_AcceptsBothFamilies(string path) =>
        Assert.True(EngineeringFileExtensions.IsProject(path));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(@"C:\Projects\Line")]
    [InlineData(@"C:\Projects\Line.ap20")]
    [InlineData(@"C:\Projects\Line.ap22")]
    [InlineData(@"C:\Projects\Line.ap21x")]
    [InlineData(@"C:\Projects\Line.ap2")]
    [InlineData(@"C:\Projects\Line.zap21_1")]
    [InlineData(@"C:\Projects\Line.als21_1")]
    [InlineData(@"C:\Projects\Line.ap21_1.bak")]
    public void IsProject_RejectsOtherFiles(string? path) =>
        Assert.False(EngineeringFileExtensions.IsProject(path));

    [Theory]
    [InlineData(@"C:\Sessions\Local.als21_1", true, false)]
    [InlineData(@"C:\Sessions\Local.als21", true, false)]
    [InlineData(@"C:\Sessions\Local.amc21_1", false, true)]
    [InlineData(@"C:\Sessions\Local.AMC21", false, true)]
    [InlineData(@"C:\Sessions\Local.ap21_1", false, false)]
    public void LocalSessionPredicatesSeparateOpenerAndEngineeringFiles(
        string path,
        bool session,
        bool engineering
    )
    {
        Assert.Equal(session, EngineeringFileExtensions.IsLocalSession(path));
        Assert.Equal(engineering, EngineeringFileExtensions.IsLocalEngineering(path));
    }

    [Theory]
    [InlineData(@"C:\Libraries\Lib.al21_1", true, false)]
    [InlineData(@"C:\Libraries\Lib.al21", true, false)]
    [InlineData(@"C:\Libraries\Lib.zal21_1", false, true)]
    [InlineData(@"C:\Libraries\Lib.zal21", false, true)]
    [InlineData(@"C:\Libraries\Lib.zap21_1", false, false)]
    public void LibraryPredicatesSeparateLibrariesAndArchives(
        string path,
        bool library,
        bool archive
    )
    {
        Assert.Equal(library, EngineeringFileExtensions.IsGlobalLibrary(path));
        Assert.Equal(archive, EngineeringFileExtensions.IsLibraryArchive(path));
    }

    [Theory]
    [InlineData(@"C:\Archives\Line.zap21_1", true)]
    [InlineData(@"C:\Archives\Line.zap21", true)]
    [InlineData(@"C:\Archives\Line.zal21_1", false)]
    public void IsProjectArchive(string path, bool expected) =>
        Assert.Equal(expected, EngineeringFileExtensions.IsProjectArchive(path));

    [Theory]
    [InlineData("Backup", "Backup" + EngineeringFileExtensions.CurrentProjectArchive)]
    [InlineData("Backup.zap21_1", "Backup.zap21_1")]
    [InlineData("Backup.ZAP21_1", "Backup.ZAP21_1")]
    [InlineData("Backup.zap21", "Backup.zap21")]
    [InlineData("Backup.zap21_", "Backup.zap21_" + EngineeringFileExtensions.CurrentProjectArchive)]
    [InlineData("Backup.zap21x", "Backup.zap21x" + EngineeringFileExtensions.CurrentProjectArchive)]
    public void EnsureProjectArchiveExtension_IsIdempotentForEveryAcceptedSuffix(
        string name,
        string expected
    ) => Assert.Equal(expected, EngineeringFileExtensions.EnsureProjectArchiveExtension(name));

    [Fact]
    public void EnsureExtension_NeverAppendsToAnAcceptedV211Name() =>
        Assert.Equal(
            "x.zap21_1",
            EngineeringFileExtensions.EnsureExtension(
                "x.zap21_1",
                EngineeringFileExtensions.ProjectArchiveExtensions,
                EngineeringFileExtensions.LegacyProjectArchive
            )
        );

    [Fact]
    public void ProducedExtensionsAreAccepted()
    {
        Assert.Contains(
            EngineeringFileExtensions.CurrentProjectArchive,
            EngineeringFileExtensions.ProjectArchiveExtensions
        );
        Assert.Contains(
            EngineeringFileExtensions.CurrentLibraryArchive,
            EngineeringFileExtensions.LibraryArchiveExtensions
        );
    }

    [Fact]
    public void ProjectTextNamesBothFamilies() =>
        Assert.Equal(".ap21_1/.ap21", EngineeringFileExtensions.ProjectText);

    [Fact]
    public void ProjectSearchPatternFindsBothFamiliesAndTheFilterKeepsOnlyProjects()
    {
        var directory = Directory.CreateTempSubdirectory("tia-mcp-ext-").FullName;
        try
        {
            foreach (
                var name in new[]
                {
                    "Copy.ap21_1",
                    "Old.ap21",
                    "Copy.ap21_1.bak",
                    "Copy.ap21x",
                    "Copy.zap21_1",
                }
            )
                File.WriteAllText(Path.Combine(directory, name), string.Empty);

            var found = Directory
                .GetFiles(
                    directory,
                    EngineeringFileExtensions.ProjectSearchPattern,
                    SearchOption.AllDirectories
                )
                .Where(EngineeringFileExtensions.IsProject)
                .Select(Path.GetFileName)
                .OrderBy(name => name, StringComparer.Ordinal)
                .ToArray();

            Assert.Equal(new[] { "Copy.ap21_1", "Old.ap21" }, found);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Theory]
    [InlineData(@"C:\Projects\Line\Line.ap21", true)]
    [InlineData(@"C:\Projects\Line\Line.AP21", true)]
    [InlineData(@"C:\Projects\Line\Line.ap21_1", false)]
    [InlineData(@"C:\Projects\Line\Line.als21", false)]
    [InlineData(null, false)]
    public void IsLegacyProject_IsOnlyTheV21ProjectExtension(string? path, bool expected) =>
        Assert.Equal(expected, EngineeringFileExtensions.IsLegacyProject(path));

    [Theory]
    [InlineData(@"C:\Projects\Line\Line.ap21", @"C:\Projects\Line\Line.ap21_1")]
    [InlineData(@"C:\Projects\Line\Line.AP21", @"C:\Projects\Line\Line.ap21_1")]
    [InlineData(@"C:\Projects\Line\Line.ap21_1", null)]
    [InlineData(null, null)]
    public void UpgradedProjectPath_IsTheV211SiblingOfAV21Project(string? path, string? expected) =>
        Assert.Equal(expected, EngineeringFileExtensions.UpgradedProjectPath(path));

    [Theory]
    [InlineData("Line", false, "Line.zap21_1")]
    [InlineData("Line.zap21_1", false, "Line.zap21_1")]
    [InlineData("Line.zap21", false, "Line.zap21")]
    [InlineData("Line", true, "Line.zap21")]
    [InlineData("Line.zap21_1", true, "Line.zap21")]
    [InlineData("Line.ZAP21_1", true, "Line.zap21")]
    [InlineData("Line.zap21", true, "Line.zap21")]
    public void ProjectArchiveExtension_FollowsTheSourceFamily(
        string name,
        bool legacySource,
        string expected
    ) =>
        Assert.Equal(
            expected,
            EngineeringFileExtensions.EnsureProjectArchiveExtension(
                name,
                sourceMinor: legacySource ? 0 : 1,
                currentMinor: 1
            )
        );

    [Theory]
    [InlineData(@"C:\Projects\Line\Line.ap20")]
    [InlineData(@"C:\Projects\Line\Line.AP18")]
    [InlineData(@"C:\Projects\Line\Line.ap15_1")]
    [InlineData(@"C:\Projects\Line\Line.ap13")]
    [InlineData("Line.ap19")]
    public void IsPreV21Project_AcceptsOlderProjectFiles(string path) =>
        Assert.True(EngineeringFileExtensions.IsPreV21Project(path));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(@"C:\Projects\Line")]
    [InlineData(@"C:\Projects\Line.ap21")]
    [InlineData(@"C:\Projects\Line.ap21_1")]
    [InlineData(@"C:\Projects\Line.ap22")]
    [InlineData(@"C:\Projects\Line.ap2")]
    [InlineData(@"C:\Projects\Line.ap200")]
    [InlineData(@"C:\Projects\Line.ap20_")]
    [InlineData(@"C:\Projects\Line.ap20x")]
    [InlineData(@"C:\Projects\Line.ap1a")]
    [InlineData(@"C:\Projects\Line.zap20")]
    [InlineData(@"C:\Projects\Line.als20")]
    [InlineData(@"C:\Projects\Line.al20")]
    public void IsPreV21Project_RejectsCurrentAndOtherFiles(string? path) =>
        Assert.False(EngineeringFileExtensions.IsPreV21Project(path));
}

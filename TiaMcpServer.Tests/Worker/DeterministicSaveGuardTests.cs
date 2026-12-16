using System.Text.RegularExpressions;
using TiaMcpServer.Tests.TestSupport;
using Xunit;

namespace TiaMcpServer.Tests.Worker;

/// <summary>
/// The worker saves projects and global libraries only with an explicit
/// <c>ProjectSaveMode</c>. With <c>ProjectSaveMode.None</c>, a save that would require a V21.1
/// format upgrade fails with <c>EngineeringProjectVersionException</c> instead of whatever the
/// parameterless overload does; an upgrade must be an explicit choice. <c>LocalSession.Save()</c>
/// has no mode overload and is exempt. This guard also catches a parameterless save arriving
/// through an upstream merge. Comment lines are ignored.
/// </summary>
public class DeterministicSaveGuardTests
{
    private static readonly Regex ParameterlessSave = new(
        @"(?<!LocalSession)\.Save\(\s*\)",
        RegexOptions.Compiled
    );

    [Theory]
    [InlineData("project.Save();", true)]
    [InlineData("((UserGlobalLibrary)library).Save( );", true)]
    [InlineData("project.Save(ProjectSaveMode.None);", false)]
    [InlineData("local.LocalSession.Save();", false)]
    public void GuardRecognizesParameterlessSaves(string line, bool flagged) =>
        Assert.Equal(flagged, ParameterlessSave.IsMatch(line));

    [Fact]
    public void WorkerSavesProjectsAndLibrariesWithAnExplicitMode()
    {
        var offenders = new List<string>();
        foreach (
            var file in Directory.EnumerateFiles(
                RepositoryFiles.Path("TiaMcpServer.OpennessWorker"),
                "*.cs",
                SearchOption.AllDirectories
            )
        )
        {
            var relative = Path.GetRelativePath(RepositoryFiles.Root, file);
            if (relative.Split(Path.DirectorySeparatorChar).Any(part => part is "bin" or "obj"))
                continue;

            var lines = File.ReadAllLines(file);
            for (var index = 0; index < lines.Length; index++)
            {
                if (
                    !lines[index].TrimStart().StartsWith("//", StringComparison.Ordinal)
                    && ParameterlessSave.IsMatch(lines[index])
                )
                    offenders.Add($"{relative}:{index + 1}: {lines[index].Trim()}");
            }
        }

        Assert.True(
            offenders.Count == 0,
            "Save projects and global libraries with Save(ProjectSaveMode.None):\n"
                + string.Join("\n", offenders)
        );
    }

    /// <summary>
    /// Upgrading a V21 project is irreversible for V21, so the worker may request it only where
    /// save_project's explicit saveAsNewVersion opt-in selects it (F-0003).
    /// </summary>
    [Fact]
    public void SaveAsNewVersionAppearsOnlyBehindTheExplicitOptIn()
    {
        // Whitespace-insensitive (SourcePins), so formatter line wrapping does not move the pins.
        const string upgrade = "ProjectSaveMode.SaveAsNewVersion";
        var uses = new SortedDictionary<string, int>(StringComparer.Ordinal);
        var sources = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (
            var file in Directory.EnumerateFiles(
                RepositoryFiles.Path("TiaMcpServer.OpennessWorker"),
                "*.cs",
                SearchOption.AllDirectories
            )
        )
        {
            var relative = Path.GetRelativePath(RepositoryFiles.Root, file);
            if (relative.Split(Path.DirectorySeparatorChar).Any(part => part is "bin" or "obj"))
                continue;
            var code = string.Join(
                "\n",
                File.ReadAllLines(file)
                    .Where(line => !line.TrimStart().StartsWith("//", StringComparison.Ordinal))
            );
            var count = SourcePins.Count(code, upgrade);
            if (count == 0)
                continue;
            uses[Path.GetFileName(file)] = count;
            sources[Path.GetFileName(file)] = code;
        }

        Assert.Equal(
            new SortedDictionary<string, int>(StringComparer.Ordinal)
            {
                ["LibraryWriter.cs"] = 1,
                ["ProjectLifecycleService.cs"] = 1,
            },
            uses
        );
        SourcePins.Contains(
            "user.Save(item.SaveAsNewVersion == true ? ProjectSaveMode.SaveAsNewVersion : ProjectSaveMode.None);",
            sources["LibraryWriter.cs"]
        );
        SourcePins.Contains(
            "project.Save(saveAsNewVersion ? ProjectSaveMode.SaveAsNewVersion : ProjectSaveMode.None);",
            sources["ProjectLifecycleService.cs"]
        );
    }
}

using TiaMcpServer.Contracts.Paths;

namespace TiaMcpServer.Contracts.Project;

/// <summary>
/// Pure path comparison: is a directory the open project's own folder or anywhere inside it? The VCI
/// write domain uses it to refuse a workspace root inside the bound project folder. Archive output is not
/// checked here: Portal refuses archiving into the project folder natively (ADR-0033). Kept
/// dependency-free (no Siemens types) so it is directly unit-testable.
/// </summary>
public static class ProjectFolderContainment
{
    /// <summary>
    /// True when <paramref name="directory"/> resolves to the directory that contains
    /// <paramref name="projectFilePath"/> (the open project's .apXX file) or any directory nested
    /// inside it, at any depth. Both inputs are full-path-normalized and compared case-insensitively,
    /// ignoring a trailing directory separator. A sibling directory that merely shares a name prefix
    /// (e.g. "SimpleProjectBackup" next to "SimpleProject") is not flagged - the nesting check is
    /// separator-bounded.
    /// </summary>
    public static bool IsWithinProjectFolder(string directory, string projectFilePath)
    {
        if (string.IsNullOrWhiteSpace(directory) || string.IsNullOrWhiteSpace(projectFilePath))
        {
            return false;
        }

        var projectDirectory = WindowsPath.GetDirectoryName(projectFilePath);
        if (string.IsNullOrWhiteSpace(projectDirectory))
        {
            return false;
        }

        var normalizedDirectory = Normalize(directory);
        var normalizedProjectDirectory = Normalize(projectDirectory);

        if (
            string.Equals(
                normalizedDirectory,
                normalizedProjectDirectory,
                StringComparison.OrdinalIgnoreCase
            )
        )
        {
            return true;
        }

        var projectDirectoryWithSeparator =
            normalizedProjectDirectory + WindowsPath.SeparatorFor(normalizedProjectDirectory);
        return normalizedDirectory.StartsWith(
            projectDirectoryWithSeparator,
            StringComparison.OrdinalIgnoreCase
        );
    }

    private static string Normalize(string path) =>
        WindowsPath.TrimEndingSeparators(WindowsPath.GetFullPath(path));
}

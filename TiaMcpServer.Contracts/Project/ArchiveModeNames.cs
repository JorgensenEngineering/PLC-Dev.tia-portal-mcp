using TiaMcpServer.Contracts.Paths;

namespace TiaMcpServer.Contracts.Project;

public static class ArchiveModeNames
{
    public const string None = "None";
    public const string DiscardRestorableData = "DiscardRestorableData";
    public const string Compressed = "Compressed";
    public const string DiscardRestorableDataAndCompressed = "DiscardRestorableDataAndCompressed";

    /// <summary>
    /// The single-file archive extension appended to compressed archives. Siemens.Engineering.Project.Archive
    /// does not append one itself even when the target name omits it - observed on live TIA Portal
    /// V21 and V21.1 instances, where a Compressed-mode archive was written with no file extension.
    /// </summary>
    public const string CompressedFileExtension = EngineeringFileExtensions.CurrentProjectArchive;

    public static bool TryNormalize(string? value, out string normalized, out string? error)
    {
        if (value is null || string.IsNullOrWhiteSpace(value))
        {
            normalized = Compressed;
            error = null;
            return true;
        }

        var trimmed = value.Trim();
        foreach (
            var candidate in new[]
            {
                None,
                DiscardRestorableData,
                Compressed,
                DiscardRestorableDataAndCompressed,
            }
        )
        {
            if (string.Equals(candidate, trimmed, StringComparison.OrdinalIgnoreCase))
            {
                normalized = candidate;
                error = null;
                return true;
            }
        }

        normalized = Compressed;
        error =
            $"Invalid archive mode '{value}'. Use None, DiscardRestorableData, Compressed, or DiscardRestorableDataAndCompressed.";
        return false;
    }

    /// <summary>
    /// Only Compressed and DiscardRestorableDataAndCompressed produce a single retrievable archive
    /// file; None and DiscardRestorableData write a project folder instead, which has no extension
    /// to add. Idempotent: a name already ending with any accepted archive extension (any casing,
    /// V21 or V21.1 form) is left alone. Callers must pass a non-blank <paramref name="archiveName"/>
    /// - this method does not validate it.
    /// </summary>
    /// <param name="sourceProjectPath">The archived project's path; a source older than the current V21.x gets
    /// the archive extension Portal writes for it (see <see cref="EngineeringFileExtensions.EnsureProjectArchiveExtension(string, int, int)"/>).</param>
    public static string EnsureArchiveExtension(
        string archiveName,
        string normalizedMode,
        string? sourceProjectPath = null
    )
    {
        var isCompressedMode =
            string.Equals(normalizedMode, Compressed, StringComparison.OrdinalIgnoreCase)
            || string.Equals(
                normalizedMode,
                DiscardRestorableDataAndCompressed,
                StringComparison.OrdinalIgnoreCase
            );

        return isCompressedMode
            ? EngineeringFileExtensions.EnsureProjectArchiveExtension(
                archiveName,
                EngineeringFileExtensions.ProjectMinorOrCurrent(sourceProjectPath),
                EngineeringFileExtensions.CurrentMinor
            )
            : archiveName;
    }
}

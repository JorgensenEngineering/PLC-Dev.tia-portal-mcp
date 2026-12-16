using TiaMcpServer.Contracts.Paths;
using TiaMcpServer.Contracts.Worker;

namespace TiaMcpServer.Contracts.Project;

/// <summary>
/// Opening a pre-V21 project as an upgraded V21.1 copy through <c>open_project</c> with <c>upgrade:true</c>
/// (F-0007). The naming rule is what TIA Portal V21.1 did with V18 and V20 sources in the pre-V21 upgrade
/// probe: <c>Projects.OpenWithUpgrade</c> writes the copy into a new sibling of the source folder, named after the
/// source <em>folder</em> with <see cref="FolderSuffix"/>, and adds <c>_1</c> when that folder exists. Portal
/// chooses the folder; the host predicts it for previews only and binds to the project Portal returns. On a later
/// V21.x the suffix and extension follow its minor (<c>_V21_2</c>, <c>.ap21_2</c>), which is unverified (F-0008).
/// </summary>
public static class ProjectUpgrade
{
    /// <summary>
    /// Appended to the source folder's name for the upgraded copy's folder and project file:
    /// <c>_V21_1</c> on V21.1, following <see cref="EngineeringFileExtensions.CurrentMinor"/>.
    /// </summary>
    public static string FolderSuffix => FolderSuffixFor(EngineeringFileExtensions.CurrentMinor);

    /// <summary>V21.1's folder suffix, for compile-time texts such as tool descriptions.</summary>
    public const string TargetFolderSuffix = "_V21_1";

    /// <summary>The folder suffix for <paramref name="minor"/>: <c>_V21</c>, <c>_V21_1</c>, <c>_V21_2</c>, …</summary>
    public static string FolderSuffixFor(int minor) =>
        "_V" + EngineeringFileExtensions.Major + (minor == 0 ? string.Empty : "_" + minor);

    /// <summary>
    /// How long the <c>open_project</c> request with <c>upgrade:true</c> waits for the worker: the largest
    /// configurable worker timeout. Observed upgrades took 3 minutes for 126 MB and 12–13 minutes for 1.4 GB.
    /// </summary>
    public static readonly TimeSpan RequestTimeout = TimeSpan.FromMinutes(60);

    /// <summary>
    /// The worker timeout for <paramref name="request"/>: <see cref="RequestTimeout"/> for an upgrading open,
    /// <paramref name="configured"/> for every other request.
    /// </summary>
    public static TimeSpan TimeoutFor(WorkerRequest request, TimeSpan configured) =>
        request is { Method: "open_project", Upgrade: true } && configured < RequestTimeout
            ? RequestTimeout
            : configured;

    /// <summary>The folder Portal writes the copy into when it is free: <c>&lt;parent&gt;\&lt;folder&gt;_V21_1</c>.</summary>
    public static string? DestinationFolder(string? sourceProjectFile) =>
        DestinationFolder(sourceProjectFile, EngineeringFileExtensions.CurrentMinor);

    /// <summary>The destination folder for <paramref name="currentMinor"/>.</summary>
    public static string? DestinationFolder(string? sourceProjectFile, int currentMinor)
    {
        var (parent, folderName) = SourceFolder(sourceProjectFile);
        return parent is null
            ? null
            : WindowsPath.Combine(parent, folderName + FolderSuffixFor(currentMinor));
    }

    /// <summary>
    /// The project Portal writes when <see cref="DestinationFolder"/> is free:
    /// <c>&lt;parent&gt;\&lt;folder&gt;_V21_1\&lt;folder&gt;_V21_1.ap21_1</c>. Null when the source has no parent folder.
    /// </summary>
    public static string? PredictedProjectPath(string? sourceProjectFile) =>
        PredictedProjectPath(sourceProjectFile, EngineeringFileExtensions.CurrentMinor);

    /// <summary>The predicted project for <paramref name="currentMinor"/>.</summary>
    public static string? PredictedProjectPath(string? sourceProjectFile, int currentMinor)
    {
        var folder = DestinationFolder(sourceProjectFile, currentMinor);
        return folder is null
            ? null
            : WindowsPath.Combine(
                folder,
                WindowsPath.GetFileName(folder)
                    + EngineeringFileExtensions.Extension(
                        EngineeringFileExtensions.ProjectStem,
                        currentMinor
                    )
            );
    }

    /// <summary>
    /// The identity check of the project Portal returned from <c>OpenWithUpgrade</c>: a current
    /// (<see cref="EngineeringFileExtensions.Project"/>) file in a folder that is a sibling of the source folder,
    /// not the source folder itself, and named after it with <see cref="FolderSuffix"/> (a further suffix such as
    /// <c>_1</c> allowed). Existence is the caller's check.
    /// </summary>
    public static bool IsUpgradedCopyOf(string? sourceProjectFile, string? upgradedProjectPath) =>
        IsUpgradedCopyOf(
            sourceProjectFile,
            upgradedProjectPath,
            EngineeringFileExtensions.CurrentMinor
        );

    /// <summary>The identity check for <paramref name="currentMinor"/>.</summary>
    public static bool IsUpgradedCopyOf(
        string? sourceProjectFile,
        string? upgradedProjectPath,
        int currentMinor
    )
    {
        var (parent, folderName) = SourceFolder(sourceProjectFile);
        if (parent is null || string.IsNullOrWhiteSpace(upgradedProjectPath))
            return false;
        try
        {
            var upgraded = WindowsPath.GetFullPath(upgradedProjectPath!);
            if (
                !string.Equals(
                    WindowsPath.GetExtension(upgraded),
                    EngineeringFileExtensions.Extension(
                        EngineeringFileExtensions.ProjectStem,
                        currentMinor
                    ),
                    StringComparison.OrdinalIgnoreCase
                )
            )
                return false;
            var upgradedFolder = WindowsPath.GetDirectoryName(upgraded);
            var upgradedParent = WindowsPath.GetDirectoryName(upgradedFolder);
            var upgradedFolderName = WindowsPath.GetFileName(upgradedFolder);
            return upgradedParent is not null
                && upgradedFolderName is not null
                && WindowsPath.PathsEqual(upgradedParent, parent)
                && upgradedFolderName.StartsWith(
                    folderName + FolderSuffixFor(currentMinor),
                    StringComparison.OrdinalIgnoreCase
                );
        }
        catch (Exception exception)
            when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }

    private static (string? Parent, string FolderName) SourceFolder(string? sourceProjectFile)
    {
        if (string.IsNullOrWhiteSpace(sourceProjectFile))
            return (null, string.Empty);
        try
        {
            var folder = WindowsPath.GetDirectoryName(WindowsPath.GetFullPath(sourceProjectFile!));
            var parent = WindowsPath.GetDirectoryName(folder);
            var name = WindowsPath.GetFileName(folder);
            return parent is null || string.IsNullOrEmpty(name)
                ? (null, string.Empty)
                : (parent, name!);
        }
        catch (Exception exception)
            when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return (null, string.Empty);
        }
    }
}

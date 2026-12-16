using System.Globalization;
using System.Threading;
using TiaMcpServer.Contracts.Diagnostics;

namespace TiaMcpServer.Contracts.Paths;

/// <summary>
/// The single list of TIA Portal engineering-file extensions. TIA Portal V21 is the last major version, so
/// each kind is one family: a stem, major <c>21</c> and an optional <c>_&lt;n&gt;</c> minor (<c>.ap21</c> for
/// V21, <c>.ap21_1</c> for V21.1, <c>.ap21_2</c> for V21.2, …). Input accepts every member; version rules
/// compare a file's minor with <see cref="CurrentMinor"/>, the minor of the TIA Portal installation in use
/// (F-0008). The constants name the V21 and V21.1 forms for messages and descriptions. Comparisons use
/// <see cref="WindowsPath.GetExtension"/> and ignore case. Product code compares extensions only through this class.
/// </summary>
public static class EngineeringFileExtensions
{
    public const string Project = ".ap21_1";
    public const string LegacyProject = ".ap21";
    public const string LocalSession = ".als21_1";
    public const string LegacyLocalSession = ".als21";

    /// <summary>
    /// The V21.1 local-session engineering form is unconfirmed; it is accepted until a
    /// local-session probe settles it.
    /// </summary>
    public const string LocalEngineering = ".amc21_1";
    public const string LegacyLocalEngineering = ".amc21";
    public const string GlobalLibrary = ".al21_1";
    public const string LegacyGlobalLibrary = ".al21";
    public const string ProjectArchive = ".zap21_1";
    public const string LegacyProjectArchive = ".zap21";
    public const string LibraryArchive = ".zal21_1";
    public const string LegacyLibraryArchive = ".zal21";

    /// <summary>
    /// Appended to a compressed project archive name that lacks an accepted archive extension;
    /// Portal appends none itself (observed on V21 and V21.1). It matches the Portal version the
    /// worker targets, V21.1.
    /// </summary>
    public const string CurrentProjectArchive = ProjectArchive;

    /// <summary>Appended to a compressed global-library archive name; see <see cref="CurrentProjectArchive"/>.</summary>
    public const string CurrentLibraryArchive = LibraryArchive;

    /// <summary>
    /// A directory search pattern that finds files of every project extension. It is wider than
    /// the accepted set, so filter its results with <see cref="IsProject"/>. A narrower pattern
    /// such as <c>*.ap??</c> misses <c>.ap21_1</c> wherever the file has no 8.3 short name.
    /// </summary>
    public const string ProjectSearchPattern = "*" + LegacyProject + "*";

    // Compile-time texts for messages and tool descriptions.
    public const string ProjectText = Project + "/" + LegacyProject;
    public const string LocalSessionText = LocalSession + "/" + LegacyLocalSession;
    public const string LocalEngineeringText = LocalEngineering + "/" + LegacyLocalEngineering;
    public const string GlobalLibraryText = GlobalLibrary + "/" + LegacyGlobalLibrary;
    public const string LibraryArchiveText = LibraryArchive + "/" + LegacyLibraryArchive;

    public static IReadOnlyList<string> ProjectExtensions { get; } =
        new[] { Project, LegacyProject };
    public static IReadOnlyList<string> LocalSessionExtensions { get; } =
        new[] { LocalSession, LegacyLocalSession };
    public static IReadOnlyList<string> LocalEngineeringExtensions { get; } =
        new[] { LocalEngineering, LegacyLocalEngineering };
    public static IReadOnlyList<string> GlobalLibraryExtensions { get; } =
        new[] { GlobalLibrary, LegacyGlobalLibrary };
    public static IReadOnlyList<string> ProjectArchiveExtensions { get; } =
        new[] { ProjectArchive, LegacyProjectArchive };
    public static IReadOnlyList<string> LibraryArchiveExtensions { get; } =
        new[] { LibraryArchive, LegacyLibraryArchive };

    /// <summary>The one major version of every family; TIA Portal V21 is the last major version.</summary>
    public const int Major = 21;

    public const string ProjectStem = "ap";
    public const string LocalSessionStem = "als";
    public const string LocalEngineeringStem = "amc";
    public const string GlobalLibraryStem = "al";
    public const string ProjectArchiveStem = "zap";
    public const string LibraryArchiveStem = "zal";

    private static int s_currentMinor = OpennessApiTarget.TargetMinor;

    /// <summary>
    /// The minor version of the TIA Portal installation the process works with (1 for V21.1). The host and the
    /// worker set it once at startup from the selected installation (<see cref="UseCurrentMinor"/>); it stays
    /// at <see cref="OpennessApiTarget.TargetMinor"/> when no installation is found.
    /// </summary>
    public static int CurrentMinor => Volatile.Read(ref s_currentMinor);

    /// <summary>Sets <see cref="CurrentMinor"/>. An installation older than the build's API cannot serve it.</summary>
    public static void UseCurrentMinor(int minor)
    {
        if (minor < OpennessApiTarget.TargetMinor)
            throw new ArgumentOutOfRangeException(
                nameof(minor),
                minor,
                $"TIA Portal V21.{minor} cannot serve the V21.{OpennessApiTarget.TargetMinor} Openness API."
            );
        Volatile.Write(ref s_currentMinor, minor);
    }

    /// <summary>The extension of <paramref name="stem"/>'s family member for <paramref name="minor"/>: <c>.ap21</c>, <c>.ap21_1</c>, …</summary>
    public static string Extension(string stem, int minor) =>
        "."
        + stem
        + Major
        + (minor == 0 ? string.Empty : "_" + minor.ToString(CultureInfo.InvariantCulture));

    /// <summary>
    /// True when <paramref name="path"/> ends with a member of <paramref name="stem"/>'s family; <paramref name="minor"/>
    /// is 0 for the V21 form and n for <c>_n</c>. A <c>_0</c> suffix or a major other than 21 is no member.
    /// </summary>
    public static bool TryGetMinor(string? path, string stem, out int minor)
    {
        minor = 0;
        var extension = WindowsPath.GetExtension(path);
        var head = "." + stem + Major;
        if (extension is null || !extension.StartsWith(head, StringComparison.OrdinalIgnoreCase))
            return false;
        var rest = extension.Substring(head.Length);
        if (rest.Length == 0)
            return true;
        if (rest[0] != '_' || rest.Length < 2 || rest.Length > 4 || !AllDigits(rest.Substring(1)))
            return false;
        minor = int.Parse(rest.Substring(1), CultureInfo.InvariantCulture);
        return minor >= 1;
    }

    /// <summary>The project extension of <see cref="CurrentMinor"/> (<c>.ap21_1</c> on V21.1).</summary>
    public static string CurrentProjectExtension => Extension(ProjectStem, CurrentMinor);

    /// <summary>The global-library extension of <see cref="CurrentMinor"/> (<c>.al21_1</c> on V21.1).</summary>
    public static string CurrentGlobalLibraryExtension =>
        Extension(GlobalLibraryStem, CurrentMinor);

    /// <summary>A standalone project file (<c>.ap21_1</c> or <c>.ap21</c>).</summary>
    public static bool IsProject(string? path) => TryGetMinor(path, ProjectStem, out _);

    /// <summary>
    /// A V21 project file (<c>.ap21</c>). Portal V21.1 opens it directly but refuses to save a change
    /// without upgrading it to the V21.1 format (M2.0 probe, F-0003).
    /// </summary>
    public static bool IsLegacyProject(string? path) => IsLegacyProject(path, CurrentMinor);

    /// <summary>A project file of a V21.x older than <paramref name="currentMinor"/>.</summary>
    public static bool IsLegacyProject(string? path, int currentMinor) =>
        TryGetMinor(path, ProjectStem, out var minor) && minor < currentMinor;

    /// <summary>
    /// For messages and tool descriptions: the project files of TIA Portal V20 and older, which V21.1 opens only
    /// as an upgraded copy.
    /// </summary>
    public const string PreV21ProjectText =
        "a TIA Portal V20 or older project file such as .ap20 or .ap18";

    private const string ProjectExtensionStem = ".ap";
    private const int FirstCurrentProjectMajor = 21;

    /// <summary>
    /// A project file of TIA Portal V20 or older: <c>.apNN</c> or <c>.apNN_M</c> with NN below 21 (for
    /// example <c>.ap20</c>, <c>.ap18</c>, <c>.ap15_1</c>). Portal V21.1 refuses to <c>Open</c> it and opens only
    /// an upgraded copy through <c>OpenWithUpgrade</c> (pre-V21 upgrade probe, F-0007). Which of these versions
    /// Portal can upgrade is Portal's decision; V18 and V20 were probed.
    /// </summary>
    public static bool IsPreV21Project(string? path)
    {
        var extension = WindowsPath.GetExtension(path);
        if (
            extension is null
            || extension.Length < ProjectExtensionStem.Length + 2
            || !extension.StartsWith(ProjectExtensionStem, StringComparison.OrdinalIgnoreCase)
        )
            return false;

        var version = extension.Substring(ProjectExtensionStem.Length);
        var separator = version.IndexOf('_');
        var major = separator < 0 ? version : version.Substring(0, separator);
        var minor = separator < 0 ? null : version.Substring(separator + 1);
        return major.Length == 2
            && AllDigits(major)
            && int.Parse(major, System.Globalization.CultureInfo.InvariantCulture)
                < FirstCurrentProjectMajor
            && (minor is null || minor.Length > 0 && AllDigits(minor));
    }

    private static bool AllDigits(string text)
    {
        foreach (var character in text)
        {
            if (character < '0' || character > '9')
                return false;
        }

        return true;
    }

    /// <summary>
    /// The path Portal gives a V21 project after <c>Save(ProjectSaveMode.SaveAsNewVersion)</c>: the same
    /// folder and name with <see cref="Project"/>, replacing the <c>.ap21</c> file. Null for any other path.
    /// </summary>
    public static string? UpgradedProjectPath(string? legacyPath) =>
        UpgradedProjectPath(legacyPath, CurrentMinor);

    /// <summary>The upgraded path for <paramref name="currentMinor"/>; only <c>.ap21</c> to <c>.ap21_1</c> is verified.</summary>
    public static string? UpgradedProjectPath(string? legacyPath, int currentMinor) =>
        IsLegacyProject(legacyPath, currentMinor)
            ? ReplaceExtension(legacyPath!, Extension(ProjectStem, currentMinor))
            : null;

    /// <summary>A Multiuser local-session file a caller opens (<c>.als21_1</c> or <c>.als21</c>).</summary>
    public static bool IsLocalSession(string? path) => TryGetMinor(path, LocalSessionStem, out _);

    /// <summary>The engineering path Portal reports for an open local session.</summary>
    public static bool IsLocalEngineering(string? path) =>
        TryGetMinor(path, LocalEngineeringStem, out _);

    public static bool IsGlobalLibrary(string? path) => TryGetMinor(path, GlobalLibraryStem, out _);

    /// <summary>
    /// A V21 global library file (<c>.al21</c>). Portal V21.1 opens it directly but refuses to save a change
    /// without upgrading it to the V21.1 format (probe cases L11 and G4).
    /// </summary>
    public static bool IsLegacyGlobalLibrary(string? path) =>
        IsLegacyGlobalLibrary(path, CurrentMinor);

    /// <summary>A global-library file of a V21.x older than <paramref name="currentMinor"/>.</summary>
    public static bool IsLegacyGlobalLibrary(string? path, int currentMinor) =>
        TryGetMinor(path, GlobalLibraryStem, out var minor) && minor < currentMinor;

    /// <summary>
    /// The path Portal gives a V21 global library after <c>Save(ProjectSaveMode.SaveAsNewVersion)</c>: the same
    /// folder and name with <see cref="GlobalLibrary"/>, replacing the <c>.al21</c> file. Null for any other path.
    /// </summary>
    public static string? UpgradedLibraryPath(string? legacyPath) =>
        UpgradedLibraryPath(legacyPath, CurrentMinor);

    /// <summary>The upgraded path for <paramref name="currentMinor"/>; only <c>.al21</c> to <c>.al21_1</c> is verified.</summary>
    public static string? UpgradedLibraryPath(string? legacyPath, int currentMinor) =>
        IsLegacyGlobalLibrary(legacyPath, currentMinor)
            ? ReplaceExtension(legacyPath!, Extension(GlobalLibraryStem, currentMinor))
            : null;

    public static bool IsProjectArchive(string? path) =>
        TryGetMinor(path, ProjectArchiveStem, out _);

    public static bool IsLibraryArchive(string? path) =>
        TryGetMinor(path, LibraryArchiveStem, out _);

    /// <summary>Appends the archive extension of <see cref="CurrentMinor"/> unless the name already ends with a project-archive family member.</summary>
    public static string EnsureProjectArchiveExtension(string name) =>
        EnsureProjectArchiveExtension(name, CurrentMinor, CurrentMinor);

    /// <summary>
    /// The compressed archive name Portal writes for a project of minor <paramref name="sourceMinor"/>. A source
    /// older than <paramref name="currentMinor"/> keeps its own archive form: a V21 source on V21.1 gets
    /// <see cref="LegacyProjectArchive"/> even when <see cref="ProjectArchive"/> is requested (M2.0 probe; other
    /// combinations are unverified), so that form is appended or substituted. A current source keeps any family
    /// member the name already ends with.
    /// </summary>
    public static string EnsureProjectArchiveExtension(
        string name,
        int sourceMinor,
        int currentMinor
    )
    {
        var hasArchiveExtension = TryGetMinor(name, ProjectArchiveStem, out _);
        if (sourceMinor >= currentMinor)
            return hasArchiveExtension ? name : name + Extension(ProjectArchiveStem, currentMinor);
        var produced = Extension(ProjectArchiveStem, sourceMinor);
        return hasArchiveExtension ? ReplaceExtension(name, produced) : name + produced;
    }

    /// <summary>The minor of a project file's family, or <see cref="CurrentMinor"/> for any other path.</summary>
    public static int ProjectMinorOrCurrent(string? path) =>
        TryGetMinor(path, ProjectStem, out var minor) ? minor : CurrentMinor;

    /// <summary>Appends the library-archive extension of <see cref="CurrentMinor"/> unless the name already ends with a family member.</summary>
    public static string EnsureLibraryArchiveExtension(string name) =>
        TryGetMinor(name, LibraryArchiveStem, out _)
            ? name
            : name + Extension(LibraryArchiveStem, CurrentMinor);

    /// <summary>
    /// Returns <paramref name="name"/> unchanged when it already ends with one of
    /// <paramref name="accepted"/> (any casing); otherwise appends <paramref name="produced"/>.
    /// The whole suffix must match, so <c>x.zap21_1</c> never gains another <c>.zap21</c>.
    /// </summary>
    public static string EnsureExtension(
        string name,
        IReadOnlyList<string> accepted,
        string produced
    )
    {
        foreach (var extension in accepted)
        {
            if (name.EndsWith(extension, StringComparison.OrdinalIgnoreCase))
                return name;
        }

        return name + produced;
    }

    private static string ReplaceExtension(string path, string extension) =>
        path.Substring(0, path.Length - (WindowsPath.GetExtension(path)?.Length ?? 0)) + extension;
}

namespace TiaMcpServer.Contracts.Paths;

/// <summary>
/// The single list of TIA Portal engineering-file extensions. Input accepts both the V21
/// (<c>.ap21</c>) and the V21.1 (<c>.ap21_1</c>) families, so the same validation works whichever
/// Portal version the worker drives. Comparisons use <see cref="WindowsPath.GetExtension"/> and
/// ignore case. Product code compares extensions only through this class.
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
    private static IReadOnlyList<string> LegacyProjectExtensions { get; } = new[] { LegacyProject };
    private static IReadOnlyList<string> LegacyGlobalLibraryExtensions { get; } =
        new[] { LegacyGlobalLibrary };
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

    /// <summary>A standalone project file (<c>.ap21_1</c> or <c>.ap21</c>).</summary>
    public static bool IsProject(string? path) => HasExtension(path, ProjectExtensions);

    /// <summary>
    /// A V21 project file (<c>.ap21</c>). Portal V21.1 opens it directly but refuses to save a change
    /// without upgrading it to the V21.1 format (M2.0 probe, ADR-0031).
    /// </summary>
    public static bool IsLegacyProject(string? path) => HasExtension(path, LegacyProjectExtensions);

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
    /// an upgraded copy through <c>OpenWithUpgrade</c> (pre-V21 upgrade probe, ADR-0035). Which of these versions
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
        IsLegacyProject(legacyPath)
            ? legacyPath!.Substring(0, legacyPath.Length - LegacyProject.Length) + Project
            : null;

    /// <summary>A Multiuser local-session file a caller opens (<c>.als21_1</c> or <c>.als21</c>).</summary>
    public static bool IsLocalSession(string? path) => HasExtension(path, LocalSessionExtensions);

    /// <summary>The engineering path Portal reports for an open local session.</summary>
    public static bool IsLocalEngineering(string? path) =>
        HasExtension(path, LocalEngineeringExtensions);

    public static bool IsGlobalLibrary(string? path) => HasExtension(path, GlobalLibraryExtensions);

    /// <summary>
    /// A V21 global library file (<c>.al21</c>). Portal V21.1 opens it directly but refuses to save a change
    /// without upgrading it to the V21.1 format (probe cases L11 and G4).
    /// </summary>
    public static bool IsLegacyGlobalLibrary(string? path) =>
        HasExtension(path, LegacyGlobalLibraryExtensions);

    /// <summary>
    /// The path Portal gives a V21 global library after <c>Save(ProjectSaveMode.SaveAsNewVersion)</c>: the same
    /// folder and name with <see cref="GlobalLibrary"/>, replacing the <c>.al21</c> file. Null for any other path.
    /// </summary>
    public static string? UpgradedLibraryPath(string? legacyPath) =>
        IsLegacyGlobalLibrary(legacyPath)
            ? legacyPath!.Substring(0, legacyPath.Length - LegacyGlobalLibrary.Length)
                + GlobalLibrary
            : null;

    public static bool IsProjectArchive(string? path) =>
        HasExtension(path, ProjectArchiveExtensions);

    public static bool IsLibraryArchive(string? path) =>
        HasExtension(path, LibraryArchiveExtensions);

    /// <summary>Appends <see cref="CurrentProjectArchive"/> unless the name already ends with an accepted archive extension.</summary>
    public static string EnsureProjectArchiveExtension(string name) =>
        EnsureExtension(name, ProjectArchiveExtensions, CurrentProjectArchive);

    /// <summary>
    /// The compressed archive name Portal writes for a project of the given family. For a V21 source
    /// Portal writes <see cref="LegacyProjectArchive"/> even when <see cref="ProjectArchive"/> is
    /// requested (M2.0 probe), so the legacy extension is appended or substituted; a current source
    /// keeps <see cref="EnsureProjectArchiveExtension(string)"/>.
    /// </summary>
    public static string EnsureProjectArchiveExtension(string name, bool legacySource)
    {
        if (!legacySource)
            return EnsureProjectArchiveExtension(name);
        return name.EndsWith(ProjectArchive, StringComparison.OrdinalIgnoreCase)
            ? name.Substring(0, name.Length - ProjectArchive.Length) + LegacyProjectArchive
            : EnsureExtension(name, ProjectArchiveExtensions, LegacyProjectArchive);
    }

    /// <summary>Appends <see cref="CurrentLibraryArchive"/> unless the name already ends with an accepted archive extension.</summary>
    public static string EnsureLibraryArchiveExtension(string name) =>
        EnsureExtension(name, LibraryArchiveExtensions, CurrentLibraryArchive);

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

    private static bool HasExtension(string? path, IReadOnlyList<string> extensions)
    {
        var extension = WindowsPath.GetExtension(path);
        if (string.IsNullOrEmpty(extension))
            return false;
        foreach (var candidate in extensions)
        {
            if (string.Equals(candidate, extension, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }
}

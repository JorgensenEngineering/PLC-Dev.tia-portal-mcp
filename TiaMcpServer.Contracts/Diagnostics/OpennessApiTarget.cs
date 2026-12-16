namespace TiaMcpServer.Contracts.Diagnostics;

/// <summary>
/// The TIA Portal Openness API this build targets, in one place: the version, where an
/// installation publishes the API, and how the worker and doctor find it. This fork targets
/// TIA Portal V21.1 (assembly 21.1.0.0). The V21.1 installation also ships a V21 compatibility API
/// (21.0.0.0) under <c>PublicAPI\V21</c>; a candidate counts only when its
/// <c>Siemens.Engineering.Base</c> has exactly <see cref="AssemblyVersion"/>.
/// </summary>
public static class OpennessApiTarget
{
    /// <summary>The Portal version as Siemens names it in paths and messages.</summary>
    public const string PortalVersion = "V21.1";

    public const string AssemblyVersionText = "21.1.0.0";

    public static Version AssemblyVersion { get; } = new(21, 1, 0, 0);

    /// <summary>The API folder below a Portal installation root.</summary>
    public const string PublicApiSuffix = @"PublicAPI\V21.1\net48";

    public const string DefaultInstallationPath =
        @"C:\Program Files\Siemens\Automation\Portal V21.1";

    public const string DefaultPublicApiPath = DefaultInstallationPath + @"\" + PublicApiSuffix;

    /// <summary>Points at the API folder itself.</summary>
    public const string OpennessDirEnvironmentVariable = "TiaPortalOpennessDir";

    /// <summary>The former API-folder variable. Still read, but a V21 folder fails the version check.</summary>
    public const string LegacyV21DirEnvironmentVariable = "TiaPortalV21Dir";

    /// <summary>Points at the Portal installation root; <see cref="PublicApiSuffix"/> is appended.</summary>
    public const string LocationEnvironmentVariable = "TiaPortalLocation";

    /// <summary>
    /// The registry key Siemens writes for this API version; <see cref="OpennessRegistryValue"/> holds
    /// the full path of <c>Siemens.Engineering.Base.dll</c>.
    /// </summary>
    public const string OpennessRegistrySubKey =
        @"SOFTWARE\Siemens\Automation\Openness\21.1\PublicAPI\21.1.0.0\net48";

    public const string OpennessRegistryValue = "Siemens.Engineering.Base";

    /// <summary>The installed-software key; <see cref="InstalledSoftwareValue"/> holds the Portal root.</summary>
    public const string InstalledSoftwareSubKey =
        @"SOFTWARE\Siemens\Automation\_InstalledSW\TIAP21.1\EditionMain";

    public const string InstalledSoftwareValue = "Path";

    /// <summary>The folder that identifies this Portal version in an executable path.</summary>
    public const string InstallationFolderName = "Portal V21.1";

    public const string BaseAssemblyFileName = "Siemens.Engineering.Base.dll";

    public static bool IsTargetAssemblyVersion(Version? version) => version == AssemblyVersion;

    /// <summary>True when <paramref name="executablePath"/> lies inside a <see cref="InstallationFolderName"/> folder.</summary>
    public static bool IsTargetPortalExecutable(string? executablePath) =>
        executablePath is not null
        && executablePath
            .Replace('/', '\\')
            .IndexOf(@"\" + InstallationFolderName + @"\", StringComparison.OrdinalIgnoreCase) >= 0;
}

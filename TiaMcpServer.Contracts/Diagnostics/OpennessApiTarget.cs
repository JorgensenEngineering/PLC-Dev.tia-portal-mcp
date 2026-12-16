using System.Globalization;
using TiaMcpServer.Contracts.Paths;

namespace TiaMcpServer.Contracts.Diagnostics;

/// <summary>
/// The TIA Portal Openness API this build targets, in one place: the version, where an
/// installation publishes the API, and how the worker and doctor find it. This fork targets
/// TIA Portal V21.1 (assembly 21.1.0.0). The V21.1 installation also ships a V21 compatibility API
/// (21.0.0.0) under <c>PublicAPI\V21</c>; a candidate counts only when its
/// <c>Siemens.Engineering.Base</c> has exactly <see cref="AssemblyVersion"/>. Every TIA Portal V21.x lists the
/// APIs it serves in the registry below <see cref="OpennessRegistryRoot"/>, so later V21.x installations that
/// serve this API are found the same way (F-0008).
/// </summary>
public static class OpennessApiTarget
{
    /// <summary>The Portal version as Siemens names it in paths and messages.</summary>
    public const string PortalVersion = "V21.1";

    /// <summary>The minor of <see cref="PortalVersion"/>: this API is served by V21.1 and later V21.x installations.</summary>
    public const int TargetMinor = 1;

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

    /// <summary>
    /// The key below which each installed TIA Portal has one key named after its version (<c>21.0</c>,
    /// <c>21.1</c>, …), listing every Openness API it serves in <see cref="ApiRegistrySubKey"/> (F-0008).
    /// </summary>
    public const string OpennessRegistryRoot = @"SOFTWARE\Siemens\Automation\Openness";

    /// <summary>The value on an installation key that names its Portal version, such as <c>V21.1</c>.</summary>
    public const string PortalVersionValue = "PortalVersion";

    /// <summary>The key where <paramref name="installationKey"/> lists this build's API; <see cref="OpennessRegistryValue"/> holds the Base path.</summary>
    public static string ApiRegistrySubKey(string installationKey) =>
        $@"{OpennessRegistryRoot}\{installationKey}\PublicAPI\{AssemblyVersionText}\net48";

    /// <summary>
    /// The minor of an installation key <c>21.&lt;n&gt;</c> that can serve this API (<c>n</c> at least
    /// <see cref="TargetMinor"/>); null for any other key.
    /// </summary>
    public static int? InstallationMinor(string? installationKey)
    {
        var prefix = EngineeringFileExtensions.Major.ToString(CultureInfo.InvariantCulture) + ".";
        if (
            installationKey is null
            || !installationKey.StartsWith(prefix, StringComparison.Ordinal)
        )
            return null;
        var text = installationKey.Substring(prefix.Length);
        if (text.Length is 0 or > 3 || text.Any(c => c < '0' || c > '9'))
            return null;
        var minor = int.Parse(text, CultureInfo.InvariantCulture);
        return minor >= TargetMinor ? minor : null;
    }

    /// <summary>The installation keys that can serve this API, newest first.</summary>
    public static IReadOnlyList<string> OrderInstallationKeys(
        IEnumerable<string?> installationKeys
    ) =>
        installationKeys
            .Where(key => InstallationMinor(key) is not null)
            .Select(key => key!)
            .Distinct(StringComparer.Ordinal)
            .OrderByDescending(key => InstallationMinor(key))
            .ToList();

    /// <summary>The Siemens name of a V21.x minor: <c>V21</c>, <c>V21.1</c>, <c>V21.2</c>, …</summary>
    public static string PortalVersionName(int minor) =>
        minor == 0 ? "V21" : "V21." + minor.ToString(CultureInfo.InvariantCulture);

    /// <summary>
    /// The installation root above an API folder shaped <c>&lt;root&gt;\PublicAPI\&lt;version&gt;\net48</c>;
    /// null when the folder has another shape.
    /// </summary>
    public static string? InstallationRootOf(string? apiDirectory)
    {
        if (string.IsNullOrWhiteSpace(apiDirectory))
            return null;
        var framework = apiDirectory!.Trim().Trim('"').TrimEnd('\\', '/');
        var version = WindowsPath.GetDirectoryName(framework);
        var publicApi = WindowsPath.GetDirectoryName(version);
        return
            publicApi is not null
            && string.Equals(
                WindowsPath.GetFileName(framework),
                "net48",
                StringComparison.OrdinalIgnoreCase
            )
            && string.Equals(
                WindowsPath.GetFileName(publicApi),
                "PublicAPI",
                StringComparison.OrdinalIgnoreCase
            )
            ? WindowsPath.GetDirectoryName(publicApi)
            : null;
    }

    /// <summary>The installed-software key; <see cref="InstalledSoftwareValue"/> holds the Portal root.</summary>
    public const string InstalledSoftwareSubKey =
        @"SOFTWARE\Siemens\Automation\_InstalledSW\TIAP21.1\EditionMain";

    public const string InstalledSoftwareValue = "Path";

    /// <summary>The folder that identifies this Portal version in an executable path.</summary>
    public const string InstallationFolderName = "Portal V21.1";

    public const string BaseAssemblyFileName = "Siemens.Engineering.Base.dll";

    public static bool IsTargetAssemblyVersion(Version? version) => version == AssemblyVersion;

    /// <summary>
    /// True when <paramref name="executablePath"/> lies inside <paramref name="installationRoot"/>, the selected
    /// installation; without one, the <see cref="InstallationFolderName"/> rule of <see cref="IsTargetPortalExecutable(string?)"/>.
    /// </summary>
    public static bool IsTargetPortalExecutable(string? executablePath, string? installationRoot)
    {
        if (string.IsNullOrWhiteSpace(installationRoot))
            return IsTargetPortalExecutable(executablePath);
        if (executablePath is null)
            return false;
        var root = installationRoot!.Replace('/', '\\').TrimEnd('\\') + "\\";
        return executablePath
            .Replace('/', '\\')
            .StartsWith(root, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>True when <paramref name="executablePath"/> lies inside a <see cref="InstallationFolderName"/> folder.</summary>
    public static bool IsTargetPortalExecutable(string? executablePath) =>
        executablePath is not null
        && executablePath
            .Replace('/', '\\')
            .IndexOf(@"\" + InstallationFolderName + @"\", StringComparison.OrdinalIgnoreCase) >= 0;
}

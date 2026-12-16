using Microsoft.Win32;
using TiaMcpServer.Contracts.Diagnostics;
using TiaMcpServer.Contracts.Paths;
using TiaMcpServer.Diagnostics;

namespace TiaMcpServer.Worker;

public sealed record TiaPortalCandidate(
    string Path,
    string InstallationPath,
    string Source,
    bool InstallationPresent,
    bool DirectoryPresent,
    bool AssembliesPresent,
    IReadOnlyList<string> MissingAssemblies,
    string? BaseAssemblyVersion = null,
    int? PortalMinor = null
);

public sealed record TiaPortalInstallationResult(
    bool Found,
    string? SelectedPath,
    string? SelectedInstallationPath,
    string? Source,
    bool OpennessFound,
    string? SelectedOpennessPath,
    string? OpennessSource,
    IReadOnlyList<TiaPortalCandidate> Candidates,
    int? SelectedPortalMinor = null,
    string? SelectedOpennessInstallationPath = null
);

/// <summary>
/// Locates the targeted Openness API folder (<see cref="OpennessApiTarget"/>) from the host
/// (.NET 10) process. Mirrors the precedence of
/// <c>TiaMcpServer.OpennessWorker.Openness.Infrastructure.AssemblyResolver</c>, which lives in the
/// net48 worker and cannot be referenced here:
/// 1. <c>TiaPortalOpennessDir</c>, then the legacy <c>TiaPortalV21Dir</c> (API folder, used as-is).
/// 2. <c>TiaPortalLocation</c> (Portal root; the API suffix is appended).
/// 3. The Openness registry value of every installed V21.x that lists the target API, newest first
///    (both registry views; F-0008).
/// 4. The installed-software registry value (Portal root; 64- then 32-bit view).
/// 5. The default installation path.
/// The first existing directory is selected as the installation. Assembly completeness, including
/// the target <c>Siemens.Engineering.Base</c> version, is retained separately so the installation
/// and Openness-assembly diagnostics stay distinct.
/// </summary>
public static class TiaPortalInstallationLocator
{
    public static readonly string[] RequiredAssemblies =
    {
        OpennessApiTarget.BaseAssemblyFileName,
        "Siemens.Engineering.Step7.dll",
    };

    public static TiaPortalInstallationResult Locate(
        IEnvironmentVariableService env,
        IRegistryService registry,
        IFileSystemService fileSystem
    )
    {
        var candidates = new List<TiaPortalCandidate>();
        var registryEntries = OperatingSystem.IsWindows()
            ? RegistryInstallations(registry)
            : new List<(string InstallationKey, RegistryView View, string ApiDirectory)>();

        foreach (
            var variable in new[]
            {
                OpennessApiTarget.OpennessDirEnvironmentVariable,
                OpennessApiTarget.LegacyV21DirEnvironmentVariable,
            }
        )
        {
            var apiDirectory = env.Get(variable);
            if (!string.IsNullOrWhiteSpace(apiDirectory))
            {
                var path = apiDirectory!.Trim().Trim('"');
                AddCandidate(candidates, fileSystem, path, path, $"env:{variable}");
            }
        }

        var envLocation = env.Get(OpennessApiTarget.LocationEnvironmentVariable);
        if (!string.IsNullOrWhiteSpace(envLocation))
        {
            var root = envLocation!.Trim().Trim('"');
            AddCandidate(
                candidates,
                fileSystem,
                root,
                WindowsPath.Combine(root, OpennessApiTarget.PublicApiSuffix),
                $"env:{OpennessApiTarget.LocationEnvironmentVariable}"
            );
        }

        if (OperatingSystem.IsWindows())
        {
            foreach (var (_, view, apiDirectory) in registryEntries)
            {
                AddCandidate(
                    candidates,
                    fileSystem,
                    InstallationRootOf(apiDirectory),
                    apiDirectory,
                    $"registry-openness:{view}"
                );
            }

            foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
            {
                var installPath = registry.GetStringValue(
                    RegistryHive.LocalMachine,
                    view,
                    OpennessApiTarget.InstalledSoftwareSubKey,
                    OpennessApiTarget.InstalledSoftwareValue
                );
                if (!string.IsNullOrWhiteSpace(installPath))
                {
                    var root = installPath!.Trim().Trim('"');
                    AddCandidate(
                        candidates,
                        fileSystem,
                        root,
                        WindowsPath.Combine(root, OpennessApiTarget.PublicApiSuffix),
                        $"registry:{view}"
                    );
                }
            }
        }

        AddCandidate(
            candidates,
            fileSystem,
            OpennessApiTarget.DefaultInstallationPath,
            OpennessApiTarget.DefaultPublicApiPath,
            "default"
        );

        candidates = candidates
            .Select(candidate =>
                candidate with
                {
                    PortalMinor = MinorOf(candidate.Path, registryEntries),
                }
            )
            .ToList();
        var selected = candidates.FirstOrDefault(c => c.InstallationPresent);
        var selectedOpenness = candidates.FirstOrDefault(c => c.AssembliesPresent);
        return new TiaPortalInstallationResult(
            selected is not null,
            selected?.Path,
            selected?.InstallationPath,
            selected?.Source,
            selectedOpenness is not null,
            selectedOpenness?.Path,
            selectedOpenness?.Source,
            candidates,
            selectedOpenness?.PortalMinor,
            selectedOpenness?.InstallationPath
        );
    }

    /// <summary>
    /// Sets <see cref="EngineeringFileExtensions.CurrentMinor"/> from the installation whose API the worker will
    /// load (F-0008); <see cref="OpennessApiTarget.TargetMinor"/> when none is found. Returns the minor.
    /// </summary>
    public static int ApplyCurrentMinor(
        IEnvironmentVariableService env,
        IRegistryService registry,
        IFileSystemService fileSystem
    )
    {
        var minor = Locate(env, registry, fileSystem).SelectedPortalMinor
            ?? OpennessApiTarget.TargetMinor;
        EngineeringFileExtensions.UseCurrentMinor(minor);
        return minor;
    }

    /// <summary>
    /// Every installed V21.x that lists the target API, newest first across both registry views, with the
    /// API folder its <see cref="OpennessApiTarget.OpennessRegistryValue"/> names.
    /// </summary>
    private static List<(
        string InstallationKey,
        RegistryView View,
        string ApiDirectory
    )> RegistryInstallations(IRegistryService registry)
    {
        var entries = new List<(string InstallationKey, RegistryView View, string ApiDirectory)>();
        foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
        {
            var keys = registry.GetSubKeyNames(
                RegistryHive.LocalMachine,
                view,
                OpennessApiTarget.OpennessRegistryRoot
            );
            foreach (var key in OpennessApiTarget.OrderInstallationKeys(keys))
            {
                var basePath = registry.GetStringValue(
                    RegistryHive.LocalMachine,
                    view,
                    OpennessApiTarget.ApiRegistrySubKey(key),
                    OpennessApiTarget.OpennessRegistryValue
                );
                if (
                    !string.IsNullOrWhiteSpace(basePath)
                    && WindowsPath.GetDirectoryName(basePath!.Trim().Trim('"'))
                        is { Length: > 0 } apiDirectory
                )
                    entries.Add((key, view, apiDirectory));
            }
        }

        return entries
            .Select((entry, index) => (entry, index))
            .OrderByDescending(item =>
                OpennessApiTarget.InstallationMinor(item.entry.InstallationKey)
            )
            .ThenBy(item => item.index)
            .Select(item => item.entry)
            .ToList();
    }

    /// <summary>The minor of the newest installation listing <paramref name="apiDirectory"/>; null when none does.</summary>
    private static int? MinorOf(
        string apiDirectory,
        IEnumerable<(
            string InstallationKey,
            RegistryView View,
            string ApiDirectory
        )> registryEntries
    )
    {
        foreach (var entry in registryEntries)
        {
            if (
                WindowsPath.PathsEqual(
                    entry.ApiDirectory.TrimEnd('\\', '/'),
                    apiDirectory.TrimEnd('\\', '/')
                )
            )
                return OpennessApiTarget.InstallationMinor(entry.InstallationKey);
        }
        return null;
    }

    /// <summary>The Portal root above an API folder ending in the target suffix; otherwise the folder itself.</summary>
    private static string InstallationRootOf(string apiDirectory)
    {
        var suffix = @"\" + OpennessApiTarget.PublicApiSuffix;
        var normalized = apiDirectory.TrimEnd('\\', '/');
        return normalized.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)
            ? normalized.Substring(0, normalized.Length - suffix.Length)
            : apiDirectory;
    }

    private static void AddCandidate(
        List<TiaPortalCandidate> candidates,
        IFileSystemService fileSystem,
        string installationPath,
        string apiPath,
        string source
    )
    {
        var missing = new List<string>();
        var installationPresent = fileSystem.DirectoryExists(installationPath);
        var directoryPresent = fileSystem.DirectoryExists(apiPath);
        string? baseVersion = null;
        var assembliesPresent = directoryPresent;
        if (directoryPresent)
        {
            foreach (var assembly in RequiredAssemblies)
            {
                if (!fileSystem.FileExists(WindowsPath.Combine(apiPath, assembly)))
                {
                    missing.Add(assembly);
                }
            }

            if (missing.Count == 0)
            {
                var version = fileSystem.GetAssemblyVersion(
                    WindowsPath.Combine(apiPath, OpennessApiTarget.BaseAssemblyFileName)
                );
                baseVersion = version?.ToString();
                assembliesPresent = OpennessApiTarget.IsTargetAssemblyVersion(version);
            }
            else
            {
                assembliesPresent = false;
            }
        }
        else
        {
            missing.AddRange(RequiredAssemblies);
        }

        candidates.Add(
            new TiaPortalCandidate(
                apiPath,
                installationPath,
                source,
                installationPresent,
                directoryPresent,
                assembliesPresent,
                missing,
                baseVersion
            )
        );
    }
}

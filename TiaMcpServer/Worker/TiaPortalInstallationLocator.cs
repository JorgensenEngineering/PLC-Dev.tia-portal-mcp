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
    string? BaseAssemblyVersion = null
);

public sealed record TiaPortalInstallationResult(
    bool Found,
    string? SelectedPath,
    string? SelectedInstallationPath,
    string? Source,
    bool OpennessFound,
    string? SelectedOpennessPath,
    string? OpennessSource,
    IReadOnlyList<TiaPortalCandidate> Candidates
);

/// <summary>
/// Locates the targeted Openness API folder (<see cref="OpennessApiTarget"/>) from the host
/// (.NET 10) process. Mirrors the precedence of
/// <c>TiaMcpServer.OpennessWorker.Openness.Infrastructure.AssemblyResolver</c>, which lives in the
/// net48 worker and cannot be referenced here:
/// 1. <c>TiaPortalOpennessDir</c>, then the legacy <c>TiaPortalV21Dir</c> (API folder, used as-is).
/// 2. <c>TiaPortalLocation</c> (Portal root; the API suffix is appended).
/// 3. The Openness registry value (API folder of the target assembly version; 64- then 32-bit view).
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
            foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
            {
                var basePath = registry.GetStringValue(
                    RegistryHive.LocalMachine,
                    view,
                    OpennessApiTarget.OpennessRegistrySubKey,
                    OpennessApiTarget.OpennessRegistryValue
                );
                if (
                    !string.IsNullOrWhiteSpace(basePath)
                    && WindowsPath.GetDirectoryName(basePath!.Trim().Trim('"'))
                        is { Length: > 0 } apiDirectory
                )
                {
                    AddCandidate(
                        candidates,
                        fileSystem,
                        InstallationRootOf(apiDirectory),
                        apiDirectory,
                        $"registry-openness:{view}"
                    );
                }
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
            candidates
        );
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

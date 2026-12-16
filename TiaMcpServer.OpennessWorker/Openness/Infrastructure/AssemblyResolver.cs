using System.Reflection;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using TiaMcpServer.Contracts.Diagnostics;
using TiaMcpServer.Contracts.Paths;

namespace TiaMcpServer.OpennessWorker.Openness.Infrastructure;

/// <summary>
/// Resolves <c>Siemens.Engineering.*</c> from the installed Openness API that
/// <see cref="OpennessApiTarget"/> names. A candidate folder counts only when its
/// <c>Siemens.Engineering.Base</c> has the target assembly version, so neither a V21 installation
/// nor the V21 compatibility API inside a V21.1 installation is ever selected.
/// </summary>
public static class AssemblyResolver
{
    private static readonly string[] RequiredAssemblies =
    {
        OpennessApiTarget.BaseAssemblyFileName,
        "Siemens.Engineering.Step7.dll",
    };

    // Chosen once per worker process: the environment and the installation do not change while it runs.
    private static readonly Lazy<string> OpennessInstallPath = new(GetOpennessInstallPath);

    public static void Register()
    {
        AppDomain.CurrentDomain.AssemblyResolve -= OnAssemblyResolve;
        AppDomain.CurrentDomain.AssemblyResolve += OnAssemblyResolve;
    }

    internal static string ExpandTiaPortalLocation(string tiaPortalRoot)
    {
        return WindowsPath.Combine(
            tiaPortalRoot.Trim().Trim('"'),
            OpennessApiTarget.PublicApiSuffix
        );
    }

    /// <summary>
    /// Candidate API folders in precedence order: the API-folder variables, the Portal-root variable,
    /// the Openness registry value (an API folder), the installed-software registry value (a Portal
    /// root) and the default location.
    /// </summary>
    internal static IEnumerable<string> CreateCandidatePaths(
        string? opennessDir,
        string? legacyV21Dir,
        string? tiaPortalLocation,
        IEnumerable<string?> registryApiDirectories,
        IEnumerable<string?> registryInstallPaths,
        string defaultPath
    )
    {
        foreach (var apiDirectory in new[] { opennessDir, legacyV21Dir })
        {
            if (!string.IsNullOrWhiteSpace(apiDirectory))
            {
                yield return apiDirectory!.Trim().Trim('"');
            }
        }

        if (!string.IsNullOrWhiteSpace(tiaPortalLocation))
        {
            yield return ExpandTiaPortalLocation(tiaPortalLocation!);
        }

        foreach (var apiDirectory in registryApiDirectories)
        {
            if (!string.IsNullOrWhiteSpace(apiDirectory))
            {
                yield return apiDirectory!.Trim().Trim('"');
            }
        }

        foreach (var installPath in registryInstallPaths)
        {
            if (!string.IsNullOrWhiteSpace(installPath))
            {
                yield return ExpandTiaPortalLocation(installPath!);
            }
        }

        yield return defaultPath;
    }

    internal static string? SelectFirstCompleteCandidate(
        IEnumerable<string> candidates,
        Func<string, bool> isComplete,
        Action<string>? inspected = null
    )
    {
        foreach (var candidate in candidates)
        {
            inspected?.Invoke(candidate);
            if (isComplete(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    /// <summary>
    /// Returns null for a usable API folder, otherwise why it is not usable. The version check
    /// reads assembly metadata only; nothing is loaded.
    /// </summary>
    internal static string? DescribeCandidateProblem(
        string directoryPath,
        Func<string, bool> directoryExists,
        Func<string, bool> fileExists,
        Func<string, Version?> readAssemblyVersion
    )
    {
        if (!directoryExists(directoryPath))
        {
            return "directory not found";
        }

        var missing = RequiredAssemblies
            .Where(assemblyName => !fileExists(WindowsPath.Combine(directoryPath, assemblyName)))
            .ToList();
        if (missing.Count > 0)
        {
            return "missing " + string.Join(", ", missing);
        }

        var version = readAssemblyVersion(
            WindowsPath.Combine(directoryPath, OpennessApiTarget.BaseAssemblyFileName)
        );
        if (OpennessApiTarget.IsTargetAssemblyVersion(version))
        {
            return null;
        }

        return version is null
            ? "Siemens.Engineering.Base identity unreadable"
            : $"Siemens.Engineering.Base is {version}; {OpennessApiTarget.AssemblyVersionText} (TIA Portal {OpennessApiTarget.PortalVersion}) required";
    }

    private static Assembly? OnAssemblyResolve(object? sender, ResolveEventArgs args)
    {
        var requestedName = new AssemblyName(args.Name);

        if (
            requestedName.Name is null
            || !requestedName.Name.StartsWith("Siemens.Engineering.", StringComparison.Ordinal)
        )
        {
            return null;
        }

        var assemblyPath = WindowsPath.Combine(
            OpennessInstallPath.Value,
            $"{requestedName.Name}.dll"
        );

        if (!File.Exists(assemblyPath))
        {
            return null;
        }

        var loadedAssembly = Assembly.LoadFrom(assemblyPath);

        if (
            !string.Equals(
                requestedName.FullName,
                loadedAssembly.GetName().FullName,
                StringComparison.Ordinal
            )
        )
        {
            throw new FileNotFoundException(
                "TIA Portal Openness version does not match the requested assembly.",
                assemblyPath
            );
        }

        return loadedAssembly;
    }

    private static string GetOpennessInstallPath()
    {
        var checkedLocations = new List<string>();
        var onWindows = RuntimeInformation.IsOSPlatform(OSPlatform.Windows);
        var candidates = CreateCandidatePaths(
            Environment.GetEnvironmentVariable(OpennessApiTarget.OpennessDirEnvironmentVariable),
            Environment.GetEnvironmentVariable(OpennessApiTarget.LegacyV21DirEnvironmentVariable),
            Environment.GetEnvironmentVariable(OpennessApiTarget.LocationEnvironmentVariable),
            onWindows ? GetRegistryApiDirectories(checkedLocations) : Enumerable.Empty<string?>(),
            onWindows ? GetRegistryInstallPaths(checkedLocations) : Enumerable.Empty<string?>(),
            OpennessApiTarget.DefaultPublicApiPath
        );
        var selected = SelectFirstCompleteCandidate(
            candidates,
            path =>
            {
                var problem = DescribeCandidateProblem(
                    path,
                    Directory.Exists,
                    File.Exists,
                    ReadAssemblyVersion
                );
                checkedLocations.Add(problem is null ? path : $"{path} ({problem})");
                return problem is null;
            }
        );

        if (selected is not null)
        {
            return selected;
        }

        throw new FileNotFoundException(
            $"TIA Portal {OpennessApiTarget.PortalVersion} Openness assemblies ({OpennessApiTarget.AssemblyVersionText}) were not found. Checked locations: "
                + string.Join("; ", checkedLocations)
                + $". Set {OpennessApiTarget.OpennessDirEnvironmentVariable} to the folder containing Siemens.Engineering.*.dll files."
        );
    }

    private static Version? ReadAssemblyVersion(string assemblyPath)
    {
        try
        {
            return AssemblyName.GetAssemblyName(assemblyPath).Version;
        }
        catch (Exception ex)
            when (ex
                    is IOException
                        or BadImageFormatException
                        or UnauthorizedAccessException
                        or ArgumentException
            )
        {
            return null;
        }
    }

    private static IEnumerable<string?> GetRegistryApiDirectories(List<string> checkedLocations)
    {
        foreach (
            var value in ReadRegistryValues(
                OpennessApiTarget.OpennessRegistrySubKey,
                OpennessApiTarget.OpennessRegistryValue,
                checkedLocations
            )
        )
        {
            // The value is the full path of Siemens.Engineering.Base.dll.
            yield return WindowsPath.GetDirectoryName(value.Trim().Trim('"'));
        }
    }

    private static IEnumerable<string?> GetRegistryInstallPaths(List<string> checkedLocations) =>
        ReadRegistryValues(
            OpennessApiTarget.InstalledSoftwareSubKey,
            OpennessApiTarget.InstalledSoftwareValue,
            checkedLocations
        );

    private static IEnumerable<string> ReadRegistryValues(
        string subKey,
        string valueName,
        List<string> checkedLocations
    )
    {
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            yield break;
        }

        foreach (var registryView in new[] { RegistryView.Registry64, RegistryView.Registry32 })
        {
            var registryPath = $@"HKLM\{subKey} ({registryView})";
            using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, registryView);
            using var key = baseKey.OpenSubKey(subKey);

            if (key is null)
            {
                checkedLocations.Add($"{registryPath}: key not found");
                continue;
            }

            var value = key.GetValue(valueName) as string;
            if (value is null || value.Trim().Length == 0)
            {
                checkedLocations.Add($"{registryPath}: {valueName} not set");
                continue;
            }

            yield return value;
        }
    }
}

using TiaMcpServer.Contracts.Diagnostics;
using TiaMcpServer.Worker;

namespace TiaMcpServer.Diagnostics.Checks;

public sealed class TiaPortalInstallationCheck : IDiagnosticCheck
{
    private readonly IEnvironmentVariableService _env;
    private readonly IRegistryService _registry;
    private readonly IFileSystemService _fileSystem;

    public TiaPortalInstallationCheck(
        IEnvironmentVariableService env,
        IRegistryService registry,
        IFileSystemService fileSystem
    )
    {
        _env = env;
        _registry = registry;
        _fileSystem = fileSystem;
    }

    public string Id => "tia-portal-installation";
    public string Name => "TIA Portal installation";

    public DiagnosticCheckResult Run()
    {
        var result = TiaPortalInstallationLocator.Locate(_env, _registry, _fileSystem);
        var evidence = Evidence.Empty();
        var legacyVariableSet = !string.IsNullOrWhiteSpace(
            _env.Get(OpennessApiTarget.LegacyV21DirEnvironmentVariable)
        );
        evidence["legacyV21DirSet"] = legacyVariableSet.ToString().ToLowerInvariant();

        for (int i = 0; i < result.Candidates.Count; i++)
        {
            var candidate = result.Candidates[i];
            evidence[$"candidate[{i}].path"] = candidate.Path;
            evidence[$"candidate[{i}].apiPath"] = candidate.Path;
            evidence[$"candidate[{i}].installationPath"] = candidate.InstallationPath;
            evidence[$"candidate[{i}].source"] = candidate.Source;
            evidence[$"candidate[{i}].installationPresent"] = candidate
                .InstallationPresent.ToString()
                .ToLowerInvariant();
            evidence[$"candidate[{i}].directoryPresent"] = candidate
                .DirectoryPresent.ToString()
                .ToLowerInvariant();
            evidence[$"candidate[{i}].apiDirectoryPresent"] = candidate
                .DirectoryPresent.ToString()
                .ToLowerInvariant();
            evidence[$"candidate[{i}].assembliesPresent"] = candidate
                .AssembliesPresent.ToString()
                .ToLowerInvariant();
            evidence[$"candidate[{i}].baseAssemblyVersion"] = candidate.BaseAssemblyVersion;
        }

        if (result.Found)
        {
            evidence["selectedPath"] = result.SelectedPath;
            evidence["selectedInstallationPath"] = result.SelectedInstallationPath;
            evidence["selectedSource"] = result.Source;
            var message =
                $"TIA Portal {OpennessApiTarget.PortalVersionName(result.SelectedPortalMinor ?? OpennessApiTarget.TargetMinor)} detected at {result.SelectedInstallationPath} via {result.Source}.";
            if (legacyVariableSet)
            {
                return new DiagnosticCheckResult(
                    Id,
                    Name,
                    DiagnosticStatus.Warning,
                    message
                        + $" {OpennessApiTarget.LegacyV21DirEnvironmentVariable} is set but deprecated.",
                    $"Set {OpennessApiTarget.OpennessDirEnvironmentVariable} instead. A V21 API folder no longer qualifies; "
                        + $"only Openness {OpennessApiTarget.AssemblyVersionText} (TIA Portal {OpennessApiTarget.PortalVersion}) is used.",
                    evidence
                );
            }

            return new DiagnosticCheckResult(
                Id,
                Name,
                DiagnosticStatus.Passed,
                message,
                null,
                evidence
            );
        }

        return new DiagnosticCheckResult(
            Id,
            Name,
            DiagnosticStatus.Failed,
            $"TIA Portal {OpennessApiTarget.PortalVersion} installation was not found in any inspected location.",
            $"Install TIA Portal {OpennessApiTarget.PortalVersion}, set {OpennessApiTarget.OpennessDirEnvironmentVariable} to its "
                + $"{OpennessApiTarget.PublicApiSuffix} folder, or set {OpennessApiTarget.LocationEnvironmentVariable} to the "
                + $"{OpennessApiTarget.InstallationFolderName} installation root.",
            evidence
        );
    }
}

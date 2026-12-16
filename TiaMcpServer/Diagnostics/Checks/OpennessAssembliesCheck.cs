using TiaMcpServer.Contracts.Diagnostics;
using TiaMcpServer.Contracts.Paths;
using TiaMcpServer.Worker;

namespace TiaMcpServer.Diagnostics.Checks;

public sealed class OpennessAssembliesCheck : IDiagnosticCheck
{
    private static readonly string Install = $"TIA Portal {OpennessApiTarget.PortalVersion}";
    private static readonly string ApiFolderHint =
        $"set {OpennessApiTarget.OpennessDirEnvironmentVariable} to a complete {OpennessApiTarget.PublicApiSuffix} folder";

    private readonly IEnvironmentVariableService _env;
    private readonly IRegistryService _registry;
    private readonly IFileSystemService _fileSystem;

    public OpennessAssembliesCheck(
        IEnvironmentVariableService env,
        IRegistryService registry,
        IFileSystemService fileSystem
    )
    {
        _env = env;
        _registry = registry;
        _fileSystem = fileSystem;
    }

    public string Id => "openness-assemblies";
    public string Name => "Openness assemblies";

    public DiagnosticCheckResult Run()
    {
        var result = TiaPortalInstallationLocator.Locate(_env, _registry, _fileSystem);
        var evidence = Evidence.Empty();
        evidence["requiredBaseAssemblyVersion"] = OpennessApiTarget.AssemblyVersionText;

        if (!result.Found || result.SelectedPath is null)
        {
            evidence["selectedPath"] = null;
            return new DiagnosticCheckResult(
                Id,
                Name,
                DiagnosticStatus.Failed,
                $"No {Install} installation was found.",
                $"Install {Install} with the Openness option, or set {OpennessApiTarget.OpennessDirEnvironmentVariable} to the {OpennessApiTarget.PublicApiSuffix} folder.",
                evidence
            );
        }

        var path = result.SelectedOpennessPath ?? result.SelectedPath;
        var source = result.OpennessSource ?? result.Source;
        var selectedCandidate = result.Candidates.First(candidate =>
            candidate.Path == path && candidate.Source == source
        );
        evidence["selectedPath"] = path;
        evidence["selectedInstallationPath"] = selectedCandidate.InstallationPath;
        evidence["selectedSource"] = selectedCandidate.Source;
        evidence["apiDirectoryPresent"] = selectedCandidate
            .DirectoryPresent.ToString()
            .ToLowerInvariant();

        if (!selectedCandidate.DirectoryPresent)
        {
            return new DiagnosticCheckResult(
                Id,
                Name,
                DiagnosticStatus.Failed,
                $"{Install} is installed at {selectedCandidate.InstallationPath}, but its Openness API directory was not found at {path}.",
                $"Modify or reinstall {Install} with the Openness option, or {ApiFolderHint}.",
                evidence
            );
        }

        var missing = new List<string>();

        foreach (var assembly in TiaPortalInstallationLocator.RequiredAssemblies)
        {
            var assemblyPath = WindowsPath.Combine(path, assembly);
            var exists = _fileSystem.FileExists(assemblyPath);
            evidence[$"assembly.{assembly}.path"] = assemblyPath;
            evidence[$"assembly.{assembly}.exists"] = exists.ToString().ToLowerInvariant();
            if (!exists)
            {
                missing.Add(assembly);
            }
        }

        if (missing.Count > 0)
        {
            return new DiagnosticCheckResult(
                Id,
                Name,
                DiagnosticStatus.Failed,
                $"Missing Openness assemblies: {string.Join(", ", missing)}.",
                $"Reinstall {Install} with the Openness option, or {ApiFolderHint}.",
                evidence
            );
        }

        evidence["baseAssemblyVersion"] = selectedCandidate.BaseAssemblyVersion;
        if (!selectedCandidate.AssembliesPresent)
        {
            return new DiagnosticCheckResult(
                Id,
                Name,
                DiagnosticStatus.Failed,
                $"The Openness assemblies in {path} are version {selectedCandidate.BaseAssemblyVersion ?? "unknown"}; "
                    + $"this server requires {OpennessApiTarget.AssemblyVersionText} ({Install}).",
                $"Install {Install} with the Openness option, or {ApiFolderHint}. "
                    + $"The V21 API, including the compatibility copy inside a {OpennessApiTarget.PortalVersion} installation, is not used.",
                evidence
            );
        }

        return new DiagnosticCheckResult(
            Id,
            Name,
            DiagnosticStatus.Passed,
            $"Required Openness assemblies ({OpennessApiTarget.AssemblyVersionText}) present in {path}.",
            null,
            evidence
        );
    }
}

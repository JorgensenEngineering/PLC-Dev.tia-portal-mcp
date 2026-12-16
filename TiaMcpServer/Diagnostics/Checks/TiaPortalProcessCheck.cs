using TiaMcpServer.Contracts.Diagnostics;
using TiaMcpServer.Contracts.Safety;

namespace TiaMcpServer.Diagnostics.Checks;

public sealed class TiaPortalProcessCheck : IDiagnosticCheck
{
    private static readonly string[] TiaPortalProcessNameFragments =
    {
        "Siemens.Automation.Portal",
        "TIA.Portal",
        "Portal.V21",
        "Siemens.Simulation.Portal",
    };

    /// <summary>The TIA Portal engineering process; only it is classified by version.</summary>
    private const string EngineeringProcessName = "Siemens.Automation.Portal";

    private static readonly string StartTarget =
        $"Start TIA Portal {OpennessApiTarget.PortalVersion} before operations that attach to an open project.";

    private readonly IProcessEnumerationService _processes;
    private readonly IApplicationInfoService _appInfo;
    private readonly McpAccessMode _accessMode;
    private readonly bool _hasConfiguredProjectBinding;
    private readonly string? _installationRoot;

    /// <param name="installationRoot">
    /// The selected installation's root; a running Portal counts as the target when its executable lies inside it
    /// (F-0008). Without one, the Portal V21.1 folder name decides.
    /// </param>
    public TiaPortalProcessCheck(
        IProcessEnumerationService processes,
        IApplicationInfoService appInfo,
        McpAccessMode accessMode,
        bool hasConfiguredProjectBinding,
        string? installationRoot = null
    )
    {
        _processes = processes;
        _appInfo = appInfo;
        _accessMode = accessMode;
        _hasConfiguredProjectBinding = hasConfiguredProjectBinding;
        _installationRoot = installationRoot;
    }

    public string Id => "tia-portal-process";
    public string Name => "TIA Portal process";

    public DiagnosticCheckResult Run()
    {
        var evidence = Evidence.Empty();
        evidence["accessMode"] = McpAccessModeNames.ToName(_accessMode);
        evidence["projectBindingConfigured"] = _hasConfiguredProjectBinding.ToString();

        if (!_appInfo.IsWindows)
        {
            return new DiagnosticCheckResult(
                Id,
                Name,
                DiagnosticStatus.Warning,
                "Not running on Windows; TIA Portal process detection was skipped.",
                StartTarget,
                evidence
            );
        }

        var processes = _processes.ListProcesses();
        var matches = processes
            .Where(p =>
                TiaPortalProcessNameFragments.Any(f =>
                    p.Name.IndexOf(f, StringComparison.OrdinalIgnoreCase) >= 0
                )
            )
            .ToList();

        if (matches.Count > 0)
        {
            var engineeringVersions = new List<string>();
            for (int i = 0; i < matches.Count; i++)
            {
                evidence[$"process[{i}].name"] = matches[i].Name;
                evidence[$"process[{i}].id"] = matches[i].Id.ToString();
                if (
                    !string.Equals(
                        matches[i].Name,
                        EngineeringProcessName,
                        StringComparison.OrdinalIgnoreCase
                    )
                    && !string.Equals(
                        matches[i].Name,
                        EngineeringProcessName + ".exe",
                        StringComparison.OrdinalIgnoreCase
                    )
                )
                    continue;

                var path = _processes.GetExecutablePath(matches[i].Id);
                var version =
                    path is null ? "unknown"
                    : OpennessApiTarget.IsTargetPortalExecutable(path, _installationRoot)
                        ? OpennessApiTarget.PortalVersion
                    : "other";
                evidence[$"process[{i}].path"] = path;
                evidence[$"process[{i}].portalVersion"] = version;
                engineeringVersions.Add(version);
            }

            // The target API attaches only to its own Portal version (V21.1 lists no V21 process).
            if (
                engineeringVersions.Count > 0
                && engineeringVersions.All(version => version == "other")
            )
            {
                return new DiagnosticCheckResult(
                    Id,
                    Name,
                    DiagnosticStatus.Warning,
                    $"Only TIA Portal processes of another version are running; this server attaches only to TIA Portal {OpennessApiTarget.PortalVersion}.",
                    StartTarget,
                    evidence
                );
            }

            if (matches.Count == 1)
            {
                return new DiagnosticCheckResult(
                    Id,
                    Name,
                    DiagnosticStatus.Passed,
                    "TIA Portal is running (1 process detected). Doctor did not attach or inspect its open project.",
                    null,
                    evidence
                );
            }

            var unboundWritable =
                (_accessMode is McpAccessMode.ReadWrite or McpAccessMode.Full)
                && !_hasConfiguredProjectBinding;
            var message = unboundWritable
                ? $"Multiple TIA Portal processes were detected: {matches.Count} processes while {McpAccessModeNames.ToName(_accessMode)} mode has no explicit project binding."
                : $"Multiple TIA Portal processes were detected: {matches.Count} processes. Doctor cannot determine which process has the intended project open without attaching.";

            return new DiagnosticCheckResult(
                Id,
                Name,
                DiagnosticStatus.Warning,
                message,
                _hasConfiguredProjectBinding
                    ? "Call bind_project with the configured project's path after confirming it is open in exactly one TIA Portal process."
                    : "Call bind_project with the intended already-open project's exact projectPath, or configure --project, before using project tools.",
                evidence
            );
        }

        return new DiagnosticCheckResult(
            Id,
            Name,
            DiagnosticStatus.Warning,
            "No running TIA Portal instance was detected.",
            StartTarget + " This is informational; the installation can still be valid.",
            evidence
        );
    }
}

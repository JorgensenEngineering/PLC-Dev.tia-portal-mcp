using System.Text.Json;
using TiaMcpServer.Contracts.Diagnostics;
using TiaMcpServer.Contracts.Paths;
using TiaMcpServer.Contracts.Project;
using TiaMcpServer.Contracts.Safety;
using TiaMcpServer.Contracts.Worker;
using TiaMcpServer.Json;
using TiaMcpServer.OperationBatches;
using TiaMcpServer.Safety.Pipeline;
using TiaMcpServer.Tools;
using TiaMcpServer.Worker;

namespace TiaMcpServer.ProjectLifecycle;

/// <summary>Lifecycle target resolution, consequences, worker calls and typed verification.</summary>
public sealed class LifecycleWriteDomain(OpennessWorkerClient workerClient, LifecycleWriteItem item)
    : IWriteDomain<
        LifecycleWriteItem,
        LifecycleEffects,
        StandaloneToolOutcome<ProjectStatusInfo>,
        LifecycleWriteResponse
    >
{
    public string ToolName => item.Operation;

    /// <summary>
    /// 2.1 adds save_project saveAsNewVersion and the V21-project guards (F-0003); 2.4 adds open_project upgrade
    /// for pre-V21 projects and its guards (F-0007).
    /// </summary>
    public string ContractVersion => "2.4";
    public bool ConfirmsEveryCall => true;

    public bool PlansBeforeApply(IReadOnlyList<LifecycleWriteItem> items) => false;

    public string DescribeForConfirmation(
        IReadOnlyList<LifecycleWriteItem> items,
        IReadOnlyList<ItemPlan<LifecycleEffects>> plans
    )
    {
        var effect = plans.Single().Effect!;
        return item.Operation switch
        {
            "open_project" when item.Upgrade =>
                $"Confirm open_project: upgrade a copy of pre-V21 project '{Execution.DestinationPath}' "
                    + "to TIA Portal V21.1 "
                    + (
                        effect.DestinationProjectPath is null
                            ? $"in a new suffixed folder next to '{effect.DestinationDirectory}'"
                            : $"as '{effect.DestinationProjectPath}'"
                    )
                    + " and bind this session to the copy. The source project file is kept; the upgrade can take many minutes."
                    + (
                        effect.WillCloseSource
                            ? $" Close source project '{effect.SourceProjectPath}'."
                            : string.Empty
                    ),
            "open_project" =>
                $"Confirm open_project: open '{effect.DestinationProjectPath}' and bind this session to it."
                    + (
                        effect.WillCloseSource
                            ? $" Close source project '{effect.SourceProjectPath}'."
                            : string.Empty
                    ),
            "create_project" =>
                $"Confirm create_project: create '{effect.DestinationDirectory}' and bind this session to it.",
            "save_project"
                when effect.SourceContext?.ContainerKind == ProjectContainerKinds.LocalSession =>
                $"Confirm save_project: save local session '{effect.SourceProjectPath}'. This does not check in to the Project Server.",
            "save_project" when effect.DestinationProjectPath is not null =>
                $"Confirm save_project: save '{effect.SourceProjectPath}' as a TIA Portal V21.1 project. Portal replaces it with "
                    + $"'{effect.DestinationProjectPath}' and the session binding follows; V21 can no longer open it.",
            "save_project" => $"Confirm save_project: save '{effect.SourceProjectPath}'.",
            "save_project_as" =>
                $"Confirm save_project_as: save '{effect.SourceProjectPath}' to '{effect.DestinationDirectory}' and bind this session to the copy.",
            "archive_project" =>
                $"Confirm archive_project: archive '{effect.SourceProjectPath}' to '{effect.ArchivePath}' with mode '{effect.ArchiveMode}'"
                    + (item.SaveBeforeArchive ? ", saving first." : " without saving first."),
            "close_project" =>
                $"Confirm close_project: close '{effect.SourceProjectPath}' and clear this session binding; "
                    + (
                        item.SaveBeforeClose
                            ? "save before closing."
                            : "discard unsaved changes without saving."
                    ),
            _ => ToolName,
        };
    }

    public static IReadOnlyList<WriteGuardDefinition> GuardDefinitions { get; } =
        Array.AsReadOnly(
            new[]
            {
                new WriteGuardDefinition(
                    "closes_source_project",
                    WriteGuardSeverities.Info,
                    "A saved worker-owned source will close."
                ),
                new WriteGuardDefinition(
                    "discards_unsaved_source_changes",
                    WriteGuardSeverities.Block,
                    "A modified worker-owned source must be saved or closed explicitly."
                ),
                new WriteGuardDefinition(
                    "local_session_requires_terminal_operation",
                    WriteGuardSeverities.Block,
                    "A worker-opened local session requires an explicit terminal operation before another container opens."
                ),
                new WriteGuardDefinition(
                    "local_session_source_preservation_unproved",
                    WriteGuardSeverities.Block,
                    "Preservation of the already-open local session during another open is unproved."
                ),
                new WriteGuardDefinition(
                    "discards_unsaved_changes",
                    WriteGuardSeverities.Acknowledge,
                    "Closing without saving discards unsaved changes."
                ),
                new WriteGuardDefinition(
                    "archive_without_save",
                    WriteGuardSeverities.Info,
                    "The modified project will be archived without saving."
                ),
                new WriteGuardDefinition(
                    "archive_discards_restorable_data",
                    WriteGuardSeverities.Info,
                    "The archive omits restorable data."
                ),
                new WriteGuardDefinition(
                    "target_exists",
                    WriteGuardSeverities.Block,
                    "The destination directory already exists."
                ),
                new WriteGuardDefinition(
                    "project_version_upgrade",
                    WriteGuardSeverities.Acknowledge,
                    "Saving upgrades the V21 project to the TIA Portal V21.1 format; Portal replaces the "
                        + EngineeringFileExtensions.LegacyProject
                        + " file with "
                        + EngineeringFileExtensions.Project
                        + " and V21 can no longer open it."
                ),
                new WriteGuardDefinition(
                    "project_save_requires_upgrade",
                    WriteGuardSeverities.Info,
                    "TIA Portal V21.1 refuses to save changes to a V21 project unless save_project upgrades it with saveAsNewVersion:true."
                ),
                new WriteGuardDefinition(
                    "save_as_creates_v21_1_copy",
                    WriteGuardSeverities.Info,
                    "The copy of a V21 project is written in the TIA Portal V21.1 format; the source stays a V21 project."
                ),
                new WriteGuardDefinition(
                    "project_upgrade_creates_copy",
                    WriteGuardSeverities.Info,
                    "Opening a pre-V21 project upgrades a copy: TIA Portal V21.1 writes it into a new folder next to the source folder, with a backup folder there (for some projects also an upgrade log) and log files in the source folder; the source project file is kept."
                ),
                new WriteGuardDefinition(
                    "project_upgrade_destination_exists",
                    WriteGuardSeverities.Info,
                    "The folder the upgraded copy is named after already exists; TIA Portal does not overwrite it and writes a suffixed folder."
                ),
            }
        );

    private const string PreV21Remediation =
        "TIA Portal V21.1 opens "
        + EngineeringFileExtensions.PreV21ProjectText
        + " only as an upgraded copy. Call open_project with upgrade:true: Portal writes the V21.1 copy into a new folder next to "
        + "the source folder, keeps the source project file, and the session binds to the copy.";

    private const string UpgradeRemediationPrefix =
        "TIA Portal V21.1 saves changes to a V21 project only in the V21.1 format: ";

    /// <summary>The way out of Portal's refusal, per operation (F-0003). Portal also refuses to archive a project with unsaved changes.</summary>
    private string UpgradeRemediation =>
        UpgradeRemediationPrefix
        + item.Operation switch
        {
            "close_project" =>
                "call save_project with saveAsNewVersion:true first, or close with saveBeforeClose:false to discard the changes.",
            "archive_project" =>
                "call save_project with saveAsNewVersion:true first. Portal does not archive a project with unsaved changes, "
                    + "so archiving without saving fails too; discard the changes (close without saving and reopen) to archive the V21 project.",
            _ =>
                "call save_project with saveAsNewVersion:true to upgrade it (V21 can no longer open it afterwards), "
                    + "or close_project with saveBeforeClose:false to discard the changes.",
        };

    public static WriteGuardCatalog Catalog { get; } = new(GuardDefinitions);

    private sealed record ExecutionExpectation(
        ProjectBindingSnapshot Source,
        string? SourcePath,
        string? DestinationPath,
        string? DestinationParent,
        string? DestinationDirectory,
        string? ArchiveMode
    );

    private readonly record struct SourceObservation(
        ProjectStatusInfo? Status,
        bool? OpenedByWorker = null,
        bool WillClose = false
    );

    private ExecutionExpectation? _execution;
    private ExecutionExpectation Execution =>
        _execution ?? throw new InvalidOperationException("The lifecycle source was not pinned.");
    private StandaloneToolOutcome<ProjectLifecycleResultInfo>? _mutation;
    private IReadOnlyList<string> _verificationWarnings = Array.Empty<string>();
    private const string InspectBeforeRetry =
        "The lifecycle mutation may already have completed. Inspect the current project and filesystem before retrying; no rollback or replay was attempted.";

    public WriteValidation Validate(
        IReadOnlyList<LifecycleWriteItem> items,
        McpAccessMode accessMode
    )
    {
        if (accessMode == McpAccessMode.ReadOnly)
            return WriteValidation.Invalid(
                WorkerFailureCategories.AccessDenied,
                "Lifecycle writes require read-write or full access mode."
            );
        if (items.Count != 1 || items[0].Operation != ToolName)
            return Invalid("Exactly one host-supplied lifecycle operation is required.");
        if (item.SaveAsNewVersion && item.Operation != "save_project")
            return Invalid("saveAsNewVersion applies only to save_project.");
        if (item.Upgrade && item.Operation != "open_project")
            return Invalid("upgrade applies only to open_project.");
        try
        {
            switch (ToolName)
            {
                case "open_project":
                    if (string.IsNullOrWhiteSpace(item.ProjectPath))
                        return Invalid("Project path is required.");
                    if (!WindowsPath.IsPathFullyQualified(item.ProjectPath))
                        return Invalid("ProjectPath must be an absolute path.");
                    if (item.Upgrade)
                    {
                        if (!EngineeringFileExtensions.IsPreV21Project(item.ProjectPath))
                            return Invalid(
                                "upgrade opens only "
                                    + EngineeringFileExtensions.PreV21ProjectText
                                    + "; open "
                                    + EngineeringFileExtensions.ProjectText
                                    + " projects and "
                                    + EngineeringFileExtensions.LocalSessionText
                                    + " local sessions without it."
                            );
                    }
                    else if (EngineeringFileExtensions.IsPreV21Project(item.ProjectPath))
                        return Invalid(PreV21Remediation);
                    else if (
                        !EngineeringFileExtensions.IsProject(item.ProjectPath)
                        && !EngineeringFileExtensions.IsLocalSession(item.ProjectPath)
                    )
                        return Invalid(
                            "Only an existing "
                                + EngineeringFileExtensions.ProjectText
                                + " project or "
                                + EngineeringFileExtensions.LocalSessionText
                                + " local-session file can be opened, or "
                                + EngineeringFileExtensions.PreV21ProjectText
                                + " with upgrade:true."
                        );
                    if (!File.Exists(item.ProjectPath))
                        return Invalid("The destination project file must exist.");
                    break;
                case "create_project":
                    if (!ValidDirectory(item.ProjectDirectory) || !ValidName(item.ProjectName))
                        return Invalid(
                            "ProjectDirectory must exist and ProjectName must be a valid directory name."
                        );
                    break;
                case "save_project_as":
                    if (!item.Rebind)
                        return Invalid(
                            "save_project_as with rebind=false is not supported. Use rebind=true."
                        );
                    if (!ValidDirectory(item.TargetDirectory) || !ValidName(item.TargetName))
                        return Invalid(
                            "TargetDirectory must exist and TargetName must be a valid directory name."
                        );
                    break;
                case "archive_project":
                    if (!ValidDirectory(item.ArchiveDirectory) || !ValidName(item.ArchiveName))
                        return Invalid(
                            "The archive directory must already exist and ArchiveName must be a valid file name."
                        );
                    if (!ArchiveModeNames.TryNormalize(item.Mode, out _, out var error))
                        return Invalid(error!);
                    break;
                case "save_project":
                case "close_project":
                    break;
                default:
                    return Invalid("Unknown lifecycle operation.");
            }
        }
        catch (Exception exception)
            when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return Invalid("A lifecycle filesystem path is invalid.");
        }
        return WriteValidation.Valid();
    }

    public WriteToolError? ValidateBound(
        IReadOnlyList<LifecycleWriteItem> items,
        ProjectBindingSnapshot binding
    )
    {
        var (parent, name) = item.Operation switch
        {
            "create_project" => (item.ProjectDirectory, item.ProjectName),
            "save_project_as" => (item.TargetDirectory, item.TargetName),
            _ => (null, null),
        };
        if (
            UpgradeRequested
            && binding.Context?.ContainerKind == ProjectContainerKinds.LocalSession
        )
            return new(
                WorkerFailureCategories.ValidationError,
                "saveAsNewVersion applies only to a standalone project; a local session is saved without a version upgrade."
            );
        var destinationParent = parent is null ? null : WindowsPath.GetFullPath(parent);
        ArchiveModeNames.TryNormalize(item.Mode, out var archiveMode, out _);
        var sourcePath = ProjectPathNormalization.Canonicalize(binding.ProjectPath);
        _execution = new(
            binding,
            sourcePath,
            item.Operation == "open_project"
                    ? ProjectPathNormalization.Canonicalize(item.ProjectPath)
                : UpgradeRequested ? EngineeringFileExtensions.UpgradedProjectPath(sourcePath)
                : null,
            destinationParent,
            destinationParent is null
                ? null
                : WindowsPath.GetFullPath(WindowsPath.Combine(destinationParent, name!)),
            item.Operation == "archive_project" ? archiveMode : null
        );
        return null;
    }

    private bool RequiresDirtyState =>
        item.Operation == "close_project" && !item.SaveBeforeClose
        || item.Operation == "archive_project" && !item.SaveBeforeArchive;

    private bool UpgradeRequested => item.Operation == "save_project" && item.SaveAsNewVersion;

    private bool SavesSource =>
        item.Operation == "save_project"
        || item.Operation == "close_project" && item.SaveBeforeClose
        || item.Operation == "archive_project" && item.SaveBeforeArchive;

    private async Task<(SourceObservation Source, WriteToolError? Error)> ObserveSourceAsync(
        bool describesConsequences
    )
    {
        var expected = Execution;
        if (!expected.Source.IsVerified)
            return (default, null);
        try
        {
            if (
                item.Operation == "open_project"
                && !LifecyclePayloadContract.SamePath(expected.SourcePath, expected.DestinationPath)
            )
            {
                var probe = await workerClient
                    .ProbeOpenProjectRebindAsync(expected.SourcePath!, expected.DestinationPath!)
                    .ConfigureAwait(false);
                if (!probe.Success)
                    return (default, ProbeFailure(probe));
                var rebind = ProjectRebindStatePayloadContract.Decode(
                    probe.Payload,
                    expected.SourcePath!,
                    expected.DestinationPath!
                );
                var rebindStatus = new ProjectStatusInfo
                {
                    IsOpen = true,
                    Path = expected.SourcePath,
                    IsModified = rebind.SourceIsModified,
                    Context = rebind.SourceContext,
                };
                return (
                    new(rebindStatus, rebind.SourceOpenedByWorker, rebind.WillCloseSource),
                    null
                );
            }
            if (!describesConsequences && !RequiresDirtyState)
                return (default, null);

            var statusProbe = await workerClient
                .ProbeProjectStatusForLifecycleAsync(expected.SourcePath)
                .ConfigureAwait(false);
            if (!statusProbe.Success)
                return (default, ProbeFailure(statusProbe));
            var status = LifecyclePayloadContract.DecodeStatus(
                statusProbe,
                "probe_project_status_for_lifecycle",
                expected.SourcePath,
                expectOpen: true
            );
            if (RequiresDirtyState && status.IsModified is null)
                return (
                    default,
                    new(
                        WorkerFailureCategories.ProtocolError,
                        "The lifecycle probe did not establish whether the source has unsaved changes."
                    )
                );
            return (new(status), null);
        }
        catch (JsonException)
        {
            return (
                default,
                new(
                    WorkerFailureCategories.ProtocolError,
                    LifecyclePayloadContract.ProtocolFailureMessage
                )
            );
        }
    }

    public async Task<DirectApplyPreparation> PrepareDirectApplyAsync(
        IReadOnlyList<LifecycleWriteItem> items,
        ProjectBindingSnapshot binding,
        CancellationToken cancellationToken
    )
    {
        var expected = Execution;
        var (source, error) = await ObserveSourceAsync(describesConsequences: false)
            .ConfigureAwait(false);
        if (error is not null)
            return new(error, []);
        var guards = new List<FiredGuard>();
        AddSourceGuards(
            guards,
            expected.SourcePath,
            expected.DestinationPath,
            source.Status?.Context,
            source.Status?.IsModified,
            source.WillClose,
            describesConsequences: false
        );
        AddDestinationGuards(
            guards,
            expected.DestinationDirectory,
            TargetExists(expected.DestinationDirectory)
        );
        return guards.Count == 0 ? DirectApplyPreparation.Ready : new(null, guards);
    }

    public async Task<WritePlan<LifecycleEffects>> PlanAsync(
        IReadOnlyList<LifecycleWriteItem> items
    )
    {
        var expected = Execution;
        var (source, error) = await ObserveSourceAsync(describesConsequences: true)
            .ConfigureAwait(false);
        if (error is not null)
            return WritePlan<LifecycleEffects>.Fail(error.Category, error.Message);

        // An upgrade moves only a V21 project that has something to save; an unmodified one stays in place.
        var upgradedPath =
            UpgradeRequested && source.Status?.IsModified != false
                ? expected.DestinationPath
                : null;
        // An upgrading open describes the folder Portal names the copy after and, while that folder is free, the
        // copy it writes there; when the folder exists Portal picks a suffixed one (pre-V21 upgrade probe).
        var upgradeFolder = OpenUpgrade
            ? ProjectUpgrade.DestinationFolder(expected.DestinationPath)
            : null;
        var upgradeFolderExists = TargetExists(upgradeFolder);
        var destinationPath = OpenUpgrade
            ? upgradeFolderExists
                ? null
                : ProjectUpgrade.PredictedProjectPath(expected.DestinationPath)
            : upgradedPath ?? (UpgradeRequested ? null : expected.DestinationPath);
        var effect = new LifecycleEffects(
            expected.SourcePath,
            destinationPath,
            OpenUpgrade ? upgradeFolder : expected.DestinationDirectory,
            source.Status,
            source.OpenedByWorker,
            source.WillClose,
            SavesSource,
            item.Operation is "open_project" or "create_project" or "save_project_as"
                || upgradedPath is not null,
            OpenUpgrade ? upgradeFolderExists : TargetExists(expected.DestinationDirectory),
            expected.ArchiveMode,
            item.Operation == "archive_project"
                ? WindowsPath.GetFullPath(
                    WindowsPath.Combine(
                        item.ArchiveDirectory!,
                        ArchiveModeNames.EnsureArchiveExtension(
                            item.ArchiveName!,
                            expected.ArchiveMode!,
                            expected.SourcePath
                        )
                    )
                )
                : null,
            source.Status is null ? expected.Source.Context : source.Status.Context
        );
        return WritePlan<LifecycleEffects>.Ok(
            new[] { ItemPlan<LifecycleEffects>.Resolved(effect) }
        );
    }

    public IReadOnlyList<FiredGuard> EvaluateGuards(
        IReadOnlyList<LifecycleWriteItem> items,
        IReadOnlyList<ItemPlan<LifecycleEffects>> plans
    )
    {
        var effect = plans.Single().Effect!;
        var guards = new List<FiredGuard>();
        AddSourceGuards(
            guards,
            effect.SourceProjectPath,
            OpenUpgrade ? Execution.DestinationPath : effect.DestinationProjectPath,
            effect.SourceContext,
            effect.SourceStatus?.IsModified,
            effect.WillCloseSource,
            describesConsequences: true
        );
        if (item.Operation == "archive_project")
        {
            if (!item.SaveBeforeArchive && effect.SourceStatus?.IsModified == true)
                guards.Add(
                    new(
                        "archive_without_save",
                        item.OperationId,
                        $"Archive modified project '{effect.SourceProjectPath}' to '{effect.ArchivePath}' without saving first."
                    )
                );
            if (
                effect.ArchiveMode
                is ArchiveModeNames.DiscardRestorableData
                    or ArchiveModeNames.DiscardRestorableDataAndCompressed
            )
                guards.Add(
                    new(
                        "archive_discards_restorable_data",
                        item.OperationId,
                        $"Archive '{effect.ArchivePath}' omits restorable data."
                    )
                );
        }
        if (OpenUpgrade)
            AddOpenUpgradeGuards(guards, effect);
        else
            AddDestinationGuards(guards, effect.DestinationDirectory, effect.TargetExists);
        AddVersionGuards(guards, effect);
        return guards;
    }

    /// <summary>
    /// Pre-V21 sources (F-0007): what OpenWithUpgrade writes. Portal never overwrites an existing folder, so an
    /// occupied name is information, not a block.
    /// </summary>
    private void AddOpenUpgradeGuards(List<FiredGuard> guards, LifecycleEffects effect)
    {
        var parent = WindowsPath.GetDirectoryName(effect.DestinationDirectory);
        guards.Add(
            new(
                "project_upgrade_creates_copy",
                item.OperationId,
                $"Opening upgrades a copy of pre-V21 project '{Execution.DestinationPath}': TIA Portal V21.1 writes "
                    + (
                        effect.DestinationProjectPath is null
                            ? "it into a new suffixed folder"
                            : $"'{effect.DestinationProjectPath}'"
                    )
                    + $", a backup folder (for some projects also an upgrade log) in '{parent}', and log files under the source folder's Logs folder. "
                    + "The source project file is kept and the session binds to the copy. Observed upgrades took under a minute for 10 MB, "
                    + "3 minutes for 126 MB and 12-13 minutes for 1.4 GB and needed about 2.6 times the source size on disk; this call waits up to 60 minutes."
            )
        );
        if (effect.TargetExists)
            guards.Add(
                new(
                    "project_upgrade_destination_exists",
                    item.OperationId,
                    $"'{effect.DestinationDirectory}' already exists. TIA Portal does not overwrite it and writes the copy into a "
                        + $"suffixed folder (observed: '{effect.DestinationDirectory}_1'); the session binds to the copy Portal returns."
                )
            );
    }

    private bool OpenUpgrade => item.Operation == "open_project" && item.Upgrade;

    /// <summary>V21 (.ap21) sources: Portal V21.1 refuses to save their changes without an upgrade (F-0003).</summary>
    private void AddVersionGuards(List<FiredGuard> guards, LifecycleEffects effect)
    {
        if (!EngineeringFileExtensions.IsLegacyProject(effect.SourceProjectPath))
            return;
        // V21 and V21.1 on V21.1; the names follow the source file and the installation in use (F-0008).
        var sourceVersion = OpennessApiTarget.PortalVersionName(
            EngineeringFileExtensions.ProjectMinorOrCurrent(effect.SourceProjectPath)
        );
        var currentVersion = OpennessApiTarget.PortalVersionName(
            EngineeringFileExtensions.CurrentMinor
        );
        if (item.Operation == "save_project_as")
        {
            guards.Add(
                new(
                    "save_as_creates_v21_1_copy",
                    item.OperationId,
                    $"The copy of {sourceVersion} project '{effect.SourceProjectPath}' is written in the TIA Portal {currentVersion} format ({EngineeringFileExtensions.CurrentProjectExtension}); the source file stays a {sourceVersion} project."
                )
            );
            return;
        }

        var modified = effect.SourceStatus?.IsModified;
        if (UpgradeRequested)
        {
            if (modified != false)
                guards.Add(
                    new(
                        "project_version_upgrade",
                        item.OperationId,
                        $"Saving upgrades {sourceVersion} project '{effect.SourceProjectPath}' to the TIA Portal {currentVersion} format: Portal replaces it with "
                            + $"'{effect.DestinationProjectPath}', the session binding follows, and {sourceVersion} can no longer open the project."
                    )
                );
            return;
        }

        if (SavesSource && modified == true)
            guards.Add(
                new(
                    "project_save_requires_upgrade",
                    item.OperationId,
                    $"{sourceVersion} project '{effect.SourceProjectPath}' has unsaved changes, which TIA Portal {currentVersion} refuses to save without an upgrade. "
                        + UpgradeRemediation
                )
            );
    }

    private void AddSourceGuards(
        List<FiredGuard> guards,
        string? sourcePath,
        string? destinationPath,
        ProjectContextInfo? sourceContext,
        bool? isModified,
        bool willClose,
        bool describesConsequences
    )
    {
        if (
            item.Operation == "open_project"
            && sourceContext is not null
            && !LifecyclePayloadContract.SamePath(
                sourceContext.SessionContainerPath,
                destinationPath
            )
        )
        {
            if (sourceContext.OpenedByWorker)
                guards.Add(
                    new(
                        "local_session_requires_terminal_operation",
                        item.OperationId,
                        "The worker-opened local session requires an explicit terminal operation before another container opens."
                    )
                );
            else
                guards.Add(
                    new(
                        "local_session_source_preservation_unproved",
                        item.OperationId,
                        "The already-open local session cannot be proved preserved during another project or session open."
                    )
                );
        }
        if (willClose)
        {
            if (isModified == true)
                guards.Add(
                    new(
                        "discards_unsaved_source_changes",
                        item.OperationId,
                        $"Worker-owned source '{sourcePath}' has unsaved changes and would close. Save or close it explicitly first."
                    )
                );
            else if (describesConsequences)
                guards.Add(
                    new(
                        "closes_source_project",
                        item.OperationId,
                        $"Worker-owned saved source '{sourcePath}' will close when '{destinationPath}' opens."
                    )
                );
        }
        if (item.Operation == "close_project" && !item.SaveBeforeClose && isModified == true)
            guards.Add(
                new(
                    "discards_unsaved_changes",
                    item.OperationId,
                    $"Close '{sourcePath}' without saving and discard its unsaved changes."
                )
            );
    }

    // Archive output inside the project folder has no guard: Portal V21 and V21.1 refuse it natively for the
    // folder, any subfolder and every archive mode, and leave the folder intact (F-0005).
    private void AddDestinationGuards(
        List<FiredGuard> guards,
        string? destinationDirectory,
        bool targetExists
    )
    {
        if (targetExists)
            guards.Add(
                new(
                    "target_exists",
                    item.OperationId,
                    $"Destination '{destinationDirectory}' already exists."
                )
            );
    }

    public async Task<ItemReplan<LifecycleEffects>> ReplanAsync(LifecycleWriteItem requestedItem)
    {
        var plan = await PlanAsync(new[] { requestedItem }).ConfigureAwait(false);
        return plan.Success
            ? ItemReplan<LifecycleEffects>.Ok(plan.Items.Single())
            : ItemReplan<LifecycleEffects>.Fail(plan.Error!.Category, plan.Error.Message);
    }

    public Task<WorkerCallResult> MutateAsync(LifecycleWriteItem requestedItem) =>
        item.Operation switch
        {
            "open_project" => workerClient.OpenProjectAsync(
                Execution.DestinationPath!,
                item.ForceRebind,
                item.Upgrade
            ),
            "create_project" => workerClient.CreateProjectAsync(
                Execution.DestinationParent!,
                item.ProjectName!,
                item.Author,
                item.Comment
            ),
            "save_project" => workerClient.SaveProjectAsync(item.SaveAsNewVersion),
            "save_project_as" => workerClient.SaveProjectAsAsync(
                Execution.DestinationParent!,
                item.TargetName!,
                item.Rebind
            ),
            "archive_project" => workerClient.ArchiveProjectAsync(
                item.ArchiveDirectory!,
                item.ArchiveName!,
                Execution.ArchiveMode,
                item.SaveBeforeArchive
            ),
            "close_project" => workerClient.CloseProjectAsync(
                saveBeforeClose: item.SaveBeforeClose
            ),
            _ => throw new InvalidOperationException("Unknown lifecycle operation."),
        };

    public StructuredOperationItem Project(
        LifecycleWriteItem requestedItem,
        WorkerCallResult result
    )
    {
        if (!result.Success)
            _mutation = WithUpgradeRemediation(
                LifecyclePayloadContract.Failed<ProjectLifecycleResultInfo>(result),
                result
            );
        else
        {
            try
            {
                var expected = Execution;
                ProjectLifecycleResultInfo payload;
                if (
                    item.Operation is "open_project" or "create_project" or "save_project_as"
                    || UpgradeRequested
                )
                {
                    payload = LifecyclePayloadContract.DecodeDestination(
                        result,
                        item.Operation,
                        UpgradeRequested || OpenUpgrade ? null : expected.DestinationPath,
                        expected.DestinationDirectory
                    );
                    // An upgrading save stays in place or moves to exactly the .ap21_1 sibling (M2.0 probe).
                    if (
                        UpgradeRequested
                        && !LifecyclePayloadContract.SamePath(
                            payload.ProjectPath,
                            expected.SourcePath
                        )
                        && !LifecyclePayloadContract.SamePath(
                            payload.ProjectPath,
                            expected.DestinationPath
                        )
                    )
                        throw new JsonException(LifecyclePayloadContract.ProtocolFailureMessage);
                    // An upgrading open binds only the copy Portal wrote next to the source folder (F-0007).
                    if (
                        OpenUpgrade
                        && !ProjectUpgrade.IsUpgradedCopyOf(
                            expected.DestinationPath,
                            payload.ProjectPath
                        )
                    )
                        throw new JsonException(LifecyclePayloadContract.ProtocolFailureMessage);
                    var adopted = workerClient.BindingSnapshot;
                    if (
                        !adopted.IsVerified
                        || !LifecyclePayloadContract.SamePath(
                            adopted.ProjectPath,
                            payload.ProjectPath
                        )
                        || result.SessionIdentity is not { } identity
                        || adopted.WorkerSessionId != identity.WorkerSessionId
                        || adopted.SessionGeneration != identity.SessionGeneration
                        || adopted.PortalProcessId != identity.PortalProcessId
                    )
                        throw new JsonException(LifecyclePayloadContract.ProtocolFailureMessage);
                    ProjectContextPayloadContract.ValidateStableOwner(
                        adopted.Context,
                        payload.Project?.Context
                    );
                }
                else
                {
                    payload = LifecyclePayloadContract.Decode(
                        result,
                        item.Operation,
                        expected.SourcePath
                    );
                    ProjectContextPayloadContract.ValidateStableOwner(
                        expected.Source.Context,
                        payload.Project?.Context
                    );
                }
                _mutation = new(OperationBatchStatus.Succeeded, payload, null, null);
            }
            catch (JsonException)
            {
                _mutation = LifecyclePayloadContract.ProtocolFailure<ProjectLifecycleResultInfo>();
            }
        }
        return new(
            item.OperationId,
            item.Operation,
            _mutation!.Status,
            _mutation.Value is null ? null : CanonicalJson.ToElement(_mutation.Value),
            _mutation.Failure,
            null,
            null,
            result.Warnings
        );
    }

    public async Task<StandaloneToolOutcome<ProjectStatusInfo>?> VerifyAsync(
        StructuredOperationBatch batch
    )
    {
        if (_mutation?.Status != OperationBatchStatus.Succeeded)
            return null;
        var closed = item.Operation == "close_project";
        var expected = closed ? null : _mutation.Value!.ProjectPath;
        var result = await workerClient.GetBasicProjectStatusAsync(expected).ConfigureAwait(false);
        _verificationWarnings = result.Warnings;
        if (!result.Success)
            return LifecyclePayloadContract.Failed<ProjectStatusInfo>(result);
        try
        {
            var status = LifecyclePayloadContract.DecodeStatus(
                result,
                "get_project_status",
                expected,
                !closed
            );
            if (!closed)
            {
                ProjectContextPayloadContract.ValidateStableOwner(
                    _mutation.Value!.Project?.Context,
                    status.Context
                );
                ProjectContextPayloadContract.ValidateStableOwner(
                    workerClient.BindingSnapshot.Context,
                    status.Context
                );
            }
            if (item.Operation == "save_project" && status.IsModified != false)
                return new(
                    OperationBatchStatus.Failed,
                    status,
                    new(
                        WorkerFailureCategories.PostconditionFailed,
                        "The project was not verified as saved."
                    ),
                    null
                );
            return new(OperationBatchStatus.Succeeded, status, null, null);
        }
        catch (JsonException)
        {
            if (
                _mutation.Value?.Project?.Context?.ContainerKind
                == ProjectContainerKinds.LocalSession
            )
                workerClient.InvalidateRejectedLifecycleContext();
            return LifecyclePayloadContract.ProtocolFailure<ProjectStatusInfo>();
        }
    }

    public bool VerificationSucceeded(StandaloneToolOutcome<ProjectStatusInfo>? verification) =>
        verification?.Status == OperationBatchStatus.Succeeded;

    public LifecycleWriteResponse Compose(
        WriteReport<LifecycleEffects, StandaloneToolOutcome<ProjectStatusInfo>> report
    )
    {
        var result = _mutation;
        var verification = report.Verification;
        var warnings = report
            .Warnings.Concat(
                report.Batch?.Operations.SelectMany(operation => operation.Warnings)
                    ?? Array.Empty<string>()
            )
            .Concat(_verificationWarnings)
            .Distinct(StringComparer.Ordinal)
            .ToList();
        if (
            report.Phase == WritePhases.Applied
            && (
                result?.Status != OperationBatchStatus.Succeeded
                || verification?.Status != OperationBatchStatus.Succeeded
            )
        )
            warnings.Add(InspectBeforeRetry);
        var effect = report.Effects.FirstOrDefault()?.Effect;
        var sourceStatusPresent = effect?.SourceStatus is not null;
        result = BoundOutcome(result);
        verification = BoundOutcome(verification);
        // Response omission changes presentation; the execution and verification verdict stays true.
        var response = new LifecycleWriteResponse(
            ToolName,
            ContractVersion,
            report.Success,
            report.Error,
            warnings,
            report.Phase,
            report.Guards,
            effect,
            result,
            verification
        )
        {
            PreviewId = report.PreviewId,
        };
        if (
            effect?.SourceStatus is not null
            && CanonicalJson.Serialize(effect.SourceStatus).Length
                > StructuredOperationBatchPayloadBudget.MaxItemChars
        )
        {
            effect = effect with { SourceStatus = null };
            warnings.Add(
                "The complete source status was omitted to fit the lifecycle response budget."
            );
            response = response with { Effects = effect };
        }
        if (
            CanonicalJson.Serialize(response).Length
                > StructuredOperationBatchPayloadBudget.MaxDocumentChars
            && result?.Value is not null
        )
        {
            result = OmitOutcome(
                result,
                StructuredOperationBatchPayloadBudget.DocumentLimitReason,
                StructuredOperationBatchPayloadBudget.MaxDocumentChars
            );
            response = response with { Result = result };
        }
        if (
            CanonicalJson.Serialize(response).Length
                > StructuredOperationBatchPayloadBudget.MaxDocumentChars
            && verification?.Value is not null
        )
        {
            verification = OmitOutcome(
                verification,
                StructuredOperationBatchPayloadBudget.DocumentLimitReason,
                StructuredOperationBatchPayloadBudget.MaxDocumentChars
            );
            response = response with { Verification = verification };
        }
        var omittedWarnings = 0;
        while (
            CanonicalJson.Serialize(response).Length
                > StructuredOperationBatchPayloadBudget.MaxDocumentChars
            && warnings.Count > 0
        )
        {
            // Drop whole warning entries, largest first, preserving useful short diagnostics.
            var largest = warnings
                .Select((warning, index) => (warning.Length, index))
                .MaxBy(entry => entry.Length);
            warnings.RemoveAt(largest.index);
            omittedWarnings++;
        }
        if (omittedWarnings > 0)
        {
            warnings.Add(
                $"{omittedWarnings} warning entries were omitted to fit the lifecycle response budget."
            );
            while (
                CanonicalJson.Serialize(response).Length
                    > StructuredOperationBatchPayloadBudget.MaxDocumentChars
                && warnings.Count > 1
            )
            {
                var largest = warnings
                    .Take(warnings.Count - 1)
                    .Select((warning, index) => (warning.Length, index))
                    .MaxBy(entry => entry.Length);
                warnings.RemoveAt(largest.index);
                warnings[^1] =
                    $"{++omittedWarnings} warning entries were omitted to fit the lifecycle response budget.";
            }
        }
        if (
            CanonicalJson.Serialize(response).Length
                > StructuredOperationBatchPayloadBudget.MaxDocumentChars
            && (
                result?.Failure?.EngineeringError is not null
                || verification?.Failure?.EngineeringError is not null
            )
        )
        {
            // Whole engineeringError values go before messages are shortened; category and message stay.
            result = result?.Failure is { EngineeringError: not null } failed
                ? result with
                {
                    Failure = failed with { EngineeringError = null },
                }
                : result;
            verification = verification?.Failure is { EngineeringError: not null } unverified
                ? verification with
                {
                    Failure = unverified with { EngineeringError = null },
                }
                : verification;
            warnings.Add(
                "The Siemens engineeringError details were omitted to fit the lifecycle response budget; the failure category and message are retained."
            );
            response = response with { Result = result, Verification = verification };
        }
        if (
            CanonicalJson.Serialize(response).Length
            > StructuredOperationBatchPayloadBudget.MaxDocumentChars
        )
        {
            static StructuredOperationFailure? Shorten(StructuredOperationFailure? failure) =>
                failure is null || failure.Message.Length <= 120
                    ? failure
                    : failure with
                    {
                        Message =
                            failure.Message[..Math.Min(120, failure.Message.Length)]
                            + " [message shortened]",
                    };
            result = result is null ? null : result with { Failure = Shorten(result.Failure) };
            verification = verification is null
                ? null
                : verification with
                {
                    Failure = Shorten(verification.Failure),
                };
            response = response with
            {
                Result = result,
                Verification = verification,
                Error =
                    response.Error is null || response.Error.Message.Length <= 120
                        ? response.Error
                        : response.Error with
                        {
                            Message =
                                response.Error.Message[
                                    ..Math.Min(120, response.Error.Message.Length)
                                ] + " [message shortened]",
                        },
            };
        }
        // Preview and blocked calls have no outcomes to omit. Repeated path evidence can still
        // exceed the document limit, so discard complete evidence instead of truncating identities.
        if (
            CanonicalJson.Serialize(response).Length
                > StructuredOperationBatchPayloadBudget.MaxDocumentChars
            && response.Effects?.SourceStatus is not null
        )
        {
            response = response with { Effects = response.Effects with { SourceStatus = null } };
            warnings.Add(
                "The complete source status was omitted to fit the lifecycle response budget."
            );
        }
        if (
            CanonicalJson.Serialize(response).Length
                > StructuredOperationBatchPayloadBudget.MaxDocumentChars
            && response.Effects is not null
        )
        {
            response = response with { Effects = null };
            warnings.Add(
                "The complete lifecycle effects were omitted to fit the lifecycle response budget. Inspect the current project and filesystem before retrying."
            );
        }
        if (
            CanonicalJson.Serialize(response).Length
            > StructuredOperationBatchPayloadBudget.MaxDocumentChars
        )
        {
            var guards = response.Guards.ToArray();
            warnings.Add(
                "Complete detailed guard messages were omitted to fit the lifecycle response budget; guard ids, severity, and acknowledgement states are retained."
            );
            foreach (
                var index in Enumerable
                    .Range(0, guards.Length)
                    .OrderByDescending(index => guards[index].Message.Length)
            )
            {
                if (
                    CanonicalJson.Serialize(response).Length
                    <= StructuredOperationBatchPayloadBudget.MaxDocumentChars
                )
                    break;
                var guard = guards[index];
                guards[index] = guard with
                {
                    Message =
                        Catalog.Get(guard.Id).Description
                        + " [Detailed guard message omitted to fit the lifecycle response budget.]",
                };
                response = response with { Guards = guards };
            }
        }
        return sourceStatusPresent && response.Effects?.SourceStatus is null
            ? response with
            {
                PreviewId = null,
            }
            : response;
    }

    /// <summary>
    /// Adds the save/upgrade choice to Portal's refusal to save a modified V21 project. The category is the
    /// shared classifier's (worker_operation_failed for these lifecycle methods); the typed engineeringError decides.
    /// </summary>
    private StandaloneToolOutcome<ProjectLifecycleResultInfo> WithUpgradeRemediation(
        StandaloneToolOutcome<ProjectLifecycleResultInfo> outcome,
        WorkerCallResult result
    )
    {
        if (
            outcome.Failure is not { } failure
            || result.EngineeringError?.Type?.EndsWith(
                "EngineeringProjectVersionException",
                StringComparison.Ordinal
            ) != true
        )
            return outcome;
        return outcome with
        {
            Failure = failure with { Message = failure.Message + " " + UpgradeRemediation },
        };
    }

    private StandaloneToolOutcome<T>? BoundOutcome<T>(StandaloneToolOutcome<T>? outcome)
        where T : class
    {
        if (outcome?.Value is null)
            return outcome;
        var length = CanonicalJson.Serialize(outcome.Value).Length;
        return length <= StructuredOperationBatchPayloadBudget.MaxItemChars
            ? outcome
            : OmitOutcome(
                outcome,
                StructuredOperationBatchPayloadBudget.ItemLimitReason,
                StructuredOperationBatchPayloadBudget.MaxItemChars
            );
    }

    private static StandaloneToolOutcome<T> OmitOutcome<T>(
        StandaloneToolOutcome<T> outcome,
        string reason,
        int limit
    )
        where T : class =>
        outcome with
        {
            Status = OperationBatchStatus.Omitted,
            Value = null,
            Omission = new(
                reason,
                limit,
                CanonicalJson.Serialize(outcome.Value).Length,
                "get_project_status",
                "The complete lifecycle value was omitted. Read current project status; inspect filesystem artifacts before deciding whether to retry the mutation."
            ),
        };

    private static bool ValidDirectory(string? path) =>
        path is not null && WindowsPath.IsPathFullyQualified(path) && Directory.Exists(path);

    private static bool ValidName(string? name) =>
        !string.IsNullOrWhiteSpace(name)
        && name is not "." and not ".."
        && name.IndexOfAny(WindowsPath.GetInvalidFileNameChars()) < 0
        && !name.EndsWith(' ')
        && !name.EndsWith('.');

    private static WriteValidation Invalid(string message) =>
        WriteValidation.Invalid(WorkerFailureCategories.ValidationError, message);

    private static bool TargetExists(string? directory) =>
        directory is not null && (Directory.Exists(directory) || File.Exists(directory));

    private static WriteToolError ProbeFailure(WorkerCallResult result) =>
        new(
            result.FailureCategory ?? WorkerFailureCategories.ProtocolError,
            result.Error ?? "The lifecycle state probe failed."
        );
}

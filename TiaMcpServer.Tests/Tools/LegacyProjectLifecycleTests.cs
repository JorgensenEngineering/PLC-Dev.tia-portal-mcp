using System.Text.Json;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using TiaMcpServer.Contracts.Safety;
using TiaMcpServer.Contracts.Worker;
using TiaMcpServer.Tests.TestSupport;
using Xunit;

namespace TiaMcpServer.Tests.Tools;

/// <summary>
/// V21 (.ap21) projects in TIA Portal V21.1 (ADR-0031): the FakeWorker "-legacy" fixture refuses to save
/// changes without the upgrade and moves the project to .ap21_1 when save_project opts in, as the M2.0
/// native probe observed.
/// </summary>
[Collection("Mcp protocol serial")]
public sealed class LegacyProjectLifecycleTests
{
    [Fact]
    public async Task SavePreview_WithoutOptIn_DescribesPortalsRefusalAndTheChoice()
    {
        using var audit = new TempAuditDirectory();
        using var fixture = new LifecycleProtocolFixture("-legacy-modified", legacy: true);
        using var uiOpen = new FakeWorkerUiOpenProject(fixture.SourcePath);
        await using var harness = await McpProtocolTestHarness.StartProductionSurfaceAsync(
            McpAccessMode.Full,
            audit.Path,
            fixture.SourcePath
        );

        var preview = CanonicalToolDocument.Read(
            await harness.Client.CallToolAsync(
                "save_project",
                new Dictionary<string, object?> { ["dryRun"] = true }
            )
        );

        LifecycleTestCalls.Phase(preview, "preview");
        var guard = Assert.Single(preview.GetProperty("guards").EnumerateArray());
        Assert.Equal(
            ("project_save_requires_upgrade", "info"),
            (guard.GetProperty("id").GetString(), guard.GetProperty("severity").GetString())
        );
        Assert.Contains("saveAsNewVersion:true", guard.GetProperty("message").GetString());
        Assert.Equal(
            JsonValueKind.Null,
            preview.GetProperty("effects").GetProperty("destinationProjectPath").ValueKind
        );
        Assert.Equal("2.4", preview.GetProperty("contractVersion").GetString());
    }

    [Fact]
    public async Task Save_WithoutOptIn_IsPortalsRefusalWithRemediationAndChangesNothing()
    {
        using var audit = new TempAuditDirectory();
        using var fixture = new LifecycleProtocolFixture("-legacy-modified", legacy: true);
        using var uiOpen = new FakeWorkerUiOpenProject(fixture.SourcePath);
        await using var harness = await McpProtocolTestHarness.StartProductionSurfaceAsync(
            McpAccessMode.Full,
            audit.Path,
            fixture.SourcePath
        );

        var document = CanonicalToolDocument.Read(
            await harness.Client.CallToolAsync("save_project", new Dictionary<string, object?>())
        );

        LifecycleTestCalls.Phase(document, "applied");
        Assert.False(document.GetProperty("success").GetBoolean());
        var failure = document.GetProperty("result").GetProperty("failure");
        Assert.Equal(
            WorkerFailureCategories.WorkerOperationFailed,
            failure.GetProperty("category").GetString()
        );
        Assert.Contains("minimum required version", failure.GetProperty("message").GetString());
        Assert.Contains("saveAsNewVersion:true", failure.GetProperty("message").GetString());
        // The worker's typed Siemens exception travels with the failure, as for the item-based write tools.
        var engineeringError = failure.GetProperty("engineeringError");
        Assert.Equal(
            "Siemens.Engineering.EngineeringProjectVersionException",
            engineeringError.GetProperty("type").GetString()
        );
        Assert.Contains(
            "minimum required version",
            engineeringError.GetProperty("message").GetString()
        );
        Assert.True(File.Exists(fixture.SourcePath));
        Assert.True(harness.WorkerClient.BindingSnapshot.IsVerified);
        Assert.EndsWith(
            ".ap21",
            harness.WorkerClient.BindingSnapshot.ProjectPath,
            StringComparison.OrdinalIgnoreCase
        );
    }

    [Fact]
    public async Task UpgradePreview_NamesTheUpgradedFileAndNeedsAcknowledgement()
    {
        using var audit = new TempAuditDirectory();
        using var fixture = new LifecycleProtocolFixture("-legacy-modified", legacy: true);
        using var uiOpen = new FakeWorkerUiOpenProject(fixture.SourcePath);
        await using var harness = await McpProtocolTestHarness.StartProductionSurfaceAsync(
            McpAccessMode.Full,
            audit.Path,
            fixture.SourcePath
        );

        var preview = CanonicalToolDocument.Read(
            await harness.Client.CallToolAsync(
                "save_project",
                new Dictionary<string, object?> { ["saveAsNewVersion"] = true, ["dryRun"] = true }
            )
        );

        var guard = Assert.Single(preview.GetProperty("guards").EnumerateArray());
        Assert.Equal(
            ("project_version_upgrade", "acknowledge"),
            (guard.GetProperty("id").GetString(), guard.GetProperty("severity").GetString())
        );
        var effects = preview.GetProperty("effects");
        Assert.Equal(
            Path.ChangeExtension(fixture.SourcePath, ".ap21_1"),
            effects.GetProperty("destinationProjectPath").GetString(),
            ignoreCase: true
        );
        Assert.True(effects.GetProperty("rebindsToDestination").GetBoolean());
        Assert.True(File.Exists(fixture.SourcePath));
    }

    [Fact]
    public async Task Upgrade_Full_MovesTheProjectAndTheBindingFollows()
    {
        using var audit = new TempAuditDirectory();
        using var fixture = new LifecycleProtocolFixture("-legacy-modified", legacy: true);
        using var uiOpen = new FakeWorkerUiOpenProject(fixture.SourcePath);
        await using var harness = await McpProtocolTestHarness.StartProductionSurfaceAsync(
            McpAccessMode.Full,
            audit.Path,
            fixture.SourcePath
        );
        var before = harness.WorkerClient.BindingSnapshot;

        var document = CanonicalToolDocument.Read(
            await harness.Client.CallToolAsync(
                "save_project",
                new Dictionary<string, object?> { ["saveAsNewVersion"] = true }
            )
        );

        LifecycleTestCalls.Succeeded(document);
        var upgraded = Path.ChangeExtension(fixture.SourcePath, ".ap21_1");
        Assert.Equal(
            upgraded,
            document
                .GetProperty("result")
                .GetProperty("value")
                .GetProperty("projectPath")
                .GetString(),
            ignoreCase: true
        );
        Assert.Equal(
            "succeeded",
            document.GetProperty("verification").GetProperty("status").GetString()
        );
        Assert.False(
            document
                .GetProperty("verification")
                .GetProperty("value")
                .GetProperty("isModified")
                .GetBoolean()
        );
        Assert.False(File.Exists(fixture.SourcePath));
        Assert.True(File.Exists(upgraded));
        var after = harness.WorkerClient.BindingSnapshot;
        Assert.True(after.IsVerified);
        Assert.Equal(upgraded, after.ProjectPath, ignoreCase: true);
        Assert.True(after.SessionGeneration > before.SessionGeneration);
    }

    [Fact]
    public async Task Upgrade_ReadWrite_ConfirmationNamesTheUpgrade()
    {
        using var audit = new TempAuditDirectory();
        using var fixture = new LifecycleProtocolFixture("-legacy-modified", legacy: true);
        using var uiOpen = new FakeWorkerUiOpenProject(fixture.SourcePath);
        string? message = null;
        var options = new McpClientOptions
        {
            Capabilities = new ClientCapabilities
            {
                Elicitation = new ElicitationCapability { Form = new FormElicitationCapability() },
            },
            Handlers = new McpClientHandlers
            {
                ElicitationHandler = (request, _) =>
                {
                    message = request!.Message;
                    return ValueTask.FromResult(
                        new ElicitResult
                        {
                            Action = "accept",
                            Content = new Dictionary<string, JsonElement>
                            {
                                ["confirm"] = JsonSerializer.SerializeToElement(true),
                            },
                        }
                    );
                },
            },
        };
        await using var harness = await McpProtocolTestHarness.StartProductionSurfaceAsync(
            McpAccessMode.ReadWrite,
            audit.Path,
            fixture.SourcePath,
            clientOptions: options
        );

        var document = CanonicalToolDocument.Read(
            await harness.Client.CallToolAsync(
                "save_project",
                new Dictionary<string, object?> { ["saveAsNewVersion"] = true }
            )
        );

        LifecycleTestCalls.Succeeded(document);
        Assert.Contains("TIA Portal V21.1 project", message);
        Assert.Contains("V21 can no longer open it", message);
        Assert.Contains(
            "project_version_upgrade",
            document
                .GetProperty("guards")
                .EnumerateArray()
                .Select(g => g.GetProperty("id").GetString())
        );
        Assert.True(File.Exists(Path.ChangeExtension(fixture.SourcePath, ".ap21_1")));
    }

    [Fact]
    public async Task CloseWithSave_IsRefusedWithRemediationAndTheProjectStaysOpen()
    {
        using var audit = new TempAuditDirectory();
        using var fixture = new LifecycleProtocolFixture("-legacy-modified", legacy: true);
        using var uiOpen = new FakeWorkerUiOpenProject(fixture.SourcePath);
        await using var harness = await McpProtocolTestHarness.StartProductionSurfaceAsync(
            McpAccessMode.Full,
            audit.Path,
            fixture.SourcePath
        );

        var document = CanonicalToolDocument.Read(
            await harness.Client.CallToolAsync("close_project", new Dictionary<string, object?>())
        );

        Assert.False(document.GetProperty("success").GetBoolean());
        var failure = document.GetProperty("result").GetProperty("failure");
        Assert.Equal(
            WorkerFailureCategories.WorkerOperationFailed,
            failure.GetProperty("category").GetString()
        );
        Assert.Contains(
            "close with saveBeforeClose:false",
            failure.GetProperty("message").GetString()
        );
        Assert.True(harness.WorkerClient.BindingSnapshot.IsVerified);
    }

    [Fact]
    public async Task Archive_OfALegacyProject_IsNamedWithTheExtensionPortalWrites()
    {
        using var audit = new TempAuditDirectory();
        using var fixture = new LifecycleProtocolFixture("-legacy", legacy: true);
        using var uiOpen = new FakeWorkerUiOpenProject(fixture.SourcePath);
        await using var harness = await McpProtocolTestHarness.StartProductionSurfaceAsync(
            McpAccessMode.Full,
            audit.Path,
            fixture.SourcePath
        );
        var arguments = fixture.Arguments("archive_project");

        arguments["dryRun"] = true;
        var preview = CanonicalToolDocument.Read(
            await harness.Client.CallToolAsync("archive_project", arguments)
        );
        arguments["dryRun"] = false;
        var applied = CanonicalToolDocument.Read(
            await harness.Client.CallToolAsync("archive_project", arguments)
        );

        Assert.Equal(
            Path.Combine(fixture.ArchiveDirectory, "Fixture.zap21"),
            preview.GetProperty("effects").GetProperty("archivePath").GetString(),
            ignoreCase: true
        );
        LifecycleTestCalls.Succeeded(applied);
        Assert.True(File.Exists(Path.Combine(fixture.ArchiveDirectory, "Fixture.zap21")));
    }

    [Fact]
    public async Task SaveAsPreview_NotesThatTheCopyIsV211()
    {
        using var audit = new TempAuditDirectory();
        using var fixture = new LifecycleProtocolFixture("-legacy", legacy: true);
        using var uiOpen = new FakeWorkerUiOpenProject(fixture.SourcePath);
        await using var harness = await McpProtocolTestHarness.StartProductionSurfaceAsync(
            McpAccessMode.Full,
            audit.Path,
            fixture.SourcePath
        );
        var arguments = fixture.Arguments("save_project_as");
        arguments["dryRun"] = true;

        var preview = CanonicalToolDocument.Read(
            await harness.Client.CallToolAsync("save_project_as", arguments)
        );

        var guard = Assert.Single(preview.GetProperty("guards").EnumerateArray());
        Assert.Equal(
            ("save_as_creates_v21_1_copy", "info"),
            (guard.GetProperty("id").GetString(), guard.GetProperty("severity").GetString())
        );
    }

    [Fact]
    public async Task OptInOnACurrentProject_IsAPlainSaveWithoutGuardsOrMove()
    {
        using var audit = new TempAuditDirectory();
        using var fixture = new LifecycleProtocolFixture("-modified");
        using var uiOpen = new FakeWorkerUiOpenProject(fixture.SourcePath);
        await using var harness = await McpProtocolTestHarness.StartProductionSurfaceAsync(
            McpAccessMode.Full,
            audit.Path,
            fixture.SourcePath
        );
        var arguments = new Dictionary<string, object?>
        {
            ["saveAsNewVersion"] = true,
            ["dryRun"] = true,
        };

        var preview = CanonicalToolDocument.Read(
            await harness.Client.CallToolAsync("save_project", arguments)
        );
        arguments["dryRun"] = false;
        var applied = CanonicalToolDocument.Read(
            await harness.Client.CallToolAsync("save_project", arguments)
        );

        Assert.Empty(preview.GetProperty("guards").EnumerateArray());
        Assert.Equal(
            JsonValueKind.Null,
            preview.GetProperty("effects").GetProperty("destinationProjectPath").ValueKind
        );
        LifecycleTestCalls.Succeeded(applied);
        Assert.Equal(
            fixture.SourcePath,
            harness.WorkerClient.BindingSnapshot.ProjectPath,
            ignoreCase: true
        );
    }
}

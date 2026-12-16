using System.Text.Json;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using TiaMcpServer.Contracts.Safety;
using TiaMcpServer.Contracts.Worker;
using TiaMcpServer.Tests.TestSupport;
using Xunit;

namespace TiaMcpServer.Tests.Tools;

/// <summary>
/// Pre-V21 projects open only through open_project with upgrade:true (ADR-0035). The FakeWorker models TIA Portal
/// V21.1's OpenWithUpgrade as the pre-V21 upgrade probe observed it: a new sibling of the source folder named after
/// it with _V21_1 (suffixed _1 when taken) plus a backup folder; the source project file is kept.
/// </summary>
[Collection("Mcp protocol serial")]
public sealed class PreV21ProjectUpgradeTests
{
    [Fact]
    public async Task Open_PreV21WithoutUpgrade_IsRefusedWithTheOptInAndOpensNothing()
    {
        using var audit = new TempAuditDirectory();
        using var fixture = new LifecycleProtocolFixture();
        using var requests = new FakeWorkerRequestLog(fixture.Root);
        var source = fixture.CreatePreV21Project();
        using var uiOpen = new FakeWorkerUiOpenProject(null);
        await using var harness = await McpProtocolTestHarness.StartProductionSurfaceAsync(
            McpAccessMode.Full,
            audit.Path
        );

        var result = await harness.Client.CallToolAsync(
            "open_project",
            new Dictionary<string, object?> { ["projectPath"] = source }
        );

        LifecycleTestCalls.Rejected(result, WorkerFailureCategories.ValidationError);
        Assert.Contains(
            "upgrade:true",
            CanonicalToolDocument
                .Read(result)
                .GetProperty("error")
                .GetProperty("message")
                .GetString()
        );
        Assert.DoesNotContain("open_project", requests.Methods());
        Assert.False(Directory.Exists(Path.Combine(fixture.Root, "Old Line_V21_1")));
    }

    [Fact]
    public async Task Open_CurrentProjectWithUpgrade_IsRefused()
    {
        using var audit = new TempAuditDirectory();
        using var fixture = new LifecycleProtocolFixture();
        using var requests = new FakeWorkerRequestLog(fixture.Root);
        using var uiOpen = new FakeWorkerUiOpenProject(null);
        await using var harness = await McpProtocolTestHarness.StartProductionSurfaceAsync(
            McpAccessMode.Full,
            audit.Path
        );

        var result = await harness.Client.CallToolAsync(
            "open_project",
            new Dictionary<string, object?>
            {
                ["projectPath"] = fixture.DestinationPath,
                ["upgrade"] = true,
            }
        );

        LifecycleTestCalls.Rejected(result, WorkerFailureCategories.ValidationError);
        Assert.DoesNotContain("open_project", requests.Methods());
    }

    [Fact]
    public async Task UpgradePreview_PredictsTheCopyAndWritesNothing()
    {
        using var audit = new TempAuditDirectory();
        using var fixture = new LifecycleProtocolFixture();
        var source = fixture.CreatePreV21Project();
        using var uiOpen = new FakeWorkerUiOpenProject(null);
        await using var harness = await McpProtocolTestHarness.StartProductionSurfaceAsync(
            McpAccessMode.Full,
            audit.Path
        );

        var preview = CanonicalToolDocument.Read(
            await harness.Client.CallToolAsync(
                "open_project",
                new Dictionary<string, object?>
                {
                    ["projectPath"] = source,
                    ["upgrade"] = true,
                    ["dryRun"] = true,
                }
            )
        );

        LifecycleTestCalls.Phase(preview, "preview");
        LifecycleTestCalls.Succeeded(preview);
        Assert.Equal("2.4", preview.GetProperty("contractVersion").GetString());
        var guard = Assert.Single(preview.GetProperty("guards").EnumerateArray());
        Assert.Equal(
            ("project_upgrade_creates_copy", "info"),
            (guard.GetProperty("id").GetString(), guard.GetProperty("severity").GetString())
        );
        Assert.Contains("60 minutes", guard.GetProperty("message").GetString());
        var effects = preview.GetProperty("effects");
        var folder = Path.Combine(fixture.Root, "Old Line_V21_1");
        Assert.Equal(
            Path.Combine(folder, "Old Line_V21_1.ap21_1"),
            effects.GetProperty("destinationProjectPath").GetString(),
            ignoreCase: true
        );
        Assert.Equal(
            folder,
            effects.GetProperty("destinationDirectory").GetString(),
            ignoreCase: true
        );
        Assert.False(effects.GetProperty("targetExists").GetBoolean());
        Assert.True(effects.GetProperty("rebindsToDestination").GetBoolean());
        Assert.False(Directory.Exists(folder));
        Assert.False(harness.WorkerClient.BindingSnapshot.IsVerified);
    }

    [Fact]
    public async Task UpgradePreview_ExistingFolder_SaysPortalPicksASuffixedFolder()
    {
        using var audit = new TempAuditDirectory();
        using var fixture = new LifecycleProtocolFixture();
        var source = fixture.CreatePreV21Project();
        var occupied = Directory
            .CreateDirectory(Path.Combine(fixture.Root, "Old Line_V21_1"))
            .FullName;
        using var uiOpen = new FakeWorkerUiOpenProject(null);
        await using var harness = await McpProtocolTestHarness.StartProductionSurfaceAsync(
            McpAccessMode.Full,
            audit.Path
        );

        var preview = CanonicalToolDocument.Read(
            await harness.Client.CallToolAsync(
                "open_project",
                new Dictionary<string, object?>
                {
                    ["projectPath"] = source,
                    ["upgrade"] = true,
                    ["dryRun"] = true,
                }
            )
        );

        LifecycleTestCalls.Phase(preview, "preview");
        Assert.Equal(
            new[]
            {
                ("project_upgrade_creates_copy", "info"),
                ("project_upgrade_destination_exists", "info"),
            },
            preview
                .GetProperty("guards")
                .EnumerateArray()
                .Select(guard =>
                    (guard.GetProperty("id").GetString(), guard.GetProperty("severity").GetString())
                )
                .ToArray()
        );
        var effects = preview.GetProperty("effects");
        Assert.Equal(JsonValueKind.Null, effects.GetProperty("destinationProjectPath").ValueKind);
        Assert.Equal(
            occupied,
            effects.GetProperty("destinationDirectory").GetString(),
            ignoreCase: true
        );
        Assert.True(effects.GetProperty("targetExists").GetBoolean());
    }

    [Fact]
    public async Task Upgrade_BindsTheCopyAndKeepsTheSource()
    {
        using var audit = new TempAuditDirectory();
        using var fixture = new LifecycleProtocolFixture();
        var source = fixture.CreatePreV21Project();
        using var uiOpen = new FakeWorkerUiOpenProject(null);
        await using var harness = await McpProtocolTestHarness.StartProductionSurfaceAsync(
            McpAccessMode.Full,
            audit.Path
        );

        var result = await harness.Client.CallToolAsync(
            "open_project",
            new Dictionary<string, object?> { ["projectPath"] = source, ["upgrade"] = true }
        );

        var document = CanonicalToolDocument.Read(result);
        LifecycleTestCalls.Phase(document, "applied");
        LifecycleTestCalls.Succeeded(document);
        Assert.False(result.IsError == true);
        var copy = Path.Combine(fixture.Root, "Old Line_V21_1", "Old Line_V21_1.ap21_1");
        Assert.Equal(
            copy,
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
        Assert.True(harness.WorkerClient.BindingSnapshot.IsVerified);
        Assert.Equal(copy, harness.WorkerClient.BindingSnapshot.ProjectPath, ignoreCase: true);
        Assert.True(File.Exists(source));
        Assert.True(File.Exists(copy));
    }

    [Fact]
    public async Task Upgrade_WithExistingFolder_BindsTheSuffixedCopyAndLeavesTheFolderAlone()
    {
        using var audit = new TempAuditDirectory();
        using var fixture = new LifecycleProtocolFixture();
        var source = fixture.CreatePreV21Project();
        var marker = Path.Combine(
            Directory.CreateDirectory(Path.Combine(fixture.Root, "Old Line_V21_1")).FullName,
            "marker.txt"
        );
        File.WriteAllText(marker, "unrelated");
        using var uiOpen = new FakeWorkerUiOpenProject(null);
        await using var harness = await McpProtocolTestHarness.StartProductionSurfaceAsync(
            McpAccessMode.Full,
            audit.Path
        );

        var document = CanonicalToolDocument.Read(
            await harness.Client.CallToolAsync(
                "open_project",
                new Dictionary<string, object?> { ["projectPath"] = source, ["upgrade"] = true }
            )
        );

        LifecycleTestCalls.Succeeded(document);
        var copy = Path.Combine(fixture.Root, "Old Line_V21_1_1", "Old Line_V21_1_1.ap21_1");
        Assert.Equal(copy, harness.WorkerClient.BindingSnapshot.ProjectPath, ignoreCase: true);
        Assert.Equal("unrelated", File.ReadAllText(marker));
    }

    [Fact]
    public async Task Upgrade_CopyOutsideASuffixedSiblingFolder_IsNotBound()
    {
        using var audit = new TempAuditDirectory();
        using var fixture = new LifecycleProtocolFixture("-upgrade-elsewhere");
        var source = fixture.CreatePreV21Project();
        using var uiOpen = new FakeWorkerUiOpenProject(null);
        await using var harness = await McpProtocolTestHarness.StartProductionSurfaceAsync(
            McpAccessMode.Full,
            audit.Path
        );

        var result = await harness.Client.CallToolAsync(
            "open_project",
            new Dictionary<string, object?> { ["projectPath"] = source, ["upgrade"] = true }
        );

        var document = CanonicalToolDocument.Read(result);
        LifecycleTestCalls.Phase(document, "applied");
        Assert.False(document.GetProperty("success").GetBoolean());
        Assert.Equal(
            WorkerFailureCategories.ProtocolError,
            document
                .GetProperty("result")
                .GetProperty("failure")
                .GetProperty("category")
                .GetString()
        );
        Assert.False(
            harness.WorkerClient.BindingSnapshot.IsVerified
                && harness.WorkerClient.BindingSnapshot.ProjectPath?.Contains(
                    "Elsewhere",
                    StringComparison.OrdinalIgnoreCase
                ) == true
        );
    }

    [Fact]
    public async Task ReadWrite_UpgradeConfirmation_NamesTheUpgradeAndTheCopy()
    {
        using var audit = new TempAuditDirectory();
        using var fixture = new LifecycleProtocolFixture();
        var source = fixture.CreatePreV21Project();
        var messages = new List<string>();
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
                    messages.Add(request!.Message);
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
        using var uiOpen = new FakeWorkerUiOpenProject(null);
        await using var harness = await McpProtocolTestHarness.StartProductionSurfaceAsync(
            McpAccessMode.ReadWrite,
            audit.Path,
            clientOptions: options
        );

        var document = CanonicalToolDocument.Read(
            await harness.Client.CallToolAsync(
                "open_project",
                new Dictionary<string, object?> { ["projectPath"] = source, ["upgrade"] = true }
            )
        );

        LifecycleTestCalls.Succeeded(document);
        var message = Assert.Single(messages);
        Assert.Contains("upgrade a copy of pre-V21 project", message);
        Assert.Contains("Old Line_V21_1.ap21_1", message);
    }
}

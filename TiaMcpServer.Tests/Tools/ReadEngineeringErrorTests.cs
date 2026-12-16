using System.Text.Json;
using TiaMcpServer.Contracts.Project;
using TiaMcpServer.Contracts.Worker;
using TiaMcpServer.Hmi;
using TiaMcpServer.Json;
using TiaMcpServer.Library;
using TiaMcpServer.Network;
using TiaMcpServer.OperationBatches;
using TiaMcpServer.Plc;
using TiaMcpServer.Tools;
using TiaMcpServer.Vci;
using TiaMcpServer.Worker;
using Xunit;

namespace TiaMcpServer.Tests.Tools;

/// <summary>
/// Read tools carry the worker's typed Siemens exception as the conditional engineeringError, as the write
/// tools and lifecycle do; portal_lost has none, and budgets drop whole values before shortening messages.
/// </summary>
public sealed class ReadEngineeringErrorTests
{
    private static readonly EngineeringErrorInfo Error = new()
    {
        Type = "Siemens.Engineering.EngineeringTargetInvocationException",
        Message =
            "The type 'UserTextRangeListData' is not available with openness for the Engineering version V21.1.",
    };

    private static WorkerCallResult Failed(
        EngineeringErrorInfo? error,
        string category = WorkerFailureCategories.WorkerOperationFailed
    ) =>
        new(false, string.Empty, "Localized native failure.", category, Array.Empty<string>())
        {
            EngineeringError = error,
        };

    public static TheoryData<string> Domains =>
        new() { "hmi_read", "library_read", "network_read", "plc_read", "vci_read" };

    private static StructuredOperationItem Project(string tool, WorkerCallResult result) =>
        tool switch
        {
            "hmi_read" => HmiPayloadContract.Project(
                new HmiOperationRequest { OperationId = "a", Operation = "list_tag_tables" },
                result,
                _ => { }
            ),
            "library_read" => LibraryPayloadContract.Project(
                new LibraryReadItem { OperationId = "a", Operation = "inspect_library" },
                result,
                _ => { }
            ),
            "network_read" => NetworkPayloadContract.Project(
                new NetworkOperationRequest { OperationId = "a", Operation = "list_devices" },
                result,
                _ => { }
            ),
            "plc_read" => PlcPayloadContract.Project(
                new PlcOperationRequest { OperationId = "a", Operation = "list_blocks" },
                result
            ),
            "vci_read" => VciPayloadContract.Project(
                new VciOperationRequest { OperationId = "a", Operation = "list_mappings" },
                result,
                _ => { }
            ),
            _ => throw new ArgumentOutOfRangeException(nameof(tool)),
        };

    [Theory]
    [MemberData(nameof(Domains))]
    public void BatchRead_FailedItemCarriesTheTypedSiemensException(string tool)
    {
        var item = Project(tool, Failed(Error));

        Assert.Equal(OperationBatchStatus.Failed, item.Status);
        Assert.Same(Error, item.Failure!.EngineeringError);
        Assert.Contains("\"engineeringError\"", CanonicalJson.Serialize(item));
    }

    [Theory]
    [MemberData(nameof(Domains))]
    public void BatchRead_PortalLossOrPlainFailureHasNoEngineeringError(string tool)
    {
        var item = Project(tool, Failed(null, WorkerFailureCategories.PortalLost));

        Assert.Null(item.Failure!.EngineeringError);
        Assert.DoesNotContain("engineeringError", CanonicalJson.Serialize(item));
    }

    [Fact]
    public void SingleResultRead_FailureCarriesTheTypedSiemensException()
    {
        Assert.Same(Error, StandalonePayloadContract.Failure(Failed(Error)).EngineeringError);
        Assert.Null(
            StandalonePayloadContract
                .Failure(Failed(null, WorkerFailureCategories.PortalLost))
                .EngineeringError
        );
    }

    [Fact]
    public void BatchBudget_DropsEngineeringErrorBeforeShorteningTheMessage()
    {
        var large = new EngineeringErrorInfo
        {
            Type = Error.Type,
            Message = new string('e', 4_000),
        };
        var item = StructuredOperationItem.Failed(
            new VciOperationRequest { OperationId = "a", Operation = "list_mappings" },
            WorkerFailureCategories.WorkerOperationFailed,
            "Localized native failure.",
            Array.Empty<string>(),
            engineeringError: large
        );
        var batch = StructuredOperationBatch.FromItems(new[] { item });
        static object Compose(StructuredOperationBatch value) =>
            new OperationBatchReadResponse(
                "vci_read",
                "1.1",
                false,
                null,
                Array.Empty<string>(),
                value
            );
        var withoutError = CanonicalJson
            .Serialize(
                Compose(
                    StructuredOperationBatch.FromItems(
                        new[]
                        {
                            item with
                            {
                                Failure = item.Failure! with { EngineeringError = null },
                            },
                        }
                    )
                )
            )
            .Length;

        var bounded = StructuredOperationBatchPayloadBudget.Apply(
            batch,
            Compose,
            "vci_read",
            _ => "Retry.",
            maxDocumentChars: withoutError + 600
        );

        var failure = Assert.Single(bounded.Operations).Failure!;
        Assert.Null(failure.EngineeringError);
        Assert.Equal("Localized native failure.", failure.Message);
        Assert.Equal(WorkerFailureCategories.WorkerOperationFailed, failure.Category);
        Assert.Contains("a", bounded.Truncation!.AffectedOperationIds);
    }

    [Fact]
    public void SingleResultBudget_DropsEngineeringErrorBeforeShorteningTheMessage()
    {
        var large = new EngineeringErrorInfo
        {
            Type = Error.Type,
            Message = new string('e', StructuredOperationBatchPayloadBudget.MaxDocumentChars),
        };
        var outcome = new StandaloneToolOutcome<ProjectStatusInfo>(
            OperationBatchStatus.Failed,
            null,
            new StructuredOperationFailure(
                WorkerFailureCategories.WorkerOperationFailed,
                "Localized native failure.",
                EngineeringError: large
            ),
            null
        );

        var result = StructuredStandaloneResult.Create(
            "get_project_status",
            outcome,
            Array.Empty<string>()
        );

        var text = CanonicalToolDocumentText(result);
        Assert.True(text.Length <= StructuredOperationBatchPayloadBudget.MaxDocumentChars);
        using var document = JsonDocument.Parse(text);
        var failure = document.RootElement.GetProperty("result").GetProperty("failure");
        Assert.False(failure.TryGetProperty("engineeringError", out _));
        Assert.Equal("Localized native failure.", failure.GetProperty("message").GetString());
        Assert.Contains(
            document.RootElement.GetProperty("warnings").EnumerateArray(),
            warning =>
                warning
                    .GetString()!
                    .Contains("engineeringError details were omitted", StringComparison.Ordinal)
        );
    }

    private static string CanonicalToolDocumentText(
        ModelContextProtocol.Protocol.CallToolResult result
    ) =>
        Assert
            .IsType<ModelContextProtocol.Protocol.TextContentBlock>(Assert.Single(result.Content))
            .Text;
}

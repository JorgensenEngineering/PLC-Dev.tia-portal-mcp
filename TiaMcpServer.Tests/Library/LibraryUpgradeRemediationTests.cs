using TiaMcpServer.Contracts.Worker;
using TiaMcpServer.Library;
using TiaMcpServer.Worker;
using Xunit;

namespace TiaMcpServer.Tests.Library;

/// <summary>Portal V21.1's refusal to save a changed V21 library gains the way out; the Siemens type decides.</summary>
public sealed class LibraryUpgradeRemediationTests
{
    private static WorkerCallResult Refusal(string type) =>
        new(
            false,
            string.Empty,
            "Localized refusal.",
            WorkerFailureCategories.EngineeringRejected,
            []
        )
        {
            EngineeringError = new EngineeringErrorInfo
            {
                Type = type,
                Message = "Localized refusal.",
            },
        };

    [Theory]
    [InlineData(
        "save_global",
        "Siemens.Engineering.EngineeringProjectVersionException",
        "call save_global with saveAsNewVersion:true to upgrade it"
    )]
    [InlineData(
        "close_global",
        "EngineeringProjectVersionException",
        "call save_global with saveAsNewVersion:true first"
    )]
    public void VersionRefusal_AddsTheRemediation(string operation, string type, string expected)
    {
        var message = LibraryWritePayloadContract.WithUpgradeRemediation(
            new LibraryWriteItem { Operation = operation },
            Refusal(type),
            "Localized refusal."
        );
        Assert.StartsWith(
            "Localized refusal. TIA Portal V21.1 saves changes to a V21 library only in the V21.1 format: ",
            message
        );
        Assert.Contains(expected, message);
    }

    [Theory]
    [InlineData("save_global", "Siemens.Engineering.EngineeringTargetInvocationException")]
    [InlineData("archive_global", "Siemens.Engineering.EngineeringProjectVersionException")]
    [InlineData("create_folder", "Siemens.Engineering.EngineeringProjectVersionException")]
    public void OtherRefusals_KeepTheirMessage(string operation, string type) =>
        Assert.Equal(
            "Localized refusal.",
            LibraryWritePayloadContract.WithUpgradeRemediation(
                new LibraryWriteItem { Operation = operation },
                Refusal(type),
                "Localized refusal."
            )
        );
}

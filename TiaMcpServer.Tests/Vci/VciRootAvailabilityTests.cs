using TiaMcpServer.Contracts.Vci;
using Xunit;

namespace TiaMcpServer.Tests.Vci;

/// <summary>Only a drive-letter root whose drive root does not exist is classified unavailable (Portal V21.1 crash evidence).</summary>
public sealed class VciRootAvailabilityTests
{
    [Theory]
    [InlineData(@"Z:\Projects\Ws", "Z:")]
    [InlineData(@"z:/Projects/Ws", "Z:")]
    [InlineData(@"C:\Missing\Ws", null)]
    [InlineData(@"\\server\share\Ws", null)]
    [InlineData(@"relative\Ws", null)]
    [InlineData(@"Z:", null)]
    [InlineData(null, null)]
    public void UnavailableDrive_ClassifiesOnlyMissingDriveLetterRoots(
        string? root,
        string? expected
    ) =>
        Assert.Equal(
            expected,
            VciRootAvailability.UnavailableDrive(root, drive => drive == @"C:\")
        );

    [Fact]
    public void Messages_NameTheDriveAndTheRemedy()
    {
        Assert.Contains("Connect Z: and retry", VciRootAvailability.Refusal(@"Z:\Ws", "Z:"));
        Assert.Contains("TIA Portal V21.1 terminates", VciRootAvailability.CountNotRead("Z:"));
    }
}

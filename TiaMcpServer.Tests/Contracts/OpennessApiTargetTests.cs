using TiaMcpServer.Contracts.Diagnostics;
using Xunit;

namespace TiaMcpServer.Tests.Contracts;

public class OpennessApiTargetTests
{
    [Fact]
    public void TargetsTheV211Api()
    {
        Assert.Equal("V21.1", OpennessApiTarget.PortalVersion);
        Assert.Equal(new Version(21, 1, 0, 0), OpennessApiTarget.AssemblyVersion);
        Assert.Equal(
            OpennessApiTarget.AssemblyVersionText,
            OpennessApiTarget.AssemblyVersion.ToString()
        );
        Assert.EndsWith(
            OpennessApiTarget.PublicApiSuffix,
            OpennessApiTarget.DefaultPublicApiPath,
            StringComparison.Ordinal
        );
    }

    [Theory]
    [InlineData(21, 1, true)]
    [InlineData(21, 0, false)]
    [InlineData(22, 0, false)]
    public void IsTargetAssemblyVersion(int major, int minor, bool expected) =>
        Assert.Equal(
            expected,
            OpennessApiTarget.IsTargetAssemblyVersion(new Version(major, minor, 0, 0))
        );

    [Theory]
    [InlineData(
        @"C:\Program Files\Siemens\Automation\Portal V21.1\bin\Siemens.Automation.Portal.exe",
        true
    )]
    [InlineData(
        "C:/Program Files/Siemens/Automation/PORTAL V21.1/bin/Siemens.Automation.Portal.exe",
        true
    )]
    [InlineData(
        @"C:\Program Files\Siemens\Automation\Portal V21\bin\Siemens.Automation.Portal.exe",
        false
    )]
    [InlineData(@"D:\Portal V21.10\bin\Siemens.Automation.Portal.exe", false)]
    [InlineData(null, false)]
    public void IsTargetPortalExecutable(string? path, bool expected) =>
        Assert.Equal(expected, OpennessApiTarget.IsTargetPortalExecutable(path));
}

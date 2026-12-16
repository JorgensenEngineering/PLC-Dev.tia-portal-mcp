using TiaMcpServer.OpennessWorker.Openness.Infrastructure;
using Xunit;

namespace TiaMcpServer.Tests.Diagnostics;

public class AssemblyResolverTests
{
    [Fact]
    public void TiaPortalLocationRoot_AppendsV211Net48PublicApiSuffix()
    {
        var path = AssemblyResolver.ExpandTiaPortalLocation(
            @"C:\Program Files\Siemens\Automation\Portal V21.1"
        );

        Assert.Equal(
            @"C:\Program Files\Siemens\Automation\Portal V21.1\PublicAPI\V21.1\net48",
            path
        );
    }

    [Fact]
    public void CandidatePaths_PreserveEnvironmentRegistryDefaultPrecedence()
    {
        var paths = AssemblyResolver
            .CreateCandidatePaths(
                @"C:\openness\net48",
                @"C:\legacy\net48",
                @"C:\Portal V21.1",
                new[] { @"C:\api64\net48", @"C:\api32\net48" },
                new[] { @"C:\installed64", @"C:\installed32" },
                @"C:\default\net48"
            )
            .ToArray();

        Assert.Equal(
            new[]
            {
                @"C:\openness\net48",
                @"C:\legacy\net48",
                @"C:\Portal V21.1\PublicAPI\V21.1\net48",
                @"C:\api64\net48",
                @"C:\api32\net48",
                @"C:\installed64\PublicAPI\V21.1\net48",
                @"C:\installed32\PublicAPI\V21.1\net48",
                @"C:\default\net48",
            },
            paths
        );
    }

    [Fact]
    public void CandidatePaths_SkipBlankSources()
    {
        var paths = AssemblyResolver
            .CreateCandidatePaths(
                " ",
                null,
                "",
                new string?[] { null, " " },
                new string?[] { "" },
                @"C:\default\net48"
            )
            .ToArray();

        Assert.Equal(new[] { @"C:\default\net48" }, paths);
    }

    [Fact]
    public void FirstIncompleteCandidate_FallsThroughToNextCompleteCandidate()
    {
        var inspected = new List<string>();
        var candidates = AssemblyResolver.CreateCandidatePaths(
            @"C:\incomplete\net48",
            null,
            @"C:\Portal V21.1",
            new[] { @"C:\api64\net48" },
            Array.Empty<string?>(),
            @"C:\default\net48"
        );

        var selected = AssemblyResolver.SelectFirstCompleteCandidate(
            candidates,
            path => path.Contains("Portal V21.1", StringComparison.Ordinal),
            inspected.Add
        );

        Assert.Equal(@"C:\Portal V21.1\PublicAPI\V21.1\net48", selected);
        Assert.Equal(
            new[] { @"C:\incomplete\net48", @"C:\Portal V21.1\PublicAPI\V21.1\net48" },
            inspected
        );
    }

    [Fact]
    public void CandidateWithTargetVersion_IsUsable() =>
        Assert.Null(Describe(new Version(21, 1, 0, 0)));

    [Fact]
    public void V21CompatibilityApi_IsRejectedWithItsVersion() =>
        Assert.Equal(
            "Siemens.Engineering.Base is 21.0.0.0; 21.1.0.0 (TIA Portal V21.1) required",
            Describe(new Version(21, 0, 0, 0))
        );

    [Fact]
    public void UnreadableIdentity_IsRejected() =>
        Assert.Equal("Siemens.Engineering.Base identity unreadable", Describe(version: null));

    [Fact]
    public void MissingAssembly_IsRejectedBeforeTheVersionIsRead()
    {
        var problem = AssemblyResolver.DescribeCandidateProblem(
            @"C:\api",
            _ => true,
            path => !path.EndsWith("Siemens.Engineering.Step7.dll", StringComparison.Ordinal),
            _ => throw new InvalidOperationException("The version must not be read.")
        );

        Assert.Equal("missing Siemens.Engineering.Step7.dll", problem);
    }

    [Fact]
    public void MissingDirectory_IsRejected() =>
        Assert.Equal(
            "directory not found",
            AssemblyResolver.DescribeCandidateProblem(
                @"C:\api",
                _ => false,
                _ => true,
                _ => new Version(21, 1, 0, 0)
            )
        );

    private static string? Describe(Version? version) =>
        AssemblyResolver.DescribeCandidateProblem(@"C:\api", _ => true, _ => true, _ => version);
}

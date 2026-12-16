using System.Runtime.Versioning;
using Microsoft.Win32;
using TiaMcpServer.Contracts.Diagnostics;
using TiaMcpServer.Contracts.Paths;
using TiaMcpServer.Contracts.Safety;
using TiaMcpServer.Diagnostics;
using TiaMcpServer.Diagnostics.Checks;
using TiaMcpServer.OpennessWorker.Openness.Infrastructure;
using TiaMcpServer.Tests.TestSupport;
using TiaMcpServer.Worker;
using Xunit;

namespace TiaMcpServer.Tests.Diagnostics;

/// <summary>
/// F-0008: the host and worker find every installed TIA Portal V21.x that lists the build's API in the Openness
/// registry, newest first, and the selected installation names the current minor. V21.2 is simulated.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class V21xInstallationLookupTests
{
    private const string V211Root = @"C:\Program Files\Siemens\Automation\Portal V21.1";
    private const string V212Root = @"D:\Siemens\Portal V21.2";
    private static readonly string V211Api = WindowsPath.Combine(
        V211Root,
        OpennessApiTarget.PublicApiSuffix
    );

    // A later V21.x serves the V21.1 API from its own PublicAPI\V21.1 folder, as V21.1 serves V21's.
    private static readonly string V212Api = WindowsPath.Combine(
        V212Root,
        OpennessApiTarget.PublicApiSuffix
    );

    private static (
        FakeRegistryService Registry,
        FakeFileSystemService FileSystem
    ) TwoInstallations(bool completeV212 = true)
    {
        var registry = new FakeRegistryService();
        foreach (var (key, api) in new[] { ("21.1", V211Api), ("21.2", V212Api) })
        {
            registry.SetStringValue(
                RegistryHive.LocalMachine,
                RegistryView.Registry64,
                OpennessApiTarget.ApiRegistrySubKey(key),
                OpennessApiTarget.OpennessRegistryValue,
                WindowsPath.Combine(api, OpennessApiTarget.BaseAssemblyFileName)
            );
        }

        var fileSystem = new FakeFileSystemService();
        foreach (var directory in new[] { V211Root, V211Api, V212Root, V212Api })
            fileSystem.AddDirectory(directory);
        foreach (var assembly in TiaPortalInstallationLocator.RequiredAssemblies)
        {
            fileSystem.AddFile(WindowsPath.Combine(V211Api, assembly));
            if (completeV212 || assembly == OpennessApiTarget.BaseAssemblyFileName)
                fileSystem.AddFile(WindowsPath.Combine(V212Api, assembly));
        }

        return (registry, fileSystem);
    }

    [WindowsFact("registry")]
    public void NewestInstallationServingTheApiIsSelected()
    {
        var (registry, fileSystem) = TwoInstallations();

        var result = TiaPortalInstallationLocator.Locate(
            new FakeEnvironmentVariableService(),
            registry,
            fileSystem
        );

        Assert.Equal(V212Api, result.SelectedOpennessPath);
        Assert.Equal("registry-openness:Registry64", result.OpennessSource);
        Assert.Equal(2, result.SelectedPortalMinor);
        Assert.Equal(V212Root, result.SelectedOpennessInstallationPath);
    }

    [WindowsFact("registry")]
    public void IncompleteNewerInstallationFallsBackToTheNextOne()
    {
        var (registry, fileSystem) = TwoInstallations(completeV212: false);

        var result = TiaPortalInstallationLocator.Locate(
            new FakeEnvironmentVariableService(),
            registry,
            fileSystem
        );

        Assert.Equal(V211Api, result.SelectedOpennessPath);
        Assert.Equal(1, result.SelectedPortalMinor);
    }

    [WindowsFact("registry")]
    public void ExplicitFolderOverridesAndKeepsItsInstallationMinor()
    {
        var (registry, fileSystem) = TwoInstallations();
        var env = new FakeEnvironmentVariableService();
        env.Set(OpennessApiTarget.OpennessDirEnvironmentVariable, V211Api);

        var result = TiaPortalInstallationLocator.Locate(env, registry, fileSystem);

        Assert.Equal(V211Api, result.SelectedOpennessPath);
        Assert.Equal(
            $"env:{OpennessApiTarget.OpennessDirEnvironmentVariable}",
            result.OpennessSource
        );
        Assert.Equal(1, result.SelectedPortalMinor);
    }

    [WindowsFact("registry")]
    public void DoctorNamesTheSelectedPortalVersion()
    {
        var (registry, fileSystem) = TwoInstallations();

        var result = new TiaPortalInstallationCheck(
            new FakeEnvironmentVariableService(),
            registry,
            fileSystem
        ).Run();

        Assert.Contains("TIA Portal V21.2 detected", result.Message);
    }

    [Fact]
    public void WorkerMinorOfTheSelectedFolderComesFromItsRegistryEntry()
    {
        var entries = new[] { ("21.2", V212Api), ("21.1", V211Api) };

        Assert.Equal(2, AssemblyResolver.MinorOf(V212Api + @"\", entries));
        Assert.Equal(1, AssemblyResolver.MinorOf(V211Api, entries));
        Assert.Equal(OpennessApiTarget.TargetMinor, AssemblyResolver.MinorOf(@"E:\api", entries));
    }

    [Fact]
    public void RunningPortalOfTheSelectedInstallationIsTheTarget()
    {
        var processes = new FakeProcessEnumerationService();
        processes.Processes.Add(new("Siemens.Automation.Portal", 7));
        processes.ExecutablePaths[7] = V212Root + @"\Bin\Siemens.Automation.Portal.exe";

        var result = new TiaPortalProcessCheck(
            processes,
            new FakeApplicationInfoService { IsWindows = true },
            McpAccessMode.ReadOnly,
            hasConfiguredProjectBinding: false,
            installationRoot: V212Root
        ).Run();

        Assert.Equal(DiagnosticStatus.Passed, result.Status);
    }
}

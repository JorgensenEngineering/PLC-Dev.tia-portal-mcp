using System.Runtime.Versioning;
using TiaMcpServer.Contracts.Diagnostics;
using TiaMcpServer.Contracts.Paths;
using TiaMcpServer.Diagnostics;
using TiaMcpServer.Diagnostics.Checks;
using TiaMcpServer.Tests.TestSupport;
using TiaMcpServer.Worker;
using Xunit;

namespace TiaMcpServer.Tests.Diagnostics;

[SupportedOSPlatform("windows")]
public class TiaPortalInstallationCheckTests
{
    [Fact]
    public void FoundViaEnvVar_ReturnsPassed()
    {
        var env = new FakeEnvironmentVariableService();
        env.Set("TiaPortalOpennessDir", @"C:\TIA\PublicAPI\V21\net48");
        var registry = new FakeRegistryService();
        var fileSystem = new FakeFileSystemService();
        fileSystem.AddDirectory(@"C:\TIA\PublicAPI\V21\net48");
        foreach (var asm in TiaPortalInstallationLocator.RequiredAssemblies)
            fileSystem.AddFile(WindowsPath.Combine(@"C:\TIA\PublicAPI\V21\net48", asm));

        var check = new TiaPortalInstallationCheck(env, registry, fileSystem);
        var result = check.Run();

        Assert.Equal(DiagnosticStatus.Passed, result.Status);
        Assert.Contains("env:TiaPortalOpennessDir", result.Message);
    }

    [Fact]
    public void ExistingApiDirectoryWithoutAssemblies_ReturnsPassed()
    {
        var env = new FakeEnvironmentVariableService();
        env.Set("TiaPortalOpennessDir", @"C:\TIA\PublicAPI\V21\net48");
        var registry = new FakeRegistryService();
        var fileSystem = new FakeFileSystemService();
        fileSystem.AddDirectory(@"C:\TIA\PublicAPI\V21\net48");

        var check = new TiaPortalInstallationCheck(env, registry, fileSystem);
        var result = check.Run();

        Assert.Equal(DiagnosticStatus.Passed, result.Status);
        Assert.Contains("env:TiaPortalOpennessDir", result.Message);
    }

    [Fact]
    public void TiaPortalLocationRootWithoutApiDirectory_ReturnsPassedWithRootEvidence()
    {
        const string root = @"C:\Program Files\Siemens\Automation\Portal V21";
        var env = new FakeEnvironmentVariableService();
        env.Set("TiaPortalLocation", root);
        var registry = new FakeRegistryService();
        var fileSystem = new FakeFileSystemService();
        fileSystem.AddDirectory(root);

        var result = new TiaPortalInstallationCheck(env, registry, fileSystem).Run();

        Assert.Equal(DiagnosticStatus.Passed, result.Status);
        Assert.Contains("env:TiaPortalLocation", result.Message);
        Assert.Equal(root, result.Evidence!["selectedInstallationPath"]);
        Assert.Equal(
            WindowsPath.Combine(root, OpennessApiTarget.PublicApiSuffix),
            result.Evidence["selectedPath"]
        );
    }

    [Fact]
    public void NotFound_ReturnsFailed()
    {
        var env = new FakeEnvironmentVariableService();
        var registry = new FakeRegistryService();
        var fileSystem = new FakeFileSystemService();
        // No directories or files added - nothing will be found

        var check = new TiaPortalInstallationCheck(env, registry, fileSystem);
        var result = check.Run();

        Assert.Equal(DiagnosticStatus.Failed, result.Status);
        Assert.Contains("not found", result.Message);
        Assert.NotNull(result.Remediation);
    }

    [WindowsFact("registry")]
    [SupportedOSPlatform("windows")]
    public void FoundViaRegistry_ReturnsPassed()
    {
        var env = new FakeEnvironmentVariableService();
        var registry = new FakeRegistryService();
        registry.SetStringValue(
            Microsoft.Win32.RegistryHive.LocalMachine,
            Microsoft.Win32.RegistryView.Registry64,
            OpennessApiTarget.InstalledSoftwareSubKey,
            OpennessApiTarget.InstalledSoftwareValue,
            @"C:\Program Files\Siemens\Automation\Portal V21"
        );
        var fileSystem = new FakeFileSystemService();
        fileSystem.AddDirectory(@"C:\Program Files\Siemens\Automation\Portal V21");
        var apiPath = WindowsPath.Combine(
            @"C:\Program Files\Siemens\Automation\Portal V21",
            OpennessApiTarget.PublicApiSuffix
        );
        fileSystem.AddDirectory(apiPath);
        foreach (var asm in TiaPortalInstallationLocator.RequiredAssemblies)
            fileSystem.AddFile(WindowsPath.Combine(apiPath, asm));

        var check = new TiaPortalInstallationCheck(env, registry, fileSystem);
        var result = check.Run();

        Assert.Equal(DiagnosticStatus.Passed, result.Status);
        Assert.Contains("registry:Registry64", result.Message);
    }

    [WindowsFact("registry")]
    public void RegistryRootWithoutApiDirectory_ReturnsPassedWithRootEvidence()
    {
        const string root = @"C:\Program Files\Siemens\Automation\Portal V21";
        var env = new FakeEnvironmentVariableService();
        var registry = new FakeRegistryService();
        registry.SetStringValue(
            Microsoft.Win32.RegistryHive.LocalMachine,
            Microsoft.Win32.RegistryView.Registry64,
            OpennessApiTarget.InstalledSoftwareSubKey,
            OpennessApiTarget.InstalledSoftwareValue,
            root
        );
        var fileSystem = new FakeFileSystemService();
        fileSystem.AddDirectory(root);

        var result = new TiaPortalInstallationCheck(env, registry, fileSystem).Run();

        Assert.Equal(DiagnosticStatus.Passed, result.Status);
        Assert.Contains("registry:Registry64", result.Message);
        Assert.Equal(root, result.Evidence!["selectedInstallationPath"]);
    }

    [Fact]
    public void EarlyLocationRootAndLaterCompleteRegistry_SelectsEarlyInstallation()
    {
        const string locationRoot = @"C:\TIA\Portal V21";
        const string registryRoot = @"D:\Siemens\Portal V21";
        var env = new FakeEnvironmentVariableService();
        env.Set("TiaPortalLocation", locationRoot);
        var registry = new FakeRegistryService();
        registry.SetStringValue(
            Microsoft.Win32.RegistryHive.LocalMachine,
            Microsoft.Win32.RegistryView.Registry64,
            OpennessApiTarget.InstalledSoftwareSubKey,
            OpennessApiTarget.InstalledSoftwareValue,
            registryRoot
        );
        var fileSystem = new FakeFileSystemService();
        fileSystem.AddDirectory(locationRoot);
        fileSystem.AddDirectory(registryRoot);
        var registryApi = WindowsPath.Combine(registryRoot, OpennessApiTarget.PublicApiSuffix);
        fileSystem.AddDirectory(registryApi);
        foreach (var assembly in TiaPortalInstallationLocator.RequiredAssemblies)
            fileSystem.AddFile(WindowsPath.Combine(registryApi, assembly));

        var result = new TiaPortalInstallationCheck(env, registry, fileSystem).Run();

        Assert.Equal(DiagnosticStatus.Passed, result.Status);
        Assert.Equal("env:TiaPortalLocation", result.Evidence!["selectedSource"]);
        Assert.Equal(locationRoot, result.Evidence["selectedInstallationPath"]);
    }

    [WindowsFact("registry")]
    public void EarlyRegistryRootAndLaterCompleteRegistry_SelectsEarlyInstallation()
    {
        const string registry64Root = @"C:\Siemens\Portal V21";
        const string registry32Root = @"D:\Siemens\Portal V21";
        var env = new FakeEnvironmentVariableService();
        var registry = new FakeRegistryService();
        const string registryKey = OpennessApiTarget.InstalledSoftwareSubKey;
        registry.SetStringValue(
            Microsoft.Win32.RegistryHive.LocalMachine,
            Microsoft.Win32.RegistryView.Registry64,
            registryKey,
            OpennessApiTarget.InstalledSoftwareValue,
            registry64Root
        );
        registry.SetStringValue(
            Microsoft.Win32.RegistryHive.LocalMachine,
            Microsoft.Win32.RegistryView.Registry32,
            registryKey,
            OpennessApiTarget.InstalledSoftwareValue,
            registry32Root
        );
        var fileSystem = new FakeFileSystemService();
        fileSystem.AddDirectory(registry64Root);
        fileSystem.AddDirectory(registry32Root);
        var registry32Api = WindowsPath.Combine(registry32Root, OpennessApiTarget.PublicApiSuffix);
        fileSystem.AddDirectory(registry32Api);
        foreach (var assembly in TiaPortalInstallationLocator.RequiredAssemblies)
            fileSystem.AddFile(WindowsPath.Combine(registry32Api, assembly));

        var result = new TiaPortalInstallationCheck(env, registry, fileSystem).Run();

        Assert.Equal(DiagnosticStatus.Passed, result.Status);
        Assert.Equal("registry:Registry64", result.Evidence!["selectedSource"]);
        Assert.Equal(registry64Root, result.Evidence["selectedInstallationPath"]);
    }

    [Fact]
    public void LegacyV21DirSet_ReturnsWarningNamingTheReplacement()
    {
        var env = new FakeEnvironmentVariableService();
        env.Set("TiaPortalV21Dir", @"C:\TIA\api");
        var fileSystem = new FakeFileSystemService();
        fileSystem.AddDirectory(@"C:\TIA\api");

        var result = new TiaPortalInstallationCheck(
            env,
            new FakeRegistryService(),
            fileSystem
        ).Run();

        Assert.Equal(DiagnosticStatus.Warning, result.Status);
        Assert.Contains("TiaPortalV21Dir is set but deprecated", result.Message);
        Assert.Contains("TiaPortalOpennessDir", result.Remediation);
    }

    [WindowsFact("registry")]
    public void OpennessRegistryValue_SelectsItsApiFolderAndPortalRoot()
    {
        const string root = @"D:\Siemens\Portal V21.1";
        var apiPath = WindowsPath.Combine(root, OpennessApiTarget.PublicApiSuffix);
        var registry = new FakeRegistryService();
        registry.SetStringValue(
            Microsoft.Win32.RegistryHive.LocalMachine,
            Microsoft.Win32.RegistryView.Registry64,
            OpennessApiTarget.OpennessRegistrySubKey,
            OpennessApiTarget.OpennessRegistryValue,
            WindowsPath.Combine(apiPath, OpennessApiTarget.BaseAssemblyFileName)
        );
        var fileSystem = new FakeFileSystemService();
        fileSystem.AddDirectory(root);
        fileSystem.AddDirectory(apiPath);
        foreach (var assembly in TiaPortalInstallationLocator.RequiredAssemblies)
            fileSystem.AddFile(WindowsPath.Combine(apiPath, assembly));

        var result = new TiaPortalInstallationCheck(
            new FakeEnvironmentVariableService(),
            registry,
            fileSystem
        ).Run();

        Assert.Equal(DiagnosticStatus.Passed, result.Status);
        Assert.Equal("registry-openness:Registry64", result.Evidence!["selectedSource"]);
        Assert.Equal(root, result.Evidence["selectedInstallationPath"]);
        Assert.Equal(apiPath, result.Evidence["selectedPath"]);
    }

    [Fact]
    public void IncludesCandidateEvidence()
    {
        var env = new FakeEnvironmentVariableService();
        var registry = new FakeRegistryService();
        var fileSystem = new FakeFileSystemService();

        var check = new TiaPortalInstallationCheck(env, registry, fileSystem);
        var result = check.Run();

        Assert.NotNull(result.Evidence);
        // Should have at least the default candidate
        Assert.True(result.Evidence!.Count > 0);
    }
}

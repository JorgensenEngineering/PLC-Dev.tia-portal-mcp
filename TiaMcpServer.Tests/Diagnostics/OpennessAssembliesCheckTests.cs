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
public class OpennessAssembliesCheckTests
{
    [Fact]
    public void AllAssembliesPresent_ReturnsPassed()
    {
        var env = new FakeEnvironmentVariableService();
        env.Set("TiaPortalOpennessDir", @"C:\TIA\api");
        var registry = new FakeRegistryService();
        var fileSystem = new FakeFileSystemService();
        fileSystem.AddDirectory(@"C:\TIA\api");
        foreach (var asm in TiaPortalInstallationLocator.RequiredAssemblies)
            fileSystem.AddFile(WindowsPath.Combine(@"C:\TIA\api", asm));

        var check = new OpennessAssembliesCheck(env, registry, fileSystem);
        var result = check.Run();

        Assert.Equal(DiagnosticStatus.Passed, result.Status);
        Assert.Contains("present", result.Message);
    }

    [Fact]
    public void ExistingApiDirectoryWithoutAllAssemblies_ReportsMissingAssemblies()
    {
        var env = new FakeEnvironmentVariableService();
        env.Set("TiaPortalOpennessDir", @"C:\TIA\api");
        var registry = new FakeRegistryService();
        var fileSystem = new FakeFileSystemService();
        fileSystem.AddDirectory(@"C:\TIA\api");
        // Only add one of the required assemblies.
        fileSystem.AddFile(
            WindowsPath.Combine(@"C:\TIA\api", TiaPortalInstallationLocator.RequiredAssemblies[0])
        );

        var check = new OpennessAssembliesCheck(env, registry, fileSystem);
        var result = check.Run();

        Assert.Equal(DiagnosticStatus.Failed, result.Status);
        Assert.Contains("Missing Openness assemblies", result.Message);
        Assert.Contains(TiaPortalInstallationLocator.RequiredAssemblies[1], result.Message);
        Assert.Equal(@"C:\TIA\api", result.Evidence!["selectedPath"]);
        Assert.NotNull(result.Remediation);
    }

    [Fact]
    public void TiaPortalLocationRootWithoutApiDirectory_ReportsMissingApiDirectory()
    {
        const string root = @"C:\Program Files\Siemens\Automation\Portal V21";
        var env = new FakeEnvironmentVariableService();
        env.Set("TiaPortalLocation", root);
        var registry = new FakeRegistryService();
        var fileSystem = new FakeFileSystemService();
        fileSystem.AddDirectory(root);

        var result = new OpennessAssembliesCheck(env, registry, fileSystem).Run();

        Assert.Equal(DiagnosticStatus.Failed, result.Status);
        Assert.Contains("Openness API directory", result.Message);
        Assert.Equal(root, result.Evidence!["selectedInstallationPath"]);
        Assert.Equal("false", result.Evidence["apiDirectoryPresent"]);
        Assert.Contains("Openness option", result.Remediation);
    }

    [WindowsFact("registry")]
    public void RegistryRootWithoutApiDirectory_ReportsMissingApiDirectory()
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

        var result = new OpennessAssembliesCheck(env, registry, fileSystem).Run();

        Assert.Equal(DiagnosticStatus.Failed, result.Status);
        Assert.Contains("Openness API directory", result.Message);
        Assert.Equal(root, result.Evidence!["selectedInstallationPath"]);
        Assert.Equal("registry:Registry64", result.Evidence["selectedSource"]);
    }

    [WindowsFact("registry")]
    public void EarlyLocationRootAndLaterCompleteRegistry_UsesCompleteRegistryApi()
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

        var result = new OpennessAssembliesCheck(env, registry, fileSystem).Run();

        Assert.Equal(DiagnosticStatus.Passed, result.Status);
        Assert.Equal("registry:Registry64", result.Evidence!["selectedSource"]);
        Assert.Equal(registryApi, result.Evidence["selectedPath"]);
    }

    [WindowsFact("registry")]
    public void EarlyRegistryRootAndLaterCompleteRegistry_UsesCompleteRegistryApi()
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

        var result = new OpennessAssembliesCheck(env, registry, fileSystem).Run();

        Assert.Equal(DiagnosticStatus.Passed, result.Status);
        Assert.Equal("registry:Registry32", result.Evidence!["selectedSource"]);
        Assert.Equal(registry32Api, result.Evidence["selectedPath"]);
    }

    [Fact]
    public void V21AssembliesInSelectedFolder_ReportVersionMismatch()
    {
        var env = new FakeEnvironmentVariableService();
        env.Set("TiaPortalOpennessDir", @"C:\TIA\api");
        var fileSystem = new FakeFileSystemService();
        fileSystem.AddDirectory(@"C:\TIA\api");
        foreach (var asm in TiaPortalInstallationLocator.RequiredAssemblies)
            fileSystem.AddFile(WindowsPath.Combine(@"C:\TIA\api", asm));
        fileSystem.SetAssemblyVersion(
            WindowsPath.Combine(@"C:\TIA\api", OpennessApiTarget.BaseAssemblyFileName),
            new Version(21, 0, 0, 0)
        );

        var result = new OpennessAssembliesCheck(env, new FakeRegistryService(), fileSystem).Run();

        Assert.Equal(DiagnosticStatus.Failed, result.Status);
        Assert.Contains("are version 21.0.0.0", result.Message);
        Assert.Contains("21.1.0.0", result.Message);
        Assert.Equal("21.0.0.0", result.Evidence!["baseAssemblyVersion"]);
    }

    [WindowsFact("registry")]
    public void LegacyV21FolderFallsThroughToTheTargetRegistryApi()
    {
        const string root = @"D:\Siemens\Portal V21.1";
        var apiPath = WindowsPath.Combine(root, OpennessApiTarget.PublicApiSuffix);
        var env = new FakeEnvironmentVariableService();
        env.Set("TiaPortalV21Dir", @"C:\V21\api");
        var registry = new FakeRegistryService();
        registry.SetStringValue(
            Microsoft.Win32.RegistryHive.LocalMachine,
            Microsoft.Win32.RegistryView.Registry64,
            OpennessApiTarget.OpennessRegistrySubKey,
            OpennessApiTarget.OpennessRegistryValue,
            WindowsPath.Combine(apiPath, OpennessApiTarget.BaseAssemblyFileName)
        );
        var fileSystem = new FakeFileSystemService();
        foreach (var directory in new[] { @"C:\V21\api", root, apiPath })
            fileSystem.AddDirectory(directory);
        foreach (var asm in TiaPortalInstallationLocator.RequiredAssemblies)
        {
            fileSystem.AddFile(WindowsPath.Combine(@"C:\V21\api", asm));
            fileSystem.AddFile(WindowsPath.Combine(apiPath, asm));
        }
        fileSystem.SetAssemblyVersion(
            WindowsPath.Combine(@"C:\V21\api", OpennessApiTarget.BaseAssemblyFileName),
            new Version(21, 0, 0, 0)
        );

        var result = new OpennessAssembliesCheck(env, registry, fileSystem).Run();

        Assert.Equal(DiagnosticStatus.Passed, result.Status);
        Assert.Equal("registry-openness:Registry64", result.Evidence!["selectedSource"]);
        Assert.Equal(apiPath, result.Evidence["selectedPath"]);
    }

    [Fact]
    public void NoInstallationFound_ReturnsFailed()
    {
        var env = new FakeEnvironmentVariableService();
        var registry = new FakeRegistryService();
        var fileSystem = new FakeFileSystemService();

        var check = new OpennessAssembliesCheck(env, registry, fileSystem);
        var result = check.Run();

        Assert.Equal(DiagnosticStatus.Failed, result.Status);
        Assert.Contains("No TIA Portal", result.Message);
    }
}

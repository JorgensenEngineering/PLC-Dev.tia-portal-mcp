using TiaMcpServer.Contracts.Paths;

namespace TiaMcpServer.Tests.TestSupport;

/// <summary>
/// Filesystem targets used only by the scripted lifecycle producer. Projects are current V21.1
/// (<c>.ap21_1</c>) files unless <paramref name="legacy"/> asks for V21 (<c>.ap21</c>) files, which the
/// FakeWorker treats as TIA Portal V21.1 does when the scenario also contains <c>-legacy</c>.
/// </summary>
internal sealed class LifecycleProtocolFixture : IDisposable
{
    public LifecycleProtocolFixture(string scenario = "", bool legacy = false)
    {
        var extension = legacy ? EngineeringFileExtensions.LegacyProject : EngineeringFileExtensions.Project;
        Root = Path.Combine(Path.GetTempPath(), "guarded-lifecycle" + scenario + "-" + Guid.NewGuid().ToString("N"));
        var source = Path.Combine(Root, "Source");
        var destination = Path.Combine(Root, "Destination");
        ArchiveDirectory = Path.Combine(Root, "Archives");
        Directory.CreateDirectory(source);
        Directory.CreateDirectory(destination);
        Directory.CreateDirectory(ArchiveDirectory);
        SourcePath = Path.Combine(source, "Fixture A" + extension);
        DestinationPath = Path.Combine(destination, "Fixture B" + extension);
        File.WriteAllText(SourcePath, "scripted fixture");
        File.WriteAllText(DestinationPath, "scripted fixture");
    }

    public string Root { get; }
    public string SourcePath { get; }
    public string DestinationPath { get; }
    public string ArchiveDirectory { get; }

    public Dictionary<string, object?> Arguments(string tool, bool reject = false) => tool switch
    {
        "open_project" => new() { ["projectPath"] = reject ? " " : DestinationPath },
        "create_project" => new() { ["projectDirectory"] = Root, ["projectName"] = reject ? " " : "Created" },
        "save_project" => new(),
        "save_project_as" => new() { ["targetDirectory"] = Root, ["targetName"] = "Copy", ["rebind"] = !reject },
        "archive_project" => new() { ["archiveDirectory"] = reject ? " " : ArchiveDirectory, ["archiveName"] = "Fixture" },
        "close_project" => new(),
        _ => throw new ArgumentOutOfRangeException(nameof(tool))
    };

    public void Dispose()
    {
        if (Directory.Exists(Root)) Directory.Delete(Root, recursive: true);
    }
}

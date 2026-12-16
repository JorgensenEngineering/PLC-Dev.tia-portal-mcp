using TiaMcpServer.Contracts.Safety;
using TiaMcpServer.ProjectLifecycle;
using TiaMcpServer.Tests.TestSupport;
using Xunit;

namespace TiaMcpServer.Tests.Project;

public class LifecycleOpenProjectExtensionTests
{
    [Theory]
    [InlineData("Line.ap21_1", true)]
    [InlineData("Line.AP21_1", true)]
    [InlineData("Line.ap21", true)]
    [InlineData("Local.als21_1", true)]
    [InlineData("Local.als21", true)]
    [InlineData("Local.amc21_1", false)]
    [InlineData("Line.zap21_1", false)]
    [InlineData("Line.ap21_2", true)]
    [InlineData("Line.ap22", false)]
    public void OpenProject_AcceptsProjectAndLocalSessionFilesOfBothFamilies(
        string fileName,
        bool valid
    )
    {
        var directory = Directory.CreateTempSubdirectory("tia-mcp-open-").FullName;
        try
        {
            var path = Path.Combine(directory, fileName);
            File.WriteAllText(path, string.Empty);
            using var client = FakeWorkerClients.Create(McpAccessMode.ReadWrite);
            var item = new LifecycleWriteItem("open_project") { ProjectPath = path };

            var result = new LifecycleWriteDomain(client, item).Validate(
                new[] { item },
                McpAccessMode.ReadWrite
            );

            Assert.Equal(valid, result.IsValid);
            if (!valid)
                Assert.Equal(
                    "Only an existing .ap21_1/.ap21 project or .als21_1/.als21 local-session file can be opened, "
                        + "or a TIA Portal V20 or older project file such as .ap20 or .ap18 with upgrade:true.",
                    result.Error!.Message
                );
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}

using System.Text.Json;
using TiaMcpServer.Cli.Install;
using Xunit;

namespace TiaMcpServer.Tests.Cli;

public sealed class ClaudeCodeSkillInstallTests : IDisposable
{
    private readonly string _skillsRoot = Path.Combine(
        Path.GetTempPath(),
        "tia-mcp-skill-tests",
        Guid.NewGuid().ToString("N")
    );

    private string SkillFile => ClaudeCodeSkill.SkillPath(_skillsRoot);

    public void Dispose()
    {
        if (Directory.Exists(_skillsRoot))
            Directory.Delete(_skillsRoot, recursive: true);
    }

    private sealed class FakeProcessRunner : INativeProcessRunner
    {
        public List<NativeCommand> ExecutedCommands { get; } = new();

        public Task<NativeCommandResult> RunAsync(
            NativeCommand command,
            CancellationToken cancellationToken
        )
        {
            ExecutedCommands.Add(command);
            return Task.FromResult(new NativeCommandResult(0, string.Empty, string.Empty));
        }
    }

    private static string? FakeResolveServerExe(string? path) => path ?? @"C:\tools\tia-mcp.exe";

    private static ExecutableResolutionResult FakeResolveClientExe(string exe) =>
        new(true, exe, $@"C:\tools\{exe}.exe", ExecutableKind.Native, null);

    private async Task<(int ExitCode, string Output, FakeProcessRunner Runner)> RunInstall(
        params string[] args
    )
    {
        var runner = new FakeProcessRunner();
        var output = new StringWriter();
        var exitCode = await InstallCommand.RunAsync(
            args,
            runner,
            output,
            new StringWriter(),
            FakeResolveServerExe,
            FakeResolveClientExe,
            _skillsRoot
        );
        return (exitCode, output.ToString(), runner);
    }

    [Fact]
    public void InstalledContent_PutsTheMarkerAfterTheFrontmatter()
    {
        var bundled = ClaudeCodeSkill.BundledContent();
        var installed = ClaudeCodeSkill.InstalledContent();

        var newline = bundled.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        var frontmatterEnd = bundled.IndexOf(newline + "---" + newline, StringComparison.Ordinal);
        Assert.StartsWith("---", installed, StringComparison.Ordinal);
        Assert.True(
            installed.IndexOf(ClaudeCodeSkill.Marker, StringComparison.Ordinal) > frontmatterEnd
        );
        Assert.Equal(
            bundled,
            installed.Replace(
                newline + ClaudeCodeSkill.Marker + newline,
                string.Empty,
                StringComparison.Ordinal
            )
        );
    }

    [Fact]
    public void Install_WritesTheSkill_ThenReportsUnchanged_ThenReplacesItsOwnEditedCopy()
    {
        var first = ClaudeCodeSkill.Install(_skillsRoot);
        Assert.Equal(ClaudeCodeSkill.StatusInstalled, first.Status);
        Assert.Equal(ClaudeCodeSkill.InstalledContent(), File.ReadAllText(SkillFile));

        Assert.Equal(ClaudeCodeSkill.StatusUnchanged, ClaudeCodeSkill.Install(_skillsRoot).Status);

        File.WriteAllText(SkillFile, ClaudeCodeSkill.Marker + "\nold guide");
        var replaced = ClaudeCodeSkill.Install(_skillsRoot);
        Assert.Equal(ClaudeCodeSkill.StatusUpdated, replaced.Status);
        Assert.Equal(ClaudeCodeSkill.InstalledContent(), File.ReadAllText(SkillFile));
    }

    [Fact]
    public void Install_LeavesAUsersOwnSkillUnchanged()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(SkillFile)!);
        File.WriteAllText(SkillFile, "my own notes");

        var outcome = ClaudeCodeSkill.Install(_skillsRoot);

        Assert.Equal(ClaudeCodeSkill.StatusSkipped, outcome.Status);
        Assert.NotNull(outcome.Message);
        Assert.Equal("my own notes", File.ReadAllText(SkillFile));
    }

    [Fact]
    public async Task ClaudeCodeInstall_RegistersTheServer_ThenWritesTheSkill()
    {
        var (exitCode, output, runner) = await RunInstall(
            "claude-code",
            "--access-mode",
            "read-write"
        );

        Assert.Equal(0, exitCode);
        Assert.Equal(2, runner.ExecutedCommands.Count);
        Assert.Contains(
            $"Skill: {ClaudeCodeSkill.StatusInstalled} {SkillFile}",
            output,
            StringComparison.Ordinal
        );
        Assert.True(File.Exists(SkillFile));
    }

    [Fact]
    public async Task ClaudeCodeInstall_Json_ReportsTheSkillOutcome()
    {
        var (exitCode, output, _) = await RunInstall("claude-code", "--json");

        Assert.Equal(0, exitCode);
        using var document = JsonDocument.Parse(output);
        var skill = document.RootElement.GetProperty("skill");
        Assert.Equal(SkillFile, skill.GetProperty("path").GetString());
        Assert.Equal(ClaudeCodeSkill.StatusInstalled, skill.GetProperty("status").GetString());
    }

    [Fact]
    public async Task ClaudeCodeInstall_NoSkill_RegistersWithoutWriting()
    {
        var (exitCode, output, runner) = await RunInstall("claude-code", "--no-skill");

        Assert.Equal(0, exitCode);
        Assert.NotEmpty(runner.ExecutedCommands);
        Assert.DoesNotContain("Skill:", output, StringComparison.Ordinal);
        Assert.False(File.Exists(SkillFile));
    }

    [Fact]
    public async Task ClaudeCodeDryRun_NamesTheSkillPath_WithoutWriting()
    {
        var (exitCode, output, runner) = await RunInstall("claude-code", "--dry-run");

        Assert.Equal(0, exitCode);
        Assert.Empty(runner.ExecutedCommands);
        Assert.Contains(SkillFile, output, StringComparison.Ordinal);
        Assert.False(File.Exists(SkillFile));
    }

    [Fact]
    public async Task OtherClients_ReceiveNoSkill()
    {
        var (exitCode, _, _) = await RunInstall("codex");

        Assert.Equal(0, exitCode);
        Assert.False(File.Exists(SkillFile));
    }

    [Fact]
    public async Task NoSkill_ForAnotherClient_IsAnUnsupportedCombination()
    {
        var (exitCode, _, runner) = await RunInstall("codex", "--no-skill");

        Assert.Equal(8, exitCode);
        Assert.Empty(runner.ExecutedCommands);
    }

    [Fact]
    public async Task InjectedRunnerEntryPoint_NeverWritesASkill()
    {
        // The overload without a skills folder must not fall back to the user's real profile.
        var output = new StringWriter();
        var exitCode = await InstallCommand.RunAsync(
            new[] { "claude-code", "--dry-run" },
            new FakeProcessRunner(),
            output,
            new StringWriter(),
            FakeResolveServerExe,
            FakeResolveClientExe
        );

        Assert.Equal(0, exitCode);
        Assert.DoesNotContain("Skill", output.ToString(), StringComparison.Ordinal);
    }
}

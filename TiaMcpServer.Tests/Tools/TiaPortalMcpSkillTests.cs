using System.Text.RegularExpressions;
using TiaMcpServer.Cli.Install;
using TiaMcpServer.Contracts.Safety;
using TiaMcpServer.Tests.TestSupport;
using Xunit;

namespace TiaMcpServer.Tests.Tools;

/// <summary>
/// Keeps skills/tia-portal-mcp/SKILL.md, the agent guide installed by 'tia-mcp install claude-code', in step with the
/// tools the server registers. The plugin skill it replaces went stale when tools were retired; these tests fail
/// first instead.
/// </summary>
public sealed class TiaPortalMcpSkillTests
{
    private const string RetiredSection = "## Retired names";

    // Names agents learned from older guidance. In the body each stays only in the retired-names table; the
    // frontmatter description may name them, so the skill triggers when an agent looks for one.
    private static readonly string[] RetiredNames =
    {
        "execute_read_batch",
        "preview_write_batch",
        "apply_write_batch",
        "start_plc",
        "stop_plc",
        "safetyToken",
        "yamlContent",
        "sourceContent",
    };

    private static readonly string SkillPath = Path.Combine(
        RepositoryFiles.Root,
        "skills",
        "tia-portal-mcp",
        "SKILL.md"
    );

    private static string Skill => File.ReadAllText(SkillPath);

    [Fact]
    public void Frontmatter_NamesTheSkillAfterItsFolder_AndCarriesADescription()
    {
        var lines = Skill.ReplaceLineEndings("\n").Split('\n');
        Assert.Equal("---", lines[0]);
        var end = Array.IndexOf(lines, "---", 1);
        Assert.True(end > 0, "The skill has no closing frontmatter line.");
        var frontmatter = lines[1..end];
        Assert.Contains($"name: {ClaudeCodeSkill.Name}", frontmatter);
        var descriptionStart = Array.FindIndex(
            frontmatter,
            line => line.StartsWith("description:", StringComparison.Ordinal)
        );
        Assert.True(descriptionStart >= 0, "The skill has no description.");
        var description = string.Join(
                " ",
                frontmatter[descriptionStart..].Select(line => line.Trim())
            )
            .Substring("description:".Length);
        Assert.InRange(description.Trim().Trim('>').Trim().Length, 40, 1024);
    }

    [Theory]
    [InlineData(McpAccessMode.ReadOnly, "| read-only")]
    [InlineData(McpAccessMode.ReadWrite, "| read-write and full")]
    [InlineData(McpAccessMode.Full, "| read-write and full")]
    public async Task ModeTable_ListsExactlyTheRegisteredTools(McpAccessMode mode, string rowPrefix)
    {
        await using var harness = await McpProtocolTestHarness.StartProductionSurfaceAsync(mode);
        var registered = (await harness.Client.ListToolsAsync())
            .Select(tool => tool.Name)
            .Order(StringComparer.Ordinal)
            .ToArray();

        var rows = Skill.ReplaceLineEndings("\n").Split('\n');
        var readOnlyRow = Assert.Single(
            rows,
            row => row.StartsWith("| read-only", StringComparison.Ordinal)
        );
        var row = Assert.Single(rows, row => row.StartsWith(rowPrefix, StringComparison.Ordinal));
        var listed = Backticked(row);
        if (mode != McpAccessMode.ReadOnly)
        {
            Assert.Contains("the nine above, plus", row, StringComparison.Ordinal);
            listed = listed.Concat(Backticked(readOnlyRow)).ToArray();
        }

        Assert.Equal(
            registered,
            listed.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray()
        );
        Assert.Contains($"({registered.Length})", row, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RetiredNames_AreNotRegistered_AndAppearOnlyInTheRetiredTable()
    {
        await using var harness = await McpProtocolTestHarness.StartProductionSurfaceAsync(
            McpAccessMode.Full
        );
        var registered = (await harness.Client.ListToolsAsync())
            .Select(tool => tool.Name)
            .ToHashSet(StringComparer.Ordinal);

        var skill = Skill.ReplaceLineEndings("\n");
        var bodyStart = skill.IndexOf("\n---\n", StringComparison.Ordinal) + "\n---\n".Length;
        var split = skill.IndexOf(RetiredSection, StringComparison.Ordinal);
        Assert.True(
            split > bodyStart,
            $"The skill has no '{RetiredSection}' section after its frontmatter."
        );
        var current = skill[bodyStart..split];
        var retired = skill[split..];

        foreach (var name in RetiredNames)
        {
            Assert.DoesNotContain(name, registered);
            Assert.DoesNotContain(name, current, StringComparison.Ordinal);
            Assert.Contains($"`{name}`", retired, StringComparison.Ordinal);
        }

        // Every name on the current side of the retired table must still be a registered tool or one of its operations.
        foreach (
            var tool in Backticked(retired)
                .Where(token =>
                    token.EndsWith("_read", StringComparison.Ordinal)
                    || token.EndsWith("_write", StringComparison.Ordinal)
                    || token.EndsWith("_project", StringComparison.Ordinal)
                )
        )
            Assert.Contains(tool, registered);
    }

    [Fact]
    public void EmbeddedSkill_IsTheRepositoryFile()
    {
        Assert.Equal(Skill, ClaudeCodeSkill.BundledContent());
    }

    private static string[] Backticked(string text) =>
        Regex.Matches(text, "`([a-z_]+)`").Select(match => match.Groups[1].Value).ToArray();
}

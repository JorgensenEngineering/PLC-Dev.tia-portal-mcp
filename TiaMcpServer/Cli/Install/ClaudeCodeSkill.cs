using System.Text;

namespace TiaMcpServer.Cli.Install;

/// <summary>
/// The agent guide for this server's tools: <c>skills/tia-portal-mcp/SKILL.md</c>, embedded in the host and
/// installed into Claude Code's user skills by <c>tia-mcp install claude-code</c>. The installed copy carries
/// <see cref="Marker"/>, so a later install replaces only a file it wrote itself and never a user's own skill.
/// </summary>
internal static class ClaudeCodeSkill
{
    public const string Name = "tia-portal-mcp";
    internal const string ResourceName = "TiaMcpServer.Skills.tia-portal-mcp.SKILL.md";
    internal const string Marker =
        "<!-- Installed by 'tia-mcp install claude-code'; reinstalling replaces this file. -->";

    internal const string StatusInstalled = "installed";
    internal const string StatusUpdated = "updated";
    internal const string StatusUnchanged = "unchanged";
    internal const string StatusSkipped = "skipped";
    internal const string StatusFailed = "failed";

    private static readonly UTF8Encoding Utf8NoBom = new(false);

    /// <summary>The skill exactly as the repository holds it.</summary>
    public static string BundledContent()
    {
        using var stream =
            typeof(ClaudeCodeSkill).Assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException(
                $"Embedded skill resource '{ResourceName}' is missing."
            );
        using var reader = new StreamReader(stream, Utf8NoBom);
        return reader.ReadToEnd();
    }

    /// <summary>The file written on install: the bundled skill with <see cref="Marker"/> after its frontmatter.</summary>
    public static string InstalledContent()
    {
        var content = BundledContent();
        var newline = content.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        var closing = content.IndexOf(newline + "---" + newline, StringComparison.Ordinal);
        if (!content.StartsWith("---", StringComparison.Ordinal) || closing < 0)
            throw new InvalidOperationException("The embedded skill has no YAML frontmatter.");
        var insertAt = closing + newline.Length + 3 + newline.Length;
        return content.Insert(insertAt, newline + Marker + newline);
    }

    /// <summary>Claude Code's user skills folder: <c>%CLAUDE_CONFIG_DIR%\skills</c>, else <c>~\.claude\skills</c>.</summary>
    public static string DefaultSkillsRoot()
    {
        var configDirectory = Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR");
        if (string.IsNullOrWhiteSpace(configDirectory))
            configDirectory = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                ".claude"
            );
        return Path.Combine(configDirectory, "skills");
    }

    public static string SkillPath(string skillsRoot) => Path.Combine(skillsRoot, Name, "SKILL.md");

    public static SkillInstallOutcome Install(string skillsRoot)
    {
        var path = SkillPath(skillsRoot);
        try
        {
            var content = InstalledContent();
            var status = StatusInstalled;
            if (File.Exists(path))
            {
                var existing = File.ReadAllText(path, Utf8NoBom);
                if (!existing.Contains(Marker, StringComparison.Ordinal))
                {
                    return new SkillInstallOutcome(
                        path,
                        StatusSkipped,
                        "A tia-portal-mcp skill that tia-mcp did not install already exists there; it was left unchanged."
                    );
                }

                if (string.Equals(existing, content, StringComparison.Ordinal))
                    return new SkillInstallOutcome(path, StatusUnchanged, null);
                status = StatusUpdated;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, content, Utf8NoBom);
            return new SkillInstallOutcome(path, status, null);
        }
        catch (Exception error)
            when (error is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            return new SkillInstallOutcome(path, StatusFailed, error.Message);
        }
    }
}

internal sealed record SkillInstallOutcome(string Path, string Status, string? Message);

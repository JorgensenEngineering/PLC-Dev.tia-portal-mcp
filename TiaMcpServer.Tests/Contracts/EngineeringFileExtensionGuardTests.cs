using System.Text.RegularExpressions;
using TiaMcpServer.Tests.TestSupport;
using Xunit;

namespace TiaMcpServer.Tests.Contracts;

/// <summary>
/// Product code names engineering-file extensions only through
/// <see cref="TiaMcpServer.Contracts.Paths.EngineeringFileExtensions"/>. A string literal such as
/// ".ap21" elsewhere would silently drop one family (V21 or V21.1); this guard also catches such a
/// literal arriving through an upstream merge. Comment lines are ignored.
/// </summary>
public class EngineeringFileExtensionGuardTests
{
    private static readonly Regex StringLiteral = new(
        "\"(?:[^\"\\\\\\n]|\\\\.)*\"",
        RegexOptions.Compiled
    );
    private static readonly Regex EngineeringExtension = new(
        @"\.(?:ap|als|amc|zap|zal|al)21(?:_1)?(?![A-Za-z0-9])",
        RegexOptions.Compiled | RegexOptions.IgnoreCase
    );
    private static readonly string[] ProductProjects =
    {
        "TiaMcpServer",
        "TiaMcpServer.Contracts",
        "TiaMcpServer.OpennessWorker",
    };
    private static readonly string Catalog = Path.Combine(
        "TiaMcpServer.Contracts",
        "Paths",
        "EngineeringFileExtensions.cs"
    );

    [Theory]
    [InlineData("var x = \".ap21\";")]
    [InlineData("Equals(ext, \".AMC21_1\")")]
    [InlineData("[Description(\"Absolute .zal21 path\")]")]
    [InlineData("var x = @\"C:\\P\\A.ap21_1\";")]
    public void GuardRecognizesExtensionLiterals(string line) =>
        Assert.Contains(
            StringLiteral.Matches(line),
            match => EngineeringExtension.IsMatch(match.Value)
        );

    [Theory]
    [InlineData("var x = EngineeringFileExtensions.Project;")]
    [InlineData("var x = \".ap20\";")]
    [InlineData("var x = \"cap21 is not an extension\";")]
    public void GuardIgnoresNonExtensions(string line) =>
        Assert.DoesNotContain(
            StringLiteral.Matches(line),
            match => EngineeringExtension.IsMatch(match.Value)
        );

    [Fact]
    public void ProductCodeNamesEngineeringExtensionsOnlyThroughTheCatalog()
    {
        var offenders = new List<string>();
        foreach (var project in ProductProjects)
        {
            foreach (
                var file in Directory.EnumerateFiles(
                    RepositoryFiles.Path(project),
                    "*.cs",
                    SearchOption.AllDirectories
                )
            )
            {
                var relative = Path.GetRelativePath(RepositoryFiles.Root, file);
                if (
                    relative == Catalog
                    || relative
                        .Split(Path.DirectorySeparatorChar)
                        .Any(part => part is "bin" or "obj")
                )
                    continue;

                var lines = File.ReadAllLines(file);
                for (var index = 0; index < lines.Length; index++)
                {
                    if (lines[index].TrimStart().StartsWith("//", StringComparison.Ordinal))
                        continue;
                    foreach (Match literal in StringLiteral.Matches(lines[index]))
                    {
                        if (EngineeringExtension.IsMatch(literal.Value))
                            offenders.Add($"{relative}:{index + 1}: {literal.Value}");
                    }
                }
            }
        }

        Assert.True(
            offenders.Count == 0,
            "Use TiaMcpServer.Contracts.Paths.EngineeringFileExtensions instead of extension literals:\n"
                + string.Join("\n", offenders)
        );
    }
}

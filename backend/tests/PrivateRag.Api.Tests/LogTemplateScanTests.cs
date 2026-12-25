namespace PrivateRag.Api.Tests;

using System.Text.RegularExpressions;

/// <summary>
/// Vault §11 "Leaky logs": a static guard in addition to the runtime test
/// (<c>LogRedactionTests</c>). Every logging template in backend/src is collected and must not use
/// a placeholder that would carry user or document content (text, questions, prompts, tokens...).
/// </summary>
public sealed partial class LogTemplateScanTests
{
    [GeneratedRegex(@"\.Log(?:Trace|Debug|Information|Warning|Error|Critical)(?:<[^>]*>)?\(\s*(?:exception:\s*)?@?\$?""(?<template>[^""]*)""")]
    private static partial Regex LogTemplateRegex();

    [GeneratedRegex(@"\{\{?@?(?<name>[A-Za-z_][A-Za-z0-9_]*)")]
    private static partial Regex PlaceholderRegex();

    private static readonly HashSet<string> ForbiddenPlaceholders = new(StringComparer.OrdinalIgnoreCase)
    {
        // {Message} (an exception message) is allowed: it describes errors, never the text itself.
        // {Messages} would be the full chat prompt and is forbidden.
        "Text", "TextContent", "Content", "Question", "Query", "Prompt", "Messages",
        "Answer", "Snippet", "Token", "ApiToken", "Password", "Secret", "ApiKey", "Chunk", "FileName"
    };

    [Fact]
    public void No_logging_template_uses_a_placeholder_for_user_or_document_content()
    {
        var sourceRoot = FindSourceRoot();
        var files = Directory.GetFiles(Path.Combine(sourceRoot, "PrivateRag.Api"), "*.cs", SearchOption.AllDirectories)
            .Concat(Directory.GetFiles(Path.Combine(sourceRoot, "PrivateRag.Application"), "*.cs", SearchOption.AllDirectories))
            .Concat(Directory.GetFiles(Path.Combine(sourceRoot, "PrivateRag.Infrastructure"), "*.cs", SearchOption.AllDirectories))
            .Concat(Directory.GetFiles(Path.Combine(sourceRoot, "PrivateRag.Domain"), "*.cs", SearchOption.AllDirectories))
            .Where(file => !file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal) &&
                           !file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal) &&
                           !file.Contains($"{Path.DirectorySeparatorChar}Migrations{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .ToList();

        var templates = 0;
        var offenders = new List<string>();

        foreach (var file in files)
        {
            var source = File.ReadAllText(file);
            foreach (Match match in LogTemplateRegex().Matches(source))
            {
                templates++;
                foreach (Match placeholder in PlaceholderRegex().Matches(match.Groups["template"].Value))
                {
                    if (ForbiddenPlaceholders.Contains(placeholder.Groups["name"].Value))
                    {
                        offenders.Add($"{Path.GetFileName(file)}: {match.Groups["template"].Value}");
                    }
                }
            }
        }

        // Guards against a regex that silently stops matching (renamed logger APIs etc.).
        Assert.True(templates >= 20, $"Only {templates} logging templates found; the scan is probably broken.");
        Assert.True(offenders.Count == 0,
            "Logging templates must log IDs and metrics only:" + Environment.NewLine + string.Join(Environment.NewLine, offenders));
    }

    private static string FindSourceRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);

        while (directory is not null)
        {
            var candidate = Path.Combine(directory.FullName, "src", "PrivateRag.Api");
            if (Directory.Exists(candidate))
            {
                return Path.Combine(directory.FullName, "src");
            }

            directory = directory.Parent;
        }

        throw new DirectoryNotFoundException("Could not find backend/src from the test output directory.");
    }
}

using System.IO;
using System.Text.RegularExpressions;

namespace PPObjectSearch.Tests.Xaml;

/// <summary>
/// Text the app shows follows one style: an ellipsis is "…", never three full stops - in the XAML
/// and in the strings the view models, views and services put on screen.
/// </summary>
public partial class WordingTests
{
    /// <summary>An attribute a person reads: its text, content, tooltip, header or placeholder.</summary>
    [GeneratedRegex(@"\b(?:Text|Content|ToolTip|Header|Title|core:Ui\.Placeholder|core:Ui\.InlineLabel)=""([^""{]*)""")]
    private static partial Regex ShownText();

    /// <summary>
    /// Files that still put "..." on screen and belong to another change, which is to fix them and
    /// take them off this list.
    /// </summary>
    private static readonly HashSet<string> NotYetFixed = new(StringComparer.Ordinal)
    {
        "ViewModels/EntraTeamSyncViewModel.cs",
        "Services/FlowRunExporter.cs",
        "Services/FlowDesignParser.cs",
        "Services/ReferenceDataRun.cs",
        "Services/SolutionDocumenter.cs"
    };

    private static string FindRoot([System.Runtime.CompilerServices.CallerFilePath] string here = "")
    {
        for (var dir = new DirectoryInfo(Path.GetDirectoryName(here)!); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "PPObjectSearch.slnx"))) return dir.FullName;
        }

        throw new InvalidOperationException("The repository root (PPObjectSearch.slnx) was not found.");
    }

    [Fact]
    public void Shown_text_uses_the_ellipsis_character()
    {
        var root = FindRoot();
        var dots = Directory.EnumerateFiles(root, "*.xaml", SearchOption.AllDirectories)
            .Where(f => IsSource(root, f))
            .SelectMany(f => ShownText().Matches(File.ReadAllText(f))
                .Where(m => m.Groups[1].Value.Contains("...", StringComparison.Ordinal))
                .Select(m => $"{Path.GetRelativePath(root, f)}: {m.Value}"))
            .ToList();

        Assert.True(dots.Count == 0, string.Join(Environment.NewLine, dots.Prepend("Three full stops in place of …:")));
    }

    [Fact]
    public void Strings_in_code_use_the_ellipsis_character()
    {
        var root = FindRoot();
        var dots = new[] { "ViewModels", "Views", "Services" }
            .SelectMany(folder => Directory.EnumerateFiles(Path.Combine(root, folder), "*.cs", SearchOption.AllDirectories))
            .Where(f => IsSource(root, f))
            .Select(f => (File: Relative(root, f), Literals: StringLiterals(File.ReadAllText(f))))
            .Where(file => !NotYetFixed.Contains(file.File))
            .SelectMany(file => file.Literals
                .Where(literal => literal.Text.Contains("...", StringComparison.Ordinal))
                .Select(literal => $"{file.File}:{literal.Line}: {literal.Text}"))
            .ToList();

        Assert.True(dots.Count == 0, string.Join(Environment.NewLine, dots.Prepend("Three full stops in place of …:")));
    }

    [Fact]
    public void The_check_reads_strings_and_skips_comments()
    {
        const string code = """
            // A comment... is not shown.
            var a = "Reading..."; /* nor is this... */
            var b = @"C:\path ""quoted..."" ";
            var c = $"{n} more...";
            var d = '"';
            var e = "https://example.com"; // ...
            var f = "\"...\"";
            """;

        Assert.Equal(["Reading...", "C:\\path \"\"quoted...\"\" ", "{n} more...", "https://example.com", "\\\"...\\\""],
            StringLiterals(code).Select(l => l.Text));
        Assert.Equal([2, 3, 4, 6, 7], StringLiterals(code).Select(l => l.Line));
    }

    private static string Relative(string root, string file) => Path.GetRelativePath(root, file).Replace('\\', '/');

    /// <summary>Under the repository, outside build output, the tests and the worktrees kept inside it.</summary>
    private static bool IsSource(string root, string file)
    {
        var relative = "/" + Relative(root, file);
        return !relative.StartsWith("/tests/", StringComparison.Ordinal) && !relative.StartsWith("/.claude/", StringComparison.Ordinal) &&
               !relative.Contains("/bin/", StringComparison.Ordinal) && !relative.Contains("/obj/", StringComparison.Ordinal);
    }

    /// <summary>
    /// The string literals in C# source with the line each starts on - regular, verbatim,
    /// interpolated and raw - and nothing from comments or character literals.
    /// </summary>
    private static List<(int Line, string Text)> StringLiterals(string code)
    {
        var literals = new List<(int Line, string Text)>();
        var line = 1;
        var i = 0;
        while (i < code.Length)
        {
            var start = line;
            var next = Token(code, i, ref line);
            if (code[i] == '"') literals.Add((start, Text(code, i, next)));
            i = next;
        }

        return literals;
    }

    /// <summary>Steps over one comment, character literal, string or other character; returns where the next begins.</summary>
    private static int Token(string code, int i, ref int line)
    {
        switch (code[i])
        {
            case '\n':
                line++;
                return i + 1;
            case '/' when At(code, i + 1) == '/':
                var eol = code.IndexOf('\n', i);
                return eol < 0 ? code.Length : eol;
            case '/' when At(code, i + 1) == '*':
                return Skip(code, i + 2, "*/", ref line);
            case '\'':
                return SkipChar(code, i);
            case '"':
                return SkipString(code, i, ref line);
            default:
                return i + 1;
        }
    }

    private static char At(string code, int i) => i >= 0 && i < code.Length ? code[i] : '\0';

    private static int Skip(string code, int from, string until, ref int line)
    {
        var end = code.IndexOf(until, from, StringComparison.Ordinal);
        end = end < 0 ? code.Length : end + until.Length;
        line += code.AsSpan(from, end - from).Count('\n');
        return end;
    }

    private static int SkipChar(string code, int i)
    {
        var from = At(code, i + 1) == '\\' ? i + 3 : i + 2;
        var end = code.IndexOf('\'', Math.Min(from, code.Length));
        return end < 0 || end - i > 10 ? i + 1 : end + 1;
    }

    private static int Quotes(string code, int i)
    {
        var quotes = 0;
        while (At(code, i + quotes) == '"') quotes++;
        return quotes;
    }

    private static bool IsVerbatim(string code, int i) =>
        At(code, i - 1) == '@' || (At(code, i - 1) == '$' && At(code, i - 2) == '@');

    /// <summary>Where the string starting at the quote at <paramref name="i"/> ends, just after its closing quote.</summary>
    private static int SkipString(string code, int i, ref int line)
    {
        var quotes = Quotes(code, i);
        if (quotes >= 3) return Skip(code, i + quotes, new string('"', quotes), ref line);
        if (quotes == 2) return i + 2;

        var verbatim = IsVerbatim(code, i);
        var j = i + 1;
        while (j < code.Length && !(code[j] == '"' && !(verbatim && At(code, j + 1) == '"')))
        {
            if (code[j] == '\n') line++;
            j += (!verbatim && code[j] == '\\') || (verbatim && code[j] == '"') ? 2 : 1;
        }

        return Math.Min(j + 1, code.Length);
    }

    /// <summary>The text between a string's opening and closing quotes, as written in the source.</summary>
    private static string Text(string code, int start, int end)
    {
        var quotes = Quotes(code, start);
        if (quotes == 2) return string.Empty;
        if (quotes < 3) quotes = 1;
        return code[(start + quotes)..Math.Max(start + quotes, end - quotes)];
    }
}

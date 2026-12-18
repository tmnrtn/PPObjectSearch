using System.IO;
using System.Text.RegularExpressions;

namespace PPObjectSearch.Tests.Xaml;

/// <summary>Text the app shows follows one style: an ellipsis is "…", never three full stops.</summary>
public partial class WordingTests
{
    /// <summary>An attribute a person reads: its text, content, tooltip, header or placeholder.</summary>
    [GeneratedRegex(@"\b(?:Text|Content|ToolTip|Header|Title|core:Ui\.Placeholder|core:Ui\.InlineLabel)=""([^""{]*)""")]
    private static partial Regex ShownText();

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
        var sep = Path.DirectorySeparatorChar;
        var dots = Directory.EnumerateFiles(root, "*.xaml", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{sep}bin{sep}") && !f.Contains($"{sep}obj{sep}") && !f.Contains($"{sep}tests{sep}") && !f.Contains($"{sep}.claude{sep}"))
            .SelectMany(f => ShownText().Matches(File.ReadAllText(f))
                .Where(m => m.Groups[1].Value.Contains("...", StringComparison.Ordinal))
                .Select(m => $"{Path.GetRelativePath(root, f)}: {m.Value}"))
            .ToList();

        Assert.Empty(dots);
    }
}

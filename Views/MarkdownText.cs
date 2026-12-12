using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;

namespace PPObjectSearch.Views;

/// <summary>
/// Shows an answer's Markdown in a read-only RichTextBox, so it reads formatted and still selects
/// and copies as text. Only what answers use: paragraphs, headings, bullet and numbered lists,
/// fenced code, tables (as monospace text), and **bold**, *italic* and `code` within a line.
/// </summary>
public static partial class MarkdownText
{
    public static readonly DependencyProperty MarkdownProperty = DependencyProperty.RegisterAttached(
        "Markdown", typeof(string), typeof(MarkdownText),
        new PropertyMetadata(null, (d, e) =>
        {
            if (d is RichTextBox box) box.Document = Render(e.NewValue as string ?? string.Empty, box);
        }));

    public static string? GetMarkdown(DependencyObject d) => (string?)d.GetValue(MarkdownProperty);
    public static void SetMarkdown(DependencyObject d, string? value) => d.SetValue(MarkdownProperty, value);

    [GeneratedRegex(@"\*\*(.+?)\*\*|`([^`]+)`|(?<![\*\w])\*(?!\s)(.+?)(?<!\s)\*(?!\w)")]
    private static partial Regex Inline();

    [GeneratedRegex(@"^\s*(?:[-*+]|(\d+)[.)])\s+(.*)$")]
    private static partial Regex ListItem();

    [GeneratedRegex(@"^\s*\|?\s*:?-{3,}")]
    private static partial Regex TableRule();

    internal static FlowDocument Render(string markdown, FrameworkElement owner)
    {
        var document = new FlowDocument { PagePadding = new Thickness(0) };
        document.SetBinding(FlowDocument.FontFamilyProperty, new System.Windows.Data.Binding(nameof(Control.FontFamily)) { Source = owner });
        document.SetBinding(FlowDocument.FontSizeProperty, new System.Windows.Data.Binding(nameof(Control.FontSize)) { Source = owner });
        document.SetBinding(FlowDocument.ForegroundProperty, new System.Windows.Data.Binding(nameof(Control.Foreground)) { Source = owner });

        new Renderer(document, markdown.Replace("\r\n", "\n").Split('\n')).Run();
        return document;
    }

    /// <summary>Walks the lines once, keeping the paragraph or list that the next line may continue.</summary>
    private sealed class Renderer(FlowDocument document, string[] lines)
    {
        private Paragraph? _paragraph;
        private List? _list;
        private int _at;

        public void Run()
        {
            while (_at < lines.Length)
            {
                var line = lines[_at];
                if (line.TrimStart().StartsWith("```", StringComparison.Ordinal)) Fence();
                else if (line.TrimStart().StartsWith('|')) Table();
                else
                {
                    Line(line);
                    _at++;
                }
            }
        }

        /// <summary>A fenced code block, up to and including its closing fence.</summary>
        private void Fence()
        {
            EndBlock();
            var code = new List<string>();
            _at++;
            while (_at < lines.Length && !lines[_at].TrimStart().StartsWith("```", StringComparison.Ordinal)) code.Add(lines[_at++]);
            _at++;
            document.Blocks.Add(Monospace(string.Join("\n", code)));
        }

        /// <summary>A table's lines, its rule left out, as monospace text.</summary>
        private void Table()
        {
            EndBlock();
            var table = new List<string>();
            for (; _at < lines.Length && lines[_at].TrimStart().StartsWith('|'); _at++)
            {
                if (!TableRule().IsMatch(lines[_at].Replace("|", " |"))) table.Add(lines[_at].Trim());
            }
            document.Blocks.Add(Monospace(string.Join("\n", table)));
        }

        private void Line(string line)
        {
            if (string.IsNullOrWhiteSpace(line))
            {
                EndBlock();
            }
            else if (line.StartsWith('#'))
            {
                EndBlock();
                var heading = new Paragraph { Margin = new Thickness(0, 6, 0, 2), FontWeight = FontWeights.SemiBold };
                AddInlines(heading.Inlines, line.TrimStart('#').Trim());
                document.Blocks.Add(heading);
            }
            else if (ListItem().Match(line) is { Success: true } item)
            {
                AddListItem(item);
            }
            // A continuation of a list item's text, indented under it.
            else if (_list is not null && line.StartsWith("  ", StringComparison.Ordinal) && _list.ListItems.LastListItem?.Blocks.LastBlock is Paragraph last)
            {
                last.Inlines.Add(new LineBreak());
                AddInlines(last.Inlines, line.Trim());
            }
            else
            {
                AddToParagraph(line);
            }
        }

        private void AddListItem(Match item)
        {
            _paragraph = null;
            var numbered = item.Groups[1].Success;
            if (_list is null || (_list.MarkerStyle == TextMarkerStyle.Decimal) != numbered)
            {
                _list = new List
                {
                    MarkerStyle = numbered ? TextMarkerStyle.Decimal : TextMarkerStyle.Disc,
                    Margin = new Thickness(0, 0, 0, 6),
                    Padding = new Thickness(18, 0, 0, 0)
                };
                if (numbered && int.TryParse(item.Groups[1].Value, out var start)) _list.StartIndex = start;
                document.Blocks.Add(_list);
            }

            var content = new Paragraph { Margin = new Thickness(0, 0, 0, 2) };
            AddInlines(content.Inlines, item.Groups[2].Value);
            _list.ListItems.Add(new System.Windows.Documents.ListItem(content));
        }

        private void AddToParagraph(string line)
        {
            _list = null;
            if (_paragraph is null)
            {
                _paragraph = new Paragraph { Margin = new Thickness(0, 0, 0, 6) };
                document.Blocks.Add(_paragraph);
            }
            else
            {
                _paragraph.Inlines.Add(new LineBreak());
            }

            AddInlines(_paragraph.Inlines, line);
        }

        private void EndBlock()
        {
            _paragraph = null;
            _list = null;
        }
    }

    private static Paragraph Monospace(string text)
    {
        var block = new Paragraph(new Run(text))
        {
            Margin = new Thickness(0, 2, 0, 8),
            Padding = new Thickness(8, 6, 8, 6)
        };
        block.SetResourceReference(TextElement.FontFamilyProperty, "MonoFont");
        block.SetResourceReference(Block.BackgroundProperty, "Surface2");
        block.SetResourceReference(Block.BorderBrushProperty, "Border");
        block.BorderThickness = new Thickness(1);
        return block;
    }

    private static void AddInlines(InlineCollection inlines, string text)
    {
        var at = 0;
        foreach (Match match in Inline().Matches(text))
        {
            if (match.Index > at) inlines.Add(new Run(text[at..match.Index]));

            if (match.Groups[1].Success)
            {
                inlines.Add(new Bold(new Run(match.Groups[1].Value)));
            }
            else if (match.Groups[2].Success)
            {
                var code = new Run(match.Groups[2].Value);
                code.SetResourceReference(TextElement.FontFamilyProperty, "MonoFont");
                code.SetResourceReference(TextElement.BackgroundProperty, "Surface2");
                inlines.Add(code);
            }
            else
            {
                inlines.Add(new Italic(new Run(match.Groups[3].Value)));
            }

            at = match.Index + match.Length;
        }

        if (at < text.Length) inlines.Add(new Run(text[at..]));
    }
}

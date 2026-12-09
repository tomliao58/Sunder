using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using Markdig;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace WPFRobot.Chat;

/// <summary>Renders a small Markdown vocabulary as native WPF controls.</summary>
internal static class MarkdownView
{
    private static readonly Brush CodeBackground = new SolidColorBrush(Color.FromRgb(20, 24, 33));
    private static readonly Brush CodeForeground = new SolidColorBrush(Color.FromRgb(255, 212, 126));
    private static readonly FontFamily CodeFont = new("Consolas");

    /// <summary>Parses a finished reply and builds a native message body.</summary>
    public static UIElement Render(string markdown) => RenderBlocks(Markdown.Parse(markdown));

    /// <summary>Renders block content recursively, including nested lists.</summary>
    private static StackPanel RenderBlocks(ContainerBlock blocks)
    {
        var panel = new StackPanel();
        foreach (var block in blocks)
        {
            switch (block)
            {
                case CodeBlock code:
                    panel.Children.Add(RenderCode(code));
                    break;
                case ListBlock list:
                    panel.Children.Add(RenderList(list));
                    break;
                case HeadingBlock heading:
                    var title = RenderText(heading);
                    title.FontWeight = FontWeights.SemiBold;
                    title.FontSize = 16;
                    panel.Children.Add(title);
                    break;
                case LeafBlock text:
                    panel.Children.Add(RenderText(text));
                    break;
                case ContainerBlock container:
                    panel.Children.Add(RenderBlocks(container));
                    break;
            }
        }

        return panel;
    }

    /// <summary>Lays out markers and wrapping list-item content in separate columns.</summary>
    private static StackPanel RenderList(ListBlock list)
    {
        var panel = new StackPanel { Margin = new Thickness(0, 2, 0, 2) };
        _ = int.TryParse(list.OrderedStart, out var number);
        foreach (var item in list.OfType<ListItemBlock>())
        {
            var row = new DockPanel();
            var marker = new TextBlock
            {
                Text = list.IsOrdered ? $"{number++}." : "•",
                MinWidth = 20,
                Margin = new Thickness(4, 0, 4, 0)
            };
            DockPanel.SetDock(marker, Dock.Left);
            row.Children.Add(marker);
            row.Children.Add(RenderBlocks(item));
            panel.Children.Add(row);
        }

        return panel;
    }

    /// <summary>Converts a text block and its inline formatting into WPF text.</summary>
    private static TextBlock RenderText(LeafBlock block)
    {
        var text = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 6) };
        if (block.Inline is not null)
        {
            AppendInlines(text.Inlines, block.Inline);
        }
        else
        {
            text.Text = block.Lines.ToString();
        }

        return text;
    }

    /// <summary>Writes formatted inline text without activating links or loading remote content.</summary>
    private static void AppendInlines(InlineCollection target, ContainerInline source)
    {
        foreach (var inline in source)
        {
            switch (inline)
            {
                case LiteralInline literal:
                    target.Add(new Run(literal.Content.ToString()));
                    break;
                case CodeInline code:
                    target.Add(new Run(code.Content)
                    {
                        FontFamily = CodeFont,
                        Foreground = CodeForeground,
                        Background = CodeBackground
                    });
                    break;
                case LineBreakInline line:
                    target.Add(line.IsHard ? new LineBreak() : new Run(" "));
                    break;
                case HtmlEntityInline entity:
                    target.Add(new Run(entity.Transcoded.ToString()));
                    break;
                case AutolinkInline link:
                    target.Add(new Run(link.Url));
                    break;
                case HtmlInline html:
                    target.Add(new Run(html.Tag));
                    break;
                case EmphasisInline emphasis:
                    Span span = emphasis.DelimiterCount == 2 ? new Bold() : new Italic();
                    AppendInlines(span.Inlines, emphasis);
                    target.Add(span);
                    break;
                case ContainerInline children:
                    AppendInlines(target, children);
                    break;
            }
        }
    }

    /// <summary>Builds a code card with selectable text and a Copy button.</summary>
    private static Border RenderCode(CodeBlock code)
    {
        var snippet = code.Lines.ToString();
        var language = (code as FencedCodeBlock)?.Info;
        var copy = new Button { Content = "Copy", Padding = new Thickness(8, 3, 8, 3) };
        AutomationProperties.SetName(copy, "Copy code");
        copy.Click += (_, _) => CopyCode(copy, snippet);
        DockPanel.SetDock(copy, Dock.Right);
        var header = new DockPanel { Margin = new Thickness(8, 5, 5, 0) };
        header.Children.Add(copy);
        header.Children.Add(new TextBlock
        {
            Text = string.IsNullOrWhiteSpace(language) ? "Code" : language,
            Foreground = CodeForeground,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center
        });
        var body = new StackPanel();
        body.Children.Add(header);
        body.Children.Add(new TextBox
        {
            Text = snippet,
            IsReadOnly = true,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.NoWrap,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            Background = CodeBackground,
            Foreground = Brushes.WhiteSmoke,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(8),
            FontFamily = CodeFont
        });
        return new Border
        {
            Child = body,
            Background = CodeBackground,
            CornerRadius = new CornerRadius(7),
            Margin = new Thickness(0, 2, 0, 6)
        };
    }

    /// <summary>Copies the original code and gives local feedback if the clipboard is busy.</summary>
    private static void CopyCode(Button button, string snippet)
    {
        if (snippet.Length == 0)
        {
            button.Content = "Empty";
            return;
        }

        try
        {
            Clipboard.SetText(snippet);
            button.Content = "Copied";
        }
        catch (ExternalException)
        {
            button.Content = "Try again";
        }
    }
}

using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using TypeFlow.App.Controls;
using TypeFlow.App.Localization;
using TypeFlow.App.Services;

namespace TypeFlow.App;

public partial class InfoWindow : ChromeWindow
{
    public InfoWindow(string title, string body)
    {
        InitializeComponent();
        Title = title;
        Bar.Title = title;
        BuildDocument(body ?? string.Empty);
    }

    private void BuildDocument(string body)
    {
        Doc.Blocks.Clear();
        Doc.FlowDirection = Loc.FlowDirection;
        FontFamily bodyFont = (FontFamily)FindResource("BodyFont");
        FontFamily monoFont = (FontFamily)FindResource("MonoFont");
        Doc.FontFamily = bodyFont;
        Doc.FontSize = FontScale.Value(13);
        Doc.LineHeight = FontScale.Value(25);

        Brush ink = ThemeService.Brush("InkBrush");
        Brush accent = ThemeService.Brush("AccentBrush");
        List? list = null;

        foreach (string raw in body.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
        {
            string line = raw.Trim();
            if (line.Length == 0)
            {
                list = null;
                continue;
            }
            if (line.StartsWith("## ", StringComparison.Ordinal))
            {
                list = null;
                var paragraph = new Paragraph
                {
                    FontSize = FontScale.Value(15),
                    FontWeight = FontWeights.Bold,
                    Foreground = accent,
                    Margin = new Thickness(0, Doc.Blocks.Count == 0 ? 0 : FontScale.Value(14), 0, FontScale.Value(6))
                };
                AddInlines(paragraph, line[3..].Trim(), monoFont);
                Doc.Blocks.Add(paragraph);
            }
            else if (line.StartsWith("### ", StringComparison.Ordinal))
            {
                list = null;
                var paragraph = new Paragraph
                {
                    FontSize = FontScale.Value(13.5),
                    FontWeight = FontWeights.SemiBold,
                    Foreground = ink,
                    Margin = new Thickness(0, FontScale.Value(8), 0, FontScale.Value(3))
                };
                AddInlines(paragraph, line[4..].Trim(), monoFont);
                Doc.Blocks.Add(paragraph);
            }
            else if (line.StartsWith("• ", StringComparison.Ordinal) || line.StartsWith("- ", StringComparison.Ordinal))
            {
                if (list is null)
                {
                    list = new List
                    {
                        MarkerStyle = TextMarkerStyle.Disc,
                        Margin = new Thickness(FontScale.Value(4), 0, 0, FontScale.Value(8)),
                        Padding = new Thickness(0)
                    };
                    Doc.Blocks.Add(list);
                }
                var paragraph = new Paragraph
                {
                    FontSize = FontScale.Value(13),
                    LineHeight = FontScale.Value(25),
                    Foreground = ink,
                    Margin = new Thickness(0, 0, 0, FontScale.Value(3))
                };
                AddInlines(paragraph, line[2..].Trim(), monoFont);
                list.ListItems.Add(new ListItem(paragraph));
            }
            else
            {
                list = null;
                var paragraph = new Paragraph
                {
                    FontSize = FontScale.Value(13),
                    LineHeight = FontScale.Value(25),
                    Foreground = ink,
                    Margin = new Thickness(0, 0, 0, FontScale.Value(6))
                };
                AddInlines(paragraph, line, monoFont);
                Doc.Blocks.Add(paragraph);
            }
        }
    }

    /// <summary>Backtick-delimited tokens are rendered LTR in the monospace font so paths stay readable in RTL text.</summary>
    private static void AddInlines(Paragraph paragraph, string text, FontFamily monoFont)
    {
        string[] parts = text.Split('`');
        for (int i = 0; i < parts.Length; i++)
        {
            if (parts[i].Length == 0) continue;
            var run = new Run(parts[i]);
            if ((i & 1) == 1)
            {
                run.FontFamily = monoFont;
                run.FlowDirection = FlowDirection.LeftToRight;
            }
            paragraph.Inlines.Add(run);
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}

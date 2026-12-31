using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Interactivity;
using Avalonia.Media;
using NetworkScanner.Services;

namespace NetworkScanner;

public partial class HelpWindow : Window
{
    public HelpWindow() : this([])
    {
    }

    public HelpWindow(IReadOnlyList<HelpTopic> topics)
    {
        InitializeComponent();
        FooterText.Text = $"{AppHelpText.VersionText}  ·  {AppHelpText.Author}";
        TopicList.ItemsSource = topics;
        if (topics.Count > 0)
            TopicList.SelectedIndex = 0;
        Opened += (_, _) => CloseButton.Focus(); // Esc only reaches a window that has focus
    }

    private void TopicList_OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (TopicList.SelectedItem is HelpTopic topic)
        {
            Render(topic);
            ContentScroller.ScrollToHome();
        }
    }

    private void Render(HelpTopic topic)
    {
        ContentPanel.Children.Clear();
        ContentPanel.Children.Add(new TextBlock
        {
            Text = topic.Title,
            FontSize = 22,
            FontWeight = FontWeight.SemiBold,
            Margin = new Thickness(0, 0, 0, 12)
        });

        foreach (var rawLine in topic.Body.Replace("\r", "").Split('\n'))
        {
            var line = rawLine.Trim();
            if (line.Length == 0)
                continue;

            if (line.StartsWith("## ", StringComparison.Ordinal))
            {
                var heading = new TextBlock
                {
                    Text = line[3..],
                    FontSize = 15,
                    FontWeight = FontWeight.SemiBold,
                    Margin = new Thickness(0, 14, 0, 6)
                };
                heading[!TextBlock.ForegroundProperty] = heading.GetResourceObservable("AccentBrush").ToBinding();
                ContentPanel.Children.Add(heading);
            }
            else if (line.StartsWith("• ", StringComparison.Ordinal))
            {
                var grid = new Grid
                {
                    ColumnDefinitions = new ColumnDefinitions("16,*"),
                    Margin = new Thickness(6, 0, 0, 5)
                };
                grid.Children.Add(new TextBlock { Text = "•", FontSize = 13.5 });
                var text = BuildText(line[2..]);
                Grid.SetColumn(text, 1);
                grid.Children.Add(text);
                ContentPanel.Children.Add(grid);
            }
            else
            {
                var paragraph = BuildText(line);
                paragraph.Margin = new Thickness(0, 0, 0, 10);
                ContentPanel.Children.Add(paragraph);
            }
        }
    }

    /// <summary>Builds a wrapped TextBlock, turning **text** into bold runs.</summary>
    private static TextBlock BuildText(string line)
    {
        var block = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            FontSize = 13.5,
            LineHeight = 21
        };

        var parts = line.Split("**");
        for (var i = 0; i < parts.Length; i++)
        {
            if (parts[i].Length == 0)
                continue;
            var run = new Run(parts[i]);
            if (i % 2 == 1)
                run.FontWeight = FontWeight.Bold;
            block.Inlines!.Add(run);
        }

        return block;
    }

    private void Close_OnClick(object? sender, RoutedEventArgs e) => Close();
}

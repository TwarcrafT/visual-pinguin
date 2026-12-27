using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using VisualPinguin.Styles;

namespace VisualPinguin.Views;

public sealed class AboutDialog : DialogWindow
{
    public AboutDialog(string? readmePath = null)
        : base("About Visual pinguin", 580, 545, resizable: false)
    {
        var body = new StackPanel { Margin = new Thickness(24, 20, 24, 16), Spacing = 10 };

        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
        var iconBorder = new Border
        {
            Width = 64,
            Height = 64,
            CornerRadius = new CornerRadius(12),
            Background = Ui.Brush("#0E2A44"),
            Margin = new Thickness(0, 0, 16, 0),
            Child = new Image
            {
                Source = Ui.LoadBitmap(),
                Width = 60,
                Height = 60,
                Stretch = Stretch.Uniform,
            },
        };
        header.Children.Add(iconBorder);
        var titles = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 2 };
        titles.Children.Add(new TextBlock { Text = "Visual pinguin", FontSize = 24, FontWeight = FontWeight.SemiBold, Foreground = Ui.Text });
        titles.Children.Add(new TextBlock { Text = "Version 1.0.0  ·  Universal C#/.NET IDE for Linux", FontSize = 12.5, Foreground = Ui.Brush("#4FC1FF") });
        titles.Children.Add(new TextBlock { Text = "Inspired by Visual Studio 2022  ·  Avalonia 11 + AvaloniaEdit + Roslyn 4.8 + netcoredbg", FontSize = 11.5, Foreground = Ui.TextMuted });
        Grid.SetColumn(titles, 1);
        header.Children.Add(titles);
        body.Children.Add(header);

        body.Children.Add(new Border { Height = 1, Background = Ui.Border, Margin = new Thickness(0, 6, 0, 4) });

        body.Children.Add(Paragraph("Visual pinguin is a desktop IDE for Linux for building, running and debugging C#/.NET projects: console apps, class libraries, existing solutions and any codebase that builds with the .NET SDK."));
        body.Children.Add(Paragraph("The editor offers Visual Studio 2022 style C# syntax colors, Roslyn IntelliSense with project context, code snippets, Ctrl+wheel zoom and a small fully local learner. No AI code-fixing features."));
        body.Children.Add(Paragraph("Debugging (F5) supports real breakpoints, Step Over/Into/Out, Locals, Watch, Call Stack and Debug Console for .NET 8 applications. .NET Framework libraries are built and can be copied to a deploy folder on F5."));

        var tech = new Border
        {
            Background = Ui.Panel,
            BorderBrush = Ui.Border,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(3),
            Padding = new Thickness(12, 9),
        };
        var techStack = new StackPanel { Spacing = 3 };
        techStack.Children.Add(new TextBlock { Text = "Components", FontSize = 11.5, FontWeight = FontWeight.SemiBold, Foreground = Ui.Text });
        techStack.Children.Add(new TextBlock { Text = "• .NET 8 SDK  ·  Avalonia 11.3.24  ·  AvaloniaEdit 11.4.1  ·  Roslyn 4.8.0", FontSize = 11.5, Foreground = Ui.TextMuted });
        techStack.Children.Add(new TextBlock { Text = "• netcoredbg 3.2.0-1092 (Samsung, licencja MIT) — wbudowany w tools/netcoredbg", FontSize = 11.5, Foreground = Ui.TextMuted });
        techStack.Children.Add(new TextBlock { Text = "• .gitignore: built-in matcher + git CLI for the Git panel", FontSize = 11.5, Foreground = Ui.TextMuted });
        tech.Child = techStack;
        body.Children.Add(tech);

        body.Children.Add(new TextBlock
        {
            Text = "Visual pinguin is a community project, not affiliated with Microsoft or Visual Studio.",
            FontSize = 11,
            Foreground = Ui.TextMuted,
            TextWrapping = TextWrapping.Wrap,
        });

        SetBody(body);

        var footer = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8 };
        if (!string.IsNullOrEmpty(readmePath))
        {
            footer.Children.Add(Ui.TextButton("Copy info", Icons.Info, async () =>
            {
                if (Clipboard != null)
                    await Clipboard.SetTextAsync("Visual pinguin 1.0.0 — universal C#/.NET IDE for Linux");
            }));
        }
        var ok = Ui.TextButton("Close", null, () => Close(), "dialog-primary", minWidth: 86);
        footer.Children.Add(ok);
        SetFooter(footer);
        Opened += (_, _) => ok.Focus();
    }

    private static TextBlock Paragraph(string text) => new()
    {
        Text = text,
        FontSize = 12.5,
        Foreground = Ui.Brush("#D6D6DA"),
        TextWrapping = TextWrapping.Wrap,
        LineHeight = 19,
    };
}

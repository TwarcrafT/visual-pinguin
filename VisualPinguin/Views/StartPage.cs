using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using VisualPinguin.Services;
using VisualPinguin.Styles;

namespace VisualPinguin.Views;

public sealed class StartPageView : UserControl
{
    private readonly Action _newProject;
    private readonly Action<string> _newProjectFromTemplate;
    private readonly Action _openProject;
    private readonly Action _openFolder;
    private readonly Func<string, Task> _openRecent;
    private readonly StackPanel _recentPanel;

    public StartPageView(
        Action newProject,
        Action<string> newProjectFromTemplate,
        Action openProject,
        Action openFolder,
        Func<string, Task> openRecent)
    {
        _newProject = newProject;
        _newProjectFromTemplate = newProjectFromTemplate;
        _openProject = openProject;
        _openFolder = openFolder;
        _openRecent = openRecent;

        Background = Ui.Bg;
        var content = new StackPanel
        {
            Margin = new Thickness(34, 24, 34, 28),
            Spacing = 16,
            MaxWidth = 1240,
            HorizontalAlignment = HorizontalAlignment.Center,
        };

        // ---------------- Hero ----------------
        var hero = new Border
        {
            CornerRadius = new CornerRadius(6),
            BorderBrush = Ui.Brush("#2A4A63"),
            BorderThickness = new Thickness(1),
            ClipToBounds = true,
            Background = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
                EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative),
                GradientStops =
                {
                    new GradientStop(Color.Parse("#0C3554"), 0),
                    new GradientStop(Color.Parse("#15334A"), 0.55),
                    new GradientStop(Color.Parse("#22262E"), 1),
                },
            },
        };
        var heroGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        var heroText = new StackPanel { Margin = new Thickness(26, 20, 16, 20), Spacing = 7, VerticalAlignment = VerticalAlignment.Center };
        heroText.Children.Add(new TextBlock { Text = "VISUAL PINGUIN  ·  UNIWERSALNE IDE DLA C# I .NET", FontSize = 10.5, FontWeight = FontWeight.SemiBold, Foreground = Ui.Brush("#7FD3FF"), LetterSpacing = 0.6 });
        heroText.Children.Add(new TextBlock { Text = "Build .NET applications in Visual Studio style", FontSize = 25, FontWeight = FontWeight.SemiBold, Foreground = Brushes.White });
        heroText.Children.Add(new TextBlock
        {
            Text = "Any C#/.NET project: console apps, class libraries, solutions and existing codebases. Roslyn IntelliSense, Git panel respecting .gitignore, and a real .NET debugger.",
            FontSize = 12.5,
            Foreground = Ui.Brush("#C6D6E3"),
            TextWrapping = TextWrapping.Wrap,
            MaxWidth = 720,
            LineHeight = 19,
        });
        var chips = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(0, 4, 0, 0) };
        foreach (var chip in new[] { ".NET 8", "C# 12", "Roslyn IntelliSense", "netcoredbg", "Git + .gitignore", "Visual Studio 2022 theme" })
        {
            chips.Children.Add(new Border
            {
                Background = new SolidColorBrush(Color.Parse("#33FFFFFF")),
                BorderBrush = new SolidColorBrush(Color.Parse("#44FFFFFF")),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(9, 3),
                Child = new TextBlock { Text = chip, FontSize = 10.5, Foreground = Ui.Brush("#E6F2FA") },
            });
        }
        heroText.Children.Add(chips);
        heroGrid.Children.Add(heroText);
        var logo = new Image
        {
            Source = Ui.LoadBitmap(),
            Width = 122,
            Height = 122,
            Stretch = Stretch.Uniform,
            Margin = new Thickness(0, 20, 34, 20),
            VerticalAlignment = VerticalAlignment.Center,
        };
        Grid.SetColumn(logo, 1);
        heroGrid.Children.Add(logo);
        hero.Child = heroGrid;
        content.Children.Add(hero);

        // ---------------- Two columns ----------------
        var columns = new Grid { ColumnDefinitions = new ColumnDefinitions("*,18,*") };
        content.Children.Add(columns);

        // Left column
        var left = new StackPanel { Spacing = 14 };
        columns.Children.Add(left);

        var getStarted = Card("Get started");
        var getStartedPanel = (StackPanel)getStarted.Child!;
        getStartedPanel.Children.Add(ActionRow(Icons.NewFile, "New Project...", "Create a .NET 8 console app, class library or open existing code", "Ctrl+Shift+N", _newProject, "#2E9BD6"));
        getStartedPanel.Children.Add(ActionRow(Icons.OpenFolder, "Open Project / Solution...", "Open a .sln or .csproj file from disk", "Ctrl+Shift+O", _openProject, "#E8A15A"));
        getStartedPanel.Children.Add(ActionRow(Icons.FolderOpen, "Open Folder...", "Work on an existing C# project folder", null, _openFolder, "#C586C0"));
        left.Children.Add(getStarted);

        var recent = Card("Recent");
        _recentPanel = (StackPanel)recent.Child!;
        _recentPanel.Children.Add(new TextBlock { Text = "No recent projects. Create a new project or open an existing one.", FontSize = 12, Foreground = Ui.TextMuted, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 4) });
        left.Children.Add(recent);

        var debugCard = Card("Debugger .NET 8 — quick start");
        var debugPanel = (StackPanel)debugCard.Child!;
        debugPanel.Children.Add(Paragraph("1. Create a project from the Console App (.NET 8) template.", 12, "#D6D6DA"));
        debugPanel.Children.Add(Paragraph("2. Click the editor gutter (or press F9) on a line to set a breakpoint.", 12, "#D6D6DA"));
        debugPanel.Children.Add(Paragraph("3. Press F5 — the program stops at the breakpoint and LOCALS / WATCH / CALL STACK show its state. Step Over: F10, Step Into: F11, Stop: Shift+F5.", 12, "#D6D6DA"));
        left.Children.Add(debugCard);

        // Right column
        var right = new StackPanel { Spacing = 14 };
        Grid.SetColumn(right, 2);
        columns.Children.Add(right);

        var scpCard = Card("Project templates");
        var scpPanel = (StackPanel)scpCard.Child!;
        scpPanel.Children.Add(Paragraph("Universal C#/.NET templates with a ready .csproj, .gitignore and README.", 12, "#8F8F8F"));
        scpPanel.Children.Add(TemplateRow("Console App (.NET 8)", "net8.0  ·  Console Application  ·  debugger", ".NET 8", "#3FB950", () => _newProjectFromTemplate(Templates.ConsoleId)));
        scpPanel.Children.Add(TemplateRow("Class Library (.NET 8)", "net8.0  ·  Class Library", ".NET 8", "#3B82C4", () => _newProjectFromTemplate(Templates.ClassLibraryId)));
        scpPanel.Children.Add(TemplateRow("Existing codebase", "Open any .sln, .csproj or folder from disk", "Open", "#E8A15A", _openProject));
        right.Children.Add(scpCard);

        var featuresCard = Card("Co znajdziesz w Visual pinguin");
        var features = (StackPanel)featuresCard.Child!;
        features.Children.Add(FeatureRow(Icons.Search, "IntelliSense + lokalny learner", "Roslyn suggestions with project context, snippets (cw, prop, for…) and a small local learner that remembers your identifiers."));
        features.Children.Add(FeatureRow(Icons.Link, "Add Reference / Reference Manager", "Assemblies, Projects, COM, Browse and Recent tabs. Any DLL, NuGet package or project reference."));
        features.Children.Add(FeatureRow(Icons.GitBranch, "Git Changes + .gitignore", "Stage/unstage/commit panel. Solution Explorer and panels respect .gitignore rules (including negations and nested files)."));
        features.Children.Add(FeatureRow(Icons.Terminal, "Terminal i Output", "Built-in bash terminal, Output channels (Build/Debug/Git/Deploy), Error List with navigation to diagnostics."));
        right.Children.Add(featuresCard);

        var shortcutsCard = Card("Keyboard shortcuts");
        var shortcutGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*"), RowDefinitions = new RowDefinitions("Auto,Auto,Auto,Auto") };
        var shortcuts = new (string Key, string Desc)[]
        {
            ("F5", "Start / Continue debugging"),
            ("F9", "Toggle breakpoint"),
            ("F10", "Step Over"),
            ("F11", "Step Into"),
            ("Shift+F11", "Step Out"),
            ("Shift+F5", "Stop debugging"),
            ("Ctrl+Shift+F5", "Restart debugging"),
            ("Ctrl+Space", "Show IntelliSense"),
            ("Ctrl+Shift+B", "Build solution"),
            ("Ctrl+F", "Find in file"),
            ("Ctrl+Shift+N", "New project"),
            ("Ctrl+Shift+O", "Open solution"),
        };
        for (var i = 0; i < shortcuts.Length; i++)
        {
            var cell = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 3, 10, 3) };
            cell.Children.Add(new Border
            {
                Background = Ui.Brush("#333337"),
                BorderBrush = Ui.Brush("#55555C"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(3),
                Padding = new Thickness(6, 1),
                MinWidth = 58,
                Child = new TextBlock { Text = shortcuts[i].Key, FontSize = 10.5, FontFamily = Ui.MonoFont, Foreground = Ui.Brush("#E8E8E8"), HorizontalAlignment = HorizontalAlignment.Center },
            });
            cell.Children.Add(new TextBlock { Text = shortcuts[i].Desc, FontSize = 11.5, Foreground = Ui.Brush("#C9C9CE"), VerticalAlignment = VerticalAlignment.Center });
            Grid.SetRow(cell, i / 2);
            Grid.SetColumn(cell, i % 2);
            shortcutGrid.Children.Add(cell);
        }
        shortcutsPanel = shortcutGrid;
        featuresCard.Tag = shortcutsCard;
        right.Children.Add(shortcutsCard);

        var footer = new TextBlock
        {
            Text = "Visual pinguin 1.0.0  ·  Avalonia 11  ·  Roslyn 4.8  ·  netcoredbg 3.2.0  ·  Your files stay on your machine",
            FontSize = 11,
            Foreground = Ui.TextDisabled,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 4, 0, 0),
        };
        content.Children.Add(footer);

        var scroll = new ScrollViewer
        {
            Content = content,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        };
        Content = scroll;
    }

    private Grid? shortcutsPanel;

    public void UpdateRecents(AppSettings settings)
    {
        var panel = (StackPanel)_recentPanel;
        panel.Children.Clear();
        if (settings.RecentProjects.Count == 0)
        {
            panel.Children.Add(new TextBlock { Text = "No recent projects. Create a new project or open an existing one.", FontSize = 12, Foreground = Ui.TextMuted, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 4) });
            return;
        }

        foreach (var path in settings.RecentProjects.Take(7))
        {
            var captured = path;
            var exists = File.Exists(path) || Directory.Exists(path);
            var name = File.Exists(path)
                ? Path.GetFileNameWithoutExtension(path)
                : Path.GetFileName(path.TrimEnd(Path.DirectorySeparatorChar));
            if (string.IsNullOrWhiteSpace(name)) name = path;
            var display = path.Replace(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "~");

            var button = new Button
            {
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Padding = new Thickness(8, 6),
                CornerRadius = new CornerRadius(2),
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Margin = new Thickness(-4, 0, -4, 1),
                IsEnabled = exists,
            };
            button.Classes.Add("flat");
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto") };
            var dot = new Border
            {
                Width = 26,
                Height = 26,
                CornerRadius = new CornerRadius(4),
                Background = exists ? Ui.Brush("#0E3550") : Ui.Brush("#333337"),
                Margin = new Thickness(0, 0, 9, 0),
                Child = Ui.Icon(Icons.GitBranch, 13, exists ? "#7FD3FF" : "#8F8F8F"),
            };
            row.Children.Add(dot);
            var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 0 };
            texts.Children.Add(new TextBlock { Text = name, FontSize = 12.5, Foreground = exists ? Ui.Text : Ui.TextMuted, TextTrimming = TextTrimming.CharacterEllipsis });
            texts.Children.Add(new TextBlock { Text = exists ? display : display + "  (not found)", FontSize = 10.5, Foreground = Ui.TextMuted, TextTrimming = TextTrimming.CharacterEllipsis });
            Grid.SetColumn(texts, 1);
            row.Children.Add(texts);
            var arrow = Ui.Icon(Icons.ChevronRight, 14, "#8F8F8F");
            Grid.SetColumn(arrow, 2);
            row.Children.Add(arrow);
            button.Content = row;
            button.Click += async (_, _) => await _openRecent(captured);
            panel.Children.Add(button);
        }
    }

    private static Border Card(string title)
    {
        var panel = new StackPanel { Spacing = 7 };
        panel.Children.Add(new TextBlock { Text = title, FontSize = 14, FontWeight = FontWeight.SemiBold, Foreground = Ui.Text, Margin = new Thickness(0, 0, 0, 3) });
        return new Border
        {
            Background = Ui.Panel,
            BorderBrush = Ui.Border,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(16, 13, 16, 14),
            Child = panel,
        };
    }

    private static TextBlock Paragraph(string text, double size = 12, string color = "#D6D6DA") => new()
    {
        Text = text,
        FontSize = size,
        Foreground = Ui.Brush(color),
        TextWrapping = TextWrapping.Wrap,
        LineHeight = 18,
    };

    private static Button ActionRow(string iconData, string title, string subtitle, string? shortcut, Action onClick, string accent)
    {
        var button = new Button
        {
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(8, 8),
            CornerRadius = new CornerRadius(3),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Margin = new Thickness(-6, 0, -6, 1),
        };
        button.Classes.Add("flat");
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto") };
        var iconBadge = new Border
        {
            Width = 32,
            Height = 32,
            CornerRadius = new CornerRadius(4),
            Background = Ui.Brush(accent),
            Margin = new Thickness(0, 0, 11, 0),
            Child = Ui.Icon(iconData, 17, "#FFFFFF"),
        };
        row.Children.Add(iconBadge);
        var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 1 };
        texts.Children.Add(new TextBlock { Text = title, FontSize = 13, Foreground = Ui.Text, FontWeight = FontWeight.Medium });
        texts.Children.Add(new TextBlock { Text = subtitle, FontSize = 11, Foreground = Ui.TextMuted, TextWrapping = TextWrapping.Wrap });
        Grid.SetColumn(texts, 1);
        row.Children.Add(texts);
        if (!string.IsNullOrEmpty(shortcut))
        {
            var chip = new Border
            {
                Background = Ui.Brush("#333337"),
                BorderBrush = Ui.Brush("#4A4A52"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(3),
                Padding = new Thickness(6, 2),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(8, 0, 0, 0),
                Child = new TextBlock { Text = shortcut, FontSize = 10.5, FontFamily = Ui.MonoFont, Foreground = Ui.Brush("#D0D0D5") },
            };
            Grid.SetColumn(chip, 2);
            row.Children.Add(chip);
        }
        button.Content = row;
        button.Click += (_, _) => onClick();
        return button;
    }

    private static Button TemplateRow(string title, string subtitle, string badgeText, string accent, Action onClick)
    {
        var button = new Button
        {
            Background = Ui.Brush("#2A2A2D"),
            BorderBrush = Ui.Brush("#3F3F46"),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(10, 9),
            CornerRadius = new CornerRadius(3),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Margin = new Thickness(0, 2, 0, 0),
        };
        button.Classes.Add("flat");
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto") };
        var badge = new Border
        {
            Background = Ui.Brush(accent),
            CornerRadius = new CornerRadius(4),
            Width = 46,
            Height = 34,
            Margin = new Thickness(0, 0, 11, 0),
            Child = new TextBlock
            {
                Text = badgeText,
                FontSize = badgeText.Length > 4 ? 9.5 : 11,
                FontWeight = FontWeight.Bold,
                Foreground = Brushes.White,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            },
        };
        row.Children.Add(badge);
        var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 2 };
        texts.Children.Add(new TextBlock { Text = title, FontSize = 13, Foreground = Ui.Text, FontWeight = FontWeight.Medium });
        texts.Children.Add(new TextBlock { Text = subtitle, FontSize = 11, Foreground = Ui.TextMuted, TextTrimming = TextTrimming.CharacterEllipsis });
        Grid.SetColumn(texts, 1);
        row.Children.Add(texts);
        var add = new Border
        {
            Width = 24,
            Height = 24,
            CornerRadius = new CornerRadius(12),
            Background = Ui.Brush(accent),
            Margin = new Thickness(10, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Child = Ui.Icon(Icons.Add, 14, "#FFFFFF"),
        };
        Grid.SetColumn(add, 2);
        row.Children.Add(add);
        button.Content = row;
        button.Click += (_, _) => onClick();
        return button;
    }

    private static Control FeatureRow(string iconData, string title, string description)
    {
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), Margin = new Thickness(0, 3, 0, 5) };
        var icon = new Border
        {
            Width = 26,
            Height = 26,
            CornerRadius = new CornerRadius(4),
            Background = Ui.Brush("#0E3550"),
            Margin = new Thickness(0, 1, 10, 0),
            VerticalAlignment = VerticalAlignment.Top,
            Child = Ui.Icon(iconData, 14, "#7FD3FF"),
        };
        row.Children.Add(icon);
        var texts = new StackPanel { Spacing = 1 };
        texts.Children.Add(new TextBlock { Text = title, FontSize = 12.5, Foreground = Ui.Text, FontWeight = FontWeight.Medium });
        texts.Children.Add(new TextBlock { Text = description, FontSize = 11.5, Foreground = Ui.TextMuted, TextWrapping = TextWrapping.Wrap, LineHeight = 17 });
        Grid.SetColumn(texts, 1);
        row.Children.Add(texts);
        return row;
    }
}

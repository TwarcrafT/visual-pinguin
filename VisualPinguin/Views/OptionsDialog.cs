using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using VisualPinguin.Services;
using VisualPinguin.Styles;

namespace VisualPinguin.Views;

public sealed class OptionsDialog : DialogWindow
{
    private readonly AppSettings _settings;
    private readonly ComboBox _fontSize;
    private readonly ComboBox _config;
    private readonly CheckBox _autoCompletion;
    private readonly CheckBox _snippets;
    private readonly CheckBox _learn;
    private readonly CheckBox _showIgnored;
    private readonly CheckBox _openStartPage;
    private readonly TextBox _managedFolder;
    private readonly TextBlock _learnInfo;

    public OptionsDialog(AppSettings settings, Func<int>? learnedCount = null, Action? resetLearned = null)
        : base("Options", 620, 660, resizable: false)
    {
        _settings = settings;
        var scroll = new ScrollViewer
        {
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
        };
        var body = new StackPanel { Margin = new Thickness(22, 16, 22, 14), Spacing = 8 };
        scroll.Content = body;

        body.Children.Add(SectionHeader("Environment"));
        var configRow = FieldRow("Build configuration", out _config);
        _config.ItemsSource = new[] { "Debug", "Release" };
        _config.SelectedItem = settings.BuildConfiguration == "Release" ? "Release" : "Debug";
        body.Children.Add(configRow);

        body.Children.Add(SectionHeader("Editor & IntelliSense"));
        var fontRow = FieldRow("Editor font size", out _fontSize);
        var sizes = new[] { "11", "12", "13", "13.5", "14", "15", "16", "18", "20" };
        _fontSize.ItemsSource = sizes;
        var currentSize = settings.EditorFontSize.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture);
        _fontSize.SelectedItem = sizes.Contains(currentSize) ? currentSize : "13.5";
        body.Children.Add(fontRow);

        _autoCompletion = new CheckBox { Content = "Show completion suggestions automatically while typing (Ctrl+Space opens them manually)", IsChecked = settings.AutoCompletion };
        body.Children.Add(_autoCompletion);
        _snippets = new CheckBox { Content = "Enable code snippets (cw, prop, ctor, for, foreach, if, class, main…)", IsChecked = settings.EnableSnippets };
        body.Children.Add(_snippets);
        _learn = new CheckBox { Content = "Local typing learner — boost identifiers typed/accepted in this project", IsChecked = settings.LearnFromTyping };
        body.Children.Add(_learn);

        var learnRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(24, 0, 0, 4) };
        _learnInfo = new TextBlock
        {
            Text = learnedCount != null ? $"Learned entries for the current project: {learnedCount()}" : "No project loaded.",
            FontSize = 11.5,
            Foreground = Ui.TextMuted,
            VerticalAlignment = VerticalAlignment.Center,
        };
        learnRow.Children.Add(_learnInfo);
        var reset = Ui.TextButton("Reset learned entries", Icons.Delete, () =>
        {
            resetLearned?.Invoke();
            _learnInfo.Text = "Learned entries for the current project: 0";
        });
        reset.IsEnabled = resetLearned != null && learnedCount != null && learnedCount() > 0;
        Grid.SetColumn(reset, 1);
        learnRow.Children.Add(reset);
        body.Children.Add(learnRow);

        var note = new Border
        {
            Background = Ui.Brush("#1B2A38"),
            BorderBrush = Ui.Brush("#2A4A63"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(2),
            Padding = new Thickness(10, 8),
            Margin = new Thickness(0, 2, 0, 2),
            Child = new TextBlock
            {
                Text = "Suggestions are 100% local: Roslyn (code analysis) + snippets + a small local learner saved in ~/.config/VisualPinguin/learning.json. Visual pinguin never sends your code to any AI service.",
                FontSize = 11.5,
                Foreground = Ui.Brush("#B8D4EA"),
                TextWrapping = TextWrapping.Wrap,
                LineHeight = 17,
            },
        };
        body.Children.Add(note);

        body.Children.Add(SectionHeader("SCP: Secret Laboratory"));
        body.Children.Add(new TextBlock { Text = "SCP:SL server Managed folder (referencje DLL serwera)", FontSize = 11.5, Foreground = Ui.Brush("#C8C8C8") });
        var managedRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto") };
        _managedFolder = new TextBox { Text = settings.ServerManagedFolder ?? string.Empty, Height = 30, FontSize = 12 };
        _managedFolder.Classes.Add("vs");
        _managedFolder.Watermark = "…/SCP Secret Laboratory Dedicated Server/SCPSL_Data/Managed";
        managedRow.Children.Add(_managedFolder);
        var browse = Ui.TextButton("Browse...", Icons.OpenFolder, async () =>
        {
            var folder = await Dialogs.PickFolderAsync(this, "Select SCPSL_Data/Managed folder", _managedFolder.Text);
            if (!string.IsNullOrWhiteSpace(folder)) _managedFolder.Text = folder;
        });
        browse.Margin = new Thickness(6, 0, 0, 0);
        browse.Height = 30;
        Grid.SetColumn(browse, 1);
        managedRow.Children.Add(browse);
        var auto = Ui.TextButton("Auto-detect", Icons.Search, () =>
        {
            var folder = ScpReferenceService.AutoDetectServerManagedFolder(_managedFolder.Text);
            if (folder != null) _managedFolder.Text = folder;
        });
        auto.Margin = new Thickness(6, 0, 0, 0);
        auto.Height = 30;
        Grid.SetColumn(auto, 2);
        managedRow.Children.Add(auto);
        body.Children.Add(managedRow);
        body.Children.Add(new TextBlock
        {
            Text = "F5 for .NET Framework libraries builds the project and copies the DLL to the configured deploy folder. The folder is stored per project.",
            FontSize = 11.5,
            Foreground = Ui.TextMuted,
            TextWrapping = TextWrapping.Wrap,
            LineHeight = 17,
        });

        body.Children.Add(SectionHeader("Start Page & Solution Explorer"));
        _showIgnored = new CheckBox { Content = "Show files ignored by .gitignore in Solution Explorer (dimmed)", IsChecked = settings.ShowIgnoredFiles };
        body.Children.Add(_showIgnored);
        _openStartPage = new CheckBox { Content = "Open Start Page on startup", IsChecked = settings.OpenStartPage };
        body.Children.Add(_openStartPage);

        SetBody(scroll);

        var footer = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8 };
        footer.Children.Add(Ui.TextButton("Cancel", null, () => Close(false), minWidth: 84));
        footer.Children.Add(Ui.TextButton("OK", null, Save, "dialog-primary", minWidth: 84));
        SetFooter(footer);
    }

    private static TextBlock SectionHeader(string text) => new()
    {
        Text = text,
        FontSize = 12.5,
        FontWeight = FontWeight.SemiBold,
        Foreground = Ui.Brush("#4FC1FF"),
        Margin = new Thickness(0, 12, 0, 2),
    };

    private static Control FieldRow(string label, out ComboBox combo)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("220,*") };
        grid.Children.Add(new TextBlock { Text = label, FontSize = 12, Foreground = Ui.Text, VerticalAlignment = VerticalAlignment.Center });
        combo = new ComboBox { Width = 150, HorizontalAlignment = HorizontalAlignment.Left };
        combo.Classes.Add("vs");
        Grid.SetColumn(combo, 1);
        grid.Children.Add(combo);
        return grid;
    }

    private void Save()
    {
        _settings.BuildConfiguration = _config.SelectedItem as string == "Release" ? "Release" : "Debug";
        if (double.TryParse(_fontSize.SelectedItem as string, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var size))
            _settings.EditorFontSize = Math.Clamp(size, 8, 32);
        _settings.AutoCompletion = _autoCompletion.IsChecked == true;
        _settings.EnableSnippets = _snippets.IsChecked == true;
        _settings.LearnFromTyping = _learn.IsChecked == true;
        _settings.ShowIgnoredFiles = _showIgnored.IsChecked == true;
        _settings.OpenStartPage = _openStartPage.IsChecked == true;
        _settings.ServerManagedFolder = string.IsNullOrWhiteSpace(_managedFolder.Text) ? null : _managedFolder.Text!.Trim();
        SettingsService.Save(_settings);
        Close(true);
    }
}

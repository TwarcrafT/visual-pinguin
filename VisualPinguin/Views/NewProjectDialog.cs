using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using VisualPinguin.Services;
using VisualPinguin.Styles;

namespace VisualPinguin.Views;

public sealed record NewProjectRequest(
    TemplateDefinition Template,
    string Name,
    string Location,
    bool InitGit,
    bool AddServerReferences,
    string? ServerManagedFolder);

public sealed class NewProjectDialog : DialogWindow
{
    private readonly AppSettings _settings;
    private readonly List<TemplateDefinition> _templates = Templates.All.ToList();
    private readonly ListBox _templateList;
    private readonly TextBlock _templateName;
    private readonly TextBlock _templateFramework;
    private readonly TextBlock _templateDescription;
    private readonly Border _templateAccent;
    private readonly Border _templateBadgeBg;
    private readonly TextBlock _templateBadge;
    private readonly StackPanel _scpPanel;
    private readonly TextBox _nameBox;
    private readonly TextBox _locationBox;
    private readonly TextBox _managedBox;
    private readonly TextBlock _managedStatus;
    private readonly TextBlock _deployHint;
    private readonly TextBlock _errorText;
    private readonly CheckBox _gitCheck;
    private readonly CheckBox _refsCheck;
    private readonly Button _createButton;
    private TemplateDefinition _selected;

    public NewProjectDialog(AppSettings settings, string? preselectTemplateId = null)
        : base("New Project", 840, 700, resizable: true)
    {
        _settings = settings;
        _selected = Templates.Find(preselectTemplateId ?? Templates.ConsoleId);

        var body = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,*"),
            Margin = new Thickness(22, 18, 22, 12),
        };

        var header = new StackPanel { Spacing = 3, Margin = new Thickness(0, 0, 0, 14) };
        header.Children.Add(new TextBlock { Text = "Create a new project", FontSize = 19, FontWeight = FontWeight.SemiBold, Foreground = Ui.Text });
        header.Children.Add(new TextBlock { Text = "Choose a C#/.NET project template — an application or a class library.", FontSize = 12.5, Foreground = Ui.TextMuted });
        body.Children.Add(header);

        var main = new Grid { ColumnDefinitions = new ColumnDefinitions("265,1,*") };
        Grid.SetRow(main, 1);
        body.Children.Add(main);

        // ---------------- Template list ----------------
        var left = new Grid { RowDefinitions = new RowDefinitions("Auto,*"), Margin = new Thickness(0, 0, 16, 0) };
        left.Children.Add(new TextBlock { Text = "TEMPLATES", FontSize = 10.5, FontWeight = FontWeight.SemiBold, Foreground = Ui.TextMuted, Margin = new Thickness(2, 0, 0, 7) });
        _templateList = new ListBox
        {
            ItemTemplate = new FuncDataTemplate<TemplateDefinition>((t, _) => BuildTemplateRow(t)),
            Background = Ui.Panel,
            BorderBrush = Ui.Border,
            BorderThickness = new Thickness(1),
            Padding = new Thickness(4),
        };
        _templateList.Classes.Add("vs");
        _templateList.ItemsSource = _templates;
        Grid.SetRow(_templateList, 1);
        left.Children.Add(_templateList);
        main.Children.Add(left);

        var divider = new Border { Width = 1, Background = Ui.Border, Margin = new Thickness(0, 0, 18, 0), HorizontalAlignment = HorizontalAlignment.Left };
        Grid.SetColumn(divider, 1);
        main.Children.Add(divider);

        // ---------------- Details & form ----------------
        var right = new Grid { RowDefinitions = new RowDefinitions("Auto,*") };
        Grid.SetColumn(right, 2);
        main.Children.Add(right);

        var detailsCard = new Border
        {
            Background = Ui.Panel,
            BorderBrush = Ui.Border,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(3),
            Padding = new Thickness(0),
            Margin = new Thickness(0, 0, 0, 14),
            ClipToBounds = true,
        };
        var detailsGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("5,*") };
        _templateAccent = new Border { Background = Ui.Brush(_selected.Accent) };
        detailsGrid.Children.Add(_templateAccent);
        var detailsStack = new StackPanel { Margin = new Thickness(14, 12, 14, 12), Spacing = 6 };
        Grid.SetColumn(detailsStack, 1);
        detailsGrid.Children.Add(detailsStack);

        var titleRow = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto") };
        _templateBadgeBg = new Border
        {
            Background = Ui.Brush(_selected.Accent),
            CornerRadius = new CornerRadius(3),
            Padding = new Thickness(7, 3),
            Margin = new Thickness(0, 0, 10, 0),
            VerticalAlignment = VerticalAlignment.Center,
        };
        _templateBadge = new TextBlock { Text = _selected.Badge, FontSize = 10.5, FontWeight = FontWeight.Bold, Foreground = Brushes.White };
        _templateBadgeBg.Child = _templateBadge;
        titleRow.Children.Add(_templateBadgeBg);
        _templateName = new TextBlock { Text = _selected.Name, FontSize = 14.5, FontWeight = FontWeight.SemiBold, Foreground = Ui.Text, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
        Grid.SetColumn(_templateName, 1);
        titleRow.Children.Add(_templateName);
        _templateFramework = new TextBlock { Text = _selected.Framework, FontSize = 11.5, Foreground = Ui.TextMuted, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
        Grid.SetColumn(_templateFramework, 2);
        titleRow.Children.Add(_templateFramework);
        detailsStack.Children.Add(titleRow);
        _templateDescription = new TextBlock { Text = _selected.Description, FontSize = 12.5, Foreground = Ui.Brush("#C9C9CE"), TextWrapping = TextWrapping.Wrap, LineHeight = 19 };
        detailsStack.Children.Add(_templateDescription);
        detailsCard.Child = detailsGrid;
        right.Children.Add(detailsCard);

        var formScroll = new ScrollViewer { VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
        var form = new StackPanel { Spacing = 7, Margin = new Thickness(0, 0, 6, 0) };
        Grid.SetRow(formScroll, 1);
        formScroll.Content = form;
        right.Children.Add(formScroll);

        form.Children.Add(FieldLabel("Project name"));
        _nameBox = new TextBox { Text = "MyApp", Height = 30, FontSize = 13 };
        _nameBox.Classes.Add("vs");
        _nameBox.Watermark = "np. MyApp, MyLibrary, MyPlugin";
        form.Children.Add(_nameBox);

        form.Children.Add(FieldLabel("Location", topMargin: 8));
        var locationRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        _locationBox = new TextBox { Text = DefaultLocation(), Height = 30, FontSize = 12.5 };
        _locationBox.Classes.Add("vs");
        locationRow.Children.Add(_locationBox);
        var browse = Ui.TextButton("Browse...", Icons.OpenFolder, async () =>
        {
            var folder = await Dialogs.PickFolderAsync(this, "Select project location", _locationBox.Text);
            if (!string.IsNullOrWhiteSpace(folder)) { _locationBox.Text = folder; Validate(); }
        }, minWidth: 96);
        Grid.SetColumn(browse, 1);
        browse.Margin = new Thickness(8, 0, 0, 0);
        browse.Height = 30;
        locationRow.Children.Add(browse);
        form.Children.Add(locationRow);

        form.Children.Add(FieldLabel("Project folder preview", topMargin: 6));
        _errorText = new TextBlock { FontSize = 11.5, Foreground = Ui.TextMuted, TextWrapping = TextWrapping.Wrap };
        form.Children.Add(_errorText);

        var optionsLabel = FieldLabel("Options", topMargin: 8);
        form.Children.Add(optionsLabel);
        _gitCheck = new CheckBox { Content = "Create a new Git repository (git init, branch main)", IsChecked = true };
        form.Children.Add(_gitCheck);
        _refsCheck = new CheckBox { Content = "Add references from managed DLL folder", IsChecked = true };
        form.Children.Add(_refsCheck);

        _scpPanel = new StackPanel { Spacing = 6, Margin = new Thickness(0, 4, 0, 0) };
        _scpPanel.Children.Add(FieldLabel("Managed DLL folder"));
        var managedRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto") };
        _managedBox = new TextBox { Height = 30, FontSize = 12, Watermark = "…/SCPSL_Data/Managed" };
        _managedBox.Classes.Add("vs");
        managedRow.Children.Add(_managedBox);
        var locate = Ui.TextButton("Browse...", null, async () =>
        {
            var folder = await Dialogs.PickFolderAsync(this, "Select SCPSL_Data/Managed folder", _managedBox.Text);
            if (!string.IsNullOrWhiteSpace(folder)) { _managedBox.Text = folder; UpdateManagedStatus(); }
        });
        locate.Margin = new Thickness(6, 0, 0, 0);
        locate.Height = 30;
        Grid.SetColumn(locate, 1);
        managedRow.Children.Add(locate);
        var detect = Ui.TextButton("Auto-detect", Icons.Search, () =>
        {
            var folder = ScpReferenceService.AutoDetectServerManagedFolder(_managedBox.Text);
            if (folder != null) _managedBox.Text = folder;
            UpdateManagedStatus();
        });
        detect.Margin = new Thickness(6, 0, 0, 0);
        detect.Height = 30;
        Grid.SetColumn(detect, 2);
        managedRow.Children.Add(detect);
        _scpPanel.Children.Add(managedRow);
        _managedStatus = new TextBlock { FontSize = 11.5, TextWrapping = TextWrapping.Wrap };
        _scpPanel.Children.Add(_managedStatus);
        _deployHint = new TextBlock { FontSize = 11.5, Foreground = Ui.TextMuted, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) };
        _scpPanel.Children.Add(_deployHint);
        form.Children.Add(_scpPanel);

        SetBody(body);

        // Footer
        var footer = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto") };
        var hint = new TextBlock { Text = "The project will be created with .sln, .csproj, .gitignore and README.", FontSize = 11.5, Foreground = Ui.TextMuted, VerticalAlignment = VerticalAlignment.Center };
        footer.Children.Add(hint);
        var cancel = Ui.TextButton("Cancel", null, () => Close(), minWidth: 86);
        Grid.SetColumn(cancel, 1);
        cancel.Margin = new Thickness(0, 0, 8, 0);
        footer.Children.Add(cancel);
        _createButton = Ui.TextButton("Create", Icons.Add, Create, "dialog-primary", minWidth: 100);
        Grid.SetColumn(_createButton, 2);
        footer.Children.Add(_createButton);
        SetFooter(footer);

        _templateList.SelectionChanged += (_, _) =>
        {
            if (_templateList.SelectedItem is TemplateDefinition t)
            {
                _selected = t;
                UpdateTemplateDetails();
            }
        };
        _templateList.SelectedItem = _selected;
        _nameBox.TextChanged += (_, _) => Validate();
        _locationBox.TextChanged += (_, _) => Validate();
        _refsCheck.IsCheckedChanged += (_, _) => { UpdateScpVisibility(); Validate(); };
        _managedBox.TextChanged += (_, _) => UpdateManagedStatus();
        _nameBox.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { Create(); e.Handled = true; }
        };

        var detected = ScpReferenceService.AutoDetectServerManagedFolder(settings.ServerManagedFolder);
        if (detected != null) _managedBox.Text = detected;
        else if (!string.IsNullOrWhiteSpace(settings.ServerManagedFolder)) _managedBox.Text = settings.ServerManagedFolder;

        UpdateTemplateDetails();
        UpdateScpVisibility();
        UpdateManagedStatus();
        Validate();
    }

    private static TextBlock FieldLabel(string text, double topMargin = 0) => new()
    {
        Text = text,
        FontSize = 11.5,
        Foreground = Ui.Brush("#C8C8C8"),
        Margin = new Thickness(0, topMargin, 0, 0),
    };

    private string DefaultLocation()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var projects = Path.Combine(home, "Projects");
        return Directory.Exists(projects) ? projects : home;
    }

    private Control BuildTemplateRow(TemplateDefinition t)
    {
        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("4,Auto,*,Auto"),
            Height = 52,
            Margin = new Thickness(0, 0, 0, 2),
        };
        var accent = new Border { Background = Ui.Brush(t.Accent), CornerRadius = new CornerRadius(2), Width = 3, Margin = new Thickness(2, 8, 0, 8) };
        grid.Children.Add(accent);
        var badgeBg = new Border
        {
            Background = Ui.Brush(t.Accent),
            CornerRadius = new CornerRadius(3),
            Width = 38,
            Height = 26,
            Margin = new Thickness(10, 0, 9, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock { Text = t.Badge, FontSize = 8.5, FontWeight = FontWeight.Bold, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
        };
        Grid.SetColumn(badgeBg, 1);
        grid.Children.Add(badgeBg);
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 2 };
        text.Children.Add(new TextBlock { Text = t.Name, FontSize = 12.5, Foreground = Ui.Text, TextTrimming = TextTrimming.CharacterEllipsis });
        text.Children.Add(new TextBlock { Text = t.Framework, FontSize = 10.5, Foreground = Ui.TextMuted });
        Grid.SetColumn(text, 2);
        grid.Children.Add(text);
        return grid;
    }

    private void UpdateTemplateDetails()
    {
        _templateName.Text = _selected.Name;
        _templateFramework.Text = _selected.Framework;
        _templateDescription.Text = _selected.Description;
        _templateAccent.Background = Ui.Brush(_selected.Accent);
        _templateBadgeBg.Background = Ui.Brush(_selected.Accent);
        _templateBadge.Text = _selected.Badge;
        UpdateScpVisibility();
        UpdateManagedStatus();
        Validate();
    }

    private void UpdateScpVisibility()
    {
        var scp = _selected.IsScp;
        _refsCheck.IsVisible = scp;
        _scpPanel.IsVisible = scp && _refsCheck.IsChecked == true;
    }

    private void UpdateManagedStatus()
    {
        var folder = _managedBox.Text?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(folder))
        {
            _managedStatus.Text = "Not detected automatically. Locate the Managed folder or leave empty to add references later.";
            _managedStatus.Foreground = Ui.Warning;
        }
        else if (ScpReferenceService.IsManagedFolder(folder))
        {
            _managedStatus.Text = "✓ Managed folder found (Assembly-CSharp.dll). References will be added automatically.";
            _managedStatus.Foreground = Ui.Success;
        }
        else
        {
            _managedStatus.Text = "⚠ This folder does not contain Assembly-CSharp.dll — server references will not be added.";
            _managedStatus.Foreground = Ui.Warning;
        }

        var deploy = ScpReferenceService.GuessDeployFolder(_selected.IsExiled);
        if (_selected.IsScp)
        {
            _deployHint.Text = deploy != null
                ? $"Deploy (F5): {deploy}"
                : "Deploy (F5): output folder will be selected on first deploy.";
        }
    }

    private void Validate()
    {
        if (_createButton == null || _errorText == null) return;
        var name = _nameBox.Text?.Trim() ?? string.Empty;
        var location = _locationBox.Text?.Trim() ?? string.Empty;
        string? error = null;
        string? preview = null;

        if (string.IsNullOrWhiteSpace(name)) error = "Enter a project name.";
        else if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || name.IndexOfAny(new[] { '/', '\\', ':', '*', '?', '"', '<', '>', '|' }) >= 0) error = "Nazwa projektu zawiera niedozwolone znaki.";
        else if (string.IsNullOrWhiteSpace(location)) error = "Choose a project location folder.";
        else if (location.IndexOfAny(Path.GetInvalidPathChars()) >= 0) error = "The location path is invalid.";
        else
        {
            try
            {
                var target = Path.Combine(location, name);
                preview = "Projekt: " + target;
                if (Directory.Exists(target) && Directory.EnumerateFileSystemEntries(target).Any())
                    error = $"Folder '{target}' already exists and is not empty.";
            }
            catch (Exception ex)
            {
                error = ex.Message;
            }
        }

        _errorText.Text = error ?? preview ?? string.Empty;
        _errorText.Foreground = error != null ? Ui.Error : Ui.TextMuted;
        _createButton.IsEnabled = error == null;
    }

    private void Create()
    {
        Validate();
        if (!_createButton.IsEnabled) return;
        var request = new NewProjectRequest(
            _selected,
            _nameBox.Text!.Trim(),
            _locationBox.Text!.Trim(),
            _gitCheck.IsChecked == true,
            _selected.IsScp && _refsCheck.IsChecked == true,
            string.IsNullOrWhiteSpace(_managedBox.Text) ? null : _managedBox.Text!.Trim());
        Close(request);
    }

    protected override void OnDialogOpened()
    {
        _nameBox.Focus();
        _nameBox.SelectAll();
    }
}

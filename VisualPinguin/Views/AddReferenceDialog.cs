using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using VisualPinguin.Models;
using VisualPinguin.Services;
using VisualPinguin.Styles;

namespace VisualPinguin.Views;

/// <summary>
/// Visual Studio style "Add Reference" dialog with Assemblies / Projects / COM / Browse / Recent tabs.
/// Mutates the supplied ProjectInfo (and csproj) directly and returns the number of added references.
/// </summary>
public sealed class AddReferenceDialog : DialogWindow
{
    private enum RefTab { Assemblies, Projects, Com, Browse, Recent }

    private sealed class CandidateRow
    {
        public string Key = string.Empty;
        public string Name = string.Empty;
        public string Path = string.Empty;
        public string Version = string.Empty;
        public string Source = string.Empty;
        public string Description = string.Empty;
        public bool IsPackage;
        public string? PackageId;
        public string? PackageVersion;
        public bool Existing;
        public bool Missing;
        public string SearchText = string.Empty;
    }

    private readonly ProjectInfo _project;
    private readonly AppSettings _settings;
    private readonly IReadOnlyList<ProjectInfo> _solutionProjects;
    private readonly List<ProjectInfo> _externalProjects;
    private readonly Func<Task<string?>> _locateManagedFolder;

    private readonly List<Button> _tabButtons = new();
    private readonly TextBlock _projectLabel;
    private readonly TextBox _searchBox;
    private readonly ComboBox _sourceFilter;
    private readonly Button _browseFilesButton;
    private readonly Button _browseProjectButton;
    private readonly Border _banner;
    private readonly TextBlock _bannerText;
    private readonly Button _locateButton;
    private readonly ListBox _list;
    private readonly TextBlock _emptyText;
    private readonly Border _detailsHost;
    private readonly TextBlock _statusText;
    private readonly Button _addButton;
    private readonly Button _clearRecentButton;

    private readonly List<AssemblyCandidate> _browsedAssemblies = new();
    private readonly Dictionary<string, CandidateRow> _checked = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<CandidateRow> _currentRows = new();

    private RefTab _tab = RefTab.Assemblies;
    private string _managedFolder;
    private bool _applying;

    public AddReferenceDialog(
        ProjectInfo project,
        IReadOnlyList<ProjectInfo> allSolutionProjects,
        AppSettings settings,
        string? managedFolder,
        Func<Task<string?>> locateManagedFolder)
        : base("Add Reference", 900, 640, resizable: true)
    {
        _project = project;
        _settings = settings;
        _solutionProjects = allSolutionProjects;
        _externalProjects = new List<ProjectInfo>();
        _locateManagedFolder = locateManagedFolder;
        _managedFolder = managedFolder ?? string.Empty;

        var body = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,Auto,Auto,Auto,*,Auto"),
            Margin = new Thickness(18, 12, 18, 10),
        };

        // Header
        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(2, 0, 2, 10) };
        var headerStack = new StackPanel { Spacing = 2 };
        headerStack.Children.Add(new TextBlock { Text = "Reference Manager", FontSize = 17, FontWeight = FontWeight.SemiBold, Foreground = Ui.Text });
        headerStack.Children.Add(new TextBlock { Text = "Select assemblies, NuGet packages or projects to add as references.", FontSize = 12, Foreground = Ui.TextMuted });
        header.Children.Add(headerStack);
        _projectLabel = new TextBlock
        {
            Text = $"Project: {project.Name}  ({project.TargetFramework})",
            FontSize = 11.5,
            Foreground = Ui.Brush("#4FC1FF"),
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(0, 0, 2, 2),
        };
        Grid.SetColumn(_projectLabel, 1);
        header.Children.Add(_projectLabel);
        body.Children.Add(header);

        // Tabs
        var tabStrip = new Border
        {
            BorderBrush = Ui.Border,
            BorderThickness = new Thickness(0, 0, 0, 1),
            Margin = new Thickness(-18, 0, -18, 0),
            Padding = new Thickness(18, 0, 18, 0),
            Background = Ui.Panel,
        };
        var tabPanel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2 };
        foreach (var (tab, label) in new[]
                 {
                     (RefTab.Assemblies, "Assemblies"),
                     (RefTab.Projects, "Projects"),
                     (RefTab.Com, "COM"),
                     (RefTab.Browse, "Browse"),
                     (RefTab.Recent, "Recent"),
                 })
        {
            var button = BuildTabButton(tab, label);
            _tabButtons.Add(button);
            tabPanel.Children.Add(button);
        }
        tabStrip.Child = tabPanel;
        Grid.SetRow(tabStrip, 1);
        body.Children.Add(tabStrip);

        // Toolbar
        var toolbar = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto,Auto"), Margin = new Thickness(0, 10, 0, 8) };
        _searchBox = new TextBox { Watermark = "Search assemblies, packages, projects…", Height = 30 };
        _searchBox.Classes.Add("vs");
        toolbar.Children.Add(_searchBox);
        _sourceFilter = new ComboBox
        {
            Width = 155,
            ItemsSource = new[] { "All sources", "SCP:SL server", "NuGet package" },
            SelectedIndex = 0,
            Margin = new Thickness(8, 0, 0, 0),
        };
        _sourceFilter.Classes.Add("vs");
        Grid.SetColumn(_sourceFilter, 1);
        toolbar.Children.Add(_sourceFilter);
        _browseFilesButton = Ui.TextButton("Browse...", Icons.OpenFolder, BrowseFiles, minWidth: 94);
        _browseFilesButton.Margin = new Thickness(8, 0, 0, 0);
        _browseFilesButton.Height = 30;
        Grid.SetColumn(_browseFilesButton, 2);
        toolbar.Children.Add(_browseFilesButton);
        _browseProjectButton = Ui.TextButton("Add .csproj...", Icons.OpenFolder, BrowseProjects, minWidth: 118);
        _browseProjectButton.Margin = new Thickness(8, 0, 0, 0);
        _browseProjectButton.Height = 30;
        Grid.SetColumn(_browseProjectButton, 2);
        toolbar.Children.Add(_browseProjectButton);
        _clearRecentButton = Ui.TextButton("Clear recent", Icons.Delete, ClearRecent, minWidth: 100);
        _clearRecentButton.Margin = new Thickness(8, 0, 0, 0);
        _clearRecentButton.Height = 30;
        Grid.SetColumn(_clearRecentButton, 2);
        toolbar.Children.Add(_clearRecentButton);
        Grid.SetRow(toolbar, 2);
        body.Children.Add(toolbar);

        // Managed folder banner
        _banner = new Border
        {
            Background = Ui.Brush("#1B2A38"),
            BorderBrush = Ui.Brush("#2A4A63"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(2),
            Padding = new Thickness(10, 5, 6, 5),
            Margin = new Thickness(0, 0, 0, 8),
        };
        var bannerGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        _bannerText = new TextBlock { FontSize = 11.5, Foreground = Ui.Brush("#B8D4EA"), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        bannerGrid.Children.Add(_bannerText);
        _locateButton = Ui.TextButton("Locate server folder...", Icons.FolderOpen, LocateFolder, minWidth: 150);
        _locateButton.Margin = new Thickness(8, 0, 0, 0);
        Grid.SetColumn(_locateButton, 1);
        bannerGrid.Children.Add(_locateButton);
        _banner.Child = bannerGrid;
        Grid.SetRow(_banner, 3);
        body.Children.Add(_banner);

        // Main area: list + details
        var main = new Grid { ColumnDefinitions = new ColumnDefinitions("*,8,272") };
        Grid.SetRow(main, 4);
        body.Children.Add(main);

        var listBorder = new Border
        {
            Background = Ui.Panel,
            BorderBrush = Ui.Border,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(2),
        };
        var listGrid = new Grid();
        _list = new ListBox
        {
            ItemTemplate = new FuncDataTemplate<CandidateRow>((row, _) => BuildCandidateRow(row)),
            Padding = new Thickness(0),
        };
        _list.Classes.Add("vs");
        _list.SelectionChanged += (_, _) => UpdateDetails();
        _list.DoubleTapped += (_, e) =>
        {
            if (_list.SelectedItem is CandidateRow row && !row.Existing && !row.Missing)
            {
                ToggleRow(row);
                e.Handled = true;
            }
        };
        listGrid.Children.Add(_list);
        _emptyText = new TextBlock
        {
            FontSize = 12.5,
            Foreground = Ui.TextMuted,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            TextAlignment = TextAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(30),
            IsHitTestVisible = false,
        };
        listGrid.Children.Add(_emptyText);
        listBorder.Child = listGrid;
        main.Children.Add(listBorder);

        _detailsHost = new Border
        {
            Background = Ui.Panel,
            BorderBrush = Ui.Border,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(2),
            Padding = new Thickness(14, 12),
        };
        Grid.SetColumn(_detailsHost, 2);
        main.Children.Add(_detailsHost);
        SetDetailsPlaceholder();

        // Footer
        var footer = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto"), Margin = new Thickness(0, 10, 0, 0) };
        _statusText = new TextBlock { FontSize = 11.5, Foreground = Ui.TextMuted, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        footer.Children.Add(_statusText);
        var cancel = Ui.TextButton("Cancel", null, () => Close(), minWidth: 84);
        cancel.Margin = new Thickness(0, 0, 8, 0);
        Grid.SetColumn(cancel, 1);
        footer.Children.Add(cancel);
        _addButton = Ui.TextButton("Add", null, AddSelected, "dialog-primary", minWidth: 100);
        Grid.SetColumn(_addButton, 2);
        footer.Children.Add(_addButton);
        Grid.SetRow(footer, 5);
        body.Children.Add(footer);

        SetBody(body);

        _searchBox.TextChanged += (_, _) => RefreshList();
        _sourceFilter.SelectionChanged += (_, _) => RefreshList();
        SelectTab(RefTab.Assemblies);
    }

    private Button BuildTabButton(RefTab tab, string label)
    {
        var button = new Button
        {
            Content = new TextBlock { Text = label, FontSize = 12.5 },
            Padding = new Thickness(14, 8, 14, 8),
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0, 0, 0, 2),
            BorderBrush = Brushes.Transparent,
            CornerRadius = new CornerRadius(0),
            MinHeight = 34,
        };
        button.Click += (_, _) => SelectTab(tab);
        return button;
    }

    private void SelectTab(RefTab tab)
    {
        _tab = tab;
        for (var i = 0; i < _tabButtons.Count; i++)
        {
            var active = i == (int)tab;
            var b = _tabButtons[i];
            b.BorderBrush = active ? Ui.Accent : Brushes.Transparent;
            if (b.Content is TextBlock tb)
            {
                tb.Foreground = active ? Ui.Text : Ui.TextMuted;
                tb.FontWeight = active ? FontWeight.SemiBold : FontWeight.Normal;
            }
        }

        var assemblies = tab == RefTab.Assemblies;
        _sourceFilter.IsVisible = assemblies;
        _banner.IsVisible = assemblies;
        _browseFilesButton.IsVisible = tab == RefTab.Browse;
        _browseProjectButton.IsVisible = tab == RefTab.Projects;
        _clearRecentButton.IsVisible = tab == RefTab.Recent;
        _searchBox.Watermark = tab switch
        {
            RefTab.Assemblies => "Search assemblies and NuGet packages…",
            RefTab.Projects => "Search projects…",
            RefTab.Com => "Search COM components…",
            RefTab.Browse => "Search browsed DLL files…",
            _ => "Search recent references…",
        };
        RefreshList();
        UpdateBanner();
    }

    private void UpdateBanner()
    {
        if (ScpReferenceService.IsManagedFolder(_managedFolder))
        {
            _bannerText.Text = "SCP:SL server: " + _managedFolder;
            _banner.Background = Ui.Brush("#1B2A38");
            _banner.BorderBrush = Ui.Brush("#2A4A63");
            _bannerText.Foreground = Ui.Brush("#B8D4EA");
        }
        else
        {
            _bannerText.Text = "No SCP:SL Managed folder detected. NuGet packages are available; locate the folder manually to add server DLLs.";
            _banner.Background = Ui.Brush("#3A2F1B");
            _banner.BorderBrush = Ui.Brush("#6B5522");
            _bannerText.Foreground = Ui.Brush("#F0D9A0");
        }
    }

    private static string BadgeForRow(CandidateRow row)
    {
        if (row.IsPackage) return "NuGet";
        if (row.Path.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase)) return "C#";
        return "DLL";
    }

    private static string BadgeColorForRow(CandidateRow row)
    {
        if (row.IsPackage) return "#7A3FA8";
        if (row.Path.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase)) return "#5B2D82";
        return "#0E639C";
    }

    private Control BuildCandidateRow(CandidateRow row)
    {
        if (row is null) return new Border { Height = 46 };
        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,Auto,*,Auto"),
            Height = 46,
            Background = Brushes.Transparent,
        };
        var check = new CheckBox
        {
            IsChecked = _checked.ContainsKey(row.Key),
            IsEnabled = !row.Existing && !row.Missing,
            Margin = new Thickness(10, 0, 4, 0),
            VerticalAlignment = VerticalAlignment.Center,
            MinWidth = 0,
            Padding = new Thickness(0),
        };
        ToolTip.SetTip(check, row.Existing ? "Already referenced" : row.Missing ? "File not found" : "Include this reference");
        check.IsCheckedChanged += (_, _) =>
        {
            if (!check.IsEnabled) return;
            if (check.IsChecked == true) _checked[row.Key] = row;
            else _checked.Remove(row.Key);
            UpdateAddButton();
        };
        grid.Children.Add(check);

        var badge = new Border
        {
            Background = Ui.Brush(BadgeColorForRow(row)),
            CornerRadius = new CornerRadius(3),
            Width = 42,
            Height = 22,
            Margin = new Thickness(4, 0, 9, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock
            {
                Text = BadgeForRow(row),
                FontSize = 8.5,
                FontWeight = FontWeight.Bold,
                Foreground = Brushes.White,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            },
        };
        Grid.SetColumn(badge, 1);
        grid.Children.Add(badge);

        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 1 };
        var name = new TextBlock
        {
            Text = row.Name,
            FontSize = 12.5,
            Foreground = row.Existing || row.Missing ? Ui.TextMuted : Ui.Text,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        text.Children.Add(name);
        var subtitle = new TextBlock
        {
            Text = row.Missing ? "File not found — " + row.Path : row.Description,
            FontSize = 10.5,
            Foreground = row.Missing ? Ui.Warning : Ui.TextMuted,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        text.Children.Add(subtitle);
        Grid.SetColumn(text, 2);
        grid.Children.Add(text);

        var right = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(8, 0, 12, 0), Spacing = 1 };
        if (!string.IsNullOrWhiteSpace(row.Version))
            right.Children.Add(new TextBlock { Text = row.Version, FontSize = 10.5, Foreground = Ui.TextMuted, HorizontalAlignment = HorizontalAlignment.Right });
        if (row.Existing)
            right.Children.Add(new TextBlock { Text = "Referenced", FontSize = 10.5, Foreground = Ui.Success, HorizontalAlignment = HorizontalAlignment.Right });
        Grid.SetColumn(right, 3);
        grid.Children.Add(right);
        return grid;
    }

    private void ToggleRow(CandidateRow row)
    {
        if (row.Existing || row.Missing) return;
        if (_checked.ContainsKey(row.Key)) _checked.Remove(row.Key);
        else _checked[row.Key] = row;
        RefreshList(keepSelectionKey: row.Key);
    }

    private void RefreshList(string? keepSelectionKey = null)
    {
        var selectedKey = keepSelectionKey ?? (_list.SelectedItem as CandidateRow)?.Key;
        var query = _searchBox.Text?.Trim() ?? string.Empty;
        var source = _sourceFilter.SelectedItem as string ?? "All sources";

        IEnumerable<CandidateRow> rows = _tab switch
        {
            RefTab.Assemblies => BuildAssemblyRows(),
            RefTab.Projects => BuildProjectRows(),
            RefTab.Com => Array.Empty<CandidateRow>(),
            RefTab.Browse => BuildBrowseRows(),
            RefTab.Recent => BuildRecentRows(),
            _ => Array.Empty<CandidateRow>(),
        };

        if (_tab == RefTab.Assemblies && source != "All sources")
            rows = rows.Where(r => r.Source == source);
        if (query.Length > 0)
            rows = rows.Where(r => r.SearchText.Contains(query, StringComparison.OrdinalIgnoreCase));

        var ordered = rows.ToList();
        _list.ItemsSource = null;
        _currentRows.Clear();
        _currentRows.AddRange(ordered);
        _list.ItemsSource = _currentRows;

        if (selectedKey != null)
        {
            var match = _currentRows.FirstOrDefault(r => r.Key.Equals(selectedKey, StringComparison.OrdinalIgnoreCase));
            if (match != null) _list.SelectedItem = match;
        }
        if (_list.SelectedItem == null && _currentRows.Count > 0)
            _list.SelectedIndex = 0;

        _emptyText.IsVisible = _currentRows.Count == 0;
        _emptyText.Text = _tab switch
        {
            RefTab.Assemblies when query.Length > 0 => $"No results for \"{query}\".",
            RefTab.Assemblies when source != "All sources" => "No references in the selected source.",
            RefTab.Assemblies => "No assemblies available. Locate a managed folder or add a NuGet package.",
            RefTab.Projects => "No other projects. Use \"Add .csproj...\" to add a project reference from disk.",
            RefTab.Com => "COM is a Windows technology. No COM components are registered on Linux.",
            RefTab.Browse => "Click \"Browse...\" to select .dll files from disk.",
            RefTab.Recent => "No recent references. Added DLLs will appear here.",
            _ => string.Empty,
        };
        UpdateDetails();
        UpdateAddButton();
    }

    private IEnumerable<CandidateRow> BuildAssemblyRows()
    {
        var candidates = ScpReferenceService.GetCandidates(_project, _managedFolder);
        foreach (var c in candidates)
        {
            if (c.IsPackage)
            {
                var key = "pkg:" + c.PackageId;
                yield return new CandidateRow
                {
                    Key = key,
                    Name = c.Name,
                    Version = c.Version,
                    Source = c.Source,
                    Description = c.Description,
                    IsPackage = true,
                    PackageId = c.PackageId,
                    PackageVersion = c.PackageVersion,
                    Existing = _project.HasPackage(c.PackageId ?? c.Name),
                    SearchText = $"{c.Name} {c.Version} {c.Description} {c.Source} {c.PackageId}",
                };
            }
            else
            {
                var key = "asm:" + c.Path;
                var exists = _project.HasAssembly(c.Name) || _project.References.Any(r => r.Kind == ReferenceKind.Assembly && string.Equals(r.HintPath, c.Path, StringComparison.OrdinalIgnoreCase));
                yield return new CandidateRow
                {
                    Key = key,
                    Name = c.Name,
                    Path = c.Path,
                    Version = c.Version,
                    Source = c.Source,
                    Description = c.Description + (c.Recommended ? "  ★ recommended" : string.Empty),
                    Existing = exists,
                    SearchText = $"{c.Name} {c.Version} {c.Description} {c.Source} {c.Path}",
                };
            }
        }
    }

    private IEnumerable<CandidateRow> BuildProjectRows()
    {
        var projects = _solutionProjects.Where(p => !p.CsprojPath.Equals(_project.CsprojPath, StringComparison.OrdinalIgnoreCase))
            .Concat(_externalProjects.Where(e => !_solutionProjects.Any(p => p.CsprojPath.Equals(e.CsprojPath, StringComparison.OrdinalIgnoreCase))))
            .Where(p => !p.CsprojPath.Equals(_project.CsprojPath, StringComparison.OrdinalIgnoreCase));
        foreach (var p in projects)
        {
            var full = Path.GetFullPath(p.CsprojPath);
            var key = "proj:" + full;
            var exists = _project.References.Any(r => r.Kind == ReferenceKind.Project &&
                !string.IsNullOrEmpty(r.HintPath) && string.Equals(Path.GetFullPath(r.HintPath!), full, StringComparison.OrdinalIgnoreCase));
            yield return new CandidateRow
            {
                Key = key,
                Name = p.Name,
                Path = full,
                Version = p.TargetFramework,
                Source = "Project",
                Description = $"{p.TargetFramework} · {p.OutputType} · project reference",
                SearchText = $"{p.Name} {full} {p.TargetFramework} {p.OutputType}",
                Existing = exists,
            };
        }
    }

    private IEnumerable<CandidateRow> BuildBrowseRows()
    {
        foreach (var file in _browsedAssemblies)
        {
            var full = Path.GetFullPath(file.Path);
            var key = "asm:" + full;
            var exists = _project.HasAssembly(file.Name) || _project.References.Any(r => r.Kind == ReferenceKind.Assembly && string.Equals(r.HintPath, full, StringComparison.OrdinalIgnoreCase));
            yield return new CandidateRow
            {
                Key = key,
                Name = file.Name,
                Path = full,
                Version = file.Version,
                Source = "Browse",
                Description = file.Description,
                SearchText = $"{file.Name} {file.Version} {full}",
                Existing = exists,
            };
        }
    }

    private IEnumerable<CandidateRow> BuildRecentRows()
    {
        foreach (var path in _settings.RecentReferences.ToList())
        {
            var full = path;
            try { full = Path.GetFullPath(path); } catch { }
            var name = Path.GetFileNameWithoutExtension(full);
            var missing = !File.Exists(full);
            var exists = !missing && (_project.HasAssembly(name) || _project.References.Any(r => r.Kind == ReferenceKind.Assembly && string.Equals(r.HintPath, full, StringComparison.OrdinalIgnoreCase)));
            yield return new CandidateRow
            {
                Key = "asm:" + full,
                Name = name,
                Path = full,
                Version = missing ? string.Empty : ScpReferenceService.TryGetVersion(full),
                Source = "Recent",
                Description = "Recent reference",
                SearchText = $"{name} {full}",
                Existing = exists,
                Missing = missing,
            };
        }
    }

    private void ToggleCheck(CandidateRow row, bool? value)
    {
        if (row.Existing || row.Missing) return;
        if (value == true) _checked[row.Key] = row;
        else _checked.Remove(row.Key);
        UpdateAddButton();
    }

    private void SetDetailsPlaceholder()
    {
        _detailsHost.Child = new TextBlock
        {
            Text = "Select an item from the list to see details.",
            FontSize = 12,
            Foreground = Ui.TextMuted,
            TextWrapping = TextWrapping.Wrap,
        };
    }

    private void UpdateDetails()
    {
        if (_list.SelectedItem is not CandidateRow row)
        {
            SetDetailsPlaceholder();
            return;
        }

        var panel = new StackPanel { Spacing = 6 };
        panel.Children.Add(new TextBlock { Text = "REFERENCE DETAILS", FontSize = 10, FontWeight = FontWeight.SemiBold, Foreground = Ui.TextMuted });
        var titleRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        var badge = new Border
        {
            Background = Ui.Brush(BadgeColorForRow(row)),
            CornerRadius = new CornerRadius(3),
            Padding = new Thickness(6, 2),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock { Text = BadgeForRow(row), FontSize = 9.5, FontWeight = FontWeight.Bold, Foreground = Brushes.White },
        };
        titleRow.Children.Add(badge);
        if (row.Existing)
        {
            titleRow.Children.Add(new Border
            {
                Background = Ui.Brush("#1E3A2A"),
                BorderBrush = Ui.Brush("#2F6B45"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(3),
                Padding = new Thickness(6, 1),
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock { Text = "Referenced", FontSize = 10, Foreground = Ui.Success },
            });
        }
        panel.Children.Add(titleRow);
        panel.Children.Add(new TextBlock { Text = row.Name, FontSize = 15, FontWeight = FontWeight.SemiBold, Foreground = Ui.Text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) });
        if (!string.IsNullOrWhiteSpace(row.Description))
            panel.Children.Add(new TextBlock { Text = row.Description, FontSize = 12, Foreground = Ui.Brush("#C9C9CE"), TextWrapping = TextWrapping.Wrap, LineHeight = 18 });
        panel.Children.Add(new Border { Height = 1, Background = Ui.Border, Margin = new Thickness(0, 4, 0, 4) });
        AddDetail(panel, "Source", row.Source);
        if (!string.IsNullOrWhiteSpace(row.Version)) AddDetail(panel, "Version", row.Version);
        if (row.IsPackage) AddDetail(panel, "Package", $"{row.PackageId} {row.PackageVersion}");
        AddDetail(panel, "Path", string.IsNullOrWhiteSpace(row.Path) ? $"NuGet package {row.PackageId}" : row.Path, wrap: true);
        if (row.Existing) AddDetail(panel, "Status", "Already referenced in this project.");
        if (row.Missing) AddDetail(panel, "Status", "File does not exist.");
        _detailsHost.Child = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    }

    private static void AddDetail(StackPanel panel, string label, string value, bool wrap = false)
    {
        panel.Children.Add(new TextBlock { Text = label.ToUpperInvariant(), FontSize = 10, FontWeight = FontWeight.SemiBold, Foreground = Ui.TextMuted, Margin = new Thickness(0, 4, 0, 0) });
        panel.Children.Add(new TextBlock
        {
            Text = value,
            FontSize = 12,
            Foreground = Ui.Text,
            TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap,
            TextTrimming = wrap ? TextTrimming.None : TextTrimming.CharacterEllipsis,
        });
    }

    private void UpdateAddButton()
    {
        _addButton.Content = _checked.Count > 0 ? $"Add ({_checked.Count})" : "Add";
        _addButton.IsEnabled = _checked.Count > 0 && !_applying;
    }

    private void SetStatus(string text, IBrush? brush = null)
    {
        _statusText.Text = text;
        _statusText.Foreground = brush ?? Ui.TextMuted;
    }

    private async void LocateFolder()
    {
        try
        {
            var folder = await _locateManagedFolder();
            if (!string.IsNullOrWhiteSpace(folder))
            {
                _managedFolder = folder;
                _settings.ServerManagedFolder = folder;
                SettingsService.Save(_settings);
                UpdateBanner();
                RefreshList();
                SetStatus(ScpReferenceService.IsManagedFolder(folder) ? "Znaleziono referencje serwera SCP:SL." : "Wybrany folder nie zawiera Assembly-CSharp.dll.", ScpReferenceService.IsManagedFolder(folder) ? Ui.Success : Ui.Warning);
            }
        }
        catch (Exception ex)
        {
            SetStatus("Failed to select the folder: " + ex.Message, Ui.Error);
        }
    }

    private async void BrowseFiles()
    {
        var files = await Dialogs.PickOpenFilesAsync(this, "Select assembly files (.dll)", new[] { Dialogs.AssemblyFiles, Dialogs.AllFiles }, _project.Directory);
        if (files.Count == 0) return;
        foreach (var file in files)
        {
            var full = Path.GetFullPath(file);
            if (_browsedAssemblies.Any(a => a.Path.Equals(full, StringComparison.OrdinalIgnoreCase))) continue;
            _browsedAssemblies.Add(new AssemblyCandidate
            {
                Name = Path.GetFileNameWithoutExtension(full),
                Path = full,
                Version = ScpReferenceService.TryGetVersion(full),
                Source = "Browse",
                Description = "Assembly browsed from disk",
            });
            var key = "asm:" + full;
            var name = Path.GetFileNameWithoutExtension(full);
            if (!_project.HasAssembly(name))
            {
                var row = new CandidateRow { Key = key, Name = name, Path = full, Source = "Browse" };
                _checked[key] = row;
            }
        }
        RefreshList();
        SetStatus($"Selected {_checked.Count} reference(s) to add.", Ui.TextMuted);
    }

    private async void BrowseProjects()
    {
        var files = await Dialogs.PickOpenFilesAsync(this, "Select C# project (.csproj)", new[] { new FilePickerFileType("C# project") { Patterns = new[] { "*.csproj" } } }, _project.Directory, allowMultiple: false);
        if (files.Count == 0) return;
        try
        {
            var other = ProjectService.LoadProject(files[0]);
            if (other.CsprojPath.Equals(_project.CsprojPath, StringComparison.OrdinalIgnoreCase))
            {
                SetStatus("A project cannot be added as a reference to itself.", Ui.Warning);
                return;
            }
            if (!_externalProjects.Any(p => p.CsprojPath.Equals(other.CsprojPath, StringComparison.OrdinalIgnoreCase)))
                _externalProjects.Add(other);
            RefreshList();
        }
        catch (Exception ex)
        {
            SetStatus("Failed to load the project: " + ex.Message, Ui.Error);
        }
    }

    private void ClearRecent()
    {
        _settings.RecentReferences.Clear();
        SettingsService.Save(_settings);
        RefreshList();
        SetStatus("Recent references cleared.", Ui.TextMuted);
    }

    private async void AddSelected()
    {
        if (_applying || _checked.Count == 0) return;
        _applying = true;
        UpdateAddButton();
        var added = 0;
        var skipped = 0;
        var errors = new List<string>();
        var toAdd = _checked.Values.ToList();

        foreach (var row in toAdd)
        {
            try
            {
                if (row.IsPackage && !string.IsNullOrWhiteSpace(row.PackageId))
                {
                    var changed = await ProjectService.AddPackageReferenceAsync(_project, row.PackageId!, row.PackageVersion ?? "1.0.0");
                    if (changed) added++; else skipped++;
                }
                else if (row.Path.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase) || row.Key.StartsWith("proj:"))
                {
                    var other = _solutionProjects.Concat(_externalProjects).FirstOrDefault(p => Path.GetFullPath(p.CsprojPath).Equals(Path.GetFullPath(row.Path), StringComparison.OrdinalIgnoreCase))
                                ?? ProjectService.LoadProject(row.Path);
                    var changed = await ProjectService.AddProjectReferenceAsync(_project, other);
                    if (changed) added++; else skipped++;
                }
                else
                {
                    var full = Path.GetFullPath(row.Path);
                    if (!File.Exists(full))
                    {
                        errors.Add($"{row.Name}: plik nie istnieje ({full})");
                        continue;
                    }
                    var name = Path.GetFileNameWithoutExtension(full);
                    var existedBefore = _project.HasAssembly(name);
                    var changed = await ProjectService.AddAssemblyReferenceAsync(_project, name, full, copyLocal: false);
                    if (changed || !existedBefore) { added++; SettingsService.AddRecentReference(_settings, full); }
                    else skipped++;
                }
            }
            catch (Exception ex)
            {
                errors.Add($"{row.Name}: {ex.Message}");
            }
        }

        _applying = false;
        UpdateAddButton();

        if (errors.Count > 0)
        {
            SetStatus($"Added {added}, skipped {skipped}, errors {errors.Count}: {errors[0]}", Ui.Error);
            if (added == 0) return;
        }

        if (added > 0)
        {
            Close(added);
            return;
        }

        SetStatus(skipped > 0 ? "All selected references are already added to this project." : "No references were added.", Ui.Warning);
        RefreshList();
    }

    protected override void OnDialogOpened()
    {
        Dispatcher.UIThread.Post(() => _searchBox.Focus());
    }
}

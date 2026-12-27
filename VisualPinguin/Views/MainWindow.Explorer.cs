using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using VisualPinguin.Models;
using VisualPinguin.Services;
using VisualPinguin.Styles;

namespace VisualPinguin.Views;

public partial class MainWindow
{
    // Solution Explorer state
    private GitIgnoreMatcher _ignore = GitIgnoreMatcher.Load(Environment.CurrentDirectory);
    private readonly HashSet<string> _expanded = new(StringComparer.Ordinal);
    private readonly List<TreeRow> _treeRows = new();
    private TreeRow? _selectedTreeRow;
    private string? _selectedExplorerRowId;
    private string _explorerFilter = string.Empty;
    private bool _suppressExplorerSelection;

    private ListBox? _explorerList;
    private TextBox? _explorerSearch;
    private TextBlock? _explorerSummary;
    private Button? _explorerEyeButton;

    private const string SolutionId = "sln";
    private const string SolutionItemsId = "slnitems";

    private static string ProjectRowId(ProjectInfo p) => "proj:" + p.CsprojPath;
    private static string DepsRowId(ProjectInfo p) => "deps:" + p.CsprojPath;
    private static string DepGroupRowId(ProjectInfo p, ReferenceKind kind) => "depgroup:" + p.CsprojPath + ":" + kind;
    private static string RefRowId(ProjectInfo p, ReferenceInfo r) => "ref:" + p.CsprojPath + ":" + r.Kind + ":" + r.Name;
    private static string PropsRowId(ProjectInfo p) => "props:" + p.CsprojPath;
    private static string DirRowId(string path) => "dir:" + path;
    private static string FileRowId(string path) => "file:" + path;

    // =====================================================================
    // Panel construction
    // =====================================================================

    private Control BuildExplorerPanel()
    {
        var grid = new Grid { RowDefinitions = new RowDefinitions("32,36,*,26"), Background = Ui.Panel };

        // Header
        var header = new Border
        {
            Background = Ui.PanelAlt,
            BorderBrush = Ui.Border,
            BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(10, 0, 4, 0),
        };
        var headerGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        headerGrid.Children.Add(new TextBlock
        {
            Text = "SOLUTION EXPLORER",
            FontSize = 10.5,
            FontWeight = FontWeight.SemiBold,
            Foreground = Ui.Brush("#C8C8C8"),
            VerticalAlignment = VerticalAlignment.Center,
        });
        var headerButtons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Spacing = 0 };
        _explorerEyeButton = MakeExplorerHeaderButton(Icons.Eye, "Show files ignored by .gitignore (dimmed)", () =>
        {
            _settings.ShowIgnoredFiles = !_settings.ShowIgnoredFiles;
            SettingsService.Save(_settings);
            if (_miShowIgnored != null) _miShowIgnored.IsChecked = _settings.ShowIgnoredFiles;
            UpdateExplorerEyeIcon();
            RebuildExplorer(keepSelection: true);
            SetStatus(_settings.ShowIgnoredFiles ? "Showing files ignored by .gitignore" : "Hiding files ignored by .gitignore");
        });
        headerButtons.Children.Add(_explorerEyeButton);
        headerButtons.Children.Add(MakeExplorerHeaderButton(Icons.Refresh, "Refresh Solution Explorer", () =>
        {
            RefreshIgnoreState();
            RebuildExplorer(keepSelection: true);
        }));
        headerButtons.Children.Add(MakeExplorerHeaderButton(Icons.Restore, "Collapse All", CollapseAllExplorer));
        Grid.SetColumn(headerButtons, 1);
        headerGrid.Children.Add(headerButtons);
        header.Child = headerGrid;
        grid.Children.Add(header);

        // Search box
        _explorerSearch = Ui.SearchBox("Search Solution Explorer", 26);
        _explorerSearch.Margin = new Thickness(7, 5, 7, 5);
        ToolTip.SetTip(_explorerSearch, "Filter files and references by name");
        _explorerSearch.TextChanged += (_, _) =>
        {
            var text = _explorerSearch.Text?.Trim() ?? string.Empty;
            if (text == _explorerFilter) return;
            _explorerFilter = text;
            RebuildExplorer(keepSelection: true);
        };
        Grid.SetRow(_explorerSearch, 1);
        grid.Children.Add(_explorerSearch);

        // Tree
        _explorerList = new ListBox
        {
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(0, 2, 0, 6),
            ItemTemplate = new FuncDataTemplate<TreeRow>((row, _) => BuildExplorerRow(row)),
        };
        _explorerList.Classes.Add("vs");
        _explorerList.SelectionChanged += (_, _) =>
        {
            if (_suppressExplorerSelection) return;
            if (_explorerList?.SelectedItem is TreeRow row)
            {
                _selectedTreeRow = row;
                _selectedExplorerRowId = row.Id;
            }
            else
            {
                _selectedTreeRow = null;
                _selectedExplorerRowId = null;
            }
            if (_activeRightTab == "properties") UpdatePropertiesPanel(_selectedTreeRow?.Tag, _selectedTreeRow);
        };
        _explorerList.DoubleTapped += (_, e) =>
        {
            if (_explorerList?.SelectedItem is TreeRow row)
            {
                ActivateExplorerRow(row);
                e.Handled = true;
            }
        };
        var listScroll = new ScrollViewer
        {
            Content = _explorerList,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        };
        Grid.SetRow(listScroll, 2);
        grid.Children.Add(listScroll);

        // Footer
        var footer = new Border
        {
            BorderBrush = Ui.Border,
            BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(9, 0, 8, 0),
            Background = Ui.Panel,
        };
        _explorerSummary = new TextBlock
        {
            Text = "No solution opened",
            FontSize = 10.5,
            Foreground = Ui.TextMuted,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        footer.Child = _explorerSummary;
        Grid.SetRow(footer, 3);
        grid.Children.Add(footer);

        UpdateExplorerEyeIcon();
        return grid;
    }

    private static Button MakeExplorerHeaderButton(string icon, string tip, Action onClick)
    {
        var btn = new Button
        {
            Content = Ui.Icon(icon, 13, "#C8C8C8"),
            Width = 24,
            Height = 24,
            Padding = new Thickness(0),
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            CornerRadius = new CornerRadius(2),
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
        };
        btn.Classes.Add("flat");
        ToolTip.SetTip(btn, tip);
        btn.Click += (_, _) => onClick();
        return btn;
    }

    private void UpdateExplorerEyeIcon()
    {
        if (_explorerEyeButton == null) return;
        _explorerEyeButton.Content = Ui.Icon(_settings.ShowIgnoredFiles ? Icons.Eye : Icons.EyeOff, 13, _settings.ShowIgnoredFiles ? "#4FC1FF" : "#C8C8C8");
    }

    private Control BuildExplorerRow(TreeRow row)
    {
        if (row is null) return new Border { Height = 23, Background = Brushes.Transparent };
        var root = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,Auto,Auto,*,Auto,Auto"),
            Height = 23,
            Background = Brushes.Transparent,
            Cursor = new Cursor(StandardCursorType.Arrow),
        };

        // Indent
        var indent = new Border { Width = 5 + row.Depth * 13 };
        root.Children.Add(indent);

        // Expand / collapse chevron
        if (row.HasChildren)
        {
            var chevron = new Button
            {
                Content = Ui.Icon(row.IsExpanded ? Icons.ChevronDown : Icons.ChevronRight, 13, "#B8B8B8"),
                Width = 17,
                Height = 21,
                Padding = new Thickness(0),
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                CornerRadius = new CornerRadius(2),
                HorizontalContentAlignment = HorizontalAlignment.Center,
                VerticalContentAlignment = VerticalAlignment.Center,
            };
            chevron.Classes.Add("flat");
            var captured = row;
            chevron.Click += (_, e) =>
            {
                ToggleExplorerRow(captured);
                e.Handled = true;
            };
            Grid.SetColumn(chevron, 1);
            root.Children.Add(chevron);
        }
        else
        {
            var spacer = new Border { Width = 17 };
            Grid.SetColumn(spacer, 1);
            root.Children.Add(spacer);
        }

        // Icon badge
        Control icon;
        if (!string.IsNullOrEmpty(row.Glyph))
        {
            var text = row.Glyph!;
            double fontSize = text.Length >= 3 ? 7 : text.Length == 2 ? 8 : 11;
            icon = new Border
            {
                Width = 17,
                Height = 16,
                CornerRadius = new CornerRadius(2),
                Background = Ui.Brush(row.GlyphBackground ?? "#3C3C44"),
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock
                {
                    Text = text,
                    FontSize = fontSize,
                    FontWeight = FontWeight.Bold,
                    Foreground = Ui.Brush(row.GlyphColor ?? "#FFFFFF"),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                },
            };
        }
        else if (!string.IsNullOrEmpty(row.IconData))
        {
            icon = new Border
            {
                Width = 17,
                Height = 17,
                VerticalAlignment = VerticalAlignment.Center,
                Child = Ui.Icon(row.IconData!, 15, row.IconColor ?? "#C8C8C8"),
            };
        }
        else
        {
            icon = new Border { Width = 17, Height = 17 };
        }
        icon.Margin = new Thickness(1, 0, 5, 0);
        Grid.SetColumn(icon, 2);
        root.Children.Add(icon);

        // Label
        var textColor = row.IsMuted || row.IsIgnored ? Ui.TextMuted : row.IsError ? Ui.Error : Ui.Text;
        var label = new TextBlock
        {
            Text = row.Text,
            FontSize = 12.5,
            Foreground = textColor,
            FontStyle = row.IsIgnored ? FontStyle.Italic : FontStyle.Normal,
            FontWeight = row.IsBold ? FontWeight.SemiBold : FontWeight.Normal,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        Grid.SetColumn(label, 3);
        root.Children.Add(label);

        if (!string.IsNullOrEmpty(row.Secondary))
        {
            var secondary = new TextBlock
            {
                Text = row.Secondary,
                FontSize = 10.5,
                Foreground = Ui.TextMuted,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(8, 0, 4, 0),
                TextTrimming = TextTrimming.CharacterEllipsis,
                MaxWidth = 86,
            };
            Grid.SetColumn(secondary, 4);
            root.Children.Add(secondary);
        }

        if (row.IsIgnored)
        {
            var ignoredBadge = new Border
            {
                Background = Ui.Brush("#332F2F35"),
                BorderBrush = Ui.Brush("#4A4A52"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(2),
                Padding = new Thickness(4, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 5, 0),
                Child = new TextBlock { Text = "ignored", FontSize = 9, Foreground = Ui.TextMuted },
            };
            ToolTip.SetTip(ignoredBadge, "This file/folder is ignored by .gitignore");
            Grid.SetColumn(ignoredBadge, 5);
            root.Children.Add(ignoredBadge);
        }

        if (row.Kind == TreeRowKind.File && _settings.ShowIgnoredFiles && row.IsIgnored)
            label.Opacity = 0.75;

        ToolTip.SetTip(root, BuildExplorerTooltip(row));
        if (row.Kind != TreeRowKind.Solution)
        {
            var captured = row;
            root.ContextMenu = BuildExplorerContextMenu(row);
            root.PointerPressed += (_, e) =>
            {
                if (e.GetCurrentPoint(root).Properties.IsRightButtonPressed && _explorerList != null)
                    _explorerList.SelectedItem = captured;
            };
            root.PointerEntered += (_, _) => root.Background = Ui.Brush("#2A2D2E");
            root.PointerExited += (_, _) => root.Background = Brushes.Transparent;
        }

        return root;
    }

    private static string BuildExplorerTooltip(TreeRow row)
    {
        var text = string.IsNullOrEmpty(row.FullPath) ? row.Text : row.FullPath;
        return row.IsIgnored ? text + "\n(ignored by .gitignore)" : text;
    }

    // =====================================================================
    // Tree building
    // =====================================================================

    private void RefreshIgnoreState()
    {
        try
        {
            var root = _solution?.RootDirectory;
            _ignore = GitIgnoreMatcher.Load(string.IsNullOrWhiteSpace(root) ? Environment.CurrentDirectory : root);
        }
        catch
        {
            _ignore = GitIgnoreMatcher.Load(Environment.CurrentDirectory);
        }
    }

    private void SeedExpandedState(ProjectInfo p)
    {
        _expanded.Add(ProjectRowId(p));
        _expanded.Add(DepsRowId(p));
        foreach (var kind in new[] { ReferenceKind.Package, ReferenceKind.Assembly, ReferenceKind.Project })
        {
            if (p.References.Any(r => r.Kind == kind))
                _expanded.Add(DepGroupRowId(p, kind));
        }
    }

    private void RebuildExplorer(bool keepSelection = true)
    {
        if (_explorerList == null) return;
        var filter = _explorerFilter;
        var rows = BuildExplorerTree(expandAll: false);
        if (filter.Length > 0)
            rows = FilterTree(rows, filter);

        _suppressExplorerSelection = true;
        _explorerList.ItemsSource = null;
        _treeRows.Clear();
        _treeRows.AddRange(rows);
        _explorerList.ItemsSource = _treeRows;
        TreeRow? restore = null;
        if (keepSelection && !string.IsNullOrEmpty(_selectedExplorerRowId))
            restore = _treeRows.FirstOrDefault(r => r.Id == _selectedExplorerRowId);
        _explorerList.SelectedItem = restore;
        _suppressExplorerSelection = false;

        if (restore != null)
        {
            _selectedTreeRow = restore;
        }
        else if (keepSelection)
        {
            _selectedTreeRow = null;
            _selectedExplorerRowId = null;
            if (_activeRightTab == "properties") UpdatePropertiesPanel(null, null);
        }

        UpdateExplorerSummary();
    }

    private void UpdateExplorerSummary()
    {
        if (_explorerSummary == null) return;
        if (_solution == null)
        {
            _explorerSummary.Text = "No solution opened";
            return;
        }
        var mode = _settings.ShowIgnoredFiles ? "ignored shown" : ".gitignore active";
        _explorerSummary.Text = $"{_treeRows.Count} rows  ·  {mode}";
    }

    private List<TreeRow> BuildExplorerTree(bool expandAll)
    {
        var rows = new List<TreeRow>();
        var sol = _solution;
        if (sol == null) return rows;

        bool IsExpanded(string id) => expandAll || _expanded.Contains(id);

        if (sol.IsFolderOnly)
        {
            var rootId = DirRowId(sol.RootDirectory);
            rows.Add(new TreeRow
            {
                Id = rootId,
                Text = sol.Name,
                Depth = 0,
                HasChildren = true,
                IsExpanded = true,
                Kind = TreeRowKind.Solution,
                FullPath = sol.RootDirectory,
                Tag = sol,
                IsBold = true,
                Glyph = "VP",
                GlyphBackground = "#00629B",
            });
            AddDirectoryChildren(sol.RootDirectory, 1, rows, IsExpanded, expandAll);
            return rows;
        }

        var projectDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in sol.Projects)
        {
            try { projectDirs.Add(Path.GetFullPath(p.Directory)); } catch { }
        }

        rows.Add(new TreeRow
        {
            Id = SolutionId,
            Text = sol.Name,
            Secondary = sol.Projects.Count == 1 ? "1 project" : $"{sol.Projects.Count} projects",
            Depth = 0,
            HasChildren = true,
            IsExpanded = IsExpanded(SolutionId),
            Kind = TreeRowKind.Solution,
            FullPath = sol.FilePath,
            Tag = sol,
            IsBold = true,
            Glyph = "VP",
            GlyphBackground = "#68217A",
        });

        if (!IsExpanded(SolutionId)) return rows;

        foreach (var p in sol.Projects)
            AddProjectRows(p, 1, rows, IsExpanded, expandAll);

        // Solution items: root files and any root folders not owned by a project.
        var solutionItems = new List<(string Path, bool IsDir)>();
        try
        {
            foreach (var entry in Directory.EnumerateFileSystemEntries(sol.RootDirectory).OrderBy(e => e, StringComparer.OrdinalIgnoreCase))
            {
                var name = Path.GetFileName(entry);
                if (name.Equals(".git", StringComparison.OrdinalIgnoreCase)) continue;
                var isDir = Directory.Exists(entry);
                if (isDir && projectDirs.Contains(Path.GetFullPath(entry))) continue;
                var ignored = IsIgnoredByGitIgnore(entry, isDir);
                if (ignored && !_settings.ShowIgnoredFiles && !expandAll) continue;
                solutionItems.Add((entry, isDir));
            }
        }
        catch
        {
        }

        if (solutionItems.Count > 0)
        {
            var itemsExpanded = IsExpanded(SolutionItemsId);
            rows.Add(new TreeRow
            {
                Id = SolutionItemsId,
                Text = "Solution Items",
                Secondary = solutionItems.Count.ToString(),
                Depth = 1,
                HasChildren = true,
                IsExpanded = itemsExpanded,
                Kind = TreeRowKind.Folder,
                FullPath = sol.RootDirectory,
                IconData = itemsExpanded ? Icons.FolderOpen : Icons.Folder,
                IconColor = "#DCB67A",
            });
            if (!itemsExpanded) return rows;

            foreach (var (path, isDir) in solutionItems)
            {
                var ignored = IsIgnoredByGitIgnore(path, isDir);
                if (isDir)
                {
                    AddDirectoryNode(path, 2, rows, IsExpanded, expandAll, ignored);
                }
                else
                {
                    rows.Add(CreateFileRow(path, 2, ignored));
                }
            }
        }

        return rows;
    }

    private void AddProjectRows(ProjectInfo p, int depth, List<TreeRow> rows, Func<string, bool> isExpanded, bool expandAll)
    {
        var projectId = ProjectRowId(p);
        var ignoredProject = IsIgnoredByGitIgnore(p.CsprojPath, false);
        rows.Add(new TreeRow
        {
            Id = projectId,
            Text = p.Name,
            Secondary = p.TargetFramework,
            Depth = depth,
            HasChildren = true,
            IsExpanded = isExpanded(projectId),
            Kind = TreeRowKind.Project,
            FullPath = p.CsprojPath,
            Tag = p,
            IsBold = true,
            IsIgnored = ignoredProject,
            Glyph = "C#",
            GlyphBackground = "#1F6F43",
        });
        if (!isExpanded(projectId)) return;

        // Dependencies
        var depsId = DepsRowId(p);
        var depsExpanded = isExpanded(depsId);
        var refCount = p.References.Count;
        rows.Add(new TreeRow
        {
            Id = depsId,
            Text = "Dependencies",
            Secondary = refCount > 0 ? refCount.ToString() : null,
            Depth = depth + 1,
            HasChildren = refCount > 0,
            IsExpanded = depsExpanded && refCount > 0,
            Kind = TreeRowKind.Dependencies,
            FullPath = p.CsprojPath,
            Tag = p,
            Glyph = "{}",
            GlyphBackground = "#56565E",
        });

        if (depsExpanded && refCount > 0)
        {
            foreach (var kind in new[] { ReferenceKind.Package, ReferenceKind.Assembly, ReferenceKind.Project })
            {
                var refs = p.References.Where(r => r.Kind == kind).OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase).ToList();
                if (refs.Count == 0) continue;
                var groupId = DepGroupRowId(p, kind);
                var groupExpanded = isExpanded(groupId);
                var groupLabel = kind switch
                {
                    ReferenceKind.Package => "Packages",
                    ReferenceKind.Assembly => "Assemblies",
                    _ => "Projects",
                };
                rows.Add(new TreeRow
                {
                    Id = groupId,
                    Text = groupLabel,
                    Secondary = refs.Count.ToString(),
                    Depth = depth + 2,
                    HasChildren = true,
                    IsExpanded = groupExpanded,
                    Kind = TreeRowKind.DependencyGroup,
                    FullPath = p.CsprojPath,
                    Tag = p,
                    IconData = groupExpanded ? Icons.FolderOpen : Icons.Folder,
                    IconColor = "#DCB67A",
                });
                if (!groupExpanded) continue;

                foreach (var r in refs)
                {
                    var (glyph, bg) = r.Kind switch
                    {
                        ReferenceKind.Package => ("NuGet", "#7A3FA8"),
                        ReferenceKind.Project => ("C#", "#5B2D82"),
                        _ => ("DLL", "#0E639C"),
                    };
                    var missing = r.Kind == ReferenceKind.Assembly && !string.IsNullOrEmpty(r.HintPath) && !File.Exists(r.HintPath);
                    rows.Add(new TreeRow
                    {
                        Id = RefRowId(p, r),
                        Text = r.Kind == ReferenceKind.Package ? r.Name : r.Name + ".dll",
                        Secondary = r.Kind == ReferenceKind.Package ? r.Version : r.Kind == ReferenceKind.Project ? "Project" : null,
                        Depth = depth + 3,
                        Kind = TreeRowKind.Reference,
                        FullPath = p.CsprojPath,
                        Reference = r,
                        Tag = p,
                        IsError = missing,
                        Glyph = glyph,
                        GlyphBackground = bg,
                    });
                }
            }
        }

        // Properties
        rows.Add(new TreeRow
        {
            Id = PropsRowId(p),
            Text = "Properties",
            Depth = depth + 1,
            Kind = TreeRowKind.Properties,
            FullPath = p.CsprojPath,
            Tag = p,
            IconData = Icons.Info,
            IconColor = "#9AB8D8",
        });

        // Files and folders (respecting .gitignore)
        if (Directory.Exists(p.Directory))
        {
            AddDirectoryChildren(p.Directory, depth + 1, rows, isExpanded, expandAll);
        }
    }

    /// <summary>Adds the contents (not the directory node itself) of <paramref name="directory"/>.</summary>
    private void AddDirectoryChildren(string directory, int depth, List<TreeRow> rows, Func<string, bool> isExpanded, bool expandAll)
    {
        List<string> dirs;
        List<string> files;
        try
        {
            dirs = Directory.EnumerateDirectories(directory)
                .Where(d => !Path.GetFileName(d).Equals(".git", StringComparison.OrdinalIgnoreCase))
                .OrderBy(d => d, StringComparer.OrdinalIgnoreCase)
                .ToList();
            files = Directory.EnumerateFiles(directory)
                .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
        catch
        {
            return;
        }

        foreach (var dir in dirs)
        {
            var ignored = IsIgnoredByGitIgnore(dir, true);
            if (ignored && !_settings.ShowIgnoredFiles && !expandAll) continue;
            AddDirectoryNode(dir, depth, rows, isExpanded, expandAll, ignored);
        }
        foreach (var file in files)
        {
            var ignored = IsIgnoredByGitIgnore(file, false);
            if (ignored && !_settings.ShowIgnoredFiles && !expandAll) continue;
            rows.Add(CreateFileRow(file, depth, ignored));
        }
    }

    private void AddDirectoryNode(string directory, int depth, List<TreeRow> rows, Func<string, bool> isExpanded, bool expandAll, bool ignored)
    {
        var id = DirRowId(directory);
        var expanded = isExpanded(id);
        List<string> subDirs = new();
        List<string> files = new();
        try
        {
            subDirs = Directory.EnumerateDirectories(directory)
                .Where(d => !Path.GetFileName(d).Equals(".git", StringComparison.OrdinalIgnoreCase)).ToList();
            files = Directory.EnumerateFiles(directory).ToList();
        }
        catch
        {
        }

        var hasVisibleChildren = files.Count > 0 || subDirs.Count > 0;
        if (_settings.ShowIgnoredFiles == false && !expandAll)
        {
            // Ignored entries do not count as visible children for the chevron.
            if (subDirs.Any(d => IsIgnoredByGitIgnore(d, true)) && subDirs.All(d => IsIgnoredByGitIgnore(d, true)) && files.All(f => IsIgnoredByGitIgnore(f, false)))
                hasVisibleChildren = false;
            if (files.Any() || subDirs.Any(d => !IsIgnoredByGitIgnore(d, true)))
                hasVisibleChildren = true;
        }

        rows.Add(new TreeRow
        {
            Id = id,
            Text = Path.GetFileName(directory.TrimEnd(Path.DirectorySeparatorChar)),
            Depth = depth,
            HasChildren = hasVisibleChildren,
            IsExpanded = expanded && hasVisibleChildren,
            Kind = TreeRowKind.Folder,
            FullPath = directory,
            Tag = directory,
            IsIgnored = ignored,
            IconData = expanded ? Icons.FolderOpen : Icons.Folder,
            IconColor = ignored ? "#8A7B5C" : "#DCB67A",
        });
        if (expanded && hasVisibleChildren)
            AddDirectoryChildren(directory, depth + 1, rows, isExpanded, expandAll);
    }

    private TreeRow CreateFileRow(string file, int depth, bool ignored)
    {
        var name = Path.GetFileName(file);
        var ext = Path.GetExtension(file).ToLowerInvariant();
        var row = new TreeRow
        {
            Id = FileRowId(file),
            Text = name,
            Depth = depth,
            Kind = TreeRowKind.File,
            FullPath = file,
            Tag = file,
            IsIgnored = ignored,
            IsMuted = ignored,
        };
        if (ext == ".cs")
        {
            row.Glyph = "C#";
            row.GlyphBackground = ignored ? "#3E4A56" : "#1F6F43";
        }
        else if (name.Equals(".gitignore", StringComparison.OrdinalIgnoreCase))
        {
            row.Glyph = "G";
            row.GlyphBackground = ignored ? "#5A4034" : "#C9512A";
        }
        else if (name.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase))
        {
            row.Glyph = "C#";
            row.GlyphBackground = "#5B2D82";
        }
        else if (name.EndsWith(".sln", StringComparison.OrdinalIgnoreCase))
        {
            row.Glyph = "VP";
            row.GlyphBackground = "#68217A";
        }
        else if (name.Equals("README.md", StringComparison.OrdinalIgnoreCase) || ext == ".md")
        {
            row.Glyph = "MD";
            row.GlyphBackground = "#2B579A";
        }
        else if (ext == ".json")
        {
            row.Glyph = "{}";
            row.GlyphBackground = "#8A6D1F";
        }
        else if (ext == ".dll")
        {
            row.Glyph = "DLL";
            row.GlyphBackground = "#0E639C";
        }
        else if (name.Equals(".gitattributes", StringComparison.OrdinalIgnoreCase) || name.Equals(".gitignore", StringComparison.OrdinalIgnoreCase))
        {
            row.Glyph = "G";
            row.GlyphBackground = "#C9512A";
        }
        else
        {
            row.IconData = Icons.NewFile;
            row.IconColor = "#9AB8D8";
        }
        return row;
    }

    private List<TreeRow> FilterTree(List<TreeRow> rows, string filter)
    {
        var keep = new HashSet<int>();
        for (var i = 0; i < rows.Count; i++)
        {
            var r = rows[i];
            if (!r.Text.Contains(filter, StringComparison.OrdinalIgnoreCase)
                && !(r.Secondary?.Contains(filter, StringComparison.OrdinalIgnoreCase) == true))
                continue;
            keep.Add(i);
            // Include ancestor containers so hierarchy stays readable.
            var needDepth = r.Depth - 1;
            for (var j = i - 1; j >= 0 && needDepth >= 0; j--)
            {
                if (rows[j].Depth != needDepth) continue;
                if (rows[j].HasChildren || rows[j].Depth == 0)
                {
                    keep.Add(j);
                    needDepth--;
                }
            }
        }

        var result = new List<TreeRow>();
        foreach (var index in keep.OrderBy(i => i))
        {
            var r = rows[index];
            var copy = new TreeRow
            {
                Id = r.Id, Text = r.Text, Secondary = r.Secondary, Depth = r.Depth, HasChildren = r.HasChildren,
                IsExpanded = true, IsIgnored = r.IsIgnored, Kind = r.Kind, FullPath = r.FullPath, Reference = r.Reference,
                Tag = r.Tag, IsBold = r.IsBold, IsMuted = r.IsMuted, IsError = r.IsError, Glyph = r.Glyph, GlyphColor = r.GlyphColor,
                GlyphBackground = r.GlyphBackground, IconData = r.IconData, IconColor = r.IconColor,
            };
            result.Add(copy);
        }
        // Collapse chevrons of rows whose children were filtered out.
        for (var i = 0; i < result.Count; i++)
        {
            var hasChild = i + 1 < result.Count && result[i + 1].Depth > result[i].Depth;
            result[i].HasChildren = hasChild;
            result[i].IsExpanded = hasChild;
        }
        return result;
    }

    private bool IsIgnoredByGitIgnore(string fullPath, bool isDirectory)
    {
        try
        {
            return _ignore.IsIgnored(fullPath, isDirectory);
        }
        catch
        {
            return false;
        }
    }

    private void CollapseAllExplorer()
    {
        _expanded.Clear();
        if (_solution != null)
        {
            if (_solution.IsFolderOnly)
            {
                _expanded.Add(DirRowId(_solution.RootDirectory));
            }
            else
            {
                _expanded.Add(SolutionId);
                _expanded.Add(SolutionItemsId);
                foreach (var p in _solution.Projects)
                    _expanded.Add(ProjectRowId(p));
            }
        }
        RebuildExplorer(keepSelection: true);
    }

    private void ToggleExplorerRow(TreeRow row)
    {
        if (!row.HasChildren) return;
        if (_explorerFilter.Length > 0)
        {
            // While a search filter is active, double click opens files/folders rather than toggling.
            return;
        }
        if (!_expanded.Add(row.Id))
            _expanded.Remove(row.Id);
        _selectedExplorerRowId = row.Id;
        RebuildExplorer(keepSelection: true);
    }

    private void ActivateExplorerRow(TreeRow row)
    {
        switch (row.Kind)
        {
            case TreeRowKind.File:
                _ = OpenFileAsync(row.FullPath);
                break;
            case TreeRowKind.Solution:
            case TreeRowKind.Project:
            case TreeRowKind.Folder:
            case TreeRowKind.ProjectFolder:
            case TreeRowKind.Dependencies:
            case TreeRowKind.DependencyGroup:
                ToggleExplorerRow(row);
                break;
            case TreeRowKind.Properties:
                ShowRightDock("properties");
                UpdatePropertiesPanel(row.Tag, row);
                break;
            case TreeRowKind.Reference:
                ShowRightDock("properties");
                UpdatePropertiesPanel(row.Reference, row);
                break;
        }
    }

    // =====================================================================
    // Context menu & file operations
    // =====================================================================

    private ContextMenu BuildExplorerContextMenu(TreeRow row)
    {
        var menu = new ContextMenu();
        void Add(string header, Action action, bool enabled = true, bool separatorBefore = false)
        {
            if (separatorBefore && menu.Items.Count > 0) menu.Items.Add(new Separator());
            var item = new MenuItem { Header = header, IsEnabled = enabled };
            item.Click += (_, _) => action();
            menu.Items.Add(item);
        }

        switch (row.Kind)
        {
            case TreeRowKind.Solution:
                Add("Build Solution", () => _ = BuildSolutionAsync(false));
                Add("Rebuild Solution", () => _ = BuildSolutionAsync(true));
                Add("Add New File...", () => _ = NewFileInProjectAsync(null));
                Add("Refresh", () => { RefreshIgnoreState(); RebuildExplorer(keepSelection: true); });
                Add("Open Folder in File Manager", OpenProjectFolderInFileManager);
                break;

            case TreeRowKind.Project:
                var project = row.Tag as ProjectInfo;
                Add("Build", () => _ = BuildSolutionAsync(false));
                Add("Add New File...", () => _ = NewFileInProjectAsync(project));
                Add("Add New Folder...", () => _ = NewFolderInProjectAsync(project));
                Add("Add Reference...", () => _ = ShowAddReferenceDialogAsync(project), separatorBefore: true);
                Add("Set Plugin Deploy Folder...", () => _ = SetDeployFolderAsync(project), separatorBefore: true);
                Add("Open Project Folder", () =>
                {
                    if (project != null) OpenFolderInFileManager(project.Directory);
                }, project != null);
                Add("Show Properties", () =>
                {
                    _selectedExplorerRowId = row.Id;
                    _selectedTreeRow = row;
                    ShowRightDock("properties");
                });
                break;

            case TreeRowKind.Dependencies:
            case TreeRowKind.DependencyGroup:
                var depProject = row.Tag as ProjectInfo;
                Add("Add Reference...", () => _ = ShowAddReferenceDialogAsync(depProject));
                Add("Add SCP:SL Core References (LabAPI)", () => _ = AddScpCoreRefsAsync(false));
                Add("Add SCP:SL Core References (Exiled)", () => _ = AddScpCoreRefsAsync(true));
                Add("Collapse Dependencies", () =>
                {
                    if (depProject != null)
                    {
                        _expanded.Remove(DepsRowId(depProject));
                        foreach (var kind in new[] { ReferenceKind.Package, ReferenceKind.Assembly, ReferenceKind.Project })
                            _expanded.Remove(DepGroupRowId(depProject, kind));
                        _selectedExplorerRowId = DepsRowId(depProject);
                        RebuildExplorer(keepSelection: true);
                    }
                });
                break;

            case TreeRowKind.Reference:
                var owner = row.Tag as ProjectInfo;
                var reference = row.Reference;
                if (reference != null)
                {
                    Add("Open Hint Path", () =>
                    {
                        if (!string.IsNullOrEmpty(reference.HintPath) && File.Exists(reference.HintPath))
                            OpenFolderInFileManager(Path.GetDirectoryName(reference.HintPath)!);
                        else
                            SetStatus("Reference path is not available (NuGet package or project reference).");
                    }, reference.Kind == ReferenceKind.Assembly && !string.IsNullOrEmpty(reference.HintPath));
                    Add("Copy Reference Path", () =>
                    {
                        var text = string.IsNullOrEmpty(reference.HintPath) ? reference.DisplayName : reference.HintPath!;
                        if (Clipboard != null) _ = Clipboard.SetTextAsync(text);
                    });
                    Add("Remove Reference", () => _ = RemoveReferenceAsync(owner, reference), owner != null && reference != null, separatorBefore: true);
                }
                Add("Show Properties", () =>
                {
                    _selectedExplorerRowId = row.Id;
                    _selectedTreeRow = row;
                    ShowRightDock("properties");
                }, separatorBefore: true);
                break;

            case TreeRowKind.Properties:
                Add("Show Properties", () =>
                {
                    _selectedExplorerRowId = row.Id;
                    _selectedTreeRow = row;
                    ShowRightDock("properties");
                });
                break;

            case TreeRowKind.Folder:
            case TreeRowKind.ProjectFolder:
                var folder = row.FullPath;
                Add("Add New File...", () => _ = NewFileInDirectoryAsync(folder, row.Tag as ProjectInfo));
                Add("Add New Folder...", () => _ = NewFolderInDirectoryAsync(folder));
                Add("Copy Full Path", () => { if (Clipboard != null) _ = Clipboard.SetTextAsync(folder); });
                Add("Open in File Manager", () => OpenFolderInFileManager(folder));
                Add("Rename...", () => _ = RenameExplorerItemAsync(row), separatorBefore: true);
                Add("Delete", () => _ = DeleteExplorerItemAsync(row));
                break;

            case TreeRowKind.File:
                var file = row.FullPath;
                Add("Open", () => _ = OpenFileAsync(file));
                Add("Open Containing Folder", () => OpenFolderInFileManager(Path.GetDirectoryName(file) ?? _solution?.RootDirectory ?? "."));
                Add("Copy Full Path", () => { if (Clipboard != null) _ = Clipboard.SetTextAsync(file); });
                if (file.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
                {
                    Add("Add as Reference to Project", () => _ = AddBrowsedDllAsReferenceAsync(file), separatorBefore: true);
                }
                Add("Rename...", () => _ = RenameExplorerItemAsync(row), separatorBefore: true);
                Add("Delete", () => _ = DeleteExplorerItemAsync(row));
                break;
        }
        return menu;
    }

    private void OpenFolderInFileManager(string folder)
    {
        try
        {
            if (!Directory.Exists(folder)) return;
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("xdg-open", $"\"{folder}\"") { UseShellExecute = false });
        }
        catch (Exception ex)
        {
            SetStatus("Cannot open folder: " + ex.Message);
        }
    }

    private static string? ValidateNewName(string? name, string what, bool allowExtensionAny = true)
    {
        if (string.IsNullOrWhiteSpace(name)) return $"Enter a {what} name.";
        name = name.Trim();
        if (name is "." or "..") return "Niedozwolona nazwa.";
        if (name.IndexOfAny(new[] { '/', '\\', ':', '*', '?', '"', '<', '>', '|' }) >= 0) return "Nazwa zawiera niedozwolone znaki.";
        return null;
    }

    private async Task NewFileInProjectAsync(ProjectInfo? project)
    {
        if (_solution == null)
        {
            NewUntitledDocument();
            return;
        }
        var dir = project?.Directory ?? _solution.RootDirectory;
        await NewFileInDirectoryAsync(dir, project);
    }

    private async Task NewFileInDirectoryAsync(string directory, ProjectInfo? project)
    {
        var name = await Dialogs.PromptAsync(this, "Add New File", $"Nazwa nowego pliku w folderze:\n{directory}", "NewFile.cs", "np. MyClass.cs", "Create");
        if (name == null) return;
        var error = ValidateNewName(name, "pliku");
        if (error != null) { await Dialogs.MessageAsync(this, "Add New File", error); return; }
        name = name.Trim();
        var path = Path.Combine(directory, name);
        if (File.Exists(path) || Directory.Exists(path))
        {
            await Dialogs.MessageAsync(this, "Add New File", $"An item named '{name}' already exists.");
            return;
        }
        try
        {
            Directory.CreateDirectory(directory);
            string content;
            if (path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
            {
                var className = ProjectService.SafeIdentifier(Path.GetFileNameWithoutExtension(name));
                var ns = project?.RootNamespace;
                if (string.IsNullOrWhiteSpace(ns) && _solution != null) ns = ProjectService.SafeIdentifier(_solution.Name);
                content = ProjectService.NewCSharpFileContent(className, string.IsNullOrWhiteSpace(ns) ? "MyProject" : ns!);
            }
            else
            {
                content = string.Empty;
            }
            await File.WriteAllTextAsync(path, content);
            RefreshIgnoreState();
            RebuildExplorer();
            await OpenFileAsync(path);
            if (path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)) _ = ResetCompletionAsync();
            await RefreshGitAsync();
            SetStatus($"Created {name}");
        }
        catch (Exception ex)
        {
            await Dialogs.MessageAsync(this, "Add New File", "Failed to create the file:\n" + ex.Message);
        }
    }

    private async Task NewFolderInProjectAsync(ProjectInfo? project)
    {
        if (_solution == null) return;
        var dir = project?.Directory ?? _solution.RootDirectory;
        await NewFolderInDirectoryAsync(dir);
    }

    private async Task NewFolderInDirectoryAsync(string directory)
    {
        var name = await Dialogs.PromptAsync(this, "Add New Folder", $"Nazwa nowego folderu w:\n{directory}", "NewFolder", "np. Events", "Create");
        if (name == null) return;
        var error = ValidateNewName(name, "folderu");
        if (error != null) { await Dialogs.MessageAsync(this, "Add New Folder", error); return; }
        var path = Path.Combine(directory, name.Trim());
        if (File.Exists(path) || Directory.Exists(path))
        {
            await Dialogs.MessageAsync(this, "Add New Folder", $"An item named '{name.Trim()}' already exists.");
            return;
        }
        try
        {
            Directory.CreateDirectory(path);
            _expanded.Add(DirRowId(Path.GetFullPath(path)));
            RefreshIgnoreState();
            RebuildExplorer();
            await RefreshGitAsync();
            SetStatus($"Created folder {name.Trim()}");
        }
        catch (Exception ex)
        {
            await Dialogs.MessageAsync(this, "Add New Folder", "Failed to create the folder:\n" + ex.Message);
        }
    }

    private async Task RenameExplorerItemAsync(TreeRow row)
    {
        var isDir = row.Kind is TreeRowKind.Folder or TreeRowKind.ProjectFolder;
        if (isDir && _solution != null && row.FullPath.TrimEnd(Path.DirectorySeparatorChar).Equals(_solution.RootDirectory.TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase))
            return;
        var oldName = Path.GetFileName(row.FullPath.TrimEnd(Path.DirectorySeparatorChar));
        var newName = await Dialogs.PromptAsync(this, "Rename", "Nowa nazwa:", oldName, "", "Rename");
        if (newName == null || newName.Trim() == oldName) return;
        newName = newName.Trim();
        var error = ValidateNewName(newName, "elementu");
        if (error != null) { await Dialogs.MessageAsync(this, "Rename", error); return; }
        var parent = Path.GetDirectoryName(row.FullPath.TrimEnd(Path.DirectorySeparatorChar));
        if (parent == null) return;
        var target = Path.Combine(parent, newName);
        if (File.Exists(target) || Directory.Exists(target))
        {
            await Dialogs.MessageAsync(this, "Rename", $"An item named '{newName}' already exists.");
            return;
        }
        try
        {
            if (isDir) Directory.Move(row.FullPath, target);
            else File.Move(row.FullPath, target);

            // Keep open documents pointing at the new path (or close if a folder was renamed).
            foreach (var doc in _documents.Where(d => !d.IsUntitled && !d.IsStartPage).ToList())
            {
                if (isDir)
                {
                    if (IsUnderDirectory(doc.FilePath, row.FullPath))
                    {
                        _documents.Remove(doc);
                        _docBuffers.Remove(doc.Id);
                        if (ReferenceEquals(doc, _activeDoc)) _activeDoc = null;
                    }
                }
                else if (doc.FilePath.Equals(row.FullPath, StringComparison.OrdinalIgnoreCase))
                {
                    doc.FilePath = target;
                    doc.Title = newName;
                }
            }
            foreach (var bp in _breakpoints)
            {
                if (isDir)
                {
                    if (IsUnderDirectory(bp.File, row.FullPath)) bp.File = Path.Combine(target, Path.GetRelativePath(row.FullPath, bp.File));
                }
                else if (bp.File.Equals(row.FullPath, StringComparison.OrdinalIgnoreCase))
                {
                    bp.File = target;
                }
            }
            SaveBreakpoints();
            _selectedExplorerRowId = (isDir ? DirRowId(target) : FileRowId(target)).Replace("\\", "\\");
            RefreshIgnoreState();
            RebuildExplorer();
            if (_activeDoc == null && _documents.Count > 0)
            {
                _activeDoc = _documents[^1];
                ShowDocument(_activeDoc);
            }
            RebuildTabs();
            _ = ResetCompletionAsync();
            await RefreshGitAsync();
            SetStatus($"Renamed to {newName}");
        }
        catch (Exception ex)
        {
            await Dialogs.MessageAsync(this, "Rename", "Failed to rename the item:\n" + ex.Message);
        }
    }

    private async Task DeleteExplorerItemAsync(TreeRow row)
    {
        var isDir = row.Kind is TreeRowKind.Folder or TreeRowKind.ProjectFolder;
        var name = Path.GetFileName(row.FullPath.TrimEnd(Path.DirectorySeparatorChar));
        if (_solution != null && isDir && row.FullPath.TrimEnd(Path.DirectorySeparatorChar).Equals(_solution.RootDirectory.TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase))
            return;
        if (row.FullPath.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase) || row.FullPath.EndsWith(".sln", StringComparison.OrdinalIgnoreCase))
        {
            await Dialogs.MessageAsync(this, "Delete", "Project and solution files cannot be deleted from Solution Explorer.");
            return;
        }
        var ok = await Dialogs.ConfirmAsync(this, "Delete", isDir ? $"Delete folder '{name}' and all of its contents?" : $"Delete file '{name}'?", "Delete", "Cancel", danger: true);
        if (!ok) return;
        try
        {
            if (isDir) Directory.Delete(row.FullPath, recursive: true);
            else File.Delete(row.FullPath);

            foreach (var doc in _documents.Where(d => !d.IsUntitled && !d.IsStartPage).ToList())
            {
                var affected = isDir ? IsUnderDirectory(doc.FilePath, row.FullPath) : doc.FilePath.Equals(row.FullPath, StringComparison.OrdinalIgnoreCase);
                if (!affected) continue;
                _documents.Remove(doc);
                _docBuffers.Remove(doc.Id);
                if (ReferenceEquals(doc, _activeDoc)) _activeDoc = null;
            }
            _breakpoints.RemoveAll(bp => isDir ? IsUnderDirectory(bp.File, row.FullPath) : bp.File.Equals(row.FullPath, StringComparison.OrdinalIgnoreCase));
            SaveBreakpoints();
            RebuildBreakpointsPanel();
            if (_activeDoc == null)
            {
                if (_documents.Count > 0)
                {
                    _activeDoc = _documents[^1];
                    ShowDocument(_activeDoc);
                }
                else
                {
                    ShowStartPage();
                    return;
                }
            }
            RebuildTabs();
            _selectedExplorerRowId = null;
            RefreshIgnoreState();
            RebuildExplorer();
            _ = ResetCompletionAsync();
            await RefreshGitAsync();
            SetStatus($"Deleted {name}");
        }
        catch (Exception ex)
        {
            await Dialogs.MessageAsync(this, "Delete", "Failed to delete the item:\n" + ex.Message);
        }
    }

    private async Task AddBrowsedDllAsReferenceAsync(string dllPath)
    {
        var project = _solution?.PrimaryProject;
        if (project == null) return;
        try
        {
            var name = Path.GetFileNameWithoutExtension(dllPath);
            var added = await ProjectService.AddAssemblyReferenceAsync(project, name, dllPath);
            SettingsService.AddRecentReference(_settings, dllPath);
            RebuildExplorer();
            _ = ResetCompletionAsync();
            await RefreshGitAsync();
            SetStatus(added ? $"Added reference {name}" : $"Updated reference {name}");
        }
        catch (Exception ex)
        {
            await Dialogs.MessageAsync(this, "Add Reference", "Failed to add the reference:\n" + ex.Message);
        }
    }

    private async Task RemoveReferenceAsync(ProjectInfo? project, ReferenceInfo? reference)
    {
        if (project == null || reference == null) return;
        var ok = await Dialogs.ConfirmAsync(this, "Remove Reference", $"Remove reference '{reference.DisplayName}' from project {project.Name}?", "Remove", "Cancel");
        if (!ok) return;
        try
        {
            await ProjectService.RemoveReferenceAsync(project, reference);
            RebuildExplorer();
            _ = ResetCompletionAsync();
            await RefreshGitAsync();
            AppendOutput("Build", $"Removed reference {reference.DisplayName} from {project.Name}.{Environment.NewLine}");
            SetStatus($"Removed reference {reference.DisplayName}");
        }
        catch (Exception ex)
        {
            await Dialogs.MessageAsync(this, "Remove Reference", "Failed to remove the reference:\n" + ex.Message);
        }
    }
}

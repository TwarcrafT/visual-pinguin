using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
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
    // Git panel state
    private GitSnapshot _gitSnapshot = new();
    private readonly SemaphoreSlim _gitGate = new(1, 1);
    private StackPanel _gitListPanel = null!;
    private TextBox _gitCommitBox = null!;
    private Button _gitCommitButton = null!;
    private TextBlock _gitBranchText = null!;
    private TextBlock _gitHeaderDetail = null!;
    private Button _gitStageAllButton = null!;
    private Button _gitUnstageAllButton = null!;
    private Button _gitInitButton = null!;
    private TextBlock _gitSummaryText = null!;

    // Properties panel state
    private StackPanel _propertiesHost = null!;

    // =====================================================================
    // Git Changes panel
    // =====================================================================

    private Control BuildGitPanel()
    {
        var grid = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,*,Auto"), Background = Ui.Panel };

        // ---- Branch header ----
        var header = new Border
        {
            Padding = new Thickness(12, 9, 10, 9),
            BorderBrush = Ui.Border,
            BorderThickness = new Thickness(0, 0, 0, 1),
        };
        var headerStack = new StackPanel { Spacing = 7 };
        var branchRow = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto") };
        var branchIcon = new Border
        {
            Width = 26,
            Height = 26,
            CornerRadius = new CornerRadius(4),
            Background = Ui.Brush("#0E3550"),
            Margin = new Thickness(0, 0, 9, 0),
            Child = Ui.Icon(Icons.GitBranch, 14, "#7FD3FF"),
        };
        branchRow.Children.Add(branchIcon);
        var branchTexts = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 1 };
        _gitBranchText = new TextBlock { Text = "No Git repository", FontSize = 13, FontWeight = FontWeight.SemiBold, Foreground = Ui.Text, TextTrimming = TextTrimming.CharacterEllipsis };
        _gitHeaderDetail = new TextBlock { Text = "Open a project to see Git status.", FontSize = 10.5, Foreground = Ui.TextMuted, TextTrimming = TextTrimming.CharacterEllipsis };
        branchTexts.Children.Add(_gitBranchText);
        branchTexts.Children.Add(_gitHeaderDetail);
        Grid.SetColumn(branchTexts, 1);
        branchRow.Children.Add(branchTexts);
        var refresh = MakeExplorerHeaderButton(Icons.Refresh, "Refresh Git status", () => _ = RefreshGitAsync());
        refresh.Margin = new Thickness(4, 0, 0, 0);
        Grid.SetColumn(refresh, 2);
        branchRow.Children.Add(refresh);
        headerStack.Children.Add(branchRow);

        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
        _gitStageAllButton = MakeGitActionButton("Stage All", Icons.Add, () => _ = StageAllAsync());
        _gitUnstageAllButton = MakeGitActionButton("Unstage All", Icons.Undo, () => _ = UnstageAllAsync());
        _gitInitButton = MakeGitActionButton("Init Repository", Icons.GitBranch, () => _ = InitGitAsync());
        _gitInitButton.IsVisible = false;
        actions.Children.Add(_gitStageAllButton);
        actions.Children.Add(_gitUnstageAllButton);
        actions.Children.Add(_gitInitButton);
        headerStack.Children.Add(actions);

        _gitSummaryText = new TextBlock { Text = "", FontSize = 11, Foreground = Ui.TextMuted };
        headerStack.Children.Add(_gitSummaryText);
        header.Child = headerStack;
        grid.Children.Add(header);

        // ---- Commit box ----
        var commitPanel = new Border
        {
            Padding = new Thickness(10, 9, 10, 10),
            BorderBrush = Ui.Border,
            BorderThickness = new Thickness(0, 0, 0, 1),
        };
        var commitStack = new StackPanel { Spacing = 7 };
        _gitCommitBox = new TextBox
        {
            Height = 58,
            MinHeight = 58,
            FontSize = 12,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            Watermark = "Commit message (Enter = new line, Ctrl+Enter = Commit All)",
        };
        _gitCommitBox.Classes.Add("vs");
        ScrollViewer.SetVerticalScrollBarVisibility(_gitCommitBox, ScrollBarVisibility.Auto);
        _gitCommitBox.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter && e.KeyModifiers.HasFlag(KeyModifiers.Control))
            {
                _ = CommitAllAsync();
                e.Handled = true;
            }
        };
        commitStack.Children.Add(_gitCommitBox);
        _gitCommitButton = Ui.TextButton("Commit All", Icons.Commit, () => _ = CommitAllAsync(), "dialog-primary", "Stage all changes and create a commit");
        _gitCommitButton.HorizontalAlignment = HorizontalAlignment.Stretch;
        _gitCommitButton.Height = 30;
        commitStack.Children.Add(_gitCommitButton);
        commitPanel.Child = commitStack;
        Grid.SetRow(commitPanel, 1);
        grid.Children.Add(commitPanel);

        // ---- File list ----
        _gitListPanel = new StackPanel { Spacing = 0 };
        var scroll = new ScrollViewer
        {
            Content = _gitListPanel,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        };
        Grid.SetRow(scroll, 2);
        grid.Children.Add(scroll);

        // ---- Footer ----
        var footer = new Border
        {
            Padding = new Thickness(11, 7, 10, 7),
            BorderBrush = Ui.Border,
            BorderThickness = new Thickness(0, 1, 0, 0),
            Background = Ui.Panel,
        };
        footer.Child = new TextBlock
        {
            Text = "Files ignored by .gitignore (e.g. bin/, obj/) are not listed and never staged or committed.",
            FontSize = 10.5,
            Foreground = Ui.TextMuted,
            TextWrapping = TextWrapping.Wrap,
            LineHeight = 15,
        };
        Grid.SetRow(footer, 3);
        grid.Children.Add(footer);

        return grid;
    }

    private static Button MakeGitActionButton(string label, string icon, Action onClick)
    {
        var stack = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, VerticalAlignment = VerticalAlignment.Center };
        stack.Children.Add(Ui.Icon(icon, 11, "#D0D0D5"));
        stack.Children.Add(new TextBlock { Text = label, FontSize = 11, Foreground = Ui.Brush("#E0E0E0"), VerticalAlignment = VerticalAlignment.Center });
        var button = new Button
        {
            Content = stack,
            Height = 25,
            Padding = new Thickness(8, 0, 8, 0),
            Background = Ui.Brush("#333337"),
            BorderBrush = Ui.Brush("#4A4A52"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(2),
            VerticalContentAlignment = VerticalAlignment.Center,
        };
        button.Classes.Add("flat");
        button.Click += (_, _) => onClick();
        return button;
    }

    // ---------------------------------------------------------------------
    // Git operations
    // ---------------------------------------------------------------------

    private async Task RefreshGitAsync()
    {
        if (_solution == null)
        {
            ApplyGitSnapshot(new GitSnapshot());
            return;
        }
        var root = _solution.RootDirectory;
        await _gitGate.WaitAsync();
        try
        {
            var snapshot = await GitService.GetSnapshotAsync(root);
            if (_solution == null || !string.Equals(_solution.RootDirectory, root, StringComparison.OrdinalIgnoreCase)) return;
            ApplyGitSnapshot(snapshot);
            if (_activeRightTab == "properties") UpdatePropertiesPanel(_selectedTreeRow?.Tag, _selectedTreeRow);
        }
        catch (Exception ex)
        {
            AppendOutput("Git", "git status failed: " + ex.Message + Environment.NewLine);
        }
        finally
        {
            _gitGate.Release();
        }
    }

    private void ApplyGitSnapshot(GitSnapshot snapshot)
    {
        _gitSnapshot = snapshot;
        if (_gitBranchText == null) return;

        if (_solution == null)
        {
            _gitBranchText.Text = "No Git repository";
            _gitHeaderDetail.Text = "Open a project to see Git status.";
        }
        else if (!snapshot.IsRepo)
        {
            _gitBranchText.Text = "No Git repository";
            _gitHeaderDetail.Text = "This folder is not a Git repository.";
        }
        else
        {
            _gitBranchText.Text = string.IsNullOrEmpty(snapshot.Branch) ? "main" : snapshot.Branch;
            _gitHeaderDetail.Text = ShortenPath(snapshot.RepoRoot);
        }

        if (_statusBranch != null)
            _statusBranch.Text = _solution != null && snapshot.IsRepo ? (string.IsNullOrEmpty(snapshot.Branch) ? "main" : snapshot.Branch) : "no git";

        var staged = snapshot.Files.Where(f => f.Staged).ToList();
        var unstaged = snapshot.Files.Where(f => !f.Staged).ToList();
        _gitInitButton.IsVisible = _solution != null && !snapshot.IsRepo;
        _gitStageAllButton.IsEnabled = snapshot.IsRepo && unstaged.Count > 0;
        _gitUnstageAllButton.IsEnabled = snapshot.IsRepo && staged.Count > 0;
        _gitCommitBox.IsEnabled = snapshot.IsRepo;
        _gitCommitButton.IsEnabled = snapshot.IsRepo && snapshot.Files.Count > 0;
        _gitCommitButton.Content = BuildCommitButtonContent(snapshot.IsRepo ? snapshot.Files.Count : 0);
        _gitSummaryText.Text = !snapshot.IsRepo
            ? "Initialize a repository to track changes."
            : snapshot.Files.Count == 0
                ? "No working tree changes."
                : $"{staged.Count} staged  ·  {unstaged.Count} changes  ·  {snapshot.Files.Count} files";

        RebuildGitList(staged, unstaged);
    }

    private static object BuildCommitButtonContent(int fileCount)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        panel.Children.Add(Ui.Icon(Icons.Commit, 14, "#FFFFFF"));
        panel.Children.Add(new TextBlock
        {
            Text = fileCount > 0 ? $"Commit All ({fileCount})" : "Commit All",
            VerticalAlignment = VerticalAlignment.Center,
            FontSize = 12,
            FontWeight = FontWeight.SemiBold,
            Foreground = Brushes.White,
        });
        return panel;
    }

    private void RebuildGitList(List<GitFileStatus> staged, List<GitFileStatus> unstaged)
    {
        if (_gitListPanel == null) return;
        _gitListPanel.Children.Clear();

        if (_solution == null)
        {
            _gitListPanel.Children.Add(GitPlaceholder("Open or create a project to use the Git panel.", null));
            return;
        }
        if (!_gitSnapshot.IsRepo)
        {
            _gitListPanel.Children.Add(GitPlaceholder("This folder is not a Git repository.\nClick \"Init Repository\" to create one on branch main.", "git init → branch main"));
            return;
        }
        if (staged.Count == 0 && unstaged.Count == 0)
        {
            _gitListPanel.Children.Add(GitPlaceholder("Working tree clean — brak zmian do commita.", "git status: nothing to commit"));
            return;
        }

        AddGitSection("STAGED CHANGES", staged, staged.Count, "#3FB950");
        AddGitSection("CHANGES", unstaged, unstaged.Count, "#E2C08D");
    }

    private Control GitPlaceholder(string text, string? hint)
    {
        var panel = new StackPanel { Spacing = 6, Margin = new Thickness(16, 22, 16, 12) };
        panel.Children.Add(Ui.Icon(Icons.GitBranch, 26, "#5A5A62"));
        panel.Children.Add(new TextBlock { Text = text, FontSize = 12, Foreground = Ui.TextMuted, TextWrapping = TextWrapping.Wrap, LineHeight = 18 });
        if (!string.IsNullOrEmpty(hint))
            panel.Children.Add(new TextBlock { Text = hint!, FontSize = 11, FontFamily = Ui.MonoFont, Foreground = Ui.TextDisabled });
        return panel;
    }

    private void AddGitSection(string title, List<GitFileStatus> files, int count, string accent)
    {
        if (files.Count == 0) return;
        var header = new Border
        {
            Background = Ui.Brush("#2A2A2D"),
            Padding = new Thickness(11, 5, 10, 5),
            Margin = new Thickness(0, 2, 0, 2),
        };
        var headerGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto") };
        var bar = new Border { Width = 3, Height = 12, Background = Ui.Brush(accent), CornerRadius = new CornerRadius(1), Margin = new Thickness(0, 0, 7, 0), VerticalAlignment = VerticalAlignment.Center };
        headerGrid.Children.Add(bar);
        var titleText = new TextBlock { Text = title, FontSize = 10.5, FontWeight = FontWeight.SemiBold, Foreground = Ui.Brush("#D8D8DC"), VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(titleText, 1);
        headerGrid.Children.Add(titleText);
        var countText = new TextBlock { Text = count.ToString(), FontSize = 10.5, Foreground = Ui.TextMuted, VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(countText, 2);
        headerGrid.Children.Add(countText);
        header.Child = headerGrid;
        _gitListPanel.Children.Add(header);

        foreach (var file in files)
            _gitListPanel.Children.Add(BuildGitFileRow(file));
    }

    private Control BuildGitFileRow(GitFileStatus file)
    {
        var row = new Border
        {
            Background = Brushes.Transparent,
            Padding = new Thickness(11, 4, 8, 4),
            Cursor = new Cursor(StandardCursorType.Hand),
        };
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto") };

        var status = new TextBlock
        {
            Text = file.Status,
            FontSize = 12,
            FontFamily = Ui.MonoFont,
            FontWeight = FontWeight.Bold,
            Foreground = Ui.Brush(file.StatusColor),
            Width = 20,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 3, 0),
        };
        ToolTip.SetTip(status, file.StatusDescription);
        grid.Children.Add(status);

        var normalized = file.Path.Replace('\\', '/');
        var slash = normalized.LastIndexOf('/');
        var dir = slash >= 0 ? normalized[..slash] : string.Empty;
        var name = slash >= 0 ? normalized[(slash + 1)..] : normalized;
        var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 0 };
        texts.Children.Add(new TextBlock { Text = name, FontSize = 12, Foreground = Ui.Text, TextTrimming = TextTrimming.CharacterEllipsis });
        var subtitle = string.IsNullOrEmpty(dir) ? file.StatusDescription : dir + "  ·  " + file.StatusDescription;
        texts.Children.Add(new TextBlock { Text = subtitle, FontSize = 10, Foreground = Ui.TextMuted, TextTrimming = TextTrimming.CharacterEllipsis });
        ToolTip.SetTip(texts, $"{file.Path}\n{file.StatusDescription}  ({file.OriginalStatus.Trim()})");
        Grid.SetColumn(texts, 1);
        grid.Children.Add(texts);

        var stage = file.HasUnstaged || !file.Staged;
        var baseLabel = file.HasUnstaged ? "Stage" : "Unstage";
        var stageButton = new Button
        {
            Content = new TextBlock { Text = baseLabel, FontSize = 10.5, Foreground = Ui.Brush("#E0E0E0") },
            Height = 23,
            Padding = new Thickness(8, 0, 8, 0),
            Margin = new Thickness(6, 0, 0, 0),
            Background = Ui.Brush("#333337"),
            BorderBrush = Ui.Brush("#4A4A52"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(2),
            VerticalAlignment = VerticalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
        };
        stageButton.Classes.Add("flat");
        ToolTip.SetTip(stageButton, file.StageActionTip + " — " + file.Path);
        stageButton.Click += (_, e) =>
        {
            e.Handled = true;
            _ = file.HasUnstaged ? StageFileAsync(file) : UnstageFileAsync(file);
        };
        Grid.SetColumn(stageButton, 2);
        grid.Children.Add(stageButton);

        row.Child = grid;
        var captured = file;
        row.PointerEntered += (_, _) => row.Background = Ui.Brush("#2A2D2E");
        row.PointerExited += (_, _) => row.Background = Brushes.Transparent;
        row.PointerPressed += (_, e) =>
        {
            if (e.GetCurrentPoint(row).Properties.IsLeftButtonPressed && e.ClickCount == 2)
            {
                var root = _gitSnapshot.RepoRoot;
                var full = Path.Combine(root, captured.Path.Replace('/', Path.DirectorySeparatorChar));
                if (File.Exists(full)) _ = OpenFileAsync(full);
                else SetStatus("Plik nie istnieje w katalogu roboczym: " + captured.Path);
            }
        };
        return row;
    }

    private async Task StageFileAsync(GitFileStatus file)
    {
        if (!_gitSnapshot.IsRepo) return;
        try
        {
            var result = await GitService.StageFileAsync(_gitSnapshot.RepoRoot, file.Path);
            if (result.ExitCode != 0)
                AppendOutput("Git", $"git add -- {file.Path}{Environment.NewLine}{result.Combined}{Environment.NewLine}");
            else
                SetStatus($"Staged {file.Path}");
        }
        catch (Exception ex)
        {
            AppendOutput("Git", "git add failed: " + ex.Message + Environment.NewLine);
        }
        await RefreshGitAsync();
    }

    private async Task UnstageFileAsync(GitFileStatus file)
    {
        if (!_gitSnapshot.IsRepo) return;
        try
        {
            var result = await GitService.UnstageFileAsync(_gitSnapshot.RepoRoot, file.Path);
            if (result.ExitCode != 0)
                AppendOutput("Git", $"git restore --staged -- {file.Path}{Environment.NewLine}{result.Combined}{Environment.NewLine}");
            else
                SetStatus($"Unstaged {file.Path}");
        }
        catch (Exception ex)
        {
            AppendOutput("Git", "git reset failed: " + ex.Message + Environment.NewLine);
        }
        await RefreshGitAsync();
    }

    private async Task StageAllAsync()
    {
        if (!_gitSnapshot.IsRepo) return;
        try
        {
            var result = await GitService.StageAllAsync(_gitSnapshot.RepoRoot);
            AppendOutput("Git", "$ git add -A" + Environment.NewLine + result.Combined + Environment.NewLine);
            SetStatus(result.ExitCode == 0 ? "Staged all changes" : "git add -A failed");
        }
        catch (Exception ex)
        {
            SetStatus("Stage all failed: " + ex.Message);
        }
        await RefreshGitAsync();
    }

    private async Task UnstageAllAsync()
    {
        if (!_gitSnapshot.IsRepo) return;
        try
        {
            var result = await GitService.UnstageAllAsync(_gitSnapshot.RepoRoot);
            AppendOutput("Git", "$ git reset" + Environment.NewLine + result.Combined + Environment.NewLine);
            SetStatus(result.ExitCode == 0 ? "Unstaged all changes" : "git reset failed");
        }
        catch (Exception ex)
        {
            SetStatus("Unstage all failed: " + ex.Message);
        }
        await RefreshGitAsync();
    }

    private async Task CommitAllAsync()
    {
        if (!_gitSnapshot.IsRepo)
        {
            SetStatus("No Git repository — initialize one first.");
            return;
        }
        var message = _gitCommitBox.Text?.Trim() ?? string.Empty;
        if (message.Length == 0)
        {
            SetStatus("Enter a commit message in the Git Changes panel.");
            _gitCommitBox.Focus();
            return;
        }
        if (_gitSnapshot.Files.Count == 0)
        {
            SetStatus("Nothing to commit.");
            return;
        }

        var root = _gitSnapshot.RepoRoot;
        try
        {
            // "Commit All" = stage everything (still respecting .gitignore) and commit.
            if (_gitSnapshot.Files.Any(f => !f.Staged))
            {
                var add = await GitService.StageAllAsync(root);
                AppendOutput("Git", "$ git add -A" + Environment.NewLine + add.Combined + Environment.NewLine);
                if (add.ExitCode != 0)
                {
                    SetStatus("git add -A failed: " + FirstLine(add.StdErr));
                    return;
                }
            }
            SetStatus("Committing...");
            var result = await GitService.CommitAllAsync(root, message);
            AppendOutput("Git", $"$ git commit -m \"{message.Replace("\"", "\\\"")}\"{Environment.NewLine}{result.Combined}{Environment.NewLine}");
            if (result.ExitCode == 0)
            {
                _gitCommitBox.Text = string.Empty;
                SetStatus("Committed: " + FirstLine(message));
            }
            else
            {
                SetStatus("Commit failed: " + FirstLine(string.IsNullOrWhiteSpace(result.StdErr) ? result.StdOut : result.StdErr));
            }
        }
        catch (Exception ex)
        {
            SetStatus("Commit failed: " + ex.Message);
            AppendOutput("Git", ex.ToString() + Environment.NewLine);
        }
        await RefreshGitAsync();
    }

    private static string FirstLine(string text)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;
        var index = text.IndexOfAny(new[] { '\r', '\n' });
        return index >= 0 ? text[..index] : text;
    }

    private async Task InitGitAsync()
    {
        if (_solution == null) return;
        var root = _solution.RootDirectory;
        if (_gitSnapshot.IsRepo) { SetStatus("Git repository already exists."); return; }
        var ok = await Dialogs.ConfirmAsync(this, "Init Repository", $"Initialize a Git repository in this folder?\n{root}\n\nBranch main and a .gitignore file will be created if missing.", "Init", "Cancel");
        if (!ok) return;
        try
        {
            var result = await GitService.InitAsync(root);
            AppendOutput("Git", "$ git init" + Environment.NewLine + result.Combined + Environment.NewLine);
            if (result.ExitCode != 0)
            {
                SetStatus("git init failed: " + FirstLine(result.StdErr));
                return;
            }
            var gitignore = Path.Combine(root, ".gitignore");
            if (!File.Exists(gitignore))
            {
                await File.WriteAllTextAsync(gitignore, Templates.DefaultGitIgnore, new UTF8Encoding(false));
                AppendOutput("Git", "Created default .gitignore (bin/, obj/, IDE files, ...)." + Environment.NewLine);
                RefreshIgnoreState();
                RebuildExplorer();
            }
            SetStatus("Initialized Git repository (branch main)");
        }
        catch (Exception ex)
        {
            SetStatus("git init failed: " + ex.Message);
        }
        await RefreshGitAsync();
    }

    private async Task OpenGitIgnoreAsync()
    {
        if (_solution == null) return;
        var path = Path.Combine(_solution.RootDirectory, ".gitignore");
        if (!File.Exists(path))
        {
            var ok = await Dialogs.ConfirmAsync(this, "Open .gitignore", "No .gitignore file in the project folder. Create one with default .NET rules (bin/, obj/)?", "Create", "Cancel");
            if (!ok) return;
            try
            {
                await File.WriteAllTextAsync(path, Templates.DefaultGitIgnore, new UTF8Encoding(false));
                RefreshIgnoreState();
                RebuildExplorer();
            }
            catch (Exception ex)
            {
                await Dialogs.MessageAsync(this, ".gitignore", "Failed to create the file:\n" + ex.Message);
                return;
            }
        }
        await OpenFileAsync(path);
    }

    private async Task ShowGitStatusOutputAsync()
    {
        if (_solution == null) return;
        try
        {
            var env = new Dictionary<string, string?> { ["LC_ALL"] = "C", ["GIT_TERMINAL_PROMPT"] = "0" };
            var result = await ProcessRunner.RunAsync("git", new[] { "status", "--short", "--branch" }, _solution.RootDirectory, env);
            AppendOutput("Git", "$ git status --short --branch" + Environment.NewLine + result.Combined + Environment.NewLine);
            EnsureBottomVisible();
            SelectBottom(BottomPanel.Output);
            _outputChannel.SelectedIndex = 2;
            RefreshOutputBox();
        }
        catch (Exception ex)
        {
            SetStatus("git status failed: " + ex.Message);
        }
    }

    // =====================================================================
    // Properties panel
    // =====================================================================

    private Control BuildPropertiesPanel()
    {
        _propertiesHost = new StackPanel { Spacing = 0, Margin = new Thickness(0) };
        var scroll = new ScrollViewer
        {
            Content = _propertiesHost,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        };
        UpdatePropertiesPanel(null, null);
        return scroll;
    }

    private static Control PropRow(string label, string value, bool mono = false, bool wrap = true)
    {
        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("112,*"),
            Margin = new Thickness(0, 0, 0, 9),
        };
        var l = new TextBlock
        {
            Text = label,
            FontSize = 11.5,
            Foreground = Ui.TextMuted,
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 1, 6, 0),
        };
        grid.Children.Add(l);
        var v = new TextBlock
        {
            Text = string.IsNullOrEmpty(value) ? "—" : value,
            FontSize = 12,
            Foreground = string.IsNullOrEmpty(value) ? Ui.TextDisabled : Ui.Text,
            FontFamily = mono ? Ui.MonoFont : Ui.UiFont,
            TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap,
            TextTrimming = wrap ? TextTrimming.None : TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Top,
            LineHeight = 17,
        };
        Grid.SetColumn(v, 1);
        grid.Children.Add(v);
        return grid;
    }

    private static Control PropSection(string title)
    {
        return new TextBlock
        {
            Text = title,
            FontSize = 10.5,
            FontWeight = FontWeight.SemiBold,
            Foreground = Ui.Brush("#7FD3FF"),
            Margin = new Thickness(0, 12, 0, 8),
        };
    }

    private static Control PropHeader(string glyph, string glyphBg, string title, string subtitle)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), Margin = new Thickness(0, 0, 0, 6) };
        var badge = new Border
        {
            Width = 38,
            Height = 38,
            CornerRadius = new CornerRadius(5),
            Background = Ui.Brush(glyphBg),
            Margin = new Thickness(0, 0, 11, 0),
            VerticalAlignment = VerticalAlignment.Top,
            Child = new TextBlock
            {
                Text = glyph,
                FontSize = glyph.Length >= 3 ? 9.5 : glyph.Length == 2 ? 11 : 15,
                FontWeight = FontWeight.Bold,
                Foreground = Brushes.White,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            },
        };
        grid.Children.Add(badge);
        var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 1 };
        texts.Children.Add(new TextBlock { Text = title, FontSize = 14, FontWeight = FontWeight.SemiBold, Foreground = Ui.Text, TextTrimming = TextTrimming.CharacterEllipsis });
        texts.Children.Add(new TextBlock { Text = subtitle, FontSize = 11, Foreground = Ui.TextMuted, TextTrimming = TextTrimming.CharacterEllipsis });
        Grid.SetColumn(texts, 1);
        grid.Children.Add(texts);
        return grid;
    }

    private static string FormatSize(long bytes)
    {
        if (bytes < 1024) return $"{bytes} B";
        if (bytes < 1024 * 1024) return $"{bytes / 1024.0:0.0} KB";
        return $"{bytes / (1024.0 * 1024.0):0.00} MB";
    }

    private void UpdatePropertiesPanel(object? tag, TreeRow? row)
    {
        if (_propertiesHost == null) return;
        _propertiesHost.Children.Clear();
        var content = new StackPanel { Margin = new Thickness(13, 12, 13, 16), Spacing = 0 };

        switch (tag)
        {
            case SolutionInfo sol:
                content.Children.Add(PropSection("SOLUTION"));
                content.Children.Add(PropHeader("VP", "#68217A", sol.Name, sol.IsFolderOnly ? "Folder" : "Solution"));
                content.Children.Add(PropRow("Name", sol.Name));
                content.Children.Add(PropRow("File", sol.FilePath, mono: true));
                content.Children.Add(PropRow("Directory", sol.RootDirectory, mono: true));
                content.Children.Add(PropRow("Projects", sol.Projects.Count.ToString()));
                content.Children.Add(PropRow("Build target", sol.IsFolderOnly ? "Folder only (no build)" : sol.BuildTarget, mono: true));
                content.Children.Add(PropRow("Configuration", _settings.BuildConfiguration));
                content.Children.Add(PropRow("Git branch", _gitSnapshot.IsRepo ? (string.IsNullOrEmpty(_gitSnapshot.Branch) ? "main" : _gitSnapshot.Branch) : "not a repository"));
                AddPropButtons(content,
                    ("Build Solution", Icons.Build, () => _ = BuildSolutionAsync(false)),
                    ("Refresh Explorer", Icons.Refresh, () => { RefreshIgnoreState(); RebuildExplorer(keepSelection: true); }));
                break;

            case ProjectInfo p:
                var deploy = GetDeployFolder(p);
                content.Children.Add(PropSection("PROJECT"));
                content.Children.Add(PropHeader("C#", "#1F6F43", p.Name, p.ConfigurationLabel));
                content.Children.Add(PropRow("Target framework", p.TargetFramework, mono: true));
                content.Children.Add(PropRow("Output type", p.OutputType, mono: true));
                content.Children.Add(PropRow("Assembly name", p.AssemblyName, mono: true));
                content.Children.Add(PropRow("Root namespace", p.RootNamespace, mono: true));
                content.Children.Add(PropRow("Lang version", p.LangVersion, mono: true));
                content.Children.Add(PropRow("Project file", p.CsprojPath, mono: true));
                content.Children.Add(PropRow("Directory", p.Directory, mono: true));
                content.Children.Add(PropRow("References", $"{p.References.Count(r => r.Kind == ReferenceKind.Package)} packages, {p.References.Count(r => r.Kind == ReferenceKind.Assembly)} assemblies, {p.References.Count(r => r.Kind == ReferenceKind.Project)} projects"));
                content.Children.Add(PropRow("Output DLL", p.OutputDllPath(_settings.BuildConfiguration), mono: true));
                content.Children.Add(PropRow(p.IsNetCoreApp ? "Debugger" : "Deploy folder (F5)", p.IsNetCoreApp ? "Debug with netcoredbg (.NET 8)" : (deploy ?? "not set yet — F5 will ask"), mono: true));
                content.Children.Add(PropRow("Ignored (git)", IsIgnoredByGitIgnore(p.CsprojPath, false) ? "yes" : "no"));
                AddPropButtons(content,
                    ("Open .csproj", Icons.NewFile, () => _ = OpenFileAsync(p.CsprojPath)),
                    ("Add Reference...", Icons.Link, () => _ = ShowAddReferenceDialogAsync(p)),
                    ("Set Deploy Folder...", Icons.OpenFolder, () => _ = SetDeployFolderAsync(p)),
                    ("Build", Icons.Build, () => _ = BuildSolutionAsync(false)));
                break;

            case ReferenceInfo r:
                var owner = row?.Tag as ProjectInfo ?? _solution?.PrimaryProject;
                content.Children.Add(PropSection("REFERENCE"));
                var (glyph, bg) = r.Kind switch
                {
                    ReferenceKind.Package => ("NuGet", "#7A3FA8"),
                    ReferenceKind.Project => ("C#", "#5B2D82"),
                    _ => ("DLL", "#0E639C"),
                };
                content.Children.Add(PropHeader(glyph, bg, r.Name, r.KindLabel));
                content.Children.Add(PropRow("Name", r.Name, mono: true));
                content.Children.Add(PropRow("Kind", r.KindLabel));
                content.Children.Add(PropRow("Version", r.Version ?? string.Empty));
                content.Children.Add(PropRow("Hint path", r.HintPath ?? (r.Kind == ReferenceKind.Package ? "NuGet package (restored by dotnet restore)" : string.Empty), mono: true));
                if (r.Kind == ReferenceKind.Assembly && !string.IsNullOrEmpty(r.HintPath))
                {
                    var exists = r.HintPath.Contains("$(") || ProjectService.ReferencePathExists(r.HintPath);
                    content.Children.Add(PropRow("File exists", exists ? "yes" : "NO — file not found", mono: true));
                }
                if (owner != null)
                    content.Children.Add(PropRow("Project", owner.Name));
                AddPropButtons(content,
                    ("Remove Reference", Icons.Delete, () => _ = RemoveReferenceAsync(owner, r)),
                    ("Add Reference...", Icons.Add, () => _ = ShowAddReferenceDialogAsync(owner)));
                break;

            case string path when Directory.Exists(path):
                var dirInfo = new DirectoryInfo(path);
                content.Children.Add(PropSection("FOLDER"));
                content.Children.Add(PropHeader("📁", "#8A6D1F", dirInfo.Name, "Folder"));
                content.Children.Add(PropRow("Full path", dirInfo.FullName, mono: true));
                content.Children.Add(PropRow("Parent", dirInfo.Parent?.FullName ?? string.Empty, mono: true));
                content.Children.Add(PropRow("Modified", dirInfo.LastWriteTime.ToString("yyyy-MM-dd HH:mm")));
                content.Children.Add(PropRow("Ignored by .gitignore", IsIgnoredByGitIgnore(dirInfo.FullName, true) ? "yes" : "no"));
                try
                {
                    content.Children.Add(PropRow("Contents", $"{Directory.EnumerateDirectories(dirInfo.FullName).Count()} folders, {Directory.EnumerateFiles(dirInfo.FullName).Count()} files"));
                }
                catch
                {
                }
                AddPropButtons(content,
                    ("Open in File Manager", Icons.OpenFolder, () => OpenFolderInFileManager(dirInfo.FullName)),
                    ("Refresh", Icons.Refresh, () => { RefreshIgnoreState(); RebuildExplorer(keepSelection: true); }));
                break;

            case string path when File.Exists(path):
                var info = new FileInfo(path);
                var ext = info.Extension.ToLowerInvariant();
                var isCs = ext == ".cs";
                content.Children.Add(PropSection("FILE"));
                content.Children.Add(PropHeader(isCs ? "C#" : info.Name.Equals(".gitignore", StringComparison.OrdinalIgnoreCase) ? "G" : "📄",
                    isCs ? "#1F6F43" : info.Name.Equals(".gitignore", StringComparison.OrdinalIgnoreCase) ? "#C9512A" : "#2B579A",
                    info.Name, (ext.Length > 1 ? ext[1..].ToUpperInvariant() + " file" : "File")));
                content.Children.Add(PropRow("Full path", info.FullName, mono: true));
                content.Children.Add(PropRow("Folder", info.DirectoryName ?? string.Empty, mono: true));
                content.Children.Add(PropRow("Size", FormatSize(info.Length) + $"  ({info.Length} bytes)"));
                content.Children.Add(PropRow("Modified", info.LastWriteTime.ToString("yyyy-MM-dd HH:mm:ss")));
                content.Children.Add(PropRow("Ignored by .gitignore", IsIgnoredByGitIgnore(info.FullName, false) ? "yes" : "no"));
                var gitState = GetGitStateForFile(info.FullName);
                if (!string.IsNullOrEmpty(gitState)) content.Children.Add(PropRow("Git status", gitState));
                if (isCs || ext == ".csproj" || ext == ".sln" || ext == ".md" || ext == ".json" || ext == ".txt" || info.Name.StartsWith("."))
                {
                    try
                    {
                        var text = File.ReadAllText(info.FullName);
                        var lines = text.Count(c => c == '\n') + (text.Length > 0 && !text.EndsWith('\n') ? 1 : 0);
                        content.Children.Add(PropRow("Lines", lines.ToString()));
                        content.Children.Add(PropRow("Encoding", text.Contains("\r\n") ? "UTF-8 (CRLF)" : "UTF-8 (LF)"));
                    }
                    catch
                    {
                    }
                }
                var captured = info.FullName;
                AddPropButtons(content,
                    ("Open", Icons.NewFile, () => _ = OpenFileAsync(captured)),
                    ("Copy Path", Icons.Link, () => { if (Clipboard != null) _ = Clipboard.SetTextAsync(captured); }));
                break;

            default:
                // Current document / editor info
                content.Children.Add(PropSection("ACTIVE DOCUMENT"));
                var doc = _activeDoc;
                if (doc == null || doc.IsStartPage)
                {
                    content.Children.Add(PropHeader("VP", "#00629B", "Visual pinguin", "No item selected"));
                    content.Children.Add(new TextBlock
                    {
                        Text = "Select a file, folder, project or reference in Solution Explorer to see its properties.\n\nShortcuts: F5 = debug, F9 = breakpoint, Ctrl+Shift+B = build, Ctrl+Space = IntelliSense.",
                        FontSize = 12,
                        Foreground = Ui.TextMuted,
                        TextWrapping = TextWrapping.Wrap,
                        LineHeight = 18,
                    });
                }
                else
                {
                    var text = _docBuffers.TryGetValue(doc.Id, out var buf) ? buf : doc.OriginalText ?? string.Empty;
                    var lines = text.Count(c => c == '\n') + (text.Length > 0 && !text.EndsWith('\n') ? 1 : 0);
                    var isCsDoc = doc.FilePath.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) || doc.IsUntitled;
                    content.Children.Add(PropHeader(isCsDoc ? "C#" : "📄", isCsDoc ? "#1F6F43" : "#2B579A", doc.Title, isCsDoc ? "C# source file" : "File"));
                    content.Children.Add(PropRow("Path", doc.IsUntitled ? "(unsaved document)" : doc.FilePath, mono: true));
                    content.Children.Add(PropRow("Dirty", doc.IsDirty ? "yes — unsaved changes" : "no"));
                    content.Children.Add(PropRow("Lines", lines.ToString()));
                    content.Children.Add(PropRow("Characters", text.Length.ToString()));
                    content.Children.Add(PropRow("Language", isCsDoc ? "C# (Roslyn IntelliSense)" : "Plain text"));
                    content.Children.Add(PropRow("Line endings", text.Contains("\r\n") ? "CRLF" : "LF"));
                    content.Children.Add(PropRow("Encoding", "UTF-8"));
                    content.Children.Add(PropRow("Caret", _codeEditor.HasDocument ? $"Ln {_codeEditor.CaretLine}, Col {_codeEditor.CaretColumn}" : "—"));
                    if (!doc.IsUntitled)
                    {
                        content.Children.Add(PropRow("Ignored by .gitignore", IsIgnoredByGitIgnore(doc.FilePath, false) ? "yes" : "no"));
                        var gs = GetGitStateForFile(doc.FilePath);
                        if (!string.IsNullOrEmpty(gs)) content.Children.Add(PropRow("Git status", gs));
                    }
                    AddPropButtons(content,
                        ("Save", Icons.Save, () => _ = SaveActiveAsync()),
                        ("Find (Ctrl+F)", Icons.Search, () => _codeEditor.OpenFind()));
                }
                break;
        }

        _propertiesHost.Children.Add(content);
    }

    private string GetGitStateForFile(string fullPath)
    {
        if (!_gitSnapshot.IsRepo) return string.Empty;
        try
        {
            var rel = Path.GetRelativePath(_gitSnapshot.RepoRoot, fullPath).Replace('\\', '/');
            if (rel.StartsWith("..", StringComparison.Ordinal)) return string.Empty;
            var file = _gitSnapshot.Files.FirstOrDefault(f => f.Path.Equals(rel, StringComparison.OrdinalIgnoreCase));
            if (file == null)
                return IsIgnoredByGitIgnore(fullPath, false) ? "ignored by .gitignore" : "unchanged / clean";
            return $"{file.StatusDescription} ({(file.Staged ? "staged" : "unstaged")})  {file.OriginalStatus.Trim()}";
        }
        catch
        {
            return string.Empty;
        }
    }

    private void AddPropButtons(StackPanel panel, params (string, string, Action)[] buttons)
    {
        var wrap = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
        foreach (var (label, icon, onClick) in buttons)
        {
            var button = MakeGitActionButton(label, icon, onClick);
            button.Margin = new Thickness(0, 0, 6, 6);
            button.Height = 27;
            wrap.Children.Add(button);
        }
        panel.Children.Add(wrap);
    }
}

using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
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
    // Bottom dock
    private Border _bottomDock = null!;
    private Border _bottomContentHost = null!;
    private readonly Dictionary<BottomPanel, Button> _bottomTabButtons = new();
    private readonly Dictionary<BottomPanel, TextBlock> _bottomTabLabels = new();
    private readonly Dictionary<BottomPanel, Control> _bottomPanels = new();
    private BottomPanel _activeBottomPanel = BottomPanel.ErrorList;

    // Error list
    private readonly List<BuildDiagnostic> _errorItems = new();
    private ListBox _errorList = null!;
    private TextBlock _errorEmpty = null!;
    private ComboBox _errorFilter = null!;
    private TextBlock _errorSummary = null!;

    // Output
    private readonly object _outputLock = new();
    private readonly Dictionary<string, StringBuilder> _outputBuffers = new(StringComparer.OrdinalIgnoreCase);
    private TextBox _outputBox = null!;
    private ComboBox _outputChannel = null!;
    private readonly string[] _outputChannels = { "Build", "Debug", "Git", "Deploy", "Tests" };
    private bool _outputWordWrap = true;

    // Debug console
    private TextBox _debugConsoleOutput = null!;
    private TextBox _debugConsoleInput = null!;
    private readonly List<string> _debugConsoleHistory = new();
    private int _debugConsoleHistoryIndex = -1;

    // Locals
    private ListBox _localsList = null!;
    private TextBlock _localsEmpty = null!;
    private readonly ObservableCollection<DebugVariable> _localsFlat = new();
    private readonly List<DebugVariable> _localsRoots = new();

    // Watch
    private ListBox _watchList = null!;
    private TextBox _watchInput = null!;
    private readonly ObservableCollection<WatchItem> _watchItems = new();

    // Call stack
    private ListBox _callStackList = null!;
    private TextBlock _callStackEmpty = null!;
    private readonly ObservableCollection<CallStackFrame> _callStackItems = new();
    private bool _suppressFrameSelection;

    // Breakpoints panel
    private ListBox _breakpointsPanelList = null!;
    private TextBlock _breakpointsPanelEmpty = null!;

    // Terminal
    private TextBox _terminalOutput = null!;
    private TextBox _terminalInput = null!;
    private TextBlock _terminalCwdLabel = null!;
    private TextBlock _terminalPromptLabel = null!;
    private Button _terminalStopButton = null!;
    private string _terminalCwd = string.Empty;
    private Process? _terminalProcess;
    private bool _terminalBusy;
    private readonly List<string> _terminalHistory = new();
    private int _terminalHistoryIndex = -1;

    private static readonly string[] ErrorFilterOptions = { "All", "Errors", "Warnings" };

    // =====================================================================
    // Bottom dock construction
    // =====================================================================

    private Control BuildBottomDock()
    {
        _bottomDock = new Border
        {
            Background = Ui.Panel,
            BorderBrush = Ui.Border,
            BorderThickness = new Thickness(0, 1, 0, 0),
        };
        var grid = new Grid { RowDefinitions = new RowDefinitions("30,*") };

        var header = new Border
        {
            Background = Ui.PanelAlt,
            BorderBrush = Ui.Border,
            BorderThickness = new Thickness(0, 0, 0, 1),
        };
        var headerGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        var tabs = new StackPanel { Orientation = Orientation.Horizontal };
        ScrollViewer.SetHorizontalScrollBarVisibility(tabs, ScrollBarVisibility.Hidden);
        var tabScroll = new ScrollViewer
        {
            Content = tabs,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
        };
        headerGrid.Children.Add(tabScroll);

        foreach (var (panel, label) in new[]
                 {
                     (BottomPanel.ErrorList, "ERROR LIST"),
                     (BottomPanel.Output, "OUTPUT"),
                     (BottomPanel.DebugConsole, "DEBUG CONSOLE"),
                     (BottomPanel.Locals, "LOCALS"),
                     (BottomPanel.Watch, "WATCH"),
                     (BottomPanel.CallStack, "CALL STACK"),
                     (BottomPanel.Breakpoints, "BREAKPOINTS"),
                     (BottomPanel.Terminal, "TERMINAL"),
                 })
        {
            tabs.Children.Add(BuildBottomTabButton(panel, label));
        }

        var hideButton = new Button
        {
            Content = Ui.Icon(Icons.ChevronDown, 12, "#C8C8C8"),
            Width = 28,
            Height = 29,
            Padding = new Thickness(0),
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            CornerRadius = new CornerRadius(0),
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
        };
        hideButton.Classes.Add("flat");
        ToolTip.SetTip(hideButton, "Hide bottom dock (View → Bottom Dock)");
        hideButton.Click += (_, _) => SetBottomDockVisible(false);
        Grid.SetColumn(hideButton, 1);
        headerGrid.Children.Add(hideButton);
        header.Child = headerGrid;
        grid.Children.Add(header);

        _bottomContentHost = new Border { Background = Ui.Panel };
        Grid.SetRow(_bottomContentHost, 1);
        grid.Children.Add(_bottomContentHost);

        _bottomPanels[BottomPanel.ErrorList] = BuildErrorListPanel();
        _bottomPanels[BottomPanel.Output] = BuildOutputPanel();
        _bottomPanels[BottomPanel.DebugConsole] = BuildDebugConsolePanel();
        _bottomPanels[BottomPanel.Locals] = BuildLocalsPanel();
        _bottomPanels[BottomPanel.Watch] = BuildWatchPanel();
        _bottomPanels[BottomPanel.CallStack] = BuildCallStackPanel();
        _bottomPanels[BottomPanel.Breakpoints] = BuildBreakpointsPanel();
        _bottomPanels[BottomPanel.Terminal] = BuildTerminalPanel();

        _bottomDock.Child = grid;
        SelectBottom(BottomPanel.ErrorList);
        return _bottomDock;
    }

    private Button BuildBottomTabButton(BottomPanel panel, string label)
    {
        var text = new TextBlock
        {
            Text = label,
            FontSize = 10.5,
            FontWeight = FontWeight.SemiBold,
            Foreground = Ui.TextMuted,
            VerticalAlignment = VerticalAlignment.Center,
        };
        var button = new Button
        {
            Content = text,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0, 0, 0, 2),
            BorderBrush = Brushes.Transparent,
            CornerRadius = new CornerRadius(0),
            Padding = new Thickness(11, 6, 11, 5),
            Height = 29,
            VerticalAlignment = VerticalAlignment.Bottom,
            VerticalContentAlignment = VerticalAlignment.Center,
        };
        button.Click += (_, _) => SelectBottom(panel);
        _bottomTabButtons[panel] = button;
        _bottomTabLabels[panel] = text;
        return button;
    }

    private void SelectBottom(BottomPanel panel)
    {
        _activeBottomPanel = panel;
        foreach (var (p, b) in _bottomTabButtons)
        {
            var active = p == panel;
            b.BorderBrush = active ? Ui.Accent : Brushes.Transparent;
            if (b.Content is TextBlock tb)
                tb.Foreground = active ? Ui.Text : Ui.TextMuted;
        }
        if (_bottomContentHost != null && _bottomPanels.TryGetValue(panel, out var content))
            _bottomContentHost.Child = content;
        if (_miViewBottom != null) _miViewBottom.IsChecked = _bottomDockVisible;
    }

    private void UpdateBottomTabLabels()
    {
        if (_bottomTabLabels.TryGetValue(BottomPanel.ErrorList, out var errorLabel))
        {
            var errors = _errorItems.Count(d => d.Severity == DiagnosticSeverity.Error);
            var warnings = _errorItems.Count(d => d.Severity == DiagnosticSeverity.Warning);
            errorLabel.Text = errors + warnings > 0 ? $"ERROR LIST ({errors + warnings})" : "ERROR LIST";
        }
        if (_bottomTabLabels.TryGetValue(BottomPanel.Breakpoints, out var bpLabel))
            bpLabel.Text = _breakpoints.Count > 0 ? $"BREAKPOINTS ({_breakpoints.Count})" : "BREAKPOINTS";
        if (_bottomTabLabels.TryGetValue(BottomPanel.Watch, out var watchLabel))
            watchLabel.Text = _watchItems.Count > 0 ? $"WATCH ({_watchItems.Count})" : "WATCH";
    }

    // =====================================================================
    // Error List
    // =====================================================================

    private Control BuildErrorListPanel()
    {
        var grid = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,*"), Background = Ui.Panel };

        var toolbar = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            Margin = new Thickness(10, 6, 10, 6),
            VerticalAlignment = VerticalAlignment.Center,
        };
        toolbar.Children.Add(new TextBlock { Text = "Show issues from:", FontSize = 11.5, Foreground = Ui.TextMuted, VerticalAlignment = VerticalAlignment.Center });
        _errorFilter = new ComboBox { Width = 118, Height = 26, ItemsSource = ErrorFilterOptions, SelectedIndex = 0, FontSize = 11.5 };
        _errorFilter.Classes.Add("vs");
        _errorFilter.SelectionChanged += (_, _) => RefreshErrorList();
        toolbar.Children.Add(_errorFilter);
        _errorSummary = new TextBlock { Text = "No build yet", FontSize = 11.5, Foreground = Ui.TextMuted, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0) };
        toolbar.Children.Add(_errorSummary);
        grid.Children.Add(toolbar);

        // Column header
        var header = new Border
        {
            Background = Ui.Brush("#2A2A2D"),
            BorderBrush = Ui.Border,
            BorderThickness = new Thickness(0, 1, 0, 1),
            Height = 23,
        };
        var headerGrid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("30,72,*,150,110"),
            Margin = new Thickness(6, 0, 10, 0),
        };
        void Head(string text, int col, HorizontalAlignment align = HorizontalAlignment.Left)
        {
            var tb = new TextBlock { Text = text, FontSize = 10.5, Foreground = Ui.TextMuted, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = align };
            Grid.SetColumn(tb, col);
            headerGrid.Children.Add(tb);
        }
        Head("", 0);
        Head("Code", 1);
        Head("Description", 2);
        Head("File", 3);
        Head("Project", 4);
        header.Child = headerGrid;
        Grid.SetRow(header, 1);
        grid.Children.Add(header);

        var listHost = new Grid();
        _errorList = new ListBox
        {
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(0),
            ItemTemplate = new FuncDataTemplate<BuildDiagnostic>((d, _) => BuildErrorRow(d)),
        };
        _errorList.Classes.Add("vs");
        _errorList.DoubleTapped += (_, e) =>
        {
            if (_errorList.SelectedItem is BuildDiagnostic d)
            {
                _ = NavigateToDiagnosticAsync(d);
                e.Handled = true;
            }
        };
        listHost.Children.Add(_errorList);
        _errorEmpty = new TextBlock
        {
            Text = "No issues found.\nBuild the solution (Ctrl+Shift+B) to see compiler errors and warnings.",
            FontSize = 12,
            Foreground = Ui.TextMuted,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            TextAlignment = TextAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
            IsHitTestVisible = false,
            LineHeight = 19,
        };
        listHost.Children.Add(_errorEmpty);
        Grid.SetRow(listHost, 2);
        grid.Children.Add(listHost);

        return grid;
    }

    private Control BuildErrorRow(BuildDiagnostic d)
    {
        var isError = d.Severity == DiagnosticSeverity.Error;
        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("30,72,*,150,110"),
            Height = 24,
            Margin = new Thickness(6, 0, 10, 0),
        };
        var icon = Ui.Icon(isError ? Icons.Error : Icons.Warning, 12, isError ? "#F14C4C" : "#E2C08D");
        icon.VerticalAlignment = VerticalAlignment.Center;
        grid.Children.Add(icon);
        var code = new TextBlock { Text = d.Code, FontSize = 11.5, FontFamily = Ui.MonoFont, Foreground = Ui.Brush("#C8C8C8"), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        Grid.SetColumn(code, 1);
        grid.Children.Add(code);
        var msg = new TextBlock { Text = d.Message, FontSize = 12, Foreground = Ui.Text, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 0, 8, 0) };
        ToolTip.SetTip(msg, d.Message);
        Grid.SetColumn(msg, 2);
        grid.Children.Add(msg);
        var file = new TextBlock
        {
            Text = string.IsNullOrEmpty(d.File) ? "—" : d.FileDisplay + (d.Line > 0 ? ":" + d.Line : ""),
            FontSize = 11.5,
            Foreground = Ui.Brush("#9AB8D8"),
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Margin = new Thickness(0, 0, 8, 0),
        };
        ToolTip.SetTip(file, string.IsNullOrEmpty(d.File) ? "" : d.File + (d.Line > 0 ? $":{d.Line}:{d.Column}" : ""));
        Grid.SetColumn(file, 3);
        grid.Children.Add(file);
        var proj = new TextBlock
        {
            Text = string.IsNullOrEmpty(d.Project) ? string.Empty : Path.GetFileNameWithoutExtension(d.Project.Replace('\\', '/')),
            FontSize = 11.5,
            Foreground = Ui.TextMuted,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        ToolTip.SetTip(proj, d.Project);
        Grid.SetColumn(proj, 4);
        grid.Children.Add(proj);
        return grid;
    }

    private void UpdateErrorList()
    {
        if (_errorList == null) return;
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(UpdateErrorList);
            return;
        }
        RefreshErrorList();
        UpdateBottomTabLabels();
        var errors = _errorItems.Count(d => d.Severity == DiagnosticSeverity.Error);
        var warnings = _errorItems.Count(d => d.Severity == DiagnosticSeverity.Warning);
        if (_statusErrors != null) _statusErrors.Text = errors.ToString();
        if (_statusWarnings != null) _statusWarnings.Text = warnings.ToString();
    }

    private void RefreshErrorList()
    {
        if (_errorList == null) return;
        var filter = _errorFilter?.SelectedIndex ?? 0;
        IEnumerable<BuildDiagnostic> items = _errorItems;
        if (filter == 1) items = items.Where(d => d.Severity == DiagnosticSeverity.Error);
        else if (filter == 2) items = items.Where(d => d.Severity == DiagnosticSeverity.Warning);
        var list = items.ToList();
        _errorList.ItemsSource = null;
        _errorList.ItemsSource = list;
        var errors = _errorItems.Count(d => d.Severity == DiagnosticSeverity.Error);
        var warnings = _errorItems.Count(d => d.Severity == DiagnosticSeverity.Warning);
        _errorSummary.Text = _errorItems.Count == 0
            ? (_lastBuild == null ? "No build yet" : "No issues")
            : $"{errors} error(s), {warnings} warning(s)";
        _errorEmpty.IsVisible = list.Count == 0;
        _errorEmpty.Text = _lastBuild == null
            ? "No build yet.\nBuild the solution (Ctrl+Shift+B) to see compiler errors and warnings."
            : _errorItems.Count == 0
                ? "Build succeeded with no errors or warnings."
                : "No diagnostics match the current filter.";
    }

    private async Task NavigateToDiagnosticAsync(BuildDiagnostic d)
    {
        if (string.IsNullOrWhiteSpace(d.File)) return;
        try
        {
            var path = d.File;
            var root = _solution?.RootDirectory ?? string.Empty;
            if (!Path.IsPathRooted(path) && !string.IsNullOrEmpty(root))
                path = Path.Combine(root, path.Replace('\\', Path.DirectorySeparatorChar));
            path = Path.GetFullPath(path);
            if (!File.Exists(path))
            {
                // Fall back to finding the file by name in the solution root.
                var name = Path.GetFileName(path);
                var found = string.IsNullOrEmpty(root) ? null : Directory.EnumerateFiles(root, name, SearchOption.AllDirectories).FirstOrDefault();
                if (found == null)
                {
                    SetStatus("Source file not found: " + d.File);
                    return;
                }
                path = found;
            }
            await OpenFileAsync(path, d.Line > 0 ? d.Line : null, d.Column > 0 ? d.Column : null);
        }
        catch (Exception ex)
        {
            SetStatus("Cannot navigate: " + ex.Message);
        }
    }

    // =====================================================================
    // Output
    // =====================================================================

    private static TextBox ReadOnlyOutputBox()
    {
        var box = new TextBox
        {
            IsReadOnly = true,
            AcceptsReturn = true,
            IsUndoEnabled = false,
            FontFamily = Ui.MonoFont,
            FontSize = 11.5,
            Background = Brushes.Transparent,
            Foreground = Ui.Brush("#D4D4D4"),
            BorderThickness = new Thickness(0),
            Padding = new Thickness(10, 6, 10, 6),
            TextWrapping = TextWrapping.Wrap,
        };
        ScrollViewer.SetVerticalScrollBarVisibility(box, ScrollBarVisibility.Auto);
        ScrollViewer.SetHorizontalScrollBarVisibility(box, ScrollBarVisibility.Auto);
        return box;
    }

    private Control BuildOutputPanel()
    {
        var grid = new Grid { RowDefinitions = new RowDefinitions("Auto,*"), Background = Ui.Panel };
        var toolbar = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            Margin = new Thickness(10, 6, 10, 6),
            VerticalAlignment = VerticalAlignment.Center,
        };
        toolbar.Children.Add(new TextBlock { Text = "Show output from:", FontSize = 11.5, Foreground = Ui.TextMuted, VerticalAlignment = VerticalAlignment.Center });
        _outputChannel = new ComboBox { Width = 118, Height = 26, ItemsSource = _outputChannels, SelectedIndex = 0, FontSize = 11.5 };
        _outputChannel.Classes.Add("vs");
        toolbar.Children.Add(_outputChannel);

        var wrap = new CheckBox { Content = "Word wrap", IsChecked = true, FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 0, 0) };
        wrap.IsCheckedChanged += (_, _) =>
        {
            _outputWordWrap = wrap.IsChecked == true;
            if (_outputBox != null) _outputBox.TextWrapping = _outputWordWrap ? TextWrapping.Wrap : TextWrapping.NoWrap;
        };
        toolbar.Children.Add(wrap);

        var clear = MakeSmallPanelButton("Clear", Icons.Delete, () =>
        {
            var channel = GetSelectedOutputChannel();
            lock (_outputLock)
            {
                if (_outputBuffers.TryGetValue(channel, out var sb)) sb.Clear();
            }
            RefreshOutputBox();
        });
        toolbar.Children.Add(clear);
        grid.Children.Add(toolbar);

        _outputBox = ReadOnlyOutputBox();
        _outputBox.TextWrapping = TextWrapping.Wrap;
        Grid.SetRow(_outputBox, 1);
        grid.Children.Add(_outputBox);

        _outputChannel.SelectionChanged += (_, _) => RefreshOutputBox();
        return grid;
    }

    private static Button MakeSmallPanelButton(string label, string? icon, Action onClick)
    {
        var stack = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, VerticalAlignment = VerticalAlignment.Center };
        if (!string.IsNullOrEmpty(icon)) stack.Children.Add(Ui.Icon(icon!, 12, "#D0D0D5"));
        stack.Children.Add(new TextBlock { Text = label, FontSize = 11.5, Foreground = Ui.Brush("#E0E0E0"), VerticalAlignment = VerticalAlignment.Center });
        var button = new Button
        {
            Content = stack,
            Height = 26,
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

    private string GetSelectedOutputChannel()
    {
        var index = _outputChannel?.SelectedIndex ?? 0;
        if (index < 0 || index >= _outputChannels.Length) return "Build";
        return _outputChannels[index];
    }

    private void RefreshOutputBox()
    {
        if (_outputBox == null) return;
        var channel = GetSelectedOutputChannel();
        string text;
        lock (_outputLock)
        {
            text = _outputBuffers.TryGetValue(channel, out var sb) ? sb.ToString() : string.Empty;
        }
        _outputBox.Text = text;
        _outputBox.CaretIndex = text.Length;
    }

    /// <summary>Thread-safe append to a named Output channel (Build, Debug, Git, Deploy, Tests).</summary>
    private void AppendOutput(string channel, string text)
    {
        if (string.IsNullOrEmpty(text)) return;
        lock (_outputLock)
        {
            if (!_outputBuffers.TryGetValue(channel, out var sb))
            {
                sb = new StringBuilder();
                _outputBuffers[channel] = sb;
            }
            sb.Append(text);
        }
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(() =>
            {
                if (string.Equals(channel, GetSelectedOutputChannel(), StringComparison.OrdinalIgnoreCase))
                    RefreshOutputBox();
            });
        }
        else if (_outputBox != null && string.Equals(channel, GetSelectedOutputChannel(), StringComparison.OrdinalIgnoreCase))
        {
            RefreshOutputBox();
        }
    }

    private void AppendOutputLine(string channel, string line) => AppendOutput(channel, line + Environment.NewLine);

    // =====================================================================
    // Debug Console
    // =====================================================================

    private Control BuildDebugConsolePanel()
    {
        var grid = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto"), Background = Ui.Panel };
        var toolbar = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            Margin = new Thickness(10, 6, 10, 6),
            VerticalAlignment = VerticalAlignment.Center,
        };
        toolbar.Children.Add(new TextBlock
        {
            Text = "Evaluate C# expressions in the current debug session (variables, properties, method calls).",
            FontSize = 11.5,
            Foreground = Ui.TextMuted,
            VerticalAlignment = VerticalAlignment.Center,
        });
        toolbar.Children.Add(MakeSmallPanelButton("Clear", Icons.Delete, () => { _debugConsoleOutput.Text = string.Empty; }));
        grid.Children.Add(toolbar);

        _debugConsoleOutput = ReadOnlyOutputBox();
        _debugConsoleOutput.TextWrapping = TextWrapping.NoWrap;
        Grid.SetRow(_debugConsoleOutput, 1);
        grid.Children.Add(_debugConsoleOutput);

        var inputRow = new Border
        {
            BorderBrush = Ui.Border,
            BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(10, 5, 10, 6),
        };
        var inputGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto") };
        inputGrid.Children.Add(new TextBlock
        {
            Text = ">",
            FontFamily = Ui.MonoFont,
            FontSize = 13,
            Foreground = Ui.Brush("#7FD3FF"),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 8, 0),
        });
        _debugConsoleInput = new TextBox
        {
            Watermark = "np. player.Health, count + 1, DateTime.Now (Enter = evaluate, ↑/↓ = history)",
            Height = 28,
            FontFamily = Ui.MonoFont,
            FontSize = 12,
        };
        _debugConsoleInput.Classes.Add("vs");
        Grid.SetColumn(_debugConsoleInput, 1);
        inputGrid.Children.Add(_debugConsoleInput);
        var run = MakeSmallPanelButton("Evaluate", null, () => _ = ExecuteDebugConsoleAsync());
        run.Margin = new Thickness(8, 0, 0, 0);
        Grid.SetColumn(run, 2);
        inputGrid.Children.Add(run);
        inputRow.Child = inputGrid;
        Grid.SetRow(inputRow, 2);
        grid.Children.Add(inputRow);

        _debugConsoleInput.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                _ = ExecuteDebugConsoleAsync();
                e.Handled = true;
            }
            else if (e.Key == Key.Up && _debugConsoleHistory.Count > 0)
            {
                _debugConsoleHistoryIndex = Math.Clamp(_debugConsoleHistoryIndex + 1, 0, _debugConsoleHistory.Count - 1);
                _debugConsoleInput.Text = _debugConsoleHistory[_debugConsoleHistory.Count - 1 - _debugConsoleHistoryIndex];
                _debugConsoleInput.CaretIndex = _debugConsoleInput.Text?.Length ?? 0;
                e.Handled = true;
            }
            else if (e.Key == Key.Down && _debugConsoleHistory.Count > 0)
            {
                _debugConsoleHistoryIndex--;
                if (_debugConsoleHistoryIndex < 0)
                {
                    _debugConsoleHistoryIndex = -1;
                    _debugConsoleInput.Text = string.Empty;
                }
                else
                {
                    _debugConsoleInput.Text = _debugConsoleHistory[_debugConsoleHistory.Count - 1 - _debugConsoleHistoryIndex];
                    _debugConsoleInput.CaretIndex = _debugConsoleInput.Text?.Length ?? 0;
                }
                e.Handled = true;
            }
        };
        return grid;
    }

    private void AppendDebugConsole(string text)
    {
        if (string.IsNullOrEmpty(text)) return;
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(() => AppendDebugConsole(text));
            return;
        }
        if (_debugConsoleOutput == null) return;
        _debugConsoleOutput.Text = (_debugConsoleOutput.Text ?? string.Empty) + text;
        _debugConsoleOutput.CaretIndex = _debugConsoleOutput.Text?.Length ?? 0;
    }

    private async Task ExecuteDebugConsoleAsync()
    {
        if (_debugConsoleInput == null) return;
        var expr = _debugConsoleInput.Text?.Trim() ?? string.Empty;
        _debugConsoleInput.Text = string.Empty;
        if (expr.Length == 0) return;
        _debugConsoleHistory.Add(expr);
        _debugConsoleHistoryIndex = -1;
        AppendDebugConsole("> " + expr + Environment.NewLine);

        if (!_isPaused || _dap == null)
        {
            AppendDebugConsole("  Debugger is not paused. Start debugging (F5) and stop at a breakpoint to evaluate expressions." + Environment.NewLine);
            return;
        }
        try
        {
            var result = await _dap.EvaluateAsync(expr, _currentFrameId, "repl");
            var value = DapClient.GetString(result, "result");
            var type = DapClient.GetString(result, "type");
            AppendDebugConsole("  " + (value.Length > 0 ? value : "(no value)") + (type.Length > 0 ? $"   [{type}]" : string.Empty) + Environment.NewLine);
        }
        catch (Exception ex)
        {
            AppendDebugConsole("  Error: " + ex.Message + Environment.NewLine);
        }
    }

    // =====================================================================
    // Locals
    // =====================================================================

    private Control BuildLocalsPanel()
    {
        var grid = new Grid { RowDefinitions = new RowDefinitions("Auto,*"), Background = Ui.Panel };
        var header = new Border { Background = Ui.Brush("#2A2A2D"), BorderBrush = Ui.Border, BorderThickness = new Thickness(0, 0, 0, 1), Height = 23 };
        var headerGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("210,*,130"), Margin = new Thickness(12, 0, 10, 0) };
        void Head(string text, int col)
        {
            var tb = new TextBlock { Text = text, FontSize = 10.5, Foreground = Ui.TextMuted, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(tb, col);
            headerGrid.Children.Add(tb);
        }
        Head("Name", 0);
        Head("Value", 1);
        Head("Type", 2);
        header.Child = headerGrid;
        grid.Children.Add(header);

        var listHost = new Grid();
        _localsList = new ListBox
        {
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(0),
            ItemsSource = _localsFlat,
            ItemTemplate = new FuncDataTemplate<DebugVariable>((v, _) => BuildVariableRow(v)),
        };
        _localsList.Classes.Add("vs");
        _localsList.DoubleTapped += (_, e) =>
        {
            if (_localsList.SelectedItem is DebugVariable v)
            {
                _ = ToggleVariableAsync(v);
                e.Handled = true;
            }
        };
        listHost.Children.Add(_localsList);
        _localsEmpty = new TextBlock
        {
            Text = "No locals.\nStart debugging (F5) and stop at a breakpoint — local variables will appear here.\n(Double-click a row with ▸ to expand fields.)",
            FontSize = 12,
            Foreground = Ui.TextMuted,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            TextAlignment = TextAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
            IsHitTestVisible = false,
            LineHeight = 19,
        } as TextBlock;
        listHost.Children.Add(_localsEmpty);
        Grid.SetRow(listHost, 1);
        grid.Children.Add(listHost);
        return grid;
    }

    private static Control BuildVariableRow(DebugVariable v)
    {
        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("210,*,130"),
            Height = 23,
            Margin = new Thickness(12, 0, 10, 0),
        };
        var marker = v.CanExpand ? (v.IsExpanded ? "▾ " : "▸ ") : "  ";
        var name = new TextBlock
        {
            Text = marker + v.DisplayName.TrimStart(),
            FontSize = 12,
            FontFamily = Ui.MonoFont,
            Foreground = v.Depth == 0 ? Ui.Brush("#9CDCFE") : Ui.Brush("#C8C8C8"),
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        ToolTip.SetTip(name, v.EvaluateName ?? v.Name);
        grid.Children.Add(name);
        var value = new TextBlock
        {
            Text = string.IsNullOrEmpty(v.Value) ? "null" : v.Value,
            FontSize = 12,
            FontFamily = Ui.MonoFont,
            Foreground = Ui.Brush("#CE9178"),
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Margin = new Thickness(0, 0, 8, 0),
        };
        ToolTip.SetTip(value, v.Value);
        Grid.SetColumn(value, 1);
        grid.Children.Add(value);
        var type = new TextBlock
        {
            Text = v.Type,
            FontSize = 11.5,
            FontFamily = Ui.MonoFont,
            Foreground = Ui.TextMuted,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        Grid.SetColumn(type, 2);
        grid.Children.Add(type);
        return grid;
    }

    private static List<DebugVariable> ParseVariables(JsonElement variables, int depth)
    {
        var list = new List<DebugVariable>();
        if (variables.ValueKind != JsonValueKind.Array) return list;
        foreach (var v in variables.EnumerateArray())
        {
            list.Add(new DebugVariable
            {
                Name = DapClient.GetString(v, "name"),
                Value = DapClient.GetString(v, "value"),
                Type = DapClient.GetString(v, "type"),
                VariablesReference = DapClient.GetInt(v, "variablesReference"),
                EvaluateName = DapClient.GetString(v, "evaluateName"),
                Depth = depth,
            });
        }
        return list;
    }

    private async Task ToggleVariableAsync(DebugVariable v)
    {
        if (!v.CanExpand) return;
        var index = _localsFlat.IndexOf(v);
        if (index < 0) return;

        if (v.IsExpanded)
        {
            v.IsExpanded = false;
            while (index + 1 < _localsFlat.Count && _localsFlat[index + 1].Depth > v.Depth)
                _localsFlat.RemoveAt(index + 1);
            RebuildLocalsView();
            return;
        }

        if (_dap == null || !_isPaused) return;
        try
        {
            var result = await _dap.VariablesAsync(v.VariablesReference);
            if (!result.TryGetProperty("variables", out var vars)) return;
            var children = ParseVariables(vars, v.Depth + 1);
            v.IsExpanded = true;
            var insertAt = index + 1;
            // Remove any stale children directly following (should not exist when collapsed).
            while (insertAt < _localsFlat.Count && _localsFlat[insertAt].Depth > v.Depth)
                _localsFlat.RemoveAt(insertAt);
            foreach (var child in children)
            {
                _localsFlat.Insert(insertAt++, child);
            }
            RebuildLocalsView();
        }
        catch (Exception ex)
        {
            AppendDebugConsole("  Failed to expand the variable: " + ex.Message + Environment.NewLine);
        }
    }

    private void RebuildLocalsView()
    {
        // _localsFlat is an ObservableCollection bound once in BuildLocalsPanel, so
        // insert/remove operations update the ListBox without resetting ItemsSource.
        if (_localsList == null) return;
        if (_localsEmpty != null) _localsEmpty.IsVisible = _localsFlat.Count == 0;
    }

    private void ClearLocals()
    {
        _localsRoots.Clear();
        _localsFlat.Clear();
        if (_localsEmpty != null) _localsEmpty.IsVisible = true;
        UpdateBottomTabLabels();
    }

    private async Task RefreshLocalsAsync()
    {
        if (_dap == null || !_isPaused || _currentFrameId == null) return;
        try
        {
            var scopes = await _dap.ScopesAsync(_currentFrameId.Value);
            var scopesArray = scopes.TryGetProperty("scopes", out var s) ? s : default;
            if (scopesArray.ValueKind != JsonValueKind.Array) return;
            var newRoots = new List<DebugVariable>();
            foreach (var scope in scopesArray.EnumerateArray())
            {
                var scopeName = DapClient.GetString(scope, "name");
                var reference = DapClient.GetInt(scope, "variablesReference");
                if (reference <= 0) continue;
                // netcoredbg exposes Locals, Arguments, etc. Show them as top-level groups.
                var vars = await _dap.VariablesAsync(reference);
                var parsed = vars.TryGetProperty("variables", out var arr) ? ParseVariables(arr, 0) : new List<DebugVariable>();
                if (parsed.Count == 0) continue;
                if (!string.Equals(scopeName, "Locals", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(scopeName, "Arguments", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(scopeName, "Local", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(scopeName, "Argument", StringComparison.OrdinalIgnoreCase))
                {
                    // Other scopes such as "Evaluation" or "Exception" still carry useful data.
                }
                if (!string.Equals(scopeName, "Locals", StringComparison.OrdinalIgnoreCase))
                {
                    var group = new DebugVariable
                    {
                        Name = scopeName,
                        Value = $"{{{parsed.Count} variables}}",
                        Type = string.Empty,
                        VariablesReference = reference,
                        Depth = 0,
                        IsExpanded = true,
                        EvaluateName = null,
                    };
                    // Store children under a synthetic expandable group: pre-populate for immediate visibility.
                    newRoots.Add(group);
                    foreach (var child in parsed)
                    {
                        child.Depth = 1;
                        newRoots.Add(child);
                    }
                    // The group is marked expanded but has no direct children tracked in _localsFlat lookup by index;
                    // collapsing it is supported via depth walk in ToggleVariableAsync.
                    group.IsExpanded = true;
                    group.VariablesReference = reference;
                }
                else
                {
                    newRoots.AddRange(parsed);
                }
            }

            _localsRoots.Clear();
            _localsRoots.AddRange(newRoots);
            _localsFlat.Clear();
            foreach (var v in newRoots) _localsFlat.Add(v);
            RebuildLocalsView();
            _localsEmpty.IsVisible = _localsFlat.Count == 0;
            _localsEmpty.Text = _localsFlat.Count == 0
                ? "No locals in the selected frame.\nTry stepping (F10) to another line."
                : string.Empty;
        }
        catch (Exception ex)
        {
            AppendDebugConsole("  Locals refresh failed: " + ex.Message + Environment.NewLine);
        }
    }

    // =====================================================================
    // Watch
    // =====================================================================

    private Control BuildWatchPanel()
    {
        var grid = new Grid { RowDefinitions = new RowDefinitions("Auto,*"), Background = Ui.Panel };
        var bar = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(10, 6, 10, 6) };
        _watchInput = new TextBox { Height = 28, FontFamily = Ui.MonoFont, FontSize = 12, Watermark = "Add expression to watch (np. player.Health, count * 2, list.Count)" };
        _watchInput.Classes.Add("vs");
        bar.Children.Add(_watchInput);
        var add = MakeSmallPanelButton("Add Watch", Icons.Add, () => _ = AddWatchAsync());
        add.Margin = new Thickness(8, 0, 0, 0);
        add.Height = 28;
        Grid.SetColumn(add, 1);
        bar.Children.Add(add);
        grid.Children.Add(bar);
        _watchInput.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                _ = AddWatchAsync();
                e.Handled = true;
            }
        };

        _watchList = new ListBox
        {
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(0),
            ItemTemplate = new FuncDataTemplate<WatchItem>((item, _) => BuildWatchRow(item)),
        };
        _watchList.Classes.Add("vs");
        var scroll = new ScrollViewer
        {
            Content = _watchList,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        };
        Grid.SetRow(scroll, 1);
        grid.Children.Add(scroll);
        return grid;
    }

    private Control BuildWatchRow(WatchItem item)
    {
        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("230,*,150,28"),
            Height = 24,
            Margin = new Thickness(12, 0, 8, 0),
        };
        var expr = new TextBlock
        {
            Text = item.Expression,
            FontSize = 12,
            FontFamily = Ui.MonoFont,
            Foreground = Ui.Brush("#9CDCFE"),
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        ToolTip.SetTip(expr, item.Expression);
        grid.Children.Add(expr);
        var value = new TextBlock
        {
            Text = string.IsNullOrEmpty(item.Value) ? (item.Type == "error" ? "—" : "not available") : item.Value,
            FontSize = 12,
            FontFamily = Ui.MonoFont,
            Foreground = item.Type == "error" ? Ui.Error : Ui.Brush("#CE9178"),
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Margin = new Thickness(0, 0, 8, 0),
        };
        ToolTip.SetTip(value, item.Value);
        Grid.SetColumn(value, 1);
        grid.Children.Add(value);
        var type = new TextBlock
        {
            Text = item.Type == "error" ? "error" : item.Type,
            FontSize = 11.5,
            FontFamily = Ui.MonoFont,
            Foreground = item.Type == "error" ? Ui.Error : Ui.TextMuted,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        Grid.SetColumn(type, 2);
        grid.Children.Add(type);
        var remove = new Button
        {
            Content = Ui.Icon(Icons.Close, 10, "#C8C8C8"),
            Width = 22,
            Height = 22,
            Padding = new Thickness(0),
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            CornerRadius = new CornerRadius(2),
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        remove.Classes.Add("flat");
        ToolTip.SetTip(remove, "Remove watch");
        remove.Click += (_, e) =>
        {
            _watchItems.Remove(item);
            SaveWatches();
            UpdateBottomTabLabels();
            RebuildWatchView();
            e.Handled = true;
        };
        Grid.SetColumn(remove, 3);
        grid.Children.Add(remove);
        return grid;
    }

    private async Task AddWatchAsync()
    {
        if (_watchInput == null) return;
        var expr = _watchInput.Text?.Trim() ?? string.Empty;
        if (expr.Length == 0) return;
        if (_watchItems.Any(w => string.Equals(w.Expression, expr, StringComparison.Ordinal)))
        {
            _watchInput.Text = string.Empty;
            return;
        }
        var item = new WatchItem { Expression = expr };
        _watchItems.Add(item);
        _watchInput.Text = string.Empty;
        SaveWatches();
        UpdateBottomTabLabels();
        RebuildWatchView();
        if (_isPaused) await RefreshWatchesAsync();
    }

    private void RebuildWatchView()
    {
        if (_watchList == null) return;
        _watchList.ItemsSource = null;
        _watchList.ItemsSource = _watchItems;
    }

    private async Task RefreshWatchesAsync()
    {
        if (_watchItems.Count == 0) return;
        if (!_isPaused || _dap == null)
        {
            foreach (var w in _watchItems) { w.Value = string.Empty; w.Type = string.Empty; }
            RebuildWatchView();
            return;
        }
        foreach (var w in _watchItems)
        {
            try
            {
                var result = await _dap.EvaluateAsync(w.Expression, _currentFrameId, "watch");
                w.Value = DapClient.GetString(result, "result");
                w.Type = DapClient.GetString(result, "type");
            }
            catch (Exception ex)
            {
                w.Value = ex.Message;
                w.Type = "error";
            }
        }
        RebuildWatchView();
    }

    private void LoadWatches()
    {
        try
        {
            var stored = SettingsService.LoadDictionary<List<WatchItem>>(SettingsService.WatchesPath);
            if (stored == null) return;
            foreach (var w in stored.Where(w => !string.IsNullOrWhiteSpace(w.Expression)))
            {
                if (_watchItems.All(x => !string.Equals(x.Expression, w.Expression, StringComparison.Ordinal)))
                    _watchItems.Add(new WatchItem { Expression = w.Expression });
            }
        }
        catch
        {
        }
    }

    private void SaveWatches()
    {
        SettingsService.SaveObject(SettingsService.WatchesPath, _watchItems.Select(w => new WatchItem { Expression = w.Expression }).ToList());
    }

    // =====================================================================
    // Call Stack
    // =====================================================================

    private Control BuildCallStackPanel()
    {
        var grid = new Grid { Background = Ui.Panel };
        _callStackList = new ListBox
        {
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(0),
            ItemsSource = _callStackItems,
            ItemTemplate = new FuncDataTemplate<CallStackFrame>((frame, _) => BuildStackFrameRow(frame)),
        };
        _callStackList.Classes.Add("vs");
        _callStackList.SelectionChanged += (_, _) =>
        {
            if (_suppressFrameSelection) return;
            if (_callStackList.SelectedItem is CallStackFrame frame)
            {
                _currentFrameId = frame.Id;
                _ = RefreshFrameScopedAsync();
            }
        };
        _callStackList.DoubleTapped += (_, e) =>
        {
            if (_callStackList.SelectedItem is CallStackFrame frame)
            {
                _ = NavigateToFrameAsync(frame);
                e.Handled = true;
            }
        };
        grid.Children.Add(_callStackList);
        _callStackEmpty = new TextBlock
        {
            Text = "No call stack.\nStart debugging (F5) and stop at a breakpoint to see the call stack.",
            FontSize = 12,
            Foreground = Ui.TextMuted,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            TextAlignment = TextAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
            IsHitTestVisible = false,
            LineHeight = 19,
        };
        grid.Children.Add(_callStackEmpty);
        return grid;
    }

    private static Control BuildStackFrameRow(CallStackFrame frame)
    {
        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*"),
            Height = 26,
            Margin = new Thickness(10, 0, 10, 0),
        };
        var arrow = Ui.Icon(Icons.ArrowRight, 11, "#7FD3FF");
        arrow.VerticalAlignment = VerticalAlignment.Center;
        arrow.Margin = new Thickness(0, 0, 7, 0);
        grid.Children.Add(arrow);
        var text = new TextBlock
        {
            Text = frame.Display,
            FontSize = 12,
            FontFamily = Ui.MonoFont,
            Foreground = Ui.Text,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);
        return grid;
    }

    private async Task NavigateToFrameAsync(CallStackFrame frame)
    {
        if (string.IsNullOrEmpty(frame.File)) return;
        await OpenFileAsync(frame.File, frame.Line > 0 ? frame.Line : null, frame.Column > 0 ? frame.Column : null);
    }

    // =====================================================================
    // Breakpoints panel
    // =====================================================================

    private Control BuildBreakpointsPanel()
    {
        var grid = new Grid { RowDefinitions = new RowDefinitions("Auto,*"), Background = Ui.Panel };
        var toolbar = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            Margin = new Thickness(10, 6, 10, 6),
            VerticalAlignment = VerticalAlignment.Center,
        };
        toolbar.Children.Add(new TextBlock
        {
            Text = "Click the editor gutter or press F9 to add/remove breakpoints. Checkbox = enable/disable.",
            FontSize = 11.5,
            Foreground = Ui.TextMuted,
            VerticalAlignment = VerticalAlignment.Center,
        });
        toolbar.Children.Add(MakeSmallPanelButton("Delete All", Icons.Delete, () => _ = DeleteAllBreakpointsAsync()));
        grid.Children.Add(toolbar);

        var host = new Grid();
        _breakpointsPanelList = new ListBox
        {
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(0),
            ItemTemplate = new FuncDataTemplate<BreakpointInfo>((bp, _) => BuildBreakpointRow(bp)),
        };
        _breakpointsPanelList.Classes.Add("vs");
        _breakpointsPanelList.DoubleTapped += (_, e) =>
        {
            if (_breakpointsPanelList.SelectedItem is BreakpointInfo bp)
            {
                _ = OpenFileAsync(bp.File, bp.Line);
                e.Handled = true;
            }
        };
        host.Children.Add(_breakpointsPanelList);
        _breakpointsPanelEmpty = new TextBlock
        {
            Text = "No breakpoints.\nClick the editor gutter on a line or press F9.",
            FontSize = 12,
            Foreground = Ui.TextMuted,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            TextAlignment = TextAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
            IsHitTestVisible = false,
            LineHeight = 19,
        };
        host.Children.Add(_breakpointsPanelEmpty);
        Grid.SetRow(host, 1);
        grid.Children.Add(host);
        return grid;
    }

    private Control BuildBreakpointRow(BreakpointInfo bp)
    {
        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,Auto,*,Auto"),
            Height = 25,
            Margin = new Thickness(12, 0, 10, 0),
        };
        var check = new CheckBox
        {
            IsChecked = bp.Enabled,
            VerticalAlignment = VerticalAlignment.Center,
            MinWidth = 0,
            Padding = new Thickness(0),
            Margin = new Thickness(0, 0, 8, 0),
        };
        ToolTip.SetTip(check, "Enable / disable breakpoint");
        check.IsCheckedChanged += (_, _) =>
        {
            if (bp.Enabled == (check.IsChecked == true)) return;
            bp.Enabled = check.IsChecked == true;
            SaveBreakpoints();
            UpdateEditorBreakpoints();
            if (_isDebugging) _ = SyncBreakpointsToDebuggerAsync(bp.File);
        };
        grid.Children.Add(check);

        var dot = new Border
        {
            Width = 11,
            Height = 11,
            CornerRadius = new CornerRadius(6),
            Background = Ui.Brush(bp.Enabled ? (bp.Verified ? "#E51400" : "#D69D85") : "#3F3F46"),
            BorderBrush = Ui.Brush(bp.Enabled ? "#FF6B6B" : "#8F8F8F"),
            BorderThickness = new Thickness(1),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 8, 0),
        };
        Grid.SetColumn(dot, 1);
        grid.Children.Add(dot);

        var label = new TextBlock
        {
            Text = $"{Path.GetFileName(bp.File)}:{bp.Line}",
            FontSize = 12,
            FontFamily = Ui.MonoFont,
            Foreground = bp.Enabled ? Ui.Text : Ui.TextMuted,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        ToolTip.SetTip(label, bp.File);
        Grid.SetColumn(label, 2);
        grid.Children.Add(label);

        var dir = new TextBlock
        {
            Text = ShortenPath(Path.GetDirectoryName(bp.File) ?? string.Empty),
            FontSize = 11,
            Foreground = Ui.TextMuted,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(8, 0, 8, 0),
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxWidth = 220,
        };
        Grid.SetColumn(dir, 3);
        grid.Children.Add(dir);

        var remove = new Button
        {
            Content = Ui.Icon(Icons.Close, 10, "#C8C8C8"),
            Width = 22,
            Height = 22,
            Padding = new Thickness(0),
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            CornerRadius = new CornerRadius(2),
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        remove.Classes.Add("flat");
        ToolTip.SetTip(remove, "Remove breakpoint");
        remove.Click += (_, e) =>
        {
            _breakpoints.Remove(bp);
            SaveBreakpoints();
            RebuildBreakpointsPanel();
            UpdateEditorBreakpoints();
            if (_isDebugging) _ = SyncBreakpointsToDebuggerAsync(bp.File);
            e.Handled = true;
        };
        Grid.SetColumn(remove, 4);
        grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
        grid.Children.Add(remove);
        return grid;
    }

    private static string ShortenPath(string path)
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrEmpty(home) && path.StartsWith(home, StringComparison.Ordinal))
            return "~" + path[home.Length..];
        return path;
    }

    private void RebuildBreakpointsPanel()
    {
        if (_breakpointsPanelList == null) return;
        var ordered = _breakpoints.OrderBy(b => b.File, StringComparer.OrdinalIgnoreCase).ThenBy(b => b.Line).ToList();
        _breakpointsPanelList.ItemsSource = null;
        _breakpointsPanelList.ItemsSource = ordered;
        _breakpointsPanelEmpty.IsVisible = ordered.Count == 0;
        UpdateBottomTabLabels();
    }

    // =====================================================================
    // Terminal
    // =====================================================================

    private Control BuildTerminalPanel()
    {
        var grid = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto"), Background = Ui.Panel };

        var toolbar = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto"), Margin = new Thickness(10, 5, 10, 5) };
        _terminalCwdLabel = new TextBlock
        {
            Text = "",
            FontSize = 11.5,
            FontFamily = Ui.MonoFont,
            Foreground = Ui.TextMuted,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        toolbar.Children.Add(_terminalCwdLabel);
        _terminalStopButton = MakeSmallPanelButton("Stop", Icons.Stop, KillTerminal);
        _terminalStopButton.Margin = new Thickness(6, 0, 0, 0);
        _terminalStopButton.IsVisible = false;
        Grid.SetColumn(_terminalStopButton, 1);
        toolbar.Children.Add(_terminalStopButton);
        var clear = MakeSmallPanelButton("Clear", Icons.Delete, () => { if (_terminalOutput != null) _terminalOutput.Text = string.Empty; });
        clear.Margin = new Thickness(6, 0, 0, 0);
        Grid.SetColumn(clear, 2);
        toolbar.Children.Add(clear);
        grid.Children.Add(toolbar);

        _terminalOutput = ReadOnlyOutputBox();
        _terminalOutput.TextWrapping = TextWrapping.NoWrap;
        _terminalOutput.FontSize = 12;
        Grid.SetRow(_terminalOutput, 1);
        grid.Children.Add(_terminalOutput);

        var inputBar = new Border
        {
            BorderBrush = Ui.Border,
            BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(10, 5, 10, 6),
        };
        var inputGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto") };
        _terminalPromptLabel = new TextBlock
        {
            Text = "❯",
            FontFamily = Ui.MonoFont,
            FontSize = 13,
            Foreground = Ui.Brush("#3FB950"),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 8, 0),
        };
        inputGrid.Children.Add(_terminalPromptLabel);
        _terminalInput = new TextBox
        {
            Watermark = "Type a bash command (e.g. git status, dotnet --info, ls -la, cd ..). Enter = run.",
            Height = 28,
            FontFamily = Ui.MonoFont,
            FontSize = 12,
        };
        _terminalInput.Classes.Add("vs");
        Grid.SetColumn(_terminalInput, 1);
        inputGrid.Children.Add(_terminalInput);
        var run = MakeSmallPanelButton("Run", Icons.Play, () => _ = RunTerminalCommandAsync());
        run.Margin = new Thickness(8, 0, 0, 0);
        Grid.SetColumn(run, 2);
        inputGrid.Children.Add(run);
        inputBar.Child = inputGrid;
        Grid.SetRow(inputBar, 2);
        grid.Children.Add(inputBar);

        _terminalInput.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                _ = RunTerminalCommandAsync();
                e.Handled = true;
            }
            else if (e.Key == Key.Up && _terminalHistory.Count > 0)
            {
                _terminalHistoryIndex = Math.Clamp(_terminalHistoryIndex + 1, 0, _terminalHistory.Count - 1);
                _terminalInput.Text = _terminalHistory[_terminalHistory.Count - 1 - _terminalHistoryIndex];
                _terminalInput.CaretIndex = _terminalInput.Text?.Length ?? 0;
                e.Handled = true;
            }
            else if (e.Key == Key.Down && _terminalHistory.Count > 0)
            {
                _terminalHistoryIndex--;
                if (_terminalHistoryIndex < 0)
                {
                    _terminalHistoryIndex = -1;
                    _terminalInput.Text = string.Empty;
                }
                else
                {
                    _terminalInput.Text = _terminalHistory[_terminalHistory.Count - 1 - _terminalHistoryIndex];
                    _terminalInput.CaretIndex = _terminalInput.Text?.Length ?? 0;
                }
                e.Handled = true;
            }
        };
        return grid;
    }

    private void UpdateTerminalCwdLabel()
    {
        if (_terminalCwdLabel == null) return;
        if (string.IsNullOrEmpty(_terminalCwd)) _terminalCwd = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        _terminalCwdLabel.Text = "cwd: " + ShortenPath(_terminalCwd);
    }

    private void AppendTerminal(string text)
    {
        if (string.IsNullOrEmpty(text)) return;
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(() => AppendTerminal(text));
            return;
        }
        if (_terminalOutput == null) return;
        _terminalOutput.Text = (_terminalOutput.Text ?? string.Empty) + text;
        _terminalOutput.CaretIndex = _terminalOutput.Text?.Length ?? 0;
    }

    private void FocusTerminal()
    {
        SelectBottom(BottomPanel.Terminal);
        Dispatcher.UIThread.Post(() => _terminalInput?.Focus(), DispatcherPriority.Background);
    }

    private async Task RunTerminalCommandAsync()
    {
        if (_terminalInput == null) return;
        var command = _terminalInput.Text?.Trim() ?? string.Empty;
        _terminalInput.Text = string.Empty;
        if (command.Length == 0) return;
        _terminalHistory.Add(command);
        _terminalHistoryIndex = -1;
        if (string.IsNullOrEmpty(_terminalCwd) || !Directory.Exists(_terminalCwd))
            _terminalCwd = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

        AppendTerminal($"{ShortenPath(_terminalCwd)} ❯ {command}{Environment.NewLine}");

        // Built-in: clear
        if (command is "clear" or "cls")
        {
            if (_terminalOutput != null) _terminalOutput.Text = string.Empty;
            return;
        }

        // Built-in: cd
        if (command == "cd" || command.StartsWith("cd ", StringComparison.Ordinal))
        {
            var target = command.Length > 2 ? command[2..].Trim() : string.Empty;
            if (target.Length >= 2 && ((target[0] == '"' && target[^1] == '"') || (target[0] == '\'' && target[^1] == '\'')))
                target = target[1..^1];
            if (target.StartsWith("~", StringComparison.Ordinal))
                target = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) + target[1..];
            if (target.Length == 0)
                target = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            string full;
            try
            {
                full = Path.GetFullPath(Path.IsPathRooted(target) ? target : Path.Combine(_terminalCwd, target));
            }
            catch (Exception ex)
            {
                AppendTerminal("cd: " + ex.Message + Environment.NewLine);
                return;
            }
            if (Directory.Exists(full))
            {
                _terminalCwd = full;
                UpdateTerminalCwdLabel();
            }
            else
            {
                AppendTerminal($"cd: no such file or directory: {target}{Environment.NewLine}");
            }
            return;
        }

        if (_terminalBusy)
        {
            AppendTerminal("A command is still running. Press Stop or wait for it to finish." + Environment.NewLine);
            return;
        }

        _terminalBusy = true;
        if (_terminalStopButton != null) _terminalStopButton.IsVisible = true;
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "bash",
                WorkingDirectory = _terminalCwd,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                RedirectStandardInput = true,
                CreateNoWindow = true,
            };
            psi.ArgumentList.Add("-c");
            psi.ArgumentList.Add(command);
            psi.Environment["TERM"] = "dumb";
            psi.Environment["NO_COLOR"] = "1";
            psi.Environment["GIT_TERMINAL_PROMPT"] = "0";
            psi.Environment["DOTNET_CLI_UI_LANGUAGE"] = "en";

            var process = new Process { StartInfo = psi };
            _terminalProcess = process;
            process.Start();

            var stdout = Task.Run(async () =>
            {
                string? line;
                while ((line = await process.StandardOutput.ReadLineAsync()) != null)
                    AppendTerminal(line + Environment.NewLine);
            });
            var stderr = Task.Run(async () =>
            {
                string? line;
                while ((line = await process.StandardError.ReadLineAsync()) != null)
                    AppendTerminal(line + Environment.NewLine);
            });

            await process.WaitForExitAsync();
            await Task.WhenAll(stdout, stderr);
            if (process.ExitCode != 0)
                AppendTerminal($"[exit code {process.ExitCode}]{Environment.NewLine}");
            if (!_terminalBusy) AppendTerminal("[stopped]" + Environment.NewLine);
        }
        catch (Exception ex)
        {
            AppendTerminal("Error: " + ex.Message + Environment.NewLine);
        }
        finally
        {
            _terminalBusy = false;
            if (_terminalStopButton != null) _terminalStopButton.IsVisible = false;
            if (_terminalProcess != null)
            {
                try { _terminalProcess.Dispose(); } catch { }
                _terminalProcess = null;
            }
        }
    }

    private void KillTerminal()
    {
        _terminalBusy = false;
        var process = _terminalProcess;
        if (process == null) return;
        try
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
        }
        catch
        {
        }
    }
}

using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using VisualPinguin.Controls;
using VisualPinguin.Models;
using VisualPinguin.Services;
using VisualPinguin.Styles;

namespace VisualPinguin.Views;

public enum BottomPanel
{
    ErrorList,
    Output,
    DebugConsole,
    Locals,
    Watch,
    CallStack,
    Breakpoints,
    Terminal,
}

public partial class MainWindow : Window
{
    // Core state
    private readonly AppSettings _settings;
    private SolutionInfo? _solution;
    private readonly List<EditorDocument> _documents = new();
    private readonly Dictionary<string, string> _docBuffers = new();
    private readonly Dictionary<string, FileSystemWatcher> _fileWatchers = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, DateTime> _suppressFileReloadUntil = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, CancellationTokenSource> _fileReloadCts = new(StringComparer.OrdinalIgnoreCase);
    private EditorDocument? _activeDoc;
    private readonly CompletionEngine _completionEngine = new();
    private SuggestionLearner? _learner;
    private readonly CodeEditor _codeEditor;
    private StartPageView? _startPage;
    private int _untitledCounter;

    // Layout controls
    private Grid _titleBarGrid = null!;
    private TextBlock _titleSolutionText = null!;
    private Button _btnMaximize = null!;
    private Button _btnUndo = null!, _btnRedo = null!;
    private Button _btnStart = null!;
    private TextBlock _startLabel = null!;
    private Button _btnPause = null!, _btnStop = null!, _btnRestart = null!, _btnStepOver = null!, _btnStepInto = null!, _btnStepOut = null!;
    private Button _btnBuild = null!, _btnCancelBuild = null!;
    private ComboBox _configCombo = null!;
    private ScrollViewer _tabScroll = null!;
    private StackPanel _tabPanel = null!;
    private Border _editorHost = null!;

    private Grid _mainGrid = null!;
    private Grid _centerGrid = null!;
    private Border _leftDock = null!;
    private Border _rightDock = null!;
    private GridSplitter _leftSplitter = null!, _rightSplitter = null!, _bottomSplitter = null!;
    private GridLength _leftWidth = new(285, GridUnitType.Pixel);
    private GridLength _rightWidth = new(360, GridUnitType.Pixel);
    private GridLength _bottomHeight = new(255, GridUnitType.Pixel);
    private bool _leftDockVisible = true, _rightDockVisible = true, _bottomDockVisible = true;
    private string _activeRightTab = "git";
    private readonly Dictionary<string, Button> _rightTabButtons = new();
    private readonly Dictionary<string, Control> _rightPanels = new();
    private Border _rightContentHost = null!;

    // Status bar
    private TextBlock _statusText = null!, _statusBranch = null!, _statusCaret = null!, _statusErrors = null!, _statusWarnings = null!, _statusTfm = null!, _statusBuild = null!;

    // Menus
    private MenuItem _recentMenu = null!;
    private MenuItem _miViewLeft = null!, _miViewRight = null!, _miViewBottom = null!, _miShowIgnored = null!, _miCancelBuild = null!;

    // Breakpoints
    private readonly List<BreakpointInfo> _breakpoints = new();

    public MainWindow()
    {
        _settings = SettingsService.Load();
        LoadBreakpoints();
        LoadWatches();

        Title = "Visual pinguin";
        Icon = Ui.AppWindowIcon();
        Width = Math.Max(1100, _settings.WindowWidth);
        Height = Math.Max(700, _settings.WindowHeight);
        MinWidth = 1000;
        MinHeight = 640;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        SystemDecorations = SystemDecorations.None;
        Background = Ui.Bg;
        Foreground = Ui.Text;
        FontFamily = Ui.UiFont;
        FontSize = 12;

        _codeEditor = new CodeEditor();
        _codeEditor.ContentChanged += OnEditorContentChanged;
        _codeEditor.CaretChanged += OnEditorCaretChanged;
        _codeEditor.ToggleBreakpointRequested += line => { if (_activeDoc != null && !_activeDoc.IsUntitled && !_activeDoc.IsStartPage) ToggleBreakpoint(_activeDoc.FilePath, line); };
        _codeEditor.CompletionAccepted += _ => UpdateUndoRedo();

        var root = new Grid
        {
            RowDefinitions = new RowDefinitions("32,26,36,*,24"),
            Background = Ui.Bg,
        };
        root.Children.Add(BuildTitleBar());

        var menu = BuildMenuBar();
        Grid.SetRow(menu, 1);
        root.Children.Add(menu);

        var toolbar = BuildToolbar();
        Grid.SetRow(toolbar, 2);
        root.Children.Add(toolbar);

        var main = BuildMainArea();
        Grid.SetRow(main, 3);
        root.Children.Add(main);

        var status = BuildStatusBar();
        Grid.SetRow(status, 4);
        root.Children.Add(status);

        AddResizeHandles(root);

        Content = new Border
        {
            BorderBrush = Ui.Brush("#4A4A52"),
            BorderThickness = new Thickness(1),
            Child = root,
        };

        AddHandler(KeyDownEvent, OnGlobalKeyDown, RoutingStrategies.Tunnel);
        Closing += OnWindowClosing;

        Activated += async (_, _) =>
        {
            try { await CheckOpenDocumentsForExternalChangesAsync(); } catch { }
        };

        Opened += async (_, _) =>
        {
            if (_settings.WindowMaximized) WindowState = WindowState.Maximized;
            UpdateMaximizeIcon();
            UpdateDebugUiState();
            UpdateUndoRedo();
            UpdateProjectUi();
            _terminalCwd = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            UpdateTerminalCwdLabel();

            if (!_settings.OpenStartPage && !string.IsNullOrWhiteSpace(_settings.LastProject) && (File.Exists(_settings.LastProject) || Directory.Exists(_settings.LastProject)))
            {
                await OpenSolutionAsync(_settings.LastProject!);
            }
            else
            {
                ShowStartPage();
            }
        };
    }

    // =====================================================================
    // Title bar
    // =====================================================================

    private Control BuildTitleBar()
    {
        var bar = new Border
        {
            Background = Ui.TitleBar,
            BorderBrush = Ui.Border,
            BorderThickness = new Thickness(0, 0, 0, 1),
        };
        _titleBarGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,Auto,*,Auto,Auto,Auto") };

        var icon = new Image
        {
            Source = Ui.LoadBitmap(),
            Width = 18,
            Height = 18,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(10, 0, 7, 0),
        };
        _titleBarGrid.Children.Add(icon);

        var title = new TextBlock
        {
            Text = "Visual pinguin",
            FontSize = 12,
            Foreground = Ui.Brush("#F1F1F1"),
            VerticalAlignment = VerticalAlignment.Center,
            FontWeight = FontWeight.Medium,
        };
        Grid.SetColumn(title, 1);
        _titleBarGrid.Children.Add(title);

        _titleSolutionText = new TextBlock
        {
            Text = "No solution opened",
            FontSize = 11.5,
            Foreground = Ui.Brush("#9A9AA0"),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(12, 0, 0, 0),
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        Grid.SetColumn(_titleSolutionText, 2);
        _titleBarGrid.Children.Add(_titleSolutionText);

        var minimize = CaptionButton(Icons.Minimize, "Minimize", () => WindowState = WindowState.Minimized, false);
        Grid.SetColumn(minimize, 4);
        _titleBarGrid.Children.Add(minimize);

        _btnMaximize = CaptionButton(Icons.Maximize, "Maximize", ToggleMaximize, false);
        Grid.SetColumn(_btnMaximize, 5);
        _titleBarGrid.Children.Add(_btnMaximize);

        var close = CaptionButton(Icons.Close, "Close", Close, true);
        Grid.SetColumn(close, 6);
        _titleBarGrid.Children.Add(close);

        bar.Child = _titleBarGrid;
        bar.PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(bar).Properties.IsLeftButtonPressed) return;
            if (e.ClickCount == 2)
            {
                ToggleMaximize();
                return;
            }
            try { BeginMoveDrag(e); } catch { }
        };
        return bar;
    }

    private static Button CaptionButton(string icon, string tip, Action onClick, bool close)
    {
        var button = new Button
        {
            Content = Ui.Icon(icon, 13, "#D6D6DA"),
            Padding = new Thickness(0),
        };
        button.Classes.Add("caption");
        if (close) button.Classes.Add("caption-close");
        ToolTip.SetTip(button, tip);
        button.Click += (_, _) => onClick();
        return button;
    }

    private void ToggleMaximize()
    {
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        UpdateMaximizeIcon();
    }

    private void UpdateMaximizeIcon()
    {
        if (_btnMaximize == null) return;
        _btnMaximize.Content = Ui.Icon(WindowState == WindowState.Maximized ? Icons.Restore : Icons.Maximize, 13, "#D6D6DA");
    }

    private void AddResizeHandles(Grid root)
    {
        void Handle(WindowEdge edge, HorizontalAlignment h, VerticalAlignment v, double w, double hgt, Cursor cursor)
        {
            var border = new Border
            {
                Background = Brushes.Transparent,
                HorizontalAlignment = h,
                VerticalAlignment = v,
                Width = w,
                Height = hgt,
                Cursor = cursor,
            };
            Grid.SetRowSpan(border, 5);
            border.PointerPressed += (_, e) =>
            {
                if (!e.GetCurrentPoint(border).Properties.IsLeftButtonPressed) return;
                try { BeginResizeDrag(edge, e); } catch { }
            };
            root.Children.Add(border);
        }

        Handle(WindowEdge.North, HorizontalAlignment.Stretch, VerticalAlignment.Top, double.NaN, 4, new Cursor(StandardCursorType.TopSide));
        Handle(WindowEdge.South, HorizontalAlignment.Stretch, VerticalAlignment.Bottom, double.NaN, 4, new Cursor(StandardCursorType.BottomSide));
        Handle(WindowEdge.West, HorizontalAlignment.Left, VerticalAlignment.Stretch, 4, double.NaN, new Cursor(StandardCursorType.LeftSide));
        Handle(WindowEdge.East, HorizontalAlignment.Right, VerticalAlignment.Stretch, 4, double.NaN, new Cursor(StandardCursorType.RightSide));
        Handle(WindowEdge.NorthWest, HorizontalAlignment.Left, VerticalAlignment.Top, 7, 7, new Cursor(StandardCursorType.TopLeftCorner));
        Handle(WindowEdge.NorthEast, HorizontalAlignment.Right, VerticalAlignment.Top, 7, 7, new Cursor(StandardCursorType.TopRightCorner));
        Handle(WindowEdge.SouthWest, HorizontalAlignment.Left, VerticalAlignment.Bottom, 7, 7, new Cursor(StandardCursorType.BottomLeftCorner));
        Handle(WindowEdge.SouthEast, HorizontalAlignment.Right, VerticalAlignment.Bottom, 7, 7, new Cursor(StandardCursorType.BottomRightCorner));
    }

    // =====================================================================
    // Menu bar
    // =====================================================================

    private static MenuItem M(string header, Action? action = null, KeyGesture? gesture = null, bool enabled = true)
    {
        var item = new MenuItem { Header = header, IsEnabled = enabled };
        if (gesture != null) item.InputGesture = gesture;
        if (action != null) item.Click += (_, _) => action();
        return item;
    }

    private static MenuItem CheckM(string header, bool isChecked, Action<bool> action)
    {
        var item = new MenuItem
        {
            Header = header,
            ToggleType = MenuItemToggleType.CheckBox,
            IsChecked = isChecked,
        };
        item.Click += (_, _) => action(item.IsChecked);
        return item;
    }

    private static MenuItem Sub(string header, params object[] children)
    {
        var item = new MenuItem { Header = header };
        foreach (var child in children) item.Items.Add(child);
        return item;
    }

    private static Separator Sep() => new();

    private Control BuildMenuBar()
    {
        var menu = new Menu
        {
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(6, 0, 0, 0),
        };

        _recentMenu = new MenuItem { Header = "Open _Recent" };
        var file = new MenuItem { Header = "_File" };
        file.Items.Add(M("_New Project...", () => _ = NewProjectFlowAsync(), new KeyGesture(Key.N, KeyModifiers.Control | KeyModifiers.Shift)));
        file.Items.Add(M("New _File", () => NewUntitledDocument(), new KeyGesture(Key.N, KeyModifiers.Control)));
        file.Items.Add(Sep());
        file.Items.Add(M("_Open Project / Solution...", () => _ = OpenProjectFlowAsync(), new KeyGesture(Key.O, KeyModifiers.Control | KeyModifiers.Shift)));
        file.Items.Add(M("Open _Folder...", () => _ = OpenFolderFlowAsync()));
        file.Items.Add(_recentMenu);
        file.Items.Add(Sep());
        file.Items.Add(M("_Save", () => _ = SaveActiveAsync(), new KeyGesture(Key.S, KeyModifiers.Control)));
        file.Items.Add(M("Save _As...", () => _ = SaveActiveAsAsync()));
        file.Items.Add(M("Save A_ll", () => _ = SaveAllAsync(false), new KeyGesture(Key.S, KeyModifiers.Control | KeyModifiers.Shift)));
        file.Items.Add(Sep());
        file.Items.Add(M("_Close Tab", () => _ = CloseActiveTabAsync(), new KeyGesture(Key.W, KeyModifiers.Control)));
        file.Items.Add(M("Close All Tabs", () => _ = CloseAllTabsAsync(false)));
        file.Items.Add(Sep());
        file.Items.Add(M("E_xit", Close));

        var edit = new MenuItem { Header = "_Edit" };
        edit.Items.Add(M("_Undo", () => _codeEditor.Undo(), new KeyGesture(Key.Z, KeyModifiers.Control)));
        edit.Items.Add(M("_Redo", () => _codeEditor.Redo(), new KeyGesture(Key.Y, KeyModifiers.Control)));
        edit.Items.Add(Sep());
        edit.Items.Add(M("Cu_t", () => _codeEditor.Cut(), new KeyGesture(Key.X, KeyModifiers.Control)));
        edit.Items.Add(M("_Copy", () => _codeEditor.Copy(), new KeyGesture(Key.C, KeyModifiers.Control)));
        edit.Items.Add(M("_Paste", () => _codeEditor.Paste(), new KeyGesture(Key.V, KeyModifiers.Control)));
        edit.Items.Add(M("Select _All", () => _codeEditor.SelectAll(), new KeyGesture(Key.A, KeyModifiers.Control)));
        edit.Items.Add(Sep());
        edit.Items.Add(M("_Find...", () => _codeEditor.OpenFind(), new KeyGesture(Key.F, KeyModifiers.Control)));
        edit.Items.Add(Sub("_IntelliSense", M("_Complete Word", () => _codeEditor.RequestExplicitCompletion(), new KeyGesture(Key.Space, KeyModifiers.Control))));
        menu.Items.Add(edit);

        var view = new MenuItem { Header = "_View" };
        view.Items.Add(M("_Start Page", ShowStartPage));
        view.Items.Add(Sep());
        _miViewLeft = CheckM("Solution _Explorer", true, _ => ToggleLeftDock());
        _miViewRight = CheckM("_Git Changes / Properties", true, _ => { if (_rightDockVisible) SetRightDockVisible(false); else ShowRightDock(_activeRightTab); });
        _miViewBottom = CheckM("_Bottom Dock", true, _ => SetBottomDockVisible(!_bottomDockVisible));
        view.Items.Add(_miViewLeft);
        view.Items.Add(_miViewRight);
        view.Items.Add(_miViewBottom);
        _miShowIgnored = CheckM("Show _Ignored Files", _settings.ShowIgnoredFiles, checkedValue =>
        {
            _settings.ShowIgnoredFiles = checkedValue;
            SettingsService.Save(_settings);
            UpdateExplorerEyeIcon();
            RebuildExplorer();
        });
        view.Items.Add(_miShowIgnored);
        view.Items.Add(Sep());
        view.Items.Add(M("_Error List", () => { SelectBottom(BottomPanel.ErrorList); EnsureBottomVisible(); }));
        view.Items.Add(M("_Output", () => { SelectBottom(BottomPanel.Output); EnsureBottomVisible(); }));
        view.Items.Add(M("_Debug Console", () => { SelectBottom(BottomPanel.DebugConsole); EnsureBottomVisible(); }));
        view.Items.Add(M("_Locals", () => { SelectBottom(BottomPanel.Locals); EnsureBottomVisible(); }));
        view.Items.Add(M("_Watch", () => { SelectBottom(BottomPanel.Watch); EnsureBottomVisible(); }));
        view.Items.Add(M("Call Stac_k", () => { SelectBottom(BottomPanel.CallStack); EnsureBottomVisible(); }));
        view.Items.Add(M("_Breakpoints", () => { SelectBottom(BottomPanel.Breakpoints); EnsureBottomVisible(); }));
        view.Items.Add(M("_Terminal", () => { SelectBottom(BottomPanel.Terminal); EnsureBottomVisible(); }));
        view.Items.Add(Sep());
        view.Items.Add(M("_Reset Layout", ResetLayout));
        menu.Items.Add(view);

        var git = new MenuItem { Header = "_Git" };
        git.Items.Add(M("_Refresh Status", () => _ = RefreshGitAsync()));
        git.Items.Add(M("_Init Repository", () => _ = InitGitAsync()));
        git.Items.Add(Sep());
        git.Items.Add(M("_Stage All", () => _ = StageAllAsync()));
        git.Items.Add(M("_Unstage All", () => _ = UnstageAllAsync()));
        git.Items.Add(Sep());
        git.Items.Add(M("_Commit All...", FocusCommitPanel));
        git.Items.Add(M("Open ._gitignore", () => _ = OpenGitIgnoreAsync()));
        git.Items.Add(Sep());
        git.Items.Add(M("Git Status in Output", () => _ = ShowGitStatusOutputAsync()));
        menu.Items.Add(git);

        var project = new MenuItem { Header = "_Project" };
        project.Items.Add(M("Add New _File...", () => _ = NewFileInProjectAsync(null), new KeyGesture(Key.N, KeyModifiers.Control | KeyModifiers.Alt)));
        project.Items.Add(M("Add New Fol_der...", () => _ = NewFolderInProjectAsync(null)));
        project.Items.Add(Sep());
        project.Items.Add(M("Add _Reference...", () => _ = ShowAddReferenceDialogAsync()));
        project.Items.Add(Sep());
        project.Items.Add(M("Set Plugin _Deploy Folder...", () => _ = SetDeployFolderAsync()));
        project.Items.Add(M("Open Project _Folder", OpenProjectFolderInFileManager));
        project.Items.Add(Sep());
        project.Items.Add(M("_Properties", () => ShowRightDock("properties")));
        menu.Items.Add(project);

        var build = new MenuItem { Header = "_Build" };
        build.Items.Add(M("_Build Solution", () => _ = BuildSolutionAsync(false), new KeyGesture(Key.B, KeyModifiers.Control | KeyModifiers.Shift)));
        build.Items.Add(M("_Rebuild Solution", () => _ = BuildSolutionAsync(true)));
        build.Items.Add(M("_Clean Solution", () => _ = CleanSolutionAsync()));
        build.Items.Add(Sep());
        _miCancelBuild = M("_Cancel Build", CancelBuild, enabled: false);
        build.Items.Add(_miCancelBuild);
        build.Items.Add(M("_Restore NuGet Packages", () => _ = RestorePackagesAsync()));
        menu.Items.Add(build);

        var debug = new MenuItem { Header = "_Debug" };
        debug.Items.Add(M("_Start / Continue Debugging", () => _ = StartOrContinueDebuggingAsync(), new KeyGesture(Key.F5)));
        debug.Items.Add(M("Start _Without Debugging", () => _ = StartWithoutDebuggingAsync(), new KeyGesture(Key.F5, KeyModifiers.Control)));
        debug.Items.Add(Sep());
        debug.Items.Add(M("_Pause", () => _ = PauseDebugAsync()));
        debug.Items.Add(M("S_top Debugging", () => _ = StopDebuggingAsync(), new KeyGesture(Key.F5, KeyModifiers.Shift)));
        debug.Items.Add(M("Res_tart Debugging", () => _ = RestartDebuggingAsync(), new KeyGesture(Key.F5, KeyModifiers.Control | KeyModifiers.Shift)));
        debug.Items.Add(Sep());
        debug.Items.Add(M("Step _Over", () => _ = StepOverAsync(), new KeyGesture(Key.F10)));
        debug.Items.Add(M("Step _Into", () => _ = StepIntoAsync(), new KeyGesture(Key.F11)));
        debug.Items.Add(M("Step _Out", () => _ = StepOutAsync(), new KeyGesture(Key.F11, KeyModifiers.Shift)));
        debug.Items.Add(Sep());
        debug.Items.Add(M("_Toggle Breakpoint", ToggleBreakpointAtCaret, new KeyGesture(Key.F9)));
        debug.Items.Add(M("_Delete All Breakpoints", () => _ = DeleteAllBreakpointsAsync()));
        menu.Items.Add(debug);

        var test = new MenuItem { Header = "_Test" };
        test.Items.Add(M("Test Explorer (no test adapter installed)", null, enabled: false));
        test.Items.Add(M("Run All Tests", null, enabled: false));
        menu.Items.Add(test);

        var analyze = new MenuItem { Header = "_Analyze" };
        analyze.Items.Add(M("Run Code Analysis", null, enabled: false));
        analyze.Items.Add(M("Code Cleanup", null, enabled: false));
        analyze.Items.Add(Sep());
        analyze.Items.Add(M("Roslyn Workspace Status...", ShowWorkspaceStatus));
        menu.Items.Add(analyze);

        var tools = new MenuItem { Header = "_Tools" };
        tools.Items.Add(M("_Options...", () => _ = ShowOptionsAsync()));
        tools.Items.Add(Sep());
        tools.Items.Add(M("Open _Terminal", () => { SelectBottom(BottomPanel.Terminal); EnsureBottomVisible(); FocusTerminal(); }));
        tools.Items.Add(M("Open C_onfig Folder", OpenConfigFolder));
        tools.Items.Add(Sep());
        tools.Items.Add(M("_Reset Local Learning Data...", () => _ = ResetLearnedAsync()));
        menu.Items.Add(tools);

        var extensions = new MenuItem { Header = "E_xtensions" };
        extensions.Items.Add(M("Manage Extensions", null, enabled: false));
        extensions.Items.Add(Sep());
        extensions.Items.Add(M("Local IntelliSense (Roslyn + snippets + learner)", null, enabled: false));
        menu.Items.Add(extensions);

        var window = new MenuItem { Header = "_Window" };
        window.Items.Add(M("_Next Tab", () => CycleTabs(1), new KeyGesture(Key.Tab, KeyModifiers.Control)));
        window.Items.Add(M("_Previous Tab", () => CycleTabs(-1), new KeyGesture(Key.Tab, KeyModifiers.Control | KeyModifiers.Shift)));
        window.Items.Add(Sep());
        window.Items.Add(M("Close All Tabs", () => _ = CloseAllTabsAsync(false)));
        window.Items.Add(M("Reset Layout", ResetLayout));
        window.Items.Add(Sep());
        window.Items.Add(M("Maximize / Restore", ToggleMaximize));
        menu.Items.Add(window);

        var help = new MenuItem { Header = "_Help" };
        help.Items.Add(M("_Start Page & Documentation", ShowStartPage));
        help.Items.Add(M("Open _README", () => _ = OpenAppReadmeAsync()));
        help.Items.Add(Sep());
        help.Items.Add(M("_About Visual pinguin", () => _ = ShowAboutAsync()));
        menu.Items.Add(help);

        RebuildRecentMenu();
        return menu;
    }

    private void RebuildRecentMenu()
    {
        _recentMenu.Items.Clear();
        if (_settings.RecentProjects.Count == 0)
        {
            _recentMenu.Items.Add(M("(no recent projects)", null, enabled: false));
        }
        else
        {
            foreach (var path in _settings.RecentProjects.Take(10).ToList())
            {
                var captured = path;
                _recentMenu.Items.Add(M(captured.Replace("_", "__"), () => _ = OpenSolutionAsync(captured)));
            }
            _recentMenu.Items.Add(Sep());
            _recentMenu.Items.Add(M("Clear Recent List", () =>
            {
                _settings.RecentProjects.Clear();
                SettingsService.Save(_settings);
                RebuildRecentMenu();
                _startPage?.UpdateRecents(_settings);
            }));
        }
    }

    // =====================================================================
    // Toolbar
    // =====================================================================

    private Control BuildToolbar()
    {
        var bar = new Border
        {
            Background = Ui.Toolbar,
            BorderBrush = Ui.Border,
            BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(6, 0, 6, 0),
        };
        var panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 1, VerticalAlignment = VerticalAlignment.Center };

        panel.Children.Add(Ui.LabeledToolButton(Icons.NewFile, "New", "New Project... (Ctrl+Shift+N)", () => _ = NewProjectFlowAsync()));
        panel.Children.Add(Ui.LabeledToolButton(Icons.OpenFolder, "Open", "Open Project / Solution... (Ctrl+Shift+O)", () => _ = OpenProjectFlowAsync()));
        panel.Children.Add(Ui.ToolButton(Icons.Save, "Save (Ctrl+S)", () => _ = SaveActiveAsync()));
        panel.Children.Add(Ui.ToolButton(Icons.SaveAll, "Save All (Ctrl+Shift+S)", () => _ = SaveAllAsync(false)));
        panel.Children.Add(Ui.VerticalSeparator());

        _btnUndo = Ui.ToolButton(Icons.Undo, "Undo (Ctrl+Z)", () => _codeEditor.Undo());
        _btnRedo = Ui.ToolButton(Icons.Redo, "Redo (Ctrl+Y)", () => _codeEditor.Redo());
        panel.Children.Add(_btnUndo);
        panel.Children.Add(_btnRedo);
        panel.Children.Add(Ui.VerticalSeparator());

        _configCombo = new ComboBox
        {
            Width = 92,
            ItemsSource = new[] { "Debug", "Release" },
            SelectedItem = _settings.BuildConfiguration == "Release" ? "Release" : "Debug",
            Margin = new Thickness(0, 0, 4, 0),
        };
        _configCombo.Classes.Add("vs");
        ToolTip.SetTip(_configCombo, "Solution configuration");
        _configCombo.SelectionChanged += (_, _) =>
        {
            _settings.BuildConfiguration = _configCombo.SelectedItem as string == "Release" ? "Release" : "Debug";
            SettingsService.Save(_settings);
            UpdateProjectUi();
        };
        panel.Children.Add(_configCombo);
        panel.Children.Add(Ui.VerticalSeparator());

        _btnStart = MakeLabeledButton(Icons.Play, "Start", "Start Debugging (F5)", () => _ = StartOrContinueDebuggingAsync(), "#3FB950", out _startLabel);
        _btnPause = Ui.ToolButton(Icons.Pause, "Pause", () => _ = PauseDebugAsync(), "#E8C547");
        _btnStop = Ui.ToolButton(Icons.Stop, "Stop Debugging (Shift+F5)", () => _ = StopDebuggingAsync(), "#F14C4C");
        _btnRestart = Ui.ToolButton(Icons.Restart, "Restart Debugging (Ctrl+Shift+F5)", () => _ = RestartDebuggingAsync());
        _btnStepOver = Ui.ToolButton(Icons.StepOver, "Step Over (F10)", () => _ = StepOverAsync());
        _btnStepInto = Ui.ToolButton(Icons.StepInto, "Step Into (F11)", () => _ = StepIntoAsync());
        _btnStepOut = Ui.ToolButton(Icons.StepOut, "Step Out (Shift+F11)", () => _ = StepOutAsync());
        panel.Children.Add(_btnStart);
        panel.Children.Add(_btnPause);
        panel.Children.Add(_btnStop);
        panel.Children.Add(_btnRestart);
        panel.Children.Add(Ui.VerticalSeparator());
        panel.Children.Add(_btnStepOver);
        panel.Children.Add(_btnStepInto);
        panel.Children.Add(_btnStepOut);
        panel.Children.Add(Ui.VerticalSeparator());

        _btnBuild = MakeLabeledButton(Icons.Build, "Build", "Build Solution (Ctrl+Shift+B)", () => _ = BuildSolutionAsync(false), "#F1F1F1", out _);
        _btnCancelBuild = Ui.ToolButton(Icons.Stop, "Cancel Build", CancelBuild, "#F14C4C");
        _btnCancelBuild.IsVisible = false;
        panel.Children.Add(_btnBuild);
        panel.Children.Add(_btnCancelBuild);
        panel.Children.Add(Ui.VerticalSeparator());
        panel.Children.Add(Ui.LabeledToolButton(Icons.Link, "Add Reference", "Add Reference... (DLL, NuGet, project)", () => _ = ShowAddReferenceDialogAsync(), "#7FD3FF"));

        bar.Child = panel;
        return bar;
    }

    private static Button MakeLabeledButton(string icon, string label, string tip, Action onClick, string iconColor, out TextBlock labelBlock)
    {
        var iconEl = Ui.Icon(icon, 15, iconColor);
        labelBlock = Ui.TextBlock(label, 12, "#F1F1F1");
        var stack = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5 };
        stack.Children.Add(iconEl);
        stack.Children.Add(labelBlock);
        var button = new Button
        {
            Content = stack,
            Padding = new Thickness(8, 4),
            Height = 28,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            CornerRadius = new CornerRadius(2),
            VerticalAlignment = VerticalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
        };
        button.Classes.Add("tool");
        ToolTip.SetTip(button, tip);
        button.Click += (_, _) => onClick();
        return button;
    }

    // =====================================================================
    // Main area layout
    // =====================================================================

    private Grid BuildMainArea()
    {
        _mainGrid = new Grid { Background = Ui.Bg };
        _mainGrid.ColumnDefinitions = new ColumnDefinitions();
        _mainGrid.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(0)) { MinWidth = 0 });
        _mainGrid.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(0, GridUnitType.Pixel)));
        _mainGrid.ColumnDefinitions.Add(new ColumnDefinition(1, GridUnitType.Star) { MinWidth = 360 });
        _mainGrid.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(4, GridUnitType.Pixel)));
        _mainGrid.ColumnDefinitions.Add(new ColumnDefinition(_rightWidth) { MinWidth = 260 });

        // Center: tabs + editor + bottom dock
        _centerGrid = new Grid { Background = Ui.Bg };
        _centerGrid.RowDefinitions.Add(new RowDefinition(new GridLength(35, GridUnitType.Pixel)));
        _centerGrid.RowDefinitions.Add(new RowDefinition(1, GridUnitType.Star) { MinHeight = 200 });
        _centerGrid.RowDefinitions.Add(new RowDefinition(new GridLength(4, GridUnitType.Pixel)));
        _centerGrid.RowDefinitions.Add(new RowDefinition(_bottomHeight) { MinHeight = 100 });
        Grid.SetColumn(_centerGrid, 2);
        _mainGrid.Children.Add(_centerGrid);

        // Document tab strip
        var tabBorder = new Border
        {
            Background = Ui.PanelAlt,
            BorderBrush = Ui.Border,
            BorderThickness = new Thickness(0, 0, 0, 1),
        };
        _tabPanel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Bottom };
        _tabScroll = new ScrollViewer
        {
            Content = _tabPanel,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Height = 35,
        };
        tabBorder.Child = _tabScroll;
        _centerGrid.Children.Add(tabBorder);

        // Editor host
        _editorHost = new Border { Background = Ui.Bg, ClipToBounds = true };
        Grid.SetRow(_editorHost, 1);
        _centerGrid.Children.Add(_editorHost);

        _bottomSplitter = MakeGridSplitter(GridResizeDirection.Rows, Cursor.Parse("SizeNorthSouth"));
        Grid.SetRow(_bottomSplitter, 2);
        _centerGrid.Children.Add(_bottomSplitter);

        var bottom = BuildBottomDock();
        Grid.SetRow(bottom, 3);
        _centerGrid.Children.Add(bottom);

        _rightSplitter = MakeGridSplitter(GridResizeDirection.Columns, Cursor.Parse("SizeWestEast"));
        Grid.SetColumn(_rightSplitter, 3);
        _mainGrid.Children.Add(_rightSplitter);

        // Right dock: Solution Explorer on top, Git Changes / Properties underneath it.
        var sideGrid = new Grid { Background = Ui.Panel };
        sideGrid.RowDefinitions.Add(new RowDefinition(1, GridUnitType.Star) { MinHeight = 150 });
        sideGrid.RowDefinitions.Add(new RowDefinition(new GridLength(4, GridUnitType.Pixel)));
        sideGrid.RowDefinitions.Add(new RowDefinition(new GridLength(300, GridUnitType.Pixel)) { MinHeight = 150 });
        var explorerPanel = BuildExplorerPanel();
        sideGrid.Children.Add(explorerPanel);
        var sideSplitter = MakeGridSplitter(GridResizeDirection.Rows, Cursor.Parse("SizeNorthSouth"));
        Grid.SetRow(sideSplitter, 1);
        sideGrid.Children.Add(sideSplitter);
        var lowerDock = BuildRightDock();
        Grid.SetRow(lowerDock, 2);
        sideGrid.Children.Add(lowerDock);

        _rightDock = new Border
        {
            Background = Ui.Panel,
            Child = sideGrid,
        };
        Grid.SetColumn(_rightDock, 4);
        _mainGrid.Children.Add(_rightDock);
        _leftDock = _rightDock;
        _leftSplitter = _rightSplitter;

        return _mainGrid;
    }

    private static GridSplitter MakeGridSplitter(GridResizeDirection direction, Cursor cursor)
    {
        var splitter = new GridSplitter
        {
            Background = Ui.Brush("#1E1E1E"),
            ResizeDirection = direction,
            ShowsPreview = false,
            Cursor = cursor,
            MinWidth = 0,
            MinHeight = 0,
        };
        return splitter;
    }

    private Control BuildRightDock()
    {
        var grid = new Grid { RowDefinitions = new RowDefinitions("32,*") };
        var header = new Border
        {
            Background = Ui.PanelAlt,
            BorderBrush = Ui.Border,
            BorderThickness = new Thickness(0, 0, 0, 1),
        };
        var tabs = new StackPanel { Orientation = Orientation.Horizontal };
        tabs.Children.Add(BuildRightTabButton("git", "GIT CHANGES"));
        tabs.Children.Add(BuildRightTabButton("properties", "PROPERTIES"));
        header.Child = tabs;
        grid.Children.Add(header);

        _rightContentHost = new Border { Background = Ui.Panel };
        Grid.SetRow(_rightContentHost, 1);
        grid.Children.Add(_rightContentHost);

        _rightPanels["git"] = BuildGitPanel();
        _rightPanels["properties"] = BuildPropertiesPanel();
        SelectRightTab("git");
        return grid;
    }

    private Button BuildRightTabButton(string key, string label)
    {
        var tb = new TextBlock { Text = label, FontSize = 10.5, FontWeight = FontWeight.SemiBold, Foreground = Ui.TextMuted, VerticalAlignment = VerticalAlignment.Center };
        var button = new Button
        {
            Content = tb,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0, 0, 0, 2),
            BorderBrush = Brushes.Transparent,
            CornerRadius = new CornerRadius(0),
            Padding = new Thickness(11, 7, 11, 6),
            Height = 31,
            VerticalAlignment = VerticalAlignment.Bottom,
            VerticalContentAlignment = VerticalAlignment.Center,
        };
        button.Click += (_, _) => SelectRightTab(key);
        _rightTabButtons[key] = button;
        return button;
    }

    private void SelectRightTab(string key)
    {
        _activeRightTab = key;
        foreach (var (k, b) in _rightTabButtons)
        {
            var active = k == key;
            b.BorderBrush = active ? Ui.Accent : Brushes.Transparent;
            if (b.Content is TextBlock tb)
            {
                tb.Foreground = active ? Ui.Text : Ui.TextMuted;
            }
        }
        if (_rightContentHost != null && _rightPanels.TryGetValue(key, out var panel))
            _rightContentHost.Child = panel;
        if (key == "properties") UpdatePropertiesPanel(_selectedTreeRow?.Tag, _selectedTreeRow);
        if (_miViewRight != null) _miViewRight.IsChecked = _rightDockVisible;
    }

    private void ShowRightDock(string tab)
    {
        if (!_rightDockVisible) SetRightDockVisible(true);
        SelectRightTab(tab);
    }

    private void FocusCommitPanel()
    {
        ShowRightDock("git");
        Dispatcher.UIThread.Post(() => _gitCommitBox?.Focus());
    }

    // =====================================================================
    // Status bar
    // =====================================================================

    private Control BuildStatusBar()
    {
        var bar = new Border { Background = Ui.Accent, Height = 24, Padding = new Thickness(8, 0, 10, 0) };
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };

        var left = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        _statusText = new TextBlock { Text = "Ready", Foreground = Brushes.White, FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
        left.Children.Add(_statusText);
        left.Children.Add(StatusSeparator());
        left.Children.Add(StatusChip(Icons.GitBranch, "main", out _statusBranch, "Git branch", () => ShowRightDock("git")));
        left.Children.Add(StatusChip(Icons.Error, "0", out _statusErrors, "Errors — open Error List", () => { SelectBottom(BottomPanel.ErrorList); EnsureBottomVisible(); }, "#FFB4B4"));
        left.Children.Add(StatusChip(Icons.Warning, "0", out _statusWarnings, "Warnings — open Error List", () => { SelectBottom(BottomPanel.ErrorList); EnsureBottomVisible(); }, "#FFE08A"));
        _statusBuild = new TextBlock { Text = "", Foreground = Brushes.White, FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
        left.Children.Add(_statusBuild);
        grid.Children.Add(left);

        var right = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 0, VerticalAlignment = VerticalAlignment.Center };
        _statusCaret = new TextBlock { Text = "Ln 1, Col 1", Foreground = Brushes.White, FontSize = 11.5, Margin = new Thickness(0, 0, 16, 0), VerticalAlignment = VerticalAlignment.Center };
        right.Children.Add(_statusCaret);
        right.Children.Add(StatusText("Spaces: 4"));
        right.Children.Add(StatusText("UTF-8"));
        right.Children.Add(StatusText("LF"));
        _statusTfm = StatusText("No project");
        right.Children.Add(_statusTfm);
        right.Children.Add(StatusText("Visual pinguin", marginRight: 0));
        Grid.SetColumn(right, 1);
        grid.Children.Add(right);

        bar.Child = grid;
        return bar;
    }

    private static TextBlock StatusText(string text, double marginRight = 16) => new()
    {
        Text = text,
        Foreground = Brushes.White,
        FontSize = 11.5,
        Margin = new Thickness(0, 0, marginRight, 0),
        VerticalAlignment = VerticalAlignment.Center,
    };

    private static Border StatusSeparator() => new()
    {
        Width = 1,
        Height = 12,
        Background = new SolidColorBrush(Color.Parse("#55FFFFFF")),
        Margin = new Thickness(0, 0, 8, 0),
        VerticalAlignment = VerticalAlignment.Center,
    };

    private static Control StatusChip(string icon, string initial, out TextBlock text, string tip, Action onClick, string iconColor = "#FFFFFF")
    {
        var btn = new Button
        {
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(4, 2),
            CornerRadius = new CornerRadius(2),
            Height = 22,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 4, 0),
        };
        btn.Classes.Add("status");
        var stack = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, VerticalAlignment = VerticalAlignment.Center };
        stack.Children.Add(Ui.Icon(icon, 11, iconColor));
        text = new TextBlock { Text = initial, Foreground = Brushes.White, FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center };
        stack.Children.Add(text);
        btn.Content = stack;
        ToolTip.SetTip(btn, tip);
        btn.Click += (_, _) => onClick();
        return btn;
    }

    // =====================================================================
    // Documents & tabs
    // =====================================================================

    private void RebuildTabs()
    {
        if (_tabPanel == null) return;
        _tabPanel.Children.Clear();
        foreach (var doc in _documents)
        {
            var active = ReferenceEquals(doc, _activeDoc);
            var isStart = doc.IsStartPage;
            var tabGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,Auto,Auto"), VerticalAlignment = VerticalAlignment.Center };
            var icon = BuildTabIcon(doc);
            icon.Margin = new Thickness(0, 0, 6, 0);
            tabGrid.Children.Add(icon);
            var title = new TextBlock
            {
                Text = doc.Title,
                FontSize = 12,
                Foreground = active ? Ui.Text : Ui.Brush("#B8B8B8"),
                VerticalAlignment = VerticalAlignment.Center,
                MaxWidth = 190,
                TextTrimming = TextTrimming.CharacterEllipsis,
            };
            Grid.SetColumn(title, 1);
            tabGrid.Children.Add(title);

            var dirty = new TextBlock
            {
                Text = "●",
                FontSize = 9,
                Foreground = Ui.Brush("#F1F1F1"),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(6, 0, 0, 0),
                IsVisible = doc.IsDirty,
            };
            ToolTip.SetTip(dirty, "Unsaved changes");
            Grid.SetColumn(dirty, 2);
            tabGrid.Children.Add(dirty);

            var close = new Button
            {
                Content = Ui.Icon(Icons.Close, 9, "#C8C8C8"),
                Width = 20,
                Height = 20,
                Padding = new Thickness(0),
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                CornerRadius = new CornerRadius(2),
                Margin = new Thickness(4, 0, 0, 0),
                HorizontalContentAlignment = HorizontalAlignment.Center,
                VerticalContentAlignment = VerticalAlignment.Center,
            };
            close.Classes.Add("flat");
            ToolTip.SetTip(close, "Close (Ctrl+W)");
            var capturedDoc = doc;
            close.Click += (_, e) => { e.Handled = true; _ = CloseDocumentAsync(capturedDoc); };
            Grid.SetColumn(close, 3);
            tabGrid.Children.Add(close);

            var tab = new Border
            {
                Background = active ? Ui.Bg : Ui.Brush("#2D2D30"),
                BorderBrush = active ? Ui.Accent : Ui.Brush("#3F3F46"),
                BorderThickness = new Thickness(0, 2, 1, 0),
                Padding = new Thickness(10, 0, 6, 0),
                Height = 34,
                Child = tabGrid,
                Cursor = new Cursor(StandardCursorType.Hand),
            };
            if (active)
            {
                tab.BorderBrush = Ui.Accent;
            }
            else
            {
                tab.PointerEntered += (_, _) => { if (!ReferenceEquals(doc, _activeDoc)) tab.Background = Ui.Brush("#323236"); };
                tab.PointerExited += (_, _) => { if (!ReferenceEquals(doc, _activeDoc)) tab.Background = Ui.Brush("#2D2D30"); };
            }
            tab.PointerPressed += (_, e) =>
            {
                if (e.GetCurrentPoint(tab).Properties.IsMiddleButtonPressed)
                {
                    _ = CloseDocumentAsync(capturedDoc);
                    e.Handled = true;
                    return;
                }
                if (e.GetCurrentPoint(tab).Properties.IsLeftButtonPressed)
                    ActivateDocument(capturedDoc);
            };
            _tabPanel.Children.Add(tab);
        }
        UpdateWindowTitle();
    }

    private static Control BuildTabIcon(EditorDocument doc)
    {
        if (doc.IsStartPage)
            return new Border
            {
                Width = 18,
                Height = 18,
                Child = Ui.Icon(Icons.Home, 14, "#7FD3FF"),
                VerticalAlignment = VerticalAlignment.Center,
            };

        var ext = Path.GetExtension(doc.FilePath).ToLowerInvariant();
        if (ext == ".cs")
            return new Border
            {
                Width = 16,
                Height = 15,
                CornerRadius = new CornerRadius(2),
                Background = Ui.Brush("#1F6F43"),
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock { Text = "C#", FontSize = 8, FontWeight = FontWeight.Bold, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
            };
        if (Path.GetFileName(doc.Title) == ".gitignore")
            return new Border
            {
                Width = 16,
                Height = 15,
                CornerRadius = new CornerRadius(2),
                Background = Ui.Brush("#C9512A"),
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock { Text = "G", FontSize = 8.5, FontWeight = FontWeight.Bold, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
            };
        return new Border
        {
            Width = 16,
            Height = 16,
            Child = Ui.Icon(Icons.NewFile, 13, "#9AB8D8"),
            VerticalAlignment = VerticalAlignment.Center,
        };
    }

    private void UpdateWindowTitle()
    {
        var sol = _solution;
        if (sol != null)
        {
            var proj = sol.PrimaryProject;
            _titleSolutionText.Text = sol.HasBuildableProject
                ? $"{sol.Name}  —  {proj?.Name} ({proj?.TargetFramework})"
                : $"Folder: {sol.Name}";
        }
        else
        {
            _titleSolutionText.Text = "No solution opened";
        }
        var dirty = _activeDoc?.IsDirty == true ? " ●" : "";
        Title = $"{(_activeDoc != null ? _activeDoc.Title + dirty + " — " : "")}Visual pinguin";
    }

    private void SaveCurrentBuffer()
    {
        if (_activeDoc == null || _activeDoc.IsStartPage) return;
        if (_codeEditor.HasDocument && _activeDoc.FilePath == _codeEditor.FilePath || _codeEditor.HasDocument && _activeDoc.IsUntitled)
        {
            _docBuffers[_activeDoc.Id] = _codeEditor.Text;
        }
    }

    private void ActivateDocument(EditorDocument doc)
    {
        if (ReferenceEquals(_activeDoc, doc))
        {
            if (!doc.IsStartPage) _codeEditor.FocusEditor();
            return;
        }
        SaveCurrentBuffer();
        _activeDoc = doc;
        ShowDocument(doc);
        RebuildTabs();
        UpdatePropertiesPanel(_selectedTreeRow?.Tag, _selectedTreeRow);
    }

    private void ShowDocument(EditorDocument doc)
    {
        if (doc.IsStartPage)
        {
            _codeEditor.UnloadDocument();
            _startPage ??= new StartPageView(
                () => _ = NewProjectFlowAsync(),
                template => _ = NewProjectFlowAsync(template),
                () => _ = OpenProjectFlowAsync(),
                () => _ = OpenFolderFlowAsync(),
                OpenSolutionAsync);
            _startPage.UpdateRecents(_settings);
            _editorHost.Child = _startPage;
            _statusCaret.Text = "Ln -, Col -";
            UpdateUndoRedo();
            UpdateWindowTitle();
            return;
        }

        _editorHost.Child = _codeEditor;
        var text = _docBuffers.TryGetValue(doc.Id, out var buffer) ? buffer : doc.OriginalText ?? string.Empty;
        var bps = GetBreakpointsForFile(doc.FilePath).Select(b => (b.Line, b.Enabled));
        int? debugLine = null;
        if (_isPaused && _debugLocationLine != null && !string.IsNullOrEmpty(_debugLocationFile) && string.Equals(Path.GetFullPath(_debugLocationFile), Path.GetFullPath(doc.FilePath), StringComparison.OrdinalIgnoreCase))
            debugLine = _debugLocationLine;
        _codeEditor.LoadDocument(doc.IsUntitled ? null : doc.FilePath, text, _completionEngine, _learner, _settings, bps, debugLine);
        _statusCaret.Text = $"Ln 1, Col 1";
        UpdateUndoRedo();
        UpdateWindowTitle();
        if (_activeDoc != null && ReferenceEquals(_activeDoc, doc))
            Dispatcher.UIThread.Post(() => _codeEditor.FocusEditor(), DispatcherPriority.Background);
    }

    private void OnEditorContentChanged()
    {
        if (_activeDoc == null || _activeDoc.IsStartPage) return;
        var text = _codeEditor.Text;
        _docBuffers[_activeDoc.Id] = text;
        var dirty = !string.Equals(text, _activeDoc.SavedText ?? string.Empty, StringComparison.Ordinal);
        if (dirty != _activeDoc.IsDirty)
        {
            _activeDoc.IsDirty = dirty;
            RebuildTabs();
        }
        if (_activeDoc.FilePath.Length > 0 && _activeDoc.Title is not ("Start Page"))
        {
            // Keep status bar caret up to date via caret events; nothing heavy per keystroke here.
        }
        UpdateUndoRedo();
    }

    private void OnEditorCaretChanged(int line, int column)
    {
        if (_activeDoc == null || _activeDoc.IsStartPage) return;
        _statusCaret.Text = $"Ln {line}, Col {column}";
    }

    private void UpdateUndoRedo()
    {
        if (_btnUndo == null || _btnRedo == null) return;
        var file = _activeDoc != null && !_activeDoc.IsStartPage && _codeEditor.HasDocument;
        _btnUndo.IsEnabled = file && _codeEditor.CanUndo;
        _btnRedo.IsEnabled = file && _codeEditor.CanRedo;
    }

    private void ShowStartPage()
    {
        if (_activeDoc != null && !_activeDoc.IsStartPage) SaveCurrentBuffer();
        var existing = _documents.FirstOrDefault(d => d.IsStartPage);
        if (existing == null)
        {
            existing = new EditorDocument { Title = "Start Page", IsStartPage = true };
            _documents.Add(existing);
        }
        _activeDoc = existing;
        ShowDocument(existing);
        RebuildTabs();
    }

    private void NewUntitledDocument(string? content = null, string? title = null)
    {
        _untitledCounter++;
        var doc = new EditorDocument
        {
            Title = title ?? $"Untitled-{_untitledCounter}.cs",
            OriginalText = content ?? "using System;\n\nnamespace MyProject;\n\npublic class Class1\n{\n    \n}\n",
            SavedText = string.Empty,
            IsDirty = false,
        };
        _documents.Add(doc);
        _docBuffers[doc.Id] = doc.OriginalText!;
        ActivateDocument(doc);
        WaitAndFocusEditor();
    }

    private void WaitAndFocusEditor() => Dispatcher.UIThread.Post(() => _codeEditor.FocusEditor(), DispatcherPriority.Background);

    // =====================================================================
    // External file change detection
    // =====================================================================

    private void WatchDocumentFile(EditorDocument doc)
    {
        if (doc.IsUntitled || doc.IsStartPage || string.IsNullOrWhiteSpace(doc.FilePath)) return;
        try
        {
            var full = Path.GetFullPath(doc.FilePath);
            if (_fileWatchers.ContainsKey(full)) return;
            var dir = Path.GetDirectoryName(full);
            var name = Path.GetFileName(full);
            if (string.IsNullOrEmpty(dir) || string.IsNullOrEmpty(name) || !Directory.Exists(dir)) return;

            var watcher = new FileSystemWatcher(dir, name)
            {
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size | NotifyFilters.CreationTime,
                IncludeSubdirectories = false,
                EnableRaisingEvents = true,
            };

            FileSystemEventHandler onChange = (_, e) => ScheduleExternalReload(full);
            RenamedEventHandler onRename = (_, e) => ScheduleExternalReload(full);

            watcher.Changed += onChange;
            watcher.Created += onChange;
            watcher.Deleted += onChange;
            watcher.Renamed += onRename;
            _fileWatchers[full] = watcher;
        }
        catch
        {
            // File watching is best-effort.
        }
    }

    private void UnwatchDocumentFile(string? filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath)) return;
        try
        {
            var full = Path.GetFullPath(filePath);
            if (_fileReloadCts.TryGetValue(full, out var cts))
            {
                _fileReloadCts.Remove(full);
                cts.Cancel();
                cts.Dispose();
            }
            if (_fileWatchers.TryGetValue(full, out var watcher))
            {
                _fileWatchers.Remove(full);
                watcher.EnableRaisingEvents = false;
                watcher.Dispose();
            }
        }
        catch { }
    }

    private void ScheduleExternalReload(string fullPath)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (_fileReloadCts.TryGetValue(fullPath, out var old))
            {
                old.Cancel();
                old.Dispose();
            }
            var cts = new CancellationTokenSource();
            _fileReloadCts[fullPath] = cts;
            _ = HandleExternalReloadDebouncedAsync(fullPath, cts.Token);
        });
    }

    private async Task HandleExternalReloadDebouncedAsync(string fullPath, CancellationToken ct)
    {
        try
        {
            await Task.Delay(350, ct);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        if (ct.IsCancellationRequested) return;
        await ReloadDocumentFromDiskIfNeededAsync(fullPath);
    }

    private async Task ReloadDocumentFromDiskIfNeededAsync(string fullPath)
    {
        var doc = _documents.FirstOrDefault(d => !d.IsUntitled && !d.IsStartPage
            && string.Equals(Path.GetFullPath(d.FilePath), fullPath, StringComparison.OrdinalIgnoreCase));
        if (doc == null) return;

        if (_suppressFileReloadUntil.TryGetValue(fullPath, out var until) && DateTime.UtcNow < until)
            return;

        if (!File.Exists(fullPath))
        {
            SetStatus($"File deleted on disk: {doc.Title}");
            return;
        }

        string diskText;
        try
        {
            diskText = await ReadFileTextWithRetryAsync(fullPath);
        }
        catch
        {
            return;
        }

        var currentSaved = doc.SavedText ?? string.Empty;
        if (string.Equals(NormalizeLineEndings(diskText), NormalizeLineEndings(currentSaved), StringComparison.Ordinal))
            return;

        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            // Re-check after async read.
            if (!_documents.Contains(doc)) return;
            var currentSaved = doc.SavedText ?? string.Empty;
            if (string.Equals(NormalizeLineEndings(diskText), NormalizeLineEndings(currentSaved), StringComparison.Ordinal))
                return;

            doc.SavedText = diskText;
            doc.OriginalText = diskText;

            if (!doc.IsDirty)
            {
                _docBuffers[doc.Id] = diskText;
                if (ReferenceEquals(doc, _activeDoc))
                {
                    var caret = _codeEditor.CaretOffset;
                    var bps = GetBreakpointsForFile(doc.FilePath).Select(b => (b.Line, b.Enabled));
                    int? debugLine = null;
                    if (_isPaused && _debugLocationLine != null && !string.IsNullOrEmpty(_debugLocationFile)
                        && string.Equals(Path.GetFullPath(_debugLocationFile), Path.GetFullPath(doc.FilePath), StringComparison.OrdinalIgnoreCase))
                        debugLine = _debugLocationLine;
                    _codeEditor.LoadDocument(doc.FilePath, diskText, _completionEngine, _learner, _settings, bps, debugLine);
                    _codeEditor.CaretOffset = Math.Min(caret, _codeEditor.TextLength);
                }
                doc.IsDirty = false;
                RebuildTabs();
                SetStatus($"Updated from disk: {doc.Title}");
                _ = ResetCompletionAsync();
            }
            else
            {
                // Keep user's unsaved edits but remember the new disk baseline for future comparisons.
                SetStatus($"External change detected (unsaved local edits kept): {doc.Title}");
            }
        });
    }

    private static string NormalizeLineEndings(string text) => text.Replace("\r\n", "\n");

    private static async Task<string> ReadFileTextWithRetryAsync(string path)
    {
        Exception? last = null;
        for (int i = 0; i < 4; i++)
        {
            try
            {
                using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                using var sr = new StreamReader(fs);
                return await sr.ReadToEndAsync();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                last = ex;
                await Task.Delay(80);
            }
        }
        throw last ?? new IOException("Failed to read file.");
    }

    private async Task CheckOpenDocumentsForExternalChangesAsync()
    {
        var docs = _documents.Where(d => !d.IsUntitled && !d.IsStartPage && !string.IsNullOrWhiteSpace(d.FilePath)).ToList();
        foreach (var doc in docs)
        {
            try
            {
                await ReloadDocumentFromDiskIfNeededAsync(Path.GetFullPath(doc.FilePath));
            }
            catch { }
        }
    }

    private void SuppressNextFileReload(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath)) return;
        _suppressFileReloadUntil[Path.GetFullPath(filePath)] = DateTime.UtcNow.AddSeconds(1.5);
    }

    private async Task<bool> OpenFileAsync(string path, int? line = null, int? column = null, bool activate = true)
    {
        try
        {
            path = Path.GetFullPath(path);
            var existing = _documents.FirstOrDefault(d => !d.IsUntitled && !d.IsStartPage && string.Equals(d.FilePath, path, StringComparison.OrdinalIgnoreCase));
            if (existing != null)
            {
                WatchDocumentFile(existing);
                if (activate) ActivateDocument(existing);
                if (line != null) { _codeEditor.GoToLine(line.Value, column ?? 1); }
                _ = ReloadDocumentFromDiskIfNeededAsync(Path.GetFullPath(path));
                return true;
            }
            if (!File.Exists(path)) return false;
            var ext = Path.GetExtension(path).ToLowerInvariant();
            if (ext is ".dll" or ".exe" or ".png" or ".jpg" or ".jpeg" or ".ico" or ".nupkg" or ".zip" or ".pdb")
            {
                await Dialogs.MessageAsync(this, "Open file", $"Cannot open a binary file in the text editor:\n{path}");
                return false;
            }
            var text = await File.ReadAllTextAsync(path);
            var doc = new EditorDocument
            {
                FilePath = path,
                Title = Path.GetFileName(path),
                OriginalText = text,
                SavedText = text,
                IsDirty = false,
            };
            _documents.Add(doc);
            _docBuffers[doc.Id] = text;
            WatchDocumentFile(doc);
            if (activate) ActivateDocument(doc);
            if (line != null) _codeEditor.GoToLine(line.Value, column ?? 1);
            return true;
        }
        catch (Exception ex)
        {
            await Dialogs.MessageAsync(this, "Open file", $"Failed to open the file:\n{path}\n\n{ex.Message}");
            return false;
        }
    }

    private async Task<bool> SaveActiveAsync()
    {
        if (_activeDoc == null || _activeDoc.IsStartPage) return false;
        SaveCurrentBuffer();
        return await SaveDocumentAsync(_activeDoc, promptUntitled: true);
    }

    private async Task<bool> SaveActiveAsAsync()
    {
        if (_activeDoc == null || _activeDoc.IsStartPage) return false;
        SaveCurrentBuffer();
        return await SaveDocumentAsAsync(_activeDoc);
    }

    private async Task<bool> SaveDocumentAsAsync(EditorDocument doc)
    {
        if (doc.IsStartPage) return false;
        var startDir = doc.IsUntitled ? (_solution?.RootDirectory ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)) : Path.GetDirectoryName(doc.FilePath);
        var picked = await Dialogs.PickSaveFileAsync(this, "Save File As", doc.Title, new[] { Dialogs.CSharpFiles, Dialogs.AllFiles }, startDir, Path.GetExtension(doc.FilePath) is ".cs" or "" ? ".cs" : null);
        if (string.IsNullOrWhiteSpace(picked)) return false;
        if (!doc.IsUntitled)
        {
            if (!File.Exists(picked))
            {
                // Save As creates a new document/tab rather than redirecting the existing file unexpectedly.
                var text = _docBuffers.TryGetValue(doc.Id, out var t) ? t : _codeEditor.Text;
                try
                {
                    var dir = Path.GetDirectoryName(picked);
                    if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                    await File.WriteAllTextAsync(picked, text);
                    var newDoc = new EditorDocument { FilePath = picked, Title = Path.GetFileName(picked), OriginalText = text, SavedText = text, IsDirty = false };
                    _documents.Add(newDoc);
                    _docBuffers[newDoc.Id] = text;
                    WatchDocumentFile(newDoc);
                    ActivateDocument(newDoc);
                    await AfterFileSavedAsync(newDoc, isNewFile: true);
                    return true;
                }
                catch (Exception ex)
                {
                    await Dialogs.MessageAsync(this, "Save As", "Failed to save the file:\n" + ex.Message);
                    return false;
                }
            }
            else
            {
                doc.FilePath = picked;
                doc.Title = Path.GetFileName(picked);
            }
        }
        else
        {
            doc.FilePath = picked;
            doc.Title = Path.GetFileName(picked);
        }
        var ok = await SaveDocumentCoreAsync(doc, isNewFile: !_docBuffers.ContainsKey("saved:" + doc.Id));
        return ok;
    }

    private async Task<bool> SaveDocumentAsync(EditorDocument doc, bool promptUntitled)
    {
        if (doc.IsStartPage) return false;
        if (ReferenceEquals(doc, _activeDoc)) SaveCurrentBuffer();
        if (doc.IsUntitled)
        {
            if (!promptUntitled) return false;
            var startDir = _solution?.RootDirectory ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var picked = await Dialogs.PickSaveFileAsync(this, "Save File As", doc.Title, new[] { Dialogs.CSharpFiles, Dialogs.AllFiles }, startDir, ".cs");
            if (string.IsNullOrWhiteSpace(picked)) return false;
            doc.FilePath = picked;
            doc.Title = Path.GetFileName(picked);
        }
        var text = _docBuffers.TryGetValue(doc.Id, out var buffer) ? buffer : doc.OriginalText ?? string.Empty;
        try
        {
            var dir = Path.GetDirectoryName(doc.FilePath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            SuppressNextFileReload(doc.FilePath);
            await File.WriteAllTextAsync(doc.FilePath, text);
            doc.SavedText = text;
            doc.OriginalText = text;
            doc.IsDirty = false;
            _docBuffers[doc.Id] = text;
            await AfterFileSavedAsync(doc, isNewFile: false);
            return true;
        }
        catch (Exception ex)
        {
            await Dialogs.MessageAsync(this, "Save", $"Failed to save the file:\n{doc.FilePath}\n\n{ex.Message}");
            return false;
        }
    }

    private async Task<bool> SaveDocumentCoreAsync(EditorDocument doc, bool isNewFile)
    {
        var text = _docBuffers.TryGetValue(doc.Id, out var buffer) ? buffer : doc.OriginalText ?? string.Empty;
        try
        {
            var dir = Path.GetDirectoryName(doc.FilePath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            SuppressNextFileReload(doc.FilePath);
            await File.WriteAllTextAsync(doc.FilePath, text);
            doc.SavedText = text;
            doc.OriginalText = text;
            doc.IsDirty = false;
            _docBuffers[doc.Id] = text;
            WatchDocumentFile(doc);
            await AfterFileSavedAsync(doc, isNewFile);
            return true;
        }
        catch (Exception ex)
        {
            await Dialogs.MessageAsync(this, "Save", $"Failed to save the file:\n{doc.FilePath}\n\n{ex.Message}");
            return false;
        }
    }

    private async Task AfterFileSavedAsync(EditorDocument doc, bool isNewFile)
    {
        WatchDocumentFile(doc);
        if (ReferenceEquals(doc, _activeDoc))
        {
            _codeEditor.RecordLearning(_codeEditor.Text);
            RebuildTabs();
        }
        var fileName = Path.GetFileName(doc.FilePath);
        if (fileName.Equals(".gitignore", StringComparison.OrdinalIgnoreCase) || fileName.Equals(".git/info/exclude", StringComparison.OrdinalIgnoreCase))
        {
            RefreshIgnoreState();
            RebuildExplorer();
        }
        else if (_solution != null && IsUnderDirectory(doc.FilePath, _solution.RootDirectory))
        {
            if (isNewFile) RefreshIgnoreState();
            RebuildExplorer();
        }
        if (doc.FilePath.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
            _ = ResetCompletionAsync();
        await RefreshGitAsync();
        SetStatus($"Saved {doc.Title}");
    }

    private async Task<bool> SaveAllAsync(bool autoSave)
    {
        if (_activeDoc != null && !_activeDoc.IsStartPage) SaveCurrentBuffer();
        var anySaved = false;
        foreach (var doc in _documents.Where(d => !d.IsStartPage && d.IsDirty).ToList())
        {
            if (doc.IsUntitled && autoSave) continue;
            if (autoSave)
            {
                if (!doc.IsUntitled)
                {
                    if (!await SaveDocumentAsync(doc, promptUntitled: false)) return false;
                    anySaved = true;
                }
            }
            else
            {
                if (doc.IsUntitled)
                {
                    var ok = await SaveDocumentAsync(doc, promptUntitled: true);
                    if (!ok) return false;
                    anySaved = true;
                }
                else
                {
                    if (!await SaveDocumentAsync(doc, promptUntitled: false)) return false;
                    anySaved = true;
                }
            }
        }
        if (!autoSave)
        {
            if (anySaved) SetStatus("All files saved");
            else SetStatus("Nothing to save");
        }
        return true;
    }

    private async Task CloseActiveTabAsync()
    {
        if (_activeDoc != null) await CloseDocumentAsync(_activeDoc);
    }

    private async Task CloseDocumentAsync(EditorDocument doc)
    {
        if (ReferenceEquals(doc, _activeDoc)) SaveCurrentBuffer();
        if (doc.IsDirty)
        {
            var save = await Dialogs.ConfirmAsync(this, "Visual pinguin", $"Save changes to {doc.Title} before closing?", "Save", "Don't Save");
            if (save)
            {
                if (!await SaveDocumentAsync(doc, promptUntitled: true)) return;
            }
        }
        var index = _documents.IndexOf(doc);
        if (index < 0) return;
        _documents.RemoveAt(index);
        _docBuffers.Remove(doc.Id);
        if (ReferenceEquals(doc, _activeDoc))
        {
            _activeDoc = null;
            if (_documents.Count == 0)
            {
                ShowStartPage();
                return;
            }
            var next = _documents[Math.Clamp(index, 0, _documents.Count - 1)];
            _activeDoc = next;
            ShowDocument(next);
            RebuildTabs();
        }
        else
        {
            RebuildTabs();
        }
        UpdateUndoRedo();
    }

    private async Task CloseAllTabsAsync(bool includeStartPage)
    {
        foreach (var doc in _documents.ToList())
        {
            if (doc.IsStartPage && !includeStartPage) continue;
            if (doc.IsDirty)
            {
                // CloseDocumentAsync asks for confirmation; stop if the user aborts via save dialog.
                var before = _documents.Count;
                await CloseDocumentAsync(doc);
                if (_documents.Contains(doc)) return;
            }
            else
            {
                if (ReferenceEquals(doc, _activeDoc)) SaveCurrentBuffer();
                var index = _documents.IndexOf(doc);
                if (index >= 0) _documents.RemoveAt(index);
                _docBuffers.Remove(doc.Id);
            }
        }
        if (_documents.Count == 0)
        {
            ShowStartPage();
            return;
        }
        if (_activeDoc == null || !_documents.Contains(_activeDoc))
        {
            _activeDoc = _documents[^1];
            ShowDocument(_activeDoc);
        }
        RebuildTabs();
    }

    private async Task<bool> ConfirmDiscardDirtyAsync()
    {
        if (_activeDoc != null && !_activeDoc.IsStartPage) SaveCurrentBuffer();
        foreach (var doc in _documents.Where(d => !d.IsStartPage && d.IsDirty).ToList())
        {
            var save = await Dialogs.ConfirmAsync(this, "Visual pinguin", $"Save changes to {doc.Title} before continuing?", "Save", "Don't Save");
            if (save)
            {
                if (!await SaveDocumentAsync(doc, promptUntitled: true)) return false;
            }
        }
        return true;
    }

    private void CycleTabs(int delta)
    {
        if (_documents.Count == 0) return;
        var index = _activeDoc != null ? _documents.IndexOf(_activeDoc) : 0;
        index = (index + delta) % _documents.Count;
        if (index < 0) index += _documents.Count;
        ActivateDocument(_documents[index]);
    }

    // =====================================================================
    // Layout toggles
    // =====================================================================

    private void SetLeftDockVisible(bool visible)
    {
        // Solution Explorer lives in the right-hand dock (above Git Changes / Properties).
        SetRightDockVisible(visible);
        if (_miViewLeft != null) _miViewLeft.IsChecked = visible;
    }

    private void ToggleLeftDock() => SetLeftDockVisible(!_leftDockVisible);

    private void SetRightDockVisible(bool visible)
    {
        if (!visible && _rightDockVisible && _mainGrid.ColumnDefinitions[4].ActualWidth > 0)
            _rightWidth = new GridLength(Math.Max(220, _mainGrid.ColumnDefinitions[4].ActualWidth), GridUnitType.Pixel);
        _rightDockVisible = visible;
        _leftDockVisible = visible;
        _rightDock.IsVisible = visible;
        _rightSplitter.IsVisible = visible;
        _mainGrid.ColumnDefinitions[4].Width = visible ? _rightWidth : new GridLength(0);
        _mainGrid.ColumnDefinitions[4].MinWidth = visible ? 260 : 0;
        _mainGrid.ColumnDefinitions[3].Width = visible ? new GridLength(4, GridUnitType.Pixel) : new GridLength(0);
        if (_miViewRight != null) _miViewRight.IsChecked = visible;
        if (_miViewLeft != null) _miViewLeft.IsChecked = visible;
    }

    private void EnsureBottomVisible() => SetBottomDockVisible(true);

    private void SetBottomDockVisible(bool visible)
    {
        if (!visible && _bottomDockVisible && _centerGrid.RowDefinitions[3].ActualHeight > 0)
            _bottomHeight = new GridLength(Math.Max(100, _centerGrid.RowDefinitions[3].ActualHeight), GridUnitType.Pixel);
        _bottomDockVisible = visible;
        _bottomDock.IsVisible = visible;
        _bottomSplitter.IsVisible = visible;
        _centerGrid.RowDefinitions[3].Height = visible ? _bottomHeight : new GridLength(0);
        _centerGrid.RowDefinitions[3].MinHeight = visible ? 100 : 0;
        _centerGrid.RowDefinitions[2].Height = visible ? new GridLength(4, GridUnitType.Pixel) : new GridLength(0);
        if (_miViewBottom != null) _miViewBottom.IsChecked = visible;
    }

    private void ResetLayout()
    {
        _leftWidth = new GridLength(0, GridUnitType.Pixel);
        _rightWidth = new GridLength(360, GridUnitType.Pixel);
        _bottomHeight = new GridLength(255, GridUnitType.Pixel);
        SetLeftDockVisible(true);
        SetRightDockVisible(true);
        SetBottomDockVisible(true);
        _mainGrid.ColumnDefinitions[0].Width = new GridLength(0);
        _mainGrid.ColumnDefinitions[4].Width = _rightWidth;
        _centerGrid.RowDefinitions[3].Height = _bottomHeight;
        SetStatus("Layout reset");
    }

    // =====================================================================
    // Project flows
    // =====================================================================

    private async Task NewProjectFlowAsync(string? templateId = null)
    {
        if (!await ConfirmDiscardDirtyAsync()) return;
        var dialog = new NewProjectDialog(_settings, templateId);
        var request = await dialog.ShowDialog<NewProjectRequest?>(this);
        if (request == null) return;
        SetStatus("Creating project...");
        try
        {
            var sol = await ProjectService.CreateProjectAsync(
                request.Template,
                request.Name,
                request.Location,
                request.InitGit,
                request.AddServerReferences ? request.ServerManagedFolder : null);
            if (request.AddServerReferences && !string.IsNullOrWhiteSpace(request.ServerManagedFolder) && ScpReferenceService.IsManagedFolder(request.ServerManagedFolder))
                _settings.ServerManagedFolder = request.ServerManagedFolder;
            await LoadSolutionIntoIdeAsync(sol, string.IsNullOrEmpty(sol.FilePath) ? sol.RootDirectory : sol.FilePath, openEntryFile: true);
            AppendOutput("Build", $"Created project {request.Template.Name}: {request.Name}" + Environment.NewLine);
            var primary = _solution?.PrimaryProject;
            if (primary != null)
            {
                AppendOutput("Build", $"  csproj: {primary.CsprojPath}" + Environment.NewLine);
                AppendOutput("Build", $"  target: {primary.TargetFramework}, output: {primary.OutputType}" + Environment.NewLine);
                AppendOutput("Build", $"  references: {string.Join(", ", primary.References.Select(r => r.DisplayName))}" + Environment.NewLine);
            }
            AppendOutput("Git", request.InitGit ? "Initialized empty Git repository (branch main)." + Environment.NewLine : "Git repository was not initialized for this project." + Environment.NewLine);
            SetStatus($"Project {request.Name} created");
            ShowRightDock("git");
            await RefreshGitAsync();
        }
        catch (Exception ex)
        {
            SetStatus("Project creation failed");
            await Dialogs.MessageAsync(this, "New Project", "Failed to create the project:\n" + ex.Message);
        }
    }

    private async Task OpenProjectFlowAsync()
    {
        if (!await ConfirmDiscardDirtyAsync()) return;
        var path = await Dialogs.PickOpenFileAsync(this, "Open Project or Solution", new[] { Dialogs.ProjectFiles, Dialogs.AllFiles }, _solution?.RootDirectory);
        if (!string.IsNullOrWhiteSpace(path)) await OpenSolutionAsync(path);
    }

    private async Task OpenFolderFlowAsync()
    {
        if (!await ConfirmDiscardDirtyAsync()) return;
        var path = await Dialogs.PickFolderAsync(this, "Open Folder", _solution?.RootDirectory ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
        if (!string.IsNullOrWhiteSpace(path)) await OpenSolutionAsync(path);
    }

    private async Task OpenSolutionAsync(string path)
    {
        if (!await ConfirmDiscardDirtyAsync()) return;
        try
        {
            SetStatus("Opening...");
            var sol = await ProjectService.OpenAsync(path);
            await LoadSolutionIntoIdeAsync(sol, string.IsNullOrEmpty(sol.FilePath) ? sol.RootDirectory : sol.FilePath, openEntryFile: true);
            SetStatus($"Opened {sol.Name}");
        }
        catch (Exception ex)
        {
            SetStatus("Open failed");
            await Dialogs.MessageAsync(this, "Open Project", $"Failed to open the project:\n{path}\n\n{ex.Message}");
        }
    }

    private async Task LoadSolutionIntoIdeAsync(SolutionInfo sol, string recentPath, bool openEntryFile)
    {
        _solution = sol;
        foreach (var d in _documents) UnwatchDocumentFile(d.FilePath);
        _documents.Clear();
        _docBuffers.Clear();
        _activeDoc = null;
        _startPage = null;
        _lastBuild = null;
        ClearDebugLocation();
        _errorItems.Clear();

        SettingsService.AddRecentProject(_settings, recentPath);
        RebuildRecentMenu();

        var primary = sol.PrimaryProject;
        _learner = primary != null ? new SuggestionLearner(Path.GetFullPath(primary.CsprojPath)) : null;
        _expanded.Clear();
        foreach (var p in sol.Projects)
        {
            SeedExpandedState(p);
        }
        if (sol.HasBuildableProject) _expanded.Add("sln");
        _selectedTreeRow = null;
        _selectedExplorerRowId = null;
        _explorerFilter = string.Empty;
        if (_explorerSearch != null) _explorerSearch.Text = string.Empty;

        RefreshIgnoreState();
        RebuildExplorer();
        UpdateProjectUi();
        UpdateErrorList();
        _codeEditor.UnloadDocument();
        _editorHost.Child = null;

        string? entryFile = null;
        if (openEntryFile && primary != null)
        {
            entryFile = FindEntryFile(primary);
        }

        RebuildTabs();
        if (!string.IsNullOrEmpty(entryFile) && File.Exists(entryFile))
        {
            await OpenFileAsync(entryFile, activate: true);
        }
        else
        {
            ShowStartPage();
        }

        _startPage?.UpdateRecents(_settings);
        RebuildBreakpointsPanel();
        UpdateEditorBreakpoints();
        await ResetCompletionAsync();
        await RefreshGitAsync();
        UpdateDebugUiState();
        AppendOutput("Debug", $"Loaded {sol.Name} ({sol.Projects.Count} project(s))." + Environment.NewLine);
    }

    private static string? FindEntryFile(ProjectInfo project)
    {
        var preferred = new[] { "Plugin.cs", "Program.cs" }.Select(n => Path.Combine(project.Directory, n)).FirstOrDefault(File.Exists);
        if (preferred != null) return preferred;
        try
        {
            return Directory.EnumerateFiles(project.Directory, "*.cs", SearchOption.AllDirectories)
                .Where(f => !IsInBuildFolder(project.Directory, f))
                .OrderBy(f => f.Length)
                .FirstOrDefault();
        }
        catch
        {
            return null;
        }
    }

    private static bool IsInBuildFolder(string root, string file)
    {
        var rel = Path.GetRelativePath(root, file).Replace('\\', '/');
        return rel.StartsWith("bin/", StringComparison.OrdinalIgnoreCase) || rel.StartsWith("obj/", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsUnderDirectory(string path, string directory)
    {
        try
        {
            var full = Path.GetFullPath(path);
            var dir = Path.GetFullPath(directory).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            return full.StartsWith(dir, StringComparison.OrdinalIgnoreCase) || full.Equals(dir.TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    private void UpdateProjectUi()
    {
        var primary = _solution?.PrimaryProject;
        if (_statusTfm != null)
        {
            _statusTfm.Text = primary != null
                ? $"{primary.TargetFramework} · {_configCombo?.SelectedItem as string ?? "Debug"}"
                : "No project";
        }
        UpdateWindowTitle();
        UpdateDebugUiState();
    }

    private async Task ResetCompletionAsync()
    {
        var project = _solution?.PrimaryProject;
        if (project == null) return;
        try
        {
            await _completionEngine.ResetAsync(project, _solution?.RootDirectory);
        }
        catch
        {
        }
    }

    private void SetStatus(string text)
    {
        if (_statusText != null) _statusText.Text = text;
    }

    private void ShowWorkspaceStatus()
    {
        var msg = _solution?.PrimaryProject != null
            ? $"Roslyn completion workspace\n\nProject: {_solution.PrimaryProject.Name}\nDocuments: {_completionEngine.DocumentCount}\nMetadata references: {_completionEngine.ReferenceCount}\nLearned entries: {_codeEditor.LearnedCount}\n{(string.IsNullOrEmpty(_completionEngine.LastError) ? "Status: OK" : "Last error: " + _completionEngine.LastError)}\n\nSuggestions are computed locally by the Roslyn CompletionService."
            : "No project is loaded.";
        _ = Dialogs.MessageAsync(this, "Roslyn Workspace Status", msg);
    }

    private async Task ResetLearnedAsync()
    {
        if (!await Dialogs.ConfirmAsync(this, "Reset Local Learning Data", "Remove all locally learned words for the current project?", "Reset", "Cancel")) return;
        _codeEditor.ResetLearned();
        SetStatus("Local learning data reset");
    }

    private async Task ShowOptionsAsync()
    {
        var dialog = new OptionsDialog(_settings, () => _codeEditor.LearnedCount, () => _codeEditor.ResetLearned());
        var ok = await dialog.ShowDialog<bool?>(this);
        if (ok != true) return;
        _configCombo.SelectedItem = _settings.BuildConfiguration == "Release" ? "Release" : "Debug";
        _codeEditor.ApplySettings(_settings);
        RefreshIgnoreState();
        RebuildExplorer();
        UpdateProjectUi();
        SetStatus("Options saved");
    }

    private async Task ShowAboutAsync()
    {
        var readme = FindAppReadme();
        var dialog = new AboutDialog(readme);
        await dialog.ShowDialog<bool?>(this);
    }

    private static string? FindAppReadme()
    {
        var candidates = new[]
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Projects", "VisualPinguin", "README.md"),
            Path.Combine(AppContext.BaseDirectory, "README.md"),
        };
        return candidates.FirstOrDefault(File.Exists);
    }

    private async Task OpenAppReadmeAsync()
    {
        var readme = FindAppReadme();
        if (readme != null) await OpenFileAsync(readme);
        else await Dialogs.MessageAsync(this, "README", "Application README.md was not found.");
    }

    private void OpenConfigFolder()
    {
        try
        {
            Directory.CreateDirectory(SettingsService.ConfigDirectory);
            Process.Start(new ProcessStartInfo("xdg-open", $"\"{SettingsService.ConfigDirectory}\"") { UseShellExecute = false });
        }
        catch (Exception ex)
        {
            SetStatus("Cannot open config folder: " + ex.Message);
        }
    }

    private void OpenProjectFolderInFileManager()
    {
        var dir = _solution?.RootDirectory;
        if (string.IsNullOrEmpty(dir)) { SetStatus("No project opened"); return; }
        try
        {
            Process.Start(new ProcessStartInfo("xdg-open", $"\"{dir}\"") { UseShellExecute = false });
        }
        catch (Exception ex)
        {
            SetStatus("Cannot open folder: " + ex.Message);
        }
    }

    // =====================================================================
    // Keyboard shortcuts & lifetime
    // =====================================================================

    private void OnGlobalKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Handled) return;
        var ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control);
        var shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        var alt = e.KeyModifiers.HasFlag(KeyModifiers.Alt);

        if (e.Key == Key.F5)
        {
            if (ctrl && shift) _ = RestartDebuggingAsync();
            else if (ctrl) _ = StartWithoutDebuggingAsync();
            else if (shift) _ = StopDebuggingAsync();
            else _ = StartOrContinueDebuggingAsync();
            e.Handled = true;
            return;
        }
        if (e.Key == Key.F9 && !ctrl && !shift && !alt)
        {
            ToggleBreakpointAtCaret();
            e.Handled = true;
            return;
        }
        if (e.Key == Key.F10 && !ctrl && !shift && !alt)
        {
            _ = StepOverAsync();
            e.Handled = true;
            return;
        }
        if (e.Key == Key.F11 && !ctrl && !alt)
        {
            if (shift) _ = StepOutAsync();
            else _ = StepIntoAsync();
            e.Handled = true;
            return;
        }
        if (ctrl && !alt)
        {
            if (shift && e.Key == Key.B) { _ = BuildSolutionAsync(false); e.Handled = true; return; }
            if (e.Key == Key.S)
            {
                if (shift) _ = SaveAllAsync(false);
                else _ = SaveActiveAsync();
                e.Handled = true;
                return;
            }
            if (e.Key == Key.N)
            {
                if (shift) _ = NewProjectFlowAsync();
                else if (alt) _ = NewFileInProjectAsync(null);
                else NewUntitledDocument();
                e.Handled = true;
                return;
            }
            if (shift && e.Key == Key.O) { _ = OpenProjectFlowAsync(); e.Handled = true; return; }
            if (!shift && e.Key == Key.W) { _ = CloseActiveTabAsync(); e.Handled = true; return; }
            if (!shift && e.Key == Key.F)
            {
                if (_activeDoc != null && !_activeDoc.IsStartPage && _codeEditor.OpenFind()) e.Handled = true;
                return;
            }
            if (e.Key == Key.Tab)
            {
                CycleTabs(shift ? -1 : 1);
                e.Handled = true;
                return;
            }
        }
    }

    private void OnWindowClosing(object? sender, WindowClosingEventArgs e)
    {
        try
        {
            _settings.WindowMaximized = WindowState == WindowState.Maximized;
            if (WindowState == WindowState.Normal)
            {
                _settings.WindowWidth = Width;
                _settings.WindowHeight = Height;
            }
            _settings.LastProject = _solution != null ? (string.IsNullOrEmpty(_solution.FilePath) ? _solution.RootDirectory : _solution.FilePath) : _settings.LastProject;
            SettingsService.Save(_settings);
            SaveBreakpoints();
            SaveWatches();
            KillTerminal();
            if (_buildCts != null) { try { _buildCts.Cancel(); } catch { } }
            if (_dap != null)
            {
                try { _dap.DisposeAsync().AsTask().Wait(1200); } catch { }
                _dap = null;
            }
        }
        catch
        {
        }
    }
}

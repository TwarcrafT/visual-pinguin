using System.Text.RegularExpressions;
using System.Xml;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using AvaloniaEdit;
using AvaloniaEdit.CodeCompletion;
using AvaloniaEdit.Document;
using AvaloniaEdit.Highlighting;
using AvaloniaEdit.Highlighting.Xshd;
using AvaloniaEdit.Rendering;
using VisualPinguin.Models;
using VisualPinguin.Services;
using VisualPinguin.Styles;

namespace VisualPinguin.Controls;

public sealed record SnippetDefinition(string Trigger, string Description, string Template);

public sealed class CodeEditor : UserControl
{
    public TextEditor Editor { get; }
    private readonly BreakpointMargin _margin = new();
    private readonly DebugLineRenderer _debugRenderer = new();
    private readonly Canvas _overlay = new() { ClipToBounds = true };
    private readonly Border _popupBorder;
    private readonly ListBox _list;
    private readonly TextBlock _footer;
    private readonly List<CompletionEntry> _entries = new();
    private readonly List<SnippetDefinition> _snippets;

    private CompletionEngine? _engine;
    private SuggestionLearner? _learner;
    private AppSettings _settings = new();
    private CancellationTokenSource? _completionCts;
    private bool _loading;
    private bool _popupVisible;
    private bool _accepting;
    private string _completionPath = string.Empty;

    public string FilePath { get; private set; } = string.Empty;
    public bool HasDocument { get; private set; }
    public string Text => Editor.Text;
    public int CaretLine => Editor.TextArea.Caret.Line;
    public int CaretColumn => Editor.TextArea.Caret.Column;
    public bool CanUndo => Editor.CanUndo;
    public bool CanRedo => Editor.CanRedo;

    public int CaretOffset
    {
        get => Editor.CaretOffset;
        set => Editor.CaretOffset = Math.Clamp(value, 0, Editor.Document?.TextLength ?? 0);
    }

    public int TextLength => Editor.Document?.TextLength ?? 0;

    public event Action? ContentChanged;
    public event Action<int, int>? CaretChanged;
    public event Action<int>? ToggleBreakpointRequested;
    public event Action<string>? CompletionAccepted;

    public CodeEditor()
    {
        _snippets = new List<SnippetDefinition>
        {
            new("cw", "Console.WriteLine();", "Console.WriteLine(|);"),
            new("prop", "Property with get/set", "public int MyProperty { get; set; }|"),
            new("ctor", "Constructor", "public ClassName(|)\n{\n    \n}"),
            new("for", "for loop", "for (int i = 0; i < |; i++)\n{\n    \n}"),
            new("foreach", "foreach loop", "foreach (var item in |)\n{\n    \n}"),
            new("if", "if statement", "if (|)\n{\n    \n}"),
            new("while", "while loop", "while (|)\n{\n    \n}"),
            new("class", "Class declaration", "public class |\n{\n    \n}"),
            new("try", "try/catch block", "try\n{\n    |\n}\ncatch (Exception ex)\n{\n    \n}"),
            new("main", "Main method", "public static void Main(string[] args)\n{\n    |\n}"),
            new("using", "using directive", "using |;"),
        };

        Editor = new TextEditor
        {
            ShowLineNumbers = true,
            FontFamily = Ui.MonoFont,
            FontSize = 13.5,
            Background = Ui.Bg,
            Foreground = Ui.Brush("#D4D4D4"),
            LineNumbersForeground = Ui.Brush("#858585"),
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            WordWrap = false,
            Padding = new Thickness(0),
        };
        Editor.SyntaxHighlighting = LoadVs2022Highlighting();
        Editor.Options.IndentationSize = 4;
        Editor.Options.ConvertTabsToSpaces = true;
        Editor.Options.HighlightCurrentLine = true;
        Editor.Options.EnableHyperlinks = false;
        Editor.Options.EnableEmailHyperlinks = false;
        Editor.Options.AllowScrollBelowDocument = true;
        Editor.Options.ShowBoxForControlCharacters = false;
        Editor.Options.CutCopyWholeLine = true;
        Editor.Options.AcceptsTab = true;
        Editor.Options.EnableTextDragDrop = false;

        var area = Editor.TextArea;
        area.SelectionBrush = new SolidColorBrush(Color.Parse("#264F78"));
        area.SelectionForeground = null;
        area.SelectionCornerRadius = 0;
        area.Caret.CaretBrush = Ui.Brush("#AEAFAD");
        area.TextView.CurrentLineBackground = new SolidColorBrush(Color.Parse("#242426"));
        area.TextView.BackgroundRenderers.Add(_debugRenderer);

        _margin.ToggleRequested = line => ToggleBreakpointRequested?.Invoke(line);
        area.LeftMargins.Insert(0, _margin);

        Editor.TextChanged += OnEditorTextChanged;
        Editor.PointerWheelChanged += (_, e) =>
        {
            if (!e.KeyModifiers.HasFlag(KeyModifiers.Control)) return;
            ZoomBy(e.Delta.Y > 0 ? 1 : -1);
            e.Handled = true;
        };
        area.Caret.PositionChanged += OnCaretPositionChanged;
        area.TextEntered += OnTextEntered;
        Editor.AddHandler(KeyDownEvent, OnPreviewKeyDown, RoutingStrategies.Tunnel);
        area.PointerPressed += (_, _) => HideCompletion();

        // Completion overlay (drawn above the editor, anchored at the caret).
        _list = new ListBox
        {
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(0),
            ItemTemplate = new FuncDataTemplate<CompletionEntry>((entry, _) => BuildCompletionRow(entry)),
        };
        _list.Classes.Add("completion");
        _list.SelectionChanged += (_, _) =>
        {
            if (_list.SelectedItem is CompletionEntry entry && _footer != null)
                _footer.Text = FormatDescription(entry);
        };
        _list.PointerReleased += (_, e) =>
        {
            if (_list.SelectedItem is CompletionEntry entry && _popupVisible)
            {
                AcceptCompletion(entry);
                e.Handled = true;
            }
        };
        _list.DoubleTapped += (_, e) =>
        {
            if (_list.SelectedItem is CompletionEntry entry && _popupVisible)
            {
                AcceptCompletion(entry);
                e.Handled = true;
            }
        };

        _footer = new TextBlock
        {
            FontSize = 11.5,
            Foreground = Ui.Brush("#B8B8B8"),
            Margin = new Thickness(9, 5, 9, 5),
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        var footerBorder = new Border
        {
            Background = Ui.Brush("#2D2D30"),
            BorderBrush = Ui.Border,
            BorderThickness = new Thickness(0, 1, 0, 0),
            Child = _footer,
        };
        var grid = new Grid { RowDefinitions = new RowDefinitions("*,Auto") };
        grid.Children.Add(_list);
        Grid.SetRow(footerBorder, 1);
        grid.Children.Add(footerBorder);

        _popupBorder = new Border
        {
            Width = 420,
            MaxHeight = 310,
            Background = Ui.Brush("#252526"),
            BorderBrush = Ui.Brush("#45454B"),
            BorderThickness = new Thickness(1),
            BoxShadow = new BoxShadows(new BoxShadow { Blur = 12, OffsetY = 4, Color = Color.FromArgb(140, 0, 0, 0) }),
            IsVisible = false,
            Child = grid,
            ClipToBounds = true,
        };

        _overlay.Children.Add(_popupBorder);
        var root = new Grid();
        root.Children.Add(Editor);
        root.Children.Add(_overlay);
        Content = root;

        Editor.TemplateApplied += (_, _) => EnsureGutterMargin();
        Loaded += (_, _) => EnsureGutterMargin();
    }

    private static IHighlightingDefinition LoadVs2022Highlighting()
    {
        try
        {
            using var stream = typeof(CodeEditor).Assembly.GetManifestResourceStream("VisualPinguin.Assets.csharp-vs2022.xshd");
            if (stream != null)
            {
                using var reader = XmlReader.Create(stream);
                var definition = HighlightingLoader.Load(reader, HighlightingManager.Instance);
                if (definition != null)
                {
                    HighlightingManager.Instance.RegisterHighlighting("C# (VS2022 Dark)", new[] { ".cs" }, definition);
                    return definition;
                }
            }
        }
        catch
        {
        }
        return HighlightingManager.Instance.GetDefinition("C#")!;
    }

    /// <summary>Ctrl + mouse wheel zoom (font size is persisted in settings).</summary>
    private void ZoomBy(double delta)
    {
        _settings.EditorFontSize = Math.Clamp(_settings.EditorFontSize + delta, 9, 40);
        Editor.FontSize = _settings.EditorFontSize;
        try { Services.SettingsService.Save(_settings); } catch { }
    }

    private void EnsureGutterMargin()
    {
        if (!Editor.TextArea.LeftMargins.Contains(_margin))
            Editor.TextArea.LeftMargins.Insert(0, _margin);
    }

    private Control BuildCompletionRow(CompletionEntry entry)
    {
        if (entry is null) return new Border { Height = 23 };
        var row = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,Auto,*,Auto"),
            Height = 23,
            Background = Brushes.Transparent,
        };
        var badge = new Border
        {
            Width = 16,
            Height = 16,
            CornerRadius = new CornerRadius(2),
            Background = Ui.Brush("#2D2D30"),
            Margin = new Thickness(8, 0, 7, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock
            {
                Text = entry.Glyph,
                FontSize = 10,
                FontWeight = FontWeight.Bold,
                Foreground = Ui.Brush(entry.GlyphColor),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            },
        };
        row.Children.Add(badge);
        var name = new TextBlock
        {
            Text = entry.DisplayText,
            FontSize = 12.5,
            Foreground = entry.FromLearner ? Ui.Brush("#FFE08A") : Ui.Brush("#E8E8E8"),
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Margin = new Thickness(0, 0, 10, 0),
        };
        Grid.SetColumn(name, 2);
        row.Children.Add(name);
        var tag = new TextBlock
        {
            Text = entry.FromLearner ? "learned" : entry.FromSnippet ? "snippet" : entry.Tag,
            FontSize = 10.5,
            Foreground = Ui.TextMuted,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 9, 0),
        };
        Grid.SetColumn(tag, 3);
        row.Children.Add(tag);
        return row;
    }

    private static string FormatDescription(CompletionEntry entry)
    {
        if (!string.IsNullOrWhiteSpace(entry.Description)) return entry.Description;
        return entry.Tag;
    }

    // ------------------------------------------------------------------
    // Document lifecycle
    // ------------------------------------------------------------------

    public void LoadDocument(string? filePath, string text, CompletionEngine? engine, SuggestionLearner? learner, AppSettings settings, IEnumerable<(int Line, bool Enabled)> breakpoints, int? debugLine)
    {
        HideCompletion();
        _engine = engine;
        _learner = learner;
        _settings = settings;
        FilePath = filePath ?? string.Empty;
        _completionPath = string.IsNullOrEmpty(filePath) ? Path.Combine(Path.GetTempPath(), "untitled.cs") : filePath;
        _loading = true;
        try
        {
            Editor.FontSize = settings.EditorFontSize;
            var document = new TextDocument(text) { FileName = string.IsNullOrEmpty(filePath) ? null : filePath };
            Editor.Document = document;
            Editor.CaretOffset = 0;
            Editor.ScrollToHome();
            SetBreakpoints(breakpoints);
            SetDebugLine(debugLine);
            HasDocument = true;
        }
        finally
        {
            _loading = false;
        }
        CaretChanged?.Invoke(CaretLine, CaretColumn);
    }

    public void UnloadDocument()
    {
        HideCompletion();
        HasDocument = false;
    }

    public void ApplySettings(AppSettings settings)
    {
        _settings = settings;
        Editor.FontSize = settings.EditorFontSize;
    }

    public void RefreshEditorTheme()
    {
        Editor.Background = Ui.Bg;
        Editor.Foreground = Ui.Brush("#D4D4D4");
        Editor.LineNumbersForeground = Ui.Brush("#858585");
        Editor.TextArea.SelectionBrush = new SolidColorBrush(Color.Parse("#264F78"));
        Editor.TextArea.TextView.CurrentLineBackground = new SolidColorBrush(Color.Parse("#242426"));
        Editor.TextArea.Caret.CaretBrush = Ui.Brush("#AEAFAD");
    }

    public void FocusEditor()
    {
        Editor.Focus();
        Editor.TextArea.Focus();
    }

    public void SelectOffset(int offset, int length = 0)
    {
        offset = Math.Clamp(offset, 0, Editor.Document.TextLength);
        Editor.CaretOffset = offset;
        Editor.Select(offset, Math.Clamp(length, 0, Editor.Document.TextLength - offset));
        Editor.ScrollTo(Editor.TextArea.Caret.Line, Editor.TextArea.Caret.Column);
    }

    public void GoToLine(int line, int column = 1)
    {
        if (!HasDocument) return;
        var doc = Editor.Document;
        line = Math.Clamp(line, 1, Math.Max(1, doc.LineCount));
        var docLine = doc.GetLineByNumber(line);
        var offset = docLine.Offset + Math.Clamp(column - 1, 0, Math.Max(0, docLine.Length));
        Editor.CaretOffset = offset;
        Editor.ScrollTo(line, column);
        FocusEditor();
    }

    public void GoToMatch(int offset)
    {
        SelectOffset(offset, 0);
        FocusEditor();
    }

    public void Undo() => Editor.Undo();
    public void Redo() => Editor.Redo();
    public void SelectAll() => Editor.SelectAll();
    public void Copy() => Editor.Copy();
    public void Cut() => Editor.Cut();
    public void Paste() => Editor.Paste();

    public bool OpenFind()
    {
        try
        {
            var panel = Editor.SearchPanel;
            if (panel == null) return false;
            panel.Background = Ui.Panel;
            panel.BorderBrush = Ui.Border;
            panel.Foreground = Ui.Text;
            Editor.Focus();
            panel.Open();
            return true;
        }
        catch
        {
            return false;
        }
    }

    public void RecordLearning(string text)
    {
        if (!_settings.LearnFromTyping) return;
        _learner?.LearnFromText(text);
    }

    public int LearnedCount => _learner?.Count ?? 0;
    public void ResetLearned() => _learner?.ResetProject();

    // ------------------------------------------------------------------
    // Breakpoints / debug line
    // ------------------------------------------------------------------

    public void SetBreakpoints(IEnumerable<(int Line, bool Enabled)> breakpoints)
    {
        _margin.Breakpoints.Clear();
        foreach (var (line, enabled) in breakpoints)
            _margin.Breakpoints[line] = enabled;
        _margin.Refresh();
    }

    public void SetDebugLine(int? line)
    {
        _debugRenderer.Line = line;
        _margin.DebugLine = line;
        _margin.Refresh();
        Editor.TextArea.TextView.InvalidateLayer(KnownLayer.Background);
    }

    // ------------------------------------------------------------------
    // Events
    // ------------------------------------------------------------------

    private void OnEditorTextChanged(object? sender, EventArgs e)
    {
        if (_loading) return;
        ContentChanged?.Invoke();
    }

    private void OnCaretPositionChanged(object? sender, EventArgs e)
    {
        CaretChanged?.Invoke(CaretLine, CaretColumn);
        if (_popupVisible && !_accepting)
            HideCompletion();
    }

    private void OnTextEntered(object? sender, TextInputEventArgs e)
    {
        if (_loading || _accepting) return;
        var text = e.Text ?? string.Empty;
        if (text.Length == 0) return;
        var ch = text[0];

        if (ch == '.')
        {
            _ = RequestCompletionsAsync(explicitRequest: false, immediate: true);
            return;
        }

        if (char.IsLetterOrDigit(ch) || ch == '_')
        {
            if (_settings.AutoCompletion || _popupVisible)
                _ = RequestCompletionsAsync(explicitRequest: false, immediate: false);
            return;
        }

        if (_popupVisible) HideCompletion();
    }

    private void OnPreviewKeyDown(object? sender, KeyEventArgs e)
    {
        if (_popupVisible)
        {
            if (e.Key == Key.Down)
            {
                MoveSelection(1);
                e.Handled = true;
                return;
            }
            if (e.Key == Key.Up)
            {
                MoveSelection(-1);
                e.Handled = true;
                return;
            }
            if (e.Key == Key.PageDown)
            {
                MoveSelection(8);
                e.Handled = true;
                return;
            }
            if (e.Key == Key.PageUp)
            {
                MoveSelection(-8);
                e.Handled = true;
                return;
            }
            if ((e.Key == Key.Enter || e.Key == Key.Tab) && (e.KeyModifiers == KeyModifiers.None || e.KeyModifiers == KeyModifiers.Shift))
            {
                if (_list.SelectedItem is CompletionEntry entry)
                {
                    AcceptCompletion(entry);
                    e.Handled = true;
                    return;
                }
            }
            if (e.Key == Key.Escape)
            {
                HideCompletion();
                e.Handled = true;
                return;
            }
            if (e.Key is Key.Left or Key.Right or Key.Home or Key.End)
            {
                HideCompletion();
                return;
            }
        }

        if (e.Key == Key.Space && e.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            _ = RequestCompletionsAsync(explicitRequest: true, immediate: true);
            e.Handled = true;
            return;
        }

        if (e.Key == Key.F9 && e.KeyModifiers == KeyModifiers.None)
        {
            ToggleBreakpointRequested?.Invoke(CaretLine);
            e.Handled = true;
        }
    }

    private void MoveSelection(int delta)
    {
        if (_entries.Count == 0) return;
        var index = _list.SelectedIndex;
        if (index < 0) index = 0;
        index = (index + delta) % _entries.Count;
        if (index < 0) index += _entries.Count;
        _list.SelectedIndex = index;
        _list.ScrollIntoView(index);
    }

    // ------------------------------------------------------------------
    // Completion
    // ------------------------------------------------------------------

    public void RequestExplicitCompletion()
    {
        _ = RequestCompletionsAsync(explicitRequest: true, immediate: true);
    }

    private async Task RequestCompletionsAsync(bool explicitRequest, bool immediate)
    {
        try
        {
            if (_engine == null || !HasDocument) { HideCompletion(); return; }
            _completionCts?.Cancel();
            _completionCts?.Dispose();
            var cts = new CancellationTokenSource();
            _completionCts = cts;

            if (!immediate)
            {
                await Task.Delay(85, cts.Token);
            }

            var text = Editor.Text;
            var caret = Editor.CaretOffset;
            var path = _completionPath;

            var result = await _engine.GetCompletionsAsync(path, text, caret, explicitRequest, cts.Token);
            if (cts.IsCancellationRequested || _loading || !HasDocument) return;
            if (Editor.CaretOffset != caret || Editor.Text != text)
            {
                // Text or caret moved while Roslyn was working; skip this stale result.
                return;
            }

            if (result == null)
            {
                HideCompletion();
                return;
            }

            var entries = new List<CompletionEntry>();
            var prefix = result.Prefix;
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            // 1. Snippets (when not in a member-access context)
            if (_settings.EnableSnippets && !result.IsMemberAccess)
            {
                foreach (var snippet in _snippets)
                {
                    if (prefix.Length == 0 && !explicitRequest) continue;
                    if (prefix.Length > 0 && !snippet.Trigger.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;
                    entries.Add(new CompletionEntry
                    {
                        DisplayText = snippet.Trigger,
                        InsertText = snippet.Template,
                        Description = "Snippet: " + snippet.Description,
                        Tag = "Snippet",
                        Glyph = "✂",
                        GlyphColor = "#F48FB1",
                        ReplaceStart = result.PrefixStart,
                        ReplaceLength = result.ReplaceLength,
                        FromSnippet = true,
                        Priority = 500,
                    });
                    used.Add(snippet.Trigger);
                }
            }

            // 2. Locally learned words (the tiny on-device learner)
            if (_settings.LearnFromTyping && prefix.Length >= 1 && !result.IsMemberAccess)
            {
                foreach (var word in _learner?.Suggest(prefix, 5) ?? new List<string>())
                {
                    if (!used.Add(word)) continue;
                    entries.Add(new CompletionEntry
                    {
                        DisplayText = word,
                        InsertText = word,
                        Description = "Learned suggestion (local) — press Tab to accept",
                        Tag = "Learned",
                        Glyph = "★",
                        GlyphColor = "#FFD166",
                        ReplaceStart = result.PrefixStart,
                        ReplaceLength = result.ReplaceLength,
                        FromLearner = true,
                        Priority = 400,
                    });
                }
            }

            // 3. Roslyn items
            foreach (var item in result.Entries)
            {
                if (!used.Add(item.DisplayText)) continue;
                entries.Add(item);
            }

            entries.Sort((a, b) => CompareEntries(a, b, prefix));
            if (entries.Count == 0)
            {
                HideCompletion();
                return;
            }

            _list.ItemsSource = null;
            _entries.Clear();
            _entries.AddRange(entries);
            _list.ItemsSource = _entries;
            _list.SelectedIndex = 0;
            _footer.Text = _entries.Count > 0 ? FormatDescription(_entries[0]) : string.Empty;
            ShowCompletionPopup();
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine("Completion failed: " + ex);
            HideCompletion();
        }
    }

    private static int CompareEntries(CompletionEntry a, CompletionEntry b, string prefix)
    {
        int Rank(CompletionEntry e)
        {
            if (e.FromSnippet && e.DisplayText.Equals(prefix, StringComparison.OrdinalIgnoreCase)) return 0;
            if (e.FromLearner && e.DisplayText.Equals(prefix, StringComparison.OrdinalIgnoreCase)) return 1;
            if (e.FromSnippet) return 2;
            if (e.FromLearner) return 3;
            if (e.DisplayText.StartsWith(prefix, StringComparison.Ordinal) && prefix.Length > 0) return 4;
            return 5;
        }
        var r = Rank(a).CompareTo(Rank(b));
        if (r != 0) return r;
        var p = b.Priority.CompareTo(a.Priority);
        if (p != 0) return p;
        return string.Compare(a.DisplayText, b.DisplayText, StringComparison.OrdinalIgnoreCase);
    }

    private void ShowCompletionPopup()
    {
        _popupVisible = true;
        _popupBorder.IsVisible = true;
        UpdateCompletionPosition();
    }

    private void UpdateCompletionPosition()
    {
        var tv = Editor.TextArea.TextView;
        var canvasW = Bounds.Width;
        var canvasH = Bounds.Height;
        if (canvasW <= 0 || canvasH <= 0) return;

        var caretRect = Editor.TextArea.Caret.CalculateCaretRectangle();
        var origin = tv.TranslatePoint(new Point(0, 0), this) ?? new Point(0, 0);
        var x = origin.X + caretRect.X;
        var y = origin.Y + caretRect.Bottom + 2;
        var lineHeight = Math.Max(12, caretRect.Height);

        _popupBorder.Measure(new Size(420, 310));
        var height = Math.Min(310, _popupBorder.DesiredSize.Height);
        if (height < 40) height = Math.Min(280, 44 + _entries.Count * 23);

        if (y + height > canvasH - 4)
            y = origin.Y + caretRect.Top - height - 2;
        y = Math.Clamp(y, 4, Math.Max(4, canvasH - height - 4));
        if (x + 420 > canvasW - 4)
            x = canvasW - 424;
        x = Math.Max(4, x);

        Canvas.SetLeft(_popupBorder, x);
        Canvas.SetTop(_popupBorder, y);
        _popupBorder.MaxHeight = Math.Min(310, Math.Max(60, canvasH - 8));
    }

    private void HideCompletion()
    {
        if (!_popupVisible) return;
        _popupVisible = false;
        _popupBorder.IsVisible = false;
        _list.ItemsSource = null;
        _entries.Clear();
    }

    private void AcceptCompletion(CompletionEntry entry)
    {
        if (!HasDocument) return;
        try
        {
            _accepting = true;
            var analysis = CompletionEngine.AnalyzeCaret(Editor.Text, Editor.CaretOffset);
            var start = analysis.PrefixStart;
            var length = analysis.ReplaceLength;
            var insert = entry.InsertText;
            var caretInInsert = insert.Length;

            if (entry.FromSnippet)
            {
                var marker = insert.IndexOf('|');
                if (marker >= 0)
                {
                    insert = insert.Remove(marker, 1);
                    caretInInsert = marker;
                }
                if (entry.DisplayText == "ctor")
                {
                    // Replace ClassName placeholder with the actual class name when we can detect it.
                    var className = DetectClassName();
                    if (!string.IsNullOrEmpty(className))
                    {
                        var idx = insert.IndexOf("ClassName", StringComparison.Ordinal);
                        if (idx >= 0)
                        {
                            insert = insert.Remove(idx, "ClassName".Length).Insert(idx, className);
                            if (caretInInsert > idx) caretInInsert += className.Length - "ClassName".Length;
                        }
                    }
                }
            }

            HideCompletion();
            using (Editor.Document.RunUpdate())
            {
                Editor.Document.Replace(start, length, insert);
            }
            Editor.CaretOffset = Math.Clamp(start + caretInInsert, 0, Editor.Document.TextLength);
            _learner?.RecordAcceptance(entry.DisplayText);
            CompletionAccepted?.Invoke(entry.DisplayText);
            FocusEditor();
        }
        finally
        {
            _accepting = false;
        }
    }

    private string? DetectClassName()
    {
        var text = Editor.Text;
        foreach (Match m in Regex.Matches(text, @"\b(?:class|struct|record|interface)\s+([A-Za-z_][A-Za-z0-9_]*)"))
            return m.Groups[1].Value;
        if (!string.IsNullOrEmpty(FilePath))
        {
            var name = Path.GetFileNameWithoutExtension(FilePath);
            if (!string.IsNullOrWhiteSpace(name)) return name;
        }
        return null;
    }
}

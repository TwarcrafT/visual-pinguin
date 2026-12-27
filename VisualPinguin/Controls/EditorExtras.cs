using Avalonia;
using Avalonia.Input;
using Avalonia.Media;
using AvaloniaEdit.Document;
using AvaloniaEdit.Editing;
using AvaloniaEdit.Rendering;
using VisualPinguin.Styles;

namespace VisualPinguin.Controls;

/// <summary>
/// Gutter margin that draws VS-style breakpoints (red dots) and the yellow instruction arrow
/// on the line where the debugger is currently stopped. Clicking toggles a breakpoint.
/// </summary>
public sealed class BreakpointMargin : AbstractMargin
{
    public Dictionary<int, bool> Breakpoints { get; } = new();
    public int? DebugLine { get; set; }
    public Action<int>? ToggleRequested { get; set; }

    private static readonly IBrush BreakpointBrush = Ui.Brush("#E51400");
    private static readonly IPen DisabledPen = new Pen(Ui.Brush("#B33A2B"), 1.4);
    private static readonly IBrush ArrowBrush = Ui.Brush("#FFD866");
    private static readonly IPen ArrowPen = new Pen(Ui.Brush("#8A6D00"), 1);
    private static readonly Geometry ArrowGeometry = Geometry.Parse("M 0,0 L 9,5 L 0,10 Z");

    public void Refresh()
    {
        InvalidateVisual();
    }

    protected override Size MeasureOverride(Size availableSize) => new(18, 0);

    protected override void OnTextViewChanged(TextView oldTextView, TextView newTextView)
    {
        base.OnTextViewChanged(oldTextView, newTextView);
        if (oldTextView != null) oldTextView.ScrollOffsetChanged -= OnScrollOffsetChanged;
        if (newTextView != null) newTextView.ScrollOffsetChanged += OnScrollOffsetChanged;
        InvalidateVisual();
    }

    private void OnScrollOffsetChanged(object? sender, EventArgs e) => InvalidateVisual();

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        var tv = TextView;
        if (tv == null) return;
        tv.EnsureVisualLines();
        var pos = e.GetPosition(tv);
        var line = tv.GetVisualLineFromVisualTop(pos.Y + tv.ScrollOffset.Y)?.FirstDocumentLine.LineNumber;
        if (line != null)
        {
            ToggleRequested?.Invoke(line.Value);
            e.Handled = true;
        }
    }

    public override void Render(DrawingContext drawingContext)
    {
        var tv = TextView;
        if (tv == null || !tv.VisualLinesValid) return;

        var scrollY = tv.ScrollOffset.Y;
        var cx = Bounds.Width / 2.0;
        foreach (var visualLine in tv.VisualLines)
        {
            var lineNumber = visualLine.FirstDocumentLine.LineNumber;
            var cy = visualLine.VisualTop - scrollY + visualLine.Height / 2.0;

            if (Breakpoints.TryGetValue(lineNumber, out var enabled))
            {
                if (enabled)
                    drawingContext.DrawEllipse(BreakpointBrush, null, new Point(cx, cy), 5.2, 5.2);
                else
                    drawingContext.DrawEllipse(null, DisabledPen, new Point(cx, cy), 4.6, 4.6);
            }

            if (DebugLine == lineNumber)
            {
                using (drawingContext.PushTransform(Matrix.CreateTranslation(cx - 5.5, cy - 5)))
                {
                    drawingContext.DrawGeometry(ArrowBrush, ArrowPen, ArrowGeometry);
                }
            }
        }
    }
}

/// <summary>Paints the current debugger line with a translucent yellow band.</summary>
public sealed class DebugLineRenderer : IBackgroundRenderer
{
    public int? Line { get; set; }
    public KnownLayer Layer => KnownLayer.Background;

    private static readonly IBrush Fill = new SolidColorBrush(Color.Parse("#FFD866"), 0.16);
    private static readonly IPen Border = new Pen(new SolidColorBrush(Color.Parse("#FFD866"), 0.35), 1);

    public void Draw(TextView textView, DrawingContext drawingContext)
    {
        if (Line == null || textView.Document == null) return;
        if (textView.Document.LineCount < Line.Value) return;
        if (!textView.VisualLinesValid) return;

        foreach (var visualLine in textView.VisualLines)
        {
            if (Line.Value < visualLine.FirstDocumentLine.LineNumber || Line.Value > visualLine.LastDocumentLine.LineNumber)
                continue;
            var y = visualLine.VisualTop - textView.ScrollOffset.Y;
            var rect = new Rect(0, y, Math.Max(0, textView.Bounds.Width), visualLine.Height);
            drawingContext.FillRectangle(Fill, rect);
            drawingContext.DrawLine(Border, new Point(0, y), new Point(rect.Width, y));
            drawingContext.DrawLine(Border, new Point(0, y + visualLine.Height), new Point(rect.Width, y + visualLine.Height));
        }
    }
}

/// <summary>Subtle squiggle-like underline support (used for diagnostics once available).</summary>
public sealed class DiagnosticUnderlineRenderer : IBackgroundRenderer
{
    public HashSet<int> Lines { get; } = new();
    public KnownLayer Layer => KnownLayer.Selection;

    public void Draw(TextView textView, DrawingContext drawingContext)
    {
    }
}

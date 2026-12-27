using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using VisualPinguin.Styles;

namespace VisualPinguin.Views;

/// <summary>Base class for dark, VS-style modal dialogs with a compact custom title bar.</summary>
public class DialogWindow : Window
{
    private readonly Grid _root;
    private readonly TextBlock _titleText;

    public DialogWindow(string title, double width, double height, bool resizable = false)
    {
        Title = title;
        Width = width;
        Height = height;
        CanResize = resizable;
        SystemDecorations = SystemDecorations.None;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        Background = Ui.Bg;
        Foreground = Ui.Text;
        FontFamily = Ui.UiFont;
        FontSize = 12;
        Icon = Ui.AppWindowIcon();

        _root = new Grid { RowDefinitions = new RowDefinitions("32,*,Auto"), Background = Ui.Bg };
        var titleBar = new Border
        {
            Background = Ui.TitleBar,
            BorderBrush = Ui.Border,
            BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(10, 0, 0, 0),
        };
        var titleGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,*,Auto") };
        var icon = new Image
        {
            Source = Ui.LoadBitmap("avares://VisualPinguin/Assets/visual-pinguin.png"),
            Width = 16,
            Height = 16,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 8, 0),
        };
        titleGrid.Children.Add(icon);
        _titleText = new TextBlock
        {
            Text = title,
            FontSize = 12,
            Foreground = Ui.Text,
            VerticalAlignment = VerticalAlignment.Center,
        };
        Grid.SetColumn(_titleText, 1);
        titleGrid.Children.Add(_titleText);
        var close = new Button
        {
            Content = Ui.Icon(Icons.Close, 13, "#F1F1F1"),
            Width = 42,
            Height = 31,
            Padding = new Thickness(0),
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            CornerRadius = new CornerRadius(0),
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Top,
        };
        close.Classes.Add("tool");
        close.Click += (_, _) => Close();
        Grid.SetColumn(close, 3);
        titleGrid.Children.Add(close);
        titleBar.Child = titleGrid;
        titleBar.PointerPressed += (_, e) =>
        {
            if (e.GetCurrentPoint(titleBar).Properties.IsLeftButtonPressed)
            {
                try { BeginMoveDrag(e); } catch { }
            }
        };
        _root.Children.Add(titleBar);
        var outer = new Border
        {
            BorderBrush = Ui.Brush("#4A4A52"),
            BorderThickness = new Thickness(1),
            Child = _root,
        };
        Content = outer;
        AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                OnEscapePressed();
                e.Handled = true;
            }
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        Opened += (_, _) => OnDialogOpened();
    }

    protected virtual void OnEscapePressed() => Close();
    protected virtual void OnDialogOpened() { }

    protected void SetBody(Control body)
    {
        Grid.SetRow(body, 1);
        _root.Children.Add(body);
    }

    protected void SetFooter(Control footer)
    {
        var border = new Border
        {
            Background = Ui.Panel,
            BorderBrush = Ui.Border,
            BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(16, 10, 16, 10),
            Child = footer,
        };
        Grid.SetRow(border, 2);
        _root.Children.Add(border);
    }
}

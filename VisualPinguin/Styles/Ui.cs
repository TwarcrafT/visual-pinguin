using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Styling;
using APath = Avalonia.Controls.Shapes.Path;

namespace VisualPinguin.Styles;

public static class Icons
{
    public const string NewFile = "M14,2H6C4.9,2 4,2.9 4,4v16c0,1.1 0.9,2 2,2h12c1.1,0 2,-0.9 2,-2V8l-6,-6zM16,18H8v-2h8v2zM16,14H8v-2h8v2zM13,9V3.5L18.5,9H13z";
    public const string OpenFolder = "M10,4H4C2.9,4 2,4.9 2,6v12c0,1.1 0.9,2 2,2h16c1.1,0 2,-0.9 2,-2V8c0,-1.1 -0.9,-2 -2,-2h-8l-2,-2z";
    public const string Folder = "M10,4H4C2.9,4 2,4.9 2,6v12c0,1.1 0.9,2 2,2h16c1.1,0 2,-0.9 2,-2V8c0,-1.1 -0.9,-2 -2,-2h-8l-2,-2z";
    public const string Save = "M17,3H5C3.89,3 3,3.9 3,5v14c0,1.1 0.89,2 2,2h14c1.1,0 2,-0.9 2,-2V7l-4,-4zM12,19c-1.66,0 -3,-1.34 -3,-3s1.34,-3 3,-3 3,1.34 3,3 -1.34,3 -3,3zM15,9H5V5h10v4z";
    public const string SaveAll = "M17,3H5C3.89,3 3,3.9 3,5v14c0,1.1 0.89,2 2,2h14c1.1,0 2,-0.9 2,-2V7l-4,-4zM19,19H5V5h11.17L19,7.83V19zM12,12c-1.66,0 -3,1.34 -3,3s1.34,3 3,3 3,-1.34 3,-3 -1.34,-3 -3,-3zM6,6h9v4H6z";
    public const string Undo = "M12.5,8c-2.65,0 -5.05,0.99 -6.9,2.6L2,7v9h9l-3.62,-3.62c1.39,-1.16 3.16,-1.88 5.12,-1.88 3.54,0 6.55,2.31 7.6,5.5l2.37,-0.78C21.08,11.03 17.15,8 12.5,8z";
    public const string Redo = "M18.4,10.6C16.55,8.99 14.15,8 11.5,8c-4.65,0 -8.58,3.03 -9.96,7.22L3.9,16c1.05,-3.19 4.05,-5.5 7.6,-5.5 1.95,0 3.73,0.72 5.12,1.88L13,16h9V7l-3.6,3.6z";
    public const string Play = "M8,5v14l11,-7z";
    public const string Pause = "M6,19h4V5H6v14zM14,5v14h4V5h-4z";
    public const string Stop = "M6,6h12v12H6z";
    public const string Restart = "M17.65,6.35C16.2,4.9 14.21,4 12,4c-4.42,0 -7.99,3.58 -8,8s3.58,8 8,8c3.73,0 6.84,-2.55 7.73,-6h-2.08c-0.82,2.33 -3.04,4 -5.65,4 -3.31,0 -6,-2.69 -6,-6s2.69,-6 6,-6c1.66,0 3.14,0.69 4.22,1.78L13,11h7V4l-2.35,2.35z";
    public const string StepOver = "M11,4h2v7h3l-4,4 -4,-4h3V4zM6,18h12v2H6z";
    public const string StepInto = "M11,4h2v7h3l-4,4 -4,-4h3V4zM10,18h4v3h-4z";
    public const string StepOut = "M12,4L8,8h3v6h2V8h3L12,4zM6,18h12v2H6z";
    public const string Build = "M22.7,19l-9.1,-9.1c0.9,-2.3 0.4,-5 -1.5,-6.9 -2,-2 -5,-2.4 -7.4,-1.3L9,6 6,9 1.6,4.7C0.4,7.1 0.9,10.1 2.9,12.1c1.9,1.9 4.6,2.4 6.9,1.5l9.1,9.1c0.4,0.4 1,0.4 1.4,0l2.3,-2.3c0.5,-0.4 0.5,-1.1 0.1,-1.4z";
    public const string Search = "M15.5,14h-0.79l-0.28,-0.27C15.41,12.59 16,11.11 16,9.5 16,5.91 13.09,3 9.5,3S3,5.91 3,9.5 5.91,16 9.5,16c1.61,0 3.09,-0.59 4.23,-1.57l0.27,0.28v0.79l5,4.99L20.49,19l-4.99,-5zM9.5,14C7.01,14 5,11.99 5,9.5S7.01,5 9.5,5 14,7.01 14,9.5 11.99,14 9.5,14z";
    public const string Close = "M19,6.41L17.59,5 12,10.59 6.41,5 5,6.41 10.59,12 5,17.59 6.41,19 12,13.41 17.59,19 19,17.59 13.41,12z";
    public const string ChevronRight = "M10,6L8.59,7.41 13.17,12l-4.58,4.59L10,18l6,-6z";
    public const string ChevronDown = "M7.41,8.59L12,13.17l4.59,-4.58L18,10l-6,6 -6,-6 1.41,-1.41z";
    public const string Refresh = "M17.65,6.35C16.2,4.9 14.21,4 12,4c-4.42,0 -7.99,3.58 -8,8s3.58,8 8,8c3.73,0 6.84,-2.55 7.73,-6h-2.08c-0.82,2.33 -3.04,4 -5.65,4 -3.31,0 -6,-2.69 -6,-6s2.69,-6 6,-6c1.66,0 3.14,0.69 4.22,1.78L13,11h7V4l-2.35,2.35z";
    public const string Add = "M19,13h-6v6h-2v-6H5v-2h6V5h2v6h6v2z";
    public const string Delete = "M6,19c0,1.1 0.9,2 2,2h8c1.1,0 2,-0.9 2,-2V7H6v12zM19,4h-3.5l-1,-1h-5l-1,1H5v2h14V4z";
    public const string Settings = "M19.14,12.94c0.04,-0.3 0.06,-0.61 0.06,-0.94c0,-0.32 -0.02,-0.64 -0.07,-0.94l2.03,-1.58c0.18,-0.14 0.23,-0.41 0.12,-0.61l-1.92,-3.32c-0.12,-0.22 -0.37,-0.29 -0.59,-0.22l-2.39,0.96c-0.5,-0.38 -1.03,-0.7 -1.62,-0.94L14.4,2.81c-0.04,-0.24 -0.24,-0.41 -0.48,-0.41h-3.84c-0.24,0 -0.43,0.17 -0.47,0.41L9.25,5.35C8.66,5.59 8.12,5.92 7.63,6.29L5.24,5.33c-0.22,-0.08 -0.47,0 -0.59,0.22L2.74,8.87C2.62,9.08 2.66,9.34 2.86,9.48l2.03,1.58C4.84,11.36 4.8,11.69 4.8,12s0.02,0.64 0.07,0.94l-2.03,1.58c-0.18,0.14 -0.23,0.41 -0.12,0.61l1.92,3.32c0.12,0.22 0.37,0.29 0.59,0.22l2.39,-0.96c0.5,0.38 1.03,0.7 1.62,0.94l0.36,2.54c0.05,0.24 0.24,0.41 0.48,0.41h3.84c0.24,0 0.44,-0.17 0.47,-0.41l0.36,-2.54c0.59,-0.24 1.13,-0.56 1.62,-0.94l2.39,0.96c0.22,0.08 0.47,0 0.59,-0.22l1.92,-3.32c0.12,-0.22 0.07,-0.47 -0.12,-0.61L19.14,12.94zM12,15.6c-1.98,0 -3.6,-1.62 -3.6,-3.6s1.62,-3.6 3.6,-3.6s3.6,1.62 3.6,3.6S13.98,15.6 12,15.6z";
    public const string Info = "M11,7h2v2h-2zM11,11h2v6h-2zM12,2C6.48,2 2,6.48 2,12s4.48,10 10,10 10,-4.48 10,-10S17.52,2 12,2zM12,20c-4.41,0 -8,-3.59 -8,-8s3.59,-8 8,-8 8,3.59 8,8 -3.59,8 -8,8z";
    public const string Warning = "M1,21h22L12,2 1,21zM13,18h-2v-2h2v2zM13,14h-2v-4h2v4z";
    public const string Error = "M12,2C6.48,2 2,6.48 2,12s4.48,10 10,10 10,-4.48 10,-10S17.52,2 12,2zM13,17h-2v-2h2v2zM13,13h-2V7h2v6z";
    public const string Eye = "M12,4.5C7,4.5 2.73,7.61 1,12c1.73,4.39 6,7.5 11,7.5s9.27,-3.11 11,-7.5c-1.73,-4.39 -6,-7.5 -11,-7.5zM12,17c-2.76,0 -5,-2.24 -5,-5s2.24,-5 5,-5 5,2.24 5,5 -2.24,5 -5,5zM12,9c-1.66,0 -3,1.34 -3,3s1.34,3 3,3 3,-1.34 3,-3 -1.34,-3 -3,-3z";
    public const string EyeOff = "M12,7c2.76,0 5,2.24 5,5 0,0.65 -0.13,1.26 -0.36,1.83l2.92,2.92c1.51,-1.26 2.7,-2.89 3.43,-4.75 -1.73,-4.39 -6,-7.5 -11,-7.5 -1.4,0 -2.74,0.25 -3.98,0.7l2.16,2.16C10.74,7.13 11.35,7 12,7zM2,4.27l2.28,2.28 0.46,0.46C3.08,8.3 1.78,10.02 1,12c1.73,4.39 6,7.5 11,7.5 1.55,0 3.03,-0.3 4.38,-0.84l0.42,0.42L19.73,22 21,20.73 3.27,3 2,4.27zM7.53,9.8l1.55,1.55c-0.05,0.21 -0.08,0.43 -0.08,0.65 0,1.66 1.34,3 3,3 0.22,0 0.44,-0.03 0.65,-0.08l1.55,1.55c-0.67,0.33 -1.41,0.53 -2.2,0.53 -2.76,0 -5,-2.24 -5,-5 0,-0.79 0.2,-1.53 0.53,-2.2z";
    public const string Home = "M10,20v-6h4v6h5v-8h3L12,3 2,12h3v8z";
    public const string Sparkle = "M19,9l1.25,-2.75L23,5l-2.75,-1.25L19,1l-1.25,2.75L15,5l2.75,1.25L19,9zM11.5,9.5L9,4 6.5,9.5 1,12l5.5,2.5L9,20l2.5,-5.5L17,12l-5.5,-2.5zM19,15l-1.25,2.75L15,19l2.75,1.25L19,23l1.25,-2.75L23,19l-2.75,-1.25L19,15z";
    public const string Terminal = "M20,4H4C2.89,4 2,4.9 2,6v12c0,1.1 0.89,2 2,2h16c1.1,0 2,-0.9 2,-2V6c0,-1.1 -0.89,-2 -2,-2zM20,18H4V8h16v10zM8,11h4v2H8zM12.5,15.5l3,-3 -3,-3 -1.4,1.4 1.6,1.6 -1.6,1.6z";
    public const string Link = "M3.9,12c0,-1.71 1.39,-3.1 3.1,-3.1h4V7H7c-2.76,0 -5,2.24 -5,5s2.24,5 5,5h4v-1.9H7c-1.71,0 -3.1,-1.39 -3.1,-3.1zM8,13h8v-2H8v2zM17,7h-4v1.9h4c1.71,0 3.1,1.39 3.1,3.1s-1.39,3.1 -3.1,3.1h-4V17h4c2.76,0 5,-2.24 5,-5s-2.24,-5 -5,-5z";
    public const string ArrowLeft = "M20,11H7.83l5.59,-5.59L12,4l-8,8 8,8 1.41,-1.41L7.83,13H20v-2z";
    public const string ArrowRight = "M12,4l-1.41,1.41L16.17,11H4v2h12.17l-5.58,5.59L12,20l8,-8z";
    public const string Minimize = "M4,11h16v2H4z";
    public const string Maximize = "M4,4v16h16V4H4zM18,18H6V6h12v12z";
    public const string Restore = "M7,5v12h12V5H7zM17,15H9V7h8v8zM5,9v10h10v-2H7V9H5z";
    public const string GitBranch = "M5.2,7h1.6v10H5.2zM6,8h6v1.6H6zM11.2,8h1.6v4h-1.6zM11.2,10.4h6.8V12h-6.8zM4,4.4a2.2,2.2 0 1,0 4.4,0a2.2,2.2 0 1,0 -4.4,0zM4,17.8a2.2,2.2 0 1,0 4.4,0a2.2,2.2 0 1,0 -4.4,0zM16,5.8a2.2,2.2 0 1,0 4.4,0a2.2,2.2 0 1,0 -4.4,0z";
    public const string Commit = "M12,2C6.48,2 2,6.48 2,12s4.48,10 10,10 10,-4.48 10,-10S17.52,2 12,2zM12,15.2c-1.77,0 -3.2,-1.43 -3.2,-3.2s1.43,-3.2 3.2,-3.2 3.2,1.43 3.2,3.2 -1.43,3.2 -3.2,3.2z";
    public const string Extension = "M20.5,11H19V7c0,-1.1 -0.9,-2 -2,-2h-4V3.5C13,2.12 11.88,1 10.5,1S8,2.12 8,3.5V5H4C2.9,5 2.01,5.9 2.01,7v3.8H3.5C4.99,10.8 6.2,12.01 6.2,13.5S4.99,16.2 3.5,16.2H2V20c0,1.1 0.9,2 2,2h3.8v-1.5c0,-1.49 1.21,-2.7 2.7,-2.7s2.7,1.21 2.7,2.7V22H18c1.1,0 2,-0.9 2,-2v-4h1.5c1.38,0 2.5,-1.12 2.5,-2.5S21.88,11 20.5,11z";
    public const string FolderOpen = "M20,6h-8l-2,-2H4C2.9,4 2.01,4.9 2.01,6L2,18c0,1.1 0.9,2 2,2h16c1.1,0 2,-0.9 2,-2V8c0,-1.1 -0.9,-2 -2,-2zM20,18H4V8h16v10z";
}

public static class Ui
{
    private static readonly Dictionary<string, IBrush> BrushCache = new(StringComparer.OrdinalIgnoreCase);

    public static readonly FontFamily UiFont = new("Inter, Segoe UI, Fira Sans, DejaVu Sans, sans-serif");
    public static readonly FontFamily MonoFont = new("JetBrains Mono, Cascadia Code, DejaVu Sans Mono, monospace");

    public static IBrush Bg => Brush("#1E1E1E");
    public static IBrush Panel => Brush("#252526");
    public static IBrush PanelAlt => Brush("#2D2D30");
    public static IBrush TitleBar => Brush("#2D2D30");
    public static IBrush Toolbar => Brush("#2D2D30");
    public static IBrush Border => Brush("#3F3F46");
    public static IBrush BorderLight => Brush("#45454B");
    public static IBrush Hover => Brush("#3E3E42");
    public static IBrush Selected => Brush("#094771");
    public static IBrush SelectedInactive => Brush("#37373D");
    public static IBrush Accent => Brush("#007ACC");
    public static IBrush AccentHover => Brush("#1C97EA");
    public static IBrush Text => Brush("#F1F1F1");
    public static IBrush TextDim => Brush("#C8C8C8");
    public static IBrush TextMuted => Brush("#8F8F8F");
    public static IBrush TextDisabled => Brush("#656565");
    public static IBrush Error => Brush("#F14C4C");
    public static IBrush Warning => Brush("#E2C08D");
    public static IBrush Success => Brush("#4EC9B0");
    public static IBrush Green => Brush("#3FB950");
    public static IBrush Yellow => Brush("#E8C547");

    public static IBrush Brush(string hex)
    {
        if (string.IsNullOrWhiteSpace(hex)) hex = "#C8C8C8";
        lock (BrushCache)
        {
            if (BrushCache.TryGetValue(hex, out var b)) return b;
            try
            {
                b = new SolidColorBrush(Color.Parse(hex));
            }
            catch
            {
                b = new SolidColorBrush(Color.Parse("#C8C8C8"));
            }
            BrushCache[hex] = b;
            return b;
        }
    }

    public static Bitmap? LoadBitmap(string assetUri = "avares://VisualPinguin/Assets/visual-pinguin.png")
    {
        try
        {
            using var stream = AssetLoader.Open(new Uri(assetUri));
            return new Bitmap(stream);
        }
        catch
        {
            return null;
        }
    }

    public static WindowIcon? AppWindowIcon()
    {
        try
        {
            return new WindowIcon(AssetLoader.Open(new Uri("avares://VisualPinguin/Assets/visual-pinguin.png")));
        }
        catch
        {
            return null;
        }
    }

    public static APath Icon(string data, double size = 16, string color = "#F1F1F1")
    {
        var path = new APath
        {
            Data = Geometry.Parse(data),
            Width = size,
            Height = size,
            Stretch = Stretch.Uniform,
            Fill = Brush(color),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false,
        };
        return path;
    }

    public static TextBlock TextBlock(string text, double size = 12, string color = "#F1F1F1", FontWeight? weight = null, bool wrap = false)
    {
        return new TextBlock
        {
            Text = text,
            FontSize = size,
            Foreground = Brush(color),
            FontWeight = weight ?? FontWeight.Normal,
            VerticalAlignment = VerticalAlignment.Center,
            TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap,
            TextTrimming = wrap ? TextTrimming.None : TextTrimming.CharacterEllipsis,
        };
    }

    public static Button ToolButton(string iconData, string tooltip, Action onClick, string color = "#F1F1F1", double iconSize = 16, string? extraClass = null)
    {
        var button = new Button
        {
            Content = Icon(iconData, iconSize, color),
            Padding = new Thickness(6),
            Width = 30,
            Height = 28,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            CornerRadius = new CornerRadius(2),
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
        };
        button.Classes.Add("tool");
        if (!string.IsNullOrEmpty(extraClass)) button.Classes.Add(extraClass);
        ToolTip.SetTip(button, tooltip);
        button.Click += (_, _) => onClick();
        return button;
    }

    public static Button LabeledToolButton(string iconData, string label, string tooltip, Action onClick, string color = "#F1F1F1", string? extraClass = null)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5 };
        panel.Children.Add(Icon(iconData, 15, color));
        panel.Children.Add(TextBlock(label, 12, "#F1F1F1"));
        var button = new Button
        {
            Content = panel,
            Padding = new Thickness(8, 4),
            Height = 28,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            CornerRadius = new CornerRadius(2),
            VerticalAlignment = VerticalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
        };
        button.Classes.Add("tool");
        if (!string.IsNullOrEmpty(extraClass)) button.Classes.Add(extraClass);
        ToolTip.SetTip(button, tooltip);
        button.Click += (_, _) => onClick();
        return button;
    }

    public static Button TextButton(string text, string? iconData, Action onClick, string cls = "dialog", string? tip = null, double minWidth = 0)
    {
        object content;
        if (iconData != null)
        {
            var panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
            panel.Children.Add(Icon(iconData, 14, cls == "dialog-primary" ? "#FFFFFF" : "#F1F1F1"));
            panel.Children.Add(new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center, FontSize = 12 });
            content = panel;
        }
        else
        {
            content = text;
        }
        var button = new Button
        {
            Content = content,
            Padding = new Thickness(13, 5),
            MinHeight = 28,
            MinWidth = minWidth,
            FontSize = 12,
            CornerRadius = new CornerRadius(2),
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
        };
        button.Classes.Add(cls);
        if (tip != null) ToolTip.SetTip(button, tip);
        button.Click += (_, _) => onClick();
        return button;
    }

    public static Border VerticalSeparator(double height = 20) => new()
    {
        Width = 1,
        Height = height,
        Background = BorderLight,
        Margin = new Thickness(5, 0),
        VerticalAlignment = VerticalAlignment.Center,
        Opacity = 0.8,
    };

    public static Border HorizontalSeparator() => new()
    {
        Height = 1,
        Background = Border,
        HorizontalAlignment = HorizontalAlignment.Stretch,
    };

    public static TextBox SearchBox(string watermark, double height = 26)
    {
        var tb = new TextBox
        {
            Watermark = watermark,
            Height = height,
            MinHeight = height,
            FontSize = 12,
            Padding = new Thickness(26, 3, 6, 3),
            VerticalContentAlignment = VerticalAlignment.Center,
            CornerRadius = new CornerRadius(2),
            Background = Brush("#1E1E1E"),
            BorderBrush = Brush("#3F3F46"),
            BorderThickness = new Thickness(1),
        };
        tb.Classes.Add("vs");
        return tb;
    }

    public static void AddClass(this Control control, string cls)
    {
        control.Classes.Add(cls);
    }
}

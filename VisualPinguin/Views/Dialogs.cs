using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using VisualPinguin.Styles;

namespace VisualPinguin.Views;

public static class Dialogs
{
    public static readonly FilePickerFileType CSharpFiles = new("C# files") { Patterns = new[] { "*.cs" } };
    public static readonly FilePickerFileType ProjectFiles = new("Solutions and projects") { Patterns = new[] { "*.sln", "*.csproj" } };
    public static readonly FilePickerFileType AssemblyFiles = new("Assembly libraries") { Patterns = new[] { "*.dll" } };
    public static readonly FilePickerFileType AllFiles = new("All files") { Patterns = new[] { "*" } };

    public static string? TryLocalPath(this IStorageItem? item) => item switch
    {
        IStorageFolder folder => folder.TryGetLocalPath(),
        IStorageFile file => file.TryGetLocalPath(),
        _ => null,
    };

    private static async Task<IStorageFolder?> StartFolder(Window owner, string? startPath)
    {
        if (string.IsNullOrWhiteSpace(startPath)) return null;
        try
        {
            var path = Directory.Exists(startPath) ? startPath : Path.GetDirectoryName(startPath);
            if (string.IsNullOrEmpty(path) || !Directory.Exists(path)) return null;
            return await owner.StorageProvider.TryGetFolderFromPathAsync(path);
        }
        catch
        {
            return null;
        }
    }

    public static async Task<string?> PickFolderAsync(Window owner, string title, string? startPath = null)
    {
        try
        {
            var result = await owner.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
            {
                Title = title,
                AllowMultiple = false,
                SuggestedStartLocation = await StartFolder(owner, startPath),
            });
            return result.Count > 0 ? result[0].TryLocalPath() : null;
        }
        catch (Exception ex)
        {
            await MessageAsync(owner, "Folder picker", "Failed to open the folder picker:\n" + ex.Message);
            return null;
        }
    }

    public static async Task<string?> PickOpenFileAsync(Window owner, string title, FilePickerFileType[] filters, string? startPath = null)
    {
        try
        {
            var result = await owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = title,
                AllowMultiple = false,
                FileTypeFilter = filters,
                SuggestedStartLocation = await StartFolder(owner, startPath),
            });
            return result.Count > 0 ? result[0].TryLocalPath() : null;
        }
        catch (Exception ex)
        {
            await MessageAsync(owner, "Open file", "Failed to open the file picker:\n" + ex.Message);
            return null;
        }
    }

    public static async Task<List<string>> PickOpenFilesAsync(Window owner, string title, FilePickerFileType[] filters, string? startPath = null, bool allowMultiple = true)
    {
        var list = new List<string>();
        try
        {
            var result = await owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = title,
                AllowMultiple = allowMultiple,
                FileTypeFilter = filters,
                SuggestedStartLocation = await StartFolder(owner, startPath),
            });
            foreach (var item in result)
            {
                var path = item.TryGetLocalPath();
                if (!string.IsNullOrEmpty(path)) list.Add(path);
            }
        }
        catch (Exception ex)
        {
            await MessageAsync(owner, "Open files", "Failed to open the file picker:\n" + ex.Message);
        }
        return list;
    }

    public static async Task<string?> PickSaveFileAsync(Window owner, string title, string suggestedName, FilePickerFileType[] filters, string? startPath = null, string? defaultExtension = null)
    {
        try
        {
            var file = await owner.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = title,
                SuggestedFileName = suggestedName,
                DefaultExtension = defaultExtension,
                FileTypeChoices = filters,
                SuggestedStartLocation = await StartFolder(owner, startPath),
                ShowOverwritePrompt = true,
            });
            return file?.TryGetLocalPath();
        }
        catch (Exception ex)
        {
            await MessageAsync(owner, "Save file", "Failed to open the save file dialog:\n" + ex.Message);
            return null;
        }
    }

    public static async Task MessageAsync(Window owner, string title, string message, string button = "OK")
    {
        var dialog = new MessageDialog(title, message, button, confirm: false);
        await dialog.ShowDialog<bool?>(owner);
    }

    public static async Task<bool> ConfirmAsync(Window owner, string title, string message, string yes = "Yes", string no = "No", bool danger = false)
    {
        var dialog = new MessageDialog(title, message, yes, confirm: true, noText: no, danger: danger);
        var result = await dialog.ShowDialog<bool?>(owner);
        return result == true;
    }

    public static async Task<string?> PromptAsync(Window owner, string title, string label, string initial = "", string watermark = "", string okText = "OK")
    {
        var dialog = new PromptDialog(title, label, initial, watermark, okText);
        return await dialog.ShowDialog<string?>(owner);
    }

    private sealed class MessageDialog : DialogWindow
    {
        private readonly bool _confirm;
        private readonly string _button;
        private readonly string _noText;
        private readonly bool _danger;

        public MessageDialog(string title, string message, string button, bool confirm, string noText = "No", bool danger = false)
            : base(title, 500, 250)
        {
            _confirm = confirm;
            _button = button;
            _noText = noText;
            _danger = danger;

            var body = new Grid
            {
                Margin = new Thickness(22, 20, 22, 18),
                ColumnDefinitions = new ColumnDefinitions("Auto,*"),
            };
            var icon = new Border
            {
                Width = 36,
                Height = 36,
                CornerRadius = new CornerRadius(18),
                Background = Ui.Brush("#007ACC"),
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, 0, 16, 0),
                Child = new TextBlock
                {
                    Text = "i",
                    FontSize = 20,
                    FontWeight = FontWeight.Bold,
                    Foreground = Brushes.White,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                },
            };
            body.Children.Add(icon);
            var text = new TextBlock
            {
                Text = message,
                FontSize = 13,
                Foreground = Ui.Text,
                TextWrapping = TextWrapping.Wrap,
                LineHeight = 20,
                VerticalAlignment = VerticalAlignment.Top,
            };
            Grid.SetColumn(text, 1);
            body.Children.Add(text);
            SetBody(body);

            var buttons = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Spacing = 8,
            };
            if (_confirm)
            {
                var no = Ui.TextButton(string.IsNullOrEmpty(_noText) ? "No" : _noText, null, () => Close(null));
                buttons.Children.Add(no);
            }
            var ok = Ui.TextButton(button, null, () => Close(true), _confirm || _danger ? "dialog-primary" : "dialog-primary", minWidth: 78);
            buttons.Children.Add(ok);
            SetFooter(buttons);
            Opened += (_, _) => ok.Focus();
        }

        protected override void OnEscapePressed()
        {
            if (_confirm) Close(null); else Close(true);
        }
    }

    private sealed class PromptDialog : DialogWindow
    {
        private readonly TextBox _input;
        private readonly Func<string, string?>? _validator;

        public PromptDialog(string title, string label, string initial, string watermark, string okText, Func<string, string?>? validator = null)
            : base(title, 480, 226, resizable: false)
        {
            _validator = validator;
            var body = new StackPanel { Margin = new Thickness(20, 18, 20, 14), Spacing = 8 };
            body.Children.Add(new TextBlock { Text = label, Foreground = Ui.Text, FontSize = 12.5, TextWrapping = TextWrapping.Wrap });
            _input = new TextBox { Text = initial, Watermark = watermark, Height = 30, FontSize = 13 };
            _input.Classes.Add("vs");
            body.Children.Add(_input);
            var hint = new TextBlock { Text = "Enter = OK  ·  Esc = Anuluj", Foreground = Ui.TextMuted, FontSize = 11 };
            body.Children.Add(hint);
            var error = new TextBlock { Foreground = Ui.Error, FontSize = 11.5, IsVisible = false, TextWrapping = TextWrapping.Wrap };
            _error = error;
            body.Children.Add(error);
            SetBody(body);

            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8 };
            buttons.Children.Add(Ui.TextButton("Cancel", null, () => Close(null), minWidth: 78));
            var ok = Ui.TextButton(okText, null, Accept, "dialog-primary", minWidth: 78);
            buttons.Children.Add(ok);
            SetFooter(buttons);

            _input.KeyDown += (_, e) =>
            {
                if (e.Key == Key.Enter) { Accept(); e.Handled = true; }
            };
            Opened += (_, _) =>
            {
                _input.Focus();
                _input.SelectAll();
            };
        }

        private readonly TextBlock _error;

        private void Accept()
        {
            var value = _input.Text?.Trim() ?? string.Empty;
            if (_validator != null)
            {
                var err = _validator(value);
                if (err != null)
                {
                    _error.Text = err;
                    _error.IsVisible = true;
                    return;
                }
            }
            Close(value);
        }
    }
}

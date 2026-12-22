using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace HexScope;

/// <summary>Small question dialogs (Avalonia has no built-in message box).</summary>
public static class Dialogs
{
    /// <summary>
    /// Shows a message with buttons. The first button is the main action.
    /// Returns the index of the button clicked, or -1 if the dialog was closed.
    /// </summary>
    public static async Task<int> AskAsync(Window owner, string title, string message, params string[] buttons)
    {
        int result = -1;
        var dialog = new Window
        {
            Title = title,
            Width = 440,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
        };

        var buttonRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Avalonia.Thickness(0, 18, 0, 0),
        };
        for (int i = 0; i < buttons.Length; i++)
        {
            int index = i;
            var button = new Button { Content = buttons[i], MinWidth = 90, HorizontalContentAlignment = HorizontalAlignment.Center };
            if (i == 0) button.Classes.Add("accent");
            button.Click += (_, _) =>
            {
                result = index;
                dialog.Close();
            };
            buttonRow.Children.Add(button);
        }

        dialog.Content = new StackPanel
        {
            Margin = new Avalonia.Thickness(22, 20),
            Children =
            {
                new TextBlock { Text = title, FontSize = 16, FontWeight = FontWeight.SemiBold, Margin = new Avalonia.Thickness(0, 0, 0, 10) },
                new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, LineHeight = 20 },
                buttonRow,
            },
        };

        await dialog.ShowDialog(owner);
        return result;
    }
}

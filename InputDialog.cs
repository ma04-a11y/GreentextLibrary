using System.Windows;
using System.Windows.Controls;

namespace GreentextLibrary;

/// <summary>A one-line text prompt, styled with the current theme.</summary>
public static class InputDialog
{
    public static string? Ask(Window owner, string title, string prompt, string initial)
    {
        var window = new Window
        {
            Title = title,
            Owner = owner,
            Width = 440,
            SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false,
            FontFamily = owner.FontFamily,
            FontSize = 13,
        };
        window.SetResourceReference(Window.BackgroundProperty, "PageBg");

        var label = new TextBlock { Text = prompt };
        label.SetResourceReference(TextBlock.ForegroundProperty, "TextFg");
        var box = new TextBox { Text = initial, Margin = new Thickness(0, 6, 0, 14) };
        var ok = new Button { Content = "OK", IsDefault = true, MinWidth = 86 };
        var cancel = new Button { Content = "Cancel", IsCancel = true, MinWidth = 86, Margin = new Thickness(0) };
        ok.Click += (_, _) => window.DialogResult = true;

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);

        var root = new StackPanel { Margin = new Thickness(16) };
        root.Children.Add(label);
        root.Children.Add(box);
        root.Children.Add(buttons);
        window.Content = root;

        window.SourceInitialized += (_, _) => Themes.ApplyTitleBar(window);
        window.Loaded += (_, _) => { box.Focus(); box.SelectAll(); };

        return window.ShowDialog() == true ? box.Text : null;
    }
}

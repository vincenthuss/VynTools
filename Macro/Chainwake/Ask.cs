using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace Chainwake;

/// Small question or message window in Chainwake's own style, used instead of Windows message boxes.
static class Ask
{
    /// True when the first button was clicked. Without a cancel text there is only one button.
    public static bool Show(Window? owner, string title, string? detail, string ok, string? cancel = null)
    {
        Brush Res(string key) => (Brush)Application.Current.FindResource(key);
        var yes = new Button { Content = ok, IsDefault = true, IsCancel = cancel == null, FocusVisualStyle = null };
        var buttons = new UniformGrid { Columns = cancel == null ? 1 : 2, Margin = new Thickness(0, 18, 0, 0), Children = { yes } };
        if (cancel != null)
        {
            yes.Margin = new Thickness(0, 0, 5, 0);
            buttons.Children.Add(new Button { Content = cancel, IsCancel = true, FocusVisualStyle = null, Margin = new Thickness(5, 0, 0, 0) });
        }
        var text = new StackPanel { Margin = new Thickness(20, 18, 20, 20) };
        text.Children.Add(new TextBlock { Text = title, FontSize = 16, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
        if (detail != null)
            text.Children.Add(new TextBlock { Text = detail, Foreground = Res("Soft"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) });
        text.Children.Add(buttons);
        var w = new Window
        {
            Title = "Chainwake", Owner = owner, Width = 340, SizeToContent = SizeToContent.Height,
            WindowStartupLocation = owner == null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner,
            WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = owner == null, UseLayoutRounding = true,
            Background = Res("Panel"), Foreground = Res("Ink"), FontFamily = new FontFamily("Segoe UI"), FontSize = 14,
            BorderBrush = Res("LogoDisc"), BorderThickness = new Thickness(1), Content = text
        };
        yes.Click += (_, _) => w.DialogResult = true;
        return w.ShowDialog() == true;
    }
}
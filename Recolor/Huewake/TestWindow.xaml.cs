using System.Windows;

namespace Huewake;

/// Full-screen sample picture with the sliders next to it.
public partial class TestWindow : Window
{
    readonly MainWindow main;
    public bool Keep { get; private set; }

    public TestWindow(MainWindow main, System.Windows.Media.ImageSource image, bool own)
    {
        this.main = main;
        InitializeComponent();
        Scene.Source = image;
        if (own)
        {
            Scene.Stretch = System.Windows.Media.Stretch.Uniform;
            Hud.Visibility = Visibility.Collapsed;
            Hint.Text = "Move the sliders to see what they do to your image.";
        }
        main.BuildSliders(Sliders, 1);
        PlacePanel();
    }

    void Compare_Click(object o, RoutedEventArgs e) => SetCompare(!main.ShowNormal);
    void SetCompare(bool normal)
    {
        main.ShowNormal = normal;
        Compare.Content = normal ? "Show my sliders" : "Show normal colors";
        main.ApplyNow();
    }
    /// Moving a slider while looking at normal colors would seem to do nothing.
    public void SliderMoved() { if (main.ShowNormal) SetCompare(false); }

    /// The picture always fills the whole screen; the sliders lie on top and can be put away.
    void Panel_Click(object o, RoutedEventArgs e)
    {
        bool hide = Panel.Visibility == Visibility.Visible;
        Panel.Visibility = hide ? Visibility.Collapsed : Visibility.Visible;
        ShowPanel.Visibility = hide ? Visibility.Visible : Visibility.Collapsed;
    }

    void Swap_Click(object o, RoutedEventArgs e) { main.PanelLeft = !main.PanelLeft; PlacePanel(); }

    void PlacePanel()
    {
        bool left = main.PanelLeft;
        Panel.HorizontalAlignment = ShowPanel.HorizontalAlignment = left ? HorizontalAlignment.Left : HorizontalAlignment.Right;
        // The health and energy bars move out of the way.
        Hud.HorizontalAlignment = left ? HorizontalAlignment.Right : HorizontalAlignment.Left;
        SwapSide.Content = left ? "Move to right side" : "Move to left side";
    }

    void Reset_Click(object o, RoutedEventArgs e) => main.ResetSliders();
    void Keep_Click(object o, RoutedEventArgs e) { Keep = true; Close(); }
    void Cancel_Click(object o, RoutedEventArgs e) => Close();
}

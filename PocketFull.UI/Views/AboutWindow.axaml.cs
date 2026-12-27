using Avalonia.Controls;
using Avalonia.Interactivity;

namespace PocketFull.UI.Views;

public partial class AboutWindow : Window
{
    public AboutWindow()
    {
        InitializeComponent();
        // The package scripts stamp the version into the assembly.
        VersionText.Text = "Sürüm " + typeof(AboutWindow).Assembly.GetName().Version!.ToString(3);
    }

    private void OnCloseClick(object? sender, RoutedEventArgs e) => Close();
}

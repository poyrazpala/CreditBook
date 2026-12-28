using Avalonia.Controls;
using Avalonia.Input;

namespace PocketFull.UI.Views;

public partial class CustomerWindow : Window
{
    public CustomerWindow() => InitializeComponent();

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (!e.Handled && e.Key == Key.Escape) Close();
    }
}

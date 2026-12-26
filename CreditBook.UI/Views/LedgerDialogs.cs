using System;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace CreditBook.UI.Views;

internal static class LedgerDialogs
{
    public static async Task<(string Reason, DateTime? Due)?> ReasonAsync(Window owner, string title, DateTime? due = null)
    {
        var dialog = NewWindow(title);
        var panel = new StackPanel { Spacing = 13, Margin = new Thickness(22) };
        panel.Children.Add(new TextBlock { Text = title, FontSize = 17, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap });
        panel.Children.Add(Caption("İşlem gerekçesi kayıt geçmişinde saklanır."));
        DatePicker? picker = null;
        if (due.HasValue)
        {
            var field = new StackPanel { Spacing = 4 };
            field.Children.Add(new TextBlock { Text = "Yeni vade", FontSize = 12, Classes = { "caption" } });
            picker = new DatePicker { SelectedDate = new DateTimeOffset(due.Value) };
            field.Children.Add(picker);
            panel.Children.Add(field);
        }
        var reason = new TextBox
        {
            PlaceholderText = "İşlem gerekçesi (zorunlu)", AcceptsReturn = true, MinHeight = 84,
            TextWrapping = TextWrapping.Wrap
        };
        var error = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 12 };
        error.Classes.Add("error");
        panel.Children.Add(reason);
        panel.Children.Add(error);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        var cancel = new Button { Content = "Vazgeç" };
        cancel.Click += (_, _) => dialog.Close();
        var save = new Button { Content = "Kaydet" };
        save.Classes.Add("primary");
        save.Click += (_, _) =>
        {
            if (string.IsNullOrWhiteSpace(reason.Text)) { error.Text = "Gerekçe yazın."; return; }
            if (picker is not null && picker.SelectedDate is null) { error.Text = "Vade seçin."; return; }
            dialog.Close(((string, DateTime?)?)(reason.Text.Trim(), picker?.SelectedDate?.Date));
        };
        buttons.Children.Add(cancel);
        buttons.Children.Add(save);
        panel.Children.Add(buttons);
        dialog.Content = Card(panel);
        return await dialog.ShowDialog<(string, DateTime?)?>(owner);
    }

    public static async Task<bool> ConfirmAsync(Window owner, string title, string message, string? confirm = null)
    {
        var dialog = NewWindow(title);
        var panel = new StackPanel { Spacing = 16, Margin = new Thickness(22) };
        panel.Children.Add(new TextBlock { Text = title, FontSize = 17, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap });
        panel.Children.Add(new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, FontSize = 12 });
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        // Cancelling is the safe answer: it has the focus, and Esc chooses it too.
        var cancel = new Button { Content = "Vazgeç", IsCancel = true };
        cancel.Click += (_, _) => dialog.Close(false);
        dialog.Opened += (_, _) => cancel.Focus();
        var ok = new Button { Content = confirm ?? "Onayla" };
        ok.Classes.Add("primary");
        ok.Click += (_, _) => dialog.Close(true);
        buttons.Children.Add(cancel);
        buttons.Children.Add(ok);
        panel.Children.Add(buttons);
        dialog.Content = Card(panel);
        return await dialog.ShowDialog<bool>(owner);
    }

    private static Border Card(Control content)
    {
        var card = new Border
        {
            CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1),
            Padding = new Thickness(2), Child = content
        };
        card.Bind(Border.BackgroundProperty, new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("SurfaceBrush"));
        card.Bind(Border.BorderBrushProperty, new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("LineBrush"));
        return card;
    }

    private static TextBlock Caption(string text)
    {
        var caption = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, FontSize = 12 };
        caption.Classes.Add("caption");
        return caption;
    }

    private static Window NewWindow(string title) => new()
    {
        Title = title, Width = 460, SizeToContent = SizeToContent.Height, CanResize = false,
        WindowStartupLocation = WindowStartupLocation.CenterOwner
    };
}

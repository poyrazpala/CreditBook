using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CreditBook.Phone;
using CreditBook.UI.ViewModels;
using QRCoder;

namespace CreditBook.UI.Views;

public sealed class PhoneWindow : Window
{
    private readonly MainWindowViewModel _vm;
    private readonly PhoneServer _server;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly StackPanel _panel = new() { Spacing = 12, Margin = new Thickness(24) };
    private readonly TextBlock _error = Paragraph("");
    private readonly TextBlock _status = Paragraph("");
    private readonly Button _toggle = new();
    private readonly ComboBox _addresses = new() { HorizontalAlignment = HorizontalAlignment.Stretch, PlaceholderText = "Ağ adresi bulunamadı" };
    private readonly TextBox _url = new() { IsReadOnly = true };
    private readonly Image _qr = new() { Width = 220, Height = 220 };
    private readonly Border _qrFrame;
    private readonly TextBlock _code = new() { FontSize = 28, FontWeight = FontWeight.SemiBold, HorizontalAlignment = HorizontalAlignment.Center };
    private readonly TextBlock _remaining = Paragraph("");
    private readonly CheckBox _canWrite = new() { Content = "Bu telefon kayıt girebilsin", IsChecked = true };
    private readonly StackPanel _devices = new() { Spacing = 8 };
    private readonly TextBlock _fingerprint = Paragraph("");
    private readonly Control _connectCard;
    private string? _qrText;
    private bool _working;

    public PhoneWindow(MainWindowViewModel vm)
    {
        _vm = vm;
        _server = vm.GetPhoneServer();
        Title = "Telefondan erişim";
        Width = 620; Height = 820; MinWidth = 480; MinHeight = 460;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        _error.Classes.Add("error");
        _error.IsVisible = false;

        _panel.Children.Add(new TextBlock { Text = "Telefondan erişim", FontSize = 22, FontWeight = FontWeight.SemiBold });
        _panel.Children.Add(Paragraph("Telefonunuz aynı ağdan bu bilgisayardaki deftere bağlanır. Kopya veya bulut yoktur. Telefonun erişebilmesi için bilgisayar açık, uyanık ve CreditBook çalışıyor olmalı."));
        _panel.Children.Add(Card("Durum", _status, _toggle));
        _panel.Children.Add(_error);

        var newCode = new Button { Content = "Yeni kod üret", HorizontalAlignment = HorizontalAlignment.Left };
        newCode.Classes.Add("soft");
        newCode.Click += (_, _) => Guard(() => { _server.CreatePairing(_canWrite.IsChecked == true); Update(); });
        _qrFrame = new Border { Child = _qr, Background = Brushes.White, Padding = new Thickness(8), CornerRadius = new CornerRadius(8), HorizontalAlignment = HorizontalAlignment.Center };
        _connectCard = Card("Telefon bağla",
            Paragraph("Telefonun kamerasıyla kodu okutun veya adresi tarayıcıya yazıp 8 haneli kodu girin. Kod 5 dakika geçerlidir ve bir kez kullanılır."),
            _canWrite, _addresses, _url, _qrFrame, _code, _remaining, newCode);
        _panel.Children.Add(_connectCard);

        _panel.Children.Add(Card("Bağlı telefonlar", _devices));
        _panel.Children.Add(Card("Sertifika uyarısı",
            Paragraph("Bağlantı şifrelidir; sertifikayı bu bilgisayar kendisi üretir. Telefon ilk açılışta \"Bu bağlantı gizli değil\" benzeri bir uyarı gösterir. Uyarıdaki sertifika ayrıntısında SHA-256 parmak izi aşağıdakiyle aynıysa devam edin."),
            _fingerprint));

        var close = new Button { Content = "Kapat", HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(24, 4, 24, 18) };
        close.Classes.Add("primary");
        close.Click += (_, _) => Close();
        var layout = new DockPanel();
        DockPanel.SetDock(close, Dock.Bottom);
        layout.Children.Add(close);
        layout.Children.Add(new ScrollViewer { Content = _panel, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled });
        Content = layout;

        _toggle.Click += async (_, _) => await ToggleAsync();
        _addresses.SelectionChanged += (_, _) => Update();
        // A code carries its permission, so changing the box replaces the code.
        _canWrite.IsCheckedChanged += (_, _) => Guard(() => { if (_server.ActivePairing is not null) _server.CreatePairing(_canWrite.IsChecked == true); Update(); });
        _timer.Tick += (_, _) => Update();
        _server.DevicesChanged += OnDevicesChanged;
        Closed += (_, _) => { _timer.Stop(); _server.DevicesChanged -= OnDevicesChanged; };
        Opened += (_, _) => Guard(() =>
        {
            if (_server.IsRunning && _server.ActivePairing is null) _server.CreatePairing(_canWrite.IsChecked == true);
            _timer.Start();
            Refresh();
        });
        Refresh();
    }

    private async Task ToggleAsync()
    {
        if (_working) return;
        _working = true; _toggle.IsEnabled = false; ShowError("");
        try
        {
            var enable = !_server.IsRunning;
            await _vm.SetPhoneEnabledAsync(enable);
            if (enable) _server.CreatePairing(_canWrite.IsChecked == true);
        }
        catch (Exception ex) { ShowError("Telefon erişimi değiştirilemedi: " + ex.Message); }
        finally { _working = false; _toggle.IsEnabled = true; Refresh(); }
    }

    private void Guard(Action action)
    {
        ShowError("");
        try { action(); }
        catch (Exception ex) { ShowError("İşlem tamamlanamadı: " + ex.Message); }
    }

    // An empty message would still take up the panel's spacing.
    private void ShowError(string message)
    {
        _error.Text = message;
        _error.IsVisible = message.Length > 0;
    }

    private void OnDevicesChanged(object? sender, EventArgs e) => Dispatcher.UIThread.Post(Refresh);

    private void Refresh()
    {
        var running = _server.IsRunning;
        _status.Text = running ? "Açık. Telefonlar bağlanabilir." : "Kapalı. Hiçbir telefon bağlanamaz.";
        _toggle.Content = running ? "Telefon erişimini kapat" : "Telefon erişimini aç";
        _toggle.Classes.Set("primary", !running);
        _toggle.Classes.Set("soft", running);
        _connectCard.IsVisible = running;

        var selected = (_addresses.SelectedItem as AddressChoice)?.Address.Ip;
        var choices = running ? _server.Addresses.Select(a => new AddressChoice(a)).ToArray() : Array.Empty<AddressChoice>();
        _addresses.ItemsSource = choices;
        _addresses.SelectedItem = choices.FirstOrDefault(c => c.Address.Ip == selected) ?? choices.FirstOrDefault();

        _devices.Children.Clear();
        var devices = _server.Devices;
        if (devices.Count == 0) _devices.Children.Add(Paragraph("Bağlı telefon yok."));
        foreach (var device in devices) _devices.Children.Add(DeviceRow(device));

        _fingerprint.Text = _server.CertificateFingerprint ?? "Erişim ilk açıldığında üretilir.";
        Update();
    }

    private void Update()
    {
        var pairing = _server.IsRunning ? _server.ActivePairing : null;
        var address = (_addresses.SelectedItem as AddressChoice)?.Address.Ip;
        var url = address is null ? null : $"https://{address}:{_server.Port}/";
        _url.Text = url ?? "";
        _url.IsVisible = url is not null;
        var text = pairing is null || url is null ? null : url + "#kod=" + pairing.Code;
        if (text != _qrText)
        {
            _qrText = text;
            (_qr.Source as Bitmap)?.Dispose();
            _qr.Source = text is null ? null : QrImage(text);
        }
        _qrFrame.IsVisible = text is not null;
        _code.Text = pairing is null ? "" : pairing.Code[..4] + " " + pairing.Code[4..];
        var left = pairing is null ? TimeSpan.Zero : pairing.ExpiresAt - _server.Now;
        _remaining.Text = pairing is null ? "Geçerli kod yok. Telefon bağlamak için yeni kod üretin."
            : $"Kalan süre: {(int)left.TotalMinutes}:{left.Seconds:00} · " + (pairing.CanWrite ? "kayıt girebilir" : "yalnız görüntüler");
    }

    private static Bitmap QrImage(string text)
    {
        using var generator = new QRCodeGenerator();
        using var data = generator.CreateQrCode(text, QRCodeGenerator.ECCLevel.M);
        using var stream = new MemoryStream(new PngByteQRCode(data).GetGraphic(8));
        return new Bitmap(stream);
    }

    private Control DeviceRow(PhoneDevice device)
    {
        var revoke = new Button { Content = "Bağlantıyı kes", VerticalAlignment = VerticalAlignment.Center };
        revoke.Classes.Add("quiet");
        revoke.Click += (_, _) => Guard(() => { _server.Revoke(device.Id); Refresh(); });
        var text = new StackPanel { Spacing = 2 };
        text.Children.Add(new TextBlock { Text = device.Name, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap });
        text.Children.Add(Paragraph($"{(device.CanWrite ? "Kayıt girebilir" : "Yalnız görüntüler")} · eklendi {device.AddedAt.ToLocalTime():dd.MM.yyyy HH:mm} · son görülme {device.LastSeenAt.ToLocalTime():dd.MM.yyyy HH:mm}"));
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 8 };
        Grid.SetColumn(revoke, 1);
        row.Children.Add(text);
        row.Children.Add(revoke);
        return row;
    }

    private static Border Card(string title, params Control[] children)
    {
        var stack = new StackPanel { Spacing = 9 };
        stack.Children.Add(new TextBlock { Text = title, FontSize = 14, FontWeight = FontWeight.SemiBold });
        foreach (var child in children) stack.Children.Add(child);
        var card = new Border
        {
            CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1),
            Padding = new Thickness(16, 14), Child = stack
        };
        card.Bind(Border.BackgroundProperty, new DynamicResourceExtension("SurfaceBrush"));
        card.Bind(Border.BorderBrushProperty, new DynamicResourceExtension("LineBrush"));
        return card;
    }

    private static TextBlock Paragraph(string text)
    {
        var paragraph = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, FontSize = 11 };
        paragraph.Classes.Add("caption");
        return paragraph;
    }

    private sealed record AddressChoice(PhoneAddress Address)
    {
        public override string ToString() => Address.Ip +
            (Address.IsTailscale ? " · Tailscale" : " · yerel ağ");
    }
}

using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Styling;
using Avalonia.Threading;
using PocketFull.Storage;
using PocketFull.UI.ViewModels;
using PocketFull.UI.Views;

/// <summary>Writes screenshots of the desktop UI with made-up data: dotnet run --project PocketFull.Tests -- --screens FOLDER</summary>
public static class Screens
{
    public static int Run(string output)
    {
        Directory.CreateDirectory(output);
        var directory = Path.Combine(Path.GetTempPath(), "pocketfull-screens-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            AppBuilder.Configure(() => new PocketFull.UI.App(Path.Combine(directory, "pocketfull.theme"))).UseSkia().WithInterFont()
                .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false }).SetupWithoutStarting();
            var app = (PocketFull.UI.App)Application.Current!;
            var ledger = new Ledger(Path.Combine(directory, "screens.db"));
            var (account, big) = Seed(ledger);
            var empty = new Ledger(Path.Combine(directory, "empty.db"));
            foreach (var (variant, theme) in new[] { (ThemeVariant.Light, "acik"), (ThemeVariant.Dark, "koyu") })
            foreach (var (width, height) in new[] { (1200d, 900d), (980d, 740d) })
            foreach (var large in new[] { false, true })
            {
                app.ChangeTextSize(large);
                app.RequestedThemeVariant = variant;
                var suffix = $"{(int)width}x{(int)height}-{theme}{(large ? "-buyuk" : "")}.png";
                void Capture(TopLevel window, string name)
                {
                    Dispatcher.UIThread.RunJobs();
                    using var frame = window.CaptureRenderedFrame() ?? throw new Exception("Screen did not render");
                    frame.Save(Path.Combine(output, $"{name}-{suffix}"));
                }
                var vm = new MainWindowViewModel(ledger);
                var window = new MainWindow { DataContext = vm, Width = width, Height = height };
                void Click(string item) => window.FindControl<MenuItem>(item)!.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                void Menu(string button, string name)
                {
                    var control = window.FindControl<Button>(button)!;
                    control.Flyout!.ShowAt(control);
                    Capture(window, name);
                    control.Flyout.Hide();
                    Dispatcher.UIThread.RunJobs();
                }
                void Dialog(string item, string name)
                {
                    Click(item);
                    Pump(() => window.OwnedWindows.Count == 1);
                    Capture(window.OwnedWindows[0], name);
                    window.OwnedWindows[0].Close();
                    Pump(() => window.OwnedWindows.Count == 0);
                }
                void Open(int id)
                {
                    var opened = vm.OpenAccountAsync(id);
                    Pump(() => opened.IsCompleted && !vm.IsBusy && vm.IsAccountShown);
                }
                window.Show();
                Pump(() => vm.IsReady && !vm.IsBusy);
                Capture(window, "01-acilis");
                Menu("SettingsButton", "06-ayarlar-menusu");
                Open(big);
                Capture(window, "11-uzun-ad-buyuk-tutar");
                Open(account);
                Capture(window, "02-hesap");
                Menu("AccountMenuButton", "05-hesap-menusu");
                vm.OpenPaymentFormCommand.Execute(null);
                vm.NewPaymentAmount = "400";
                Capture(window, "03-odeme-400");
                vm.OpenDebtFormCommand.Execute(null);
                Capture(window, "04-borc");
                vm.CancelEntryCommand.Execute(null);
                Dialog("StatementMenuItem", "07-ekstre");
                Dialog("DetailsMenuItem", "08-musteri-bilgileri");
                Dialog("RelativesMenuItem", "09-yakin-hesaplar");
                window.Close();
                Dispatcher.UIThread.RunJobs();

                vm = new MainWindowViewModel(empty);
                window = new MainWindow { DataContext = vm, Width = width, Height = height };
                window.Show();
                Pump(() => vm.IsReady && !vm.IsBusy);
                Capture(window, "10-bos-defter");
                window.Close();
                Dispatcher.UIThread.RunJobs();
            }
            Console.WriteLine($"Screens written to {output}");
            return 0;
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            Directory.Delete(directory, true);
        }
    }

    /// <summary>Made-up shop data covering the awkward cases. Returns a busy account and a very large one.</summary>
    private static (int Account, int Big) Seed(Ledger ledger)
    {
        var today = DateTime.Today;
        var phone = 0;
        int Customer(string name) => ledger.AddCustomer(name, $"0555000{++phone:0000}");
        int Debt(int customer, decimal amount, string? text, int age, int dueIn) =>
            ledger.AddDebt(customer, amount, text, today.AddDays(-age), today.AddDays(dueIn));

        var account = Customer("Ayşe Demir");
        var closed = Debt(account, 310m, "Bayram şekeri", 420, -390);
        ledger.SettleDebt(closed);
        Debt(account, 185.50m, "Kışlık alışveriş", 95, -65);
        Debt(account, 240m, "Ekmek ve süt", 70, -40);
        Debt(account, 1_250m, "Deterjan, yağ, şeker ve bakliyat toplu alışverişi", 45, -15);
        Debt(account, 75.25m, null, 20, 0);
        var mistake = ledger.RecordPayment(account, 50m, today.AddDays(-10));
        ledger.ReversePayment(mistake, "Yanlış müşteriye yazılmış");
        ledger.RecordPayment(account, 200m, today.AddDays(-3));
        var voided = Debt(account, 55m, "Yanlış girilen kayıt", 4, 26);
        ledger.VoidDebt(voided, "İki kez yazılmış");
        Debt(account, 96m, "Meyve", 1, 3);
        ledger.ChangeDueDate(closed, today.AddDays(-380), "Müşteriyle görüşüldü");

        var first = Customer("Ahmet Yılmaz");
        Debt(first, 620m, "Market", 50, -20);
        var second = Customer("Ahmet Yılmaz");
        Debt(second, 145m, "Sigara ve gazete", 40, -2);
        var longName = Customer("Abdurrahman Gazi Hacımüftüoğlu Karaosmanoğlu (Köşedeki Apartman)");
        Debt(longName, 999_999_999.99m, "Toptan alım ve uzun açıklamalı büyük sipariş kaydı", 75, -45);
        var relative = Customer("Mehmet Demir");
        Debt(relative, 210m, "Tüp", 15, 15);
        ledger.LinkRelative(account, relative);
        Customer("Zeynep Kaya");
        foreach (var (name, amount, age, dueIn) in new[]
        {
            ("Fatma Şahin", 340m, 33, -3), ("Hasan Çelik", 128.40m, 28, 1), ("Elif Öztürk", 560m, 25, 5),
            ("Mustafa Aydın", 72m, 18, 6), ("Gülsüm Arslan", 915m, 62, -32), ("İbrahim Koç", 45m, 3, 27),
            ("Şule Işık", 205.50m, 44, -14), ("Osman Kurt", 1_080m, 90, -60)
        })
            Debt(Customer(name), amount, "Veresiye", age, dueIn);
        return (account, longName);
    }

    private static void Pump(Func<bool> done)
    {
        var deadline = DateTime.UtcNow.AddSeconds(20);
        while (!done())
        {
            Dispatcher.UIThread.RunJobs();
            if (DateTime.UtcNow > deadline) throw new Exception("Desktop operation timed out");
            Thread.Sleep(5);
        }
        Dispatcher.UIThread.RunJobs();
    }
}

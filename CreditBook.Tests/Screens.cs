using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CreditBook.Storage;
using CreditBook.UI.ViewModels;
using CreditBook.UI.Views;

/// <summary>Writes screenshots of the desktop UI with made-up data: dotnet run --project CreditBook.Tests -- --screens FOLDER</summary>
public static class Screens
{
    public static int Run(string output)
    {
        Directory.CreateDirectory(output);
        var directory = Path.Combine(Path.GetTempPath(), "creditbook-screens-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            AppBuilder.Configure(() => new CreditBook.UI.App(Path.Combine(directory, "creditbook.theme"))).UseSkia().WithInterFont()
                .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false }).SetupWithoutStarting();
            var ledger = new Ledger(Path.Combine(directory, "screens.db"));
            var account = Seed(ledger);
            foreach (var (variant, theme) in new[] { (ThemeVariant.Light, "acik"), (ThemeVariant.Dark, "koyu") })
            foreach (var (width, height) in new[] { (1200d, 900d), (980d, 700d) })
            foreach (var large in new[] { false, true })
            {
                ((CreditBook.UI.App)Application.Current!).ChangeTextSize(large);
                Application.Current!.RequestedThemeVariant = variant;
                // Backups are off here; the made-up shop has no Drive account.
                var vm = new MainWindowViewModel(ledger) { IsDriveDisconnected = true };
                // The minimum height is lifted so that the small size is really captured.
                var window = new MainWindow { DataContext = vm, MinHeight = 0, Width = width, Height = height };
                void Shot(string name)
                {
                    Dispatcher.UIThread.RunJobs();
                    using var frame = window.CaptureRenderedFrame() ?? throw new Exception("Screen did not render");
                    frame.Save(Path.Combine(output, $"{name}-{(int)width}x{(int)height}-{theme}{(large ? "-buyuk" : "")}.png"));
                }
                window.Show();
                Pump(() => vm.IsReady && !vm.IsBusy);
                Shot("1-acilis");
                vm.SelectedCustomer = vm.Customers.Single(c => c.Id == account);
                Pump(() => !vm.IsBusy && vm.Debts.Count > 0);
                vm.NewPaymentAmount = "400";
                Shot("2-tahsilat");
                var scroll = window.GetVisualDescendants().OfType<ScrollViewer>()
                    .First(v => v.IsEffectivelyVisible && v.GetVisualDescendants().OfType<TabControl>().Any());
                scroll.Offset = new Vector(0, 330);
                Shot("5-borclar");
                scroll.Offset = default;
                vm.SetDebtModeCommand.Execute(null);
                Shot("3-borc");
                vm.SetPaymentModeCommand.Execute(null);
                vm.NewPaymentAmount = "";
                // The confirmation is a window of its own; it is captured and cancelled.
                var close = window.GetVisualDescendants().OfType<Button>().First(b => b.IsEffectivelyVisible && b.Content as string == "Tahsil et");
                close.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                Pump(() => window.OwnedWindows.Count == 1);
                var dialog = window.OwnedWindows[0];
                using (var frame = dialog.CaptureRenderedFrame() ?? throw new Exception("Dialog did not render"))
                    frame.Save(Path.Combine(output, $"8-tahsil-onayi-{(int)width}x{(int)height}-{theme}{(large ? "-buyuk" : "")}.png"));
                dialog.Close(false);
                Pump(() => window.OwnedWindows.Count == 0);
                vm.ShowTodayCommand.Execute(null);
                Pump(() => !vm.IsBusy && vm.IsTodayVisible);
                Shot("4-bugun");
                vm.SelectedCustomer = vm.Customers.Single(c => c.Id == account);
                Pump(() => !vm.IsBusy && vm.Debts.Count > 0);
                vm.SetPaymentDayCommand.Execute("Başka");
                vm.PaymentDay = DateTime.Today.AddDays(-5);
                Shot("6-baska-gun");
                var settings = window.FindControl<Button>("SettingsButton")!;
                settings.Flyout!.ShowAt(settings);
                Shot("7-ayarlar");
                settings.Flyout.Hide();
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

    /// <summary>Made-up shop data covering the awkward cases. Returns the account with eight debts.</summary>
    private static int Seed(Ledger ledger)
    {
        var today = DateTime.Today;
        var phone = 0;
        int Customer(string name) => ledger.AddCustomer(name, $"0555000{++phone:0000}");
        int Debt(int customer, decimal amount, string text, int age, int dueIn) =>
            ledger.AddDebt(customer, amount, text, today.AddDays(-age), today.AddDays(dueIn));

        var account = Customer("Ayşe Demir");
        Debt(account, 185.50m, "Kışlık alışveriş", 95, -65);
        Debt(account, 240m, "Ekmek ve süt", 70, -40);
        Debt(account, 1_250m, "Deterjan, yağ, şeker ve bakliyat toplu alışverişi", 45, -15);
        Debt(account, 75.25m, "Kahvaltılık", 20, 0);
        Debt(account, 430m, "Misafir alışverişi", 12, 3);
        Debt(account, 96m, "Meyve", 6, 24);
        var closed = Debt(account, 310m, "Bayram şekeri", 120, -90);
        ledger.SettleDebt(closed);
        var voided = Debt(account, 55m, "Yanlış girilen kayıt", 4, 26);
        ledger.VoidDebt(voided, "İki kez yazılmış");

        var first = Customer("Ahmet Yılmaz");
        Debt(first, 620m, "Market", 50, -20);
        var second = Customer("Ahmet Yılmaz");
        Debt(second, 145m, "Sigara ve gazete", 10, 2);
        var longName = Customer("Abdurrahman Gazi Hacımüftüoğlu Karaosmanoğlu (Köşedeki Apartman)");
        Debt(longName, 2_345.75m, "Aylık veresiye", 75, -45);
        var big = Customer("Yıldız Lokantası");
        Debt(big, 987_654_321.99m, "Toptan alım", 40, -10);
        var closedOnly = Customer("Zeynep Kaya");
        Debt(closedOnly, 80m, "Manav", 30, 0);
        ledger.RecordPayment(closedOnly, 80m, DateTime.Now);
        var relative = Customer("Mehmet Demir");
        Debt(relative, 210m, "Tüp", 15, 15);
        ledger.LinkRelative(account, relative);
        foreach (var (name, amount, age, dueIn) in new[]
        {
            ("Fatma Şahin", 340m, 33, -3), ("Hasan Çelik", 128.40m, 28, 1), ("Elif Öztürk", 560m, 25, 5),
            ("Mustafa Aydın", 72m, 18, 6), ("Gülsüm Arslan", 915m, 62, -32), ("İbrahim Koç", 45m, 3, 27),
            ("Şule Işık", 205.50m, 44, -14), ("Osman Kurt", 1_080m, 90, -60)
        })
        {
            var id = Customer(name);
            Debt(id, amount, "Veresiye", age, dueIn);
            if (name is "Hasan Çelik" or "Osman Kurt") ledger.RecordPayment(id, 28.40m, DateTime.Now);
        }
        return account;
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

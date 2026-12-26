using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CreditBook.Storage;
using CreditBook.UI.ViewModels;
using CreditBook.UI.Views;

public static class DesktopTests
{
    public static void Run(Action<string, Action> test)
    {
        test("Desktop themes persist and customer editor, filters, statement and backup screens render", () =>
        {
            var directory=Path.Combine(Path.GetTempPath(),"creditbook-desktop-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(directory);
            var databasePath = Path.Combine(directory, "screen.db");
            var themePath = Path.Combine(directory, "creditbook.theme");
            try
            {
                File.WriteAllText(themePath, "dark");
                AppBuilder.Configure(() => new CreditBook.UI.App(themePath)).UseSkia().WithInterFont()
                    .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false }).SetupWithoutStarting();
                var ledger=new Ledger(databasePath);var customer=ledger.AddCustomer("Şule Işık","05551234567");
                ledger.AddDebt(customer,125.50m,"Ekran testi",DateTime.Today);
                var vm=new MainWindowViewModel(ledger);
                var window=new MainWindow { DataContext=vm };
                try
                {
                    window.Show();Pump(()=>!vm.IsBusy && vm.IsReady);
                    vm.SelectedCustomer=vm.Customers.Single(c=>c.Id==customer);Pump(()=>!vm.IsBusy && vm.Debts.Count==1);
                    var theme = window.FindControl<ComboBox>("ThemeSelector")
                        ?? throw new Exception("Theme selector is missing");
                    if (theme.SelectedIndex != 1 || window.ActualThemeVariant != ThemeVariant.Dark)
                        throw new Exception("Saved dark appearance was not restored");
                    var darkBackground = ((ISolidColorBrush)window.Background!).Color;
                    theme.SelectedIndex = 0;
                    Dispatcher.UIThread.RunJobs();
                    if (window.ActualThemeVariant != ThemeVariant.Light ||
                        ((ISolidColorBrush)window.Background!).Color == darkBackground ||
                        File.ReadAllText(themePath) != "light")
                        throw new Exception("Selecting light appearance did not update the palette and preference");
                    theme.SelectedIndex = 2;
                    Dispatcher.UIThread.RunJobs();
                    if (Application.Current!.RequestedThemeVariant != ThemeVariant.Default ||
                        File.ReadAllText(themePath) != "system")
                        throw new Exception("System appearance did not restore platform theme tracking");
                    theme.SelectedIndex = 0;
                    if (!window.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "125,50 ₺"))
                        throw new Exception("Amounts are not shown in Turkish format");
                    // Named: the entry strip has calendar pickers of its own.
                    window.FindControl<CalendarDatePicker>("FilterFromPicker")!.SelectedDate=DateTime.Today;Dispatcher.UIThread.RunJobs();
                    if(vm.FilterFrom?.Date!=DateTime.Today)throw new Exception("Date filter binding did not update");
                    vm.ClearDebtFiltersCommand.Execute(null);
                    var textSize = window.FindControl<ComboBox>("TextSizeSelector")
                        ?? throw new Exception("Text size selector is missing");
                    var textSizePath = Path.ChangeExtension(themePath, ".textsize");
                    if (textSize.SelectedIndex != 0 || (double)Application.Current!.Resources["TextBody"]! != 14)
                        throw new Exception("Text does not start at the normal size");
                    textSize.SelectedIndex = 1;
                    Dispatcher.UIThread.RunJobs();
                    var amountText = window.GetVisualDescendants().OfType<TextBox>().First(t => t.PlaceholderText == "Tutar · ₺");
                    if (File.ReadAllText(textSizePath) != "large" || amountText.FontSize != 16)
                        throw new Exception("Large text was not applied and saved");
                    var reopened = new CreditBook.UI.App(themePath);
                    reopened.Initialize();
                    if (!reopened.LargeText) throw new Exception("Saved text size was not restored");
                    textSize.SelectedIndex = 0;
                    Dispatcher.UIThread.RunJobs();
                    if (File.ReadAllText(textSizePath) != "normal" || amountText.FontSize != 14)
                        throw new Exception("Normal text size was not restored");
                    var tabs=window.GetVisualDescendants().OfType<TabControl>().Single();
                    foreach (var (themeIndex, variant) in new[] { (0, ThemeVariant.Light), (1, ThemeVariant.Dark) })
                    {
                        theme.SelectedIndex = themeIndex;
                        Dispatcher.UIThread.RunJobs();
                        if (window.ActualThemeVariant != variant)
                            throw new Exception($"Could not switch to {variant} appearance");
                        foreach (var (width, height) in new[] { (1200d, 900d), (980d, 700d) })
                        {
                            window.Width = width;
                            window.Height = height;
                            foreach (var header in new[] { "Borçlar", "Tahsilat geçmişi", "Müşteri", "Ekstre", "Yakın hesapları" })
                            {
                                tabs.SelectedItem = tabs.Items.OfType<TabItem>().Single(t => (string?)t.Header == header);
                                Dispatcher.UIThread.RunJobs();
                                using var frame = window.CaptureRenderedFrame() ?? throw new Exception("Screen did not render");
                                if (header == "Borçlar" && width == 1200)
                                {
                                    var screenshot = themeIndex == 0 ? "creditbook-desktop.png" : "creditbook-desktop-dark.png";
                                    frame.Save(Path.Combine(Path.GetTempPath(), screenshot));
                                }
                            }
                        }
                    }
                    tabs.SelectedItem=tabs.Items.OfType<TabItem>().Single(t=>(string?)t.Header=="Müşteri");Dispatcher.UIThread.RunJobs();
                    var note=window.GetVisualDescendants().OfType<TextBox>().Single(t=>t.PlaceholderText=="Müşteri notları");
                    note.Text="Ekrandan müşteri notu";Dispatcher.UIThread.RunJobs();
                    if(vm.EditCustomerNote!="Ekrandan müşteri notu")throw new Exception("Customer note binding did not update");
                    var save=vm.SaveCustomerCommand.ExecuteAsync(null);Pump(()=>save.IsCompleted);save.GetAwaiter().GetResult();
                    if(ledger.GetAccount(customer).Customer.Note!="Ekrandan müşteri notu")throw new Exception("Customer editor did not persist");
                    var backup=new BackupWindow(vm);backup.Measure(new Size(740,850));
                    if(backup.Content is null)throw new Exception("Backup settings content missing");
                }
                finally{window.Close();Dispatcher.UIThread.RunJobs();}
            }
            finally
            {
                Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
                Directory.Delete(directory, true);
            }
        });
    }
    private static void Pump(Func<bool> done)
    {
        var deadline=DateTime.UtcNow.AddSeconds(10);
        while(!done())
        {
            Dispatcher.UIThread.RunJobs();if(DateTime.UtcNow>deadline)throw new Exception("Desktop operation timed out");Thread.Sleep(5);
        }
        Dispatcher.UIThread.RunJobs();
    }
}

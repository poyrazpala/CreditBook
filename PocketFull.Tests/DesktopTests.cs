using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PocketFull.Storage;
using PocketFull.UI.ViewModels;
using PocketFull.UI.Views;

public static class DesktopTests
{
    public static void Run(Action<string, Action> test)
    {
        test("Desktop themes persist and customer editor, statement, about and backup screens render", () =>
        {
            var directory=Path.Combine(Path.GetTempPath(),"pocketfull-desktop-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(directory);
            var databasePath = Path.Combine(directory, "screen.db");
            var themePath = Path.Combine(directory, "pocketfull.theme");
            try
            {
                File.WriteAllText(themePath, "dark");
                AppBuilder.Configure(() => new PocketFull.UI.App(themePath)).UseSkia().WithInterFont()
                    .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false }).SetupWithoutStarting();
                var ledger=new Ledger(databasePath);var customer=ledger.AddCustomer("Şule Işık","05551234567");
                ledger.AddDebt(customer,125.50m,"Ekran testi",DateTime.Today);
                var vm=new MainWindowViewModel(ledger);
                var window=new MainWindow { DataContext=vm };
                try
                {
                    window.Show();Pump(()=>!vm.IsBusy && vm.IsReady);
                    void Choose(string name)
                    {
                        var item = window.FindControl<MenuItem>(name) ?? throw new Exception(name + " is missing");
                        item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                        Dispatcher.UIThread.RunJobs();
                    }
                    T Dialog<T>(string item) where T : Window
                    {
                        Choose(item);
                        Pump(() => window.OwnedWindows.OfType<T>().Any());
                        return window.OwnedWindows.OfType<T>().Single();
                    }
                    void Close(Window dialog) { dialog.Close(); Pump(() => window.OwnedWindows.Count == 0); }
                    if (window.FindControl<MenuItem>("DarkMenuItem") is not { IsChecked: true } || window.ActualThemeVariant != ThemeVariant.Dark)
                        throw new Exception("Saved dark appearance was not restored");
                    var darkBackground = ((ISolidColorBrush)window.Background!).Color;
                    Choose("LightMenuItem");
                    if (window.ActualThemeVariant != ThemeVariant.Light ||
                        ((ISolidColorBrush)window.Background!).Color == darkBackground ||
                        File.ReadAllText(themePath) != "light")
                        throw new Exception("Selecting light appearance did not update the palette and preference");
                    Choose("SystemMenuItem");
                    if (Application.Current!.RequestedThemeVariant != ThemeVariant.Default ||
                        File.ReadAllText(themePath) != "system")
                        throw new Exception("System appearance did not restore platform theme tracking");
                    var textSizePath = Path.ChangeExtension(themePath, ".textsize");
                    Choose("LargeTextMenuItem");
                    if ((double)Application.Current.Resources["TextBody"]! != 16 || File.ReadAllText(textSizePath) != "large")
                        throw new Exception("Large text was not applied and saved");
                    Choose("NormalTextMenuItem");
                    if (File.ReadAllText(textSizePath) != "normal") throw new Exception("Normal text was not saved");
                    var opened = vm.OpenAccountAsync(customer);
                    Pump(() => opened.IsCompleted && !vm.IsBusy && vm.IsAccountShown);
                    if (!window.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "125,50 ₺"))
                        throw new Exception("Amounts are not shown in Turkish format");
                    foreach (var (themeItem, variant) in new[] { ("LightMenuItem", ThemeVariant.Light), ("DarkMenuItem", ThemeVariant.Dark) })
                    {
                        Choose(themeItem);
                        if (window.ActualThemeVariant != variant)
                            throw new Exception($"Could not switch to {variant} appearance");
                        foreach (var (width, height) in new[] { (1200d, 900d), (980d, 740d) })
                        {
                            window.Width = width;
                            window.Height = height;
                            Dispatcher.UIThread.RunJobs();
                            using var frame = window.CaptureRenderedFrame() ?? throw new Exception("Screen did not render");
                            if (width == 1200)
                                frame.Save(Path.Combine(Path.GetTempPath(), variant == ThemeVariant.Light ? "pocketfull-desktop.png" : "pocketfull-desktop-dark.png"));
                        }
                        var about = Dialog<AboutWindow>("AboutMenuItem");
                        var texts = about.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text).ToArray();
                        var version = "Sürüm " + typeof(AboutWindow).Assembly.GetName().Version!.ToString(3);
                        foreach (var text in new[] { "PocketFull", "Dükkanının hesap defteri", "Poyraz Pala tarafından geliştirildi", version })
                            if (!texts.Contains(text)) throw new Exception($"The about window does not show: {text}");
                        if (about.ActualThemeVariant != variant) throw new Exception($"The about window is not in {variant} appearance");
                        using (var frame = about.CaptureRenderedFrame() ?? throw new Exception("The about window did not render"))
                            frame.Save(Path.Combine(Path.GetTempPath(), variant == ThemeVariant.Light ? "pocketfull-about.png" : "pocketfull-about-dark.png"));
                        about.FindControl<Button>("CloseButton")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        Dispatcher.UIThread.RunJobs();
                        if (window.OwnedWindows.Count != 0) throw new Exception("The about window did not close");
                    }
                    var statement = Dialog<StatementWindow>("StatementMenuItem");
                    statement.FindControl<CalendarDatePicker>("FromPicker")!.SelectedDate = DateTime.Today.AddDays(-3);
                    Dispatcher.UIThread.RunJobs();
                    if (vm.StatementFrom.Date != DateTime.Today.AddDays(-3)) throw new Exception("Statement date binding did not update");
                    Close(statement);
                    var details = Dialog<CustomerWindow>("DetailsMenuItem");
                    details.FindControl<TextBox>("NoteBox")!.Text="Ekrandan müşteri notu";Dispatcher.UIThread.RunJobs();
                    if(vm.EditCustomerNote!="Ekrandan müşteri notu")throw new Exception("Customer note binding did not update");
                    var save=vm.SaveCustomerCommand.ExecuteAsync(null);Pump(()=>save.IsCompleted);save.GetAwaiter().GetResult();
                    if(ledger.GetAccount(customer).Customer.Note!="Ekrandan müşteri notu")throw new Exception("Customer editor did not persist");
                    Close(details);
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

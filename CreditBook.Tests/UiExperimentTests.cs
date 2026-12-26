using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CreditBook.Core;
using CreditBook.Storage;
using CreditBook.UI.ViewModels;
using CreditBook.UI.Views;

public static class UiExperimentTests
{
    /// <summary>Runs after DesktopTests, which owns the headless Avalonia setup.</summary>
    public static void Run(Action<string, Action> test)
    {
        test("Today figures: totals, day boundaries, reversed and older collections", () => WithLedger(ledger =>
        {
            var today = DateTime.Today;
            var phone = 0;
            int Customer(string name) => ledger.AddCustomer(name, $"0555000{++phone:0000}");
            int Debt(int c, decimal amount, int dueIn) => ledger.AddDebt(c, amount, null, today.AddDays(-60), today.AddDays(dueIn));
            var late = Customer("Geç");
            Debt(late, 100, -1); Debt(late, 50, -10); Debt(late, 7, 0);
            var edge = Customer("Sınır");
            Debt(edge, 20, 6); Debt(edge, 1000, 7);
            var quiet = Customer("Kapalı");
            ledger.SettleDebt(Debt(quiet, 30, -5));
            ledger.VoidDebt(Debt(quiet, 40, -5), "Yanlış");
            ledger.RecordPayment(late, 5, today.AddDays(-1));
            Debt(quiet, 9, 20);
            ledger.ReversePayment(ledger.RecordPayment(quiet, 9, today), "Yanlış");

            var board = ledger.GetToday();
            var overdue = board.Overdue.Single();
            Equal((late, 145m, 10), (overdue.CustomerId, overdue.Amount, overdue.Days));
            Equal($"{late}:7:0 {edge}:20:6", string.Join(" ", board.DueSoon.Select(a => $"{a.CustomerId}:{a.Amount:0}:{a.Days}")));
            // Only the settlement made today counts: not yesterday's, not the reversed one.
            Equal((30m, 1), (board.CollectedToday, board.CollectionCount));
            Equal(ledger.GetOverdue().Sum(o => o.Outstanding), board.Overdue.Sum(o => o.Amount));
        }));

        test("Collection preview matches what the real collection does", () =>
        {
            foreach (var amount in new[] { 0.01m, 100m, 139.99m, 140m, 200m, 260m, 335.50m }) WithLedger(ledger =>
            {
                var customer = ledger.AddCustomer("Ali", "05551234567");
                // Entered out of order: allocation follows the debt date, then the id.
                ledger.AddDebt(customer, 80, "Ekmek ve süt", DateTime.Today.AddDays(-5));
                ledger.AddDebt(customer, 100, "Kışlık alışveriş", DateTime.Today.AddDays(-20));
                ledger.AddDebt(customer, 80, "Ekmek ve süt", DateTime.Today.AddDays(-5));
                ledger.AddDebt(customer, 75.50m, null, DateTime.Today);
                ledger.VoidDebt(ledger.AddDebt(customer, 500, "İptal", DateTime.Today.AddDays(-30)), "Yanlış");
                var before = ledger.GetAccount(customer).Debts;
                var lines = PaymentPreview.Lines(before, amount, DateTime.Today);
                ledger.RecordPayment(customer, amount, DateTime.Today);
                var after = ledger.GetAccount(customer);
                Equal(string.Join(";", after.Payments.Single().Allocations.OrderBy(a => a.DebtId).Select(a => $"{a.DebtId}={a.Amount:0.00}")),
                    string.Join(";", lines.OrderBy(a => a.DebtId).Select(a => $"{a.DebtId}={a.Applied:0.00}")));
                foreach (var debt in after.Debts)
                    Equal(lines.FirstOrDefault(l => l.DebtId == debt.Id)?.Remaining ?? before.Single(d => d.Id == debt.Id).Outstanding, debt.Outstanding);
            });
            WithLedger(ledger =>
            {
                var customer = ledger.AddCustomer("Ali", "05551234567");
                ledger.AddDebt(customer, 100, "Kışlık alışveriş", DateTime.Today.AddDays(-20));
                ledger.AddDebt(customer, 80, "Ekmek ve süt", DateTime.Today.AddDays(-2));
                var debts = ledger.GetAccount(customer).Debts;
                Equal("Kışlık alışveriş kapanır, Ekmek ve süt 40,00 ₺ kalır",
                    PaymentPreview.Describe(PaymentPreview.Lines(debts, 140, DateTime.Today)));
                foreach (var (amount, day) in new[] { (181m, DateTime.Today), (150m, DateTime.Today.AddDays(-10)) })
                    Equal(Message(() => ledger.RecordPayment(customer, amount, day)), Message(() => PaymentPreview.Lines(debts, amount, day)));
                var vm = new MainWindowViewModel(ledger);
                vm.InitializeAsync().GetAwaiter().GetResult();
                TestUi.Select(vm, customer);
                vm.NewPaymentAmount = "140";
                Equal("Kışlık alışveriş kapanır, Ekmek ve süt 40,00 ₺ kalır", vm.PaymentPreviewText);
                vm.NewPaymentAmount = "14x";
                Equal("", vm.PaymentPreviewText);
            });
        });

        test("Entry date buttons: today, yesterday and another day", () => WithLedger(ledger =>
        {
            var today = DateTime.Today;
            var customer = ledger.AddCustomer("Ali", "05551234567");
            ledger.AddDebt(customer, 100, null, today.AddDays(-9));
            var vm = new MainWindowViewModel(ledger);
            vm.InitializeAsync().GetAwaiter().GetResult();
            TestUi.Select(vm, customer);
            Equal((true, false, false), (vm.IsPaymentToday, vm.IsPaymentYesterday, vm.ShowPaymentCalendar));
            vm.SetPaymentDayCommand.Execute("Dün");
            Equal((false, true, false), (vm.IsPaymentToday, vm.IsPaymentYesterday, vm.ShowPaymentCalendar));
            vm.NewPaymentAmount = "10";
            vm.RecordPaymentCommand.ExecuteAsync(null).GetAwaiter().GetResult();
            Equal(today.AddDays(-1), ledger.GetAccount(customer).Payments.Single().Date);
            Equal(true, vm.IsPaymentToday);
            vm.SetPaymentDayCommand.Execute("Başka");
            Equal((false, false, true), (vm.IsPaymentToday, vm.IsPaymentYesterday, vm.ShowPaymentCalendar));
            vm.PaymentDay = today.AddDays(-3);
            Equal(today.AddDays(-3), vm.NewPaymentDate.Date);
            vm.SetPaymentDayCommand.Execute("Bugün");
            Equal(today, vm.NewPaymentDate.Date);

            vm.SetDebtDayCommand.Execute("Dün");
            Equal((today.AddDays(-1), today.AddDays(29)), (vm.NewDebtDate.Date, vm.NewDebtDueDate.Date));
            Equal((true, false), (vm.IsDebtYesterday, vm.ShowDebtCalendar));
            vm.SetDebtDayCommand.Execute("Başka");
            vm.DebtDay = today.AddDays(-4);
            Equal((today.AddDays(-4), true), (vm.NewDebtDate.Date, vm.ShowDebtCalendar));
        }));

        test("Keyboard: search, arrows, Enter, amount, Enter records exactly once", () => WithWindow((ledger, vm, window) =>
        {
            var first = ledger.AddCustomer("Ahmet Yılmaz", "05551234567");
            var second = ledger.AddCustomer("Ahmet Yılmaz", "05551234568");
            ledger.AddDebt(first, 100, null, DateTime.Today);
            ledger.AddDebt(second, 100, null, DateTime.Today);
            window.Show();
            Pump(() => vm.IsReady && !vm.IsBusy);
            Equal(true, vm.IsTodayVisible);
            Equal(null, vm.SelectedCustomer);
            var amount = window.FindControl<TextBox>("PaymentAmountBox")!;
            var search = window.FindControl<TextBox>("CustomerSearchBox")!;

            window.KeyPressQwerty(PhysicalKey.K, RawInputModifiers.Control);
            Equal(true, search.IsFocused);
            window.KeyTextInput("Ahmet");
            Dispatcher.UIThread.RunJobs();
            var top = vm.SearchCursorId;
            window.KeyPressQwerty(PhysicalKey.ArrowDown, RawInputModifiers.None);
            var chosen = vm.SearchCursorId;
            Equal(true, chosen != top);
            Equal(null, vm.SelectedCustomer);
            window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            Pump(() => amount.IsFocused);
            Equal(chosen, vm.SelectedCustomer!.Id);

            window.KeyTextInput("40");
            window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            Pump(() => !vm.IsBusy && vm.NewPaymentAmount == "" && amount.IsFocused);
            window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            Pump(() => !vm.IsBusy && amount.IsFocused);
            Equal(1, ledger.GetAccount(chosen).Payments.Count);
            Equal(60m, ledger.GetAccount(chosen).Customer.Balance);
        }));

        test("Background refresh keeps typed text, focus and the Today or account choice", () => WithWindow((ledger, vm, window) =>
        {
            var customer = ledger.AddCustomer("Ali", "05551234567");
            var other = ledger.AddCustomer("Bora", "05551234568");
            ledger.AddDebt(customer, 100, null, DateTime.Today.AddDays(-40));
            ledger.AddDebt(other, 100, null, DateTime.Today);
            window.Show();
            Pump(() => vm.IsReady && !vm.IsBusy);
            void Refresh()
            {
                var refresh = vm.RefreshInBackgroundAsync();
                Pump(() => refresh.IsCompleted);
            }
            Refresh();
            Equal((true, null), (vm.IsTodayVisible, vm.SelectedCustomer));

            var row = window.GetVisualDescendants().OfType<Button>().First(b => b.DataContext is TodayRow && b.IsEffectivelyVisible);
            row.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            var amount = window.FindControl<TextBox>("PaymentAmountBox")!;
            Pump(() => amount.IsFocused);
            Equal(customer, vm.SelectedCustomer!.Id);
            window.KeyTextInput("12");
            ledger.RecordPayment(customer, 10, DateTime.Now);
            var shownToday = false;
            vm.PropertyChanged += (_, e) => shownToday |= e.PropertyName == nameof(vm.IsTodayVisible) && vm.IsTodayVisible;
            Refresh();
            Equal((false, false, true), (shownToday, vm.IsTodayVisible, amount.IsFocused));
            window.KeyTextInput("5");
            Dispatcher.UIThread.RunJobs();
            Equal("125", vm.NewPaymentAmount);

            // The "⋯" menu items must reach the debt of their row.
            var more = window.GetVisualDescendants().OfType<Button>().First(b => b.DataContext is DebtItemViewModel && b.Flyout is not null);
            more.Flyout!.ShowAt(more);
            Dispatcher.UIThread.RunJobs();
            var items = ((MenuFlyout)more.Flyout).Items.OfType<MenuItem>().ToArray();
            Equal(2, items.Count(i => ReferenceEquals(i.DataContext, more.DataContext)));
            more.Flyout.Hide();

            vm.BackupErrorText = "Drive erişilemedi";
            Dispatcher.UIThread.RunJobs();
            Equal(true, window.FindControl<Button>("BackupErrorButton")!.IsEffectivelyVisible);

            // The calendar appears, already open, only for "Başka gün".
            var picker = window.FindControl<CalendarDatePicker>("PaymentDayPicker")!;
            Equal(false, picker.IsEffectivelyVisible);
            var otherDay = window.GetVisualDescendants().OfType<Button>().First(b => b.Content as string == "Başka gün" && b.IsEffectivelyVisible);
            otherDay.Focus();
            window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            Pump(() => picker.IsEffectivelyVisible && picker.IsDropDownOpen);
            picker.IsDropDownOpen = false;

            // A half-typed amount never follows to another customer.
            var open = vm.OpenAccountAsync(other);
            Pump(() => open.IsCompleted && !vm.IsBusy);
            Equal("", vm.NewPaymentAmount);
            vm.ShowTodayCommand.Execute(null);
            Pump(() => !vm.IsBusy);
            Refresh();
            Equal((true, null), (vm.IsTodayVisible, vm.SelectedCustomer));
        }));
    }

    private static string Message(Action action)
    {
        try { action(); } catch (ArgumentException e) { return e.Message; }
        throw new Exception("Expected a validation error");
    }

    private static void Equal<T>(T expected, T actual)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual)) throw new Exception($"Expected {expected}, got {actual}");
    }

    private static void WithLedger(Action<Ledger> body, bool keepContext = false)
    {
        var directory = Path.Combine(Path.GetTempPath(), "creditbook-ui-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        // Window-less view model tests block on tasks, which would deadlock on the dispatcher's context.
        var context = SynchronizationContext.Current;
        if (!keepContext) SynchronizationContext.SetSynchronizationContext(null);
        try { body(new Ledger(Path.Combine(directory, "ui.db"))); }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(context);
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            Directory.Delete(directory, true);
        }
    }

    private static void WithWindow(Action<Ledger, MainWindowViewModel, MainWindow> body) => WithLedger(ledger =>
    {
        var vm = new MainWindowViewModel(ledger);
        var window = new MainWindow { DataContext = vm };
        try { body(ledger, vm, window); }
        finally
        {
            window.Close();
            Dispatcher.UIThread.RunJobs();
        }
    }, keepContext: true);

    private static void Pump(Func<bool> done)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (!done())
        {
            Dispatcher.UIThread.RunJobs();
            if (DateTime.UtcNow > deadline) throw new Exception("Desktop operation timed out");
            Thread.Sleep(5);
        }
        Dispatcher.UIThread.RunJobs();
    }
}

using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Ellipse = Avalonia.Controls.Shapes.Ellipse;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Styling;
using System.Runtime.InteropServices;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CreditBook.Core;
using CreditBook.Storage;
using CreditBook.Storage.Backup;
using CreditBook.UI.Controls;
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
            Equal(3, items.Count(i => ReferenceEquals(i.DataContext, more.DataContext)));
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

        test("Overdue is counted in accounts on Today's button; a same-named row opens its own account", () => WithWindow((ledger, vm, window) =>
        {
            var first = ledger.AddCustomer("Ahmet Yılmaz", "05551234567");
            var second = ledger.AddCustomer("Ahmet Yılmaz", "05551234568");
            var older = ledger.AddDebt(first, 100, null, DateTime.Today.AddDays(-90));
            ledger.AddDebt(second, 500, null, DateTime.Today.AddDays(-60));
            ledger.AddDebt(second, 40, null, DateTime.Today.AddDays(-50));
            window.Show();
            Pump(() => vm.IsReady && !vm.IsBusy);
            var today = window.FindControl<Button>("TodayButton")!;
            var badge = window.FindControl<Border>("OverdueBadge")!;
            // Three late debts, two late people.
            Equal((true, "2", "Bugün, 2 geciken hesap"),
                (badge.IsEffectivelyVisible, badge.GetVisualDescendants().OfType<TextBlock>().Single().Text, AutomationProperties.GetName(today)));
            Equal(false, window.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text?.StartsWith("Geciken ·") == true));

            var row = window.GetVisualDescendants().OfType<Button>()
                .First(b => b.IsEffectivelyVisible && b.DataContext is TodayRow r && r.CustomerId == second);
            Click(row);
            Pump(() => !vm.IsBusy && vm.SelectedCustomer?.Id == second && vm.Debts.Count == 2);
            Equal(540m, vm.TotalDebtOfSelectedCustomer);

            ledger.SettleDebt(older);
            foreach (var debt in ledger.GetAccount(second).Debts) ledger.SettleDebt(debt.Id);
            var refresh = vm.RefreshInBackgroundAsync();
            Pump(() => refresh.IsCompleted);
            Equal((false, "Bugün"), (badge.IsVisible, AutomationProperties.GetName(today)));
        }));

        test("Today rows: oldest day and debt count when late, today apart from the week when due soon", () => WithLedger(ledger =>
        {
            var today = DateTime.Today;
            var phone = 0;
            int Customer(string name) => ledger.AddCustomer(name, $"0555000{++phone:0000}");
            void Debt(int c, decimal amount, int dueIn) => ledger.AddDebt(c, amount, null, today.AddDays(-90), today.AddDays(dueIn));
            var mixed = Customer("Karışık"); Debt(mixed, 75.25m, 0); Debt(mixed, 430, 3); Debt(mixed, 10, -65); Debt(mixed, 20, -2);
            var now = Customer("Bugünlük"); Debt(now, 50, 0);
            var later = Customer("Sonra"); Debt(later, 5, 1); Debt(later, 6, 4);
            var same = Customer("Aynı gün"); Debt(same, 1, 2); Debt(same, 2, 2);
            var vm = new MainWindowViewModel(ledger);
            vm.InitializeAsync().GetAwaiter().GetResult();
            string Row(TodayRow row) => $"{row.When} | {row.Amount}";
            string Soon(int id) => Row(vm.TodayDueSoon.Single(r => r.CustomerId == id));
            Equal("en eskisi 65 gün · 2 borç | 30,00 ₺", Row(vm.TodayOverdue.Single()));
            Equal("Bugün 75,25 ₺ | 7 günde 505,25 ₺", Soon(mixed));
            Equal("Bugün | 50,00 ₺", Soon(now));
            Equal("en yakını yarın · 2 borç | 7 günde 11,00 ₺", Soon(later));
            Equal("2 gün sonra · 2 borç | 3,00 ₺", Soon(same));
            Equal("Bugün 125,25 ₺ · 2 hesap", vm.TodayDueTodayText);
            foreach (var id in new[] { mixed, now })
                foreach (var debt in ledger.GetAccount(id).Debts.Where(d => d.DueDate.Date == today)) ledger.SettleDebt(debt.Id);
            vm.RefreshAsync().GetAwaiter().GetResult();
            Equal("Bugün vadesi gelen yok", vm.TodayDueTodayText);
        }));

        test("Close asks first: focus on cancel, Esc cancels, the confirmed amount is the expected one", () => WithWindow((ledger, vm, window) =>
        {
            var customer = ledger.AddCustomer("Ayşe Demir", "05551234567");
            var debt = ledger.AddDebt(customer, 240, "Ekmek ve süt", DateTime.Today.AddDays(-5));
            Open(ledger, vm, window, customer);
            Window Ask()
            {
                Click(window.GetVisualDescendants().OfType<Button>().Single(b => b.IsEffectivelyVisible && b.Content as string == "Tahsil et"));
                Pump(() => window.OwnedWindows.Count == 1);
                return window.OwnedWindows[0];
            }
            Button Named(Window dialog, string content) => dialog.GetVisualDescendants().OfType<Button>().Single(b => b.Content as string == content);

            var settle = window.GetVisualDescendants().OfType<Button>().Single(b => b.IsEffectivelyVisible && b.Content as string == "Tahsil et");
            Equal("Tahsil et: Ekmek ve süt", AutomationProperties.GetName(settle));
            var dialog = Ask();
            Equal("Borcu tahsil et", dialog.Title);
            Equal(false, dialog.GetVisualDescendants().OfType<Button>().Any(b => b.Content as string == "Onayla"));
            Equal(true, dialog.GetVisualDescendants().OfType<TextBlock>().Any(t =>
                t.Text == $"Ekmek ve süt — 240,00 ₺ tahsil edilsin mi?{Environment.NewLine}Müşteri: Ayşe Demir"));
            Equal(true, Named(dialog, "Vazgeç").IsFocused);
            dialog.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            Pump(() => window.OwnedWindows.Count == 0);
            // Enter on the default focus cancels as well.
            dialog = Ask();
            dialog.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            Pump(() => window.OwnedWindows.Count == 0);
            Equal(0, ledger.GetAccount(customer).Payments.Count);

            // The amount changed while the question was open: nothing is collected.
            dialog = Ask();
            var partial = ledger.RecordPayment(customer, 40, DateTime.Now);
            Click(Named(dialog, "240,00 ₺ tahsil et"));
            Pump(() => window.OwnedWindows.Count == 0 && !vm.IsBusy && vm.ErrorMessage != "");
            Equal(1, ledger.GetAccount(customer).Payments.Count);

            ledger.ReversePayment(partial, "Deneme");
            dialog = Ask();
            Click(Named(dialog, "240,00 ₺ tahsil et"));
            Pump(() => window.OwnedWindows.Count == 0 && !vm.IsBusy && vm.Debts.Count == 0);
            Equal(240m, ledger.GetAccount(customer).Payments.Single(p => p.ReversedAt is null).Amount);
            Equal(0m, ledger.GetAccount(customer).Debts.Single(d => d.Id == debt).Outstanding);

            var other = LedgerDialogs.ConfirmAsync(window, "Geri yükle", "Deneme");
            Pump(() => window.OwnedWindows.Count == 1);
            Click(Named(window.OwnedWindows[0], "Onayla"));
            Pump(() => other.IsCompleted);
            Equal(true, other.Result);
        }));

        test("Debt row: 44 px, debt date, due date in tooltip and menu, original amount only if different, no passive Close", () => WithWindow((ledger, vm, window) =>
        {
            var today = DateTime.Today;
            var customer = ledger.AddCustomer("Ali", "05551234567");
            var whole = ledger.AddDebt(customer, 100, "Tam", today.AddDays(-9));
            var part = ledger.AddDebt(customer, 80, "Kısmi", today.AddDays(-8));
            var paid = ledger.AddDebt(customer, 30, "Kapanmış", today.AddDays(-7));
            var voided = ledger.AddDebt(customer, 20, "Yanlış", today.AddDays(-6));
            ledger.SettleDebt(paid);
            ledger.VoidDebt(voided, "Deneme");
            ledger.RecordPayment(customer, 110, today);
            Open(ledger, vm, window, customer);
            vm.DebtFilter = "Tümü";
            Dispatcher.UIThread.RunJobs();
            var rows = Rows(window);
            Equal(4, rows.Count);
            Equal(true, rows.All(r => r.Bounds.Height >= 44));
            ListBoxItem Item(int id) => rows.Single(r => ((DebtItemViewModel)r.DataContext!).Id == id);
            string Texts(int id) => string.Join("|", Item(id).GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text));
            Equal(true, Texts(part).Contains($"Alış {today.AddDays(-8):dd.MM.yyyy}"));
            Equal(true, Texts(part).Contains("70,00 ₺|ilk 80,00 ₺"));
            Equal(false, Texts(voided).Contains("Tahsil et"));
            Equal(false, Texts(part).Contains("ilk 100"));
            var kept = ledger.GetAccount(customer).Debts.Single(d => d.Id == part);
            var badge = Item(part).GetVisualDescendants().OfType<Border>().First(b => b.Classes.Contains("badge"));
            Equal($"Vade {kept.DueDate:dd.MM.yyyy}", ToolTip.GetTip(badge) as string);

            Button? Close(int id) => Item(id).GetVisualDescendants().OfType<Button>().FirstOrDefault(b => b.Content as string == "Tahsil et" && b.IsVisible);
            Equal((false, false, false, true), (Close(whole) is not null, Close(paid) is not null, Close(voided) is not null, Close(part) is not null));
            // Hidden buttons must not shift the columns.
            double AmountRight(int id)
            {
                var text = Item(id).GetVisualDescendants().OfType<TextBlock>().First(t => t.Text?.EndsWith("₺") == true);
                return text.TranslatePoint(new Point(text.Bounds.Width, 0), window)!.Value.X;
            }
            Equal(true, new[] { whole, paid, voided }.All(id => Math.Abs(AmountRight(id) - AmountRight(part)) < 0.5));

            var more = Item(voided).GetVisualDescendants().OfType<Button>().Single(b => b.Flyout is not null);
            more.Flyout!.ShowAt(more);
            Dispatcher.UIThread.RunJobs();
            var first = ((MenuFlyout)more.Flyout).Items.OfType<MenuItem>().First();
            Equal(($"Vade {today.AddDays(24):dd.MM.yyyy}", false), ((string?)first.Header, first.IsEnabled));
            more.Flyout.Hide();
        }));

        test("Debt list opens on open debts in collection order and resets for the next customer", () => WithLedger(ledger =>
        {
            var today = DateTime.Today;
            var customer = ledger.AddCustomer("Ali", "05551234567");
            var other = ledger.AddCustomer("Bora", "05551234568");
            ledger.AddDebt(customer, 10, "Yeni", today);
            ledger.AddDebt(customer, 10, "Gecikmiş", today.AddDays(-60));
            ledger.AddDebt(customer, 10, "Orta", today.AddDays(-5));
            ledger.AddDebt(customer, 10, "Orta iki", today.AddDays(-5));
            ledger.SettleDebt(ledger.AddDebt(customer, 10, "Kapalı", today.AddDays(-90)));
            ledger.AddDebt(other, 10, null, today);
            var vm = new MainWindowViewModel(ledger);
            vm.InitializeAsync().GetAwaiter().GetResult();
            TestUi.Select(vm, customer);
            Equal(("Açık", "Tarih (eskiden)"), (vm.DebtFilter, vm.DebtSort));
            var open = ledger.GetAccount(customer).Debts.Where(d => d.Outstanding > 0)
                .Select(d => new DebtRecord { Id = d.Id, Amount = d.Outstanding, Date = d.Date });
            Equal(string.Join(",", LedgerRules.Allocate(open, 40).Select(a => a.DebtId)), string.Join(",", vm.Debts.Select(d => d.Id)));

            vm.DebtFilter = "Kapalı"; vm.DebtSort = "Tutar (yüksekten)"; vm.FilterFrom = today.AddDays(-200);
            vm.RefreshAsync().GetAwaiter().GetResult();
            Equal(("Kapalı", "Tutar (yüksekten)"), (vm.DebtFilter, vm.DebtSort));
            TestUi.Select(vm, other);
            Equal(("Açık", "Tarih (eskiden)", null, 1), (vm.DebtFilter, vm.DebtSort, vm.FilterFrom, vm.Debts.Count));
        }));

        test("Score colour follows the label thresholds and the warning stays on the New Debt tab", () => WithWindow((ledger, vm, window) =>
        {
            var phone = 0;
            var ids = new[] { 2, 3, 5, 6 }.Select(late =>
            {
                var id = ledger.AddCustomer($"Müşteri {late}", $"0555000{++phone:0000}");
                for (var i = 0; i < late; i++) ledger.AddDebt(id, 10, null, DateTime.Today.AddDays(-60));
                return id;
            }).ToArray();
            window.Show();
            Pump(() => vm.IsReady && !vm.IsBusy);
            var text = window.FindControl<TextBlock>("ScoreText")!;
            var badge = window.FindControl<Border>("ScoreBadge")!;
            var banner = window.FindControl<Border>("LowScoreBanner")!;
            foreach (var (id, score, tone) in new[] { (ids[0], 80, "success"), (ids[1], 70, "warning"), (ids[2], 50, "warning"), (ids[3], 40, "danger") })
            {
                var open = vm.OpenAccountAsync(id);
                Pump(() => open.IsCompleted && !vm.IsBusy && vm.Debts.Count > 0);
                var brush = tone switch { "success" => "SuccessBrush", "warning" => "WarningBrush", _ => "DangerBrush" };
                window.TryFindResource(brush, window.ActualThemeVariant, out var expected);
                Equal((score.ToString(), true), (text.Text, ReferenceEquals(expected, text.Foreground)));
                Equal(tone, string.Join(" ", new[] { "success", "warning", "danger" }.Where(badge.Classes.Contains)));
                vm.SetPaymentModeCommand.Execute(null);
                Dispatcher.UIThread.RunJobs();
                Equal(false, banner.IsEffectivelyVisible);
                vm.SetDebtModeCommand.Execute(null);
                Dispatcher.UIThread.RunJobs();
                Equal(score < 50, banner.IsEffectivelyVisible);
            }
        }));

        test("At 980x700 at least 5 open debts show without scrolling, 4 with large text; filters stay on one line", () => WithWindow((ledger, vm, window) =>
        {
            var customer = ledger.AddCustomer("Abdurrahman Gazi Hacımüftüoğlu Karaosmanoğlu", "05551234567");
            for (var i = 0; i < 14; i++) ledger.AddDebt(customer, 1_250.50m, "Deterjan, yağ, şeker ve bakliyat toplu alışverişi", DateTime.Today.AddDays(-90 + i));
            ledger.RecordPayment(customer, 50, DateTime.Today);
            window.MinHeight = 0; window.Width = 980; window.Height = 700;
            var app = (CreditBook.UI.App)Application.Current!;
            Open(ledger, vm, window, customer);
            try
            {
                foreach (var (large, least) in new[] { (false, 5), (true, 4) })
                {
                    app.ChangeTextSize(large);
                    foreach (var amount in new[] { "", "400" })
                    {
                        vm.NewPaymentAmount = amount;
                        Dispatcher.UIThread.RunJobs();
                        window.CaptureRenderedFrame()?.Dispose();
                        var view = window.FindControl<ScrollViewer>("AccountView")!;
                        var shown = Rows(window).Count(r => r.TranslatePoint(new Point(0, r.Bounds.Height), view)!.Value.Y <= view.Bounds.Height);
                        Console.WriteLine($"  980x700 {(large ? "large" : "normal")} text, amount '{amount}': {shown} open debt rows visible");
                        Equal(true, view.Offset.Y == 0 && shown >= least);
                    }
                    var filters = window.FindControl<Grid>("DebtFilterRow")!;
                    var controls = filters.GetVisualDescendants().OfType<Control>().Where(c => c is Button { Classes.Count: > 0 } or ComboBox).ToList();
                    var middles = controls.Select(c => c.TranslatePoint(new Point(0, c.Bounds.Height / 2), filters)!.Value.Y).ToList();
                    Equal(true, middles.Max() - middles.Min() < 3);
                    // One line also means nothing is squeezed away or overlapping.
                    var pills = (StackPanel)filters.Children[0];
                    var sort = (ComboBox)filters.Children[1];
                    Equal(true, sort.Bounds.Width >= 130 && sort.Bounds.X >= pills.Bounds.Right && filters.Children[2].Bounds.Right <= filters.Bounds.Width + 0.5);
                }
                Equal(false, window.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "Borç hareketleri"));
            }
            finally { app.ChangeTextSize(false); }
        }));

        test("Placeholders reach 4.5:1 on their own background, light and dark, idle, hovered and focused", () => WithWindow((ledger, vm, window) =>
        {
            var customer = ledger.AddCustomer("Ali", "05551234567");
            ledger.AddDebt(customer, 10, null, DateTime.Today);
            window.Height = 1400;
            Open(ledger, vm, window, customer);
            var app = Application.Current!;
            var before = app.RequestedThemeVariant;
            try
            {
                var tabs = window.GetVisualDescendants().OfType<TabControl>().Single();
                foreach (var variant in new[] { ThemeVariant.Light, ThemeVariant.Dark })
                {
                    app.RequestedThemeVariant = variant;
                    var measured = new Dictionary<string, double>();
                    void Measure(params string[] placeholders)
                    {
                        foreach (var placeholder in placeholders)
                        {
                            Dispatcher.UIThread.RunJobs();
                            var host = window.GetVisualDescendants().OfType<Control>().First(c => c.IsEffectivelyVisible && PlaceholderOf(c) == placeholder);
                            measured[placeholder] = WorstContrast(window, host, placeholder);
                        }
                    }
                    vm.IsAddCustomerOpen = true;
                    vm.SetPaymentModeCommand.Execute(null);
                    Measure("Tutar · ₺", "Müşteri ara", "Ad soyad", "Telefon numarası");
                    vm.SetDebtModeCommand.Execute(null);
                    Measure("Açıklama (isteğe bağlı)", "Tutar · ₺");
                    tabs.SelectedItem = tabs.Items.OfType<TabItem>().Single(t => (string?)t.Header == "Müşteri");
                    Measure("Müşteri notları");
                    tabs.SelectedItem = tabs.Items.OfType<TabItem>().Single(t => (string?)t.Header == "Yakın hesapları");
                    Measure("Bağlanacak müşteriyi seçin");
                    tabs.SelectedIndex = 0;
                    Console.WriteLine($"  {variant} placeholder contrast: {string.Join(", ", measured.Select(m => $"{m.Key} {m.Value:0.00}"))}");
                    Equal("", string.Join(", ", measured.Where(m => m.Value < 4.5).Select(m => m.Key)));
                }
            }
            finally { app.RequestedThemeVariant = before; }
        }));

        test("Last four phone digits stand out in the list, header and Today rows; short and missing numbers stay plain", () => WithWindow((ledger, vm, window) =>
        {
            var full = ledger.AddCustomer("Ahmet Yılmaz", "05551234567");
            ledger.AddDebt(full, 10, null, DateTime.Today, DateTime.Today);
            var none = ledger.AddCustomer("Telefonsuz", "05550000001");
            // The ledger asks for a full number today; older records may hold anything.
            using (var db = new Microsoft.Data.Sqlite.SqliteConnection("Data Source=" + ledger.DatabasePath))
            {
                db.Open();
                using var command = db.CreateCommand();
                command.CommandText = $"UPDATE Customers SET Phone = NULL WHERE Id = {none}; INSERT INTO Customers (Name, Phone, Score, IsArchived) VALUES ('Kısa', '123', 100, 0)";
                command.ExecuteNonQuery();
            }
            window.Show();
            Pump(() => vm.IsReady && !vm.IsBusy);
            string Parts(TextBlock text) => string.Join("", text.Inlines!.OfType<Run>().Select(r => r.FontWeight == FontWeight.Bold ? $"[{r.Text}]" : r.Text));
            List<SegmentedText> Phones(Control root) => root.GetVisualDescendants().OfType<SegmentedText>().Where(t => t.IsEffectivelyVisible && t.Name != "PaymentPreviewBlock").ToList();
            var list = Phones(window.FindControl<ListBox>("CustomerList")!);
            Equal("0555123[4567]|123|Telefon yok", string.Join("|", list.Select(Parts).OrderBy(t => t, StringComparer.Ordinal)));
            window.TryFindResource("InkBrush", window.ActualThemeVariant, out var ink);
            var tail = list.SelectMany(t => t.Inlines!.OfType<Run>()).Single(r => r.FontWeight == FontWeight.Bold);
            Equal(true, ReferenceEquals(ink, tail.Foreground));
            var row = window.GetVisualDescendants().OfType<Button>().First(b => b.IsEffectivelyVisible && b.DataContext is TodayRow);
            Equal(("0555123[4567]", "05551234567"), (Parts(Phones(row).Single()), AutomationProperties.GetName(Phones(row).Single())));
            var header = window.FindControl<SegmentedText>("HeaderPhone")!;
            foreach (var (name, expected) in new[] { ("Ahmet Yılmaz", "0555123[4567]"), ("Kısa", "123"), ("Telefonsuz", "") })
            {
                var open = vm.OpenAccountAsync(vm.Customers.Single(c => c.Name == name).Id);
                Pump(() => open.IsCompleted && !vm.IsBusy);
                Equal(expected, Parts(header));
                Equal(true, header.FontSize > 12);
            }
        }));

        test("Collection preview is body sized with closed names and remaining amounts in bold", () => WithWindow((ledger, vm, window) =>
        {
            var customer = ledger.AddCustomer("Ali", "05551234567");
            ledger.AddDebt(customer, 100, "Kışlık alışveriş", DateTime.Today.AddDays(-20));
            ledger.AddDebt(customer, 80, "Ekmek ve süt", DateTime.Today.AddDays(-2));
            Open(ledger, vm, window, customer);
            vm.NewPaymentAmount = "140";
            Dispatcher.UIThread.RunJobs();
            var preview = window.FindControl<SegmentedText>("PaymentPreviewBlock")!;
            Equal((true, 14d), (preview.IsEffectivelyVisible, preview.FontSize));
            Equal("Kışlık alışveriş|40,00 ₺", string.Join("|", preview.Inlines!.OfType<Run>().Where(r => r.FontWeight == FontWeight.Bold).Select(r => r.Text)));
            Equal(vm.PaymentPreviewText, string.Concat(preview.Inlines!.OfType<Run>().Select(r => r.Text)));
            vm.NewPaymentAmount = "999";
            Dispatcher.UIThread.RunJobs();
            Equal(false, preview.Inlines!.OfType<Run>().Any(r => r.FontWeight == FontWeight.Bold));
        }));

        test("Drive not connected: dot on Settings, menu text and screen reader name; nothing when connected", () => WithLedger(ledger =>
        {
            foreach (var email in new[] { null, "dukkan@example.com" })
            {
                var cloud = new BackupTests.FakeCloud { Connected = email is not null };
                var vm = new MainWindowViewModel(() => ledger, enableBackups: true,
                    backupFactory: l => new BackupService(l.DatabasePath, secretStore: new BackupTests.MemorySecrets(), cloud: cloud));
                var window = new MainWindow { DataContext = vm };
                try
                {
                    window.Show();
                    Pump(() => vm.IsReady && !vm.IsBusy && vm.BackupStatusText.Contains("Yerel yedek:"));
                    var settings = window.FindControl<Button>("SettingsButton")!;
                    settings.Flyout!.ShowAt(settings);
                    Dispatcher.UIThread.RunJobs();
                    var menu = (Button)((Control)((Flyout)settings.Flyout).Content!).GetLogicalDescendants().OfType<Button>().Single(b => b.Name == "DriveSettingsButton");
                    var off = email is null;
                    Equal((off, off ? "Yedek / Drive ayarları · Bağlı değil" : "Yedek / Drive ayarları", off ? "Ayarlar, Drive yedekleme bağlı değil" : "Ayarlar"),
                        (window.FindControl<Ellipse>("DriveWarningDot")!.IsVisible, menu.Content as string, AutomationProperties.GetName(settings)));
                    settings.Flyout.Hide();
                    var pause = vm.PauseAutomaticBackupsAsync();
                    Pump(() => pause.IsCompleted);
                }
                finally { window.Close(); Dispatcher.UIThread.RunJobs(); }
            }
        }, keepContext: true));
    }

    private static string? PlaceholderOf(Control control) => control switch
    {
        TextBox box => box.PlaceholderText,
        ComboBox box => box.PlaceholderText,
        _ => null
    };

    /// <summary>The lowest contrast of the placeholder against what is really painted behind it.</summary>
    private static double WorstContrast(Window window, Control host, string placeholder)
    {
        var worst = double.MaxValue;
        foreach (var state in new[] { "idle", "hovered", "focused" })
        {
            window.FindControl<Button>("TodayButton")!.Focus();
            window.MouseMove(new Point(1, 1));
            var middle = host.TranslatePoint(new Point(host.Bounds.Width / 2, host.Bounds.Height / 2), window)!.Value;
            if (state == "hovered") window.MouseMove(middle);
            if (state == "focused") host.Focus();
            Dispatcher.UIThread.RunJobs();
            window.CaptureRenderedFrame()?.Dispose();
            var text = host.GetVisualDescendants().OfType<TextBlock>().First(t => t.IsEffectivelyVisible && t.Text == placeholder);
            var opacity = text.GetSelfAndVisualAncestors().Aggregate(1d, (product, visual) => product * visual.Opacity);
            var brush = (ISolidColorBrush)text.Foreground!;
            // The background is read from the frame with the placeholder itself made invisible.
            var at = text.TranslatePoint(new Point(2, text.Bounds.Height / 2), window)!.Value;
            var own = text.Opacity;
            text.Opacity = 0;
            Dispatcher.UIThread.RunJobs();
            var background = Pixel(window, at);
            text.Opacity = own;
            var alpha = opacity * brush.Opacity * brush.Color.A / 255d;
            double Mix(byte over, byte under) => over * alpha + under * (1 - alpha);
            var shown = Luminance(Mix(brush.Color.R, background.R), Mix(brush.Color.G, background.G), Mix(brush.Color.B, background.B));
            var behind = Luminance(background.R, background.G, background.B);
            worst = Math.Min(worst, (Math.Max(shown, behind) + 0.05) / (Math.Min(shown, behind) + 0.05));
        }
        return worst;
    }

    private static Color Pixel(Window window, Point at)
    {
        using var frame = window.CaptureRenderedFrame() ?? throw new Exception("Screen did not render");
        using var data = frame.Lock();
        var offset = (int)at.Y * data.RowBytes + (int)at.X * 4;
        byte Channel(int i) => Marshal.ReadByte(data.Address, offset + i);
        return data.Format == PixelFormat.Bgra8888
            ? Color.FromRgb(Channel(2), Channel(1), Channel(0))
            : Color.FromRgb(Channel(0), Channel(1), Channel(2));
    }

    private static double Luminance(double r, double g, double b)
    {
        static double Linear(double channel)
        {
            var v = channel / 255;
            return v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
        }
        return 0.2126 * Linear(r) + 0.7152 * Linear(g) + 0.0722 * Linear(b);
    }

    private static void Click(Button button)
    {
        button.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
    }

    private static void Open(Ledger ledger, MainWindowViewModel vm, MainWindow window, int customerId)
    {
        window.Show();
        Pump(() => vm.IsReady && !vm.IsBusy);
        vm.SelectedCustomer = vm.Customers.Single(c => c.Id == customerId);
        Pump(() => !vm.IsBusy && vm.Debts.Count > 0);
    }

    private static List<ListBoxItem> Rows(MainWindow window) =>
        window.FindControl<ListBox>("DebtList")!.GetVisualDescendants().OfType<ListBoxItem>().Where(r => r.IsEffectivelyVisible).ToList();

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

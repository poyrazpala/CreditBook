using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PocketFull.Core;
using PocketFull.Storage;
using PocketFull.UI.ViewModels;
using PocketFull.UI.Views;

/// <summary>The simple main screen, driven through the real window. Runs after DesktopTests, which owns the headless Avalonia setup.</summary>
public static class SimpleUiTests
{
    private const string TooMuch = "Tahsilat, müşterinin kalan borcundan fazla olamaz.";
    private static readonly DateTime Today = DateTime.Today;

    public static void Run(Action<string, Action> test)
    {
        Preview(test);
        Movements(test);
        Opening(test);
        Keyboard(test);
        Refreshing(test);
        Closing(test);
        Windows(test);
        Layout(test);
        Recovery(test);
        Defects(test);
    }

    private static void Preview(Action<string, Action> test)
    {
        test("Payment preview equals what the real payment does", () =>
        {
            foreach (var amount in new[] { 0.01m, 69.99m, 70m, 70.01m, 150m, 200m, 230m, 305.50m }) WithLedger(ledger =>
            {
                var customer = ledger.AddCustomer("Ali", "05551234567");
                // Entered out of order: the oldest debt goes first, then the lower id.
                ledger.AddDebt(customer, 80, "Ekmek", Today.AddDays(-5));
                ledger.AddDebt(customer, 100, "Kışlık", Today.AddDays(-20));
                ledger.AddDebt(customer, 80, "Ekmek", Today.AddDays(-5));
                ledger.AddDebt(customer, 75.50m, null, Today);
                ledger.VoidDebt(ledger.AddDebt(customer, 500, "İptal", Today.AddDays(-30)), "Yanlış");
                ledger.RecordPayment(customer, 30, Today.AddDays(-4));
                var before = ledger.GetAccount(customer).Debts;
                var lines = PaymentPreview.Lines(before, amount, Today);
                var payment = ledger.RecordPayment(customer, amount, Today);
                var after = ledger.GetAccount(customer);
                Equal(string.Join(";", after.Payments.Single(p => p.Id == payment).Allocations.OrderBy(a => a.DebtId).Select(a => $"{a.DebtId}={a.Amount:0.00}")),
                    string.Join(";", lines.OrderBy(l => l.DebtId).Select(l => $"{l.DebtId}={l.Applied:0.00}")));
                foreach (var debt in after.Debts)
                    Equal(lines.SingleOrDefault(l => l.DebtId == debt.Id)?.Remaining ?? before.Single(d => d.Id == debt.Id).Outstanding, debt.Outstanding);
            });
        });

        test("Payment preview refuses with the same words as the real payment and writes nothing", () => WithLedger(ledger =>
        {
            var customer = ledger.AddCustomer("Ali", "05551234567");
            ledger.AddDebt(customer, 100, "Kışlık", Today.AddDays(-20));
            ledger.AddDebt(customer, 80, "Ekmek", Today.AddDays(-2));
            var debts = ledger.GetAccount(customer).Debts;
            foreach (var (amount, day) in new[] { (180.01m, Today), (150m, Today.AddDays(-10)), (10m, Today.AddDays(-21)), (0m, Today), (1.001m, Today) })
                Equal(Message(() => ledger.RecordPayment(customer, amount, day)), Message(() => PaymentPreview.Lines(debts, amount, day)));
            // The older debt alone may still be paid on a day before the newer one.
            Equal(100m, PaymentPreview.Lines(debts, 100, Today.AddDays(-10)).Single().Applied);
            Equal(0, ledger.GetAccount(customer).Payments.Count);
        }));

        test("The payment form says what the typed amount closes, and saving does exactly that", () => WithWindow((ledger, vm, window) =>
        {
            var customer = ledger.AddCustomer("Ali", "05551234567");
            ledger.AddDebt(customer, 100, "Kışlık", Today.AddDays(-20));
            ledger.AddDebt(customer, 80, "Ekmek", Today.AddDays(-2));
            Open(vm, window, customer);
            Click(Find<Button>(window, "PaymentButton"));
            Pump(() => Find<TextBox>(window, "PaymentAmountBox").IsFocused);
            window.KeyTextInput("140");
            Dispatcher.UIThread.RunJobs();
            Equal("Kışlık kapanır, Ekmek 40,00 ₺ kalır", TextOf(Find<TextBlock>(window, "PreviewText")));
            Click(Find<Button>(window, "SavePaymentButton"));
            Pump(() => !vm.IsBusy && vm.IsEntryClosed);
            Equal("0,00 40,00", string.Join(" ", ledger.GetAccount(customer).Debts.Select(d => d.Outstanding.ToString("0.00"))));
            Equal("140,00 ₺ ödeme kaydedildi. Kalan borç 40,00 ₺.", Find<TextBlock>(window, "InfoText").Text);

            Click(Find<Button>(window, "PaymentButton"));
            Click(Find<Button>(window, "FullAmountButton"));
            Equal("Ekmek kapanır", TextOf(Find<TextBlock>(window, "PreviewText")));
            Click(Find<Button>(window, "SavePaymentButton"));
            Pump(() => !vm.IsBusy && vm.IsEntryClosed);
            Equal(0m, ledger.GetAccount(customer).Customer.Balance);
            Equal("40,00 ₺ ödeme kaydedildi. Borcu kalmadı.", Find<TextBlock>(window, "InfoText").Text);
            Equal((true, false), (Shown(window).Contains("Borcu yok"), Find<Button>(window, "PaymentButton").IsEffectivelyEnabled));
        }));
    }

    private static void Movements(Action<string, Action> test)
    {
        test("Movements: one list, newest first, signed, and the counted rows add up to the balance", () => WithWindow((ledger, vm, window) =>
        {
            var customer = ledger.AddCustomer("Ali", "05551234567");
            string Day(int age) { var d = Today.AddDays(-age); return d.ToString(d.Year == Today.Year ? "d MMM" : "d MMM yyyy", Turkish); }
            ledger.AddDebt(customer, 100, "Ekmek", Today.AddDays(-20));
            ledger.AddDebt(customer, 50, null, Today.AddDays(-15));
            ledger.AddDebt(customer, 60, "Süt", Today.AddDays(-15), Today.AddDays(-5));
            ledger.RecordPayment(customer, 40, Today.AddDays(-15));               // Ekmek only
            ledger.RecordPayment(customer, 70, Today.AddDays(-12));               // the rest of Ekmek and part of the unnamed one
            ledger.RecordPayment(customer, 40, Today.AddDays(-11));               // the rest of the unnamed one
            ledger.ReversePayment(ledger.RecordPayment(customer, 20, Today.AddDays(-9)), "Yanlış kişi");
            ledger.RecordPayment(customer, 15, Today.AddDays(-8));                // part of Süt
            ledger.VoidDebt(ledger.AddDebt(customer, 500, "Hatalı", Today.AddDays(-7)), "İki kez");
            Open(vm, window, customer);

            Equal(string.Join("\n",
                $"{Day(7)}|Hatalı|İptal: İki kez||+500,00 ₺",
                $"{Day(8)}|Ödeme|Süt borcundan düşüldü||−15,00 ₺",
                $"{Day(9)}|Ödeme|Geri alındı: Yanlış kişi||−20,00 ₺",
                $"{Day(11)}|Ödeme|{Day(15)} tarihli borçtan düşüldü||−40,00 ₺",
                $"{Day(12)}|Ödeme|2 borçtan düşüldü||−70,00 ₺",
                $"{Day(15)}|Ödeme|Ekmek borcundan düşüldü||−40,00 ₺",
                $"{Day(15)}|Süt|5 gün gecikti|Kalan 45,00 ₺|+60,00 ₺",
                $"{Day(15)}|Borç|Kapandı||+50,00 ₺",
                $"{Day(20)}|Ekmek|Kapandı||+100,00 ₺"),
                string.Join("\n", vm.Movements.Select(m => $"{m.DateText}|{m.Title}|{m.Note}|{m.Remaining}|{m.AmountText}")));
            Equal("Hatalı,20", string.Join(",", vm.Movements.Where(m => m.IsNotCounted).Select(m => m.Debt?.Description ?? $"{m.Payment!.Amount:0}")));
            Equal(45m, ledger.GetAccount(customer).Customer.Balance);
            Equal(45m, vm.Movements.Where(m => !m.IsNotCounted)
                .Sum(m => decimal.Parse(m.AmountText.Replace('−', '-').Replace(" ₺", ""), System.Globalization.NumberStyles.Number, Turkish)));
            Equal($"Ekmek: 60,00 ₺{Environment.NewLine}{Day(15)} tarihli borç: 10,00 ₺", vm.Movements[4].Tooltip);

            // The screen shows the same rows, and strikes out exactly the ones that do not count.
            var amounts = Find<ItemsControl>(window, "MovementList").GetVisualDescendants().OfType<TextBlock>()
                .Where(t => t.Classes.Contains("money") && t.IsEffectivelyVisible).ToList();
            Equal(string.Join(" ", vm.Movements.Select(m => m.AmountText)), string.Join(" ", amounts.Select(t => t.Text)));
            Equal("+500,00 ₺ −20,00 ₺", string.Join(" ", amounts.Where(t => t.TextDecorations is { Count: > 0 }).Select(t => t.Text)));

            var menu = ShowMenu(window, "AccountMenuButton");
            Find<MenuItem>(window, "OnlyOpenMenuItem").IsChecked = true;
            menu.Hide();
            Dispatcher.UIThread.RunJobs();
            Equal("Süt", string.Join(",", vm.Movements.Select(m => m.Title)));
            Click(Find<Button>(window, "ShowAllButton"));
            Equal(9, vm.Movements.Count);
        }));
    }

    private static void Opening(Action<string, Action> test)
    {
        test("Opening screen: one row per overdue account, oldest first; a same-named row opens its own account", () => WithWindow((ledger, vm, window) =>
        {
            void Debt(int id, decimal amount, int dueIn) => ledger.AddDebt(id, amount, null, Today.AddDays(-90), Today.AddDays(dueIn));
            var first = ledger.AddCustomer("Ahmet Yılmaz", "05551234567");
            var second = ledger.AddCustomer("Ahmet Yılmaz", "05551234568");
            var third = ledger.AddCustomer("Zeynep", "05551234569");
            var fourth = ledger.AddCustomer("Bora", "05551234570");
            Debt(first, 100, -3);
            Debt(second, 500, -10); Debt(second, 40.50m, -60); Debt(second, 7, 5);
            Debt(third, 20, -30);
            Debt(fourth, 10, 0);
            window.Show();
            Pump(() => vm.IsReady && !vm.IsBusy);
            Equal<CustomerSummary?>(null, vm.SelectedCustomer);
            Equal((true, false), (Find<Control>(window, "Overview").IsEffectivelyVisible, Find<Control>(window, "AccountView").IsEffectivelyVisible));
            var rows = OverdueRows(window);
            Equal(string.Join("\n", "Ahmet Yılmaz|05551234568|60 gün gecikti|540,50 ₺", "Zeynep|30 gün gecikti|20,00 ₺", "Ahmet Yılmaz|05551234567|3 gün gecikti|100,00 ₺"),
                string.Join("\n", rows.Select(r => string.Join("|", Shown(r)))));
            Equal("Geciken hesaplar|3", string.Join("|", Shown(Find<Button>(window, "OverdueButton"))));
            Equal("3 hesap · 660,50 ₺ gecikti · Toplam alacak 677,50 ₺", Find<TextBlock>(window, "OverviewSummary").Text);

            foreach (var (index, id, balance) in new[] { (0, second, "547,50 ₺"), (2, first, "100,00 ₺") })
            {
                Click(OverdueRows(window)[index]);
                Pump(() => !vm.IsBusy && vm.IsAccountShown);
                Equal((id, balance, false), (vm.SelectedCustomer!.Id, Find<TextBlock>(window, "BalanceText").Text, Find<Control>(window, "Overview").IsEffectivelyVisible));
                Click(Find<Button>(window, "OverdueButton"));
                Pump(() => !vm.IsBusy && vm.IsOverviewShown);
                Equal((true, false), (Find<Control>(window, "Overview").IsEffectivelyVisible, Find<Control>(window, "AccountView").IsEffectivelyVisible));
            }
        }));

        test("Opening screen: a welcome without customers and a plain line when nobody is late", () => WithWindow((ledger, vm, window) =>
        {
            window.Show();
            Pump(() => vm.IsReady && !vm.IsBusy);
            var overview = Find<Control>(window, "Overview");
            Equal("Hoş geldiniz|Başlamak için soldaki “Yeni müşteri” düğmesine basın.", string.Join("|", Shown(overview)));
            var debt = ledger.AddDebt(ledger.AddCustomer("Ali", "05551234567"), 100, null, Today.AddDays(-60), Today);
            Refresh(vm);
            Equal("Geciken hesaplar|Geciken hesap yok.|Toplam alacak 100,00 ₺", string.Join("|", Shown(overview)));
            Equal("Geciken hesaplar", string.Join("|", Shown(Find<Button>(window, "OverdueButton"))));
            ledger.ChangeDueDate(debt, Today.AddDays(-1), "Deneme");
            Refresh(vm);
            Equal((false, 1), (Shown(overview).Contains("Geciken hesap yok."), OverdueRows(window).Count));
        }));
    }

    private static void Keyboard(Action<string, Action> test)
    {
        test("Keyboard: search, Enter, payment, Enter; pressed twice it records once, even behind a refresh", () => WithWindow((ledger, vm, window) =>
        {
            ledger.AddCustomer("Ali", "05551234567");
            var customer = ledger.AddCustomer("Bora", "05551234568");
            ledger.AddDebt(customer, 100, null, Today);
            window.Show();
            Pump(() => vm.IsReady && !vm.IsBusy);
            Press(window, PhysicalKey.K, RawInputModifiers.Control);
            Equal(true, Find<TextBox>(window, "CustomerSearchBox").IsFocused);
            window.KeyTextInput("bor");
            Press(window, PhysicalKey.Enter);
            Pump(() => !vm.IsBusy && vm.IsAccountShown);
            Equal(customer, vm.SelectedCustomer!.Id);

            var box = Find<TextBox>(window, "PaymentAmountBox");
            var paid = 0;
            foreach (var behindRefresh in new[] { false, true })
            {
                Find<Button>(window, "PaymentButton").Focus();
                Press(window, PhysicalKey.Enter);
                Pump(() => box.IsFocused);
                Equal((true, ""), (vm.IsPaymentFormOpen, vm.ErrorMessage));
                window.KeyTextInput("25,50");
                if (behindRefresh)
                {
                    // Both presses land while the save still waits for the refresh; the headless key helpers would let it finish in between.
                    var refresh = vm.RefreshInBackgroundAsync();
                    for (var i = 0; i < 2; i++) box.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter, Source = box });
                    Equal(false, refresh.IsCompleted);
                }
                else
                {
                    window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
                    window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
                }
                // The command stays running until the last press is done, also when that one waits for the database.
                Pump(() => !vm.IsBusy && vm.IsEntryClosed && !vm.SaveEntryCommand.IsRunning);
                Press(window, PhysicalKey.Enter);
                Pump(() => !vm.IsBusy && !vm.SaveEntryCommand.IsRunning);
                Equal(++paid, ledger.GetAccount(customer).Payments.Count);
                Equal((true, "", ""), (vm.IsEntryClosed, vm.NewPaymentAmount, vm.ErrorMessage));
            }
            Equal(49m, ledger.GetAccount(customer).Customer.Balance);
            Equal("25,50 ₺ ödeme kaydedildi. Kalan borç 49,00 ₺.", Find<TextBlock>(window, "InfoText").Text);
        }));

        test("Keyboard: a debt with description, Enter records once, Esc cancels without a trace", () => WithWindow((ledger, vm, window) =>
        {
            var customer = ledger.AddCustomer("Ali", "05551234567");
            ledger.AddDebt(customer, 100, null, Today);
            Open(vm, window, customer);
            void OpenForm(string button, string box)
            {
                Find<Button>(window, button).Focus();
                Press(window, PhysicalKey.Enter);
                Pump(() => Find<TextBox>(window, box).IsFocused);
            }
            foreach (var (button, box) in new[] { ("PaymentButton", "PaymentAmountBox"), ("DebtButton", "DebtAmountBox") })
            {
                OpenForm(button, box);
                window.KeyTextInput("30");
                Press(window, PhysicalKey.Escape);
                Equal((true, "", ""), (vm.IsEntryClosed, vm.NewPaymentAmount, vm.NewDebtAmount));
                Equal(true, Find<Button>(window, button).IsEffectivelyVisible);
                OpenForm(button, box);
                Equal("", Find<TextBox>(window, box).Text ?? "");
                Press(window, PhysicalKey.Escape);
            }
            Equal((1, 0), (ledger.GetAccount(customer).Debts.Count, ledger.GetAccount(customer).Payments.Count));

            OpenForm("DebtButton", "DebtAmountBox");
            window.KeyTextInput("1250,75");
            Press(window, PhysicalKey.Tab);
            Equal(true, Find<TextBox>(window, "DebtDescriptionBox").IsFocused);
            window.KeyTextInput("Şeker ve un");
            window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            Pump(() => !vm.IsBusy && vm.IsEntryClosed);
            Press(window, PhysicalKey.Enter);
            var debt = ledger.GetAccount(customer).Debts.Single(d => d.Description is not null);
            Equal((1250.75m, "Şeker ve un", Today, Today.AddDays(30)), (debt.Amount, debt.Description, debt.Date, debt.DueDate));
            Equal(2, ledger.GetAccount(customer).Debts.Count);
            Equal("1.250,75 ₺ borç yazıldı. Kalan borç 1.350,75 ₺.", Find<TextBlock>(window, "InfoText").Text);
        }));

        test("A refused amount keeps the form, its text and the focus, and explains inside the form", () => WithWindow((ledger, vm, window) =>
        {
            var customer = ledger.AddCustomer("Ali", "05551234567");
            ledger.AddDebt(customer, 100, "Ekmek", Today);
            Open(vm, window, customer);
            foreach (var (button, name, form, text) in new[]
            {
                ("PaymentButton", "PaymentAmountBox", "PaymentForm", "100,01"), ("PaymentButton", "PaymentAmountBox", "PaymentForm", "12.5"),
                ("DebtButton", "DebtAmountBox", "DebtForm", "12x"), ("DebtButton", "DebtAmountBox", "DebtForm", "1000000000")
            })
            {
                Click(Find<Button>(window, button));
                var box = Find<TextBox>(window, name);
                Pump(() => box.IsFocused);
                window.KeyTextInput(text);
                Press(window, PhysicalKey.Enter);
                Pump(() => !vm.IsBusy && vm.ErrorMessage != "" && box.IsFocused);
                Equal((text, text.Length, true), (box.Text, box.CaretIndex, Find<Control>(window, form).IsEffectivelyVisible));
                // Not repeated above the account as well.
                Equal((false, true), (Find<TextBlock>(window, "ErrorText").IsEffectivelyVisible, Shown(Find<Control>(window, form)).Contains(vm.ErrorMessage)));
                if (text == "100,01") Equal(TooMuch, vm.ErrorMessage);
                Press(window, PhysicalKey.Escape);
                Equal((true, ""), (vm.IsEntryClosed, vm.ErrorMessage));
            }
            Equal((1, 0), (ledger.GetAccount(customer).Debts.Count, ledger.GetAccount(customer).Payments.Count));

            // The corrected amount is saved from the same form.
            Click(Find<Button>(window, "PaymentButton"));
            Pump(() => Find<TextBox>(window, "PaymentAmountBox").IsFocused);
            window.KeyTextInput("1000");
            Press(window, PhysicalKey.Enter);
            Pump(() => !vm.IsBusy && vm.ErrorMessage != "" && Find<TextBox>(window, "PaymentAmountBox").IsFocused);
            Press(window, PhysicalKey.Backspace);
            Press(window, PhysicalKey.Enter);
            Pump(() => !vm.IsBusy && vm.IsEntryClosed);
            Equal((0m, ""), (ledger.GetAccount(customer).Customer.Balance, vm.ErrorMessage));
        }));
    }

    private static void Refreshing(Action<string, Action> test)
    {
        test("Timer refresh and a phone write leave a half filled form, its caret and the customer alone", () => WithWindow((ledger, vm, window) =>
        {
            ledger.AddCustomer("Ahmet", "05551234566");
            var customer = ledger.AddCustomer("Ali", "05551234567");
            ledger.AddDebt(customer, 100, "Ekmek", Today.AddDays(-3));
            var phone = new Ledger(ledger.DatabasePath);
            Open(vm, window, customer);
            var balance = 100m;
            foreach (var (button, name) in new[] { ("PaymentButton", "PaymentAmountBox"), ("DebtButton", "DebtDescriptionBox") })
            {
                Click(Find<Button>(window, button));
                var box = Find<TextBox>(window, name);
                Pump(() => Find<TextBox>(window, vm.IsPaymentFormOpen ? "PaymentAmountBox" : "DebtAmountBox").IsFocused);
                box.Focus();
                window.KeyTextInput("15");
                box.CaretIndex = 1;
                int lost = 0, closed = 0;
                box.LostFocus += (_, _) => lost++;
                void Watch(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
                { if (e.PropertyName is nameof(vm.OpenForm) or nameof(vm.IsAccountShown) && !vm.IsEntryFormShown) closed++; }
                vm.PropertyChanged += Watch;
                Refresh(vm);
                Equal(("15", 1, 0, 0), (box.Text, box.CaretIndex, lost, closed));
                // Written behind the desktop's back, as the phone does; the owner keeps typing while it loads.
                phone.AddDebt(customer, 7, "Telefondan", Today);
                balance += 7;
                var refresh = vm.RefreshInBackgroundAsync();
                window.KeyTextInput("2");
                Pump(() => refresh.IsCompleted);
                Equal(("125", 2, 0, 0, true), (box.Text, box.CaretIndex, lost, closed, box.IsFocused));
                Equal((customer, balance), (vm.SelectedCustomer!.Id, vm.TotalDebtOfSelectedCustomer));
                Equal(customer, (Find<ListBox>(window, "CustomerList").SelectedItem as CustomerSummary)?.Id);
                vm.PropertyChanged -= Watch;
                Press(window, PhysicalKey.Escape);
                Equal(true, vm.IsEntryClosed);
            }
        }));

        test("Changing the customer closes the form and clears drafts and the open-debts option", () => WithWindow((ledger, vm, window) =>
        {
            var customer = ledger.AddCustomer("Ali", "05551234567");
            var other = ledger.AddCustomer("Bora", "05551234568");
            foreach (var id in new[] { customer, other }) ledger.AddDebt(id, 100, "Ekmek", Today.AddDays(-9));
            Open(vm, window, customer);
            void Fill(bool payment)
            {
                vm.ShowOnlyOpenDebts = true;
                Click(Find<Button>(window, payment ? "PaymentButton" : "DebtButton"));
                Find<TextBox>(window, payment ? "PaymentAmountBox" : "DebtAmountBox").Text = "40";
                if (!payment) Find<TextBox>(window, "DebtDescriptionBox").Text = "Taslak";
                Find<CalendarDatePicker>(window, payment ? "PaymentDatePicker" : "DebtDatePicker").SelectedDate = Today.AddDays(-2);
                Dispatcher.UIThread.RunJobs();
                Equal(("40", Today.AddDays(-2)), payment ? (vm.NewPaymentAmount, vm.NewPaymentDate.Date) : (vm.NewDebtAmount, vm.NewDebtDate.Date));
            }
            void Clean()
            {
                Equal((true, false), (vm.IsEntryClosed, vm.ShowOnlyOpenDebts));
                Equal(("", "", ""), (vm.NewPaymentAmount, vm.NewDebtAmount, vm.NewDebtDescription));
                Equal((Today, Today, Today.AddDays(30)), (vm.NewPaymentDate.Date, vm.NewDebtDate.Date, vm.NewDebtDueDate.Date));
            }
            foreach (var payment in new[] { true, false })
            {
                Fill(payment);
                var from = vm.SelectedCustomer!.Id;
                Click(window.GetVisualDescendants().OfType<ListBoxItem>().Single(i => i.DataContext is CustomerSummary c && c.Id != from));
                Pump(() => !vm.IsBusy && vm.IsAccountShown && vm.SelectedCustomer?.Id != from);
                Clean();
            }
            Fill(true);
            Click(Find<Button>(window, "OverdueButton"));
            Pump(() => !vm.IsBusy && vm.IsOverviewShown);
            Clean();
            Equal(0, ledger.GetAccount(customer).Payments.Count + ledger.GetAccount(other).Payments.Count);
        }));
    }

    private static void Closing(Action<string, Action> test)
    {
        test("Closing a debt asks first and records exactly the confirmed amount or nothing", () => WithWindow((ledger, vm, window) =>
        {
            var customer = ledger.AddCustomer("Ayşe Demir", "05551234567");
            // Not the oldest: closing must reach the chosen debt, unlike a normal payment.
            var older = ledger.AddDebt(customer, 60, "Eski", Today.AddDays(-9));
            var debt = ledger.AddDebt(customer, 240, "Ekmek ve süt", Today.AddDays(-5));
            Open(vm, window, customer);
            Window Ask()
            {
                var more = Find<ItemsControl>(window, "MovementList").GetVisualDescendants().OfType<Button>()
                    .Single(b => b.IsEffectivelyVisible && b.DataContext is MovementRow { Debt: { } d } && d.Id == debt);
                more.Flyout!.ShowAt(more);
                Dispatcher.UIThread.RunJobs();
                var item = ((MenuFlyout)more.Flyout).Items.OfType<MenuItem>().Single(i => i.Header as string == "Bu borcu kapat…");
                Equal(true, item.IsVisible);
                item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                more.Flyout.Hide();
                Pump(() => window.OwnedWindows.Count == 1);
                return window.OwnedWindows[0];
            }
            Button Named(Window dialog, string content) => dialog.GetVisualDescendants().OfType<Button>().Single(b => b.Content as string == content);
            void Gone() => Pump(() => window.OwnedWindows.Count == 0 && !vm.IsBusy);

            var dialog = Ask();
            Equal(true, Shown(dialog).Any(t => t.Contains("Ayşe Demir") && t.Contains("Ekmek ve süt") && t.Contains("240,00 ₺")));
            Equal(true, Named(dialog, "Vazgeç").IsFocused);
            dialog.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            Gone();
            dialog = Ask();
            // Enter on the safe answer cancels as well.
            dialog.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            Gone();
            Click(Named(Ask(), "Vazgeç"));
            Gone();
            Equal(0, ledger.GetAccount(customer).Payments.Count);

            dialog = Ask();
            // 60 closes the older debt, 40 comes off the one being asked about.
            var partial = ledger.RecordPayment(customer, 100, DateTime.Now);
            Click(Named(dialog, "Ödemeyi kaydet"));
            Pump(() => window.OwnedWindows.Count == 0 && !vm.IsBusy && vm.ErrorMessage != "");
            Equal((1, true), (ledger.GetAccount(customer).Payments.Count, Find<TextBlock>(window, "ErrorText").IsEffectivelyVisible));

            ledger.ReversePayment(partial, "Deneme");
            Refresh(vm);
            Click(Named(Ask(), "Ödemeyi kaydet"));
            Pump(() => window.OwnedWindows.Count == 0 && !vm.IsBusy && vm.InfoMessage != "");
            var account = ledger.GetAccount(customer);
            Equal((240m, 60m, 0m), (account.Payments.Single(p => p.ReversedAt is null).Amount,
                account.Debts.Single(d => d.Id == older).Outstanding, account.Debts.Single(d => d.Id == debt).Outstanding));
            Equal(("240,00 ₺ ödeme kaydedildi. Kalan borç 60,00 ₺.", ""), (vm.InfoMessage, vm.ErrorMessage));
        }));
    }

    private static void Windows(Action<string, Action> test)
    {
        test("Customer window: shows the open customer, saves, explains errors inside and keeps an edit through a refresh", () => WithWindow((ledger, vm, window) =>
        {
            ledger.AddCustomer("Ahmet", "05551234566");
            var customer = ledger.AddCustomer("Bora", "05551234568");
            Open(vm, window, customer);
            var dialog = Dialog<CustomerWindow>(window, "DetailsMenuItem");
            var (name, phone, note) = (Find<TextBox>(dialog, "NameBox"), Find<TextBox>(dialog, "PhoneBox"), Find<TextBox>(dialog, "NoteBox"));
            Equal(("Bora", "05551234568", ""), (name.Text, phone.Text, note.Text ?? ""));
            note.Focus();
            dialog.KeyTextInput("Köşedeki ev");
            ledger.AddDebt(customer, 10, null, Today);
            Refresh(vm);
            Equal(("Köşedeki ev", true, 10m), (note.Text, note.IsFocused, vm.TotalDebtOfSelectedCustomer));
            phone.Text = "05551234566";
            Click(Find<Button>(dialog, "SaveButton"));
            Pump(() => !vm.IsBusy && vm.ErrorMessage != "");
            Equal(true, Shown(dialog).Contains("Bu telefon numarasıyla kayıtlı bir müşteri var."));
            Equal(("05551234566", "Köşedeki ev", null), (phone.Text, note.Text, ledger.GetAccount(customer).Customer.Note));
            phone.Text = "05551234569";
            name.Text = "Bora Kaya";
            Click(Find<Button>(dialog, "SaveButton"));
            Pump(() => !vm.IsBusy && vm.InfoMessage != "");
            var saved = ledger.GetAccount(customer).Customer;
            Equal(("Bora Kaya", "05551234569", "Köşedeki ev"), (saved.Name, saved.Phone, saved.Note));
            Equal((true, false), (Shown(dialog).Contains("Müşteri bilgileri güncellendi."), Shown(dialog).Contains("Bu telefon numarasıyla kayıtlı bir müşteri var.")));
            Equal("Bora Kaya", Find<TextBlock>(window, "AccountName").Text);
            // An edit left behind is not waiting there the next time.
            name.Text = "Yarım";
            dialog.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            Pump(() => window.OwnedWindows.Count == 0);
            Equal("Bora Kaya", Find<TextBox>(Dialog<CustomerWindow>(window, "DetailsMenuItem"), "NameBox").Text);
        }));

        test("Relatives window: links and unlinks, keeps the choice through a refresh and explains errors inside", () => WithWindow((ledger, vm, window) =>
        {
            var customer = ledger.AddCustomer("Ali", "05551234567");
            var other = ledger.AddCustomer("Bora", "05551234568");
            var gone = ledger.AddCustomer("Cem", "05551234569");
            ledger.AddDebt(customer, 10, null, Today);
            Open(vm, window, customer);
            var dialog = Dialog<RelativesWindow>(window, "RelativesMenuItem");
            var box = Find<ComboBox>(dialog, "RelativeBox");
            Equal((true, true), (Shown(dialog).Contains("Ali"), Shown(dialog).Contains("Bağlı yakın hesap yok.")));
            void Choose(int id) { box.SelectedItem = vm.AvailableRelativeOptions.Single(c => c.Id == id); Dispatcher.UIThread.RunJobs(); }
            Choose(other);
            ledger.AddDebt(other, 25, null, Today);
            Refresh(vm);
            Equal((other, 25m), ((box.SelectedItem as CustomerSummary)?.Id ?? 0, (box.SelectedItem as CustomerSummary)?.Balance ?? 0));
            Click(Find<Button>(dialog, "AddRelativeButton"));
            Pump(() => !vm.IsBusy && vm.Relatives.Count == 1);
            Equal(other, ledger.GetAccount(customer).Relatives.Single().Id);
            Equal(true, Shown(dialog).Contains("Aile toplamı: 35,00 ₺"));
            Choose(gone);
            ledger.ArchiveCustomer(gone);
            Click(Find<Button>(dialog, "AddRelativeButton"));
            Pump(() => !vm.IsBusy && vm.ErrorMessage != "");
            Equal((true, 1), (Shown(dialog).Contains("Müşteri bulunamadı."), ledger.GetAccount(customer).Relatives.Count));
            Click(Find<ItemsControl>(dialog, "RelativeList").GetVisualDescendants().OfType<Button>().Single());
            Pump(() => !vm.IsBusy && vm.Relatives.Count == 0);
            Equal((0, true), (ledger.GetAccount(customer).Relatives.Count, Shown(dialog).Contains("Aile toplamı: 10,00 ₺")));
        }));

        test("Statement window: names the customer, keeps chosen dates through a refresh, exports and explains errors inside", () => WithWindow((ledger, vm, window) =>
        {
            ledger.AddCustomer("Ahmet", "05551234566");
            var customer = ledger.AddCustomer("Bora", "05551234568");
            ledger.AddDebt(customer, 10, "Eski", Today.AddDays(-9));
            ledger.AddDebt(customer, 20, "Yeni", Today.AddDays(-2));
            Open(vm, window, customer);
            var dialog = Dialog<StatementWindow>(window, "StatementMenuItem");
            Equal(true, Shown(dialog).Contains("Bora"));
            var from = Find<CalendarDatePicker>(dialog, "FromPicker");
            Equal(Today, Find<CalendarDatePicker>(dialog, "ToPicker").SelectedDate);
            from.SelectedDate = Today.AddDays(-3);
            Dispatcher.UIThread.RunJobs();
            Refresh(vm);
            Equal((Today.AddDays(-3), Today.AddDays(-3)), (from.SelectedDate, vm.StatementFrom.Date));
            // The save picker is the system's own; the export behind it is called directly.
            void Export(string path) { var export = vm.ExportAsync(path, false); Pump(() => export.IsCompleted); }
            var folder = Path.GetDirectoryName(ledger.DatabasePath)!;
            Export(Path.Combine(folder, "yok", "ekstre.csv"));
            Equal(true, Shown(dialog).Any(t => t.StartsWith("Ekstre oluşturulamadı: ")));
            var file = Path.Combine(folder, "ekstre.csv");
            Export(file);
            Equal((false, true), (Shown(dialog).Any(t => t.StartsWith("Ekstre oluşturulamadı: ")), Shown(dialog).Contains("Ekstre kaydedildi: " + file)));
            var text = File.ReadAllText(file);
            Equal((true, false), (text.Contains("Yeni"), text.Contains("Eski")));
        }));
    }

    private static void Layout(Action<string, Action> test)
    {
        test("The account screen offers at most seven controls while its form is closed", () => WithWindow((ledger, vm, window) =>
        {
            var customer = ledger.AddCustomer("Ali", "05551234567");
            ledger.AddDebt(customer, 100, "Ekmek", Today.AddDays(-60));
            Open(vm, window, customer);
            List<Control> Controls() => window.GetVisualDescendants().OfType<Control>()
                .Where(c => c is Button or TextBox or ComboBox or CalendarDatePicker && c.IsEffectivelyVisible && c.TemplatedParent is null
                    && c.FindAncestorOfType<ItemsControl>() is null).ToList();
            var controls = Controls();
            if (controls.Count > 7) throw new Exception($"{controls.Count} controls: {string.Join(", ", controls.Select(c => c.Name ?? c.ToString()))}");
            // The count is only worth something while it really sees the controls.
            foreach (var name in new[] { "PaymentButton", "DebtButton", "AccountMenuButton", "CustomerSearchBox" })
                Equal(true, controls.Any(c => c.Name == name));
            Click(Find<Button>(window, "DebtButton"));
            Equal(4, Controls().Count(c => c is TextBox or CalendarDatePicker && c.Name != "CustomerSearchBox"));
        }));

        test("Long names and the largest amount: nothing on the account screen is cut or overlaps", () => WithWindow((ledger, vm, window) =>
        {
            var app = (PocketFull.UI.App)Application.Current!;
            var customer = ledger.AddCustomer("Abdurrahman Gazi Hacımüftüoğlu Karaosmanoğlu (Köşedeki Apartmanın Üçüncü Katı)", "05551234567");
            ledger.VoidDebt(ledger.AddDebt(customer, LedgerRules.MaxAmount, "Yanlış girilen toptan alım kaydı", Today.AddDays(-80)), "İki kez yazılmış, müşteriyle telefonda görüşülerek iptal edildi");
            ledger.AddDebt(customer, LedgerRules.MaxAmount, "Toptan alım ve uzun açıklamalı büyük sipariş kaydı, deterjan, yağ, şeker ve bakliyat", Today.AddDays(-400));
            ledger.ReversePayment(ledger.RecordPayment(customer, LedgerRules.MaxAmount, Today.AddDays(-5)), "Yanlış müşteriye yazılmış");
            ledger.RecordPayment(customer, 0.01m, Today.AddDays(-4));
            ledger.AddDebt(customer, 0.01m, null, Today);
            Open(vm, window, customer);
            Equal("999.999.999,99 ₺", Find<TextBlock>(window, "BalanceText").Text);
            var namesake = ledger.AddCustomer(ledger.GetAccount(customer).Customer.Name, "05551234568");
            ledger.AddDebt(namesake, LedgerRules.MaxAmount, "Toptan", Today.AddDays(-80));
            Refresh(vm);
            var phones = Find<ListBox>(window, "CustomerList").GetVisualDescendants().OfType<TextBlock>()
                .Where(t => t.IsEffectivelyVisible && t.Text is "05551234567" or "05551234568").ToList();
            Equal(2, phones.Count);
            var problems = new List<string>();
            try
            {
                foreach (var large in new[] { false, true })
                foreach (var (width, height) in new[] { (980d, 740d), (1200d, 900d) })
                foreach (var form in new[] { EntryForm.None, EntryForm.Payment, EntryForm.Debt })
                {
                    app.ChangeTextSize(large);
                    (window.Width, window.Height) = (width, height);
                    if (form == EntryForm.None) vm.CancelEntryCommand.Execute(null);
                    if (form == EntryForm.Payment) { vm.OpenPaymentFormCommand.Execute(null); vm.FillFullBalanceCommand.Execute(null); }
                    if (form == EntryForm.Debt) { vm.OpenDebtFormCommand.Execute(null); vm.NewDebtAmount = "999999999,99"; }
                    Render(window);
                    problems.AddRange(LayoutProblems(window).Select(p => $"{width}x{height} {(large ? "large" : "normal")} {form}: {p}"));
                }
            }
            finally { app.ChangeTextSize(false); }
            Equal("", string.Join("; ", problems));
        }));
    }

    private static void Recovery(Action<string, Action> test)
    {
        test("A failed load offers Yenile, which brings the account back", () => WithWindow((ledger, vm, window) =>
        {
            var customer = ledger.AddCustomer("Ali", "05551234567");
            ledger.AddDebt(customer, 100, null, Today);
            Open(vm, window, customer);
            void Sql(string command)
            {
                using var db = new Microsoft.Data.Sqlite.SqliteConnection("Data Source=" + ledger.DatabasePath);
                db.Open();
                using var c = db.CreateCommand();
                c.CommandText = command;
                c.ExecuteNonQuery();
            }
            Sql("ALTER TABLE Payments RENAME TO Hidden");
            Refresh(vm);
            var reload = Find<Button>(window, "ReloadButton");
            Equal((false, true, true), (vm.CanEdit, reload.IsEffectivelyVisible, Find<TextBlock>(window, "ErrorText").IsEffectivelyVisible));
            Equal((false, false), (Find<Control>(window, "AccountView").IsEffectivelyVisible, Find<Control>(window, "Overview").IsEffectivelyVisible));
            Sql("ALTER TABLE Hidden RENAME TO Payments");
            Click(reload);
            Pump(() => !vm.IsBusy && vm.IsAccountShown);
            Equal((customer, 100m, "", false), (vm.SelectedCustomer!.Id, vm.TotalDebtOfSelectedCustomer, vm.ErrorMessage, reload.IsEffectivelyVisible));
        }));

        test("Midnight moves the default dates of an open form, not a chosen one, and keeps the typed amount", () => WithWindow((ledger, vm, window) =>
        {
            var customer = ledger.AddCustomer("Ali", "05551234567");
            ledger.AddDebt(customer, 100, null, Today.AddDays(-9));
            Open(vm, window, customer);
            Click(Find<Button>(window, "PaymentButton"));
            Pump(() => Find<TextBox>(window, "PaymentAmountBox").IsFocused);
            window.KeyTextInput("40");
            var picker = Find<CalendarDatePicker>(window, "PaymentDatePicker");
            void NextDay(int day) { vm.RollEntryDates(Today.AddDays(day)); Dispatcher.UIThread.RunJobs(); }
            NextDay(1);
            Equal((Today.AddDays(1), "40", true), (picker.SelectedDate, vm.NewPaymentAmount, vm.IsPaymentFormOpen));
            picker.SelectedDate = Today.AddDays(-3);
            NextDay(2);
            Equal((Today.AddDays(-3), Today.AddDays(-3), true), (picker.SelectedDate, vm.NewPaymentDate.Date, Find<TextBox>(window, "PaymentAmountBox").IsFocused));
            Press(window, PhysicalKey.Enter);
            Pump(() => !vm.IsBusy && vm.IsEntryClosed);
            Equal(Today.AddDays(-3), ledger.GetAccount(customer).Payments.Single().Date);
        }));

        test("Removing an account with history is refused and the account stays open", () => WithWindow((ledger, vm, window) =>
        {
            var customer = ledger.AddCustomer("Ali", "05551234567");
            var empty = ledger.AddCustomer("Bora", "05551234568");
            ledger.SettleDebt(ledger.AddDebt(customer, 100, null, Today));
            void Remove()
            {
                Choose(window, "RemoveAccountMenuItem");
                Pump(() => window.OwnedWindows.Count == 1);
                Click(window.OwnedWindows[0].GetVisualDescendants().OfType<Button>().Single(b => b.Content as string == "Hesabı kaldır"));
                Pump(() => window.OwnedWindows.Count == 0 && !vm.IsBusy);
            }
            Open(vm, window, customer);
            Remove();
            Pump(() => vm.ErrorMessage != "");
            Equal(("İşlem geçmişi olan müşteri kaldırılamaz.", true, 2), (Find<TextBlock>(window, "ErrorText").Text, vm.IsAccountShown, vm.Customers.Count));
            Open(vm, window, empty);
            Remove();
            Pump(() => vm.IsOverviewShown);
            Equal((customer, ""), (ledger.GetCustomers().Single().Id, vm.ErrorMessage));
        }));

        test("Adding a customer from inside another account opens the new one, also behind a search", () => WithWindow((ledger, vm, window) =>
        {
            var customer = ledger.AddCustomer("Ali", "05551234567");
            ledger.AddDebt(customer, 100, null, Today);
            Open(vm, window, customer);
            vm.SearchText = "Ali";
            Click(Find<Button>(window, "NewCustomerButton"));
            var boxes = Find<Control>(window, "AddCustomerForm").GetVisualDescendants().OfType<TextBox>().ToList();
            boxes[0].Focus();
            window.KeyTextInput("Zeynep");
            boxes[1].Focus();
            window.KeyTextInput("05551234568");
            Press(window, PhysicalKey.Enter);
            Pump(() => !vm.IsBusy && vm.IsAccountShown && vm.SelectedCustomer?.Id != customer);
            Equal(("Zeynep", "", false, 0m), (Find<TextBlock>(window, "AccountName").Text, vm.SearchText, vm.IsAddCustomerOpen, vm.TotalDebtOfSelectedCustomer));
            Equal(2, ledger.GetCustomers().Count);
        }));

        test("A search that hides the open account keeps account, form and draft", () => WithWindow((ledger, vm, window) =>
        {
            var customer = ledger.AddCustomer("Ali", "05551234567");
            ledger.AddCustomer("Bora", "05551234568");
            ledger.AddDebt(customer, 100, null, Today);
            Open(vm, window, customer);
            var list = Find<ListBox>(window, "CustomerList");
            Click(Find<Button>(window, "PaymentButton"));
            Find<TextBox>(window, "PaymentAmountBox").Text = "40";
            Press(window, PhysicalKey.K, RawInputModifiers.Control);
            window.KeyTextInput("bora");
            Dispatcher.UIThread.RunJobs();
            Equal((false, true), (Find<Control>(window, "Overview").IsEffectivelyVisible, Find<Control>(window, "AccountView").IsEffectivelyVisible));
            Equal((customer, 100m, "40", true), (vm.SelectedCustomer!.Id, vm.TotalDebtOfSelectedCustomer, vm.NewPaymentAmount, vm.IsPaymentFormOpen));
            Equal(null, list.SelectedItem);
            Refresh(vm);
            Equal((customer, "40"), (vm.SelectedCustomer!.Id, vm.NewPaymentAmount));
            Press(window, PhysicalKey.Escape);
            Equal(("", true), (vm.SearchText, vm.IsPaymentFormOpen));
            Equal(customer, (list.SelectedItem as CustomerSummary)?.Id);
            // An account removed elsewhere still closes.
            var empty = ledger.AddCustomer("Cem", "05551234569");
            Refresh(vm);
            Open(vm, window, empty);
            ledger.ArchiveCustomer(empty);
            Refresh(vm);
            Equal((true, true), (vm.SelectedCustomer is null, vm.IsOverviewShown));
        }));
    }

    private static void Defects(Action<string, Action> test)
    {
        void Case(string name, Action<Ledger, MainWindowViewModel, MainWindow, int> body) => test(name, () => WithWindow((ledger, vm, window) =>
        {
            var customer = ledger.AddCustomer("Ali", "05551234567");
            ledger.AddCustomer("Bora", "05551234568");
            ledger.AddDebt(customer, 100, "Ekmek", Today.AddDays(-10));
            Open(vm, window, customer);
            body(ledger, vm, window, customer);
        }));
        void Form(MainWindow window, string button, string box, string text)
        {
            Click(Find<Button>(window, button));
            Pump(() => Find<TextBox>(window, box).IsFocused);
            window.KeyTextInput(text);
            Dispatcher.UIThread.RunJobs();
        }

        Case("Defect 1: the statement end follows the calendar", (ledger, vm, window, customer) =>
        {
            vm.RollEntryDates(Today.AddDays(1));
            Equal(Today.AddDays(1), vm.StatementTo.Date);
        });
        Case("Defect 2: an emptied date field shows the day that is saved", (ledger, vm, window, customer) =>
        {
            Form(window, "PaymentButton", "PaymentAmountBox", "10");
            var picker = Find<CalendarDatePicker>(window, "PaymentDatePicker");
            picker.SelectedDate = Today.AddDays(-4);
            Dispatcher.UIThread.RunJobs();
            picker.SelectedDate = null;
            Dispatcher.UIThread.RunJobs();
            Equal(Today.AddDays(-4), picker.SelectedDate);
            Click(Find<Button>(window, "SavePaymentButton"));
            Pump(() => !vm.IsBusy && vm.IsEntryClosed);
            Equal(Today.AddDays(-4), ledger.GetAccount(customer).Payments.Single().Date);
            // A chosen due date is not moved when the emptied debt date comes back.
            Click(Find<Button>(window, "DebtButton"));
            var (date, due) = (Find<CalendarDatePicker>(window, "DebtDatePicker"), Find<CalendarDatePicker>(window, "DueDatePicker"));
            due.SelectedDate = Today.AddDays(7);
            date.SelectedDate = null;
            Dispatcher.UIThread.RunJobs();
            Equal((Today, Today.AddDays(7), Today.AddDays(7)), (date.SelectedDate, due.SelectedDate, vm.NewDebtDueDate.Date));
            var statement = Dialog<StatementWindow>(window, "StatementMenuItem");
            var from = Find<CalendarDatePicker>(statement, "FromPicker");
            var shown = from.SelectedDate;
            from.SelectedDate = null;
            Dispatcher.UIThread.RunJobs();
            Equal((shown, shown), (from.SelectedDate, vm.StatementFrom.Date));
        });
        Case("Defect 2: a reopened form shows its date", (ledger, vm, window, customer) =>
        {
            Click(Find<Button>(window, "PaymentButton"));
            var picker = Find<CalendarDatePicker>(window, "PaymentDatePicker");
            picker.SelectedDate = null;
            Dispatcher.UIThread.RunJobs();
            Press(window, PhysicalKey.Escape);
            Click(Find<Button>(window, "PaymentButton"));
            Equal((Today, Today), (picker.SelectedDate, vm.NewPaymentDate.Date));
        });
        Case("Defect 3: renaming the customer behind a search keeps the account open", (ledger, vm, window, customer) =>
        {
            Press(window, PhysicalKey.K, RawInputModifiers.Control);
            window.KeyTextInput("ali");
            Press(window, PhysicalKey.Enter);
            Pump(() => !vm.IsBusy);
            var dialog = Dialog<CustomerWindow>(window, "DetailsMenuItem");
            Find<TextBox>(dialog, "NameBox").Text = "Mehmet";
            Click(Find<Button>(dialog, "SaveButton"));
            Pump(() => !vm.IsBusy && vm.InfoMessage != "");
            Equal((customer, "Mehmet"), (vm.SelectedCustomer?.Id ?? 0, Find<TextBox>(dialog, "NameBox").Text));
        });
        Case("Defect 4: Esc closes the calendar, not the form", (ledger, vm, window, customer) =>
        {
            Form(window, "PaymentButton", "PaymentAmountBox", "40");
            var picker = Find<CalendarDatePicker>(window, "PaymentDatePicker");
            Click(picker.GetVisualDescendants().OfType<Button>().First());
            Equal(true, picker.IsDropDownOpen);
            Press(window, PhysicalKey.Escape);
            Equal((false, true, "40"), (picker.IsDropDownOpen, vm.IsPaymentFormOpen, vm.NewPaymentAmount));
            var statement = Dialog<StatementWindow>(window, "StatementMenuItem");
            var from = Find<CalendarDatePicker>(statement, "FromPicker");
            Click(from.GetVisualDescendants().OfType<Button>().First());
            Press(statement, PhysicalKey.Escape);
            Equal((false, true), (from.IsDropDownOpen, statement.IsVisible));
        });
        Case("Defect 5: Esc in the new-customer form leaves the payment alone", (ledger, vm, window, customer) =>
        {
            Form(window, "PaymentButton", "PaymentAmountBox", "40");
            Click(Find<Button>(window, "NewCustomerButton"));
            Find<Control>(window, "AddCustomerForm").GetVisualDescendants().OfType<TextBox>().First().Focus();
            Press(window, PhysicalKey.Escape);
            Equal((false, true, "40"), (vm.IsAddCustomerOpen, vm.IsPaymentFormOpen, vm.NewPaymentAmount));
        });
        Case("Defect 9: a new-customer error is shown in its own form only", (ledger, vm, window, customer) =>
        {
            Form(window, "PaymentButton", "PaymentAmountBox", "40");
            Click(Find<Button>(window, "NewCustomerButton"));
            Find<Control>(window, "AddCustomerForm").GetVisualDescendants().OfType<TextBox>().First().Focus();
            window.KeyTextInput("Cem");
            Press(window, PhysicalKey.Enter);
            Pump(() => !vm.IsBusy && vm.NewCustomerError != "");
            Equal((true, false, 1), (Shown(Find<Control>(window, "AddCustomerForm")).Contains(vm.NewCustomerError),
                Shown(Find<Control>(window, "PaymentForm")).Contains(vm.NewCustomerError), Shown(window).Count(t => t == vm.NewCustomerError)));
            // The keyboard is back in that form, so Esc still closes it and not the payment.
            Press(window, PhysicalKey.Escape);
            Equal((false, true, "40"), (vm.IsAddCustomerOpen, vm.IsPaymentFormOpen, vm.NewPaymentAmount));
        });
        Case("Defect 6: a refused close shows the new amount", (ledger, vm, window, customer) =>
        {
            var row = vm.Debts.Single();
            Form(window, "PaymentButton", "PaymentAmountBox", "10");
            ledger.RecordPayment(customer, 40, DateTime.Now);
            var settle = vm.SettleDebtCommand.ExecuteAsync(row);
            Pump(() => settle.IsCompleted && !vm.IsBusy);
            Equal((60m, "10", true, true), (vm.TotalDebtOfSelectedCustomer, vm.NewPaymentAmount, vm.IsPaymentFormOpen, vm.ErrorMessage != ""));
        });
        Case("Defect 8: arrow keys walk through the customer list", (ledger, vm, window, customer) =>
        {
            window.GetVisualDescendants().OfType<ListBoxItem>().First().Focus();
            Press(window, PhysicalKey.ArrowDown);
            Pump(() => !vm.IsBusy && vm.IsAccountShown);
            Press(window, PhysicalKey.ArrowUp);
            Pump(() => !vm.IsBusy && vm.IsAccountShown);
            Equal(customer, vm.SelectedCustomer!.Id);
        });
        Case("Defect 10: a refused amount shows its message once", (ledger, vm, window, customer) =>
        {
            foreach (var (button, box) in new[] { ("DebtButton", "DebtAmountBox"), ("PaymentButton", "PaymentAmountBox") })
            {
                Form(window, button, box, button == "DebtButton" ? "12x" : "100,01");
                Press(window, PhysicalKey.Enter);
                Pump(() => !vm.IsBusy && vm.ErrorMessage != "");
                Equal((button, 1), (button, Shown(window).Count(t => t == vm.ErrorMessage)));
                var typed = Find<TextBox>(window, box);
                Pump(() => typed.IsFocused);
                window.KeyTextInput("1");
                Dispatcher.UIThread.RunJobs();
                Equal((button, ""), (button, vm.ErrorMessage));
                Press(window, PhysicalKey.Escape);
            }
        });
        Case("Defect 7: a day chosen before the first refresh of the morning stays", (ledger, vm, window, customer) =>
        {
            vm.RollEntryDates(Today.AddDays(-1)); // the app was left open yesterday
            Click(Find<Button>(window, "PaymentButton"));
            Find<CalendarDatePicker>(window, "PaymentDatePicker").SelectedDate = Today.AddDays(-1);
            Dispatcher.UIThread.RunJobs();
            Refresh(vm);
            Equal(Today.AddDays(-1), vm.NewPaymentDate.Date);
        });
        Case("Defect 12: the preview refuses a future day", (ledger, vm, window, customer) =>
            Equal(Message(() => ledger.RecordPayment(customer, 10, Today.AddDays(3))),
                Message(() => PaymentPreview.Lines(ledger.GetAccount(customer).Debts, 10, Today.AddDays(3)))));
        Case("Defect 11: an error of the customer window does not stay behind", (ledger, vm, window, customer) =>
        {
            var dialog = Dialog<CustomerWindow>(window, "DetailsMenuItem");
            Find<TextBox>(dialog, "PhoneBox").Text = "1";
            Click(Find<Button>(dialog, "SaveButton"));
            Pump(() => !vm.IsBusy && vm.ErrorMessage != "");
            dialog.Close();
            Pump(() => window.OwnedWindows.Count == 0);
            Equal(false, Find<TextBlock>(window, "ErrorText").IsEffectivelyVisible);
        });
        Case("Defect 13: Enter in the date field saves", (ledger, vm, window, customer) =>
        {
            Form(window, "PaymentButton", "PaymentAmountBox", "40");
            var picker = Find<CalendarDatePicker>(window, "PaymentDatePicker");
            var text = picker.GetVisualDescendants().OfType<TextBox>().First();
            text.Focus();
            picker.IsDropDownOpen = true;
            Dispatcher.UIThread.RunJobs();
            text.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter, Source = text });
            Pump(() => !vm.IsBusy);
            Equal(0, ledger.GetAccount(customer).Payments.Count);
            picker.IsDropDownOpen = false;
            text.Focus();
            text.Text = "yarın";
            Press(window, PhysicalKey.Enter);
            Pump(() => !vm.IsBusy);
            Equal((0, true), (ledger.GetAccount(customer).Payments.Count, vm.IsPaymentFormOpen));
            text.Focus();
            text.Text = Today.AddDays(-2).ToString("dd.MM.yyyy", Turkish);
            Press(window, PhysicalKey.Enter);
            Pump(() => !vm.IsBusy && vm.IsEntryClosed);
            Equal(Today.AddDays(-2), ledger.GetAccount(customer).Payments.Single().Date);
        });
    }

    internal static readonly System.Globalization.CultureInfo Turkish = System.Globalization.CultureInfo.GetCultureInfo("tr-TR");

    internal static T Find<T>(Window window, string name) where T : Control =>
        window.FindControl<T>(name) ?? throw new Exception(name + " is missing");

    internal static List<Button> OverdueRows(Window window) => Find<ItemsControl>(window, "OverdueList").GetVisualDescendants().OfType<Button>()
        .Where(b => b.IsEffectivelyVisible && b.DataContext is OverdueRow).ToList();

    internal static string TextOf(TextBlock block) => block.Inlines is { Count: > 0 } inlines
        ? string.Concat(inlines.OfType<Run>().Select(r => r.Text)) : block.Text ?? "";

    /// <summary>The texts a person can see, in screen order.</summary>
    internal static List<string> Shown(Visual root)
    {
        Dispatcher.UIThread.RunJobs();
        return root.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(TextOf).Where(t => t.Length > 0).ToList();
    }

    /// <summary>A real mouse click in the middle of a control that must be reachable.</summary>
    internal static void Click(Control control)
    {
        var top = TopLevel.GetTopLevel(control) ?? throw new Exception("The control is not on screen");
        Dispatcher.UIThread.RunJobs();
        control.BringIntoView();
        Render(top);
        if (!control.IsEffectivelyVisible || !control.IsEffectivelyEnabled) throw new Exception($"{control.Name ?? control.ToString()} cannot be clicked");
        var at = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), top)!.Value;
        top.MouseDown(at, MouseButton.Left);
        top.MouseUp(at, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
    }

    internal static void Press(Window window, PhysicalKey key, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        window.KeyPressQwerty(key, modifiers);
        window.KeyReleaseQwerty(key, modifiers);
        Dispatcher.UIThread.RunJobs();
    }

    internal static void Render(TopLevel top)
    {
        Dispatcher.UIThread.RunJobs();
        top.CaptureRenderedFrame()?.Dispose();
    }

    internal static FlyoutBase ShowMenu(Window window, string button)
    {
        var control = Find<Button>(window, button);
        control.Flyout!.ShowAt(control);
        Dispatcher.UIThread.RunJobs();
        return control.Flyout;
    }

    internal static void Choose(Window window, string item)
    {
        var menu = ShowMenu(window, "AccountMenuButton");
        Find<MenuItem>(window, item).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        menu.Hide();
        Dispatcher.UIThread.RunJobs();
    }

    internal static T Dialog<T>(Window window, string item) where T : Window
    {
        Choose(window, item);
        Pump(() => window.OwnedWindows.OfType<T>().Any());
        return window.OwnedWindows.OfType<T>().Single();
    }

    internal static void Refresh(MainWindowViewModel vm)
    {
        var refresh = vm.RefreshInBackgroundAsync();
        Pump(() => refresh.IsCompleted);
    }

    internal static void Open(MainWindowViewModel vm, MainWindow window, int customerId)
    {
        if (!window.IsVisible) window.Show();
        Pump(() => vm.IsReady && !vm.IsBusy);
        var open = vm.OpenAccountAsync(customerId);
        Pump(() => open.IsCompleted && !vm.IsBusy && vm.IsAccountShown);
    }

    /// <summary>Texts that lose a part without an ellipsis, and texts or controls lying on top of each other.</summary>
    internal static List<string> LayoutProblems(Window window)
    {
        var problems = new List<string>();
        var items = new List<(Control Control, Rect Shown, string Name)>();
        foreach (var control in window.GetVisualDescendants().OfType<Control>())
        {
            var text = control as TextBlock;
            if (!control.IsEffectivelyVisible || text is null && !(control is Button or TextBox or CalendarDatePicker && control.TemplatedParent is null)) continue;
            if (text is not null && TextOf(text).Length == 0) continue;
            var name = text is null ? control.Name ?? control.GetType().Name : $"“{TextOf(text)}”";
            var full = new Rect(control.Bounds.Size).TransformToAABB(control.TransformToVisual(window)!.Value);
            var shown = full;
            var scrolled = false;
            foreach (var parent in control.GetVisualAncestors().OfType<Control>().Where(p => p.ClipToBounds || p == window))
            {
                var clip = new Rect(parent.Bounds.Size).TransformToAABB(parent.TransformToVisual(window)!.Value);
                // Reached by scrolling, so only the sides count.
                scrolled |= parent is Avalonia.Controls.Presenters.ScrollContentPresenter;
                if (full.Left < clip.Left - 0.6 || full.Right > clip.Right + 0.6 || !scrolled && (full.Top < clip.Top - 0.6 || full.Bottom > clip.Bottom + 0.6))
                    problems.Add($"{name} is cut by {parent.Name ?? parent.GetType().Name}");
                shown = shown.Intersect(clip);
            }
            if (text is not null && text.TextTrimming == TextTrimming.None)
            {
                // Measured to the last painted pixel: blank space after the final letter is not a loss.
                var layout = text.TextLayout;
                var (width, height) = (layout.Width - Math.Max(0, layout.OverhangTrailing), layout.Height);
                if (width > text.Bounds.Width - text.Padding.Left - text.Padding.Right + 0.6 || height > text.Bounds.Height + 0.6)
                    problems.Add($"{name} needs {width:0.0}x{height:0.0}, has {text.Bounds.Width:0.0}x{text.Bounds.Height:0.0}");
            }
            if (shown.Width > 1 && shown.Height > 1) items.Add((control, shown, name));
        }
        for (var i = 0; i < items.Count; i++)
            for (var j = i + 1; j < items.Count; j++)
            {
                var (a, b) = (items[i], items[j]);
                if (a.Control.IsVisualAncestorOf(b.Control) || b.Control.IsVisualAncestorOf(a.Control)) continue;
                var common = a.Shown.Intersect(b.Shown);
                if (common.Width > 1 && common.Height > 1) problems.Add($"{a.Name} overlaps {b.Name}");
            }
        if (items.Count < 15) problems.Add("Too few texts were checked");
        return problems;
    }

    internal static string Message(Action action)
    {
        try { action(); } catch (ArgumentException e) { return e.Message; }
        throw new Exception("Expected a validation error");
    }

    internal static void Equal<T>(T expected, T actual)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual)) throw new Exception($"Expected {expected}, got {actual}");
    }

    internal static void WithLedger(Action<Ledger> body)
    {
        var directory = Path.Combine(Path.GetTempPath(), "pocketfull-simple-ui-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try { body(new Ledger(Path.Combine(directory, "ui.db"))); }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            Directory.Delete(directory, true);
        }
    }

    internal static void WithWindow(Action<Ledger, MainWindowViewModel, MainWindow> body) => WithLedger(ledger =>
    {
        var vm = new MainWindowViewModel(ledger);
        var window = new MainWindow { DataContext = vm };
        try { body(ledger, vm, window); }
        finally
        {
            foreach (var dialog in window.OwnedWindows.ToArray()) dialog.Close();
            window.Close();
            Pump(() => !vm.IsBusy);
        }
    });

    internal static void Pump(Func<bool> done)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        Dispatcher.UIThread.RunJobs();
        while (!done())
        {
            if (DateTime.UtcNow > deadline) throw new Exception("Desktop operation timed out");
            Thread.Sleep(5);
            Dispatcher.UIThread.RunJobs();
        }
        Dispatcher.UIThread.RunJobs();
    }
}

using System;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using PocketFull.UI.ViewModels;

namespace PocketFull.UI.Views;

public partial class MainWindow
{
    /// <summary>Runs a dialog with the refresh timer stopped, so the screen does not move underneath it.</summary>
    private async Task WithPausedRefreshAsync(Func<MainWindowViewModel, Task> dialog)
    {
        if (DataContext is not MainWindowViewModel vm) return;
        _refreshTimer.Stop();
        try { await dialog(vm); }
        finally { _refreshTimer.Start(); }
    }

    private static MovementRow? Row(object? sender) => (sender as Control)?.DataContext as MovementRow;

    private async void OnSettleClick(object? sender, RoutedEventArgs e)
    {
        if (Row(sender) is not { Debt: { } debt } row) return;
        await WithPausedRefreshAsync(async vm =>
        {
            if (await LedgerDialogs.ConfirmAsync(this, "Borcu kapat",
                    $"{vm.SelectedCustomer?.Name}\n{row.DateText} · {row.Title}\n\n" +
                    $"{MainWindowViewModel.Money(debt.Outstanding)} ödeme alındı olarak kaydedilecek.", "Ödemeyi kaydet"))
                await vm.SettleDebtCommand.ExecuteAsync(debt);
        });
    }

    private async void OnVoidDebtClick(object? sender, RoutedEventArgs e)
    {
        if (Row(sender) is not { Debt: { } debt } row) return;
        await WithPausedRefreshAsync(async vm =>
        {
            var result = await LedgerDialogs.ReasonAsync(this, $"{row.Title} ({MainWindowViewModel.Money(debt.Amount)}) borcunu iptal et");
            if (result.HasValue) await vm.VoidWithReasonAsync(debt.Id, result.Value.Reason);
        });
    }

    private async void OnReversePaymentClick(object? sender, RoutedEventArgs e)
    {
        if (Row(sender) is not { Payment: { } payment }) return;
        await WithPausedRefreshAsync(async vm =>
        {
            var result = await LedgerDialogs.ReasonAsync(this, $"{MainWindowViewModel.Money(payment.Amount)} ödemeyi geri al");
            if (result.HasValue) await vm.ReverseWithReasonAsync(payment.Id, result.Value.Reason);
        });
    }

    private async void OnChangeDueClick(object? sender, RoutedEventArgs e)
    {
        if (Row(sender) is not { Debt: { } debt } row) return;
        await WithPausedRefreshAsync(async vm =>
        {
            var result = await LedgerDialogs.ReasonAsync(this, $"{row.Title} ({MainWindowViewModel.Money(debt.Amount)}) vadesini değiştir", debt.DueDate);
            if (result?.Due is { } due) await vm.ChangeDueDateAsync(debt.Id, due, result.Value.Reason);
        });
    }

    private async void OnRemoveAccountClick(object? sender, RoutedEventArgs e) => await WithPausedRefreshAsync(async vm =>
    {
        if (vm.SelectedCustomer is not { } customer) return;
        if (await LedgerDialogs.ConfirmAsync(this, "Hesabı kaldır", $"{customer.Name} hesabı kaldırılsın mı?", "Hesabı kaldır"))
            await vm.ArchiveCustomerCommand.ExecuteAsync(customer);
    });

    private async void OnStatementClick(object? sender, RoutedEventArgs e) => await ShowAccountWindowAsync(_ => new StatementWindow());
    private async void OnDetailsClick(object? sender, RoutedEventArgs e) => await ShowAccountWindowAsync(vm =>
    {
        vm.ResetCustomerEditor();
        return new CustomerWindow();
    });
    private async void OnRelativesClick(object? sender, RoutedEventArgs e) => await ShowAccountWindowAsync(vm =>
    {
        vm.SelectedRelativeToAdd = null;
        return new RelativesWindow();
    });

    private Task ShowAccountWindowAsync(Func<MainWindowViewModel, Window> create) => WithPausedRefreshAsync(async vm =>
    {
        if (!vm.IsAccountShown) return;
        // Each window shows its own messages, starting clean.
        vm.ErrorMessage = "";
        vm.InfoMessage = "";
        var window = create(vm);
        window.DataContext = vm;
        await window.ShowDialog(this);
        // The window's messages leave with it; a failed load is about the whole screen and stays.
        if (!vm.IsReady) return;
        vm.ErrorMessage = "";
        vm.InfoMessage = "";
    });

    private async void OnBackupSettingsClick(object? sender, RoutedEventArgs e) => await WithPausedRefreshAsync(async vm =>
    {
        try { await vm.PauseAutomaticBackupsAsync(); await new BackupWindow(vm).ShowDialog(this); vm.UpdateBackupStatus(); }
        catch (Exception ex) { vm.ErrorMessage = "Yedek ayarları açılamadı: " + ex.Message; }
        finally { vm.ResumeAutomaticBackups(); }
    });

    private async void OnPhoneClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel vm) return;
        try { await new PhoneWindow(vm).ShowDialog(this); }
        catch (Exception ex) { vm.ErrorMessage = "Telefon penceresi açılamadı: " + ex.Message; }
    }
}

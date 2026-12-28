using System;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PocketFull.Core;
using PocketFull.Storage;

namespace PocketFull.UI.ViewModels;

public partial class MainWindowViewModel
{
    [ObservableProperty] private string editCustomerName = "";
    [ObservableProperty] private string editCustomerPhone = "";
    [ObservableProperty] private string editCustomerNote = "";
    [ObservableProperty] private DateTimeOffset statementFrom = new(DateTime.Today.AddDays(1 - DateTime.Today.Day));
    [ObservableProperty] private DateTimeOffset statementTo = new(DateTime.Today);
    private CustomerSummary? _editorSnapshot;

    private void ApplyCustomerEditor(CustomerSummary? customer)
    {
        // A periodic refresh must not overwrite an unsaved customer edit.
        if (_editorSnapshot is not null && _editorSnapshot.Id == customer?.Id && customer is not null &&
            (EditCustomerName != _editorSnapshot.Name || EditCustomerPhone != (_editorSnapshot.Phone ?? "") || EditCustomerNote != (_editorSnapshot.Note ?? ""))) return;
        _editorSnapshot = customer;
        EditCustomerName = customer?.Name ?? "";
        EditCustomerPhone = customer?.Phone ?? "";
        EditCustomerNote = customer?.Note ?? "";
    }

    [RelayCommand] private Task SaveCustomerAsync()
    {
        var customer = SelectedCustomer;var name = EditCustomerName;var phone = EditCustomerPhone;var note = EditCustomerNote;
        return customer is null ? Task.CompletedTask : MutateAsync(l => l.UpdateCustomer(customer.Id, name, phone, note),
            () => { _editorSnapshot = null; InfoMessage = "Müşteri bilgileri güncellendi."; });
    }

    /// <summary>Drops an edit that was left unsaved when the details window was closed.</summary>
    public void ResetCustomerEditor()
    {
        _editorSnapshot = null;
        ApplyCustomerEditor(_account?.Customer);
    }

    public string FamilyTotalText => Money(FamilyTotalDebt);

    private void ApplyDueDateHistory(AccountSummary? account)
    {
        DueDateHistory.Clear();
        foreach (var change in account?.DueDateChanges ?? [])
        {
            var debt = account!.Debts.FirstOrDefault(d => d.Id == change.DebtId);
            var name = debt is null ? "Borç" : debt.Description ?? $"{debt.Date:dd.MM.yyyy} tarihli borç";
            DueDateHistory.Add($"{name}: {change.OldDueDate:dd.MM.yyyy} → {change.NewDueDate:dd.MM.yyyy} · {change.ChangedAt:dd.MM.yyyy HH:mm} · {change.Reason}");
        }
    }

    public Task ChangeDueDateAsync(int debtId, DateTime due, string reason) => MutateAsync(l => l.ChangeDueDate(debtId,due,reason));
    public Task VoidWithReasonAsync(int debtId, string reason) => MutateAsync(l => l.VoidDebt(debtId, reason));
    public Task ReverseWithReasonAsync(int paymentId, string reason) => MutateAsync(l => l.ReversePayment(paymentId, reason));

    public async Task ExportAsync(string destination, bool pdf)
    {
        if (SelectedCustomer is null) return;
        var id=SelectedCustomer.Id;var from=StatementFrom.Date;var to=StatementTo.Date;
        if (!await BeginActionAsync()) return;
        IsBusy=true;ErrorMessage="";InfoMessage="";
        try
        {
            await Task.Run(() => {
                var statement=_ledger!.GetStatement(id,from,to);
                // Save picker owns overwrite confirmation; avoid partially replacing a previous export.
                var bytes=pdf ? StatementExport.Pdf(statement) : System.Text.Encoding.UTF8.GetBytes(StatementExport.Csv(statement));
                var temp=destination+"."+Guid.NewGuid().ToString("N")+".tmp";
                try { File.WriteAllBytes(temp,bytes);File.Move(temp,destination,true); } finally {if(File.Exists(temp))File.Delete(temp);}
            });
            InfoMessage="Ekstre kaydedildi: "+destination;
        }
        catch(Exception ex){ErrorMessage="Ekstre oluşturulamadı: "+ex.Message;}
        finally{IsBusy=false;}
    }

    public async Task RestoreAsync(string source)
    {
        var phone = _phone;
        if (phone is not null) await phone.PauseAsync();
        try
        {
            await MutateAsync(l => DatabaseRecovery.Restore(l.DatabasePath,source),
                () => InfoMessage="Yedek geri yüklendi. Önceki defterin güvenlik kopyası korundu.");
        }
        finally { phone?.Resume(); }
    }
}

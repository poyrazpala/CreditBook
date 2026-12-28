using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PocketFull.Core;

namespace PocketFull.UI.ViewModels;

public enum EntryForm { None, Payment, Debt }

/// <summary>The two entry forms of an account: collecting a payment and writing a debt.</summary>
public partial class MainWindowViewModel
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPaymentFormOpen), nameof(IsDebtFormOpen), nameof(IsEntryClosed),
        nameof(IsEntryFormShown), nameof(IsTopErrorShown))]
    private EntryForm openForm;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(PaymentPreviewSegments))] private string newPaymentAmount = "";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(PaymentPreviewSegments))] private DateTimeOffset newPaymentDate = DateTimeOffset.Now;
    [ObservableProperty] private string newDebtAmount = "";
    [ObservableProperty] private string newDebtDescription = "";
    [ObservableProperty] private DateTimeOffset newDebtDate = DateTimeOffset.Now;
    [ObservableProperty] private DateTimeOffset newDebtDueDate = DateTimeOffset.Now.AddDays(30);

    public bool IsPaymentFormOpen => OpenForm == EntryForm.Payment;
    public bool IsDebtFormOpen => OpenForm == EntryForm.Debt;
    public bool IsEntryClosed => OpenForm == EntryForm.None;
    public bool IsEntryFormShown => IsAccountShown && !IsEntryClosed;
    public bool HasDebt => TotalDebtOfSelectedCustomer > 0;

    /// <summary>What the typed payment would close; an amount that cannot be taken says why.</summary>
    public IReadOnlyList<TextSegment> PaymentPreviewSegments
    {
        get
        {
            if (_account is null || string.IsNullOrWhiteSpace(NewPaymentAmount)) return [];
            try
            {
                return PaymentPreview.Segments(PaymentPreview.Lines(_account.Debts,
                    LedgerRules.ParseAmount(NewPaymentAmount), NewPaymentDate.Date));
            }
            // Once saving has refused with the same words, the error line says it alone.
            catch (ArgumentException ex) { return ex.Message == ErrorMessage ? [] : [new TextSegment(ex.Message)]; }
        }
    }

    // Changing any field of a form means the error about the old values is over.
    partial void OnNewPaymentAmountChanged(string value) => ClearFormError();
    partial void OnNewDebtAmountChanged(string value) => ClearFormError();
    partial void OnNewDebtDescriptionChanged(string value) => ClearFormError();
    partial void OnNewPaymentDateChanged(DateTimeOffset oldValue, DateTimeOffset newValue)
    {
        if (oldValue.Date != newValue.Date) ClearFormError();
    }
    partial void OnNewDebtDueDateChanged(DateTimeOffset oldValue, DateTimeOffset newValue)
    {
        if (oldValue.Date != newValue.Date) ClearFormError();
    }
    partial void OnNewDebtDateChanged(DateTimeOffset oldValue, DateTimeOffset newValue)
    {
        if (oldValue.Date == newValue.Date) return;
        NewDebtDueDate = newValue.AddDays(30);
        ClearFormError();
    }

    private void ClearFormError()
    {
        if (IsReady && IsEntryFormShown) ErrorMessage = "";
    }

    private DateTime _entryDay = DateTime.Today;

    /// <summary>Entry dates left at their default follow the calendar while the app stays open overnight.</summary>
    internal void RollEntryDates(DateTime today)
    {
        if (today.Date == _entryDay) return;
        var now = new DateTimeOffset(today);
        if (NewPaymentDate.Date == _entryDay) NewPaymentDate = now;
        if (NewDebtDate.Date == _entryDay && NewDebtDueDate.Date == _entryDay.AddDays(30)) NewDebtDate = now;
        if (StatementTo.Date == _entryDay) StatementTo = now;
        _entryDay = today.Date;
    }

    private int? _draftCustomerId;

    /// <summary>A half-typed entry never follows to another customer.</summary>
    private void ApplyEntryDrafts(int? customerId)
    {
        if (customerId == _draftCustomerId) return;
        _draftCustomerId = customerId;
        ClearEntry();
        ShowOnlyOpenDebts = false;
    }

    private void ClearEntry()
    {
        OpenForm = EntryForm.None;
        ClearPaymentDraft();
        ClearDebtDraft();
    }

    private void ClearPaymentDraft()
    {
        NewPaymentAmount = "";
        NewPaymentDate = DateTimeOffset.Now;
    }

    private void ClearDebtDraft()
    {
        NewDebtAmount = "";
        NewDebtDescription = "";
        NewDebtDate = DateTimeOffset.Now;
        NewDebtDueDate = NewDebtDate.AddDays(30);
    }

    private void OpenEntry(EntryForm form)
    {
        // Otherwise a day chosen before the first refresh of the morning would count as yesterday's default.
        RollEntryDates(DateTime.Today);
        ErrorMessage = "";
        InfoMessage = "";
        ClearEntry();
        OpenForm = form;
    }

    [RelayCommand] private void OpenPaymentForm() => OpenEntry(EntryForm.Payment);
    [RelayCommand] private void OpenDebtForm() => OpenEntry(EntryForm.Debt);
    [RelayCommand] private void CancelEntry()
    {
        ClearEntry();
        if (IsReady) ErrorMessage = "";
    }

    [RelayCommand] private void FillFullBalance()
    {
        var culture = CultureInfo.GetCultureInfo("tr-TR");
        NewPaymentAmount = TotalDebtOfSelectedCustomer.ToString("F2", culture).Replace(".", "");
    }

    [RelayCommand] private Task SaveEntryAsync() => OpenForm switch
    {
        EntryForm.Payment => RecordPaymentCommand.ExecuteAsync(null),
        EntryForm.Debt => AddDebtCommand.ExecuteAsync(null),
        _ => Task.CompletedTask
    };

    [RelayCommand] private Task AddDebtAsync()
    {
        var customer = SelectedCustomer; var amount = NewDebtAmount; var description = NewDebtDescription; var date = NewDebtDate.Date;
        var due = NewDebtDueDate.Date;
        decimal added = 0;
        return customer is null ? Task.CompletedTask : MutateAsync(
            l => l.AddDebt(customer.Id, added = LedgerRules.ParseAmount(amount), description, date, due),
            () => { OpenForm = EntryForm.None; ClearDebtDraft(); },
            () => $"{Money(added)} borç yazıldı. {BalanceSentence()}");
    }

    [RelayCommand] private Task RecordPaymentAsync()
    {
        var customer = SelectedCustomer; var amount = NewPaymentAmount; var day = NewPaymentDate.Date;
        decimal paid = 0;
        return customer is null ? Task.CompletedTask : MutateAsync(
            l => l.RecordPayment(customer.Id, paid = LedgerRules.ParseAmount(amount), LedgerRules.PaymentDate(day, DateTime.Now)),
            () => { OpenForm = EntryForm.None; ClearPaymentDraft(); },
            () => $"{Money(paid)} ödeme kaydedildi. {BalanceSentence()}");
    }

    /// <summary>Collects exactly the amount that was on screen when the close was confirmed.</summary>
    [RelayCommand] private Task SettleDebtAsync(DebtItemViewModel? item) => item is null ? Task.CompletedTask : MutateAsync(
        l => l.SettleDebt(item.Id, item.Outstanding), null,
        () => $"{Money(item.Outstanding)} ödeme kaydedildi. {BalanceSentence()}");

    private string BalanceSentence() => HasDebt ? $"Kalan borç {Money(TotalDebtOfSelectedCustomer)}." : "Borcu kalmadı.";
}

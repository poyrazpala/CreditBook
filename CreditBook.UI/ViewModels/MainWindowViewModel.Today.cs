using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CreditBook.Core;

namespace CreditBook.UI.ViewModels;

public sealed record TodayRow(int CustomerId, string Name, string? Phone, string Amount, string When);

/// <summary>Today screen, entry-date buttons, collection preview and search cursor.</summary>
public partial class MainWindowViewModel
{
    public ObservableCollection<TodayRow> TodayOverdue { get; } = new();
    public ObservableCollection<TodayRow> TodayDueSoon { get; } = new();
    [ObservableProperty] private bool isTodayVisible = true;
    [ObservableProperty] private string todayTitle = "";
    [ObservableProperty] private decimal todayOverdueTotal;
    [ObservableProperty] private decimal todayDueSoonTotal;
    [ObservableProperty] private string todayDueTodayText = "";
    [ObservableProperty] private decimal collectedToday;
    [ObservableProperty] private string collectionCountText = "";
    public bool HasNoCustomers => AllCustomerCount == 0;
    public bool HasNoTodayOverdue => TodayOverdue.Count == 0;
    public bool HasNoTodayDueSoon => TodayDueSoon.Count == 0;

    private void ApplyToday(TodaySummary today)
    {
        var culture = CultureInfo.GetCultureInfo("tr-TR");
        TodayTitle = DateTime.Today.ToString("d MMMM yyyy, dddd", culture);
        string Money(decimal amount) => amount.ToString("N2", culture) + " ₺";
        string After(int days) => days == 0 ? "Bugün" : days == 1 ? "Yarın" : $"{days} gün sonra";
        TodayOverdue.Clear();
        foreach (var a in today.Overdue)
            TodayOverdue.Add(new(a.CustomerId, a.Name, a.Phone, Money(a.Amount), $"en eskisi {a.Days} gün · {a.Count} borç"));
        TodayDueSoon.Clear();
        foreach (var a in today.DueSoon)
        {
            // A sum over several days must not read as if all of it were due on the nearest one.
            var mixed = a.LastDays != a.Days;
            var when = !mixed ? After(a.Days) + (a.Count > 1 ? $" · {a.Count} borç" : "")
                : a.Days == 0 ? "Bugün " + Money(a.TodayAmount)
                : $"en yakını {After(a.Days).ToLower(culture)} · {a.Count} borç";
            TodayDueSoon.Add(new(a.CustomerId, a.Name, a.Phone, mixed ? "7 günde " + Money(a.Amount) : Money(a.Amount), when));
        }
        TodayOverdueTotal = today.Overdue.Sum(a => a.Amount);
        TodayDueSoonTotal = today.DueSoon.Sum(a => a.Amount);
        var dueToday = today.DueSoon.Where(a => a.TodayAmount > 0).ToList();
        TodayDueTodayText = dueToday.Count == 0 ? "Bugün vadesi gelen yok"
            : $"Bugün {Money(dueToday.Sum(a => a.TodayAmount))} · {dueToday.Count} hesap";
        CollectedToday = today.CollectedToday;
        CollectionCountText = $"{today.CollectionCount} tahsilat";
        OnPropertyChanged(nameof(HasNoCustomers));
        OnPropertyChanged(nameof(HasNoTodayOverdue));
        OnPropertyChanged(nameof(HasNoTodayDueSoon));
    }

    [RelayCommand] private void ShowToday()
    {
        if (!IsBusy) SelectedCustomer = null;
    }

    /// <summary>The load started by the latest selection.</summary>
    internal Task SelectionLoad { get; private set; } = Task.CompletedTask;

    /// <summary>Opens an account, clearing the search and quick filter only if they hide it.</summary>
    internal async Task OpenAccountAsync(int customerId)
    {
        if (IsBusy) return;
        if (SelectedCustomer?.Id != customerId)
        {
            if (Customers.All(c => c.Id != customerId))
            {
                CustomerQuickFilter = "Tümü";
                SearchText = "";
            }
            var match = Customers.FirstOrDefault(c => c.Id == customerId);
            if (match is null) return;
            SelectedCustomer = match;
        }
        await SelectionLoad;
    }

    // ----- Search cursor: arrows move it, Enter opens it; nothing loads while moving. -----
    [ObservableProperty] private int searchCursorId;

    private void KeepSearchCursor()
    {
        if (Customers.All(c => c.Id != SearchCursorId))
            SearchCursorId = SearchText.Trim().Length > 0 ? Customers.FirstOrDefault()?.Id ?? 0 : 0;
    }

    internal void MoveSearchCursor(int step)
    {
        if (Customers.Count == 0) return;
        var index = Customers.Select(c => c.Id).ToList().IndexOf(SearchCursorId);
        if (index < 0) index = SelectedCustomer is null ? -1 : Customers.IndexOf(SelectedCustomer);
        SearchCursorId = Customers[Math.Clamp(index + step, 0, Customers.Count - 1)].Id;
    }

    // ----- Entry dates: Bugün / Dün / Başka gün -----
    [ObservableProperty] private bool isPaymentOtherDay;
    [ObservableProperty] private bool isDebtOtherDay;

    public bool IsPaymentToday => !IsPaymentOtherDay && NewPaymentDate.Date == DateTime.Today;
    public bool IsPaymentYesterday => !IsPaymentOtherDay && NewPaymentDate.Date == DateTime.Today.AddDays(-1);
    public bool ShowPaymentCalendar => !IsPaymentToday && !IsPaymentYesterday;
    public bool IsDebtToday => !IsDebtOtherDay && NewDebtDate.Date == DateTime.Today;
    public bool IsDebtYesterday => !IsDebtOtherDay && NewDebtDate.Date == DateTime.Today.AddDays(-1);
    public bool ShowDebtCalendar => !IsDebtToday && !IsDebtYesterday;

    public DateTime? PaymentDay
    {
        get => NewPaymentDate.Date;
        set { if (value is { } day && day.Date != NewPaymentDate.Date) NewPaymentDate = new DateTimeOffset(day.Date); }
    }
    public DateTime? DebtDay
    {
        get => NewDebtDate.Date;
        set { if (value is { } day && day.Date != NewDebtDate.Date) NewDebtDate = new DateTimeOffset(day.Date); }
    }
    public DateTime? DebtDueDay
    {
        get => NewDebtDueDate.Date;
        set { if (value is { } day && day.Date != NewDebtDueDate.Date) NewDebtDueDate = new DateTimeOffset(day.Date); }
    }

    [RelayCommand] private void SetPaymentDay(string? choice)
    {
        IsPaymentOtherDay = choice == "Başka";
        if (!IsPaymentOtherDay) NewPaymentDate = DateTimeOffset.Now.AddDays(choice == "Dün" ? -1 : 0);
    }
    [RelayCommand] private void SetDebtDay(string? choice)
    {
        IsDebtOtherDay = choice == "Başka";
        if (!IsDebtOtherDay) NewDebtDate = DateTimeOffset.Now.AddDays(choice == "Dün" ? -1 : 0);
    }

    partial void OnIsPaymentOtherDayChanged(bool value) => NotifyPaymentDay();
    partial void OnIsDebtOtherDayChanged(bool value) => NotifyDebtDay();
    partial void OnNewPaymentDateChanged(DateTimeOffset value) { NotifyPaymentDay(); UpdatePaymentPreview(); }
    partial void OnNewDebtDueDateChanged(DateTimeOffset value) => OnPropertyChanged(nameof(DebtDueDay));

    private void NotifyPaymentDay()
    {
        foreach (var name in new[] { nameof(IsPaymentToday), nameof(IsPaymentYesterday), nameof(ShowPaymentCalendar), nameof(PaymentDay) })
            OnPropertyChanged(name);
    }
    private void NotifyDebtDay()
    {
        foreach (var name in new[] { nameof(IsDebtToday), nameof(IsDebtYesterday), nameof(ShowDebtCalendar), nameof(DebtDay) })
            OnPropertyChanged(name);
    }

    // ----- Collection preview -----
    private IReadOnlyList<DebtSummary> _openAccountDebts = [];
    private int _draftCustomerId;
    [ObservableProperty] private string paymentPreviewText = "";
    [ObservableProperty] private IReadOnlyList<TextSegment> paymentPreviewSegments = [];

    partial void OnNewPaymentAmountChanged(string value) => UpdatePaymentPreview();

    private void UpdatePaymentPreview()
    {
        PaymentPreviewText = "";
        PaymentPreviewSegments = [];
        var culture = CultureInfo.GetCultureInfo("tr-TR");
        if (_openAccountDebts.Count == 0 || !decimal.TryParse(NewPaymentAmount.Trim(),
                NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign, culture, out var amount) || amount <= 0) return;
        try
        {
            var lines = PaymentPreview.Lines(_openAccountDebts, amount, NewPaymentDate.Date);
            PaymentPreviewSegments = PaymentPreview.Segments(lines);
            PaymentPreviewText = PaymentPreview.Describe(lines);
        }
        catch (ArgumentException ex) { PaymentPreviewSegments = [new(ex.Message)]; PaymentPreviewText = ex.Message; }
    }

    /// <summary>A half-typed entry belongs to the account it was typed for and never follows to another.</summary>
    private void ApplyAccountDrafts(AccountSummary? account)
    {
        _openAccountDebts = account?.Debts ?? [];
        if (account is not null && account.Customer.Id != _draftCustomerId)
        {
            if (_draftCustomerId != 0)
            {
                NewPaymentAmount = ""; NewDebtAmount = ""; NewDebtDescription = "";
                IsPaymentOtherDay = false; NewPaymentDate = DateTimeOffset.Now;
            }
            _draftCustomerId = account.Customer.Id;
        }
        UpdatePaymentPreview();
    }
}

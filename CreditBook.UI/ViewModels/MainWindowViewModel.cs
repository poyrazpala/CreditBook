using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using CreditBook.Phone;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CreditBook.Core;
using CreditBook.Storage;

namespace CreditBook.UI.ViewModels;

public partial class MainWindowViewModel : ViewModelBase
{
    private readonly Func<Ledger> _createLedger;
    private Ledger? _ledger;
    private bool _loadingSelection;
    private List<CustomerSummary> _allCustomers = new();
    private List<DebtItemViewModel> _allDebts = new();
    public ObservableCollection<CustomerSummary> Customers { get; } = new();
    public ObservableCollection<CustomerSummary> Relatives { get; } = new();
    public ObservableCollection<CustomerSummary> AvailableRelativeOptions { get; } = new();
    public ObservableCollection<DebtItemViewModel> Debts { get; } = new();
    public ObservableCollection<PaymentItemViewModel> Payments { get; } = new();
    public ObservableCollection<string> Notifications { get; } = new();
    public ObservableCollection<OverdueSummary> OverdueItems { get; } = new();

    [ObservableProperty] private CustomerSummary? selectedCustomer;
    [ObservableProperty] private CustomerSummary? selectedRelativeToAdd;
    [ObservableProperty] private string searchText = "";
    [ObservableProperty] private string newCustomerName = "";
    [ObservableProperty] private string newCustomerPhone = "";
    [ObservableProperty] private string newDebtAmount = "";
    [ObservableProperty] private string newDebtDescription = "";
    [ObservableProperty] private DateTimeOffset newDebtDate = DateTimeOffset.Now;
    [ObservableProperty] private string newPaymentAmount = "";
    [ObservableProperty] private DateTimeOffset newPaymentDate = DateTimeOffset.Now;
    [ObservableProperty] private decimal totalDebtOfSelectedCustomer;
    [ObservableProperty] private decimal familyTotalDebt;
    [ObservableProperty] private string errorMessage = "";
    [ObservableProperty] private string infoMessage = "";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(CanEdit))] private bool isBusy;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(CanEdit))] private bool isReady;
    [ObservableProperty] private bool isNotificationPanelOpen;

    // Calm-ledger micro summaries and quick UI state.
    [ObservableProperty] private decimal totalReceivables;
    [ObservableProperty] private decimal totalOverdueAmount;
    [ObservableProperty] private int allCustomerCount;
    [ObservableProperty] private int indebtedCustomerCount;
    [ObservableProperty] private int overdueCustomerCount;
    [ObservableProperty] private string customerQuickFilter = "Tümü";
    [ObservableProperty] private bool isAddCustomerOpen;
    [ObservableProperty] private bool isPaymentMode = true;
    [ObservableProperty] private bool isDateFilterOpen;
    // Names are not unique; overdue state is always matched by customer id.
    [ObservableProperty] private HashSet<int> overdueCustomerIds = new();
    [ObservableProperty] private int overdueVersion;

    public bool CanEdit => !IsBusy && IsReady;
    public bool IsDebtMode => !IsPaymentMode;
    public bool HasSelectedCustomer => SelectedCustomer is not null;
    public string RelativesSummaryText => Relatives.Count == 0 ? "Yakın hesap bağlı değil" : $"{Relatives.Count} yakın hesap";
    public bool SelectedCustomerHasLowScore => SelectedCustomer is { Score: < 50 };
    public int NotificationCount => Notifications.Count;

    public MainWindowViewModel(Ledger ledger) : this(() => ledger, false) { }
    public MainWindowViewModel(Func<Ledger> createLedger, bool enableBackups = true,
        Func<Ledger, CreditBook.Storage.Backup.BackupService>? backupFactory = null,
        Func<Ledger, PhoneServer>? phoneFactory = null)
    { _createLedger = createLedger; _enableBackups = enableBackups; _backupFactory = backupFactory; _phoneFactory = phoneFactory; }
    public Task InitializeAsync() => RefreshAsync();

    partial void OnSearchTextChanged(string value) { SearchCursorId = 0; ApplyFilter(); }
    partial void OnCustomerQuickFilterChanged(string value) => ApplyFilter();
    partial void OnIsPaymentModeChanged(bool value) => OnPropertyChanged(nameof(IsDebtMode));
    partial void OnSelectedCustomerChanged(CustomerSummary? value)
    {
        OnPropertyChanged(nameof(HasSelectedCustomer));
        if (!_loadingSelection && !IsBusy)
        {
            // A back-dated collection must not carry over to the next customer.
            NewPaymentDate = DateTimeOffset.Now;
            IsPaymentOtherDay = false;
            ApplyAccount(null);
            SelectionLoad = RefreshAsync();
        }
    }

    private DateTime _entryDay = DateTime.Today;

    /// <summary>Entry dates left at their default follow the calendar while the app stays open overnight.</summary>
    internal void RollEntryDates(DateTime today)
    {
        if (today.Date == _entryDay) return;
        var now = new DateTimeOffset(today);
        if (NewPaymentDate.Date == _entryDay) NewPaymentDate = now;
        if (NewDebtDate.Date == _entryDay && NewDebtDueDate.Date == _entryDay.AddDays(30)) NewDebtDate = now;
        _entryDay = today.Date;
    }

    private void ApplyFilter()
    {
        _loadingSelection = true;
        try
        {
            var id = SelectedCustomer?.Id;
            Customers.Clear();
            var text = SearchText.Trim();
            IEnumerable<CustomerSummary> filtered = _allCustomers;
            filtered = CustomerQuickFilter switch
            {
                "Borçlu" => filtered.Where(c => c.Balance > 0),
                "Geciken" => filtered.Where(c => OverdueCustomerIds.Contains(c.Id)),
                _ => filtered
            };
            filtered = filtered.Where(c => text.Length == 0
                || c.Name.Contains(text, StringComparison.CurrentCultureIgnoreCase)
                || (c.Phone?.Contains(text) ?? false));
            filtered = CustomerSort == "Bakiye (yüksekten)" ? filtered.OrderByDescending(c => c.Balance).ThenBy(c => c.Name)
                : CustomerSort == "Bakiye (düşükten)" ? filtered.OrderBy(c => c.Balance).ThenBy(c => c.Name) : filtered.OrderBy(c => c.Name);
            foreach (var customer in filtered) Customers.Add(customer);
            SelectedCustomer = Customers.FirstOrDefault(c => c.Id == id);
            if (SelectedCustomer is null) ApplyAccount(null);
            KeepSearchCursor();
        }
        finally { _loadingSelection = false; }
    }

    [RelayCommand]
    public async Task RefreshAsync()
    {
        if (IsBusy) return;
        IsBusy = true;
        // A running background load finishes first and, seeing IsBusy, shows nothing.
        await WaitForBackgroundRefreshAsync();
        ErrorMessage = "";
        RollEntryDates(DateTime.Today);
        try { await LoadAsync(SelectedCustomer?.Id); IsReady = true; ScheduleBackup(); }
        catch (Exception ex) { ShowLoadFailure(ex); }
        finally { IsBusy = false; }
        if (IsReady && !_phoneStartAttempted) await StartPhoneIfEnabledAsync();
    }

    private void ShowLoadFailure(Exception ex)
    {
        IsReady = false;
        ApplyAccount(null);
        ErrorMessage = "Kayıtlar yüklenemedi. Yenile ile tekrar deneyin: " + ex.Message;
    }

    private Task<LedgerState> ReadStateAsync(int? preferredId) => Task.Run(() =>
    {
        _ledger ??= _createLedger();
        var customers = _ledger.GetCustomers();
        var id = customers.FirstOrDefault(c => c.Id == preferredId)?.Id;
        return new LedgerState(customers, id.HasValue ? _ledger.GetAccount(id.Value) : null, _ledger.GetOverdue(), _ledger.GetToday());
    });

    private async Task LoadAsync(int? preferredId) => ApplyState(await ReadStateAsync(preferredId), keepSelection: false);

    private sealed record LedgerState(IReadOnlyList<CustomerSummary> Customers, AccountSummary? Account, IReadOnlyList<OverdueSummary> Overdue, TodaySummary Today);

    private void ApplyState(LedgerState state, bool keepSelection)
    {
        _allCustomers = state.Customers.ToList();

        // Refresh the calm-ledger summaries before the list filter so "Geciken" is accurate.
        Notifications.Clear();
        OverdueItems.Clear();
        foreach (var n in state.Overdue)
        {
            Notifications.Add($"{n.CustomerName}: {n.Outstanding:N2} ₺ kalan borcun vadesi geçti (borç: {n.Date:dd.MM.yyyy}).");
            OverdueItems.Add(n);
        }
        OverdueCustomerIds = state.Overdue.Select(n => n.CustomerId).ToHashSet();
        OverdueVersion++;
        TotalReceivables = _allCustomers.Sum(c => c.Balance);
        TotalOverdueAmount = state.Overdue.Sum(n => n.Outstanding);
        AllCustomerCount = _allCustomers.Count;
        IndebtedCustomerCount = _allCustomers.Count(c => c.Balance > 0);
        OverdueCustomerCount = OverdueCustomerIds.Count;
        OnPropertyChanged(nameof(NotificationCount));
        ApplyToday(state.Today);

        // A phone write can move the open account out of the quick filter; keep it open with its drafts.
        if (keepSelection && state.Account is { } open && CustomerQuickFilter switch
        {
            "Borçlu" => open.Customer.Balance <= 0,
            "Geciken" => !OverdueCustomerIds.Contains(open.Customer.Id),
            _ => false
        }) CustomerQuickFilter = "Tümü";

        _loadingSelection = true;
        try
        {
            ApplyFilter();
            SelectedCustomer = Customers.FirstOrDefault(c => c.Id == state.Account?.Customer.Id);
            ApplyAccount(SelectedCustomer is null ? null : state.Account);
        }
        finally { _loadingSelection = false; }
    }

    private void ApplyAccount(AccountSummary? account)
    {
        Debts.Clear(); Payments.Clear(); Relatives.Clear(); AvailableRelativeOptions.Clear();
        TotalDebtOfSelectedCustomer = account?.Customer.Balance ?? 0;
        FamilyTotalDebt = account?.FamilyBalance ?? 0;
        if (account is not null)
        {
            _allDebts = account.Debts.Select(d => new DebtItemViewModel(d)).ToList();
            ApplyDebtFilter();
            foreach (var p in account.Payments) Payments.Add(new PaymentItemViewModel(p));
            foreach (var r in account.Relatives) Relatives.Add(r);
            foreach (var c in _allCustomers.Where(c => c.Id != account.Customer.Id && !account.Relatives.Any(r => r.Id == c.Id)))
                AvailableRelativeOptions.Add(c);
        }
        else _allDebts.Clear();
        DueDateHistory.Clear();
        if (account is not null)
            foreach (var change in account.DueDateChanges)
                DueDateHistory.Add($"Borç #{change.DebtId}: {change.OldDueDate:dd.MM.yyyy} → {change.NewDueDate:dd.MM.yyyy} · {change.ChangedAt:dd.MM.yyyy HH:mm} · {change.Reason}");
        ApplyCustomerEditor(account?.Customer);
        SelectedRelativeToAdd = null;
        OnPropertyChanged(nameof(SelectedCustomerHasLowScore));
        OnPropertyChanged(nameof(RelativesSummaryText));
        OnPropertyChanged(nameof(HasSelectedCustomer));
        // Stays false while a chosen account is still loading, so the screen does not flash.
        IsTodayVisible = account is null && SelectedCustomer is null;
        ApplyAccountDrafts(account);
    }

    private async Task MutateAsync(Action<Ledger> action, Action? onSuccess = null)
    {
        if (!await BeginActionAsync()) return;
        IsBusy = true; ErrorMessage = ""; InfoMessage = "";
        var selectedId = SelectedCustomer?.Id;
        try
        {
            await Task.Run(() => action(_ledger!));
            onSuccess?.Invoke();
            await LoadAsync(selectedId);
            ScheduleBackup();
        }
        catch (ArgumentException ex) { ErrorMessage = ex.Message; }
        catch (Exception ex)
        {
            IsReady = false;
            ApplyAccount(null);
            ErrorMessage = "İşlem durumu doğrulanamadı. Yeniden işlem girmeden önce Yenile ile kayıtları kontrol edin: " + ex.Message;
        }
        finally { IsBusy = false; }
    }

    [RelayCommand] private async Task AddCustomerAsync()
    {
        var name = NewCustomerName; var phone = NewCustomerPhone;
        var fromToday = SelectedCustomer is null;
        var added = 0;
        await MutateAsync(l => added = l.AddCustomer(name, phone), () =>
        {
            NewCustomerName = ""; NewCustomerPhone = ""; IsAddCustomerOpen = false;
        });
        // From the Today screen the new account opens, ready for its first debt.
        if (fromToday && added != 0) await OpenAccountAsync(added);
    }
    [RelayCommand] private Task ArchiveCustomerAsync(CustomerSummary? customer) => customer is null
        ? Task.CompletedTask : MutateAsync(l => l.ArchiveCustomer(customer.Id));
    [RelayCommand] private Task AddRelativeAsync()
    {
        var customer = SelectedCustomer; var relative = SelectedRelativeToAdd;
        return customer is null || relative is null ? Task.CompletedTask : MutateAsync(l => l.LinkRelative(customer.Id, relative.Id));
    }
    [RelayCommand] private Task RemoveRelativeAsync(CustomerSummary? relative)
    {
        var customer = SelectedCustomer;
        return customer is null || relative is null ? Task.CompletedTask : MutateAsync(l => l.UnlinkRelative(customer.Id, relative.Id));
    }
    [RelayCommand] private Task AddDebtAsync()
    {
        var customer = SelectedCustomer; var amount = NewDebtAmount; var description = NewDebtDescription; var date = NewDebtDate.Date;
        var due = NewDebtDueDate.Date;
        return customer is null ? Task.CompletedTask : MutateAsync(l => l.AddDebt(customer.Id, LedgerRules.ParseAmount(amount), description, date, due),
            () => { NewDebtAmount = ""; NewDebtDescription = ""; IsDebtOtherDay = false; NewDebtDate = DateTimeOffset.Now; NewDebtDueDate = NewDebtDate.AddDays(30); });
    }
    [RelayCommand] private Task RecordPaymentAsync()
    {
        var customer = SelectedCustomer; var amount = NewPaymentAmount; var day = NewPaymentDate.Date;
        return customer is null ? Task.CompletedTask : MutateAsync(l => l.RecordPayment(customer.Id, LedgerRules.ParseAmount(amount), LedgerRules.PaymentDate(day, DateTime.Now)),
            () => { NewPaymentAmount = ""; IsPaymentOtherDay = false; NewPaymentDate = DateTimeOffset.Now; });
    }
    [RelayCommand] private Task SettleDebtAsync(DebtItemViewModel? item) => item is null ? Task.CompletedTask : MutateAsync(l => l.SettleDebt(item.Id, item.Outstanding));
    [ObservableProperty] private string operationReason = "";
    [RelayCommand] private Task VoidDebtAsync(DebtItemViewModel? item) => item is null ? Task.CompletedTask : MutateAsync(l => l.VoidDebt(item.Id, OperationReason), () => OperationReason = "");
    [RelayCommand] private Task ReversePaymentAsync(PaymentItemViewModel? item) => item is null ? Task.CompletedTask : MutateAsync(l => l.ReversePayment(item.Id, OperationReason), () => OperationReason = "");
    [RelayCommand] private void ToggleNotificationPanel() => IsNotificationPanelOpen = !IsNotificationPanelOpen;
    public Task BackupAsync(string destination) => MutateAsync(l => l.Backup(destination), () => InfoMessage = "Yedek alındı: " + destination);

    // Quick sidebar and command-strip actions.
    [RelayCommand] private void SetCustomerQuickFilter(string? filter)
    {
        if (!string.IsNullOrWhiteSpace(filter)) CustomerQuickFilter = filter;
    }

    [RelayCommand] private void SetPaymentMode() => IsPaymentMode = true;
    [RelayCommand] private void SetDebtMode() => IsPaymentMode = false;
    [RelayCommand] private void ToggleDateFilter() => IsDateFilterOpen = !IsDateFilterOpen;
    [RelayCommand] private void ToggleAddCustomer() => IsAddCustomerOpen = !IsAddCustomerOpen;
    [RelayCommand] private void CancelAddCustomer()
    {
        IsAddCustomerOpen = false; NewCustomerName = ""; NewCustomerPhone = "";
    }

    [RelayCommand] private void SetDebtFilter(string? filter)
    {
        if (!string.IsNullOrWhiteSpace(filter)) DebtFilter = filter;
    }

    [RelayCommand] private void FillFullBalance()
    {
        var culture = CultureInfo.GetCultureInfo("tr-TR");
        NewPaymentAmount = TotalDebtOfSelectedCustomer.ToString("F2", culture).Replace(".", "");
    }

    [RelayCommand] private void AddQuickAmount(string? delta)
    {
        var culture = CultureInfo.GetCultureInfo("tr-TR");
        var current = decimal.TryParse(NewPaymentAmount.Trim(),
            NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign, culture, out var parsed) ? parsed : 0m;
        if (decimal.TryParse(delta, NumberStyles.Number, CultureInfo.InvariantCulture, out var increment))
            NewPaymentAmount = (current + increment).ToString("F2", culture).Replace(".", "");
    }

    [RelayCommand] private void SelectOverdueCustomer(OverdueSummary? overdue)
    {
        if (overdue is null) return;
        IsNotificationPanelOpen = false;
        if (!string.Equals(CustomerQuickFilter, "Tümü", StringComparison.Ordinal)) CustomerQuickFilter = "Tümü";
        if (SearchText.Length > 0) SearchText = "";
        var match = Customers.FirstOrDefault(c => c.Id == overdue.CustomerId);
        if (match is not null) SelectedCustomer = match;
    }
}

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using PocketFull.Phone;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PocketFull.Core;
using PocketFull.Storage;

namespace PocketFull.UI.ViewModels;

public enum CustomerOrder { Name, Balance }

public partial class MainWindowViewModel : ViewModelBase
{
    private readonly Func<Ledger> _createLedger;
    private Ledger? _ledger;
    private bool _loadingSelection;
    private List<CustomerSummary> _allCustomers = new();
    public ObservableCollection<CustomerSummary> Customers { get; } = new();
    public ObservableCollection<CustomerSummary> Relatives { get; } = new();
    public ObservableCollection<CustomerSummary> AvailableRelativeOptions { get; } = new();
    public ObservableCollection<DebtItemViewModel> Debts { get; } = new();
    public ObservableCollection<PaymentItemViewModel> Payments { get; } = new();

    [ObservableProperty] private CustomerSummary? selectedCustomer;
    [ObservableProperty] private CustomerSummary? selectedRelativeToAdd;
    [ObservableProperty] private string searchText = "";
    [ObservableProperty] private CustomerOrder customerSort = CustomerOrder.Name;
    [ObservableProperty] private string newCustomerName = "";
    [ObservableProperty] private string newCustomerPhone = "";
    /// <summary>Why the new customer was refused, shown inside that form.</summary>
    [ObservableProperty] private string newCustomerError = "";
    [ObservableProperty] private decimal totalDebtOfSelectedCustomer;
    [ObservableProperty] private decimal familyTotalDebt;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(IsTopErrorShown), nameof(IsReloadOffered), nameof(PaymentPreviewSegments))]
    private string errorMessage = "";
    [ObservableProperty] private string infoMessage = "";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(CanEdit), nameof(IsReloadOffered))] private bool isBusy;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(CanEdit), nameof(IsReloadOffered), nameof(IsOverviewShown))]
    private bool isReady;
    [ObservableProperty] private bool isAddCustomerOpen;
    // Names are not unique; per-customer marks are always matched by id.
    [ObservableProperty] private HashSet<int> overdueCustomerIds = new();
    [ObservableProperty] private HashSet<int> sharedNameIds = new();
    [ObservableProperty] private int marksVersion;

    public bool CanEdit => !IsBusy && IsReady;
    /// <summary>The account on screen is loaded; false while another one is still on its way.</summary>
    public bool IsAccountShown => _account is not null;
    public bool IsReloadOffered => !IsReady && !IsBusy && ErrorMessage.Length > 0;
    /// <summary>While an entry form is open the error is shown inside it, next to the typed text.</summary>
    public bool IsTopErrorShown => ErrorMessage.Length > 0 && !IsEntryFormShown;
    public bool SelectedCustomerHasLowScore => SelectedCustomer is { Score: < 50 };

    public MainWindowViewModel(Ledger ledger) : this(() => ledger, false) { }
    public MainWindowViewModel(Func<Ledger> createLedger, bool enableBackups = true,
        Func<Ledger, PocketFull.Storage.Backup.BackupService>? backupFactory = null,
        Func<Ledger, PhoneServer>? phoneFactory = null)
    { _createLedger = createLedger; _enableBackups = enableBackups; _backupFactory = backupFactory; _phoneFactory = phoneFactory; }
    public Task InitializeAsync() => RefreshAsync();

    /// <summary>The load started by the last change of customer.</summary>
    internal Task SelectionLoad { get; private set; } = Task.CompletedTask;

    partial void OnSearchTextChanged(string value) => ApplyFilter();
    partial void OnCustomerSortChanged(CustomerOrder value) => ApplyFilter();
    /// <summary>The row highlighted in the list; a search may hide the open account, which stays open.</summary>
    public CustomerSummary? ListedCustomer
    {
        get => Customers.FirstOrDefault(c => c.Id == SelectedCustomer?.Id);
        // The list reports null while it is filtered or rebuilt; only a choice opens an account.
        set
        {
            if (!_loadingSelection && value is not null && value.Id != SelectedCustomer?.Id) SelectedCustomer = value;
        }
    }

    partial void OnSelectedCustomerChanged(CustomerSummary? value)
    {
        OnPropertyChanged(nameof(ListedCustomer));
        if (!_loadingSelection && !IsBusy)
        {
            InfoMessage = "";
            ApplyAccount(null);
            SelectionLoad = RefreshAsync();
        }
    }

    /// <summary>Opens an account from outside the list, clearing a search that would hide it.</summary>
    public async Task OpenAccountAsync(int customerId)
    {
        if (SelectedCustomer?.Id == customerId) return;
        if (Customers.All(c => c.Id != customerId)) SearchText = "";
        if (Customers.FirstOrDefault(c => c.Id == customerId) is not { } customer) return;
        SelectedCustomer = customer;
        await SelectionLoad;
    }

    [RelayCommand] private void ShowOverview() => SelectedCustomer = null;

    private void ApplyFilter()
    {
        var wasLoading = _loadingSelection;
        _loadingSelection = true;
        try
        {
            var text = SearchText.Trim();
            var filtered = _allCustomers.Where(c => text.Length == 0
                || c.Name.Contains(text, StringComparison.CurrentCultureIgnoreCase)
                || (c.Phone?.Contains(text) ?? false));
            filtered = CustomerSort == CustomerOrder.Balance
                ? filtered.OrderByDescending(c => c.Balance).ThenBy(c => c.Name) : filtered.OrderBy(c => c.Name);
            Replace(Customers, filtered.ToList());
            OnPropertyChanged(nameof(ListedCustomer));
        }
        finally { _loadingSelection = wasLoading; }
    }

    /// <summary>Leaves an unchanged list alone, so that a refresh does not move the keyboard or close a menu.</summary>
    private static void Replace<T>(ObservableCollection<T> target, IReadOnlyList<T> items)
    {
        if (target.SequenceEqual(items)) return;
        target.Clear();
        foreach (var item in items) target.Add(item);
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
        return new LedgerState(customers, id.HasValue ? _ledger.GetAccount(id.Value) : null, _ledger.GetOverdue());
    });

    private async Task LoadAsync(int? preferredId) => ApplyState(await ReadStateAsync(preferredId));

    private sealed record LedgerState(IReadOnlyList<CustomerSummary> Customers, AccountSummary? Account, IReadOnlyList<OverdueSummary> Overdue);

    private void ApplyState(LedgerState state)
    {
        _allCustomers = state.Customers.ToList();
        OverdueCustomerIds = state.Overdue.Select(n => n.CustomerId).ToHashSet();
        SharedNameIds = _allCustomers.GroupBy(c => c.Name.Trim(), StringComparer.CurrentCultureIgnoreCase)
            .Where(g => g.Count() > 1).SelectMany(g => g.Select(c => c.Id)).ToHashSet();
        MarksVersion++;
        ApplyOverview(state.Overdue);

        _loadingSelection = true;
        try
        {
            ApplyFilter();
            SelectedCustomer = _allCustomers.FirstOrDefault(c => c.Id == state.Account?.Customer.Id);
            ApplyAccount(state.Account);
        }
        finally { _loadingSelection = false; }
    }

    private AccountSummary? _account;

    private void ApplyAccount(AccountSummary? account)
    {
        _account = account;
        ApplyEntryDrafts(SelectedCustomer?.Id);
        var relativeToAdd = SelectedRelativeToAdd?.Id;
        Debts.Clear(); Payments.Clear();
        TotalDebtOfSelectedCustomer = account?.Customer.Balance ?? 0;
        FamilyTotalDebt = account?.FamilyBalance ?? 0;
        if (account is not null)
        {
            foreach (var debt in account.Debts.OrderByDescending(d => d.Date).ThenByDescending(d => d.Id))
                Debts.Add(new DebtItemViewModel(debt));
            foreach (var payment in account.Payments) Payments.Add(new PaymentItemViewModel(payment));
        }
        Replace(Relatives, account?.Relatives ?? []);
        Replace(AvailableRelativeOptions, account is null ? [] : _allCustomers
            .Where(c => c.Id != account.Customer.Id && account.Relatives.All(r => r.Id != c.Id)).ToList());
        // A refresh keeps the choice waiting in the relatives window.
        SelectedRelativeToAdd = AvailableRelativeOptions.FirstOrDefault(c => c.Id == relativeToAdd);
        ApplyDueDateHistory(account);
        ApplyCustomerEditor(account?.Customer);
        ApplyMovements();
        NotifyAccount();
    }

    private void NotifyAccount()
    {
        foreach (var name in new[] { nameof(IsAccountShown), nameof(IsOverviewShown), nameof(SelectedCustomerHasLowScore),
            nameof(HasDebt), nameof(HasOverdueAmount), nameof(OverdueText), nameof(IsEntryFormShown), nameof(IsTopErrorShown),
            nameof(PaymentPreviewSegments), nameof(FamilyTotalText) })
            OnPropertyChanged(name);
    }

    private async Task MutateAsync(Action<Ledger> action, Action? onSuccess = null, Func<string>? report = null,
        Action<string>? refused = null)
    {
        if (!await BeginActionAsync()) return;
        IsBusy = true; ErrorMessage = ""; InfoMessage = "";
        var selectedId = SelectedCustomer?.Id;
        try
        {
            await Task.Run(() => action(_ledger!));
            onSuccess?.Invoke();
            await LoadAsync(selectedId);
            if (report is not null) InfoMessage = report();
            ScheduleBackup();
        }
        catch (ArgumentException ex)
        {
            // What was on screen may be out of date; typed text stays because the customer does.
            try
            {
                await LoadAsync(selectedId);
                if (refused is null) ErrorMessage = ex.Message;
                else refused(ex.Message);
            }
            catch (Exception load) { ShowLoadFailure(load); }
        }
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
        var added = 0;
        NewCustomerError = "";
        await MutateAsync(l => added = l.AddCustomer(name, phone), () =>
        {
            NewCustomerName = ""; NewCustomerPhone = ""; IsAddCustomerOpen = false;
        }, refused: message => NewCustomerError = message);
        if (added != 0) await OpenAccountAsync(added);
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
    public Task BackupAsync(string destination) => MutateAsync(l => l.Backup(destination), () => InfoMessage = "Yedek alındı: " + destination);

    [RelayCommand] private void ToggleAddCustomer() => IsAddCustomerOpen = !IsAddCustomerOpen;
    [RelayCommand] private void CancelAddCustomer()
    {
        IsAddCustomerOpen = false; NewCustomerName = ""; NewCustomerPhone = ""; NewCustomerError = "";
    }
    partial void OnNewCustomerNameChanged(string value) => NewCustomerError = "";
    partial void OnNewCustomerPhoneChanged(string value) => NewCustomerError = "";

    internal static string Money(decimal amount) => amount.ToString("N2", CultureInfo.GetCultureInfo("tr-TR")) + " ₺";
}

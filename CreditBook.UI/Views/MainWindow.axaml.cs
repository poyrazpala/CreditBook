using System;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using CreditBook.UI.ViewModels;

namespace CreditBook.UI.Views;

public partial class MainWindow : Window
{
    private MainWindowViewModel? _viewModel;
    private bool _refocusAmount;
    private readonly DispatcherTimer _refreshTimer = new() { Interval = TimeSpan.FromMinutes(1) };
    public MainWindow()
    {
        InitializeComponent();
        if (Application.Current is App app)
        {
            ThemeSelector.SelectedIndex = (int)app.CurrentAppearance;
            TextSizeSelector.SelectedIndex = app.LargeText ? 1 : 0;
        }
        // Tunnelled, so the arrows and Enter are seen before the text box uses them.
        CustomerSearchBox.AddHandler(KeyDownEvent, OnSearchKeyDown, RoutingStrategies.Tunnel);
        Opened += async (_, _) =>
        {
            if (DataContext is MainWindowViewModel vm) await vm.InitializeAsync();
            _refreshTimer.Start();
        };
        _refreshTimer.Tick += async (_, _) =>
        {
            if (DataContext is MainWindowViewModel vm) await vm.RefreshInBackgroundAsync();
        };
        Closed += (_, _) => _refreshTimer.Stop();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled) return;

        // Ctrl+K on Windows/Linux, ⌘K on macOS.
        if (e.Key == Key.K && (e.KeyModifiers.HasFlag(KeyModifiers.Control) || e.KeyModifiers.HasFlag(KeyModifiers.Meta)))
        {
            FocusSearch();
            e.Handled = true;
            return;
        }
        if (e.Key == Key.Escape && DataContext is MainWindowViewModel vm)
        {
            if (vm.IsAddCustomerOpen) vm.IsAddCustomerOpen = false;
            else if (vm.IsNotificationPanelOpen) vm.IsNotificationPanelOpen = false;
            else return;
            e.Handled = true;
        }
    }

    private async void OnSearchKeyDown(object? sender, KeyEventArgs e)
    {
        if (DataContext is not MainWindowViewModel vm) return;
        if (e.Key is Key.Down or Key.Up)
        {
            e.Handled = true;
            vm.MoveSearchCursor(e.Key == Key.Down ? 1 : -1);
            var index = vm.Customers.Select(c => c.Id).ToList().IndexOf(vm.SearchCursorId);
            if (index >= 0) CustomerList.ScrollIntoView(index);
        }
        else if (e.Key == Key.Enter && vm.SearchCursorId != 0)
        {
            e.Handled = true;
            await OpenForCollectionAsync(vm, vm.SearchCursorId);
        }
    }

    private async void OnTodayRowClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel vm && sender is Control { DataContext: TodayRow row })
            await OpenForCollectionAsync(vm, row.CustomerId);
    }

    private async Task OpenForCollectionAsync(MainWindowViewModel vm, int customerId)
    {
        await vm.OpenAccountAsync(customerId);
        if (vm.SelectedCustomer?.Id != customerId || !vm.CanEdit) return;
        vm.IsPaymentMode = true;
        // The amount box exists on screen only after the account view has been laid out.
        Dispatcher.UIThread.Post(() => PaymentAmountBox.Focus(), DispatcherPriority.Background);
    }

    // Saving disables the screen for a moment; the keyboard goes back to where it was.
    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(MainWindowViewModel.IsBusy) || sender is not MainWindowViewModel vm) return;
        if (vm.IsBusy) _refocusAmount |= PaymentAmountBox.IsFocused;
        else if (_refocusAmount)
        {
            _refocusAmount = false;
            Dispatcher.UIThread.Post(() => PaymentAmountBox.Focus(), DispatcherPriority.Background);
        }
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_viewModel is not null) _viewModel.PropertyChanged -= OnViewModelChanged;
        _viewModel = DataContext as MainWindowViewModel;
        if (_viewModel is not null) _viewModel.PropertyChanged += OnViewModelChanged;
    }

    private void OnOtherPaymentDayClick(object? sender, RoutedEventArgs e) => OpenCalendar(PaymentDayPicker);
    private void OnOtherDebtDayClick(object? sender, RoutedEventArgs e) => OpenCalendar(DebtDayPicker);
    private static void OpenCalendar(CalendarDatePicker picker) =>
        Dispatcher.UIThread.Post(() => picker.IsDropDownOpen = true, DispatcherPriority.Background);

    private void FocusSearch()
    {
        CustomerSearchBox.Focus();
        CustomerSearchBox.SelectAll();
    }

    private void OnSearchShortcutClick(object? sender, RoutedEventArgs e) => FocusSearch();

    private void OnThemeSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (sender is ComboBox { SelectedIndex: >= 0 } selector && Application.Current is App app)
            app.ChangeAppearance((Appearance)selector.SelectedIndex);
    }

    private void OnTextSizeSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (sender is ComboBox { SelectedIndex: >= 0 } selector && Application.Current is App app)
            app.ChangeTextSize(selector.SelectedIndex == 1);
    }

    private async void OnBackupClick(object? sender, RoutedEventArgs e)
    {
        SettingsButton.Flyout?.Hide();
        if (DataContext is not MainWindowViewModel vm) return;
        try
        {
            var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
            { Title = "Yedek klasörünü seçin", AllowMultiple = false });
            if (folders.Count == 0) return;
            var folder = folders[0].TryGetLocalPath();
            if (folder is null) { vm.ErrorMessage = "Yerel bir yedek klasörü seçin."; return; }
            await vm.BackupAsync(Path.Combine(folder, $"creditbook_backup_{DateTime.Now:yyyyMMdd_HHmmss_fff}.db"));
        }
        catch (Exception ex) { vm.ErrorMessage = "Yedekleme tamamlanamadı: " + ex.Message; }
    }
}

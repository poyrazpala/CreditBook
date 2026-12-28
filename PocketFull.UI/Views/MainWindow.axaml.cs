using System;
using System.ComponentModel;
using System.IO;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PocketFull.UI.ViewModels;

namespace PocketFull.UI.Views;

public partial class MainWindow : Window
{
    private readonly DispatcherTimer _refreshTimer = new() { Interval = TimeSpan.FromMinutes(1) };
    private MainWindowViewModel? _viewModel;
    private TextBox? _refocus;
    private bool _refocusList;

    public MainWindow()
    {
        InitializeComponent();
        CalendarDates.CloseOnEscape(this);
        foreach (var picker in new[] { PaymentDatePicker, DebtDatePicker, DueDatePicker })
            CalendarDates.OnTypedEnter(picker, () => (DataContext as MainWindowViewModel)?.SaveEntryCommand.Execute(null));
        if (Application.Current is App app)
        {
            (app.CurrentAppearance switch { Appearance.Light => LightMenuItem, Appearance.Dark => DarkMenuItem, _ => SystemMenuItem }).IsChecked = true;
            (app.LargeText ? LargeTextMenuItem : NormalTextMenuItem).IsChecked = true;
        }
        NameOrderMenuItem.IsChecked = true;
        // Tunnelled, so Enter and Esc are seen before the text box uses them.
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

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_viewModel is not null) _viewModel.PropertyChanged -= OnViewModelChanged;
        _viewModel = DataContext as MainWindowViewModel;
        if (_viewModel is not null) _viewModel.PropertyChanged += OnViewModelChanged;
    }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (sender is not MainWindowViewModel vm) return;
        if (e.PropertyName == nameof(vm.OpenForm) && !vm.IsEntryClosed)
            FocusLater(vm.IsPaymentFormOpen ? PaymentAmountBox : DebtAmountBox);
        // Saving disables the screen for a moment; the keyboard goes back into a form that stayed open.
        if (e.PropertyName != nameof(vm.IsBusy)) return;
        if (vm.IsBusy)
        {
            if (FocusManager?.GetFocusedElement() is not Visual focused) return;
            _refocusList |= CustomerList.IsVisualAncestorOf(focused);
            if (!vm.IsEntryClosed && IsInEntryForm(focused))
                _refocus = focused as TextBox ?? (vm.IsPaymentFormOpen ? PaymentAmountBox : DebtAmountBox);
            else if (focused is TextBox box && AddCustomerForm.IsVisualAncestorOf(box)) _refocus = box;
        }
        else if (_refocusList)
        {
            // Arrow keys go on from the chosen row.
            _refocusList = false;
            Dispatcher.UIThread.Post(() => CustomerList.ContainerFromIndex(CustomerList.SelectedIndex)?.Focus(), DispatcherPriority.Background);
        }
        else if (_refocus is { } box)
        {
            _refocus = null;
            Dispatcher.UIThread.Post(() => { if (box.IsEffectivelyVisible) box.Focus(); }, DispatcherPriority.Background);
        }
    }

    // The box exists on screen only after the form has been laid out.
    private static void FocusLater(Control control) => Dispatcher.UIThread.Post(() => control.Focus(), DispatcherPriority.Background);

    private bool IsInEntryForm(Visual visual) => PaymentForm.IsVisualAncestorOf(visual) || DebtForm.IsVisualAncestorOf(visual);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled) return;

        // Ctrl+K on Windows/Linux, ⌘K on macOS.
        if (e.Key == Key.K && (e.KeyModifiers.HasFlag(KeyModifiers.Control) || e.KeyModifiers.HasFlag(KeyModifiers.Meta)))
        {
            CustomerSearchBox.Focus();
            CustomerSearchBox.SelectAll();
            e.Handled = true;
            return;
        }
        if (DataContext is not MainWindowViewModel vm || !vm.CanEdit) return;
        if (e.Key == Key.Enter && !vm.IsEntryClosed && e.Source is Visual source && IsInEntryForm(source))
        {
            vm.SaveEntryCommand.Execute(null);
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            // Esc acts where the focus is; only then does it look for an open form.
            var inNewCustomer = vm.IsAddCustomerOpen && e.Source is Visual focused &&
                (AddCustomerForm.IsVisualAncestorOf(focused) || focused == NewCustomerButton);
            if (inNewCustomer) vm.CancelAddCustomerCommand.Execute(null);
            else if (vm.IsEntryFormShown) vm.CancelEntryCommand.Execute(null);
            else if (vm.IsAddCustomerOpen) vm.CancelAddCustomerCommand.Execute(null);
            else return;
            e.Handled = true;
        }
    }

    private async void OnSearchKeyDown(object? sender, KeyEventArgs e)
    {
        if (DataContext is not MainWindowViewModel vm) return;
        if (e.Key == Key.Escape)
        {
            // Also when already empty: Esc in the search box never reaches an entry form.
            e.Handled = true;
            vm.SearchText = "";
        }
        else if (e.Key == Key.Enter && vm.SearchText.Length > 0 && vm.Customers.Count > 0)
        {
            e.Handled = true;
            await vm.OpenAccountAsync(vm.Customers[0].Id);
        }
    }

    private void OnThemeClick(object? sender, RoutedEventArgs e)
    {
        if (Application.Current is App app)
            app.ChangeAppearance(sender == LightMenuItem ? Appearance.Light : sender == DarkMenuItem ? Appearance.Dark : Appearance.System);
    }

    private void OnTextSizeClick(object? sender, RoutedEventArgs e)
    {
        if (Application.Current is App app) app.ChangeTextSize(sender == LargeTextMenuItem);
    }

    private void OnOrderClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel vm)
            vm.CustomerSort = sender == BalanceOrderMenuItem ? CustomerOrder.Balance : CustomerOrder.Name;
    }

    private async void OnAboutClick(object? sender, RoutedEventArgs e) => await new AboutWindow().ShowDialog(this);

    private async void OnBackupClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel vm) return;
        try
        {
            var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
            { Title = "Yedek klasörünü seçin", AllowMultiple = false });
            if (folders.Count == 0) return;
            var folder = folders[0].TryGetLocalPath();
            if (folder is null) { vm.ErrorMessage = "Yerel bir yedek klasörü seçin."; return; }
            await vm.BackupAsync(Path.Combine(folder, $"PocketFull_backup_{DateTime.Now:yyyyMMdd_HHmmss_fff}.db"));
        }
        catch (Exception ex) { vm.ErrorMessage = "Yedekleme tamamlanamadı: " + ex.Message; }
    }
}

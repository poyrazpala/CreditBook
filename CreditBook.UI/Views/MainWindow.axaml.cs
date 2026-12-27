using System;
using System.IO;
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
    private const double SloganMinWidth = 1100;
    private readonly DispatcherTimer _refreshTimer = new() { Interval = TimeSpan.FromMinutes(1) };
    public MainWindow()
    {
        InitializeComponent();
        // XAML carries the Windows/Linux text; macOS shows its own shortcut.
        if (OperatingSystem.IsMacOS())
        {
            SearchShortcutButton.Content = "⌘K Ara";
            ToolTip.SetTip(SearchShortcutButton, "Müşteri ara (⌘K)");
        }
        // Keep the top bar buttons clear of the slogan near the minimum width.
        SizeChanged += (_, e) => SloganText.IsVisible = e.NewSize.Width >= SloganMinWidth;
        if (Application.Current is App app) ThemeSelector.SelectedIndex = (int)app.CurrentAppearance;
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

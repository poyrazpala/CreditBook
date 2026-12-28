using System;
using System.Diagnostics;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using PocketFull.UI.ViewModels;

namespace PocketFull.UI.Views;

public partial class StatementWindow : Window
{
    public StatementWindow()
    {
        InitializeComponent();
        CalendarDates.CloseOnEscape(this);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (!e.Handled && e.Key == Key.Escape) Close();
    }

    private async void OnExportCsvClick(object? sender, RoutedEventArgs e) => await SaveStatementAsync(false, false);
    private async void OnExportPdfClick(object? sender, RoutedEventArgs e) => await SaveStatementAsync(true, false);
    private async void OnPrintClick(object? sender, RoutedEventArgs e) => await SaveStatementAsync(true, true);

    private async Task SaveStatementAsync(bool pdf, bool open)
    {
        if (DataContext is not MainWindowViewModel vm || vm.SelectedCustomer is null) return;
        try
        {
            var extension = pdf ? "pdf" : "csv";
            var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Hesap ekstresini kaydet", SuggestedFileName = $"PocketFull-ekstre-{vm.SelectedCustomer.Id}-{DateTime.Now:yyyyMMdd}.{extension}",
                DefaultExtension = extension, ShowOverwritePrompt = true,
                FileTypeChoices = [new FilePickerFileType(extension.ToUpperInvariant()) { Patterns = [$"*.{extension}"] }]
            });
            if (file?.TryGetLocalPath() is not { } path) return;
            await vm.ExportAsync(path, pdf);
            if (open && string.IsNullOrEmpty(vm.ErrorMessage)) Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Exception ex) { vm.ErrorMessage = "Ekstre işlemi tamamlanamadı: " + ex.Message; }
    }
}

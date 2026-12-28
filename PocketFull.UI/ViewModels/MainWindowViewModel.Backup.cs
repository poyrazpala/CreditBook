using System;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using PocketFull.Storage.Backup;

namespace PocketFull.UI.ViewModels;

public partial class MainWindowViewModel
{
    private readonly bool _enableBackups;
    private readonly Func<PocketFull.Storage.Ledger, BackupService>? _backupFactory;
    private BackupService? _backup;
    private Task? _automaticBackup;
    private bool _automaticPaused;
    /// <summary>Set only when a backup really failed; the top bar shows a button for it.</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasBackupError))] private string backupErrorText = "";
    public bool HasBackupError => BackupErrorText.Length > 0;
    public BackupService GetBackupManager() => _backup ??= _backupFactory?.Invoke(_ledger!) ?? new BackupService(_ledger!.DatabasePath);

    private void ScheduleBackup()
    {
        if (!_enableBackups || _automaticPaused || _automaticBackup is { IsCompleted: false }) return;
        _automaticBackup = RunScheduledBackupAsync();
    }
    public async Task PauseAutomaticBackupsAsync()
    {
        _automaticPaused = true;
        if (_automaticBackup is not null) await _automaticBackup;
    }
    public void ResumeAutomaticBackups() { _automaticPaused = false; ScheduleBackup(); }

    private async Task RunScheduledBackupAsync()
    {
        if (!_enableBackups) return;
        try
        {
            await Task.Run(async () => await GetBackupManager().RunDueAsync(_ledger!.GetRevision()));
            UpdateBackupStatus();
        }
        catch (Exception ex) { BackupErrorText = "Yedekleme kontrol edilemedi: " + ex.Message; }
    }

    public void UpdateBackupStatus()
    {
        if (_backup is not null) BackupErrorText = _backup.Status.LastError ?? "";
    }
    public Task BackupNowAsync(bool cloud) => BackupActionAsync(async service =>
        await service.CreateManualBackupAsync(_ledger!.GetRevision(), cloud));

    public async Task BackupActionAsync(Func<BackupService, Task> action)
    {
        if (!await BeginActionAsync()) return;
        IsBusy = true; ErrorMessage = "";
        try { await Task.Run(async () => await action(GetBackupManager())); }
        catch (Exception ex) { ErrorMessage = "Yedekleme işlemi tamamlanamadı: " + ex.Message; }
        finally { UpdateBackupStatus(); IsBusy = false; }
    }
}

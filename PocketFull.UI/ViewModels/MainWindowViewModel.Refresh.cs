using System;
using System.Threading.Tasks;

namespace PocketFull.UI.ViewModels;

/// <summary>Refreshes nobody asked for (timer, phone writes) and how user actions line up behind them.</summary>
public partial class MainWindowViewModel
{
    private Task? _backgroundRefresh;
    private bool _refreshPending;
    private bool _actionWaiting;

    /// <summary>
    /// Reloads without setting IsBusy, so the screen stays usable and typing is not interrupted.
    /// Only one runs at a time; a request made meanwhile causes one more pass or waits for the busy work to end.
    /// </summary>
    public Task RefreshInBackgroundAsync()
    {
        if (IsBusy || _actionWaiting)
        {
            _refreshPending = true;
            return Task.CompletedTask;
        }
        if (_backgroundRefresh is { IsCompleted: false } running)
        {
            _refreshPending = true;
            return running;
        }
        return _backgroundRefresh = RunBackgroundRefreshAsync();
    }

    private async Task RunBackgroundRefreshAsync()
    {
        do
        {
            _refreshPending = false;
            RollEntryDates(DateTime.Today);
            var selected = SelectedCustomer?.Id;
            try
            {
                var state = await ReadStateAsync(selected);
                // Work started meanwhile reloads or follows up itself; this answer may predate it.
                if (IsBusy) return;
                if (SelectedCustomer?.Id != selected) { _refreshPending = true; continue; }
                ApplyState(state, keepSelection: true);
                if (!IsReady) ErrorMessage = "";
                IsReady = true;
                ScheduleBackup();
            }
            catch (Exception ex)
            {
                if (IsBusy) return;
                ShowLoadFailure(ex);
            }
        }
        while (_refreshPending && !IsBusy && !_actionWaiting);
        if (IsReady && !_phoneStartAttempted) await StartPhoneIfEnabledAsync();
    }

    private Task WaitForBackgroundRefreshAsync() => _backgroundRefresh ?? Task.CompletedTask;

    /// <summary>
    /// Lets a running background refresh finish before a user action. When the action cannot run,
    /// says so: callers treat an empty ErrorMessage as success.
    /// </summary>
    private async Task<bool> BeginActionAsync()
    {
        // A second press while the first is still waiting must not record anything twice.
        if (!_actionWaiting)
        {
            _actionWaiting = true;
            try { await WaitForBackgroundRefreshAsync(); }
            finally { _actionWaiting = false; }
            if (CanEdit) return true;
        }
        ErrorMessage = IsBusy || _actionWaiting || IsReady
            ? "Başka bir işlem sürüyor; bu istek uygulanmadı. Bitmesini bekleyip kaydı kontrol edin."
            : "Kayıtlar yüklenemediği için işlem yapılmadı. Yenile ile tekrar deneyin.";
        return false;
    }

    partial void OnIsBusyChanged(bool value)
    {
        if (value || !_refreshPending) return;
        _refreshPending = false;
        _ = RefreshLaterAsync();
    }

    private async Task RefreshLaterAsync()
    {
        await Task.Yield();
        await RefreshInBackgroundAsync();
    }
}

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Input;
using PocketFull.Core;

namespace PocketFull.UI.ViewModels;

/// <summary>One overdue account on the opening screen; the phone is set only when the name is shared.</summary>
public sealed record OverdueRow(int CustomerId, string Name, string? Phone, int Days, decimal Amount)
{
    public string DaysText => $"{Days} gün gecikti";
    public string AmountText => MainWindowViewModel.Money(Amount);
}

/// <summary>The opening screen: who is late, shown while no customer is selected.</summary>
public partial class MainWindowViewModel
{
    public ObservableCollection<OverdueRow> OverdueRows { get; } = new();
    public bool IsOverviewShown => IsReady && _account is null && SelectedCustomer is null;
    public bool HasNoCustomers => _allCustomers.Count == 0;
    public bool HasCustomers => !HasNoCustomers;
    public bool HasOverdueRows => OverdueRows.Count > 0;
    public bool HasCustomersButNoOverdue => HasCustomers && !HasOverdueRows;
    public int OverdueCustomerCount => OverdueRows.Count;
    public string OverviewSummaryText
    {
        get
        {
            var receivable = $"Toplam alacak {Money(_allCustomers.Sum(c => c.Balance))}";
            return HasOverdueRows
                ? $"{OverdueRows.Count} hesap · {Money(OverdueRows.Sum(r => r.Amount))} gecikti · {receivable}" : receivable;
        }
    }

    private void ApplyOverview(IReadOnlyList<OverdueSummary> overdue)
    {
        var customers = _allCustomers.ToDictionary(c => c.Id);
        var today = DateTime.Today;
        Replace(OverdueRows, overdue.Where(o => customers.ContainsKey(o.CustomerId)).GroupBy(o => o.CustomerId)
            .Select(g => new OverdueRow(g.Key, customers[g.Key].Name,
                SharedNameIds.Contains(g.Key) ? customers[g.Key].Phone : null,
                (today - g.Min(o => o.DueDate).Date).Days, g.Sum(o => o.Outstanding)))
            .OrderByDescending(r => r.Days).ThenBy(r => r.Name).ToList());
        foreach (var name in new[] { nameof(HasNoCustomers), nameof(HasCustomers), nameof(HasOverdueRows),
            nameof(HasCustomersButNoOverdue), nameof(OverdueCustomerCount), nameof(OverviewSummaryText) })
            OnPropertyChanged(name);
    }

    [RelayCommand] private Task OpenOverdueAsync(OverdueRow? row) =>
        row is null ? Task.CompletedTask : OpenAccountAsync(row.CustomerId);
}

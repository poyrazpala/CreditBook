using System;
using System.Collections.ObjectModel;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace PocketFull.UI.ViewModels;

/// <summary>Debts and payments of the open account in one list, newest first.</summary>
public partial class MainWindowViewModel
{
    public ObservableCollection<MovementRow> Movements { get; } = new();
    public ObservableCollection<string> DueDateHistory { get; } = new();
    [ObservableProperty] private bool showOnlyOpenDebts;

    public bool HasNoMovements => Movements.Count == 0;
    public string NoMovementsText => ShowOnlyOpenDebts ? "Açık borç yok." : "Henüz hareket yok.";
    public bool HasOverdueAmount => Debts.Any(d => d.IsOverdue);
    public string OverdueText => Money(Debts.Where(d => d.IsOverdue).Sum(d => d.Outstanding)) + " gecikti";

    partial void OnShowOnlyOpenDebtsChanged(bool value) => ApplyMovements();
    [RelayCommand] private void ShowAllMovements() => ShowOnlyOpenDebts = false;

    private void ApplyMovements()
    {
        var today = DateTime.Today;
        var debts = Debts.ToDictionary(d => d.Id);
        var rows = Debts.Where(d => !ShowOnlyOpenDebts || d.Outstanding > 0).Select(d => new MovementRow(d, today));
        if (!ShowOnlyOpenDebts) rows = rows.Concat(Payments.Select(p => new MovementRow(p, debts, today)));
        // On the same moment a payment sits above the debts it may have been taken off.
        var ordered = rows.OrderByDescending(r => r.When).ThenByDescending(r => r.IsPayment)
            .ThenByDescending(r => r.Debt?.Id ?? r.Payment!.Id).ToList();
        if (!ordered.Select(r => r.Signature).SequenceEqual(Movements.Select(r => r.Signature)))
        {
            Movements.Clear();
            foreach (var row in ordered) Movements.Add(row);
        }
        OnPropertyChanged(nameof(HasNoMovements));
        OnPropertyChanged(nameof(NoMovementsText));
    }
}

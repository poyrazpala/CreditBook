using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace PocketFull.UI.ViewModels;

/// <summary>One line of the account's notebook: a debt or a payment.</summary>
public sealed class MovementRow
{
    private static readonly CultureInfo Turkish = CultureInfo.GetCultureInfo("tr-TR");

    public MovementRow(DebtItemViewModel debt, DateTime today)
    {
        Debt = debt;
        When = debt.Date;
        DateText = Day(debt.Date, today);
        Title = debt.Description ?? "Borç";
        AmountText = "+" + MainWindowViewModel.Money(debt.Amount);
        IsNotCounted = debt.IsVoided;
        Note = debt.IsVoided ? (debt.VoidReason is { } reason ? $"İptal: {reason}" : "İptal")
            : debt.Outstanding == 0 ? "Kapandı" : debt.DueCountdownText;
        IsNoteWarning = debt.IsOverdue;
        Remaining = debt.HasPartialPayment ? $"Kalan {MainWindowViewModel.Money(debt.Outstanding)}" : "";
        Tooltip = Title;
    }

    public MovementRow(PaymentItemViewModel payment, IReadOnlyDictionary<int, DebtItemViewModel> debts, DateTime today)
    {
        Payment = payment;
        When = payment.Date;
        DateText = Day(payment.Date, today);
        Title = "Ödeme";
        AmountText = "−" + MainWindowViewModel.Money(payment.Amount);
        IsNotCounted = !payment.CanReverse;
        var parts = payment.Distributions;
        string Name(int id, string? description) => description
            ?? (debts.TryGetValue(id, out var debt) ? $"{Day(debt.Date, today)} tarihli borç" : "Borç");
        Note = !payment.CanReverse ? (payment.ReversalReason is { } reason ? $"Geri alındı: {reason}" : "Geri alındı")
            : parts.Count == 0 ? ""
            : parts.Count > 1 ? $"{parts.Count} borçtan düşüldü"
            : parts[0].Description is { } text ? $"{text} borcundan düşüldü"
            : $"{Name(parts[0].DebtId, null)}tan düşüldü";
        Remaining = "";
        Tooltip = string.Join(Environment.NewLine,
            parts.Select(a => $"{Name(a.DebtId, a.Description)}: {MainWindowViewModel.Money(a.Amount)}"));
        if (!payment.CanReverse && Note.Length > 0) Tooltip = Note + Environment.NewLine + Tooltip;
    }

    public DebtItemViewModel? Debt { get; }
    public PaymentItemViewModel? Payment { get; }
    public DateTime When { get; }
    public string DateText { get; }
    public string Title { get; }
    public string Note { get; }
    public bool IsNoteWarning { get; }
    public string Remaining { get; }
    public string AmountText { get; }
    public string Tooltip { get; }
    public bool IsPayment => Payment is not null;
    /// <summary>Voided debts and reversed payments stay visible but do not count.</summary>
    public bool IsNotCounted { get; }
    public bool CanSettle => Debt is { CanSettle: true };
    public bool CanChangeDue => Debt is { CanChangeDue: true };
    public bool CanVoid => Debt is { CanVoid: true };
    public bool CanReverse => Payment is { CanReverse: true };
    public bool HasActions => CanSettle || CanChangeDue || CanVoid || CanReverse;
    public string ActionsName => $"{DateText} {Title} {AmountText} işlemleri";

    /// <summary>Everything the row shows or offers; an unchanged list is not rebuilt.</summary>
    internal string Signature => string.Join('|', Debt?.Id, Payment?.Id, Debt?.DueDate, DateText, Title, Note, IsNoteWarning,
        Remaining, AmountText, Tooltip, IsNotCounted, CanSettle, CanChangeDue, CanVoid, CanReverse);

    private static string Day(DateTime date, DateTime today) =>
        date.ToString(date.Year == today.Year ? "d MMM" : "d MMM yyyy", Turkish);
}

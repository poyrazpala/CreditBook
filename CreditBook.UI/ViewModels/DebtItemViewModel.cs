using System;
using System.Linq;
using CreditBook.Core;
namespace CreditBook.UI.ViewModels;
public sealed class DebtItemViewModel(DebtSummary debt)
{
    public int Id => debt.Id;
    public decimal Amount => debt.Amount;
    public decimal Outstanding => debt.Outstanding;
    public string? Description => debt.Description;
    public DateTime Date => debt.Date;
    public DateTime DueDate => debt.DueDate == default ? debt.Date.Date.AddDays(30) : debt.DueDate;
    public string? VoidReason => debt.VoidReason;
    public bool CanChangeDue => !debt.IsVoided;
    public bool IsOverdue => Outstanding > 0 && DateTime.Today > DueDate.Date;
    public bool CanSettle => debt.Outstanding > 0;
    public bool CanVoid => debt.CanVoid;
    public string Status => debt.IsVoided ? "İptal" : debt.Outstanding == 0 ? "Kapandı" : IsOverdue ? "Gecikmiş" : "Açık";
    public bool IsOpen => Outstanding > 0 && !IsOverdue;
    public bool IsPaid => Status == "Kapandı";
    public bool IsVoided => Status == "İptal";

    /// <summary>Live due-date wording for open debts; paid and voided rows stay quiet.</summary>
    public string DueCountdownText
    {
        get
        {
            if (Outstanding <= 0 || IsVoided) return "";
            var days = (DueDate.Date - DateTime.Today).Days;
            return days < 0 ? $"{Math.Abs(days)} gün gecikti" : days == 0 ? "Bugün vade" : $"{days} gün kaldı";
        }
    }

    public bool HasPartialPayment => Amount > 0 && Outstanding > 0 && Outstanding < Amount;
    public double PaidPercent => Amount <= 0 ? 0 : (double)Math.Clamp((Amount - Outstanding) / Amount * 100m, 0m, 100m);
}
public sealed class PaymentItemViewModel(PaymentSummary payment)
{
    public int Id => payment.Id;
    public decimal Amount => payment.Amount;
    public DateTime Date => payment.Date;
    public bool CanReverse => payment.ReversedAt is null;
    public string? ReversalReason => payment.ReversalReason;
    public string AllocationText => string.Join(Environment.NewLine, payment.Allocations.Select(a => $"Borç #{a.DebtId} · {a.Description ?? "Borç kaydı"}: {a.Amount:N2} ₺"));
    public string Status => payment.ReversedAt is null ? "Tahsil edildi" : $"Geri alındı ({payment.ReversedAt:dd.MM.yyyy})";
}

using System.Globalization;

namespace PocketFull.Core;

public static class LedgerRules
{
    public static bool CanVoid(DebtRecord debt) => !debt.IsPaid && !debt.IsVoided && debt.Allocations.Count == 0;

    public const decimal MaxAmount = 999_999_999.99m;

    /// <summary>Checks a newly entered amount; stored records are never re-checked when read.</summary>
    public static void ValidateAmount(decimal amount)
    {
        if (amount <= 0 || decimal.Round(amount, 2) != amount)
            throw new ArgumentException("Tutar sıfırdan büyük olmalı ve en fazla iki ondalık basamak içermeli.");
        if (amount > MaxAmount)
            throw new ArgumentException("Tutar en fazla 999.999.999,99 ₺ olabilir.");
    }

    /// <summary>Parses an amount typed in Turkish format, such as 125,50.</summary>
    public static decimal ParseAmount(string text)
    {
        if (!decimal.TryParse(text.Trim(), NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign,
            CultureInfo.GetCultureInfo("tr-TR"), out var amount))
            throw new ArgumentException("Geçerli bir tutar girin; ondalık için virgül kullanın (ör. 125,50).");
        ValidateAmount(amount);
        return amount;
    }

    // Today's collections keep the time of day; a back-dated one is recorded on its calendar day.
    public static DateTime PaymentDate(DateTime day, DateTime now) => day.Date == now.Date ? now : day.Date;

    public static IReadOnlyList<Allocation> Allocate(IEnumerable<DebtRecord> debts, decimal amount)
    {
        ValidateAmount(amount);
        var open = debts.Where(d => d.Outstanding > 0).OrderBy(d => d.Date).ThenBy(d => d.Id).ToList();
        if (amount > open.Sum(d => d.Outstanding))
            throw new ArgumentException("Tahsilat, müşterinin kalan borcundan fazla olamaz.");

        var result = new List<Allocation>();
        foreach (var debt in open)
        {
            if (amount == 0) break;
            var applied = Math.Min(amount, debt.Outstanding);
            result.Add(new Allocation(debt.Id, applied));
            amount -= applied;
        }
        return result;
    }

    public static int Score(IEnumerable<DebtRecord> debts, DateTime now)
    {
        var score = 100;
        foreach (var debt in debts.Where(d => !d.IsVoided))
        {
            var due = debt.DueDate == default ? debt.Date.Date.AddDays(30) : debt.DueDate.Date;
            if (debt.Outstanding > 0)
            {
                if (now.Date > due) score -= 10;
            }
            else if (debt.Allocations.Count > 0)
            {
                var settled = debt.Allocations.Where(a => a.Payment?.ReversedAt is null).Max(a => a.Payment?.Date ?? debt.Date);
                score += settled.Date > due ? -25 : 5;
            }
        }
        return Math.Clamp(score, 0, 100);
    }
}

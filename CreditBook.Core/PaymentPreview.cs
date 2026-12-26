using System.Globalization;

namespace CreditBook.Core;

public record PreviewLine(int DebtId, string Name, decimal Applied, decimal Remaining);

/// <summary>What a collection would do, using the same allocation as the real one. Nothing is written.</summary>
public static class PaymentPreview
{
    public static IReadOnlyList<PreviewLine> Lines(IReadOnlyList<DebtSummary> debts, decimal amount, DateTime day)
    {
        var open = debts.Where(d => !d.IsVoided && d.Outstanding > 0).ToDictionary(d => d.Id);
        var allocations = LedgerRules.Allocate(
            open.Values.Select(d => new DebtRecord { Id = d.Id, Amount = d.Outstanding, Date = d.Date }), amount);
        if (allocations.Any(a => open[a.DebtId].Date.Date > day.Date))
            throw new ArgumentException("Tahsilat tarihi, kapattığı borç tarihinden önce olamaz.");
        return allocations.Select(a =>
        {
            var debt = open[a.DebtId];
            var name = debt.Description ?? "Borç kaydı";
            // Two debts with the same wording are told apart by their date.
            if (open.Values.Count(d => (d.Description ?? "Borç kaydı") == name) > 1) name += $" ({debt.Date:dd.MM.yyyy})";
            return new PreviewLine(debt.Id, name, a.Amount, debt.Outstanding - a.Amount);
        }).ToList();
    }

    public static string Describe(IReadOnlyList<PreviewLine> lines)
    {
        var culture = CultureInfo.GetCultureInfo("tr-TR");
        var closed = lines.Where(l => l.Remaining == 0).Select(l => l.Name).ToList();
        var parts = new List<string>();
        if (closed.Count > 3) parts.Add($"{closed[0]}, {closed[1]} ve {closed.Count - 2} borç daha kapanır");
        else if (closed.Count > 0) parts.Add(string.Join(", ", closed) + " kapanır");
        parts.AddRange(lines.Where(l => l.Remaining > 0).Select(l => $"{l.Name} {l.Remaining.ToString("N2", culture)} ₺ kalır"));
        return string.Join(", ", parts);
    }
}

using System.Globalization;

namespace PocketFull.Core;

public record PreviewLine(int DebtId, string Name, decimal Applied, decimal Remaining);
/// <summary>A piece of one line of text; strong pieces are emphasised on screen.</summary>
public record TextSegment(string Text, bool Strong = false);

/// <summary>What a collection would do, using the same allocation as the real one. Nothing is written.</summary>
public static class PaymentPreview
{
    public static IReadOnlyList<PreviewLine> Lines(IReadOnlyList<DebtSummary> debts, decimal amount, DateTime day)
    {
        if (day == default || day.Date > DateTime.Today) throw new ArgumentException("İşlem tarihi bugün veya geçmişte olmalı.");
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

    public static string Describe(IReadOnlyList<PreviewLine> lines) => string.Concat(Segments(lines).Select(s => s.Text));

    /// <summary>The same sentence in pieces: names of closed debts and remaining amounts are strong.</summary>
    public static IReadOnlyList<TextSegment> Segments(IReadOnlyList<PreviewLine> lines)
    {
        var culture = CultureInfo.GetCultureInfo("tr-TR");
        var closed = lines.Where(l => l.Remaining == 0).Select(l => l.Name).ToList();
        var parts = new List<TextSegment>();
        if (closed.Count > 3)
            parts.AddRange([new(closed[0], true), new(", "), new(closed[1], true), new($" ve {closed.Count - 2} borç daha kapanır")]);
        else if (closed.Count > 0)
        {
            foreach (var name in closed)
            {
                if (parts.Count > 0) parts.Add(new(", "));
                parts.Add(new(name, true));
            }
            parts.Add(new(" kapanır"));
        }
        foreach (var line in lines.Where(l => l.Remaining > 0))
        {
            if (parts.Count > 0) parts.Add(new(", "));
            parts.AddRange([new(line.Name + " "), new(line.Remaining.ToString("N2", culture) + " ₺", true), new(" kalır")]);
        }
        return parts;
    }
}

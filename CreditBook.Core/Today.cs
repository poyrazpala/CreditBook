namespace CreditBook.Core;

/// <summary>
/// One person on the Today screen. Days is days late (the oldest debt), or days left until the nearest due date.
/// Count is how many debts Amount adds up; LastDays is the other end of their range; TodayAmount is what is due today.
/// </summary>
public record TodayAccount(int CustomerId, string Name, string? Phone, decimal Amount, int Days,
    int Count, int LastDays, decimal TodayAmount);

public record TodaySummary(IReadOnlyList<TodayAccount> Overdue, IReadOnlyList<TodayAccount> DueSoon,
    decimal CollectedToday, int CollectionCount)
{
    public static TodaySummary Empty { get; } = new([], [], 0, 0);
}

public static class TodayBoard
{
    /// <summary>"This week" is today and the six days after it, so it never shrinks towards Sunday.</summary>
    public const int SoonDays = 7;

    public static TodaySummary Build(IEnumerable<CustomerSummary> customers, IEnumerable<DebtRecord> debts,
        IEnumerable<Payment> payments, DateTime today)
    {
        today = today.Date;
        var people = customers.ToDictionary(c => c.Id);
        var open = debts.Where(d => d.Outstanding > 0 && people.ContainsKey(d.CustomerId)).ToList();

        List<TodayAccount> Group(Func<DebtRecord, bool> wanted, Func<DateTime, int> days) => open.Where(wanted)
            .GroupBy(d => d.CustomerId)
            .Select(g => new TodayAccount(g.Key, people[g.Key].Name, people[g.Key].Phone,
                g.Sum(d => d.Outstanding), days(g.Min(d => d.DueDate.Date)), g.Count(), days(g.Max(d => d.DueDate.Date)),
                g.Where(d => d.DueDate.Date == today).Sum(d => d.Outstanding)))
            .ToList();

        var overdue = Group(d => d.DueDate.Date < today, due => (today - due).Days)
            .OrderByDescending(a => a.Days).ThenByDescending(a => a.Amount).ThenBy(a => a.CustomerId).ToList();
        var soon = Group(d => d.DueDate.Date >= today && d.DueDate.Date < today.AddDays(SoonDays), due => (due - today).Days)
            .OrderBy(a => a.Days).ThenByDescending(a => a.Amount).ThenBy(a => a.CustomerId).ToList();
        var collected = payments.Where(p => p.ReversedAt is null && p.Date.Date == today).ToList();
        return new TodaySummary(overdue, soon, collected.Sum(p => p.Amount), collected.Count);
    }
}

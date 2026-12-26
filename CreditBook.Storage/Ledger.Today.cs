using CreditBook.Core;
using Microsoft.EntityFrameworkCore;

namespace CreditBook.Storage;

public sealed partial class Ledger
{
    /// <summary>Read-only figures for the desktop's Today screen.</summary>
    public TodaySummary GetToday()
    {
        using var db = Open();
        using var transaction = db.Database.BeginTransaction();
        return TodayBoard.Build(Summaries(db), Debts(db).AsNoTracking().ToList(),
            db.Payments.AsNoTracking().ToList(), Now);
    }
}

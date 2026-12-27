using System;
using System.IO;
using Microsoft.EntityFrameworkCore;
using PocketFull.Core;

namespace PocketFull.Storage;

public class PocketFullDbContext : DbContext
{
    public DbSet<Customer> Customers => Set<Customer>();
    public DbSet<DebtRecord> DebtRecords => Set<DebtRecord>();
    public DbSet<CustomerRelative> CustomerRelatives => Set<CustomerRelative>();
    public DbSet<Payment> Payments => Set<Payment>();
    public DbSet<PaymentAllocation> PaymentAllocations => Set<PaymentAllocation>();
    public DbSet<DueDateChange> DueDateChanges => Set<DueDateChange>();

    public PocketFullDbContext()
    {
    }

    public PocketFullDbContext(DbContextOptions<PocketFullDbContext> options)
        : base(options)
    {
    }

    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
    {
        if (!optionsBuilder.IsConfigured)
        {
            optionsBuilder.UseSqlite($"Data Source={GetDatabasePath()}");
        }
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.Entity<DebtRecord>().Ignore(d => d.Outstanding);
        modelBuilder.Entity<DueDateChange>().HasOne(c => c.DebtRecord).WithMany().HasForeignKey(c => c.DebtRecordId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<Payment>().HasOne(p => p.Customer).WithMany().HasForeignKey(p => p.CustomerId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<PaymentAllocation>().HasOne(a => a.Payment).WithMany(p => p.Allocations).HasForeignKey(a => a.PaymentId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<PaymentAllocation>().HasOne(a => a.DebtRecord).WithMany(d => d.Allocations).HasForeignKey(a => a.DebtRecordId).OnDelete(DeleteBehavior.Restrict);

        modelBuilder.Entity<Customer>()
            .HasMany(c => c.Debts)
            .WithOne(d => d.Customer)
            .HasForeignKey(d => d.CustomerId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<CustomerRelative>()
            .HasOne(r => r.Customer)
            .WithMany()
            .HasForeignKey(r => r.CustomerId)
            .OnDelete(DeleteBehavior.Restrict);

        modelBuilder.Entity<CustomerRelative>()
            .HasOne(r => r.Relative)
            .WithMany()
            .HasForeignKey(r => r.RelativeId)
            .OnDelete(DeleteBehavior.Restrict);
    }

    public static string GetDatabasePath()
    {
        var overridePath = Environment.GetEnvironmentVariable("POCKETFULL_DB_PATH");
        if (!string.IsNullOrWhiteSpace(overridePath)) return Path.GetFullPath(overridePath);
        var path = DefaultDatabasePath(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        return path;
    }

    /// <summary>The product was called CreditBook before. A ledger from that time is used where it is, because
    /// its backups, paired phones and keys belong to that path.</summary>
    public static string DefaultDatabasePath(string dataFolder)
    {
        var path = Path.Combine(dataFolder, "PocketFull", "pocketfull.db");
        var earlier = Path.Combine(dataFolder, "CreditBook", "creditbook.db");
        return !File.Exists(path) && File.Exists(earlier) ? earlier : path;
    }
}

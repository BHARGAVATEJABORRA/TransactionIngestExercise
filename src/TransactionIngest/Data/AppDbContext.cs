using Microsoft.EntityFrameworkCore;
using TransactionIngest.Entities;

namespace TransactionIngest.Data;

public sealed class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<TransactionRecord> TransactionRecords => Set<TransactionRecord>();
    public DbSet<TransactionAudit> TransactionAudits => Set<TransactionAudit>();
    public DbSet<IngestionRun> IngestionRuns => Set<IngestionRun>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<TransactionRecord>(entity =>
        {
            entity.ToTable("TransactionRecords");
            entity.HasKey(x => x.Id);
            entity.HasIndex(x => x.TransactionId).IsUnique();

            entity.Property(x => x.TransactionId).IsRequired().HasMaxLength(64);
            entity.Property(x => x.CardLast4).HasMaxLength(4);
            entity.Property(x => x.CardHash).HasMaxLength(64);
            entity.Property(x => x.LocationCode).IsRequired().HasMaxLength(20);
            entity.Property(x => x.ProductName).IsRequired().HasMaxLength(20);
            entity.Property(x => x.Amount).HasColumnType("decimal(18,2)");
            entity.Property(x => x.Status).HasConversion<string>();
            entity.Property(x => x.CreatedAtUtc).IsRequired();
            entity.Property(x => x.UpdatedAtUtc).IsRequired();
        });

        modelBuilder.Entity<TransactionAudit>(entity =>
        {
            entity.ToTable("TransactionAudits");
            entity.HasKey(x => x.Id);
            entity.HasIndex(x => x.TransactionId);

            entity.Property(x => x.TransactionId).IsRequired().HasMaxLength(64);
            entity.Property(x => x.ChangeType).HasConversion<string>();
            entity.Property(x => x.FieldName).HasMaxLength(128);
            entity.Property(x => x.OldValue).HasMaxLength(512);
            entity.Property(x => x.NewValue).HasMaxLength(512);

            entity.HasOne<IngestionRun>()
                .WithMany()
                .HasForeignKey(x => x.RunId)
                .OnDelete(DeleteBehavior.SetNull);

            entity.HasOne<TransactionRecord>()
                .WithMany()
                .HasPrincipalKey(x => x.TransactionId)
                .HasForeignKey(x => x.TransactionId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<IngestionRun>(entity =>
        {
            entity.ToTable("IngestionRuns");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.StartedAtUtc).IsRequired();
        });
    }
}

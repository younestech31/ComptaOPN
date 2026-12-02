using Microsoft.EntityFrameworkCore;
using NotaryPro.Domain.Files;
using NotaryPro.Domain.Parties;
using NotaryPro.Domain.Treasury;

namespace NotaryPro.Infrastructure.Persistence;

/// <summary>
/// EF Core schema for the encrypted local database. Column names are explicit
/// because SQLite CHECK constraints refer to the physical SQL column names.
/// </summary>
public sealed class OfficeDbContext(DbContextOptions<OfficeDbContext> options) : DbContext(options)
{
    public DbSet<OfficeFileRecord> OfficeFiles => Set<OfficeFileRecord>();
    public DbSet<CashMovementRecord> CashMovements => Set<CashMovementRecord>();
    public DbSet<OfficePartyRecord> OfficeParties => Set<OfficePartyRecord>();
    public DbSet<TreasuryAccountRecord> TreasuryAccounts => Set<TreasuryAccountRecord>();
    public DbSet<LedgerEntryRecord> LedgerEntries => Set<LedgerEntryRecord>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<OfficeFileRecord>(entity =>
        {
            entity.ToTable("office_files", table =>
                table.HasCheckConstraint("CK_office_files_reference", "length(trim(reference)) > 0"));
            entity.HasKey(file => file.Id);
            entity.Property(file => file.Id).HasColumnName("id");
            entity.Property(file => file.Reference).HasColumnName("reference")
                .HasMaxLength(40).IsRequired().UseCollation("NOCASE");
            entity.Property(file => file.Title).HasColumnName("title").HasMaxLength(160).IsRequired();
            entity.Property(file => file.OpenedOn).HasColumnName("opened_on")
                .HasConversion(
                    date => date.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
                    value => DateOnly.ParseExact(value, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture))
                .HasMaxLength(10).IsRequired();
            entity.Property(file => file.Status).HasColumnName("status")
                .HasConversion<string>().HasMaxLength(24).IsRequired();
            entity.Property(file => file.CreatedAtUtcUnixMs)
                .HasColumnName("created_at_utc_unix_ms").IsRequired();
            entity.HasIndex(file => file.Reference).IsUnique().HasDatabaseName("UX_office_files_reference");
            entity.HasMany(file => file.Movements).WithOne(movement => movement.OfficeFile)
                .HasForeignKey(movement => movement.OfficeFileId).OnDelete(DeleteBehavior.Restrict);
            entity.HasMany(file => file.Parties).WithOne(party => party.OfficeFile)
                .HasForeignKey(party => party.OfficeFileId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<CashMovementRecord>(entity =>
        {
            entity.ToTable("cash_movements", table =>
                table.HasCheckConstraint("CK_cash_movements_amount_positive", "amount_centimes > 0"));
            entity.HasKey(movement => movement.Id);
            entity.Property(movement => movement.Id).HasColumnName("id");
            entity.Property(movement => movement.OfficeFileId).HasColumnName("office_file_id");
            entity.Property(movement => movement.Kind).HasColumnName("kind")
                .HasConversion<string>().HasMaxLength(16).IsRequired();
            entity.Property(movement => movement.PaymentMethod).HasColumnName("payment_method")
                .HasConversion<string>().HasMaxLength(24).IsRequired();
            entity.Property(movement => movement.FundPool).HasColumnName("fund_pool")
                .HasConversion<string>().HasMaxLength(24).IsRequired();
            entity.Property(movement => movement.SettlementStatus).HasColumnName("settlement_status")
                .HasConversion<string>().HasMaxLength(24).IsRequired();
            entity.Property(movement => movement.SettlementNote).HasColumnName("settlement_note")
                .HasMaxLength(300);
            entity.Property(movement => movement.SettledAtUtcUnixMs).HasColumnName("settled_at_utc_unix_ms");
            entity.Property(movement => movement.Reference).HasColumnName("reference").HasMaxLength(120);
            entity.Property(movement => movement.Notes).HasColumnName("notes").HasMaxLength(500);
            entity.Property(movement => movement.AmountCentimes)
                .HasColumnName("amount_centimes").IsRequired();
            entity.Property(movement => movement.OccurredOn).HasColumnName("occurred_on")
                .HasConversion(
                    date => date.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
                    value => DateOnly.ParseExact(value, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture))
                .HasMaxLength(10).IsRequired();
            entity.Property(movement => movement.RecordedAtUtcUnixMs)
                .HasColumnName("recorded_at_utc_unix_ms").IsRequired();
            entity.HasIndex(movement => movement.OfficeFileId).HasDatabaseName("IX_cash_movements_file");
            entity.HasIndex(movement => movement.RecordedAtUtcUnixMs).HasDatabaseName("IX_cash_movements_recorded_utc");
        });

        modelBuilder.Entity<OfficePartyRecord>(entity =>
        {
            entity.ToTable("office_parties", table =>
                table.HasCheckConstraint("CK_office_parties_full_name", "length(trim(full_name)) > 0"));
            entity.HasKey(party => party.Id);
            entity.Property(party => party.Id).HasColumnName("id");
            entity.Property(party => party.OfficeFileId).HasColumnName("office_file_id");
            entity.Property(party => party.FullName).HasColumnName("full_name")
                .HasMaxLength(180).IsRequired();
            entity.Property(party => party.Role).HasColumnName("role")
                .HasConversion<string>().HasMaxLength(24).IsRequired();
            entity.Property(party => party.CreatedAtUtcUnixMs)
                .HasColumnName("created_at_utc_unix_ms").IsRequired();
            entity.HasIndex(party => party.OfficeFileId).HasDatabaseName("IX_office_parties_file");
        });

        modelBuilder.Entity<TreasuryAccountRecord>(entity =>
        {
            entity.ToTable("treasury_accounts", table =>
            {
                table.HasCheckConstraint("CK_treasury_accounts_code", "code IN ('OPN', 'SDC')");
                table.HasCheckConstraint("CK_treasury_accounts_is_active", "is_active IN (0, 1)");
            });
            entity.HasKey(account => account.Id);
            entity.Property(account => account.Id).HasColumnName("id");
            entity.Property(account => account.Code).HasColumnName("code")
                .HasConversion<string>().HasMaxLength(3).IsRequired();
            entity.Property(account => account.DisplayName).HasColumnName("display_name")
                .HasMaxLength(100).IsRequired();
            entity.Property(account => account.IsActive).HasColumnName("is_active").IsRequired();
            entity.HasIndex(account => account.Code).IsUnique()
                .HasDatabaseName("UX_treasury_accounts_code");
            entity.HasMany(account => account.LedgerEntries).WithOne(entry => entry.TreasuryAccount)
                .HasForeignKey(entry => entry.TreasuryAccountId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<LedgerEntryRecord>(entity =>
        {
            entity.ToTable("ledger_entries", table =>
            {
                table.HasCheckConstraint("CK_ledger_entries_amount_positive", "amount_centimes > 0");
                table.HasCheckConstraint("CK_ledger_entries_direction", "direction IN ('Receipt', 'Disbursement')");
                table.HasCheckConstraint("CK_ledger_entries_status", "status IN ('PendingEvidence', 'Posted')");
                table.HasCheckConstraint(
                    "CK_ledger_entries_evidence",
                    "(status = 'PendingEvidence' AND evidence_reference IS NULL AND posted_at_utc_unix_ms IS NULL) OR (status = 'Posted' AND length(trim(evidence_reference)) > 0 AND posted_at_utc_unix_ms IS NOT NULL)");
            });
            entity.HasKey(entry => entry.Id);
            entity.Property(entry => entry.Id).HasColumnName("id");
            entity.Property(entry => entry.TreasuryAccountId).HasColumnName("treasury_account_id").IsRequired();
            entity.Property(entry => entry.Direction).HasColumnName("direction")
                .HasConversion<string>().HasMaxLength(24).IsRequired();
            entity.Property(entry => entry.AmountCentimes).HasColumnName("amount_centimes").IsRequired();
            entity.Property(entry => entry.OccurredOn).HasColumnName("occurred_on")
                .HasConversion(
                    date => date.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
                    value => DateOnly.ParseExact(value, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture))
                .HasMaxLength(10).IsRequired();
            entity.Property(entry => entry.RecordedAtUtcUnixMs).HasColumnName("recorded_at_utc_unix_ms").IsRequired();
            entity.Property(entry => entry.Status).HasColumnName("status")
                .HasConversion<string>().HasMaxLength(24).IsRequired();
            entity.Property(entry => entry.Reference).HasColumnName("reference").HasMaxLength(120);
            entity.Property(entry => entry.EvidenceReference).HasColumnName("evidence_reference").HasMaxLength(160);
            entity.Property(entry => entry.Notes).HasColumnName("notes").HasMaxLength(500);
            entity.Property(entry => entry.PostedAtUtcUnixMs).HasColumnName("posted_at_utc_unix_ms");
            entity.HasIndex(entry => new { entry.TreasuryAccountId, entry.OccurredOn })
                .HasDatabaseName("IX_ledger_entries_account_date");
            entity.HasIndex(entry => new { entry.TreasuryAccountId, entry.Status })
                .HasDatabaseName("IX_ledger_entries_account_status");
        });
    }
}

public sealed class OfficeFileRecord
{
    public Guid Id { get; set; }
    public string Reference { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public DateOnly OpenedOn { get; set; }
    public OfficeFileStatus Status { get; set; }
    public long CreatedAtUtcUnixMs { get; set; }
    public ICollection<CashMovementRecord> Movements { get; set; } = new List<CashMovementRecord>();
    public ICollection<OfficePartyRecord> Parties { get; set; } = new List<OfficePartyRecord>();
}

public sealed class CashMovementRecord
{
    public Guid Id { get; set; }
    public Guid OfficeFileId { get; set; }
    public OfficeFileRecord? OfficeFile { get; set; }
    public MovementKind Kind { get; set; }
    public PaymentMethod PaymentMethod { get; set; }
    public FundPool FundPool { get; set; }
    public long AmountCentimes { get; set; }
    public DateOnly OccurredOn { get; set; }
    public string? Reference { get; set; }
    public string? Notes { get; set; }
    public long RecordedAtUtcUnixMs { get; set; }
    public MovementSettlementStatus SettlementStatus { get; set; }
    public string? SettlementNote { get; set; }
    public long? SettledAtUtcUnixMs { get; set; }
}

public sealed class OfficePartyRecord
{
    public Guid Id { get; set; }
    public Guid OfficeFileId { get; set; }
    public OfficeFileRecord? OfficeFile { get; set; }
    public string FullName { get; set; } = string.Empty;
    public OfficePartyRole Role { get; set; }
    public long CreatedAtUtcUnixMs { get; set; }
}

public sealed class TreasuryAccountRecord
{
    public Guid Id { get; set; }
    public TreasuryAccountCode Code { get; set; }
    public string DisplayName { get; set; } = string.Empty;
    public bool IsActive { get; set; }
    public ICollection<LedgerEntryRecord> LedgerEntries { get; set; } = new List<LedgerEntryRecord>();
}

public sealed class LedgerEntryRecord
{
    public Guid Id { get; set; }
    public Guid TreasuryAccountId { get; set; }
    public TreasuryAccountRecord? TreasuryAccount { get; set; }
    public LedgerDirection Direction { get; set; }
    public long AmountCentimes { get; set; }
    public DateOnly OccurredOn { get; set; }
    public long RecordedAtUtcUnixMs { get; set; }
    public LedgerEntryStatus Status { get; set; }
    public string? Reference { get; set; }
    public string? EvidenceReference { get; set; }
    public string? Notes { get; set; }
    public long? PostedAtUtcUnixMs { get; set; }
}

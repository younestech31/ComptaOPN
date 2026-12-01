using Microsoft.EntityFrameworkCore;
using NotaryPro.Domain.Files;
using NotaryPro.Domain.Parties;
using NotaryPro.Domain.Treasury;

namespace NotaryPro.Infrastructure.Persistence;

/// <summary>
/// EF Core model for the future encrypted local database.
/// This context is not used by the current in-memory demonstration application.
/// </summary>
public sealed class OfficeDbContext(DbContextOptions<OfficeDbContext> options) : DbContext(options)
{
    public DbSet<OfficeFileRecord> OfficeFiles => Set<OfficeFileRecord>();
    public DbSet<CashMovementRecord> CashMovements => Set<CashMovementRecord>();
    public DbSet<OfficePartyRecord> OfficeParties => Set<OfficePartyRecord>();
    public DbSet<OfficePartyRecord> OfficeParties => Set<OfficePartyRecord>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<OfficeFileRecord>(entity =>
        {
            entity.ToTable("office_files", table =>
                table.HasCheckConstraint(
                    "CK_office_files_reference",
                    "length(trim(reference)) > 0"));

            entity.HasKey(file => file.Id);
            entity.Property(file => file.Reference)
                .HasMaxLength(40)
                .IsRequired()
                .UseCollation("NOCASE");
            entity.Property(file => file.Title)
                .HasMaxLength(160)
                .IsRequired();
            entity.Property(file => file.OpenedOn)
                .HasConversion(
                    date => date.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
                    value => DateOnly.ParseExact(value, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture))
                .HasMaxLength(10)
                .IsRequired();
            entity.Property(file => file.Status)
                .HasConversion<string>()
                .HasMaxLength(24)
                .IsRequired();
            entity.HasIndex(file => file.Reference)
                .IsUnique()
                .HasDatabaseName("UX_office_files_reference");
            entity.HasMany(file => file.Movements)
                .WithOne(movement => movement.OfficeFile)
                .HasForeignKey(movement => movement.OfficeFileId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasMany(file => file.Parties)
                .WithOne(party => party.OfficeFile)
                .HasForeignKey(party => party.OfficeFileId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasMany(file => file.Parties)
                .WithOne(party => party.OfficeFile)
                .HasForeignKey(party => party.OfficeFileId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<CashMovementRecord>(entity =>
        {
            entity.ToTable("cash_movements", table =>
                table.HasCheckConstraint(
                    "CK_cash_movements_amount_positive",
                    "amount_centimes > 0"));

            entity.HasKey(movement => movement.Id);
            entity.Property(movement => movement.Kind)
                .HasConversion<string>()
                .HasMaxLength(16)
                .IsRequired();
            entity.Property(movement => movement.PaymentMethod)
                .HasConversion<string>()
                .HasMaxLength(24)
                .IsRequired();
            entity.Property(movement => movement.Reference).HasMaxLength(120);
            entity.Property(movement => movement.Notes).HasMaxLength(500);
            entity.Property(movement => movement.AmountCentimes).IsRequired();
            entity.Property(movement => movement.OccurredOn)
                .HasConversion(
                    date => date.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
                    value => DateOnly.ParseExact(value, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture))
                .HasMaxLength(10)
                .IsRequired();
            entity.HasIndex(movement => movement.OfficeFileId);
            entity.HasIndex(movement => movement.RecordedAtUtcUnixMs);
        });
        modelBuilder.Entity<OfficePartyRecord>(entity =>
        {
            entity.ToTable("office_parties", table =>
                table.HasCheckConstraint("CK_office_parties_full_name", "length(trim(full_name)) > 0"));
            entity.HasKey(party => party.Id);
            entity.Property(party => party.FullName).HasMaxLength(180).IsRequired();
            entity.Property(party => party.Role).HasConversion<string>().HasMaxLength(24).IsRequired();
            entity.Property(party => party.CreatedAtUtcUnixMs).IsRequired();
            entity.HasIndex(party => party.OfficeFileId).HasDatabaseName("IX_office_parties_file");
        });

        modelBuilder.Entity<OfficePartyRecord>(entity =>
        {
            entity.ToTable("office_parties", table =>
                table.HasCheckConstraint("CK_office_parties_full_name", "length(trim(full_name)) > 0"));
            entity.HasKey(party => party.Id);
            entity.Property(party => party.FullName).HasMaxLength(180).IsRequired();
            entity.Property(party => party.Role).HasConversion<string>().HasMaxLength(24).IsRequired();
            entity.Property(party => party.CreatedAtUtcUnixMs).IsRequired();
            entity.HasIndex(party => party.OfficeFileId).HasDatabaseName("IX_office_parties_file");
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
    public ICollection<OfficePartyRecord> Parties { get; set; } = new List<OfficePartyRecord>();
}

public sealed class CashMovementRecord
{
    public Guid Id { get; set; }
    public Guid OfficeFileId { get; set; }
    public OfficeFileRecord? OfficeFile { get; set; }
    public MovementKind Kind { get; set; }
    public PaymentMethod PaymentMethod { get; set; }
    public long AmountCentimes { get; set; }
    public DateOnly OccurredOn { get; set; }
    public string? Reference { get; set; }
    public string? Notes { get; set; }
    public long RecordedAtUtcUnixMs { get; set; }
    public bool IsSettlementConfirmed { get; set; }
    public string? ConfirmationReference { get; set; }
    public long? ConfirmedAtUtcUnixMs { get; set; }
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


public sealed class OfficePartyRecord
{
    public Guid Id { get; set; }
    public Guid OfficeFileId { get; set; }
    public OfficeFileRecord? OfficeFile { get; set; }
    public string FullName { get; set; } = string.Empty;
    public OfficePartyRole Role { get; set; }
    public long CreatedAtUtcUnixMs { get; set; }
}

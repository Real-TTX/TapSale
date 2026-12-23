using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using TapSale.Fiscal;

namespace TapSale.Data;

/// <summary>
/// TapSale's own data (PostgreSQL, schema <c>tapsale</c>, with its own history of migrations): sale lists with their categories, products, versions, pictures and members,
/// sales and shifts. The same model and migrations in both hosts (the standalone TapSale, MatCloud); the accounts are the host's. Moments are UTC in whole milliseconds
/// (<see cref="Moments"/>).
/// </summary>
public sealed class TapSaleDb(DbContextOptions<TapSaleDb> options, ICurrentActor? current = null) : DbContext(options)
{
    public const string Schema = "tapsale";

    public const string HistoryTable = "__EFMigrationsHistory";

    /// <summary>The index that holds a person to one open shift per list.</summary>
    public const string OneOpenShiftIndex = "IX_Shift_OneOpen";

    /// <summary>The index that holds a sale to one cancellation.</summary>
    public const string OneCancellationIndex = "IX_Sale_OriginalId";

    public static DbContextOptionsBuilder Use(DbContextOptionsBuilder options, string connection)
        => options.UseNpgsql(connection, x => x.MigrationsHistoryTable(HistoryTable, Schema));

    public DbSet<Person> People => Set<Person>();

    public DbSet<ListRow> Lists => Set<ListRow>();

    public DbSet<MemberRow> Members => Set<MemberRow>();

    public DbSet<CategoryRow> Categories => Set<CategoryRow>();

    public DbSet<ProductRow> Products => Set<ProductRow>();

    public DbSet<VersionRow> Versions => Set<VersionRow>();

    public DbSet<PictureRow> Pictures => Set<PictureRow>();

    public DbSet<ShiftRow> Shifts => Set<ShiftRow>();

    public DbSet<SaleRow> Sales => Set<SaleRow>();

    public DbSet<SaleLineRow> SaleLines => Set<SaleLineRow>();

    public DbSet<BusinessRow> Businesses => Set<BusinessRow>();

    public DbSet<TseRow> Devices => Set<TseRow>();

    public DbSet<TillRow> Tills => Set<TillRow>();

    public DbSet<FiscalRow> FiscalRecords => Set<FiscalRow>();

    public DbSet<ClosingRow> Closings => Set<ClosingRow>();

    public DbSet<OutageRow> Outages => Set<OutageRow>();

    public DbSet<LegacyId> LegacyIds => Set<LegacyId>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.HasDefaultSchema(Schema);

        b.Entity<Person>(e =>
        {
            e.ToTable("Person");
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.DisplayName).HasMaxLength(200);
            e.Property(x => x.Email).HasMaxLength(254);
        });

        b.Entity<ListRow>(e =>
        {
            e.ToTable("SaleList");
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.Name).HasMaxLength(Limits.ListName);
            e.Property(x => x.Currency).HasMaxLength(3);
            e.Property(x => x.ReceiptHeader).HasMaxLength(Limits.ReceiptText);
            e.Property(x => x.ReceiptFooter).HasMaxLength(Limits.ReceiptText);
            e.HasOne(x => x.Owner).WithMany().HasForeignKey(x => x.OwnerId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<MemberRow>(e =>
        {
            e.ToTable("Member");
            e.HasKey(x => new { x.ListId, x.PersonId });
            e.HasIndex(x => x.PersonId);
            e.HasOne(x => x.List).WithMany(x => x.Members).HasForeignKey(x => x.ListId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Person).WithMany().HasForeignKey(x => x.PersonId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<CategoryRow>(e =>
        {
            e.ToTable("Category");
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.Name).HasMaxLength(Limits.CategoryName);
            e.Property(x => x.Color).HasMaxLength(7);
            e.Property(x => x.Icon).HasMaxLength(40);
            e.HasOne(x => x.List).WithMany(x => x.Categories).HasForeignKey(x => x.ListId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<ProductRow>(e =>
        {
            e.ToTable("Product");
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.Name).HasMaxLength(Limits.ProductName);
            e.Property(x => x.Color).HasMaxLength(7);
            e.Property(x => x.Icon).HasMaxLength(40);
            e.Property(x => x.Barcode).HasMaxLength(Barcodes.MaxLength);
            e.HasOne(x => x.List).WithMany(x => x.Products).HasForeignKey(x => x.ListId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Category).WithMany().HasForeignKey(x => x.CategoryId).OnDelete(DeleteBehavior.SetNull);
        });

        b.Entity<VersionRow>(e =>
        {
            e.ToTable("ProductVersion");
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.Name).HasMaxLength(Limits.ProductName);
            e.HasIndex(x => x.ProductId); // no foreign key: the version outlives its product
            e.HasOne(x => x.List).WithMany().HasForeignKey(x => x.ListId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<PictureRow>(e =>
        {
            e.ToTable("Picture");
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.ContentType).HasMaxLength(40);
            e.HasOne(x => x.List).WithMany().HasForeignKey(x => x.ListId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<ShiftRow>(e =>
        {
            e.ToTable("Shift");
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.Name).HasMaxLength(Limits.ShiftName);
            e.HasIndex(x => new { x.ListId, x.Revision });
            e.HasIndex(x => new { x.ListId, x.SellerId }, OneOpenShiftIndex).IsUnique().HasFilter("\"ClosedAt\" IS NULL");
            e.HasOne(x => x.List).WithMany().HasForeignKey(x => x.ListId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Seller).WithMany().HasForeignKey(x => x.SellerId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<SaleRow>(e =>
        {
            e.ToTable("Sale");
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.Device).HasMaxLength(120);
            e.HasIndex(x => new { x.ListId, x.Revision });
            e.HasIndex(x => new { x.ListId, x.SoldAt });
            e.HasIndex(x => x.ShiftId);
            e.HasIndex(x => x.SellerId);
            e.HasIndex(x => x.OriginalId, OneCancellationIndex).IsUnique().HasFilter("\"OriginalId\" IS NOT NULL");
            e.HasOne(x => x.List).WithMany().HasForeignKey(x => x.ListId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Shift).WithMany().HasForeignKey(x => x.ShiftId).OnDelete(DeleteBehavior.ClientNoAction);
            e.HasOne(x => x.Original).WithMany().HasForeignKey(x => x.OriginalId).OnDelete(DeleteBehavior.ClientNoAction);
            e.HasOne(x => x.Seller).WithMany().HasForeignKey(x => x.SellerId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<SaleLineRow>(e =>
        {
            e.ToTable("SaleLine");
            e.Property(x => x.Name).HasMaxLength(Limits.ProductName);
            e.HasIndex(x => x.ProductId);
            e.HasOne(x => x.Sale).WithMany(x => x.Lines).HasForeignKey(x => x.SaleId).OnDelete(DeleteBehavior.Cascade);
        });

        // ---- for the tax office: what is written here stays when a list is deleted, and goes only with the account of its owner ----
        b.Entity<BusinessRow>(e =>
        {
            e.ToTable("FiscalBusiness");
            e.HasKey(x => x.OwnerId);
            e.Property(x => x.OwnerId).ValueGeneratedNever();
            e.Property(x => x.Name).HasMaxLength(60);
            e.Property(x => x.Street).HasMaxLength(60);
            e.Property(x => x.PostalCode).HasMaxLength(10);
            e.Property(x => x.City).HasMaxLength(62);
            e.Property(x => x.TaxNumber).HasMaxLength(20);
            e.Property(x => x.VatId).HasMaxLength(15);
            e.Property(x => x.ExemptNote).HasMaxLength(120);
            e.HasOne(x => x.Owner).WithMany().HasForeignKey(x => x.OwnerId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<TseRow>(e =>
        {
            e.ToTable("FiscalDevice");
            e.Property(x => x.Id).ValueGeneratedNever();
            e.HasIndex(x => x.OwnerId);
            e.HasOne<BusinessRow>().WithMany().HasForeignKey(x => x.OwnerId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<TillRow>(e =>
        {
            e.ToTable("FiscalTill");
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.Serial).HasMaxLength(70);
            e.Property(x => x.Name).HasMaxLength(120);
            e.HasIndex(x => new { x.DeviceId, x.AppId }).IsUnique();
            e.HasIndex(x => x.Serial).IsUnique();
            e.HasOne(x => x.Device).WithMany().HasForeignKey(x => x.DeviceId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<FiscalRow>(e =>
        {
            e.ToTable("FiscalRecord");
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.SellerId).HasMaxLength(50);
            e.Property(x => x.SellerName).HasMaxLength(200);
            e.Property(x => x.ListName).HasMaxLength(Limits.ListName);
            e.Property(x => x.Error).HasMaxLength(200);
            e.HasIndex(x => x.SaleId);
            e.HasIndex(x => new { x.TillId, x.Number }).IsUnique().HasFilter("\"Number\" IS NOT NULL");
            e.HasIndex(x => x.ClosingId);
            e.HasIndex(x => x.State).HasFilter("\"State\" <> 1");
            e.HasOne(x => x.Till).WithMany().HasForeignKey(x => x.TillId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Closing).WithMany().HasForeignKey(x => x.ClosingId).OnDelete(DeleteBehavior.ClientNoAction);
        });

        b.Entity<ClosingRow>(e =>
        {
            e.ToTable("FiscalClosing");
            e.Property(x => x.Id).ValueGeneratedNever();
            e.HasIndex(x => new { x.TillId, x.Number }).IsUnique();
            e.HasOne(x => x.Till).WithMany().HasForeignKey(x => x.TillId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<OutageRow>(e =>
        {
            e.ToTable("FiscalOutage");
            e.Property(x => x.Reason).HasMaxLength(200);
            e.HasIndex(x => new { x.DeviceId, x.From });
            e.HasOne<TseRow>().WithMany().HasForeignKey(x => x.DeviceId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<LegacyId>(e =>
        {
            e.ToTable("LegacyId");
            e.HasKey(x => new { x.Kind, x.Old, x.OldVersion });
        });
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        Stamp();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        Stamp();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    private void Stamp()
    {
        var now = Moments.Clean(DateTimeOffset.UtcNow).UtcDateTime;
        var person = current?.PersonId;
        foreach (var entry in ChangeTracker.Entries<Audited>())
        {
            if (entry.State == EntityState.Added)
            {
                entry.Entity.CreateDate = entry.Entity.CreateDate == default ? now : entry.Entity.CreateDate;
                entry.Entity.CreateUserId ??= person;
                entry.Entity.UpdateDate = now;
                entry.Entity.UpdateUserId ??= person;
            }
            else if (entry.State == EntityState.Modified)
            {
                entry.Entity.UpdateDate = now;
                entry.Entity.UpdateUserId = person ?? entry.Entity.UpdateUserId;
            }
        }
    }
}

/// <summary>Who writes, for the audit columns.</summary>
public interface ICurrentActor
{
    long? PersonId { get; }
}

/// <summary>For <c>dotnet ef migrations add</c>: no database is needed to create a migration.</summary>
public sealed class TapSaleDesignTimeFactory : IDesignTimeDbContextFactory<TapSaleDb>
{
    public TapSaleDb CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<TapSaleDb>();
        TapSaleDb.Use(options, "Host=localhost;Database=tapsale;Username=tapsale;Password=tapsale");
        return new TapSaleDb(options.Options);
    }
}

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace TapSale.Data;

/// <summary>
/// The database of the standalone shell (PostgreSQL, schema <c>public</c>): the accounts, their sessions and devices, the settings of the installation. TapSale's own data is
/// the product's <see cref="TapSaleDb"/> in the schema <c>tapsale</c> of the same database (MatDesign docs/PRODUCT-MODULES.md section 2). Tables are PascalCase and
/// singular, the key is <c>Id</c> (BIGINT), every row has CreateDate, CreateUserId, UpdateDate and UpdateUserId.
/// </summary>
public sealed class AppDbContext(DbContextOptions<AppDbContext> options, Services.CurrentUser? current = null) : DbContext(options)
{
    /// <summary>
    /// Named in full everywhere: the database user of the compose files is called <c>tapsale</c>, so PostgreSQL's search path (<c>"$user", public</c>) would look into the
    /// product's schema first.
    /// </summary>
    public const string Schema = "public";

    public static DbContextOptionsBuilder Use(DbContextOptionsBuilder options, string connection)
        => options.UseNpgsql(connection, x => x.MigrationsHistoryTable("__EFMigrationsHistory", Schema));

    public DbSet<User> Users => Set<User>();

    public DbSet<UserSession> Sessions => Set<UserSession>();

    public DbSet<AppDevice> AppDevices => Set<AppDevice>();

    public DbSet<AppDeviceCode> AppDeviceCodes => Set<AppDeviceCode>();

    public DbSet<SystemSetting> SystemSettings => Set<SystemSetting>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.HasDefaultSchema(Schema);

        b.Entity<User>(e =>
        {
            e.ToTable("User");
            e.Ignore(x => x.SignInName);
            e.HasIndex(x => x.Email).IsUnique().HasFilter("\"Email\" <> ''");
            e.HasIndex(x => x.UserName).IsUnique().HasFilter("\"UserName\" IS NOT NULL");
            e.Property(x => x.Email).HasMaxLength(254);
            e.Property(x => x.UserName).HasMaxLength(80);
            e.Property(x => x.DisplayName).HasMaxLength(120);
            e.Property(x => x.TimeZone).HasMaxLength(64);
            e.Property(x => x.Language).HasMaxLength(5);
            e.Property(x => x.Theme).HasMaxLength(10);
            e.Property(x => x.Scheme).HasMaxLength(10);
            e.Property(x => x.ExternalSubject).HasMaxLength(200);
            e.HasIndex(x => x.ExternalSubject).IsUnique().HasFilter("\"ExternalSubject\" IS NOT NULL");
        });

        b.Entity<UserSession>(e =>
        {
            e.ToTable("UserSession");
            e.HasIndex(x => x.Token).IsUnique();
            e.HasIndex(x => x.UserId);
            e.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
            e.Property(x => x.UserAgent).HasMaxLength(300);
            e.Property(x => x.IpAddress).HasMaxLength(64);
            e.Property(x => x.IdentitySessionId).HasMaxLength(200);
            e.HasIndex(x => x.IdentitySessionId);
        });

        b.Entity<AppDevice>(e =>
        {
            e.ToTable("AppDevice");
            e.HasIndex(x => x.TokenHash).IsUnique();
            e.HasIndex(x => x.UserId);
            e.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
            e.Property(x => x.Client).HasMaxLength(40);
            e.Property(x => x.DeviceName).HasMaxLength(120);
            e.Property(x => x.TokenHash).HasMaxLength(64);
            e.Property(x => x.LastIpAddress).HasMaxLength(64);
        });

        b.Entity<AppDeviceCode>(e =>
        {
            e.ToTable("AppDeviceCode");
            e.HasIndex(x => x.DeviceCodeHash).IsUnique();
            e.HasIndex(x => x.UserCode);
            e.Property(x => x.DeviceCodeHash).HasMaxLength(64);
            e.Property(x => x.UserCode).HasMaxLength(9);
            e.Property(x => x.Client).HasMaxLength(40);
            e.Property(x => x.DeviceName).HasMaxLength(120);
        });

        b.Entity<SystemSetting>(e =>
        {
            e.ToTable("SystemSetting");
            e.Property(x => x.PublicUrl).HasMaxLength(300);
            e.Property(x => x.Look).HasMaxLength(10);
            e.Property(x => x.AccentColor).HasMaxLength(7);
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
        var now = DateTime.UtcNow;
        var user = current?.Id;
        foreach (var entry in ChangeTracker.Entries<Audited>())
        {
            if (entry.State == EntityState.Added)
            {
                entry.Entity.CreateDate = entry.Entity.CreateDate == default ? now : entry.Entity.CreateDate;
                entry.Entity.CreateUserId ??= user;
                entry.Entity.UpdateDate = now;
                entry.Entity.UpdateUserId ??= user;
            }
            else if (entry.State == EntityState.Modified)
            {
                entry.Entity.UpdateDate = now;
                entry.Entity.UpdateUserId = user ?? entry.Entity.UpdateUserId;
            }
        }
    }
}

/// <summary>For <c>dotnet ef migrations add</c>: no database is needed to create a migration.</summary>
public sealed class DesignTimeFactory : IDesignTimeDbContextFactory<AppDbContext>
{
    public AppDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<AppDbContext>();
        AppDbContext.Use(options, "Host=localhost;Database=tapsale;Username=tapsale;Password=tapsale");
        return new AppDbContext(options.Options);
    }
}

using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using TapSale.Data;
using TapSale.Domain.Records;
using TapSale.Domain.Selling;
using TapSale.Shell;

namespace TapSale.Services.Takeover;

/// <summary>What moved in.</summary>
public sealed record Taken(int People, int Lists, int Products, int Sales, int Shifts, int Pictures);

/// <summary>
/// The data of the TapSale of before (docs/CONCEPT.md "Data of before"): a server that finds <c>tabsale.db</c> in its data folder and has no account yet takes everything
/// over, once. People keep their id, password and role as administrator or not; their old user name signs them in until they name an address. The lists belong to the first
/// administrator; the other administrators and the managers of a list become its managers, who was assigned to it its seller. Every price version, sale, shift and picture
/// comes along. All of it in one transaction: it is there whole or not at all, and the old files stay as they are.
/// </summary>
public sealed class TakeoverService(IConfiguration configuration, AppDbContext db, PictureStore pictures, ILogger<TakeoverService> logger)
{
    public const string FileName = "tabsale.db";

    private const int OldAdmin = 0;
    private const int OldManager = 1;

    /// <summary>Takes over when there is something to take over; null when there is not.</summary>
    public async Task<Taken?> RunAsync(CancellationToken ct = default)
    {
        var folder = StandaloneSaleHost.DataDirectoryOf(configuration);
        var file = Path.Combine(folder, FileName);
        if (!File.Exists(file) || await db.Users.AnyAsync(ct))
        {
            return null;
        }

        using var old = OldDatabase.Open(file);
        var users = old.Users();
        if (users.Count == 0)
        {
            return null;
        }

        logger.LogInformation("{File} of the TapSale of before is there and this server has no account: taking it over.", file);

        // both schemas in one transaction: the accounts of the shell and the data of the product
        await using var connection = new NpgsqlConnection(StandaloneSaleHost.ConnectionOf(configuration));
        await connection.OpenAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);
        await using var accounts = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(connection).Options);
        await using var sales = new TapSaleDb(new DbContextOptionsBuilder<TapSaleDb>().UseNpgsql(connection).Options);
        await accounts.Database.UseTransactionAsync(transaction, ct);
        await sales.Database.UseTransactionAsync(transaction, ct);
        var files = new List<Guid>();
        try
        {
            var taken = await AccountLock.RunAsync(accounts, async () => await accounts.Users.AnyAsync(ct) ? null : await MoveAsync(old, users, folder, accounts, sales, files, ct), ct);
            await transaction.CommitAsync(ct);
            return taken;
        }
        catch
        {
            pictures.Delete(files);
            throw;
        }
    }

    private async Task<Taken> MoveAsync(OldDatabase old, List<OldUser> users, string folder, AppDbContext accounts, TapSaleDb db, List<Guid> files, CancellationToken ct)
    {
        // ---- people --------------------------------------------------------------------------------------------------------------------------------------------
        var owner = users.Where(u => u.Role == OldAdmin).OrderByDescending(u => u.IsActive).ThenBy(u => u.Id).FirstOrDefault() ?? users.OrderBy(u => u.Id).First();
        foreach (var u in users)
        {
            var isAddress = AccountService.IsEmail(u.UserName);
            accounts.Users.Add(new User
            {
                Id = u.Id, Email = isAddress ? AccountService.Normalize(u.UserName) : string.Empty, UserName = isAddress ? null : AccountService.Normalize(u.UserName), DisplayName = u.DisplayName,
                PasswordHash = u.PasswordHash, Role = u.Role == OldAdmin || u.Id == owner.Id ? UserRole.Admin : UserRole.User, IsActive = u.IsActive, Language = u.Language is "de" or "en" ? u.Language : string.Empty,
                CreateDate = u.Created, CreateUserId = u.Id,
            });
            db.People.Add(new Person { Id = u.Id, DisplayName = u.DisplayName, Email = AccountService.Normalize(u.UserName), CreateDate = u.Created, CreateUserId = u.Id });
        }

        await accounts.SaveChangesAsync(ct);
        await accounts.Database.ExecuteSqlAsync($"""SELECT setval(pg_get_serial_sequence('public."User"', 'Id'), {users.Max(u => u.Id)})""", ct);

        // ---- lists, categories, products ------------------------------------------------------------------------------------------------------------------------
        var assignments = old.Assignments().ToLookup(a => a.ListId, a => a.UserId);
        var lists = new Dictionary<long, ListRow>();
        foreach (var l in old.Lists())
        {
            var list = new ListRow { Id = Guid.NewGuid(), OwnerId = owner.Id, Name = l.Name, IsActive = l.IsActive, CategoryDisplayMode = (CategoryDisplayMode)l.DisplayMode, CreateDate = l.Created, CreateUserId = owner.Id };
            foreach (var u in users.Where(u => u.Id != owner.Id && (u.Role == OldAdmin || assignments[l.Id].Contains(u.Id))))
            {
                list.Members.Add(new MemberRow { PersonId = u.Id, Role = u.Role is OldAdmin or OldManager ? ListRole.Manager : ListRole.Seller, CreateUserId = owner.Id });
            }

            lists[l.Id] = list;
            db.Lists.Add(list);
            db.LegacyIds.Add(new LegacyId { Kind = LegacyKind.List, Old = l.Id, NewId = list.Id });
        }

        var categories = new Dictionary<long, CategoryRow>();
        foreach (var c in old.Categories())
        {
            categories[c.Id] = new CategoryRow { Id = Guid.NewGuid(), ListId = lists[c.ListId].Id, Name = c.Name, Color = Color(c.Color), Icon = Icon(c.Icon), SortOrder = c.SortOrder, IsActive = c.IsActive, CreateUserId = owner.Id };
            db.Categories.Add(categories[c.Id]);
        }

        var products = new Dictionary<long, ProductRow>();
        var versions = new Dictionary<(long, int), Guid>();
        var oldVersions = old.Versions().ToLookup(v => v.ProductId);
        foreach (var p in old.Products())
        {
            var product = new ProductRow
            {
                Id = Guid.NewGuid(), ListId = lists[p.ListId].Id, Name = p.Name, PriceCents = p.PriceCents, Kind = (ProductKind)p.Kind, CategoryId = p.CategoryId is { } c && categories.TryGetValue(c, out var category) ? category.Id : null,
                Color = Color(p.Color), Icon = Icon(p.Icon), SortOrder = p.SortOrder, IsActive = p.IsActive, CreateDate = p.Created, CreateUserId = owner.Id,
            };
            products[p.Id] = product;
            var states = new List<VersionRow>();
            foreach (var v in oldVersions[p.Id])
            {
                var version = new VersionRow { Id = Guid.NewGuid(), ListId = product.ListId, ProductId = product.Id, Name = v.Name, PriceCents = v.PriceCents, Kind = (ProductKind)v.Kind, CreateDate = v.Created, CreateUserId = owner.Id };
                versions[(p.Id, v.Version)] = version.Id;
                states.Add(version);
                db.LegacyIds.Add(new LegacyId { Kind = LegacyKind.Version, Old = p.Id, OldVersion = v.Version, NewId = version.Id });
            }

            // the present state has to be a version of its own
            var present = states.FirstOrDefault(v => versions.GetValueOrDefault((p.Id, p.Version)) == v.Id && Mapping.Record(v).IsSameAs(p.Name, p.PriceCents, (ProductKind)p.Kind, null));
            if (present is null)
            {
                present = new VersionRow { Id = Guid.NewGuid(), ListId = product.ListId, ProductId = product.Id, Name = p.Name, PriceCents = p.PriceCents, Kind = (ProductKind)p.Kind, CreateUserId = owner.Id };
                states.Add(present);
            }

            db.Versions.AddRange(states);
            product.VersionId = present.Id;
            if (await PictureAsync(folder, p.Image, product.ListId, owner.Id, ct) is { } picture)
            {
                files.Add(picture.Id);
                product.ImageId = picture.Id;
                db.Pictures.Add(picture);
            }

            db.Products.Add(product);
        }

        await db.SaveChangesAsync(ct);

        // ---- shifts and sales, numbered in the order they happened: the feed of a list begins with them ---------------------------------------------------------
        var oldShifts = old.Shifts();
        var shifts = new Dictionary<long, ShiftRow>();
        foreach (var s in oldShifts)
        {
            // two open shifts of one person at one list were possible (docs/REVIEW.md 8): the newest stays open, the others end where the next one began
            var next = s.Closed is null ? oldShifts.Where(o => o.Closed is null && o.UserId == s.UserId && o.ListId == s.ListId && o.Id > s.Id).Select(o => (DateTime?)o.Opened).FirstOrDefault() : null;
            shifts[s.Id] = new ShiftRow
            {
                Id = s.Token, ListId = lists[s.ListId].Id, SellerId = s.UserId, Name = s.Name, OpeningCents = s.OpeningCents, OpenedAt = s.Opened, ClosedAt = s.Closed ?? next, CountedCents = s.CountedCents,
                CreateDate = s.Opened, CreateUserId = s.UserId,
            };
        }

        var lines = old.Lines().ToLookup(l => l.SaleId);
        var oldSales = old.Sales();
        var tokens = oldSales.ToDictionary(s => s.Id, s => s.Token);
        var cancelled = new HashSet<long>();
        var gone = new Dictionary<(Guid, string, int), Guid>();
        var rows = new List<SaleRow>();
        foreach (var s in oldSales)
        {
            var listId = lists[s.ListId].Id;
            rows.Add(new SaleRow
            {
                Id = s.Token,
                ListId = listId,
                ShiftId = s.ShiftId is { } shift && shifts.TryGetValue(shift, out var its) ? its.Id : null,
                Kind = (SaleKind)s.Kind,

                // two cancellations of one sale were possible (docs/REVIEW.md 7): the second stays in the sums as it was counted, without naming the sale
                OriginalId = s.OriginalId is { } original && tokens.TryGetValue(original, out var token) && cancelled.Add(original) ? token : null,
                SellerId = s.UserId,
                Device = SaleActor.Web,
                SoldAt = s.Sold,
                RecordedAt = s.Recorded,
                TotalCents = s.TotalCents,
                TenderedCents = s.TenderedCents,
                ChangeCents = s.ChangeCents,
                CreateDate = s.Recorded,
                CreateUserId = s.UserId,
                Lines = [.. lines[s.Id].Select((l, i) => Line(l, i, listId))],
            });
        }

        foreach (var list in lists.Values)
        {
            var revision = 0L;
            foreach (var (_, number) in rows.Where(r => r.ListId == list.Id).Select(r => (At: r.RecordedAt, Number: (Action<long>)(n => r.Revision = n)))
                         .Concat(shifts.Values.Where(s => s.ListId == list.Id).Select(s => (At: s.ClosedAt ?? s.OpenedAt, Number: (Action<long>)(n => s.Revision = n)))).OrderBy(x => x.At))
            {
                number(++revision);
            }

            list.Revision = revision + 1;
        }

        db.Shifts.AddRange(shifts.Values);
        await db.SaveChangesAsync(ct);

        // the sales before their cancellations, in portions
        foreach (var portion in rows.OrderBy(r => r.Kind).Chunk(1000))
        {
            db.Sales.AddRange(portion);
            await db.SaveChangesAsync(ct);
        }

        await AccentAsync(folder, accounts, ct);
        return new Taken(users.Count, lists.Count, products.Count, rows.Count, shifts.Count, files.Count);

        SaleLineRow Line(OldLine l, int position, Guid listId)
        {
            // a product that was deleted since has no row any more; its sales name it by one id all the same
            Guid productId;
            if (l.ProductId is { } p && products.TryGetValue(p, out var product))
            {
                productId = product.Id;
            }
            else if (!gone.TryGetValue((listId, l.Name, l.Kind), out productId))
            {
                gone[(listId, l.Name, l.Kind)] = productId = Guid.NewGuid();
            }

            return new SaleLineRow
            {
                Position = position, ProductId = productId, VersionId = l.ProductId is { } id && versions.TryGetValue((id, l.Version), out var version) ? version : productId,
                Name = l.Name, Kind = (ProductKind)l.Kind, PriceCents = l.PriceCents, Quantity = l.Quantity, TotalCents = l.TotalCents,
            };
        }
    }

    private async Task<PictureRow?> PictureAsync(string folder, string? name, Guid listId, long owner, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(name) || Path.GetFileName(name) != name || Path.Combine(folder, "uploads", name) is var file && !File.Exists(file))
        {
            return null;
        }

        var bytes = await File.ReadAllBytesAsync(file, ct);
        if (bytes.Length > Limits.ImageBytes || PictureStore.TypeOf(bytes) is not { } type)
        {
            logger.LogWarning("The picture {File} is none and was left out.", name);
            return null;
        }

        var picture = new PictureRow { Id = Guid.NewGuid(), ListId = listId, ContentType = type, Size = bytes.Length, CreateUserId = owner };
        await pictures.WriteAsync(picture.Id, bytes, ct);
        return picture;
    }

    /// <summary>The club's own colour of before (<c>theme.json</c>), when white can be read on it.</summary>
    private static async Task AccentAsync(string folder, AppDbContext accounts, CancellationToken ct)
    {
        var file = Path.Combine(folder, "theme.json");
        if (!File.Exists(file))
        {
            return;
        }

        try
        {
            using var theme = JsonDocument.Parse(await File.ReadAllTextAsync(file, ct));
            if (theme.RootElement.TryGetProperty("Theme", out var name) && name.GetString() == "custom" && theme.RootElement.TryGetProperty("Brand", out var brand)
                && brand.GetString() is { } colour && Limits.IsColor(colour) && AppearanceService.Contrast(colour, "#FFFFFF") >= 4.5)
            {
                var settings = await SettingsStore.LoadAsync(accounts, ct);
                settings.AccentColor = colour.ToUpperInvariant();
                await accounts.SaveChangesAsync(ct);
            }
        }
        catch (JsonException)
        {
            // a broken file of colours is no reason to leave the sales behind
        }
    }

    private static string Color(string color) => Limits.IsColor(color) ? color : Limits.DefaultColor;

    private static string Icon(string icon) => ProductIcons.Contains(icon) ? icon : ProductIcons.Default;
}

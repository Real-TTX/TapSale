using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using TapSale.Data;

namespace TapSale.Services;

/// <summary>
/// Sale lists with their categories, products and pictures. Every call names who acts, and what they may do is decided here: somebody who does not see a list gets
/// "not found", a seller may read it and change nothing, the owner and the managers change it, only the owner deletes it.
/// </summary>
public sealed class ListService(TapSaleDb db, PictureStore pictures, LiveSignals signals, ISaleHost host, Fiscal.FiscalService fiscal)
{
    // ---- reading -----------------------------------------------------------------------------------------------------------------------------------------

    /// <summary>What a person may do with a list; null when they do not see it.</summary>
    public async Task<ListRole?> RoleAsync(long personId, Guid listId, CancellationToken ct = default)
    {
        var found = await db.Lists.Where(l => l.Id == listId)
            .Select(l => new { l.OwnerId, Roles = l.Members.Where(m => m.PersonId == personId).Select(m => m.Role).ToList() }).FirstOrDefaultAsync(ct);
        return found is null ? null : found.OwnerId == personId ? ListRole.Owner : found.Roles.Count > 0 ? found.Roles[0] : null;
    }

    /// <summary>
    /// What <c>GET lists</c> and <c>GET wait</c> call the state: another text as soon as a list of the person, its sales, its shifts or its members changed, a list was shared
    /// with them or is gone.
    /// </summary>
    public async Task<string> StateAsync(long personId, CancellationToken ct = default)
    {
        var rows = await db.ListsOf(personId).OrderBy(l => l.Id)
            .Select(l => new { l.Id, l.Revision, Owner = l.Owner!.DisplayName, Roles = l.Members.Where(m => m.PersonId == personId).Select(m => m.Role).ToList() }).ToListAsync(ct);
        var text = new StringBuilder().Append(personId);
        foreach (var row in rows)
        {
            text.Append('|').Append(row.Id).Append(':').Append(row.Revision).Append(':').AppendJoin(',', row.Roles).Append(':').Append(row.Owner);
        }

        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())))[..32];
    }

    /// <summary>Everything the person sees, the archived ones too. The state is read first: a change in between only lets the client ask again.</summary>
    public async Task<ListsAnswer> ListsAsync(long personId, CancellationToken ct = default)
    {
        var state = await StateAsync(personId, ct);
        var rows = await Full(db.ListsOf(personId)).OrderBy(l => l.Name).ThenBy(l => l.Id).ToListAsync(ct);
        var sellers = await fiscal.SellersAsync(rows.Where(l => l.IsFiscal).Select(l => l.OwnerId), ct);
        return new ListsAnswer { State = state, Lists = [.. rows.Select(l => Record(l, personId, sellers))] };
    }

    /// <summary>One list as the person sees it; null when they do not.</summary>
    public async Task<SaleList?> GetAsync(long personId, Guid listId, CancellationToken ct = default)
        => await Full(db.ListsOf(personId).Where(l => l.Id == listId)).FirstOrDefaultAsync(ct) is { } row ? Record(row, personId, row.IsFiscal ? await fiscal.SellersAsync([row.OwnerId], ct) : []) : null;

    /// <summary>Waits (at most <paramref name="timeout"/>) until the state is another one than <paramref name="known"/>; answers the state there is.</summary>
    public async Task<string> WaitAsync(long personId, string? known, TimeSpan timeout, CancellationToken ct = default)
    {
        var end = DateTime.UtcNow + timeout;
        while (true)
        {
            var next = signals.Next(personId);
            var state = await StateAsync(personId, ct);
            var left = end - DateTime.UtcNow;
            if (state != known || left <= TimeSpan.Zero)
            {
                return state;
            }

            await Task.WhenAny(next, Task.Delay(left, ct));
            ct.ThrowIfCancellationRequested();
        }
    }

    private static IQueryable<ListRow> Full(IQueryable<ListRow> lists)
        => lists.AsNoTracking().Include(l => l.Owner).Include(l => l.Members).Include(l => l.Categories).Include(l => l.Products).AsSplitQuery();

    private static SaleList Record(ListRow l, long personId, Dictionary<long, FiscalSeller> sellers)
    {
        var role = l.OwnerId == personId ? ListRole.Owner : l.Members.First(m => m.PersonId == personId).Role;
        return new SaleList
        {
            Id = l.Id,
            Name = l.Name,
            Currency = l.Currency,
            ReceiptHeader = l.ReceiptHeader,
            ReceiptFooter = l.ReceiptFooter,
            Fiscal = l.IsFiscal ? sellers.GetValueOrDefault(l.OwnerId) : null,
            CategoryDisplayMode = l.CategoryDisplayMode,
            IsActive = l.IsActive,
            Role = role,
            Owner = Mapping.NameRecord(l.Owner, l.OwnerId),
            MemberCount = l.Members.Count,
            Scope = role == ListRole.Seller ? SaleScope.Own : SaleScope.All,
            Categories = [.. l.Categories.OrderBy(c => c.SortOrder).ThenBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase).Select(Mapping.Record)],
            Products = [.. l.Products.OrderBy(p => p.SortOrder).ThenBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase).Select(Mapping.Record)],
            Revision = l.Revision,
            UpdatedAt = Mapping.Moment(l.UpdateDate),
        };
    }

    // ---- lists -------------------------------------------------------------------------------------------------------------------------------------------

    /// <summary>Makes a list (the caller is its owner) or changes it; what <paramref name="input"/> leaves out stays. The same again changes nothing.</summary>
    public async Task<Outcome<SaleList>> SaveAsync(SaleActor me, Guid id, ListInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (id == Guid.Empty)
        {
            return Problem.Invalid("id", "Api.Invalid.Id");
        }

        var name = input.Name is null ? null : Limits.CleanName(input.Name);
        if (name is { Length: 0 or > Limits.ListName })
        {
            return Problem.Invalid("name", name.Length == 0 ? "Lists.Name.Required" : "Api.Invalid.TooLong", Limits.ListName);
        }

        if (input.CategoryDisplayMode is { } mode && !Enum.IsDefined(mode))
        {
            return Problem.Invalid("categoryDisplayMode", "Api.Invalid.Value");
        }

        if (input.Currency is { } code && Currencies.Find(code) is null)
        {
            return Problem.Invalid("currency", "Api.Invalid.Value");
        }

        foreach (var (field, text) in (ReadOnlySpan<(string, string?)>)[("receiptHeader", input.ReceiptHeader), ("receiptFooter", input.ReceiptFooter)])
        {
            if (Paper(text) is { } paper && (paper.Length > Limits.ReceiptText || paper.Count(c => c == '\n') >= Limits.ReceiptLines))
            {
                return Problem.Invalid(field, "Lists.Receipt.TooLong", Limits.ReceiptLines, Limits.ReceiptText);
            }
        }

        return await WriteAsync(me, id, async () =>
        {
            var list = await db.Lists.FirstOrDefaultAsync(l => l.Id == id, ct);
            if (list is null)
            {
                if (name is null)
                {
                    return Problem.Invalid("name", "Lists.Name.Required");
                }

                db.Lists.Add(new ListRow
                {
                    Id = id, OwnerId = me.PersonId, Name = name, Currency = input.Currency ?? Currencies.Default, ReceiptHeader = Paper(input.ReceiptHeader), ReceiptFooter = Paper(input.ReceiptFooter), CategoryDisplayMode = input.CategoryDisplayMode ?? CategoryDisplayMode.Filter, IsActive = input.IsActive ?? true, Revision = 1,
                });
                await db.SaveChangesAsync(ct);
                return new Outcome<bool>(true, Created: true);
            }

            if (await DeniedAsync(me, id, ct) is { } denied)
            {
                return denied;
            }

            if (input.Currency is { } currency && currency != list.Currency)
            {
                if (list.IsFiscal || !await CanChangeCurrencyAsync(id, list.Currency, currency, ct))
                {
                    return Problem.Conflict("currency_fixed", "Lists.Currency.Fixed");
                }

                if (Currencies.Of(list.Currency).Digits != Currencies.Of(currency).Digits)
                {
                    // only the prices of deleted products are left: they would be other amounts now, so a sale of one that still comes is refused
                    await db.Versions.Where(v => v.ListId == id).ExecuteDeleteAsync(ct);
                }

                list.Currency = currency;
            }

            list.Name = name ?? list.Name;
            list.CategoryDisplayMode = input.CategoryDisplayMode ?? list.CategoryDisplayMode;
            list.IsActive = input.IsActive ?? list.IsActive;
            list.ReceiptHeader = input.ReceiptHeader is null ? list.ReceiptHeader : Paper(input.ReceiptHeader);
            list.ReceiptFooter = input.ReceiptFooter is null ? list.ReceiptFooter : Paper(input.ReceiptFooter);
            return await SaveListAsync(list, ct);
        }, ct);
    }

    /// <summary>The head or foot of a receipt as it is kept: its lines, or null when there is none.</summary>
    private static string? Paper(string? text) => Limits.Lines(text) is { Count: > 0 } lines ? string.Join('\n', lines) : null;

    /// <summary>Whether a list may get this other currency (<see cref="Currencies.CanChange"/>): the amounts of its sales, shifts and prices must not mean something else.</summary>
    private async Task<bool> CanChangeCurrencyAsync(Guid id, string from, string to, CancellationToken ct)
    {
        var (sold, products) = await AmountsAsync(id, ct);
        return Currencies.CanChange(Currencies.Of(from), Currencies.Of(to), sold, products);
    }

    private async Task<(bool SoldOrShifts, bool Products)> AmountsAsync(Guid id, CancellationToken ct)
        => (await db.Sales.AnyAsync(s => s.ListId == id, ct) || await db.Shifts.AnyAsync(s => s.ListId == id, ct), await db.Products.AnyAsync(p => p.ListId == id, ct));

    /// <summary>The currencies a list can have now, by their code: only its own once something was sold.</summary>
    public async Task<List<Currency>> CurrenciesOfAsync(SaleList list, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(list);
        var own = Currencies.Of(list.Currency);
        var (sold, products) = await AmountsAsync(list.Id, ct);
        return [.. Currencies.All.Where(c => Currencies.CanChange(own, c, sold, products)).UnionBy([own], c => c.Code)];
    }

    /// <summary>The currency a new list begins with: that of the person's last one; null when they have none.</summary>
    public Task<string?> LastCurrencyAsync(long personId, CancellationToken ct = default)
        => db.ListsOf(personId).OrderByDescending(l => l.OwnerId == personId).ThenByDescending(l => l.CreateDate).Select(l => l.Currency).FirstOrDefaultAsync(ct)!;

    /// <summary>
    /// Deletes a list for good, with its categories, products and pictures. With sales only when <paramref name="withSales"/> says so (the person typed the name of the list):
    /// then they go too.
    /// </summary>
    public async Task<Outcome<Done>> DeleteAsync(SaleActor me, Guid id, bool withSales, CancellationToken ct = default)
    {
        List<long> people = [];
        List<Guid> files = [];
        var outcome = await ListLock.RunAsync<Done>(db, id, async () =>
        {
            switch (await RoleAsync(me.PersonId, id, ct))
            {
                case null:
                    return Problem.NotFound();
                case not ListRole.Owner:
                    return Problem.Forbidden();
            }

            if (!withSales && await db.Sales.AnyAsync(s => s.ListId == id, ct))
            {
                return Problem.Conflict("has_sales", "Lists.HasSales");
            }

            people = await PeopleOfAsync(id, ct);
            files = await db.Pictures.Where(p => p.ListId == id).Select(p => p.Id).ToListAsync(ct);
            await db.Lists.Where(l => l.Id == id).ExecuteDeleteAsync(ct);
            return Done.It;
        }, ct);

        if (outcome.Ok)
        {
            pictures.Delete(files);
            signals.Changed(people);
        }

        return outcome;
    }

    // ---- categories --------------------------------------------------------------------------------------------------------------------------------------

    public async Task<Outcome<Category>> SaveCategoryAsync(SaleActor me, Guid listId, Guid id, Category input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var name = Limits.CleanName(input.Name);
        if (Check(id, name, Limits.CategoryName, input.Color, input.Icon) is { } problem)
        {
            return problem;
        }

        var saved = await WriteAsync(me, listId, async () =>
        {
            var (list, denied) = await ChangeableAsync(me, listId, ct);
            if (list is null)
            {
                return denied!;
            }

            var category = await db.Categories.FirstOrDefaultAsync(c => c.Id == id, ct);
            if (category is not null && category.ListId != listId)
            {
                return Problem.NotFound();
            }

            var created = category is null;
            category ??= db.Categories.Add(new CategoryRow { Id = id, ListId = listId }).Entity;
            category.Name = name;
            category.Color = input.Color;
            category.Icon = input.Icon;
            category.SortOrder = input.SortOrder;
            category.IsActive = input.IsActive;
            return await SaveListAsync(list, ct) with { Created = created };
        }, ct);
        return saved.Ok ? new Outcome<Category>(saved.Value!.Categories.First(c => c.Id == id), Created: saved.Created) : saved.Problem!;
    }

    /// <summary>Deletes a category; its products keep living without one.</summary>
    public async Task<Outcome<Done>> DeleteCategoryAsync(SaleActor me, Guid listId, Guid id, CancellationToken ct = default) => await DoneAsync(WriteAsync(me, listId, async () =>
    {
        var (list, denied) = await ChangeableAsync(me, listId, ct);
        if (list is null)
        {
            return denied!;
        }

        if (!await db.Categories.AnyAsync(c => c.Id == id && c.ListId == listId, ct))
        {
            return Problem.NotFound();
        }

        await db.Categories.Where(c => c.Id == id).ExecuteDeleteAsync(ct);
        return await TouchAsync(list, ct);
    }, ct));

    // ---- products ----------------------------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Makes or changes a product. Its version names its name, price, kind and tax rate for good: a known <see cref="Product.VersionId"/> with other ones is a conflict, and one
    /// that was the product's before never becomes its present one again (only the rest is taken). A tax rate or barcode that is left out stays (an app from before knows
    /// neither); <see cref="TaxRates.None"/> and an empty code take them away. A category the list does not have (any more) is left out; the picture is not the product's to
    /// change here.
    /// </summary>
    public async Task<Outcome<Product>> SaveProductAsync(SaleActor me, Guid listId, Guid id, Product input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var name = Limits.CleanName(input.Name);
        if (Check(id, name, Limits.ProductName, input.Color, input.Icon) is { } problem)
        {
            return problem;
        }

        if (input.VersionId == Guid.Empty)
        {
            return Problem.Invalid("versionId", "Api.Invalid.Id");
        }

        if (input.PriceCents is < 0 or > Limits.MaxPriceCents)
        {
            return Problem.Invalid("priceCents", "Products.Price.Invalid");
        }

        if (!Enum.IsDefined(input.Kind))
        {
            return Problem.Invalid("kind", "Api.Invalid.Value");
        }

        if (input.TaxRate is { } sent && !TaxRates.IsValid(sent))
        {
            return Problem.Invalid("taxRate", "Products.Tax.Invalid", TaxRates.Plain(810, Localization.Languages.Current));
        }

        var code = input.Barcode is null ? null : Barcodes.Clean(input.Barcode);
        if (code is { Length: > 0 } && !Barcodes.IsValid(code))
        {
            return Problem.Invalid("barcode", "Products.Barcode.Invalid", Barcodes.MaxLength);
        }

        var saved = await WriteAsync(me, listId, async () =>
        {
            var (list, denied) = await ChangeableAsync(me, listId, ct);
            if (list is null)
            {
                return denied!;
            }

            var product = await db.Products.FirstOrDefaultAsync(p => p.Id == id, ct);
            if (product is not null && product.ListId != listId)
            {
                return Problem.NotFound();
            }

            var version = await db.Versions.AsNoTracking().FirstOrDefaultAsync(v => v.Id == input.VersionId, ct);
            var rate = input.TaxRate is { } given ? TaxRates.Clean(given) : version is not null ? version.TaxRate : product?.TaxRate;
            if (version is not null && (version.ListId != listId || version.ProductId != id || !Mapping.Record(version).IsSameAs(name, input.PriceCents, input.Kind, rate)))
            {
                return Problem.Conflict("version_conflict", "Products.VersionConflict");
            }

            // a device that had no network when the price was changed sends the version of before, whatever it changed itself: the price that counts now stays
            var isOld = version is not null && product is not null && product.VersionId != version.Id;
            if (isOld)
            {
                rate = product!.TaxRate;
            }

            if (list.IsFiscal && input.IsActive)
            {
                // what the security device signs knows the rates of Germany, and a receipt says why there is none
                if (!FiscalRules.IsAllowed(rate))
                {
                    return Problem.Invalid("taxRate", "Fiscal.Rate");
                }

                if (rate is null && !await db.Businesses.AnyAsync(b => b.OwnerId == list.OwnerId && b.ExemptNote != null, ct))
                {
                    return Problem.Invalid("taxRate", "Fiscal.RateNeeded");
                }
            }

            var created = product is null;
            product ??= db.Products.Add(new ProductRow { Id = id, ListId = listId }).Entity;
            if (version is null)
            {
                db.Versions.Add(new VersionRow { Id = input.VersionId, ListId = listId, ProductId = id, Name = name, PriceCents = input.PriceCents, Kind = input.Kind, TaxRate = rate });
            }

            if (!isOld)
            {
                product.VersionId = input.VersionId;
                product.Name = name;
                product.PriceCents = input.PriceCents;
                product.Kind = input.Kind;
                product.TaxRate = rate;
            }

            product.Barcode = code is null ? product.Barcode : code.Length == 0 ? null : code;
            product.CategoryId = input.CategoryId is { } c && await db.Categories.AnyAsync(x => x.Id == c && x.ListId == listId, ct) ? c : null;
            product.Color = input.Color;
            product.Icon = input.Icon;
            product.SortOrder = input.SortOrder;
            product.IsActive = input.IsActive;
            return await SaveListAsync(list, ct) with { Created = created };
        }, ct);
        return saved.Ok ? new Outcome<Product>(saved.Value!.Products.First(p => p.Id == id), Created: saved.Created) : saved.Problem!;
    }

    /// <summary>
    /// Deletes a product that was never sold; one with sales is archived instead (<see cref="Product.IsActive"/>). Its versions stay: a till without a network may have sold it
    /// already, and those sales count when they come.
    /// </summary>
    public async Task<Outcome<Done>> DeleteProductAsync(SaleActor me, Guid listId, Guid id, CancellationToken ct = default)
    {
        Guid? picture = null;
        var outcome = await DoneAsync(WriteAsync(me, listId, async () =>
        {
            var (list, denied) = await ChangeableAsync(me, listId, ct);
            if (list is null)
            {
                return denied!;
            }

            var product = await db.Products.AsNoTracking().FirstOrDefaultAsync(p => p.Id == id && p.ListId == listId, ct);
            if (product is null)
            {
                return Problem.NotFound();
            }

            if (await db.SaleLines.AnyAsync(l => l.ProductId == id, ct))
            {
                return Problem.Conflict("has_sales", "Products.HasSales");
            }

            picture = product.ImageId;
            await db.Products.Where(p => p.Id == id).ExecuteDeleteAsync(ct);
            await db.Pictures.Where(p => p.Id == picture).ExecuteDeleteAsync(ct);
            return await TouchAsync(list, ct);
        }, ct));
        if (outcome.Ok && picture is { } file)
        {
            pictures.Delete([file]);
        }

        return outcome;
    }

    /// <summary>The order of the categories and products: as named, the ones left out behind them as they were; an unknown id is passed over.</summary>
    public async Task<Outcome<Done>> OrderAsync(SaleActor me, Guid listId, OrderInput input, CancellationToken ct = default) => await DoneAsync(WriteAsync(me, listId, async () =>
    {
        var (list, denied) = await ChangeableAsync(me, listId, ct);
        if (list is null)
        {
            return denied!;
        }

        Number(await db.Categories.Where(c => c.ListId == listId).ToListAsync(ct), input.Categories, c => c.Id, c => (c.SortOrder, c.Name), (c, n) => c.SortOrder = n);
        Number(await db.Products.Where(p => p.ListId == listId).ToListAsync(ct), input.Products, p => p.Id, p => (p.SortOrder, p.Name), (p, n) => p.SortOrder = n);
        return await SaveListAsync(list, ct);
    }, ct));

    private static void Number<T>(List<T> rows, List<Guid>? order, Func<T, Guid> id, Func<T, (int, string)> now, Action<T, int> set)
    {
        if (order is not { Count: > 0 })
        {
            return;
        }

        var place = order.Distinct().Select((x, i) => (x, i)).ToDictionary(x => x.x, x => x.i);
        var number = 0;
        foreach (var row in rows.OrderBy(r => place.TryGetValue(id(r), out var p) ? p : int.MaxValue).ThenBy(now))
        {
            set(row, number += 10);
        }
    }

    // ---- pictures ----------------------------------------------------------------------------------------------------------------------------------------

    /// <summary>The picture of a product; a new picture has a new id, the old one is gone. The space of the owner has to have room for it.</summary>
    public async Task<Outcome<Product>> SavePictureAsync(SaleActor me, Guid listId, Guid productId, ReadOnlyMemory<byte> bytes, CancellationToken ct = default)
    {
        if (bytes.Length > Limits.ImageBytes)
        {
            return new Problem(ProblemKind.TooLarge, "too_large", Localization.Text.T("Products.Image.TooLarge"), "image");
        }

        // the role first: somebody who may not change the list hears that, not what is wrong with the picture
        if (await DeniedAsync(me, listId, ct) is { } no)
        {
            return no;
        }

        if (PictureStore.TypeOf(bytes.Span) is not { } type)
        {
            return Problem.Invalid("image", "Products.Image.Invalid");
        }

        var owner = await db.Lists.Where(l => l.Id == listId).Select(l => l.OwnerId).FirstOrDefaultAsync(ct);
        if (await host.StorageProblemAsync(owner, bytes.Length, ct) is { } full)
        {
            return new Problem(ProblemKind.StorageFull, "storage_full", full, "image");
        }

        var id = Guid.NewGuid();
        await pictures.WriteAsync(id, bytes, ct);
        var outcome = await ChangePictureAsync(me, listId, productId, new PictureRow { Id = id, ListId = listId, ContentType = type, Size = bytes.Length }, ct);
        if (!outcome.Ok)
        {
            pictures.Delete([id]);
        }

        return outcome;
    }

    public Task<Outcome<Product>> DeletePictureAsync(SaleActor me, Guid listId, Guid productId, CancellationToken ct = default) => ChangePictureAsync(me, listId, productId, null, ct);

    private async Task<Outcome<Product>> ChangePictureAsync(SaleActor me, Guid listId, Guid productId, PictureRow? picture, CancellationToken ct)
    {
        Guid? old = null;
        var saved = await WriteAsync(me, listId, async () =>
        {
            var (list, denied) = await ChangeableAsync(me, listId, ct);
            if (list is null)
            {
                return denied!;
            }

            var product = await db.Products.FirstOrDefaultAsync(p => p.Id == productId && p.ListId == listId, ct);
            if (product is null)
            {
                return Problem.NotFound();
            }

            old = product.ImageId;
            if (picture is not null)
            {
                db.Pictures.Add(picture);
            }

            product.ImageId = picture?.Id;
            await db.Pictures.Where(p => p.Id == old).ExecuteDeleteAsync(ct);
            return await SaveListAsync(list, ct);
        }, ct);
        if (!saved.Ok)
        {
            return saved.Problem!;
        }

        if (old is { } file)
        {
            pictures.Delete([file]);
        }

        return saved.Value!.Products.First(p => p.Id == productId);
    }

    /// <summary>A picture for somebody who sees its list; null otherwise.</summary>
    public async Task<(Stream Content, string Type)?> OpenPictureAsync(long personId, Guid id, CancellationToken ct = default)
    {
        var type = await db.Pictures.Where(p => p.Id == id && db.ListsOf(personId).Any(l => l.Id == p.ListId)).Select(p => p.ContentType).FirstOrDefaultAsync(ct);
        return type is not null && pictures.OpenRead(id) is { } content ? (content, type) : null;
    }

    // ---- the frame of every change -----------------------------------------------------------------------------------------------------------------------

    private static Problem? Check(Guid id, string name, int max, string? color, string? icon)
    {
        if (id == Guid.Empty)
        {
            return Problem.Invalid("id", "Api.Invalid.Id");
        }

        if (name.Length == 0 || name.Length > max)
        {
            return Problem.Invalid("name", name.Length == 0 ? "Common.Name.Required" : "Api.Invalid.TooLong", max);
        }

        if (!Limits.IsColor(color))
        {
            return Problem.Invalid("color", "Api.Invalid.Color");
        }

        // an icon of a newer app is kept (it is shown as the general one)
        return icon is not { Length: > 0 and <= 40 } || icon.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '-') ? Problem.Invalid("icon", "Api.Invalid.Value") : null;
    }

    /// <summary>Why the person may not change a list: they do not see it, or only sell at it.</summary>
    private async Task<Problem?> DeniedAsync(SaleActor me, Guid listId, CancellationToken ct) => await RoleAsync(me.PersonId, listId, ct) switch
    {
        null => Problem.NotFound(),
        ListRole.Seller => Problem.Forbidden(),
        _ => null,
    };

    private async Task<(ListRow? List, Problem? Problem)> ChangeableAsync(SaleActor me, Guid listId, CancellationToken ct)
        => await DeniedAsync(me, listId, ct) is { } denied ? (null, denied) : (await db.Lists.FirstAsync(l => l.Id == listId, ct), null);

    /// <summary>Saves what was changed; only a real change raises the revision, so the same call again leaves everything as it is.</summary>
    private async Task<Outcome<bool>> SaveListAsync(ListRow list, CancellationToken ct)
    {
        db.ChangeTracker.DetectChanges();
        return db.ChangeTracker.HasChanges() ? await TouchAsync(list, ct) : new Outcome<bool>(false);
    }

    private async Task<Outcome<bool>> TouchAsync(ListRow list, CancellationToken ct)
    {
        list.Revision++;
        await db.SaveChangesAsync(ct);
        return true;
    }

    internal Task<List<long>> PeopleOfAsync(Guid listId, CancellationToken ct)
        => db.Lists.Where(l => l.Id == listId).Select(l => l.OwnerId).Concat(db.Members.Where(m => m.ListId == listId).Select(m => m.PersonId)).ToListAsync(ct);

    /// <summary>A change of a list under its lock; afterwards the people of the list are told, and the list is answered as the person sees it.</summary>
    private async Task<Outcome<SaleList>> WriteAsync(SaleActor me, Guid listId, Func<Task<Outcome<bool>>> change, CancellationToken ct)
    {
        var outcome = await ListLock.RunAsync(db, listId, change, ct);
        if (!outcome.Ok)
        {
            return outcome.Problem!;
        }

        if (outcome.Value)
        {
            signals.Changed(await PeopleOfAsync(listId, ct));
        }

        return await GetAsync(me.PersonId, listId, ct) is { } list ? new Outcome<SaleList>(list, Created: outcome.Created) : Problem.NotFound();
    }

    private static async Task<Outcome<Done>> DoneAsync(Task<Outcome<SaleList>> change) => await change is { Ok: false, Problem: { } problem } ? problem : Done.It;
}

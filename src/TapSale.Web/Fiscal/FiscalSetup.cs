using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using TapSale.Data;
using TapSale.Localization;
using TapSale.Services;

namespace TapSale.Fiscal;

/// <summary>What a person types about their business.</summary>
public sealed record BusinessInput(string? Name, string? Street, string? PostalCode, string? City, string? TaxNumber, string? VatId, string? ExemptNote);

/// <summary>A till with what the report to the tax office (§ 146a (4) AO, "Mein ELSTER") asks for.</summary>
public sealed record TillInfo(Guid Id, string Serial, string Name, DateTimeOffset Since, long Receipts, DateTimeOffset? Last);

public sealed record ClosingInfo(Guid Id, string Till, int Number, DateTimeOffset ClosedAt, int Records, long CashCents);

public sealed record OutageInfo(DateTimeOffset From, DateTimeOffset? To, string Reason);

/// <summary>Everything the page about the security device shows. <paramref name="HasKey"/> false: no key, or one this server cannot read any more.</summary>
public sealed record FiscalView(BusinessRow? Business, bool HasKey, TseRow? Device, List<TseRow> Former, List<TillInfo> Tills, List<ClosingInfo> Closings, List<OutageInfo> Outages, int Unclosed, int Unsigned, List<NamedId> Lists);

/// <summary>
/// Setting up the security device (TSE) of a business: who sells, the key of the provider, making the device, and which lists use it. Only for the owner's own lists; everything
/// about money and law is asked for by a person, nothing is turned on by itself.
/// </summary>
public sealed class FiscalSetup(TapSaleDb db, FiskalyClient tse, FiscalSecrets secrets, ClosingService closings, LiveSignals signals, ListService lists, IOptions<FiscalOptions> options, TimeProvider clock, ILogger<FiscalSetup> log)
{
    public bool IsLiveAllowed => options.Value.Live;

    public async Task<FiscalView> ViewAsync(SaleActor me, CancellationToken ct = default)
    {
        var business = await db.Businesses.AsNoTracking().FirstOrDefaultAsync(b => b.OwnerId == me.PersonId, ct);
        var devices = await db.Devices.AsNoTracking().Where(d => d.OwnerId == me.PersonId).OrderByDescending(d => d.CreateDate).ToListAsync(ct);
        var device = devices.FirstOrDefault(d => d.Id == business?.DeviceId);
        var own = db.FiscalRecords.AsNoTracking().Where(r => r.Till!.Device!.OwnerId == me.PersonId && r.Number != null);
        var tills = device is null ? [] : await db.Tills.AsNoTracking().Where(t => t.DeviceId == device.Id).OrderBy(t => t.CreateDate)
            .Select(t => new { t, Last = db.FiscalRecords.Where(r => r.TillId == t.Id).Max(r => r.EndedAt) }).ToListAsync(ct);
        var closed = await db.Closings.AsNoTracking().Where(c => c.Till!.Device!.OwnerId == me.PersonId).OrderByDescending(c => c.ClosedAt).ThenByDescending(c => c.Number).Take(50)
            .Select(c => new { c.Id, c.Till!.Serial, c.Number, c.ClosedAt, Records = db.FiscalRecords.Count(r => r.ClosingId == c.Id), Cash = db.FiscalRecords.Where(r => r.ClosingId == c.Id).Sum(r => (long?)r.TotalCents) ?? 0 }).ToListAsync(ct);
        var outages = await db.Outages.AsNoTracking().Where(o => db.Devices.Any(d => d.Id == o.DeviceId && d.OwnerId == me.PersonId)).OrderByDescending(o => o.From).Take(50).ToListAsync(ct);
        return new FiscalView(business, secrets.Access(business) is not null, device, [.. devices.Where(d => d.Id != device?.Id)],
            [.. tills.Select(x => new TillInfo(x.t.Id, x.t.Serial, x.t.Name, Mapping.Moment(x.t.CreateDate), x.t.LastReceipt, x.Last is { } last ? Mapping.Moment(last) : null))],
            [.. closed.Select(c => new ClosingInfo(c.Id, c.Serial, c.Number, Mapping.Moment(c.ClosedAt), c.Records, c.Cash))],
            [.. outages.Select(o => new OutageInfo(Mapping.Moment(o.From), o.To is { } to ? Mapping.Moment(to) : null, o.Reason))],
            await own.CountAsync(r => r.ClosingId == null, ct), await own.CountAsync(r => r.State == FiscalState.Failed, ct),
            await db.Lists.Where(l => l.OwnerId == me.PersonId && l.IsFiscal).OrderBy(l => l.Name).Select(l => new NamedId(l.Id.ToString(), l.Name)).ToListAsync(ct));
    }

    /// <summary>Who sells. A change closes the tills first: the records of before belong to the data of before (DSFinV-K 3.2).</summary>
    public async Task<Outcome<Done>> SaveBusinessAsync(SaleActor me, BusinessInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        (string Field, string Text, int Max, bool Needed)[] fields =
        [
            ("name", Limits.CleanName(input.Name), 60, true), ("street", Limits.CleanName(input.Street), 60, true), ("postalCode", Limits.CleanName(input.PostalCode), 10, true), ("city", Limits.CleanName(input.City), 62, true),
            ("taxNumber", Limits.CleanName(input.TaxNumber), 20, false), ("vatId", Limits.CleanName(input.VatId).Replace(" ", string.Empty, StringComparison.Ordinal), 15, false), ("exemptNote", Limits.CleanName(input.ExemptNote), 120, false),
        ];
        foreach (var (field, text, max, needed) in fields)
        {
            if (text.Length > max || (needed && text.Length == 0))
            {
                return text.Length == 0 ? Problem.Invalid(field, "Fiscal.Needed") : Problem.Invalid(field, "Api.Invalid.TooLong", max);
            }
        }

        if (fields[4].Text.Length == 0 && fields[5].Text.Length == 0)
        {
            return Problem.Invalid("taxNumber", "Fiscal.TaxNumber.Needed");
        }

        string? Maybe(int i) => fields[i].Text.Length == 0 ? null : fields[i].Text;
        await closings.CloseAllAsync(me.PersonId, ct);
        db.ChangeTracker.Clear();
        var row = await db.Businesses.FirstOrDefaultAsync(b => b.OwnerId == me.PersonId, ct) ?? db.Businesses.Add(new BusinessRow { OwnerId = me.PersonId }).Entity;
        (row.Name, row.Street, row.PostalCode, row.City) = (fields[0].Text, fields[1].Text, fields[2].Text, fields[3].Text);
        (row.TaxNumber, row.VatId, row.ExemptNote) = (Maybe(4), Maybe(5), Maybe(6));
        await db.SaveChangesAsync(ct);
        await TellAsync(me.PersonId, ct);
        return Done.It;
    }

    /// <summary>Takes a key when the provider knows it. A key of the live environment only where the host allows it (<see cref="FiscalOptions.Live"/>).</summary>
    public async Task<Outcome<Done>> ConnectAsync(SaleActor me, string? key, string? secret, CancellationToken ct = default)
    {
        var access = new TseAccess((key ?? string.Empty).Trim(), (secret ?? string.Empty).Trim());
        if (access.Key.Length is 0 or > 400 || access.Secret.Length is 0 or > 400)
        {
            return Problem.Invalid(access.Key.Length is 0 or > 400 ? "apiKey" : "apiSecret", "Fiscal.Needed");
        }

        var row = await db.Businesses.FirstOrDefaultAsync(b => b.OwnerId == me.PersonId, ct);
        if (row is null)
        {
            return Problem.Conflict("no_business", "Fiscal.BusinessFirst");
        }

        bool isTest;
        try
        {
            isTest = await tse.IsTestAsync(access, ct);
        }
        catch (TseException ex)
        {
            return ex.Status is System.Net.HttpStatusCode.Unauthorized or System.Net.HttpStatusCode.BadRequest or System.Net.HttpStatusCode.Forbidden ? Problem.Invalid("apiKey", "Fiscal.Key.Wrong") : Reached(ex);
        }

        if (!isTest && !options.Value.Live)
        {
            return Problem.Invalid("apiKey", "Fiscal.Key.Live");
        }

        if (row.DeviceId is not null && row.IsTest != isTest)
        {
            return Problem.Invalid("apiKey", "Fiscal.Key.Other");
        }

        (row.ApiKey, row.ApiSecret, row.IsTest) = (secrets.Protect(access.Key), secrets.Protect(access.Secret), isTest);
        await db.SaveChangesAsync(ct);
        return Done.It;
    }

    /// <summary>
    /// Makes the device: created, deployed, its PIN set, initialised. Every step is kept, so a try that was cut off goes on where it stopped – a live device costs money and can
    /// never be deleted. <paramref name="replace"/>: the present one is retired (it is defective, or its certificate ended) and a new one takes its place.
    /// </summary>
    public async Task<Outcome<Done>> MakeDeviceAsync(SaleActor me, bool replace = false, CancellationToken ct = default)
    {
        var business = await db.Businesses.FirstOrDefaultAsync(b => b.OwnerId == me.PersonId, ct);
        if (business is null || secrets.Access(business) is not { } access)
        {
            return Problem.Conflict("no_key", "Fiscal.KeyFirst");
        }

        var device = await db.Devices.Where(d => d.OwnerId == me.PersonId && d.State != TseState.Retired && (d.State != TseState.Ready || d.Id == business.DeviceId)).OrderBy(d => d.State == TseState.Ready).ThenByDescending(d => d.CreateDate).FirstOrDefaultAsync(ct);
        if (device is { State: TseState.Ready } && !replace)
        {
            return Done.It;
        }

        var before = device is { State: TseState.Ready } ? device : null;
        if (device is null || before is not null)
        {
            device = db.Devices.Add(new TseRow { Id = Guid.NewGuid(), OwnerId = me.PersonId, IsTest = business.IsTest }).Entity;
            await db.SaveChangesAsync(ct);
        }

        try
        {
            if (device.State == TseState.Created)
            {
                var made = await tse.CreateAsync(access, device.Id, ct);
                device.AdminPuk = made.Puk is { } puk ? secrets.Protect(puk) : device.AdminPuk;
                Describe(device, made);
                await db.SaveChangesAsync(CancellationToken.None);
                await tse.DeployAsync(access, device.Id, ct);
                device.State = TseState.Deployed;
                await db.SaveChangesAsync(CancellationToken.None);
            }

            if (device.State == TseState.Deployed)
            {
                var pin = FiscalSecrets.NewPin();
                device.AdminPin = secrets.Protect(pin);
                await db.SaveChangesAsync(CancellationToken.None);
                await tse.SetPinAsync(access, device.Id, secrets.Read(device.AdminPuk) ?? throw new TseException("The PUK of the device cannot be read."), pin, ct);
                device.State = TseState.PinSet;
                await db.SaveChangesAsync(CancellationToken.None);
            }

            if (device.State == TseState.PinSet)
            {
                Describe(device, await tse.InitializeAsync(access, device.Id, secrets.Read(device.AdminPin) ?? throw new TseException("The PIN of the device cannot be read."), ct));
            }
        }
        catch (TseException ex)
        {
            log.LogWarning("Making the security device {Device} stopped at {State}: {Reason}", device.Id, device.State, ex.Message);
            return Reached(ex);
        }

        if (before is not null)
        {
            await closings.CloseAllAsync(me.PersonId, ct);
            db.ChangeTracker.Clear();
            business = await db.Businesses.FirstAsync(b => b.OwnerId == me.PersonId, ct);
            before = await db.Devices.FirstAsync(d => d.Id == before.Id, ct);
            (before.State, before.RetiredAt) = (TseState.Retired, Mapping.Utc(clock.GetUtcNow()));
            var made = device;
            device = await db.Devices.FirstAsync(d => d.Id == made.Id, ct);
            (device.Serial, device.PublicKey, device.Certificate, device.Algorithm) = (made.Serial, made.PublicKey, made.Certificate, made.Algorithm);
            (device.TimeFormat, device.Encoding, device.CertificationId, device.IsTest) = (made.TimeFormat, made.Encoding, made.CertificationId, made.IsTest);
        }

        (device.State, device.ReadyAt, business.DeviceId) = (TseState.Ready, Mapping.Utc(clock.GetUtcNow()), device.Id);
        await db.SaveChangesAsync(CancellationToken.None);
        await TellAsync(me.PersonId, CancellationToken.None);
        return Done.It;
    }

    /// <summary>
    /// Whether the sales of a list go through the device. On needs a device, euros, and products with the general rate, the reduced one or none; off is told to the person by the
    /// page: what is sold then has no receipt of the law.
    /// </summary>
    public async Task<Outcome<Done>> UseAsync(SaleActor me, Guid listId, bool on, CancellationToken ct = default)
    {
        var outcome = await ListLock.RunAsync<bool>(db, listId, async () =>
        {
            switch (await lists.RoleAsync(me.PersonId, listId, ct))
            {
                case null:
                    return Problem.NotFound();
                case not ListRole.Owner:
                    return Problem.Forbidden();
            }

            var list = await db.Lists.FirstAsync(l => l.Id == listId, ct);
            if (list.IsFiscal == on)
            {
                return false;
            }

            if (on)
            {
                if (!await db.Businesses.AnyAsync(b => b.OwnerId == me.PersonId && db.Devices.Any(d => d.Id == b.DeviceId && d.State == TseState.Ready), ct))
                {
                    return Problem.Conflict("no_tse", "Fiscal.DeviceFirst");
                }

                if (list.Currency != FiscalRules.Currency)
                {
                    return Problem.Conflict("not_euro", "Fiscal.EuroOnly");
                }

                var products = await db.Products.AsNoTracking().Where(p => p.ListId == listId && p.IsActive).Select(p => new { p.Name, p.TaxRate }).ToListAsync(ct);
                if (products.FirstOrDefault(p => !FiscalRules.IsAllowed(p.TaxRate)) is { } odd)
                {
                    return new Problem(ProblemKind.Conflict, "tax_rate", Text.T("Fiscal.Rates", odd.Name));
                }

                if (products.Exists(p => p.TaxRate is null) && await db.Businesses.AnyAsync(b => b.OwnerId == me.PersonId && b.ExemptNote == null, ct))
                {
                    return new Problem(ProblemKind.Conflict, "no_note", Text.T("Fiscal.NoteNeeded", products.First(p => p.TaxRate is null).Name));
                }
            }

            list.IsFiscal = on;
            list.Revision = await ListLock.NextRevisionAsync(db, listId, ct);
            await db.SaveChangesAsync(ct);
            return true;
        }, ct);
        if (outcome is { Ok: true, Value: true })
        {
            signals.Changed(await lists.PeopleOfAsync(listId, ct));
        }

        return outcome.Ok ? Done.It : outcome.Problem!;
    }

    // ---- what the device signed, for the tax office --------------------------------------------------------------------------------------------------------

    /// <summary>Asks the device for everything it signed. It signs nothing for some 10 – 20 seconds.</summary>
    public async Task<Outcome<Guid>> AskForDataAsync(SaleActor me, Guid device, CancellationToken ct = default)
    {
        if (await MineAsync(me, device, ct) is not { } access)
        {
            return Problem.NotFound();
        }

        try
        {
            return (await tse.ExportAsync(access, device, Guid.NewGuid(), ct)).Id;
        }
        catch (TseException ex)
        {
            return Reached(ex);
        }
    }

    /// <summary>The state of that: <c>PENDING</c>, <c>WORKING</c>, <c>COMPLETED</c>, or what went wrong.</summary>
    public async Task<Outcome<TseExport>> DataStateAsync(SaleActor me, Guid device, Guid export, CancellationToken ct = default)
    {
        if (await MineAsync(me, device, ct) is not { } access)
        {
            return Problem.NotFound();
        }

        try
        {
            return await tse.ExportStateAsync(access, device, export, ct);
        }
        catch (TseException ex)
        {
            return Reached(ex);
        }
    }

    public async Task<Outcome<HttpResponseMessage>> DataAsync(SaleActor me, Guid device, Guid export, CancellationToken ct = default)
    {
        if (await MineAsync(me, device, ct) is not { } access)
        {
            return Problem.NotFound();
        }

        try
        {
            return await tse.DownloadAsync(access, device, export, ct);
        }
        catch (TseException ex)
        {
            return Reached(ex);
        }
    }

    private async Task<TseAccess?> MineAsync(SaleActor me, Guid device, CancellationToken ct)
        => await db.Devices.AnyAsync(d => d.Id == device && d.OwnerId == me.PersonId, ct) ? secrets.Access(await db.Businesses.AsNoTracking().FirstOrDefaultAsync(b => b.OwnerId == me.PersonId, ct)) : null;

    private static void Describe(TseRow device, TseInfo info)
    {
        (device.IsTest, device.Serial, device.PublicKey, device.Certificate) = (info.IsTest, info.Serial, info.PublicKey, info.Certificate);
        (device.Algorithm, device.TimeFormat, device.Encoding, device.CertificationId) = (info.Algorithm, info.TimeFormat, info.Encoding, info.CertificationId ?? device.CertificationId);
    }

    private static Problem Reached(TseException ex) => new(ProblemKind.Conflict, "tse", ex.Status is null ? Text.T("Fiscal.NotReached") : Text.T("Fiscal.Refused", ex.Message));

    /// <summary>The head of the receipts changed: the tills read the lists again.</summary>
    private async Task TellAsync(long owner, CancellationToken ct)
    {
        foreach (var list in await db.Lists.Where(l => l.OwnerId == owner && l.IsFiscal).Select(l => l.Id).ToListAsync(ct))
        {
            await ListLock.RunAsync<Done>(db, list, async () =>
            {
                await ListLock.NextRevisionAsync(db, list, ct);
                return Done.It;
            }, ct);
            signals.Changed(await lists.PeopleOfAsync(list, ct));
        }
    }
}

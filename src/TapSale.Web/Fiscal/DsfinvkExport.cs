using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using Microsoft.EntityFrameworkCore;
using TapSale.Data;
using TapSale.Domain.Reports;
using TapSale.Services;

namespace TapSale.Fiscal;

/// <summary>
/// The records of the closings as the tax office takes them: the DSFinV-K 2.4 (Digitale Schnittstelle der Finanzverwaltung für Kassensysteme) – a ZIP of CSV files with their
/// description <c>index.xml</c> and its DTD, both as the Federal Ministry of Finance publishes them. The columns of every file come from that description. It holds for records
/// until the end of 2028 (from 2029 on it is version 3.0).
/// </summary>
public sealed class DsfinvkExport(TapSaleDb db)
{
    public const string Version = "2.4";

    private const string Dtd = "gdpdu-01-09-2004.dtd";

    /// <summary>The closings of an owner from a day to a day (both with it), by the clock of Germany.</summary>
    public async Task<List<Guid>> ClosingsAsync(SaleActor me, DateOnly? from, DateOnly? to, CancellationToken ct = default)
    {
        var zone = Days.Zone("Europe/Berlin");
        var start = from is { } f ? Mapping.Utc(Days.Start(f, zone)) : DateTime.UnixEpoch;
        var end = to is { } t ? Mapping.Utc(Days.End(t, zone)) : DateTime.UnixEpoch.AddYears(500);
        return await db.Closings.Where(c => c.Till!.Device!.OwnerId == me.PersonId && c.ClosedAt >= start && c.ClosedAt < end).OrderBy(c => c.Till!.Serial).ThenBy(c => c.Number).Select(c => c.Id).ToListAsync(ct);
    }

    /// <summary>Writes the ZIP; nothing of somebody else's is in it, whatever ids are asked for.</summary>
    public async Task WriteAsync(SaleActor me, IReadOnlyList<Guid> closings, Stream output, CancellationToken ct = default)
    {
        var tables = new Tables();
        foreach (var id in closings)
        {
            var closing = await db.Closings.AsNoTracking().Include(c => c.Till!.Device).FirstOrDefaultAsync(c => c.Id == id && c.Till!.Device!.OwnerId == me.PersonId, ct);
            if (closing is not null)
            {
                var records = await db.FiscalRecords.AsNoTracking().Where(r => r.ClosingId == id).OrderBy(r => r.Number).ToListAsync(ct);
                await AddAsync(tables, closing, records, ct);
            }
        }

        using var zip = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true, Encoding.UTF8);
        foreach (var (name, content) in tables.Files())
        {
            await using var entry = await zip.CreateEntry(name, CompressionLevel.Optimal).OpenAsync(ct);
            await entry.WriteAsync(content, ct);
        }
    }

    private async Task AddAsync(Tables t, ClosingRow closing, List<FiscalRow> records, CancellationToken ct)
    {
        var master = ClosingService.MasterOf(closing);
        var zone = Days.Zone(master.TimeZone);
        var made = Local(closing.ClosedAt, zone);
        Dictionary<string, object?> Row(params (string Name, object? Value)[] values)
        {
            var row = new Dictionary<string, object?>(StringComparer.Ordinal) { ["Z_KASSE_ID"] = master.TillSerial, ["Z_ERSTELLUNG"] = made, ["Z_NR"] = closing.Number };
            foreach (var (name, value) in values)
            {
                row[name] = value;
            }

            return row;
        }

        // what counts for the closing: receipts, not orders that were given up
        var receipts = records.Where(r => r.Kind != FiscalKind.Abort).ToList();
        var cash = receipts.Sum(r => r.TotalCents);
        t.Add("cashpointclosing.csv", Row(("TAXONOMIE_VERSION", Version), ("Z_START_ID", Bon(records[0])), ("Z_ENDE_ID", Bon(records[^1])), ("NAME", master.Name), ("STRASSE", master.Street), ("PLZ", master.PostalCode),
            ("ORT", master.City), ("LAND", "DEU"), ("STNR", master.TaxNumber), ("USTID", master.VatId), ("Z_SE_ZAHLUNGEN", Euro(cash)), ("Z_SE_BARZAHLUNGEN", Euro(cash))));
        t.Add("location.csv", Row(("LOC_NAME", master.Name), ("LOC_STRASSE", master.Street), ("LOC_PLZ", master.PostalCode), ("LOC_ORT", master.City), ("LOC_LAND", "DEU"), ("LOC_USTID", master.VatId)));
        t.Add("cashregister.csv", Row(("KASSE_BRAND", "TapSale"), ("KASSE_MODELL", "TapSale"), ("KASSE_SERIENNR", master.TillSerial), ("KASSE_SW_BRAND", "TapSale"), ("KASSE_SW_VERSION", master.Version), ("KASSE_BASISWAEH_CODE", "EUR")));
        t.AddDevice(Row(("TSE_ID", 1), ("TSE_SERIAL", master.DeviceSerial), ("TSE_SIG_ALGO", master.Algorithm), ("TSE_ZEITFORMAT", master.TimeFormat), ("TSE_PD_ENCODING", master.Encoding), ("TSE_PUBLIC_KEY", master.PublicKey)), Plain(master.Certificate));
        foreach (var rate in records.SelectMany(FiscalService.LinesOf).Select(l => l.TaxRate).Append(null).Distinct().OrderBy(FiscalRules.Key))
        {
            t.Add("vat.csv", Row(("UST_SCHLUESSEL", FiscalRules.Key(rate)), ("UST_SATZ", (rate ?? 0) / 100m),
                ("UST_BESCHR", FiscalRules.Key(rate) switch { 1 => "Allgemeiner Steuersatz", 2 => "Ermäßigter Steuersatz", _ => "Umsatzsteuerfrei" })));
        }

        foreach (var group in receipts.SelectMany(r => FiscalService.LinesOf(r).Select(l => (Type: TypeOf(r, l), Key: FiscalRules.Key(l.TaxRate), l.TaxRate, l.TotalCents))).GroupBy(l => (l.Type, l.Key)).OrderBy(g => g.Key.Type, StringComparer.Ordinal).ThenBy(g => g.Key.Key))
        {
            var (gross, net, tax) = Split(group.Sum(l => l.TotalCents), group.First().TaxRate);
            t.Add("businesscases.csv", Row(("GV_TYP", group.Key.Type), ("GV_NAME", null), ("AGENTUR_ID", 0), ("UST_SCHLUESSEL", group.Key.Key), ("Z_UMS_BRUTTO", gross), ("Z_UMS_NETTO", net), ("Z_UST", tax)));
        }

        t.Add("payment.csv", Row(("ZAHLART_TYP", "Bar"), ("ZAHLART_NAME", "Bar"), ("Z_ZAHLART_BETRAG", Euro(cash))));
        t.Add("cash_per_currency.csv", Row(("ZAHLART_WAEH", "EUR"), ("ZAHLART_BETRAG_WAEH", Euro(cash))));

        foreach (var r in records)
        {
            await AddAsync(t, r, Row, zone, ct);
        }
    }

    private async Task AddAsync(Tables t, FiscalRow r, Func<(string, object?)[], Dictionary<string, object?>> row, TimeZoneInfo zone, CancellationToken ct)
    {
        Dictionary<string, object?> Row(params (string Name, object? Value)[] values) => row([("BON_ID", Bon(r)), .. values]);
        var lines = FiscalService.LinesOf(r);
        var isAbort = r.Kind == FiscalKind.Abort;
        t.Add("transactions.csv", Row(("BON_NR", r.Number), ("BON_TYP", isAbort ? FiscalRules.Abort : FiscalRules.Sale), ("BON_NAME", r.ListName), ("BON_STORNO", r.Kind == FiscalKind.Cancellation ? "1" : "0"),
            ("BON_START", Local(r.StartedAt, zone)), ("BON_ENDE", Local(r.EndedAt ?? r.StartedAt, zone)), ("BEDIENER_ID", r.SellerId), ("BEDIENER_NAME", r.SellerName), ("UMS_BRUTTO", Euro(r.TotalCents))));

        // the amounts as they stand on the receipt, to the cent
        foreach (var rate in lines.GroupBy(l => l.TaxRate).OrderBy(g => FiscalRules.Key(g.Key)))
        {
            var gross = isAbort ? 0 : rate.Sum(l => l.TotalCents);
            var tax = rate.Key is { } percent ? TaxRates.Included(gross, percent) : 0;
            t.Add("transactions_vat.csv", Row(("UST_SCHLUESSEL", FiscalRules.Key(rate.Key)), ("BON_BRUTTO", Euro(gross)), ("BON_NETTO", Euro(gross - tax)), ("BON_UST", Euro(tax))));
        }

        t.Add("datapayment.csv", r.TotalCents == 0
            ? Row(("ZAHLART_TYP", "Keine"), ("ZAHLWAEH_CODE", "EUR"), ("BASISWAEH_BETRAG", 0m))
            : Row(("ZAHLART_TYP", "Bar"), ("ZAHLART_NAME", "Bar"), ("ZAHLWAEH_CODE", "EUR"), ("BASISWAEH_BETRAG", Euro(r.TotalCents))));
        for (var i = 0; i < lines.Count; i++)
        {
            var l = lines[i];
            var position = (i + 1).ToString(CultureInfo.InvariantCulture);
            t.Add("lines.csv", Row(("POS_ZEILE", position), ("ARTIKELTEXT", l.Name), ("GV_TYP", TypeOf(r, l)), ("INHAUS", "0"), ("P_STORNO", "0"), ("AGENTUR_ID", 0),
                ("ART_NR", l.ProductId == Guid.Empty ? null : l.ProductId.ToString()), ("MENGE", (decimal)(l.TotalCents < 0 ? -l.Quantity : l.Quantity)), ("FAKTOR", 1m), ("EINHEIT", "Stück"), ("STK_BR", Euro(l.PriceCents))));
            var (gross, net, tax) = Split(l.TotalCents, l.TaxRate);
            t.Add("lines_vat.csv", Row(("POS_ZEILE", position), ("UST_SCHLUESSEL", FiscalRules.Key(l.TaxRate)), ("POS_BRUTTO", gross), ("POS_NETTO", net), ("POS_UST", tax)));
        }

        if (r.OriginalSaleId is { } original && await db.FiscalRecords.AsNoTracking().Include(x => x.Till).Include(x => x.Closing).FirstOrDefaultAsync(x => x.SaleId == original && x.Kind == FiscalKind.Sale && x.Number != null, ct) is { } first)
        {
            t.Add("references.csv", Row(("REF_TYP", "Transaktion"), ("REF_DATUM", first.Closing is { } c ? Local(c.ClosedAt, zone) : null), ("REF_Z_KASSE_ID", first.Till!.Serial), ("REF_Z_NR", first.Closing?.Number), ("REF_BON_ID", Bon(first))));
        }

        t.Add("transactions_tse.csv", r.State == FiscalState.Signed
            ? Row(("TSE_ID", 1), ("TSE_TANR", r.Transaction), ("TSE_TA_START", Log(r.Start)), ("TSE_TA_ENDE", Log(r.End)), ("TSE_TA_VORGANGSART", FiscalRules.ProcessType), ("TSE_TA_SIGZ", r.Counter), ("TSE_TA_SIG", r.Signature), ("TSE_VORGANGSDATEN", r.ProcessData))
            : Row(("TSE_ID", 1), ("TSE_TA_FEHLER", r.Error ?? FiscalService.NotReached)));
    }

    /// <summary>The number of a record at its till: counted without a gap over all closings.</summary>
    private static string Bon(FiscalRow r) => (r.Number ?? 0).ToString(CultureInfo.InvariantCulture);

    private static string TypeOf(FiscalRow r, SaleLine l) => r.Kind switch
    {
        FiscalKind.CashIn or FiscalKind.CashOut => "Geldtransit",
        FiscalKind.Difference => "DifferenzSollIst",
        _ => l.Kind switch { ProductKind.DepositCharge => "Pfand", ProductKind.DepositReturn => "PfandRueckzahlung", _ => "Umsatz" },
    };

    private static decimal Euro(long cents) => cents / 100m;

    private static (decimal Gross, decimal Net, decimal Tax) Split(long cents, int? rate)
    {
        var gross = Euro(cents);
        var net = rate is { } r ? Math.Round(gross / (1 + (r / 10000m)), 5, MidpointRounding.AwayFromZero) : gross;
        return (gross, net, gross - net);
    }

    private static string Local(DateTime utc, TimeZoneInfo zone) => TimeZoneInfo.ConvertTime(Mapping.Moment(utc), zone).ToString("yyyy-MM-dd'T'HH:mm:sszzz", CultureInfo.InvariantCulture);

    private static string? Log(DateTime? utc) => utc is { } at ? Moments.Write(Mapping.Moment(at)) : null;

    /// <summary>A certificate without the lines around it: only its base64.</summary>
    private static string Plain(string certificate) => string.Concat(certificate.Split('\n', '\r').Where(l => !l.StartsWith("-----", StringComparison.Ordinal)).Select(l => l.Trim()));

    // ---- the files -----------------------------------------------------------------------------------------------------------------------------------------

    /// <summary>The files by the official description: which columns in which order, numbers with how many decimals, texts how long.</summary>
    private sealed class Tables
    {
        private readonly XDocument _index;
        private readonly Dictionary<string, (List<(string Name, int? Decimals, int Max)> Columns, StringBuilder Text)> _files = new(StringComparer.Ordinal);
        private int _certificates = 2;

        public Tables()
        {
            using var stream = Resource("index.xml");
            _index = XDocument.Load(stream);
            foreach (var table in _index.Descendants("Table"))
            {
                var columns = table.Descendants("VariableColumn").Select(c => (Name: (string)c.Element("Name")!, Decimals: c.Element("Numeric") is { } n ? (int?)n.Element("Accuracy") ?? 0 : (int?)null, Max: (int?)c.Element("MaxLength") ?? int.MaxValue)).ToList();
                _files[(string)table.Element("URL")!] = (columns, new StringBuilder());
            }
        }

        public void Add(string file, Dictionary<string, object?> row)
        {
            var (columns, text) = _files[file];
            if (row.Keys.FirstOrDefault(k => columns.TrueForAll(c => c.Name != k)) is { } unknown)
            {
                throw new InvalidOperationException($"{file} has no column {unknown}.");
            }

            text.AppendJoin(';', columns.Select(c => Cell(row.GetValueOrDefault(c.Name), c.Decimals, c.Max))).Append("\r\n");
        }

        /// <summary>The device; a certificate longer than the two fields for it gets more of them (DSFinV-K 3.2.7).</summary>
        public void AddDevice(Dictionary<string, object?> row, string certificate)
        {
            var columns = _files["tse.csv"].Columns;
            var parts = (certificate.Length + 999) / 1000;
            for (; _certificates < parts; _certificates++)
            {
                var name = "TSE_ZERTIFIKAT_" + Roman(_certificates + 1);
                columns.Add((name, null, 1000));
                _index.Descendants("Table").First(x => (string)x.Element("URL")! == "tse.csv").Element("VariableLength")!
                    .Add(new XElement("VariableColumn", new XElement("Name", name), new XElement("Description", "Ggf. weitere 1.000 Zeichen des Zertifikats (in base64-Codierung)"), new XElement("AlphaNumeric"), new XElement("MaxLength", 1000)));
            }

            for (var i = 0; i < parts; i++)
            {
                row["TSE_ZERTIFIKAT_" + Roman(i + 1)] = certificate.Substring(i * 1000, Math.Min(1000, certificate.Length - (i * 1000)));
            }

            Add("tse.csv", row);
        }

        public IEnumerable<(string Name, byte[] Content)> Files()
        {
            yield return (Dtd, Bytes(Dtd));
            using var index = new MemoryStream();
            _index.Save(index);
            yield return ("index.xml", index.ToArray());
            foreach (var (name, (columns, text)) in _files)
            {
                yield return (name, Encoding.UTF8.GetBytes(string.Join(';', columns.Select(c => c.Name)) + "\r\n" + text));
            }
        }

        private static string Cell(object? value, int? decimals, int max)
        {
            if (value is null or "")
            {
                return decimals is null ? "\"\"" : string.Empty;
            }

            if (decimals is { } d)
            {
                return Convert.ToDecimal(value, CultureInfo.InvariantCulture).ToString("F" + d, CultureInfo.InvariantCulture).Replace('.', ',');
            }

            var text = string.Concat(value.ToString()!.Select(c => char.IsControl(c) ? ' ' : c)).Trim();
            return "\"" + (text.Length > max ? text[..max] : text).Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";
        }

        private static string Roman(int n) => n switch { 1 => "I", 2 => "II", 3 => "III", 4 => "IV", 5 => "V", 6 => "VI", 7 => "VII", 8 => "VIII", _ => throw new InvalidOperationException("A certificate of more than 8000 characters.") };

        private static Stream Resource(string name) => typeof(DsfinvkExport).Assembly.GetManifestResourceStream("TapSale.Web.Dsfinvk." + name)!;

        private static byte[] Bytes(string name)
        {
            using var stream = Resource(name);
            using var memory = new MemoryStream();
            stream.CopyTo(memory);
            return memory.ToArray();
        }
    }
}

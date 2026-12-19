using System.Globalization;
using Microsoft.Data.Sqlite;

namespace TapSale.Services.Takeover;

internal sealed record OldUser(long Id, string UserName, string DisplayName, string PasswordHash, int Role, bool IsActive, string Language, DateTime Created);

internal sealed record OldList(long Id, string Name, bool IsActive, int DisplayMode, DateTime Created);

internal sealed record OldAssignment(long UserId, long ListId);

internal sealed record OldCategory(long Id, long ListId, string Name, string Color, string Icon, int SortOrder, bool IsActive);

internal sealed record OldProduct(long Id, long ListId, string Name, long PriceCents, int Kind, long? CategoryId, string Color, string Icon, string? Image, int SortOrder, bool IsActive, int Version, DateTime Created);

internal sealed record OldVersion(long ProductId, int Version, string Name, long PriceCents, int Kind, DateTime Created);

internal sealed record OldShift(long Id, Guid Token, string? Name, long UserId, long ListId, long OpeningCents, long? CountedCents, DateTime Opened, DateTime? Closed);

internal sealed record OldSale(long Id, Guid Token, long UserId, long ListId, long? ShiftId, int Kind, long? OriginalId, DateTime Sold, DateTime Recorded, long TotalCents, long? TenderedCents, long? ChangeCents);

internal sealed record OldLine(long SaleId, long? ProductId, string Name, int Kind, int Version, long PriceCents, int Quantity, long TotalCents);

/// <summary>
/// The database of the TapSale of before (SQLite, <c>tabsale.db</c>), read once. It reads a copy: the old file and its write-ahead log are never touched, so the old server
/// can go on with them. A column the old version of the file does not have yet reads as missing.
/// </summary>
internal sealed class OldDatabase : IDisposable
{
    private readonly string _folder;
    private readonly SqliteConnection _connection;

    private OldDatabase(string folder, SqliteConnection connection)
    {
        _folder = folder;
        _connection = connection;
    }

    public static OldDatabase Open(string file)
    {
        var folder = Directory.CreateTempSubdirectory("tapsale-takeover-").FullName;
        foreach (var part in (string[])["", "-wal"])
        {
            if (File.Exists(file + part))
            {
                File.Copy(file + part, Path.Combine(folder, "old.db" + part));
            }
        }

        var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = Path.Combine(folder, "old.db"), Pooling = false }.ConnectionString);
        connection.Open();
        return new OldDatabase(folder, connection);
    }

    public List<OldUser> Users() => Read("AppUser", r => new OldUser(r.Long("Id"), r.Text("UserName"), r.Text("DisplayName"), r.Text("PasswordHash"), r.Int("Role"), r.Bool("IsActive"),
        r.TextOrNull("Language") ?? string.Empty, r.Moment("CreateDate")));

    public List<OldList> Lists() => Read("SaleList", r => new OldList(r.Long("Id"), r.Text("Name"), r.Bool("IsActive"), (int)(r.LongOrNull("CategoryDisplayMode") ?? 0), r.Moment("CreateDate")));

    public List<OldAssignment> Assignments() => Read("UserSaleList", r => new OldAssignment(r.Long("UserId"), r.Long("SaleListId")));

    public List<OldCategory> Categories() => Read("ProductCategory", r => new OldCategory(r.Long("Id"), r.Long("SaleListId"), r.Text("Name"), r.Text("Color"), r.Text("Icon"), r.Int("SortOrder"), r.Bool("IsActive")));

    public List<OldProduct> Products() => Read("Product", r => new OldProduct(r.Long("Id"), r.Long("SaleListId"), r.Text("Name"), r.Long("UnitPriceCents"), r.Int("Kind"), r.LongOrNull("ProductCategoryId"),
        r.TextOrNull("Color") ?? string.Empty, r.TextOrNull("Icon") ?? string.Empty, r.TextOrNull("ImagePath"), r.Int("SortOrder"), r.Bool("IsActive"), r.Int("Version"), r.Moment("CreateDate")));

    public List<OldVersion> Versions() => Read("ProductPriceVersion", r => new OldVersion(r.Long("ProductId"), r.Int("Version"), r.Text("Name"), r.Long("UnitPriceCents"), r.Int("Kind"), r.Moment("CreateDate")));

    public List<OldShift> Shifts() => Read("CashShift", r => new OldShift(r.Long("Id"), r.Id("Token"), r.TextOrNull("Name"), r.Long("UserId"), r.Long("SaleListId"), r.Long("OpeningCents"),
        r.LongOrNull("CountedClosingCents"), r.Moment("OpenedDate"), r.TextOrNull("ClosedDate") is null ? null : r.Moment("ClosedDate")));

    public List<OldSale> Sales() => Read("Sale", r => new OldSale(r.Long("Id"), r.Id("Token"), r.Long("UserId"), r.Long("SaleListId"), r.LongOrNull("CashShiftId"), r.Int("Kind"), r.LongOrNull("OriginalSaleId"),
        r.Moment("SoldDate"), r.Moment("CreateDate"), r.Long("TotalCents"), r.LongOrNull("TenderedCents"), r.LongOrNull("ChangeCents")));

    public List<OldLine> Lines() => Read("SaleLine", r => new OldLine(r.Long("SaleId"), r.LongOrNull("ProductId"), r.Text("ProductName"), r.Int("ProductKind"), r.Int("ProductVersion"), r.Long("UnitPriceCents"),
        r.Int("Quantity"), r.Long("LineTotalCents")));

    private List<T> Read<T>(string table, Func<Row, T> read)
    {
        using var command = _connection.CreateCommand();
        command.CommandText = $"SELECT * FROM \"{table}\" ORDER BY \"Id\"";
        using var reader = command.ExecuteReader();
        var columns = Enumerable.Range(0, reader.FieldCount).ToDictionary(reader.GetName, i => i, StringComparer.Ordinal);
        var rows = new List<T>();
        while (reader.Read())
        {
            rows.Add(read(new Row(reader, columns)));
        }

        return rows;
    }

    public void Dispose()
    {
        _connection.Dispose();
        try
        {
            Directory.Delete(_folder, recursive: true);
        }
        catch (IOException)
        {
            // a folder of the system's temporary files
        }
    }

    private readonly struct Row(SqliteDataReader reader, Dictionary<string, int> columns)
    {
        private bool Has(string column, out int at) => columns.TryGetValue(column, out at) && !reader.IsDBNull(at);

        public long? LongOrNull(string column) => Has(column, out var at) ? reader.GetInt64(at) : null;

        public long Long(string column) => LongOrNull(column) ?? throw new InvalidDataException($"The old database has no value for {column}.");

        public int Int(string column) => (int)Long(column);

        public bool Bool(string column) => Long(column) != 0;

        public string? TextOrNull(string column) => Has(column, out var at) ? reader.GetString(at) : null;

        public string Text(string column) => TextOrNull(column) ?? throw new InvalidDataException($"The old database has no value for {column}.");

        public Guid Id(string column) => Guid.Parse(Text(column));

        public DateTime Moment(string column) => Mapping.Utc(DateTimeOffset.Parse(Text(column), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal));
    }
}

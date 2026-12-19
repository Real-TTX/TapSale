using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace TapSale.Domain.Records;

/// <summary>
/// The JSON of the records (docs/APP-API.md): camelCase, enums as text, no nulls written, unknown fields ignored, moments in UTC with milliseconds and <c>Z</c>
/// (<see cref="Moments"/>). The contracts come from the source-generated <see cref="RecordJsonContext"/>, not from reflection: the desktop app publishes trimmed.
/// </summary>
public static class RecordFormat
{
    /// <summary>The options of the format (read only; <c>new JsonSerializerOptions(RecordFormat.Options)</c> for a variant).</summary>
    public static JsonSerializerOptions Options { get; } = Create();

    private static JsonSerializerOptions Create()
    {
        var options = new JsonSerializerOptions(RecordJsonContext.Default.Options) { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
        options.MakeReadOnly();
        return options;
    }
}

/// <summary>
/// Moments as TapSale keeps and writes them: UTC, whole milliseconds, <c>2026-12-19T17:30:00.000Z</c> (what JavaScript's <c>toISOString</c> writes). Read is every
/// ISO 8601 moment with an offset.
/// </summary>
public static class Moments
{
    public const string Format = "yyyy-MM-dd'T'HH:mm:ss.fff'Z'";

    /// <summary>The moment in UTC without what lies below a millisecond: the same moment sent twice is equal to the one kept.</summary>
    public static DateTimeOffset Clean(DateTimeOffset moment)
        => new(moment.UtcTicks - (moment.UtcTicks % TimeSpan.TicksPerMillisecond), TimeSpan.Zero);

    public static string Write(DateTimeOffset moment) => Clean(moment).ToString(Format, CultureInfo.InvariantCulture);
}

/// <summary>Writes a moment as <see cref="Moments.Format"/>.</summary>
public sealed class MomentConverter : JsonConverter<DateTimeOffset>
{
    public override DateTimeOffset Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => Moments.Clean(reader.GetDateTimeOffset());

    public override void Write(Utf8JsonWriter writer, DateTimeOffset value, JsonSerializerOptions options) => writer.WriteStringValue(Moments.Write(value));
}

/// <summary>The source-generated JSON contracts of the records (<see cref="RecordFormat.Options"/>).</summary>
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    PropertyNameCaseInsensitive = true,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    Converters = [typeof(MomentConverter)])]
[JsonSerializable(typeof(SaleList))]
[JsonSerializable(typeof(Category))]
[JsonSerializable(typeof(Product))]
[JsonSerializable(typeof(ProductVersion))]
[JsonSerializable(typeof(Shift))]
[JsonSerializable(typeof(Sale))]
[JsonSerializable(typeof(SaleInput))]
[JsonSerializable(typeof(SalesInput))]
[JsonSerializable(typeof(SalesAnswer))]
[JsonSerializable(typeof(ListMember))]
[JsonSerializable(typeof(List<ListMember>))]
[JsonSerializable(typeof(List<SaleList>))]
[JsonSerializable(typeof(List<Sale>))]
[JsonSerializable(typeof(List<SaleInput>))]
[JsonSerializable(typeof(List<Shift>))]
[JsonSerializable(typeof(List<ProductVersion>))]
[JsonSerializable(typeof(MeAnswer))]
[JsonSerializable(typeof(ListsAnswer))]
[JsonSerializable(typeof(WaitAnswer))]
[JsonSerializable(typeof(ListInput))]
[JsonSerializable(typeof(OrderInput))]
[JsonSerializable(typeof(CancelInput))]
[JsonSerializable(typeof(ShiftInput))]
[JsonSerializable(typeof(ShiftCloseInput))]
[JsonSerializable(typeof(FeedAnswer))]
[JsonSerializable(typeof(MemberInput))]
[JsonSerializable(typeof(FiscalStartInput))]
[JsonSerializable(typeof(FiscalAbortInput))]
[JsonSerializable(typeof(FiscalAnswer))]
[JsonSerializable(typeof(ApiError))]
[JsonSerializable(typeof(Reports.Report))]
public sealed partial class RecordJsonContext : JsonSerializerContext;

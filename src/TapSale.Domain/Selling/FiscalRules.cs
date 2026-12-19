using System.Globalization;
using System.Text;
using TapSale.Domain.Records;

namespace TapSale.Domain.Selling;

/// <summary>
/// What a certified security device (TSE) gets of a sale and what of it stands in the QR code: annex I of the DSFinV-K 2.4, the same for every maker of such a device. Cash only,
/// in euros: that is what TapSale sells for.
/// </summary>
public static class FiscalRules
{
    /// <summary>The process type of everything with a receipt, and of an order that was given up.</summary>
    public const string ProcessType = "Kassenbeleg-V1";

    /// <summary>The kinds of receipts (BON_TYP) TapSale makes.</summary>
    public const string Sale = "Beleg", Abort = "AVBelegabbruch";

    /// <summary>The only currency of a list with a security device.</summary>
    public const string Currency = "EUR";

    /// <summary>How long a till waits for the signature before it goes on and says that the device was not reached.</summary>
    public static readonly TimeSpan Patience = TimeSpan.FromSeconds(6);

    /// <summary>A sale that arrives later than this was made without a connection: it is recorded with that reason and never signed afterwards.</summary>
    public static readonly TimeSpan Late = TimeSpan.FromMinutes(2);

    /// <summary>The places of the amounts by tax rate: general, reduced, two average rates of farming (never used here), nothing.</summary>
    public const int Slots = 5;

    /// <summary>Whether a product with this rate may be sold at a list with a security device: the general rate, the reduced one, none.</summary>
    public static bool IsAllowed(int? rate) => rate is null or 1900 or 700;

    /// <summary>The place of a rate among the amounts; a rate that is not allowed has none.</summary>
    public static int Slot(int? rate) => rate switch { 1900 => 0, 700 => 1, null => Slots - 1, _ => throw new ArgumentOutOfRangeException(nameof(rate), rate, "Not a rate of a list with a TSE.") };

    /// <summary>The key of a rate in the DSFinV-K (annex 2): 1 general, 2 reduced, 6 free of tax.</summary>
    public static int Key(int? rate) => rate switch { 1900 => 1, 700 => 2, _ => 6 };

    /// <summary>What the lines come to at each place.</summary>
    public static long[] Amounts(IEnumerable<(int? Rate, long Cents)> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        var amounts = new long[Slots];
        foreach (var (rate, cents) in lines)
        {
            amounts[Slot(rate)] += cents;
        }

        return amounts;
    }

    /// <summary>The process data: <c>Beleg^75.33_7.99_0.00_0.00_0.00^83.32:Bar</c>. No payment is named when none was made.</summary>
    public static string ProcessData(string kind, IReadOnlyList<long> amounts, long cashCents)
        => new StringBuilder(kind).Append('^').AppendJoin('_', amounts.Select(Amount)).Append('^').Append(cashCents == 0 ? string.Empty : Amount(cashCents) + ":Bar").ToString();

    /// <summary>An amount as the device reads it: two decimals behind a point.</summary>
    public static string Amount(long cents) => (cents / 100m).ToString("0.00", CultureInfo.InvariantCulture);

    /// <summary>The text of the QR code of a receipt.</summary>
    public static string Code(string till, string processData, long transaction, long counter, DateTimeOffset start, DateTimeOffset end, string algorithm, string timeFormat, string signature, string publicKey)
        => string.Join(';', "V0", till, ProcessType, processData, transaction.ToString(CultureInfo.InvariantCulture), counter.ToString(CultureInfo.InvariantCulture), Moments.Write(start), Moments.Write(end),
            algorithm, timeFormat, signature, publicKey);
}

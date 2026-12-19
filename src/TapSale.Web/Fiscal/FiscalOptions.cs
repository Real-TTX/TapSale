namespace TapSale.Fiscal;

/// <summary>The settings of the security devices (TSE), section <c>TapSale:Tse</c> of the host's configuration.</summary>
public sealed class FiscalOptions
{
    public const string Section = "TapSale:Tse";

    /// <summary>The address of fiskaly SIGN DE (the middleware); the tests have one of their own.</summary>
    public string Address { get; set; } = "https://kassensichv-middleware.fiskaly.com";

    /// <summary>
    /// Whether keys of the live environment are taken. Off until the connection was tried with a device of the test environment: a live device costs money, cannot be
    /// deleted, and its receipts count.
    /// </summary>
    public bool Live { get; set; }

    /// <summary>How long the device has for the signature of one sale. Behind it the sale is recorded without: a customer does not wait for it.</summary>
    public int SignSeconds { get; set; } = 4;

    /// <summary>Making a device takes up to half a minute (fiskaly's documentation).</summary>
    public int SetupSeconds { get; set; } = 60;
}

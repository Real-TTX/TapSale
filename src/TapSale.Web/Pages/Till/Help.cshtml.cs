using Microsoft.Extensions.Options;
using TapSale.Fiscal;

namespace TapSale.Pages;

/// <summary>How to sell, and who in Germany may do that only with a certified security device (TSE).</summary>
public sealed class HelpModel(IOptions<FiscalOptions> options) : SalePageModel
{
    /// <summary>Real devices can be connected here, not only those for tests.</summary>
    public bool IsLive => options.Value.Live;

    public void OnGet()
    {
    }
}

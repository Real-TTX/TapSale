using Microsoft.AspNetCore.Mvc;
using TapSale.Localization;
using TapSale.Services;

namespace TapSale.Pages;

/// <summary>One sale with its lines, the cash and its shift; the owner and the managers of the list cancel it here.</summary>
public sealed class ReceiptModel(HistoryService history, SaleService sales) : SalePageModel
{
    public SaleDetails Details { get; private set; } = null!;

    /// <summary>Made with the page: the button pressed twice cancels once.</summary>
    [BindProperty] public Guid CancellationId { get; set; }

    /// <summary>Which till this browser is (js/shell.js), for a list with a security device.</summary>
    [BindProperty] public Guid? TillId { get; set; }

    public async Task<IActionResult> OnGetAsync(Guid id)
    {
        if (await history.GetAsync(Me, id, Ct) is not { } details)
        {
            return NotFound();
        }

        Details = details;
        return Page();
    }

    public async Task<IActionResult> OnPostCancelAsync(Guid id)
    {
        var cancelled = await sales.CancelAsync(Me, id, new CancelInput { Id = CancellationId, TillId = TillId }, Ct);
        if (!cancelled.Ok)
        {
            if (cancelled.Problem!.Kind is ProblemKind.NotFound or ProblemKind.Forbidden)
            {
                return Refused(cancelled.Problem);
            }

            FlashError(cancelled.Problem.Message);
        }
        else
        {
            Flash(Text.T("Receipt.Cancelled.Done"));
        }

        return RedirectToPage("/Till/Receipt", new { id });
    }
}

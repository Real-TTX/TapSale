using Microsoft.AspNetCore.Antiforgery;
using TapSale.Web.Services;

namespace TapSale.Web.Api;

public static class SaleApi
{
    public static IEndpointRouteBuilder MapSaleApi(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api").RequireAuthorization();
        group.MapPost("/sales/sync", SyncSales);
        group.MapPost("/sales/{id:long}/cancel", CancelSale).RequireAuthorization("Manager");
        group.MapPost("/shifts/open", OpenShift);
        group.MapPost("/shifts/{token:guid}/close", CloseShift);
        return app;
    }

    private static async Task<IResult> SyncSales(HttpContext http, SyncRequest request, SaleService sales, IAntiforgery antiforgery)
    {
        await antiforgery.ValidateRequestAsync(http);
        var result = await sales.SyncAsync(request.Sales);
        return result.IsOk ? Results.Ok(new { accepted = result.Value }) : Refusal(result);
    }

    private static async Task<IResult> CancelSale(long id, HttpContext http, SaleService sales, IAntiforgery antiforgery)
    {
        await antiforgery.ValidateRequestAsync(http);
        var result = await sales.CancelAsync(id);
        return result.IsOk ? Results.Ok(new { Id = result.Value }) : Refusal(result);
    }

    private static async Task<IResult> OpenShift(HttpContext http, ShiftOpenRequest request, SaleService sales, IAntiforgery antiforgery)
    {
        await antiforgery.ValidateRequestAsync(http);
        var result = await sales.OpenShiftAsync(request.SaleListId, request.OpeningCents);
        return result.IsOk ? Results.Ok(new { Token = result.Value }) : Refusal(result);
    }

    private static async Task<IResult> CloseShift(Guid token, HttpContext http, ShiftCloseRequest request, SaleService sales, IAntiforgery antiforgery)
    {
        await antiforgery.ValidateRequestAsync(http);
        var result = await sales.CloseShiftAsync(token, request.CountedCents, request.Name);
        return result.IsOk ? Results.Ok() : Refusal(result);
    }

    /// <summary>The answer for an operation the service refused.</summary>
    private static IResult Refusal(SaleResult result) => result.Outcome switch
    {
        SaleOutcome.BadRequest => Results.BadRequest(new { error = result.Error }),
        SaleOutcome.Forbidden => Results.Forbid(),
        SaleOutcome.NotFound => Results.NotFound(),
        SaleOutcome.Conflict => result.Error is null ? Results.Conflict() : Results.Conflict(new { error = result.Error }),
        _ => throw new InvalidOperationException("An operation that went through has no refusal.")
    };

    public sealed record SyncRequest(List<SaleInput> Sales);
    public sealed record ShiftOpenRequest(long SaleListId, long OpeningCents);
    public sealed record ShiftCloseRequest(long CountedCents, string? Name);
}

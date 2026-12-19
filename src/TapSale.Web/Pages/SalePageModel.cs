using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using TapSale.Data;
using TapSale.Localization;
using TapSale.Services;

namespace TapSale.Pages;

/// <summary>
/// What every page of TapSale behind the host's sign-in needs: the person (from the host's actor), their time zone and language. Before a handler runs, the person exists in
/// TapSale. The pages only read the request and ask the services; who may do what is decided there.
/// </summary>
public abstract class SalePageModel : UiPageModel
{
    private CurrentPerson Person => HttpContext.RequestServices.GetRequiredService<CurrentPerson>();

    protected SaleActor Me => Person.Required;

    /// <summary>The time zone of the person: dates are shown and days are counted there.</summary>
    public string Zone => Me.TimeZone;

    public static string Language => Languages.Current;

    public override async Task OnPageHandlerExecutionAsync(PageHandlerExecutingContext context, PageHandlerExecutionDelegate next)
    {
        await TapSaleWeb.EnsurePersonAsync(HttpContext);
        await next();
    }

    /// <summary>What a service refused, at the field of the form; nothing else knows its names. Not found stays not found.</summary>
    protected IActionResult Refused(Problem problem, params (string Api, string Field)[] fields)
    {
        ArgumentNullException.ThrowIfNull(problem);
        if (problem.Kind == ProblemKind.NotFound && problem.Code == "not_found")
        {
            return NotFound();
        }

        if (problem.Kind == ProblemKind.Forbidden)
        {
            return StatusCode(StatusCodes.Status403Forbidden);
        }

        AddError(fields.FirstOrDefault(f => f.Api == problem.Field).Field, problem.Message);
        return Page();
    }

    /// <summary>The lists of the person, one of them by its id (404 when it is none of theirs).</summary>
    protected static string RoleText(ListRole role) => Text.T("Members.Role." + role);
}

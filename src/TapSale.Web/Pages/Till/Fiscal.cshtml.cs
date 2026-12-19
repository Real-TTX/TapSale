using Microsoft.AspNetCore.Mvc;
using TapSale.Fiscal;
using TapSale.Localization;
using TapSale.Services;

namespace TapSale.Pages;

/// <summary>The certified security device (TSE) of a person's own lists: who sells, the key, the device, the lists with it, and everything the tax office asks for.</summary>
public sealed class FiscalModel(FiscalSetup setup, ClosingService closings, DsfinvkExport records, ListService lists) : SalePageModel
{
    [BindProperty] public string? Name { get; set; }

    [BindProperty] public string? Street { get; set; }

    [BindProperty] public string? PostalCode { get; set; }

    [BindProperty] public string? City { get; set; }

    [BindProperty] public string? TaxNumber { get; set; }

    [BindProperty] public string? VatId { get; set; }

    [BindProperty] public string? ExemptNote { get; set; }

    [BindProperty] public string? ApiKey { get; set; }

    [BindProperty] public string? ApiSecret { get; set; }

    [BindProperty] public Guid ListId { get; set; }

    [BindProperty] public bool On { get; set; }

    [BindProperty(SupportsGet = true)] public Guid? Device { get; set; }

    /// <summary>What the device was asked to export.</summary>
    [BindProperty(SupportsGet = true)] public Guid? Export { get; set; }

    public FiscalView View { get; private set; } = null!;

    /// <summary>The person's own lists in euros.</summary>
    public List<SaleList> Lists { get; private set; } = [];

    public bool IsLiveAllowed => setup.IsLiveAllowed;

    public OutageInfo? Outage => View.Outages.FirstOrDefault(o => o.To is null);

    public async Task OnGetAsync() => await LoadAsync(isForm: false);

    public async Task<IActionResult> OnPostBusinessAsync()
        => await DoneAsync(await setup.SaveBusinessAsync(Me, new BusinessInput(Name, Street, PostalCode, City, TaxNumber, VatId, ExemptNote), Ct), Text.T("Common.Saved"), isForm: true,
            ("name", nameof(Name)), ("street", nameof(Street)), ("postalCode", nameof(PostalCode)), ("city", nameof(City)), ("taxNumber", nameof(TaxNumber)), ("vatId", nameof(VatId)), ("exemptNote", nameof(ExemptNote)));

    public async Task<IActionResult> OnPostKeyAsync()
    {
        var done = await setup.ConnectAsync(Me, ApiKey, ApiSecret, Ct);
        ApiSecret = null; // it is never sent back to the browser
        return await DoneAsync(done, Text.T("Fiscal.Key.Saved"), isForm: false, ("apiKey", nameof(ApiKey)), ("apiSecret", nameof(ApiSecret)));
    }

    /// <summary>Takes up to a minute, and goes on when the person leaves the page: nothing stays half done because of that.</summary>
    public async Task<IActionResult> OnPostDeviceAsync() => await DoneAsync(await setup.MakeDeviceAsync(Me, ct: CancellationToken.None), Text.T("Fiscal.Device.Made"));

    public async Task<IActionResult> OnPostReplaceAsync() => await DoneAsync(await setup.MakeDeviceAsync(Me, replace: true, CancellationToken.None), Text.T("Fiscal.Device.Made"));

    public async Task<IActionResult> OnPostUseAsync()
    {
        var name = (await lists.GetAsync(Me.PersonId, ListId, Ct))?.Name ?? string.Empty;
        return await DoneAsync(await setup.UseAsync(Me, ListId, On, Ct), Text.T(On ? "Fiscal.Lists.Switched" : "Fiscal.Lists.Switched.Off", name));
    }

    public async Task<IActionResult> OnPostCloseAsync()
    {
        Flash(Text.T("Fiscal.Closings.Done", await closings.CloseAllAsync(Me.PersonId, Ct)));
        return RedirectToPage("/Till/Fiscal");
    }

    /// <summary>The records of the tills as a ZIP.</summary>
    public async Task<IActionResult> OnPostRecordsAsync(string? from, string? to)
    {
        await closings.CloseAllAsync(Me.PersonId, Ct);
        var wanted = await records.ClosingsAsync(Me, Dates.ParseIso(from), Dates.ParseIso(to), Ct);
        if (wanted.Count == 0)
        {
            return Failed(Text.T("Fiscal.Export.Empty"));
        }

        // through a file, not the memory: these can be the records of years
        var file = new FileStream(Path.GetTempFileName(), FileMode.Open, FileAccess.ReadWrite, FileShare.None, 81920, FileOptions.DeleteOnClose | FileOptions.Asynchronous);
        try
        {
            await records.WriteAsync(Me, wanted, file, Ct);
            file.Position = 0;
        }
        catch
        {
            await file.DisposeAsync();
            throw;
        }

        return File(file, "application/zip", $"tapsale-dsfinvk-{Dates.Iso(Dates.Today(Zone))}.zip");
    }

    /// <summary>Asks the device for what it signed.</summary>
    public async Task<IActionResult> OnPostDataAsync()
    {
        var asked = await setup.AskForDataAsync(Me, Device ?? Guid.Empty, Ct);
        return asked.Ok ? RedirectToPage("/Till/Fiscal", null, new { export = asked.Value, device = Device }, "export") : Failed(asked.Problem!.Message);
    }

    /// <summary>The file of that, when it is ready; a small one is after some seconds.</summary>
    public async Task<IActionResult> OnGetDataAsync()
    {
        var (device, export) = (Device ?? Guid.Empty, Export ?? Guid.Empty);
        for (var i = 0; ; i++)
        {
            var state = await setup.DataStateAsync(Me, device, export, Ct);
            if (!state.Ok)
            {
                return Failed(state.Problem!.Message);
            }

            if (state.Value!.State == "COMPLETED")
            {
                var answer = await setup.DataAsync(Me, device, export, Ct);
                if (!answer.Ok)
                {
                    return Failed(answer.Problem!.Message);
                }

                Response.RegisterForDispose(answer.Value!);
                return File(await answer.Value!.Content.ReadAsStreamAsync(Ct), "application/x-tar", $"tapsale-tse-{Dates.Iso(Dates.Today(Zone))}.tar");
            }

            if (state.Value.State is "ERROR" or "CANCELLED")
            {
                return Failed(Text.T("Fiscal.Export.Tse.Failed", state.Value.Problem ?? state.Value.State));
            }

            if (i == 12)
            {
                FlashError(Text.T("Fiscal.Export.Tse.NotYet"));
                return RedirectToPage("/Till/Fiscal", null, new { export, device }, "export");
            }

            await Task.Delay(2000, Ct);
        }
    }

    private RedirectToPageResult Failed(string message)
    {
        FlashError(message);
        return RedirectToPage("/Till/Fiscal");
    }

    private async Task<IActionResult> DoneAsync(Outcome<Done> outcome, string message, bool isForm = false, params (string Api, string Field)[] fields)
    {
        if (outcome.Ok)
        {
            Flash(message);
            return RedirectToPage("/Till/Fiscal");
        }

        await LoadAsync(isForm);
        return Refused(outcome.Problem!, fields);
    }

    private async Task LoadAsync(bool isForm)
    {
        View = await setup.ViewAsync(Me, Ct);
        Lists = [.. (await lists.ListsAsync(Me.PersonId, Ct)).Lists.Where(l => l.Role == ListRole.Owner && l.Currency == FiscalRules.Currency && (l.IsActive || l.Fiscal is not null))];
        if (!isForm && View.Business is { } b)
        {
            (Name, Street, PostalCode, City, TaxNumber, VatId, ExemptNote) = (b.Name, b.Street, b.PostalCode, b.City, b.TaxNumber, b.VatId, b.ExemptNote);
        }
    }
}

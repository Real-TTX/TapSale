using Microsoft.AspNetCore.Mvc;
using TapSale.Localization;
using TapSale.Services;

namespace TapSale.Pages.Admin;

/// <summary>The settings of the installation (registration, public address) and what is in it; the same values as the platform API.</summary>
public sealed class SystemModel(InstanceService instance) : ShellPageModel
{
    [BindProperty] public bool RegistrationOpen { get; set; }

    [BindProperty] public string PublicUrl { get; set; } = string.Empty;

    /// <summary><c>MAT_PUBLIC_URL</c> sets the public address.</summary>
    public bool PublicUrlFixed => instance.PublicUrlFixed;

    public InstanceSnapshot Counts { get; private set; } = null!;

    public string Database { get; private set; } = string.Empty;

    public async Task OnGetAsync()
    {
        (RegistrationOpen, var url) = await instance.SettingsAsync();
        PublicUrl = url ?? string.Empty;
        await LoadAsync();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        if (await instance.SaveSettingsAsync(RegistrationOpen, PublicUrl) is { } problem)
        {
            AddError(problem.Field, problem.Message);
            await LoadAsync();
            return Page();
        }

        Flash(Text.T("Common.Saved"));
        return To("/Admin/System");
    }

    public async Task<IActionResult> OnPostCleanUpAsync()
    {
        var result = await instance.CleanUpAsync(Ct);
        Flash(Text.T("System.CleanedUp", result.Sessions, result.Codes, result.Files));
        return To("/Admin/System");
    }

    private async Task LoadAsync()
    {
        Counts = await instance.SnapshotAsync(Ct);
        Database = instance.DatabaseName();
    }
}

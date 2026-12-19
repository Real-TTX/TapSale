using Microsoft.AspNetCore.Mvc;
using TapSale.Data;
using TapSale.Localization;
using TapSale.Services;
using TapSale.Services.Accounts;

namespace TapSale.Pages.Admin.Users;

/// <summary>An account: name, address, role, whether it signs in, a new password. The last active administrator cannot lose the role, be switched off or be deleted.</summary>
public sealed class EditModel(UserAdmin users) : ShellPageModel
{
    [BindProperty(SupportsGet = true)] public long? Id { get; set; }

    [BindProperty] public string DisplayName { get; set; } = string.Empty;

    [BindProperty] public string Email { get; set; } = string.Empty;

    [BindProperty] public UserRole Role { get; set; } = UserRole.User;

    [BindProperty] public bool IsActive { get; set; } = true;

    [BindProperty] public string Password { get; set; } = string.Empty;

    /// <summary>The user name of before, while the account has no address.</summary>
    public string? UserName { get; private set; }

    public bool IsNew => Id is null;

    public bool IsSelf => Id == UserId;

    public List<Choice> Roles { get; } = [new("User", Text.T("Common.Role.User")), new("Admin", Text.T("Common.Role.Admin"))];

    public async Task<IActionResult> OnGetAsync()
    {
        if (Id is not { } id)
        {
            return Page();
        }

        if (await users.GetAsync(UserId, id, Ct) is not { } user)
        {
            return NotFound();
        }

        (DisplayName, Email, UserName, Role, IsActive) = (user.DisplayName, user.Email, user.UserName, user.Role, user.IsActive);
        return Page();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        var input = new UserInput(DisplayName, Email, Role, IsActive, Password);
        List<FieldError> errors;
        if (Id is not { } id)
        {
            (var created, errors) = await users.CreateAsync(UserId, input, Zone, Ct);
            if (created is not null)
            {
                Flash(Text.T("Users.Created", created.Email));
                return To("/Admin/Users");
            }
        }
        else
        {
            var saved = await users.UpdateAsync(UserId, id, input, SessionService.CurrentSessionId(HttpContext), Ct);
            if (!saved.Found)
            {
                return NotFound();
            }

            if (saved.Ok)
            {
                Flash(Text.T("Common.Saved"));
                return To("/Admin/Users");
            }

            errors = saved.Errors;
            UserName = (await users.GetAsync(UserId, id, Ct))?.UserName;
        }

        errors.ForEach(e => AddError(e.Field, e.Message));
        return Page();
    }

    public async Task<IActionResult> OnPostDeleteAsync()
    {
        switch (await users.DeleteAsync(UserId, Id ?? 0, Ct))
        {
            case UserDeleted.Done:
                Flash(Text.T("Users.Deleted", DisplayName));
                return To("/Admin/Users");
            case UserDeleted.CannotDelete:
                FlashError(Text.T("Users.CannotDelete"));
                return To($"/Admin/Users/Edit?id={Id}");
            default:
                return NotFound();
        }
    }
}

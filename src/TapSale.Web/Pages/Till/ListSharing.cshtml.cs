using Microsoft.AspNetCore.Mvc;
using TapSale.Localization;
using TapSale.Services;

namespace TapSale.Pages;

/// <summary>The people a sale list is shared with. Its owner changes them, a manager sees them.</summary>
public sealed class ListSharingModel(ListService lists, ShareService sharing) : ListPageModel(lists)
{
    [BindProperty] public string? Person { get; set; }

    [BindProperty] public ListRole Role { get; set; } = ListRole.Seller;

    /// <summary>The person a row is about.</summary>
    [BindProperty] public string? Member { get; set; }

    public List<ListMember> Members { get; private set; } = [];

    public string MyId => Mapping.IdOf(Me.PersonId);

    public IEnumerable<Choice> Roles { get; } = [.. new[] { ListRole.Seller, ListRole.Manager }.Select(r => new Choice(r.ToString(), Text.T("Members.Role." + r)))];

    public async Task<IActionResult> OnGetAsync(Guid id) => await ReadyAsync(id) ?? Page();

    public async Task<IActionResult> OnPostAddAsync(Guid id)
    {
        if (await ReadyAsync(id) is { } out_)
        {
            return out_;
        }

        var added = await sharing.AddAsync(Me, id, Person, Role, Ct);
        if (!added.Ok)
        {
            // nobody under this name is about the field, not about the page
            if (added.Problem!.Field is not null || added.Problem.Code != "not_found")
            {
                return Refused(added.Problem, ("person", nameof(Person)), ("role", nameof(Role)));
            }

            AddError(nameof(Person), added.Problem.Message);
            return Page();
        }

        Flash(Text.T("Members.Added", added.Value!.Name));
        return RedirectToPage("/Till/ListSharing", new { id });
    }

    public async Task<IActionResult> OnPostRoleAsync(Guid id)
    {
        var changed = await sharing.SetRoleAsync(Me, id, PersonOf(Member), Role, Ct);
        return await DoneAsync(id, changed.Problem, () => Text.T("Common.Saved"));
    }

    public async Task<IActionResult> OnPostRemoveAsync(Guid id)
    {
        if (await ReadyAsync(id) is { } out_)
        {
            return out_;
        }

        var name = Members.FirstOrDefault(m => m.Id == Member)?.Name ?? string.Empty;
        var gone = await sharing.RemoveAsync(Me, id, PersonOf(Member), Ct);
        return await DoneAsync(id, gone.Problem, () => Text.T("Members.Removed", name));
    }

    private static long PersonOf(string? id) => Mapping.TryPerson(id, out var person) ? person : 0;

    private async Task<IActionResult> DoneAsync(Guid id, Problem? problem, Func<string> message)
    {
        if (problem is null)
        {
            Flash(message());
        }
        else if (problem.Kind == ProblemKind.Forbidden || await Lists.RoleAsync(Me.PersonId, id, Ct) is null)
        {
            return Refused(problem);
        }
        else
        {
            FlashError(problem.Message);
        }

        return RedirectToPage("/Till/ListSharing", new { id });
    }

    private async Task<IActionResult?> ReadyAsync(Guid id)
    {
        if (await LoadAsync(id, toChange: true) is { } out_)
        {
            return out_;
        }

        var members = await sharing.MembersAsync(Me, id, Ct);
        Members = members.Value ?? [];
        return members.Ok ? null : Refused(members.Problem!);
    }
}

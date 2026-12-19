using Microsoft.EntityFrameworkCore;
using TapSale.Data;

namespace TapSale.Services;

/// <summary>Who a list is shared with. The owner shares and takes back; a member may leave; the managers see who is there, a seller does not.</summary>
public sealed class ShareService(TapSaleDb db, ListService lists, PeopleService people, LiveSignals signals, ISaleHost host)
{
    public async Task<Outcome<List<ListMember>>> MembersAsync(SaleActor me, Guid listId, CancellationToken ct = default)
    {
        switch (await lists.RoleAsync(me.PersonId, listId, ct))
        {
            case null:
                return Problem.NotFound();
            case ListRole.Seller:
                return Problem.Forbidden();
        }

        var list = await db.Lists.AsNoTracking().Include(l => l.Owner).Include(l => l.Members).ThenInclude(m => m.Person).AsSplitQuery().FirstAsync(l => l.Id == listId, ct);
        return (List<ListMember>)[Record(list.Owner!, ListRole.Owner, me), .. list.Members.OrderByDescending(m => m.Role).ThenBy(m => m.Person!.DisplayName, StringComparer.CurrentCultureIgnoreCase)
            .Select(m => Record(m.Person!, m.Role, me))];
    }

    /// <summary>Shares the list with the one person <paramref name="typed"/> names exactly.</summary>
    public async Task<Outcome<ListMember>> AddAsync(SaleActor me, Guid listId, string? typed, ListRole? role, CancellationToken ct = default)
    {
        if (await OwnerOnlyAsync(me, listId, ct) is { } denied)
        {
            return denied;
        }

        if (role is not (ListRole.Manager or ListRole.Seller))
        {
            return Problem.Invalid("role", "Members.Role.Invalid");
        }

        if (string.IsNullOrWhiteSpace(typed))
        {
            return Problem.Invalid("person", "Members.Person.Required");
        }

        if (await host.FindPersonAsync(typed.Trim(), ct) is not { IsActive: true } person)
        {
            return new Problem(ProblemKind.NotFound, "person_unknown", Localization.Text.T("Members.Unknown"), "person");
        }

        if (person.Id == me.PersonId)
        {
            return new Problem(ProblemKind.Conflict, "already_member", Localization.Text.T("Members.IsYou"), "person");
        }

        await people.EnsureAsync(person, ct);
        var outcome = await WriteAsync(me, listId, async () =>
        {
            if (await db.Members.AnyAsync(m => m.ListId == listId && m.PersonId == person.Id, ct))
            {
                return new Problem(ProblemKind.Conflict, "already_member", Localization.Text.T("Members.Already"), "person");
            }

            db.Members.Add(new MemberRow { ListId = listId, PersonId = person.Id, Role = role.Value });
            return true;
        }, [person.Id], ct);
        return outcome.Ok
            ? new Outcome<ListMember>(new ListMember { Id = Mapping.IdOf(person.Id), Name = person.DisplayName, Email = person.Email, Role = role.Value }, Created: true)
            : outcome.Problem!;
    }

    public async Task<Outcome<ListMember>> SetRoleAsync(SaleActor me, Guid listId, long personId, ListRole? role, CancellationToken ct = default)
    {
        if (await OwnerOnlyAsync(me, listId, ct) is { } denied)
        {
            return denied;
        }

        if (role is not (ListRole.Manager or ListRole.Seller))
        {
            return Problem.Invalid("role", "Members.Role.Invalid");
        }

        Person? person = null;
        var outcome = await WriteAsync(me, listId, async () =>
        {
            var member = await db.Members.Include(m => m.Person).FirstOrDefaultAsync(m => m.ListId == listId && m.PersonId == personId, ct);
            if (member is null)
            {
                return Problem.NotFound("Members.Gone");
            }

            member.Role = role.Value;
            person = member.Person;
            return true;
        }, [], ct);
        return outcome.Ok ? Record(person!, role.Value, me) : outcome.Problem!;
    }

    /// <summary>Takes a person off the list (the owner), or leaves it (the person themselves). What they sold stays with the list.</summary>
    public async Task<Outcome<Done>> RemoveAsync(SaleActor me, Guid listId, long personId, CancellationToken ct = default)
    {
        var role = await lists.RoleAsync(me.PersonId, listId, ct);
        if (role is null)
        {
            return Problem.NotFound();
        }

        if (role != ListRole.Owner && personId != me.PersonId)
        {
            return Problem.Forbidden();
        }

        var outcome = await ListLock.RunAsync<bool>(db, listId, async () =>
        {
            if (await db.Members.Where(m => m.ListId == listId && m.PersonId == personId).ExecuteDeleteAsync(ct) == 0)
            {
                return Problem.NotFound("Members.Gone");
            }

            await ListLock.NextRevisionAsync(db, listId, ct);
            return true;
        }, ct);
        if (!outcome.Ok)
        {
            return outcome.Problem!;
        }

        signals.Changed([.. await lists.PeopleOfAsync(listId, ct), personId]);
        return Done.It;
    }

    private async Task<Problem?> OwnerOnlyAsync(SaleActor me, Guid listId, CancellationToken ct) => await lists.RoleAsync(me.PersonId, listId, ct) switch
    {
        null => Problem.NotFound(),
        ListRole.Owner => null,
        _ => Problem.Forbidden(),
    };

    private async Task<Outcome<bool>> WriteAsync(SaleActor me, Guid listId, Func<Task<Outcome<bool>>> change, IEnumerable<long> alsoTell, CancellationToken ct)
    {
        var outcome = await ListLock.RunAsync<bool>(db, listId, async () =>
        {
            // asked again under the lock: the list may have gone since
            if (await OwnerOnlyAsync(me, listId, ct) is { } denied)
            {
                return denied;
            }

            var result = await change();
            if (result.Ok)
            {
                await db.SaveChangesAsync(ct);
                await ListLock.NextRevisionAsync(db, listId, ct);
            }

            return result;
        }, ct);
        if (outcome.Ok)
        {
            signals.Changed([.. await lists.PeopleOfAsync(listId, ct), .. alsoTell]);
        }

        return outcome;
    }

    private static ListMember Record(Person person, ListRole role, SaleActor me)
        => new() { Id = Mapping.IdOf(person.Id), Name = Mapping.NameOf(person), Email = person.Email, Role = role, IsYou = person.Id == me.PersonId };
}

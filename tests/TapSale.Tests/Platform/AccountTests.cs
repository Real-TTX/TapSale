using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TapSale.Data;
using TapSale.Services;
using TapSale.Services.Accounts;
using TapSale.Services.Auth;

namespace TapSale.Tests.Platform;

/// <summary>Accounts and sessions: REVIEW 5, 11, 12 and 16.</summary>
public sealed class AccountTests(TapSaleFactory factory) : IClassFixture<TapSaleFactory>
{
    private static string Mail(string name) => name + Guid.NewGuid().ToString("N")[..6] + "@example.com";

    private Task<T> WithAsync<T>(Func<IServiceProvider, Task<T>> work) => factory.WithAsync(work);

    private async Task<User> AddAsync(string email, UserRole role = UserRole.User)
        => await WithAsync(async s => (await s.GetRequiredService<AccountService>().CreateAsync(email, "Somebody", TapSaleFactory.Password, role)).User!);

    private Task<UserSaved> ChangeAsync(User user, Func<UserInput, UserInput> change)
        => WithAsync(async s =>
        {
            var admin = await s.GetRequiredService<AppDbContext>().Users.Where(u => u.Email == TapSaleFactory.AdminEmail).Select(u => u.Id).SingleAsync();
            return await s.GetRequiredService<UserAdmin>().UpdateAsync(admin, user.Id, change(new UserInput(user.DisplayName, user.Email, user.Role, user.IsActive, string.Empty)), null);
        });

    /// <summary>REVIEW 5: the role was a claim of a cookie that lived ten years and was never read again.</summary>
    [DbFact]
    public async Task An_administrator_who_is_none_any_more_loses_the_rights_at_once()
    {
        var user = await AddAsync(Mail("admin"), UserRole.Admin);
        using var browser = await factory.SignedInAsync(user.Email);
        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync("/Admin/Users")).StatusCode);
        Assert.True((await ChangeAsync(user, i => i with { Role = UserRole.User })).Ok);
        Assert.NotEqual(HttpStatusCode.OK, (await browser.GetAsync("/Admin/Users")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync("/Account")).StatusCode);
    }

    /// <summary>REVIEW 12: old sessions stayed signed in after a new password, after switching an account off and after deleting it.</summary>
    [DbFact]
    public async Task A_new_password_or_an_account_that_is_switched_off_ends_every_session_and_app()
    {
        var user = await AddAsync(Mail("sara"));
        var device = await DeviceAsync(user);
        using (var old = await factory.SignedInAsync(user.Email))
        {
            Assert.Equal(HttpStatusCode.OK, (await device.GetAsync("/api/apps/v1/me")).StatusCode);
            Assert.True((await ChangeAsync(user, i => i with { Password = "Another12345" })).Ok);
            Assert.Equal(HttpStatusCode.Redirect, (await old.GetAsync("/Account")).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, (await device.GetAsync("/api/apps/v1/me")).StatusCode);
        }

        device = await DeviceAsync(user);
        using var browser = await factory.SignedInAsync(user.Email, "Another12345");
        Assert.True((await ChangeAsync(user, i => i with { IsActive = false })).Ok);
        Assert.Equal(HttpStatusCode.Redirect, (await browser.GetAsync("/Account")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await device.GetAsync("/api/apps/v1/me")).StatusCode);
        Assert.Null((await WithAsync(s => s.GetRequiredService<AccountService>().SignInAsync(user.Email, "Another12345"))).User);
    }

    [DbFact]
    public async Task The_own_new_password_keeps_only_the_session_that_chose_it()
    {
        var user = await AddAsync(Mail("ben"));
        var device = await DeviceAsync(user);
        using var here = await factory.SignedInAsync(user.Email);
        using var there = await factory.SignedInAsync(user.Email);
        Assert.Equal(HttpStatusCode.OK, (await here.SubmitAsync("/Account/Password", new() { ["Current"] = "wrong", ["New"] = "Another12345", ["Repeat"] = "Another12345" })).StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, (await here.SubmitAsync("/Account/Password", new() { ["Current"] = TapSaleFactory.Password, ["New"] = "Another12345", ["Repeat"] = "Another12345" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await here.GetAsync("/Account")).StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, (await there.GetAsync("/Account")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await device.GetAsync("/api/apps/v1/me")).StatusCode);
    }

    /// <summary>REVIEW 11: there was no limit on attempts. Eight wrong passwords lock the account for a while, also for the right one.</summary>
    [DbFact]
    public async Task Too_many_wrong_passwords_lock_the_account()
    {
        var user = await AddAsync(Mail("udo"));
        for (var i = 0; i < 8; i++) // said here, not taken from the code: a higher number there has to be noticed
        {
            Assert.Null((await WithAsync(s => s.GetRequiredService<AccountService>().SignInAsync(user.Email, "wrong"))).User);
        }

        Assert.Null((await WithAsync(s => s.GetRequiredService<AccountService>().SignInAsync(user.Email, TapSaleFactory.Password))).User);
        await WithAsync(s => s.GetRequiredService<AppDbContext>().Users.Where(u => u.Id == user.Id).ExecuteUpdateAsync(x => x.SetProperty(u => u.LockoutUntil, DateTime.UtcNow.AddSeconds(-1))));
        Assert.NotNull((await WithAsync(s => s.GetRequiredService<AccountService>().SignInAsync(user.Email, TapSaleFactory.Password))).User);

        // nobody learns from the answer whether an address has an account
        var unknown = await WithAsync(s => s.GetRequiredService<AccountService>().SignInAsync("nobody@example.com", "wrong"));
        var wrong = await WithAsync(s => s.GetRequiredService<AccountService>().SignInAsync(user.Email, "wrong"));
        Assert.Equal(unknown.Error, wrong.Error);
    }

    /// <summary>REVIEW 12: the last administrator could be demoted, switched off or deleted.</summary>
    [DbFact]
    public async Task The_last_administrator_stays_also_when_two_go_at_the_same_moment()
    {
        var other = await AddAsync(Mail("zweite"), UserRole.Admin);
        var first = await WithAsync(s => s.GetRequiredService<AppDbContext>().Users.AsNoTracking().SingleAsync(u => u.Email == TapSaleFactory.AdminEmail));
        await WithAsync(s => s.GetRequiredService<AppDbContext>().Users.Where(u => u.Role == UserRole.Admin && u.Id != other.Id && u.Id != first.Id).ExecuteUpdateAsync(x => x.SetProperty(u => u.Role, UserRole.User)));

        // both delete their own account at once: one of them stays
        var gone = await Task.WhenAll(new[] { first.Id, other.Id }.Select(id => Task.Run(() => WithAsync(async s =>
        {
            var user = await s.GetRequiredService<UserAdmin>().UpdateAsync(id, id == first.Id ? other.Id : first.Id, new UserInput("X", id == first.Id ? other.Email : first.Email, UserRole.User, true, string.Empty), null);
            return user.Ok;
        }))));
        Assert.Equal(1, gone.Count(x => x));
        var last = await WithAsync(s => s.GetRequiredService<AppDbContext>().Users.AsNoTracking().SingleAsync(u => u.Role == UserRole.Admin && u.IsActive));

        foreach (var change in new Func<UserInput, UserInput>[] { i => i with { Role = UserRole.User }, i => i with { IsActive = false } })
        {
            var saved = await WithAsync(s => s.GetRequiredService<UserAdmin>().UpdateAsync(last.Id, last.Id, change(new UserInput(last.DisplayName, last.Email, last.Role, true, string.Empty)), null));
            Assert.False(saved.Ok);
        }

        Assert.Equal(UserDeleted.CannotDelete, await WithAsync(s => s.GetRequiredService<UserAdmin>().DeleteAsync(last.Id, last.Id)));
        Assert.False(await WithAsync(s => s.GetRequiredService<AccountDataService>().EraseAsync(last.Id)));

        // the administrator of the other tests is back
        await WithAsync(s => s.GetRequiredService<AppDbContext>().Users.Where(u => u.Id == first.Id).ExecuteUpdateAsync(x => x.SetProperty(u => u.Role, UserRole.Admin)));
        SessionService.Invalidate();
    }

    /// <summary>REVIEW 12: deleting a person deleted their shifts. The records at other people's lists stay, without the name.</summary>
    [DbFact]
    public async Task A_deleted_person_leaves_the_records_of_others_whole()
    {
        var anna = await factory.PersonAsync("Anna" + Guid.NewGuid().ToString("N")[..6]);
        var sara = await factory.PersonAsync("Sara" + Guid.NewGuid().ToString("N")[..6]);
        var list = await anna.ListAsync();
        var own = await sara.ListAsync("Saras");
        await anna.ShareAsync(list.Id, sara, ListRole.Seller);
        var shift = await sara.OpenShiftAsync(list.Id);
        await sara.SellAsync(AppClient.Sale(list, shift: shift.Id));
        await sara.SellAsync(AppClient.Sale(own));

        var admin = await WithAsync(s => s.GetRequiredService<AppDbContext>().Users.Where(u => u.Email == TapSaleFactory.AdminEmail).Select(u => u.Id).SingleAsync());
        Assert.Equal(UserDeleted.Done, await WithAsync(s => s.GetRequiredService<UserAdmin>().DeleteAsync(admin, sara.PersonId)));

        var feed = await anna.FeedAsync(list.Id);
        Assert.Equal("Deleted account", Assert.Single(feed.Sales).Seller.Name);
        Assert.Equal((shift.Id, 10000L), (Assert.Single(feed.Shifts).Id, feed.Shifts[0].OpeningCents));
        Assert.NotNull(feed.Shifts[0].ClosedAt);
        Assert.Equal(shift.Id, feed.Sales[0].ShiftId);
        Assert.Equal(HttpStatusCode.Unauthorized, (await sara.GetAsync("me")).StatusCode);
        Assert.False(await WithAsync(s => s.GetRequiredService<TapSaleDb>().Lists.AnyAsync(l => l.Id == own.Id)));
    }

    /// <summary>REVIEW 16: every request wrote when a person was seen last.</summary>
    [DbFact]
    public async Task When_somebody_was_seen_is_written_every_few_minutes_only()
    {
        var user = await AddAsync(Mail("lena"));
        using var browser = await factory.SignedInAsync(user.Email);
        await browser.GetAsync("/Sale");
        Task<DateTime> SeenAsync() => WithAsync(s => s.GetRequiredService<AppDbContext>().Sessions.Where(x => x.UserId == user.Id).Select(x => x.LastSeenDate).SingleAsync());
        var seen = await SeenAsync();
        for (var i = 0; i < 5; i++)
        {
            SessionService.Invalidate(); // not from the cache: the row is read every time
            await browser.GetAsync("/Sale");
        }

        Assert.Equal(seen, await SeenAsync());
        await WithAsync(s => s.GetRequiredService<AppDbContext>().Sessions.Where(x => x.UserId == user.Id).ExecuteUpdateAsync(x => x.SetProperty(r => r.LastSeenDate, DateTime.UtcNow.AddMinutes(-6))));
        SessionService.Invalidate();
        await browser.GetAsync("/Sale");
        Assert.True(await SeenAsync() > DateTime.UtcNow.AddMinutes(-1));
    }

    private async Task<HttpClient> DeviceAsync(User user)
    {
        var name = user.Email.Split('@')[0];
        return (await factory.PersonAsync(name)).Http;
    }
}

/// <summary>The first minutes of a server.</summary>
public sealed class SetupTests(FreshFactory factory) : IClassFixture<FreshFactory>
{
    /// <summary>REVIEW 11: two first visitors at once both became administrator.</summary>
    [DbFact]
    public async Task The_first_account_is_the_administrator_and_only_the_first()
    {
        var start = factory.Browser();
        Assert.Equal("/Account/Register", (await start.GetAsync("/Account/Login")).Headers.Location!.ToString());
        var answers = await Task.WhenAll(Enumerable.Range(0, 6).Select(i => factory.Browser().SubmitAsync("/Account/Register",
            new() { ["DisplayName"] = "Nr " + i, ["Email"] = $"nr{i}@example.com", ["Password"] = TapSaleFactory.Password })));
        Assert.Equal(1, answers.Count(a => a.StatusCode == HttpStatusCode.Redirect));
        var user = await factory.WithAsync(s => s.GetRequiredService<AppDbContext>().Users.AsNoTracking().SingleAsync());
        Assert.Equal(UserRole.Admin, user.Role);

        // the registration is closed until the administrator opens it
        Assert.DoesNotContain("<form class=\"mat-form\"", await factory.Browser().GetStringAsync("/Account/Register"), StringComparison.Ordinal);
    }
}

/// <summary>A server with the usual limit of sign-ins.</summary>
public sealed class LimitedFactory() : TapSaleFactory(withAdmin: true, signInsPerMinute: null);

public sealed class SignInLimitTests(LimitedFactory factory) : IClassFixture<LimitedFactory>
{
    /// <summary>REVIEW 11: one address tries ten times a minute, whatever account it tries.</summary>
    [DbFact]
    public async Task One_address_has_ten_attempts_a_minute()
    {
        var browser = factory.Browser();
        var form = PageForm.Read(await browser.GetStringAsync("/Account/Login?local=1"), "<form class=\"mat-form\"");
        var codes = new List<HttpStatusCode>();
        for (var i = 0; i < 12; i++)
        {
            form["Email"] = $"nr{i}@example.com";
            form["Password"] = "wrong";
            codes.Add((await browser.PostAsync("/Account/Login?local=1", new FormUrlEncodedContent(form))).StatusCode);
        }

        Assert.Equal(10, codes.Count(c => c == HttpStatusCode.OK));
        Assert.Equal([HttpStatusCode.TooManyRequests, HttpStatusCode.TooManyRequests], codes[10..]);
        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync("/Account/Login?local=1")).StatusCode);
    }
}

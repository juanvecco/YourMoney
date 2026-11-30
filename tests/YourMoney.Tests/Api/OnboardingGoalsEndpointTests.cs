using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using YourMoney.Api.Controllers;
using YourMoney.Infrastructure.Data;
using YourMoney.Tests.Fixtures;

namespace YourMoney.Tests.Api;

public static class OnboardingGoalsEndpointTests
{
    public static async Task ReadsUpdatesAndClearsOnlyCurrentAccount()
    {
        TestAssert.True(typeof(OnboardingGoalsController).GetCustomAttributes(typeof(AuthorizeAttribute), true).Length > 0,
            "Goal preferences must require authentication");
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase($"goal-preference-{Guid.NewGuid():N}").Options;
        await using var db = new ApplicationDbContext(options);
        using var store = new UserStore<IdentityUser>(db);
        using var users = new UserManager<IdentityUser>(store, Options.Create(new IdentityOptions()),
            new PasswordHasher<IdentityUser>(), [], [], new UpperInvariantLookupNormalizer(),
            new IdentityErrorDescriber(), null, NullLogger<UserManager<IdentityUser>>.Instance);
        var first = new IdentityUser { UserName = "first@example.test", Email = "first@example.test" };
        var second = new IdentityUser { UserName = "second@example.test", Email = "second@example.test" };
        TestAssert.True((await users.CreateAsync(first)).Succeeded && (await users.CreateAsync(second)).Succeeded,
            "Accounts must be created for the test");
        await users.AddClaimAsync(second, new Claim("onboarding_goal", "cartao"));
        var controller = new OnboardingGoalsController(users, db, NullLogger<OnboardingGoalsController>.Instance) {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
        };
        controller.HttpContext.User = new ClaimsPrincipal(new ClaimsIdentity([
            new Claim("sub", first.Id)
        ], "test"));

        TestAssert.True(await controller.Put(new UpdateOnboardingGoalsRequest(["gastos", "saldo"])) is OkObjectResult,
            "The owner can save goals");
        TestAssert.True((await users.GetClaimsAsync(first)).Where(claim => claim.Type == "onboarding_goal")
            .Select(claim => claim.Value).SequenceEqual(["gastos", "saldo"]), "Both goals are persisted");
        TestAssert.True(await controller.Get() is OkObjectResult, "The owner can read goals");
        TestAssert.True(await controller.Put(new UpdateOnboardingGoalsRequest(["gastos", "gastos"])) is BadRequestObjectResult,
            "Repeated goals are rejected");
        TestAssert.True(await controller.Put(new UpdateOnboardingGoalsRequest(null)) is BadRequestObjectResult,
            "Missing list cannot clear goals accidentally");
        TestAssert.True(await controller.Put(new UpdateOnboardingGoalsRequest([])) is OkObjectResult,
            "The owner can explicitly clear goals");
        TestAssert.True(!(await users.GetClaimsAsync(first)).Any(claim => claim.Type == "onboarding_goal"),
            "Cleared goals remain undefined");
        TestAssert.True((await users.GetClaimsAsync(second)).Any(claim => claim.Type == "onboarding_goal" && claim.Value == "cartao"),
            "Another account's goals are untouched");
    }
}

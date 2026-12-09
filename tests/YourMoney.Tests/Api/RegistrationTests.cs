using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using YourMoney.Api.Controllers;
using YourMoney.Api.Extensions;
using YourMoney.Api.Models;
using YourMoney.Api.Services;
using YourMoney.Infrastructure.Data;
using YourMoney.Tests.Fixtures;

namespace YourMoney.Tests.Api;

public static class RegistrationTests
{
    public static async Task EmailRegistrationSkipsQuestionsAndRollsBackFailures()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddHttpContextAccessor();
        services.AddDbContext<ApplicationDbContext>(options =>
            options.UseInMemoryDatabase($"register-{Guid.NewGuid():N}"));
        services.AddIdentity<IdentityUser, IdentityRole>()
            .AddEntityFrameworkStores<ApplicationDbContext>().AddDefaultTokenProviders();
        services.Configure<JwtSettings>(settings => {
            settings.Secret = new string('s', 64);
            settings.Issuer = "test";
            settings.Audience = "test";
            settings.ExpirationInMinutes = 60;
        });
        services.AddScoped<JwtTokenService>();
        services.AddSingleton(TimeProvider.System);
        services.AddScoped<RegistrationInviteService>();
        var initial = new InitialDataStub();
        services.AddSingleton<IUsuarioDemonstracaoService>(initial);
        services.AddSingleton<IPasswordResetDeliveryService, PasswordResetStub>();

        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<IdentityUser>>();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        AuthController Controller() => new(
            scope.ServiceProvider.GetRequiredService<SignInManager<IdentityUser>>(), users,
            scope.ServiceProvider.GetRequiredService<JwtTokenService>(),
            scope.ServiceProvider.GetRequiredService<IPasswordResetDeliveryService>(),
            new ConfigurationBuilder().Build(), NullLogger<AuthController>.Instance,
            initial, scope.ServiceProvider.GetRequiredService<RegistrationInviteService>()) {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext {
                RequestServices = scope.ServiceProvider
            } }
        };

        var request = new UsuarioRegistro {
            Nome = "Maria", Email = "maria@example.test", Senha = "Senha123!", SenhaConfirmacao = "Senha123!"
        };
        TestAssert.True(await Controller().Registrar(request) is OkObjectResult,
            "Email registration must accept omitted goal and source");
        var created = await users.FindByEmailAsync(request.Email);
        TestAssert.True(created != null, "Account should be persisted");
        var claims = await users.GetClaimsAsync(created!);
        TestAssert.True(!claims.Any(claim => claim.Type is "onboarding_goal" or "referral_source"),
            "Skipped questions must create no implied claims");
        TestAssert.True(await Controller().Registrar(request) is BadRequestObjectResult,
            "Duplicate email should not create another account");
        TestAssert.Equal(1, await db.Users.CountAsync(), "Duplicate email must preserve one account");

        var invalidInvite = new UsuarioRegistro {
            Nome = "Joana", Email = "joana@example.test", Senha = "Senha123!", SenhaConfirmacao = "Senha123!",
            CodigoConvite = "invalid"
        };
        TestAssert.True(await Controller().Registrar(invalidInvite) is BadRequestObjectResult,
            "Invalid invitation must be rejected before creating the account");
        TestAssert.Equal(1, await db.Users.CountAsync(), "Invalid invitation must create no account");

        initial.Fail = true;
        var failed = new UsuarioRegistro {
            Nome = "Ana", Email = "ana@example.test", Senha = "Senha123!", SenhaConfirmacao = "Senha123!"
        };
        TestAssert.True(await Controller().Registrar(failed) is ObjectResult { StatusCode: 500 },
            "Failure preparing initial data should be recoverable");
        TestAssert.True(await users.FindByEmailAsync(failed.Email) == null,
            "Failed registration should remove the partial identity");
    }

    private sealed class InitialDataStub : IUsuarioDemonstracaoService
    {
        public bool Fail { get; set; }
        public Task CriarDadosIniciaisAsync(string usuarioId, CancellationToken cancellationToken = default)
            => Fail ? Task.FromException(new InvalidOperationException("test failure")) : Task.CompletedTask;
    }

    private sealed class PasswordResetStub : IPasswordResetDeliveryService
    {
        public Task DeliverAsync(string email, string resetUrl, CancellationToken cancellationToken = default)
            => Task.CompletedTask;
    }
}

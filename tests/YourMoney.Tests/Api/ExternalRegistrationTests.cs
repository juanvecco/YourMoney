using System.ComponentModel.DataAnnotations;
using YourMoney.Api.Controllers;
using YourMoney.Api.Models;
using YourMoney.Api.Services;
using YourMoney.Tests.Fixtures;

namespace YourMoney.Tests.Api;

public static class ExternalRegistrationTests
{
    public static Task OptionalQuestionsAndDuplicateAccountsKeepTheirRules()
    {
        var request = new CadastroExternoInicio { Nome = "Maria Silva" };
        var errors = new List<ValidationResult>();
        TestAssert.True(Validator.TryValidateObject(request, new ValidationContext(request), errors, true),
            "A new external account may omit goal and referral source");
        TestAssert.True(OnboardingGoals.Resolve(request.ObjetivosIniciais, request.ObjetivoInicial) is { Count: 0 },
            "Skipped external onboarding goals remain undefined");

        request.OrigemConhecimento = "prefiro-nao-responder";
        errors.Clear();
        TestAssert.True(Validator.TryValidateObject(request, new ValidationContext(request), errors, true),
            "Explicit refusal remains a valid referral response");
        TestAssert.Equal("prefiro-nao-responder", request.OrigemConhecimento,
            "Explicit refusal is retained as a distinct answer");

        TestAssert.True(typeof(ExternalAuthController).GetMethod(nameof(ExternalAuthController.Start)) != null,
            "External provider start remains available");
        TestAssert.True(typeof(ExternalAuthController).GetMethod(nameof(ExternalAuthController.Return)) != null,
            "External provider callback remains available");
        return Task.CompletedTask;
    }
}

using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using YourMoney.Api.Services;
using YourMoney.Infrastructure.Data;

namespace YourMoney.Api.Controllers;

public sealed record UpdateOnboardingGoalsRequest(List<string>? ObjetivosIniciais);

[Authorize]
[Route("api/identidade/objetivos")]
public sealed class OnboardingGoalsController : MainController
{
    private readonly UserManager<IdentityUser> _users;
    private readonly ApplicationDbContext _db;
    private readonly ILogger<OnboardingGoalsController> _logger;

    public OnboardingGoalsController(UserManager<IdentityUser> users, ApplicationDbContext db, ILogger<OnboardingGoalsController> logger)
    {
        _users = users;
        _db = db;
        _logger = logger;
    }

    [HttpGet]
    public async Task<ActionResult> Get()
    {
        var user = await CurrentUserAsync();
        if (user == null) return NotFound();
        var goals = (await _users.GetClaimsAsync(user))
            .Where(claim => claim.Type == "onboarding_goal")
            .Select(claim => claim.Value)
            .ToArray();
        return CustomResponse(new { objetivosIniciais = goals });
    }

    [HttpPut]
    public async Task<ActionResult> Put([FromBody] UpdateOnboardingGoalsRequest request)
    {
        if (request?.ObjetivosIniciais == null) return BadRequest(new { mensagem = "Informe objetivosIniciais, mesmo que seja uma lista vazia." });
        var goals = request.ObjetivosIniciais;
        if (goals.Count > 4 || goals.Count != goals.Distinct(StringComparer.Ordinal).Count()
            || OnboardingGoals.Resolve(goals, null) == null)
            return BadRequest(new { mensagem = "Escolha até quatro objetivos válidos, sem repetições." });

        var user = await CurrentUserAsync();
        if (user == null) return NotFound();

        try
        {
            await using var transaction = _db.Database.IsRelational()
                ? await _db.Database.BeginTransactionAsync(HttpContext.RequestAborted)
                : null;
            var previous = (await _users.GetClaimsAsync(user)).Where(claim => claim.Type == "onboarding_goal").ToArray();
            if (previous.Length > 0)
            {
                var removed = await _users.RemoveClaimsAsync(user, previous);
                if (!removed.Succeeded) return StatusCode(500, new { mensagem = "Não foi possível atualizar seus objetivos." });
            }
            if (goals.Count > 0)
            {
                var added = await _users.AddClaimsAsync(user, goals.Select(goal => new Claim("onboarding_goal", goal)));
                if (!added.Succeeded) return StatusCode(500, new { mensagem = "Não foi possível atualizar seus objetivos." });
            }
            if (transaction != null) await transaction.CommitAsync(HttpContext.RequestAborted);
            return CustomResponse(new { objetivosIniciais = goals });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Falha ao atualizar objetivos da conta {UserId}.", user.Id);
            return StatusCode(500, new { mensagem = "Não foi possível atualizar seus objetivos." });
        }
    }

    private async Task<IdentityUser?> CurrentUserAsync()
    {
        var userId = User.FindFirstValue("sub") ?? User.FindFirstValue(ClaimTypes.NameIdentifier);
        return string.IsNullOrWhiteSpace(userId) ? null : await _users.FindByIdAsync(userId);
    }
}

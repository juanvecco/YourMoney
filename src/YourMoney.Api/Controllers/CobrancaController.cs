using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using YourMoney.Api.Services;

namespace YourMoney.Api.Controllers;

[ApiController]
[Route("api/cobranca")]
public sealed class CobrancaController : ControllerBase
{
    private readonly AsaasCheckoutService _billing;
    private readonly YourMoney.Application.Interfaces.ICurrentUserService _currentUser;

    public CobrancaController(
        AsaasCheckoutService billing,
        YourMoney.Application.Interfaces.ICurrentUserService currentUser)
    {
        _billing = billing;
        _currentUser = currentUser;
    }

    [Authorize]
    [HttpGet]
    public async Task<ActionResult<CobrancaResumoDto>> Get(CancellationToken cancellationToken)
    {
        var summary = await _billing.ObterResumoAsync(_currentUser.UserId, cancellationToken);
        return Ok(summary);
    }

    [Authorize]
    [HttpPost("checkout")]
    public async Task<ActionResult<CobrancaCheckoutDto>> IniciarCheckout(CancellationToken cancellationToken)
    {
        var result = await _billing.IniciarCheckoutAsync(_currentUser.UserId, cancellationToken);
        return result.Resultado switch
        {
            ResultadoCheckout.Criado => StatusCode(StatusCodes.Status201Created, result.Dados),
            ResultadoCheckout.Existente => Ok(result.Dados),
            ResultadoCheckout.Indisponivel => StatusCode(StatusCodes.Status503ServiceUnavailable,
                new { mensagem = "A contratação ainda não está disponível. Tente novamente mais tarde." }),
            ResultadoCheckout.Conflito => Conflict(new { mensagem = "Já existe uma cobrança ou confirmação em andamento para esta conta." }),
            ResultadoCheckout.Incerto => Conflict(new { mensagem = "Não foi possível confirmar se o checkout foi criado. Aguarde a atualização ou fale com o suporte antes de tentar novamente." }),
            _ => StatusCode(StatusCodes.Status503ServiceUnavailable,
                new { mensagem = "Não foi possível iniciar o pagamento. Tente novamente mais tarde." })
        };
    }

    [Authorize]
    [HttpPost("cancelar")]
    public async Task<IActionResult> Cancelar(CancellationToken cancellationToken)
    {
        var result = await _billing.SolicitarCancelamentoAsync(_currentUser.UserId, cancellationToken);
        return result switch
        {
            ResultadoCancelamento.Solicitado => Accepted(new { status = "cancelamento_pendente", mensagem = "Recebemos seu pedido. Estamos confirmando o cancelamento." }),
            ResultadoCancelamento.NaoEncontrado => NotFound(new { mensagem = "Não encontramos uma assinatura ativa para cancelar." }),
            ResultadoCancelamento.Conflito => Conflict(new { mensagem = "O cancelamento já está sendo confirmado." }),
            _ => StatusCode(StatusCodes.Status503ServiceUnavailable, new { mensagem = "Não foi possível confirmar o pedido de cancelamento. Tente novamente mais tarde." })
        };
    }

    [AllowAnonymous]
    [HttpPost("webhook/asaas")]
    [RequestSizeLimit(32 * 1024)]
    public async Task<IActionResult> ReceberWebhook([FromBody] JsonElement payload, CancellationToken cancellationToken)
    {
        var presentedToken = Request.Headers["asaas-access-token"].FirstOrDefault();
        var result = await _billing.ValidarEProcessarWebhookAsync(presentedToken, payload, cancellationToken);
        return result switch
        {
            ResultadoWebhook.Aceito => Ok(),
            ResultadoWebhook.PayloadInvalido => BadRequest(),
            _ => Unauthorized()
        };
    }
}

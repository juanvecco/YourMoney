using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using YourMoney.Api.Models;
using YourMoney.Api.Services;

namespace YourMoney.Api.Controllers;

[ApiController]
[Route("api/telemetria/eventos")]
public sealed class FunnelController : ControllerBase
{
    private readonly FunnelEventService _events;
    public FunnelController(FunnelEventService events) => _events = events;

    [AllowAnonymous]
    [HttpPost]
    public async Task<IActionResult> Post([FromBody] FunnelEventRequest request)
    {
        var result = await _events.RecordAsync(request, User, HttpContext.RequestAborted,
            HttpContext.Connection.RemoteIpAddress?.ToString());
        return result switch {
            FunnelEventResult.Accepted => NoContent(),
            FunnelEventResult.Invalid => BadRequest(),
            FunnelEventResult.Unauthorized => Unauthorized(),
            FunnelEventResult.RateLimited => StatusCode(StatusCodes.Status429TooManyRequests),
            _ => StatusCode(StatusCodes.Status503ServiceUnavailable)
        };
    }
}

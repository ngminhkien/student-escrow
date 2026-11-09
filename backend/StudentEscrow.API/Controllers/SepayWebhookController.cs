using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using StudentEscrow.Infrastructure.Payments;

namespace StudentEscrow.API.Controllers;

// Called by SePay through ngrok, with no user session: the API key is the authentication.
[ApiController]
[Route("api/payments/sepay")]
public sealed class SepayWebhookController(SepayService sepay) : ControllerBase
{
    [HttpPost("webhook")]
    [EnableRateLimiting("payment-webhook")]
    [RequestSizeLimit(65_536)]
    public async Task<IActionResult> Webhook(CancellationToken ct)
    {
        string body;
        using (var reader = new StreamReader(Request.Body)) body = await reader.ReadToEndAsync(ct);
        return await sepay.ReceiveAsync(body, Request.Headers.Authorization.ToString(), ct) switch
        {
            SepayReceipt.Accepted => Ok(new { success = true }),
            SepayReceipt.Unauthorized => Unauthorized(new { success = false }),
            SepayReceipt.Invalid => BadRequest(new { success = false }),
            _ => NotFound()
        };
    }
}

using Knjigoteka.Services.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Stripe;

namespace Knjigoteka.WebAPI.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class StripeController(IOrderService orders, IConfiguration configuration) : ControllerBase
    {
        // Stripe has no login, so the signature is what shows a call is really from it.
        [AllowAnonymous]
        [HttpPost("webhook")]
        public async Task<IActionResult> Webhook()
        {
            var secret = configuration["Stripe:WebhookSecret"];
            if (string.IsNullOrWhiteSpace(secret))
                return BadRequest(); // anyone could sign with an empty secret

            var signature = Request.Headers["Stripe-Signature"].ToString();
            if (signature.Length == 0)
                return BadRequest(); // Stripe's library crashes on a missing one

            using var reader = new StreamReader(Request.Body);
            var body = await reader.ReadToEndAsync(); // signed exactly as sent

            Event stripeEvent;
            try
            {
                stripeEvent = EventUtility.ConstructEvent(body, signature, secret,
                    throwOnApiVersionMismatch: false);
            }
            catch (StripeException)
            {
                return BadRequest();
            }

            if (stripeEvent.Type == EventTypes.PaymentIntentSucceeded && stripeEvent.Data.Object is PaymentIntent payment)
                await orders.ConfirmPaymentAsync(payment.Id);
            return Ok(); // anything but a success makes Stripe send it again
        }
    }
}

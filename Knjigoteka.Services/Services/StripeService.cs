using Knjigoteka.Services.Utilities;
using Microsoft.Extensions.Logging;
using Stripe;

namespace Knjigoteka.Services.Services
{
    /// <summary>The two things the API asks of Stripe.</summary>
    public class StripeService(IStripeClient stripe, ILogger<StripeService> logger)
    {
        public async Task<(string Id, string ClientSecret)> CreatePaymentAsync(int orderId, decimal euros)
        {
            try
            {
                var payment = await new PaymentIntentService(stripe).CreateAsync(new PaymentIntentCreateOptions
                {
                    Amount = (long)(euros * 100), // in cents
                    Currency = "eur",
                    PaymentMethodTypes = ["card"], // whatever else the dashboard allows can take days to confirm
                    Metadata = new() { ["orderId"] = orderId.ToString() }, // to find it in Stripe's dashboard
                });
                return (payment.Id, payment.ClientSecret);
            }
            catch (Exception error) when (Failed(error))
            {
                logger.LogError(error, "Stripe refused the payment for order {OrderId}.", orderId);
                throw new RefusedException("Card payments aren't available right now. Try again later or pay cash on delivery.");
            }
        }

        // The library passes a connection that fails or times out on as it is.
        private static bool Failed(Exception error) => error is StripeException or HttpRequestException or TaskCanceledException;

        /// <summary>All of it. Asking again for a payment already refunded changes nothing.</summary>
        public async Task RefundAsync(string paymentIntentId)
        {
            try
            {
                await new RefundService(stripe).CreateAsync(new RefundCreateOptions { PaymentIntent = paymentIntentId });
            }
            catch (StripeException error) when (error.StripeError?.Code == "charge_already_refunded")
            {
            }
            catch (Exception error) when (Failed(error))
            {
                logger.LogError(error, "Stripe refused to refund {PaymentIntentId}.", paymentIntentId);
                throw new RefusedException("The refund didn't go through, so the order is unchanged. Try again later.");
            }
        }
    }
}

using System.Net;

namespace Knjigoteka.Tests;

/// <summary>The API where no queue is set up, as it is online until the email service is built.</summary>
[Collection(ApiCollection.Name)]
public class QueueTests
{
    [Fact]
    public async Task Without_a_queue_copies_still_come_back_and_the_alert_waits()
    {
        var api = new ApiFixture { WithQueue = false };
        await api.InitializeAsync();
        try
        {
            var admin = await api.Admin();
            var employee = await api.Employee();
            var (home, _) = await api.Branches();
            var bookId = (await admin.Items("/api/Books"))[1].Number();
            var waiting = await api.NewCustomerClient();
            await waiting.Create("/api/AvailabilityAlert", new { bookId, branchId = home });
            var customerId = (await (await api.NewCustomerClient()).Json("/api/Account/me")).Number();

            var loan = await employee.Create("/api/Loans", new { bookId, customerId });
            Assert.Equal(HttpStatusCode.OK,
                await employee.Status(HttpMethod.Post, $"/api/Loans/{loan.Number()}/return"));

            var restock = await employee.Create("/api/RestockRequests", new { bookId, quantityRequested = 2 });
            Assert.Equal(HttpStatusCode.OK,
                await admin.Status(HttpMethod.Post, $"/api/RestockRequests/{restock.Number()}/approve"));
            Assert.Equal(HttpStatusCode.OK, await employee.Status(HttpMethod.Put, "/api/branches/inventory",
                new { bookId, copiesForSale = 1, libraryCopies = 1 }));

            Assert.Single(await waiting.Items("/api/AvailabilityAlert/mine"));
        }
        finally
        {
            await api.DisposeAsync();
        }
    }
}

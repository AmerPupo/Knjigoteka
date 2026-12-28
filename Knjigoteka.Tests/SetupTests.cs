using System.Net;
using System.Net.Http.Json;

namespace Knjigoteka.Tests;

/// <summary>The private admin, the sample data and the demo accounts.</summary>
[Collection(ApiCollection.Name)]
public class SetupTests(ApiFixture api)
{
    [Fact]
    public async Task The_admin_is_the_one_in_the_private_settings()
    {
        var me = await (await api.Admin()).Json("/api/Account/me");

        Assert.Equal("Admin", me.GetProperty("role").GetString());
        var old = await api.NewClient().PostAsJsonAsync("/api/Account/login",
            new { email = "admin@knjigoteka.local", password = "Admin123!" });
        Assert.False(old.IsSuccessStatusCode);
    }

    // Looks at Stripe's own setting: no test reaches Stripe, so nothing else would notice the key missing.
    [Fact]
    public void Stripe_is_given_the_key_in_the_settings()
    {
        api.NewClient().Dispose();

        Assert.Equal("sk_test_not_a_real_key", Stripe.StripeConfiguration.ApiKey);
    }

    [Theory]
    [InlineData(" ")]
    [InlineData("short")]
    public async Task Without_a_usable_admin_password_the_api_does_not_start_and_says_why(string password)
    {
        var broken = new ApiFixture { AdminPasswordSetting = password, WithSampleData = false };
        await broken.InitializeAsync();
        try
        {
            var error = Assert.ThrowsAny<Exception>(() => broken.NewClient());

            Assert.Contains("Admin__Password", error.ToString());
            Assert.DoesNotContain("Admin__Email", error.Message);
        }
        finally
        {
            await broken.DisposeAsync();
        }
    }

    [Fact]
    public async Task A_new_database_gets_the_admin_but_no_sample_data()
    {
        var fresh = new ApiFixture { WithSampleData = false };
        await fresh.InitializeAsync();
        try
        {
            var admin = await fresh.Admin();

            Assert.Empty(await admin.Items("/api/Books"));
            Assert.Single(await admin.Items("/api/Customers?email=" + ApiFixture.AdminEmail));
            Assert.Empty(await admin.Items("/api/Customers"));
        }
        finally
        {
            await fresh.DisposeAsync();
        }
    }

    [Fact]
    public async Task Resetting_brings_back_the_same_sample_data_however_often_it_runs()
    {
        var own = new ApiFixture();
        await own.InitializeAsync();
        try
        {
            var first = await Snapshot(own);
            var visitor = await own.NewCustomerClient();
            await (await own.Admin()).Create("/api/Genres", new { name = "Added by hand" });

            await ApiFixture.ResetData();
            await ApiFixture.ResetData();

            Assert.Equal(first, await Snapshot(own));
            // A login from before the reset must not open whatever account comes next.
            Assert.Equal(HttpStatusCode.Unauthorized, await visitor.Status(HttpMethod.Get, "/api/Account/me"));
        }
        finally
        {
            await own.DisposeAsync();
        }
    }

    [Fact]
    public async Task A_reset_with_a_missing_setting_deletes_nothing()
    {
        var own = new ApiFixture();
        await own.InitializeAsync();
        try
        {
            var admin = await own.Admin();
            await admin.Create("/api/Genres", new { name = "Added by hand" });
            Environment.SetEnvironmentVariable("Admin__Password", " ");

            await Assert.ThrowsAnyAsync<Exception>(ApiFixture.ResetData);

            Assert.Contains("Added by hand", await Names(admin, "/api/Genres"));
        }
        finally
        {
            await own.DisposeAsync();
        }
    }

    [Theory]
    [InlineData(ApiFixture.DemoCustomerEmail, ApiFixture.DemoCustomerPassword)]
    [InlineData(ApiFixture.DemoEmployeeEmail, ApiFixture.DemoEmployeePassword)]
    public async Task A_demo_account_keeps_its_email_and_password(string email, string password)
    {
        var demo = api.NewClient();
        await ApiFixture.LogIn(demo, email, password);

        Assert.Equal(HttpStatusCode.BadRequest, await demo.Status(HttpMethod.Post, "/api/Account/change-password",
            new { oldPassword = password, newPassword = "Another-passw0rd!" }));
        Assert.Equal(HttpStatusCode.BadRequest, await demo.Status(HttpMethod.Post, "/api/Account/edit-profile",
            new { firstName = "Demo", lastName = "Visitor", email = "taken-over@example.com" }));

        await ApiFixture.LogIn(api.NewClient(), email, password);
    }

    /// <summary>What a visitor would see of the sample data.</summary>
    private static async Task<string> Snapshot(ApiFixture fixture)
    {
        var admin = await fixture.Admin();
        var lines = new List<string>();
        foreach (var url in new[] { "/api/Books", "/api/Genres", "/api/Languages", "/api/City", "/api/Branches" })
            lines.Add($"{url}: {string.Join(", ", await Names(admin, url))}");

        foreach (var url in new[] { "/api/Customers", "/api/Employee", "/api/Order", "/api/Loans", "/api/Rating", "/api/RestockRequests", "/api/Sale" })
            lines.Add($"{url}: {(await admin.Items(url)).Count}");

        var customer = await fixture.DemoCustomer();
        lines.Add($"loans: {(await customer.Items("/api/Loans/mine")).Count}");
        return string.Join('\n', lines);
    }

    private static async Task<IEnumerable<string?>> Names(HttpClient app, string url) =>
        (await app.Items(url)).Select(x => x.GetProperty(url == "/api/Books" ? "title" : "name").GetString());
}

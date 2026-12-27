using System.Net.Http.Json;
using System.Text.Json;

namespace Knjigoteka.Tests;

[Collection(ApiCollection.Name)]
public class AccountTests(ApiFixture api)
{
    [Fact]
    public async Task A_new_customer_can_register_and_log_in()
    {
        var client = api.NewClient();

        var register = await ApiFixture.Register(client, "amila@example.com");
        register.EnsureSuccessStatusCode();
        await ApiFixture.LogIn(client, "amila@example.com");

        var me = await client.GetFromJsonAsync<JsonElement>("/api/Account/me");
        Assert.Equal("amila@example.com", me.GetProperty("email").GetString());
        Assert.Equal("Customer", me.GetProperty("role").GetString());
    }

    [Fact]
    public async Task A_wrong_password_gets_no_token()
    {
        var client = api.NewClient();
        (await ApiFixture.Register(client, "emina@example.com")).EnsureSuccessStatusCode();

        var response = await client.PostAsJsonAsync("/api/Account/login",
            new { email = "emina@example.com", password = "Wrong-passw0rd!" });

        Assert.False(response.IsSuccessStatusCode);
        Assert.DoesNotContain("\"token\"", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Logging_in_ignores_capital_letters_in_the_email()
    {
        var client = api.NewClient();
        (await ApiFixture.Register(client, "lejla@example.com")).EnsureSuccessStatusCode();

        await ApiFixture.LogIn(client, "Lejla@Example.COM");
    }

    [Fact]
    public async Task The_same_email_cannot_be_registered_twice()
    {
        var client = api.NewClient();
        (await ApiFixture.Register(client, "tarik@example.com")).EnsureSuccessStatusCode();

        var again = await ApiFixture.Register(client, "TARIK@example.com");

        Assert.False(again.IsSuccessStatusCode);
    }

    [Fact]
    public async Task A_first_name_longer_than_50_characters_is_refused()
    {
        var response = await api.NewClient().PostAsJsonAsync("/api/Account/register",
            new { firstName = new string('a', 51), lastName = "Customer", email = "long@example.com", password = ApiFixture.Password });

        Assert.False(response.IsSuccessStatusCode);
    }

    [Fact]
    public async Task A_space_after_the_email_does_not_stop_a_login()
    {
        var client = api.NewClient();
        (await ApiFixture.Register(client, "nedim@example.com")).EnsureSuccessStatusCode();

        // Phone keyboards often add one after filling in an email.
        await ApiFixture.LogIn(client, "nedim@example.com ");
    }

    [Fact]
    public async Task Changing_a_customer_does_not_move_them_in_the_customer_list()
    {
        var first = api.NewClient();
        (await ApiFixture.Register(first, "first@example.com")).EnsureSuccessStatusCode();
        await ApiFixture.LogIn(first, "first@example.com");
        (await ApiFixture.Register(first, "second@example.com")).EnsureSuccessStatusCode();

        (await first.PostAsJsonAsync("/api/Account/edit-profile",
            new { firstName = "Changed", lastName = "Customer", email = "first@example.com" })).EnsureSuccessStatusCode();

        var admin = await api.Admin();
        var list = await admin.GetFromJsonAsync<JsonElement>("/api/Customers");
        var emails = list.GetProperty("items").EnumerateArray().Select(u => u.GetProperty("email").GetString()).ToList();
        Assert.True(emails.IndexOf("first@example.com") < emails.IndexOf("second@example.com"));
    }
}

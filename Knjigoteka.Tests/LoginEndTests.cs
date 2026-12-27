using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;

namespace Knjigoteka.Tests;

/// <summary>A login stops working the moment the account behind it changes.</summary>
[Collection(ApiCollection.Name)]
public class LoginEndTests(ApiFixture api)
{
    private const string Me = "/api/Account/me";

    [Fact]
    public async Task Changing_the_password_ends_every_other_login()
    {
        var email = $"{Guid.NewGuid():N}@example.com";
        var phone = api.NewClient();
        (await ApiFixture.Register(phone, email)).EnsureSuccessStatusCode();
        await ApiFixture.LogIn(phone, email);
        var tablet = api.NewClient();
        await ApiFixture.LogIn(tablet, email);
        var oldLogin = phone.DefaultRequestHeaders.Authorization;

        var changed = await phone.Create("/api/Account/change-password",
            new { oldPassword = ApiFixture.Password, newPassword = "N3w-passw0rd!" });

        Assert.Equal(HttpStatusCode.Unauthorized, await tablet.Status(HttpMethod.Get, Me));
        Assert.Equal(HttpStatusCode.Unauthorized, await phone.Status(HttpMethod.Get, Me));

        // The device that changed it carries on with the new token it was handed.
        phone.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", changed.GetProperty("token").GetString());
        Assert.NotEqual(oldLogin, phone.DefaultRequestHeaders.Authorization);
        Assert.Equal(HttpStatusCode.OK, await phone.Status(HttpMethod.Get, Me));
    }

    [Fact]
    public async Task Removing_an_employee_ends_their_login()
    {
        var (home, _) = await api.Branches();
        var employee = await api.NewEmployee(home);

        Assert.Equal(HttpStatusCode.NoContent,
            await (await api.Admin()).Status(HttpMethod.Delete, $"/api/Employee/{employee.EmployeeId}"));

        Assert.Equal(HttpStatusCode.Unauthorized, await employee.App.Status(HttpMethod.Get, Me));
    }

    [Fact]
    public async Task Moving_an_employee_ends_their_login_and_the_next_one_is_for_the_new_branch()
    {
        var (home, away) = await api.Branches();
        var employee = await api.NewEmployee(home);

        Assert.Equal(HttpStatusCode.OK, await (await api.Admin())
            .Status(HttpMethod.Put, $"/api/Employee/{employee.EmployeeId}", new { branchId = away }));

        Assert.Equal(HttpStatusCode.Unauthorized, await employee.App.Status(HttpMethod.Get, Me));
        await ApiFixture.LogIn(employee.App, employee.Email);
        Assert.Equal(away, (await employee.App.Json(Me)).Number("branchId"));
    }

    [Fact]
    public async Task An_employee_hired_again_logs_in_to_the_new_branch()
    {
        var (home, away) = await api.Branches();
        var employee = await api.NewEmployee(home);
        var oldLogin = employee.App.DefaultRequestHeaders.Authorization;
        var admin = await api.Admin();
        await admin.Status(HttpMethod.Delete, $"/api/Employee/{employee.EmployeeId}");

        await admin.Create("/api/Employee", new { accountId = employee.AccountId, branchId = away });

        await ApiFixture.LogIn(employee.App, employee.Email);
        Assert.Equal(away, (await employee.App.Json(Me)).Number("branchId"));
        employee.App.DefaultRequestHeaders.Authorization = oldLogin;
        Assert.Equal(HttpStatusCode.Unauthorized, await employee.App.Status(HttpMethod.Get, Me));
    }

    [Fact]
    public async Task A_deactivated_account_loses_its_login_and_gets_no_new_one()
    {
        var customer = api.NewClient();
        var email = $"{Guid.NewGuid():N}@example.com";
        (await ApiFixture.Register(customer, email)).EnsureSuccessStatusCode();
        await ApiFixture.LogIn(customer, email);

        await api.Deactivate((await customer.Json(Me)).Number());

        Assert.Equal(HttpStatusCode.Unauthorized, await customer.Status(HttpMethod.Get, Me));
        var again = await api.NewClient().PostAsJsonAsync("/api/Account/login",
            new { email, password = ApiFixture.Password });
        Assert.False(again.IsSuccessStatusCode);
        Assert.Empty(await (await api.Admin()).Items($"/api/Customers?email={email}"));
    }
}

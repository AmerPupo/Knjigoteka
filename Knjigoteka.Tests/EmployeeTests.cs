using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Knjigoteka.Tests;

[Collection(ApiCollection.Name)]
public class EmployeeTests(ApiFixture api)
{
    [Fact]
    public async Task Searching_employees_by_full_name_ignores_capital_letters()
    {
        var admin = await api.Admin();

        var found = await admin.GetFromJsonAsync<JsonElement>("/api/Employee?nameFTS=DEMO%20employee");

        Assert.Equal(1, found.GetProperty("items").GetArrayLength());
    }

    [Fact]
    public async Task An_admin_opens_one_employee()
    {
        var (home, _) = await api.Branches();
        var admin = await api.Admin();
        var employee = await api.NewEmployee(home);

        var opened = await admin.Json($"/api/Employee/{employee.EmployeeId}");

        Assert.Equal("Test Customer", opened.GetProperty("fullName").GetString());
        Assert.Equal("Tuzla", opened.GetProperty("branchName").GetString());
    }

    [Fact]
    public async Task A_removed_employee_is_no_longer_found_moved_or_removed_again()
    {
        var (home, away) = await api.Branches();
        var admin = await api.Admin();
        var employee = await api.NewEmployee(home);
        var url = $"/api/Employee/{employee.EmployeeId}";
        Assert.Equal(HttpStatusCode.NoContent, await admin.Status(HttpMethod.Delete, url));

        Assert.Equal(HttpStatusCode.NotFound, await admin.Status(HttpMethod.Get, url));
        Assert.Equal(HttpStatusCode.NotFound, await admin.Status(HttpMethod.Put, url, new { branchId = away }));
        Assert.Equal(HttpStatusCode.NotFound, await admin.Status(HttpMethod.Delete, url));
    }

    [Fact]
    public async Task Removing_an_old_record_again_leaves_a_rehired_employee_in_place()
    {
        var (home, _) = await api.Branches();
        var admin = await api.Admin();
        var employee = await api.NewEmployee(home);
        var oldRecord = $"/api/Employee/{employee.EmployeeId}";
        await admin.Status(HttpMethod.Delete, oldRecord);
        await admin.Create("/api/Employee", new { accountId = employee.AccountId, branchId = home });

        await admin.Status(HttpMethod.Delete, oldRecord);

        await ApiFixture.LogIn(employee.App, employee.Email);
        Assert.Equal("Employee", (await employee.App.Json("/api/Account/me")).GetProperty("role").GetString());
    }

    [Fact]
    public async Task An_admin_is_never_turned_into_an_employee()
    {
        var (home, _) = await api.Branches();
        var admin = await api.Admin();
        var me = (await admin.Json("/api/Account/me")).Number();

        var status = await admin.Status(HttpMethod.Post, "/api/Employee", new { accountId = me, branchId = home });

        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Equal("Admin", (await (await api.Admin()).Json("/api/Account/me")).GetProperty("role").GetString());
    }

    [Theory]
    [InlineData(999999, null)]
    [InlineData(null, 999999)]
    public async Task An_employee_needs_an_account_and_a_branch_that_exist(int? accountId, int? branchId)
    {
        var (home, _) = await api.Branches();
        var admin = await api.Admin();
        var someone = (await (await api.NewCustomerClient()).Json("/api/Account/me")).Number();

        var status = await admin.Status(HttpMethod.Post, "/api/Employee",
            new { accountId = accountId ?? someone, branchId = branchId ?? home });

        Assert.Equal(HttpStatusCode.BadRequest, status);
    }
}

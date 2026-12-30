using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace Knjigoteka.Tests;

[Collection(ApiCollection.Name)]
public class EndpointRuleTests(ApiFixture api)
{
    private enum Who
    {
        Anyone,
        LoggedIn, // customers, employees and admins; whose records they reach is tested elsewhere
        Employee,
        EmployeeOrAdmin,
        Admin,
    }

    // The rule for every endpoint. A new endpoint fails the tests until it is added here.
    private static readonly Dictionary<string, Who> Rules = new()
    {
        ["POST api/Account/register"] = Who.Anyone,
        ["POST api/Account/login"] = Who.Anyone,
        ["GET api/Account/me"] = Who.LoggedIn,
        ["POST api/Account/change-password"] = Who.LoggedIn,
        ["POST api/Account/edit-profile"] = Who.LoggedIn,
        ["GET api/Customers"] = Who.EmployeeOrAdmin,

        ["GET api/Books"] = Who.LoggedIn,
        ["GET api/Books/{id}"] = Who.LoggedIn,
        ["GET api/Books/{id}/recommend"] = Who.LoggedIn,
        ["GET api/Books/{id:int}/photo"] = Who.Anyone,
        ["POST api/Books/{id:int}/photo"] = Who.Admin,
        ["POST api/Books"] = Who.Admin,
        ["PUT api/Books/{id}"] = Who.Admin,
        ["DELETE api/Books/{id}"] = Who.Admin,

        ["GET api/Branches"] = Who.Admin,
        ["GET api/Branches/{id}"] = Who.Admin,
        ["POST api/Branches"] = Who.Admin,
        ["PUT api/Branches/{id}"] = Who.Admin,
        ["DELETE api/Branches/{id}"] = Who.Admin,
        ["POST api/Branches/{id}/report"] = Who.Admin,
        ["POST api/Branches/{id}/closing-notice"] = Who.Admin,
        ["DELETE api/Branches/{id}/closing-notice"] = Who.Admin,

        ["GET api/branches/inventory"] = Who.LoggedIn,
        ["GET api/branches/inventory/availability/{bookId}"] = Who.LoggedIn,
        ["PUT api/branches/inventory"] = Who.Employee,

        ["GET api/City"] = Who.Admin,
        ["GET api/City/{id}"] = Who.Admin,
        ["POST api/City"] = Who.Admin,
        ["PUT api/City/{id}"] = Who.Admin,
        ["DELETE api/City/{id}"] = Who.Admin,

        ["GET api/Employee"] = Who.Admin,
        ["GET api/Employee/{id}"] = Who.Admin,
        ["POST api/Employee"] = Who.Admin,
        ["PUT api/Employee/{id}"] = Who.Admin,
        ["DELETE api/Employee/{id}"] = Who.Admin,

        ["GET api/Genres"] = Who.LoggedIn,
        ["GET api/Genres/{id}"] = Who.LoggedIn,
        ["POST api/Genres"] = Who.Admin,
        ["PUT api/Genres/{id}"] = Who.Admin,
        ["DELETE api/Genres/{id}"] = Who.Admin,

        ["GET api/Languages"] = Who.LoggedIn,
        ["GET api/Languages/{id}"] = Who.LoggedIn,
        ["POST api/Languages"] = Who.Admin,
        ["PUT api/Languages/{id}"] = Who.Admin,
        ["DELETE api/Languages/{id}"] = Who.Admin,

        ["GET api/RestockRequests"] = Who.Admin,
        ["GET api/RestockRequests/{id}"] = Who.Admin,
        ["POST api/RestockRequests/{id:int}/approve"] = Who.Admin,
        ["POST api/RestockRequests/{id:int}/reject"] = Who.Admin,
        ["GET api/RestockRequests/bybranch"] = Who.Employee,
        ["POST api/RestockRequests"] = Who.Employee,
        ["DELETE api/RestockRequests/{id:int}"] = Who.Employee,

        ["POST api/Sale"] = Who.Employee,
        ["GET api/Sale"] = Who.EmployeeOrAdmin,

        ["POST api/AvailabilityAlert"] = Who.LoggedIn,
        ["GET api/AvailabilityAlert/mine"] = Who.LoggedIn,
        ["DELETE api/AvailabilityAlert/{id:int}"] = Who.LoggedIn,
        ["GET api/AvailabilityAlert"] = Who.Admin,

        ["GET api/Cart"] = Who.LoggedIn,
        ["POST api/Cart"] = Who.LoggedIn,
        ["DELETE api/Cart"] = Who.LoggedIn,
        ["DELETE api/Cart/{bookId:int}"] = Who.LoggedIn,

        ["GET api/Loans/mine"] = Who.LoggedIn,
        ["POST api/Loans"] = Who.Employee,
        ["POST api/Loans/{id:int}/return"] = Who.Employee,
        ["DELETE api/Loans/{id:int}"] = Who.Employee,
        ["GET api/Loans/customer/{customerId:int}"] = Who.Employee,
        ["GET api/Loans/branch/{branchId:int}"] = Who.EmployeeOrAdmin,
        ["GET api/Loans"] = Who.Admin,

        ["POST api/Order/checkout"] = Who.LoggedIn,
        ["GET api/Order/mine"] = Who.LoggedIn,
        ["GET api/Order"] = Who.Admin,
        ["POST api/Order/{id:int}/approve"] = Who.Admin,
        ["POST api/Order/{id:int}/reject"] = Who.Admin,
        ["POST api/Order/{id:int}/ship"] = Who.Admin,
        ["POST api/Order/{id:int}/deliver"] = Who.Admin,
        ["POST api/Order/{id:int}/cancel"] = Who.LoggedIn,
        ["POST api/Order/expire"] = Who.Admin,

        ["GET api/penalty-points/{customerId:int}"] = Who.LoggedIn,
        ["DELETE api/penalty-points/{id:int}"] = Who.Admin,

        ["GET api/Rating"] = Who.LoggedIn,
        ["GET api/Rating/{id}"] = Who.LoggedIn,
        ["GET api/Rating/mine"] = Who.LoggedIn,
        ["GET api/Rating/eligible"] = Who.LoggedIn,
        ["POST api/Rating"] = Who.LoggedIn,
        ["PUT api/Rating/{id}"] = Who.LoggedIn,
        ["DELETE api/Rating/{id}"] = Who.LoggedIn,

        ["GET api/Reservations"] = Who.LoggedIn,
        ["GET api/Reservations/{id}"] = Who.LoggedIn,
        ["POST api/Reservations"] = Who.LoggedIn,
        ["DELETE api/Reservations/{id:int}/cancel"] = Who.LoggedIn,
        ["POST api/Reservations/expire"] = Who.Admin,

        ["POST api/Stripe/webhook"] = Who.Anyone, // checked by Stripe's signature instead
    };

    [Fact]
    public void Every_endpoint_has_a_rule()
    {
        Assert.Equal(Rules.Keys.Order(), api.Endpoints().Order());
    }

    [Fact]
    public async Task Every_endpoint_lets_in_only_who_its_rule_allows()
    {
        (string? Role, HttpClient App)[] callers =
        [
            (null, api.NewClient()),
            ("Customer", await api.NewCustomerClient()),
            ("Employee", await api.Employee()),
            ("Admin", await api.Admin()),
        ];
        var wrong = new List<string>();

        foreach (var (endpoint, rule) in Rules)
        foreach (var (role, app) in callers)
        {
            var status = (await app.SendAsync(Request(endpoint))).StatusCode;

            var refusal = role == null ? HttpStatusCode.Unauthorized : HttpStatusCode.Forbidden;
            var letIn = status is not (HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden);
            if (Allows(rule, role) ? !letIn : status != refusal)
                wrong.Add($"{endpoint} as {role ?? "nobody"}: {(int)status}");
        }

        Assert.True(wrong.Count == 0, string.Join(Environment.NewLine, wrong));
    }

    private static bool Allows(Who rule, string? role) => rule switch
    {
        Who.Anyone => true,
        Who.LoggedIn => role != null,
        Who.Employee => role == "Employee",
        Who.EmployeeOrAdmin => role is "Employee" or "Admin",
        _ => role == "Admin",
    };

    /// <summary>A call that reaches the permission check but changes nothing: no record has this id.</summary>
    private static HttpRequestMessage Request(string endpoint)
    {
        var parts = endpoint.Split(' ');
        var request = new HttpRequestMessage(new HttpMethod(parts[0]),
            "/" + Regex.Replace(parts[1], @"\{[^}]+\}", "999999"));

        // A body that can't be read stops an allowed call before it does anything.
        // The cover upload only takes a form, so it gets one with no file in it.
        if (parts[0] is "POST" or "PUT")
            request.Content = parts[1].EndsWith("/photo")
                ? new MultipartFormDataContent { { new StringContent("x"), "x" } }
                : new StringContent("x", Encoding.UTF8, "application/json");

        return request;
    }
}

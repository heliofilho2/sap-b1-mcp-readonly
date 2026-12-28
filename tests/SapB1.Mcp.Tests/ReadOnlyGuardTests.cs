using System.Net;

namespace SapB1.Mcp.Tests;

public class ReadOnlyGuardTests
{
    [Theory]
    [InlineData("POST", "Orders")]
    [InlineData("PATCH", "Orders(1)")]
    [InlineData("PUT", "Items('CAFE-1KG')")]
    [InlineData("DELETE", "BusinessPartners('C001')")]
    [InlineData("POST", "Orders(1)/Cancel")]
    [InlineData("POST", "$batch")]
    [InlineData("POST", "SBOBobService_SetCurrencyRate")]
    [InlineData("POST", "Login/../Orders")]
    [InlineData("POST", "Login?x=1")]
    [InlineData("GET", "Users")]
    [InlineData("GET", "Orders(1)")]
    [InlineData("GET", "Orders/../Users")]
    [InlineData("GET", "Orders%2FCancel")]
    [InlineData("GET", "../v1/Orders")]
    [InlineData("GET", "http://evil.test/b1s/v2/Orders")]
    [InlineData("GET", "http://localhost:9999/b1s/v2/Orders")]
    public async Task Refuses_everything_that_is_not_a_known_read(string method, string path)
    {
        var sap = new FakeSap(new FixedClock());
        using var http = SapClient.CreateHttp(SapOptions.Demo, sap);
        using var request = new HttpRequestMessage(new HttpMethod(method), new Uri(SapOptions.Demo.BaseUrl, path));

        await Assert.ThrowsAsync<WriteBlockedException>(() => http.SendAsync(request));
        Assert.Empty(sap.Requests);
    }

    [Fact]
    public async Task Without_the_guard_the_same_write_would_reach_sap()
    {
        // Keeps the tests above honest: the fake SAP does accept writes.
        var sap = new FakeSap(new FixedClock());
        using var http = new HttpClient(sap) { BaseAddress = SapOptions.Demo.BaseUrl };
        using var login = await http.PostAsync("Login", new StringContent("""{"Password":"demo"}"""));
        using var write = new HttpRequestMessage(HttpMethod.Patch, "Orders(1)");
        write.Headers.Add("Cookie", string.Join("; ", login.Headers.GetValues("Set-Cookie").Select(c => c.Split(';')[0])));

        using var response = await http.SendAsync(write);
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    [Fact]
    public async Task No_tool_sends_anything_but_reads_and_one_login()
    {
        await using var server = await TestServer.StartAsync();
        await server.CallAsync("search_partners", new { text = "a" });
        await server.CallAsync("list_open_orders");
        await server.CallAsync("get_order", new { number = 1001 });
        await server.CallAsync("check_stock", new { text = "a" });
        await server.CallAsync("list_overdue_invoices");

        Assert.Equal("POST Login", server.Sap.Requests[0]);
        Assert.Equal(5, server.Sap.Requests.Count - 1);
        Assert.All(server.Sap.Requests.Skip(1), r => Assert.StartsWith("GET ", r));
    }
}

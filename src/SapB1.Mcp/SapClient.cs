using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace SapB1.Mcp;

/// <summary>Error returned by the Service Layer, with the SAP code (for example -2028).</summary>
public sealed class SapException(int code, string message) : Exception(message)
{
    public int Code { get; } = code;
}

/// <summary>
/// Reads collections from the Service Layer. Logs in on first use, logs in again once when the session
/// expires, and follows result pages. There is no method that writes.
/// </summary>
public sealed class SapClient(HttpClient http, SapOptions options, ILogger<SapClient> log)
{
    private static readonly JsonSerializerOptions PascalCase = new() { PropertyNamingPolicy = null };
    private readonly SemaphoreSlim _loginLock = new(1, 1);
    private string? _session;

    /// <summary>Builds the HttpClient with the guard in front of whatever talks to the network.</summary>
    public static HttpClient CreateHttp(SapOptions options, HttpMessageHandler? network = null) =>
        new(new ReadOnlyGuard(options.BaseUrl, network ?? new SocketsHttpHandler
        {
            UseCookies = false,         // the session cookie is sent by hand, see LoginAsync
            AllowAutoRedirect = false,  // a redirect would skip the guard
        }))
        { Timeout = TimeSpan.FromSeconds(30) };

    /// <summary>Returns up to <paramref name="limit"/> rows, and whether SAP had more.</summary>
    public async Task<(List<JsonElement> Rows, bool More)> ListAsync(string query, int limit, CancellationToken ct)
    {
        var rows = new List<JsonElement>();
        // One extra row tells us if the list was cut.
        for (string? next = $"{query}&$top={limit + 1}"; next is not null && rows.Count <= limit;)
        {
            var page = await GetAsync(next, ct);
            rows.AddRange(page.GetProperty("value").EnumerateArray());
            next = page.TryGetProperty("@odata.nextLink", out var link) ? link.GetString() : null;
        }

        var more = rows.Count > limit;
        if (more) rows.RemoveRange(limit, rows.Count - limit);
        return (rows, more);
    }

    private async Task<JsonElement> GetAsync(string path, CancellationToken ct)
    {
        for (var attempt = 1; ; attempt++)
        {
            var session = _session ?? await LoginAsync(null, ct);
            using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(options.BaseUrl, path));
            request.Headers.Add("Cookie", session);
            using var response = await http.SendAsync(request, ct);
            log.LogInformation("GET {Path} {Status}", Uri.UnescapeDataString(path), (int)response.StatusCode);

            if (response.IsSuccessStatusCode) return await response.Content.ReadFromJsonAsync<JsonElement>(ct);
            if (response.StatusCode != HttpStatusCode.Unauthorized || attempt > 1) throw await ErrorAsync(response, ct);
            await LoginAsync(session, ct);
        }
    }

    /// <param name="expired">The session that stopped working, so parallel calls log in only once.</param>
    private async Task<string> LoginAsync(string? expired, CancellationToken ct)
    {
        await _loginLock.WaitAsync(ct);
        try
        {
            if (_session is { } current && current != expired) return current;

            var credentials = new { CompanyDB = options.Company, UserName = options.User, options.Password };
            using var response = await http.PostAsJsonAsync(new Uri(options.BaseUrl, "Login"), credentials, PascalCase, ct);
            if (!response.IsSuccessStatusCode) throw await ErrorAsync(response, ct);

            // B1SESSION is the session. ROUTEID, when there is a load balancer, keeps us on the same node.
            var cookies = response.Headers.TryGetValues("Set-Cookie", out var values) ? values : [];
            return _session = string.Join("; ", cookies.Select(c => c.Split(';')[0]));
        }
        finally
        {
            _loginLock.Release();
        }
    }

    private static async Task<SapException> ErrorAsync(HttpResponseMessage response, CancellationToken ct)
    {
        try
        {
            var error = (await response.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("error");
            var code = error.GetProperty("code");
            var message = error.GetProperty("message");
            if (message.ValueKind == JsonValueKind.Object) message = message.GetProperty("value");
            return new SapException(
                code.ValueKind == JsonValueKind.Number ? code.GetInt32() : int.Parse(code.GetString()!),
                message.GetString() ?? "");
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or FormatException or InvalidOperationException)
        {
            return new SapException(0, $"HTTP {(int)response.StatusCode}");
        }
    }
}

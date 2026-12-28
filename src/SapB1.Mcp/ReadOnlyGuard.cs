namespace SapB1.Mcp;

/// <summary>Thrown when something tried to send a request that is not a plain read.</summary>
public sealed class WriteBlockedException(string message) : InvalidOperationException(message);

/// <summary>
/// Last stop before the network. Whatever the tools or the model do, only two kinds of request get out:
/// a GET on one of the readable collections, and the login itself.
/// It is a list of what is allowed, so anything new or unexpected is refused.
/// </summary>
public sealed class ReadOnlyGuard(Uri baseUrl, HttpMessageHandler inner) : DelegatingHandler(inner)
{
    private static readonly HashSet<string> Readable =
        new(StringComparer.Ordinal) { "BusinessPartners", "Items", "Orders", "Invoices" };

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        Check(request);
        return base.SendAsync(request, ct);
    }

    protected override HttpResponseMessage Send(HttpRequestMessage request, CancellationToken ct)
    {
        Check(request);
        return base.Send(request, ct);
    }

    private void Check(HttpRequestMessage request)
    {
        var uri = request.RequestUri;
        if (uri is null || !baseUrl.IsBaseOf(uri))
            throw new WriteBlockedException("Blocked: the request goes to another address.");

        var resource = uri.AbsolutePath[baseUrl.AbsolutePath.Length..];
        var allowed = request.Method == HttpMethod.Get ? Readable.Contains(resource)
            : request.Method == HttpMethod.Post && resource == "Login" && uri.Query.Length == 0;

        if (!allowed)
            throw new WriteBlockedException($"Blocked: {request.Method} {resource} is not on the read-only list.");
    }
}

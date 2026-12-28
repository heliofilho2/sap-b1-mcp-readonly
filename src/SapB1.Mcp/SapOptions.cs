namespace SapB1.Mcp;

/// <summary>Connection settings. A class, not a record, so the password never shows up in ToString().</summary>
public sealed class SapOptions
{
    public required Uri BaseUrl { get; init; }
    public required string Company { get; init; }
    public required string User { get; init; }
    public required string Password { get; init; }

    public static SapOptions Demo { get; } = new()
    {
        BaseUrl = new Uri("http://localhost/b1s/v2/"), Company = "DEMO", User = "demo", Password = "demo",
    };

    public static SapOptions From(Func<string, string?> read)
    {
        string Required(string name) => read(name) is { Length: > 0 } value
            ? value
            : throw new ArgumentException($"{name} is not set. Use --demo to try it without SAP.");

        var url = Required("B1_URL").TrimEnd('/') + "/";
        if (!Uri.TryCreate(url, UriKind.Absolute, out var baseUrl) || baseUrl.Scheme is not ("https" or "http"))
            throw new ArgumentException("B1_URL is not a valid address. Example: https://sap.example.com:50000/b1s/v2/");
        if (baseUrl.Scheme == "http" && !baseUrl.IsLoopback)
            throw new ArgumentException("B1_URL must use https, because the password travels in the login request.");

        return new SapOptions
        {
            BaseUrl = baseUrl,
            Company = Required("B1_COMPANY"),
            User = Required("B1_USER"),
            Password = Required("B1_PASSWORD"),
        };
    }
}

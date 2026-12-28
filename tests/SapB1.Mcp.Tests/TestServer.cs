using System.IO.Pipelines;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace SapB1.Mcp.Tests;

internal sealed class FixedClock : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => new(2026, 12, 28, 12, 0, 0, TimeSpan.Zero);
    public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
}

/// <summary>The real server and a real MCP client, joined by pipes. Only SAP is fake.</summary>
internal sealed class TestServer : IAsyncDisposable
{
    private readonly IHost _host;

    private TestServer(IHost host, McpClient client, FakeSap sap) => (_host, Client, Sap) = (host, client, sap);

    public McpClient Client { get; }
    public FakeSap Sap { get; }

    public static async Task<TestServer> StartAsync(SapOptions? options = null, HttpMessageHandler? network = null)
    {
        var clock = new FixedClock();
        var sap = new FakeSap(clock);
        Pipe toServer = new(), toClient = new();

        var builder = Host.CreateEmptyApplicationBuilder(null);
        builder.Logging.ClearProviders();
        builder.Services.AddSapServer(options ?? SapOptions.Demo, clock, network ?? sap)
            .WithStreamServerTransport(toServer.Reader.AsStream(), toClient.Writer.AsStream());
        var host = builder.Build();
        await host.StartAsync();

        var client = await McpClient.CreateAsync(
            new StreamClientTransport(toServer.Writer.AsStream(), toClient.Reader.AsStream()));
        return new TestServer(host, client, sap);
    }

    public async Task<JsonElement> CallAsync(string tool, object? arguments = null)
    {
        var result = await RawAsync(tool, arguments);
        Assert.False(result.IsError ?? false, Message(result));
        return JsonSerializer.SerializeToElement(result.StructuredContent);
    }

    public async Task<string> FailAsync(string tool, object? arguments = null)
    {
        var result = await RawAsync(tool, arguments);
        Assert.True(result.IsError);
        return Message(result);
    }

    private async Task<CallToolResult> RawAsync(string tool, object? arguments) => await Client.CallToolAsync(
        tool, JsonSerializer.SerializeToElement(arguments ?? new { }).EnumerateObject().ToDictionary(p => p.Name, p => (object?)p.Value));

    private static string Message(CallToolResult result) => string.Concat(result.Content.OfType<TextContentBlock>().Select(c => c.Text));

    public async ValueTask DisposeAsync()
    {
        await Client.DisposeAsync();
        await _host.StopAsync();
        _host.Dispose();
    }
}

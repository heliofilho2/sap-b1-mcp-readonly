using System.Diagnostics;
using ModelContextProtocol.Client;

namespace SapB1.Mcp.Tests;

/// <summary>Runs the real program as a separate process, the way Claude or an editor does.</summary>
public class ProgramTests
{
    private static readonly string Server = Path.Combine(AppContext.BaseDirectory, "SapB1.Mcp.dll");

    [Fact]
    public async Task Works_over_stdio_with_demo_data()
    {
        await using var client = await McpClient.CreateAsync(new StdioClientTransport(new StdioClientTransportOptions
        {
            Name = "sap-b1", Command = "dotnet", Arguments = [Server, "--demo"],
        }));
        var result = await client.CallToolAsync("list_overdue_invoices", new Dictionary<string, object?>());
        Assert.False(result.IsError ?? false);
        Assert.Contains("5001", result.StructuredContent.ToString());
    }

    [Fact]
    public async Task Without_settings_it_stops_and_says_what_is_missing()
    {
        var start = new ProcessStartInfo("dotnet", [Server]) { RedirectStandardError = true, RedirectStandardOutput = true };
        foreach (var name in new[] { "B1_URL", "B1_COMPANY", "B1_USER", "B1_PASSWORD" }) start.Environment.Remove(name);
        using var process = Process.Start(start)!;
        var error = await process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        Assert.Equal(1, process.ExitCode);
        Assert.Contains("B1_URL is not set", error);
    }

    [Theory]
    [InlineData("http://sap.example.com:50000/b1s/v2", false)]
    [InlineData("https://sap.example.com:50000/b1s/v2", true)]
    [InlineData("http://localhost:50000/b1s/v2", true)]
    [InlineData("sap", false)]
    public void Refuses_to_send_the_password_without_https(string url, bool ok)
    {
        string? Read(string name) => name == "B1_URL" ? url : "x";
        if (ok) Assert.EndsWith("/b1s/v2/", SapOptions.From(Read).BaseUrl.ToString());
        else Assert.Throws<ArgumentException>(() => SapOptions.From(Read));
    }
}

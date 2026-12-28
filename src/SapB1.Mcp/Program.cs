using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using SapB1.Mcp;

var demo = args.Contains("--demo");
SapOptions options;
try
{
    options = demo ? SapOptions.Demo : SapOptions.From(Environment.GetEnvironmentVariable);
}
catch (ArgumentException e)
{
    Console.Error.WriteLine(e.Message);
    return 1;
}

var builder = Host.CreateApplicationBuilder();
// The protocol owns stdout, so every log line goes to stderr.
builder.Logging.ClearProviders().AddConsole(o => o.LogToStandardErrorThreshold = LogLevel.Trace);
builder.Services
    .AddSapServer(options, TimeProvider.System, demo ? new FakeSap(TimeProvider.System) : null)
    .WithStdioServerTransport();

await builder.Build().RunAsync();
return 0;

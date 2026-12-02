using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

// vocabulaLab's MCP server over standard input and output.  Standard output carries MCP only, so every log line goes
// to standard error, which MCP clients (vocabula's included) keep for their logs.
var builder = Host.CreateApplicationBuilder(args);
builder.Logging.ClearProviders();
builder.Logging.AddConsole(o => o.LogToStandardErrorThreshold = LogLevel.Trace);
// The build's own version: release.yml sets it from the tag (v0.2.0 gives 0.2.0); a local build has the project's.
var version = typeof(Program).Assembly.GetName().Version?.ToString(3) ?? "0.0.0";
builder.Services
    .AddMcpServer(o => o.ServerInfo = new() { Name = "vocabulaLab", Version = version })
    .WithStdioServerTransport()
    .WithToolsFromAssembly();
await builder.Build().RunAsync();

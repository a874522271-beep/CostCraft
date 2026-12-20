using System.Text;
using CostCraft.Mcp;

Console.InputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
Console.OutputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

using var cts = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    cts.Cancel();
};

using var handler = new CostCraftToolHandler();
var server = new McpServer(handler);

try
{
    await server.RunAsync(Console.In, Console.Out, cts.Token);
}
catch (OperationCanceledException)
{
    // Normal shutdown
}
catch (Exception ex)
{
    await Console.Error.WriteLineAsync($"[CostCraft.Mcp] Fatal error: {ex}");
    Environment.ExitCode = 1;
}

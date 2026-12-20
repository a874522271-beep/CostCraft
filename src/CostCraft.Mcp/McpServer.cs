using System.Text.Json;
using System.Text.Json.Nodes;

namespace CostCraft.Mcp;

/// <summary>
/// Minimal, spec-compliant MCP JSON-RPC 2.0 server over newline-delimited Stdio.
/// Designed so HandleMessageAsync can also be invoked directly in unit tests.
/// </summary>
public sealed class McpServer(CostCraftToolHandler toolHandler)
{
    private static readonly JsonSerializerOptions CompactJson = new()
    {
        WriteIndented = false
    };

    public async Task RunAsync(TextReader input, TextWriter output, CancellationToken ct = default)
    {
        while (!ct.IsCancellationRequested)
        {
            var line = await input.ReadLineAsync(ct).ConfigureAwait(false);
            if (line is null)
                break;

            if (string.IsNullOrWhiteSpace(line))
                continue;

            var response = await HandleMessageAsync(line, ct).ConfigureAwait(false);
            if (response is not null)
            {
                await output.WriteLineAsync(response).ConfigureAwait(false);
                await output.FlushAsync(ct).ConfigureAwait(false);
            }
        }
    }

    public async Task<string?> HandleMessageAsync(string jsonLine, CancellationToken ct = default)
    {
        JsonNode? root;
        try
        {
            root = JsonNode.Parse(jsonLine);
        }
        catch (JsonException ex)
        {
            return SerializeError(null, -32700, $"Parse error: {ex.Message}");
        }

        if (root is not JsonObject req)
            return SerializeError(null, -32600, "Invalid Request");

        var idNode = req["id"]?.DeepClone();
        var method = req["method"]?.GetValue<string>();
        var paramsObj = req["params"] as JsonObject;

        // JSON-RPC notifications have no id and expect no response
        if (idNode is null)
            return null;

        if (string.IsNullOrWhiteSpace(method))
            return SerializeError(idNode, -32600, "Missing method");

        return method switch
        {
            "initialize" => HandleInitialize(idNode, paramsObj),
            "ping" => SerializeResult(idNode, new JsonObject()),
            "tools/list" => HandleToolsList(idNode),
            "tools/call" => await HandleToolsCallAsync(idNode, paramsObj, ct).ConfigureAwait(false),
            "resources/list" => SerializeResult(idNode, new JsonObject { ["resources"] = new JsonArray() }),
            "prompts/list" => SerializeResult(idNode, new JsonObject { ["prompts"] = new JsonArray() }),
            _ => SerializeError(idNode, -32601, $"Method not found: {method}")
        };
    }

    private static string HandleInitialize(JsonNode idNode, JsonObject? paramsObj)
    {
        var clientProtocol = paramsObj?["protocolVersion"]?.GetValue<string>();
        var protocolVersion = string.IsNullOrWhiteSpace(clientProtocol) ? "2024-11-05" : clientProtocol;

        var result = new JsonObject
        {
            ["protocolVersion"] = protocolVersion,
            ["capabilities"] = new JsonObject
            {
                ["tools"] = new JsonObject { ["listChanged"] = false }
            },
            ["serverInfo"] = new JsonObject
            {
                ["name"] = "costcraft",
                ["version"] = "1.0.0"
            }
        };

        return SerializeResult(idNode, result);
    }

    private string HandleToolsList(JsonNode idNode)
    {
        var toolsArray = new JsonArray();
        foreach (var def in toolHandler.GetToolDefinitions())
        {
            toolsArray.Add(new JsonObject
            {
                ["name"] = def.Name,
                ["description"] = def.Description,
                ["inputSchema"] = def.InputSchema.DeepClone()
            });
        }

        return SerializeResult(idNode, new JsonObject { ["tools"] = toolsArray });
    }

    private async Task<string> HandleToolsCallAsync(JsonNode idNode, JsonObject? paramsObj, CancellationToken ct)
    {
        var toolName = paramsObj?["name"]?.GetValue<string>();
        if (string.IsNullOrWhiteSpace(toolName))
            return SerializeError(idNode, -32602, "Missing tool name");

        var args = paramsObj?["arguments"] as JsonObject;
        var callRes = await toolHandler.ExecuteToolAsync(toolName, args, ct).ConfigureAwait(false);

        var result = new JsonObject
        {
            ["content"] = new JsonArray
            {
                new JsonObject
                {
                    ["type"] = "text",
                    ["text"] = callRes.Text
                }
            },
            ["isError"] = callRes.IsError
        };

        return SerializeResult(idNode, result);
    }

    private static string SerializeResult(JsonNode idNode, JsonObject result)
    {
        var resp = new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = idNode,
            ["result"] = result
        };
        return resp.ToJsonString(CompactJson);
    }

    private static string SerializeError(JsonNode? idNode, int code, string message)
    {
        var resp = new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = idNode,
            ["error"] = new JsonObject
            {
                ["code"] = code,
                ["message"] = message
            }
        };
        return resp.ToJsonString(CompactJson);
    }
}

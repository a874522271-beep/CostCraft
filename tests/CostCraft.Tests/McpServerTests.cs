using System.Text.Json.Nodes;
using CostCraft.Mcp;

namespace CostCraft.Tests;

public sealed class McpServerTests
{
    [Fact]
    public async Task InitializeAndToolsList_ReturnsPricingToolsWithSchemas()
    {
        using var handler = new CostCraftToolHandler(bridgeUrl: "http://127.0.0.1:19999");
        var server = new McpServer(handler);

        var initRespJson = await server.HandleMessageAsync(
            """{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2024-11-05","capabilities":{},"clientInfo":{"name":"test","version":"1.0"}}}""");
        Assert.NotNull(initRespJson);
        var initResp = JsonNode.Parse(initRespJson!)!.AsObject();
        Assert.Equal("costcraft", initResp["result"]?["serverInfo"]?["name"]?.GetValue<string>());

        var notifResp = await server.HandleMessageAsync(
            """{"jsonrpc":"2.0","method":"notifications/initialized"}""");
        Assert.Null(notifResp);

        var listRespJson = await server.HandleMessageAsync(
            """{"jsonrpc":"2.0","id":2,"method":"tools/list","params":{}}""");
        Assert.NotNull(listRespJson);
        var listResp = JsonNode.Parse(listRespJson!)!.AsObject();
        var tools = listResp["result"]?["tools"]?.AsArray();
        Assert.NotNull(tools);
        Assert.Equal(17, tools!.Count);
        Assert.Contains(tools, t => t?["name"]?.GetValue<string>() == "costcraft_apply_quota");
        Assert.Contains(tools, t => t?["name"]?.GetValue<string>() == "costcraft_batch_apply_quotas");
        Assert.Contains(tools, t => t?["name"]?.GetValue<string>() == "costcraft_audit_xml");
        Assert.Contains(tools, t => t?["name"]?.GetValue<string>() == "costcraft_import_excel_pricing");
    }

    [Fact]
    public async Task ToolsCall_SearchBoqStandardsAndQuotas_ReturnsRealData()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "CostCraftMcpTest_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        var tempQuotasDb = Path.Combine(tempDir, "quotas.db");

        try
        {
            using var handler = new CostCraftToolHandler(
                bridgeUrl: "http://127.0.0.1:19999",
                quotaDbPath: tempQuotasDb);
            var server = new McpServer(handler);

            // 1. Search 24清单 standard BOQ items
            var boqRespJson = await server.HandleMessageAsync(
                """{"jsonrpc":"2.0","id":3,"method":"tools/call","params":{"name":"costcraft_search_boq_standards","arguments":{"standardVersion":"24清单","keyword":"010101001"}}}""");
            var boqResp = JsonNode.Parse(boqRespJson!)!.AsObject();
            Assert.False(boqResp["result"]?["isError"]?.GetValue<bool>());
            var boqText = boqResp["result"]?["content"]?[0]?["text"]?.GetValue<string>() ?? "";
            Assert.Contains("010101001", boqText);

            // 2. Upsert custom quota and search it
            var upsertJson = await server.HandleMessageAsync(
                """{"jsonrpc":"2.0","id":4,"method":"tools/call","params":{"name":"costcraft_upsert_quota_catalog","arguments":{"code":"MCP-001","name":"测试MCP企业定额","unit":"10m3","specialty":"企业定额","resources":[{"resourceCode":"RG-01","name":"普工","category":"Labor","unit":"工日","consumption":5,"basePrice":120,"marketPrice":130}]}}}""");
            var upsertResp = JsonNode.Parse(upsertJson!)!.AsObject();
            Assert.False(upsertResp["result"]?["isError"]?.GetValue<bool>());

            var quotaSearchJson = await server.HandleMessageAsync(
                """{"jsonrpc":"2.0","id":5,"method":"tools/call","params":{"name":"costcraft_search_quotas","arguments":{"keyword":"MCP-001"}}}""");
            var quotaSearchResp = JsonNode.Parse(quotaSearchJson!)!.AsObject();
            var quotaText = quotaSearchResp["result"]?["content"]?[0]?["text"]?.GetValue<string>() ?? "";
            Assert.Contains("MCP-001", quotaText);
            Assert.Contains("测试MCP企业定额", quotaText);
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, true);
        }
    }

    [Fact]
    public async Task ToolsCall_BridgeUnavailable_ReturnsFriendlyError()
    {
        using var handler = new CostCraftToolHandler(bridgeUrl: "http://127.0.0.1:19998");
        var server = new McpServer(handler);

        var respJson = await server.HandleMessageAsync(
            """{"jsonrpc":"2.0","id":6,"method":"tools/call","params":{"name":"costcraft_health","arguments":{}}}""");
        var resp = JsonNode.Parse(respJson!)!.AsObject();
        Assert.True(resp["result"]?["isError"]?.GetValue<bool>());
        var text = resp["result"]?["content"]?[0]?["text"]?.GetValue<string>() ?? "";
        Assert.Contains("无法连接 CostCraft 桌面端", text);
    }

    [Fact]
    public async Task ToolsCall_AuditXml_ReturnsStructuredAuditReport()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "CostCraftMcpAudit_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        var xmlPath = Path.Combine(tempDir, "sample.xml");

        try
        {
            var project = CostCraft.Engine.Presets.SampleDataFactory.CreateSampleProject();
            CostCraft.Persistence.Xml.XmlExchangeService.ExportProjectToXml(project, xmlPath);

            using var handler = new CostCraftToolHandler(bridgeUrl: "http://127.0.0.1:19997");
            var server = new McpServer(handler);

            var payload = new JsonObject
            {
                ["jsonrpc"] = "2.0",
                ["id"] = 7,
                ["method"] = "tools/call",
                ["params"] = new JsonObject
                {
                    ["name"] = "costcraft_audit_xml",
                    ["arguments"] = new JsonObject { ["xmlPath"] = xmlPath }
                }
            };
            var respJson = await server.HandleMessageAsync(payload.ToJsonString());
            var resp = JsonNode.Parse(respJson!)!.AsObject();
            Assert.False(resp["result"]?["isError"]?.GetValue<bool>());
            var text = resp["result"]?["content"]?[0]?["text"]?.GetValue<string>() ?? "";
            Assert.Contains("示范工程", text);
            Assert.Contains("totalBoqCount", text);
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, true);
        }
    }
}

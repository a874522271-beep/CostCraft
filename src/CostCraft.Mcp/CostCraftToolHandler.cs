using System.Net.Http;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using CostCraft.Domain.Enums;
using CostCraft.Domain.Models;
using CostCraft.Persistence.Sqlite;
using CostCraft.Persistence.Xml;

namespace CostCraft.Mcp;

public sealed record McpToolDefinition(string Name, string Description, JsonObject InputSchema);

public sealed record McpToolCallResult(bool IsError, string Text);

/// <summary>
/// Implements CostCraft MCP tools for inspecting BOQ items, searching 13/24 standards & quotas,
/// and applying/converting/batch-assigning quotas against the live CostCraft desktop app.
/// </summary>
public sealed class CostCraftToolHandler : IDisposable
{
    private readonly HttpClient _http;
    private readonly string _bridgeBaseUrl;
    private readonly SqliteBoqCatalogRepository _boqRepo;
    private readonly SqliteQuotaCatalogRepository _quotaRepo;

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        WriteIndented = true
    };

    public CostCraftToolHandler(
        string? bridgeUrl = null,
        string? boqDbPath = null,
        string? quotaDbPath = null,
        HttpMessageHandler? httpHandler = null)
    {
        var rawUrl = string.IsNullOrWhiteSpace(bridgeUrl)
            ? (Environment.GetEnvironmentVariable("COSTCRAFT_BRIDGE_URL") ?? "http://127.0.0.1:18642")
            : bridgeUrl;
        _bridgeBaseUrl = rawUrl.TrimEnd('/');

        _http = httpHandler is null ? new HttpClient() : new HttpClient(httpHandler);
        _http.Timeout = TimeSpan.FromSeconds(15);

        _boqRepo = new SqliteBoqCatalogRepository(boqDbPath);
        _quotaRepo = new SqliteQuotaCatalogRepository(quotaDbPath);
    }

    public IReadOnlyList<McpToolDefinition> GetToolDefinitions() =>
    [
        Tool("costcraft_health",
            "检查 CostCraft 桌面端是否正在运行，并返回当前打开工程名称、计价标准（13/24清单）、税制、工程总造价和未套价清单数量。",
            Schema()),

        Tool("costcraft_get_project_summary",
            "获取当前打开工程的完整结构树（单项工程 -> 单位工程），包含各单位工程分部分项/措施/其他/规费/税金/总造价/单方造价以及未套定额清单数量。",
            Schema()),

        Tool("costcraft_list_boq_items",
            "列出指定单位工程（默认当前激活单位工程）中的工程量清单项目。支持只筛选尚未套定额的清单（onlyUnpriced=true），用于批量智能套价前的清单扫描。",
            Schema(new JsonObject
            {
                ["unitProjectId"] = Prop("string", "单位工程 ID、编码或名称；留空表示当前激活的单位工程"),
                ["onlyUnpriced"] = Prop("boolean", "是否只返回尚未关联定额子目的清单（默认 false）"),
                ["includeSections"] = Prop("boolean", "是否包含分部标题行（默认 true）")
            })),

        Tool("costcraft_get_boq_detail",
            "获取单条工程量清单的完整详情，包括项目特征、综合单价组成、已关联定额子目及每条定额的工料机明细。",
            Schema(new JsonObject
            {
                ["unitProjectId"] = Prop("string", "单位工程 ID、编码或名称；留空表示当前激活的单位工程"),
                ["boqId"] = Prop("string", "清单项 GUID（优先使用）"),
                ["code"] = Prop("string", "清单编码（当未传 boqId 时按编码查找）")
            })),

        Tool("costcraft_search_boq_standards",
            "检索本地 13清单 (GB50500-2013) 与 24清单 (GB/T50854-2024) 标准清单库，返回9位编码、项目名称、项目特征模板、计量单位与工程量计算规则。",
            Schema(new JsonObject
            {
                ["standardVersion"] = Prop("string", "清单版本：'24清单'、'13清单' 或 '全部'（默认 '24清单'）"),
                ["specialty"] = Prop("string", "专业过滤（如 '房屋建筑与装饰工程'、'通用安装工程'、'市政工程' 或 '全部'）"),
                ["chapter"] = Prop("string", "附录章节名称过滤（如 '附录A 土石方工程' 或 '全部'）"),
                ["keyword"] = Prop("string", "编码前缀或名称/特征关键字（如 '010502'、'矩形柱'、'挖基坑'）"),
                ["limit"] = Prop("integer", "最大返回条数（默认 30，最大 100）")
            })),

        Tool("costcraft_search_quotas",
            "检索本地定额库（含官方广东2018全专业综合定额 guangdong_2018_quotas.db 与用户/企业定额 quotas.db），支持按定额库、专业、编号或名称检索，返回定额编号、名称、单位、取费基数/费率及标准工料机消耗量。",
            Schema(new JsonObject
            {
                ["keyword"] = Prop("string", "定额编号或名称关键字（如 'A1-1-1'、'C10-1-68'、'矩形柱'）"),
                ["specialty"] = Prop("string", "专业过滤（如 '土石方工程'、'混凝土工程'、'全部'）"),
                ["libraryName"] = Prop("string", "定额库名称过滤（如 '广东2018-房屋建筑与装饰工程'、'广东2018-通用安装工程'、'广东2018-市政工程'、'全部'）"),
                ["limit"] = Prop("integer", "最大返回条数（默认 30，最大 100）")
            })),

        Tool("costcraft_upsert_quota_catalog",
            "向本地定额库（quotas.db）新增或更新企业/地方定额条目（含工料机消耗量），供后续在软件或 MCP 中反复检索套用；若桌面端正在运行则自动刷新界面定额库。",
            Schema(new JsonObject
            {
                ["code"] = Prop("string", "定额编号（必填，如 'QY-001'）"),
                ["name"] = Prop("string", "定额名称（必填）"),
                ["unit"] = Prop("string", "定额单位（必填，如 '10m3'、'm2'、't'）"),
                ["specialty"] = Prop("string", "所属专业（默认 '企业补充定额'）"),
                ["libraryName"] = Prop("string", "定额库名称（默认 '用户/MCP补充定额库'）"),
                ["managementFeeBase"] = Prop("string", "取费基数：Labor | LaborAndMachine | DirectCost（默认 LaborAndMachine）"),
                ["managementRate"] = Prop("number", "默认管理费率 %（默认 15）"),
                ["profitRate"] = Prop("number", "默认利润率 %（默认 8）"),
                ["resources"] = new JsonObject
                {
                    ["type"] = "array",
                    ["description"] = "工料机消耗明细数组",
                    ["items"] = new JsonObject
                    {
                        ["type"] = "object",
                        ["properties"] = new JsonObject
                        {
                            ["resourceCode"] = Prop("string", "工料机编码"),
                            ["name"] = Prop("string", "名称"),
                            ["spec"] = Prop("string", "规格型号"),
                            ["category"] = Prop("string", "Labor | Material | MainMaterial | Machine"),
                            ["unit"] = Prop("string", "单位"),
                            ["consumption"] = Prop("number", "定额含量"),
                            ["basePrice"] = Prop("number", "基期单价"),
                            ["marketPrice"] = Prop("number", "市场单价")
                        }
                    }
                }
            }, ["code", "name", "unit"])),

        Tool("costcraft_add_boq_item",
            "向当前运行的 CostCraft 单位工程中插入一条标准 13/24 清单（传入 standardCode 自动生成12位顺序编码并带出项目特征）或补充清单/分部标题。",
            Schema(new JsonObject
            {
                ["unitProjectId"] = Prop("string", "单位工程 ID、编码或名称；留空表示当前激活单位工程"),
                ["standardCode"] = Prop("string", "9位国标清单编码（如 '010502001'）；传入后自动带出官方名称、单位与特征模板"),
                ["standardVersion"] = Prop("string", "指定 '24清单' 或 '13清单'（留空按当前工程计价标准）"),
                ["code"] = Prop("string", "自定义/补充清单编码（未传 standardCode 时使用）"),
                ["name"] = Prop("string", "清单名称（补充清单必填，传 standardCode 时可覆盖默认名称）"),
                ["unit"] = Prop("string", "计量单位"),
                ["quantity"] = Prop("number", "工程量（默认 1）"),
                ["featureDescription"] = Prop("string", "项目特征描述"),
                ["isSectionHeader"] = Prop("boolean", "是否为分部标题行（默认 false）")
            })),

        Tool("costcraft_apply_quota",
            "为指定清单子目套用一条定额库中的定额，支持自动按定额单位换算工程量（如 10m3、100m2），实时重算综合单价并记录撤销点（Ctrl+Z 可撤销）。",
            Schema(new JsonObject
            {
                ["unitProjectId"] = Prop("string", "单位工程 ID、编码或名称；留空表示当前激活单位工程"),
                ["boqId"] = Prop("string", "目标清单项 GUID（优先使用）"),
                ["boqCode"] = Prop("string", "目标清单编码（当未传 boqId 时使用）"),
                ["quotaCode"] = Prop("string", "定额库中的定额编号（必填，如 'DE-A4-003'）"),
                ["quantity"] = Prop("number", "定额工程量；省略时按清单工程量与定额单位自动换算"),
                ["managementRate"] = Prop("number", "覆盖默认管理费率 %（可选）"),
                ["profitRate"] = Prop("number", "覆盖默认利润率 %（可选）"),
                ["replaceExisting"] = Prop("boolean", "是否清空该清单原有定额后再套用（默认 false）")
            }, ["quotaCode"])),

        Tool("costcraft_batch_apply_quotas",
            "一键批量为多条清单子目套用定额（一次撤销点 + 一次全工程实时重算），最适合 AI 帮用户批量自动组价。",
            Schema(new JsonObject
            {
                ["unitProjectId"] = Prop("string", "单位工程 ID、编码或名称；留空表示当前激活单位工程"),
                ["assignments"] = new JsonObject
                {
                    ["type"] = "array",
                    ["description"] = "批量套定额映射列表",
                    ["items"] = new JsonObject
                    {
                        ["type"] = "object",
                        ["properties"] = new JsonObject
                        {
                            ["boqId"] = Prop("string", "目标清单项 GUID"),
                            ["boqCode"] = Prop("string", "目标清单编码"),
                            ["quotaCode"] = Prop("string", "定额编号（必填）"),
                            ["quantity"] = Prop("number", "定额工程量（可选，省略则自动换算）"),
                            ["managementRate"] = Prop("number", "管理费率 %（可选）"),
                            ["profitRate"] = Prop("number", "利润率 %（可选）"),
                            ["replaceExisting"] = Prop("boolean", "是否替换该清单已有定额（默认 false）")
                        },
                        ["required"] = new JsonArray("quotaCode")
                    }
                }
            }, ["assignments"])),

        Tool("costcraft_add_supplementary_quota",
            "为指定清单直接新增一条补充定额（输入人工/材料/机械单价），立即参与算价，并可选同步保存到本地定额库。",
            Schema(new JsonObject
            {
                ["unitProjectId"] = Prop("string", "单位工程 ID、编码或名称"),
                ["boqId"] = Prop("string", "目标清单 GUID"),
                ["boqCode"] = Prop("string", "目标清单编码"),
                ["code"] = Prop("string", "补充定额编号（如 'B1-1'）"),
                ["name"] = Prop("string", "补充定额名称"),
                ["specialty"] = Prop("string", "所属专业（默认 '企业补充定额'）"),
                ["unit"] = Prop("string", "单位"),
                ["quantity"] = Prop("number", "定额工程量（省略则同清单工程量）"),
                ["laborPrice"] = Prop("number", "人工费单价（元）"),
                ["materialPrice"] = Prop("number", "材料费单价（元）"),
                ["machinePrice"] = Prop("number", "机械费单价（元）"),
                ["managementRate"] = Prop("number", "管理费率 %（默认 15）"),
                ["profitRate"] = Prop("number", "利润率 %（默认 8）"),
                ["saveToCatalog"] = Prop("boolean", "是否同步存入 quotas.db（默认 true）")
            }, ["code", "name"])),

        Tool("costcraft_convert_quota",
            "对清单下已套用的定额执行换算（人工/材料/机械系数乘算，或主材/混凝土标号替换）并自动生成 [换: ...] 备注。",
            Schema(new JsonObject
            {
                ["unitProjectId"] = Prop("string", "单位工程 ID、编码或名称"),
                ["boqId"] = Prop("string", "清单 GUID"),
                ["boqCode"] = Prop("string", "清单编码"),
                ["quotaId"] = Prop("string", "定额子目 GUID"),
                ["quotaCode"] = Prop("string", "定额子目编号"),
                ["laborFactor"] = Prop("number", "人工消耗系数（默认 1）"),
                ["materialFactor"] = Prop("number", "材料消耗系数（默认 1）"),
                ["machineFactor"] = Prop("number", "机械消耗系数（默认 1）"),
                ["note"] = Prop("string", "自定义换算备注"),
                ["replaceOldResourceCode"] = Prop("string", "待替换的旧工料机编码（如 'ZC-C30'）"),
                ["newCode"] = Prop("string", "新材料编码"),
                ["newName"] = Prop("string", "新材料名称"),
                ["newSpec"] = Prop("string", "新规格/标号（如 'C35 泵送'）"),
                ["newMarketPrice"] = Prop("number", "新市场单价"),
                ["newConsumption"] = Prop("number", "新定额消耗量（可选）")
            })),

        Tool("costcraft_remove_quota",
            "从指定清单子目中移除某条定额或清空全部关联定额（用于重新套定额前清理）。",
            Schema(new JsonObject
            {
                ["unitProjectId"] = Prop("string", "单位工程 ID、编码或名称"),
                ["boqId"] = Prop("string", "清单 GUID"),
                ["boqCode"] = Prop("string", "清单编码"),
                ["quotaId"] = Prop("string", "要移除的定额 GUID"),
                ["quotaCode"] = Prop("string", "要移除的定额编号"),
                ["clearAll"] = Prop("boolean", "是否清空该清单所有定额（默认 false）")
            })),

        Tool("costcraft_update_resource_price",
            "在当前单位工程中按工料机编码批量调差市场单价（自动同步到全部引用该材料的定额并实时重算总造价）。",
            Schema(new JsonObject
            {
                ["unitProjectId"] = Prop("string", "单位工程 ID、编码或名称"),
                ["resourceCode"] = Prop("string", "工料机编码（如 'ZC-C30'）"),
                ["newMarketPrice"] = Prop("number", "新的市场单价（元）")
            }, ["resourceCode", "newMarketPrice"])),

        Tool("costcraft_save_or_export",
            "保存当前工程到 .cost 文件、导入/导出广东 COS4 (.cos4) 与 GB/T 50500 XML (.xml/.zbs/.tbs) 接口文件，或导出 6 表 Excel 造价报表 (.xlsx)。",
            Schema(new JsonObject
            {
                ["action"] = Prop("string", "操作类型：'save' | 'export_excel' | 'export_cos4' | 'export_xml' | 'import_cos4' | 'import_xml'"),
                ["filePath"] = Prop("string", "目标文件完整路径（save 时可选；其他操作必填，export_xml/import_xml 亦支持 .cos4 路径）"),
                ["unitProjectId"] = Prop("string", "导出 Excel 时的单位工程 ID、编码或名称（留空导出当前激活单位工程）")
            }, ["action"])),

        Tool("costcraft_audit_xml",
            "对外部造价软件导出的广东 COS4 (.cos4) 或 XML/ZBS/TBS 接口文件执行全面造价审核（算术勾稽、编码查重、13/24国标比对、漏项/零单价/缺特征、同项单价偏差、同材料调差不一致、安全文明/税率检查），并支持传入 compareXmlPath 做两版量价对比（如控制价 vs 投标报价）。",
            Schema(new JsonObject
            {
                ["xmlPath"] = Prop("string", "待审核 COS4/XML/ZBS/TBS 文件完整路径（必填）"),
                ["compareXmlPath"] = Prop("string", "可选：第二个 COS4/XML 文件路径；传入后将输出总造价差额、漏项/多出项、工程量差及单价偏差>15%的不平衡报价清单")
            }, ["xmlPath"])),

        Tool("costcraft_import_excel_pricing",
            "从结构化计价工作簿 (.xlsx) 完整导入单项/单位工程、分部、分部分项清单、18/12定额、措施/其他项目，可选另存为 .cost 工程。",
            Schema(new JsonObject
            {
                ["filePath"] = Prop("string", "结构化计价 Excel 完整路径（必填）"),
                ["saveCostPath"] = Prop("string", "可选：导入后同时另存为 .cost 工程文件的完整路径")
            }, ["filePath"]))
    ];

    public async Task<McpToolCallResult> ExecuteToolAsync(string name, JsonObject? args, CancellationToken ct = default)
    {
        args ??= new JsonObject();

        try
        {
            return name switch
            {
                "costcraft_health" => await CallBridgeGetAsync("/health", ct).ConfigureAwait(false),
                "costcraft_get_project_summary" => await CallBridgeGetAsync("/project/summary", ct).ConfigureAwait(false),
                "costcraft_list_boq_items" => await HandleListBoqItemsAsync(args, ct).ConfigureAwait(false),
                "costcraft_get_boq_detail" => await HandleGetBoqDetailAsync(args, ct).ConfigureAwait(false),
                "costcraft_search_boq_standards" => HandleSearchBoqStandards(args),
                "costcraft_search_quotas" => HandleSearchQuotas(args),
                "costcraft_upsert_quota_catalog" => await HandleUpsertQuotaCatalogAsync(args, ct).ConfigureAwait(false),
                "costcraft_add_boq_item" => await CallBridgePostAsync("/boq/add", args, ct).ConfigureAwait(false),
                "costcraft_apply_quota" => await CallBridgePostAsync("/quota/apply", args, ct).ConfigureAwait(false),
                "costcraft_batch_apply_quotas" => await CallBridgePostAsync("/quota/batch-apply", args, ct).ConfigureAwait(false),
                "costcraft_add_supplementary_quota" => await CallBridgePostAsync("/quota/add-supplementary", args, ct).ConfigureAwait(false),
                "costcraft_convert_quota" => await CallBridgePostAsync("/quota/convert", args, ct).ConfigureAwait(false),
                "costcraft_remove_quota" => await CallBridgePostAsync("/quota/remove", args, ct).ConfigureAwait(false),
                "costcraft_update_resource_price" => await CallBridgePostAsync("/resource/update-price", args, ct).ConfigureAwait(false),
                "costcraft_save_or_export" => await HandleSaveOrExportAsync(args, ct).ConfigureAwait(false),
                "costcraft_audit_xml" => HandleAuditXml(args),
                "costcraft_import_excel_pricing" => await CallBridgePostAsync("/project/import-excel-pricing", args, ct).ConfigureAwait(false),
                _ => new McpToolCallResult(true, $"未知工具: {name}")
            };
        }
        catch (Exception ex)
        {
            return new McpToolCallResult(true, $"工具执行异常: {ex.Message}");
        }
    }

    private Task<McpToolCallResult> HandleListBoqItemsAsync(JsonObject args, CancellationToken ct)
    {
        var qs = new List<string>();
        if (GetString(args, "unitProjectId") is { } uid)
            qs.Add($"unitProjectId={Uri.EscapeDataString(uid)}");
        if (GetBool(args, "onlyUnpriced") is { } onlyUnpriced)
            qs.Add($"onlyUnpriced={(onlyUnpriced ? "true" : "false")}");
        if (GetBool(args, "includeSections") is { } incSec)
            qs.Add($"includeSections={(incSec ? "true" : "false")}");

        var path = qs.Count > 0 ? $"/boq/list?{string.Join("&", qs)}" : "/boq/list";
        return CallBridgeGetAsync(path, ct);
    }

    private Task<McpToolCallResult> HandleGetBoqDetailAsync(JsonObject args, CancellationToken ct)
    {
        var qs = new List<string>();
        if (GetString(args, "unitProjectId") is { } uid)
            qs.Add($"unitProjectId={Uri.EscapeDataString(uid)}");
        if (GetString(args, "boqId") is { } bid)
            qs.Add($"boqId={Uri.EscapeDataString(bid)}");
        if (GetString(args, "code") is { } code)
            qs.Add($"code={Uri.EscapeDataString(code)}");

        var path = qs.Count > 0 ? $"/boq/detail?{string.Join("&", qs)}" : "/boq/detail";
        return CallBridgeGetAsync(path, ct);
    }

    private McpToolCallResult HandleSearchBoqStandards(JsonObject args)
    {
        if (!_boqRepo.IsAvailable)
            return new McpToolCallResult(true, $"未找到标准清单数据库: {_boqRepo.DatabasePath}");

        var version = GetString(args, "standardVersion") ?? "24清单";
        var specialty = GetString(args, "specialty") ?? "全部";
        var chapter = GetString(args, "chapter") ?? "全部";
        var keyword = GetString(args, "keyword");
        var limit = Math.Clamp(GetInt(args, "limit") ?? 30, 1, 100);

        var rows = _boqRepo.Search(version, specialty, chapter, keyword, limit);
        var payload = new
        {
            ok = true,
            standardVersion = version,
            count = rows.Count,
            items = rows.Select(r => new
            {
                r.StandardVersion,
                r.Specialty,
                r.ChapterName,
                r.SectionName,
                r.Code,
                r.Name,
                r.Unit,
                r.FeatureTemplate,
                r.CalcRule,
                r.WorkContent
            })
        };
        return new McpToolCallResult(false, JsonSerializer.Serialize(payload, JsonOpts));
    }

    private McpToolCallResult HandleSearchQuotas(JsonObject args)
    {
        var keyword = GetString(args, "keyword");
        var specialty = GetString(args, "specialty") ?? "全部";
        var libraryName = GetString(args, "libraryName") ?? "全部";
        var limit = Math.Clamp(GetInt(args, "limit") ?? 30, 1, 100);

        var rows = _quotaRepo.Search(keyword, specialty, libraryName, limit);
        var totalCatalogCount = _quotaRepo.GetCount(libraryName);
        var payload = new
        {
            ok = true,
            libraryName,
            totalCatalogCount,
            count = rows.Count,
            databasePath = _quotaRepo.DatabasePath,
            standardDatabasePath = _quotaRepo.StandardDatabasePath,
            items = rows.Select(q => new
            {
                q.LibraryName,
                q.Specialty,
                q.Code,
                q.Name,
                q.Unit,
                managementFeeBase = q.ManagementFeeBase.ToString(),
                q.DefaultManagementRate,
                q.DefaultProfitRate,
                resources = q.Resources.Select(r => new
                {
                    r.ResourceCode,
                    r.Name,
                    r.Spec,
                    category = r.Category.ToString(),
                    r.Unit,
                    r.Consumption,
                    r.BasePrice,
                    r.MarketPrice
                })
            })
        };
        return new McpToolCallResult(false, JsonSerializer.Serialize(payload, JsonOpts));
    }

    private async Task<McpToolCallResult> HandleUpsertQuotaCatalogAsync(JsonObject args, CancellationToken ct)
    {
        var code = GetString(args, "code");
        var name = GetString(args, "name");
        var unit = GetString(args, "unit");
        if (string.IsNullOrWhiteSpace(code) || string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(unit))
            return new McpToolCallResult(true, "code、name、unit 为必填字段");

        var feeBaseStr = GetString(args, "managementFeeBase") ?? "LaborAndMachine";
        _ = Enum.TryParse<ManagementFeeBase>(feeBaseStr, ignoreCase: true, out var feeBase);

        var resources = new List<QuotaCatalogResource>();
        if (args["resources"] is JsonArray arr)
        {
            foreach (var node in arr)
            {
                if (node is not JsonObject ro) continue;
                var catStr = GetString(ro, "category") ?? "Material";
                _ = Enum.TryParse<ResourceCategory>(catStr, ignoreCase: true, out var cat);
                resources.Add(new QuotaCatalogResource
                {
                    ResourceCode = GetString(ro, "resourceCode") ?? $"RES-{resources.Count + 1}",
                    Name = GetString(ro, "name") ?? "材料",
                    Spec = GetString(ro, "spec") ?? string.Empty,
                    Category = cat,
                    Unit = GetString(ro, "unit") ?? unit,
                    Consumption = GetDecimal(ro, "consumption") ?? 1m,
                    BasePrice = GetDecimal(ro, "basePrice") ?? 0m,
                    MarketPrice = GetDecimal(ro, "marketPrice") ?? 0m
                });
            }
        }

        var entry = new QuotaCatalogEntry
        {
            LibraryName = GetString(args, "libraryName") ?? "用户/MCP补充定额库",
            Specialty = GetString(args, "specialty") ?? "企业补充定额",
            Code = code.Trim(),
            Name = name.Trim(),
            Unit = unit.Trim(),
            ManagementFeeBase = feeBase,
            DefaultManagementRate = GetDecimal(args, "managementRate") ?? 15m,
            DefaultProfitRate = GetDecimal(args, "profitRate") ?? 8m,
            DefaultRiskRate = 0m,
            Resources = resources
        };

        _quotaRepo.EnsureInitialized();
        _quotaRepo.UpsertBatch([entry]);

        // Notify desktop UI to refresh catalog if currently open (ignore if closed)
        var refreshedDesktop = false;
        try
        {
            using var resp = await _http.PostAsync(
                $"{_bridgeBaseUrl}/catalog/refresh",
                new StringContent("{}", Encoding.UTF8, "application/json"),
                ct).ConfigureAwait(false);
            refreshedDesktop = resp.IsSuccessStatusCode;
        }
        catch
        {
            // Desktop app may not be running; catalog DB update already succeeded
        }

        return new McpToolCallResult(false, JsonSerializer.Serialize(new
        {
            ok = true,
            code = entry.Code,
            name = entry.Name,
            unit = entry.Unit,
            specialty = entry.Specialty,
            resourceCount = entry.Resources.Count,
            refreshedDesktop
        }, JsonOpts));
    }

    private Task<McpToolCallResult> HandleSaveOrExportAsync(JsonObject args, CancellationToken ct)
    {
        var action = GetString(args, "action")?.ToLowerInvariant();
        if (action == "save")
        {
            var body = new JsonObject();
            if (GetString(args, "filePath") is { } fp)
                body["filePath"] = fp;
            return CallBridgePostAsync("/project/save", body, ct);
        }

        if (action == "export_excel")
        {
            var fp = GetString(args, "filePath");
            if (string.IsNullOrWhiteSpace(fp))
                return Task.FromResult(new McpToolCallResult(true, "export_excel 必须提供 filePath（目标 .xlsx 路径）"));

            var body = new JsonObject
            {
                ["outputPath"] = fp
            };
            if (GetString(args, "unitProjectId") is { } uid)
                body["unitProjectId"] = uid;
            return CallBridgePostAsync("/project/export-excel", body, ct);
        }

        if (action is "export_xml" or "export_cos4")
        {
            var fp = GetString(args, "filePath");
            if (string.IsNullOrWhiteSpace(fp))
                return Task.FromResult(new McpToolCallResult(true, "export_xml/export_cos4 必须提供 filePath（目标 .cos4 或 .xml 路径）"));
            return CallBridgePostAsync("/project/export-xml", new JsonObject { ["outputPath"] = fp }, ct);
        }

        if (action is "import_xml" or "import_cos4")
        {
            var fp = GetString(args, "filePath");
            if (string.IsNullOrWhiteSpace(fp))
                return Task.FromResult(new McpToolCallResult(true, "import_xml/import_cos4 必须提供 filePath（待导入 .cos4/.xml/.zbs/.tbs 路径）"));
            return CallBridgePostAsync("/project/import-xml", new JsonObject { ["filePath"] = fp }, ct);
        }

        return Task.FromResult(new McpToolCallResult(true, $"不支持的 action: '{action}'（支持 save / export_excel / export_xml / import_xml）"));
    }

    private McpToolCallResult HandleAuditXml(JsonObject args)
    {
        var xmlPath = GetString(args, "xmlPath");
        if (string.IsNullOrWhiteSpace(xmlPath))
            return new McpToolCallResult(true, "必须提供 xmlPath");

        var report = XmlAuditService.AuditXmlFile(xmlPath.Trim(), _boqRepo);
        var comparePath = GetString(args, "compareXmlPath");
        if (!string.IsNullOrWhiteSpace(comparePath))
        {
            report.DiffSummary = XmlAuditService.CompareXmlFiles(xmlPath.Trim(), comparePath.Trim());
        }

        return new McpToolCallResult(false, JsonSerializer.Serialize(report, JsonOpts));
    }

    private async Task<McpToolCallResult> CallBridgeGetAsync(string relativePath, CancellationToken ct)
    {
        try
        {
            using var resp = await _http.GetAsync($"{_bridgeBaseUrl}{relativePath}", ct).ConfigureAwait(false);
            var text = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            return new McpToolCallResult(!resp.IsSuccessStatusCode, FormatJsonIfPossible(text));
        }
        catch (HttpRequestException)
        {
            return BridgeUnavailableResult();
        }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested)
        {
            return new McpToolCallResult(true, $"请求 CostCraft 桌面端超时 ({_bridgeBaseUrl})。");
        }
    }

    private async Task<McpToolCallResult> CallBridgePostAsync(string relativePath, JsonObject payload, CancellationToken ct)
    {
        try
        {
            var content = new StringContent(payload.ToJsonString(), Encoding.UTF8, "application/json");
            using var resp = await _http.PostAsync($"{_bridgeBaseUrl}{relativePath}", content, ct).ConfigureAwait(false);
            var text = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            return new McpToolCallResult(!resp.IsSuccessStatusCode, FormatJsonIfPossible(text));
        }
        catch (HttpRequestException)
        {
            return BridgeUnavailableResult();
        }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested)
        {
            return new McpToolCallResult(true, $"请求 CostCraft 桌面端超时 ({_bridgeBaseUrl})。");
        }
    }

    private McpToolCallResult BridgeUnavailableResult() => new(
        true,
        $"无法连接 CostCraft 桌面端 ({_bridgeBaseUrl})。请先双击桌面【CostCraft 工程造价计价软件】启动软件后再重试。");

    private static string FormatJsonIfPossible(string raw)
    {
        try
        {
            using var doc = JsonDocument.Parse(raw);
            return JsonSerializer.Serialize(doc.RootElement, JsonOpts);
        }
        catch
        {
            return raw;
        }
    }

    private static McpToolDefinition Tool(string name, string description, JsonObject inputSchema) =>
        new(name, description, inputSchema);

    private static JsonObject Schema(JsonObject? properties = null, string[]? required = null)
    {
        var obj = new JsonObject
        {
            ["type"] = "object",
            ["properties"] = properties ?? new JsonObject()
        };
        if (required is { Length: > 0 })
        {
            var arr = new JsonArray();
            foreach (var r in required)
                arr.Add(r);
            obj["required"] = arr;
        }
        return obj;
    }

    private static JsonObject Prop(string type, string description) => new()
    {
        ["type"] = type,
        ["description"] = description
    };

    private static string? GetString(JsonObject obj, string key) =>
        obj[key]?.GetValue<string>();

    private static bool? GetBool(JsonObject obj, string key) =>
        obj[key] is JsonValue v && v.TryGetValue<bool>(out var b) ? b : null;

    private static int? GetInt(JsonObject obj, string key) =>
        obj[key] is JsonValue v && v.TryGetValue<int>(out var i) ? i : null;

    private static decimal? GetDecimal(JsonObject obj, string key)
    {
        if (obj[key] is not JsonValue v) return null;
        if (v.TryGetValue<decimal>(out var d)) return d;
        if (v.TryGetValue<double>(out var dbl)) return (decimal)dbl;
        if (v.TryGetValue<int>(out var i)) return i;
        return null;
    }

    public void Dispose() => _http.Dispose();
}

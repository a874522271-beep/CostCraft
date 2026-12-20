using System.IO;
using System.Net;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Windows;
using CostCraft.App.ViewModels;
using CostCraft.Domain.Enums;
using CostCraft.Domain.Math;
using CostCraft.Domain.Models;
using CostCraft.Engine.Calculation;
using CostCraft.Persistence.Excel;

namespace CostCraft.App.Bridge;

/// <summary>
/// Embedded loopback HTTP JSON bridge inside CostCraft.App allowing the CostCraft.Mcp Stdio server
/// to inspect and update the live WPF project in real time with full Undo/Redo support.
/// </summary>
public sealed class McpBridgeServer : IDisposable
{
    public const string DefaultUrl = "http://127.0.0.1:18642/";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        WriteIndented = false
    };

    private readonly MainViewModel _vm;
    private readonly string _baseUrl;
    private HttpListener? _listener;
    private CancellationTokenSource? _cts;
    private Task? _loopTask;

    public string BaseUrl => _baseUrl;
    public bool IsRunning { get; private set; }

    public McpBridgeServer(MainViewModel vm, string? baseUrl = null)
    {
        _vm = vm;
        var raw = string.IsNullOrWhiteSpace(baseUrl)
            ? (Environment.GetEnvironmentVariable("COSTCRAFT_BRIDGE_URL") ?? DefaultUrl)
            : baseUrl;
        _baseUrl = raw.EndsWith('/') ? raw : raw + "/";
    }

    public void Start()
    {
        if (IsRunning) return;
        try
        {
            var listener = new HttpListener();
            listener.Prefixes.Add(_baseUrl);
            listener.Start();

            _listener = listener;
            _cts = new CancellationTokenSource();
            IsRunning = true;
            _vm.IsMcpRunning = true;
            _vm.McpBridgeStatus = $"MCP: 已就绪 ({_baseUrl.TrimEnd('/')})";
            Log($"服务已启动监听 {_baseUrl}");
            var token = _cts.Token;
            _loopTask = Task.Run(() => AcceptLoopAsync(listener, token), token);
        }
        catch (HttpListenerException)
        {
            IsRunning = false;
            _vm.IsMcpRunning = false;
            _vm.McpBridgeStatus = "MCP: 端口被占用 (已有实例运行)";
            Log("启动失败：端口 18642 已被其他进程占用，请关闭占用进程或重启软件后重试");
        }
        catch (Exception ex)
        {
            IsRunning = false;
            _vm.IsMcpRunning = false;
            _vm.McpBridgeStatus = $"MCP: 启动异常 ({ex.Message})";
            Log($"启动异常：{ex.Message}");
        }
    }

    public void Stop()
    {
        if (!IsRunning && _listener is null) return;
        IsRunning = false;
        _vm.IsMcpRunning = false;
        _vm.McpBridgeStatus = "MCP: 已停止";

        try { _cts?.Cancel(); } catch { }
        try
        {
            if (_listener is { IsListening: true })
                _listener.Stop();
            _listener?.Close();
        }
        catch { }

        _listener = null;
        _cts?.Dispose();
        _cts = null;
        Log("服务已停止");
    }

    private async Task AcceptLoopAsync(HttpListener listener, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested && listener.IsListening)
        {
            HttpListenerContext ctx;
            try
            {
                ctx = await listener.GetContextAsync().ConfigureAwait(false);
            }
            catch (HttpListenerException)
            {
                break;
            }
            catch (ObjectDisposedException)
            {
                break;
            }

            _ = Task.Run(() => HandleRequestAsync(ctx), ct);
        }
    }

    private void Log(string msg)
    {
        var line = $"[{DateTime.Now:HH:mm:ss}] {msg}";
        var disp = Application.Current?.Dispatcher;
        if (disp is null || disp.CheckAccess())
            _vm.AppendMcpLog(line);
        else
            disp.BeginInvoke(() => _vm.AppendMcpLog(line));
    }

    private async Task HandleRequestAsync(HttpListenerContext ctx)
    {
        var method = ctx.Request.HttpMethod.ToUpperInvariant();
        var path = ctx.Request.Url?.AbsolutePath.TrimEnd('/').ToLowerInvariant() ?? "/";
        if (string.IsNullOrEmpty(path)) path = "/";

        try
        {
            string body = string.Empty;
            if (method == "POST" && ctx.Request.HasEntityBody)
            {
                using var reader = new StreamReader(ctx.Request.InputStream, Encoding.UTF8);
                body = await reader.ReadToEndAsync().ConfigureAwait(false);
            }

            object result = (method, path) switch
            {
                ("GET", "/health") => InvokeOnUi(() => BuildHealth()),
                ("GET", "/project/summary") => InvokeOnUi(() => BuildProjectSummary()),
                ("GET", "/boq/list") => InvokeOnUi(() => BuildBoqList(ctx.Request)),
                ("GET", "/boq/detail") => InvokeOnUi(() => BuildBoqDetail(ctx.Request)),
                ("POST", "/boq/add") => InvokeOnUi(() => HandleAddBoq(body)),
                ("POST", "/quota/apply") => InvokeOnUi(() => HandleApplyQuota(body)),
                ("POST", "/quota/batch-apply") => InvokeOnUi(() => HandleBatchApplyQuotas(body)),
                ("POST", "/quota/add-supplementary") => InvokeOnUi(() => HandleAddSupplementaryQuota(body)),
                ("POST", "/quota/convert") => InvokeOnUi(() => HandleConvertQuota(body)),
                ("POST", "/quota/remove") => InvokeOnUi(() => HandleRemoveQuota(body)),
                ("POST", "/resource/update-price") => InvokeOnUi(() => HandleUpdateResourcePrice(body)),
                ("POST", "/project/save") => InvokeOnUi(() => HandleSaveProject(body)),
                ("POST", "/project/export-excel") => InvokeOnUi(() => HandleExportExcel(body)),
                ("POST", "/project/export-xml") => InvokeOnUi(() => HandleExportXml(body)),
                ("POST", "/project/import-xml") => InvokeOnUi(() => HandleImportXml(body)),
                ("POST", "/project/import-excel-pricing") => InvokeOnUi(() => HandleImportExcelPricing(body)),
                ("POST", "/catalog/refresh") => InvokeOnUi(() => HandleRefreshCatalog()),
                _ => throw new BridgeApiException(404, $"未知接口: {method} {path}")
            };

            Log($"{method} {path} -> 200 OK");
            await WriteJsonResponseAsync(ctx.Response, 200, result).ConfigureAwait(false);
        }
        catch (BridgeApiException bex)
        {
            Log($"{method} {path} -> {bex.StatusCode} ({bex.Message})");
            await WriteJsonResponseAsync(ctx.Response, bex.StatusCode, new { ok = false, error = bex.Message }).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Log($"{method} {path} -> 500 ({ex.Message})");
            await WriteJsonResponseAsync(ctx.Response, 500, new { ok = false, error = ex.Message }).ConfigureAwait(false);
        }
    }

    private T InvokeOnUi<T>(Func<T> action)
    {
        var disp = Application.Current?.Dispatcher;
        if (disp is null || disp.CheckAccess())
            return action();
        return disp.Invoke(action);
    }

    private object BuildHealth()
    {
        var active = _vm.ActiveUnitProject;
        var boqs = active?.BoqItems.Where(b => !b.IsSectionHeader).ToList() ?? [];
        return new
        {
            ok = true,
            app = "CostCraft",
            bridgeUrl = _baseUrl.TrimEnd('/'),
            projectName = _vm.CurrentProject.Name,
            standardVersion = _vm.CurrentProject.StandardVersion == PricingStandardVersion.Gb2024 ? "24清单" : "13清单",
            taxMode = _vm.CurrentProject.TaxMode == TaxMode.General ? "一般计税" : "简易计税",
            vatRate = _vm.CurrentProject.VatRate,
            activeUnitId = active?.Id,
            activeUnitName = active?.Name ?? string.Empty,
            totalCost = _vm.CurrentProject.TotalCost,
            boqCount = boqs.Count,
            unpricedBoqCount = boqs.Count(b => b.QuotaItems.Count == 0)
        };
    }

    private object BuildProjectSummary()
    {
        var p = _vm.CurrentProject;
        return new
        {
            ok = true,
            id = p.Id,
            code = p.Code,
            name = p.Name,
            standardName = p.StandardName,
            standardVersion = p.StandardVersion == PricingStandardVersion.Gb2024 ? "24清单" : "13清单",
            taxMode = p.TaxMode == TaxMode.General ? "一般计税" : "简易计税",
            vatRate = p.VatRate,
            buildingArea = p.BuildingArea,
            totalCost = p.TotalCost,
            unitAreaCost = p.UnitAreaCost,
            filePath = _vm.CurrentFilePath,
            isDirty = _vm.IsDirty,
            singleProjects = p.SingleProjects.OrderBy(s => s.SortOrder).Select(s => new
            {
                id = s.Id,
                code = s.Code,
                name = s.Name,
                buildingArea = s.BuildingArea,
                totalCost = s.TotalCost,
                unitProjects = s.UnitProjects.OrderBy(u => u.SortOrder).Select(u =>
                {
                    var items = u.BoqItems.Where(b => !b.IsSectionHeader).ToList();
                    return new
                    {
                        id = u.Id,
                        code = u.Code,
                        name = u.Name,
                        specialty = u.Specialty,
                        buildingArea = u.BuildingArea,
                        boqTotal = u.BoqTotal,
                        measureTotal = u.MeasureTotal,
                        otherTotal = u.OtherTotal,
                        regulatoryFeeTotal = u.RegulatoryFeeTotal,
                        preTaxTotal = u.PreTaxTotal,
                        taxTotal = u.TaxTotal,
                        totalCost = u.TotalCost,
                        unitAreaCost = u.UnitAreaCost,
                        boqCount = items.Count,
                        unpricedBoqCount = items.Count(b => b.QuotaItems.Count == 0),
                        isActive = _vm.ActiveUnitProject?.Id == u.Id
                    };
                })
            })
        };
    }

    private object BuildBoqList(HttpListenerRequest req)
    {
        var unitId = req.QueryString["unitProjectId"];
        var onlyUnpriced = string.Equals(req.QueryString["onlyUnpriced"], "true", StringComparison.OrdinalIgnoreCase);
        var includeSections = !string.Equals(req.QueryString["includeSections"], "false", StringComparison.OrdinalIgnoreCase);

        var unit = _vm.FindUnitProject(unitId)
                   ?? throw new BridgeApiException(404, "未找到指定的单位工程");

        var rows = unit.BoqItems.OrderBy(b => b.SortOrder).Where(b =>
        {
            if (onlyUnpriced) return !b.IsSectionHeader && b.QuotaItems.Count == 0;
            return includeSections || !b.IsSectionHeader;
        });

        return new
        {
            ok = true,
            unitProjectId = unit.Id,
            unitProjectName = unit.Name,
            boqTotal = unit.BoqTotal,
            unitTotalCost = unit.TotalCost,
            items = rows.Select(MapBoqSummary)
        };
    }

    private object BuildBoqDetail(HttpListenerRequest req)
    {
        var unit = _vm.FindUnitProject(req.QueryString["unitProjectId"])
                   ?? throw new BridgeApiException(404, "未找到指定的单位工程");
        var boq = _vm.FindBoqItem(unit, req.QueryString["boqId"], req.QueryString["code"])
                  ?? throw new BridgeApiException(404, "未找到指定的清单项");

        return new
        {
            ok = true,
            unitProjectId = unit.Id,
            unitProjectName = unit.Name,
            item = new
            {
                id = boq.Id,
                sortOrder = boq.SortOrder,
                isSectionHeader = boq.IsSectionHeader,
                code = boq.Code,
                name = boq.Name,
                featureDescription = boq.FeatureDescription,
                unit = boq.Unit,
                quantity = boq.Quantity,
                laborUnitPrice = boq.LaborUnitPrice,
                materialUnitPrice = boq.MaterialUnitPrice,
                machineUnitPrice = boq.MachineUnitPrice,
                managementUnitPrice = boq.ManagementUnitPrice,
                profitUnitPrice = boq.ProfitUnitPrice,
                riskUnitPrice = boq.RiskUnitPrice,
                comprehensiveUnitPrice = boq.ComprehensiveUnitPrice,
                totalPrice = boq.TotalPrice,
                quotas = boq.QuotaItems.Select(q => new
                {
                    id = q.Id,
                    code = q.Code,
                    name = q.Name,
                    unit = q.Unit,
                    quantity = q.Quantity,
                    adjustmentFactor = q.AdjustmentFactor,
                    managementFeeBase = q.ManagementFeeBase.ToString(),
                    managementRate = q.ManagementRate,
                    profitRate = q.ProfitRate,
                    riskRate = q.RiskRate,
                    conversionNote = q.ConversionNote,
                    laborUnitCost = q.LaborUnitCost,
                    materialUnitCost = q.MaterialUnitCost,
                    machineUnitCost = q.MachineUnitCost,
                    comprehensiveUnitCost = q.ComprehensiveUnitCost,
                    totalCost = q.TotalCost,
                    resources = q.Resources.Select(r => new
                    {
                        id = r.Id,
                        resourceCode = r.ResourceCode,
                        name = r.Name,
                        spec = r.Spec,
                        category = r.Category.ToString(),
                        unit = r.Unit,
                        consumption = r.Consumption,
                        totalQuantity = r.TotalQuantity,
                        basePrice = r.BasePrice,
                        marketPrice = r.MarketPrice,
                        marketTotal = r.MarketTotal
                    })
                })
            }
        };
    }

    private object HandleAddBoq(string body)
    {
        var req = Deserialize<AddBoqRequest>(body);
        var unit = _vm.FindUnitProject(req.UnitProjectId)
                   ?? throw new BridgeApiException(404, "未找到指定的单位工程");

        _vm.RecordUndoPoint();

        BoqItem newItem;
        if (!string.IsNullOrWhiteSpace(req.StandardCode))
        {
            var entry = _vm.FindStandardBoqByCode(req.StandardCode, req.StandardVersion)
                        ?? throw new BridgeApiException(404, $"标准清单库中未找到编码 '{req.StandardCode}'");
            var fullCode = PricingEngine.GenerateNext12DigitBoqCode(unit, entry.Code);
            newItem = new BoqItem
            {
                IsSectionHeader = false,
                Code = fullCode,
                Name = string.IsNullOrWhiteSpace(req.Name) ? entry.Name : req.Name.Trim(),
                FeatureDescription = string.IsNullOrWhiteSpace(req.FeatureDescription) ? entry.FeatureTemplate : req.FeatureDescription.Trim(),
                Unit = string.IsNullOrWhiteSpace(req.Unit) ? (string.IsNullOrWhiteSpace(entry.Unit) ? "项" : entry.Unit) : req.Unit.Trim(),
                Quantity = req.Quantity is > 0m ? req.Quantity.Value : 1m
            };
        }
        else
        {
            if (string.IsNullOrWhiteSpace(req.Name))
                throw new BridgeApiException(400, "新增补充清单或分部标题时必须提供 name");

            var isHeader = req.IsSectionHeader == true;
            newItem = new BoqItem
            {
                IsSectionHeader = isHeader,
                Code = string.IsNullOrWhiteSpace(req.Code) ? (isHeader ? "0100" : $"BC{unit.BoqItems.Count + 1:000}") : req.Code.Trim(),
                Name = req.Name.Trim(),
                FeatureDescription = req.FeatureDescription?.Trim() ?? string.Empty,
                Unit = isHeader ? string.Empty : (string.IsNullOrWhiteSpace(req.Unit) ? "项" : req.Unit.Trim()),
                Quantity = isHeader ? 0m : (req.Quantity ?? 1m)
            };
        }

        _vm.InsertBoqFromBridge(unit, newItem, $"MCP 已插入清单 [{newItem.Code}] {newItem.Name}");
        return new
        {
            ok = true,
            item = MapBoqSummary(newItem),
            unitTotalCost = unit.TotalCost,
            projectTotalCost = _vm.CurrentProject.TotalCost
        };
    }

    private object HandleApplyQuota(string body)
    {
        var req = Deserialize<ApplyQuotaRequest>(body);
        var unit = _vm.FindUnitProject(req.UnitProjectId)
                   ?? throw new BridgeApiException(404, "未找到指定的单位工程");
        var boq = _vm.FindBoqItem(unit, req.BoqId, req.BoqCode)
                  ?? throw new BridgeApiException(404, "未找到目标清单项（请提供有效的 boqId 或 boqCode）");
        if (boq.IsSectionHeader)
            throw new BridgeApiException(400, "不能对分部标题行套用定额");
        if (string.IsNullOrWhiteSpace(req.QuotaCode))
            throw new BridgeApiException(400, "必须提供 quotaCode");

        var entry = _vm.FindQuotaCatalogByCode(req.QuotaCode)
                    ?? throw new BridgeApiException(404, $"定额库中未找到编号 '{req.QuotaCode}'");

        _vm.RecordUndoPoint();
        if (req.ReplaceExisting == true)
            boq.QuotaItems.Clear();

        var qty = req.Quantity is > 0m
            ? req.Quantity.Value
            : MainViewModel.EstimateDefaultQuotaQty(boq.Quantity, entry.Unit);

        var quota = QuotaConverter.CreateQuotaFromCatalog(entry, qty);
        if (req.ManagementRate.HasValue) quota.ManagementRate = req.ManagementRate.Value;
        if (req.ProfitRate.HasValue) quota.ProfitRate = req.ProfitRate.Value;
        boq.QuotaItems.Add(quota);

        _vm.RefreshFromBridge($"MCP 已为 [{boq.Code}] 套用定额 {quota.Code} {quota.Name}", boq.Id, quota.Id);

        return new
        {
            ok = true,
            boqItem = MapBoqSummary(boq),
            appliedQuota = new
            {
                id = quota.Id,
                code = quota.Code,
                name = quota.Name,
                unit = quota.Unit,
                quantity = quota.Quantity,
                comprehensiveUnitCost = quota.ComprehensiveUnitCost,
                totalCost = quota.TotalCost
            },
            unitTotalCost = unit.TotalCost,
            projectTotalCost = _vm.CurrentProject.TotalCost
        };
    }

    private object HandleBatchApplyQuotas(string body)
    {
        var req = Deserialize<BatchApplyQuotasRequest>(body);
        if (req.Assignments is null || req.Assignments.Count == 0)
            throw new BridgeApiException(400, "assignments 不能为空");

        var unit = _vm.FindUnitProject(req.UnitProjectId)
                   ?? throw new BridgeApiException(404, "未找到指定的单位工程");

        _vm.RecordUndoPoint();

        var clearedBoqIds = new HashSet<Guid>();
        var results = new List<object>();
        var successCount = 0;

        foreach (var item in req.Assignments)
        {
            var boq = _vm.FindBoqItem(unit, item.BoqId, item.BoqCode);
            if (boq is null || boq.IsSectionHeader)
            {
                results.Add(new { ok = false, boqId = item.BoqId, boqCode = item.BoqCode, quotaCode = item.QuotaCode, error = "未找到有效的清单子目" });
                continue;
            }

            var entry = string.IsNullOrWhiteSpace(item.QuotaCode) ? null : _vm.FindQuotaCatalogByCode(item.QuotaCode);
            if (entry is null)
            {
                results.Add(new { ok = false, boqId = boq.Id, boqCode = boq.Code, quotaCode = item.QuotaCode, error = $"定额库中未找到 '{item.QuotaCode}'" });
                continue;
            }

            if (item.ReplaceExisting == true && clearedBoqIds.Add(boq.Id))
                boq.QuotaItems.Clear();

            var qty = item.Quantity is > 0m
                ? item.Quantity.Value
                : MainViewModel.EstimateDefaultQuotaQty(boq.Quantity, entry.Unit);

            var quota = QuotaConverter.CreateQuotaFromCatalog(entry, qty);
            if (item.ManagementRate.HasValue) quota.ManagementRate = item.ManagementRate.Value;
            if (item.ProfitRate.HasValue) quota.ProfitRate = item.ProfitRate.Value;
            boq.QuotaItems.Add(quota);
            successCount++;

            results.Add(new
            {
                ok = true,
                boqId = boq.Id,
                boqCode = boq.Code,
                boqName = boq.Name,
                quotaCode = quota.Code,
                quotaName = quota.Name,
                quotaQuantity = quota.Quantity
            });
        }

        _vm.RefreshFromBridge($"MCP 批量套用定额完成：成功 {successCount}/{req.Assignments.Count} 项");

        return new
        {
            ok = true,
            appliedCount = successCount,
            totalRequested = req.Assignments.Count,
            unitTotalCost = unit.TotalCost,
            projectTotalCost = _vm.CurrentProject.TotalCost,
            results
        };
    }

    private object HandleAddSupplementaryQuota(string body)
    {
        var req = Deserialize<AddSupplementaryQuotaRequest>(body);
        var unit = _vm.FindUnitProject(req.UnitProjectId)
                   ?? throw new BridgeApiException(404, "未找到指定的单位工程");
        var boq = _vm.FindBoqItem(unit, req.BoqId, req.BoqCode)
                  ?? throw new BridgeApiException(404, "未找到目标清单项");
        if (boq.IsSectionHeader)
            throw new BridgeApiException(400, "不能对分部标题行新增定额");
        if (string.IsNullOrWhiteSpace(req.Code) || string.IsNullOrWhiteSpace(req.Name))
            throw new BridgeApiException(400, "必须提供补充定额编号 code 和名称 name");

        var code = req.Code.Trim();
        var unitStr = string.IsNullOrWhiteSpace(req.Unit) ? (string.IsNullOrWhiteSpace(boq.Unit) ? "项" : boq.Unit) : req.Unit.Trim();
        var resources = new List<QuotaCatalogResource>();
        if (req.LaborPrice > 0m)
        {
            resources.Add(new QuotaCatalogResource
            {
                ResourceCode = $"RG-{code}",
                Name = "补充人工",
                Spec = "综合",
                Category = ResourceCategory.Labor,
                Unit = "工日",
                Consumption = 1m,
                BasePrice = req.LaborPrice,
                MarketPrice = req.LaborPrice
            });
        }
        if (req.MaterialPrice > 0m)
        {
            resources.Add(new QuotaCatalogResource
            {
                ResourceCode = $"CL-{code}",
                Name = "补充材料",
                Spec = "综合",
                Category = ResourceCategory.Material,
                Unit = unitStr,
                Consumption = 1m,
                BasePrice = req.MaterialPrice,
                MarketPrice = req.MaterialPrice
            });
        }
        if (req.MachinePrice > 0m)
        {
            resources.Add(new QuotaCatalogResource
            {
                ResourceCode = $"JX-{code}",
                Name = "补充机械",
                Spec = "综合",
                Category = ResourceCategory.Machine,
                Unit = "台班",
                Consumption = 1m,
                BasePrice = req.MachinePrice,
                MarketPrice = req.MachinePrice
            });
        }

        var entry = new QuotaCatalogEntry
        {
            LibraryName = "用户/MCP补充定额库",
            Specialty = string.IsNullOrWhiteSpace(req.Specialty) ? "企业补充定额" : req.Specialty.Trim(),
            Code = code,
            Name = req.Name.Trim(),
            Unit = unitStr,
            ManagementFeeBase = ManagementFeeBase.LaborAndMachine,
            DefaultManagementRate = req.ManagementRate ?? 15m,
            DefaultProfitRate = req.ProfitRate ?? 8m,
            DefaultRiskRate = 0m,
            Resources = resources
        };

        if (req.SaveToCatalog == true)
            _vm.SaveCustomCatalogQuota(entry);

        _vm.RecordUndoPoint();
        var qty = req.Quantity is > 0m ? req.Quantity.Value : (boq.Quantity > 0m ? boq.Quantity : 1m);
        var quota = QuotaConverter.CreateQuotaFromCatalog(entry, qty);
        boq.QuotaItems.Add(quota);

        _vm.RefreshFromBridge($"MCP 已新增补充定额 {quota.Code} {quota.Name}", boq.Id, quota.Id);

        return new
        {
            ok = true,
            boqItem = MapBoqSummary(boq),
            quota = new { id = quota.Id, code = quota.Code, name = quota.Name, comprehensiveUnitCost = quota.ComprehensiveUnitCost, totalCost = quota.TotalCost },
            unitTotalCost = unit.TotalCost,
            projectTotalCost = _vm.CurrentProject.TotalCost
        };
    }

    private object HandleConvertQuota(string body)
    {
        var req = Deserialize<ConvertQuotaRequest>(body);
        var unit = _vm.FindUnitProject(req.UnitProjectId)
                   ?? throw new BridgeApiException(404, "未找到指定的单位工程");
        var boq = _vm.FindBoqItem(unit, req.BoqId, req.BoqCode)
                  ?? throw new BridgeApiException(404, "未找到目标清单项");

        QuotaItem? quota = null;
        if (!string.IsNullOrWhiteSpace(req.QuotaId) && Guid.TryParse(req.QuotaId.Trim(), out var qid))
            quota = boq.QuotaItems.FirstOrDefault(q => q.Id == qid);
        else if (!string.IsNullOrWhiteSpace(req.QuotaCode))
            quota = boq.QuotaItems.FirstOrDefault(q => string.Equals(q.Code, req.QuotaCode.Trim(), StringComparison.OrdinalIgnoreCase));
        else
            quota = boq.QuotaItems.FirstOrDefault();

        if (quota is null)
            throw new BridgeApiException(404, "目标清单下未找到对应的定额子目");

        _vm.RecordUndoPoint();

        var l = req.LaborFactor ?? 1m;
        var m = req.MaterialFactor ?? 1m;
        var mc = req.MachineFactor ?? 1m;
        if (l != 1m || m != 1m || mc != 1m || !string.IsNullOrWhiteSpace(req.Note))
        {
            QuotaConverter.ApplyCoefficientConversion(quota, l, m, mc, req.Note);
        }

        if (!string.IsNullOrWhiteSpace(req.ReplaceOldResourceCode) && !string.IsNullOrWhiteSpace(req.NewName))
        {
            var replaced = QuotaConverter.ReplaceMaterial(
                quota,
                req.ReplaceOldResourceCode.Trim(),
                string.IsNullOrWhiteSpace(req.NewCode) ? req.ReplaceOldResourceCode.Trim() : req.NewCode.Trim(),
                req.NewName.Trim(),
                req.NewSpec?.Trim() ?? string.Empty,
                req.NewMarketPrice ?? 0m,
                req.NewConsumption);
            if (!replaced)
                throw new BridgeApiException(404, $"定额内未找到编码为 '{req.ReplaceOldResourceCode}' 的工料机");
        }

        _vm.RefreshFromBridge($"MCP 已完成定额换算 [{quota.Code}]", boq.Id, quota.Id);

        return new
        {
            ok = true,
            boqItem = MapBoqSummary(boq),
            conversionNote = quota.ConversionNote,
            comprehensiveUnitCost = quota.ComprehensiveUnitCost,
            unitTotalCost = unit.TotalCost
        };
    }

    private object HandleRemoveQuota(string body)
    {
        var req = Deserialize<RemoveQuotaRequest>(body);
        var unit = _vm.FindUnitProject(req.UnitProjectId)
                   ?? throw new BridgeApiException(404, "未找到指定的单位工程");
        var boq = _vm.FindBoqItem(unit, req.BoqId, req.BoqCode)
                  ?? throw new BridgeApiException(404, "未找到目标清单项");

        _vm.RecordUndoPoint();
        var removed = 0;

        if (req.ClearAll == true)
        {
            removed = boq.QuotaItems.Count;
            boq.QuotaItems.Clear();
        }
        else if (!string.IsNullOrWhiteSpace(req.QuotaId) && Guid.TryParse(req.QuotaId.Trim(), out var qid))
        {
            var target = boq.QuotaItems.FirstOrDefault(q => q.Id == qid);
            if (target is not null && boq.QuotaItems.Remove(target))
                removed = 1;
        }
        else if (!string.IsNullOrWhiteSpace(req.QuotaCode))
        {
            removed = boq.QuotaItems.RemoveAll(q => string.Equals(q.Code, req.QuotaCode.Trim(), StringComparison.OrdinalIgnoreCase));
        }

        _vm.RefreshFromBridge($"MCP 已从 [{boq.Code}] 移除 {removed} 条定额", boq.Id);

        return new
        {
            ok = true,
            removedCount = removed,
            boqItem = MapBoqSummary(boq),
            unitTotalCost = unit.TotalCost
        };
    }

    private object HandleUpdateResourcePrice(string body)
    {
        var req = Deserialize<UpdateResourcePriceRequest>(body);
        if (string.IsNullOrWhiteSpace(req.ResourceCode))
            throw new BridgeApiException(400, "必须提供 resourceCode");

        var unit = _vm.FindUnitProject(req.UnitProjectId)
                   ?? throw new BridgeApiException(404, "未找到指定的单位工程");

        _vm.RecordUndoPoint();
        var count = PricingEngine.ApplyResourceMarketPrice(unit, req.ResourceCode.Trim(), req.NewMarketPrice);
        _vm.RefreshFromBridge($"MCP 已调差 [{req.ResourceCode}] 至 {req.NewMarketPrice:N2} 元（影响 {count} 处）");

        return new
        {
            ok = true,
            resourceCode = req.ResourceCode,
            newMarketPrice = req.NewMarketPrice,
            affectedQuotaLines = count,
            unitTotalCost = unit.TotalCost,
            projectTotalCost = _vm.CurrentProject.TotalCost
        };
    }

    private object HandleSaveProject(string body)
    {
        var req = string.IsNullOrWhiteSpace(body) ? new SaveProjectRequest() : Deserialize<SaveProjectRequest>(body);
        var savedPath = _vm.SaveProjectDirect(req.FilePath);
        return new { ok = true, filePath = savedPath };
    }

    private object HandleExportExcel(string body)
    {
        var req = Deserialize<ExportExcelRequest>(body);
        if (string.IsNullOrWhiteSpace(req.OutputPath))
            throw new BridgeApiException(400, "必须提供 outputPath");

        var unit = _vm.FindUnitProject(req.UnitProjectId)
                   ?? throw new BridgeApiException(404, "未找到指定的单位工程");
        var outPath = _vm.ExportExcelDirect(unit, req.OutputPath.Trim());
        return new { ok = true, outputPath = outPath };
    }

    private object HandleExportXml(string body)
    {
        var req = Deserialize<ExportXmlRequest>(body);
        if (string.IsNullOrWhiteSpace(req.OutputPath))
            throw new BridgeApiException(400, "必须提供 outputPath");

        var outPath = _vm.ExportXmlDirect(req.OutputPath.Trim());
        return new { ok = true, outputPath = outPath, totalCost = _vm.CurrentProject.TotalCost };
    }

    private object HandleImportXml(string body)
    {
        var req = Deserialize<ImportXmlRequest>(body);
        if (string.IsNullOrWhiteSpace(req.FilePath))
            throw new BridgeApiException(400, "必须提供 filePath");

        var loaded = _vm.ImportXmlDirect(req.FilePath.Trim());
        return new
        {
            ok = true,
            projectName = loaded.Name,
            standardVersion = loaded.StandardVersion == PricingStandardVersion.Gb2024 ? "24清单" : "13清单",
            unitCount = loaded.SingleProjects.Sum(s => s.UnitProjects.Count),
            totalCost = loaded.TotalCost
        };
    }

    private object HandleImportExcelPricing(string body)
    {
        var req = Deserialize<ImportExcelPricingRequest>(body);
        if (string.IsNullOrWhiteSpace(req.FilePath))
            throw new BridgeApiException(400, "必须提供 filePath（结构化计价 .xlsx 路径）");

        var imported = ExcelPricingImporter.ImportWorkbook(req.FilePath.Trim());
        _vm.LoadImportedProject(
            imported.Project,
            req.FilePath.Trim(),
            $"已通过 MCP 导入结构化计价表，共 {imported.ImportedBoqCount} 条清单、{imported.ImportedQuotaCount} 条定额");

        string? savedCostPath = null;
        if (!string.IsNullOrWhiteSpace(req.SaveCostPath))
        {
            savedCostPath = _vm.SaveProjectDirect(req.SaveCostPath.Trim());
        }

        var allUnits = imported.Project.SingleProjects.SelectMany(s => s.UnitProjects).ToList();
        return new
        {
            ok = true,
            projectName = imported.Project.Name,
            pricingSheetName = imported.PricingSheetName,
            singleProjectCount = imported.Project.SingleProjects.Count,
            unitProjectCount = allUnits.Count,
            boqCount = allUnits.Sum(u => u.BoqItems.Count(b => !b.IsSectionHeader)),
            quotaCount = allUnits.Sum(u => u.BoqItems.Where(b => !b.IsSectionHeader).Sum(b => b.QuotaItems.Count)),
            totalCost = imported.Project.TotalCost,
            savedCostPath
        };
    }

    private object HandleRefreshCatalog()
    {
        _vm.ReloadQuotaCatalog();
        return new { ok = true, catalogCount = _vm.CatalogEntries.Count };
    }

    private static object MapBoqSummary(BoqItem b) => new
    {
        id = b.Id,
        sortOrder = b.SortOrder,
        isSectionHeader = b.IsSectionHeader,
        code = b.Code,
        name = b.Name,
        featureDescription = b.FeatureDescription,
        unit = b.Unit,
        quantity = b.Quantity,
        quotaCount = b.QuotaItems.Count,
        comprehensiveUnitPrice = b.ComprehensiveUnitPrice,
        totalPrice = b.TotalPrice,
        quotas = b.QuotaItems.Select(q => new
        {
            id = q.Id,
            code = q.Code,
            name = q.Name,
            unit = q.Unit,
            quantity = q.Quantity,
            comprehensiveUnitCost = q.ComprehensiveUnitCost,
            totalCost = q.TotalCost
        })
    };

    private static T Deserialize<T>(string json) where T : new()
    {
        if (string.IsNullOrWhiteSpace(json))
            return new T();
        return JsonSerializer.Deserialize<T>(json, JsonOptions)
               ?? throw new BridgeApiException(400, "请求 JSON 格式无效");
    }

    private static async Task WriteJsonResponseAsync(HttpListenerResponse response, int statusCode, object payload)
    {
        var json = JsonSerializer.Serialize(payload, JsonOptions);
        var bytes = Encoding.UTF8.GetBytes(json);
        response.StatusCode = statusCode;
        response.ContentType = "application/json; charset=utf-8";
        response.ContentLength64 = bytes.Length;
        await response.OutputStream.WriteAsync(bytes).ConfigureAwait(false);
        response.OutputStream.Close();
    }

    public void Dispose() => Stop();

    private sealed class BridgeApiException(int statusCode, string message) : Exception(message)
    {
        public int StatusCode { get; } = statusCode;
    }

    private sealed class AddBoqRequest
    {
        public string? UnitProjectId { get; set; }
        public string? StandardCode { get; set; }
        public string? StandardVersion { get; set; }
        public string? Code { get; set; }
        public string? Name { get; set; }
        public string? Unit { get; set; }
        public decimal? Quantity { get; set; }
        public string? FeatureDescription { get; set; }
        public bool? IsSectionHeader { get; set; }
    }

    private sealed class ApplyQuotaRequest
    {
        public string? UnitProjectId { get; set; }
        public string? BoqId { get; set; }
        public string? BoqCode { get; set; }
        public string QuotaCode { get; set; } = string.Empty;
        public decimal? Quantity { get; set; }
        public decimal? ManagementRate { get; set; }
        public decimal? ProfitRate { get; set; }
        public bool? ReplaceExisting { get; set; }
    }

    private sealed class BatchApplyQuotasRequest
    {
        public string? UnitProjectId { get; set; }
        public List<ApplyQuotaRequest> Assignments { get; set; } = new();
    }

    private sealed class AddSupplementaryQuotaRequest
    {
        public string? UnitProjectId { get; set; }
        public string? BoqId { get; set; }
        public string? BoqCode { get; set; }
        public string Code { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public string? Specialty { get; set; }
        public string? Unit { get; set; }
        public decimal? Quantity { get; set; }
        public decimal LaborPrice { get; set; }
        public decimal MaterialPrice { get; set; }
        public decimal MachinePrice { get; set; }
        public decimal? ManagementRate { get; set; }
        public decimal? ProfitRate { get; set; }
        public bool? SaveToCatalog { get; set; }
    }

    private sealed class ConvertQuotaRequest
    {
        public string? UnitProjectId { get; set; }
        public string? BoqId { get; set; }
        public string? BoqCode { get; set; }
        public string? QuotaId { get; set; }
        public string? QuotaCode { get; set; }
        public decimal? LaborFactor { get; set; }
        public decimal? MaterialFactor { get; set; }
        public decimal? MachineFactor { get; set; }
        public string? Note { get; set; }
        public string? ReplaceOldResourceCode { get; set; }
        public string? NewCode { get; set; }
        public string? NewName { get; set; }
        public string? NewSpec { get; set; }
        public decimal? NewMarketPrice { get; set; }
        public decimal? NewConsumption { get; set; }
    }

    private sealed class RemoveQuotaRequest
    {
        public string? UnitProjectId { get; set; }
        public string? BoqId { get; set; }
        public string? BoqCode { get; set; }
        public string? QuotaId { get; set; }
        public string? QuotaCode { get; set; }
        public bool? ClearAll { get; set; }
    }

    private sealed class UpdateResourcePriceRequest
    {
        public string? UnitProjectId { get; set; }
        public string ResourceCode { get; set; } = string.Empty;
        public decimal NewMarketPrice { get; set; }
    }

    private sealed class SaveProjectRequest
    {
        public string? FilePath { get; set; }
    }

    private sealed class ExportExcelRequest
    {
        public string? UnitProjectId { get; set; }
        public string OutputPath { get; set; } = string.Empty;
    }

    private sealed class ExportXmlRequest
    {
        public string OutputPath { get; set; } = string.Empty;
    }

    private sealed class ImportXmlRequest
    {
        public string FilePath { get; set; } = string.Empty;
    }

    private sealed class ImportExcelPricingRequest
    {
        public string FilePath { get; set; } = string.Empty;
        public string? SaveCostPath { get; set; }
    }
}

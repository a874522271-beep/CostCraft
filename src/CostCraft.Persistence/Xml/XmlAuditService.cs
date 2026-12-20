using System.Text.RegularExpressions;
using CostCraft.Domain.Enums;
using CostCraft.Domain.Math;
using CostCraft.Domain.Models;
using CostCraft.Persistence.Sqlite;

namespace CostCraft.Persistence.Xml;

public sealed record XmlAuditFinding(
    string Severity,
    string Category,
    string Location,
    string BoqCode,
    string Message,
    Guid? UnitProjectId = null,
    Guid? BoqItemId = null);

public sealed record XmlBoqDiffItem(
    string Code,
    string Name,
    string DiffType,
    decimal BaselineQuantity,
    decimal TargetQuantity,
    decimal BaselineUnitPrice,
    decimal TargetUnitPrice,
    decimal TotalPriceDiff);

public sealed record XmlDiffReport(
    string BaselineFile,
    string TargetFile,
    decimal BaselineTotalCost,
    decimal TargetTotalCost,
    decimal TotalCostDiff,
    decimal DiffPercent,
    int MissingInTargetCount,
    int ExtraInTargetCount,
    int QuantityChangedCount,
    int PriceOutlierCount,
    List<XmlBoqDiffItem> KeyDiffs);

public sealed class XmlAuditReport
{
    public string FilePath { get; init; } = string.Empty;
    public string RootTag { get; init; } = string.Empty;
    public string DetectedEncoding { get; init; } = string.Empty;
    public string DetectedStandard { get; init; } = string.Empty;
    public string ProjectName { get; init; } = string.Empty;
    public int SingleProjectCount { get; init; }
    public int UnitProjectCount { get; init; }
    public int TotalBoqCount { get; init; }
    public decimal TotalCost { get; init; }
    public decimal UnitAreaCost { get; init; }
    public List<string> TopXmlTags { get; init; } = new();
    public int ErrorCount { get; set; }
    public int WarningCount { get; set; }
    public List<XmlAuditFinding> Findings { get; init; } = new();
    public XmlDiffReport? DiffSummary { get; set; }
}

/// <summary>
/// Automated construction cost audit and diff engine for GB/T 50500 / GCCP XML files.
/// </summary>
public static partial class XmlAuditService
{
    public static XmlAuditReport AuditXmlFile(string xmlPath, SqliteBoqCatalogRepository? boqCatalog = null)
    {
        var snapshot = XmlExchangeService.ImportXmlWithRawSnapshot(xmlPath);
        var project = snapshot.Project;
        var catalog = boqCatalog ?? new SqliteBoqCatalogRepository();
        var stdVerStr = project.StandardVersion == PricingStandardVersion.Gb2024 ? "24清单" : "13清单";

        HashSet<string>? known9DigitCodes = null;
        if (catalog.IsAvailable)
        {
            known9DigitCodes = catalog.Search(stdVerStr, "全部", "全部", null, limit: 5000)
                .Select(x => x.Code)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
        }

        var findings = new List<XmlAuditFinding>();
        var totalBoqCount = 0;

        // 1. Raw XML arithmetic check (工程量 * 综合单价 vs 声明合价)
        foreach (var raw in snapshot.RawBoqDeclarations)
        {
            if (raw.DeclaredUnitPrice.HasValue && raw.DeclaredTotalPrice.HasValue)
            {
                var expected = CostMath.RoundMoney(raw.Quantity * raw.DeclaredUnitPrice.Value);
                var diff = Math.Abs(expected - raw.DeclaredTotalPrice.Value);
                if (diff > 0.05m)
                {
                    findings.Add(new XmlAuditFinding(
                        "Error",
                        "算术勾稽异常",
                        raw.UnitProjectName,
                        raw.Code,
                        $"清单[{raw.Name}] 工程量({raw.Quantity}) × 综合单价({raw.DeclaredUnitPrice:N2}) = {expected:N2}，与XML声明合价({raw.DeclaredTotalPrice:N2}) 相差 {diff:N2} 元"));
                }
            }
        }

        foreach (var single in project.SingleProjects)
        {
            foreach (var unit in single.UnitProjects)
            {
                var boqs = unit.BoqItems.Where(b => !b.IsSectionHeader).ToList();
                totalBoqCount += boqs.Count;

                // 2. Duplicate 12-digit codes inside same UnitProject
                var seenCodes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var boq in boqs)
                {
                    var code = boq.Code.Trim();
                    if (!string.IsNullOrEmpty(code) && !seenCodes.Add(code))
                    {
                        findings.Add(new XmlAuditFinding(
                            "Error",
                            "清单编码重复",
                            unit.Name,
                            code,
                            $"单位工程[{unit.Name}] 内存在重复清单编码 {code}（{boq.Name}）"));
                    }

                    // 3. Code format & standard 13/24 catalog check
                    var isSupp = code.StartsWith("B", StringComparison.OrdinalIgnoreCase);
                    if (!isSupp && !TwelveDigitCodeRegex().IsMatch(code))
                    {
                        findings.Add(new XmlAuditFinding(
                            "Warning",
                            "编码格式不规范",
                            unit.Name,
                            code,
                            $"清单[{boq.Name}] 编码 '{code}' 不是标准12位数字编码（补充清单建议以 B/BC 开头）"));
                    }
                    else if (!isSupp && known9DigitCodes is not null && code.Length >= 9)
                    {
                        var prefix9 = code[..9];
                        if (!known9DigitCodes.Contains(prefix9))
                        {
                            findings.Add(new XmlAuditFinding(
                                "Info",
                                "标准库未匹配编码",
                                unit.Name,
                                code,
                                $"清单[{boq.Name}] 9位前缀 {prefix9} 未在 {stdVerStr} 标准库中检索到，请核实是否为地方补充编码"));
                        }
                    }

                    // 4. Zero quantity / zero unit price / missing quotas
                    if (boq.Quantity <= 0m)
                    {
                        findings.Add(new XmlAuditFinding(
                            "Warning",
                            "零工程量",
                            unit.Name,
                            code,
                            $"清单[{boq.Name}] 工程量为 {boq.Quantity}，请核实是否漏填"));
                    }

                    if (boq.QuotaItems.Count == 0)
                    {
                        findings.Add(new XmlAuditFinding(
                            "Warning",
                            "未套定额子目",
                            unit.Name,
                            code,
                            $"清单[{boq.Name}] 尚未关联定额子目，综合单价为 0"));
                    }
                    else if (boq.ComprehensiveUnitPrice <= 0m)
                    {
                        findings.Add(new XmlAuditFinding(
                            "Error",
                            "零综合单价",
                            unit.Name,
                            code,
                            $"清单[{boq.Name}] 虽已关联定额但计算综合单价为 {boq.ComprehensiveUnitPrice:N2} 元"));
                    }

                    // 5. Missing feature description
                    if (string.IsNullOrWhiteSpace(boq.FeatureDescription))
                    {
                        findings.Add(new XmlAuditFinding(
                            "Warning",
                            "项目特征缺失",
                            unit.Name,
                            code,
                            $"清单[{boq.Name}] 缺少项目特征描述，易引起结算争议"));
                    }
                }

                // 6. Same 9-digit prefix price consistency check (potential unbalanced bidding)
                var byPrefix = boqs
                    .Where(b => b.Code.Length >= 9 && b.ComprehensiveUnitPrice > 0m)
                    .GroupBy(b => b.Code[..9] + "|" + b.Name);
                foreach (var grp in byPrefix)
                {
                    if (grp.Count() < 2) continue;
                    var minP = grp.Min(x => x.ComprehensiveUnitPrice);
                    var maxP = grp.Max(x => x.ComprehensiveUnitPrice);
                    if (minP > 0m && (maxP - minP) / minP > 0.30m)
                    {
                        var first = grp.First();
                        findings.Add(new XmlAuditFinding(
                            "Warning",
                            "同项综合单价偏差过大",
                            unit.Name,
                            first.Code[..9],
                            $"相同清单[{first.Name}] 综合单价最低 {minP:N2} 元、最高 {maxP:N2} 元（偏差超 30%），请核查不平衡报价风险"));
                    }
                }

                // 7. Resource market price consistency check
                var resPrices = new Dictionary<string, HashSet<decimal>>(StringComparer.OrdinalIgnoreCase);
                foreach (var boq in boqs)
                {
                    foreach (var q in boq.QuotaItems)
                    {
                        foreach (var r in q.Resources)
                        {
                            if (string.IsNullOrWhiteSpace(r.ResourceCode)) continue;
                            if (!resPrices.TryGetValue(r.ResourceCode, out var set))
                            {
                                set = new HashSet<decimal>();
                                resPrices[r.ResourceCode] = set;
                            }
                            set.Add(r.MarketPrice);
                        }
                    }
                }
                foreach (var (rCode, priceSet) in resPrices)
                {
                    if (priceSet.Count > 1)
                    {
                        findings.Add(new XmlAuditFinding(
                            "Warning",
                            "同材料市场价不一致",
                            unit.Name,
                            rCode,
                            $"工料机[{rCode}] 在单位工程[{unit.Name}] 中存在 {priceSet.Count} 个不同市场单价（{string.Join(" / ", priceSet.Select(p => p.ToString("N2")))}）"));
                    }
                }

                // 8. Non-competitive measure & VAT check
                var hasSafetyMeasure = unit.MeasureItems.Any(m =>
                    m.IsNonCompetitive || m.Name.Contains("安全文明", StringComparison.Ordinal));
                if (!hasSafetyMeasure && boqs.Count > 0)
                {
                    findings.Add(new XmlAuditFinding(
                        "Warning",
                        "缺失不可竞争费",
                        unit.Name,
                        "CS-AQWM",
                        $"单位工程[{unit.Name}] 措施项目中未检出安全文明施工费（不可竞争费）"));
                }

                if (project.TaxMode == TaxMode.General && project.VatRate != 9m)
                {
                    findings.Add(new XmlAuditFinding(
                        "Warning",
                        "税率核查提示",
                        unit.Name,
                        "F6",
                        $"一般计税模式下当前增值税率为 {project.VatRate:0.##}%（现行建筑业一般计税标准为 9%）"));
                }
            }
        }

        // Compare declared project total vs recalculated total if declared
        if (snapshot.DeclaredProjectTotal.HasValue)
        {
            var diff = Math.Abs(snapshot.DeclaredProjectTotal.Value - project.TotalCost);
            if (diff > 1.00m)
            {
                findings.Add(new XmlAuditFinding(
                    "Warning",
                    "项目总造价复核差异",
                    project.Name,
                    "F7",
                    $"XML 声明总造价({snapshot.DeclaredProjectTotal.Value:N2}) 与 CostCraft 引擎复算总造价({project.TotalCost:N2}) 相差 {diff:N2} 元（可能因取费模板或修约差异所致）"));
            }
        }

        return new XmlAuditReport
        {
            FilePath = xmlPath,
            RootTag = snapshot.RootTag,
            DetectedEncoding = snapshot.DetectedEncoding,
            DetectedStandard = stdVerStr,
            ProjectName = project.Name,
            SingleProjectCount = project.SingleProjects.Count,
            UnitProjectCount = project.SingleProjects.Sum(s => s.UnitProjects.Count),
            TotalBoqCount = totalBoqCount,
            TotalCost = project.TotalCost,
            UnitAreaCost = project.UnitAreaCost,
            TopXmlTags = snapshot.TopXmlTags,
            ErrorCount = findings.Count(f => f.Severity == "Error"),
            WarningCount = findings.Count(f => f.Severity == "Warning"),
            Findings = findings
        };
    }

    public static XmlDiffReport CompareXmlFiles(string baselineXmlPath, string targetXmlPath)
    {
        var baseSnap = XmlExchangeService.ImportXmlWithRawSnapshot(baselineXmlPath);
        var targetSnap = XmlExchangeService.ImportXmlWithRawSnapshot(targetXmlPath);

        var baseItems = baseSnap.Project.SingleProjects
            .SelectMany(s => s.UnitProjects)
            .SelectMany(u => u.BoqItems)
            .Where(b => !b.IsSectionHeader)
            .GroupBy(b => b.Code, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        var targetItems = targetSnap.Project.SingleProjects
            .SelectMany(s => s.UnitProjects)
            .SelectMany(u => u.BoqItems)
            .Where(b => !b.IsSectionHeader)
            .GroupBy(b => b.Code, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        int missingCount = 0, extraCount = 0, qtyChangedCount = 0, priceOutlierCount = 0;
        var keyDiffs = new List<XmlBoqDiffItem>();

        foreach (var (code, bItem) in baseItems)
        {
            if (!targetItems.TryGetValue(code, out var tItem))
            {
                missingCount++;
                keyDiffs.Add(new XmlBoqDiffItem(code, bItem.Name, "漏项（对比文件缺失）", bItem.Quantity, 0m, bItem.ComprehensiveUnitPrice, 0m, -bItem.TotalPrice));
                continue;
            }

            var qtyDiff = bItem.Quantity != tItem.Quantity;
            var priceDeviation = bItem.ComprehensiveUnitPrice > 0m
                ? Math.Abs(tItem.ComprehensiveUnitPrice - bItem.ComprehensiveUnitPrice) / bItem.ComprehensiveUnitPrice
                : 0m;
            var isPriceOutlier = priceDeviation > 0.15m;

            if (qtyDiff) qtyChangedCount++;
            if (isPriceOutlier) priceOutlierCount++;

            if (qtyDiff || isPriceOutlier)
            {
                var typeLabel = (qtyDiff && isPriceOutlier) ? "量差+单价偏差>15%" : (qtyDiff ? "工程量偏差" : "单价偏差>15%");
                keyDiffs.Add(new XmlBoqDiffItem(
                    code,
                    bItem.Name,
                    typeLabel,
                    bItem.Quantity,
                    tItem.Quantity,
                    bItem.ComprehensiveUnitPrice,
                    tItem.ComprehensiveUnitPrice,
                    CostMath.RoundMoney(tItem.TotalPrice - bItem.TotalPrice)));
            }
        }

        foreach (var (code, tItem) in targetItems)
        {
            if (!baseItems.ContainsKey(code))
            {
                extraCount++;
                keyDiffs.Add(new XmlBoqDiffItem(code, tItem.Name, "多出项（基准文件无）", 0m, tItem.Quantity, 0m, tItem.ComprehensiveUnitPrice, tItem.TotalPrice));
            }
        }

        var baseTotal = baseSnap.Project.TotalCost;
        var targetTotal = targetSnap.Project.TotalCost;
        var totalDiff = CostMath.RoundMoney(targetTotal - baseTotal);
        var diffPct = baseTotal > 0m ? CostMath.RoundMoney(totalDiff / baseTotal * 100m) : 0m;

        return new XmlDiffReport(
            baselineXmlPath,
            targetXmlPath,
            baseTotal,
            targetTotal,
            totalDiff,
            diffPct,
            missingCount,
            extraCount,
            qtyChangedCount,
            priceOutlierCount,
            keyDiffs.OrderByDescending(d => Math.Abs(d.TotalPriceDiff)).Take(50).ToList());
    }

    [GeneratedRegex(@"^\d{12}$")]
    private static partial Regex TwelveDigitCodeRegex();
}

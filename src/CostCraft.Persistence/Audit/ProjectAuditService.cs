using System.Text.Json;
using System.Text.RegularExpressions;
using CostCraft.Domain.Enums;
using CostCraft.Domain.Math;
using CostCraft.Domain.Models;
using CostCraft.Engine.Calculation;
using CostCraft.Persistence.Sqlite;
using CostCraft.Persistence.Xml;

namespace CostCraft.Persistence.Audit;

public sealed class UnitAuditComparisonRow
{
    public Guid? UnitProjectId { get; init; }
    public string UnitName { get; init; } = string.Empty;
    public string Specialty { get; init; } = string.Empty;
    public decimal SubmittedBoqTotal { get; init; }
    public decimal AuditedBoqTotal { get; init; }
    public decimal SubmittedMeasureTotal { get; init; }
    public decimal AuditedMeasureTotal { get; init; }
    public decimal SubmittedTaxTotal { get; init; }
    public decimal AuditedTaxTotal { get; init; }
    public decimal SubmittedTotal { get; init; }
    public decimal AuditedTotal { get; init; }
    public decimal IncreaseAmount { get; init; }
    public decimal DecreaseAmount { get; init; }
    public decimal NetDelta { get; init; }
    public decimal DeltaRatePercent { get; init; }
}

public sealed class BoqAuditComparisonRow
{
    public string UnitName { get; init; } = string.Empty;
    public Guid? UnitProjectId { get; init; }
    public Guid? BoqItemId { get; init; }
    public string Code { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string Unit { get; init; } = string.Empty;
    public string Status { get; init; } = "正常";
    public decimal SubmittedQty { get; init; }
    public decimal AuditedQty { get; init; }
    public decimal QtyDelta { get; init; }
    public decimal SubmittedUnitPrice { get; init; }
    public decimal AuditedUnitPrice { get; init; }
    public decimal UnitPriceDelta { get; init; }
    public decimal SubmittedTotal { get; init; }
    public decimal AuditedTotal { get; init; }
    public decimal IncreaseAmount { get; init; }
    public decimal DecreaseAmount { get; init; }
    public decimal NetDelta { get; init; }
    public decimal DeltaRatePercent { get; init; }
    public string AuditReason { get; set; } = string.Empty;
}

public sealed class ProjectComparisonReport
{
    public string BaselineLabel { get; init; } = string.Empty;
    public string CurrentLabel { get; init; } = string.Empty;
    public DateTime ComparedAt { get; init; } = DateTime.Now;
    public decimal SubmittedGrandTotal { get; init; }
    public decimal AuditedGrandTotal { get; init; }
    public decimal TotalIncrease { get; init; }
    public decimal TotalDecrease { get; init; }
    public decimal NetDelta { get; init; }
    public decimal NetDeltaRatePercent { get; init; }
    public List<UnitAuditComparisonRow> UnitRows { get; init; } = new();
    public List<BoqAuditComparisonRow> BoqRows { get; init; } = new();
}

public sealed record SectionIndicatorRow(
    string UnitName,
    string SectionName,
    int BoqCount,
    decimal TotalPrice,
    decimal SharePercent,
    decimal UnitAreaCost);

public sealed record CostStructureRow(
    string ItemName,
    decimal Amount,
    decimal SharePercent);

public sealed class ProjectCostIndicators
{
    public decimal TotalCost { get; init; }
    public decimal BuildingArea { get; init; }
    public decimal UnitAreaCost { get; init; }
    public decimal BoqSharePercent { get; init; }
    public decimal MeasureSharePercent { get; init; }
    public decimal OtherSharePercent { get; init; }
    public decimal TaxSharePercent { get; init; }
    public List<SectionIndicatorRow> SectionIndicators { get; init; } = new();
    public List<CostStructureRow> CostStructureRows { get; init; } = new();
}

/// <summary>
/// GCCP 7.0 style Cost Audit &amp; Clear-Bid Engine:
/// 1. Live in-memory quality &amp; compliance audit (with click-to-locate IDs).
/// 2. Submitted vs Audited (送审 vs 审定 / 审增 / 审减) comparison report.
/// 3. Cost structure &amp; unit-area indicator analysis.
/// </summary>
public static partial class ProjectAuditService
{
    public static XmlAuditReport AuditProject(CostProject project, SqliteBoqCatalogRepository? boqCatalog = null)
    {
        ArgumentNullException.ThrowIfNull(project);

        var catalog = boqCatalog ?? new SqliteBoqCatalogRepository();
        var stdVerStr = project.StandardVersion == PricingStandardVersion.Gb2024 ? "24清单" : "13清单";

        HashSet<string>? known9DigitCodes = null;
        if (catalog.IsAvailable)
        {
            known9DigitCodes = catalog.Search(stdVerStr, "全部", "全部", null, limit: 5000)
                .Select(x => x.Code)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
        }

        // Snapshot existing totals before recalculation to catch stale/inconsistent arithmetic
        var preCalcTotal = project.TotalCost;
        var cloneForRecalc = DeepCloneProject(project);
        PricingEngine.RecalculateProject(cloneForRecalc);

        var findings = new List<XmlAuditFinding>();
        if (Math.Abs(preCalcTotal - cloneForRecalc.TotalCost) > 0.05m)
        {
            findings.Add(new XmlAuditFinding(
                "Warning",
                "汇总勾稽偏差",
                project.Name,
                "F7",
                $"工程当前显示总造价({preCalcTotal:N2}) 与实时重算结果({cloneForRecalc.TotalCost:N2}) 存在 {Math.Abs(preCalcTotal - cloneForRecalc.TotalCost):N2} 元偏差，建议执行重算(F9)"));
        }

        var totalBoqCount = 0;
        var globalResPrices = new Dictionary<string, (string Name, HashSet<decimal> Prices)>(StringComparer.OrdinalIgnoreCase);

        foreach (var single in project.SingleProjects)
        {
            foreach (var unit in single.UnitProjects)
            {
                var boqs = unit.BoqItems.Where(b => !b.IsSectionHeader).ToList();
                totalBoqCount += boqs.Count;

                // 1. Check duplicate 12-digit codes inside unit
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
                            $"单位工程[{unit.Name}] 存在重复清单编码 {code}（{boq.Name}）",
                            unit.Id,
                            boq.Id));
                    }

                    // 2. Standard 12-digit & 13/24 catalog code check
                    var isSupp = code.StartsWith("B", StringComparison.OrdinalIgnoreCase) ||
                                 code.StartsWith("补充", StringComparison.OrdinalIgnoreCase);
                    if (!isSupp && !TwelveDigitCodeRegex().IsMatch(code))
                    {
                        findings.Add(new XmlAuditFinding(
                            "Warning",
                            "编码格式不规范",
                            unit.Name,
                            code,
                            $"清单[{boq.Name}] 编码 '{code}' 非12位国标清单码（补充清单建议 B/BC 开头）",
                            unit.Id,
                            boq.Id));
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
                                $"清单[{boq.Name}] 9位前缀 {prefix9} 未在 {stdVerStr} 标准库中匹配到，请核对是否补充清单",
                                unit.Id,
                                boq.Id));
                        }
                    }

                    // 3. Zero quantity / missing quota / zero unit price
                    if (boq.Quantity <= 0m)
                    {
                        findings.Add(new XmlAuditFinding(
                            "Error",
                            "零/负工程量",
                            unit.Name,
                            code,
                            $"清单[{boq.Name}] 工程量为 {boq.Quantity}，请核实是否漏填工程量",
                            unit.Id,
                            boq.Id));
                    }

                    if (boq.QuotaItems.Count == 0)
                    {
                        findings.Add(new XmlAuditFinding(
                            "Warning",
                            "未套定额子目",
                            unit.Name,
                            code,
                            $"清单[{boq.Name}] 尚未套用任何定额子目，综合单价为 0.00 元",
                            unit.Id,
                            boq.Id));
                    }
                    else if (boq.ComprehensiveUnitPrice <= 0m)
                    {
                        findings.Add(new XmlAuditFinding(
                            "Error",
                            "零综合单价",
                            unit.Name,
                            code,
                            $"清单[{boq.Name}] 已挂接定额但综合单价为 {boq.ComprehensiveUnitPrice:N2} 元",
                            unit.Id,
                            boq.Id));
                    }

                    // 4. Missing feature description
                    if (string.IsNullOrWhiteSpace(boq.FeatureDescription))
                    {
                        findings.Add(new XmlAuditFinding(
                            "Warning",
                            "项目特征缺失",
                            unit.Name,
                            code,
                            $"清单[{boq.Name}] 项目特征为空，不符合规范清单描述要求",
                            unit.Id,
                            boq.Id));
                    }

                    // 5. Negative resource consumption or market price
                    foreach (var q in boq.QuotaItems)
                    {
                        foreach (var r in q.Resources)
                        {
                            if (r.Consumption < 0m || r.MarketPrice < 0m)
                            {
                                findings.Add(new XmlAuditFinding(
                                    "Warning",
                                    "工料机负值异常",
                                    unit.Name,
                                    code,
                                    $"清单[{boq.Name}] 定额[{q.Code}] 下资源[{r.Name}] 存在负含量或负单价（含量:{r.Consumption}, 单价:{r.MarketPrice:N2}）",
                                    unit.Id,
                                    boq.Id));
                            }

                            if (!string.IsNullOrWhiteSpace(r.ResourceCode))
                            {
                                if (!globalResPrices.TryGetValue(r.ResourceCode, out var entry))
                                {
                                    entry = (r.Name, new HashSet<decimal>());
                                    globalResPrices[r.ResourceCode] = entry;
                                }
                                entry.Prices.Add(r.MarketPrice);
                            }
                        }
                    }
                }

                // 6. Same 9-digit prefix price spread > 30% (unbalanced bidding risk)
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
                        var maxItem = grp.OrderByDescending(x => x.ComprehensiveUnitPrice).First();
                        findings.Add(new XmlAuditFinding(
                            "Warning",
                            "同项综合单价偏差过大",
                            unit.Name,
                            maxItem.Code,
                            $"同类清单[{maxItem.Name}] 最低单价 {minP:N2}、最高 {maxP:N2}（偏差超 30%），存在不平衡报价风险",
                            unit.Id,
                            maxItem.Id));
                    }
                }

                // 7. Non-competitive safety measure check
                var hasSafetyMeasure = unit.MeasureItems.Any(m =>
                    (m.IsNonCompetitive || m.Name.Contains("安全", StringComparison.Ordinal)) && m.TotalPrice > 0m);
                if (!hasSafetyMeasure && boqs.Count > 0)
                {
                    findings.Add(new XmlAuditFinding(
                        "Warning",
                        "缺失绿色施工安全防护费",
                        unit.Name,
                        "CS-AQWM",
                        $"单位工程[{unit.Name}] 措施项目中未检出有效绿色施工安全防护措施费（不可竞争费）",
                        unit.Id,
                        null));
                }

                // 8. Guangdong 2018 regulatory fee duplication check (规费已包含在管理费中)
                var isGuangdong = project.RegionName.Contains("广东", StringComparison.Ordinal) ||
                                  unit.BoqItems.Any(b => b.QuotaItems.Any(q => q.Code.StartsWith("A", StringComparison.OrdinalIgnoreCase)));
                if (isGuangdong)
                {
                    var dupRegFee = unit.FeeProgramRows.FirstOrDefault(f =>
                        f.Name.Contains("规费", StringComparison.Ordinal) &&
                        !f.Name.Contains("含规费", StringComparison.Ordinal) &&
                        f.Amount > 0m);
                    if (dupRegFee is not null)
                    {
                        findings.Add(new XmlAuditFinding(
                            "Warning",
                            "广东定额规费重复计取",
                            unit.Name,
                            dupRegFee.Code,
                            $"广东2018定额规费已并入企业管理费，费用行[{dupRegFee.Name}] 金额为 {dupRegFee.Amount:N2} 元，请核查是否重复计列",
                            unit.Id,
                            null));
                    }
                }

                // 9. VAT check
                if (project.TaxMode == TaxMode.General && project.VatRate != 9m)
                {
                    findings.Add(new XmlAuditFinding(
                        "Warning",
                        "增值税率异常",
                        unit.Name,
                        "F6",
                        $"一般计税模式下当前税率为 {project.VatRate:0.##}%（现行建筑业标准应为 9%）",
                        unit.Id,
                        null));
                }
            }
        }

        // 10. Global resource price inconsistency across project
        foreach (var (rCode, tuple) in globalResPrices)
        {
            if (tuple.Prices.Count > 1)
            {
                findings.Add(new XmlAuditFinding(
                    "Warning",
                    "同材料市场价不一致",
                    project.Name,
                    rCode,
                    $"工料机[{rCode} {tuple.Name}] 全项目存在 {tuple.Prices.Count} 个不同市场单价（{string.Join(" / ", tuple.Prices.Select(p => p.ToString("N2")))}）"));
            }
        }

        return new XmlAuditReport
        {
            FilePath = "当前实时工程",
            RootTag = "CostCraft-Live",
            DetectedEncoding = "UTF-8",
            DetectedStandard = stdVerStr,
            ProjectName = project.Name,
            SingleProjectCount = project.SingleProjects.Count,
            UnitProjectCount = project.SingleProjects.Sum(s => s.UnitProjects.Count),
            TotalBoqCount = totalBoqCount,
            TotalCost = project.TotalCost,
            UnitAreaCost = project.UnitAreaCost,
            ErrorCount = findings.Count(f => f.Severity == "Error"),
            WarningCount = findings.Count(f => f.Severity == "Warning"),
            Findings = findings
        };
    }

    /// <summary>
    /// Compares Submitted Baseline (送审) against Current Audited Project (审定),
    /// computing 审增 (+), 审减 (-), 量差, 价差, 审增减率(%).
    /// </summary>
    public static ProjectComparisonReport CompareProjects(
        CostProject submittedBaseline,
        CostProject auditedCurrent,
        string baselineLabel = "送审文件")
    {
        ArgumentNullException.ThrowIfNull(submittedBaseline);
        ArgumentNullException.ThrowIfNull(auditedCurrent);

        var subUnits = submittedBaseline.SingleProjects.SelectMany(s => s.UnitProjects).ToList();
        var audUnits = auditedCurrent.SingleProjects.SelectMany(s => s.UnitProjects).ToList();

        var unitRows = new List<UnitAuditComparisonRow>();
        var boqRows = new List<BoqAuditComparisonRow>();
        var matchedSubUnitIds = new HashSet<Guid>();

        foreach (var audUnit in audUnits)
        {
            var subUnit = subUnits.FirstOrDefault(s =>
                              !matchedSubUnitIds.Contains(s.Id) &&
                              (!string.IsNullOrWhiteSpace(audUnit.Code) && string.Equals(s.Code, audUnit.Code, StringComparison.OrdinalIgnoreCase) ||
                               string.Equals(s.Name, audUnit.Name, StringComparison.OrdinalIgnoreCase)))
                          ?? subUnits.FirstOrDefault(s => !matchedSubUnitIds.Contains(s.Id));

            if (subUnit is not null)
                matchedSubUnitIds.Add(subUnit.Id);

            var subTotal = subUnit?.TotalCost ?? 0m;
            var audTotal = audUnit.TotalCost;
            var net = CostMath.RoundMoney(audTotal - subTotal);
            var inc = net > 0m ? net : 0m;
            var dec = net < 0m ? Math.Abs(net) : 0m;
            var rate = subTotal > 0m ? CostMath.RoundMoney(net / subTotal * 100m) : 0m;

            unitRows.Add(new UnitAuditComparisonRow
            {
                UnitProjectId = audUnit.Id,
                UnitName = audUnit.Name,
                Specialty = audUnit.Specialty,
                SubmittedBoqTotal = subUnit?.BoqTotal ?? 0m,
                AuditedBoqTotal = audUnit.BoqTotal,
                SubmittedMeasureTotal = subUnit?.MeasureTotal ?? 0m,
                AuditedMeasureTotal = audUnit.MeasureTotal,
                SubmittedTaxTotal = subUnit?.TaxTotal ?? 0m,
                AuditedTaxTotal = audUnit.TaxTotal,
                SubmittedTotal = subTotal,
                AuditedTotal = audTotal,
                IncreaseAmount = inc,
                DecreaseAmount = dec,
                NetDelta = net,
                DeltaRatePercent = rate
            });

            AppendUnitBoqComparisons(subUnit, audUnit, boqRows);
        }

        // Handle removed unit projects present in baseline only
        foreach (var orphanSub in subUnits.Where(s => !matchedSubUnitIds.Contains(s.Id)))
        {
            unitRows.Add(new UnitAuditComparisonRow
            {
                UnitName = $"{orphanSub.Name} (核减整单位)",
                Specialty = orphanSub.Specialty,
                SubmittedBoqTotal = orphanSub.BoqTotal,
                SubmittedMeasureTotal = orphanSub.MeasureTotal,
                SubmittedTaxTotal = orphanSub.TaxTotal,
                SubmittedTotal = orphanSub.TotalCost,
                AuditedTotal = 0m,
                IncreaseAmount = 0m,
                DecreaseAmount = orphanSub.TotalCost,
                NetDelta = -orphanSub.TotalCost,
                DeltaRatePercent = orphanSub.TotalCost > 0m ? -100m : 0m
            });

            AppendUnitBoqComparisons(orphanSub, null, boqRows);
        }

        var grandSub = submittedBaseline.TotalCost;
        var grandAud = auditedCurrent.TotalCost;
        var grandNet = CostMath.RoundMoney(grandAud - grandSub);
        var totalInc = CostMath.RoundMoney(unitRows.Sum(r => r.IncreaseAmount));
        var totalDec = CostMath.RoundMoney(unitRows.Sum(r => r.DecreaseAmount));
        var grandRate = grandSub > 0m ? CostMath.RoundMoney(grandNet / grandSub * 100m) : 0m;

        return new ProjectComparisonReport
        {
            BaselineLabel = baselineLabel,
            CurrentLabel = auditedCurrent.Name,
            ComparedAt = DateTime.Now,
            SubmittedGrandTotal = grandSub,
            AuditedGrandTotal = grandAud,
            TotalIncrease = totalInc,
            TotalDecrease = totalDec,
            NetDelta = grandNet,
            NetDeltaRatePercent = grandRate,
            UnitRows = unitRows,
            BoqRows = boqRows
        };
    }

    private static void AppendUnitBoqComparisons(
        UnitProject? subUnit,
        UnitProject? audUnit,
        List<BoqAuditComparisonRow> targetRows)
    {
        var subList = subUnit?.BoqItems.Where(b => !b.IsSectionHeader).ToList() ?? new List<BoqItem>();
        var audList = audUnit?.BoqItems.Where(b => !b.IsSectionHeader).ToList() ?? new List<BoqItem>();
        var matchedSubIds = new HashSet<Guid>();
        var unitName = audUnit?.Name ?? subUnit?.Name ?? string.Empty;

        foreach (var aud in audList)
        {
            // Match by Code + Name first, then Code only, then exact Name
            var sub = subList.FirstOrDefault(s =>
                          !matchedSubIds.Contains(s.Id) &&
                          string.Equals(s.Code, aud.Code, StringComparison.OrdinalIgnoreCase) &&
                          string.Equals(s.Name, aud.Name, StringComparison.OrdinalIgnoreCase))
                      ?? subList.FirstOrDefault(s =>
                          !matchedSubIds.Contains(s.Id) &&
                          !string.IsNullOrWhiteSpace(aud.Code) &&
                          string.Equals(s.Code, aud.Code, StringComparison.OrdinalIgnoreCase));

            if (sub is not null)
                matchedSubIds.Add(sub.Id);

            var subQty = sub?.Quantity ?? 0m;
            var audQty = aud.Quantity;
            var subUp = sub?.ComprehensiveUnitPrice ?? 0m;
            var audUp = aud.ComprehensiveUnitPrice;
            var subTot = sub?.TotalPrice ?? 0m;
            var audTot = aud.TotalPrice;
            var net = CostMath.RoundMoney(audTot - subTot);
            var inc = net > 0m ? net : 0m;
            var dec = net < 0m ? Math.Abs(net) : 0m;
            var rate = subTot > 0m ? CostMath.RoundMoney(net / subTot * 100m) : (audTot > 0m ? 100m : 0m);

            var qtyDelta = CostMath.RoundQuantity(audQty - subQty);
            var upDelta = CostMath.RoundMoney(audUp - subUp);
            var status = sub is null ? "新增"
                : net > 0.005m ? "审增"
                : net < -0.005m ? "审减"
                : (Math.Abs(qtyDelta) > 0.0001m || Math.Abs(upDelta) > 0.005m) ? "量价调整"
                : "正常";

            targetRows.Add(new BoqAuditComparisonRow
            {
                UnitName = unitName,
                UnitProjectId = audUnit?.Id,
                BoqItemId = aud.Id,
                Code = aud.Code,
                Name = aud.Name,
                Unit = aud.Unit,
                Status = status,
                SubmittedQty = subQty,
                AuditedQty = audQty,
                QtyDelta = qtyDelta,
                SubmittedUnitPrice = subUp,
                AuditedUnitPrice = audUp,
                UnitPriceDelta = upDelta,
                SubmittedTotal = subTot,
                AuditedTotal = audTot,
                IncreaseAmount = inc,
                DecreaseAmount = dec,
                NetDelta = net,
                DeltaRatePercent = rate
            });
        }

        foreach (var sub in subList.Where(s => !matchedSubIds.Contains(s.Id)))
        {
            targetRows.Add(new BoqAuditComparisonRow
            {
                UnitName = unitName,
                UnitProjectId = audUnit?.Id ?? subUnit?.Id,
                BoqItemId = null,
                Code = sub.Code,
                Name = sub.Name,
                Unit = sub.Unit,
                Status = "核减删除",
                SubmittedQty = sub.Quantity,
                AuditedQty = 0m,
                QtyDelta = -sub.Quantity,
                SubmittedUnitPrice = sub.ComprehensiveUnitPrice,
                AuditedUnitPrice = 0m,
                UnitPriceDelta = -sub.ComprehensiveUnitPrice,
                SubmittedTotal = sub.TotalPrice,
                AuditedTotal = 0m,
                IncreaseAmount = 0m,
                DecreaseAmount = sub.TotalPrice,
                NetDelta = -sub.TotalPrice,
                DeltaRatePercent = sub.TotalPrice > 0m ? -100m : 0m
            });
        }
    }

    public static ProjectCostIndicators ComputeCostIndicators(CostProject project)
    {
        ArgumentNullException.ThrowIfNull(project);

        var totalCost = project.TotalCost;
        var area = project.BuildingArea;
        var unitAreaCost = area > 0m ? CostMath.RoundMoney(totalCost / area) : 0m;

        var allUnits = project.SingleProjects.SelectMany(s => s.UnitProjects).ToList();
        var boqTotal = allUnits.Sum(u => u.BoqTotal);
        var measureTotal = allUnits.Sum(u => u.MeasureTotal);
        var otherTotal = allUnits.Sum(u => u.OtherTotal);
        var taxTotal = allUnits.Sum(u => u.TaxTotal);

        decimal Pct(decimal val) => totalCost > 0m ? CostMath.RoundMoney(val / totalCost * 100m) : 0m;

        var sectionRows = new List<SectionIndicatorRow>();
        decimal laborSum = 0m, materialSum = 0m, machineSum = 0m, mgmtSum = 0m, profitSum = 0m;

        foreach (var unit in allUnits)
        {
            var ordered = unit.BoqItems.OrderBy(b => b.SortOrder).ToList();
            string curSection = "(未分组分部)";
            var secMap = new Dictionary<string, (int Count, decimal Total)>(StringComparer.Ordinal);
            var secOrder = new List<string>();

            foreach (var item in ordered)
            {
                if (item.IsSectionHeader)
                {
                    curSection = string.IsNullOrWhiteSpace(item.Name) ? item.Code : item.Name;
                    if (!secMap.ContainsKey(curSection))
                    {
                        secMap[curSection] = (0, 0m);
                        secOrder.Add(curSection);
                    }
                }
                else
                {
                    if (!secMap.ContainsKey(curSection))
                    {
                        secMap[curSection] = (0, 0m);
                        secOrder.Add(curSection);
                    }
                    var prev = secMap[curSection];
                    secMap[curSection] = (prev.Count + 1, CostMath.RoundMoney(prev.Total + item.TotalPrice));

                    laborSum += CostMath.RoundMoney(item.LaborUnitPrice * item.Quantity);
                    materialSum += CostMath.RoundMoney(item.MaterialUnitPrice * item.Quantity);
                    machineSum += CostMath.RoundMoney(item.MachineUnitPrice * item.Quantity);
                    mgmtSum += CostMath.RoundMoney(item.ManagementUnitPrice * item.Quantity);
                    profitSum += CostMath.RoundMoney(item.ProfitUnitPrice * item.Quantity);
                }
            }

            var unitArea = unit.BuildingArea > 0m ? unit.BuildingArea : area;
            foreach (var secName in secOrder)
            {
                var (cnt, tot) = secMap[secName];
                sectionRows.Add(new SectionIndicatorRow(
                    unit.Name,
                    secName,
                    cnt,
                    tot,
                    Pct(tot),
                    unitArea > 0m ? CostMath.RoundMoney(tot / unitArea) : 0m));
            }
        }

        var structureRows = new List<CostStructureRow>
        {
            new("分部分项人工费", CostMath.RoundMoney(laborSum), Pct(laborSum)),
            new("分部分项材料费", CostMath.RoundMoney(materialSum), Pct(materialSum)),
            new("分部分项机械费", CostMath.RoundMoney(machineSum), Pct(machineSum)),
            new("企业管理费（含规费）", CostMath.RoundMoney(mgmtSum), Pct(mgmtSum)),
            new("利润及风险", CostMath.RoundMoney(profitSum), Pct(profitSum)),
            new("措施项目费", CostMath.RoundMoney(measureTotal), Pct(measureTotal)),
            new("其他项目费", CostMath.RoundMoney(otherTotal), Pct(otherTotal)),
            new("增值税税金", CostMath.RoundMoney(taxTotal), Pct(taxTotal))
        };

        return new ProjectCostIndicators
        {
            TotalCost = totalCost,
            BuildingArea = area,
            UnitAreaCost = unitAreaCost,
            BoqSharePercent = Pct(boqTotal),
            MeasureSharePercent = Pct(measureTotal),
            OtherSharePercent = Pct(otherTotal),
            TaxSharePercent = Pct(taxTotal),
            SectionIndicators = sectionRows,
            CostStructureRows = structureRows
        };
    }

    [GeneratedRegex(@"^\d{12}$")]
    private static partial Regex TwelveDigitCodeRegex();

    public static CostProject DeepCloneProject(CostProject source)
    {
        ArgumentNullException.ThrowIfNull(source);
        var json = JsonSerializer.Serialize(source);
        return JsonSerializer.Deserialize<CostProject>(json) ?? new CostProject();
    }
}

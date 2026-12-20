using System.Globalization;
using ClosedXML.Excel;
using CostCraft.Domain.Enums;
using CostCraft.Domain.Math;
using CostCraft.Domain.Models;
using CostCraft.Engine.Calculation;
using CostCraft.Engine.Presets;

namespace CostCraft.Persistence.Excel;

public sealed record ExcelPricingImportResult(
    CostProject Project,
    int ImportedBoqCount,
    int ImportedQuotaCount,
    string PricingSheetName);

/// <summary>从分部分项组价表、措施项目表和其他项目表导入计价数据。</summary>
public static class ExcelPricingImporter
{
    public static ExcelPricingImportResult ImportWorkbook(string xlsxPath)
    {
        if (!File.Exists(xlsxPath))
            throw new FileNotFoundException("未找到结构化计价 Excel 文件", xlsxPath);

        using var fs = new FileStream(xlsxPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var wb = new XLWorkbook(fs);

        var wsPricing = wb.Worksheets.FirstOrDefault(w =>
                            w.Name.Contains("分部分项", StringComparison.Ordinal) &&
                            w.Name.Contains("组价", StringComparison.Ordinal))
                        ?? wb.Worksheets.FirstOrDefault(w => w.Name.Contains("04_", StringComparison.Ordinal))
                        ?? throw new InvalidOperationException("未在工作簿中找到分部分项组价表（如 04_分部分项清单与18定额组价表）。");

        var projectName = Path.GetFileNameWithoutExtension(xlsxPath);
        var titleCell = wsPricing.Cell(1, 1).GetString();
        if (!string.IsNullOrWhiteSpace(titleCell))
        {
            var ws2 = wb.Worksheets.FirstOrDefault(w => w.Name.Contains("02_", StringComparison.Ordinal));
            var t2 = ws2?.Cell(1, 1).GetString() ?? string.Empty;
            if (!string.IsNullOrWhiteSpace(t2))
                projectName = t2.Replace("表02", "", StringComparison.Ordinal).Replace("建设项目与单项工程最高投标限价汇总表", "", StringComparison.Ordinal).Trim();
        }

        var project = new CostProject
        {
            Code = "GC-XLSX",
            Name = projectName,
            StandardName = "GB/T 50500-2024 建设工程工程量清单计价标准",
            StandardVersion = PricingStandardVersion.Gb2024,
            CompilationType = ProjectCompilationType.BiddingControlPrice,
            RegionName = "广东省（2018定额）",
            TaxMode = TaxMode.General,
            VatRate = 9m,
            BuildingArea = 1000m,
        };

        SingleProject? currentSingle = null;
        UnitProject? currentUnit = null;
        BoqItem? currentBoq = null;
        int boqSort = 0;
        int importedBoqCount = 0;
        int importedQuotaCount = 0;

        var lastRow = wsPricing.LastRowUsed()?.RowNumber() ?? 1;
        for (int r = 1; r <= lastRow; r++)
        {
            var level = ReadStr(wsPricing.Cell(r, 1));
            if (string.IsNullOrWhiteSpace(level) || level == "层级")
                continue;

            var code = ReadStr(wsPricing.Cell(r, 3));
            var name = ReadStr(wsPricing.Cell(r, 4)).Replace("└", "", StringComparison.Ordinal).Trim();
            var desc = ReadStr(wsPricing.Cell(r, 5));
            var unitStr = ReadStr(wsPricing.Cell(r, 6));
            var qty = ReadDec(wsPricing.Cell(r, 7));

            if (level == "单项工程")
            {
                currentSingle = new SingleProject
                {
                    Code = string.IsNullOrEmpty(code) ? $"DX-{project.SingleProjects.Count + 1:00}" : code,
                    Name = name,
                    SortOrder = project.SingleProjects.Count + 1,
                    BuildingArea = 1000m
                };
                project.SingleProjects.Add(currentSingle);
                currentUnit = null;
                currentBoq = null;
                continue;
            }

            if (level == "单位工程")
            {
                currentSingle ??= EnsureDefaultSingle(project);
                currentUnit = new UnitProject
                {
                    Code = string.IsNullOrEmpty(code) ? $"DW-{currentSingle.UnitProjects.Count + 1:00}" : code,
                    Name = name,
                    Specialty = "建筑与装饰工程",
                    SortOrder = currentSingle.UnitProjects.Count + 1,
                    BuildingArea = 1000m,
                    FeeProgramRows = FeeTemplateFactory.CreateFeeProgram(TaxMode.General, PricingStandardVersion.Gb2024, "广东省", 9m)
                };
                currentSingle.UnitProjects.Add(currentUnit);
                boqSort = 0;
                currentBoq = null;
                continue;
            }

            if (level == "分部工程")
            {
                currentUnit ??= EnsureDefaultUnit(project, ref currentSingle);
                var sec = new BoqItem
                {
                    SortOrder = ++boqSort,
                    IsSectionHeader = true,
                    Code = code,
                    Name = name,
                    FeatureDescription = desc
                };
                currentUnit.BoqItems.Add(sec);
                currentBoq = null;
                continue;
            }

            if (level == "分项清单")
            {
                currentUnit ??= EnsureDefaultUnit(project, ref currentSingle);
                currentBoq = new BoqItem
                {
                    SortOrder = ++boqSort,
                    IsSectionHeader = false,
                    Code = code,
                    Name = name,
                    FeatureDescription = desc,
                    Unit = string.IsNullOrEmpty(unitStr) ? "项" : unitStr,
                    Quantity = CostMath.RoundQuantity(qty)
                };
                currentUnit.BoqItems.Add(currentBoq);
                importedBoqCount++;
                continue;
            }

            if (currentBoq is not null &&
                (level.Contains("定额", StringComparison.Ordinal) ||
                 level.Contains("修缮", StringComparison.Ordinal) ||
                 ReadStr(wsPricing.Cell(r, 4)).Contains('└')))
            {
                var labor = ReadDec(wsPricing.Cell(r, 8));
                var material = ReadDec(wsPricing.Cell(r, 9));
                var machine = ReadDec(wsPricing.Cell(r, 10));
                var mgmtAndProfit = ReadDec(wsPricing.Cell(r, 11));

                var feeBase = labor + machine;
                var mgmtBaseKind = feeBase > 0m ? ManagementFeeBase.LaborAndMachine : ManagementFeeBase.DirectCost;
                var denom = feeBase > 0m ? feeBase : (labor + material + machine);

                decimal mgmtRate = 0m;
                decimal profitRate = 0m;
                if (denom > 0m && mgmtAndProfit > 0m)
                {
                    var totalPct = Math.Round(mgmtAndProfit / denom * 100m, 4, MidpointRounding.AwayFromZero);
                    // Preserve exact combined Mgmt + Profit total while reflecting Guangdong 20% profit convention
                    if (totalPct >= 20m && feeBase > 0m)
                    {
                        profitRate = 20m;
                        mgmtRate = totalPct - 20m;
                    }
                    else
                    {
                        mgmtRate = totalPct;
                        profitRate = 0m;
                    }
                }

                var quota = new QuotaItem
                {
                    Code = code,
                    BaseCode = code,
                    Name = name,
                    Unit = string.IsNullOrEmpty(unitStr) ? "项" : unitStr,
                    Quantity = CostMath.RoundQuantity(qty),
                    AdjustmentFactor = 1m,
                    ManagementFeeBase = mgmtBaseKind,
                    ManagementRate = mgmtRate,
                    ProfitRate = profitRate,
                    RiskRate = 0m,
                    ConversionNote = desc
                };

                if (labor != 0m)
                {
                    quota.Resources.Add(new QuotaResourceLine
                    {
                        ResourceCode = "00010010",
                        Name = "人工费",
                        Category = ResourceCategory.Labor,
                        Unit = "元",
                        Consumption = labor,
                        BasePrice = 1m,
                        MarketPrice = 1m
                    });
                }
                if (material != 0m)
                {
                    quota.Resources.Add(new QuotaResourceLine
                    {
                        ResourceCode = "CL-001",
                        Name = "材料费（含主材/未计价材料）",
                        Category = ResourceCategory.Material,
                        Unit = "元",
                        Consumption = material,
                        BasePrice = 1m,
                        MarketPrice = 1m
                    });
                }
                if (machine != 0m)
                {
                    quota.Resources.Add(new QuotaResourceLine
                    {
                        ResourceCode = "JX-001",
                        Name = "施工机具使用费",
                        Category = ResourceCategory.Machine,
                        Unit = "元",
                        Consumption = machine,
                        BasePrice = 1m,
                        MarketPrice = 1m
                    });
                }

                currentBoq.QuotaItems.Add(quota);
                importedQuotaCount++;
            }
        }

        ImportMeasureSheet(wb, project);
        ImportOtherSheet(wb, project);

        PricingEngine.RecalculateProject(project);
        return new ExcelPricingImportResult(project, importedBoqCount, importedQuotaCount, wsPricing.Name);
    }

    private static void ImportMeasureSheet(XLWorkbook wb, CostProject project)
    {
        var ws = wb.Worksheets.FirstOrDefault(w => w.Name.Contains("措施项目", StringComparison.Ordinal));
        if (ws is null) return;

        var allUnits = project.SingleProjects.SelectMany(s => s.UnitProjects).ToList();
        if (allUnits.Count == 0) return;

        UnitProject activeUnit = allUnits[0];
        var lastRow = ws.LastRowUsed()?.RowNumber() ?? 1;
        int sort = 0;

        for (int r = 1; r <= lastRow; r++)
        {
            var level = ReadStr(ws.Cell(r, 1));
            if (level == "单位工程")
            {
                var uCode = ReadStr(ws.Cell(r, 3));
                activeUnit = allUnits.FirstOrDefault(u => string.Equals(u.Code, uCode, StringComparison.OrdinalIgnoreCase))
                             ?? activeUnit;
                sort = 0;
                continue;
            }

            if (level != "措施清单") continue;

            var code = ReadStr(ws.Cell(r, 3));
            var name = ReadStr(ws.Cell(r, 4));
            var unit = ReadStr(ws.Cell(r, 6));
            var rateOrPrice = ReadDec(ws.Cell(r, 12));
            var total = ReadDec(ws.Cell(r, 13));

            var isPercentage = unit.Contains("元", StringComparison.Ordinal) || (rateOrPrice > 0m && rateOrPrice < 1m);
            var isSafety = name.Contains("安全", StringComparison.Ordinal) || name.Contains("不可竞争", StringComparison.Ordinal);

            activeUnit.MeasureItems.Add(new MeasureItem
            {
                SortOrder = ++sort,
                Code = code,
                Name = name,
                MeasureKind = isPercentage ? MeasureKind.LumpSum : MeasureKind.UnitPrice,
                CalculationBaseExpression = isPercentage ? "FBFX_LM" : string.Empty,
                Rate = isPercentage ? Math.Round(rateOrPrice * 100m, 4) : 0m,
                Unit = string.IsNullOrEmpty(unit) ? "项" : unit,
                Quantity = 1m,
                UnitPrice = isPercentage ? 0m : total,
                IsNonCompetitive = isSafety,
                Remark = ReadStr(ws.Cell(r, 5))
            });
        }
    }

    private static void ImportOtherSheet(XLWorkbook wb, CostProject project)
    {
        var ws = wb.Worksheets.FirstOrDefault(w => w.Name.Contains("其他项目", StringComparison.Ordinal));
        var allUnits = project.SingleProjects.SelectMany(s => s.UnitProjects).ToList();
        if (ws is null || allUnits.Count == 0) return;

        var lastRow = ws.LastRowUsed()?.RowNumber() ?? 1;
        for (int r = 1; r <= lastRow; r++)
        {
            var belong = ReadStr(ws.Cell(r, 2));
            var itemName = ReadStr(ws.Cell(r, 3));
            var baseAmt = ReadDec(ws.Cell(r, 5));
            var rate = ReadDec(ws.Cell(r, 6));
            var amount = ReadDec(ws.Cell(r, 7));

            if (!itemName.Contains("暂列金额", StringComparison.Ordinal) || amount <= 0m)
                continue;

            var targetUnit = allUnits.FirstOrDefault(u => belong.Contains(u.Code, StringComparison.OrdinalIgnoreCase))
                             ?? allUnits[0];
            targetUnit.OtherItems.Add(new OtherItem
            {
                SortOrder = targetUnit.OtherItems.Count + 1,
                Code = $"QT-{targetUnit.OtherItems.Count + 1:00}",
                Name = itemName,
                Kind = OtherItemKind.ProvisionalSum,
                Unit = "项",
                Quantity = 1m,
                UnitPrice = CostMath.RoundMoney(amount),
                Remark = baseAmt > 0m ? $"基数 {baseAmt:N2} × {rate * 100m:0.##}%" : string.Empty
            });
        }
    }

    private static SingleProject EnsureDefaultSingle(CostProject project)
    {
        if (project.SingleProjects.Count > 0) return project.SingleProjects[0];
        var s = new SingleProject { Code = "DX-01", Name = "1#单项工程", SortOrder = 1, BuildingArea = 1000m };
        project.SingleProjects.Add(s);
        return s;
    }

    private static UnitProject EnsureDefaultUnit(CostProject project, ref SingleProject? single)
    {
        single ??= EnsureDefaultSingle(project);
        if (single.UnitProjects.Count > 0) return single.UnitProjects[0];
        var u = new UnitProject
        {
            Code = "DW-01",
            Name = "建筑与装饰工程",
            Specialty = "建筑与装饰工程",
            SortOrder = 1,
            BuildingArea = 1000m,
            FeeProgramRows = FeeTemplateFactory.CreateFeeProgram(TaxMode.General, PricingStandardVersion.Gb2024, "广东省", 9m)
        };
        single.UnitProjects.Add(u);
        return u;
    }

    private static string ReadStr(IXLCell cell)
    {
        try
        {
            return cell.Value.ToString()?.Trim() ?? string.Empty;
        }
        catch
        {
            return string.Empty;
        }
    }

    private static decimal ReadDec(IXLCell cell)
    {
        try
        {
            var v = cell.Value;
            if (v.IsNumber)
            {
                var d = v.GetNumber();
                return (!double.IsNaN(d) && !double.IsInfinity(d)) ? Convert.ToDecimal(d) : 0m;
            }
            var s = v.ToString()?.Replace(",", "").Trim();
            return decimal.TryParse(s, NumberStyles.Any, CultureInfo.InvariantCulture, out var parsed) ? parsed : 0m;
        }
        catch
        {
            return 0m;
        }
    }
}

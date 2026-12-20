using CostCraft.Domain.Enums;
using CostCraft.Domain.Math;
using CostCraft.Domain.Models;
using CostCraft.Engine.Formula;
using CostCraft.Engine.Presets;

namespace CostCraft.Engine.Calculation;

/// <summary>
/// Real-time high-precision GB/T 50500 pricing engine with DAG topological fee evaluation.
/// </summary>
public static class PricingEngine
{
    public static void RecalculateProject(CostProject project)
    {
        ArgumentNullException.ThrowIfNull(project);

        decimal projectTotal = 0m;
        foreach (var single in project.SingleProjects.OrderBy(s => s.SortOrder))
        {
            decimal singleTotal = 0m;
            foreach (var unit in single.UnitProjects.OrderBy(u => u.SortOrder))
            {
                RecalculateUnitProject(unit, project.TaxMode, project.VatRate);
                singleTotal += unit.TotalCost;
            }
            single.TotalCost = CostMath.RoundMoney(singleTotal);
            single.UnitAreaCost = single.BuildingArea > 0m
                ? CostMath.RoundMoney(single.TotalCost / single.BuildingArea)
                : 0m;
            projectTotal += single.TotalCost;
        }

        project.TotalCost = CostMath.RoundMoney(projectTotal);
        project.UnitAreaCost = project.BuildingArea > 0m
            ? CostMath.RoundMoney(project.TotalCost / project.BuildingArea)
            : 0m;
    }

    public static void RecalculateUnitProject(UnitProject unit, TaxMode taxMode, decimal vatRate)
    {
        ArgumentNullException.ThrowIfNull(unit);

        decimal fbfxLaborTotal = 0m;
        decimal fbfxMaterialTotal = 0m;
        decimal fbfxMachineTotal = 0m;
        decimal fbfxTotal = 0m;

        // 1 & 2. Recalculate Quotas and BOQ Items
        foreach (var boq in unit.BoqItems.OrderBy(b => b.SortOrder))
        {
            if (boq.IsSectionHeader)
            {
                boq.LaborUnitPrice = 0m;
                boq.MaterialUnitPrice = 0m;
                boq.MachineUnitPrice = 0m;
                boq.ManagementUnitPrice = 0m;
                boq.ProfitUnitPrice = 0m;
                boq.RiskUnitPrice = 0m;
                boq.ComprehensiveUnitPrice = 0m;
                boq.TotalPrice = 0m;
                continue;
            }

            decimal boqLaborSum = 0m;
            decimal boqMaterialSum = 0m;
            decimal boqMachineSum = 0m;
            decimal boqMgmtSum = 0m;
            decimal boqProfitSum = 0m;
            decimal boqRiskSum = 0m;

            foreach (var quota in boq.QuotaItems)
            {
                RecalculateQuota(quota);
                boqLaborSum += quota.LaborUnitCost * quota.Quantity;
                boqMaterialSum += quota.MaterialUnitCost * quota.Quantity;
                boqMachineSum += quota.MachineUnitCost * quota.Quantity;
                boqMgmtSum += quota.ManagementUnitCost * quota.Quantity;
                boqProfitSum += quota.ProfitUnitCost * quota.Quantity;
                boqRiskSum += quota.RiskUnitCost * quota.Quantity;
            }

            if (boq.Quantity > 0m)
            {
                boq.LaborUnitPrice = CostMath.RoundUnitPrice(boqLaborSum / boq.Quantity);
                boq.MaterialUnitPrice = CostMath.RoundUnitPrice(boqMaterialSum / boq.Quantity);
                boq.MachineUnitPrice = CostMath.RoundUnitPrice(boqMachineSum / boq.Quantity);
                boq.ManagementUnitPrice = CostMath.RoundUnitPrice(boqMgmtSum / boq.Quantity);
                boq.ProfitUnitPrice = CostMath.RoundUnitPrice(boqProfitSum / boq.Quantity);
                boq.RiskUnitPrice = CostMath.RoundUnitPrice(boqRiskSum / boq.Quantity);
                boq.ComprehensiveUnitPrice = CostMath.RoundUnitPrice(
                    boq.LaborUnitPrice +
                    boq.MaterialUnitPrice +
                    boq.MachineUnitPrice +
                    boq.ManagementUnitPrice +
                    boq.ProfitUnitPrice +
                    boq.RiskUnitPrice);
                boq.TotalPrice = CostMath.RoundMoney(boq.Quantity * boq.ComprehensiveUnitPrice);
            }
            else
            {
                boq.LaborUnitPrice = 0m;
                boq.MaterialUnitPrice = 0m;
                boq.MachineUnitPrice = 0m;
                boq.ManagementUnitPrice = 0m;
                boq.ProfitUnitPrice = 0m;
                boq.RiskUnitPrice = 0m;
                boq.ComprehensiveUnitPrice = 0m;
                boq.TotalPrice = 0m;
            }

            fbfxLaborTotal += CostMath.RoundMoney(boqLaborSum);
            fbfxMaterialTotal += CostMath.RoundMoney(boqMaterialSum);
            fbfxMachineTotal += CostMath.RoundMoney(boqMachineSum);
            fbfxTotal += boq.TotalPrice;
        }

        // Accumulate section header subtotals from subsequent non-header items until next header
        BoqItem? currentSection = null;
        decimal sectionSum = 0m;
        foreach (var boq in unit.BoqItems.OrderBy(b => b.SortOrder))
        {
            if (boq.IsSectionHeader)
            {
                if (currentSection is not null)
                    currentSection.TotalPrice = CostMath.RoundMoney(sectionSum);
                currentSection = boq;
                sectionSum = 0m;
            }
            else if (currentSection is not null)
            {
                sectionSum += boq.TotalPrice;
            }
        }
        if (currentSection is not null)
            currentSection.TotalPrice = CostMath.RoundMoney(sectionSum);

        fbfxTotal = CostMath.RoundMoney(fbfxTotal);
        fbfxLaborTotal = CostMath.RoundMoney(fbfxLaborTotal);
        fbfxMaterialTotal = CostMath.RoundMoney(fbfxMaterialTotal);
        fbfxMachineTotal = CostMath.RoundMoney(fbfxMachineTotal);
        var fbfxLmTotal = CostMath.RoundMoney(fbfxLaborTotal + fbfxMachineTotal);

        unit.BoqTotal = fbfxTotal;

        // 3. Measure Items
        var measureVars = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase)
        {
            ["FBFX"] = fbfxTotal,
            ["FBFX_LABOR"] = fbfxLaborTotal,
            ["FBFX_MATERIAL"] = fbfxMaterialTotal,
            ["FBFX_MACHINE"] = fbfxMachineTotal,
            ["FBFX_LM"] = fbfxLmTotal
        };

        decimal unitMeasureTotal = 0m;
        decimal lumpMeasureTotal = 0m;
        foreach (var m in unit.MeasureItems.OrderBy(x => x.SortOrder))
        {
            if (m.MeasureKind == MeasureKind.UnitPrice)
            {
                m.TotalPrice = CostMath.RoundMoney(m.Quantity * m.UnitPrice);
                unitMeasureTotal += m.TotalPrice;
            }
            else
            {
                var baseRes = FormulaEvaluator.Evaluate(m.CalculationBaseExpression, measureVars);
                if (baseRes.Success)
                {
                    m.TotalPrice = CostMath.RoundMoney(baseRes.Value * m.Rate / 100m);
                }
                else
                {
                    m.TotalPrice = 0m;
                    if (string.IsNullOrWhiteSpace(m.Remark))
                        m.Remark = $"基数公式错误: {baseRes.ErrorMessage}";
                }
                lumpMeasureTotal += m.TotalPrice;
            }
        }

        unitMeasureTotal = CostMath.RoundMoney(unitMeasureTotal);
        lumpMeasureTotal = CostMath.RoundMoney(lumpMeasureTotal);
        unit.MeasureTotal = CostMath.RoundMoney(unitMeasureTotal + lumpMeasureTotal);

        // 4. Other Items
        decimal otherTotal = 0m;
        foreach (var o in unit.OtherItems.OrderBy(x => x.SortOrder))
        {
            o.TotalPrice = CostMath.RoundMoney(o.Quantity * o.UnitPrice);
            otherTotal += o.TotalPrice;
        }
        unit.OtherTotal = CostMath.RoundMoney(otherTotal);

        // 5. Fee Program (DAG topological evaluation)
        var effectiveVatRate = vatRate > 0m ? vatRate : (taxMode == TaxMode.General ? 9m : 3m);
        var feeVars = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase)
        {
            ["FBFX"] = unit.BoqTotal,
            ["FBFX_LABOR"] = fbfxLaborTotal,
            ["FBFX_MATERIAL"] = fbfxMaterialTotal,
            ["FBFX_MACHINE"] = fbfxMachineTotal,
            ["FBFX_LM"] = fbfxLmTotal,
            ["CSXM"] = unit.MeasureTotal,
            ["CS_UNIT"] = unitMeasureTotal,
            ["CS_LUMP"] = lumpMeasureTotal,
            ["QTXM"] = unit.OtherTotal,
            ["VAT_RATE"] = effectiveVatRate
        };

        EvaluateFeeProgramDag(unit.FeeProgramRows, feeVars);

        unit.RegulatoryFeeTotal = GetFeeAmount(unit.FeeProgramRows, "F4");
        unit.PreTaxTotal = GetFeeAmount(unit.FeeProgramRows, "F5");
        unit.TaxTotal = GetFeeAmount(unit.FeeProgramRows, "F6");
        var totalRow = unit.FeeProgramRows.FirstOrDefault(r => string.Equals(r.Code, "F7", StringComparison.OrdinalIgnoreCase))
                       ?? unit.FeeProgramRows.OrderBy(r => r.SortOrder).LastOrDefault();
        unit.TotalCost = totalRow is not null ? totalRow.Amount : CostMath.RoundMoney(unit.PreTaxTotal + unit.TaxTotal);
        unit.UnitAreaCost = unit.BuildingArea > 0m
            ? CostMath.RoundMoney(unit.TotalCost / unit.BuildingArea)
            : 0m;

        // 6. Resource Summary
        RebuildResourceSummary(unit);
    }

    public static void RecalculateQuota(QuotaItem quota)
    {
        decimal rawLabor = 0m;
        decimal rawMaterial = 0m;
        decimal rawMachine = 0m;

        foreach (var res in quota.Resources)
        {
            res.TotalQuantity = CostMath.RoundQuantity(quota.Quantity * res.Consumption);
            res.BaseTotal = CostMath.RoundMoney(res.TotalQuantity * res.BasePrice);
            res.MarketTotal = CostMath.RoundMoney(res.TotalQuantity * res.MarketPrice);
            res.PriceDiff = CostMath.RoundMoney(res.MarketTotal - res.BaseTotal);

            var unitResCost = res.Consumption * res.MarketPrice;
            switch (res.Category)
            {
                case ResourceCategory.Labor:
                    rawLabor += unitResCost;
                    break;
                case ResourceCategory.Material:
                case ResourceCategory.MainMaterial:
                    rawMaterial += unitResCost;
                    break;
                case ResourceCategory.Machine:
                    rawMachine += unitResCost;
                    break;
            }
        }

        var factor = quota.AdjustmentFactor <= 0m ? 1m : quota.AdjustmentFactor;
        quota.LaborUnitCost = CostMath.RoundUnitPrice(rawLabor * factor);
        quota.MaterialUnitCost = CostMath.RoundUnitPrice(rawMaterial * factor);
        quota.MachineUnitCost = CostMath.RoundUnitPrice(rawMachine * factor);

        var mgmtBase = quota.ManagementFeeBase switch
        {
            ManagementFeeBase.Labor => quota.LaborUnitCost,
            ManagementFeeBase.LaborAndMachine => quota.LaborUnitCost + quota.MachineUnitCost,
            ManagementFeeBase.DirectCost => quota.LaborUnitCost + quota.MaterialUnitCost + quota.MachineUnitCost,
            ManagementFeeBase.LaborMachineMgmtAndFullCostProfit => quota.LaborUnitCost + quota.MachineUnitCost,
            _ => quota.LaborUnitCost + quota.MachineUnitCost
        };

        quota.ManagementUnitCost = CostMath.RoundUnitPrice(mgmtBase * quota.ManagementRate / 100m);

        var profitBase = quota.ManagementFeeBase == ManagementFeeBase.LaborMachineMgmtAndFullCostProfit
            ? quota.LaborUnitCost + quota.MaterialUnitCost + quota.MachineUnitCost + quota.ManagementUnitCost
            : mgmtBase;

        quota.ProfitUnitCost = CostMath.RoundUnitPrice(profitBase * quota.ProfitRate / 100m);
        quota.RiskUnitCost = CostMath.RoundUnitPrice(mgmtBase * quota.RiskRate / 100m);

        quota.ComprehensiveUnitCost = CostMath.RoundUnitPrice(
            quota.LaborUnitCost +
            quota.MaterialUnitCost +
            quota.MachineUnitCost +
            quota.ManagementUnitCost +
            quota.ProfitUnitCost +
            quota.RiskUnitCost);
        quota.TotalCost = CostMath.RoundMoney(quota.Quantity * quota.ComprehensiveUnitCost);
    }

    public static int ApplyResourceMarketPrice(UnitProject unit, string resourceCode, decimal newMarketPrice)
    {
        var updated = 0;
        foreach (var boq in unit.BoqItems)
        {
            foreach (var quota in boq.QuotaItems)
            {
                foreach (var res in quota.Resources)
                {
                    if (string.Equals(res.ResourceCode, resourceCode, StringComparison.OrdinalIgnoreCase))
                    {
                        res.MarketPrice = newMarketPrice;
                        updated++;
                    }
                }
            }
        }
        return updated;
    }

    public static void SwitchTaxMode(CostProject project, TaxMode newMode)
    {
        project.TaxMode = newMode;
        project.VatRate = newMode == TaxMode.General ? 9m : 3m;

        foreach (var single in project.SingleProjects)
        {
            foreach (var unit in single.UnitProjects)
            {
                var vatRow = unit.FeeProgramRows.FirstOrDefault(r =>
                    string.Equals(r.Code, "F6", StringComparison.OrdinalIgnoreCase));
                if (vatRow is not null)
                {
                    vatRow.Rate = project.VatRate;
                    vatRow.Name = newMode == TaxMode.General ? "增值税销项税额" : "简易计税应纳增值税";
                }
            }
        }

        RecalculateProject(project);
    }

    public static void SwitchPricingStandard(CostProject project, PricingStandardVersion newVersion, bool resetFeePrograms = true)
    {
        project.StandardVersion = newVersion;
        project.StandardName = newVersion == PricingStandardVersion.Gb2024
            ? "GB/T 50500-2024 建设工程工程量清单计价标准"
            : "GB 50500-2013 建设工程工程量清单计价规范";

        if (resetFeePrograms)
        {
            foreach (var single in project.SingleProjects)
            {
                foreach (var unit in single.UnitProjects)
                {
                    unit.FeeProgramRows = FeeTemplateFactory.CreateFeeProgram(project.TaxMode, newVersion, project.RegionName, project.VatRate);
                }
            }
        }

        RecalculateProject(project);
    }

    public static string GenerateNext12DigitBoqCode(UnitProject unit, string nineDigitCode)
    {
        var prefix = (nineDigitCode ?? string.Empty).Trim();
        if (prefix.Length != 9)
            return prefix;

        var maxSeq = 0;
        foreach (var boq in unit.BoqItems)
        {
            if (boq.IsSectionHeader || string.IsNullOrWhiteSpace(boq.Code))
                continue;
            var code = boq.Code.Trim();
            if (code.Length == 12 && code.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                if (int.TryParse(code[9..12], out var seq) && seq > maxSeq)
                    maxSeq = seq;
            }
        }

        return $"{prefix}{(maxSeq + 1):000}";
    }

    private static void EvaluateFeeProgramDag(List<FeeProgramRow> rows, Dictionary<string, decimal> variables)
    {
        if (rows.Count == 0)
            return;

        var rowMap = new Dictionary<string, FeeProgramRow>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in rows.OrderBy(r => r.SortOrder))
        {
            if (!string.IsNullOrWhiteSpace(row.Code))
                rowMap[row.Code.Trim()] = row;
        }

        // Build dependency graph among FeeProgramRow codes
        var inDegree = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var dependents = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);

        foreach (var code in rowMap.Keys)
        {
            inDegree[code] = 0;
            dependents[code] = new List<string>();
        }

        foreach (var (code, row) in rowMap)
        {
            var refs = FormulaEvaluator.ExtractVariables(row.Formula);
            var uniqueDeps = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var refVar in refs)
            {
                if (rowMap.ContainsKey(refVar))
                    uniqueDeps.Add(refVar);
            }

            foreach (var dep in uniqueDeps)
            {
                inDegree[code]++;
                dependents[dep].Add(code);
            }
        }

        // Kahn's algorithm preserving SortOrder tie-breaking
        var queue = new Queue<FeeProgramRow>(
            rows.Where(r => !string.IsNullOrWhiteSpace(r.Code) && inDegree[r.Code.Trim()] == 0)
                .OrderBy(r => r.SortOrder));

        var evaluatedCodes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        while (queue.Count > 0)
        {
            var current = queue.Dequeue();
            var code = current.Code.Trim();
            evaluatedCodes.Add(code);

            EvaluateSingleFeeRow(current, variables);
            variables[code] = current.Amount;

            foreach (var nextCode in dependents[code])
            {
                inDegree[nextCode]--;
                if (inDegree[nextCode] == 0)
                    queue.Enqueue(rowMap[nextCode]);
            }
        }

        // Any remaining rows with codes are involved in dependency cycles
        foreach (var (code, row) in rowMap)
        {
            if (!evaluatedCodes.Contains(code))
            {
                row.Amount = 0m;
                row.Remark = "错误: 取费公式存在循环引用";
            }
        }

        // Evaluate rows without a code at the end
        foreach (var row in rows.Where(r => string.IsNullOrWhiteSpace(r.Code)).OrderBy(r => r.SortOrder))
        {
            EvaluateSingleFeeRow(row, variables);
        }
    }

    private static void EvaluateSingleFeeRow(FeeProgramRow row, Dictionary<string, decimal> variables)
    {
        var rate = row.Rate ?? 0m;
        variables["RATE"] = rate;
        variables["RATE_DEC"] = rate / 100m;

        var res = FormulaEvaluator.Evaluate(row.Formula, variables);
        if (res.Success)
        {
            row.Amount = CostMath.RoundMoney(res.Value);
            if (row.Remark.StartsWith("错误:", StringComparison.Ordinal))
                row.Remark = string.Empty;
        }
        else
        {
            row.Amount = 0m;
            row.Remark = $"错误: {res.ErrorMessage}";
        }
    }

    private static decimal GetFeeAmount(IEnumerable<FeeProgramRow> rows, string code) =>
        rows.FirstOrDefault(r => string.Equals(r.Code, code, StringComparison.OrdinalIgnoreCase))?.Amount ?? 0m;

    private static void RebuildResourceSummary(UnitProject unit)
    {
        var grouped = new Dictionary<string, ResourceSummaryRow>(StringComparer.OrdinalIgnoreCase);

        foreach (var boq in unit.BoqItems)
        {
            if (boq.IsSectionHeader) continue;

            foreach (var quota in boq.QuotaItems)
            {
                foreach (var line in quota.Resources)
                {
                    var key = string.IsNullOrWhiteSpace(line.ResourceCode)
                        ? $"{line.Name}|{line.Spec}|{line.Unit}"
                        : line.ResourceCode;

                    if (!grouped.TryGetValue(key, out var summary))
                    {
                        summary = new ResourceSummaryRow
                        {
                            ResourceCode = line.ResourceCode,
                            Name = line.Name,
                            Spec = line.Spec,
                            Category = line.Category,
                            Unit = line.Unit,
                            BasePrice = line.BasePrice,
                            MarketPrice = line.MarketPrice
                        };
                        grouped[key] = summary;
                    }

                    summary.TotalQuantity = CostMath.RoundQuantity(summary.TotalQuantity + line.TotalQuantity);
                    summary.BaseTotal = CostMath.RoundMoney(summary.BaseTotal + line.BaseTotal);
                    summary.MarketTotal = CostMath.RoundMoney(summary.MarketTotal + line.MarketTotal);
                    summary.PriceDiff = CostMath.RoundMoney(summary.MarketTotal - summary.BaseTotal);
                    summary.MarketPrice = line.MarketPrice;
                    summary.UsageCount++;
                }
            }
        }

        unit.ResourceSummaries = grouped.Values
            .OrderBy(r => r.Category)
            .ThenBy(r => r.ResourceCode, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }
}

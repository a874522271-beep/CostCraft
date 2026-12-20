using ClosedXML.Excel;
using CostCraft.Domain.Enums;
using CostCraft.Domain.Models;
using CostCraft.Persistence.Audit;
using CostCraft.Persistence.Xml;

namespace CostCraft.Persistence.Excel;

/// <summary>
/// Exports a styled multi-sheet GB/T 50500 pricing workbook (.xlsx) for a UnitProject.
/// Uses explicit column widths so export works cleanly across all Windows Server/Desktop environments.
/// </summary>
public static class ExcelReportService
{
    private static readonly XLColor NavyHeader = XLColor.FromHtml("#1E3A5F");
    private static readonly XLColor SectionTint = XLColor.FromHtml("#EAF1FB");
    private static readonly XLColor BorderGray = XLColor.FromHtml("#CBD5E1");

    public static void ExportUnitProjectReport(CostProject project, UnitProject unit, string xlsxPath)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(unit);

        var dir = Path.GetDirectoryName(Path.GetFullPath(xlsxPath));
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        using var wb = new XLWorkbook();
        wb.Style.Font.FontName = "Microsoft YaHei";
        wb.Style.Font.FontSize = 10;

        BuildSummarySheet(wb.Worksheets.Add("单位工程造价汇总表"), project, unit);
        BuildBoqSheet(wb.Worksheets.Add("分部分项工程量清单计价表"), project, unit);
        BuildUnitPriceAnalysisSheet(wb.Worksheets.Add("综合单价分析表"), unit);
        BuildMeasureSheet(wb.Worksheets.Add("措施项目清单计价表"), unit);
        BuildOtherSheet(wb.Worksheets.Add("其他项目清单计价表"), unit);
        BuildResourceSummarySheet(wb.Worksheets.Add("人材机汇总表"), unit);

        wb.SaveAs(xlsxPath);
    }

    public static void ExportAuditReport(
        CostProject project,
        XmlAuditReport? qualityReport,
        ProjectComparisonReport? comparisonReport,
        ProjectCostIndicators? indicators,
        string xlsxPath)
    {
        ArgumentNullException.ThrowIfNull(project);

        var dir = Path.GetDirectoryName(Path.GetFullPath(xlsxPath));
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        using var wb = new XLWorkbook();
        wb.Style.Font.FontName = "Microsoft YaHei";
        wb.Style.Font.FontSize = 10;

        if (comparisonReport is not null)
        {
            BuildAuditComparisonSummarySheet(wb.Worksheets.Add("审核汇总表(送审审定对比)"), project, comparisonReport);
            BuildAuditComparisonDetailSheet(wb.Worksheets.Add("分部分项审增减明细表"), comparisonReport);
        }

        if (qualityReport is not null)
            BuildAuditQualitySheet(wb.Worksheets.Add("质控清标体检报告"), project, qualityReport);

        if (indicators is not null)
            BuildAuditIndicatorSheet(wb.Worksheets.Add("造价指标分析表"), project, indicators);

        if (wb.Worksheets.Count == 0)
            BuildSummarySheet(wb.Worksheets.Add("工程审核概况"), project, project.SingleProjects.SelectMany(s => s.UnitProjects).First());

        wb.SaveAs(xlsxPath);
    }

    private static void BuildAuditComparisonSummarySheet(IXLWorksheet ws, CostProject project, ProjectComparisonReport report)
    {
        WriteTitle(ws, $"工程造价送审与审定对比汇总表 — {project.Name}", 9);
        ws.Cell(2, 1).Value = $"送审基准：{report.BaselineLabel}";
        ws.Cell(2, 5).Value = $"审定工程：{report.CurrentLabel}";
        ws.Cell(3, 1).Value = $"送审总造价：{report.SubmittedGrandTotal:N2} 元    审定总造价：{report.AuditedGrandTotal:N2} 元";
        ws.Cell(3, 5).Value = $"审增(+)：{report.TotalIncrease:N2} 元    审减(-)：{report.TotalDecrease:N2} 元    净审增减：{report.NetDelta:+0.00;-0.00;0.00} 元 ({report.NetDeltaRatePercent:+0.00;-0.00;0.00}%)";

        string[] headers = ["单位工程", "专业", "送审造价(元)", "审定造价(元)", "审增金额(+)", "审减金额(-)", "净审增减(元)", "审增减率(%)", "送审/审定分部分项差"];
        WriteTableHeaders(ws, 5, headers);

        int r = 6;
        foreach (var row in report.UnitRows)
        {
            ws.Cell(r, 1).Value = row.UnitName;
            ws.Cell(r, 2).Value = row.Specialty;
            ws.Cell(r, 3).Value = row.SubmittedTotal;
            ws.Cell(r, 4).Value = row.AuditedTotal;
            ws.Cell(r, 5).Value = row.IncreaseAmount;
            ws.Cell(r, 6).Value = row.DecreaseAmount;
            ws.Cell(r, 7).Value = row.NetDelta;
            ws.Cell(r, 8).Value = row.DeltaRatePercent;
            ws.Cell(r, 9).Value = row.AuditedBoqTotal - row.SubmittedBoqTotal;
            FormatMoneyCols(ws, r, 3, 9);
            StyleRowBorders(ws, r, 9);
            r++;
        }

        ws.Cell(r, 1).Value = "工程总计";
        ws.Cell(r, 3).Value = report.SubmittedGrandTotal;
        ws.Cell(r, 4).Value = report.AuditedGrandTotal;
        ws.Cell(r, 5).Value = report.TotalIncrease;
        ws.Cell(r, 6).Value = report.TotalDecrease;
        ws.Cell(r, 7).Value = report.NetDelta;
        ws.Cell(r, 8).Value = report.NetDeltaRatePercent;
        FormatMoneyCols(ws, r, 3, 8);
        ws.Range(r, 1, r, 9).Style.Font.Bold = true;
        ws.Range(r, 1, r, 9).Style.Fill.BackgroundColor = SectionTint;
        StyleRowBorders(ws, r, 9);

        SetColumnWidths(ws, 26, 14, 16, 16, 15, 15, 16, 12, 18);
    }

    private static void BuildAuditComparisonDetailSheet(IXLWorksheet ws, ProjectComparisonReport report)
    {
        WriteTitle(ws, "分部分项工程量清单审增审减对比明细表", 14);
        string[] headers = ["单位工程", "项目编码", "项目名称", "状态", "送审量", "审定量", "量差", "送审单价", "审定单价", "价差", "送审合价", "审定合价", "净审增减(元)", "审核说明"];
        WriteTableHeaders(ws, 3, headers);

        int r = 4;
        foreach (var row in report.BoqRows)
        {
            ws.Cell(r, 1).Value = row.UnitName;
            ws.Cell(r, 2).Value = row.Code;
            ws.Cell(r, 3).Value = row.Name;
            ws.Cell(r, 4).Value = row.Status;
            ws.Cell(r, 5).Value = row.SubmittedQty;
            ws.Cell(r, 6).Value = row.AuditedQty;
            ws.Cell(r, 7).Value = row.QtyDelta;
            ws.Cell(r, 8).Value = row.SubmittedUnitPrice;
            ws.Cell(r, 9).Value = row.AuditedUnitPrice;
            ws.Cell(r, 10).Value = row.UnitPriceDelta;
            ws.Cell(r, 11).Value = row.SubmittedTotal;
            ws.Cell(r, 12).Value = row.AuditedTotal;
            ws.Cell(r, 13).Value = row.NetDelta;
            ws.Cell(r, 14).Value = row.AuditReason;
            FormatMoneyCols(ws, r, 8, 13);
            StyleRowBorders(ws, r, 14);
            r++;
        }

        SetColumnWidths(ws, 20, 16, 26, 10, 11, 11, 11, 13, 13, 12, 14, 14, 15, 24);
    }

    private static void BuildAuditQualitySheet(IXLWorksheet ws, CostProject project, XmlAuditReport report)
    {
        WriteTitle(ws, $"造价质控与清标体检报告 — {project.Name}", 5);
        ws.Cell(2, 1).Value = $"错误：{report.ErrorCount} 项   警告：{report.WarningCount} 项   检查总计：{report.Findings.Count} 条";
        string[] headers = ["严重程度", "检查类别", "所在单位工程", "定位编码", "问题描述与核查建议"];
        WriteTableHeaders(ws, 4, headers);

        int r = 5;
        foreach (var f in report.Findings)
        {
            ws.Cell(r, 1).Value = f.Severity;
            ws.Cell(r, 2).Value = f.Category;
            ws.Cell(r, 3).Value = f.Location;
            ws.Cell(r, 4).Value = f.BoqCode;
            ws.Cell(r, 5).Value = f.Message;
            ws.Cell(r, 5).Style.Alignment.WrapText = true;
            StyleRowBorders(ws, r, 5);
            r++;
        }

        SetColumnWidths(ws, 12, 20, 22, 16, 62);
    }

    private static void BuildAuditIndicatorSheet(IXLWorksheet ws, CostProject project, ProjectCostIndicators indicators)
    {
        WriteTitle(ws, $"工程造价指标分析表 — {project.Name}", 6);
        ws.Cell(2, 1).Value = $"总造价：{indicators.TotalCost:N2} 元    建筑面积：{indicators.BuildingArea:N2} m²    单方指标：{indicators.UnitAreaCost:N2} 元/m²";

        string[] headers = ["单位工程", "分部名称", "清单项数", "分部合价(元)", "占总造价比例(%)", "单方指标(元/m²)"];
        WriteTableHeaders(ws, 4, headers);

        int r = 5;
        foreach (var sec in indicators.SectionIndicators)
        {
            ws.Cell(r, 1).Value = sec.UnitName;
            ws.Cell(r, 2).Value = sec.SectionName;
            ws.Cell(r, 3).Value = sec.BoqCount;
            ws.Cell(r, 4).Value = sec.TotalPrice;
            ws.Cell(r, 5).Value = sec.SharePercent;
            ws.Cell(r, 6).Value = sec.UnitAreaCost;
            FormatMoneyCols(ws, r, 4, 6);
            StyleRowBorders(ws, r, 6);
            r++;
        }

        r += 1;
        WriteTableHeaders(ws, r, ["费用构成项", "金额(元)", "占总造价(%)", "", "", ""]);
        r++;
        foreach (var st in indicators.CostStructureRows)
        {
            ws.Cell(r, 1).Value = st.ItemName;
            ws.Cell(r, 2).Value = st.Amount;
            ws.Cell(r, 3).Value = st.SharePercent;
            FormatMoneyCols(ws, r, 2, 3);
            StyleRowBorders(ws, r, 3);
            r++;
        }

        SetColumnWidths(ws, 24, 28, 12, 18, 16, 16);
    }

    private static void BuildSummarySheet(IXLWorksheet ws, CostProject project, UnitProject unit)
    {
        WriteTitle(ws, $"单位工程投标/预算造价汇总表 — {unit.Name}", 6);
        ws.Cell(2, 1).Value = $"工程名称：{project.Name}";
        ws.Cell(2, 4).Value = $"计价标准：{project.StandardName}";
        ws.Cell(3, 1).Value = $"计税模式：{(project.TaxMode == TaxMode.General ? "一般计税" : "简易计税")} ({project.VatRate:0.##}%)";
        ws.Cell(3, 4).Value = $"建筑面积：{unit.BuildingArea:N2} m²   单方造价：{unit.UnitAreaCost:N2} 元/m²";

        string[] headers = ["序号", "费用代号", "费用名称", "计算公式/基数", "费率(%)", "金额(元)"];
        WriteTableHeaders(ws, 5, headers);

        int r = 6;
        foreach (var row in unit.FeeProgramRows.OrderBy(x => x.SortOrder))
        {
            ws.Cell(r, 1).Value = row.SortOrder;
            ws.Cell(r, 2).Value = row.Code;
            ws.Cell(r, 3).Value = row.Name;
            ws.Cell(r, 4).Value = row.Formula;
            if (row.Rate.HasValue)
            {
                ws.Cell(r, 5).Value = row.Rate.Value;
                ws.Cell(r, 5).Style.NumberFormat.Format = "0.00";
            }
            ws.Cell(r, 6).Value = row.Amount;
            ws.Cell(r, 6).Style.NumberFormat.Format = "#,##0.00";

            if (string.Equals(row.Code, "F7", StringComparison.OrdinalIgnoreCase))
            {
                ws.Range(r, 1, r, 6).Style.Font.Bold = true;
                ws.Range(r, 1, r, 6).Style.Fill.BackgroundColor = SectionTint;
            }
            StyleRowBorders(ws, r, 6);
            r++;
        }

        SetColumnWidths(ws, 8, 12, 26, 28, 12, 18);
    }

    private static void BuildBoqSheet(IXLWorksheet ws, CostProject project, UnitProject unit)
    {
        WriteTitle(ws, $"分部分项工程和单价措施项目清单与计价表 — {unit.Name}", 9);
        ws.Cell(2, 1).Value = $"工程名称：{project.Name}    专业：{unit.Specialty}";

        string[] headers = ["序号", "项目编码", "项目名称", "项目特征描述", "计量单位", "工程量", "综合单价(元)", "合价(元)", "人工费单价"];
        WriteTableHeaders(ws, 4, headers);

        int r = 5;
        int seq = 0;
        foreach (var item in unit.BoqItems.OrderBy(b => b.SortOrder))
        {
            if (item.IsSectionHeader)
            {
                ws.Cell(r, 2).Value = item.Code;
                ws.Cell(r, 3).Value = item.Name;
                ws.Cell(r, 8).Value = item.TotalPrice;
                ws.Cell(r, 8).Style.NumberFormat.Format = "#,##0.00";
                ws.Range(r, 1, r, 9).Style.Font.Bold = true;
                ws.Range(r, 1, r, 9).Style.Fill.BackgroundColor = SectionTint;
            }
            else
            {
                seq++;
                ws.Cell(r, 1).Value = seq;
                ws.Cell(r, 2).Value = item.Code;
                ws.Cell(r, 3).Value = item.Name;
                ws.Cell(r, 4).Value = item.FeatureDescription;
                ws.Cell(r, 4).Style.Alignment.WrapText = true;
                ws.Cell(r, 5).Value = item.Unit;
                ws.Cell(r, 6).Value = item.Quantity;
                ws.Cell(r, 6).Style.NumberFormat.Format = "#,##0.####";
                ws.Cell(r, 7).Value = item.ComprehensiveUnitPrice;
                ws.Cell(r, 7).Style.NumberFormat.Format = "#,##0.00";
                ws.Cell(r, 8).Value = item.TotalPrice;
                ws.Cell(r, 8).Style.NumberFormat.Format = "#,##0.00";
                ws.Cell(r, 9).Value = item.LaborUnitPrice;
                ws.Cell(r, 9).Style.NumberFormat.Format = "#,##0.00";
            }
            StyleRowBorders(ws, r, 9);
            r++;
        }

        ws.Cell(r, 3).Value = "分部分项工程费合计";
        ws.Cell(r, 8).Value = unit.BoqTotal;
        ws.Cell(r, 8).Style.NumberFormat.Format = "#,##0.00";
        ws.Range(r, 1, r, 9).Style.Font.Bold = true;
        StyleRowBorders(ws, r, 9);

        SetColumnWidths(ws, 8, 18, 26, 36, 10, 14, 16, 18, 14);
    }

    private static void BuildUnitPriceAnalysisSheet(IXLWorksheet ws, UnitProject unit)
    {
        WriteTitle(ws, $"工程量清单综合单价分析表 — {unit.Name}", 10);
        string[] headers = ["清单编码", "清单/定额名称", "单位", "数量", "人工费", "材料费", "机械费", "管理费", "利润及风险", "综合单价"];
        WriteTableHeaders(ws, 3, headers);

        int r = 4;
        foreach (var boq in unit.BoqItems.Where(b => !b.IsSectionHeader).OrderBy(b => b.SortOrder))
        {
            ws.Cell(r, 1).Value = boq.Code;
            ws.Cell(r, 2).Value = boq.Name;
            ws.Cell(r, 3).Value = boq.Unit;
            ws.Cell(r, 4).Value = boq.Quantity;
            ws.Cell(r, 5).Value = boq.LaborUnitPrice;
            ws.Cell(r, 6).Value = boq.MaterialUnitPrice;
            ws.Cell(r, 7).Value = boq.MachineUnitPrice;
            ws.Cell(r, 8).Value = boq.ManagementUnitPrice;
            ws.Cell(r, 9).Value = boq.ProfitUnitPrice + boq.RiskUnitPrice;
            ws.Cell(r, 10).Value = boq.ComprehensiveUnitPrice;
            ws.Range(r, 1, r, 10).Style.Font.Bold = true;
            ws.Range(r, 1, r, 10).Style.Fill.BackgroundColor = SectionTint;
            FormatMoneyCols(ws, r, 5, 10);
            StyleRowBorders(ws, r, 10);
            r++;

            foreach (var q in boq.QuotaItems)
            {
                ws.Cell(r, 1).Value = $"  {q.Code}";
                ws.Cell(r, 2).Value = $"  {q.Name} {q.ConversionNote}".TrimEnd();
                ws.Cell(r, 3).Value = q.Unit;
                ws.Cell(r, 4).Value = q.Quantity;
                ws.Cell(r, 5).Value = q.LaborUnitCost;
                ws.Cell(r, 6).Value = q.MaterialUnitCost;
                ws.Cell(r, 7).Value = q.MachineUnitCost;
                ws.Cell(r, 8).Value = q.ManagementUnitCost;
                ws.Cell(r, 9).Value = q.ProfitUnitCost + q.RiskUnitCost;
                ws.Cell(r, 10).Value = q.ComprehensiveUnitCost;
                FormatMoneyCols(ws, r, 5, 10);
                StyleRowBorders(ws, r, 10);
                r++;
            }
        }

        SetColumnWidths(ws, 18, 34, 10, 12, 13, 13, 13, 13, 13, 14);
    }

    private static void BuildMeasureSheet(IXLWorksheet ws, UnitProject unit)
    {
        WriteTitle(ws, $"措施项目清单与计价表 — {unit.Name}", 9);
        string[] headers = ["序号", "项目编码", "项目名称", "措施类别", "计算基数", "费率(%)", "工程量", "单价(元)", "合价(元)"];
        WriteTableHeaders(ws, 3, headers);

        int r = 4;
        foreach (var m in unit.MeasureItems.OrderBy(x => x.SortOrder))
        {
            ws.Cell(r, 1).Value = m.SortOrder;
            ws.Cell(r, 2).Value = m.Code;
            ws.Cell(r, 3).Value = m.Name;
            ws.Cell(r, 4).Value = m.MeasureKind == MeasureKind.UnitPrice ? "单价措施" : "总价措施";
            ws.Cell(r, 5).Value = m.MeasureKind == MeasureKind.LumpSum ? m.CalculationBaseExpression : "-";
            ws.Cell(r, 6).Value = m.MeasureKind == MeasureKind.LumpSum ? m.Rate : 0m;
            ws.Cell(r, 7).Value = m.MeasureKind == MeasureKind.UnitPrice ? m.Quantity : 1m;
            ws.Cell(r, 8).Value = m.MeasureKind == MeasureKind.UnitPrice ? m.UnitPrice : 0m;
            ws.Cell(r, 9).Value = m.TotalPrice;
            FormatMoneyCols(ws, r, 6, 9);
            StyleRowBorders(ws, r, 9);
            r++;
        }

        ws.Cell(r, 3).Value = "措施项目费合计";
        ws.Cell(r, 9).Value = unit.MeasureTotal;
        ws.Cell(r, 9).Style.NumberFormat.Format = "#,##0.00";
        ws.Range(r, 1, r, 9).Style.Font.Bold = true;
        StyleRowBorders(ws, r, 9);

        SetColumnWidths(ws, 8, 16, 30, 14, 16, 12, 12, 14, 16);
    }

    private static void BuildOtherSheet(IXLWorksheet ws, UnitProject unit)
    {
        WriteTitle(ws, $"其他项目清单与计价汇总表 — {unit.Name}", 8);
        string[] headers = ["序号", "编码", "项目名称", "类别", "单位", "数量", "单价(元)", "合价(元)"];
        WriteTableHeaders(ws, 3, headers);

        int r = 4;
        foreach (var o in unit.OtherItems.OrderBy(x => x.SortOrder))
        {
            ws.Cell(r, 1).Value = o.SortOrder;
            ws.Cell(r, 2).Value = o.Code;
            ws.Cell(r, 3).Value = o.Name;
            ws.Cell(r, 4).Value = o.Kind switch
            {
                OtherItemKind.ProvisionalSum => "暂列金额",
                OtherItemKind.ProvisionalEstimate => "专业工程暂估价",
                OtherItemKind.Daywork => "计日工",
                OtherItemKind.GeneralContractingFee => "总承包服务费",
                _ => o.Kind.ToString()
            };
            ws.Cell(r, 5).Value = o.Unit;
            ws.Cell(r, 6).Value = o.Quantity;
            ws.Cell(r, 7).Value = o.UnitPrice;
            ws.Cell(r, 8).Value = o.TotalPrice;
            FormatMoneyCols(ws, r, 7, 8);
            StyleRowBorders(ws, r, 8);
            r++;
        }

        ws.Cell(r, 3).Value = "其他项目费合计";
        ws.Cell(r, 8).Value = unit.OtherTotal;
        ws.Cell(r, 8).Style.NumberFormat.Format = "#,##0.00";
        ws.Range(r, 1, r, 8).Style.Font.Bold = true;
        StyleRowBorders(ws, r, 8);

        SetColumnWidths(ws, 8, 14, 30, 18, 10, 12, 16, 18);
    }

    private static void BuildResourceSummarySheet(IXLWorksheet ws, UnitProject unit)
    {
        WriteTitle(ws, $"主要材料及人工机械汇总表 — {unit.Name}", 10);
        string[] headers = ["编码", "名称", "规格型号", "类别", "单位", "总用量", "基期单价", "市场单价", "市场合价", "价差(元)"];
        WriteTableHeaders(ws, 3, headers);

        int r = 4;
        foreach (var res in unit.ResourceSummaries)
        {
            ws.Cell(r, 1).Value = res.ResourceCode;
            ws.Cell(r, 2).Value = res.Name;
            ws.Cell(r, 3).Value = res.Spec;
            ws.Cell(r, 4).Value = res.Category switch
            {
                ResourceCategory.Labor => "人工",
                ResourceCategory.Material => "材料",
                ResourceCategory.MainMaterial => "主材",
                ResourceCategory.Machine => "机械",
                _ => res.Category.ToString()
            };
            ws.Cell(r, 5).Value = res.Unit;
            ws.Cell(r, 6).Value = res.TotalQuantity;
            ws.Cell(r, 6).Style.NumberFormat.Format = "#,##0.####";
            ws.Cell(r, 7).Value = res.BasePrice;
            ws.Cell(r, 8).Value = res.MarketPrice;
            ws.Cell(r, 9).Value = res.MarketTotal;
            ws.Cell(r, 10).Value = res.PriceDiff;
            FormatMoneyCols(ws, r, 7, 10);
            StyleRowBorders(ws, r, 10);
            r++;
        }

        ws.Cell(r, 2).Value = "人材机市场合价总计";
        ws.Cell(r, 9).Value = unit.ResourceSummaries.Sum(x => x.MarketTotal);
        ws.Cell(r, 10).Value = unit.ResourceSummaries.Sum(x => x.PriceDiff);
        FormatMoneyCols(ws, r, 9, 10);
        ws.Range(r, 1, r, 10).Style.Font.Bold = true;
        StyleRowBorders(ws, r, 10);

        SetColumnWidths(ws, 14, 24, 22, 10, 10, 14, 13, 13, 16, 15);
    }

    private static void WriteTitle(IXLWorksheet ws, string title, int colSpan)
    {
        var range = ws.Range(1, 1, 1, colSpan);
        range.Merge();
        range.Value = title;
        range.Style.Font.Bold = true;
        range.Style.Font.FontSize = 14;
        range.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
        range.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
        ws.Row(1).Height = 28;
    }

    private static void WriteTableHeaders(IXLWorksheet ws, int row, string[] headers)
    {
        for (int i = 0; i < headers.Length; i++)
        {
            var cell = ws.Cell(row, i + 1);
            cell.Value = headers[i];
            cell.Style.Font.Bold = true;
            cell.Style.Font.FontColor = XLColor.White;
            cell.Style.Fill.BackgroundColor = NavyHeader;
            cell.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
            cell.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
        }
        ws.Row(row).Height = 22;
        StyleRowBorders(ws, row, headers.Length);
    }

    private static void FormatMoneyCols(IXLWorksheet ws, int row, int fromCol, int toCol)
    {
        for (int c = fromCol; c <= toCol; c++)
            ws.Cell(row, c).Style.NumberFormat.Format = "#,##0.00";
    }

    private static void StyleRowBorders(IXLWorksheet ws, int row, int colCount)
    {
        var rng = ws.Range(row, 1, row, colCount);
        rng.Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
        rng.Style.Border.InsideBorder = XLBorderStyleValues.Thin;
        rng.Style.Border.OutsideBorderColor = BorderGray;
        rng.Style.Border.InsideBorderColor = BorderGray;
    }

    private static void SetColumnWidths(IXLWorksheet ws, params double[] widths)
    {
        for (int i = 0; i < widths.Length; i++)
            ws.Column(i + 1).Width = widths[i];
    }
}

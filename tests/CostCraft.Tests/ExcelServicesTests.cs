using ClosedXML.Excel;
using CostCraft.Engine.Presets;
using CostCraft.Persistence.Excel;

namespace CostCraft.Tests;

public sealed class ExcelServicesTests
{
    [Fact]
    public void ExportUnitProjectReport_CreatesSixFormattedSheetsWithCorrectTotals()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "CostCraftExcel_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        var xlsxPath = Path.Combine(tempDir, "report.xlsx");

        try
        {
            var project = SampleDataFactory.CreateSampleProject();
            var unit = project.SingleProjects[0].UnitProjects[0];

            ExcelReportService.ExportUnitProjectReport(project, unit, xlsxPath);
            Assert.True(File.Exists(xlsxPath));

            using var wb = new XLWorkbook(xlsxPath);
            Assert.Equal(6, wb.Worksheets.Count);
            Assert.True(wb.Worksheets.Contains("单位工程造价汇总表"));
            Assert.True(wb.Worksheets.Contains("分部分项工程量清单计价表"));
            Assert.True(wb.Worksheets.Contains("综合单价分析表"));
            Assert.True(wb.Worksheets.Contains("措施项目清单计价表"));
            Assert.True(wb.Worksheets.Contains("其他项目清单计价表"));
            Assert.True(wb.Worksheets.Contains("人材机汇总表"));

            var summarySheet = wb.Worksheet("单位工程造价汇总表");
            var f7Row = 5 + unit.FeeProgramRows.Count;
            Assert.Equal("F7", summarySheet.Cell(f7Row, 2).GetString());
            var f7Amount = summarySheet.Cell(f7Row, 6).GetDouble();
            Assert.Equal((double)unit.TotalCost, f7Amount, 2);
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, true);
        }
    }

    [Fact]
    public void ExportAndImportQuotaTemplate_RoundTripsCatalogEntries()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "CostCraftQuotaXlsx_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        var tplPath = Path.Combine(tempDir, "quota_tpl.xlsx");

        try
        {
            ExcelBoqService.ExportQuotaTemplate(tplPath);
            Assert.True(File.Exists(tplPath));

            var imported = ExcelBoqService.ImportQuotaCatalogFromExcel(tplPath, "测试库");
            Assert.Single(imported);
            Assert.Equal("QY-001", imported[0].Code);
            Assert.Equal(2, imported[0].Resources.Count);
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, true);
        }
    }

    [Fact]
    public void ImportBoqFromExcel_ParsesSectionHeadersAndItems()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "CostCraftBoqXlsx_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        var boqPath = Path.Combine(tempDir, "boq.xlsx");

        try
        {
            using (var wb = new XLWorkbook())
            {
                var ws = wb.Worksheets.Add("清单");
                ws.Cell(1, 1).Value = "项目编码";
                ws.Cell(1, 2).Value = "项目名称";
                ws.Cell(1, 3).Value = "项目特征";
                ws.Cell(1, 4).Value = "计量单位";
                ws.Cell(1, 5).Value = "工程量";

                ws.Cell(2, 1).Value = "0101";
                ws.Cell(2, 2).Value = "土石方分部";

                ws.Cell(3, 1).Value = "010101001001";
                ws.Cell(3, 2).Value = "平整场地";
                ws.Cell(3, 3).Value = "1.土壤类别:三类土";
                ws.Cell(3, 4).Value = "m2";
                ws.Cell(3, 5).Value = 580.5m;

                wb.SaveAs(boqPath);
            }

            var items = ExcelBoqService.ImportBoqFromExcel(boqPath);
            Assert.Equal(2, items.Count);
            Assert.True(items[0].IsSectionHeader);
            Assert.False(items[1].IsSectionHeader);
            Assert.Equal("010101001001", items[1].Code);
            Assert.Equal(580.5m, items[1].Quantity);
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, true);
        }
    }

    [Fact]
    public void ImportPricingWorkbook_ReadsBoqAndQuotaFromPricingSheetAlone()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".xlsx");
        try
        {
            using (var wb = new XLWorkbook())
            {
                var sheet = wb.Worksheets.Add("04_分部分项组价");
                sheet.Cell(1, 1).Value = "层级";
                sheet.Cell(2, 1).Value = "分项清单";
                sheet.Cell(2, 3).Value = "010101001001";
                sheet.Cell(2, 4).Value = "示例清单";
                sheet.Cell(2, 6).Value = "m3";
                sheet.Cell(2, 7).Value = 12.5;
                sheet.Cell(3, 1).Value = "定额";
                sheet.Cell(3, 3).Value = "TEST-01";
                sheet.Cell(3, 4).Value = "示例定额";
                sheet.Cell(3, 6).Value = "10m3";
                sheet.Cell(3, 7).Value = 1.25;
                sheet.Cell(3, 8).Value = 100;
                wb.SaveAs(path);
            }

            var result = ExcelPricingImporter.ImportWorkbook(path);
            Assert.Equal(1, result.ImportedBoqCount);
            Assert.Equal(1, result.ImportedQuotaCount);
            var unit = Assert.Single(Assert.Single(result.Project.SingleProjects).UnitProjects);
            var item = Assert.Single(unit.BoqItems);
            Assert.Equal(12.5m, item.Quantity);
            Assert.Equal(1.25m, Assert.Single(item.QuotaItems).Quantity);
        }
        finally
        {
            File.Delete(path);
        }
    }
}

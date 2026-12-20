using System.Globalization;
using ClosedXML.Excel;
using CostCraft.Domain.Enums;
using CostCraft.Domain.Models;

namespace CostCraft.Persistence.Excel;

/// <summary>
/// Handles Excel (.xlsx) import for Bills of Quantities (BOQ) and enterprise/custom Quota Catalogs.
/// </summary>
public static class ExcelBoqService
{
    public static List<BoqItem> ImportBoqFromExcel(string xlsxPath)
    {
        if (!File.Exists(xlsxPath))
            throw new FileNotFoundException("未找到 Excel 文件", xlsxPath);

        using var wb = new XLWorkbook(xlsxPath);
        var ws = wb.Worksheets.FirstOrDefault()
                 ?? throw new InvalidDataException("Excel 工作簿没有任何工作表");

        var range = ws.RangeUsed();
        if (range is null)
            return new List<BoqItem>();

        var firstRow = range.FirstRow().RowNumber();
        var lastRow = range.LastRow().RowNumber();
        var firstCol = range.FirstColumn().ColumnNumber();
        var lastCol = range.LastColumn().ColumnNumber();

        int headerRow = firstRow;
        int codeCol = -1, nameCol = -1, featureCol = -1, unitCol = -1, qtyCol = -1;

        for (int r = firstRow; r <= Math.Min(firstRow + 10, lastRow); r++)
        {
            for (int c = firstCol; c <= lastCol; c++)
            {
                var text = ws.Cell(r, c).GetString().Trim();
                if (Matches(text, "项目编码", "清单编码", "编码", "Code")) codeCol = c;
                else if (Matches(text, "项目名称", "清单名称", "名称", "Name")) nameCol = c;
                else if (Matches(text, "项目特征", "项目特征描述", "特征描述", "Feature")) featureCol = c;
                else if (Matches(text, "计量单位", "单位", "Unit")) unitCol = c;
                else if (Matches(text, "工程量", "数量", "Quantity")) qtyCol = c;
            }

            if (nameCol > 0)
            {
                headerRow = r;
                break;
            }
        }

        // Fallback positional columns if no standard headers found
        if (nameCol < 0)
        {
            headerRow = firstRow - 1;
            codeCol = firstCol;
            nameCol = firstCol + 1;
            featureCol = firstCol + 2;
            unitCol = firstCol + 3;
            qtyCol = firstCol + 4;
        }

        var items = new List<BoqItem>();
        var sort = 0;

        for (int r = headerRow + 1; r <= lastRow; r++)
        {
            var code = codeCol > 0 ? ws.Cell(r, codeCol).GetString().Trim() : string.Empty;
            var name = nameCol > 0 ? ws.Cell(r, nameCol).GetString().Trim() : string.Empty;
            var feature = featureCol > 0 ? ws.Cell(r, featureCol).GetString().Trim() : string.Empty;
            var unit = unitCol > 0 ? ws.Cell(r, unitCol).GetString().Trim() : string.Empty;
            var qtyText = qtyCol > 0 ? ws.Cell(r, qtyCol).GetString().Trim() : string.Empty;

            if (string.IsNullOrWhiteSpace(code) && string.IsNullOrWhiteSpace(name))
                continue;
            if (name.Contains("合计", StringComparison.Ordinal) || code.Contains("合计", StringComparison.Ordinal))
                continue;

            decimal qty = 0m;
            if (qtyCol > 0 && ws.Cell(r, qtyCol).DataType == XLDataType.Number)
                qty = Convert.ToDecimal(ws.Cell(r, qtyCol).GetDouble(), CultureInfo.InvariantCulture);
            else if (!string.IsNullOrWhiteSpace(qtyText))
                decimal.TryParse(qtyText, NumberStyles.Any, CultureInfo.InvariantCulture, out qty);

            var isSection = string.IsNullOrWhiteSpace(unit) && qty == 0m;

            items.Add(new BoqItem
            {
                SortOrder = ++sort,
                IsSectionHeader = isSection,
                Code = code,
                Name = name,
                FeatureDescription = feature,
                Unit = isSection ? string.Empty : (string.IsNullOrWhiteSpace(unit) ? "项" : unit),
                Quantity = qty
            });
        }

        return items;
    }

    public static void ExportQuotaTemplate(string xlsxPath)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(xlsxPath));
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        using var wb = new XLWorkbook();

        var qSheet = wb.Worksheets.Add("定额目录");
        string[] qHeaders = ["专业", "定额编号", "定额名称", "定额单位", "取费基数", "管理费率%", "利润率%", "风险费率%"];
        for (int i = 0; i < qHeaders.Length; i++)
        {
            var cell = qSheet.Cell(1, i + 1);
            cell.Value = qHeaders[i];
            cell.Style.Font.Bold = true;
            cell.Style.Fill.BackgroundColor = XLColor.FromHtml("#1E3A5F");
            cell.Style.Font.FontColor = XLColor.White;
        }
        qSheet.Cell(2, 1).Value = "土建工程";
        qSheet.Cell(2, 2).Value = "QY-001";
        qSheet.Cell(2, 3).Value = "企业定额示例-C30现浇梁";
        qSheet.Cell(2, 4).Value = "10m3";
        qSheet.Cell(2, 5).Value = "人工费+机械费";
        qSheet.Cell(2, 6).Value = 15;
        qSheet.Cell(2, 7).Value = 8;
        qSheet.Cell(2, 8).Value = 0;

        qSheet.Column(1).Width = 14;
        qSheet.Column(2).Width = 16;
        qSheet.Column(3).Width = 34;
        qSheet.Column(4).Width = 12;
        qSheet.Column(5).Width = 18;
        qSheet.Column(6).Width = 12;
        qSheet.Column(7).Width = 12;
        qSheet.Column(8).Width = 12;

        var rSheet = wb.Worksheets.Add("工料机明细");
        string[] rHeaders = ["定额编号", "工料机编码", "名称", "规格型号", "类别", "单位", "消耗量", "基期单价", "市场单价"];
        for (int i = 0; i < rHeaders.Length; i++)
        {
            var cell = rSheet.Cell(1, i + 1);
            cell.Value = rHeaders[i];
            cell.Style.Font.Bold = true;
            cell.Style.Fill.BackgroundColor = XLColor.FromHtml("#1E3A5F");
            cell.Style.Font.FontColor = XLColor.White;
        }
        rSheet.Cell(2, 1).Value = "QY-001";
        rSheet.Cell(2, 2).Value = "RG-02";
        rSheet.Cell(2, 3).Value = "砼工";
        rSheet.Cell(2, 4).Value = "综合";
        rSheet.Cell(2, 5).Value = "人工";
        rSheet.Cell(2, 6).Value = "工日";
        rSheet.Cell(2, 7).Value = 11.8m;
        rSheet.Cell(2, 8).Value = 135m;
        rSheet.Cell(2, 9).Value = 165m;

        rSheet.Cell(3, 1).Value = "QY-001";
        rSheet.Cell(3, 2).Value = "ZC-C30";
        rSheet.Cell(3, 3).Value = "商品混凝土";
        rSheet.Cell(3, 4).Value = "C30 泵送";
        rSheet.Cell(3, 5).Value = "主材";
        rSheet.Cell(3, 6).Value = "m3";
        rSheet.Cell(3, 7).Value = 10.15m;
        rSheet.Cell(3, 8).Value = 395m;
        rSheet.Cell(3, 9).Value = 435m;

        for (int c = 1; c <= 9; c++)
            rSheet.Column(c).Width = c is 3 or 4 ? 22 : 14;

        wb.SaveAs(xlsxPath);
    }

    public static List<QuotaCatalogEntry> ImportQuotaCatalogFromExcel(string xlsxPath, string libraryName = "企业导入定额库")
    {
        if (!File.Exists(xlsxPath))
            throw new FileNotFoundException("未找到定额导入文件", xlsxPath);

        using var wb = new XLWorkbook(xlsxPath);
        var qSheet = wb.Worksheets.FirstOrDefault(w => w.Name.Contains("定额"))
                     ?? wb.Worksheets.FirstOrDefault()
                     ?? throw new InvalidDataException("Excel 文件中未找到定额工作表");

        var entries = new List<QuotaCatalogEntry>();
        var map = new Dictionary<string, QuotaCatalogEntry>(StringComparer.OrdinalIgnoreCase);

        var qRange = qSheet.RangeUsed();
        if (qRange is not null)
        {
            for (int r = qRange.FirstRow().RowNumber() + 1; r <= qRange.LastRow().RowNumber(); r++)
            {
                var specialty = qSheet.Cell(r, 1).GetString().Trim();
                var code = qSheet.Cell(r, 2).GetString().Trim();
                var name = qSheet.Cell(r, 3).GetString().Trim();
                var unit = qSheet.Cell(r, 4).GetString().Trim();
                if (string.IsNullOrWhiteSpace(code) || string.IsNullOrWhiteSpace(name))
                    continue;

                var feeBaseText = qSheet.Cell(r, 5).GetString().Trim();
                var entry = new QuotaCatalogEntry
                {
                    LibraryName = libraryName,
                    Specialty = string.IsNullOrWhiteSpace(specialty) ? "企业定额" : specialty,
                    Code = code,
                    Name = name,
                    Unit = string.IsNullOrWhiteSpace(unit) ? "10m3" : unit,
                    ManagementFeeBase = ParseFeeBase(feeBaseText),
                    DefaultManagementRate = ReadDec(qSheet.Cell(r, 6), 15m),
                    DefaultProfitRate = ReadDec(qSheet.Cell(r, 7), 8m),
                    DefaultRiskRate = ReadDec(qSheet.Cell(r, 8), 0m)
                };
                entries.Add(entry);
                map[code] = entry;
            }
        }

        var rSheet = wb.Worksheets.FirstOrDefault(w => w.Name.Contains("工料机") || w.Name.Contains("资源"));
        if (rSheet?.RangeUsed() is { } rRange)
        {
            for (int r = rRange.FirstRow().RowNumber() + 1; r <= rRange.LastRow().RowNumber(); r++)
            {
                var quotaCode = rSheet.Cell(r, 1).GetString().Trim();
                if (!map.TryGetValue(quotaCode, out var entry))
                    continue;

                var rCode = rSheet.Cell(r, 2).GetString().Trim();
                var rName = rSheet.Cell(r, 3).GetString().Trim();
                if (string.IsNullOrWhiteSpace(rName))
                    continue;

                entry.Resources.Add(new QuotaCatalogResource
                {
                    ResourceCode = string.IsNullOrWhiteSpace(rCode) ? $"RES-{r}" : rCode,
                    Name = rName,
                    Spec = rSheet.Cell(r, 4).GetString().Trim(),
                    Category = ParseResourceCategory(rSheet.Cell(r, 5).GetString().Trim()),
                    Unit = rSheet.Cell(r, 6).GetString().Trim(),
                    Consumption = ReadDec(rSheet.Cell(r, 7), 1m),
                    BasePrice = ReadDec(rSheet.Cell(r, 8), 0m),
                    MarketPrice = ReadDec(rSheet.Cell(r, 9), 0m)
                });
            }
        }

        return entries;
    }

    private static bool Matches(string text, params string[] candidates) =>
        candidates.Any(c => string.Equals(text, c, StringComparison.OrdinalIgnoreCase) ||
                            text.Contains(c, StringComparison.OrdinalIgnoreCase));

    private static ManagementFeeBase ParseFeeBase(string text)
    {
        if (text.Contains("人工+材料") || text.Contains("人+材+机") || text.Contains("直接费"))
            return ManagementFeeBase.DirectCost;
        if (text == "人工费" || text == "人工")
            return ManagementFeeBase.Labor;
        return ManagementFeeBase.LaborAndMachine;
    }

    private static ResourceCategory ParseResourceCategory(string text)
    {
        if (text.Contains("人工")) return ResourceCategory.Labor;
        if (text.Contains("主材")) return ResourceCategory.MainMaterial;
        if (text.Contains("机械")) return ResourceCategory.Machine;
        return ResourceCategory.Material;
    }

    private static decimal ReadDec(IXLCell cell, decimal fallback)
    {
        if (cell.DataType == XLDataType.Number)
            return Convert.ToDecimal(cell.GetDouble(), CultureInfo.InvariantCulture);
        var text = cell.GetString().Trim();
        return decimal.TryParse(text, NumberStyles.Any, CultureInfo.InvariantCulture, out var d) ? d : fallback;
    }
}

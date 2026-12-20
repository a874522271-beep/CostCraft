using CostCraft.Domain.Enums;
using CostCraft.Domain.Models;

namespace CostCraft.Engine.Presets;

/// <summary>
/// Creates standard GB/T 50500 fee program templates for 13清单 (GB50500-2013) and 24清单 (GB/T50500-2024).
/// </summary>
public static class FeeTemplateFactory
{
    public static bool IsGuangdongRegion(string? regionName) =>
        !string.IsNullOrWhiteSpace(regionName) &&
        regionName.Contains("广东", StringComparison.OrdinalIgnoreCase);

    public static List<FeeProgramRow> CreateFeeProgram(
        TaxMode taxMode,
        PricingStandardVersion standardVersion,
        string? regionName,
        decimal? customVatRate = null)
    {
        if (!IsGuangdongRegion(regionName))
            return CreateStandardFeeProgram(taxMode, standardVersion, customVatRate);

        var vatRate = customVatRate ?? (taxMode == TaxMode.General ? 9m : 3m);
        var vatName = taxMode == TaxMode.General ? "增值税销项税额" : "简易计税应纳增值税";

        var rows = new List<FeeProgramRow>
        {
            new()
            {
                SortOrder = 1,
                Code = "F1",
                Name = "分部分项工程费",
                Formula = "FBFX",
                Rate = null,
                IsSystemRow = true,
                Remark = "粤建市〔2019〕6号文：分部分项人工+材料+机具+管理费+利润"
            },
            new()
            {
                SortOrder = 2,
                Code = "F2",
                Name = "措施项目费（含绿色施工安全防护措施费）",
                Formula = "CSXM",
                Rate = null,
                IsSystemRow = true,
                Remark = "绿色施工安全防护措施费（不可竞争）及措施其他项目费"
            },
            new()
            {
                SortOrder = 3,
                Code = "F3",
                Name = "其他项目费",
                Formula = "QTXM",
                Rate = null,
                IsSystemRow = true,
                Remark = "暂列金额、暂估价、计日工、总承包服务费"
            }
        };

        var sort = 4;
        if (standardVersion == PricingStandardVersion.Gb2013)
        {
            rows.Add(new FeeProgramRow
            {
                SortOrder = sort++,
                Code = "F4",
                Name = "规费（已含于全费用人工费）",
                Formula = "0",
                Rate = 0m,
                IsSystemRow = true,
                Remark = "广东2018综合定额人工费为全费用人工，已含社保与公积金，不再重复计取规费"
            });
        }

        rows.Add(new FeeProgramRow
        {
            SortOrder = sort++,
            Code = "F5",
            Name = "不含税工程造价",
            Formula = "F1 + F2 + F3",
            Rate = null,
            IsSystemRow = true,
            Remark = "粤建市〔2019〕6号文：不含税工程造价 = F1 + F2 + F3"
        });
        rows.Add(new FeeProgramRow
        {
            SortOrder = sort++,
            Code = "F6",
            Name = vatName,
            Formula = "F5 * RATE / 100",
            Rate = vatRate,
            IsSystemRow = true,
            Remark = "粤建标函〔2019〕819号文：一般计税 9% / 简易计税 3%"
        });
        rows.Add(new FeeProgramRow
        {
            SortOrder = sort,
            Code = "F7",
            Name = "单位工程造价合计",
            Formula = "F5 + F6",
            Rate = null,
            IsSystemRow = true,
            Remark = "含税工程造价 = F5 + F6"
        });

        return rows;
    }

    public static List<FeeProgramRow> CreateStandardFeeProgram(TaxMode taxMode, decimal? customVatRate = null) =>
        CreateStandardFeeProgram(taxMode, PricingStandardVersion.Gb2013, customVatRate);

    public static List<FeeProgramRow> CreateStandardFeeProgram(
        TaxMode taxMode,
        PricingStandardVersion standardVersion,
        decimal? customVatRate = null)
    {
        var vatRate = customVatRate ?? (taxMode == TaxMode.General ? 9m : 3m);
        var vatName = taxMode == TaxMode.General ? "增值税销项税额" : "简易计税应纳增值税";

        if (standardVersion == PricingStandardVersion.Gb2024)
        {
            return
            [
                new FeeProgramRow
                {
                    SortOrder = 1,
                    Code = "F1",
                    Name = "分部分项工程费",
                    Formula = "FBFX",
                    Rate = null,
                    IsSystemRow = true,
                    Remark = "24清单分部分项工程费（含规费已并入综合单价/人工费）"
                },
                new FeeProgramRow
                {
                    SortOrder = 2,
                    Code = "F2",
                    Name = "措施项目费（含安全生产措施费）",
                    Formula = "CSXM",
                    Rate = null,
                    IsSystemRow = true,
                    Remark = "单价措施与总价措施合价"
                },
                new FeeProgramRow
                {
                    SortOrder = 3,
                    Code = "F3",
                    Name = "其他项目费",
                    Formula = "QTXM",
                    Rate = null,
                    IsSystemRow = true,
                    Remark = "暂列金额、专业工程暂估价、计日工、总包服务费"
                },
                new FeeProgramRow
                {
                    SortOrder = 4,
                    Code = "F5",
                    Name = "税前工程造价",
                    Formula = "F1 + F2 + F3",
                    Rate = null,
                    IsSystemRow = true,
                    Remark = "GB/T50500-2024 不再单列规费，税前造价 = F1+F2+F3"
                },
                new FeeProgramRow
                {
                    SortOrder = 5,
                    Code = "F6",
                    Name = vatName,
                    Formula = "F5 * RATE / 100",
                    Rate = vatRate,
                    IsSystemRow = true,
                    Remark = "按国家现行增值税税率计取"
                },
                new FeeProgramRow
                {
                    SortOrder = 6,
                    Code = "F7",
                    Name = "单位工程造价合计",
                    Formula = "F5 + F6",
                    Rate = null,
                    IsSystemRow = true,
                    Remark = "含税工程造价"
                }
            ];
        }

        return
        [
            new FeeProgramRow
            {
                SortOrder = 1,
                Code = "F1",
                Name = "分部分项工程费",
                Formula = "FBFX",
                Rate = null,
                IsSystemRow = true,
                Remark = "分部分项工程量清单合价"
            },
            new FeeProgramRow
            {
                SortOrder = 2,
                Code = "F2",
                Name = "措施项目费",
                Formula = "CSXM",
                Rate = null,
                IsSystemRow = true,
                Remark = "单价措施与总价措施合价"
            },
            new FeeProgramRow
            {
                SortOrder = 3,
                Code = "F3",
                Name = "其他项目费",
                Formula = "QTXM",
                Rate = null,
                IsSystemRow = true,
                Remark = "暂列金额、暂估价、计日工等"
            },
            new FeeProgramRow
            {
                SortOrder = 4,
                Code = "F4",
                Name = "规费",
                Formula = "FBFX_LABOR * RATE / 100",
                Rate = 18.5m,
                IsSystemRow = true,
                Remark = "13清单以分部分项人工费为基数计取（社保/公积金等）"
            },
            new FeeProgramRow
            {
                SortOrder = 5,
                Code = "F5",
                Name = "税前工程造价",
                Formula = "F1 + F2 + F3 + F4",
                Rate = null,
                IsSystemRow = true,
                Remark = "不含增值税可抵扣进项税额造价"
            },
            new FeeProgramRow
            {
                SortOrder = 6,
                Code = "F6",
                Name = vatName,
                Formula = "F5 * RATE / 100",
                Rate = vatRate,
                IsSystemRow = true,
                Remark = "按国家现行税率计取"
            },
            new FeeProgramRow
            {
                SortOrder = 7,
                Code = "F7",
                Name = "单位工程造价合计",
                Formula = "F5 + F6",
                Rate = null,
                IsSystemRow = true,
                Remark = "含税工程造价"
            }
        ];
    }
}

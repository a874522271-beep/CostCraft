using CostCraft.Domain.Enums;
using CostCraft.Domain.Models;

namespace CostCraft.Engine.Presets;

/// <summary>
/// 生成符合 GB/T 50500 清单规范的标准“其他项目”默认模板行。
/// </summary>
public static class OtherItemsTemplateFactory
{
    public static List<OtherItem> CreateStandardOtherItems()
    {
        return new List<OtherItem>
        {
            new()
            {
                SortOrder = 1,
                Code = "QT-01",
                Name = "暂列金额",
                Kind = OtherItemKind.ProvisionalSum,
                Unit = "项",
                Quantity = 1m,
                UnitPrice = 0m,
                Remark = "按招标文件或建设单位要求列计"
            },
            new()
            {
                SortOrder = 2,
                Code = "QT-02",
                Name = "材料及工程设备暂估价",
                Kind = OtherItemKind.ProvisionalEstimate,
                Unit = "项",
                Quantity = 1m,
                UnitPrice = 0m,
                Remark = "未计价材料及工程设备暂估单价合价"
            },
            new()
            {
                SortOrder = 3,
                Code = "QT-03",
                Name = "专业工程暂估价",
                Kind = OtherItemKind.ProvisionalEstimate,
                Unit = "项",
                Quantity = 1m,
                UnitPrice = 0m,
                Remark = "发包人暂估的专业分包工程金额"
            },
            new()
            {
                SortOrder = 4,
                Code = "QT-04",
                Name = "计日工",
                Kind = OtherItemKind.Daywork,
                Unit = "项",
                Quantity = 1m,
                UnitPrice = 0m,
                Remark = "零星人工、材料、机械台班计日工"
            },
            new()
            {
                SortOrder = 5,
                Code = "QT-05",
                Name = "总承包服务费",
                Kind = OtherItemKind.GeneralContractingFee,
                Unit = "项",
                Quantity = 1m,
                UnitPrice = 0m,
                Remark = "配合协调发包人分包工程及保管材料费"
            }
        };
    }
}

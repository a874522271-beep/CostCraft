using System.ComponentModel;

namespace CostCraft.Domain.Enums;

public enum TaxMode
{
    [Description("一般计税 (9%)")]
    General = 0,

    [Description("简易计税 (3%)")]
    Simplified = 1
}

public enum ResourceCategory
{
    [Description("人工")]
    Labor = 0,

    [Description("材料")]
    Material = 1,

    [Description("主材")]
    MainMaterial = 2,

    [Description("机械")]
    Machine = 3
}

public enum ManagementFeeBase
{
    [Description("人工费")]
    Labor = 0,

    [Description("人工费+机械费")]
    LaborAndMachine = 1,

    [Description("人+材+机")]
    DirectCost = 2,

    [Description("人机管(利按人才机管)")]
    LaborMachineMgmtAndFullCostProfit = 3
}

public enum MeasureKind
{
    [Description("单价措施")]
    UnitPrice = 0,

    [Description("总价措施")]
    LumpSum = 1
}

public enum OtherItemKind
{
    [Description("暂列金额")]
    ProvisionalSum = 0,

    [Description("专业工程暂估价")]
    ProvisionalEstimate = 1,

    [Description("计日工")]
    Daywork = 2,

    [Description("总承包服务费")]
    GeneralContractingFee = 3
}

public enum PricingStandardVersion
{
    [Description("13清单 (GB50500-2013)")]
    Gb2013 = 0,

    [Description("24清单 (GB/T50500-2024)")]
    Gb2024 = 1
}

public enum ProjectCompilationType
{
    [Description("招标控制价")]
    BiddingControlPrice = 0,

    [Description("投标报价")]
    BidQuotation = 1,

    [Description("施工图预算")]
    Budget = 2,

    [Description("竣工结算")]
    Settlement = 3,

    [Description("造价审核")]
    Audit = 4
}

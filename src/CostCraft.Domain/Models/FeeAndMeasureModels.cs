using CostCraft.Domain.Enums;

namespace CostCraft.Domain.Models;

public sealed class MeasureItem
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public int SortOrder { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public MeasureKind MeasureKind { get; set; } = MeasureKind.LumpSum;
    public string CalculationBaseExpression { get; set; } = "FBFX_LM";
    public decimal Rate { get; set; }
    public string Unit { get; set; } = "项";
    public decimal Quantity { get; set; } = 1m;
    public decimal UnitPrice { get; set; }
    public decimal TotalPrice { get; set; }
    public bool IsNonCompetitive { get; set; }
    public string Remark { get; set; } = string.Empty;
}

public sealed class OtherItem
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public int SortOrder { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public OtherItemKind Kind { get; set; } = OtherItemKind.ProvisionalSum;
    public string Unit { get; set; } = "项";
    public decimal Quantity { get; set; } = 1m;
    public decimal UnitPrice { get; set; }
    public decimal TotalPrice { get; set; }
    public string Remark { get; set; } = string.Empty;
}

public sealed class FeeProgramRow
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public int SortOrder { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Formula { get; set; } = string.Empty;
    public decimal? Rate { get; set; }
    public decimal Amount { get; set; }
    public bool IsSystemRow { get; set; }
    public string Remark { get; set; } = string.Empty;
}

public sealed class ResourceSummaryRow
{
    public string ResourceCode { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Spec { get; set; } = string.Empty;
    public ResourceCategory Category { get; set; }
    public string Unit { get; set; } = string.Empty;
    public decimal TotalQuantity { get; set; }
    public decimal BasePrice { get; set; }
    public decimal MarketPrice { get; set; }
    public decimal BaseTotal { get; set; }
    public decimal MarketTotal { get; set; }
    public decimal PriceDiff { get; set; }
    public int UsageCount { get; set; }
}

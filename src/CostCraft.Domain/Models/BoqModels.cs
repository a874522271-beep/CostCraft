using CostCraft.Domain.Enums;

namespace CostCraft.Domain.Models;

/// <summary>
/// Bill of Quantities (BOQ) item or section header in 分部分项工程.
/// </summary>
public sealed class BoqItem
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public int SortOrder { get; set; }
    public bool IsSectionHeader { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string FeatureDescription { get; set; } = string.Empty;
    public string Unit { get; set; } = "m3";
    public decimal Quantity { get; set; }

    public List<QuotaItem> QuotaItems { get; set; } = new();

    public decimal LaborUnitPrice { get; set; }
    public decimal MaterialUnitPrice { get; set; }
    public decimal MachineUnitPrice { get; set; }
    public decimal ManagementUnitPrice { get; set; }
    public decimal ProfitUnitPrice { get; set; }
    public decimal RiskUnitPrice { get; set; }
    public decimal ComprehensiveUnitPrice { get; set; }
    public decimal TotalPrice { get; set; }
}

/// <summary>
/// Attached quota sub-item (定额子目) under a BOQ item.
/// </summary>
public sealed class QuotaItem
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Code { get; set; } = string.Empty;
    public string BaseCode { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Unit { get; set; } = "10m3";
    public decimal Quantity { get; set; }
    public decimal AdjustmentFactor { get; set; } = 1m;
    public ManagementFeeBase ManagementFeeBase { get; set; } = ManagementFeeBase.LaborAndMachine;
    public decimal ManagementRate { get; set; } = 15m;
    public decimal ProfitRate { get; set; } = 8m;
    public decimal RiskRate { get; set; } = 0m;
    public string ConversionNote { get; set; } = string.Empty;

    public List<QuotaResourceLine> Resources { get; set; } = new();

    public decimal LaborUnitCost { get; set; }
    public decimal MaterialUnitCost { get; set; }
    public decimal MachineUnitCost { get; set; }
    public decimal ManagementUnitCost { get; set; }
    public decimal ProfitUnitCost { get; set; }
    public decimal RiskUnitCost { get; set; }
    public decimal ComprehensiveUnitCost { get; set; }
    public decimal TotalCost { get; set; }

    public string ResolveBaseCode()
    {
        if (!string.IsNullOrWhiteSpace(BaseCode))
            return BaseCode.Trim();
        var plusIdx = Code.IndexOf('+');
        return plusIdx > 0 ? Code[..plusIdx].Trim() : Code.Trim();
    }
}

/// <summary>
/// Labor/material/machine consumption line (工料机明细) inside a quota item.
/// </summary>
public sealed class QuotaResourceLine
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string ResourceCode { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Spec { get; set; } = string.Empty;
    public ResourceCategory Category { get; set; } = ResourceCategory.Material;
    public string Unit { get; set; } = string.Empty;
    public decimal Consumption { get; set; }
    public decimal BasePrice { get; set; }
    public decimal MarketPrice { get; set; }

    public decimal TotalQuantity { get; set; }
    public decimal BaseTotal { get; set; }
    public decimal MarketTotal { get; set; }
    public decimal PriceDiff { get; set; }
}

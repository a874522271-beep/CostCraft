using CostCraft.Domain.Enums;

namespace CostCraft.Domain.Models;

public sealed class QuotaCatalogEntry
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string LibraryName { get; set; } = "通用参考定额库";
    public string Specialty { get; set; } = "土建工程";
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Unit { get; set; } = "10m3";
    public ManagementFeeBase ManagementFeeBase { get; set; } = ManagementFeeBase.LaborAndMachine;
    public decimal DefaultManagementRate { get; set; } = 15m;
    public decimal DefaultProfitRate { get; set; } = 8m;
    public decimal DefaultRiskRate { get; set; } = 0m;

    public List<QuotaCatalogResource> Resources { get; set; } = new();
}

public sealed class QuotaCatalogResource
{
    public string ResourceCode { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Spec { get; set; } = string.Empty;
    public ResourceCategory Category { get; set; } = ResourceCategory.Material;
    public string Unit { get; set; } = string.Empty;
    public decimal Consumption { get; set; }
    public decimal BasePrice { get; set; }
    public decimal MarketPrice { get; set; }
}

/// <summary>
/// Distinct labor/material/machine resource entry from catalog or Guangdong 2018 resource pool.
/// </summary>
public sealed class CatalogResourceEntry
{
    public string ResourceCode { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Spec { get; set; } = string.Empty;
    public ResourceCategory Category { get; set; } = ResourceCategory.Material;
    public string Unit { get; set; } = string.Empty;
    public decimal BasePrice { get; set; }
    public decimal MarketPrice { get; set; }
    public int UsageCount { get; set; }
}

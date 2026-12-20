namespace CostCraft.Domain.Models;

/// <summary>
/// Root project model representing a construction cost project (.cost).
/// Hierarchy: CostProject -> SingleProject -> UnitProject -> Five Cost Modules.
/// </summary>
public sealed class CostProject
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Code { get; set; } = "GC-001";
    public string Name { get; set; } = "新建工程项目";
    public string StandardName { get; set; } = "GB/T 50500-2024 建设工程工程量清单计价标准";
    public Enums.PricingStandardVersion StandardVersion { get; set; } = Enums.PricingStandardVersion.Gb2024;
    public Enums.ProjectCompilationType CompilationType { get; set; } = Enums.ProjectCompilationType.BiddingControlPrice;
    public string RegionName { get; set; } = "国家标准（通用）";
    public string OwnerUnit { get; set; } = string.Empty;
    public string PreparingUnit { get; set; } = string.Empty;
    public Enums.TaxMode TaxMode { get; set; } = Enums.TaxMode.General;
    public decimal VatRate { get; set; } = 9m;
    public decimal BuildingArea { get; set; } = 1000m;
    public string PreparedBy { get; set; } = "造价工程师";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    public List<SingleProject> SingleProjects { get; set; } = new();

    public decimal TotalCost { get; set; }
    public decimal UnitAreaCost { get; set; }
}

public sealed class SingleProject
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Code { get; set; } = "DX-01";
    public string Name { get; set; } = "1#楼单项工程";
    public int SortOrder { get; set; }
    public decimal BuildingArea { get; set; } = 1000m;

    public List<UnitProject> UnitProjects { get; set; } = new();

    public decimal TotalCost { get; set; }
    public decimal UnitAreaCost { get; set; }
}

public sealed class UnitProject
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Code { get; set; } = "DW-01";
    public string Name { get; set; } = "建筑与装饰工程";
    public string Specialty { get; set; } = "土建工程";
    public int SortOrder { get; set; }
    public decimal BuildingArea { get; set; } = 1000m;

    public List<BoqItem> BoqItems { get; set; } = new();
    public List<MeasureItem> MeasureItems { get; set; } = new();
    public List<OtherItem> OtherItems { get; set; } = new();
    public List<FeeProgramRow> FeeProgramRows { get; set; } = new();

    public decimal BoqTotal { get; set; }
    public decimal MeasureTotal { get; set; }
    public decimal OtherTotal { get; set; }
    public decimal RegulatoryFeeTotal { get; set; }
    public decimal PreTaxTotal { get; set; }
    public decimal TaxTotal { get; set; }
    public decimal TotalCost { get; set; }
    public decimal UnitAreaCost { get; set; }

    public List<ResourceSummaryRow> ResourceSummaries { get; set; } = new();
}

namespace CostCraft.Domain.Models;

/// <summary>
/// Standard BOQ item catalog entry from GB50500-2013 (13清单) or GB/T50854-2024 (24清单).
/// </summary>
public sealed class StandardBoqEntry
{
    public long Id { get; set; }
    public string StandardVersion { get; set; } = "24清单";
    public string Specialty { get; set; } = "房屋建筑与装饰工程";
    public string AppendixCode { get; set; } = string.Empty;
    public string ChapterName { get; set; } = string.Empty;
    public string SectionName { get; set; } = string.Empty;
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string FeatureTemplate { get; set; } = string.Empty;
    public string Unit { get; set; } = string.Empty;
    public string CalcRule { get; set; } = string.Empty;
    public string WorkContent { get; set; } = string.Empty;

    public string DisplayBadge => StandardVersion == "13清单" ? "清-13" : "清-24";
}

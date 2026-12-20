using CostCraft.Domain.Models;

namespace CostCraft.App.ViewModels;

public sealed class QuickSuggestionItem
{
    public bool IsBoq { get; init; }
    public string Badge { get; init; } = string.Empty;
    public string Code { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string Unit { get; init; } = string.Empty;
    public string Extra { get; init; } = string.Empty;
    public StandardBoqEntry? BoqEntry { get; init; }
    public QuotaCatalogEntry? QuotaEntry { get; init; }

    public string DisplayLine => $"[{Badge}] {Code}  {Name} ({Unit})";
}

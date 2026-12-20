using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CostCraft.Domain.Models;

namespace CostCraft.App.ViewModels;

public enum PricingRowKind
{
    Section = 0,
    Boq = 1,
    Quota = 2
}

/// <summary>
/// Unified hierarchical display row for 分部分项 DataGrid:
/// renders Section (部) -> BOQ (清/借项) -> Quota (定/换) inline with collapse/expand support.
/// Edits on Code, Name, FeatureDescription, Unit, Quantity write directly to underlying Domain objects.
/// </summary>
public sealed class PricingGridRow : ObservableObject
{
    public PricingRowKind RowKind { get; init; }
    public int RowIndex { get; init; }
    public BoqItem? BoqItem { get; init; }
    public QuotaItem? QuotaItem { get; init; }
    public BoqItem? ParentBoq { get; init; }
    public BoqItem? ParentSection { get; init; }

    public bool IsSection => RowKind == PricingRowKind.Section;
    public bool IsBoq => RowKind == PricingRowKind.Boq;
    public bool IsQuota => RowKind == PricingRowKind.Quota;

    public string RowKindKey => RowKind switch
    {
        PricingRowKind.Section => "Section",
        PricingRowKind.Boq => "Boq",
        _ => "Quota"
    };

    public bool IsExpanded { get; set; } = true;
    public bool HasToggle => IsSection || (IsBoq && (BoqItem?.QuotaItems.Count ?? 0) > 0);
    public string ToggleSymbol => IsExpanded ? "−" : "+";

    public Thickness IndentMargin => RowKind switch
    {
        PricingRowKind.Section => new Thickness(0, 0, 4, 0),
        PricingRowKind.Boq => new Thickness(8, 0, 4, 0),
        _ => new Thickness(24, 0, 4, 0)
    };

    public bool IsConverted => IsQuota && QuotaItem is not null && !string.IsNullOrWhiteSpace(QuotaItem.ConversionNote);

    public string Badge => RowKind switch
    {
        PricingRowKind.Section => "部",
        PricingRowKind.Boq => "清",
        _ => IsConverted ? "换" : "定"
    };

    public bool IsCodeEditable => !IsQuota; // Quota base/composite codes are usually switched via query or standard conversion
    public bool IsFeatureEditable => IsBoq;
    public bool IsQuantityEditable => !IsSection;

    public string Code
    {
        get => RowKind switch
        {
            PricingRowKind.Quota => QuotaItem?.Code ?? string.Empty,
            _ => BoqItem?.Code ?? string.Empty
        };
        set
        {
            if (RowKind == PricingRowKind.Quota && QuotaItem is not null)
            {
                QuotaItem.Code = value;
            }
            else if (BoqItem is not null)
            {
                BoqItem.Code = value;
            }
            OnPropertyChanged();
        }
    }

    public string Name
    {
        get => RowKind switch
        {
            PricingRowKind.Quota => QuotaItem?.Name ?? string.Empty,
            _ => BoqItem?.Name ?? string.Empty
        };
        set
        {
            if (RowKind == PricingRowKind.Quota && QuotaItem is not null)
            {
                QuotaItem.Name = value;
            }
            else if (BoqItem is not null)
            {
                BoqItem.Name = value;
            }
            OnPropertyChanged();
        }
    }

    public string FeatureDescription
    {
        get => RowKind == PricingRowKind.Boq ? (BoqItem?.FeatureDescription ?? string.Empty) : string.Empty;
        set
        {
            if (RowKind == PricingRowKind.Boq && BoqItem is not null)
            {
                BoqItem.FeatureDescription = value;
                OnPropertyChanged();
            }
        }
    }

    public string Unit
    {
        get => RowKind switch
        {
            PricingRowKind.Quota => QuotaItem?.Unit ?? string.Empty,
            PricingRowKind.Boq => BoqItem?.Unit ?? string.Empty,
            _ => string.Empty
        };
        set
        {
            if (RowKind == PricingRowKind.Quota && QuotaItem is not null)
                QuotaItem.Unit = value;
            else if (RowKind == PricingRowKind.Boq && BoqItem is not null)
                BoqItem.Unit = value;
            OnPropertyChanged();
        }
    }

    public decimal? Quantity
    {
        get => RowKind switch
        {
            PricingRowKind.Quota => QuotaItem?.Quantity,
            PricingRowKind.Boq => BoqItem?.Quantity,
            _ => null
        };
        set
        {
            if (!value.HasValue) return;
            if (RowKind == PricingRowKind.Quota && QuotaItem is not null)
                QuotaItem.Quantity = value.Value;
            else if (RowKind == PricingRowKind.Boq && BoqItem is not null)
                BoqItem.Quantity = value.Value;
            OnPropertyChanged();
        }
    }

    public decimal? ComprehensiveUnitPrice => RowKind switch
    {
        PricingRowKind.Section => null,
        PricingRowKind.Boq => BoqItem?.ComprehensiveUnitPrice,
        _ => QuotaItem?.ComprehensiveUnitCost
    };

    public decimal TotalPrice => RowKind switch
    {
        PricingRowKind.Section => BoqItem?.TotalPrice ?? 0m,
        PricingRowKind.Boq => BoqItem?.TotalPrice ?? 0m,
        _ => QuotaItem?.TotalCost ?? 0m
    };

    public decimal? LaborUnitPrice => RowKind switch
    {
        PricingRowKind.Section => null,
        PricingRowKind.Boq => BoqItem?.LaborUnitPrice,
        _ => QuotaItem?.LaborUnitCost
    };

    public decimal? MaterialUnitPrice => RowKind switch
    {
        PricingRowKind.Section => null,
        PricingRowKind.Boq => BoqItem?.MaterialUnitPrice,
        _ => QuotaItem?.MaterialUnitCost
    };

    public decimal? MachineUnitPrice => RowKind switch
    {
        PricingRowKind.Section => null,
        PricingRowKind.Boq => BoqItem?.MachineUnitPrice,
        _ => QuotaItem?.MachineUnitCost
    };

    public decimal? ManagementUnitPrice => RowKind switch
    {
        PricingRowKind.Section => null,
        PricingRowKind.Boq => BoqItem?.ManagementUnitPrice,
        _ => QuotaItem?.ManagementUnitCost
    };

    public decimal? ProfitUnitPrice => RowKind switch
    {
        PricingRowKind.Section => null,
        PricingRowKind.Boq => BoqItem?.ProfitUnitPrice,
        _ => QuotaItem?.ProfitUnitCost
    };

    public string ConversionNote => IsQuota ? (QuotaItem?.ConversionNote ?? string.Empty) : string.Empty;
}

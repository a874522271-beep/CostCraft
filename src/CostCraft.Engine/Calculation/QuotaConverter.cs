using System.Globalization;
using System.Text.RegularExpressions;
using CostCraft.Domain.Enums;
using CostCraft.Domain.Math;
using CostCraft.Domain.Models;

namespace CostCraft.Engine.Calculation;

/// <summary>
/// Supports GCCP-style quota conversions: coefficient scaling and concrete/material grade replacement.
/// </summary>
public static partial class QuotaConverter
{
    public static decimal EstimateDefaultQuotaQty(decimal boqQty, string quotaUnit)
    {
        if (boqQty <= 0m) return 1m;
        var trimmed = (quotaUnit ?? string.Empty).Trim();
        var match = LeadingFactorRegex().Match(trimmed);
        if (match.Success && decimal.TryParse(match.Groups[1].Value, NumberStyles.Any, CultureInfo.InvariantCulture, out var factor) && factor > 0m)
            return CostMath.RoundQuantity(boqQty / factor);
        return CostMath.RoundQuantity(boqQty);
    }

    [GeneratedRegex(@"^(\d+(?:\.\d+)?)")]
    private static partial Regex LeadingFactorRegex();

    public static string ApplyCoefficientConversion(
        QuotaItem quota,
        decimal laborFactor,
        decimal materialFactor,
        decimal machineFactor,
        string? customNote = null)
    {
        ArgumentNullException.ThrowIfNull(quota);

        foreach (var res in quota.Resources)
        {
            var factor = res.Category switch
            {
                ResourceCategory.Labor => laborFactor,
                ResourceCategory.Material or ResourceCategory.MainMaterial => materialFactor,
                ResourceCategory.Machine => machineFactor,
                _ => 1m
            };

            if (factor > 0m && factor != 1m)
                res.Consumption = CostMath.RoundConsumption(res.Consumption * factor);
        }

        var parts = new List<string>();
        if (laborFactor != 1m) parts.Add($"人工×{laborFactor:0.##}");
        if (materialFactor != 1m) parts.Add($"材料×{materialFactor:0.##}");
        if (machineFactor != 1m) parts.Add($"机械×{machineFactor:0.##}");
        if (!string.IsNullOrWhiteSpace(customNote)) parts.Add(customNote.Trim());

        var summary = parts.Count > 0 ? $"[换: {string.Join(", ", parts)}]" : string.Empty;
        if (!string.IsNullOrEmpty(summary))
        {
            quota.ConversionNote = string.IsNullOrWhiteSpace(quota.ConversionNote)
                ? summary
                : $"{quota.ConversionNote} {summary}";
        }

        PricingEngine.RecalculateQuota(quota);
        return summary;
    }

    public static bool ReplaceMaterial(
        QuotaItem quota,
        string oldResourceCode,
        string newCode,
        string newName,
        string newSpec,
        decimal newMarketPrice,
        decimal? newConsumption = null)
    {
        ArgumentNullException.ThrowIfNull(quota);

        var target = quota.Resources.FirstOrDefault(r =>
            string.Equals(r.ResourceCode, oldResourceCode, StringComparison.OrdinalIgnoreCase));
        if (target is null)
            return false;

        var oldLabel = string.IsNullOrWhiteSpace(target.Spec) ? target.Name : $"{target.Name}({target.Spec})";
        var newLabel = string.IsNullOrWhiteSpace(newSpec) ? newName : $"{newName}({newSpec})";

        target.ResourceCode = newCode;
        target.Name = newName;
        target.Spec = newSpec;
        target.MarketPrice = newMarketPrice;
        if (newConsumption.HasValue && newConsumption.Value > 0m)
            target.Consumption = CostMath.RoundConsumption(newConsumption.Value);

        var summary = $"[换: {oldLabel}→{newLabel}]";
        quota.ConversionNote = string.IsNullOrWhiteSpace(quota.ConversionNote)
            ? summary
            : $"{quota.ConversionNote} {summary}";

        PricingEngine.RecalculateQuota(quota);
        return true;
    }

    public static QuotaItem CreateQuotaFromCatalog(QuotaCatalogEntry entry, decimal quantity)
    {
        var quota = new QuotaItem
        {
            Code = entry.Code,
            Name = entry.Name,
            Unit = entry.Unit,
            Quantity = CostMath.RoundQuantity(quantity),
            AdjustmentFactor = 1m,
            ManagementFeeBase = entry.ManagementFeeBase,
            ManagementRate = entry.DefaultManagementRate,
            ProfitRate = entry.DefaultProfitRate,
            RiskRate = entry.DefaultRiskRate,
            Resources = entry.Resources.Select(r => new QuotaResourceLine
            {
                ResourceCode = r.ResourceCode,
                Name = r.Name,
                Spec = r.Spec,
                Category = r.Category,
                Unit = r.Unit,
                Consumption = r.Consumption,
                BasePrice = r.BasePrice,
                MarketPrice = r.MarketPrice
            }).ToList()
        };

        PricingEngine.RecalculateQuota(quota);
        return quota;
    }
}

using System.Globalization;
using System.Text.RegularExpressions;
using CostCraft.Domain.Enums;
using CostCraft.Domain.Math;
using CostCraft.Domain.Models;

namespace CostCraft.Engine.Calculation;

public enum StandardConversionInputKind
{
    Number = 0,
    Choice = 1,
    ReadOnly = 2
}

public sealed class StandardConversionOption
{
    public string Key { get; set; } = string.Empty;
    public string Label { get; set; } = string.Empty;
    public StandardConversionInputKind InputKind { get; set; } = StandardConversionInputKind.Choice;
    public string CurrentValue { get; set; } = string.Empty;
    public List<string> Choices { get; set; } = new();
    public string Description { get; set; } = string.Empty;
}

public sealed class ResourceFactorRow
{
    public string CategoryKey { get; set; } = string.Empty;
    public string CategoryLabel { get; set; } = string.Empty;
    public decimal Factor { get; set; } = 1m;
}

public sealed class StandardConversionPlan
{
    public string QuotaCode { get; set; } = string.Empty;
    public string BaseQuotaCode { get; set; } = string.Empty;
    public string StepQuotaCode { get; set; } = string.Empty;
    public string StepQuotaName { get; set; } = string.Empty;
    public decimal BaseDistance { get; set; }
    public decimal StepSize { get; set; } = 1m;
    public string DistanceUnit { get; set; } = "km";
    public bool SupportsHaulDistance { get; set; }
    public bool SupportsConcreteGrade { get; set; }
    public bool SupportsMortarGrade { get; set; }
    public List<StandardConversionOption> Options { get; set; } = new();
    public List<ResourceFactorRow> FactorRows { get; set; } = new();
}

/// <summary>
/// GCCP 7.0 style Standard Quota Conversion Engine supporting:
/// - Haul distance step increment pairing (e.g., A1-19-69 + A1-19-70 * 17) + Guangdong 2018 &gt;30km * 0.65 rule
/// - Concrete strength grade replacement (C15..C60 / premixed)
/// - Mortar mix / strength replacement (M5..M20, 1:1..1:3)
/// - Guangdong 2018 official construction condition multipliers
/// - Resource category &amp; unit-price coefficient scaling without cumulative drift
/// </summary>
public static partial class StandardConversionService
{
    public const string CondNone = "无（标准定额）";
    public const string CondWetSoil = "挖湿土 (人工/机械 ×1.18)";
    public const string CondPileSoil = "桩间土方 (人工/机械 ×1.25)";
    public const string CondBasement = "洞内/地下室/暗室降效 (人工/机械 ×1.15)";
    public const string CondSmallBuilding = "建筑面积≤500m² (人工/机械 ×1.15)";
    public const string CondManualPile = "人工挖桩间土/挡土板 (人工 ×1.25)";

    public static readonly IReadOnlyList<string> ConcreteGrades =
        ["C15", "C20", "C25", "C30", "C35", "C40", "C45", "C50", "C55", "C60"];

    public static readonly IReadOnlyList<string> MortarGrades =
        ["M5", "M7.5", "M10", "M15", "M20", "1:1", "1:2", "1:2.5", "1:3"];

    public static readonly IReadOnlyList<string> GuangdongConditionChoices =
        [CondNone, CondWetSoil, CondPileSoil, CondBasement, CondSmallBuilding, CondManualPile];

    private static readonly Dictionary<string, decimal> DefaultConcreteReferencePrice = new(StringComparer.OrdinalIgnoreCase)
    {
        ["C15"] = 435m,
        ["C20"] = 455m,
        ["C25"] = 475m,
        ["C30"] = 495m,
        ["C35"] = 520m,
        ["C40"] = 550m,
        ["C45"] = 585m,
        ["C50"] = 625m,
        ["C55"] = 665m,
        ["C60"] = 710m
    };

    private static readonly Dictionary<string, decimal> DefaultMortarReferencePrice = new(StringComparer.OrdinalIgnoreCase)
    {
        ["M5"] = 229m,
        ["M7.5"] = 259m,
        ["M10"] = 285m,
        ["M15"] = 315m,
        ["M20"] = 350m,
        ["1:1"] = 365m,
        ["1:2"] = 327m,
        ["1:2.5"] = 309m,
        ["1:3"] = 292m
    };

    public static StandardConversionPlan DetectAvailableConversions(
        QuotaItem quota,
        QuotaCatalogEntry? baseEntry = null,
        QuotaCatalogEntry? stepEntry = null)
    {
        ArgumentNullException.ThrowIfNull(quota);

        var baseCode = quota.ResolveBaseCode();
        var plan = new StandardConversionPlan
        {
            QuotaCode = quota.Code,
            BaseQuotaCode = baseCode,
            FactorRows = CreateDefaultFactorRows(quota.AdjustmentFactor)
        };

        var sourceName = baseEntry?.Name ?? quota.Name;
        var baseDistMatch = BaseDistanceRegex().Match(sourceName);
        if (baseDistMatch.Success &&
            decimal.TryParse(baseDistMatch.Groups[1].Value, NumberStyles.Any, CultureInfo.InvariantCulture, out var baseDist))
        {
            var distUnit = baseDistMatch.Groups[2].Value.Equals("m", StringComparison.OrdinalIgnoreCase) ? "m" : "km";
            decimal stepSize = distUnit == "km" ? 1m : 50m;
            if (stepEntry is not null)
            {
                var stepMatch = StepIncrementRegex().Match(stepEntry.Name);
                if (stepMatch.Success &&
                    decimal.TryParse(stepMatch.Groups[1].Value, NumberStyles.Any, CultureInfo.InvariantCulture, out var parsedStep) &&
                    parsedStep > 0m)
                {
                    stepSize = parsedStep;
                }
            }

            if (stepEntry is not null || distUnit == "km")
            {
                plan.SupportsHaulDistance = true;
                plan.BaseDistance = baseDist;
                plan.DistanceUnit = distUnit;
                plan.StepSize = stepSize;
                plan.StepQuotaCode = stepEntry?.Code ?? string.Empty;
                plan.StepQuotaName = stepEntry?.Name ?? string.Empty;

                var currentDist = ExtractCurrentHaulDistance(quota) ?? baseDist;
                plan.Options.Add(new StandardConversionOption
                {
                    Key = "haul_distance",
                    Label = $"实际运距({distUnit})",
                    InputKind = StandardConversionInputKind.Number,
                    CurrentValue = currentDist.ToString("0.##", CultureInfo.InvariantCulture),
                    Description = stepEntry is not null
                        ? $"基础{baseDist:0.##}{distUnit}内 + {stepEntry.Code} ({stepEntry.Name})"
                        : $"基础运距{baseDist:0.##}{distUnit}内"
                });
            }
        }

        // Detect concrete grade resource
        var concreteLine = quota.Resources.FirstOrDefault(r =>
            r.Name.Contains("混凝土", StringComparison.Ordinal) || r.Name.Contains("砼", StringComparison.Ordinal));
        if (concreteLine is not null)
        {
            plan.SupportsConcreteGrade = true;
            var gradeMatch = ConcreteGradeRegex().Match(concreteLine.Name + " " + concreteLine.Spec);
            var currentGrade = gradeMatch.Success ? gradeMatch.Value.ToUpperInvariant() : "C30";
            plan.Options.Add(new StandardConversionOption
            {
                Key = "concrete_grade",
                Label = "混凝土强度等级",
                InputKind = StandardConversionInputKind.Choice,
                CurrentValue = currentGrade,
                Choices = ConcreteGrades.ToList(),
                Description = $"当前材料：{concreteLine.Name} {concreteLine.Spec}".Trim()
            });
        }

        // Detect mortar resource
        var mortarLine = quota.Resources.FirstOrDefault(r => r.Name.Contains("砂浆", StringComparison.Ordinal));
        if (mortarLine is not null)
        {
            plan.SupportsMortarGrade = true;
            var mortarMatch = MortarGradeRegex().Match(mortarLine.Name + " " + mortarLine.Spec);
            var currentMortar = mortarMatch.Success ? mortarMatch.Value.ToUpperInvariant() : "M7.5";
            plan.Options.Add(new StandardConversionOption
            {
                Key = "mortar_grade",
                Label = "砂浆标号/配合比",
                InputKind = StandardConversionInputKind.Choice,
                CurrentValue = currentMortar,
                Choices = MortarGrades.ToList(),
                Description = $"当前砂浆：{mortarLine.Name} {mortarLine.Spec}".Trim()
            });
        }

        // Always expose Guangdong 2018 official construction condition factor selector
        var activeCond = DetectConditionFromNote(quota.ConversionNote);
        plan.Options.Add(new StandardConversionOption
        {
            Key = "gd_condition",
            Label = "广东2018施工条件",
            InputKind = StandardConversionInputKind.Choice,
            CurrentValue = activeCond,
            Choices = GuangdongConditionChoices.ToList(),
            Description = "按广东省2018/2019定额章节规定自动调整人工/机械系数"
        });

        return plan;
    }

    public static List<ResourceFactorRow> CreateDefaultFactorRows(decimal unitPriceFactor = 1m) =>
    [
        new ResourceFactorRow { CategoryKey = "Labor", CategoryLabel = "人工", Factor = 1m },
        new ResourceFactorRow { CategoryKey = "Material", CategoryLabel = "材料", Factor = 1m },
        new ResourceFactorRow { CategoryKey = "Machine", CategoryLabel = "机械", Factor = 1m },
        new ResourceFactorRow { CategoryKey = "MainMaterial", CategoryLabel = "主材", Factor = 1m },
        new ResourceFactorRow { CategoryKey = "UnitPrice", CategoryLabel = "单价", Factor = unitPriceFactor > 0m ? unitPriceFactor : 1m }
    ];

    /// <summary>
    /// Applies GCCP-style haul distance conversion cleanly from catalog base + step increment entries
    /// (zero cumulative drift when re-applied multiple times).
    /// </summary>
    public static void ApplyHaulDistanceConversion(
        QuotaItem quota,
        QuotaCatalogEntry baseEntry,
        QuotaCatalogEntry? stepEntry,
        decimal actualDistance,
        bool applyGdOver30KmRule = true)
    {
        ArgumentNullException.ThrowIfNull(quota);
        ArgumentNullException.ThrowIfNull(baseEntry);

        var baseDistMatch = BaseDistanceRegex().Match(baseEntry.Name);
        var baseDist = baseDistMatch.Success &&
                       decimal.TryParse(baseDistMatch.Groups[1].Value, NumberStyles.Any, CultureInfo.InvariantCulture, out var parsedBase)
            ? parsedBase
            : 1m;
        var distUnit = baseDistMatch.Success && baseDistMatch.Groups[2].Value.Equals("m", StringComparison.OrdinalIgnoreCase)
            ? "m"
            : "km";

        decimal stepSize = distUnit == "km" ? 1m : 50m;
        if (stepEntry is not null)
        {
            var stepMatch = StepIncrementRegex().Match(stepEntry.Name);
            if (stepMatch.Success &&
                decimal.TryParse(stepMatch.Groups[1].Value, NumberStyles.Any, CultureInfo.InvariantCulture, out var parsedStep) &&
                parsedStep > 0m)
            {
                stepSize = parsedStep;
            }
        }

        // Preserve any existing market prices customized by the project keyed by ResourceCode
        var existingMarketPrices = quota.Resources
            .GroupBy(r => r.ResourceCode, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First().MarketPrice, StringComparer.OrdinalIgnoreCase);

        quota.BaseCode = baseEntry.Code;
        quota.ManagementFeeBase = baseEntry.ManagementFeeBase;
        quota.ManagementRate = baseEntry.DefaultManagementRate;
        quota.ProfitRate = baseEntry.DefaultProfitRate;
        quota.RiskRate = baseEntry.DefaultRiskRate;

        // Reset cleanly from catalog base resources
        quota.Resources = baseEntry.Resources.Select(r => new QuotaResourceLine
        {
            ResourceCode = r.ResourceCode,
            Name = r.Name,
            Spec = r.Spec,
            Category = r.Category,
            Unit = r.Unit,
            Consumption = r.Consumption,
            BasePrice = r.BasePrice,
            MarketPrice = existingMarketPrices.TryGetValue(r.ResourceCode, out var mp) ? mp : r.MarketPrice
        }).ToList();

        if (actualDistance <= baseDist || stepEntry is null)
        {
            quota.Code = baseEntry.Code;
            quota.Name = baseEntry.Name;
            quota.ConversionNote = RemoveHaulTag(quota.ConversionNote);
            PricingEngine.RecalculateQuota(quota);
            return;
        }

        decimal effectiveSteps;
        if (distUnit == "km" && applyGdOver30KmRule && actualDistance > 30m)
        {
            var normalExcess = Math.Max(0m, 30m - baseDist);
            var discountedExcess = (actualDistance - 30m) * 0.65m;
            effectiveSteps = CostMath.RoundQuantity((normalExcess + discountedExcess) / stepSize);
        }
        else
        {
            var excess = actualDistance - baseDist;
            effectiveSteps = excess % stepSize == 0m
                ? excess / stepSize
                : CostMath.RoundQuantity(Math.Ceiling(excess / stepSize));
        }

        foreach (var stepRes in stepEntry.Resources)
        {
            var addedConsumption = CostMath.RoundConsumption(stepRes.Consumption * effectiveSteps);
            var existing = quota.Resources.FirstOrDefault(r =>
                string.Equals(r.ResourceCode, stepRes.ResourceCode, StringComparison.OrdinalIgnoreCase));
            if (existing is not null)
            {
                existing.Consumption = CostMath.RoundConsumption(existing.Consumption + addedConsumption);
            }
            else
            {
                quota.Resources.Add(new QuotaResourceLine
                {
                    ResourceCode = stepRes.ResourceCode,
                    Name = stepRes.Name,
                    Spec = stepRes.Spec,
                    Category = stepRes.Category,
                    Unit = stepRes.Unit,
                    Consumption = addedConsumption,
                    BasePrice = stepRes.BasePrice,
                    MarketPrice = existingMarketPrices.TryGetValue(stepRes.ResourceCode, out var mp) ? mp : stepRes.MarketPrice
                });
            }
        }

        var stepStr = effectiveSteps.ToString("0.##", CultureInfo.InvariantCulture);
        var distStr = actualDistance.ToString("0.##", CultureInfo.InvariantCulture);
        quota.Code = $"{baseEntry.Code} + {stepEntry.Code} * {stepStr}";
        quota.Name = $"{baseEntry.Name}\n实际运距({distUnit}):{distStr}";

        var cleanedNote = RemoveHaulTag(quota.ConversionNote);
        var haulNote = $"[换: 实际运距({distUnit}):{distStr} ({baseEntry.Code}+{stepEntry.Code}*{stepStr})]";
        quota.ConversionNote = string.IsNullOrWhiteSpace(cleanedNote) ? haulNote : $"{cleanedNote} {haulNote}";

        PricingEngine.RecalculateQuota(quota);
    }

    public static bool ApplyConcreteOrMortarReplacement(
        QuotaItem quota,
        string targetGrade,
        IReadOnlyList<CatalogResourceEntry>? catalogCandidates = null)
    {
        ArgumentNullException.ThrowIfNull(quota);
        if (string.IsNullOrWhiteSpace(targetGrade)) return false;

        var normalized = targetGrade.Trim().ToUpperInvariant();
        var isConcrete = normalized.StartsWith('C');

        var target = isConcrete
            ? quota.Resources.FirstOrDefault(r => r.Name.Contains("混凝土", StringComparison.Ordinal) || r.Name.Contains("砼", StringComparison.Ordinal))
            : quota.Resources.FirstOrDefault(r => r.Name.Contains("砂浆", StringComparison.Ordinal));
        if (target is null)
            return false;

        var matchedCatalog = catalogCandidates?.FirstOrDefault(c =>
            (isConcrete ? (c.Name.Contains("混凝土", StringComparison.Ordinal) || c.Name.Contains("砼", StringComparison.Ordinal))
                        : c.Name.Contains("砂浆", StringComparison.Ordinal)) &&
            (c.Name.Contains(normalized, StringComparison.OrdinalIgnoreCase) ||
             c.Spec.Contains(normalized, StringComparison.OrdinalIgnoreCase)));

        var oldLabel = string.IsNullOrWhiteSpace(target.Spec) ? target.Name : $"{target.Name}({target.Spec})";

        if (matchedCatalog is not null)
        {
            target.ResourceCode = matchedCatalog.ResourceCode;
            target.Name = matchedCatalog.Name;
            target.Spec = matchedCatalog.Spec;
            target.BasePrice = matchedCatalog.BasePrice;
            target.MarketPrice = matchedCatalog.MarketPrice > 0m ? matchedCatalog.MarketPrice : matchedCatalog.BasePrice;
        }
        else
        {
            if (isConcrete)
            {
                if (ConcreteGradeRegex().IsMatch(target.Name))
                    target.Name = ConcreteGradeRegex().Replace(target.Name, normalized);
                else if (ConcreteGradeRegex().IsMatch(target.Spec))
                    target.Spec = ConcreteGradeRegex().Replace(target.Spec, normalized);
                else
                    target.Spec = string.IsNullOrWhiteSpace(target.Spec) ? normalized : $"{target.Spec} {normalized}";

                if (DefaultConcreteReferencePrice.TryGetValue(normalized, out var refPrice))
                    target.MarketPrice = refPrice;
            }
            else
            {
                if (MortarGradeRegex().IsMatch(target.Name))
                    target.Name = MortarGradeRegex().Replace(target.Name, normalized);
                else if (MortarGradeRegex().IsMatch(target.Spec))
                    target.Spec = MortarGradeRegex().Replace(target.Spec, normalized);
                else
                    target.Spec = string.IsNullOrWhiteSpace(target.Spec) ? normalized : $"{target.Spec} {normalized}";

                if (DefaultMortarReferencePrice.TryGetValue(normalized, out var refPrice))
                    target.MarketPrice = refPrice;
            }
        }

        var newLabel = string.IsNullOrWhiteSpace(target.Spec) ? target.Name : $"{target.Name}({target.Spec})";
        var note = $"[换: {oldLabel}→{newLabel}]";
        quota.ConversionNote = string.IsNullOrWhiteSpace(quota.ConversionNote)
            ? note
            : $"{quota.ConversionNote} {note}";

        PricingEngine.RecalculateQuota(quota);
        return true;
    }

    public static void ApplyGuangdongConditionFactor(QuotaItem quota, string conditionChoice, QuotaCatalogEntry? baseEntry = null)
    {
        ArgumentNullException.ThrowIfNull(quota);

        if (conditionChoice == CondNone)
        {
            if (baseEntry is not null)
                ResetToCatalogOriginal(quota, baseEntry);
            return;
        }

        decimal labor = 1m, material = 1m, machine = 1m;
        switch (conditionChoice)
        {
            case CondWetSoil:
                labor = 1.18m;
                machine = 1.18m;
                break;
            case CondPileSoil:
                labor = 1.25m;
                machine = 1.25m;
                break;
            case CondBasement:
            case CondSmallBuilding:
                labor = 1.15m;
                machine = 1.15m;
                break;
            case CondManualPile:
                labor = 1.25m;
                break;
        }

        ApplyCategoryFactors(quota, labor, material, machine, 1m, quota.AdjustmentFactor, conditionChoice);
    }

    public static string ApplyCategoryFactors(
        QuotaItem quota,
        decimal laborFactor,
        decimal materialFactor,
        decimal machineFactor,
        decimal mainMaterialFactor,
        decimal unitPriceFactor,
        string? customNote = null)
    {
        ArgumentNullException.ThrowIfNull(quota);

        foreach (var res in quota.Resources)
        {
            var factor = res.Category switch
            {
                ResourceCategory.Labor => laborFactor,
                ResourceCategory.Material => materialFactor,
                ResourceCategory.MainMaterial => mainMaterialFactor,
                ResourceCategory.Machine => machineFactor,
                _ => 1m
            };

            if (factor > 0m && factor != 1m)
                res.Consumption = CostMath.RoundConsumption(res.Consumption * factor);
        }

        if (unitPriceFactor > 0m && unitPriceFactor != quota.AdjustmentFactor)
            quota.AdjustmentFactor = unitPriceFactor;

        var parts = new List<string>();
        if (laborFactor != 1m) parts.Add($"人工×{laborFactor:0.##}");
        if (materialFactor != 1m) parts.Add($"材料×{materialFactor:0.##}");
        if (machineFactor != 1m) parts.Add($"机械×{machineFactor:0.##}");
        if (mainMaterialFactor != 1m) parts.Add($"主材×{mainMaterialFactor:0.##}");
        if (unitPriceFactor != 1m) parts.Add($"单价×{unitPriceFactor:0.##}");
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

    public static void ResetToCatalogOriginal(QuotaItem quota, QuotaCatalogEntry originalEntry)
    {
        ArgumentNullException.ThrowIfNull(quota);
        ArgumentNullException.ThrowIfNull(originalEntry);

        quota.BaseCode = originalEntry.Code;
        quota.Code = originalEntry.Code;
        quota.Name = originalEntry.Name;
        quota.Unit = originalEntry.Unit;
        quota.AdjustmentFactor = 1m;
        quota.ManagementFeeBase = originalEntry.ManagementFeeBase;
        quota.ManagementRate = originalEntry.DefaultManagementRate;
        quota.ProfitRate = originalEntry.DefaultProfitRate;
        quota.RiskRate = originalEntry.DefaultRiskRate;
        quota.ConversionNote = string.Empty;
        quota.Resources = originalEntry.Resources.Select(r => new QuotaResourceLine
        {
            ResourceCode = r.ResourceCode,
            Name = r.Name,
            Spec = r.Spec,
            Category = r.Category,
            Unit = r.Unit,
            Consumption = r.Consumption,
            BasePrice = r.BasePrice,
            MarketPrice = r.MarketPrice
        }).ToList();

        PricingEngine.RecalculateQuota(quota);
    }

    private static decimal? ExtractCurrentHaulDistance(QuotaItem quota)
    {
        var text = $"{quota.Name}\n{quota.ConversionNote}";
        var m = ActualDistRegex().Match(text);
        if (m.Success && decimal.TryParse(m.Groups[1].Value, NumberStyles.Any, CultureInfo.InvariantCulture, out var val))
            return val;
        return null;
    }

    private static string RemoveHaulTag(string note)
    {
        if (string.IsNullOrWhiteSpace(note)) return string.Empty;
        return HaulTagRegex().Replace(note, string.Empty).Trim();
    }

    private static string DetectConditionFromNote(string note)
    {
        if (string.IsNullOrWhiteSpace(note)) return CondNone;
        foreach (var c in GuangdongConditionChoices.Skip(1))
        {
            var shortName = c.Split(' ')[0];
            if (note.Contains(shortName, StringComparison.Ordinal))
                return c;
        }
        return CondNone;
    }

    [GeneratedRegex(@"(\d+(?:\.\d+)?)\s*(km|KM|m|M)内")]
    private static partial Regex BaseDistanceRegex();

    [GeneratedRegex(@"每增加?\s*(\d+(?:\.\d+)?)\s*(km|KM|m|M)")]
    private static partial Regex StepIncrementRegex();

    [GeneratedRegex(@"实际运距\((?:km|m)\)\s*[:：]\s*(\d+(?:\.\d+)?)", RegexOptions.IgnoreCase)]
    private static partial Regex ActualDistRegex();

    [GeneratedRegex(@"\[换:\s*实际运距\([^\)]+\)[^\]]*\]")]
    private static partial Regex HaulTagRegex();

    [GeneratedRegex(@"C(?:15|20|25|30|35|40|45|50|55|60)", RegexOptions.IgnoreCase)]
    private static partial Regex ConcreteGradeRegex();

    [GeneratedRegex(@"(?:M(?:5|7\.5|10|15|20)|1:1|1:2\.5|1:2|1:3)", RegexOptions.IgnoreCase)]
    private static partial Regex MortarGradeRegex();
}

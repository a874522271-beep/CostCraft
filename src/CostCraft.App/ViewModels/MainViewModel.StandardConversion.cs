using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CostCraft.Domain.Models;
using CostCraft.Engine.Calculation;

namespace CostCraft.App.ViewModels;

public sealed partial class StandardConversionOptionItem : ObservableObject
{
    public string Key { get; init; } = string.Empty;
    public string Label { get; init; } = string.Empty;
    public StandardConversionInputKind InputKind { get; init; }
    public bool IsNumberInput => InputKind == StandardConversionInputKind.Number;
    public bool IsChoiceInput => InputKind == StandardConversionInputKind.Choice;
    public IReadOnlyList<string> Choices { get; init; } = Array.Empty<string>();
    public string Description { get; init; } = string.Empty;

    [ObservableProperty] private string _value = string.Empty;
}

public sealed partial class ResourceFactorItem : ObservableObject
{
    public string CategoryKey { get; init; } = string.Empty;
    public string CategoryLabel { get; init; } = string.Empty;

    [ObservableProperty] private decimal _factor = 1m;
}

public partial class MainViewModel
{
    private StandardConversionPlan? _currentConversionPlan;
    private QuotaCatalogEntry? _currentBaseQuotaCatalogEntry;
    private QuotaCatalogEntry? _currentStepQuotaCatalogEntry;

    public ObservableCollection<StandardConversionOptionItem> StandardConversionOptions { get; } = new();
    public ObservableCollection<ResourceFactorItem> StandardFactorRows { get; } = new();

    [ObservableProperty] private string _standardConversionHint = "请选中一条定额子目以查看可用标准换算";
    [ObservableProperty] private string _quotaConversionDetailsText = "当前定额未进行标准换算";
    [ObservableProperty] private bool _hasSelectedQuotaForConversion;

    public void RefreshStandardConversionPanel()
    {
        StandardConversionOptions.Clear();
        StandardFactorRows.Clear();

        if (SelectedQuotaItem is null)
        {
            HasSelectedQuotaForConversion = false;
            StandardConversionHint = "请先在上方分部分项表中点击选中一条【定/换】定额子目";
            QuotaConversionDetailsText = "未选中定额子目";
            _currentConversionPlan = null;
            _currentBaseQuotaCatalogEntry = null;
            _currentStepQuotaCatalogEntry = null;
            return;
        }

        HasSelectedQuotaForConversion = true;
        var baseCode = SelectedQuotaItem.ResolveBaseCode();
        _currentBaseQuotaCatalogEntry = _catalogRepo.FindByCode(baseCode);
        _currentStepQuotaCatalogEntry = _catalogRepo.FindAdjacentStepQuota(baseCode, _currentBaseQuotaCatalogEntry?.Name ?? SelectedQuotaItem.Name);

        var plan = StandardConversionService.DetectAvailableConversions(
            SelectedQuotaItem,
            _currentBaseQuotaCatalogEntry,
            _currentStepQuotaCatalogEntry);
        _currentConversionPlan = plan;

        foreach (var opt in plan.Options)
        {
            StandardConversionOptions.Add(new StandardConversionOptionItem
            {
                Key = opt.Key,
                Label = opt.Label,
                InputKind = opt.InputKind,
                Choices = opt.Choices,
                Description = opt.Description,
                Value = opt.CurrentValue
            });
        }

        foreach (var f in plan.FactorRows)
        {
            StandardFactorRows.Add(new ResourceFactorItem
            {
                CategoryKey = f.CategoryKey,
                CategoryLabel = f.CategoryLabel,
                Factor = f.Factor
            });
        }

        StandardConversionHint = plan.SupportsHaulDistance && _currentStepQuotaCatalogEntry is not null
            ? $"支持运距自动增减换算：基础 {plan.BaseDistance:0.##}{plan.DistanceUnit}内 + {_currentStepQuotaCatalogEntry.Code} ({_currentStepQuotaCatalogEntry.Name})"
            : $"当前定额：[{SelectedQuotaItem.Code}] {SelectedQuotaItem.Name.Replace("\n", " ")}";

        QuotaConversionDetailsText = string.IsNullOrWhiteSpace(SelectedQuotaItem.ConversionNote)
            ? $"当前定额 {SelectedQuotaItem.Code} 为标准原始子目（未换算），综合单价：{SelectedQuotaItem.ComprehensiveUnitCost:N2} 元，调整系数：{SelectedQuotaItem.AdjustmentFactor:0.##}"
            : $"基础编码：{baseCode}  |  当前编码：{SelectedQuotaItem.Code}\n换算明细：{SelectedQuotaItem.ConversionNote}\n调整系数：{SelectedQuotaItem.AdjustmentFactor:0.##}  |  换算后综合单价：{SelectedQuotaItem.ComprehensiveUnitCost:N2} 元";
    }

    [RelayCommand]
    private void ApplyStandardConversionOption(StandardConversionOptionItem? targetOption)
    {
        if (SelectedQuotaItem is null) return;
        var opt = targetOption ?? StandardConversionOptions.FirstOrDefault();
        if (opt is null) return;

        RecordUndoPoint();

        if (opt.Key == "haul_distance")
        {
            if (!decimal.TryParse(opt.Value.Trim(), NumberStyles.Any, CultureInfo.InvariantCulture, out var actualDist) || actualDist < 0m)
            {
                MessageBox.Show("请输入有效的实际运距数字。", "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (_currentBaseQuotaCatalogEntry is null)
            {
                MessageBox.Show($"未在定额库中检索到基础定额 [{SelectedQuotaItem.ResolveBaseCode()}]，无法自动组合步距子目，可尝试右侧系数调整或高级换算。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            StandardConversionService.ApplyHaulDistanceConversion(
                SelectedQuotaItem,
                _currentBaseQuotaCatalogEntry,
                _currentStepQuotaCatalogEntry,
                actualDist,
                applyGdOver30KmRule: true);

            IsDirty = true;
            RecalculateInternal($"已应用运距标准换算：{SelectedQuotaItem.Code}");
            return;
        }

        if (opt.Key is "concrete_grade" or "mortar_grade")
        {
            var kw = opt.Key == "concrete_grade" ? "混凝土" : "砂浆";
            var candidates = _catalogRepo.SearchResources(kw, limit: 150);
            var ok = StandardConversionService.ApplyConcreteOrMortarReplacement(SelectedQuotaItem, opt.Value, candidates);
            if (ok)
            {
                IsDirty = true;
                RecalculateInternal($"已换算材料标号为 {opt.Value}");
            }
            return;
        }

        if (opt.Key == "gd_condition")
        {
            StandardConversionService.ApplyGuangdongConditionFactor(SelectedQuotaItem, opt.Value, _currentBaseQuotaCatalogEntry);
            IsDirty = true;
            RecalculateInternal($"已应用广东定额施工条件换算：{opt.Value}");
        }
    }

    [RelayCommand]
    private void ApplyStandardFactors()
    {
        if (SelectedQuotaItem is null) return;

        decimal GetFactor(string key) =>
            StandardFactorRows.FirstOrDefault(r => r.CategoryKey == key)?.Factor ?? 1m;

        var labor = GetFactor("Labor");
        var mat = GetFactor("Material");
        var mach = GetFactor("Machine");
        var mainMat = GetFactor("MainMaterial");
        var unitPrice = GetFactor("UnitPrice");

        if (labor <= 0m || mat <= 0m || mach <= 0m || mainMat <= 0m || unitPrice <= 0m)
        {
            MessageBox.Show("所有工料机调整系数均需大于 0。", "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        RecordUndoPoint();
        StandardConversionService.ApplyCategoryFactors(SelectedQuotaItem, labor, mat, mach, mainMat, unitPrice);
        IsDirty = true;
        RecalculateInternal($"已应用定额系数换算 [{SelectedQuotaItem.Code}]");
    }

    [RelayCommand]
    private void ResetQuotaConversion()
    {
        if (SelectedQuotaItem is null) return;
        var baseCode = SelectedQuotaItem.ResolveBaseCode();
        var original = _catalogRepo.FindByCode(baseCode);
        if (original is null)
        {
            MessageBox.Show($"未在定额库中找到原始定额 [{baseCode}]，无法自动还原。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        RecordUndoPoint();
        StandardConversionService.ResetToCatalogOriginal(SelectedQuotaItem, original);
        IsDirty = true;
        RecalculateInternal($"已还原为标准原始定额 [{original.Code}]");
    }
}

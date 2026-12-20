using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CostCraft.Domain.Models;
using CostCraft.Engine.Calculation;
using CostCraft.Persistence.Audit;
using CostCraft.Persistence.Excel;
using CostCraft.Persistence.Xml;
using Microsoft.Win32;

namespace CostCraft.App.ViewModels;

public partial class MainViewModel
{
    private CostProject? _auditBaselineProject;
    private XmlAuditReport? _lastQualityAuditReport;
    private ProjectComparisonReport? _lastComparisonReport;
    private ProjectCostIndicators? _lastCostIndicators;
    private readonly Dictionary<string, string> _auditReasonsByKey = new(StringComparer.OrdinalIgnoreCase);

    public ObservableCollection<XmlAuditFinding> AllAuditFindings { get; } = new();
    public ObservableCollection<XmlAuditFinding> FilteredAuditFindings { get; } = new();
    public ObservableCollection<UnitAuditComparisonRow> AuditUnitComparisonRows { get; } = new();
    public ObservableCollection<BoqAuditComparisonRow> AuditBoqComparisonRows { get; } = new();
    public ObservableCollection<SectionIndicatorRow> AuditSectionIndicators { get; } = new();
    public ObservableCollection<CostStructureRow> AuditCostStructureRows { get; } = new();

    public IReadOnlyList<string> AuditSeverityFilterOptions { get; } = ["全部", "错误(Error)", "警告(Warning)", "提示(Info)"];
    public IReadOnlyList<string> AuditComparisonFilterOptions { get; } = ["全部项目", "仅看差异项", "仅看审增(+)", "仅看审减(-)"];

    [ObservableProperty] private string _auditSeverityFilter = "全部";
    [ObservableProperty] private string _auditComparisonFilter = "全部项目";
    [ObservableProperty] private XmlAuditFinding? _selectedAuditFinding;
    [ObservableProperty] private BoqAuditComparisonRow? _selectedAuditComparisonRow;
    [ObservableProperty] private int _auditSubTabIndex;

    // Live quality KPI
    [ObservableProperty] private int _auditErrorCount;
    [ObservableProperty] private int _auditWarningCount;
    [ObservableProperty] private int _auditInfoCount;
    [ObservableProperty] private string _auditQualitySummaryText = "尚未执行体检，点击“立即体检当前工程”一键扫描算术勾稽、重复编码、漏项与不平衡报价风险。";

    // Comparison KPI
    [ObservableProperty] private bool _hasAuditBaseline;
    [ObservableProperty] private string _auditBaselineName = "未载入送审基准";
    [ObservableProperty] private decimal _auditSubmittedTotal;
    [ObservableProperty] private decimal _auditAuditedTotal;
    [ObservableProperty] private decimal _auditIncreaseTotal;
    [ObservableProperty] private decimal _auditDecreaseTotal;
    [ObservableProperty] private decimal _auditNetDelta;
    [ObservableProperty] private decimal _auditNetDeltaRatePercent;

    // Indicators KPI
    [ObservableProperty] private decimal _indicatorTotalCost;
    [ObservableProperty] private decimal _indicatorBuildingArea;
    [ObservableProperty] private decimal _indicatorUnitAreaCost;
    [ObservableProperty] private decimal _indicatorBoqShare;
    [ObservableProperty] private decimal _indicatorMeasureShare;
    [ObservableProperty] private decimal _indicatorTaxShare;

    partial void OnAuditSeverityFilterChanged(string value) => ApplyAuditSeverityFilter();
    partial void OnAuditComparisonFilterChanged(string value) => ApplyAuditComparisonFilter();

    [RelayCommand]
    private void OpenAuditTab()
    {
        ActiveTabIndex = 6; // 造价审核 tab
        RunLiveQualityAudit();
        RefreshCostIndicators();
        RefreshAuditComparisonIfBaselineLoaded();
    }

    [RelayCommand]
    private void RunLiveQualityAudit()
    {
        _lastQualityAuditReport = ProjectAuditService.AuditProject(CurrentProject, _boqCatalogRepo);
        AllAuditFindings.Clear();
        foreach (var f in _lastQualityAuditReport.Findings)
            AllAuditFindings.Add(f);

        AuditErrorCount = _lastQualityAuditReport.ErrorCount;
        AuditWarningCount = _lastQualityAuditReport.WarningCount;
        AuditInfoCount = _lastQualityAuditReport.Findings.Count(x => x.Severity == "Info");
        AuditQualitySummaryText = _lastQualityAuditReport.Findings.Count == 0
            ? $"体检通过：共核查 {_lastQualityAuditReport.UnitProjectCount} 个单位工程、{_lastQualityAuditReport.TotalBoqCount} 条清单，未发现异常。"
            : $"体检完成（{_lastQualityAuditReport.TotalBoqCount} 条清单）：错误 {AuditErrorCount} 项，警告 {AuditWarningCount} 项，提示 {AuditInfoCount} 项。双击下方任意条目可定位至对应清单！";

        ApplyAuditSeverityFilter();
        StatusMessage = $"质控体检完成：错误 {AuditErrorCount} 项，警告 {AuditWarningCount} 项";
    }

    private void ApplyAuditSeverityFilter()
    {
        FilteredAuditFindings.Clear();
        foreach (var f in AllAuditFindings)
        {
            var match = AuditSeverityFilter switch
            {
                "错误(Error)" => f.Severity == "Error",
                "警告(Warning)" => f.Severity == "Warning",
                "提示(Info)" => f.Severity == "Info",
                _ => true
            };
            if (match)
                FilteredAuditFindings.Add(f);
        }
    }

    [RelayCommand]
    private void LoadAuditBaselineFile()
    {
        var dlg = new OpenFileDialog
        {
            Filter = "送审造价文件 (*.cos4;*.xml;*.zbs;*.tbs;*.cost)|*.cos4;*.xml;*.zbs;*.tbs;*.cost|广东 COS4 接口 (*.cos4)|*.cos4|XML 接口 (*.xml;*.zbs;*.tbs)|*.xml;*.zbs;*.tbs|CostCraft 工程 (*.cost)|*.cost",
            Title = "选择送审造价文件（作为审增/审减对比基准）"
        };
        if (dlg.ShowDialog() != true) return;

        try
        {
            CostProject baseline = dlg.FileName.EndsWith(".cost", StringComparison.OrdinalIgnoreCase)
                ? _projectRepo.Load(dlg.FileName)
                : XmlExchangeService.ImportProjectFromXml(dlg.FileName);

            PricingEngine.RecalculateProject(baseline);
            _auditBaselineProject = baseline;
            AuditBaselineName = Path.GetFileName(dlg.FileName);
            HasAuditBaseline = true;
            RefreshAuditComparison();
            StatusMessage = $"已载入送审文件 [{AuditBaselineName}] 并完成送审/审定对比";
        }
        catch (Exception ex)
        {
            MessageBox.Show($"载入送审基准文件失败：{ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    [RelayCommand]
    private void SnapshotCurrentAsBaseline()
    {
        PricingEngine.RecalculateProject(CurrentProject);
        _auditBaselineProject = ProjectAuditService.DeepCloneProject(CurrentProject);
        AuditBaselineName = $"{CurrentProject.Name}（快照 {DateTime.Now:HH:mm:ss}）";
        HasAuditBaseline = true;
        RefreshAuditComparison();
        StatusMessage = "已将当前工程设作【送审基准】，后续修改工程量或单价将实时计算审增/审减";
    }

    [RelayCommand]
    private void RefreshAuditComparison()
    {
        if (_auditBaselineProject is null)
        {
            AuditUnitComparisonRows.Clear();
            AuditBoqComparisonRows.Clear();
            AuditSubmittedTotal = 0m;
            AuditAuditedTotal = CurrentProject.TotalCost;
            AuditIncreaseTotal = 0m;
            AuditDecreaseTotal = 0m;
            AuditNetDelta = 0m;
            AuditNetDeltaRatePercent = 0m;
            return;
        }

        // Preserve any existing user-entered audit reasons
        foreach (var existing in AuditBoqComparisonRows)
        {
            if (!string.IsNullOrWhiteSpace(existing.AuditReason))
                _auditReasonsByKey[$"{existing.UnitName}|{existing.Code}|{existing.Name}"] = existing.AuditReason;
        }

        _lastComparisonReport = ProjectAuditService.CompareProjects(_auditBaselineProject, CurrentProject, AuditBaselineName);
        foreach (var row in _lastComparisonReport.BoqRows)
        {
            if (_auditReasonsByKey.TryGetValue($"{row.UnitName}|{row.Code}|{row.Name}", out var savedReason))
                row.AuditReason = savedReason;
        }

        AuditSubmittedTotal = _lastComparisonReport.SubmittedGrandTotal;
        AuditAuditedTotal = _lastComparisonReport.AuditedGrandTotal;
        AuditIncreaseTotal = _lastComparisonReport.TotalIncrease;
        AuditDecreaseTotal = _lastComparisonReport.TotalDecrease;
        AuditNetDelta = _lastComparisonReport.NetDelta;
        AuditNetDeltaRatePercent = _lastComparisonReport.NetDeltaRatePercent;

        AuditUnitComparisonRows.Clear();
        foreach (var u in _lastComparisonReport.UnitRows)
            AuditUnitComparisonRows.Add(u);

        ApplyAuditComparisonFilter();
    }

    public void RefreshAuditComparisonIfBaselineLoaded()
    {
        if (_auditBaselineProject is not null)
            RefreshAuditComparison();
    }

    private void ApplyAuditComparisonFilter()
    {
        AuditBoqComparisonRows.Clear();
        if (_lastComparisonReport is null) return;

        foreach (var r in _lastComparisonReport.BoqRows)
        {
            var match = AuditComparisonFilter switch
            {
                "仅看差异项" => r.Status != "正常",
                "仅看审增(+)" => r.IncreaseAmount > 0m || r.Status == "新增",
                "仅看审减(-)" => r.DecreaseAmount > 0m || r.Status == "核减删除",
                _ => true
            };
            if (match)
                AuditBoqComparisonRows.Add(r);
        }
    }

    public void RefreshCostIndicators()
    {
        var ind = ProjectAuditService.ComputeCostIndicators(CurrentProject);
        _lastCostIndicators = ind;
        IndicatorTotalCost = ind.TotalCost;
        IndicatorBuildingArea = ind.BuildingArea;
        IndicatorUnitAreaCost = ind.UnitAreaCost;
        IndicatorBoqShare = ind.BoqSharePercent;
        IndicatorMeasureShare = ind.MeasureSharePercent;
        IndicatorTaxShare = ind.TaxSharePercent;

        AuditSectionIndicators.Clear();
        foreach (var s in ind.SectionIndicators)
            AuditSectionIndicators.Add(s);

        AuditCostStructureRows.Clear();
        foreach (var c in ind.CostStructureRows)
            AuditCostStructureRows.Add(c);
    }

    public void LocateBoqInWorkspace(Guid? unitProjectId, Guid? boqItemId, string? boqCode = null)
    {
        UnitProject? targetUnit = null;
        if (unitProjectId.HasValue)
        {
            targetUnit = CurrentProject.SingleProjects
                .SelectMany(s => s.UnitProjects)
                .FirstOrDefault(u => u.Id == unitProjectId.Value);
        }

        if (targetUnit is null && !string.IsNullOrWhiteSpace(boqCode))
        {
            targetUnit = CurrentProject.SingleProjects
                .SelectMany(s => s.UnitProjects)
                .FirstOrDefault(u => u.BoqItems.Any(b => string.Equals(b.Code, boqCode, StringComparison.OrdinalIgnoreCase)));
        }

        if (targetUnit is null) return;

        ActiveTabIndex = 0; // Switch to 分部分项
        if (ActiveUnitProject?.Id != targetUnit.Id)
        {
            _activeSectionFilterId = null;
            RebuildTree(targetUnit.Id);
            RefreshUnitCollections(boqItemId);
        }
        else if (_activeSectionFilterId.HasValue)
        {
            // Clear section filter if item isn't currently visible
            _activeSectionFilterId = null;
            RefreshUnitCollections(boqItemId);
        }

        var targetBoq = (boqItemId.HasValue ? targetUnit.BoqItems.FirstOrDefault(b => b.Id == boqItemId.Value) : null)
                        ?? (!string.IsNullOrWhiteSpace(boqCode)
                            ? targetUnit.BoqItems.FirstOrDefault(b => string.Equals(b.Code, boqCode, StringComparison.OrdinalIgnoreCase))
                            : null);

        if (targetBoq is not null)
        {
            _collapsedBoqIds.Remove(targetBoq.Id);
            RefreshUnitCollections(targetBoq.Id, targetBoq.QuotaItems.FirstOrDefault()?.Id);
            var matchRow = PricingRows.FirstOrDefault(r => r.IsBoq && r.BoqItem?.Id == targetBoq.Id);
            if (matchRow is not null)
                SelectedPricingRow = matchRow;
            RequestScrollToBoq?.Invoke(targetBoq);
            StatusMessage = $"已定位至清单：[{targetBoq.Code}] {targetBoq.Name}";
        }
    }

    [RelayCommand]
    private void ExportAuditReportExcel()
    {
        if (_lastQualityAuditReport is null)
            RunLiveQualityAudit();
        if (_lastCostIndicators is null)
            RefreshCostIndicators();
        if (_auditBaselineProject is not null && _lastComparisonReport is null)
            RefreshAuditComparison();

        var dlg = new SaveFileDialog
        {
            Filter = "Excel 审核报告 (*.xlsx)|*.xlsx",
            FileName = $"{CurrentProject.Name}-造价审核报告.xlsx",
            Title = "导出造价审核与对比报告"
        };
        if (dlg.ShowDialog() != true) return;

        try
        {
            ExcelReportService.ExportAuditReport(
                CurrentProject,
                _lastQualityAuditReport,
                _lastComparisonReport,
                _lastCostIndicators,
                dlg.FileName);
            StatusMessage = $"已导出造价审核报告: {dlg.FileName}";
            MessageBox.Show($"造价审核报告已成功导出：\n{dlg.FileName}", "导出完成", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show($"导出审核报告失败：{ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }
}

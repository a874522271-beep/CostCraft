using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CostCraft.App.Infrastructure;
using CostCraft.Domain.Enums;
using CostCraft.Domain.Math;
using CostCraft.Domain.Models;
using CostCraft.Engine.Calculation;
using CostCraft.Engine.Presets;
using CostCraft.Persistence.Excel;
using CostCraft.Persistence.Sqlite;
using CostCraft.Persistence.Xml;
using Microsoft.Win32;

namespace CostCraft.App.ViewModels;

public partial class MainViewModel : ObservableObject
{
    private readonly SqliteProjectRepository _projectRepo = new();
    private readonly SqliteQuotaCatalogRepository _catalogRepo = new();
    private readonly SqliteBoqCatalogRepository _boqCatalogRepo = new();
    private readonly RecentProjectsStore _recentStore = new();
    private readonly UndoRedoManager _undoRedo = new();
    private bool _suppressTreeSelection;
    private bool _suppressBoqFilterReload;
    private bool _suppressQuotaFilterReload;
    private bool _suppressSectionSelection;
    private bool _suppressPricingRowSelection;
    private Guid? _activeSectionFilterId;
    private readonly HashSet<Guid> _collapsedSectionIds = new();
    private readonly HashSet<Guid> _collapsedBoqIds = new();

    public event Action<BoqItem>? RequestScrollToBoq;
    public event Action<int>? RequestOpenQueryWindow;

    [ObservableProperty] private CostProject _currentProject;
    [ObservableProperty] private UnitProject? _activeUnitProject;
    [ObservableProperty] private SingleProject? _activeSingleProject;
    [ObservableProperty] private ProjectTreeNode? _selectedTreeNode;

    [ObservableProperty] private BoqItem? _selectedBoqItem;
    [ObservableProperty] private QuotaItem? _selectedQuotaItem;
    [ObservableProperty] private QuotaResourceLine? _selectedQuotaResource;
    [ObservableProperty] private MeasureItem? _selectedMeasureItem;
    [ObservableProperty] private OtherItem? _selectedOtherItem;
    [ObservableProperty] private FeeProgramRow? _selectedFeeRow;
    [ObservableProperty] private QuotaCatalogEntry? _selectedCatalogEntry;

    [ObservableProperty] private string _currentFilePath = string.Empty;
    [ObservableProperty] private bool _isDirty;
    [ObservableProperty] private long _lastCalcElapsedMs;
    [ObservableProperty] private string _statusMessage = "就绪";
    [ObservableProperty] private string _mcpBridgeStatus = "MCP: 未启动";
    [ObservableProperty] private bool _isMcpRunning;
    [ObservableProperty] private bool _isStartPageVisible = true;

    [ObservableProperty] private string _resourceSearchText = string.Empty;
    [ObservableProperty] private string _resourceCategoryFilter = "全部";
    [ObservableProperty] private string _quotaSearchText = string.Empty;
    [ObservableProperty] private string _quotaLibraryFilter = "全部";
    [ObservableProperty] private string _quotaSpecialtyFilter = "全部";
    [ObservableProperty] private string _quotaCatalogCountSummary = string.Empty;
    [ObservableProperty] private int _activeTabIndex;

    // GCCP Query Drawer (hidden by default; click to open floating 查询 window) & Quick Input
    [ObservableProperty] private bool _isQueryDrawerOpen = false;
    [ObservableProperty] private int _queryDrawerTabIndex;
    [ObservableProperty] private bool _autoFillBoqFeatureTemplate = true;
    [ObservableProperty] private string _boqCatalogVersionFilter = "24清单";
    [ObservableProperty] private string _boqCatalogSpecialtyFilter = "全部";
    [ObservableProperty] private string _boqCatalogChapterFilter = "全部";
    [ObservableProperty] private string _boqCatalogSearchText = string.Empty;
    [ObservableProperty] private StandardBoqEntry? _selectedStandardBoqEntry;
    [ObservableProperty] private string _boqCatalogCountSummary = string.Empty;

    [ObservableProperty] private string _quickInputText = string.Empty;
    [ObservableProperty] private bool _isQuickPopupOpen;
    [ObservableProperty] private QuickSuggestionItem? _selectedQuickSuggestion;
    [ObservableProperty] private bool _isSectionTreeOpen = true;
    [ObservableProperty] private SectionTreeNode? _selectedSectionNode;
    [ObservableProperty] private PricingGridRow? _selectedPricingRow;
    [ObservableProperty] private string _activeQuotaResourceHeader = "工料机显示：点击上方【清】清单或【定/换】定额查看工料机明细";
    [ObservableProperty] private bool _isQuotaResourceEditable;

    public ObservableCollection<ProjectTreeNode> ProjectTree { get; } = new();
    public ObservableCollection<SectionTreeNode> SectionTree { get; } = new();
    public ObservableCollection<RecentProjectEntry> RecentProjects { get; } = new();
    public ObservableCollection<string> McpLogs { get; } = new();

    public void AppendMcpLog(string entry)
    {
        McpLogs.Insert(0, entry);
        while (McpLogs.Count > 50)
            McpLogs.RemoveAt(McpLogs.Count - 1);
    }
    public ObservableCollection<BoqItem> BoqItems { get; } = new();
    public ObservableCollection<PricingGridRow> PricingRows { get; } = new();
    public ObservableCollection<QuotaItem> ActiveQuotas { get; } = new();
    public ObservableCollection<QuotaResourceLine> ActiveQuotaResources { get; } = new();
    public ObservableCollection<MeasureItem> MeasureItems { get; } = new();
    public ObservableCollection<OtherItem> OtherItems { get; } = new();
    public ObservableCollection<FeeProgramRow> FeeRows { get; } = new();
    public ObservableCollection<ResourceSummaryRow> FilteredResources { get; } = new();
    public ObservableCollection<QuotaCatalogEntry> CatalogEntries { get; } = new();
    public ObservableCollection<string> CatalogLibraries { get; } = new();
    public ObservableCollection<string> CatalogSpecialties { get; } = new();

    public ObservableCollection<StandardBoqEntry> StandardBoqEntries { get; } = new();
    public ObservableCollection<string> BoqCatalogSpecialtyOptions { get; } = new();
    public ObservableCollection<string> BoqCatalogChapterOptions { get; } = new();
    public ObservableCollection<QuickSuggestionItem> QuickSuggestions { get; } = new();

    public IReadOnlyList<string> BoqCatalogVersionOptions { get; } = ["24清单", "13清单", "全部"];
    public IReadOnlyList<PricingStandardVersion> StandardVersionOptions { get; } =
        [PricingStandardVersion.Gb2024, PricingStandardVersion.Gb2013];

    public IReadOnlyList<string> ResourceCategoryOptions { get; } = ["全部", "人工", "材料", "主材", "机械"];
    public IReadOnlyList<TaxMode> TaxModeOptions { get; } = [TaxMode.General, TaxMode.Simplified];
    public IReadOnlyList<MeasureKind> MeasureKindOptions { get; } = [MeasureKind.UnitPrice, MeasureKind.LumpSum];
    public IReadOnlyList<OtherItemKind> OtherKindOptions { get; } =
    [
        OtherItemKind.ProvisionalSum,
        OtherItemKind.ProvisionalEstimate,
        OtherItemKind.Daywork,
        OtherItemKind.GeneralContractingFee
    ];
    public IReadOnlyList<ManagementFeeBase> FeeBaseOptions { get; } =
    [
        ManagementFeeBase.Labor,
        ManagementFeeBase.LaborAndMachine,
        ManagementFeeBase.DirectCost,
        ManagementFeeBase.LaborMachineMgmtAndFullCostProfit
    ];
    public IReadOnlyList<ResourceCategory> ResourceCategories { get; } =
    [
        ResourceCategory.Labor,
        ResourceCategory.Material,
        ResourceCategory.MainMaterial,
        ResourceCategory.Machine
    ];

    public bool CanUndo => _undoRedo.CanUndo;
    public bool CanRedo => _undoRedo.CanRedo;

    public decimal ResourceMarketTotal => FilteredResources.Sum(r => r.MarketTotal);
    public decimal ResourcePriceDiffTotal => FilteredResources.Sum(r => r.PriceDiff);
    public decimal OtherProvisionalSumTotal => OtherItems.Where(o => o.Kind == OtherItemKind.ProvisionalSum).Sum(o => o.TotalPrice);
    public decimal OtherEstimateTotal => OtherItems.Where(o => o.Kind == OtherItemKind.ProvisionalEstimate).Sum(o => o.TotalPrice);
    public decimal OtherDayworkTotal => OtherItems.Where(o => o.Kind == OtherItemKind.Daywork).Sum(o => o.TotalPrice);
    public decimal OtherGeneralContractingTotal => OtherItems.Where(o => o.Kind == OtherItemKind.GeneralContractingFee).Sum(o => o.TotalPrice);

    public string WindowTitle =>
        $"CostCraft 工程造价计价软件 - {(string.IsNullOrEmpty(CurrentFilePath) ? CurrentProject.Name : System.IO.Path.GetFileName(CurrentFilePath))}{(IsDirty ? " *" : "")}";

    public TaxMode SelectedTaxMode
    {
        get => CurrentProject.TaxMode;
        set
        {
            if (CurrentProject.TaxMode == value) return;
            RecordUndoPoint();
            PricingEngine.SwitchTaxMode(CurrentProject, value);
            IsDirty = true;
            RefreshAllViews($"已切换为{(value == TaxMode.General ? "一般计税(9%)" : "简易计税(3%)")}");
            OnPropertyChanged();
        }
    }

    public PricingStandardVersion SelectedStandardVersion
    {
        get => CurrentProject.StandardVersion;
        set
        {
            if (CurrentProject.StandardVersion == value) return;
            RecordUndoPoint();
            PricingEngine.SwitchPricingStandard(CurrentProject, value, resetFeePrograms: true);
            BoqCatalogVersionFilter = value == PricingStandardVersion.Gb2024 ? "24清单" : "13清单";
            IsDirty = true;
            RefreshAllViews($"已切换计价标准为 {(value == PricingStandardVersion.Gb2024 ? "24清单 (GB/T50500-2024)" : "13清单 (GB50500-2013)")}");
            OnPropertyChanged();
        }
    }

    public MainViewModel()
    {
        _currentProject = SampleDataFactory.CreateSampleProject();
        LoadCatalogData();
        InitializeBoqCatalog();
        RebuildTreeAndSelectFirst();
        RefreshRecentProjects();
        StatusMessage = "已加载示范工程（1#综合楼土建及安装工程）";
    }

    private void RefreshRecentProjects(CostProject? recordProj = null, string? recordPath = null)
    {
        var items = (recordProj is not null && !string.IsNullOrWhiteSpace(recordPath))
            ? _recentStore.Record(recordProj, recordPath)
            : _recentStore.Load();

        RecentProjects.Clear();
        foreach (var item in items)
            RecentProjects.Add(item);
    }

    [RelayCommand]
    private void ShowStartPage() => IsStartPageVisible = true;

    [RelayCommand]
    private void ReturnToWorkspace() => IsStartPageVisible = false;

    [RelayCommand]
    private void OpenSampleProject()
    {
        _undoRedo.Clear();
        NotifyUndoRedoChanged();
        CurrentProject = SampleDataFactory.CreateSampleProject();
        CurrentFilePath = string.Empty;
        BoqCatalogVersionFilter = "24清单";
        IsDirty = false;
        IsStartPageVisible = false;
        RecalculateInternal("已打开示范工程：1#综合楼土建及安装工程");
    }

    public void ApplyNewProjectFromWizard(CostProject project)
    {
        _undoRedo.Clear();
        NotifyUndoRedoChanged();
        CurrentProject = project;
        CurrentFilePath = string.Empty;
        BoqCatalogVersionFilter = project.StandardVersion == PricingStandardVersion.Gb2024 ? "24清单" : "13清单";
        IsDirty = true;
        IsStartPageVisible = false;
        RecalculateInternal($"已通过向导新建工程：{project.Name}");
    }

    public void OpenRecentProject(RecentProjectEntry entry)
    {
        if (string.IsNullOrWhiteSpace(entry.FilePath) || !System.IO.File.Exists(entry.FilePath))
        {
            MessageBox.Show($"文件不存在或已被移动：\n{entry.FilePath}", "无法打开", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (entry.FilePath.EndsWith(".cos4", StringComparison.OrdinalIgnoreCase) ||
            entry.FilePath.EndsWith(".xml", StringComparison.OrdinalIgnoreCase) ||
            entry.FilePath.EndsWith(".zbs", StringComparison.OrdinalIgnoreCase) ||
            entry.FilePath.EndsWith(".tbs", StringComparison.OrdinalIgnoreCase))
        {
            ImportXmlDirect(entry.FilePath);
            IsStartPageVisible = false;
            return;
        }

        if (entry.FilePath.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase))
        {
            var imported = ExcelPricingImporter.ImportWorkbook(entry.FilePath);
            LoadImportedProject(
                imported.Project,
                entry.FilePath,
                $"已导入结构化计价表，共 {imported.ImportedBoqCount} 条清单、{imported.ImportedQuotaCount} 条定额");
            return;
        }

        OpenProjectFromPath(entry.FilePath);
    }

    public void LoadImportedProject(CostProject project, string sourcePath, string statusMsg)
    {
        _undoRedo.Clear();
        NotifyUndoRedoChanged();
        CurrentProject = project;
        CurrentFilePath = string.Empty;
        BoqCatalogVersionFilter = project.StandardVersion == Domain.Enums.PricingStandardVersion.Gb2024 ? "24清单" : "13清单";
        IsDirty = true;
        IsStartPageVisible = false;
        RebuildTreeAndSelectFirst();
        RefreshRecentProjects(project, sourcePath);
        OnPropertyChanged(nameof(CurrentProject));
        OnPropertyChanged(nameof(SelectedTaxMode));
        OnPropertyChanged(nameof(SelectedStandardVersion));
        OnPropertyChanged(nameof(WindowTitle));
        RefreshCostIndicators();
        RefreshAuditComparisonIfBaselineLoaded();
        StatusMessage = statusMsg;
    }

    partial void OnCurrentFilePathChanged(string value) => OnPropertyChanged(nameof(WindowTitle));
    partial void OnIsDirtyChanged(bool value) => OnPropertyChanged(nameof(WindowTitle));

    partial void OnSelectedTreeNodeChanged(ProjectTreeNode? value)
    {
        if (_suppressTreeSelection || value is null) return;
        Guid? prevUnitId = ActiveUnitProject?.Id;
        if (value.UnitProject is not null)
        {
            ActiveSingleProject = value.SingleProject;
            ActiveUnitProject = value.UnitProject;
        }
        else if (value.SingleProject is not null)
        {
            ActiveSingleProject = value.SingleProject;
            ActiveUnitProject = value.SingleProject.UnitProjects.FirstOrDefault();
        }
        else
        {
            ActiveSingleProject = CurrentProject.SingleProjects.FirstOrDefault();
            ActiveUnitProject = ActiveSingleProject?.UnitProjects.FirstOrDefault();
        }

        if (ActiveUnitProject?.Id != prevUnitId)
            _activeSectionFilterId = null;

        RefreshUnitCollections();
    }

    partial void OnSelectedSectionNodeChanged(SectionTreeNode? value)
    {
        if (_suppressSectionSelection || value is null) return;
        var newFilterId = value.IsRoot ? null : value.SectionItem?.Id;
        if (_activeSectionFilterId == newFilterId) return;
        _activeSectionFilterId = newFilterId;
        RefreshUnitCollections(SelectedBoqItem?.Id, SelectedQuotaItem?.Id, rebuildSectionTree: false);
    }

    partial void OnSelectedPricingRowChanged(PricingGridRow? value)
    {
        if (_suppressPricingRowSelection || value is null) return;
        _suppressPricingRowSelection = true;
        try
        {
            if (value.RowKind == PricingRowKind.Quota && value.ParentBoq is not null && value.QuotaItem is not null)
            {
                SelectedBoqItem = value.ParentBoq;
                SelectedQuotaItem = value.QuotaItem;
                LoadResourcesForQuota(value.QuotaItem);
            }
            else if (value.RowKind == PricingRowKind.Boq && value.BoqItem is not null)
            {
                SelectedBoqItem = value.BoqItem;
                LoadAggregatedResourcesForBoq(value.BoqItem);
            }
            else if (value.RowKind == PricingRowKind.Section && value.BoqItem is not null)
            {
                SelectedBoqItem = value.BoqItem;
                LoadAggregatedResourcesForSection(value.BoqItem);
            }
        }
        finally
        {
            _suppressPricingRowSelection = false;
        }
    }

    partial void OnSelectedBoqItemChanged(BoqItem? value)
    {
        ActiveQuotas.Clear();
        if (value is not null && !value.IsSectionHeader)
        {
            foreach (var q in value.QuotaItems)
                ActiveQuotas.Add(q);

            if (!_suppressPricingRowSelection)
            {
                SelectedQuotaItem = ActiveQuotas.FirstOrDefault();
                LoadAggregatedResourcesForBoq(value);
            }
        }
        else
        {
            SelectedQuotaItem = null;
            if (!_suppressPricingRowSelection && value is not null)
                LoadAggregatedResourcesForSection(value);
            else if (!_suppressPricingRowSelection)
                ActiveQuotaResources.Clear();
        }
    }

    partial void OnSelectedQuotaItemChanged(QuotaItem? value)
    {
        if (value is not null)
        {
            LoadResourcesForQuota(value);
        }
        else if (SelectedBoqItem is not null && !SelectedBoqItem.IsSectionHeader)
        {
            LoadAggregatedResourcesForBoq(SelectedBoqItem);
        }
        else
        {
            ActiveQuotaResources.Clear();
            IsQuotaResourceEditable = false;
            ActiveQuotaResourceHeader = "工料机显示：点击上方【清】清单或【定/换】定额查看工料机明细";
        }

        RefreshStandardConversionPanel();
    }

    private void LoadResourcesForQuota(QuotaItem quota)
    {
        ActiveQuotaResources.Clear();
        foreach (var r in quota.Resources)
            ActiveQuotaResources.Add(r);
        IsQuotaResourceEditable = true;
        ActiveQuotaResourceHeader = $"当前定额工料机（可编辑含量/市场价）：[{quota.Code}] {quota.Name.Replace("\n", " ")}";
    }

    private void LoadAggregatedResourcesForBoq(BoqItem boq)
    {
        ActiveQuotaResources.Clear();
        var merged = MergeResourcesFromQuotas(boq.QuotaItems);
        foreach (var r in merged)
            ActiveQuotaResources.Add(r);
        IsQuotaResourceEditable = false;
        ActiveQuotaResourceHeader = boq.QuotaItems.Count > 0
            ? $"清单汇总工料机：[{boq.Code}] {boq.Name}（共 {boq.QuotaItems.Count} 条定额汇总；点击具体定额行可编辑明细）"
            : $"清单 [{boq.Code}] {boq.Name} 尚未套用定额子目，点击【查询定额 (F3)】套用";
    }

    private void LoadAggregatedResourcesForSection(BoqItem section)
    {
        ActiveQuotaResources.Clear();
        if (ActiveUnitProject is null) return;
        var ordered = ActiveUnitProject.BoqItems.OrderBy(b => b.SortOrder).ToList();
        var startIdx = ordered.FindIndex(b => b.Id == section.Id);
        if (startIdx < 0) return;

        var quotas = new List<QuotaItem>();
        for (int i = startIdx + 1; i < ordered.Count && !ordered[i].IsSectionHeader; i++)
            quotas.AddRange(ordered[i].QuotaItems);

        foreach (var r in MergeResourcesFromQuotas(quotas))
            ActiveQuotaResources.Add(r);
        IsQuotaResourceEditable = false;
        ActiveQuotaResourceHeader = $"分部汇总工料机：[{section.Name}]（只读汇总视图；点击定额行可编辑）";
    }

    private static List<QuotaResourceLine> MergeResourcesFromQuotas(IEnumerable<QuotaItem> quotas)
    {
        var map = new Dictionary<string, QuotaResourceLine>(StringComparer.OrdinalIgnoreCase);
        var ordered = new List<QuotaResourceLine>();
        foreach (var q in quotas)
        {
            foreach (var r in q.Resources)
            {
                var key = $"{r.ResourceCode}|{r.MarketPrice:0.00}";
                if (!map.TryGetValue(key, out var line))
                {
                    line = new QuotaResourceLine
                    {
                        ResourceCode = r.ResourceCode,
                        Name = r.Name,
                        Spec = r.Spec,
                        Category = r.Category,
                        Unit = r.Unit,
                        Consumption = r.Consumption,
                        BasePrice = r.BasePrice,
                        MarketPrice = r.MarketPrice,
                        TotalQuantity = r.TotalQuantity,
                        BaseTotal = r.BaseTotal,
                        MarketTotal = r.MarketTotal,
                        PriceDiff = r.PriceDiff
                    };
                    map[key] = line;
                    ordered.Add(line);
                }
                else
                {
                    line.TotalQuantity += r.TotalQuantity;
                    line.BaseTotal += r.BaseTotal;
                    line.MarketTotal += r.MarketTotal;
                    line.PriceDiff += r.PriceDiff;
                }
            }
        }
        return ordered;
    }

    partial void OnResourceSearchTextChanged(string value) => RefreshFilteredResources();
    partial void OnResourceCategoryFilterChanged(string value) => RefreshFilteredResources();
    partial void OnQuotaSearchTextChanged(string value) => LoadCatalogData();

    partial void OnQuotaLibraryFilterChanged(string value)
    {
        if (_suppressQuotaFilterReload) return;
        ReloadQuotaSpecialtiesForLibrary();
        LoadCatalogData();
    }

    partial void OnQuotaSpecialtyFilterChanged(string value)
    {
        if (_suppressQuotaFilterReload) return;
        LoadCatalogData();
    }

    partial void OnBoqCatalogVersionFilterChanged(string value)
    {
        if (_suppressBoqFilterReload) return;
        ReloadBoqCatalogHierarchy();
        SearchStandardBoqCatalog();
    }

    partial void OnBoqCatalogSpecialtyFilterChanged(string value)
    {
        if (_suppressBoqFilterReload) return;
        ReloadBoqChaptersOnly();
        SearchStandardBoqCatalog();
    }

    partial void OnBoqCatalogChapterFilterChanged(string value)
    {
        if (_suppressBoqFilterReload) return;
        SearchStandardBoqCatalog();
    }

    partial void OnBoqCatalogSearchTextChanged(string value) => SearchStandardBoqCatalog();

    partial void OnQuickInputTextChanged(string value) => RefreshQuickSuggestions();

    public void RecordUndoPoint()
    {
        _undoRedo.RecordState(CurrentProject);
        NotifyUndoRedoChanged();
    }

    public void CommitEditAndRecalculate(string message = "已实时重算")
    {
        IsDirty = true;
        RecalculateInternal(message);
    }

    [RelayCommand]
    private void Recalculate()
    {
        RecalculateInternal("全部工程费用重算完成");
    }

    private void RecalculateInternal(string message)
    {
        var sw = Stopwatch.StartNew();
        PricingEngine.RecalculateProject(CurrentProject);
        sw.Stop();
        LastCalcElapsedMs = sw.ElapsedMilliseconds;
        RefreshAllViews(message);
    }

    private void RefreshAllViews(string message)
    {
        var activeUnitId = ActiveUnitProject?.Id;
        var selectedBoqId = SelectedBoqItem?.Id;
        var selectedQuotaId = SelectedQuotaItem?.Id;
        var prevSelectedKind = SelectedTreeNode?.Kind;
        var prevSelectedId = SelectedTreeNode switch
        {
            { Kind: TreeNodeKind.Project } => CurrentProject.Id,
            { Kind: TreeNodeKind.SingleProject, SingleProject: { } sp } => sp.Id,
            { Kind: TreeNodeKind.UnitProject, UnitProject: { } up } => up.Id,
            _ => (Guid?)null
        };

        RebuildTree(activeUnitId, prevSelectedKind, prevSelectedId);
        RefreshUnitCollections(selectedBoqId, selectedQuotaId);

        OnPropertyChanged(nameof(CurrentProject));
        OnPropertyChanged(nameof(ActiveUnitProject));
        OnPropertyChanged(nameof(SelectedTaxMode));
        OnPropertyChanged(nameof(SelectedStandardVersion));
        OnPropertyChanged(nameof(WindowTitle));
        RefreshCostIndicators();
        RefreshAuditComparisonIfBaselineLoaded();
        StatusMessage = $"{message} ({LastCalcElapsedMs} ms)";
    }

    private void RebuildTreeAndSelectFirst()
    {
        _activeSectionFilterId = null;
        var firstUnitId = CurrentProject.SingleProjects.FirstOrDefault()?.UnitProjects.FirstOrDefault()?.Id;
        RebuildTree(firstUnitId);
        RefreshUnitCollections();
    }

    private void RebuildTree(Guid? targetUnitId = null, TreeNodeKind? preferSelectKind = null, Guid? preferSelectId = null)
    {
        _suppressTreeSelection = true;
        try
        {
            ProjectTree.Clear();
            var root = new ProjectTreeNode
            {
                Kind = TreeNodeKind.Project,
                Title = $"{CurrentProject.Name}",
                TotalCost = CurrentProject.TotalCost,
                Project = CurrentProject
            };

            UnitProject? foundUnit = null;
            SingleProject? foundSingle = null;
            ProjectTreeNode? foundNode = null;
            ProjectTreeNode? preferredNode = preferSelectKind == TreeNodeKind.Project ? root : null;

            foreach (var single in CurrentProject.SingleProjects.OrderBy(s => s.SortOrder))
            {
                var sNode = new ProjectTreeNode
                {
                    Kind = TreeNodeKind.SingleProject,
                    Title = $"{single.Code} {single.Name}",
                    TotalCost = single.TotalCost,
                    Project = CurrentProject,
                    SingleProject = single
                };

                if (preferSelectKind == TreeNodeKind.SingleProject && preferSelectId == single.Id)
                    preferredNode = sNode;

                foreach (var unit in single.UnitProjects.OrderBy(u => u.SortOrder))
                {
                    var uNode = new ProjectTreeNode
                    {
                        Kind = TreeNodeKind.UnitProject,
                        Title = $"{unit.Code} {unit.Name}",
                        TotalCost = unit.TotalCost,
                        Project = CurrentProject,
                        SingleProject = single,
                        UnitProject = unit
                    };
                    sNode.Children.Add(uNode);

                    if ((targetUnitId.HasValue && unit.Id == targetUnitId.Value) || foundUnit is null)
                    {
                        foundUnit = unit;
                        foundSingle = single;
                        foundNode = uNode;
                    }
                }

                root.Children.Add(sNode);
            }

            ProjectTree.Add(root);
            ActiveSingleProject = foundSingle;
            ActiveUnitProject = foundUnit;
            SelectedTreeNode = preferredNode ?? foundNode;
        }
        finally
        {
            _suppressTreeSelection = false;
        }
    }

    private void RebuildSectionTree()
    {
        _suppressSectionSelection = true;
        try
        {
            SectionTree.Clear();
            if (ActiveUnitProject is null)
            {
                SelectedSectionNode = null;
                return;
            }

            var ordered = ActiveUnitProject.BoqItems.OrderBy(b => b.SortOrder).ToList();
            if (_activeSectionFilterId.HasValue &&
                !ordered.Any(b => b.IsSectionHeader && b.Id == _activeSectionFilterId.Value))
            {
                _activeSectionFilterId = null;
            }

            var allNonSectionCount = ordered.Count(b => !b.IsSectionHeader);
            var rootNode = new SectionTreeNode
            {
                IsRoot = true,
                DisplayTitle = "整个项目",
                ItemCount = allNonSectionCount,
                TotalPrice = ActiveUnitProject.BoqTotal,
                IsSelected = _activeSectionFilterId is null
            };

            SectionTreeNode? activeSecNode = null;
            for (int i = 0; i < ordered.Count; i++)
            {
                var sec = ordered[i];
                if (!sec.IsSectionHeader) continue;

                int count = 0;
                for (int j = i + 1; j < ordered.Count && !ordered[j].IsSectionHeader; j++)
                    count++;

                var sNode = new SectionTreeNode
                {
                    IsRoot = false,
                    SectionItem = sec,
                    DisplayTitle = string.IsNullOrWhiteSpace(sec.Code) ? sec.Name : $"{sec.Code} {sec.Name}",
                    ItemCount = count,
                    TotalPrice = sec.TotalPrice,
                    IsSelected = _activeSectionFilterId == sec.Id
                };
                rootNode.Children.Add(sNode);
                if (sNode.IsSelected)
                    activeSecNode = sNode;
            }

            SectionTree.Add(rootNode);
            SelectedSectionNode = activeSecNode ?? rootNode;
        }
        finally
        {
            _suppressSectionSelection = false;
        }
    }

    private IEnumerable<BoqItem> GetFilteredBoqItems(UnitProject unit)
    {
        var ordered = unit.BoqItems.OrderBy(x => x.SortOrder).ToList();
        if (_activeSectionFilterId is not { } secId)
            return ordered;

        var startIdx = ordered.FindIndex(b => b.IsSectionHeader && b.Id == secId);
        if (startIdx < 0)
            return ordered;

        var result = new List<BoqItem> { ordered[startIdx] };
        for (int i = startIdx + 1; i < ordered.Count && !ordered[i].IsSectionHeader; i++)
            result.Add(ordered[i]);

        return result;
    }

    private void RefreshUnitCollections(Guid? keepBoqId = null, Guid? keepQuotaId = null, bool rebuildSectionTree = true)
    {
        if (rebuildSectionTree)
            RebuildSectionTree();

        _suppressPricingRowSelection = true;
        try
        {
            BoqItems.Clear();
            PricingRows.Clear();
            MeasureItems.Clear();
            OtherItems.Clear();
            FeeRows.Clear();
            ActiveQuotas.Clear();
            ActiveQuotaResources.Clear();

            if (ActiveUnitProject is null)
            {
                NotifyOtherBreakdownChanged();
                RefreshFilteredResources();
                RefreshStandardConversionPanel();
                return;
            }

            foreach (var b in GetFilteredBoqItems(ActiveUnitProject))
                BoqItems.Add(b);
            foreach (var m in ActiveUnitProject.MeasureItems.OrderBy(x => x.SortOrder))
                MeasureItems.Add(m);
            foreach (var o in ActiveUnitProject.OtherItems.OrderBy(x => x.SortOrder))
                OtherItems.Add(o);
            foreach (var f in ActiveUnitProject.FeeProgramRows.OrderBy(x => x.SortOrder))
                FeeRows.Add(f);

            RebuildPricingRows();
            NotifyOtherBreakdownChanged();

            var boqToSelect = (keepBoqId.HasValue ? BoqItems.FirstOrDefault(b => b.Id == keepBoqId.Value) : null)
                              ?? BoqItems.FirstOrDefault(b => !b.IsSectionHeader)
                              ?? BoqItems.FirstOrDefault();

            SelectedBoqItem = boqToSelect;

            QuotaItem? quotaToSelect = null;
            if (boqToSelect is not null && !boqToSelect.IsSectionHeader)
            {
                quotaToSelect = (keepQuotaId.HasValue ? ActiveQuotas.FirstOrDefault(q => q.Id == keepQuotaId.Value) : null)
                                ?? ActiveQuotas.FirstOrDefault();
                SelectedQuotaItem = quotaToSelect;
            }

            if (keepQuotaId.HasValue && quotaToSelect is not null)
            {
                SelectedPricingRow = PricingRows.FirstOrDefault(r => r.IsQuota && r.QuotaItem?.Id == quotaToSelect.Id)
                                     ?? PricingRows.FirstOrDefault(r => r.BoqItem?.Id == boqToSelect?.Id);
                LoadResourcesForQuota(quotaToSelect);
            }
            else if (boqToSelect is not null)
            {
                SelectedPricingRow = PricingRows.FirstOrDefault(r => r.BoqItem?.Id == boqToSelect.Id);
                if (!boqToSelect.IsSectionHeader)
                    LoadAggregatedResourcesForBoq(boqToSelect);
                else
                    LoadAggregatedResourcesForSection(boqToSelect);
            }
            else
            {
                SelectedPricingRow = null;
            }

            RefreshStandardConversionPanel();
            RefreshFilteredResources();
        }
        finally
        {
            _suppressPricingRowSelection = false;
        }
    }

    private void RebuildPricingRows()
    {
        PricingRows.Clear();
        BoqItem? currentSection = null;
        bool currentSectionExpanded = true;
        int rowIndex = 0;

        foreach (var boq in BoqItems)
        {
            if (boq.IsSectionHeader)
            {
                currentSection = boq;
                currentSectionExpanded = !_collapsedSectionIds.Contains(boq.Id);
                PricingRows.Add(new PricingGridRow
                {
                    RowKind = PricingRowKind.Section,
                    RowIndex = ++rowIndex,
                    BoqItem = boq,
                    IsExpanded = currentSectionExpanded
                });
                continue;
            }

            if (currentSection is not null && !currentSectionExpanded)
                continue;

            var boqExpanded = !_collapsedBoqIds.Contains(boq.Id);
            PricingRows.Add(new PricingGridRow
            {
                RowKind = PricingRowKind.Boq,
                RowIndex = ++rowIndex,
                BoqItem = boq,
                ParentSection = currentSection,
                IsExpanded = boqExpanded,
            });

            if (boqExpanded)
            {
                foreach (var q in boq.QuotaItems)
                {
                    PricingRows.Add(new PricingGridRow
                    {
                        RowKind = PricingRowKind.Quota,
                        RowIndex = ++rowIndex,
                        QuotaItem = q,
                        ParentBoq = boq,
                        ParentSection = currentSection,
                        IsExpanded = true,
                    });
                }
            }
        }
    }

    [RelayCommand]
    private void TogglePricingRowExpanded(PricingGridRow? row)
    {
        if (row is null || row.IsQuota) return;
        var keepBoqId = SelectedBoqItem?.Id ?? row.BoqItem?.Id;
        var keepQuotaId = SelectedQuotaItem?.Id;

        if (row.IsSection && row.BoqItem is not null)
        {
            if (_collapsedSectionIds.Contains(row.BoqItem.Id))
                _collapsedSectionIds.Remove(row.BoqItem.Id);
            else
                _collapsedSectionIds.Add(row.BoqItem.Id);
        }
        else if (row.IsBoq && row.BoqItem is not null)
        {
            if (_collapsedBoqIds.Contains(row.BoqItem.Id))
                _collapsedBoqIds.Remove(row.BoqItem.Id);
            else
                _collapsedBoqIds.Add(row.BoqItem.Id);
        }

        RefreshUnitCollections(keepBoqId, keepQuotaId, rebuildSectionTree: false);
    }

    [RelayCommand]
    private void ExpandAllPricingRows()
    {
        _collapsedSectionIds.Clear();
        _collapsedBoqIds.Clear();
        RefreshUnitCollections(SelectedBoqItem?.Id, SelectedQuotaItem?.Id, rebuildSectionTree: false);
    }

    [RelayCommand]
    private void CollapseAllPricingRows()
    {
        foreach (var b in BoqItems)
        {
            if (!b.IsSectionHeader && b.QuotaItems.Count > 0)
                _collapsedBoqIds.Add(b.Id);
        }
        RefreshUnitCollections(SelectedBoqItem?.Id, SelectedQuotaItem?.Id, rebuildSectionTree: false);
    }

    [RelayCommand]
    private void DeleteSelectedPricingRow()
    {
        if (SelectedPricingRow?.RowKind == PricingRowKind.Quota && SelectedPricingRow.ParentBoq is { } parentBoq && SelectedPricingRow.QuotaItem is { } quota)
        {
            RecordUndoPoint();
            parentBoq.QuotaItems.Remove(quota);
            IsDirty = true;
            RecalculateInternal($"已移除定额 [{quota.Code}]");
            return;
        }
        DeleteBoqItem();
    }

    private void RefreshFilteredResources()
    {
        FilteredResources.Clear();
        if (ActiveUnitProject is null)
        {
            OnPropertyChanged(nameof(ResourceMarketTotal));
            OnPropertyChanged(nameof(ResourcePriceDiffTotal));
            return;
        }

        var kw = ResourceSearchText?.Trim() ?? string.Empty;
        foreach (var r in ActiveUnitProject.ResourceSummaries)
        {
            if (ResourceCategoryFilter != "全部")
            {
                var catName = r.Category switch
                {
                    ResourceCategory.Labor => "人工",
                    ResourceCategory.Material => "材料",
                    ResourceCategory.MainMaterial => "主材",
                    ResourceCategory.Machine => "机械",
                    _ => string.Empty
                };
                if (catName != ResourceCategoryFilter)
                    continue;
            }

            if (!string.IsNullOrEmpty(kw) &&
                !r.ResourceCode.Contains(kw, StringComparison.OrdinalIgnoreCase) &&
                !r.Name.Contains(kw, StringComparison.OrdinalIgnoreCase) &&
                !r.Spec.Contains(kw, StringComparison.OrdinalIgnoreCase))
                continue;

            FilteredResources.Add(r);
        }

        OnPropertyChanged(nameof(ResourceMarketTotal));
        OnPropertyChanged(nameof(ResourcePriceDiffTotal));
    }

    private void ReloadQuotaSpecialtiesForLibrary()
    {
        _suppressQuotaFilterReload = true;
        try
        {
            CatalogSpecialties.Clear();
            foreach (var sp in _catalogRepo.GetSpecialties(QuotaLibraryFilter))
                CatalogSpecialties.Add(sp);
            QuotaSpecialtyFilter = CatalogSpecialties.Contains(QuotaSpecialtyFilter)
                ? QuotaSpecialtyFilter
                : "全部";
        }
        finally
        {
            _suppressQuotaFilterReload = false;
        }
    }

    private void LoadCatalogData()
    {
        _catalogRepo.EnsureInitialized();

        if (CatalogLibraries.Count == 0)
        {
            _suppressQuotaFilterReload = true;
            try
            {
                foreach (var lib in _catalogRepo.GetLibraries())
                    CatalogLibraries.Add(lib);
                if (!CatalogLibraries.Contains(QuotaLibraryFilter))
                    QuotaLibraryFilter = "全部";
            }
            finally
            {
                _suppressQuotaFilterReload = false;
            }
        }

        if (CatalogSpecialties.Count == 0)
        {
            ReloadQuotaSpecialtiesForLibrary();
        }

        CatalogEntries.Clear();
        foreach (var item in _catalogRepo.Search(QuotaSearchText, QuotaSpecialtyFilter, QuotaLibraryFilter, limit: 200))
            CatalogEntries.Add(item);
        SelectedCatalogEntry = CatalogEntries.FirstOrDefault();

        var totalCount = _catalogRepo.GetCount(QuotaLibraryFilter);
        QuotaCatalogCountSummary = totalCount > CatalogEntries.Count
            ? $"共 {totalCount} 条（显示前 {CatalogEntries.Count} 条）"
            : $"共 {totalCount} 条定额";
    }

    private void InitializeBoqCatalog()
    {
        if (!_boqCatalogRepo.IsAvailable)
        {
            BoqCatalogCountSummary = "未找到 data\\boq_standards.db";
            return;
        }

        var c24 = _boqCatalogRepo.GetCount("24清单");
        var c13 = _boqCatalogRepo.GetCount("13清单");
        BoqCatalogCountSummary = $"24清单 {c24} 条 | 13清单 {c13} 条";
        ReloadBoqCatalogHierarchy();
        SearchStandardBoqCatalog();
    }

    private void ReloadBoqCatalogHierarchy()
    {
        _suppressBoqFilterReload = true;
        try
        {
            BoqCatalogSpecialtyOptions.Clear();
            foreach (var s in _boqCatalogRepo.GetSpecialties(BoqCatalogVersionFilter))
                BoqCatalogSpecialtyOptions.Add(s);
            BoqCatalogSpecialtyFilter = "全部";

            BoqCatalogChapterOptions.Clear();
            foreach (var c in _boqCatalogRepo.GetChapters(BoqCatalogVersionFilter, "全部"))
                BoqCatalogChapterOptions.Add(c);
            BoqCatalogChapterFilter = "全部";
        }
        finally
        {
            _suppressBoqFilterReload = false;
        }
    }

    private void ReloadBoqChaptersOnly()
    {
        _suppressBoqFilterReload = true;
        try
        {
            BoqCatalogChapterOptions.Clear();
            foreach (var c in _boqCatalogRepo.GetChapters(BoqCatalogVersionFilter, BoqCatalogSpecialtyFilter))
                BoqCatalogChapterOptions.Add(c);
            BoqCatalogChapterFilter = "全部";
        }
        finally
        {
            _suppressBoqFilterReload = false;
        }
    }

    private void SearchStandardBoqCatalog()
    {
        StandardBoqEntries.Clear();
        if (!_boqCatalogRepo.IsAvailable) return;

        var rows = _boqCatalogRepo.Search(
            BoqCatalogVersionFilter,
            BoqCatalogSpecialtyFilter,
            BoqCatalogChapterFilter,
            BoqCatalogSearchText,
            limit: 300);
        foreach (var r in rows)
            StandardBoqEntries.Add(r);
        SelectedStandardBoqEntry = StandardBoqEntries.FirstOrDefault();
    }

    private void RefreshQuickSuggestions()
    {
        QuickSuggestions.Clear();
        var kw = QuickInputText?.Trim() ?? string.Empty;
        if (kw.Length < 1)
        {
            IsQuickPopupOpen = false;
            return;
        }

        if (_boqCatalogRepo.IsAvailable)
        {
            var boqMatches = _boqCatalogRepo.Search(BoqCatalogVersionFilter, "全部", "全部", kw, limit: 12);
            foreach (var b in boqMatches)
            {
                QuickSuggestions.Add(new QuickSuggestionItem
                {
                    IsBoq = true,
                    Badge = b.DisplayBadge,
                    Code = b.Code,
                    Name = b.Name,
                    Unit = b.Unit,
                    Extra = b.Specialty,
                    BoqEntry = b
                });
            }
        }

        var quotaMatches = _catalogRepo.Search(kw, "全部", QuotaLibraryFilter, limit: 8);
        foreach (var q in quotaMatches)
        {
            QuickSuggestions.Add(new QuickSuggestionItem
            {
                IsBoq = false,
                Badge = "定额",
                Code = q.Code,
                Name = q.Name,
                Unit = q.Unit,
                Extra = q.Specialty,
                QuotaEntry = q
            });
        }

        SelectedQuickSuggestion = QuickSuggestions.FirstOrDefault();
        IsQuickPopupOpen = QuickSuggestions.Count > 0;
    }

    private void NotifyUndoRedoChanged()
    {
        OnPropertyChanged(nameof(CanUndo));
        OnPropertyChanged(nameof(CanRedo));
    }

    // ---------------- File Commands ----------------

    [RelayCommand]
    private void NewProject()
    {
        _undoRedo.Clear();
        NotifyUndoRedoChanged();

        var proj = new CostProject
        {
            Code = "GC-001",
            Name = "新建工程项目",
            TaxMode = TaxMode.General,
            VatRate = 9m,
            BuildingArea = 1000m
        };
        var single = new SingleProject { Code = "DX-01", Name = "1#单项工程", SortOrder = 1, BuildingArea = 1000m };
        var unit = new UnitProject
        {
            Code = "DW-01",
            Name = "建筑与装饰工程",
            Specialty = "土建工程",
            SortOrder = 1,
            BuildingArea = 1000m,
            FeeProgramRows = FeeTemplateFactory.CreateStandardFeeProgram(TaxMode.General, PricingStandardVersion.Gb2024, 9m),
            OtherItems = OtherItemsTemplateFactory.CreateStandardOtherItems(),
            BoqItems =
            [
                new BoqItem { SortOrder = 1, IsSectionHeader = true, Code = "0101", Name = "第一部分 分部分项工程" }
            ]
        };
        single.UnitProjects.Add(unit);
        proj.SingleProjects.Add(single);

        CurrentProject = proj;
        CurrentFilePath = string.Empty;
        IsDirty = true;
        RecalculateInternal("已创建空白工程");
    }

    [RelayCommand]
    private void OpenProject()
    {
        var dlg = new OpenFileDialog
        {
            Filter = "CostCraft 工程文件 (*.cost)|*.cost|所有文件 (*.*)|*.*",
            Title = "打开工程文件"
        };
        if (dlg.ShowDialog() != true) return;

        try
        {
            OpenProjectFromPath(dlg.FileName);
        }
        catch (Exception ex)
        {
            MessageBox.Show($"打开工程失败：{ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    public void OpenProjectFromPath(string filePath)
    {
        var loaded = _projectRepo.Load(filePath);
        _undoRedo.Clear();
        NotifyUndoRedoChanged();
        CurrentProject = loaded;
        CurrentFilePath = filePath;
        BoqCatalogVersionFilter = loaded.StandardVersion == PricingStandardVersion.Gb2024 ? "24清单" : "13清单";
        IsDirty = false;
        IsStartPageVisible = false;
        RebuildTreeAndSelectFirst();
        RefreshRecentProjects(loaded, filePath);
        OnPropertyChanged(nameof(CurrentProject));
        OnPropertyChanged(nameof(SelectedTaxMode));
        OnPropertyChanged(nameof(SelectedStandardVersion));
        OnPropertyChanged(nameof(WindowTitle));
        StatusMessage = $"已打开工程: {filePath}";
    }

    [RelayCommand]
    private void SaveProject()
    {
        if (string.IsNullOrWhiteSpace(CurrentFilePath))
        {
            SaveProjectAs();
            return;
        }

        try
        {
            _projectRepo.Save(CurrentProject, CurrentFilePath);
            IsDirty = false;
            RefreshRecentProjects(CurrentProject, CurrentFilePath);
            StatusMessage = $"工程已保存至: {CurrentFilePath}";
        }
        catch (Exception ex)
        {
            MessageBox.Show($"保存工程失败：{ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    [RelayCommand]
    private void SaveProjectAs()
    {
        var dlg = new SaveFileDialog
        {
            Filter = "CostCraft 工程文件 (*.cost)|*.cost",
            FileName = $"{CurrentProject.Name}.cost",
            Title = "另存为工程文件"
        };
        if (dlg.ShowDialog() != true) return;

        CurrentFilePath = dlg.FileName;
        SaveProject();
    }

    [RelayCommand]
    private void ExportExcelReport()
    {
        if (ActiveUnitProject is null) return;
        var dlg = new SaveFileDialog
        {
            Filter = "Excel 工作簿 (*.xlsx)|*.xlsx",
            FileName = $"{ActiveUnitProject.Name}-造价报表.xlsx",
            Title = "导出 GB/T 50500 造价报表"
        };
        if (dlg.ShowDialog() != true) return;

        try
        {
            PricingEngine.RecalculateProject(CurrentProject);
            ExcelReportService.ExportUnitProjectReport(CurrentProject, ActiveUnitProject, dlg.FileName);
            StatusMessage = $"已导出多表造价报表: {dlg.FileName}";
            MessageBox.Show($"报表导出成功：\n{dlg.FileName}", "导出完成", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show($"导出 Excel 报表失败：{ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    [RelayCommand]
    private void ImportXmlProject()
    {
        var dlg = new OpenFileDialog
        {
            Filter = "造价接口文件 (*.cos4;*.xml;*.zbs;*.tbs)|*.cos4;*.xml;*.zbs;*.tbs|广东 COS4 接口 (*.cos4)|*.cos4|XML 接口 (*.xml;*.zbs;*.tbs)|*.xml;*.zbs;*.tbs|所有文件 (*.*)|*.*",
            Title = "导入 COS4 / XML 造价接口文件"
        };
        if (dlg.ShowDialog() != true) return;

        try
        {
            ImportXmlDirect(dlg.FileName);
            MessageBox.Show($"已成功导入造价工程：\n{CurrentProject.Name}\n工程总造价：{CurrentProject.TotalCost:#,##0.00} 元", "导入成功", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show($"导入接口文件失败：{ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    [RelayCommand]
    private void ExportCos4Project()
    {
        var dlg = new SaveFileDialog
        {
            Filter = "广东 COS4 造价接口 (*.cos4)|*.cos4",
            FileName = $"{CurrentProject.Name}_{DateTime.Now:yyyyMMddHHmm}.COS4",
            Title = "导出广东 COS4 (DBJ/T 15-145-2025) 造价接口"
        };
        if (dlg.ShowDialog() != true) return;

        try
        {
            ExportXmlDirect(dlg.FileName);
            MessageBox.Show($"COS4 造价接口文件导出成功：\n{dlg.FileName}", "导出完成", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show($"导出 COS4 失败：{ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    [RelayCommand]
    private void ExportXmlProject()
    {
        var dlg = new SaveFileDialog
        {
            Filter = "造价接口 XML 文件 (*.xml)|*.xml|广东 COS4 造价接口 (*.cos4)|*.cos4",
            FileName = $"{CurrentProject.Name}.xml",
            Title = "导出 GB/T 50500 XML / COS4 造价接口"
        };
        if (dlg.ShowDialog() != true) return;

        try
        {
            ExportXmlDirect(dlg.FileName);
            MessageBox.Show($"造价接口文件导出成功：\n{dlg.FileName}", "导出完成", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show($"导出 XML 失败：{ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    [RelayCommand]
    private void ImportBoqExcel()
    {
        if (ActiveUnitProject is null) return;
        var dlg = new OpenFileDialog
        {
            Filter = "Excel 文件 (*.xlsx)|*.xlsx",
            Title = "导入 Excel 工程量清单"
        };
        if (dlg.ShowDialog() != true) return;

        try
        {
            var imported = ExcelBoqService.ImportBoqFromExcel(dlg.FileName);
            if (imported.Count == 0)
            {
                MessageBox.Show("未在 Excel 中识别到有效清单行。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            RecordUndoPoint();
            var nextSort = ActiveUnitProject.BoqItems.Count > 0
                ? ActiveUnitProject.BoqItems.Max(b => b.SortOrder) + 1
                : 1;
            foreach (var item in imported)
            {
                item.SortOrder = nextSort++;
                ActiveUnitProject.BoqItems.Add(item);
            }

            IsDirty = true;
            RecalculateInternal($"已导入 {imported.Count} 条清单记录");
        }
        catch (Exception ex)
        {
            MessageBox.Show($"导入清单失败：{ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    [RelayCommand]
    private void ExportQuotaTemplate()
    {
        var dlg = new SaveFileDialog
        {
            Filter = "Excel 模板 (*.xlsx)|*.xlsx",
            FileName = "CostCraft-定额库导入模板.xlsx",
            Title = "导出定额库导入模板"
        };
        if (dlg.ShowDialog() != true) return;

        try
        {
            ExcelBoqService.ExportQuotaTemplate(dlg.FileName);
            StatusMessage = $"已生成定额导入模板: {dlg.FileName}";
        }
        catch (Exception ex)
        {
            MessageBox.Show($"导出模板失败：{ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    [RelayCommand]
    private void ImportQuotaExcel()
    {
        var dlg = new OpenFileDialog
        {
            Filter = "Excel 文件 (*.xlsx)|*.xlsx",
            Title = "从 Excel 导入企业/地方定额库"
        };
        if (dlg.ShowDialog() != true) return;

        try
        {
            var entries = ExcelBoqService.ImportQuotaCatalogFromExcel(dlg.FileName);
            if (entries.Count == 0)
            {
                MessageBox.Show("未从 Excel 读取到定额条目，请先导出模板核对格式。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            _catalogRepo.UpsertBatch(entries);
            CatalogSpecialties.Clear();
            LoadCatalogData();
            StatusMessage = $"已导入 {entries.Count} 条定额至本地定额库";
        }
        catch (Exception ex)
        {
            MessageBox.Show($"导入定额库失败：{ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    // ---------------- Undo / Redo ----------------

    [RelayCommand]
    private void Undo()
    {
        var restored = _undoRedo.Undo(CurrentProject);
        if (restored is null) return;
        CurrentProject = restored;
        NotifyUndoRedoChanged();
        IsDirty = true;
        RecalculateInternal("已撤销上一步操作");
    }

    [RelayCommand]
    private void Redo()
    {
        var restored = _undoRedo.Redo(CurrentProject);
        if (restored is null) return;
        CurrentProject = restored;
        NotifyUndoRedoChanged();
        IsDirty = true;
        RecalculateInternal("已重做操作");
    }

    // ---------------- Tree Hierarchy Commands ----------------

    [RelayCommand]
    private void AddSingleProject()
    {
        RecordUndoPoint();
        var nextIdx = CurrentProject.SingleProjects.Count + 1;
        var single = new SingleProject
        {
            Code = $"DX-{nextIdx:00}",
            Name = $"{nextIdx}#单项工程",
            SortOrder = nextIdx,
            BuildingArea = 1000m,
            UnitProjects =
            [
                new UnitProject
                {
                    Code = $"DW-{nextIdx:00}01",
                    Name = "建筑与装饰工程",
                    Specialty = "土建工程",
                    SortOrder = 1,
                    BuildingArea = 1000m,
                    FeeProgramRows = FeeTemplateFactory.CreateFeeProgram(CurrentProject.TaxMode, CurrentProject.StandardVersion, CurrentProject.RegionName, CurrentProject.VatRate),
                    OtherItems = OtherItemsTemplateFactory.CreateStandardOtherItems()
                }
            ]
        };
        CurrentProject.SingleProjects.Add(single);
        IsDirty = true;
        RecalculateInternal($"已新增单项工程 {single.Name}");
    }

    [RelayCommand]
    private void AddUnitProject()
    {
        var targetSingle = ActiveSingleProject ?? CurrentProject.SingleProjects.FirstOrDefault();
        if (targetSingle is null) return;

        RecordUndoPoint();
        var nextIdx = targetSingle.UnitProjects.Count + 1;
        var unit = new UnitProject
        {
            Code = $"DW-{nextIdx:00}",
            Name = $"新增单位工程 {nextIdx}",
            Specialty = "土建工程",
            SortOrder = nextIdx,
            BuildingArea = targetSingle.BuildingArea,
            FeeProgramRows = FeeTemplateFactory.CreateFeeProgram(CurrentProject.TaxMode, CurrentProject.StandardVersion, CurrentProject.RegionName, CurrentProject.VatRate),
            OtherItems = OtherItemsTemplateFactory.CreateStandardOtherItems()
        };
        targetSingle.UnitProjects.Add(unit);
        ActiveUnitProject = unit;
        IsDirty = true;
        RecalculateInternal($"已新增单位工程 {unit.Name}");
    }

    [RelayCommand]
    private void DeleteSelectedNode()
    {
        if (SelectedTreeNode is null) return;
        if (SelectedTreeNode.Kind == TreeNodeKind.Project) return;

        if (SelectedTreeNode.Kind == TreeNodeKind.UnitProject && SelectedTreeNode.SingleProject is { } sp && SelectedTreeNode.UnitProject is { } up)
        {
            if (sp.UnitProjects.Count <= 1)
            {
                MessageBox.Show("每个单项工程至少保留一个单位工程。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            RecordUndoPoint();
            sp.UnitProjects.Remove(up);
            ActiveUnitProject = sp.UnitProjects.FirstOrDefault();
            IsDirty = true;
            RecalculateInternal($"已删除单位工程 {up.Name}");
        }
        else if (SelectedTreeNode.Kind == TreeNodeKind.SingleProject && SelectedTreeNode.SingleProject is { } single)
        {
            if (CurrentProject.SingleProjects.Count <= 1)
            {
                MessageBox.Show("工程项目至少保留一个单项工程。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            RecordUndoPoint();
            CurrentProject.SingleProjects.Remove(single);
            ActiveSingleProject = CurrentProject.SingleProjects.FirstOrDefault();
            ActiveUnitProject = ActiveSingleProject?.UnitProjects.FirstOrDefault();
            IsDirty = true;
            RecalculateInternal($"已删除单项工程 {single.Name}");
        }
    }

    public bool RenameTreeNode(ProjectTreeNode node, string newName)
    {
        var trimmed = newName.Trim();
        if (string.IsNullOrWhiteSpace(trimmed)) return false;

        RecordUndoPoint();
        switch (node.Kind)
        {
            case TreeNodeKind.Project:
                CurrentProject.Name = trimmed;
                break;
            case TreeNodeKind.SingleProject when node.SingleProject is not null:
                node.SingleProject.Name = trimmed;
                break;
            case TreeNodeKind.UnitProject when node.UnitProject is not null:
                node.UnitProject.Name = trimmed;
                break;
            default:
                return false;
        }

        IsDirty = true;
        RefreshAllViews($"已重命名为：{trimmed}");
        return true;
    }

    [RelayCommand]
    private void ToggleSectionTree() => IsSectionTreeOpen = !IsSectionTreeOpen;

    public void AddNamedSectionHeader(string? customName = null, bool selectSection = true)
    {
        if (ActiveUnitProject is null) return;
        RecordUndoPoint();
        var ordered = ActiveUnitProject.BoqItems.OrderBy(b => b.SortOrder).ToList();
        var nextSecNum = ordered.Count(b => b.IsSectionHeader) + 1;
        var item = new BoqItem
        {
            SortOrder = ordered.Count + 1,
            IsSectionHeader = true,
            Code = $"01{nextSecNum:00}",
            Name = string.IsNullOrWhiteSpace(customName) ? "新建分部工程" : customName.Trim(),
            Unit = string.Empty,
            Quantity = 0m
        };

        ordered.Add(item);
        ActiveUnitProject.BoqItems = ordered;
        ResequenceBoq();
        if (selectSection)
            _activeSectionFilterId = item.Id;

        IsDirty = true;
        RecalculateInternal($"已新增分部工程：{item.Name}");
        SelectedBoqItem = BoqItems.FirstOrDefault(b => b.Id == item.Id);
    }

    public bool RenameSectionHeader(BoqItem sectionItem, string newName)
    {
        if (ActiveUnitProject is null || !sectionItem.IsSectionHeader) return false;
        var trimmed = newName.Trim();
        if (string.IsNullOrWhiteSpace(trimmed)) return false;

        RecordUndoPoint();
        sectionItem.Name = trimmed;
        IsDirty = true;
        RefreshAllViews($"已重命名分部工程：{trimmed}");
        return true;
    }

    [RelayCommand]
    private void DeleteSelectedSection()
    {
        if (ActiveUnitProject is null || SelectedSectionNode is null || SelectedSectionNode.IsRoot || SelectedSectionNode.SectionItem is not { } sec)
            return;

        var ordered = ActiveUnitProject.BoqItems.OrderBy(b => b.SortOrder).ToList();
        var startIdx = ordered.IndexOf(sec);
        if (startIdx < 0) return;

        var children = new List<BoqItem>();
        for (int i = startIdx + 1; i < ordered.Count && !ordered[i].IsSectionHeader; i++)
            children.Add(ordered[i]);

        bool deleteChildren = false;
        if (children.Count > 0)
        {
            var result = MessageBox.Show(
                $"分部“{sec.Name}”下包含 {children.Count} 条清单子目。\n选择【是】连同分部及子目一并删除；选择【否】仅移除分部标题；选择【取消】放弃。",
                "删除分部工程",
                MessageBoxButton.YesNoCancel,
                MessageBoxImage.Question);
            if (result == MessageBoxResult.Cancel) return;
            deleteChildren = result == MessageBoxResult.Yes;
        }

        RecordUndoPoint();
        ActiveUnitProject.BoqItems.Remove(sec);
        if (deleteChildren)
        {
            foreach (var c in children)
                ActiveUnitProject.BoqItems.Remove(c);
        }

        if (_activeSectionFilterId == sec.Id)
            _activeSectionFilterId = null;

        ResequenceBoq();
        IsDirty = true;
        RecalculateInternal($"已删除分部工程：{sec.Name}");
    }

    // ---------------- GCCP Drawer & Quick Input Commands ----------------

    [RelayCommand]
    private void OpenBoqGuidanceQueryWindow()
    {
        ActiveTabIndex = 0;
        RequestOpenQueryWindow?.Invoke(0);
    }

    [RelayCommand]
    private void OpenBoqDrawer()
    {
        ActiveTabIndex = 0;
        QueryDrawerTabIndex = 0;
        RequestOpenQueryWindow?.Invoke(1);
    }

    [RelayCommand]
    private void OpenQuotaDrawer()
    {
        ActiveTabIndex = 0;
        QueryDrawerTabIndex = 1;
        RequestOpenQueryWindow?.Invoke(2);
    }

    [RelayCommand]
    private void OpenResourceQueryWindow()
    {
        ActiveTabIndex = 0;
        RequestOpenQueryWindow?.Invoke(3);
    }

    [RelayCommand]
    private void ToggleQueryDrawer() => IsQueryDrawerOpen = !IsQueryDrawerOpen;

    [RelayCommand]
    private void InsertSelectedStandardBoq()
    {
        if (SelectedStandardBoqEntry is null) return;
        InsertStandardBoqEntry(SelectedStandardBoqEntry, 1m);
    }

    public void InsertStandardBoqEntry(StandardBoqEntry entry, decimal quantity = 1m)
    {
        if (ActiveUnitProject is null) return;
        RecordUndoPoint();
        var fullCode = PricingEngine.GenerateNext12DigitBoqCode(ActiveUnitProject, entry.Code);
        var item = new BoqItem
        {
            IsSectionHeader = false,
            Code = fullCode,
            Name = entry.Name,
            FeatureDescription = AutoFillBoqFeatureTemplate ? entry.FeatureTemplate : string.Empty,
            Unit = string.IsNullOrWhiteSpace(entry.Unit) ? "项" : entry.Unit,
            Quantity = quantity > 0m ? quantity : 1m
        };
        InsertBoqAfterSelection(item, $"已插入{entry.StandardVersion} [{fullCode}] {item.Name}");
    }

    public void InsertStandardBoqWithQuotas(StandardBoqEntry entry, IReadOnlyList<QuotaCatalogEntry> quotas, decimal quantity = 1m)
    {
        if (ActiveUnitProject is null) return;
        RecordUndoPoint();
        var fullCode = PricingEngine.GenerateNext12DigitBoqCode(ActiveUnitProject, entry.Code);
        var qVal = quantity > 0m ? quantity : 1m;
        var item = new BoqItem
        {
            IsSectionHeader = false,
            Code = fullCode,
            Name = entry.Name,
            FeatureDescription = AutoFillBoqFeatureTemplate ? entry.FeatureTemplate : string.Empty,
            Unit = string.IsNullOrWhiteSpace(entry.Unit) ? "项" : entry.Unit,
            Quantity = qVal
        };

        foreach (var qEntry in quotas)
        {
            var qQty = EstimateDefaultQuotaQty(qVal, qEntry.Unit);
            item.QuotaItems.Add(QuotaConverter.CreateQuotaFromCatalog(qEntry, qQty));
        }

        InsertBoqAfterSelection(item, $"已插入清单 [{fullCode}] {item.Name} 并套用 {quotas.Count} 条定额");
    }

    public void ReplaceSelectedBoqWithEntry(StandardBoqEntry entry)
    {
        if (ActiveUnitProject is null || SelectedBoqItem is null || SelectedBoqItem.IsSectionHeader)
        {
            MessageBox.Show("替换清单前请先选中一条非分部标题的清单子目。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        RecordUndoPoint();
        var fullCode = PricingEngine.GenerateNext12DigitBoqCode(ActiveUnitProject, entry.Code);
        SelectedBoqItem.Code = fullCode;
        SelectedBoqItem.Name = entry.Name;
        if (AutoFillBoqFeatureTemplate)
            SelectedBoqItem.FeatureDescription = entry.FeatureTemplate;
        if (!string.IsNullOrWhiteSpace(entry.Unit))
            SelectedBoqItem.Unit = entry.Unit;

        IsDirty = true;
        RecalculateInternal($"已替换清单为 [{fullCode}] {entry.Name}");
    }

    public void AttachMultipleCatalogQuotas(IReadOnlyList<QuotaCatalogEntry> entries)
    {
        if (entries.Count == 0) return;
        if (SelectedBoqItem is null || SelectedBoqItem.IsSectionHeader)
        {
            MessageBox.Show("请先在分部分项中选择一条非分部标题的清单子目，再插入定额子目。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        RecordUndoPoint();
        QuotaItem? lastAdded = null;
        foreach (var entry in entries)
        {
            var qty = EstimateDefaultQuotaQty(SelectedBoqItem.Quantity, entry.Unit);
            lastAdded = QuotaConverter.CreateQuotaFromCatalog(entry, qty);
            SelectedBoqItem.QuotaItems.Add(lastAdded);
        }

        IsDirty = true;
        RecalculateInternal($"已插入 {entries.Count} 条定额子目至 [{SelectedBoqItem.Name}]");
        if (lastAdded is not null)
            SelectedQuotaItem = ActiveQuotas.FirstOrDefault(q => q.Id == lastAdded.Id) ?? ActiveQuotas.LastOrDefault();
    }

    public List<StandardBoqEntry> SearchStandardBoqs(string version, string specialty, string chapter, string? keyword, int limit = 300)
        => _boqCatalogRepo.IsAvailable
            ? _boqCatalogRepo.Search(version, specialty, chapter, keyword, limit)
            : [];

    public List<SqliteBoqCatalogRepository.BoqCatalogTreeNodeInfo> BuildBoqCatalogTree(string? standardVersion)
        => _boqCatalogRepo.IsAvailable
            ? _boqCatalogRepo.BuildHierarchyTree(standardVersion)
            : [];

    public List<StandardBoqEntry> SearchStandardBoqsByPrefix(string? version, string? codePrefix, string? keyword, int limit = 500)
        => _boqCatalogRepo.IsAvailable
            ? _boqCatalogRepo.SearchByCodePrefix(version, codePrefix, keyword, limit)
            : [];

    public List<(string LibraryName, string Specialty, string MinCode, int Count)> GetQuotaChapterTree(string? libraryName = null)
        => _catalogRepo.GetQuotaChapterTree(libraryName);

    public List<string> GetBoqSpecialties(string version)
        => _boqCatalogRepo.IsAvailable ? _boqCatalogRepo.GetSpecialties(version) : ["全部"];

    public List<string> GetBoqChapters(string version, string specialty)
        => _boqCatalogRepo.IsAvailable ? _boqCatalogRepo.GetChapters(version, specialty) : ["全部"];

    public List<QuotaCatalogEntry> SuggestQuotasForStandardBoq(string? code, string? name, string? unit, int limit = 60)
        => _catalogRepo.SuggestQuotasForBoq(code, name, unit, limit);

    public List<QuotaCatalogEntry> SearchCatalogQuotasList(string? keyword, string? specialty, string? library, int limit = 200)
        => _catalogRepo.Search(keyword, specialty, library, limit);

    public List<QuotaCatalogEntry> SearchUserCustomQuotasList(string? keyword, int limit = 200)
        => _catalogRepo.SearchUserCustomQuotas(keyword, limit);

    public List<CatalogResourceEntry> SearchCatalogResourcesList(string? keyword, Domain.Enums.ResourceCategory? cat = null, int limit = 200)
        => _catalogRepo.SearchResources(keyword, cat, limit);

    public void AttachOrReplaceResourceInSelectedQuota(CatalogResourceEntry entry, bool replaceSelected)
    {
        if (SelectedQuotaItem is null)
        {
            MessageBox.Show("请先选中一条【定/换】定额子目，再添加或替换工料机。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        RecordUndoPoint();
        if (replaceSelected && SelectedQuotaResource is not null && IsQuotaResourceEditable)
        {
            SelectedQuotaResource.ResourceCode = entry.ResourceCode;
            SelectedQuotaResource.Name = entry.Name;
            SelectedQuotaResource.Spec = entry.Spec;
            SelectedQuotaResource.Category = entry.Category;
            SelectedQuotaResource.Unit = entry.Unit;
            SelectedQuotaResource.BasePrice = entry.BasePrice;
            SelectedQuotaResource.MarketPrice = entry.MarketPrice > 0m ? entry.MarketPrice : entry.BasePrice;
            SelectedQuotaItem.ConversionNote = string.IsNullOrWhiteSpace(SelectedQuotaItem.ConversionNote)
                ? $"[换: 替换材料→{entry.Name}]"
                : $"{SelectedQuotaItem.ConversionNote} [换: 替换材料→{entry.Name}]";
            IsDirty = true;
            RecalculateInternal($"已替换工料机为 [{entry.Name}]");
        }
        else
        {
            SelectedQuotaItem.Resources.Add(new QuotaResourceLine
            {
                ResourceCode = entry.ResourceCode,
                Name = entry.Name,
                Spec = entry.Spec,
                Category = entry.Category,
                Unit = entry.Unit,
                Consumption = 1m,
                BasePrice = entry.BasePrice,
                MarketPrice = entry.MarketPrice > 0m ? entry.MarketPrice : entry.BasePrice
            });
            IsDirty = true;
            RecalculateInternal($"已添加工料机 [{entry.Name}] 至 [{SelectedQuotaItem.Code}]");
        }
    }

    public void InsertSupplementaryBoq(BoqItem item)
    {
        if (ActiveUnitProject is null) return;
        RecordUndoPoint();
        InsertBoqAfterSelection(item, $"已插入补充清单 [{item.Code}] {item.Name}");
    }

    public void AttachSupplementaryQuota(QuotaItem quota)
    {
        if (SelectedBoqItem is null || SelectedBoqItem.IsSectionHeader)
        {
            MessageBox.Show("请先在分部分项中选择一条非分部标题的清单子目。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        RecordUndoPoint();
        SelectedBoqItem.QuotaItems.Add(quota);
        IsDirty = true;
        RecalculateInternal($"已新增补充定额 {quota.Code} {quota.Name}");
        SelectedQuotaItem = ActiveQuotas.LastOrDefault();
    }

    public void SaveCustomCatalogQuota(QuotaCatalogEntry entry)
    {
        _catalogRepo.UpsertBatch([entry]);
        CatalogSpecialties.Clear();
        LoadCatalogData();
        SelectedCatalogEntry = CatalogEntries.FirstOrDefault(c => c.Code == entry.Code) ?? CatalogEntries.FirstOrDefault();
        StatusMessage = $"已保存自定义定额 [{entry.Code}] {entry.Name} 至定额库";
    }

    [RelayCommand]
    private void DeleteSelectedCatalogQuota()
    {
        if (SelectedCatalogEntry is null) return;
        var res = MessageBox.Show(
            $"确定从本地定额库删除 [{SelectedCatalogEntry.Code}] {SelectedCatalogEntry.Name} 吗？",
            "确认删除定额",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);
        if (res != MessageBoxResult.Yes) return;

        _catalogRepo.Delete(SelectedCatalogEntry.Id);
        CatalogSpecialties.Clear();
        LoadCatalogData();
        StatusMessage = "已从本地定额库删除选中定额";
    }

    public void ExecuteQuickInsert(QuickSuggestionItem? suggestion = null)
    {
        var target = suggestion ?? SelectedQuickSuggestion ?? QuickSuggestions.FirstOrDefault();
        if (target is null) return;

        if (target.IsBoq && target.BoqEntry is not null)
        {
            InsertStandardBoqEntry(target.BoqEntry, 1m);
        }
        else if (!target.IsBoq && target.QuotaEntry is not null)
        {
            if (SelectedBoqItem is null || SelectedBoqItem.IsSectionHeader)
            {
                MessageBox.Show("套用定额前请先选中一条清单子目。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            var qty = EstimateDefaultQuotaQty(SelectedBoqItem.Quantity, target.QuotaEntry.Unit);
            AttachCatalogQuotaToSelectedBoq(target.QuotaEntry, qty);
        }

        QuickInputText = string.Empty;
        IsQuickPopupOpen = false;
    }

    private void InsertBoqAfterSelection(BoqItem item, string message)
    {
        if (ActiveUnitProject is null) return;
        var ordered = ActiveUnitProject.BoqItems.OrderBy(b => b.SortOrder).ToList();

        int insertIdx;
        if (item.IsSectionHeader)
        {
            if (_activeSectionFilterId is { } secId)
            {
                var secStart = ordered.FindIndex(b => b.IsSectionHeader && b.Id == secId);
                insertIdx = secStart >= 0 ? secStart + 1 : ordered.Count;
                while (secStart >= 0 && insertIdx < ordered.Count && !ordered[insertIdx].IsSectionHeader)
                    insertIdx++;
                _activeSectionFilterId = item.Id;
            }
            else
            {
                insertIdx = SelectedBoqItem is not null ? ordered.IndexOf(SelectedBoqItem) + 1 : ordered.Count;
            }
        }
        else if (SelectedBoqItem is not null)
        {
            insertIdx = ordered.IndexOf(SelectedBoqItem) + 1;
        }
        else if (_activeSectionFilterId is { } secId)
        {
            var secStart = ordered.FindIndex(b => b.IsSectionHeader && b.Id == secId);
            insertIdx = secStart >= 0 ? secStart + 1 : ordered.Count;
            while (secStart >= 0 && insertIdx < ordered.Count && !ordered[insertIdx].IsSectionHeader)
                insertIdx++;
        }
        else
        {
            insertIdx = ordered.Count;
        }

        if (insertIdx < 0 || insertIdx > ordered.Count)
            insertIdx = ordered.Count;

        ordered.Insert(insertIdx, item);
        ActiveUnitProject.BoqItems = ordered;
        ResequenceBoq();
        IsDirty = true;
        RecalculateInternal(message);
        SelectedBoqItem = BoqItems.FirstOrDefault(b => b.Id == item.Id);
        if (SelectedBoqItem is not null)
            RequestScrollToBoq?.Invoke(SelectedBoqItem);
    }

    // ---------------- BOQ & Quota Commands ----------------

    [RelayCommand]
    private void AddSectionHeader()
    {
        if (ActiveUnitProject is null) return;
        RecordUndoPoint();
        var nextSort = ActiveUnitProject.BoqItems.Count > 0 ? ActiveUnitProject.BoqItems.Max(b => b.SortOrder) + 1 : 1;
        var item = new BoqItem
        {
            SortOrder = nextSort,
            IsSectionHeader = true,
            Code = "0100",
            Name = "新建分部工程",
            Unit = string.Empty,
            Quantity = 0m
        };
        InsertBoqAfterSelection(item, "已插入分部标题行");
    }

    [RelayCommand]
    private void AddBoqItem()
    {
        if (ActiveUnitProject is null) return;
        RecordUndoPoint();
        var nextSort = ActiveUnitProject.BoqItems.Count > 0 ? ActiveUnitProject.BoqItems.Max(b => b.SortOrder) + 1 : 1;
        var item = new BoqItem
        {
            SortOrder = nextSort,
            IsSectionHeader = false,
            Code = $"BC{nextSort:000}",
            Name = "补充清单项目",
            FeatureDescription = "1.项目特征待补充",
            Unit = "m3",
            Quantity = 100m
        };
        InsertBoqAfterSelection(item, "已新增补充清单项");
    }

    [RelayCommand]
    private void DeleteBoqItem()
    {
        if (ActiveUnitProject is null || SelectedBoqItem is null) return;
        RecordUndoPoint();
        ActiveUnitProject.BoqItems.Remove(SelectedBoqItem);
        ResequenceBoq();
        IsDirty = true;
        RecalculateInternal("已删除清单项");
    }

    [RelayCommand]
    private void MoveBoqUp()
    {
        if (ActiveUnitProject is null || SelectedBoqItem is null) return;
        var ordered = ActiveUnitProject.BoqItems.OrderBy(b => b.SortOrder).ToList();
        var idx = ordered.IndexOf(SelectedBoqItem);
        if (idx <= 0) return;

        RecordUndoPoint();
        (ordered[idx - 1], ordered[idx]) = (ordered[idx], ordered[idx - 1]);
        ActiveUnitProject.BoqItems = ordered;
        ResequenceBoq();
        IsDirty = true;
        RecalculateInternal("已上移清单行");
    }

    [RelayCommand]
    private void MoveBoqDown()
    {
        if (ActiveUnitProject is null || SelectedBoqItem is null) return;
        var ordered = ActiveUnitProject.BoqItems.OrderBy(b => b.SortOrder).ToList();
        var idx = ordered.IndexOf(SelectedBoqItem);
        if (idx < 0 || idx >= ordered.Count - 1) return;

        RecordUndoPoint();
        (ordered[idx + 1], ordered[idx]) = (ordered[idx], ordered[idx + 1]);
        ActiveUnitProject.BoqItems = ordered;
        ResequenceBoq();
        IsDirty = true;
        RecalculateInternal("已下移清单行");
    }

    [RelayCommand]
    private void PasteBoqFromClipboard()
    {
        if (ActiveUnitProject is null) return;
        if (!Clipboard.ContainsText())
        {
            StatusMessage = "剪贴板为空，可从 Excel 复制[编码/名称/特征/单位/工程量]列后粘贴";
            return;
        }

        var text = Clipboard.GetText();
        var lines = text.Split(["\r\n", "\n"], StringSplitOptions.RemoveEmptyEntries);
        if (lines.Length == 0) return;

        RecordUndoPoint();
        var nextSort = ActiveUnitProject.BoqItems.Count > 0 ? ActiveUnitProject.BoqItems.Max(b => b.SortOrder) + 1 : 1;
        var added = 0;
        foreach (var line in lines)
        {
            var cols = line.Split('\t');
            if (cols.Length < 2) continue;

            var code = cols[0].Trim();
            var name = cols[1].Trim();
            if (string.IsNullOrWhiteSpace(code) && string.IsNullOrWhiteSpace(name)) continue;

            var feature = cols.Length > 2 ? cols[2].Trim() : string.Empty;
            var unit = cols.Length > 3 ? cols[3].Trim() : "项";
            decimal qty = 0m;
            if (cols.Length > 4)
                decimal.TryParse(cols[4].Trim().Replace(",", ""), NumberStyles.Any, CultureInfo.InvariantCulture, out qty);

            var isHeader = string.IsNullOrWhiteSpace(unit) && qty == 0m;
            ActiveUnitProject.BoqItems.Add(new BoqItem
            {
                SortOrder = nextSort++,
                IsSectionHeader = isHeader,
                Code = code,
                Name = name,
                FeatureDescription = feature,
                Unit = isHeader ? string.Empty : unit,
                Quantity = qty
            });
            added++;
        }

        if (added > 0)
        {
            IsDirty = true;
            RecalculateInternal($"从剪贴板粘贴导入 {added} 条清单");
        }
    }

    public void AttachCatalogQuotaToSelectedBoq(QuotaCatalogEntry entry, decimal quotaQuantity)
    {
        if (SelectedBoqItem is null || SelectedBoqItem.IsSectionHeader)
        {
            MessageBox.Show("请先在分部分项中选择一条非分部标题的清单子目。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        RecordUndoPoint();
        var quota = QuotaConverter.CreateQuotaFromCatalog(entry, quotaQuantity);
        SelectedBoqItem.QuotaItems.Add(quota);
        IsDirty = true;
        RecalculateInternal($"已套用定额 {quota.Code} {quota.Name}");
        SelectedQuotaItem = ActiveQuotas.LastOrDefault();
    }

    [RelayCommand]
    private void ApplySelectedCatalogQuota()
    {
        if (SelectedCatalogEntry is null) return;
        if (SelectedBoqItem is null || SelectedBoqItem.IsSectionHeader)
        {
            MessageBox.Show("请先在【分部分项】页签选中一条清单项，再套用定额。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var defaultQty = EstimateDefaultQuotaQty(SelectedBoqItem.Quantity, SelectedCatalogEntry.Unit);
        AttachCatalogQuotaToSelectedBoq(SelectedCatalogEntry, defaultQty);
        ActiveTabIndex = 0;
    }

    [RelayCommand]
    private void DeleteQuota()
    {
        if (SelectedBoqItem is null || SelectedQuotaItem is null) return;
        RecordUndoPoint();
        SelectedBoqItem.QuotaItems.Remove(SelectedQuotaItem);
        IsDirty = true;
        RecalculateInternal("已移除关联定额");
    }

    [RelayCommand]
    private void AddQuotaResource()
    {
        if (SelectedQuotaItem is null) return;
        RecordUndoPoint();
        SelectedQuotaItem.Resources.Add(new QuotaResourceLine
        {
            ResourceCode = $"ZDY-{SelectedQuotaItem.Resources.Count + 1:00}",
            Name = "新增工料机",
            Spec = "标准",
            Category = ResourceCategory.Material,
            Unit = "kg",
            Consumption = 1m,
            BasePrice = 10m,
            MarketPrice = 10m
        });
        IsDirty = true;
        RecalculateInternal("已新增工料机消耗行");
    }

    [RelayCommand]
    private void DeleteQuotaResource()
    {
        if (SelectedQuotaItem is null || SelectedQuotaResource is null) return;
        RecordUndoPoint();
        SelectedQuotaItem.Resources.Remove(SelectedQuotaResource);
        IsDirty = true;
        RecalculateInternal("已删除工料机行");
    }

    // ---------------- Measure / Other / Fee Commands ----------------

    [RelayCommand]
    private void AddMeasureItem()
    {
        if (ActiveUnitProject is null) return;
        RecordUndoPoint();
        var nextSort = ActiveUnitProject.MeasureItems.Count > 0 ? ActiveUnitProject.MeasureItems.Max(m => m.SortOrder) + 1 : 1;
        ActiveUnitProject.MeasureItems.Add(new MeasureItem
        {
            SortOrder = nextSort,
            Code = $"CS-{nextSort:00}",
            Name = "新增措施项目",
            MeasureKind = MeasureKind.LumpSum,
            CalculationBaseExpression = "FBFX_LM",
            Rate = 2.0m
        });
        IsDirty = true;
        RecalculateInternal("已新增措施项目");
    }

    [RelayCommand]
    private void DeleteMeasureItem()
    {
        if (ActiveUnitProject is null || SelectedMeasureItem is null) return;
        RecordUndoPoint();
        ActiveUnitProject.MeasureItems.Remove(SelectedMeasureItem);
        IsDirty = true;
        RecalculateInternal("已删除措施项目");
    }

    [RelayCommand]
    private void AddOtherItem()
    {
        AddOtherItemByKind(OtherItemKind.ProvisionalSum, "新增其他项目", "新增其他项目");
    }

    [RelayCommand]
    private void AddOtherProvisionalSum() =>
        AddOtherItemByKind(OtherItemKind.ProvisionalSum, "暂列金额", "已新增暂列金额");

    [RelayCommand]
    private void AddOtherProvisionalEstimate() =>
        AddOtherItemByKind(OtherItemKind.ProvisionalEstimate, "专业工程暂估价", "已新增暂估价项目");

    [RelayCommand]
    private void AddOtherDaywork() =>
        AddOtherItemByKind(OtherItemKind.Daywork, "计日工", "已新增计日工项目");

    [RelayCommand]
    private void AddOtherGeneralContracting() =>
        AddOtherItemByKind(OtherItemKind.GeneralContractingFee, "总承包服务费", "已新增总承包服务费");

    [RelayCommand]
    private void ResetStandardOtherItems()
    {
        if (ActiveUnitProject is null) return;
        if (ActiveUnitProject.OtherItems.Count > 0)
        {
            var confirm = MessageBox.Show(
                "确认按 GB/T 50500 标准重置“其他项目”为默认 5 项吗？现有其他项目行将被替换（可通过撤销恢复）。",
                "重置标准其他项目",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);
            if (confirm != MessageBoxResult.Yes) return;
        }

        RecordUndoPoint();
        ActiveUnitProject.OtherItems = OtherItemsTemplateFactory.CreateStandardOtherItems();
        IsDirty = true;
        RecalculateInternal("已按清单规范重置标准其他项目（5项）");
    }

    private void AddOtherItemByKind(OtherItemKind kind, string defaultName, string message)
    {
        if (ActiveUnitProject is null) return;
        RecordUndoPoint();
        var nextSort = ActiveUnitProject.OtherItems.Count > 0 ? ActiveUnitProject.OtherItems.Max(o => o.SortOrder) + 1 : 1;
        var item = new OtherItem
        {
            SortOrder = nextSort,
            Code = $"QT-{nextSort:00}",
            Name = defaultName,
            Kind = kind,
            Unit = "项",
            Quantity = 1m,
            UnitPrice = 0m
        };
        ActiveUnitProject.OtherItems.Add(item);
        IsDirty = true;
        RecalculateInternal(message);
        SelectedOtherItem = OtherItems.FirstOrDefault(o => o.Id == item.Id);
    }

    private void NotifyOtherBreakdownChanged()
    {
        OnPropertyChanged(nameof(OtherProvisionalSumTotal));
        OnPropertyChanged(nameof(OtherEstimateTotal));
        OnPropertyChanged(nameof(OtherDayworkTotal));
        OnPropertyChanged(nameof(OtherGeneralContractingTotal));
    }

    [RelayCommand]
    private void DeleteOtherItem()
    {
        if (ActiveUnitProject is null || SelectedOtherItem is null) return;
        RecordUndoPoint();
        ActiveUnitProject.OtherItems.Remove(SelectedOtherItem);
        IsDirty = true;
        RecalculateInternal("已删除其他项目");
    }

    [RelayCommand]
    private void AddFeeRow()
    {
        if (ActiveUnitProject is null) return;
        RecordUndoPoint();
        var nextSort = ActiveUnitProject.FeeProgramRows.Count > 0 ? ActiveUnitProject.FeeProgramRows.Max(f => f.SortOrder) + 1 : 1;
        ActiveUnitProject.FeeProgramRows.Add(new FeeProgramRow
        {
            SortOrder = nextSort,
            Code = $"U{nextSort}",
            Name = "自定义附加费",
            Formula = "F1 * RATE / 100",
            Rate = 1.0m,
            IsSystemRow = false
        });
        IsDirty = true;
        RecalculateInternal("已新增费用程序行");
    }

    [RelayCommand]
    private void DeleteFeeRow()
    {
        if (ActiveUnitProject is null || SelectedFeeRow is null) return;
        if (SelectedFeeRow.IsSystemRow)
        {
            MessageBox.Show("系统核心取费行（F1-F7）不允许直接删除，您可修改其公式或费率。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        RecordUndoPoint();
        ActiveUnitProject.FeeProgramRows.Remove(SelectedFeeRow);
        IsDirty = true;
        RecalculateInternal("已删除自定义费用行");
    }

    [RelayCommand]
    private void ResetFeeTemplate()
    {
        if (ActiveUnitProject is null) return;
        RecordUndoPoint();
        ActiveUnitProject.FeeProgramRows = FeeTemplateFactory.CreateStandardFeeProgram(CurrentProject.TaxMode, CurrentProject.StandardVersion, CurrentProject.VatRate);
        IsDirty = true;
        RecalculateInternal("已重置为 GB/T 50500 标准取费程序");
    }

    public void ApplyResourcePriceChange(ResourceSummaryRow row, decimal newPrice)
    {
        if (ActiveUnitProject is null) return;
        RecordUndoPoint();
        var count = PricingEngine.ApplyResourceMarketPrice(ActiveUnitProject, row.ResourceCode, newPrice);
        IsDirty = true;
        RecalculateInternal($"已同步调差 [{row.Name}] 至 {newPrice:N2} 元（影响 {count} 处定额）");
    }

    public static decimal EstimateDefaultQuotaQty(decimal boqQty, string quotaUnit) =>
        QuotaConverter.EstimateDefaultQuotaQty(boqQty, quotaUnit);

    private void ResequenceBoq()
    {
        if (ActiveUnitProject is null) return;
        ResequenceBoq(ActiveUnitProject);
    }

    private static void ResequenceBoq(UnitProject unit)
    {
        var idx = 0;
        foreach (var item in unit.BoqItems)
            item.SortOrder = ++idx;
    }

    // ---------------- MCP Bridge Helpers ----------------

    public UnitProject? FindUnitProject(string? unitProjectId)
    {
        if (string.IsNullOrWhiteSpace(unitProjectId))
            return ActiveUnitProject ?? CurrentProject.SingleProjects.FirstOrDefault()?.UnitProjects.FirstOrDefault();

        if (Guid.TryParse(unitProjectId.Trim(), out var gid))
        {
            foreach (var sp in CurrentProject.SingleProjects)
            {
                var found = sp.UnitProjects.FirstOrDefault(u => u.Id == gid);
                if (found is not null) return found;
            }
        }

        foreach (var sp in CurrentProject.SingleProjects)
        {
            var byCode = sp.UnitProjects.FirstOrDefault(u =>
                string.Equals(u.Code, unitProjectId.Trim(), StringComparison.OrdinalIgnoreCase) ||
                string.Equals(u.Name, unitProjectId.Trim(), StringComparison.OrdinalIgnoreCase));
            if (byCode is not null) return byCode;
        }

        return null;
    }

    public BoqItem? FindBoqItem(UnitProject unit, string? boqId, string? boqCode)
    {
        if (!string.IsNullOrWhiteSpace(boqId) && Guid.TryParse(boqId.Trim(), out var gid))
        {
            var byId = unit.BoqItems.FirstOrDefault(b => b.Id == gid);
            if (byId is not null) return byId;
        }

        if (!string.IsNullOrWhiteSpace(boqCode))
        {
            var code = boqCode.Trim();
            var byCode = unit.BoqItems.FirstOrDefault(b =>
                !b.IsSectionHeader && string.Equals(b.Code, code, StringComparison.OrdinalIgnoreCase));
            if (byCode is not null) return byCode;
        }

        return null;
    }

    public StandardBoqEntry? FindStandardBoqByCode(string code, string? standardVersion = null)
    {
        if (!_boqCatalogRepo.IsAvailable) return null;
        var ver = string.IsNullOrWhiteSpace(standardVersion)
            ? (CurrentProject.StandardVersion == PricingStandardVersion.Gb2024 ? "24清单" : "13清单")
            : standardVersion;
        var matches = _boqCatalogRepo.Search(ver, "全部", "全部", code.Trim(), limit: 20);
        return matches.FirstOrDefault(x => string.Equals(x.Code, code.Trim(), StringComparison.OrdinalIgnoreCase))
               ?? matches.FirstOrDefault();
    }

    public QuotaCatalogEntry? FindQuotaCatalogByCode(string quotaCode)
    {
        return _catalogRepo.FindByCode(quotaCode.Trim())
               ?? _catalogRepo.Search(quotaCode.Trim(), "全部", "全部", limit: 10).FirstOrDefault();
    }

    public void ReloadQuotaCatalog()
    {
        CatalogLibraries.Clear();
        CatalogSpecialties.Clear();
        LoadCatalogData();
    }

    public void InsertBoqFromBridge(UnitProject unit, BoqItem item, string message)
    {
        var ordered = unit.BoqItems.OrderBy(b => b.SortOrder).ToList();
        if (ReferenceEquals(unit, ActiveUnitProject) && SelectedBoqItem is not null)
        {
            var idx = ordered.IndexOf(SelectedBoqItem) + 1;
            if (idx < 0 || idx > ordered.Count) idx = ordered.Count;
            ordered.Insert(idx, item);
        }
        else
        {
            ordered.Add(item);
        }

        unit.BoqItems = ordered;
        ResequenceBoq(unit);
        IsDirty = true;
        RecalculateInternal(message);

        if (ReferenceEquals(unit, ActiveUnitProject))
        {
            SelectedBoqItem = BoqItems.FirstOrDefault(b => b.Id == item.Id);
            if (SelectedBoqItem is not null)
                RequestScrollToBoq?.Invoke(SelectedBoqItem);
        }
    }

    public void RefreshFromBridge(string message, Guid? focusBoqId = null, Guid? focusQuotaId = null)
    {
        IsDirty = true;
        var sw = Stopwatch.StartNew();
        PricingEngine.RecalculateProject(CurrentProject);
        sw.Stop();
        LastCalcElapsedMs = sw.ElapsedMilliseconds;

        var activeUnitId = ActiveUnitProject?.Id;
        RebuildTree(activeUnitId);
        RefreshUnitCollections(focusBoqId ?? SelectedBoqItem?.Id, focusQuotaId ?? SelectedQuotaItem?.Id);
        OnPropertyChanged(nameof(CurrentProject));
        OnPropertyChanged(nameof(ActiveUnitProject));
        OnPropertyChanged(nameof(SelectedTaxMode));
        OnPropertyChanged(nameof(SelectedStandardVersion));
        OnPropertyChanged(nameof(WindowTitle));
        RefreshCostIndicators();
        RefreshAuditComparisonIfBaselineLoaded();
        StatusMessage = $"{message} ({LastCalcElapsedMs} ms)";
    }

    public string SaveProjectDirect(string? filePath = null)
    {
        var target = string.IsNullOrWhiteSpace(filePath) ? CurrentFilePath : filePath.Trim();
        if (string.IsNullOrWhiteSpace(target))
        {
            var docsDir = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            target = System.IO.Path.Combine(docsDir, $"{CurrentProject.Name}.cost");
        }

        _projectRepo.Save(CurrentProject, target);
        CurrentFilePath = target;
        IsDirty = false;
        StatusMessage = $"工程已保存至: {target}";
        return target;
    }

    public string ExportExcelDirect(UnitProject unit, string outputPath)
    {
        PricingEngine.RecalculateProject(CurrentProject);
        ExcelReportService.ExportUnitProjectReport(CurrentProject, unit, outputPath);
        StatusMessage = $"已导出多表造价报表: {outputPath}";
        return outputPath;
    }

    public string ExportXmlDirect(string outputPath)
    {
        XmlExchangeService.ExportProjectToXml(CurrentProject, outputPath);
        StatusMessage = $"已导出 XML 造价接口文件: {outputPath}";
        return outputPath;
    }

    public CostProject ImportXmlDirect(string xmlPath)
    {
        var loaded = XmlExchangeService.ImportProjectFromXml(xmlPath);
        _undoRedo.Clear();
        NotifyUndoRedoChanged();
        CurrentProject = loaded;
        CurrentFilePath = string.Empty;
        BoqCatalogVersionFilter = loaded.StandardVersion == PricingStandardVersion.Gb2024 ? "24清单" : "13清单";
        IsDirty = true;
        IsStartPageVisible = false;
        RebuildTreeAndSelectFirst();
        RefreshRecentProjects(loaded, xmlPath);
        OnPropertyChanged(nameof(CurrentProject));
        OnPropertyChanged(nameof(SelectedTaxMode));
        OnPropertyChanged(nameof(SelectedStandardVersion));
        OnPropertyChanged(nameof(WindowTitle));
        StatusMessage = $"已导入 XML 接口工程: {xmlPath}";
        return loaded;
    }
}

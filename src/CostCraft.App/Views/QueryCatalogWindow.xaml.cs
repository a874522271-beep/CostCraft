using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using CostCraft.App.ViewModels;
using CostCraft.Domain.Enums;
using CostCraft.Domain.Models;

namespace CostCraft.App.Views;

public sealed class CatalogTreeNode
{
    public string StandardVersion { get; init; } = string.Empty;
    public string LibraryName { get; init; } = string.Empty;
    public string CodePrefix { get; init; } = string.Empty;
    public string Specialty { get; init; } = string.Empty;
    public ResourceCategory? ResourceCat { get; init; }
    public string DisplayLabel { get; init; } = string.Empty;
    public bool IsExpanded { get; set; }
    public bool IsSelected { get; set; }
    public ObservableCollection<CatalogTreeNode> Children { get; } = new();
}

public sealed class NumberedBoqRow
{
    public int RowNumber { get; init; }
    public StandardBoqEntry Entry { get; init; } = null!;
}

public sealed class SelectableQuotaRow
{
    public int RowNumber { get; init; }
    public bool IsChecked { get; set; }
    public QuotaCatalogEntry Entry { get; init; } = null!;
    public decimal EstimatedPrice => Entry.Resources.Sum(r => r.Consumption * r.MarketPrice);
}

public sealed record StandardOptionItem(string VersionKey, string DisplayName);

public partial class QueryCatalogWindow : Window
{
    private readonly MainViewModel _vm;
    private bool _suppressFilters;
    private bool _isInitialized;
    private int _currentTab;
    private string? _activeBoqPrefix;
    private string? _activeBoqTreeVersion;
    private string? _activeGuidancePrefix;
    private string? _activeGuidanceTreeVersion;
    private string? _activeQuotaLibFilter;
    private string? _activeQuotaSpecFilter;
    private ResourceCategory? _activeResourceCatFilter;

    public ObservableCollection<CatalogTreeNode> BoqTreeNodes { get; } = new();
    public ObservableCollection<CatalogTreeNode> GuidanceTreeNodes { get; } = new();
    public ObservableCollection<CatalogTreeNode> QuotaTreeNodes { get; } = new();
    public ObservableCollection<CatalogTreeNode> ResourceTreeNodes { get; } = new();

    public ObservableCollection<NumberedBoqRow> GuidanceBoqs { get; } = new();
    public ObservableCollection<SelectableQuotaRow> GuidanceQuotas { get; } = new();
    public ObservableCollection<NumberedBoqRow> CatalogBoqs { get; } = new();
    public ObservableCollection<SelectableQuotaRow> CatalogQuotas { get; } = new();
    public ObservableCollection<CatalogResourceEntry> CatalogResources { get; } = new();
    public ObservableCollection<SelectableQuotaRow> CustomQuotas { get; } = new();

    private static readonly IReadOnlyList<StandardOptionItem> StandardChoices =
    [
        new("24清单", "工程量清单项目计量标准(2024-广东)"),
        new("13清单", "建设工程工程量清单计价规范(2013)"),
        new("全部", "全部标准清单 (2024 + 2013)")
    ];

    public QueryCatalogWindow(MainViewModel vm, int initialTab = 1)
    {
        _vm = vm ?? throw new ArgumentNullException(nameof(vm));
        _suppressFilters = true;
        InitializeComponent();

        BoqTreeView.ItemsSource = BoqTreeNodes;
        GuidanceTreeView.ItemsSource = GuidanceTreeNodes;
        QuotaTreeView.ItemsSource = QuotaTreeNodes;
        ResourceTreeView.ItemsSource = ResourceTreeNodes;

        GuidanceBoqGrid.ItemsSource = GuidanceBoqs;
        GuidanceQuotaGrid.ItemsSource = GuidanceQuotas;
        BoqCatalogGrid.ItemsSource = CatalogBoqs;
        QuotaCatalogGrid.ItemsSource = CatalogQuotas;
        ResourceCatalogGrid.ItemsSource = CatalogResources;
        CustomCatalogGrid.ItemsSource = CustomQuotas;

        InitializeFilterCombos();
        AutoFillFeatureCheckBox.IsChecked = _vm.AutoFillBoqFeatureTemplate;

        _isInitialized = true;
        _suppressFilters = false;

        RefreshTargetStatus();
        SwitchToTab(initialTab);
    }

    private void InitializeFilterCombos()
    {
        GuidanceVersionCombo.ItemsSource = StandardChoices;
        GuidanceVersionCombo.DisplayMemberPath = nameof(StandardOptionItem.DisplayName);
        GuidanceVersionCombo.SelectedItem = StandardChoices.FirstOrDefault(x => x.VersionKey == _vm.BoqCatalogVersionFilter) ?? StandardChoices[0];

        BoqStandardCombo.ItemsSource = StandardChoices;
        BoqStandardCombo.DisplayMemberPath = nameof(StandardOptionItem.DisplayName);
        BoqStandardCombo.SelectedItem = StandardChoices.FirstOrDefault(x => x.VersionKey == _vm.BoqCatalogVersionFilter) ?? StandardChoices[0];

        QuotaLibCombo.ItemsSource = _vm.CatalogLibraries.ToList();
        QuotaLibCombo.SelectedItem = _vm.CatalogLibraries.Contains("广东2018-房屋建筑与装饰工程")
            ? "广东2018-房屋建筑与装饰工程"
            : _vm.QuotaLibraryFilter;

        BuildResourceTree();
    }

    public void RefreshTargetStatus()
    {
        if (!_isInitialized) return;
        if (_vm.SelectedBoqItem is { IsSectionHeader: false } boq)
        {
            TargetStatusText.Text = $"当前目标清单：[{boq.Code}] {boq.Name}（{boq.Unit}，数量 {boq.Quantity:0.##}）";
            if (_vm.SelectedQuotaItem is { } q)
                TargetStatusText.Text += $"  |  当前定额：[{q.Code}]";
        }
        else
        {
            TargetStatusText.Text = "提示：点击“插入(I)”将标准清单插入到分部分项表，选中清单后可继续套用定额。";
        }
    }

    public void SwitchToTab(int tabIndex)
    {
        _currentTab = Math.Clamp(tabIndex, 0, 4);
        GuidancePanel.Visibility = _currentTab == 0 ? Visibility.Visible : Visibility.Collapsed;
        BoqCatalogPanel.Visibility = _currentTab == 1 ? Visibility.Visible : Visibility.Collapsed;
        QuotaCatalogPanel.Visibility = _currentTab == 2 ? Visibility.Visible : Visibility.Collapsed;
        ResourceCatalogPanel.Visibility = _currentTab == 3 ? Visibility.Visible : Visibility.Collapsed;
        CustomCatalogPanel.Visibility = _currentTab == 4 ? Visibility.Visible : Visibility.Collapsed;

        // Match GCCP button visibility per tab
        InsertQuotaBtn.Visibility = _currentTab is 0 or 2 or 3 or 4 ? Visibility.Visible : Visibility.Collapsed;
        InsertBoqBtn.Visibility = _currentTab is 0 or 1 ? Visibility.Visible : Visibility.Collapsed;
        ReplaceBoqBtn.Visibility = _currentTab is 0 or 1 ? Visibility.Visible : Visibility.Collapsed;

        UpdateNavButtonStyle(TabGuidanceBtn, _currentTab == 0);
        UpdateNavButtonStyle(TabBoqBtn, _currentTab == 1);
        UpdateNavButtonStyle(TabQuotaBtn, _currentTab == 2);
        UpdateNavButtonStyle(TabResourceBtn, _currentTab == 3);
        UpdateNavButtonStyle(TabCustomBtn, _currentTab == 4);

        RefreshTargetStatus();

        switch (_currentTab)
        {
            case 0:
                if (GuidanceTreeNodes.Count == 0)
                    RebuildGuidanceTree();
                if (_vm.SelectedBoqItem is { IsSectionHeader: false } activeBoq && string.IsNullOrWhiteSpace(GuidanceSearchBox.Text))
                {
                    _suppressFilters = true;
                    GuidanceSearchBox.Text = activeBoq.Name;
                    _suppressFilters = false;
                }
                ReloadGuidanceBoqs();
                break;
            case 1:
                if (BoqTreeNodes.Count == 0)
                    RebuildBoqTree();
                else
                    ReloadCatalogBoqs();
                break;
            case 2:
                if (QuotaTreeNodes.Count == 0)
                    RebuildQuotaTree();
                else
                    ReloadCatalogQuotas();
                break;
            case 3:
                ReloadCatalogResources();
                break;
            case 4:
                ReloadCustomQuotas();
                break;
        }
    }

    private static void UpdateNavButtonStyle(ToggleButton btn, bool active)
    {
        btn.IsChecked = active;
        btn.Background = active ? new SolidColorBrush(Color.FromRgb(0x1D, 0x4E, 0xD8)) : new SolidColorBrush(Color.FromRgb(0xF1, 0xF5, 0xF9));
        btn.Foreground = active ? Brushes.White : new SolidColorBrush(Color.FromRgb(0x1E, 0x29, 0x3B));
        btn.BorderBrush = active ? new SolidColorBrush(Color.FromRgb(0x1E, 0x40, 0xAF)) : new SolidColorBrush(Color.FromRgb(0xCB, 0xD5, 0xE1));
    }

    private void NavTab_Click(object sender, RoutedEventArgs e)
    {
        if (sender is ToggleButton btn && int.TryParse(btn.Tag?.ToString(), out var idx))
            SwitchToTab(idx);
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            Hide();
            e.Handled = true;
        }
    }

    private void AutoFillFeatureCheckBox_Changed(object sender, RoutedEventArgs e)
    {
        if (!_isInitialized) return;
        _vm.AutoFillBoqFeatureTemplate = AutoFillFeatureCheckBox.IsChecked == true;
    }

    // ---------------- Tab 1: 清单 (Tree + Grid) ----------------

    private void RebuildBoqTree()
    {
        var ver = (BoqStandardCombo.SelectedItem as StandardOptionItem)?.VersionKey ?? "24清单";
        var rawTree = _vm.BuildBoqCatalogTree(ver);
        _suppressFilters = true;
        try
        {
            BoqTreeNodes.Clear();
            CatalogTreeNode? defaultSelected = null;
            foreach (var rootInfo in rawTree)
            {
                var rootNode = new CatalogTreeNode
                {
                    StandardVersion = rootInfo.StandardVersion,
                    CodePrefix = rootInfo.CodePrefix,
                    DisplayLabel = rootInfo.DisplayName,
                    IsExpanded = rootInfo.IsExpandedByDefault
                };
                foreach (var child in rootInfo.Children)
                {
                    var childNode = new CatalogTreeNode
                    {
                        StandardVersion = child.StandardVersion,
                        CodePrefix = child.CodePrefix,
                        DisplayLabel = child.DisplayName
                    };
                    if (child.CodePrefix == "0105" && defaultSelected is null)
                    {
                        childNode.IsSelected = true;
                        defaultSelected = childNode;
                    }
                    rootNode.Children.Add(childNode);
                }
                BoqTreeNodes.Add(rootNode);
            }

            if (defaultSelected is not null)
            {
                _activeBoqPrefix = defaultSelected.CodePrefix;
                _activeBoqTreeVersion = defaultSelected.StandardVersion;
            }
            else if (BoqTreeNodes.FirstOrDefault() is { } first)
            {
                first.IsSelected = true;
                _activeBoqPrefix = first.CodePrefix;
                _activeBoqTreeVersion = first.StandardVersion;
            }
            else
            {
                _activeBoqPrefix = null;
                _activeBoqTreeVersion = ver;
            }
        }
        finally
        {
            _suppressFilters = false;
        }

        ReloadCatalogBoqs();
    }

    private void BoqStandardCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_isInitialized || _suppressFilters) return;
        RebuildBoqTree();
    }

    private void BoqSearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!_isInitialized || _suppressFilters) return;
        ReloadCatalogBoqs();
    }

    private void BoqTreeView_SelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        if (!_isInitialized || _suppressFilters) return;
        if (e.NewValue is CatalogTreeNode node)
        {
            _activeBoqPrefix = node.CodePrefix;
            _activeBoqTreeVersion = node.StandardVersion;
            ReloadCatalogBoqs();
        }
    }

    private void ReloadCatalogBoqs()
    {
        CatalogBoqs.Clear();
        var kw = BoqSearchBox.Text.Trim();
        var comboVer = (BoqStandardCombo.SelectedItem as StandardOptionItem)?.VersionKey ?? "24清单";
        var ver = string.IsNullOrEmpty(kw) ? (_activeBoqTreeVersion ?? comboVer) : comboVer;
        var pfx = string.IsNullOrEmpty(kw) ? _activeBoqPrefix : null;

        var rows = _vm.SearchStandardBoqsByPrefix(ver, pfx, kw, 500);
        int i = 0;
        foreach (var b in rows)
            CatalogBoqs.Add(new NumberedBoqRow { RowNumber = ++i, Entry = b });

        if (CatalogBoqs.Count > 0)
            BoqCatalogGrid.SelectedIndex = 0;
    }

    private void BoqCatalogGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_isInitialized) return;
        if (BoqCatalogGrid.SelectedItem is NumberedBoqRow row)
        {
            var b = row.Entry;
            BoqDetailTitle.Text = $"[{b.Code}] {b.Name}（{b.StandardVersion} · {b.Specialty}）";
            BoqDetailBody.Text = $"【项目特征】{b.FeatureTemplate}\n【计算规则】{b.CalcRule}\n【工作内容】{b.WorkContent}";
        }
    }

    private void BoqCatalogGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (BoqCatalogGrid.SelectedItem is NumberedBoqRow row)
        {
            _vm.InsertStandardBoqEntry(row.Entry, 1m);
            RefreshTargetStatus();
        }
    }

    // ---------------- Tab 0: 清单指引 (Tree + BOQ List + Recommended Quotas) ----------------

    private void RebuildGuidanceTree()
    {
        var ver = (GuidanceVersionCombo.SelectedItem as StandardOptionItem)?.VersionKey ?? "24清单";
        var rawTree = _vm.BuildBoqCatalogTree(ver);
        _suppressFilters = true;
        try
        {
            GuidanceTreeNodes.Clear();
            foreach (var rootInfo in rawTree)
            {
                var rootNode = new CatalogTreeNode
                {
                    StandardVersion = rootInfo.StandardVersion,
                    CodePrefix = rootInfo.CodePrefix,
                    DisplayLabel = rootInfo.DisplayName,
                    IsExpanded = rootInfo.IsExpandedByDefault
                };
                foreach (var child in rootInfo.Children)
                {
                    rootNode.Children.Add(new CatalogTreeNode
                    {
                        StandardVersion = child.StandardVersion,
                        CodePrefix = child.CodePrefix,
                        DisplayLabel = child.DisplayName
                    });
                }
                GuidanceTreeNodes.Add(rootNode);
            }

            if (GuidanceTreeNodes.FirstOrDefault() is { } first)
            {
                _activeGuidancePrefix = null;
                _activeGuidanceTreeVersion = first.StandardVersion;
            }
        }
        finally
        {
            _suppressFilters = false;
        }
    }

    private void GuidanceVersionCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_isInitialized || _suppressFilters) return;
        RebuildGuidanceTree();
        ReloadGuidanceBoqs();
    }

    private void GuidanceSearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!_isInitialized || _suppressFilters) return;
        ReloadGuidanceBoqs();
    }

    private void GuidanceTreeView_SelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        if (!_isInitialized || _suppressFilters) return;
        if (e.NewValue is CatalogTreeNode node)
        {
            _activeGuidancePrefix = node.CodePrefix;
            _activeGuidanceTreeVersion = node.StandardVersion;
            _suppressFilters = true;
            GuidanceSearchBox.Text = string.Empty;
            _suppressFilters = false;
            ReloadGuidanceBoqs();
        }
    }

    private void ReloadGuidanceBoqs()
    {
        GuidanceBoqs.Clear();
        var kw = GuidanceSearchBox.Text.Trim();
        var comboVer = (GuidanceVersionCombo.SelectedItem as StandardOptionItem)?.VersionKey ?? "24清单";
        var ver = string.IsNullOrEmpty(kw) ? (_activeGuidanceTreeVersion ?? comboVer) : comboVer;
        var pfx = string.IsNullOrEmpty(kw) ? _activeGuidancePrefix : null;

        var list = _vm.SearchStandardBoqsByPrefix(ver, pfx, kw, 200);
        if (list.Count == 0 && !string.IsNullOrEmpty(kw))
            list = _vm.SearchStandardBoqsByPrefix(comboVer, null, null, 100);

        int idx = 0;
        foreach (var item in list)
            GuidanceBoqs.Add(new NumberedBoqRow { RowNumber = ++idx, Entry = item });

        if (GuidanceBoqs.Count > 0)
            GuidanceBoqGrid.SelectedIndex = 0;
        else if (_vm.SelectedBoqItem is { IsSectionHeader: false } active)
            LoadRecommendationsFor(active.Code, active.Name, active.Unit);
    }

    private void LoadRecommendationsFor(string? code, string? name, string? unit)
    {
        GuidanceQuotas.Clear();
        GuidanceHeaderText.Text = string.IsNullOrWhiteSpace(name)
            ? "推荐配套广东2018定额子目"
            : $"[{code}] {name} — 智能推荐广东2018定额子目";
        int idx = 0;
        foreach (var q in _vm.SuggestQuotasForStandardBoq(code, name, unit, 50))
            GuidanceQuotas.Add(new SelectableQuotaRow { RowNumber = ++idx, Entry = q });
    }

    private void GuidanceBoqGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_isInitialized || _suppressFilters) return;
        if (GuidanceBoqGrid.SelectedItem is NumberedBoqRow row)
            LoadRecommendationsFor(row.Entry.Code, row.Entry.Name, row.Entry.Unit);
    }

    private void GuidanceBoqGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (GuidanceBoqGrid.SelectedItem is not NumberedBoqRow row) return;
        var checkedQuotas = GuidanceQuotas.Where(q => q.IsChecked).Select(q => q.Entry).ToList();
        if (checkedQuotas.Count > 0)
            _vm.InsertStandardBoqWithQuotas(row.Entry, checkedQuotas, 1m);
        else
            _vm.InsertStandardBoqEntry(row.Entry, 1m);
        RefreshTargetStatus();
    }

    private void GuidanceQuotaGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (GuidanceQuotaGrid.SelectedItem is SelectableQuotaRow row)
        {
            _vm.AttachMultipleCatalogQuotas([row.Entry]);
            RefreshTargetStatus();
        }
    }

    private void GuidanceSelectAll_Click(object sender, RoutedEventArgs e)
    {
        foreach (var q in GuidanceQuotas) q.IsChecked = true;
        GuidanceQuotaGrid.Items.Refresh();
    }

    private void GuidanceUnselectAll_Click(object sender, RoutedEventArgs e)
    {
        foreach (var q in GuidanceQuotas) q.IsChecked = false;
        GuidanceQuotaGrid.Items.Refresh();
    }

    // ---------------- Tab 2: 定额 (Tree + Grid) ----------------

    private void RebuildQuotaTree()
    {
        var libFilter = QuotaLibCombo.SelectedItem?.ToString() ?? "全部";
        var chapters = _vm.GetQuotaChapterTree(libFilter);

        _suppressFilters = true;
        try
        {
            QuotaTreeNodes.Clear();
            var grouped = chapters.GroupBy(c => c.LibraryName);
            CatalogTreeNode? firstChapter = null;

            foreach (var grp in grouped)
            {
                var libNode = new CatalogTreeNode
                {
                    LibraryName = grp.Key,
                    Specialty = "全部",
                    DisplayLabel = grp.Key,
                    IsExpanded = QuotaTreeNodes.Count == 0 || grp.Count() <= 30
                };

                foreach (var ch in grp)
                {
                    var chNode = new CatalogTreeNode
                    {
                        LibraryName = grp.Key,
                        Specialty = ch.Specialty,
                        DisplayLabel = ch.Specialty
                    };
                    libNode.Children.Add(chNode);
                    firstChapter ??= chNode;
                }

                QuotaTreeNodes.Add(libNode);
            }

            if (firstChapter is not null)
            {
                firstChapter.IsSelected = true;
                _activeQuotaLibFilter = firstChapter.LibraryName;
                _activeQuotaSpecFilter = firstChapter.Specialty;
            }
            else
            {
                _activeQuotaLibFilter = libFilter;
                _activeQuotaSpecFilter = "全部";
            }
        }
        finally
        {
            _suppressFilters = false;
        }

        ReloadCatalogQuotas();
    }

    private void QuotaLibCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_isInitialized || _suppressFilters) return;
        RebuildQuotaTree();
    }

    private void QuotaSearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!_isInitialized || _suppressFilters) return;
        ReloadCatalogQuotas();
    }

    private void QuotaTreeView_SelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        if (!_isInitialized || _suppressFilters) return;
        if (e.NewValue is CatalogTreeNode node)
        {
            _activeQuotaLibFilter = node.LibraryName;
            _activeQuotaSpecFilter = node.Specialty;
            ReloadCatalogQuotas();
        }
    }

    private void ReloadCatalogQuotas()
    {
        CatalogQuotas.Clear();
        var kw = QuotaSearchBox.Text.Trim();
        var comboLib = QuotaLibCombo.SelectedItem?.ToString() ?? "全部";
        var lib = string.IsNullOrEmpty(kw) ? (_activeQuotaLibFilter ?? comboLib) : comboLib;
        var spec = string.IsNullOrEmpty(kw) ? (_activeQuotaSpecFilter ?? "全部") : "全部";

        var list = _vm.SearchCatalogQuotasList(kw, spec, lib, 300);
        int idx = 0;
        foreach (var q in list)
            CatalogQuotas.Add(new SelectableQuotaRow { RowNumber = ++idx, Entry = q });

        QuotaCountBanner.Text = $"[{lib} / {spec}] 共匹配 {CatalogQuotas.Count} 条定额（双击定额或勾选后点击“插入子目”）";
    }

    private void QuotaCatalogGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (QuotaCatalogGrid.SelectedItem is SelectableQuotaRow row)
        {
            _vm.AttachMultipleCatalogQuotas([row.Entry]);
            RefreshTargetStatus();
        }
    }

    // ---------------- Tab 3: 人材机 (Tree + Grid) ----------------

    private void BuildResourceTree()
    {
        ResourceTreeNodes.Clear();
        var root = new CatalogTreeNode
        {
            ResourceCat = null,
            DisplayLabel = "全部人材机",
            IsExpanded = true,
            IsSelected = true
        };
        root.Children.Add(new CatalogTreeNode { ResourceCat = ResourceCategory.Labor, DisplayLabel = "人工" });
        root.Children.Add(new CatalogTreeNode { ResourceCat = ResourceCategory.Material, DisplayLabel = "材料" });
        root.Children.Add(new CatalogTreeNode { ResourceCat = ResourceCategory.MainMaterial, DisplayLabel = "主材" });
        root.Children.Add(new CatalogTreeNode { ResourceCat = ResourceCategory.Machine, DisplayLabel = "机械" });
        ResourceTreeNodes.Add(root);
    }

    private void ResourceTreeView_SelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        if (!_isInitialized || _suppressFilters) return;
        if (e.NewValue is CatalogTreeNode node)
        {
            _activeResourceCatFilter = node.ResourceCat;
            ReloadCatalogResources();
        }
    }

    private void ReloadCatalogResources()
    {
        CatalogResources.Clear();
        foreach (var r in _vm.SearchCatalogResourcesList(ResSearchBox.Text, _activeResourceCatFilter, 250))
            CatalogResources.Add(r);
    }

    private void ResSearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!_isInitialized || _suppressFilters) return;
        ReloadCatalogResources();
    }

    private void AttachResource_Click(object sender, RoutedEventArgs e)
    {
        if (ResourceCatalogGrid.SelectedItem is CatalogResourceEntry r)
            _vm.AttachOrReplaceResourceInSelectedQuota(r, replaceSelected: false);
    }

    private void ReplaceResource_Click(object sender, RoutedEventArgs e)
    {
        if (ResourceCatalogGrid.SelectedItem is CatalogResourceEntry r)
            _vm.AttachOrReplaceResourceInSelectedQuota(r, replaceSelected: true);
    }

    private void ResourceCatalogGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (ResourceCatalogGrid.SelectedItem is CatalogResourceEntry r)
            _vm.AttachOrReplaceResourceInSelectedQuota(r, replaceSelected: false);
    }

    // ---------------- Tab 4: 我的数据 ----------------

    private void ReloadCustomQuotas()
    {
        CustomQuotas.Clear();
        int idx = 0;
        foreach (var q in _vm.SearchUserCustomQuotasList(CustomSearchBox.Text, 200))
            CustomQuotas.Add(new SelectableQuotaRow { RowNumber = ++idx, Entry = q });
    }

    private void CustomSearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!_isInitialized || _suppressFilters) return;
        ReloadCustomQuotas();
    }

    private void CustomCatalogGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (CustomCatalogGrid.SelectedItem is SelectableQuotaRow row)
        {
            _vm.AttachMultipleCatalogQuotas([row.Entry]);
            RefreshTargetStatus();
        }
    }

    private void NewCustomQuota_Click(object sender, RoutedEventArgs e)
    {
        var nextNo = CustomQuotas.Count + 1;
        var dlg = new NewQuotaDialog(1m, catalogOnlyMode: true, defaultCode: $"QY-{nextNo:000}")
        {
            Owner = this
        };
        if (dlg.ShowDialog() == true && dlg.CreatedCatalogEntry is not null)
        {
            _vm.SaveCustomCatalogQuota(dlg.CreatedCatalogEntry);
            ReloadCustomQuotas();
            ReloadCatalogQuotas();
        }
    }

    // ---------------- Top Action Buttons ----------------

    private void InsertQuotaBtn_Click(object sender, RoutedEventArgs e)
    {
        List<QuotaCatalogEntry> toInsert = _currentTab switch
        {
            0 => GetCheckedOrSelected(GuidanceQuotas, GuidanceQuotaGrid.SelectedItem as SelectableQuotaRow),
            2 => GetCheckedOrSelected(CatalogQuotas, QuotaCatalogGrid.SelectedItem as SelectableQuotaRow),
            4 => GetCheckedOrSelected(CustomQuotas, CustomCatalogGrid.SelectedItem as SelectableQuotaRow),
            _ => []
        };

        if (_currentTab == 3 && ResourceCatalogGrid.SelectedItem is CatalogResourceEntry resEntry)
        {
            _vm.AttachOrReplaceResourceInSelectedQuota(resEntry, replaceSelected: false);
            RefreshTargetStatus();
            return;
        }

        if (toInsert.Count == 0)
        {
            MessageBox.Show(this, "请先勾选或选中至少一条定额子目。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        _vm.AttachMultipleCatalogQuotas(toInsert);
        RefreshTargetStatus();
    }

    private void InsertBoqBtn_Click(object sender, RoutedEventArgs e)
    {
        var selectedBoq = _currentTab switch
        {
            0 => (GuidanceBoqGrid.SelectedItem as NumberedBoqRow)?.Entry,
            1 => (BoqCatalogGrid.SelectedItem as NumberedBoqRow)?.Entry,
            _ => null
        };

        if (selectedBoq is null)
        {
            MessageBox.Show(this, "请先在【清单】或【清单指引】中选择一条标准清单。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        if (_currentTab == 0)
        {
            var checkedQuotas = GuidanceQuotas.Where(q => q.IsChecked).Select(q => q.Entry).ToList();
            if (checkedQuotas.Count > 0)
                _vm.InsertStandardBoqWithQuotas(selectedBoq, checkedQuotas, 1m);
            else
                _vm.InsertStandardBoqEntry(selectedBoq, 1m);
        }
        else
        {
            _vm.InsertStandardBoqEntry(selectedBoq, 1m);
        }

        RefreshTargetStatus();
    }

    private void ReplaceBoqBtn_Click(object sender, RoutedEventArgs e)
    {
        var selectedBoq = _currentTab switch
        {
            0 => (GuidanceBoqGrid.SelectedItem as NumberedBoqRow)?.Entry,
            1 => (BoqCatalogGrid.SelectedItem as NumberedBoqRow)?.Entry,
            _ => null
        };

        if (selectedBoq is null)
        {
            MessageBox.Show(this, "请先在【清单】或【清单指引】中选中要替换成的标准清单。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        _vm.ReplaceSelectedBoqWithEntry(selectedBoq);
        RefreshTargetStatus();
    }

    private static List<QuotaCatalogEntry> GetCheckedOrSelected(
        IEnumerable<SelectableQuotaRow> items,
        SelectableQuotaRow? selected)
    {
        var checkedList = items.Where(x => x.IsChecked).Select(x => x.Entry).ToList();
        if (checkedList.Count > 0) return checkedList;
        return selected is not null ? [selected.Entry] : [];
    }
}

using System.Globalization;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using CostCraft.App.Bridge;
using CostCraft.App.Infrastructure;
using CostCraft.App.ViewModels;
using CostCraft.Domain.Enums;
using CostCraft.Domain.Models;
using CostCraft.Persistence.Xml;
using Microsoft.Win32;

namespace CostCraft.App.Views;

public partial class MainWindow : Window
{
    private readonly McpBridgeServer _bridgeServer;
    private QueryCatalogWindow? _queryWindow;
    private MainViewModel ViewModel => (MainViewModel)DataContext;

    public MainWindow()
    {
        InitializeComponent();
        var vm = new MainViewModel();
        vm.RequestScrollToBoq += boq =>
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
            {
                var row = vm.PricingRows.FirstOrDefault(r => r.IsBoq && r.BoqItem?.Id == boq.Id)
                          ?? (object)boq;
                if (row is PricingGridRow pRow)
                    BoqGrid.ScrollIntoView(pRow);
            });
        };
        vm.RequestOpenQueryWindow += OpenOrFocusQueryWindow;
        vm.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName is nameof(MainViewModel.SelectedBoqItem) or nameof(MainViewModel.SelectedQuotaItem))
                _queryWindow?.RefreshTargetStatus();
        };
        DataContext = vm;
        _bridgeServer = new McpBridgeServer(vm);
        _bridgeServer.Start();
        Closed += (_, _) =>
        {
            _queryWindow?.Close();
            _bridgeServer.Dispose();
        };
    }

    public void OpenProjectFile(string filePath)
    {
        if (!string.IsNullOrWhiteSpace(filePath) && System.IO.File.Exists(filePath))
            ViewModel.OpenProjectFromPath(filePath);
    }

    private void OpenOrFocusQueryWindow(int tabIndex)
    {
        if (_queryWindow is null || !_queryWindow.IsLoaded)
        {
            _queryWindow = new QueryCatalogWindow(ViewModel, tabIndex)
            {
                Owner = this
            };
            _queryWindow.Closed += (_, _) => _queryWindow = null;
            _queryWindow.Show();
        }
        else
        {
            _queryWindow.SwitchToTab(tabIndex);
            if (!_queryWindow.IsVisible)
                _queryWindow.Show();
            _queryWindow.Activate();
        }
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.I && (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
        {
            OpenNewBoqDialog_Click(sender, e);
            e.Handled = true;
        }
        else if (e.Key == Key.N && (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
        {
            OpenNewProjectWizard(ProjectCompilationType.BiddingControlPrice, false);
            e.Handled = true;
        }
    }

    private void NewProjectWizard_Click(object sender, RoutedEventArgs e) =>
        OpenNewProjectWizard(ProjectCompilationType.BiddingControlPrice, false);

    private void StartNewBiddingControl_Click(object sender, RoutedEventArgs e) =>
        OpenNewProjectWizard(ProjectCompilationType.BiddingControlPrice, false);

    private void StartNewBidQuotation_Click(object sender, RoutedEventArgs e) =>
        OpenNewProjectWizard(ProjectCompilationType.BidQuotation, false);

    private void StartNewBudget_Click(object sender, RoutedEventArgs e) =>
        OpenNewProjectWizard(ProjectCompilationType.Budget, false);

    private void StartNewSettlement_Click(object sender, RoutedEventArgs e) =>
        OpenNewProjectWizard(ProjectCompilationType.Settlement, false);

    private void StartNewUnitQuick_Click(object sender, RoutedEventArgs e) =>
        OpenNewProjectWizard(ProjectCompilationType.BiddingControlPrice, true);

    private void OpenNewProjectWizard(ProjectCompilationType defaultType, bool singleUnitQuick)
    {
        var dlg = new NewProjectWizardDialog(defaultType, singleUnitQuick)
        {
            Owner = this
        };
        if (dlg.ShowDialog() == true && dlg.CreatedProject is not null)
        {
            ViewModel.ApplyNewProjectFromWizard(dlg.CreatedProject);
        }
    }

    private void RecentProjectsGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (RecentProjectsGrid.SelectedItem is RecentProjectEntry entry)
            ViewModel.OpenRecentProject(entry);
    }

    private void ProjectTreeView_SelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        if (e.NewValue is ProjectTreeNode node)
            ViewModel.SelectedTreeNode = node;
    }

    private void ProjectTreeView_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (FindVisualParent<System.Windows.Controls.Primitives.ToggleButton>(e.OriginalSource as DependencyObject) is not null)
            return;

        var item = FindVisualParent<TreeViewItem>(e.OriginalSource as DependencyObject);
        if (item?.DataContext is ProjectTreeNode node)
        {
            ShowRenameProjectNodeDialog(node);
            e.Handled = true;
        }
    }

    private void RenameProjectNode_Click(object sender, RoutedEventArgs e)
    {
        var node = ViewModel.SelectedTreeNode ?? ViewModel.ProjectTree.FirstOrDefault();
        if (node is null) return;
        ShowRenameProjectNodeDialog(node);
    }

    private void ShowRenameProjectNodeDialog(ProjectTreeNode node)
    {
        var (prompt, currentName) = node.Kind switch
        {
            TreeNodeKind.Project => ("请输入工程项目新名称：", ViewModel.CurrentProject.Name),
            TreeNodeKind.SingleProject => ("请输入单项工程新名称：", node.SingleProject?.Name ?? node.Title),
            TreeNodeKind.UnitProject => ("请输入单位工程新名称：", node.UnitProject?.Name ?? node.Title),
            _ => ("请输入新名称：", node.Title)
        };

        var dlg = new RenameNodeDialog("重命名工程节点", prompt, currentName)
        {
            Owner = this
        };
        if (dlg.ShowDialog() == true)
            ViewModel.RenameTreeNode(node, dlg.ResultName);
    }

    private void SectionTreeView_SelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        if (e.NewValue is SectionTreeNode node)
            ViewModel.SelectedSectionNode = node;
    }

    private void SectionTreeView_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (FindVisualParent<System.Windows.Controls.Primitives.ToggleButton>(e.OriginalSource as DependencyObject) is not null)
            return;

        var item = FindVisualParent<TreeViewItem>(e.OriginalSource as DependencyObject);
        if (item?.DataContext is SectionTreeNode { IsRoot: false, SectionItem: { } sec })
        {
            ShowRenameSectionDialog(sec);
            e.Handled = true;
        }
    }

    private void AddSectionDialog_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new RenameNodeDialog("新增分部工程", "请输入分部工程名称：", "新建分部工程")
        {
            Owner = this
        };
        if (dlg.ShowDialog() == true)
            ViewModel.AddNamedSectionHeader(dlg.ResultName);
    }

    private void RenameSectionNode_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel.SelectedSectionNode is { IsRoot: false, SectionItem: { } sec })
        {
            ShowRenameSectionDialog(sec);
            return;
        }

        MessageBox.Show(this, "请先在分部树中选择一个具体分部工程（非“整个项目”根节点）。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void ShowRenameSectionDialog(CostCraft.Domain.Models.BoqItem sec)
    {
        var dlg = new RenameNodeDialog("重命名分部工程", "请输入分部工程新名称：", sec.Name)
        {
            Owner = this
        };
        if (dlg.ShowDialog() == true)
            ViewModel.RenameSectionHeader(sec, dlg.ResultName);
    }

    private void EnumCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (sender is ComboBox cb && cb.IsDropDownOpen)
            ScheduleRecalcAfterCellCommit("类别更新并已重算");
    }

    private static T? FindVisualParent<T>(DependencyObject? child) where T : DependencyObject
    {
        while (child is not null)
        {
            if (child is T matched)
                return matched;
            child = System.Windows.Media.VisualTreeHelper.GetParent(child);
        }
        return null;
    }

    private void ProjectProperty_LostFocus(object sender, RoutedEventArgs e)
    {
        ViewModel.CommitEditAndRecalculate("工程属性更新并重算完成");
    }

    private void ScheduleRecalcAfterCellCommit(string message)
    {
        Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            ViewModel.CommitEditAndRecalculate(message);
        });
    }

    private void BoqGrid_BeginningEdit(object? sender, DataGridBeginningEditEventArgs e)
    {
        if (e.Row.Item is not PricingGridRow row) return;
        var header = e.Column.Header?.ToString();
        if (row.IsSection)
        {
            if (header is not ("项目编码" or "项目名称"))
                e.Cancel = true;
        }
        else if (row.IsQuota)
        {
            if (header is "项目编码" or "项目特征")
                e.Cancel = true;
        }
    }

    private void BoqGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (FindVisualParent<Button>(e.OriginalSource as DependencyObject) is not null)
            return;

        var cell = FindVisualParent<DataGridCell>(e.OriginalSource as DependencyObject);
        if (cell?.Column?.Header?.ToString() is "类别" or "项目编码" && cell.DataContext is PricingGridRow row)
        {
            if (row.IsQuota)
                OpenOrFocusQueryWindow(2); // 定额
            else
                OpenOrFocusQueryWindow(0); // 清单指引
            e.Handled = true;
        }
    }

    private void TogglePricingRowExpand_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: PricingGridRow row })
            ViewModel.TogglePricingRowExpandedCommand.Execute(row);
        e.Handled = true;
    }

    private void QuotaResourceGrid_BeginningEdit(object? sender, DataGridBeginningEditEventArgs e)
    {
        if (!ViewModel.IsQuotaResourceEditable)
            e.Cancel = true;
    }

    private void ApplyConversionOption_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: StandardConversionOptionItem opt })
            ViewModel.ApplyStandardConversionOptionCommand.Execute(opt);
    }

    private void ConversionNumberBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && sender is TextBox { DataContext: StandardConversionOptionItem opt })
        {
            ViewModel.ApplyStandardConversionOptionCommand.Execute(opt);
            e.Handled = true;
        }
    }

    private void AuditComparisonGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (ViewModel.SelectedAuditComparisonRow is { } row)
            ViewModel.LocateBoqInWorkspace(row.UnitProjectId, row.BoqItemId, row.Code);
    }

    private void AuditQualityGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (ViewModel.SelectedAuditFinding is { } f)
            ViewModel.LocateBoqInWorkspace(f.UnitProjectId, f.BoqItemId, f.BoqCode);
    }

    private void BoqGrid_CellEditEnding(object sender, DataGridCellEditEndingEventArgs e)
    {
        if (e.EditAction == DataGridEditAction.Commit)
        {
            ViewModel.RecordUndoPoint();
            ScheduleRecalcAfterCellCommit("清单工程量/内容更新并已重算");
        }
    }

    private void BoqGrid_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.V && (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
        {
            if (Keyboard.FocusedElement is not TextBox)
            {
                ViewModel.PasteBoqFromClipboardCommand.Execute(null);
                e.Handled = true;
            }
        }
    }

    private void QuotaGrid_CellEditEnding(object sender, DataGridCellEditEndingEventArgs e)
    {
        if (e.EditAction == DataGridEditAction.Commit)
        {
            ViewModel.RecordUndoPoint();
            ScheduleRecalcAfterCellCommit("定额参数更新并已重算");
        }
    }

    private void QuotaResourceGrid_CellEditEnding(object sender, DataGridCellEditEndingEventArgs e)
    {
        if (e.EditAction == DataGridEditAction.Commit)
        {
            ViewModel.RecordUndoPoint();
            ScheduleRecalcAfterCellCommit("工料机明细更新并已重算");
        }
    }

    private void MeasureGrid_CellEditEnding(object sender, DataGridCellEditEndingEventArgs e)
    {
        if (e.EditAction == DataGridEditAction.Commit)
        {
            ViewModel.RecordUndoPoint();
            ScheduleRecalcAfterCellCommit("措施项目更新并已重算");
        }
    }

    private void OtherGrid_CellEditEnding(object sender, DataGridCellEditEndingEventArgs e)
    {
        if (e.EditAction == DataGridEditAction.Commit)
        {
            ViewModel.RecordUndoPoint();
            ScheduleRecalcAfterCellCommit("其他项目更新并已重算");
        }
    }

    private void FeeGrid_CellEditEnding(object sender, DataGridCellEditEndingEventArgs e)
    {
        if (e.EditAction == DataGridEditAction.Commit)
        {
            ViewModel.RecordUndoPoint();
            ScheduleRecalcAfterCellCommit("取费程序更新并已重算");
        }
    }

    private void ResourceSummaryGrid_CellEditEnding(object sender, DataGridCellEditEndingEventArgs e)
    {
        if (e.EditAction != DataGridEditAction.Commit)
            return;

        if (e.Row.Item is ResourceSummaryRow row && e.EditingElement is TextBox tb)
        {
            var raw = tb.Text.Replace(",", "").Trim();
            if (decimal.TryParse(raw, NumberStyles.Any, CultureInfo.InvariantCulture, out var newPrice) && newPrice >= 0m)
            {
                Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
                {
                    ViewModel.ApplyResourcePriceChange(row, newPrice);
                });
            }
        }
    }

    private void QuickInputBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Down && ViewModel.QuickSuggestions.Count > 0)
        {
            ViewModel.IsQuickPopupOpen = true;
            var idx = ViewModel.SelectedQuickSuggestion is null
                ? 0
                : Math.Min(ViewModel.QuickSuggestions.IndexOf(ViewModel.SelectedQuickSuggestion) + 1, ViewModel.QuickSuggestions.Count - 1);
            ViewModel.SelectedQuickSuggestion = ViewModel.QuickSuggestions[idx];
            e.Handled = true;
        }
        else if (e.Key == Key.Up && ViewModel.QuickSuggestions.Count > 0)
        {
            var idx = ViewModel.SelectedQuickSuggestion is null
                ? 0
                : Math.Max(ViewModel.QuickSuggestions.IndexOf(ViewModel.SelectedQuickSuggestion) - 1, 0);
            ViewModel.SelectedQuickSuggestion = ViewModel.QuickSuggestions[idx];
            e.Handled = true;
        }
        else if (e.Key == Key.Enter)
        {
            ViewModel.ExecuteQuickInsert();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            ViewModel.IsQuickPopupOpen = false;
            e.Handled = true;
        }
    }

    private void QuickInsertButton_Click(object sender, RoutedEventArgs e) =>
        ViewModel.ExecuteQuickInsert();

    private void QuickSuggestionsList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (QuickSuggestionsList.SelectedItem is QuickSuggestionItem item)
            ViewModel.ExecuteQuickInsert(item);
    }

    private void QuickSuggestionsList_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && QuickSuggestionsList.SelectedItem is QuickSuggestionItem item)
        {
            ViewModel.ExecuteQuickInsert(item);
            QuickInputBox.Focus();
            e.Handled = true;
        }
    }

    private void StandardBoqGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (ViewModel.SelectedStandardBoqEntry is not null)
            ViewModel.InsertStandardBoqEntry(ViewModel.SelectedStandardBoqEntry, 1m);
    }

    private void DrawerQuotaGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (ViewModel.SelectedCatalogEntry is null) return;
        if (ViewModel.SelectedBoqItem is null || ViewModel.SelectedBoqItem.IsSectionHeader)
        {
            MessageBox.Show("套用定额前，请先在左侧分部分项列表中选中一条非分部标题的清单子目。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        var qty = MainViewModel.EstimateDefaultQuotaQty(ViewModel.SelectedBoqItem.Quantity, ViewModel.SelectedCatalogEntry.Unit);
        ViewModel.AttachCatalogQuotaToSelectedBoq(ViewModel.SelectedCatalogEntry, qty);
    }

    private void OpenNewBoqDialog_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel.ActiveUnitProject is null) return;
        var nextNo = ViewModel.ActiveUnitProject.BoqItems.Count(b => !b.IsSectionHeader) + 1;
        var dlg = new NewBoqDialog($"BC{nextNo:000}")
        {
            Owner = this
        };
        if (dlg.ShowDialog() == true && dlg.CreatedItem is not null)
        {
            ViewModel.InsertSupplementaryBoq(dlg.CreatedItem);
        }
    }

    private void OpenNewSupplementaryQuota_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel.SelectedBoqItem is null || ViewModel.SelectedBoqItem.IsSectionHeader)
        {
            MessageBox.Show("请先在分部分项中选中一条非分部标题的清单子目，再新增补充定额。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var nextNo = ViewModel.SelectedBoqItem.QuotaItems.Count + 1;
        var dlg = new NewQuotaDialog(ViewModel.SelectedBoqItem.Quantity, catalogOnlyMode: false, defaultCode: $"B1-{nextNo}")
        {
            Owner = this
        };
        if (dlg.ShowDialog() == true && dlg.CreatedQuota is not null)
        {
            if (dlg.SaveToCatalog && dlg.CreatedCatalogEntry is not null)
                ViewModel.SaveCustomCatalogQuota(dlg.CreatedCatalogEntry);
            ViewModel.AttachSupplementaryQuota(dlg.CreatedQuota);
        }
    }

    private void OpenNewCatalogQuota_Click(object sender, RoutedEventArgs e)
    {
        var nextNo = ViewModel.CatalogEntries.Count + 1;
        var dlg = new NewQuotaDialog(1m, catalogOnlyMode: true, defaultCode: $"QY-{nextNo:000}")
        {
            Owner = this
        };
        if (dlg.ShowDialog() == true && dlg.CreatedCatalogEntry is not null)
        {
            ViewModel.SaveCustomCatalogQuota(dlg.CreatedCatalogEntry);
        }
    }

    private void OpenQuotaPicker_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel.SelectedBoqItem is null || ViewModel.SelectedBoqItem.IsSectionHeader)
        {
            MessageBox.Show("请先在分部分项中选择一条非分部标题的清单子目。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var dlg = new QuotaPickerDialog(ViewModel.SelectedBoqItem.Quantity)
        {
            Owner = this
        };
        if (dlg.ShowDialog() == true && dlg.SelectedEntry is not null)
        {
            ViewModel.AttachCatalogQuotaToSelectedBoq(dlg.SelectedEntry, dlg.QuotaQuantity);
        }
    }

    private void OpenQuotaConversion_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel.SelectedQuotaItem is null)
        {
            MessageBox.Show("请先在下方关联定额中选中一条定额子目。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        ViewModel.RecordUndoPoint();
        var dlg = new QuotaConversionDialog(ViewModel.SelectedQuotaItem)
        {
            Owner = this
        };
        if (dlg.ShowDialog() == true && dlg.HasChanges)
        {
            ViewModel.CommitEditAndRecalculate("定额换算完成并已重算综合单价");
        }
    }

    private void OpenMcpDialog_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new McpControlDialog(ViewModel, _bridgeServer)
        {
            Owner = this
        };
        dlg.ShowDialog();
    }

    private void AuditXmlFile_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Filter = "造价接口文件 (*.cos4;*.xml;*.zbs;*.tbs)|*.cos4;*.xml;*.zbs;*.tbs|广东 COS4 接口 (*.cos4)|*.cos4|XML 接口 (*.xml;*.zbs;*.tbs)|*.xml;*.zbs;*.tbs|所有文件 (*.*)|*.*",
            Title = "选择待审核的 COS4 / XML 造价文件"
        };
        if (dlg.ShowDialog() != true) return;

        try
        {
            var report = XmlAuditService.AuditXmlFile(dlg.FileName);
            var sb = new StringBuilder();
            sb.AppendLine($"文件：{System.IO.Path.GetFileName(report.FilePath)}");
            sb.AppendLine($"根节点：<{report.RootTag}>  编码：{report.DetectedEncoding}  计价标准：{report.DetectedStandard}");
            sb.AppendLine($"工程名称：{report.ProjectName}（{report.UnitProjectCount} 个单位工程，{report.TotalBoqCount} 条清单）");
            sb.AppendLine($"引擎复算总造价：{report.TotalCost:#,##0.00} 元   单方指标：{report.UnitAreaCost:#,##0.00} 元/m²");
            sb.AppendLine($"审核结果：错误 {report.ErrorCount} 项 / 警告 {report.WarningCount} 项 / 总计 {report.Findings.Count} 条");
            sb.AppendLine();
            foreach (var f in report.Findings.Take(15))
                sb.AppendLine($"[{f.Severity}] {f.Category} ({f.BoqCode}): {f.Message}");
            if (report.Findings.Count > 15)
                sb.AppendLine($"... 另有 {report.Findings.Count - 15} 条问题，可通过 MCP costcraft_audit_xml 查看完整明细。");
            if (report.Findings.Count == 0)
                sb.AppendLine("未发现算术勾稽错误、重复编码、漏项或单价异常，审核通过！");

            MessageBox.Show(sb.ToString(), "XML 造价文件审核报告", MessageBoxButton.OK,
                report.ErrorCount > 0 ? MessageBoxImage.Warning : MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show($"XML 审核失败：{ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void ShowHelp_Click(object sender, RoutedEventArgs e)
    {
        MessageBox.Show(
            """
            CostCraft 工程造价计价软件 (GCCP 快捷模式 / GB50500-2013 & GB/T50500-2024)

            1. 广联达式新增清单与定额：
               • 查询清单库 (F2)：右侧切换 24清单 / 13清单，双击任一标准清单自动生成12位顺序编码（...001/...002）插入当前行后；
               • 查询定额库 (F3)：选中清单后，双击右侧定额即可自动套用并计算综合单价；
               • 快捷输入框：直接输入编码或名称（如“挖基坑”、“010502”、“矩形柱”），回车即插入；
               • 补充清单 (Ctrl+I) / 补充定额：支持新增国标以外的自定义补充清单与补充定额（可同时存入定额库）。

            2. 常用快捷键：
               • F2 / F3：打开清单库 / 定额库抽屉
               • Ctrl+I：新增补充清单
               • Ctrl+N / Ctrl+O / Ctrl+S：新建 / 打开 / 保存 (.cost 单文件SQLite工程)
               • Ctrl+Z / Ctrl+Y：全局撤销 / 重做（最多50步）
               • F9：全工程重新算价
            """,
            "使用说明",
            MessageBoxButton.OK,
            MessageBoxImage.Information);
    }
}

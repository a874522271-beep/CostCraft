using System.Globalization;
using System.Windows;
using CostCraft.Domain.Enums;
using CostCraft.Domain.Models;
using CostCraft.Engine.Calculation;
using CostCraft.Engine.Presets;
using CostCraft.Persistence.Sqlite;

namespace CostCraft.App.Views;

public partial class NewProjectWizardDialog : Window
{
    public CostProject? CreatedProject { get; private set; }

    public NewProjectWizardDialog(
        ProjectCompilationType defaultCompilationType = ProjectCompilationType.BiddingControlPrice,
        bool singleUnitQuickMode = false)
    {
        InitializeComponent();

        CompilationTypeCombo.ItemsSource = new[]
        {
            ProjectCompilationType.BiddingControlPrice,
            ProjectCompilationType.BidQuotation,
            ProjectCompilationType.Budget,
            ProjectCompilationType.Settlement,
            ProjectCompilationType.Audit
        };
        CompilationTypeCombo.SelectedItem = defaultCompilationType;

        RegionCombo.ItemsSource = new[]
        {
            "广东省（2018综合定额）",
            "国家标准（通用）",
            "北京市（建设工程计价依据）",
            "上海市（建筑和装饰预算定额）",
            "江苏省（建筑与装饰计价定额）",
            "浙江省（建设工程计价规则）",
            "四川省（建设工程工程量清单计价定额）",
            "山东省（建筑工程消耗量定额）"
        };
        RegionCombo.SelectedIndex = 0;

        ProjectNameBox.Text = defaultCompilationType switch
        {
            ProjectCompilationType.BiddingControlPrice => "新建招标控制价项目",
            ProjectCompilationType.BidQuotation => "新建投标报价项目",
            ProjectCompilationType.Budget => "新建施工图预算项目",
            ProjectCompilationType.Settlement => "新建竣工结算/审核项目",
            _ => "新建工程项目"
        };

        if (singleUnitQuickMode)
        {
            Title = "新建单位工程向导 — CostCraft 云计价 7.0";
            ProjectNameBox.Text = "新建单专业单位工程";
        }

        try
        {
            var quotaRepo = new SqliteQuotaCatalogRepository();
            var count = quotaRepo.GetCount();
            QuotaCatalogInfoText.Text = quotaRepo.HasStandardDatabase
                ? $"已关联本地及广东2018全专业定额库（当前共 {count} 条定额子目，按粤建市〔2019〕6号文计价）"
                : $"已关联本地定额库 quotas.db（当前可用 {count} 条定额子目，支持 Excel 扩展导入）";
        }
        catch
        {
            QuotaCatalogInfoText.Text = "已就绪本地定额库 quotas.db";
        }

        ProjectNameBox.Focus();
        ProjectNameBox.SelectAll();
    }

    private void TaxRadio_Checked(object sender, RoutedEventArgs e)
    {
        if (VatRateBox is null) return;
        VatRateBox.Text = TaxSimplifiedRadio.IsChecked == true ? "3" : "9";
    }

    private void Confirm_Click(object sender, RoutedEventArgs e)
    {
        var projName = ProjectNameBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(projName))
        {
            MessageBox.Show("请输入建设项目名称。", "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (!decimal.TryParse(BuildingAreaBox.Text.Trim(), NumberStyles.Any, CultureInfo.InvariantCulture, out var area) || area <= 0m)
        {
            MessageBox.Show("请输入大于 0 的建筑面积。", "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (!decimal.TryParse(VatRateBox.Text.Trim(), NumberStyles.Any, CultureInfo.InvariantCulture, out var vatRate) || vatRate < 0m)
        {
            MessageBox.Show("请输入有效的增值税率（%）。", "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var selectedSpecs = new List<(string Name, string Specialty, string SectionCode, string SectionName)>();
        if (UnitCivilCheck.IsChecked == true)
            selectedSpecs.Add(("房屋建筑与装饰工程", "土建工程", "0101", "第一部分 土石方与基础工程"));
        if (UnitMepCheck.IsChecked == true)
            selectedSpecs.Add(("通用安装工程", "安装工程", "0301", "第一部分 通用安装工程"));
        if (UnitMunicipalCheck.IsChecked == true)
            selectedSpecs.Add(("市政工程", "市政工程", "0401", "第一部分 市政土石方工程"));
        if (UnitLandscapeCheck.IsChecked == true)
            selectedSpecs.Add(("园林绿化工程", "园林工程", "0501", "第一部分 绿化及园路工程"));

        if (selectedSpecs.Count == 0)
        {
            MessageBox.Show("请至少勾选一个专业单位工程。", "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var stdVersion = Std2013Radio.IsChecked == true ? PricingStandardVersion.Gb2013 : PricingStandardVersion.Gb2024;
        var taxMode = TaxSimplifiedRadio.IsChecked == true ? TaxMode.Simplified : TaxMode.General;
        var compType = CompilationTypeCombo.SelectedItem is ProjectCompilationType ct
            ? ct
            : ProjectCompilationType.BiddingControlPrice;

        var project = new CostProject
        {
            Code = string.IsNullOrWhiteSpace(ProjectCodeBox.Text) ? "GC-2026-001" : ProjectCodeBox.Text.Trim(),
            Name = projName,
            StandardVersion = stdVersion,
            StandardName = stdVersion == PricingStandardVersion.Gb2024
                ? "GB/T 50500-2024 建设工程工程量清单计价标准"
                : "GB 50500-2013 建设工程工程量清单计价规范",
            CompilationType = compType,
            RegionName = string.IsNullOrWhiteSpace(RegionCombo.Text) ? "国家标准（通用）" : RegionCombo.Text.Trim(),
            OwnerUnit = OwnerUnitBox.Text.Trim(),
            PreparingUnit = PreparingUnitBox.Text.Trim(),
            PreparedBy = string.IsNullOrWhiteSpace(PreparedByBox.Text) ? "造价工程师" : PreparedByBox.Text.Trim(),
            TaxMode = taxMode,
            VatRate = vatRate,
            BuildingArea = area
        };

        var single = new SingleProject
        {
            Code = "DX-01",
            Name = string.IsNullOrWhiteSpace(SingleNameBox.Text) ? "1#楼单项工程" : SingleNameBox.Text.Trim(),
            SortOrder = 1,
            BuildingArea = area
        };

        var addPresets = PresetMeasuresCheck.IsChecked == true;
        var isGuangdong = FeeTemplateFactory.IsGuangdongRegion(project.RegionName);
        int uSort = 0;
        foreach (var (uName, uSpec, secCode, secName) in selectedSpecs)
        {
            uSort++;
            var unit = new UnitProject
            {
                Code = $"DW-{uSort:00}",
                Name = uName,
                Specialty = uSpec,
                SortOrder = uSort,
                BuildingArea = area,
                FeeProgramRows = FeeTemplateFactory.CreateFeeProgram(taxMode, stdVersion, project.RegionName, vatRate),
                OtherItems = OtherItemsTemplateFactory.CreateStandardOtherItems()
            };

            if (addPresets)
            {
                unit.BoqItems.Add(new BoqItem
                {
                    SortOrder = 1,
                    IsSectionHeader = true,
                    Code = secCode,
                    Name = secName
                });
                var safetyRate = isGuangdong
                    ? uSpec switch
                    {
                        "安装工程" => 35.77m,
                        "市政工程" => 16.50m,
                        "园林工程" => 10.00m,
                        _ => 19.00m
                    }
                    : (uSpec == "安装工程" ? 11.20m : 12.50m);
                unit.MeasureItems.Add(new MeasureItem
                {
                    SortOrder = 1,
                    Code = "CS-AQWM",
                    Name = isGuangdong ? "绿色施工安全防护措施费（不可竞争费）" : "安全文明施工费（不可竞争费）",
                    MeasureKind = MeasureKind.LumpSum,
                    CalculationBaseExpression = "FBFX_LM",
                    Rate = safetyRate,
                    IsNonCompetitive = true,
                    Remark = isGuangdong
                        ? "广东2018综合定额不可竞争费（以分部分项人工费+施工机具费为基数）"
                        : "按分部分项人工+机械费为基数"
                });
            }

            single.UnitProjects.Add(unit);
        }

        project.SingleProjects.Add(single);
        PricingEngine.RecalculateProject(project);
        CreatedProject = project;
        DialogResult = true;
    }
}

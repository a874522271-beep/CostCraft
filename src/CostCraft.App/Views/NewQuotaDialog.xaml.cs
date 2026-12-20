using System.Globalization;
using System.Windows;
using CostCraft.Domain.Enums;
using CostCraft.Domain.Models;
using CostCraft.Engine.Calculation;

namespace CostCraft.App.Views;

public partial class NewQuotaDialog : Window
{
    private readonly bool _catalogOnlyMode;

    public QuotaItem? CreatedQuota { get; private set; }
    public QuotaCatalogEntry? CreatedCatalogEntry { get; private set; }
    public bool SaveToCatalog => SaveToCatalogCheck.IsChecked == true;

    public NewQuotaDialog(decimal defaultQuantity = 1m, bool catalogOnlyMode = false, string defaultCode = "B1-1")
    {
        InitializeComponent();
        _catalogOnlyMode = catalogOnlyMode;

        SpecialtyCombo.ItemsSource = new[]
        {
            "企业补充定额", "土石方工程", "混凝土工程", "钢筋工程", "模板工程",
            "砌筑工程", "屋面及防水", "装饰装修", "安装工程", "市政工程"
        };
        SpecialtyCombo.SelectedIndex = 0;
        CodeBox.Text = defaultCode;
        QtyBox.Text = (defaultQuantity > 0m ? defaultQuantity : 1m).ToString("0.####", CultureInfo.InvariantCulture);

        if (_catalogOnlyMode)
        {
            Title = "新增企业/自定义定额到定额库";
            HeaderHintText.Text = "填写新定额的编号、专业与基准人工/材料/机械单价，确定后将直接写入本地定额库（quotas.db）。";
            SaveToCatalogCheck.IsChecked = true;
            SaveToCatalogCheck.IsEnabled = false;
            QtyBox.IsEnabled = false;
        }

        NameBox.Focus();
    }

    private void Confirm_Click(object sender, RoutedEventArgs e)
    {
        var code = CodeBox.Text.Trim();
        var name = NameBox.Text.Trim();
        var unit = UnitBox.Text.Trim();
        var specialty = string.IsNullOrWhiteSpace(SpecialtyCombo.Text) ? "企业补充定额" : SpecialtyCombo.Text.Trim();

        if (string.IsNullOrWhiteSpace(code) || string.IsNullOrWhiteSpace(name))
        {
            MessageBox.Show("请输入定额编号与定额名称。", "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (!TryParseNonNeg(QtyBox.Text, out var qty) ||
            !TryParseNonNeg(MgmtRateBox.Text, out var mgmtRate) ||
            !TryParseNonNeg(ProfitRateBox.Text, out var profitRate) ||
            !TryParseNonNeg(LaborPriceBox.Text, out var laborPrice) ||
            !TryParseNonNeg(MaterialPriceBox.Text, out var matPrice) ||
            !TryParseNonNeg(MachinePriceBox.Text, out var machPrice))
        {
            MessageBox.Show("请检查数量、费率和单价是否为有效非负数字。", "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var catResources = new List<QuotaCatalogResource>();
        if (laborPrice > 0m)
        {
            catResources.Add(new QuotaCatalogResource
            {
                ResourceCode = $"RG-{code}",
                Name = "补充人工",
                Spec = "综合",
                Category = ResourceCategory.Labor,
                Unit = "工日",
                Consumption = 1m,
                BasePrice = laborPrice,
                MarketPrice = laborPrice
            });
        }
        if (matPrice > 0m)
        {
            catResources.Add(new QuotaCatalogResource
            {
                ResourceCode = $"CL-{code}",
                Name = "补充材料",
                Spec = "综合",
                Category = ResourceCategory.Material,
                Unit = string.IsNullOrWhiteSpace(unit) ? "项" : unit,
                Consumption = 1m,
                BasePrice = matPrice,
                MarketPrice = matPrice
            });
        }
        if (machPrice > 0m)
        {
            catResources.Add(new QuotaCatalogResource
            {
                ResourceCode = $"JX-{code}",
                Name = "补充机械",
                Spec = "综合",
                Category = ResourceCategory.Machine,
                Unit = "台班",
                Consumption = 1m,
                BasePrice = machPrice,
                MarketPrice = machPrice
            });
        }

        CreatedCatalogEntry = new QuotaCatalogEntry
        {
            LibraryName = "用户补充定额库",
            Specialty = specialty,
            Code = code,
            Name = name,
            Unit = string.IsNullOrWhiteSpace(unit) ? "项" : unit,
            ManagementFeeBase = ManagementFeeBase.LaborAndMachine,
            DefaultManagementRate = mgmtRate,
            DefaultProfitRate = profitRate,
            DefaultRiskRate = 0m,
            Resources = catResources
        };

        if (!_catalogOnlyMode)
        {
            CreatedQuota = QuotaConverter.CreateQuotaFromCatalog(CreatedCatalogEntry, qty > 0m ? qty : 1m);
        }

        DialogResult = true;
    }

    private static bool TryParseNonNeg(string text, out decimal value) =>
        decimal.TryParse(text.Trim(), NumberStyles.Any, CultureInfo.InvariantCulture, out value) && value >= 0m;
}

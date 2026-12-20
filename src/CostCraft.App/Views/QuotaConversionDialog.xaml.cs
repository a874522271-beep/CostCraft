using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using CostCraft.Domain.Models;
using CostCraft.Engine.Calculation;

namespace CostCraft.App.Views;

public partial class QuotaConversionDialog : Window
{
    private readonly QuotaItem _quota;
    public bool HasChanges { get; private set; }

    public QuotaConversionDialog(QuotaItem quota)
    {
        InitializeComponent();
        _quota = quota;
        QuotaHeaderText.Text = $"{quota.Code}  {quota.Name}（{quota.Unit}）";
        QuotaSubText.Text = $"当前综合单价：{quota.ComprehensiveUnitCost:N2} 元    备注：{quota.ConversionNote}";

        SourceResourceCombo.ItemsSource = quota.Resources;
        if (quota.Resources.Count > 0)
            SourceResourceCombo.SelectedIndex = 0;
    }

    private void SourceResourceCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (SourceResourceCombo.SelectedItem is QuotaResourceLine res)
        {
            NewCodeBox.Text = res.ResourceCode;
            NewNameBox.Text = res.Name;
            NewSpecBox.Text = res.Spec;
            NewPriceBox.Text = res.MarketPrice.ToString("0.00", CultureInfo.InvariantCulture);
            NewConsBox.Text = res.Consumption.ToString("0.####", CultureInfo.InvariantCulture);
        }
    }

    private void ApplyCoefficient_Click(object sender, RoutedEventArgs e)
    {
        if (!TryParsePositive(LaborFactorBox.Text, out var l) ||
            !TryParsePositive(MaterialFactorBox.Text, out var m) ||
            !TryParsePositive(MachineFactorBox.Text, out var mc))
        {
            MessageBox.Show("请输入大于 0 的有效换算系数。", "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        QuotaConverter.ApplyCoefficientConversion(_quota, l, m, mc, CustomNoteBox.Text);
        HasChanges = true;
        DialogResult = true;
    }

    private void ApplyReplace_Click(object sender, RoutedEventArgs e)
    {
        if (SourceResourceCombo.SelectedItem is not QuotaResourceLine selected)
        {
            MessageBox.Show("请选择要替换的工料机明细行。", "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        if (!decimal.TryParse(NewPriceBox.Text, NumberStyles.Any, CultureInfo.InvariantCulture, out var price) || price < 0m)
        {
            MessageBox.Show("请输入有效的市场单价。", "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        decimal? cons = null;
        if (decimal.TryParse(NewConsBox.Text, NumberStyles.Any, CultureInfo.InvariantCulture, out var parsedCons) && parsedCons > 0m)
            cons = parsedCons;

        QuotaConverter.ReplaceMaterial(
            _quota,
            selected.ResourceCode,
            NewCodeBox.Text.Trim(),
            NewNameBox.Text.Trim(),
            NewSpecBox.Text.Trim(),
            price,
            cons);

        HasChanges = true;
        DialogResult = true;
    }

    private static bool TryParsePositive(string text, out decimal value)
    {
        if (decimal.TryParse(text.Trim(), NumberStyles.Any, CultureInfo.InvariantCulture, out value) && value > 0m)
            return true;
        value = 1m;
        return false;
    }
}

using System.Globalization;
using System.Windows;
using CostCraft.Domain.Models;

namespace CostCraft.App.Views;

public partial class NewBoqDialog : Window
{
    public BoqItem? CreatedItem { get; private set; }

    public NewBoqDialog(string defaultCode = "BC001")
    {
        InitializeComponent();
        CodeBox.Text = defaultCode;
        NameBox.Focus();
    }

    private void Confirm_Click(object sender, RoutedEventArgs e)
    {
        var code = CodeBox.Text.Trim();
        var name = NameBox.Text.Trim();
        var unit = UnitBox.Text.Trim();

        if (string.IsNullOrWhiteSpace(name))
        {
            MessageBox.Show("请输入清单项目名称。", "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        if (!decimal.TryParse(QtyBox.Text.Trim(), NumberStyles.Any, CultureInfo.InvariantCulture, out var qty) || qty < 0m)
        {
            MessageBox.Show("请输入有效的非负工程量。", "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        CreatedItem = new BoqItem
        {
            IsSectionHeader = false,
            Code = string.IsNullOrWhiteSpace(code) ? "BC001" : code,
            Name = name,
            Unit = string.IsNullOrWhiteSpace(unit) ? "项" : unit,
            Quantity = qty,
            FeatureDescription = FeatureBox.Text.Trim()
        };

        DialogResult = true;
    }
}

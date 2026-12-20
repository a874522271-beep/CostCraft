using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using CostCraft.App.ViewModels;
using CostCraft.Domain.Models;
using CostCraft.Persistence.Sqlite;

namespace CostCraft.App.Views;

public partial class QuotaPickerDialog : Window
{
    private readonly SqliteQuotaCatalogRepository _repo = new();
    public QuotaCatalogEntry? SelectedEntry { get; private set; }
    public decimal QuotaQuantity { get; private set; } = 1m;

    public QuotaPickerDialog(decimal boqQuantity)
    {
        InitializeComponent();
        SpecialtyCombo.ItemsSource = _repo.GetSpecialties();
        SpecialtyCombo.SelectedIndex = 0;
        LoadRows();

        if (CatalogGrid.SelectedItem is QuotaCatalogEntry first)
            QtyBox.Text = MainViewModel.EstimateDefaultQuotaQty(boqQuantity, first.Unit).ToString("0.####", CultureInfo.InvariantCulture);

        CatalogGrid.SelectionChanged += (_, _) =>
        {
            if (CatalogGrid.SelectedItem is QuotaCatalogEntry entry)
                QtyBox.Text = MainViewModel.EstimateDefaultQuotaQty(boqQuantity, entry.Unit).ToString("0.####", CultureInfo.InvariantCulture);
        };
    }

    private void LoadRows()
    {
        var spec = SpecialtyCombo.SelectedItem as string;
        var rows = _repo.Search(SearchBox.Text, spec);
        CatalogGrid.ItemsSource = rows;
        if (rows.Count > 0)
            CatalogGrid.SelectedIndex = 0;
    }

    private void FilterChanged(object sender, SelectionChangedEventArgs e) => LoadRows();
    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e) => LoadRows();

    private void CatalogGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e) => AcceptSelection();
    private void Confirm_Click(object sender, RoutedEventArgs e) => AcceptSelection();

    private void AcceptSelection()
    {
        if (CatalogGrid.SelectedItem is not QuotaCatalogEntry entry)
        {
            MessageBox.Show("请先选择一条定额子目。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (!decimal.TryParse(QtyBox.Text.Trim(), NumberStyles.Any, CultureInfo.InvariantCulture, out var qty) || qty <= 0m)
        {
            MessageBox.Show("请输入大于 0 的套用工程量。", "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        SelectedEntry = entry;
        QuotaQuantity = qty;
        DialogResult = true;
    }
}

using System.Windows;

namespace CostCraft.App.Views;

public partial class RenameNodeDialog : Window
{
    public string ResultName { get; private set; } = string.Empty;

    public RenameNodeDialog(string title, string prompt, string initialName)
    {
        InitializeComponent();
        Title = title;
        PromptTextBlock.Text = prompt;
        NameTextBox.Text = initialName;
        Loaded += (_, _) =>
        {
            NameTextBox.Focus();
            NameTextBox.SelectAll();
        };
    }

    private void Confirm_Click(object sender, RoutedEventArgs e)
    {
        var name = NameTextBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(name))
        {
            MessageBox.Show(this, "名称不能为空。", "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
            NameTextBox.Focus();
            return;
        }

        ResultName = name;
        DialogResult = true;
    }
}

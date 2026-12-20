using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using CostCraft.App.Bridge;
using CostCraft.App.ViewModels;

namespace CostCraft.App.Views;

public partial class McpControlDialog : Window
{
    private readonly McpBridgeServer _bridgeServer;
    private readonly MainViewModel _vm;

    public McpControlDialog(MainViewModel vm, McpBridgeServer bridgeServer)
    {
        InitializeComponent();
        _vm = vm;
        _bridgeServer = bridgeServer;
        DataContext = vm;

        UrlInfoText.Text = $"本地回环桥接地址：{_bridgeServer.BaseUrl.TrimEnd('/')}（支持 AI 通过 MCP 实时套用/换算定额，Ctrl+Z 可撤销）";
        RefreshUiState();
    }

    private void RefreshUiState()
    {
        ToggleBridgeButton.Content = _bridgeServer.IsRunning ? "停止 MCP 通信" : "启动 MCP 通信";

        var mcpExe = FindMcpExePath();
        McpExePathText.Text = mcpExe;

        var configPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            ".gemini", "config", "mcp_config.json");
        if (File.Exists(configPath) && File.ReadAllText(configPath).Contains("\"costcraft\"", StringComparison.OrdinalIgnoreCase))
        {
            ConfigStatusText.Text = $"已全局注册至 {configPath}";
        }
        else
        {
            ConfigStatusText.Text = "未检测到全局注册（可点击下方按钮复制配置）";
        }
    }

    private void ToggleBridge_Click(object sender, RoutedEventArgs e)
    {
        if (_bridgeServer.IsRunning)
            _bridgeServer.Stop();
        else
            _bridgeServer.Start();
        RefreshUiState();
    }

    private async void TestHealth_Click(object sender, RoutedEventArgs e)
    {
        if (!_bridgeServer.IsRunning)
        {
            MessageBox.Show("MCP 通信服务当前未启动，请先点击【启动 MCP 通信】。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(3) };
            var resp = await http.GetStringAsync($"{_bridgeServer.BaseUrl}health");
            MessageBox.Show($"MCP 本地桥接响应正常：\n\n{resp}", "连通性测试通过", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show($"连通性测试失败：{ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void CopyConfig_Click(object sender, RoutedEventArgs e)
    {
        var mcpExe = FindMcpExePath();
        var snippet = JsonSerializer.Serialize(new
        {
            costcraft = new
            {
                command = mcpExe,
                args = Array.Empty<string>()
            }
        }, new JsonSerializerOptions { WriteIndented = true });

        Clipboard.SetText(snippet);
        MessageBox.Show("已将 costcraft MCP 配置 JSON 复制到剪贴板。", "已复制", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void ClearLogs_Click(object sender, RoutedEventArgs e)
    {
        _vm.McpLogs.Clear();
    }

    private static string FindMcpExePath()
    {
        var adjacent = Path.Combine(AppContext.BaseDirectory, "CostCraft.Mcp.exe");
        if (File.Exists(adjacent)) return adjacent;

        var repoRelease = @"D:\CostCraft\src\CostCraft.Mcp\bin\Release\net8.0\CostCraft.Mcp.exe";
        if (File.Exists(repoRelease)) return repoRelease;

        return repoRelease;
    }
}

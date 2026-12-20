using System.IO;
using System.Text.Json;
using CostCraft.Domain.Enums;
using CostCraft.Domain.Models;

namespace CostCraft.App.Infrastructure;

public sealed class RecentProjectEntry
{
    public string FilePath { get; set; } = string.Empty;
    public string ProjectName { get; set; } = string.Empty;
    public string CompilationType { get; set; } = "招标控制价";
    public string StandardVersion { get; set; } = "24清单";
    public decimal TotalCost { get; set; }
    public DateTime LastOpenedAt { get; set; } = DateTime.Now;

    public string LastOpenedDisplay => LastOpenedAt.ToString("yyyy-MM-dd HH:mm");
}

/// <summary>
/// Persists up to 15 recently opened or saved CostCraft projects in %LocalAppData%\CostCraft\recent_projects.json.
/// </summary>
public sealed class RecentProjectsStore
{
    private const int MaxEntries = 15;
    private readonly string _storePath;

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true
    };

    public RecentProjectsStore(string? storePath = null)
    {
        _storePath = string.IsNullOrWhiteSpace(storePath)
            ? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "CostCraft",
                "recent_projects.json")
            : storePath;
    }

    public List<RecentProjectEntry> Load()
    {
        try
        {
            if (!File.Exists(_storePath))
                return new List<RecentProjectEntry>();
            var json = File.ReadAllText(_storePath);
            var list = JsonSerializer.Deserialize<List<RecentProjectEntry>>(json, JsonOpts) ?? [];
            return list.OrderByDescending(x => x.LastOpenedAt).Take(MaxEntries).ToList();
        }
        catch
        {
            return new List<RecentProjectEntry>();
        }
    }

    public List<RecentProjectEntry> Record(CostProject project, string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
            return Load();

        var list = Load();
        list.RemoveAll(x => string.Equals(x.FilePath, filePath, StringComparison.OrdinalIgnoreCase));

        var compLabel = project.CompilationType switch
        {
            ProjectCompilationType.BiddingControlPrice => "招标控制价",
            ProjectCompilationType.BidQuotation => "投标报价",
            ProjectCompilationType.Budget => "施工图预算",
            ProjectCompilationType.Settlement => "竣工结算",
            ProjectCompilationType.Audit => "造价审核",
            _ => "工程造价"
        };

        list.Insert(0, new RecentProjectEntry
        {
            FilePath = filePath,
            ProjectName = project.Name,
            CompilationType = compLabel,
            StandardVersion = project.StandardVersion == PricingStandardVersion.Gb2024 ? "24清单" : "13清单",
            TotalCost = project.TotalCost,
            LastOpenedAt = DateTime.Now
        });

        if (list.Count > MaxEntries)
            list = list.Take(MaxEntries).ToList();

        try
        {
            var dir = Path.GetDirectoryName(_storePath);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);
            File.WriteAllText(_storePath, JsonSerializer.Serialize(list, JsonOpts));
        }
        catch
        {
            // Ignore write errors to AppData
        }

        return list;
    }
}

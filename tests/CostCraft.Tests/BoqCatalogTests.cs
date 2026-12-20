using CostCraft.Domain.Enums;
using CostCraft.Domain.Models;
using CostCraft.Engine.Calculation;
using CostCraft.Persistence.Sqlite;

namespace CostCraft.Tests;

public sealed class BoqCatalogTests
{
    [Fact]
    public void BoqStandardsDb_Loads13And24StandardsWithExpectedCoverage()
    {
        var repo = new SqliteBoqCatalogRepository();
        Assert.True(repo.IsAvailable, $"Missing boq_standards.db at: {repo.DatabasePath}");

        var count13 = repo.GetCount("13清单");
        var count24 = repo.GetCount("24清单");

        Assert.True(count13 > 500, $"Expected > 500 13清单 items, got {count13}");
        Assert.True(count24 > 150, $"Expected > 150 24清单 items, got {count24}");

        var specs13 = repo.GetSpecialties("13清单");
        Assert.Contains("房屋建筑与装饰工程", specs13);
        Assert.Contains("通用安装工程", specs13);
        Assert.Contains("市政工程", specs13);

        var specs24 = repo.GetSpecialties("24清单");
        Assert.Contains("房屋建筑与装饰工程", specs24);
    }

    [Fact]
    public void BoqStandardsDb_SearchByCodeAndKeyword_ReturnsOfficialEntries()
    {
        var repo = new SqliteBoqCatalogRepository();

        var earthwork24 = repo.Search("24清单", null, null, "010101001");
        Assert.Contains(earthwork24, x => x.Code == "010101001" && !string.IsNullOrWhiteSpace(x.Name));

        var concrete13 = repo.Search("13清单", "房屋建筑与装饰工程", null, "矩形柱");
        Assert.Contains(concrete13, x => x.Code.StartsWith("010502", StringComparison.Ordinal));
    }

    [Fact]
    public void GenerateNext12DigitBoqCode_IncrementsSequentially()
    {
        var unit = new UnitProject();

        var first = PricingEngine.GenerateNext12DigitBoqCode(unit, "010502001");
        Assert.Equal("010502001001", first);

        unit.BoqItems.Add(new BoqItem { Code = first, Name = "矩形柱" });
        var second = PricingEngine.GenerateNext12DigitBoqCode(unit, "010502001");
        Assert.Equal("010502001002", second);

        unit.BoqItems.Add(new BoqItem { Code = "010502001005", Name = "矩形柱" });
        var sixth = PricingEngine.GenerateNext12DigitBoqCode(unit, "010502001");
        Assert.Equal("010502001006", sixth);
    }

    [Fact]
    public void BoqStandardsDb_BuildHierarchyTree_And_SearchByCodePrefix_MatchesGccp2024Structure()
    {
        var boqRepo = new SqliteBoqCatalogRepository();
        var tree = boqRepo.BuildHierarchyTree("24清单");

        Assert.NotEmpty(tree);
        var archNode = Assert.Single(tree, n => n.CodePrefix == "01");
        Assert.Equal("建筑装饰工程", archNode.DisplayName);
        Assert.True(archNode.IsExpandedByDefault);
        Assert.Contains(archNode.Children, c => c.CodePrefix == "0105" && c.DisplayName == "混凝土及钢筋混凝土工程");

        var items = boqRepo.SearchByCodePrefix("24清单", "0105");
        Assert.True(items.Count >= 50);
        Assert.Equal("010501001", items[0].Code);
        Assert.Equal("基础垫层", items[0].Name);
        Assert.Equal("m3", items[0].Unit);
        var raft = items.First(i => i.Code == "010502003");
        Assert.Equal("m3", raft.Unit); // normalized from OCR artifact m"

        var quotaRepo = new SqliteQuotaCatalogRepository();
        var chapters = quotaRepo.GetQuotaChapterTree("广东2018-房屋建筑与装饰工程");
        var idxEarth = chapters.FindIndex(c => c.Specialty == "土石方工程");
        var idxSupport = chapters.FindIndex(c => c.Specialty == "围护及支护工程");
        var idxDoor = chapters.FindIndex(c => c.Specialty == "门窗工程");
        Assert.True(idxEarth >= 0 && idxSupport > idxEarth && idxDoor > idxSupport);
    }
}

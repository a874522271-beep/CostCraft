using CostCraft.Domain.Enums;
using CostCraft.Domain.Models;
using CostCraft.Engine.Presets;
using CostCraft.Persistence.Sqlite;

namespace CostCraft.Tests;

public sealed class SqlitePersistenceTests
{
    [Fact]
    public void SaveAndLoadProject_RoundTripsExactHierarchyAndTotals()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "CostCraftTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        var costPath = Path.Combine(tempDir, "sample.cost");

        try
        {
            var original = SampleDataFactory.CreateSampleProject();
            original.CompilationType = ProjectCompilationType.BidQuotation;
            original.RegionName = "广东省（粤建标/综合定额）";
            original.OwnerUnit = "示范建设单位";
            original.PreparingUnit = "示范咨询公司";
            var repo = new SqliteProjectRepository();
            repo.Save(original, costPath);

            Assert.True(File.Exists(costPath));

            var loaded = repo.Load(costPath);

            Assert.Equal(original.Name, loaded.Name);
            Assert.Equal(original.CompilationType, loaded.CompilationType);
            Assert.Equal(original.RegionName, loaded.RegionName);
            Assert.Equal(original.OwnerUnit, loaded.OwnerUnit);
            Assert.Equal(original.PreparingUnit, loaded.PreparingUnit);
            Assert.Equal(original.TaxMode, loaded.TaxMode);
            Assert.Equal(original.VatRate, loaded.VatRate);
            Assert.Equal(original.TotalCost, loaded.TotalCost);
            Assert.Equal(original.UnitAreaCost, loaded.UnitAreaCost);
            Assert.Equal(original.SingleProjects.Count, loaded.SingleProjects.Count);
            Assert.Equal(
                original.SingleProjects[0].UnitProjects.Count,
                loaded.SingleProjects[0].UnitProjects.Count);
            Assert.Equal(
                original.SingleProjects[0].UnitProjects[0].BoqItems.Count,
                loaded.SingleProjects[0].UnitProjects[0].BoqItems.Count);
            Assert.Equal(
                original.SingleProjects[0].UnitProjects[0].TotalCost,
                loaded.SingleProjects[0].UnitProjects[0].TotalCost);
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, true);
        }
    }

    [Fact]
    public void QuotaCatalogRepository_AutoSeedsAndSupportsSearchAndUpsert()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "CostCraftCatalog_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        var dbPath = Path.Combine(tempDir, "quotas.db");

        try
        {
            var repo = new SqliteQuotaCatalogRepository(dbPath);
            var all = repo.Search();
            Assert.True(all.Count >= 20);

            var concreteOnly = repo.Search("混凝土", "混凝土工程");
            Assert.NotEmpty(concreteOnly);
            Assert.All(concreteOnly, q => Assert.Equal("混凝土工程", q.Specialty));

            repo.UpsertBatch([
                new QuotaCatalogEntry
                {
                    LibraryName = "企业定额",
                    Specialty = "装配式工程",
                    Code = "ZP-001",
                    Name = "预制叠合板安装",
                    Unit = "m3"
                }
            ]);

            var found = repo.Search("ZP-001");
            Assert.Single(found);
            Assert.Equal("预制叠合板安装", found[0].Name);
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, true);
        }
    }

    [Theory]
    [InlineData("CREATE TABLE extension_data (id INTEGER PRIMARY KEY);")]
    [InlineData("INSERT INTO meta_info (key, value) VALUES ('extra', 'preserve');")]
    public void SaveRefusesExtendedProject_OriginalPricingRemainsIntact(string sql)
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".cost");
        try
        {
            var repo = new SqliteProjectRepository();
            var project = SampleDataFactory.CreateSampleProject();
            repo.Save(project, path);
            var originalName = project.Name;
            using (var conn = new Microsoft.Data.Sqlite.SqliteConnection(
                new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString()))
            {
                conn.Open();
                using var command = conn.CreateCommand();
                command.CommandText = sql;
                command.ExecuteNonQuery();
            }

            project.Name = "不应覆盖原工程";
            Assert.Throws<InvalidOperationException>(() => repo.Save(project, path));
            Assert.Equal(originalName, repo.Load(path).Name);
        }
        finally
        {
            File.Delete(path);
        }
    }
}

using CostCraft.Domain.Enums;
using CostCraft.Domain.Math;
using CostCraft.Domain.Models;
using CostCraft.Engine.Calculation;
using CostCraft.Engine.Presets;
using CostCraft.Persistence.Sqlite;

namespace CostCraft.Tests;

public sealed class GuangdongQuotaTests
{
    [Fact]
    public void Guangdong2018Db_LoadsAllEightLibrariesAndSupportsFastSearch()
    {
        var stdPath = SqliteQuotaCatalogRepository.ResolveStandardQuotaDatabasePath();
        Assert.True(File.Exists(stdPath), $"Expected Guangdong 2018 DB at {stdPath}");

        var repo = new SqliteQuotaCatalogRepository();
        Assert.True(repo.HasStandardDatabase);

        var libs = repo.GetLibraries();
        Assert.Contains("广东2018-房屋建筑与装饰工程", libs);
        Assert.Contains("广东2018-通用安装工程", libs);
        Assert.Contains("广东2018-市政工程", libs);
        Assert.Contains("广东2018-园林绿化工程", libs);
        Assert.Contains("广东2018-城市地下综合管廊", libs);
        Assert.Contains("广东2018-城市轨道交通", libs);
        Assert.Contains("广东2018-传统建筑保护修复", libs);
        Assert.Contains("广东2019-城乡环境卫生作业", libs);

        Assert.True(repo.GetCount() > 10000);

        foreach (var code in new[] { "A1-1-1", "A1-6-1", "C10-1-68", "D2-1-1", "E1-1-22", "W1-1-43", "M1-1-1", "H1-1-1" })
        {
            var entry = repo.FindByCode(code);
            Assert.NotNull(entry);
            Assert.Equal(code, entry!.Code);
            Assert.NotEmpty(entry.Resources);
        }

        // Verify merged header names are preserved for keyword search
        var pipeMatches = repo.Search("室内雨水钢管", "全部", "广东2018-通用安装工程", limit: 20);
        Assert.Contains(pipeMatches, q => q.Code == "C10-1-68");
    }

    [Fact]
    public void Guangdong2018Quotas_RecalculateQuota_MatchesOfficialPdfBasePriceAndProfit()
    {
        var repo = new SqliteQuotaCatalogRepository();

        // 1. Building Earthwork A1-1-1 (PDF 基价=196.09, 管理费=26.32; formula (13.80+155.97)*15.50% = 26.31435 -> 26.31, base=196.08)
        var a111 = QuotaConverter.CreateQuotaFromCatalog(repo.FindByCode("A1-1-1")!, 1m);
        Assert.Equal(13.80m, a111.LaborUnitCost);
        Assert.Equal(0m, a111.MaterialUnitCost);
        Assert.Equal(155.97m, a111.MachineUnitCost);
        Assert.Equal(26.31m, a111.ManagementUnitCost);
        Assert.Equal(33.95m, a111.ProfitUnitCost);
        var a111Base = CostMath.RoundUnitPrice(a111.LaborUnitCost + a111.MaterialUnitCost + a111.MachineUnitCost + a111.ManagementUnitCost);
        Assert.Equal(196.08m, a111Base);
        Assert.True(Math.Abs(a111Base - 196.09m) <= 0.01m);

        // 2. Building Precast Concrete A1-6-1 (unpriced main material [10.050] at 0, conversion (0.080) excluded)
        var a161 = QuotaConverter.CreateQuotaFromCatalog(repo.FindByCode("A1-6-1")!, 1m);
        Assert.Equal(976.03m, a161.LaborUnitCost);
        Assert.Equal(162.38m, a161.MaterialUnitCost);
        Assert.Equal(0m, a161.MachineUnitCost);
        Assert.Equal(280.61m, a161.ManagementUnitCost);
        Assert.Equal(195.21m, a161.ProfitUnitCost);
        Assert.Equal(1419.02m, CostMath.RoundUnitPrice(a161.LaborUnitCost + a161.MaterialUnitCost + a161.MachineUnitCost + a161.ManagementUnitCost));
        Assert.Contains(a161.Resources, r => r.Category == ResourceCategory.MainMaterial && r.Consumption == 10.05m && r.MarketPrice == 0m);
        Assert.DoesNotContain(a161.Resources, r => r.ResourceCode == "80010690");

        // 3. MEP C10-1-68 (3 unpriced main materials excluded from base price until priced)
        var c10 = QuotaConverter.CreateQuotaFromCatalog(repo.FindByCode("C10-1-68")!, 1m);
        Assert.Equal(212.52m, c10.LaborUnitCost);
        Assert.Equal(3.22m, c10.MaterialUnitCost);
        Assert.Equal(13.16m, c10.MachineUnitCost);
        Assert.Equal(62.56m, c10.ManagementUnitCost);
        Assert.Equal(45.14m, c10.ProfitUnitCost);
        Assert.Equal(291.46m, CostMath.RoundUnitPrice(c10.LaborUnitCost + c10.MaterialUnitCost + c10.MachineUnitCost + c10.ManagementUnitCost));

        // 4. Municipal D2-1-1 (PDF 基价=192.48; formula (26.73+146.11)*11.36% = 19.6346 -> 19.63, base=192.47)
        var d211 = QuotaConverter.CreateQuotaFromCatalog(repo.FindByCode("D2-1-1")!, 1m);
        Assert.Equal(26.73m, d211.LaborUnitCost);
        Assert.Equal(146.11m, d211.MachineUnitCost);
        Assert.Equal(19.63m, d211.ManagementUnitCost);
        Assert.Equal(25.93m, d211.ProfitUnitCost);
        var d211Base = CostMath.RoundUnitPrice(d211.LaborUnitCost + d211.MaterialUnitCost + d211.MachineUnitCost + d211.ManagementUnitCost);
        Assert.Equal(192.47m, d211Base);
        Assert.True(Math.Abs(d211Base - 192.48m) <= 0.01m);

        // 5. Landscape E1-1-22 (PDF 管理费=139.71; formula (953.06+121.58)*13.00% = 139.7032 -> 139.70, profit=193.44)
        var e122 = QuotaConverter.CreateQuotaFromCatalog(repo.FindByCode("E1-1-22")!, 1m);
        Assert.Equal(953.06m, e122.LaborUnitCost);
        Assert.Equal(40.69m, e122.MaterialUnitCost);
        Assert.Equal(121.58m, e122.MachineUnitCost);
        Assert.Equal(139.70m, e122.ManagementUnitCost);
        Assert.Equal(193.44m, e122.ProfitUnitCost);

        // 6. Traditional Architecture W1-1-43 (Labor-only Management & Profit at 20%)
        var w143 = QuotaConverter.CreateQuotaFromCatalog(repo.FindByCode("W1-1-43")!, 1m);
        Assert.Equal(ManagementFeeBase.Labor, w143.ManagementFeeBase);
        Assert.Equal(1128.93m, w143.LaborUnitCost);
        Assert.Equal(225.79m, w143.ManagementUnitCost);
        Assert.Equal(225.79m, w143.ProfitUnitCost);

        // 7. Urban Rail Transit M1-1-1 (Profit = 7% of Labor + Material + Machine + Management)
        var m111 = QuotaConverter.CreateQuotaFromCatalog(repo.FindByCode("M1-1-1")!, 1m);
        Assert.Equal(ManagementFeeBase.LaborMachineMgmtAndFullCostProfit, m111.ManagementFeeBase);
        var m111FullBase = m111.LaborUnitCost + m111.MaterialUnitCost + m111.MachineUnitCost + m111.ManagementUnitCost;
        Assert.Equal(CostMath.RoundUnitPrice(m111FullBase * 0.07m), m111.ProfitUnitCost);
    }

    [Fact]
    public void Guangdong2018FeeProgram_NeverDoubleCountsRegulatoryFees_UnderGb2013AndGb2024()
    {
        var repo = new SqliteQuotaCatalogRepository();
        var a111Entry = repo.FindByCode("A1-1-1")!;
        var unit = new UnitProject
        {
            Code = "DW-01",
            Name = "房建工程",
            FeeProgramRows = FeeTemplateFactory.CreateFeeProgram(TaxMode.General, PricingStandardVersion.Gb2013, "广东省（2018综合定额）", 9m),
            BoqItems =
            [
                new BoqItem
                {
                    SortOrder = 1,
                    Code = "010101001001",
                    Name = "平整场地",
                    Unit = "m2",
                    Quantity = 1000m,
                    QuotaItems = [QuotaConverter.CreateQuotaFromCatalog(a111Entry, 10m)]
                }
            ],
            MeasureItems =
            [
                new MeasureItem
                {
                    SortOrder = 1,
                    Code = "CS-AQWM",
                    Name = "绿色施工安全防护措施费",
                    MeasureKind = MeasureKind.LumpSum,
                    CalculationBaseExpression = "FBFX_LM",
                    Rate = 19.00m,
                    IsNonCompetitive = true
                }
            ],
            OtherItems = OtherItemsTemplateFactory.CreateStandardOtherItems()
        };

        PricingEngine.RecalculateUnitProject(unit, TaxMode.General, 9m);

        Assert.Equal(0m, unit.RegulatoryFeeTotal);
        Assert.Equal(CostMath.RoundMoney(unit.BoqTotal + unit.MeasureTotal + unit.OtherTotal), unit.PreTaxTotal);
        Assert.Equal(CostMath.RoundMoney(unit.PreTaxTotal * 0.09m), unit.TaxTotal);
        Assert.Equal(CostMath.RoundMoney(unit.PreTaxTotal + unit.TaxTotal), unit.TotalCost);
    }

    [Fact]
    public void EstimateDefaultQuotaQty_Handles1000And100And10Multipliers()
    {
        Assert.Equal(2.500m, QuotaConverter.EstimateDefaultQuotaQty(2500m, "1000块"));
        Assert.Equal(12.500m, QuotaConverter.EstimateDefaultQuotaQty(1250m, "100m2"));
        Assert.Equal(4.200m, QuotaConverter.EstimateDefaultQuotaQty(42m, "10m"));
        Assert.Equal(15.000m, QuotaConverter.EstimateDefaultQuotaQty(15m, "m3"));
    }
}

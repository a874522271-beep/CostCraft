using CostCraft.Domain.Enums;
using CostCraft.Domain.Models;
using CostCraft.Engine.Calculation;
using CostCraft.Engine.Presets;

namespace CostCraft.Tests;

public sealed class PricingEngineTests
{
    [Fact]
    public void RecalculateUnitProject_HandVerifiedBoqAndFeeProgram_MatchesExpected()
    {
        var unit = new UnitProject
        {
            Code = "DW-TEST",
            Name = "测试单位工程",
            BuildingArea = 100m,
            FeeProgramRows = FeeTemplateFactory.CreateStandardFeeProgram(TaxMode.General, 9m),
            BoqItems =
            [
                new BoqItem { SortOrder = 1, IsSectionHeader = true, Code = "01", Name = "分部一" },
                new BoqItem
                {
                    SortOrder = 2,
                    IsSectionHeader = false,
                    Code = "010101001001",
                    Name = "混凝土垫层",
                    Unit = "m3",
                    Quantity = 10m,
                    QuotaItems =
                    [
                        new QuotaItem
                        {
                            Code = "Q-1",
                            Name = "垫层定额",
                            Unit = "10m3",
                            Quantity = 1m,
                            AdjustmentFactor = 1m,
                            ManagementFeeBase = ManagementFeeBase.LaborAndMachine,
                            ManagementRate = 20m,
                            ProfitRate = 10m,
                            RiskRate = 0m,
                            Resources =
                            [
                                new QuotaResourceLine
                                {
                                    ResourceCode = "L1", Name = "人工", Category = ResourceCategory.Labor,
                                    Unit = "工日", Consumption = 10m, BasePrice = 100m, MarketPrice = 100m
                                },
                                new QuotaResourceLine
                                {
                                    ResourceCode = "M1", Name = "混凝土", Category = ResourceCategory.MainMaterial,
                                    Unit = "m3", Consumption = 10m, BasePrice = 300m, MarketPrice = 300m
                                },
                                new QuotaResourceLine
                                {
                                    ResourceCode = "MC1", Name = "振动器", Category = ResourceCategory.Machine,
                                    Unit = "台班", Consumption = 2m, BasePrice = 50m, MarketPrice = 50m
                                }
                            ]
                        }
                    ]
                }
            ],
            MeasureItems =
            [
                new MeasureItem
                {
                    SortOrder = 1,
                    Code = "CS-1",
                    Name = "安全文明",
                    MeasureKind = MeasureKind.LumpSum,
                    CalculationBaseExpression = "FBFX_LABOR",
                    Rate = 10m,
                    IsNonCompetitive = true
                }
            ],
            OtherItems =
            [
                new OtherItem
                {
                    SortOrder = 1,
                    Code = "QT-1",
                    Name = "暂列金",
                    Kind = OtherItemKind.ProvisionalSum,
                    Unit = "项",
                    Quantity = 1m,
                    UnitPrice = 500m
                }
            ]
        };

        PricingEngine.RecalculateUnitProject(unit, TaxMode.General, 9m);

        // Quota unit cost: Labor=1000, Material=3000, Machine=100; FeeBase=1000+100=1100
        // Mgmt=1100*20%=220, Profit=1100*10%=110, Total=4430
        var boq = unit.BoqItems[1];
        Assert.Equal(100m, boq.LaborUnitPrice);
        Assert.Equal(300m, boq.MaterialUnitPrice);
        Assert.Equal(10m, boq.MachineUnitPrice);
        Assert.Equal(22m, boq.ManagementUnitPrice);
        Assert.Equal(11m, boq.ProfitUnitPrice);
        Assert.Equal(443m, boq.ComprehensiveUnitPrice);
        Assert.Equal(4430m, boq.TotalPrice);
        Assert.Equal(4430m, unit.BoqItems[0].TotalPrice); // section header subtotal

        // Measure: 10% of FBFX_LABOR(1000) = 100
        Assert.Equal(100m, unit.MeasureTotal);
        // Other: 500
        Assert.Equal(500m, unit.OtherTotal);
        // Regulatory fee F4: 18.5% of 1000 = 185
        Assert.Equal(185m, unit.RegulatoryFeeTotal);
        // PreTax F5: 4430 + 100 + 500 + 185 = 5215
        Assert.Equal(5215m, unit.PreTaxTotal);
        // VAT F6: 9% of 5215 = 469.35
        Assert.Equal(469.35m, unit.TaxTotal);
        // Total F7: 5215 + 469.35 = 5684.35
        Assert.Equal(5684.35m, unit.TotalCost);
        // Unit Area Cost: 5684.35 / 100 = 56.84
        Assert.Equal(56.84m, unit.UnitAreaCost);
    }

    [Fact]
    public void SwitchTaxMode_GeneralToSimplified_UpdatesVatRateAndTotal()
    {
        var project = SampleDataFactory.CreateSampleProject();
        var generalTotal = project.TotalCost;

        PricingEngine.SwitchTaxMode(project, TaxMode.Simplified);

        Assert.Equal(TaxMode.Simplified, project.TaxMode);
        Assert.Equal(3m, project.VatRate);
        Assert.True(project.TotalCost < generalTotal);
    }

    [Fact]
    public void ApplyResourceMarketPrice_PropagatesToAllMatchingQuotas()
    {
        var project = SampleDataFactory.CreateSampleProject();
        var civilUnit = project.SingleProjects[0].UnitProjects[0];
        var beforeTotal = civilUnit.TotalCost;

        var updatedCount = PricingEngine.ApplyResourceMarketPrice(civilUnit, "ZC-C30", 500m);
        PricingEngine.RecalculateProject(project);

        Assert.True(updatedCount >= 2);
        Assert.True(civilUnit.TotalCost > beforeTotal);
        var summary = civilUnit.ResourceSummaries.First(r => r.ResourceCode == "ZC-C30");
        Assert.Equal(500m, summary.MarketPrice);
    }

    [Fact]
    public void EvaluateFeeProgramDag_DetectsCycleWithoutCrashing()
    {
        var unit = new UnitProject
        {
            FeeProgramRows =
            [
                new FeeProgramRow { SortOrder = 1, Code = "A", Name = "循环A", Formula = "B + 10" },
                new FeeProgramRow { SortOrder = 2, Code = "B", Name = "循环B", Formula = "A + 10" }
            ]
        };

        PricingEngine.RecalculateUnitProject(unit, TaxMode.General, 9m);

        Assert.Contains("循环", unit.FeeProgramRows[0].Remark);
        Assert.Contains("循环", unit.FeeProgramRows[1].Remark);
    }

    [Fact]
    public void QuotaConverter_CoefficientAndMaterialReplace_UpdatesNoteAndUnitCost()
    {
        var catalog = SampleDataFactory.CreateBuiltInQuotaCatalog();
        var entry = catalog.First(c => c.Code == "DE-A4-002");
        var quota = QuotaConverter.CreateQuotaFromCatalog(entry, 2m);
        var originalCost = quota.ComprehensiveUnitCost;

        QuotaConverter.ApplyCoefficientConversion(quota, 1.15m, 1m, 1m, "人工降效");
        Assert.Contains("人工×1.15", quota.ConversionNote);
        Assert.True(quota.ComprehensiveUnitCost > originalCost);

        var replaced = QuotaConverter.ReplaceMaterial(quota, "ZC-C30", "ZC-C35", "商品混凝土", "C35 泵送", 460m);
        Assert.True(replaced);
        Assert.Contains("ZC-C35", quota.Resources.Select(r => r.ResourceCode));
        Assert.Contains("商品混凝土(C30 泵送)→商品混凝土(C35 泵送)", quota.ConversionNote);
    }

    [Fact]
    public void SwitchPricingStandard_Gb2024VsGb2013_UpdatesFeeProgramAndTotals()
    {
        var project = SampleDataFactory.CreateSampleProject();
        var unit = project.SingleProjects[0].UnitProjects[0];

        // Sample starts on 24清单 (no standalone F4 规费 row)
        Assert.Equal(PricingStandardVersion.Gb2024, project.StandardVersion);
        Assert.DoesNotContain(unit.FeeProgramRows, r => r.Code == "F4");
        var total24 = unit.TotalCost;

        // Switch to 13清单 -> includes standalone F4 规费 row -> higher total
        PricingEngine.SwitchPricingStandard(project, PricingStandardVersion.Gb2013, resetFeePrograms: true);
        Assert.Equal(PricingStandardVersion.Gb2013, project.StandardVersion);
        Assert.Contains(unit.FeeProgramRows, r => r.Code == "F4");
        Assert.True(unit.RegulatoryFeeTotal > 0m);
        Assert.True(unit.TotalCost > total24);
    }

    [Fact]
    public void OtherItemsTemplateFactory_CreateStandardOtherItems_CoversAllStandardKinds()
    {
        var items = OtherItemsTemplateFactory.CreateStandardOtherItems();

        Assert.Equal(5, items.Count);
        Assert.Contains(items, i => i.Kind == OtherItemKind.ProvisionalSum && i.Name == "暂列金额");
        Assert.Contains(items, i => i.Kind == OtherItemKind.ProvisionalEstimate && i.Name.Contains("材料及工程设备"));
        Assert.Contains(items, i => i.Kind == OtherItemKind.ProvisionalEstimate && i.Name.Contains("专业工程"));
        Assert.Contains(items, i => i.Kind == OtherItemKind.Daywork && i.Name == "计日工");
        Assert.Contains(items, i => i.Kind == OtherItemKind.GeneralContractingFee && i.Name == "总承包服务费");
        Assert.All(items, i => Assert.Equal(0m, i.UnitPrice));

        var unit = new UnitProject
        {
            FeeProgramRows = FeeTemplateFactory.CreateStandardFeeProgram(TaxMode.General, PricingStandardVersion.Gb2024, 9m),
            OtherItems = items
        };
        unit.OtherItems[0].UnitPrice = 50000m;
        PricingEngine.RecalculateUnitProject(unit, TaxMode.General, 9m);

        Assert.Equal(50000m, unit.OtherTotal);
    }
}

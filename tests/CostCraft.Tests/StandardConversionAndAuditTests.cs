using ClosedXML.Excel;
using CostCraft.Domain.Enums;
using CostCraft.Domain.Models;
using CostCraft.Engine.Calculation;
using CostCraft.Engine.Presets;
using CostCraft.Persistence.Audit;
using CostCraft.Persistence.Excel;
using CostCraft.Persistence.Sqlite;

namespace CostCraft.Tests;

public sealed class StandardConversionAndAuditTests
{
    private static SqliteQuotaCatalogRepository CreateIsolatedRepoWithStandard()
    {
        var tempUserDb = Path.Combine(Path.GetTempPath(), $"costcraft_user_{Guid.NewGuid():N}.db");
        var stdPath = SqliteQuotaCatalogRepository.ResolveStandardQuotaDatabasePath();
        return new SqliteQuotaCatalogRepository(tempUserDb, stdPath);
    }

    [Fact]
    public void HaulDistanceConversion_A1_19_69_To_20km_CombinesStepQuotaWithoutDrift()
    {
        var repo = CreateIsolatedRepoWithStandard();
        try
        {
            var baseEntry = repo.FindByCode("A1-19-69");
            Assert.NotNull(baseEntry);

            var stepEntry = repo.FindAdjacentStepQuota("A1-19-69", baseEntry!.Name);
            Assert.NotNull(stepEntry);
            Assert.Equal("A1-19-70", stepEntry!.Code);

            var quota = QuotaConverter.CreateQuotaFromCatalog(baseEntry, 0.84m);
            var plan = StandardConversionService.DetectAvailableConversions(quota, baseEntry, stepEntry);
            Assert.True(plan.SupportsHaulDistance);
            Assert.Equal(3m, plan.BaseDistance);
            Assert.Equal("km", plan.DistanceUnit);

            StandardConversionService.ApplyHaulDistanceConversion(quota, baseEntry, stepEntry, 20m);
            Assert.Equal("A1-19-69 + A1-19-70 * 17", quota.Code);
            Assert.Contains("实际运距(km):20", quota.Name);
            Assert.NotEmpty(quota.ConversionNote);
            var priceAt20Km = quota.ComprehensiveUnitCost;
            Assert.True(priceAt20Km > 0m);

            // Re-applying 10km then back to 20km must produce identical cost (zero cumulative drift)
            StandardConversionService.ApplyHaulDistanceConversion(quota, baseEntry, stepEntry, 10m);
            Assert.Equal("A1-19-69 + A1-19-70 * 7", quota.Code);
            Assert.True(quota.ComprehensiveUnitCost < priceAt20Km);

            StandardConversionService.ApplyHaulDistanceConversion(quota, baseEntry, stepEntry, 20m);
            Assert.Equal("A1-19-69 + A1-19-70 * 17", quota.Code);
            Assert.Equal(priceAt20Km, quota.ComprehensiveUnitCost);

            // Verify Guangdong >30km * 0.65 rule: (30-3) + (40-30)*0.65 = 27 + 6.5 = 33.5
            StandardConversionService.ApplyHaulDistanceConversion(quota, baseEntry, stepEntry, 40m, applyGdOver30KmRule: true);
            Assert.Equal("A1-19-69 + A1-19-70 * 33.5", quota.Code);
        }
        finally
        {
            if (File.Exists(repo.DatabasePath))
                File.Delete(repo.DatabasePath);
        }
    }

    [Fact]
    public void ConcreteGradeAndCategoryFactors_AndReset_WorksAccurately()
    {
        var baseEntry = new QuotaCatalogEntry
        {
            Code = "A1-5-10",
            Name = "矩形柱 现浇混凝土",
            Unit = "10m3",
            DefaultManagementRate = 14.07m,
            DefaultProfitRate = 20m,
            Resources =
            [
                new QuotaCatalogResource { ResourceCode = "00010010", Name = "人工费", Category = ResourceCategory.Labor, Unit = "元", Consumption = 1000m, BasePrice = 1m, MarketPrice = 1m },
                new QuotaCatalogResource { ResourceCode = "80020100", Name = "预拌混凝土", Spec = "C30", Category = ResourceCategory.Material, Unit = "m3", Consumption = 10.15m, BasePrice = 495m, MarketPrice = 495m },
                new QuotaCatalogResource { ResourceCode = "99010100", Name = "振捣器", Category = ResourceCategory.Machine, Unit = "台班", Consumption = 0.5m, BasePrice = 120m, MarketPrice = 120m }
            ]
        };

        var quota = QuotaConverter.CreateQuotaFromCatalog(baseEntry, 2m);
        var originalCost = quota.ComprehensiveUnitCost;

        var ok = StandardConversionService.ApplyConcreteOrMortarReplacement(quota, "C35");
        Assert.True(ok);
        Assert.Contains("C35", quota.Resources[1].Spec);
        Assert.True(quota.ComprehensiveUnitCost > originalCost);

        StandardConversionService.ApplyCategoryFactors(quota, 1.18m, 1m, 1.18m, 1m, 1m, "挖湿土");
        Assert.Equal(1180m, quota.Resources[0].Consumption);
        Assert.Equal(0.59m, quota.Resources[2].Consumption);
        Assert.Contains("挖湿土", quota.ConversionNote);

        StandardConversionService.ResetToCatalogOriginal(quota, baseEntry);
        Assert.Equal("A1-5-10", quota.Code);
        Assert.Equal(string.Empty, quota.ConversionNote);
        Assert.Equal(originalCost, quota.ComprehensiveUnitCost);
        Assert.Equal(1000m, quota.Resources[0].Consumption);
    }

    [Fact]
    public void SqliteQuotaCatalogRepository_SearchResources_And_SuggestQuotasForBoq()
    {
        var repo = CreateIsolatedRepoWithStandard();
        try
        {
            var resList = repo.SearchResources("自卸汽车", ResourceCategory.Machine, limit: 30);
            Assert.NotEmpty(resList);
            Assert.All(resList, r => Assert.Equal(ResourceCategory.Machine, r.Category));

            var suggestions = repo.SuggestQuotasForBoq("011602002001", "钢筋混凝土构件拆除", "m3", limit: 30);
            Assert.NotEmpty(suggestions);
            Assert.Contains(suggestions, s => s.Name.Contains("拆除", StringComparison.Ordinal) || s.Name.Contains("废料外运", StringComparison.Ordinal));
        }
        finally
        {
            if (File.Exists(repo.DatabasePath))
                File.Delete(repo.DatabasePath);
        }
    }

    [Fact]
    public void ProjectAuditService_LiveAudit_CompareSubmittedVsAudited_AndExcelExport()
    {
        var baseline = SampleDataFactory.CreateSampleProject();
        PricingEngine.RecalculateProject(baseline);

        var audited = ProjectAuditService.DeepCloneProject(baseline);
        var targetUnit = audited.SingleProjects[0].UnitProjects[0];
        var boqs = targetUnit.BoqItems.Where(b => !b.IsSectionHeader).ToList();
        Assert.True(boqs.Count >= 2);

        // Make BOQ[0] increased (审增), BOQ[1] decreased (审减), and add an issue BOQ for live audit
        boqs[0].Quantity += 100m;
        foreach (var q in boqs[0].QuotaItems)
            q.Quantity += 1m;
        boqs[1].Quantity = Math.Max(0.1m, boqs[1].Quantity * 0.5m);
        foreach (var q in boqs[1].QuotaItems)
            q.Quantity = Math.Max(0.01m, q.Quantity * 0.5m);
        targetUnit.BoqItems.Add(new BoqItem
        {
            SortOrder = targetUnit.BoqItems.Count + 1,
            Code = boqs[0].Code, // duplicate code
            Name = "零工程量无特征测试项",
            FeatureDescription = string.Empty,
            Unit = "m3",
            Quantity = 0m
        });
        PricingEngine.RecalculateProject(audited);

        var liveAudit = ProjectAuditService.AuditProject(audited);
        Assert.True(liveAudit.ErrorCount > 0);
        Assert.True(liveAudit.WarningCount > 0);
        Assert.Contains(liveAudit.Findings, f => f.Category == "清单编码重复" && f.BoqItemId.HasValue);
        Assert.Contains(liveAudit.Findings, f => f.Category == "零/负工程量" && f.BoqItemId.HasValue);

        var cmp = ProjectAuditService.CompareProjects(baseline, audited, "送审样本");
        Assert.Equal(baseline.TotalCost, cmp.SubmittedGrandTotal);
        Assert.Equal(audited.TotalCost, cmp.AuditedGrandTotal);
        Assert.True(cmp.TotalIncrease > 0m || cmp.TotalDecrease > 0m);
        Assert.Contains(cmp.BoqRows, r => r.Status == "审增");
        Assert.Contains(cmp.BoqRows, r => r.Status == "审减");
        Assert.Contains(cmp.BoqRows, r => r.Status == "新增");

        var indicators = ProjectAuditService.ComputeCostIndicators(audited);
        Assert.True(indicators.UnitAreaCost > 0m);
        Assert.NotEmpty(indicators.SectionIndicators);
        Assert.NotEmpty(indicators.CostStructureRows);

        var tempXlsx = Path.Combine(Path.GetTempPath(), $"costcraft_audit_{Guid.NewGuid():N}.xlsx");
        try
        {
            ExcelReportService.ExportAuditReport(audited, liveAudit, cmp, indicators, tempXlsx);
            Assert.True(File.Exists(tempXlsx));

            using var wb = new XLWorkbook(tempXlsx);
            Assert.True(wb.Worksheets.Contains("审核汇总表(送审审定对比)"));
            Assert.True(wb.Worksheets.Contains("分部分项审增减明细表"));
            Assert.True(wb.Worksheets.Contains("质控清标体检报告"));
            Assert.True(wb.Worksheets.Contains("造价指标分析表"));
        }
        finally
        {
            if (File.Exists(tempXlsx))
                File.Delete(tempXlsx);
        }
    }
}

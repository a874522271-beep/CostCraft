using System.Text;
using CostCraft.Domain.Enums;
using CostCraft.Engine.Calculation;
using CostCraft.Engine.Presets;
using CostCraft.Persistence.Xml;

namespace CostCraft.Tests;

public sealed class XmlExchangeTests
{
    [Fact]
    public void ExportAndImportXml_RoundTripsFullProjectAndTotals()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "CostCraftXml_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        var xmlPath = Path.Combine(tempDir, "project.xml");

        try
        {
            var original = SampleDataFactory.CreateSampleProject();
            original.CompilationType = ProjectCompilationType.Budget;
            original.RegionName = "广东省（粤建标/综合定额）";
            original.OwnerUnit = "甲建设单位";
            original.PreparingUnit = "乙造价咨询";
            XmlExchangeService.ExportProjectToXml(original, xmlPath);
            Assert.True(File.Exists(xmlPath));

            var imported = XmlExchangeService.ImportProjectFromXml(xmlPath);

            Assert.Equal(original.Name, imported.Name);
            Assert.Equal(original.StandardVersion, imported.StandardVersion);
            Assert.Equal(original.CompilationType, imported.CompilationType);
            Assert.Equal(original.RegionName, imported.RegionName);
            Assert.Equal(original.OwnerUnit, imported.OwnerUnit);
            Assert.Equal(original.PreparingUnit, imported.PreparingUnit);
            Assert.Equal(original.TaxMode, imported.TaxMode);
            Assert.Equal(original.SingleProjects.Count, imported.SingleProjects.Count);
            Assert.Equal(
                original.SingleProjects[0].UnitProjects.Count,
                imported.SingleProjects[0].UnitProjects.Count);
            Assert.Equal(
                original.SingleProjects[0].UnitProjects[0].BoqItems.Count,
                imported.SingleProjects[0].UnitProjects[0].BoqItems.Count);
            Assert.Equal(original.TotalCost, imported.TotalCost);
            Assert.Equal(original.UnitAreaCost, imported.UnitAreaCost);
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, true);
        }
    }

    [Fact]
    public void ImportExternalGb2312ElementStyleXml_ParsesCleanlyAndGeneratesFees()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var tempDir = Path.Combine(Path.GetTempPath(), "CostCraftExtXml_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        var xmlPath = Path.Combine(tempDir, "external_gb2312.xml");

        try
        {
            var xml = """
                      <?xml version="1.0" encoding="GB2312"?>
                      <招标项目 名称="外部GB2312测试工程" 标准版本="13清单" 计税模式="一般计税" 建筑面积="1200">
                        <单位工程 编码="DW-01" 名称="土建工程" 建筑面积="1200">
                          <分部分项工程>
                            <清单项>
                              <项目编码>010101001001</项目编码>
                              <项目名称>平整场地</项目名称>
                              <项目特征>1.土壤类别:三类土</项目特征>
                              <计量单位>m2</计量单位>
                              <工程量>500</工程量>
                              <定额子目 定额编号="DE-EXT-1" 定额名称="机械平整" 单位="m2" 工程量="500" 管理费率="15" 利润率="8">
                                <工料机明细 编码="RG-1" 名称="普工" 类别="人工" 单位="工日" 定额含量="0.1" 基期单价="100" 市场单价="120" />
                              </定额子目>
                            </清单项>
                          </分部分项工程>
                        </单位工程>
                      </招标项目>
                      """;

            File.WriteAllText(xmlPath, xml, Encoding.GetEncoding("GB2312"));
            var snapshot = XmlExchangeService.ImportXmlWithRawSnapshot(xmlPath);

            Assert.Equal("GB2312", snapshot.DetectedEncoding);
            Assert.Equal("招标项目", snapshot.RootTag);
            Assert.Equal(PricingStandardVersion.Gb2013, snapshot.Project.StandardVersion);
            Assert.True(snapshot.Project.TotalCost > 0m);
            Assert.Contains(snapshot.Project.SingleProjects[0].UnitProjects[0].FeeProgramRows, r => r.Code == "F4");
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, true);
        }
    }

    [Fact]
    public void AuditXmlFile_DetectsArithmeticMismatchDuplicateCodeAndMissingFeatures()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "CostCraftAudit_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        var xmlPath = Path.Combine(tempDir, "bad_bid.xml");

        try
        {
            var badXml = """
                         <?xml version="1.0" encoding="utf-8"?>
                         <投标项目 名称="问题投标文件" 标准版本="24清单" 计税模式="一般计税" 增值税率="11" 建筑面积="1000">
                           <单位工程 编码="DW-01" 名称="土建工程" 建筑面积="1000">
                             <分部分项工程>
                               <清单项 项目编码="010101001001" 项目名称="平整场地" 项目特征="" 计量单位="m2" 工程量="100" 综合单价="20" 合价="9999" />
                               <清单项 项目编码="010101001001" 项目名称="平整场地重复" 项目特征="三类土" 计量单位="m2" 工程量="0" 综合单价="10" 合价="0" />
                             </分部分项工程>
                           </单位工程>
                         </投标项目>
                         """;

            File.WriteAllText(xmlPath, badXml, Encoding.UTF8);
            var report = XmlAuditService.AuditXmlFile(xmlPath);

            Assert.True(report.ErrorCount >= 2);
            Assert.Contains(report.Findings, f => f.Category == "算术勾稽异常");
            Assert.Contains(report.Findings, f => f.Category == "清单编码重复");
            Assert.Contains(report.Findings, f => f.Category == "项目特征缺失");
            Assert.Contains(report.Findings, f => f.Category == "零工程量");
            Assert.Contains(report.Findings, f => f.Category == "未套定额子目");
            Assert.Contains(report.Findings, f => f.Category == "税率核查提示");
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, true);
        }
    }

    [Fact]
    public void CompareXmlFiles_DetectsQuantityAndUnitPriceDeviations()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "CostCraftDiff_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        var basePath = Path.Combine(tempDir, "control.xml");
        var bidPath = Path.Combine(tempDir, "bid.xml");

        try
        {
            var p1 = SampleDataFactory.CreateSampleProject();
            XmlExchangeService.ExportProjectToXml(p1, basePath);

            var p2 = SampleDataFactory.CreateSampleProject();
            var boq = p2.SingleProjects[0].UnitProjects[0].BoqItems.First(b => !b.IsSectionHeader);
            boq.Quantity += 100m;
            if (boq.QuotaItems.Count > 0 && boq.QuotaItems[0].Resources.Count > 0)
                boq.QuotaItems[0].Resources[0].MarketPrice *= 2m;
            XmlExchangeService.ExportProjectToXml(p2, bidPath);

            var diff = XmlAuditService.CompareXmlFiles(basePath, bidPath);

            Assert.True(diff.TotalCostDiff > 0m);
            Assert.True(diff.QuantityChangedCount >= 1);
            Assert.True(diff.PriceOutlierCount >= 1);
            Assert.NotEmpty(diff.KeyDiffs);
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, true);
        }
    }

    [Fact]
    public void ExportAndImportCos4_RoundTripsProjectWithGbkZipEntriesAndExactTotals()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "CostCraftCos4_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        var cos4Path = Path.Combine(tempDir, "roundtrip.COS4");

        try
        {
            var original = SampleDataFactory.CreateSampleProject();
            original.RegionName = "广东省（2018综合定额）-广州市";
            foreach (var u in original.SingleProjects.SelectMany(s => s.UnitProjects))
                u.FeeProgramRows = FeeTemplateFactory.CreateFeeProgram(original.TaxMode, original.StandardVersion, original.RegionName, original.VatRate);
            PricingEngine.RecalculateProject(original);

            XmlExchangeService.ExportProjectToXml(original, cos4Path);
            Assert.True(File.Exists(cos4Path));
            Assert.True(Cos4ExchangeService.IsCos4File(cos4Path));

            var reimported = XmlExchangeService.ImportProjectFromXml(cos4Path);

            Assert.Equal(original.Name, reimported.Name);
            Assert.Equal(original.SingleProjects.Count, reimported.SingleProjects.Count);
            Assert.Equal(
                original.SingleProjects[0].UnitProjects.Count,
                reimported.SingleProjects[0].UnitProjects.Count);

            var origUnit0 = original.SingleProjects[0].UnitProjects[0];
            var reimpUnit0 = reimported.SingleProjects[0].UnitProjects[0];
            Assert.Equal(origUnit0.BoqItems.Count(b => !b.IsSectionHeader), reimpUnit0.BoqItems.Count(b => !b.IsSectionHeader));
            Assert.Equal(origUnit0.MeasureItems.Count, reimpUnit0.MeasureItems.Count);
            Assert.InRange(Math.Abs(original.TotalCost - reimported.TotalCost), 0m, 1.00m);
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, true);
        }
    }
}

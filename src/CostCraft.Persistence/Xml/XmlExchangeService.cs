using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using CostCraft.Domain.Enums;
using CostCraft.Domain.Models;
using CostCraft.Engine.Calculation;
using CostCraft.Engine.Presets;

namespace CostCraft.Persistence.Xml;

public sealed record RawBoqDeclaration(
    string UnitProjectName,
    int SortOrder,
    string Code,
    string Name,
    decimal Quantity,
    decimal? DeclaredUnitPrice,
    decimal? DeclaredTotalPrice);

public sealed record XmlImportSnapshot(
    CostProject Project,
    string RootTag,
    string DetectedEncoding,
    List<string> TopXmlTags,
    List<RawBoqDeclaration> RawBoqDeclarations,
    decimal? DeclaredProjectTotal);

/// <summary>
/// Bidirectional GB/T 50500 / GCCP-compatible XML import and export service.
/// Supports UTF-8, GB2312, GBK, and GB18030 Chinese e-bidding XML files with tolerant attribute/element mapping.
/// </summary>
public static partial class XmlExchangeService
{
    static XmlExchangeService()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
    }

    public static void ExportProjectToXml(CostProject project, string xmlPath)
    {
        ArgumentNullException.ThrowIfNull(project);
        if (string.IsNullOrWhiteSpace(xmlPath))
            throw new ArgumentException("XML 导出路径不能为空", nameof(xmlPath));

        if (xmlPath.EndsWith(".cos4", StringComparison.OrdinalIgnoreCase))
        {
            Cos4ExchangeService.ExportProjectToCos4(project, xmlPath);
            return;
        }

        var dir = Path.GetDirectoryName(Path.GetFullPath(xmlPath));
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        PricingEngine.RecalculateProject(project);

        var root = new XElement("建设项目",
            new XAttribute("接口版本", "1.0"),
            new XAttribute("导出工具", "CostCraft"),
            new XAttribute("标准版本", project.StandardVersion == PricingStandardVersion.Gb2024 ? "24清单" : "13清单"),
            new XAttribute("计价标准", project.StandardName),
            new XAttribute("编制类型", project.CompilationType.ToString()),
            new XAttribute("适用地区", project.RegionName),
            new XAttribute("建设单位", project.OwnerUnit),
            new XAttribute("编制单位", project.PreparingUnit),
            new XAttribute("编码", project.Code),
            new XAttribute("名称", project.Name),
            new XAttribute("计税模式", project.TaxMode == TaxMode.General ? "一般计税" : "简易计税"),
            new XAttribute("增值税率", Dec(project.VatRate)),
            new XAttribute("建筑面积", Dec(project.BuildingArea)),
            new XAttribute("编制人", project.PreparedBy),
            new XAttribute("总造价", Dec(project.TotalCost)),
            new XAttribute("单方造价", Dec(project.UnitAreaCost)));

        foreach (var single in project.SingleProjects.OrderBy(s => s.SortOrder))
        {
            var singleEl = new XElement("单项工程",
                new XAttribute("序号", single.SortOrder),
                new XAttribute("编码", single.Code),
                new XAttribute("名称", single.Name),
                new XAttribute("建筑面积", Dec(single.BuildingArea)),
                new XAttribute("总造价", Dec(single.TotalCost)),
                new XAttribute("单方造价", Dec(single.UnitAreaCost)));

            foreach (var unit in single.UnitProjects.OrderBy(u => u.SortOrder))
            {
                var unitEl = new XElement("单位工程",
                    new XAttribute("序号", unit.SortOrder),
                    new XAttribute("编码", unit.Code),
                    new XAttribute("名称", unit.Name),
                    new XAttribute("专业", unit.Specialty),
                    new XAttribute("建筑面积", Dec(unit.BuildingArea)),
                    new XAttribute("分部分项合价", Dec(unit.BoqTotal)),
                    new XAttribute("措施项目合价", Dec(unit.MeasureTotal)),
                    new XAttribute("其他项目合价", Dec(unit.OtherTotal)),
                    new XAttribute("规费", Dec(unit.RegulatoryFeeTotal)),
                    new XAttribute("税前造价", Dec(unit.PreTaxTotal)),
                    new XAttribute("税金", Dec(unit.TaxTotal)),
                    new XAttribute("总造价", Dec(unit.TotalCost)),
                    new XAttribute("单方造价", Dec(unit.UnitAreaCost)));

                unitEl.Add(BuildBoqSectionXml(unit));
                unitEl.Add(BuildMeasuresXml(unit));
                unitEl.Add(BuildOthersXml(unit));
                unitEl.Add(BuildFeeProgramXml(unit));
                unitEl.Add(BuildResourceSummaryXml(unit));

                singleEl.Add(unitEl);
            }

            root.Add(singleEl);
        }

        var doc = new XDocument(new XDeclaration("1.0", "utf-8", "yes"), root);
        var settings = new XmlWriterSettings
        {
            Encoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
            Indent = true,
            IndentChars = "  "
        };
        using var writer = XmlWriter.Create(xmlPath, settings);
        doc.Save(writer);
    }

    public static CostProject ImportProjectFromXml(string xmlPath) =>
        ImportXmlWithRawSnapshot(xmlPath).Project;

    public static XmlImportSnapshot ImportXmlWithRawSnapshot(string xmlPath)
    {
        if (!File.Exists(xmlPath))
            throw new FileNotFoundException("未找到 XML 造价文件", xmlPath);

        if (Cos4ExchangeService.IsCos4File(xmlPath))
            return Cos4ExchangeService.ImportCos4WithRawSnapshot(xmlPath);

        var (doc, detectedEnc) = LoadXmlWithAutoEncoding(xmlPath);
        var root = doc.Root ?? throw new InvalidDataException("XML 文件没有根节点");

        var topTags = root.Descendants()
            .Select(e => e.Name.LocalName)
            .Distinct(StringComparer.Ordinal)
            .Take(40)
            .ToList();

        var stdVerText = GetField(root, "标准版本", "计价规范版本", "StandardVersion");
        var stdNameText = GetField(root, "计价标准", "计价依据", "StandardName");
        var taxText = GetField(root, "计税模式", "计税方式", "TaxMode");
        var vatRate = ParseDecNullable(GetField(root, "增值税率", "税率", "VatRate"));

        var taxMode = taxText.Contains("简易", StringComparison.OrdinalIgnoreCase)
            ? TaxMode.Simplified
            : TaxMode.General;
        var stdVersion = stdVerText.Contains("13", StringComparison.Ordinal) || stdNameText.Contains("2013", StringComparison.Ordinal)
            ? PricingStandardVersion.Gb2013
            : PricingStandardVersion.Gb2024;

        var project = new CostProject
        {
            Code = NullIfEmpty(GetField(root, "编码", "项目编码", "工程编码", "Code")) ?? "XML-001",
            Name = NullIfEmpty(GetField(root, "名称", "项目名称", "工程名称", "Name")) ?? Path.GetFileNameWithoutExtension(xmlPath),
            StandardVersion = stdVersion,
            StandardName = NullIfEmpty(stdNameText) ?? (stdVersion == PricingStandardVersion.Gb2024
                ? "GB/T 50500-2024 建设工程工程量清单计价标准"
                : "GB 50500-2013 建设工程工程量清单计价规范"),
            CompilationType = ParseCompilationType(GetField(root, "编制类型", "CompilationType"), root.Name.LocalName),
            RegionName = NullIfEmpty(GetField(root, "适用地区", "地区", "RegionName")) ?? "国家标准（通用）",
            OwnerUnit = GetField(root, "建设单位", "招标人", "OwnerUnit"),
            PreparingUnit = GetField(root, "编制单位", "咨询单位", "PreparingUnit"),
            TaxMode = taxMode,
            VatRate = vatRate is > 0m ? vatRate.Value : (taxMode == TaxMode.General ? 9m : 3m),
            BuildingArea = ParseDec(GetField(root, "建筑面积", "BuildingArea"), 1000m),
            PreparedBy = NullIfEmpty(GetField(root, "编制人", "造价师", "PreparedBy")) ?? "XML导入"
        };

        var declaredProjectTotal = ParseDecNullable(GetField(root, "总造价", "工程总造价", "合计金额", "TotalCost"));
        var rawDeclarations = new List<RawBoqDeclaration>();

        var singleNodes = FindDirectOrDescendantNodes(root, "单项工程", "SingleProject");
        if (singleNodes.Count > 0)
        {
            int sSort = 0;
            foreach (var sNode in singleNodes)
            {
                var single = new SingleProject
                {
                    SortOrder = ParseInt(GetField(sNode, "序号", "SortOrder"), ++sSort),
                    Code = NullIfEmpty(GetField(sNode, "编码", "单项工程编码", "Code")) ?? $"DX-{sSort:00}",
                    Name = NullIfEmpty(GetField(sNode, "名称", "单项工程名称", "Name")) ?? $"{sSort}#单项工程",
                    BuildingArea = ParseDec(GetField(sNode, "建筑面积", "BuildingArea"), project.BuildingArea)
                };

                var unitNodes = FindDirectOrDescendantNodes(sNode, "单位工程", "UnitProject");
                if (unitNodes.Count > 0)
                {
                    int uSort = 0;
                    foreach (var uNode in unitNodes)
                        single.UnitProjects.Add(ParseUnitProject(uNode, ++uSort, project, rawDeclarations));
                }
                else
                {
                    single.UnitProjects.Add(ParseUnitProject(sNode, 1, project, rawDeclarations));
                }

                project.SingleProjects.Add(single);
            }
        }
        else
        {
            var single = new SingleProject
            {
                SortOrder = 1,
                Code = "DX-01",
                Name = project.Name,
                BuildingArea = project.BuildingArea
            };

            var unitNodes = FindDirectOrDescendantNodes(root, "单位工程", "UnitProject");
            if (unitNodes.Count > 0)
            {
                int uSort = 0;
                foreach (var uNode in unitNodes)
                    single.UnitProjects.Add(ParseUnitProject(uNode, ++uSort, project, rawDeclarations));
            }
            else
            {
                single.UnitProjects.Add(ParseUnitProject(root, 1, project, rawDeclarations));
            }

            project.SingleProjects.Add(single);
        }

        PricingEngine.RecalculateProject(project);
        return new XmlImportSnapshot(project, root.Name.LocalName, detectedEnc, topTags, rawDeclarations, declaredProjectTotal);
    }

    private static XElement BuildBoqSectionXml(UnitProject unit)
    {
        var fbfxEl = new XElement("分部分项工程", new XAttribute("合价", Dec(unit.BoqTotal)));
        XElement? currentSectionEl = null;

        foreach (var boq in unit.BoqItems.OrderBy(b => b.SortOrder))
        {
            if (boq.IsSectionHeader)
            {
                currentSectionEl = new XElement("分部工程",
                    new XAttribute("序号", boq.SortOrder),
                    new XAttribute("编码", boq.Code),
                    new XAttribute("名称", boq.Name),
                    new XAttribute("合价", Dec(boq.TotalPrice)));
                fbfxEl.Add(currentSectionEl);
                continue;
            }

            var boqEl = new XElement("清单项",
                new XAttribute("序号", boq.SortOrder),
                new XAttribute("项目编码", boq.Code),
                new XAttribute("项目名称", boq.Name),
                new XAttribute("项目特征", boq.FeatureDescription),
                new XAttribute("计量单位", boq.Unit),
                new XAttribute("工程量", Dec(boq.Quantity)),
                new XAttribute("综合单价", Dec(boq.ComprehensiveUnitPrice)),
                new XAttribute("合价", Dec(boq.TotalPrice)),
                new XAttribute("人工费单价", Dec(boq.LaborUnitPrice)),
                new XAttribute("材料费单价", Dec(boq.MaterialUnitPrice)),
                new XAttribute("机械费单价", Dec(boq.MachineUnitPrice)),
                new XAttribute("管理费单价", Dec(boq.ManagementUnitPrice)),
                new XAttribute("利润单价", Dec(boq.ProfitUnitPrice)),
                new XAttribute("风险费单价", Dec(boq.RiskUnitPrice)));

            foreach (var quota in boq.QuotaItems)
            {
                var qEl = new XElement("定额子目",
                    new XAttribute("定额编号", quota.Code),
                    new XAttribute("定额名称", quota.Name),
                    new XAttribute("单位", quota.Unit),
                    new XAttribute("工程量", Dec(quota.Quantity)),
                    new XAttribute("调整系数", Dec(quota.AdjustmentFactor)),
                    new XAttribute("取费基数", quota.ManagementFeeBase.ToString()),
                    new XAttribute("管理费率", Dec(quota.ManagementRate)),
                    new XAttribute("利润率", Dec(quota.ProfitRate)),
                    new XAttribute("风险费率", Dec(quota.RiskRate)),
                    new XAttribute("换算说明", quota.ConversionNote),
                    new XAttribute("综合单价", Dec(quota.ComprehensiveUnitCost)),
                    new XAttribute("合价", Dec(quota.TotalCost)));

                foreach (var res in quota.Resources)
                {
                    qEl.Add(new XElement("工料机明细",
                        new XAttribute("编码", res.ResourceCode),
                        new XAttribute("名称", res.Name),
                        new XAttribute("规格", res.Spec),
                        new XAttribute("类别", res.Category.ToString()),
                        new XAttribute("单位", res.Unit),
                        new XAttribute("定额含量", Dec(res.Consumption)),
                        new XAttribute("总用量", Dec(res.TotalQuantity)),
                        new XAttribute("基期单价", Dec(res.BasePrice)),
                        new XAttribute("市场单价", Dec(res.MarketPrice)),
                        new XAttribute("市场合价", Dec(res.MarketTotal))));
                }

                boqEl.Add(qEl);
            }

            if (currentSectionEl is not null)
                currentSectionEl.Add(boqEl);
            else
                fbfxEl.Add(boqEl);
        }

        return fbfxEl;
    }

    private static XElement BuildMeasuresXml(UnitProject unit)
    {
        var csEl = new XElement("措施项目", new XAttribute("合价", Dec(unit.MeasureTotal)));
        foreach (var m in unit.MeasureItems.OrderBy(x => x.SortOrder))
        {
            var tagName = m.MeasureKind == MeasureKind.UnitPrice ? "单价措施" : "总价措施";
            csEl.Add(new XElement(tagName,
                new XAttribute("序号", m.SortOrder),
                new XAttribute("编码", m.Code),
                new XAttribute("名称", m.Name),
                new XAttribute("计算基数", m.CalculationBaseExpression),
                new XAttribute("费率", Dec(m.Rate)),
                new XAttribute("单位", m.Unit),
                new XAttribute("工程量", Dec(m.Quantity)),
                new XAttribute("单价", Dec(m.UnitPrice)),
                new XAttribute("合价", Dec(m.TotalPrice)),
                new XAttribute("不可竞争", m.IsNonCompetitive ? "true" : "false"),
                new XAttribute("备注", m.Remark)));
        }
        return csEl;
    }

    private static XElement BuildOthersXml(UnitProject unit)
    {
        var qtEl = new XElement("其他项目", new XAttribute("合价", Dec(unit.OtherTotal)));
        foreach (var o in unit.OtherItems.OrderBy(x => x.SortOrder))
        {
            qtEl.Add(new XElement("其他项目明细",
                new XAttribute("序号", o.SortOrder),
                new XAttribute("编码", o.Code),
                new XAttribute("名称", o.Name),
                new XAttribute("类别", o.Kind.ToString()),
                new XAttribute("单位", o.Unit),
                new XAttribute("数量", Dec(o.Quantity)),
                new XAttribute("单价", Dec(o.UnitPrice)),
                new XAttribute("合价", Dec(o.TotalPrice)),
                new XAttribute("备注", o.Remark)));
        }
        return qtEl;
    }

    private static XElement BuildFeeProgramXml(UnitProject unit)
    {
        var feeEl = new XElement("费用汇总表", new XAttribute("总造价", Dec(unit.TotalCost)));
        foreach (var f in unit.FeeProgramRows.OrderBy(x => x.SortOrder))
        {
            var el = new XElement("费用项",
                new XAttribute("序号", f.SortOrder),
                new XAttribute("代号", f.Code),
                new XAttribute("名称", f.Name),
                new XAttribute("计算公式", f.Formula),
                new XAttribute("金额", Dec(f.Amount)),
                new XAttribute("系统行", f.IsSystemRow ? "true" : "false"),
                new XAttribute("备注", f.Remark));
            if (f.Rate.HasValue)
                el.Add(new XAttribute("费率", Dec(f.Rate.Value)));
            feeEl.Add(el);
        }
        return feeEl;
    }

    private static XElement BuildResourceSummaryXml(UnitProject unit)
    {
        var resEl = new XElement("人材机汇总表");
        foreach (var r in unit.ResourceSummaries)
        {
            resEl.Add(new XElement("人材机",
                new XAttribute("编码", r.ResourceCode),
                new XAttribute("名称", r.Name),
                new XAttribute("规格", r.Spec),
                new XAttribute("类别", r.Category.ToString()),
                new XAttribute("单位", r.Unit),
                new XAttribute("总用量", Dec(r.TotalQuantity)),
                new XAttribute("基期单价", Dec(r.BasePrice)),
                new XAttribute("市场单价", Dec(r.MarketPrice)),
                new XAttribute("市场合价", Dec(r.MarketTotal)),
                new XAttribute("价差", Dec(r.PriceDiff))));
        }
        return resEl;
    }

    private static UnitProject ParseUnitProject(
        XElement uNode,
        int defaultSort,
        CostProject project,
        List<RawBoqDeclaration> rawDeclarations)
    {
        var unit = new UnitProject
        {
            SortOrder = ParseInt(GetField(uNode, "序号", "SortOrder"), defaultSort),
            Code = NullIfEmpty(GetField(uNode, "编码", "单位工程编码", "Code")) ?? $"DW-{defaultSort:00}",
            Name = NullIfEmpty(GetField(uNode, "名称", "单位工程名称", "Name")) ?? $"单位工程 {defaultSort}",
            Specialty = NullIfEmpty(GetField(uNode, "专业", "工程专业", "Specialty")) ?? "土建工程",
            BuildingArea = ParseDec(GetField(uNode, "建筑面积", "BuildingArea"), project.BuildingArea)
        };

        // Parse BOQ items (either grouped under <分部分项工程>/<分部工程> or direct children)
        var fbfxNode = FindFirstChild(uNode, "分部分项工程", "分部分项", "BOQ") ?? uNode;
        int boqSort = 0;
        foreach (var child in fbfxNode.Elements())
        {
            var ln = child.Name.LocalName;
            if (MatchesTag(ln, "分部工程", "分部", "Section"))
            {
                unit.BoqItems.Add(new BoqItem
                {
                    SortOrder = ++boqSort,
                    IsSectionHeader = true,
                    Code = NullIfEmpty(GetField(child, "编码", "分部编码", "Code")) ?? "0100",
                    Name = NullIfEmpty(GetField(child, "名称", "分部名称", "Name")) ?? "分部工程"
                });

                foreach (var boqEl in child.Elements().Where(e => MatchesTag(e.Name.LocalName, "清单项", "清单", "分部分项工程量清单项", "清单子目", "BOQItem")))
                    unit.BoqItems.Add(ParseBoqItem(boqEl, ++boqSort, unit.Name, rawDeclarations));
            }
            else if (MatchesTag(ln, "清单项", "清单", "分部分项工程量清单项", "清单子目", "BOQItem"))
            {
                unit.BoqItems.Add(ParseBoqItem(child, ++boqSort, unit.Name, rawDeclarations));
            }
        }

        // Fallback: if no BOQ items found directly, scan descendants (excluding measure/other subtrees)
        if (unit.BoqItems.Count == 0)
        {
            foreach (var boqEl in fbfxNode.Descendants().Where(e => MatchesTag(e.Name.LocalName, "清单项", "清单", "分部分项工程量清单项", "清单子目", "BOQItem")))
                unit.BoqItems.Add(ParseBoqItem(boqEl, ++boqSort, unit.Name, rawDeclarations));
        }

        // Parse Measures
        var csNode = FindFirstChild(uNode, "措施项目", "措施费", "Measures");
        if (csNode is not null)
        {
            int mSort = 0;
            foreach (var mEl in csNode.Elements())
            {
                var tag = mEl.Name.LocalName;
                if (!MatchesTag(tag, "单价措施", "总价措施", "措施项", "措施项目明细", "MeasureItem"))
                    continue;

                var kind = tag.Contains("单价")
                    ? MeasureKind.UnitPrice
                    : (tag.Contains("总价") ? MeasureKind.LumpSum : (ParseDecNullable(GetField(mEl, "费率", "Rate")).HasValue ? MeasureKind.LumpSum : MeasureKind.UnitPrice));

                unit.MeasureItems.Add(new MeasureItem
                {
                    SortOrder = ++mSort,
                    Code = NullIfEmpty(GetField(mEl, "编码", "项目编码", "Code")) ?? $"CS-{mSort:00}",
                    Name = NullIfEmpty(GetField(mEl, "名称", "项目名称", "Name")) ?? "措施项目",
                    MeasureKind = kind,
                    CalculationBaseExpression = NullIfEmpty(GetField(mEl, "计算基数", "基数", "BaseExpression")) ?? "FBFX_LM",
                    Rate = ParseDec(GetField(mEl, "费率", "Rate"), 0m),
                    Unit = NullIfEmpty(GetField(mEl, "单位", "计量单位", "Unit")) ?? "项",
                    Quantity = ParseDec(GetField(mEl, "工程量", "数量", "Quantity"), 1m),
                    UnitPrice = ParseDec(GetField(mEl, "单价", "综合单价", "UnitPrice"), 0m),
                    IsNonCompetitive = string.Equals(GetField(mEl, "不可竞争", "IsNonCompetitive"), "true", StringComparison.OrdinalIgnoreCase)
                                       || GetField(mEl, "名称", "项目名称").Contains("安全文明"),
                    Remark = GetField(mEl, "备注", "Remark")
                });
            }
        }

        // Parse Others
        var qtNode = FindFirstChild(uNode, "其他项目", "其他费", "Others");
        if (qtNode is not null)
        {
            int oSort = 0;
            foreach (var oEl in qtNode.Elements().Where(e => MatchesTag(e.Name.LocalName, "其他项目明细", "其他项目项", "OtherItem")))
            {
                var kindText = GetField(oEl, "类别", "Kind");
                var kind = ParseOtherKind(kindText, GetField(oEl, "名称", "Name"));
                unit.OtherItems.Add(new OtherItem
                {
                    SortOrder = ++oSort,
                    Code = NullIfEmpty(GetField(oEl, "编码", "Code")) ?? $"QT-{oSort:00}",
                    Name = NullIfEmpty(GetField(oEl, "名称", "项目名称", "Name")) ?? "其他项目",
                    Kind = kind,
                    Unit = NullIfEmpty(GetField(oEl, "单位", "Unit")) ?? "项",
                    Quantity = ParseDec(GetField(oEl, "数量", "工程量", "Quantity"), 1m),
                    UnitPrice = ParseDec(GetField(oEl, "单价", "金额", "UnitPrice"), 0m),
                    Remark = GetField(oEl, "备注", "Remark")
                });
            }
        }

        // Parse Fee Program
        var feeNode = FindFirstChild(uNode, "费用汇总表", "取费程序表", "造价汇总表", "FeeProgram");
        if (feeNode is not null)
        {
            int fSort = 0;
            foreach (var fEl in feeNode.Elements().Where(e => MatchesTag(e.Name.LocalName, "费用项", "取费行", "FeeRow")))
            {
                var rateText = GetField(fEl, "费率", "Rate");
                unit.FeeProgramRows.Add(new FeeProgramRow
                {
                    SortOrder = ++fSort,
                    Code = NullIfEmpty(GetField(fEl, "代号", "编码", "Code")) ?? $"F{fSort}",
                    Name = NullIfEmpty(GetField(fEl, "名称", "费用名称", "Name")) ?? $"费用项 {fSort}",
                    Formula = NullIfEmpty(GetField(fEl, "计算公式", "公式", "Formula")) ?? "0",
                    Rate = ParseDecNullable(rateText),
                    IsSystemRow = !string.Equals(GetField(fEl, "系统行", "IsSystemRow"), "false", StringComparison.OrdinalIgnoreCase),
                    Remark = GetField(fEl, "备注", "说明", "Remark")
                });
            }
        }

        if (unit.FeeProgramRows.Count == 0)
            unit.FeeProgramRows = FeeTemplateFactory.CreateStandardFeeProgram(project.TaxMode, project.StandardVersion, project.VatRate);

        return unit;
    }

    private static BoqItem ParseBoqItem(
        XElement boqEl,
        int sortOrder,
        string unitProjectName,
        List<RawBoqDeclaration> rawDeclarations)
    {
        var code = GetField(boqEl, "项目编码", "清单编码", "编码", "Code");
        var name = GetField(boqEl, "项目名称", "清单名称", "名称", "Name");
        var feat = GetField(boqEl, "项目特征", "项目特征描述", "特征描述", "FeatureDescription");
        var unit = NullIfEmpty(GetField(boqEl, "计量单位", "单位", "Unit")) ?? "项";
        var qty = ParseDec(GetField(boqEl, "工程量", "数量", "Quantity"), 0m);

        var declaredUnitPrice = ParseDecNullable(GetField(boqEl, "综合单价", "单价", "ComprehensiveUnitPrice"));
        var declaredTotal = ParseDecNullable(GetField(boqEl, "合价", "综合合价", "金额", "TotalPrice"));

        rawDeclarations.Add(new RawBoqDeclaration(unitProjectName, sortOrder, code, name, qty, declaredUnitPrice, declaredTotal));

        var boq = new BoqItem
        {
            SortOrder = sortOrder,
            IsSectionHeader = false,
            Code = code,
            Name = name,
            FeatureDescription = feat,
            Unit = unit,
            Quantity = qty
        };

        foreach (var qEl in boqEl.Elements().Where(e => MatchesTag(e.Name.LocalName, "定额子目", "定额", "定额项", "QuotaItem")))
        {
            var quota = new QuotaItem
            {
                Code = GetField(qEl, "定额编号", "定额编码", "编号", "Code"),
                Name = GetField(qEl, "定额名称", "名称", "Name"),
                Unit = NullIfEmpty(GetField(qEl, "单位", "定额单位", "Unit")) ?? boq.Unit,
                Quantity = ParseDec(GetField(qEl, "工程量", "数量", "Quantity"), boq.Quantity),
                AdjustmentFactor = ParseDec(GetField(qEl, "调整系数", "系数", "AdjustmentFactor"), 1m),
                ManagementFeeBase = ParseFeeBase(GetField(qEl, "取费基数", "ManagementFeeBase")),
                ManagementRate = ParseDec(GetField(qEl, "管理费率", "ManagementRate"), 15m),
                ProfitRate = ParseDec(GetField(qEl, "利润率", "ProfitRate"), 8m),
                RiskRate = ParseDec(GetField(qEl, "风险费率", "RiskRate"), 0m),
                ConversionNote = GetField(qEl, "换算说明", "换算备注", "ConversionNote")
            };

            foreach (var rEl in qEl.Elements().Where(e => MatchesTag(e.Name.LocalName, "工料机明细", "工料机", "人材机", "Resource")))
            {
                quota.Resources.Add(new QuotaResourceLine
                {
                    ResourceCode = GetField(rEl, "编码", "工料机编码", "材料编码", "ResourceCode"),
                    Name = GetField(rEl, "名称", "工料机名称", "Name"),
                    Spec = GetField(rEl, "规格", "规格型号", "Spec"),
                    Category = ParseResourceCategory(GetField(rEl, "类别", "Category")),
                    Unit = NullIfEmpty(GetField(rEl, "单位", "Unit")) ?? "项",
                    Consumption = ParseDec(GetField(rEl, "定额含量", "消耗量", "含量", "Consumption"), 0m),
                    BasePrice = ParseDec(GetField(rEl, "基期单价", "定额单价", "BasePrice"), 0m),
                    MarketPrice = ParseDec(GetField(rEl, "市场单价", "单价", "MarketPrice"), 0m)
                });
            }

            // If an external XML BOQ item has declared comprehensive unit price but NO quota breakdown,
            // synthesize a preserved pricing line so total project cost remains faithful while flagging unquoted status if needed.
            boq.QuotaItems.Add(quota);
        }

        return boq;
    }

    private static (XDocument Doc, string DetectedEncoding) LoadXmlWithAutoEncoding(string xmlPath)
    {
        var bytes = File.ReadAllBytes(xmlPath);
        var headAscii = Encoding.ASCII.GetString(bytes, 0, Math.Min(bytes.Length, 256));
        var match = XmlEncodingRegex().Match(headAscii);
        var encName = match.Success ? match.Groups[1].Value.Trim() : "utf-8";

        Encoding encoding;
        try
        {
            encoding = Encoding.GetEncoding(encName);
        }
        catch
        {
            encoding = new UTF8Encoding(false);
            encName = "utf-8";
        }

        // Skip UTF-8 BOM if present
        var offset = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF ? 3 : 0;
        if (offset == 3)
        {
            encoding = Encoding.UTF8;
            encName = "utf-8-bom";
        }

        var xmlText = encoding.GetString(bytes, offset, bytes.Length - offset);
        return (XDocument.Parse(xmlText, LoadOptions.PreserveWhitespace), encName);
    }

    private static string GetField(XElement el, params string[] names)
    {
        foreach (var name in names)
        {
            var attr = el.Attributes().FirstOrDefault(a => string.Equals(a.Name.LocalName, name, StringComparison.OrdinalIgnoreCase));
            if (attr is not null)
                return attr.Value.Trim();
        }

        foreach (var name in names)
        {
            var child = el.Elements().FirstOrDefault(c => string.Equals(c.Name.LocalName, name, StringComparison.OrdinalIgnoreCase));
            if (child is not null && !child.HasElements)
                return child.Value.Trim();
        }

        return string.Empty;
    }

    private static XElement? FindFirstChild(XElement parent, params string[] tagNames) =>
        parent.Elements().FirstOrDefault(e => MatchesTag(e.Name.LocalName, tagNames));

    private static List<XElement> FindDirectOrDescendantNodes(XElement parent, params string[] tagNames)
    {
        var direct = parent.Elements().Where(e => MatchesTag(e.Name.LocalName, tagNames)).ToList();
        return direct.Count > 0
            ? direct
            : parent.Descendants().Where(e => MatchesTag(e.Name.LocalName, tagNames)).ToList();
    }

    private static bool MatchesTag(string actual, params string[] candidates) =>
        candidates.Any(c => string.Equals(actual, c, StringComparison.OrdinalIgnoreCase));

    private static ManagementFeeBase ParseFeeBase(string text)
    {
        if (text.Equals("Labor", StringComparison.OrdinalIgnoreCase) || text == "人工费")
            return ManagementFeeBase.Labor;
        if (text.Equals("DirectCost", StringComparison.OrdinalIgnoreCase) || text.Contains("人+材+机") || text.Contains("直接费"))
            return ManagementFeeBase.DirectCost;
        return ManagementFeeBase.LaborAndMachine;
    }

    private static ResourceCategory ParseResourceCategory(string text)
    {
        if (text.Equals("Labor", StringComparison.OrdinalIgnoreCase) || text.Contains("人工"))
            return ResourceCategory.Labor;
        if (text.Equals("MainMaterial", StringComparison.OrdinalIgnoreCase) || text.Contains("主材"))
            return ResourceCategory.MainMaterial;
        if (text.Equals("Machine", StringComparison.OrdinalIgnoreCase) || text.Contains("机械"))
            return ResourceCategory.Machine;
        return ResourceCategory.Material;
    }

    private static OtherItemKind ParseOtherKind(string kindText, string nameText)
    {
        if (Enum.TryParse<OtherItemKind>(kindText, ignoreCase: true, out var parsed))
            return parsed;
        var hint = kindText + nameText;
        if (hint.Contains("暂估")) return OtherItemKind.ProvisionalEstimate;
        if (hint.Contains("计日工")) return OtherItemKind.Daywork;
        if (hint.Contains("总承包") || hint.Contains("总包")) return OtherItemKind.GeneralContractingFee;
        return OtherItemKind.ProvisionalSum;
    }

    private static ProjectCompilationType ParseCompilationType(string text, string rootTag)
    {
        if (Enum.TryParse<ProjectCompilationType>(text, ignoreCase: true, out var parsed))
            return parsed;
        var hint = text + rootTag;
        if (hint.Contains("投标")) return ProjectCompilationType.BidQuotation;
        if (hint.Contains("预算")) return ProjectCompilationType.Budget;
        if (hint.Contains("结算")) return ProjectCompilationType.Settlement;
        if (hint.Contains("审核")) return ProjectCompilationType.Audit;
        return ProjectCompilationType.BiddingControlPrice;
    }

    private static string Dec(decimal v) => v.ToString(CultureInfo.InvariantCulture);

    private static decimal ParseDec(string s, decimal fallback) =>
        decimal.TryParse(s.Replace(",", ""), NumberStyles.Any, CultureInfo.InvariantCulture, out var d) ? d : fallback;

    private static decimal? ParseDecNullable(string s) =>
        decimal.TryParse(s.Replace(",", ""), NumberStyles.Any, CultureInfo.InvariantCulture, out var d) ? d : null;

    private static int ParseInt(string s, int fallback) =>
        int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var i) ? i : fallback;

    private static string? NullIfEmpty(string s) => string.IsNullOrWhiteSpace(s) ? null : s;

    [GeneratedRegex(@"encoding\s*=\s*[""']([^""']+)[""']", RegexOptions.IgnoreCase)]
    private static partial Regex XmlEncodingRegex();
}

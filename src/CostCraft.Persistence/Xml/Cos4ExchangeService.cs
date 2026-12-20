using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using CostCraft.Domain.Enums;
using CostCraft.Domain.Math;
using CostCraft.Domain.Models;
using CostCraft.Engine.Calculation;
using CostCraft.Engine.Presets;

namespace CostCraft.Persistence.Xml;

/// <summary>
/// Bidirectional Guangdong COS4 (DBJ/T 15-145-2025《建设工程政府投资项目造价数据标准》v4.00, ZIP + UTF-8 XML)
/// import and export service compatible with GCCP 7.0 / E-bidding platforms.
/// </summary>
public static class Cos4ExchangeService
{
    private static readonly Encoding GbkEncoding;

    static Cos4ExchangeService()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        GbkEncoding = Encoding.GetEncoding("GBK");
    }

    public static bool IsCos4File(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
            return false;

        if (filePath.EndsWith(".cos4", StringComparison.OrdinalIgnoreCase))
            return true;

        using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        if (fs.Length < 4) return false;
        Span<byte> magic = stackalloc byte[4];
        var read = fs.Read(magic);
        return read >= 2 && magic[0] == 0x50 && magic[1] == 0x4B;
    }

    public static CostProject ImportProjectFromCos4(string cos4Path) =>
        ImportCos4WithRawSnapshot(cos4Path).Project;

    public static XmlImportSnapshot ImportCos4WithRawSnapshot(string cos4Path)
    {
        if (!File.Exists(cos4Path))
            throw new FileNotFoundException("未找到 COS4 造价文件", cos4Path);

        using var fs = new FileStream(cos4Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var zip = new ZipArchive(fs, ZipArchiveMode.Read, leaveOpen: false, entryNameEncoding: GbkEncoding);

        var projectEntry = FindZipEntry(zip, "Project.xml")
                           ?? throw new InvalidDataException("COS4 压缩包内缺少 Project.xml");

        var projectDoc = LoadXmlEntry(projectEntry);
        var projRoot = projectDoc.Root ?? throw new InvalidDataException("Project.xml 缺少根节点");

        var topTags = projRoot.Descendants()
            .Select(e => e.Name.LocalName)
            .Distinct(StringComparer.Ordinal)
            .Take(40)
            .ToList();

        var areaRaw = Attr(projRoot, "ProjectArea");
        var stdNumber = Attr(projRoot, "StandardNumber");
        var stdName = Attr(projRoot, "StandardName");
        var unitElementsInProj = projRoot.Descendants("UnitWorks").ToList();
        var hasGuangdongNorm = unitElementsInProj.Any(u =>
            Attr(u, "NormDataBase").Contains("广东", StringComparison.OrdinalIgnoreCase) ||
            Attr(u, "BillDataBase").Contains("广东", StringComparison.OrdinalIgnoreCase));

        var isGuangdong = hasGuangdongNorm ||
                          ContainsGuangdongArea(areaRaw) ||
                          (string.IsNullOrWhiteSpace(areaRaw) && stdNumber.Contains("DBJ/T 15", StringComparison.OrdinalIgnoreCase));

        var regionName = isGuangdong
            ? (string.IsNullOrWhiteSpace(areaRaw) ? "广东省（2018综合定额）" : $"广东省（2018综合定额）-{areaRaw}")
            : (string.IsNullOrWhiteSpace(areaRaw) ? "国家标准（通用）" : areaRaw);

        var has2013Std = unitElementsInProj.Any(u =>
            Attr(u, "BillDataBase").Contains("2013", StringComparison.Ordinal));
        var stdVersion = has2013Std ? PricingStandardVersion.Gb2013 : PricingStandardVersion.Gb2024;

        var taxModelAttr = Attr(projRoot, "TaxModel");
        var taxMode = taxModelAttr == "2" ? TaxMode.Simplified : TaxMode.General;
        var defaultVat = ParseDecNullable(projRoot.Descendants("Tax").FirstOrDefault()?.Attribute("Rate")?.Value)
                         ?? (taxMode == TaxMode.General ? 9m : 3m);

        var projInfo = projRoot.Element("ConstructionInfo")?.Element("ProjectInfo");
        var tendereeInfo = projRoot.Element("ConstructionInfo")?.Element("TendereeInfo");
        var summaryEl = projRoot.Element("SummaryOfCost");

        var declaredProjectTotal = ParseDecNullable(summaryEl?.Attribute("Total")?.Value)
                                   ?? ParseDecNullable(projInfo?.Attribute("Total")?.Value);

        var compilationType = ParseCos4CompilationType(Attr(projRoot, "FileKind"));

        var project = new CostProject
        {
            Code = NullIfEmpty(Attr(projRoot, "Number")) ?? "COS4-001",
            Name = NullIfEmpty(Attr(projRoot, "Name")) ?? Path.GetFileNameWithoutExtension(cos4Path),
            StandardVersion = stdVersion,
            StandardName = stdVersion == PricingStandardVersion.Gb2024
                ? "GB/T 50500-2024 建设工程工程量清单计价标准"
                : "GB 50500-2013 建设工程工程量清单计价规范",
            CompilationType = compilationType,
            RegionName = regionName,
            OwnerUnit = Attr(tendereeInfo, "TendereeName"),
            PreparingUnit = Attr(projInfo, "CompileCompany"),
            PreparedBy = NullIfEmpty(Attr(projInfo, "Authorizer")) ?? NullIfEmpty(Attr(tendereeInfo, "TenderCompiler")) ?? "COS4导入",
            TaxMode = taxMode,
            VatRate = defaultVat,
            BuildingArea = ParsePositiveDec(Attr(projRoot, "Scale"), 1000m)
        };

        var rawDeclarations = new List<RawBoqDeclaration>();
        var sectionalNodes = projRoot.Descendants("SectionalWorks").ToList();

        if (sectionalNodes.Count > 0)
        {
            int sSort = 0;
            foreach (var secNode in sectionalNodes)
            {
                var single = new SingleProject
                {
                    SortOrder = ++sSort,
                    Code = NullIfEmpty(Attr(secNode, "Number")) ?? $"DX-{sSort:00}",
                    Name = NullIfEmpty(Attr(secNode, "Name")) ?? project.Name,
                    BuildingArea = ParsePositiveDec(Attr(secNode, "Scale"), project.BuildingArea)
                };

                int uSort = 0;
                foreach (var uRef in secNode.Elements("UnitWorks"))
                {
                    var unit = ParseUnitFromReference(zip, uRef, ++uSort, project, rawDeclarations);
                    single.UnitProjects.Add(unit);
                }

                if (single.UnitProjects.Count > 0)
                    project.SingleProjects.Add(single);
            }
        }
        else if (unitElementsInProj.Count > 0)
        {
            var single = new SingleProject
            {
                SortOrder = 1,
                Code = "DX-01",
                Name = project.Name,
                BuildingArea = project.BuildingArea
            };
            int uSort = 0;
            foreach (var uRef in unitElementsInProj)
                single.UnitProjects.Add(ParseUnitFromReference(zip, uRef, ++uSort, project, rawDeclarations));
            project.SingleProjects.Add(single);
        }
        else
        {
            // Fallback: scan all @_*.xml entries directly in ZIP
            var single = new SingleProject
            {
                SortOrder = 1,
                Code = "DX-01",
                Name = project.Name,
                BuildingArea = project.BuildingArea
            };
            int uSort = 0;
            foreach (var entry in zip.Entries.Where(e =>
                         !string.Equals(e.Name, "Project.xml", StringComparison.OrdinalIgnoreCase) &&
                         e.Name.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)))
            {
                var uDoc = LoadXmlEntry(entry);
                if (uDoc.Root is not null)
                    single.UnitProjects.Add(ParseUnitWorksElement(uDoc.Root, ++uSort, project, rawDeclarations));
            }
            if (single.UnitProjects.Count > 0)
                project.SingleProjects.Add(single);
        }

        if (project.SingleProjects.Count == 0)
            throw new InvalidDataException("COS4 文件中未找到任何单位工程数据");

        var totalUnitArea = project.SingleProjects.Sum(s => s.UnitProjects.Sum(u => u.BuildingArea));
        if (project.BuildingArea <= 0m && totalUnitArea > 0m)
            project.BuildingArea = totalUnitArea;

        PricingEngine.RecalculateProject(project);

        var stdSummary = string.IsNullOrWhiteSpace(stdNumber) ? stdName : $"{stdName} ({stdNumber})";
        return new XmlImportSnapshot(
            project,
            $"ConstructionProject ({stdSummary})",
            "UTF-8 / ZIP-GBK",
            topTags,
            rawDeclarations,
            declaredProjectTotal);
    }

    public static void ExportProjectToCos4(CostProject project, string cos4Path)
    {
        ArgumentNullException.ThrowIfNull(project);
        if (string.IsNullOrWhiteSpace(cos4Path))
            throw new ArgumentException("COS4 导出路径不能为空", nameof(cos4Path));

        var dir = Path.GetDirectoryName(Path.GetFullPath(cos4Path));
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        PricingEngine.RecalculateProject(project);

        var tempPath = cos4Path + ".tmp";
        if (File.Exists(tempPath))
            File.Delete(tempPath);

        try
        {
            using (var fs = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None))
            using (var zip = new ZipArchive(fs, ZipArchiveMode.Create, leaveOpen: false, entryNameEncoding: GbkEncoding))
            {
                var unitEntries = new List<(SingleProject Single, UnitProject Unit, string FileName, decimal LaborTotal, decimal MaterialTotal, decimal MachineTotal, decimal OverheadTotal, decimal ProfitTotal)>();
                int globalUnitSeq = 0;

                foreach (var single in project.SingleProjects.OrderBy(s => s.SortOrder))
                {
                    foreach (var unit in single.UnitProjects.OrderBy(u => u.SortOrder))
                    {
                        globalUnitSeq++;
                        var safeName = SanitizeFileNameSegment(string.IsNullOrWhiteSpace(unit.Name) ? $"单位工程{globalUnitSeq}" : unit.Name);
                        var unitFileName = $"@_{globalUnitSeq}_{safeName}.xml";

                        var (unitDoc, sums) = BuildUnitWorksDocument(project, single, unit, globalUnitSeq, unitFileName);
                        WriteXmlEntry(zip, unitFileName, unitDoc);
                        unitEntries.Add((single, unit, unitFileName, sums.Labor, sums.Material, sums.Machine, sums.Overhead, sums.Profit));
                    }
                }

                var projDoc = BuildProjectXmlDocument(project, unitEntries);
                WriteXmlEntry(zip, "Project.xml", projDoc);
            }

            if (File.Exists(cos4Path))
                File.Delete(cos4Path);
            File.Move(tempPath, cos4Path);
        }
        catch
        {
            if (File.Exists(tempPath))
                File.Delete(tempPath);
            throw;
        }
    }

    // ---------------- Import Helpers ----------------

    private static UnitProject ParseUnitFromReference(
        ZipArchive zip,
        XElement uRef,
        int defaultSort,
        CostProject project,
        List<RawBoqDeclaration> rawDeclarations)
    {
        var fileName = Attr(uRef, "FileName");
        var zipEntry = FindZipEntry(zip, fileName);
        if (zipEntry is not null)
        {
            var unitDoc = LoadXmlEntry(zipEntry);
            if (unitDoc.Root is not null)
                return ParseUnitWorksElement(unitDoc.Root, defaultSort, project, rawDeclarations);
        }

        return ParseUnitWorksElement(uRef, defaultSort, project, rawDeclarations);
    }

    private static UnitProject ParseUnitWorksElement(
        XElement unitRoot,
        int defaultSort,
        CostProject project,
        List<RawBoqDeclaration> rawDeclarations)
    {
        var taxRate = ParseDecNullable(unitRoot.Element("Tax")?.Attribute("Rate")?.Value) ?? project.VatRate;
        var unitNum = NullIfEmpty(Attr(unitRoot, "Number"));
        var unitName = NullIfEmpty(Attr(unitRoot, "Name")) ?? $"单位工程 {defaultSort}";
        var specialty = NullIfEmpty(Attr(unitRoot, "ProjectType")) ?? "土建与装饰工程";

        var unit = new UnitProject
        {
            SortOrder = ParseInt(unitNum, defaultSort),
            Code = unitNum is not null ? (unitNum.StartsWith("DW", StringComparison.OrdinalIgnoreCase) ? unitNum : $"DW-{unitNum.PadLeft(2, '0')}") : $"DW-{defaultSort:00}",
            Name = unitName,
            Specialty = specialty,
            BuildingArea = ParsePositiveDec(Attr(unitRoot, "Scale"), project.BuildingArea),
            FeeProgramRows = FeeTemplateFactory.CreateFeeProgram(project.TaxMode, project.StandardVersion, project.RegionName, taxRate)
        };

        // 1. Build resource dictionary from unit-wide LabourMaterialsEquipmentsMachinesSummary
        var resMap = new Dictionary<string, XElement>(StringComparer.OrdinalIgnoreCase);
        foreach (var rs in unitRoot.Elements("LabourMaterialsEquipmentsMachinesSummary"))
        {
            var num = Attr(rs, "Number");
            if (!string.IsNullOrWhiteSpace(num) && !resMap.ContainsKey(num))
                resMap[num] = rs;
        }

        // 2. Parse DivisionalAndElementalWorks -> DivisionalWorks -> WorkElement -> Norm
        var divRoot = unitRoot.Element("DivisionalAndElementalWorks");
        int boqSort = 0;
        if (divRoot is not null)
        {
            var topSections = divRoot.Elements("DivisionalWorks").ToList();
            if (topSections.Count > 0)
            {
                foreach (var sec in topSections)
                    ParseDivisionalWorksRecursive(sec, unit, ref boqSort, resMap, rawDeclarations);
            }

            // Also parse any direct WorkElements under DivisionalAndElementalWorks
            foreach (var we in divRoot.Elements("WorkElement"))
            {
                unit.BoqItems.Add(ParseWorkElement(we, ++boqSort, unit.Name, resMap, rawDeclarations));
            }
        }

        // Compute FBFX_LM cleanly right here to help resolve numeric QtyFormula in Preliminaries
        decimal unitLaborSum = 0m;
        decimal unitMachineSum = 0m;
        foreach (var boq in unit.BoqItems)
        {
            if (boq.IsSectionHeader) continue;
            foreach (var q in boq.QuotaItems)
            {
                PricingEngine.RecalculateQuota(q);
                unitLaborSum += q.LaborUnitCost * q.Quantity;
                unitMachineSum += q.MachineUnitCost * q.Quantity;
            }
        }
        var approxFbfxLm = CostMath.RoundMoney(unitLaborSum) + CostMath.RoundMoney(unitMachineSum);

        // 3. Parse Preliminaries -> UnitWorksPreliminaryWorkElement
        var prelimEl = unitRoot.Element("Preliminaries");
        if (prelimEl is not null)
        {
            int mSort = 0;
            foreach (var mEl in prelimEl.Elements("UnitWorksPreliminaryWorkElement")
                         .Concat(prelimEl.Elements("PreliminaryWorkElement")))
            {
                var name = Attr(mEl, "Name");
                var code = NullIfEmpty(Attr(mEl, "Number")) ?? $"CS-{mSort + 1:00}";
                var qtyFormulaRaw = Attr(mEl, "QtyFormula");
                var calcType = Attr(mEl, "CalcType");
                var rate = ParseDec(Attr(mEl, "Rate"), 0m);
                var qty = ParseDec(Attr(mEl, "Quantity"), 1m);
                var price = ParseDec(Attr(mEl, "Price"), 0m);
                var total = ParseDec(Attr(mEl, "Total"), 0m);

                var isUnitPrice = calcType == "1" || (price > 0m && rate == 0m);
                if (isUnitPrice)
                {
                    unit.MeasureItems.Add(new MeasureItem
                    {
                        SortOrder = ++mSort,
                        Code = code,
                        Name = name,
                        MeasureKind = MeasureKind.UnitPrice,
                        Unit = NullIfEmpty(Attr(mEl, "Unit")) ?? "项",
                        Quantity = qty > 0m ? qty : 1m,
                        UnitPrice = price > 0m ? price : (qty > 0m ? CostMath.RoundUnitPrice(total / qty) : total),
                        IsNonCompetitive = false,
                        Remark = "COS4 单价措施导入"
                    });
                }
                else
                {
                    var baseExpr = MapMeasureBaseExpression(qtyFormulaRaw, approxFbfxLm);
                    // Preserve exact rate if QtyFormula wasn't a variable expression
                    if (rate <= 0m && total > 0m && approxFbfxLm > 0m)
                        rate = Math.Round(total / approxFbfxLm * 100m, 4, MidpointRounding.AwayFromZero);

                    var isNonComp = name.Contains("安全", StringComparison.Ordinal) ||
                                    name.Contains("文明", StringComparison.Ordinal) ||
                                    name.Contains("环境", StringComparison.Ordinal) ||
                                    name.Contains("临时设施", StringComparison.Ordinal);

                    unit.MeasureItems.Add(new MeasureItem
                    {
                        SortOrder = ++mSort,
                        Code = code,
                        Name = name,
                        MeasureKind = MeasureKind.LumpSum,
                        CalculationBaseExpression = baseExpr,
                        Rate = rate,
                        Unit = NullIfEmpty(Attr(mEl, "Unit")) ?? "项",
                        Quantity = 1m,
                        IsNonCompetitive = isNonComp,
                        Remark = $"COS4 总价措施 ({qtyFormulaRaw})"
                    });
                }
            }
        }

        // 4. Parse Sundry -> OtherItems
        ParseSundryOtherItems(unitRoot, unit);

        return unit;
    }

    private static void ParseDivisionalWorksRecursive(
        XElement secNode,
        UnitProject unit,
        ref int boqSort,
        Dictionary<string, XElement> resMap,
        List<RawBoqDeclaration> rawDeclarations)
    {
        var secCode = Attr(secNode, "Number");
        var secName = Attr(secNode, "Name");
        var childWorkElements = secNode.Elements("WorkElement").ToList();
        var subSections = secNode.Elements("DivisionalWorks").ToList();

        // Preserve non-empty sections (skip empty trailing section stubs unless no other items exist)
        if (!string.IsNullOrWhiteSpace(secName) && (childWorkElements.Count > 0 || subSections.Count > 0))
        {
            unit.BoqItems.Add(new BoqItem
            {
                SortOrder = ++boqSort,
                IsSectionHeader = true,
                Code = string.IsNullOrWhiteSpace(secCode) ? $"{unit.BoqItems.Count(b => b.IsSectionHeader) + 1:00}" : secCode,
                Name = secName,
                Unit = string.Empty,
                Quantity = 0m
            });
        }

        foreach (var we in childWorkElements)
            unit.BoqItems.Add(ParseWorkElement(we, ++boqSort, unit.Name, resMap, rawDeclarations));

        foreach (var sub in subSections)
            ParseDivisionalWorksRecursive(sub, unit, ref boqSort, resMap, rawDeclarations);
    }

    private static BoqItem ParseWorkElement(
        XElement we,
        int sortOrder,
        string unitName,
        Dictionary<string, XElement> resMap,
        List<RawBoqDeclaration> rawDeclarations)
    {
        var code = Attr(we, "Number");
        var name = Attr(we, "Name");
        var attr = Attr(we, "Attr");
        var unit = Attr(we, "Unit");
        var qty = ParseDec(Attr(we, "Quantity"), 0m);
        var declaredPrice = ParseDecNullable(Attr(we, "Price"));
        var declaredTotal = ParseDecNullable(Attr(we, "Total"));

        if (!string.IsNullOrWhiteSpace(code) || !string.IsNullOrWhiteSpace(name))
            rawDeclarations.Add(new RawBoqDeclaration(unitName, sortOrder, code, name, qty, declaredPrice, declaredTotal));

        var boq = new BoqItem
        {
            SortOrder = sortOrder,
            IsSectionHeader = false,
            Code = code,
            Name = name,
            FeatureDescription = attr,
            Unit = unit,
            Quantity = qty
        };

        var normNodes = we.Descendants("Norm").ToList();
        foreach (var nNode in normNodes)
        {
            boq.QuotaItems.Add(ParseNormNode(nNode, resMap));
        }

        // Fallback if a priced WorkElement has no Norm children
        if (boq.QuotaItems.Count == 0 && (declaredPrice is > 0m || declaredTotal is > 0m))
        {
            var qQty = qty > 0m ? qty : 1m;
            var fallbackPrice = declaredPrice ?? (declaredTotal.HasValue && qQty > 0m ? CostMath.RoundUnitPrice(declaredTotal.Value / qQty) : 0m);
            boq.QuotaItems.Add(new QuotaItem
            {
                Code = string.IsNullOrWhiteSpace(code) ? "COS4-SUM" : $"B-{code}",
                Name = name,
                Unit = string.IsNullOrWhiteSpace(unit) ? "项" : unit,
                Quantity = qQty,
                ManagementRate = 0m,
                ProfitRate = 0m,
                Resources =
                [
                    new QuotaResourceLine
                    {
                        ResourceCode = "COS4-UNIT",
                        Name = "综合单价导入基价",
                        Spec = "无定额子目",
                        Category = ResourceCategory.Material,
                        Unit = "元",
                        Consumption = fallbackPrice,
                        BasePrice = 1m,
                        MarketPrice = 1m
                    }
                ]
            });
        }

        return boq;
    }

    private static QuotaItem ParseNormNode(XElement nNode, Dictionary<string, XElement> resMap)
    {
        var normCode = Attr(nNode, "Number");
        var normName = Attr(nNode, "Name");
        var normUnit = NullIfEmpty(Attr(nNode, "Unit")) ?? "项";
        var normQty = ParseDec(Attr(nNode, "Quantity"), 1m);

        var resources = new List<QuotaResourceLine>();
        foreach (var rEl in nNode.Elements("LabourMaterialsEquipmentsMachinesElement"))
        {
            var rNum = Attr(rEl, "Number");
            var rCons = ParseDec(Attr(rEl, "Quantity"), 0m);
            if (string.IsNullOrWhiteSpace(rNum) || rCons == 0m)
                continue;

            resMap.TryGetValue(rNum, out var summary);
            var kind = Attr(summary, "Kind");
            var rName = NullIfEmpty(Attr(summary, "Name")) ?? rNum;

            // Kind="15" (GLF/GLFTZ) is Management Fee pseudo-resource in COS4; PricingEngine computes management dynamically
            if (kind == "15" ||
                string.Equals(rNum, "GLF", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(rNum, "GLFTZ", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var mainFlag = string.Equals(Attr(summary, "MainMaterial"), "true", StringComparison.OrdinalIgnoreCase);
            var category = MapResourceCategory(rNum, kind, mainFlag);
            var rSpec = Attr(summary, "Specification");
            var rUnit = NullIfEmpty(Attr(summary, "Unit")) ?? (category == ResourceCategory.Labor ? "元" : "项");
            var basePrice = ParseDec(Attr(summary, "NoTaxOrgPrice"), 0m);
            var marketPrice = ParseDecNullable(Attr(summary, "NoTaxPrice")) ?? basePrice;

            resources.Add(new QuotaResourceLine
            {
                ResourceCode = rNum,
                Name = rName,
                Spec = rSpec,
                Category = category,
                Unit = rUnit,
                Consumption = rCons,
                BasePrice = basePrice,
                MarketPrice = marketPrice
            });
        }

        // Derive ManagementFeeBase, ManagementRate, ProfitRate from UnitPriceCalculationOfItem
        var calcRows = nNode.Elements("UnitPriceCalculationOfItem").ToList();
        var glfRow = calcRows.FirstOrDefault(c => string.Equals(Attr(c, "Code"), "GLF", StringComparison.OrdinalIgnoreCase));
        var lrRow = calcRows.FirstOrDefault(c => string.Equals(Attr(c, "Code"), "LR", StringComparison.OrdinalIgnoreCase));

        var lrFormula = Attr(lrRow, "QtyFormula").Replace(" ", "");
        var profitRate = ParseDecNullable(Attr(lrRow, "Rate")) ?? 0m;
        var glfTotal = ParseDecNullable(Attr(glfRow, "Total")) ?? 0m;

        var feeBase = ManagementFeeBase.LaborAndMachine;
        if (lrFormula.Contains("CLF", StringComparison.OrdinalIgnoreCase) &&
            lrFormula.Contains("GLF", StringComparison.OrdinalIgnoreCase))
        {
            feeBase = ManagementFeeBase.LaborMachineMgmtAndFullCostProfit;
        }
        else if (lrFormula.Contains("CLF", StringComparison.OrdinalIgnoreCase))
        {
            feeBase = ManagementFeeBase.DirectCost;
        }
        else if (string.Equals(lrFormula, "RGF", StringComparison.OrdinalIgnoreCase))
        {
            feeBase = ManagementFeeBase.Labor;
        }

        // Compute raw labor/machine/direct sums to derive exact ManagementRate reproducing GLF/@Total
        decimal rawLabor = 0m, rawMaterial = 0m, rawMachine = 0m;
        foreach (var r in resources)
        {
            var cost = r.Consumption * r.MarketPrice;
            switch (r.Category)
            {
                case ResourceCategory.Labor: rawLabor += cost; break;
                case ResourceCategory.Material:
                case ResourceCategory.MainMaterial: rawMaterial += cost; break;
                case ResourceCategory.Machine: rawMachine += cost; break;
            }
        }
        rawLabor = CostMath.RoundUnitPrice(rawLabor);
        rawMaterial = CostMath.RoundUnitPrice(rawMaterial);
        rawMachine = CostMath.RoundUnitPrice(rawMachine);

        var mgmtBaseAmt = feeBase switch
        {
            ManagementFeeBase.Labor => rawLabor,
            ManagementFeeBase.DirectCost => rawLabor + rawMaterial + rawMachine,
            _ => rawLabor + rawMachine
        };

        var mgmtRate = (mgmtBaseAmt > 0m && glfTotal != 0m)
            ? Math.Round(glfTotal / mgmtBaseAmt * 100m, 4, MidpointRounding.AwayFromZero)
            : 0m;

        var convNote = string.Join("; ", nNode.Elements("NormAdjustmentList")
            .Select(a => Attr(a, "Value"))
            .Where(v => !string.IsNullOrWhiteSpace(v)));

        return new QuotaItem
        {
            Code = normCode,
            Name = normName,
            Unit = normUnit,
            Quantity = normQty,
            AdjustmentFactor = 1m,
            ManagementFeeBase = feeBase,
            ManagementRate = mgmtRate,
            ProfitRate = profitRate,
            RiskRate = 0m,
            ConversionNote = convNote,
            Resources = resources
        };
    }

    private static void ParseSundryOtherItems(XElement unitRoot, UnitProject unit)
    {
        var sundry = unitRoot.Element("Sundry");
        if (sundry is null)
        {
            unit.OtherItems = OtherItemsTemplateFactory.CreateStandardOtherItems();
            return;
        }

        int oSort = 0;
        var items = new List<OtherItem>();

        foreach (var ps in sundry.Elements("ProvisionalSums").SelectMany(p => p.Elements("ProvisionalSumsItem")))
        {
            var total = ParseDec(Attr(ps, "Total"), 0m);
            items.Add(new OtherItem
            {
                SortOrder = ++oSort,
                Code = $"QT-{oSort:00}",
                Name = NullIfEmpty(Attr(ps, "Name")) ?? "暂列金额",
                Kind = OtherItemKind.ProvisionalSum,
                Unit = NullIfEmpty(Attr(ps, "Unit")) ?? "项",
                Quantity = ParsePositiveDec(Attr(ps, "Quantity"), 1m),
                UnitPrice = total > 0m ? total : ParseDec(Attr(ps, "Price"), 0m),
                Remark = Attr(ps, "Remark")
            });
        }

        var matEstEl = unitRoot.Element("ProvisionalMaterialEquipment");
        var matEstTotal = ParseDec(Attr(matEstEl, "Total"), 0m);
        items.Add(new OtherItem
        {
            SortOrder = ++oSort,
            Code = $"QT-{oSort:00}",
            Name = NullIfEmpty(Attr(matEstEl, "Name")) ?? "材料及工程设备暂估价",
            Kind = OtherItemKind.ProvisionalEstimate,
            Unit = "项",
            Quantity = 1m,
            UnitPrice = matEstTotal
        });

        var specEstEl = sundry.Element("SpecialtyProvisionalPrice");
        var specEstTotal = ParseDec(Attr(specEstEl, "Total"), 0m);
        items.Add(new OtherItem
        {
            SortOrder = ++oSort,
            Code = $"QT-{oSort:00}",
            Name = NullIfEmpty(Attr(specEstEl, "Name")) ?? "专业工程暂估价",
            Kind = OtherItemKind.ProvisionalEstimate,
            Unit = "项",
            Quantity = 1m,
            UnitPrice = specEstTotal
        });

        var dayworkEl = sundry.Element("DayWorkRate");
        var dayworkTotal = ParseDec(Attr(dayworkEl, "Total"), 0m);
        items.Add(new OtherItem
        {
            SortOrder = ++oSort,
            Code = $"QT-{oSort:00}",
            Name = NullIfEmpty(Attr(dayworkEl, "Name")) ?? "计日工",
            Kind = OtherItemKind.Daywork,
            Unit = "项",
            Quantity = 1m,
            UnitPrice = dayworkTotal
        });

        var gcfItems = sundry.Elements("MainContractorAttendance").SelectMany(g => g.Elements("MainContractorAttendanceItem")).ToList();
        if (gcfItems.Count > 0)
        {
            foreach (var gc in gcfItems)
            {
                items.Add(new OtherItem
                {
                    SortOrder = ++oSort,
                    Code = $"QT-{oSort:00}",
                    Name = NullIfEmpty(Attr(gc, "Name")) ?? "总承包服务费",
                    Kind = OtherItemKind.GeneralContractingFee,
                    Unit = "项",
                    Quantity = 1m,
                    UnitPrice = ParseDec(Attr(gc, "Total"), 0m),
                    Remark = Attr(gc, "Remark")
                });
            }
        }
        else
        {
            items.Add(new OtherItem
            {
                SortOrder = ++oSort,
                Code = $"QT-{oSort:00}",
                Name = "总承包服务费",
                Kind = OtherItemKind.GeneralContractingFee,
                Unit = "项",
                Quantity = 1m,
                UnitPrice = ParseDec(Attr(sundry.Element("MainContractorAttendance"), "Total"), 0m)
            });
        }

        unit.OtherItems = items;
    }

    // ---------------- Export Helpers ----------------

    private static (XDocument Doc, UnitAggregateSums Sums) BuildUnitWorksDocument(
        CostProject project,
        SingleProject single,
        UnitProject unit,
        int unitNum,
        string unitFileName)
    {
        var sums = ComputeUnitResourceSums(unit);
        var hseTotal = unit.MeasureItems
            .Where(m => m.IsNonCompetitive || m.Name.Contains("安全", StringComparison.Ordinal) || m.Name.Contains("文明", StringComparison.Ordinal))
            .Sum(m => m.TotalPrice);

        var root = new XElement("UnitWorks",
            new XAttribute("Number", unitNum.ToString(CultureInfo.InvariantCulture)),
            new XAttribute("Name", unit.Name),
            new XAttribute("Segment", single.Name),
            new XAttribute("ProjectCategory", "民用建筑工程"),
            new XAttribute("ProjectType", unit.Specialty),
            new XAttribute("ValuationModel", "1"),
            new XAttribute("TaxModel", project.TaxMode == TaxMode.General ? "1" : "2"),
            new XAttribute("AreaKind", "1"),
            new XAttribute("Total", Dec(unit.BoqTotal)),
            new XAttribute("Specialty", "1"),
            new XAttribute("ScaleName", "1"),
            new XAttribute("Scale", Dec(unit.BuildingArea)),
            new XAttribute("Unit", "m2"),
            new XAttribute("BillDataBase", project.StandardVersion == PricingStandardVersion.Gb2024 ? "工程量清单项目计量标准(2024-广东)" : "建设工程工程量清单计价规范(2013)"),
            new XAttribute("NormDataBase", FeeTemplateFactory.IsGuangdongRegion(project.RegionName) ? "广东省房屋建筑与装饰工程综合定额(2018)" : "全国通用参考定额"),
            new XAttribute("ResInfoPricingFile", "无"),
            new XAttribute("Ratios", project.TotalCost > 0m ? Dec(Math.Round(unit.TotalCost / project.TotalCost * 100m, 2)) : "0.00"),
            new XAttribute("FileName", unitFileName));

        var provSumTotal = unit.OtherItems.Where(o => o.Kind == OtherItemKind.ProvisionalSum).Sum(o => o.TotalPrice);
        var estTotal = unit.OtherItems.Where(o => o.Kind == OtherItemKind.ProvisionalEstimate).Sum(o => o.TotalPrice);
        var dayworkTotal = unit.OtherItems.Where(o => o.Kind == OtherItemKind.Daywork).Sum(o => o.TotalPrice);
        var gcfTotal = unit.OtherItems.Where(o => o.Kind == OtherItemKind.GeneralContractingFee).Sum(o => o.TotalPrice);

        root.Add(new XElement("SummaryOfCost",
            new XAttribute("Total", Dec(unit.TotalCost)),
            new XAttribute("DivisionalAndElementalWorks", Dec(unit.BoqTotal)),
            new XAttribute("Preliminaries", Dec(unit.MeasureTotal)),
            new XAttribute("CostForHSE", Dec(hseTotal)),
            new XAttribute("SundryCosts", Dec(unit.OtherTotal)),
            new XAttribute("ProvisionalSums", Dec(provSumTotal)),
            new XAttribute("ProvisionalMaterialEquipment", "0"),
            new XAttribute("SpecialtyProvisionalPrice", Dec(estTotal)),
            new XAttribute("DayWorkRate", Dec(dayworkTotal)),
            new XAttribute("MainContractorAttendance", Dec(gcfTotal)),
            new XAttribute("Tax", Dec(unit.TaxTotal)),
            new XAttribute("Labor", Dec(sums.Labor)),
            new XAttribute("Material", Dec(sums.Material)),
            new XAttribute("MainMaterialEquipment", "0"),
            new XAttribute("MainMaterial", Dec(sums.MainMaterial)),
            new XAttribute("Equipment", "0"),
            new XAttribute("Machine", Dec(sums.Machine)),
            new XAttribute("Overhead", Dec(sums.Overhead)),
            new XAttribute("Profit", Dec(sums.Profit))));

        // DivisionalAndElementalWorks
        var divRoot = new XElement("DivisionalAndElementalWorks");
        divRoot.Add(BuildSummaryOfBasicCost(sums, unit.BoqTotal));

        XElement? currentDiv = null;
        decimal curDivTotal = 0m;
        var resSummaryDict = new Dictionary<string, (QuotaResourceLine Sample, decimal TotalQty, decimal TotalCost)>(StringComparer.OrdinalIgnoreCase);

        void FlushCurrentDiv()
        {
            if (currentDiv is not null)
                currentDiv.SetAttributeValue("Total", Dec(curDivTotal));
        }

        foreach (var boq in unit.BoqItems.OrderBy(b => b.SortOrder))
        {
            if (boq.IsSectionHeader)
            {
                FlushCurrentDiv();
                currentDiv = new XElement("DivisionalWorks",
                    new XAttribute("Number", boq.Code),
                    new XAttribute("Name", boq.Name),
                    new XAttribute("Total", "0.00"),
                    new XAttribute("ChapterKind", "4"),
                    new XAttribute("Kind", "1"));
                curDivTotal = 0m;
                divRoot.Add(currentDiv);
                continue;
            }

            if (currentDiv is null)
            {
                currentDiv = new XElement("DivisionalWorks",
                    new XAttribute("Number", "01"),
                    new XAttribute("Name", "分部分项工程"),
                    new XAttribute("Total", "0.00"),
                    new XAttribute("ChapterKind", "4"),
                    new XAttribute("Kind", "1"));
                divRoot.Add(currentDiv);
            }

            curDivTotal += boq.TotalPrice;
            var weEl = new XElement("WorkElement",
                new XAttribute("Number", boq.Code),
                new XAttribute("Name", boq.Name),
                new XAttribute("Attr", boq.FeatureDescription),
                new XAttribute("WorkContent", ""),
                new XAttribute("Unit", boq.Unit),
                new XAttribute("Quantity", Dec4(boq.Quantity)),
                new XAttribute("Price", Dec(boq.ComprehensiveUnitPrice)),
                new XAttribute("Total", Dec(boq.TotalPrice)),
                new XAttribute("CalcType", "1"));

            var wcEl = new XElement("WorkContent", new XAttribute("Name", boq.Name), new XAttribute("Total", Dec(boq.TotalPrice)));
            foreach (var quota in boq.QuotaItems)
            {
                var qEl = new XElement("Norm",
                    new XAttribute("Number", quota.Code),
                    new XAttribute("Name", quota.Name),
                    new XAttribute("Unit", quota.Unit),
                    new XAttribute("Quantity", Dec4(quota.Quantity)),
                    new XAttribute("Price", Dec(quota.ComprehensiveUnitCost)),
                    new XAttribute("Total", Dec(quota.TotalCost)));

                foreach (var res in quota.Resources)
                {
                    qEl.Add(new XElement("LabourMaterialsEquipmentsMachinesElement",
                        new XAttribute("Number", res.ResourceCode),
                        new XAttribute("Quantity", Dec4(res.Consumption)),
                        new XAttribute("Express", Dec4(res.Consumption))));

                    if (resSummaryDict.TryGetValue(res.ResourceCode, out var existing))
                        resSummaryDict[res.ResourceCode] = (existing.Sample, existing.TotalQty + res.TotalQuantity, existing.TotalCost + res.MarketTotal);
                    else
                        resSummaryDict[res.ResourceCode] = (res, res.TotalQuantity, res.MarketTotal);
                }

                // Append management pseudo-resource GLF so COS4 consumers see management fee breakdown cleanly
                if (quota.ManagementUnitCost != 0m)
                {
                    qEl.Add(new XElement("LabourMaterialsEquipmentsMachinesElement",
                        new XAttribute("Number", "GLF"),
                        new XAttribute("Quantity", Dec4(quota.ManagementUnitCost)),
                        new XAttribute("Express", Dec4(quota.ManagementUnitCost))));
                }

                var lrFormula = quota.ManagementFeeBase switch
                {
                    ManagementFeeBase.Labor => "RGF",
                    ManagementFeeBase.DirectCost => "RGF+CLF+JXF",
                    ManagementFeeBase.LaborMachineMgmtAndFullCostProfit => "RGF+CLF+JXF+GLF",
                    _ => "RGF+JXF"
                };
                qEl.Add(new XElement("UnitPriceCalculationOfItem",
                    new XAttribute("Code", "RGF"), new XAttribute("Name", "人工费"),
                    new XAttribute("QtyFormula", "RGF"), new XAttribute("Rate", "100"), new XAttribute("Total", Dec(quota.LaborUnitCost))));
                qEl.Add(new XElement("UnitPriceCalculationOfItem",
                    new XAttribute("Code", "CLF"), new XAttribute("Name", "材料费"),
                    new XAttribute("QtyFormula", "CLF-JGCLF"), new XAttribute("Rate", "100"), new XAttribute("Total", Dec(quota.MaterialUnitCost))));
                qEl.Add(new XElement("UnitPriceCalculationOfItem",
                    new XAttribute("Code", "JXF"), new XAttribute("Name", "机具费"),
                    new XAttribute("QtyFormula", "JXF"), new XAttribute("Rate", "100"), new XAttribute("Total", Dec(quota.MachineUnitCost))));
                qEl.Add(new XElement("UnitPriceCalculationOfItem",
                    new XAttribute("Code", "GLF"), new XAttribute("Name", "管理费"),
                    new XAttribute("QtyFormula", "GLF"), new XAttribute("Rate", "100"), new XAttribute("Total", Dec(quota.ManagementUnitCost))));
                qEl.Add(new XElement("UnitPriceCalculationOfItem",
                    new XAttribute("Code", "LR"), new XAttribute("Name", "利润"),
                    new XAttribute("QtyFormula", lrFormula), new XAttribute("Rate", Dec(quota.ProfitRate)), new XAttribute("Total", Dec(quota.ProfitUnitCost))));
                qEl.Add(new XElement("UnitPriceCalculationOfItem",
                    new XAttribute("Code", "DJ"), new XAttribute("Name", "单价"),
                    new XAttribute("QtyFormula", "RGF+CLF+JXF+GLF+LR"), new XAttribute("Rate", "100"), new XAttribute("Total", Dec(quota.ComprehensiveUnitCost))));

                wcEl.Add(qEl);
            }

            weEl.Add(wcEl);
            currentDiv.Add(weEl);
        }
        FlushCurrentDiv();
        root.Add(divRoot);

        // Preliminaries
        var prelimEl = new XElement("Preliminaries");
        prelimEl.Add(new XElement("SummaryOfBasicCost",
            new XAttribute("Preliminaries", Dec(unit.MeasureTotal)),
            new XAttribute("CostForHSE", Dec(hseTotal))));
        foreach (var m in unit.MeasureItems.OrderBy(x => x.SortOrder))
        {
            var isUnit = m.MeasureKind == MeasureKind.UnitPrice;
            var cosFormula = m.CalculationBaseExpression.ToUpperInvariant() switch
            {
                "FBFX_LM" => "QRG+QJX",
                "FBFX_LABOR" => "QRG",
                "FBFX" => "QDF",
                _ => m.CalculationBaseExpression
            };
            prelimEl.Add(new XElement("UnitWorksPreliminaryWorkElement",
                new XAttribute("Number", m.Code),
                new XAttribute("Name", m.Name),
                new XAttribute("Unit", string.IsNullOrWhiteSpace(m.Unit) ? "项" : m.Unit),
                new XAttribute("Quantity", Dec4(isUnit ? m.Quantity : 1m)),
                new XAttribute("QtyFormula", isUnit ? string.Empty : cosFormula),
                new XAttribute("Price", Dec(isUnit ? m.UnitPrice : 0m)),
                new XAttribute("Rate", Dec(isUnit ? 100m : m.Rate)),
                new XAttribute("Total", Dec(m.TotalPrice)),
                new XAttribute("CalcType", isUnit ? "1" : "2")));
        }
        root.Add(prelimEl);

        // Sundry + Tax + UnitWorksSummary
        var sundryEl = new XElement("Sundry",
            new XElement("SundryCosts", new XAttribute("Name", "其他项目"), new XAttribute("Code", "QTF"), new XAttribute("Total", Dec(unit.OtherTotal))),
            BuildProvisionalSumsElement(unit),
            new XElement("SpecialtyProvisionalPrice", new XAttribute("Name", "专业工程暂估价"), new XAttribute("Code", "ZGGC"), new XAttribute("Total", Dec(estTotal))),
            new XElement("DayWorkRate", new XAttribute("Name", "计日工"), new XAttribute("Code", "LXF"), new XAttribute("Total", Dec(dayworkTotal))),
            BuildMainContractorElement(unit, gcfTotal));
        root.Add(sundryEl);
        root.Add(new XElement("ProvisionalMaterialEquipment", new XAttribute("Name", "材料暂估价"), new XAttribute("Code", "ZGC"), new XAttribute("Total", "0")));
        root.Add(new XElement("Tax",
            new XAttribute("Name", "增值税"),
            new XAttribute("Code", "SJ"),
            new XAttribute("QtyFormula", "QDF+CSF+QTF-ZGGC"),
            new XAttribute("Rate", Dec(project.VatRate)),
            new XAttribute("Total", Dec(unit.TaxTotal))));

        root.Add(new XElement("UnitWorksSummary",
            new XElement("UnitWorksSummaryItem", new XAttribute("Number", "1"), new XAttribute("Code", "QDF"), new XAttribute("Name", "分部分项工程费"), new XAttribute("Total", Dec(unit.BoqTotal))),
            new XElement("UnitWorksSummaryGroup", new XAttribute("Number", "2"), new XAttribute("Code", "CSF"), new XAttribute("Name", "措施项目费"), new XAttribute("Total", Dec(unit.MeasureTotal)),
                new XElement("UnitWorksSummaryItem", new XAttribute("Number", "2.1"), new XAttribute("Code", "AQWMSGF"), new XAttribute("Name", "其中：安全生产措施费"), new XAttribute("Total", Dec(hseTotal)))),
            new XElement("UnitWorksSummaryGroup", new XAttribute("Number", "3"), new XAttribute("Code", "QTF"), new XAttribute("Name", "其他项目费"), new XAttribute("Total", Dec(unit.OtherTotal))),
            new XElement("UnitWorksSummaryItem", new XAttribute("Number", "4"), new XAttribute("Code", "SJ"), new XAttribute("Name", "增值税"), new XAttribute("Rate", Dec(project.VatRate)), new XAttribute("Total", Dec(unit.TaxTotal))),
            new XElement("UnitWorksSummaryItem", new XAttribute("Number", "5"), new XAttribute("Code", "ZZJ"), new XAttribute("Name", "工程造价"), new XAttribute("Total", Dec(unit.TotalCost)))));

        foreach (var kv in resSummaryDict.OrderBy(k => k.Key, StringComparer.OrdinalIgnoreCase))
        {
            var r = kv.Value.Sample;
            root.Add(new XElement("LabourMaterialsEquipmentsMachinesSummary",
                new XAttribute("Number", kv.Key),
                new XAttribute("Name", r.Name),
                new XAttribute("Specification", r.Spec),
                new XAttribute("Unit", r.Unit),
                new XAttribute("Quantity", Dec4(kv.Value.TotalQty)),
                new XAttribute("NoTaxOrgPrice", Dec(r.BasePrice)),
                new XAttribute("NoTaxPrice", Dec(r.MarketPrice)),
                new XAttribute("NoTaxTotal", Dec(kv.Value.TotalCost)),
                new XAttribute("Kind", MapCos4ResourceKind(r.Category)),
                new XAttribute("MainMaterial", r.Category == ResourceCategory.MainMaterial ? "true" : "false")));
        }

        if (sums.Overhead != 0m)
        {
            root.Add(new XElement("LabourMaterialsEquipmentsMachinesSummary",
                new XAttribute("Number", "GLF"),
                new XAttribute("Name", "管理费"),
                new XAttribute("Specification", ""),
                new XAttribute("Unit", "元"),
                new XAttribute("Quantity", Dec4(sums.Overhead)),
                new XAttribute("NoTaxOrgPrice", "1"),
                new XAttribute("NoTaxPrice", "1"),
                new XAttribute("NoTaxTotal", Dec(sums.Overhead)),
                new XAttribute("Kind", "15"),
                new XAttribute("MainMaterial", "false")));
        }

        return (new XDocument(new XDeclaration("1.0", "utf-8", null), root), sums);
    }

    private static XDocument BuildProjectXmlDocument(
        CostProject project,
        List<(SingleProject Single, UnitProject Unit, string FileName, decimal LaborTotal, decimal MaterialTotal, decimal MachineTotal, decimal OverheadTotal, decimal ProfitTotal)> unitEntries)
    {
        var boqTotal = project.SingleProjects.Sum(s => s.UnitProjects.Sum(u => u.BoqTotal));
        var measureTotal = project.SingleProjects.Sum(s => s.UnitProjects.Sum(u => u.MeasureTotal));
        var otherTotal = project.SingleProjects.Sum(s => s.UnitProjects.Sum(u => u.OtherTotal));
        var taxTotal = project.SingleProjects.Sum(s => s.UnitProjects.Sum(u => u.TaxTotal));
        var hseTotal = project.SingleProjects.Sum(s => s.UnitProjects.Sum(u =>
            u.MeasureItems.Where(m => m.IsNonCompetitive || m.Name.Contains("安全", StringComparison.Ordinal) || m.Name.Contains("文明", StringComparison.Ordinal)).Sum(m => m.TotalPrice)));

        var labor = unitEntries.Sum(u => u.LaborTotal);
        var material = unitEntries.Sum(u => u.MaterialTotal);
        var machine = unitEntries.Sum(u => u.MachineTotal);
        var overhead = unitEntries.Sum(u => u.OverheadTotal);
        var profit = unitEntries.Sum(u => u.ProfitTotal);

        var fileKind = project.CompilationType switch
        {
            ProjectCompilationType.BiddingControlPrice => "5",
            ProjectCompilationType.BidQuotation => "6",
            ProjectCompilationType.Budget => "3",
            ProjectCompilationType.Settlement => "7",
            ProjectCompilationType.Audit => "8",
            _ => "5"
        };

        var projRoot = new XElement("ConstructionProject",
            new XAttribute("Number", project.Code),
            new XAttribute("Name", project.Name),
            new XAttribute("ProjectCategory", "民用建筑工程"),
            new XAttribute("ProjectType", "土建与装饰工程"),
            new XAttribute("FileKind", fileKind),
            new XAttribute("ValuationModel", "1"),
            new XAttribute("TaxModel", project.TaxMode == TaxMode.General ? "1" : "2"),
            new XAttribute("ProjectArea", project.RegionName),
            new XAttribute("BulidUnit", project.OwnerUnit),
            new XAttribute("StandardName", "建设工程政府投资项目造价数据标准"),
            new XAttribute("StandardNumber", "DBJ/T 15-145-2025"),
            new XAttribute("StandardVersion", "4.00"),
            new XAttribute("Scale", Dec(project.BuildingArea)),
            new XAttribute("Unit", "m2"));

        projRoot.Add(new XElement("SystemInfo",
            new XAttribute("MakeDate1", DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture)),
            new XAttribute("MakeDate2", DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture))));

        projRoot.Add(new XElement("ConstructionInfo",
            new XElement("Option",
                new XAttribute("ResPrecision", "4"),
                new XAttribute("QuantityPrecision", "3"),
                new XAttribute("CostPrecision", "2"),
                new XAttribute("RatePrecision", "3")),
            new XElement("ProjectInfo",
                new XAttribute("CompileCompany", project.PreparingUnit),
                new XAttribute("Authorizer", project.PreparedBy),
                new XAttribute("CompileDate", DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
                new XAttribute("Total", Dec(project.TotalCost))),
            new XElement("TendereeInfo",
                new XAttribute("TendereeName", project.OwnerUnit),
                new XAttribute("TenderCompiler", project.PreparedBy),
                new XAttribute("TenderCompileDate", DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
                new XAttribute("TenderSumLimit", Dec(project.TotalCost)))));

        projRoot.Add(new XElement("SummaryOfCost",
            new XAttribute("Total", Dec(project.TotalCost)),
            new XAttribute("DivisionalAndElementalWorks", Dec(boqTotal)),
            new XAttribute("Preliminaries", Dec(measureTotal)),
            new XAttribute("CostForHSE", Dec(hseTotal)),
            new XAttribute("SundryCosts", Dec(otherTotal)),
            new XAttribute("Tax", Dec(taxTotal)),
            new XAttribute("Labor", Dec(labor)),
            new XAttribute("Material", Dec(material)),
            new XAttribute("Machine", Dec(machine)),
            new XAttribute("Overhead", Dec(overhead)),
            new XAttribute("Profit", Dec(profit))));

        var instEl = new XElement("ProjectInstallationWorkCost",
            new XAttribute("Number", project.Code),
            new XAttribute("Name", project.Name),
            new XAttribute("Total", Dec(project.TotalCost)),
            new XAttribute("Scale", Dec(project.BuildingArea)),
            new XAttribute("Unit", "m2"));

        foreach (var single in project.SingleProjects.OrderBy(s => s.SortOrder))
        {
            var secEl = new XElement("SectionalWorks",
                new XAttribute("Number", single.Code),
                new XAttribute("Name", single.Name),
                new XAttribute("Total", Dec(single.TotalCost)),
                new XAttribute("Scale", Dec(single.BuildingArea)),
                new XAttribute("Unit", "m2"));

            foreach (var entry in unitEntries.Where(x => ReferenceEquals(x.Single, single)))
            {
                var u = entry.Unit;
                secEl.Add(new XElement("UnitWorks",
                    new XAttribute("Number", u.SortOrder.ToString(CultureInfo.InvariantCulture)),
                    new XAttribute("Name", u.Name),
                    new XAttribute("ProjectType", u.Specialty),
                    new XAttribute("Total", Dec(u.BoqTotal)),
                    new XAttribute("Scale", Dec(u.BuildingArea)),
                    new XAttribute("Unit", "m2"),
                    new XAttribute("BillDataBase", project.StandardVersion == PricingStandardVersion.Gb2024 ? "工程量清单项目计量标准(2024-广东)" : "建设工程工程量清单计价规范(2013)"),
                    new XAttribute("NormDataBase", FeeTemplateFactory.IsGuangdongRegion(project.RegionName) ? "广东省房屋建筑与装饰工程综合定额(2018)" : "全国通用参考定额"),
                    new XAttribute("FileName", entry.FileName)));
            }

            instEl.Add(secEl);
        }

        instEl.Add(new XElement("Tax",
            new XAttribute("Name", "增值税"),
            new XAttribute("Code", "SJ"),
            new XAttribute("Rate", Dec(project.VatRate)),
            new XAttribute("Total", Dec(taxTotal))));

        projRoot.Add(instEl);
        return new XDocument(new XDeclaration("1.0", "utf-8", null), projRoot);
    }

    private static XElement BuildProvisionalSumsElement(UnitProject unit)
    {
        var items = unit.OtherItems.Where(o => o.Kind == OtherItemKind.ProvisionalSum).ToList();
        var el = new XElement("ProvisionalSums",
            new XAttribute("Name", "暂列金额"),
            new XAttribute("Code", "ZLF"),
            new XAttribute("Total", Dec(items.Sum(i => i.TotalPrice))));
        foreach (var i in items)
        {
            el.Add(new XElement("ProvisionalSumsItem",
                new XAttribute("Name", i.Name),
                new XAttribute("Unit", i.Unit),
                new XAttribute("Quantity", Dec4(i.Quantity)),
                new XAttribute("Price", Dec(i.UnitPrice)),
                new XAttribute("Total", Dec(i.TotalPrice))));
        }
        return el;
    }

    private static XElement BuildMainContractorElement(UnitProject unit, decimal gcfTotal)
    {
        var el = new XElement("MainContractorAttendance",
            new XAttribute("Name", "总承包服务费"),
            new XAttribute("Code", "ZCBFWF"),
            new XAttribute("Total", Dec(gcfTotal)));
        foreach (var i in unit.OtherItems.Where(o => o.Kind == OtherItemKind.GeneralContractingFee))
        {
            el.Add(new XElement("MainContractorAttendanceItem",
                new XAttribute("Name", i.Name),
                new XAttribute("Quantity", Dec4(i.Quantity)),
                new XAttribute("Total", Dec(i.TotalPrice)),
                new XAttribute("Remark", i.Remark)));
        }
        return el;
    }

    private static XElement BuildSummaryOfBasicCost(UnitAggregateSums sums, decimal total) =>
        new("SummaryOfBasicCost",
            new XAttribute("Labor", Dec(sums.Labor)),
            new XAttribute("Material", Dec(sums.Material)),
            new XAttribute("MainMaterial", Dec(sums.MainMaterial)),
            new XAttribute("Equipment", "0"),
            new XAttribute("Machine", Dec(sums.Machine)),
            new XAttribute("Overhead", Dec(sums.Overhead)),
            new XAttribute("Profit", Dec(sums.Profit)),
            new XAttribute("DivisionalAndElementalWorks", Dec(total)));

    private readonly record struct UnitAggregateSums(decimal Labor, decimal Material, decimal Machine, decimal Overhead, decimal Profit, decimal MainMaterial);

    private static UnitAggregateSums ComputeUnitResourceSums(UnitProject unit)
    {
        decimal l = 0m, m = 0m, mac = 0m, ov = 0m, pr = 0m, mm = 0m;
        foreach (var b in unit.BoqItems)
        {
            if (b.IsSectionHeader) continue;
            foreach (var q in b.QuotaItems)
            {
                l += q.LaborUnitCost * q.Quantity;
                m += q.MaterialUnitCost * q.Quantity;
                mac += q.MachineUnitCost * q.Quantity;
                ov += q.ManagementUnitCost * q.Quantity;
                pr += q.ProfitUnitCost * q.Quantity;
                mm += q.Resources.Where(r => r.Category == ResourceCategory.MainMaterial).Sum(r => r.MarketTotal);
            }
        }
        return new UnitAggregateSums(
            CostMath.RoundMoney(l),
            CostMath.RoundMoney(m),
            CostMath.RoundMoney(mac),
            CostMath.RoundMoney(ov),
            CostMath.RoundMoney(pr),
            CostMath.RoundMoney(mm));
    }

    private static string MapMeasureBaseExpression(string rawFormula, decimal approxFbfxLm)
    {
        var f = rawFormula.Trim();
        if (string.IsNullOrWhiteSpace(f)) return "FBFX_LM";
        if (f.Equals("QRG+QJX", StringComparison.OrdinalIgnoreCase)) return "FBFX_LM";
        if (f.Equals("QRG", StringComparison.OrdinalIgnoreCase)) return "FBFX_LABOR";
        if (f.Equals("QDF", StringComparison.OrdinalIgnoreCase)) return "FBFX";
        if (decimal.TryParse(f, NumberStyles.Any, CultureInfo.InvariantCulture, out var numericVal) &&
            approxFbfxLm > 0m &&
            Math.Abs(numericVal - approxFbfxLm) <= 1.00m)
        {
            return "FBFX_LM";
        }
        return f;
    }

    private static ResourceCategory MapResourceCategory(string code, string kind, bool mainMaterialFlag)
    {
        if (kind == "1" || code.StartsWith("0001001", StringComparison.OrdinalIgnoreCase))
            return ResourceCategory.Labor;
        // Kind=3 (机械调整), Kind=7 (施工机具台班); Kind=6 为混凝土/砂浆配合比半成品（属材料）
        if (kind is "3" or "7" || code.StartsWith("990", StringComparison.OrdinalIgnoreCase) || code.Equals("JXFTZ", StringComparison.OrdinalIgnoreCase))
            return ResourceCategory.Machine;
        if (mainMaterialFlag || kind is "4" or "5")
            return ResourceCategory.MainMaterial;
        return ResourceCategory.Material;
    }

    private static string MapCos4ResourceKind(ResourceCategory category) => category switch
    {
        ResourceCategory.Labor => "1",
        ResourceCategory.MainMaterial => "4",
        ResourceCategory.Machine => "7",
        _ => "2"
    };

    private static ProjectCompilationType ParseCos4CompilationType(string fileKind) => fileKind switch
    {
        "5" => ProjectCompilationType.BiddingControlPrice,
        "6" => ProjectCompilationType.BidQuotation,
        "3" => ProjectCompilationType.Budget,
        "7" => ProjectCompilationType.Settlement,
        "8" => ProjectCompilationType.Audit,
        _ => ProjectCompilationType.BiddingControlPrice
    };

    private static bool ContainsGuangdongArea(string area)
    {
        if (string.IsNullOrWhiteSpace(area)) return false;
        string[] gdCities = ["广东", "广州", "深圳", "珠海", "佛山", "东莞", "中山", "惠州", "江门", "肇庆", "汕头", "湛江", "茂名", "阳江", "韶关", "梅州", "清远", "潮州", "揭阳", "云浮", "河源", "汕尾"];
        return gdCities.Any(c => area.Contains(c, StringComparison.OrdinalIgnoreCase));
    }

    private static ZipArchiveEntry? FindZipEntry(ZipArchive zip, string? fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName)) return null;
        return zip.Entries.FirstOrDefault(e => string.Equals(e.FullName, fileName, StringComparison.OrdinalIgnoreCase))
               ?? zip.Entries.FirstOrDefault(e => string.Equals(e.Name, Path.GetFileName(fileName), StringComparison.OrdinalIgnoreCase));
    }

    private static XDocument LoadXmlEntry(ZipArchiveEntry entry)
    {
        using var stream = entry.Open();
        return XDocument.Load(stream);
    }

    private static void WriteXmlEntry(ZipArchive zip, string entryName, XDocument doc)
    {
        var entry = zip.CreateEntry(entryName, CompressionLevel.Optimal);
        using var stream = entry.Open();
        var settings = new XmlWriterSettings
        {
            Encoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
            Indent = true,
            IndentChars = "  "
        };
        using var writer = XmlWriter.Create(stream, settings);
        doc.Save(writer);
    }

    private static string SanitizeFileNameSegment(string raw)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var cleaned = new string(raw.Select(c => invalid.Contains(c) ? '_' : c).ToArray());
        return string.IsNullOrWhiteSpace(cleaned) ? "单位工程" : cleaned;
    }

    private static string Attr(XElement? el, string name) =>
        el?.Attribute(name)?.Value?.Trim() ?? string.Empty;

    private static string? NullIfEmpty(string? s) =>
        string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    private static int ParseInt(string? raw, int fallback) =>
        int.TryParse(raw?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var val) ? val : fallback;

    private static decimal ParseDec(string? raw, decimal fallback) =>
        ParseDecNullable(raw) ?? fallback;

    private static decimal ParsePositiveDec(string? raw, decimal fallback)
    {
        var parsed = ParseDecNullable(raw);
        return parsed is > 0m ? parsed.Value : fallback;
    }

    private static decimal? ParseDecNullable(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var clean = raw.Replace(",", "").Replace("%", "").Trim();
        return decimal.TryParse(clean, NumberStyles.Any, CultureInfo.InvariantCulture, out var val) ? val : null;
    }

    private static string Dec(decimal v) =>
        v.ToString("0.##", CultureInfo.InvariantCulture);

    private static string Dec4(decimal v) =>
        v.ToString("0.####", CultureInfo.InvariantCulture);
}

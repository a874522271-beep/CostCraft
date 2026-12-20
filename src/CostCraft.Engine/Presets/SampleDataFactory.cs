using CostCraft.Domain.Enums;
using CostCraft.Domain.Models;
using CostCraft.Engine.Calculation;

namespace CostCraft.Engine.Presets;

/// <summary>
/// Provides a realistic starter project and a built-in 20+ item GB reference quota catalog.
/// </summary>
public static class SampleDataFactory
{
    public static List<QuotaCatalogEntry> CreateBuiltInQuotaCatalog()
    {
        return
        [
            Q("土石方工程", "DE-A1-001", "机械挖一般土方（三类土）", "100m3", ManagementFeeBase.LaborAndMachine, 16m, 8m,
                R("RG-01", "普工", "综合", ResourceCategory.Labor, "工日", 8.20m, 110m, 128m),
                R("JX-01", "履带式单斗挖掘机", "斗容量1.0m3", ResourceCategory.Machine, "台班", 1.15m, 1150m, 1320m),
                R("JX-02", "自卸汽车", "载重量12t", ResourceCategory.Machine, "台班", 2.30m, 680m, 760m)),

            Q("土石方工程", "DE-A1-002", "夯实回填土（机械蛙式打夯）", "100m3", ManagementFeeBase.LaborAndMachine, 16m, 8m,
                R("RG-01", "普工", "综合", ResourceCategory.Labor, "工日", 14.50m, 110m, 128m),
                R("JX-03", "蛙式打夯机", "电动", ResourceCategory.Machine, "台班", 3.40m, 95m, 110m),
                R("CL-01", "自来水", "施工用水", ResourceCategory.Material, "m3", 6.50m, 4.5m, 5.2m)),

            Q("混凝土工程", "DE-A4-001", "现浇混凝土垫层（商品砼C15）", "10m3", ManagementFeeBase.LaborAndMachine, 15m, 8m,
                R("RG-02", "砼工", "综合", ResourceCategory.Labor, "工日", 7.80m, 135m, 165m),
                R("ZC-C15", "商品混凝土", "C15 非泵送", ResourceCategory.MainMaterial, "m3", 10.15m, 345m, 375m),
                R("CL-02", "草袋/养护薄膜", "辅助材料", ResourceCategory.Material, "m2", 18.0m, 2.2m, 2.5m),
                R("JX-04", "平板振动器", "1.1kW", ResourceCategory.Machine, "台班", 0.65m, 65m, 78m)),

            Q("混凝土工程", "DE-A4-002", "现浇混凝土独立基础（商品砼C30）", "10m3", ManagementFeeBase.LaborAndMachine, 15m, 8m,
                R("RG-02", "砼工", "综合", ResourceCategory.Labor, "工日", 9.60m, 135m, 165m),
                R("ZC-C30", "商品混凝土", "C30 泵送", ResourceCategory.MainMaterial, "m3", 10.15m, 395m, 435m),
                R("CL-01", "自来水", "施工用水", ResourceCategory.Material, "m3", 3.20m, 4.5m, 5.2m),
                R("JX-05", "插入式振动器", "50型", ResourceCategory.Machine, "台班", 0.90m, 55m, 68m)),

            Q("混凝土工程", "DE-A4-003", "现浇混凝土矩形柱（商品砼C35）", "10m3", ManagementFeeBase.LaborAndMachine, 15m, 8m,
                R("RG-02", "砼工", "综合", ResourceCategory.Labor, "工日", 12.40m, 135m, 165m),
                R("ZC-C35", "商品混凝土", "C35 泵送", ResourceCategory.MainMaterial, "m3", 10.15m, 415m, 460m),
                R("CL-01", "自来水", "施工用水", ResourceCategory.Material, "m3", 3.50m, 4.5m, 5.2m),
                R("JX-05", "插入式振动器", "50型", ResourceCategory.Machine, "台班", 1.25m, 55m, 68m)),

            Q("混凝土工程", "DE-A4-004", "现浇混凝土矩形梁（商品砼C30）", "10m3", ManagementFeeBase.LaborAndMachine, 15m, 8m,
                R("RG-02", "砼工", "综合", ResourceCategory.Labor, "工日", 11.80m, 135m, 165m),
                R("ZC-C30", "商品混凝土", "C30 泵送", ResourceCategory.MainMaterial, "m3", 10.15m, 395m, 435m),
                R("CL-01", "自来水", "施工用水", ResourceCategory.Material, "m3", 3.40m, 4.5m, 5.2m),
                R("JX-05", "插入式振动器", "50型", ResourceCategory.Machine, "台班", 1.10m, 55m, 68m)),

            Q("混凝土工程", "DE-A4-005", "现浇混凝土有梁板（商品砼C30）", "10m3", ManagementFeeBase.LaborAndMachine, 15m, 8m,
                R("RG-02", "砼工", "综合", ResourceCategory.Labor, "工日", 10.50m, 135m, 165m),
                R("ZC-C30", "商品混凝土", "C30 泵送", ResourceCategory.MainMaterial, "m3", 10.15m, 395m, 435m),
                R("CL-02", "养护薄膜", "塑料薄膜", ResourceCategory.Material, "m2", 35.0m, 2.2m, 2.5m),
                R("JX-04", "平板振动器", "1.1kW", ResourceCategory.Machine, "台班", 0.85m, 65m, 78m)),

            Q("钢筋工程", "DE-A4-010", "现浇构件HRB400带肋钢筋（直径12-25mm）", "t", ManagementFeeBase.LaborAndMachine, 15m, 8m,
                R("RG-03", "钢筋工", "综合", ResourceCategory.Labor, "工日", 4.65m, 145m, 178m),
                R("ZC-GJ400", "热轧带肋钢筋", "HRB400E Φ12-25", ResourceCategory.MainMaterial, "t", 1.025m, 3650m, 3920m),
                R("CL-03", "镀锌铁丝", "20#-22#", ResourceCategory.Material, "kg", 3.80m, 6.2m, 7.0m),
                R("JX-06", "钢筋切断弯曲组合机", "GJ40", ResourceCategory.Machine, "台班", 0.38m, 180m, 210m)),

            Q("钢筋工程", "DE-A4-011", "现浇构件箍筋及盘圆钢筋（Φ6-10mm）", "t", ManagementFeeBase.LaborAndMachine, 15m, 8m,
                R("RG-03", "钢筋工", "综合", ResourceCategory.Labor, "工日", 6.20m, 145m, 178m),
                R("ZC-GJ300", "热轧光圆盘条", "HPB300 Φ6-10", ResourceCategory.MainMaterial, "t", 1.03m, 3720m, 4010m),
                R("CL-03", "镀锌铁丝", "20#-22#", ResourceCategory.Material, "kg", 4.20m, 6.2m, 7.0m),
                R("JX-07", "钢筋调直机", "GT4-14", ResourceCategory.Machine, "台班", 0.45m, 130m, 155m)),

            Q("模板工程", "DE-A12-001", "现浇混凝土矩形柱复合木模板", "100m2", ManagementFeeBase.LaborAndMachine, 15m, 8m,
                R("RG-04", "木工", "模板工", ResourceCategory.Labor, "工日", 34.50m, 145m, 175m),
                R("CL-04", "覆膜木胶合板", "15mm厚摊销", ResourceCategory.Material, "m2", 26.50m, 48m, 54m),
                R("CL-05", "支撑方木及扣件摊销", "周转材", ResourceCategory.Material, "项", 1.0m, 620m, 690m),
                R("JX-08", "木工圆锯机", "MJ104", ResourceCategory.Machine, "台班", 0.75m, 85m, 98m)),

            Q("模板工程", "DE-A12-002", "现浇混凝土有梁板复合木模板", "100m2", ManagementFeeBase.LaborAndMachine, 15m, 8m,
                R("RG-04", "木工", "模板工", ResourceCategory.Labor, "工日", 29.80m, 145m, 175m),
                R("CL-04", "覆膜木胶合板", "15mm厚摊销", ResourceCategory.Material, "m2", 24.00m, 48m, 54m),
                R("CL-05", "支撑方木及扣件摊销", "周转材", ResourceCategory.Material, "项", 1.0m, 580m, 640m),
                R("JX-08", "木工圆锯机", "MJ104", ResourceCategory.Machine, "台班", 0.65m, 85m, 98m)),

            Q("砌筑工程", "DE-A3-001", "蒸压加气混凝土砌块墙（B06级 200mm厚）", "10m3", ManagementFeeBase.LaborAndMachine, 15m, 8m,
                R("RG-05", "砌筑工", "综合", ResourceCategory.Labor, "工日", 11.20m, 138m, 165m),
                R("ZC-JQK", "蒸压加气混凝土砌块", "600×200×240 B06", ResourceCategory.MainMaterial, "m3", 10.20m, 235m, 265m),
                R("CL-06", "专用干混砌筑砂浆", "DM M5.0", ResourceCategory.Material, "t", 0.85m, 290m, 325m),
                R("JX-09", "砂浆搅拌机", "200L", ResourceCategory.Machine, "台班", 0.45m, 90m, 108m)),

            Q("砌筑工程", "DE-A3-002", "实心灰砂砖填充墙（M7.5水泥砂浆）", "10m3", ManagementFeeBase.LaborAndMachine, 15m, 8m,
                R("RG-05", "砌筑工", "综合", ResourceCategory.Labor, "工日", 13.60m, 138m, 165m),
                R("ZC-HSZ", "蒸压灰砂砖", "240×115×53 MU10", ResourceCategory.MainMaterial, "千块", 5.28m, 420m, 465m),
                R("CL-07", "预拌砌筑砂浆", "M7.5", ResourceCategory.Material, "m3", 2.35m, 285m, 315m)),

            Q("屋面及防水", "DE-A7-001", "SBS改性沥青防水卷材（4mm厚 热熔）", "100m2", ManagementFeeBase.LaborAndMachine, 15m, 8m,
                R("RG-06", "防水工", "综合", ResourceCategory.Labor, "工日", 9.50m, 140m, 170m),
                R("ZC-SBS", "SBS弹性体防水卷材", "4mm I型 PY胎", ResourceCategory.MainMaterial, "m2", 108.5m, 34m, 39m),
                R("CL-08", "基层处理剂", "冷底子油", ResourceCategory.Material, "kg", 32.0m, 8.5m, 9.8m)),

            Q("装饰装修", "DE-B1-001", "水泥砂浆楼地面找平层（20mm厚 1:2.5）", "100m2", ManagementFeeBase.LaborAndMachine, 15m, 8m,
                R("RG-07", "抹灰工", "综合", ResourceCategory.Labor, "工日", 10.80m, 138m, 165m),
                R("CL-09", "干混地面砂浆", "DSM20", ResourceCategory.Material, "t", 3.65m, 285m, 315m),
                R("CL-01", "自来水", "施工用水", ResourceCategory.Material, "m3", 1.20m, 4.5m, 5.2m)),

            Q("装饰装修", "DE-B1-002", "防滑地砖楼地面（800×800抛釉砖）", "100m2", ManagementFeeBase.LaborAndMachine, 15m, 8m,
                R("RG-08", "镶贴工", "综合", ResourceCategory.Labor, "工日", 21.50m, 150m, 185m),
                R("ZC-DZ800", "全抛釉防滑地砖", "800×800 优等品", ResourceCategory.MainMaterial, "m2", 103.5m, 78m, 92m),
                R("CL-10", "瓷砖粘结剂", "C1型", ResourceCategory.Material, "kg", 450m, 1.15m, 1.35m)),

            Q("装饰装修", "DE-B2-001", "内墙一般抹灰（18mm厚 干混砂浆）", "100m2", ManagementFeeBase.LaborAndMachine, 15m, 8m,
                R("RG-07", "抹灰工", "综合", ResourceCategory.Labor, "工日", 15.60m, 138m, 165m),
                R("CL-11", "干混抹灰砂浆", "DPM15", ResourceCategory.Material, "t", 3.10m, 275m, 305m),
                R("CL-12", "耐碱玻纤网格布", "交接处加强", ResourceCategory.Material, "m2", 12.0m, 2.8m, 3.2m)),

            Q("装饰装修", "DE-B3-001", "内墙乳胶漆（腻子二遍+底漆一遍+面漆二遍）", "100m2", ManagementFeeBase.LaborAndMachine, 15m, 8m,
                R("RG-09", "油漆工", "涂料工", ResourceCategory.Labor, "工日", 9.80m, 140m, 170m),
                R("ZC-RJQ", "环保内墙乳胶漆", "净味防霉面漆", ResourceCategory.MainMaterial, "kg", 28.0m, 22m, 26.5m),
                R("CL-13", "成品耐水腻子粉", "找平腻子", ResourceCategory.Material, "kg", 165m, 1.3m, 1.55m)),

            Q("安装工程", "DE-C10-001", "室内PP-R冷热水给水管热熔安装（DN25）", "10m", ManagementFeeBase.Labor, 28m, 12m,
                R("RG-10", "管道安装工", "水暖工", ResourceCategory.Labor, "工日", 0.52m, 150m, 185m),
                R("ZC-PPR25", "PP-R给水管材", "S3.2 DN25", ResourceCategory.MainMaterial, "m", 10.20m, 11.5m, 13.8m),
                R("CL-14", "PP-R管件及管卡", "综合配套", ResourceCategory.Material, "套", 3.50m, 4.2m, 5.0m),
                R("JX-10", "塑料管热熔器", "Φ20-63", ResourceCategory.Machine, "台班", 0.08m, 45m, 55m)),

            Q("安装工程", "DE-C10-002", "室内UPVC排水管粘接安装（DN110）", "10m", ManagementFeeBase.Labor, 28m, 12m,
                R("RG-10", "管道安装工", "水暖工", ResourceCategory.Labor, "工日", 0.65m, 150m, 185m),
                R("ZC-PVC110", "UPVC实壁排水管", "DN110", ResourceCategory.MainMaterial, "m", 10.20m, 24.0m, 27.5m),
                R("CL-15", "UPVC管件及胶粘剂", "综合配套", ResourceCategory.Material, "套", 2.80m, 12.0m, 14.2m))
        ];
    }

    public static CostProject CreateSampleProject()
    {
        var catalog = CreateBuiltInQuotaCatalog().ToDictionary(c => c.Code);

        var project = new CostProject
        {
            Code = "GC-2026-001",
            Name = "示范工程：1#综合楼土建及安装工程",
            StandardName = "GB/T 50500-2024 建设工程工程量清单计价标准",
            StandardVersion = PricingStandardVersion.Gb2024,
            TaxMode = TaxMode.General,
            VatRate = 9m,
            BuildingArea = 3500m,
            PreparedBy = "张工（一级造价师）"
        };

        var single = new SingleProject
        {
            Code = "DX-01",
            Name = "1#办公综合楼",
            SortOrder = 1,
            BuildingArea = 3500m
        };

        var civilUnit = new UnitProject
        {
            Code = "DW-01",
            Name = "建筑与装饰工程",
            Specialty = "土建工程",
            SortOrder = 1,
            BuildingArea = 3500m,
            FeeProgramRows = FeeTemplateFactory.CreateStandardFeeProgram(TaxMode.General, PricingStandardVersion.Gb2024, 9m),
            BoqItems =
            [
                Section(1, "0101", "第一部分 土石方与基础工程"),
                Boq(2, "010101002001", "挖一般土方", "1.土壤类别:三类土\n2.挖土深度:3.2m内\n3.弃土运距:场内5km", "m3", 1250m,
                    QuotaConverter.CreateQuotaFromCatalog(catalog["DE-A1-001"], 12.50m)),
                Boq(3, "010501001001", "混凝土垫层", "1.混凝土种类:商品混凝土\n2.混凝土强度等级:C15\n3.垫层厚度:100mm", "m3", 85m,
                    QuotaConverter.CreateQuotaFromCatalog(catalog["DE-A4-001"], 8.50m)),
                Boq(4, "010501003001", "独立基础", "1.混凝土种类:商品混凝土\n2.混凝土强度等级:C30泵送", "m3", 210m,
                    QuotaConverter.CreateQuotaFromCatalog(catalog["DE-A4-002"], 21.00m)),

                Section(5, "0105", "第二部分 主体结构与砌筑工程"),
                Boq(6, "010502001001", "矩形柱", "1.混凝土种类:商品混凝土\n2.混凝土强度等级:C35泵送\n3.截面尺寸:600×600", "m3", 165m,
                    QuotaConverter.CreateQuotaFromCatalog(catalog["DE-A4-003"], 16.50m)),
                Boq(7, "010505001001", "有梁板", "1.混凝土种类:商品混凝土\n2.混凝土强度等级:C30泵送\n3.板厚:120mm", "m3", 420m,
                    QuotaConverter.CreateQuotaFromCatalog(catalog["DE-A4-005"], 42.00m)),
                Boq(8, "010515001001", "现浇构件钢筋", "1.钢筋种类、规格:HRB400E Φ12-25", "t", 92.5m,
                    QuotaConverter.CreateQuotaFromCatalog(catalog["DE-A4-010"], 92.5m)),
                Boq(9, "010401006001", "砌块墙", "1.砌块品种:蒸压加气混凝土砌块 B06\n2.墙体厚度:200mm\n3.砂浆:DM M5.0", "m3", 380m,
                    QuotaConverter.CreateQuotaFromCatalog(catalog["DE-A3-001"], 38.0m)),

                Section(10, "0111", "第三部分 装饰装修工程"),
                Boq(11, "011102001001", "块料楼地面", "1.找平层:20mm厚DSM20干混砂浆\n2.面层:800×800防滑抛釉地砖", "m2", 1850m,
                    QuotaConverter.CreateQuotaFromCatalog(catalog["DE-B1-001"], 18.50m),
                    QuotaConverter.CreateQuotaFromCatalog(catalog["DE-B1-002"], 18.50m)),
                Boq(12, "011407001001", "墙面喷刷涂料", "1.基层:18mm厚DPM15抹灰+二遍耐水腻子\n2.面层:环保乳胶漆一底两面", "m2", 3200m,
                    QuotaConverter.CreateQuotaFromCatalog(catalog["DE-B2-001"], 32.0m),
                    QuotaConverter.CreateQuotaFromCatalog(catalog["DE-B3-001"], 32.0m))
            ],
            MeasureItems =
            [
                new MeasureItem
                {
                    SortOrder = 1,
                    Code = "011702001001",
                    Name = "混凝土模板及支架（柱、梁、板）",
                    MeasureKind = MeasureKind.UnitPrice,
                    Unit = "m2",
                    Quantity = 2850m,
                    UnitPrice = 68.50m,
                    Remark = "单价措施按接触面积计取"
                },
                new MeasureItem
                {
                    SortOrder = 2,
                    Code = "011701001001",
                    Name = "综合脚手架",
                    MeasureKind = MeasureKind.UnitPrice,
                    Unit = "m2",
                    Quantity = 3500m,
                    UnitPrice = 32.00m,
                    Remark = "按建筑面积计取"
                },
                new MeasureItem
                {
                    SortOrder = 3,
                    Code = "CS-AQWM",
                    Name = "安全文明施工费（不可竞争费）",
                    MeasureKind = MeasureKind.LumpSum,
                    CalculationBaseExpression = "FBFX_LM",
                    Rate = 12.50m,
                    IsNonCompetitive = true,
                    Remark = "按分部分项人工+机械费为基数"
                },
                new MeasureItem
                {
                    SortOrder = 4,
                    Code = "CS-YJDX",
                    Name = "夜间施工及二次搬运费",
                    MeasureKind = MeasureKind.LumpSum,
                    CalculationBaseExpression = "FBFX_LABOR",
                    Rate = 3.20m,
                    IsNonCompetitive = false,
                    Remark = "按分部分项人工费为基数"
                }
            ],
            OtherItems =
            [
                new OtherItem
                {
                    SortOrder = 1,
                    Code = "QT-01",
                    Name = "暂列金额（不可预见及变更预留）",
                    Kind = OtherItemKind.ProvisionalSum,
                    Unit = "项",
                    Quantity = 1m,
                    UnitPrice = 120000m,
                    Remark = "由招标人掌握使用"
                },
                new OtherItem
                {
                    SortOrder = 2,
                    Code = "QT-02",
                    Name = "智能化弱电工程专业暂估价",
                    Kind = OtherItemKind.ProvisionalEstimate,
                    Unit = "项",
                    Quantity = 1m,
                    UnitPrice = 85000m,
                    Remark = "专业分包暂估价"
                },
                new OtherItem
                {
                    SortOrder = 3,
                    Code = "QT-03",
                    Name = "材料及工程设备暂估价",
                    Kind = OtherItemKind.ProvisionalEstimate,
                    Unit = "项",
                    Quantity = 1m,
                    UnitPrice = 0m,
                    Remark = "未计价材料及工程设备暂估单价合价"
                },
                new OtherItem
                {
                    SortOrder = 4,
                    Code = "QT-04",
                    Name = "计日工",
                    Kind = OtherItemKind.Daywork,
                    Unit = "项",
                    Quantity = 1m,
                    UnitPrice = 0m,
                    Remark = "零星人工、材料、机械台班计日工"
                },
                new OtherItem
                {
                    SortOrder = 5,
                    Code = "QT-05",
                    Name = "总承包服务费",
                    Kind = OtherItemKind.GeneralContractingFee,
                    Unit = "项",
                    Quantity = 1m,
                    UnitPrice = 0m,
                    Remark = "配合协调发包人分包工程及保管材料费"
                }
            ]
        };

        var mepUnit = new UnitProject
        {
            Code = "DW-02",
            Name = "给排水安装工程",
            Specialty = "安装工程",
            SortOrder = 2,
            BuildingArea = 3500m,
            FeeProgramRows = FeeTemplateFactory.CreateStandardFeeProgram(TaxMode.General, PricingStandardVersion.Gb2024, 9m),
            OtherItems = OtherItemsTemplateFactory.CreateStandardOtherItems(),
            BoqItems =
            [
                Section(1, "0310", "第一部分 室内给排水管道"),
                Boq(2, "031001006001", "塑料给水管（PP-R DN25）", "1.安装部位:室内\n2.材质规格:PP-R S3.2 DN25\n3.连接方式:热熔连接", "m", 680m,
                    QuotaConverter.CreateQuotaFromCatalog(catalog["DE-C10-001"], 68.0m)),
                Boq(3, "031001007001", "塑料排水管（UPVC DN110）", "1.安装部位:室内立管及横支管\n2.材质规格:UPVC DN110\n3.连接方式:胶粘连接", "m", 420m,
                    QuotaConverter.CreateQuotaFromCatalog(catalog["DE-C10-002"], 42.0m))
            ],
            MeasureItems =
            [
                new MeasureItem
                {
                    SortOrder = 1,
                    Code = "CS-AQWM-AZ",
                    Name = "安全文明施工费（不可竞争费）",
                    MeasureKind = MeasureKind.LumpSum,
                    CalculationBaseExpression = "FBFX_LABOR",
                    Rate = 11.20m,
                    IsNonCompetitive = true,
                    Remark = "安装工程按人工费基数计取"
                }
            ]
        };

        single.UnitProjects.Add(civilUnit);
        single.UnitProjects.Add(mepUnit);
        project.SingleProjects.Add(single);

        PricingEngine.RecalculateProject(project);
        return project;
    }

    private static BoqItem Section(int sort, string code, string name) => new()
    {
        SortOrder = sort,
        IsSectionHeader = true,
        Code = code,
        Name = name,
        Unit = string.Empty,
        Quantity = 0m
    };

    private static BoqItem Boq(int sort, string code, string name, string feature, string unit, decimal qty, params QuotaItem[] quotas) => new()
    {
        SortOrder = sort,
        IsSectionHeader = false,
        Code = code,
        Name = name,
        FeatureDescription = feature,
        Unit = unit,
        Quantity = qty,
        QuotaItems = quotas.ToList()
    };

    private static QuotaCatalogEntry Q(
        string specialty,
        string code,
        string name,
        string unit,
        ManagementFeeBase feeBase,
        decimal mgmtRate,
        decimal profitRate,
        params QuotaCatalogResource[] resources) => new()
    {
        LibraryName = "通用参考定额库 (2024)",
        Specialty = specialty,
        Code = code,
        Name = name,
        Unit = unit,
        ManagementFeeBase = feeBase,
        DefaultManagementRate = mgmtRate,
        DefaultProfitRate = profitRate,
        DefaultRiskRate = 0m,
        Resources = resources.ToList()
    };

    private static QuotaCatalogResource R(
        string code,
        string name,
        string spec,
        ResourceCategory category,
        string unit,
        decimal consumption,
        decimal basePrice,
        decimal marketPrice) => new()
    {
        ResourceCode = code,
        Name = name,
        Spec = spec,
        Category = category,
        Unit = unit,
        Consumption = consumption,
        BasePrice = basePrice,
        MarketPrice = marketPrice
    };
}

# CostCraft 工程造价计价软件 — 系统架构与技术说明

CostCraft 是一款参考广联达 GCCP 7.0 交互模型与 GB/T 50500 清单计价规范设计的 Windows 桌面工程造价计价软件（C# + .NET 8 + WPF）。

---

## 1. 分层架构

| 项目 | 职责 | 关键技术 |
| :--- | :--- | :--- |
| `CostCraft.Domain` | 领域实体模型、枚举与高精度 `decimal` 修约规则 | `decimal` (`MidpointRounding.AwayFromZero`) |
| `CostCraft.Engine` | 递归下降公式解析器、DAG 实时计价引擎、定额换算器、GB 标准取费模板与内置定额库 | `FormulaEvaluator`, `PricingEngine`, `QuotaConverter` |
| `CostCraft.Persistence` | 单文件 `.cost` SQLite 工程读写、本地 `quotas.db` 定额库管理、Excel 双向导入导出 | `Microsoft.Data.Sqlite`, `ClosedXML` |
| `CostCraft.App` | GCCP 风格桌面端 UI（工程树、分部分项、措施、其他、人材机调差、费用程序、定额库、Undo/Redo） | `WPF`, `CommunityToolkit.Mvvm` |
| `CostCraft.Tests` | 公式引擎、算价精度、税率切换、SQLite 往返、Excel 报表与导入测试 | `xUnit` |

---

## 2. 工程模型与算价链路

```text
CostProject（建设项目）
 └── SingleProject（单项工程）
      └── UnitProject（单位工程）
           ├── 分部分项工程 (BoqItem -> QuotaItem -> QuotaResourceLine)
           ├── 措施项目 (MeasureItem：单价措施 / 总价措施表达式)
           ├── 其他项目 (OtherItem：暂列金额 / 暂估价 / 计日工 / 总包服务费)
           ├── 取费程序表 (FeeProgramRow：DAG 拓扑公式求值 -> 规费 / 税前造价 / 增值税 / 总造价)
           └── 人材机汇总表 (ResourceSummaryRow：支持市场单价批量调差联动)
```

### 2.1 内置取费公式变量
- `FBFX`：分部分项工程费合价
- `FBFX_LABOR` / `FBFX_MATERIAL` / `FBFX_MACHINE` / `FBFX_LM`（人工+机械）
- `CSXM` / `CS_UNIT` / `CS_LUMP`：措施项目合价 / 单价措施 / 总价措施
- `QTXM`：其他项目费合价
- `RATE`：当前取费行费率（百分数，如 `9` 表示 `9%`）；`RATE_DEC` = `RATE / 100`
- 前置费用行代号（默认 `F1` ~ `F7`），支持任意顺序编排，引擎自动基于 Kahn 算法执行 DAG 拓扑求值并检测循环引用。

---

## 3. 单文件 `.cost` SQLite 存储结构
工程文件（`.cost`）本质为单个 SQLite 数据库，包含以下核心表：
- `meta_info`（版本元信息）
- `projects` / `single_projects` / `unit_projects`
- `boq_items` / `quota_items` / `quota_resources`
- `measure_items` / `other_items` / `fee_program_rows`

所有数值字段以高精度十进制字符串保存，杜绝二进制浮点误差。

---

## 4. 后续向 GCCP 7.0 全功能演进方向
1. **多省市规则包**：将不同省份费用程序、不可竞争费率、人工费动态调整系数封装为独立 JSON/SQLite 规则包。
2. **电子招投标 XML 接口**：支持各省市公共资源交易中心电子标 `.xml` / `.zbs` 数据导入导出。
3. **造价对比审核（Diff）**：对比招标控制价 vs 投标报价、施工预算 vs 竣工结算的量差/价差/单价异常项。
4. **AI 智能组价**：结合清单项目特征文本向量检索定额库，自动推荐定额子目并检查漏项错项。

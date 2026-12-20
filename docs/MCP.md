# CostCraft MCP 通信与智能套定额接口说明

CostCraft 内置了符合 **Model Context Protocol (MCP)** 标准的本地通信架构，使 AI 助手能够直接读取当前打开工程的清单列表与项目特征、检索 13/24 清单规范与定额库，并在桌面端实时完成套定额、定额换算、补充定额与市场价调差。

---

## 1. 通信架构

```text
Antigravity / AI Agent
   │  MCP JSON-RPC 2.0 (Stdio)
   ▼
CostCraft.Mcp.exe  (src\CostCraft.Mcp)
   ├── 直连 SQLite：data\boq_standards.db (13/24清单) 与 %LocalAppData%\CostCraft\quotas.db (定额库)
   └── 回环 HTTP JSON (http://127.0.0.1:18642/)
         │
         ▼
   McpBridgeServer (内嵌于 CostCraft.App.exe 桌面端)
   └── Dispatcher.Invoke -> MainViewModel + UndoRedo(Ctrl+Z可撤销) + 界面实时重算刷新
```

---

## 2. 配置示例

请在 MCP 客户端中按实际安装路径配置以下内容。

```json
"costcraft": {
  "command": "D:\\CostCraft\\src\\CostCraft.Mcp\\bin\\Release\\net8.0\\CostCraft.Mcp.exe",
  "args": []
}
```

> 新开对话或重新加载 MCP 客户端配置后，Agent 即可直接调用 `costcraft_*` 系列工具。

---

## 3. MCP 工具列表（共 17 个）

| 工具名 | 用途 | 需桌面端运行 |
| :--- | :--- | :---: |
| `costcraft_health` | 检查桌面端连接状态、当前工程、计价标准、税制及未套价清单数 | 是 |
| `costcraft_get_project_summary` | 获取单项/单位工程结构树及各专业造价汇总指标 | 是 |
| `costcraft_list_boq_items` | 列出清单子目（支持 `onlyUnpriced=true` 仅筛选未套价清单） | 是 |
| `costcraft_get_boq_detail` | 查看单条清单的完整特征、综合单价组成及定额/工料机明细 | 是 |
| `costcraft_search_boq_standards` | 检索本地 `24清单` / `13清单` 标准库（编码/名称/特征/计算规则） | 否 |
| `costcraft_search_quotas` | 检索本地 `quotas.db` 定额库（含人工/材料/机械消耗量） | 否 |
| `costcraft_upsert_quota_catalog` | 向本地 `quotas.db` 新增或更新企业/补充定额条目 | 否（开着则刷新UI） |
| `costcraft_add_boq_item` | 向当前单位工程插入 13/24 标准清单（自动12位顺序编码）或补充清单 | 是 |
| `costcraft_apply_quota` | 为指定清单套用一条定额（支持省略工程量时按定额单位自动换算） | 是 |
| `costcraft_batch_apply_quotas` | **批量套用定额**（一次撤销点 + 一次全工程实时重算） | 是 |
| `costcraft_add_supplementary_quota` | 为清单直接新增补充定额（并可选同步写入 `quotas.db`） | 是 |
| `costcraft_convert_quota` | 对已套定额执行人工/材料/机械系数乘算或主材/混凝土标号替换 | 是 |
| `costcraft_remove_quota` | 移除某条定额或清空目标清单下全部定额 | 是 |
| `costcraft_update_resource_price` | 按工料机编码批量调差市场单价并实时重算总造价 | 是 |
| `costcraft_save_or_export` | 保存 `.cost` 工程文件、导入/导出 GB/T 50500 XML 接口，或导出 6 表 Excel 报表 | 是 |
| `costcraft_audit_xml` | 自动审核外部造价 XML（算术勾稽、编码查重、13/24对标、漏项、不平衡报价及两版对比） | 否 |
| `costcraft_import_excel_pricing` | 导入结构化 Excel 计价表，可选另存为工程文件 | 是 |

---

## 4. 典型 AI 自动套定额工作流

1. 打开桌面端 **CostCraft 工程造价计价软件**（底部状态栏显示绿色 `MCP: 已就绪 (http://127.0.0.1:18642)`）。
2. 对 AI 说：“**帮我检查当前工程未套定额的清单，并自动匹配套用定额**”。
3. AI 自动执行：
   * `costcraft_list_boq_items(onlyUnpriced=true)` 读取待组价清单与项目特征；
   * `costcraft_search_quotas(...)` 检索匹配定额编号；
   * `costcraft_batch_apply_quotas(...)` 批量套入桌面端；
   * 如需混凝土标号换算（例如项目特征要求 C35 而参考定额是 C30），调用 `costcraft_convert_quota` 替换主材标号并生成 `[换: ...]` 备注；
   * 桌面端界面瞬间刷新综合单价、规费、税金与项目总造价；如果不满意，在软件中按 `Ctrl+Z` 即可一键撤销！

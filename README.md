# CostCraft 工程造价计价软件

CostCraft 是使用 C#、.NET 8 和 WPF 开发的 Windows 桌面计价工具。输入已有工程量或从计价表导入后，可以套用定额、调整人材机单价、计算费用并导出报表。

## 功能

- 管理单项工程、单位工程、分部和清单，保存及读取本地 `.cost` 文件。
- 支持清单组价、定额换算、工料机汇总、措施与其他项目费用、计价标准转换和造价审核。
- 导入 Excel 清单、定额与结构化计价工作簿，导出 Excel 报表，处理 XML 和 COS4 计价文件。
- 通过本地 [MCP 服务](docs/MCP.md) 调用计价工具。项目结构见[系统架构](docs/ARCHITECTURE.md)。

## 在 Windows 上运行

安装 .NET 8 SDK，在包含 `CostCraft.sln` 的目录中打开 PowerShell，执行以下命令。首次构建需要还原 NuGet 依赖。

```powershell
dotnet build CostCraft.sln -c Release
.\run.ps1
```

## 本地数据

源码包不含实际工程文件、标准清单库或定额库。两个数据库均按需复制。要启用对应的完整查询功能，请在构建前将自行准备的数据库放在以下位置。

| 路径 | 用途 |
| --- | --- |
| `data/boq_standards.db` | 2013 和 2024 清单查询 |
| `data/guangdong_2018_quotas.db` | 广东 2018 定额查询 |

`tools/` 中的数据整理脚本使用示例路径。运行前请核对输入资料、输出目录与 Python 依赖。

## 工程文件与测试

打开其他版本创建的工程时，本版仅读取计价内容。若原文件含额外的数据表或扩展信息，请用“另存为”保存到新文件，继续保留原工程。

以下测试使用本地生成的示例数据，检查结构化计价表导入和工程文件保护。

```powershell
dotnet test CostCraft.sln -c Release --filter "FullyQualifiedName~ImportPricingWorkbook|FullyQualifiedName~SaveRefusesExtendedProject"
```

运行 `.\build.ps1` 可构建并执行全部测试。部分集成测试需要上述两个本地数据库。

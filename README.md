# SOLIDWORKS MCP Server (`solidworks-mcp`)

> **Zero-dependency Model Context Protocol (MCP) server for SOLIDWORKS (2022–2025)** — powered by early-bound C# `.NET Primary Interop Assemblies` (`SolidWorks.Interop.sldworks.dll`) for fast, rock-solid 3D parametric modeling, injection-molding DFM automation, assembly inspection, STEP/STL exchange, and live C# CAD scripting directly from AI agents (Antigravity, Claude Desktop, Cursor, etc.).

[![MCP Protocol](https://img.shields.io/badge/MCP-2024--11--05%20%7C%202025--03--26-blue)](https://modelcontextprotocol.io)
[![Node.js](https://img.shields.io/badge/Node.js-%3E%3D18.0-339933?logo=node.js&logoColor=white)](https://nodejs.org)
[![SOLIDWORKS](https://img.shields.io/badge/SOLIDWORKS-2025%20COM%20Interop-E2231A)](https://www.solidworks.com)
[![Dependencies](https://img.shields.io/badge/npm%20dependencies-0-brightgreen)](#-核心特性)
[![License: MIT](https://img.shields.io/badge/License-MIT-yellow.svg)](LICENSE)

---

## 核心特性

- **零外部 npm 依赖**：纯 Node.js ESM 实现完整 MCP JSON-RPC 2.0 Stdio 运行时，克隆即用，无需 `npm install`。
- **原生 C# 早期绑定 COM 桥接（秒级缓存）**：直接加载 SOLIDWORKS 官方 `SolidWorks.Interop.sldworks.dll` / `swconst.dll` 并编译缓存 `SwMcpBridge_v1.dll`，彻底规避 PowerShell 晚绑定常见的 `TYPE_E_ELEMENTNOTFOUND (0x8002802B)` 错误。
- **全语言界面兼容**：通过特征树 `RefPlane` 索引自动定位标准基准面，完美兼容**简体中文版**（前视/上视/右视基准面）与**英文版**（Front/Top/Right Plane）SOLIDWORKS。
- **毫米/角度友好接口**：MCP 工具统一使用 `mm` / `deg`，底层自动完成 SOLIDWORKS API 的 SI 国际单位（米 / 弧度）转换。
- **支持动态编译执行 C# (`.cs`) 复杂建模脚本**：除传统 `.swp` VBA 宏外，`run_macro` 工具支持直接运行原生 `.cs` SOLIDWORKS API 脚本，一键生成多特征注塑拔模外壳、加强筋、止口、滑块开孔与工程实体。
- **ECAD ↔ MCAD 协同就绪**：支持直接导入 Altium Designer / KiCad 导出的 `.STEP/.STP` 3D 电路板，并一键导出 `.STEP` / `.STL` / `.IGES` / `.DXF` / `.PDF` 及高清视口预览图；可与兄弟仓库 [**`altium-designer-mcp`**](https://github.com/luckboy0214-tech/altium-designer-mcp) 无缝联动实现机电一体化设计。

---

## 实战案例展示：AI 驱动的注塑 DFM 安规充电宝 3D 外壳

以下三视图均由 AI 通过本 MCP 服务（调用 [`examples/PowerBankDfmDraftBuilder.cs`](examples/PowerBankDfmDraftBuilder.cs)）在 **SOLIDWORKS 2025 SP0.0** 中全自动一次性建模并导出，满足 **GB 31241-2022 / GB 4943.1-2022** 安规与注塑模具 DFM 规范（前模型腔向外拔模 `1.0°`、后模型芯/内腔/防火隔热筋/防缩水底筋/M2 螺钉柱/行位端口孔全部向内拔模 `1.5°`）：

| 等轴测内部结构 | 端面端口（可见两侧 `1.0°` 外拔模） | 俯视内腔（可见 `1.5°` 同心拔模锥度） |
| :---: | :---: | :---: |
| ![等轴测视图](docs/images/PowerBank_DFM_iso.png) | ![端口端面视图](docs/images/PowerBank_DFM_ports.png) | ![俯视图](docs/images/PowerBank_DFM_top.png) |

---

## 系统架构

```mermaid
flowchart LR
    A["AI Client<br/>(Antigravity / Claude / Cursor)"] <-->|"JSON-RPC 2.0<br/>Stdio"| B["server.mjs<br/>(Zero-Dep MCP Server)"]
    B -->|"UTF-8 JSON<br/>Request File"| C["scripts/sw_com.ps1<br/>(PowerShell Launcher)"]
    C -->|"Cached DLL<br/>(&lt;50ms)"| D["scripts/SwBridge.cs<br/>(Early-Bound C# Interop)"]
    D -->|"COM QueryInterface<br/>ISldWorks / IModelDoc2"| E["SOLIDWORKS 2025<br/>(SLDWORKS.exe)"]
```

更深入的 COM 早期绑定原理、缓存机制与多语言基准面解析见 [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md)。

---

## 环境要求

- **操作系统**：Windows 10 / 11 (64-bit)
- **CAD 软件**：SOLIDWORKS 2025（含安装目录自带的 `SolidWorks.Interop.sldworks.dll` 与 `SolidWorks.Interop.swconst.dll`；兼容 2022–2025 版本）
- **运行时**：Node.js `>= 18.0.0`（推荐 Node.js 20 / 22 / 24）+ Windows 自带 PowerShell 5.1 (.NET Framework 4.x)

---

## 快速开始

### 1. 克隆仓库

```bash
git clone https://github.com/luckboy0214-tech/solidworks-mcp.git
cd solidworks-mcp
```

### 2. 本地自检（验证 MCP 协议握手与环境路径）

```powershell
npm run verify
# 或
node verify.mjs
```

输出 `SOLIDWORKS MCP verification PASSED!` 且 `toolCount: 14` 即表示就绪。

### 3. 接入 AI 客户端

#### Antigravity (`~/.gemini/config/mcp_config.json`)

```json
{
  "mcpServers": {
    "solidworks-mcp": {
      "command": "node",
      "args": [
        "C:\\path\\to\\solidworks-mcp\\server.mjs"
      ],
      "env": {
        "SOLIDWORKS_DIR": "D:\\SOLIDWORKS Corp\\SOLIDWORKS",
        "SOLIDWORKS_EXE": "D:\\SOLIDWORKS Corp\\SOLIDWORKS\\SLDWORKS.exe"
      }
    }
  }
}
```

> **路径自动探测**：如果未设置 `SOLIDWORKS_DIR`，服务会自动依次探测 `C:\Program Files\SOLIDWORKS Corp\SOLIDWORKS`、`D:\SOLIDWORKS Corp\SOLIDWORKS` 和 `E:\SOLIDWORKS Corp\SOLIDWORKS`。

#### Claude Desktop (`%APPDATA%\Claude\claude_desktop_config.json`) / Cursor (`.cursor/mcp.json`)

使用与上方完全相同的 `mcpServers` JSON 结构（参见 [`mcp_config.example.json`](mcp_config.example.json)），保存后重启客户端即可。

---

## 工具列表（14 个 Tools + 1 个 Resource）

| # | 工具名 | 模式 | 说明 |
|---:|---|---|---|
| 1 | `solidworks_status` | 离线/实时 | 检查 `SLDWORKS.exe`、类型库、运行进程、COM 连接、版本号及当前活动文档 |
| 2 | `launch_solidworks` | 实时 | 启动 SOLIDWORKS 2025 并等待 COM 接口就绪 |
| 3 | `list_cad_files` | 离线 | 递归扫描目录下的 `.SLDPRT` / `.SLDASM` / `.SLDDRW` / `.STEP` / `.STL` / `.IGES` / `.DXF` / `.swp` |
| 4 | `open_cad_document` | 实时 COM | 打开原生 SOLIDWORKS 文档或直接导入 `.STEP` / `.STP` / `.IGES` / `.STL` / `.X_T` |
| 5 | `new_document` | 实时 COM | 使用默认模板（或指定 `.prtdot`/`.asmdot`/`.drwdot`）新建零件、装配体或工程图 |
| 6 | `get_active_model_info` | 实时 COM | 读取活动文档的配置、3D 包围盒 (`mm`)、质量属性（质量/体积/表面积/质心）与特征树 |
| 7 | `list_dimensions` | 实时 COM | 枚举当前模型的所有驱动/显示尺寸（返回 `FullName` 如 `D1@草图1` 及 `mm`/`deg` 数值） |
| 8 | `set_dimension` | 实时 COM | 按 `FullName` 修改参数化尺寸并自动 `EditRebuild3()` 重建模型 |
| 9 | `create_box_part` | 实时 COM | 参数化新建长方体/基板零件（支持 `front` / `top` / `right` 基准面与直接保存） |
| 10 | `create_cylinder_part` | 实时 COM | 参数化新建实心圆柱或空心套筒/定位柱零件 |
| 11 | `export_model` | 实时 COM | 导出 `.STEP` / `.STL` / `.IGES` / `.DXF` / `.PDF` / `.X_T` 或高清视口截图 (`.PNG`/`.BMP`) |
| 12 | `list_assembly_components` | 实时 COM | 遍历当前 `.SLDASM` 装配体的所有子零部件、路径、配置与压缩状态 |
| 13 | `save_document` | 实时 COM | 可选重建并保存当前文档（或另存为新路径） |
| 14 | `run_macro` | 实时 COM | 运行 `.swp`/`.swb`/`.dll` VBA 宏，或**动态编译并执行原生 `.cs` C# SOLIDWORKS API 建模脚本** |

- **MCP Resource**：`solidworks://status` — 返回当前 SOLIDWORKS 2025 会话的实时 JSON 状态。

---

## 进阶用法：通过 `run_macro` 运行复杂 C# 参数化建模脚本

当需要构建包含拔模、抽壳、圆角、加强筋、滑块开孔的多特征复杂结构时，可直接让 AI 编写 `.cs` 脚本并通过 `run_macro` 在 SOLIDWORKS 2025 中实时执行：

```csharp
using SolidWorks.Interop.sldworks;

namespace MyCadScripts
{
    public static class CustomPartBuilder
    {
        public static string Build(ISldWorks sw)
        {
            // 直接调用原生 SOLIDWORKS .NET Interop API
            return "{\"ok\":true,\"message\":\"Built successfully\"}";
        }
    }
}
```

然后向 AI 下达指令：
> 调用 `solidworks-mcp` 的 `run_macro`，执行 `examples\PowerBankDfmDraftBuilder.cs` 中的 `PowerBankDfmCad.InjectionDraftPowerBankBuilder.Build`。

---

## 内置通用 Agent Skill（`solidworks-cad-workflow`）

本仓库内置了一套适用于**任意机械/结构项目**的通用工作流 Skill：[`skills/solidworks-cad-workflow/`](skills/solidworks-cad-workflow/SKILL.md)，让 AI 像资深结构工程师一样工作：

- **分步骤边聊边确认**：调用前按轮次确认外形尺寸、制造工艺（注塑拔模 / 3D 打印 / CNC / 钣金）与安规要求，绝不瞎猜参数，也不一次性甩长表单；
- **内置 DFM 工艺速查表**：[`references/dfm-manufacturing-rules.md`](skills/solidworks-cad-workflow/references/dfm-manufacturing-rules.md)（注塑 `1°/1.5°` 拔模、筋厚比、M1.6–M3 自攻底孔表、3D 打印与 CNC 公差）；
- **内置 C# Interop 稳健范式**：[`references/sw-api-patterns.md`](skills/solidworks-cad-workflow/references/sw-api-patterns.md) + 建模后强制几何与多视角视觉双质检。

**安装 Skill 到全局（跨所有项目通用）**：将 `skills/solidworks-cad-workflow/` 复制到 `~/.agents/skills/`（或项目内 `.agents/skills/`）即可被 Antigravity / Claude Code / Codex / Cursor 等 Agent 自动识别。

---

## 目录结构

```text
solidworks-mcp/
├── server.mjs                          # MCP Stdio 服务入口（14 工具 + 1 资源）
├── lib/
│   └── mcp-stdio.mjs                   # 零依赖 MCP JSON-RPC 2.0 运行时
├── scripts/
│   ├── sw_com.ps1                      # PowerShell COM 启动器（自动编译缓存 DLL + .cs 脚本引擎）
│   └── SwBridge.cs                     # 原生 C# 早期绑定 SOLIDWORKS Interop 桥接实现
├── skills/
│   └── solidworks-cad-workflow/        # 通用三维结构设计与 DFM 建模 Agent Skill
│       ├── SKILL.md
│       └── references/
│           ├── dfm-manufacturing-rules.md
│           └── sw-api-patterns.md
├── examples/
│   └── PowerBankDfmDraftBuilder.cs     # 10,000mAh 安规充电宝注塑 DFM（1.0°/1.5°拔模）完整建模脚本
├── docs/
│   ├── ARCHITECTURE.md                 # 架构与 COM 早期绑定技术详解
│   └── images/                         # SOLIDWORKS 2025 实测渲染预览图
├── verify.mjs                          # 端到端 MCP 协议自动化测试脚本
├── mcp_config.example.json             # 客户端配置模板
├── package.json
└── LICENSE
```

---

## 常见问题排查

1. **提示 `SOLIDWORKS is not running` 或 `comConnected: false`（但软件明明已打开）**
   - Windows COM 的 Running Object Table (ROT) 受 UAC 权限隔离：**AI 客户端与 SOLIDWORKS 2025 必须处于同一权限级别**（建议均以普通用户权限启动，不要一个管理员、一个普通用户）。
2. **首次启动 SOLIDWORKS 耗时较长**
   - SOLIDWORKS 冷启动加载插件通常需要 20–45 秒。建议在 `launch_solidworks` 中将 `waitSeconds` 设为 `40`–`60`，或提前手动打开 SOLIDWORKS 主界面。
3. **找不到默认零件模板 (`.prtdot`)**
   - 在 SOLIDWORKS 菜单 `选项 → 系统选项 → 默认模板` 中确认已配置零件/装配体/工程图模板路径，或在 `new_document` 中显式传入 `templatePath`。

---

## License

[MIT](LICENSE)

# SOLIDWORKS MCP (`solidworks-mcp`) 架构设计详解

本文档说明 `solidworks-mcp` 在 Windows 平台实现高稳定、低延迟 SOLIDWORKS (2022–2025) 自动化的核心技术决策。

---

## 1. 为什么采用“C# 早期绑定 Interop”而非纯 PowerShell / Python 晚绑定？

在 Windows PowerShell 5.1 或 Python (`pywin32`) 中，直接对 `Marshal.GetActiveObject("SldWorks.Application.33")` 返回的 `__ComObject` 进行 `IDispatch` 晚绑定调用时，SOLIDWORKS 2025 经常出现以下问题：

- `0x8002802B (TYPE_E_ELEMENTNOTFOUND)`：PowerShell 的 `PSObject` 动态成员适配器无法通过 `ITypeInfo` 正确解析 `ISldWorks.NewDocument`、`IModelDoc2.Extension` 等方法。
- `[ref]` 出参装箱不匹配：`OpenDoc6`、`SaveAs3`、`ActivateDoc3`、`RunMacro2` 需要精确的 `ref int` / `out int` 签名。
- 接口继承分发失败：`GetPartBox()` 属于 `IPartDoc`，`GetComponents()` 属于 `IAssemblyDoc`，晚绑定下容易找不到成员。

**本项目的解决方案（`scripts/SwBridge.cs` + `scripts/sw_com.ps1`）**：
1. 自动加载 SOLIDWORKS 安装目录自带的官方 PIA（Primary Interop Assemblies）：
   - `SolidWorks.Interop.sldworks.dll`
   - `SolidWorks.Interop.swconst.dll`
2. 首次运行时使用 .NET Framework 内置编译器将 `SwBridge.cs` 编译为 `SwMcpBridge_v1.dll` 缓存到 `%TEMP%\solidworks-mcp-bridge\`（源文件时间戳变化时自动重编）。
3. 后续所有 MCP 工具调用直接 `Assembly.LoadFrom` 加载缓存 DLL，通过标准 C# COM `QueryInterface` 执行 vtable 早期绑定调用（无 `IDispatch` 查表开销，稳定可靠）。

---

## 2. 进程通信与编码安全

- **Stdio 纯净性**：`lib/mcp-stdio.mjs` 将所有诊断日志严格写入 `stderr`，确保 `stdout` 仅输出换行分隔的 JSON-RPC 2.0 报文，兼容 Antigravity、Claude Desktop、Cursor 等所有标准 MCP 客户端。
- **文件信箱传参**：`server.mjs` 将工具参数序列化为临时 UTF-8 JSON 文件传给 `sw_com.ps1 -RequestPath <file>`，彻底避免中文路径、空格、括号在命令行转义中被破坏。

---

## 3. 中英文 SOLIDWORKS 界面无关的基准面定位

在中文版 SOLIDWORKS 中，默认基准面名为 `前视基准面 / 上视基准面 / 右视基准面`；在英文版中为 `Front Plane / Top Plane / Right Plane`。

`SwBridge.cs` 通过遍历 `doc.FirstFeature()` 中 `GetTypeName2() == "RefPlane"` 的前 3 个基准面按索引定位：

| 索引 | 参数值 | 中文版 SOLIDWORKS | 英文版 SOLIDWORKS | 草图坐标系映射 |
|---:|---|---|---|---|
| `#1` | `front` | 前视基准面 | Front Plane | `X_sketch = +X`, `Y_sketch = +Y`, 法向 `+Z` |
| `#2` | `top` | 上视基准面 | Top Plane | `X_sketch = +X`, `Y_sketch = -Z`, 法向 `+Y` |
| `#3` | `right` | 右视基准面 | Right Plane | `X_sketch = -Z`, `Y_sketch = +Y`, 法向 `+X` |

---

## 4. 单位自动转换规范

SOLIDWORKS COM API 内部严格采用 **SI 单位（米 `m` / 弧度 `rad`）**，而机械工程师与 AI Agent 习惯使用 **毫米 `mm` / 角度 `deg`**：

- **输入**：`mm → m (÷ 1000)`、`deg → rad (× π / 180)`
- **输出**：包围盒、质心、尺寸自动转换为 `mm` / `deg`，体积转换为 `cm³`，表面积转换为 `cm²`。

---

## 5. 原生 `.cs` 建模脚本引擎 (`run_macro`)

`sw_com.ps1` 扩展了 `RUN_MACRO` 动作：当检测到 `macroPath` 后缀为 `.cs` 时，动态引用 `SolidWorks.Interop.sldworks.dll`、`SolidWorks.Interop.swconst.dll` 与 `System.Web.Extensions` 进行内存编译，并把当前活动的 `ISldWorks` 实例注入指定的静态入口方法 `public static string Build(ISldWorks sw)`。

这使得 AI 可以按需生成任意复杂度的多特征参数化 CAD 脚本（例如注塑拔模、抽壳、加强筋、多角度预览导出）并在 SOLIDWORKS 2025 中实时闭环验证。

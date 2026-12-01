# 螺母视觉检测系统（WasherInspection）

基于 .NET 8、WPF、MVTec HALCON、海康工业相机和西门子 S7-1500 的工业视觉上位机。项目采用分层结构，通过接口连接相机、视觉算法、PLC 和数据存储，可在无硬件时切换软件模拟模式。

## 界面截图

![螺母视觉检测软件运行界面](docs/images/UI.png)

截图用于展示软件界面及图像叠加效果；图中的周长标定值、划痕阈值和 OK/NG 判定仍需使用现场图像与样件验证。

## 功能特性

- **PLC 触发检测**：检测触发 → 获取图像 → HALCON 分析 → 结果回写 → 图片和记录保存。
- **螺母检测**：形状模板定位、螺母数量统计、内圆周长测量和划痕识别，结果叠加到图像。
- **相机操作**：海康相机枚举、连接、连续采集、停止、断开、曝光和增益设置、保存当前图像。
- **PLC 通信**：软件模拟 PLC 和 S7.NetPlus 两种实现，可配置 IP、Rack、Slot 和 DB 地址。
- **历史和日志**：SQLite 检测记录、查询和统计；运行日志写入文件并显示在界面。
- **调试工具**：模板制作/加载、参数设置、图像标定、离线图检测和检测历史窗口。

真实硬件和软件模拟分别标识。HALCON 模式缺少或无法加载模板时会报告错误，不会静默改用模拟判定。

## 项目结构

```text
WasherInspection.Core         领域模型、配置和接口
WasherInspection.Devices      海康相机、模拟相机、S7-1500、模拟 PLC
WasherInspection.Vision       HALCON 模板匹配、尺寸/划痕检测和模拟算法
WasherInspection.Application  PLC 触发与检测流程编排
WasherInspection.Persistence  SQLite/SQL Server、图片归档和文件日志
WasherInspection.UI           中文 WPF 操作界面
WasherInspection.Tests        自动化模拟流程测试
Database                      数据库初始化脚本
docs                          现场联调手册
```

层间依赖通过 Core 接口隔离，WPF 项目负责组合与配置各模块。目录名称采用 `WasherInspection.*`；现有 `.csproj` 文件名和 C# 命名空间仍保留 `WasherInspection` 前缀。

## 环境要求

- Windows x64、Visual Studio 2022 或 .NET 8 SDK
- HALCON 25.11 Progress（运行 HALCON 模式时需要正确安装和授权）
- 海康 MVS SDK，含 `MvCameraControl.Net.dll` 和匹配的 x64 原生运行库（真机模式）
- S7-PLCSIM Advanced 和 TIA Portal（验证外部 S7.NetPlus 通信时）
- SQLite 默认随应用使用；SQL Server 为可选存储提供程序

本仓库不包含商业 SDK、授权文件、现场模板或本机配置。具体设备路径和现场操作见 [现场联调手册](docs/现场联调手册.md)。

## 快速开始

默认配置为模拟相机、模拟视觉和模拟 PLC，可先在没有硬件时启动：

```powershell
Set-Location 'D:\正运动控制\study\WasherInspection_Codex'
dotnet restore .\WasherInspectionCodex.sln
dotnet build .\WasherInspectionCodex.sln -c Release
dotnet test .\WasherInspection.Tests\WasherInspectionCodex.Tests.csproj -c Release
dotnet run --project .\WasherInspection.UI\WasherInspectionCodex.UI.csproj
```

打开软件后，连接相机与 PLC（模拟模式下由软件提供），启动自动检测，再通过界面模拟触发检查流程。默认模拟图像用于验证软件流程，不代表真实产线检测效果。

## HALCON 模板和标定

1. 连接相机并开始采集，或打开离线图像。
2. 冻结当前帧，在模板工具中绘制 ROI 并创建、预览和保存 `.shm` 形状模板。
3. 加载模板后执行单次检测；螺母数量、周长范围、匹配参数和划痕阈值可调整。
4. 要以 mm 显示内圆周长，先在螺母所在平面用已知长度的标定件完成像素/mm 标定。未标定时尺寸以像素显示。

请使用现场图像制作模板并用真实 OK/NG 样件标定阈值。没有随仓库提供现场模板；程序不会虚构模型文件或检测精度。

## PLC 通信约定（S7-1500）

| 信号 | 地址 | 方向 |
|---|---|---|
| 检测触发 | `DB2.DBX0.0` | PLC → 上位机 |
| 产品编号 | `DB2.DBW2` | PLC → 上位机 |
| 检测结果 | `DB2.DBX4.0` | 上位机 → PLC |
| 检测忙 | `DB2.DBX4.1` | 上位机 → PLC |
| 检测完成 | `DB2.DBX4.2` | 上位机 → PLC |
| 错误码 | `DB2.DBW6` | 上位机 → PLC |

使用 S7.NetPlus 前，请在 TIA Portal 中创建匹配的 DB2，并按 [现场联调手册](docs/现场联调手册.md) 配置 PLCSIM Advanced、CPU 访问权限及通信参数。软件模拟 PLC 不等于真实 PLC 通信验证。

## 配置和数据

- 默认运行配置：`WasherInspection.UI/appsettings.json`
- 硬件配置示例：`WasherInspection.UI/appsettings.hardware.example.json`
- 本机覆盖配置：`appsettings.local.json`（不应提交到仓库）
- SQLite、图像和日志路径可在 App/Storage 配置中调整
- SQL Server 初始化脚本：[`Database/Initialize.sql`](Database/Initialize.sql)
- SQLite 初始化脚本：[`Database/InitializeSqlite.sql`](Database/InitializeSqlite.sql)

相机、视觉、PLC 和存储模式分别配置，模拟 PLC、真实相机、HALCON 和 SQLite 可以组合运行。





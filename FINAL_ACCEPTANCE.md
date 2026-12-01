# WasherInspectionCodex 最终验收清单

验收日期：2026-11-24  
项目目录：`D:\正运动控制\study\WasherInspection_Codex`  
本次螺母算法改写前 Git 检查点：`ca4a0a7 checkpoint: before nut inspection algorithm rewrite`

## 1. 已实现功能

### 运行模式与分层

- 相机、视觉、PLC、存储可分别配置：`CameraMode`、`VisionMode`、`PlcMode`、`Storage.Provider`。
- 支持海康真相机 + HALCON 真算法 + 软件 PLC + SQLite 的混合联调模式。
- HALCON 模式没有模板或模板损坏时明确报错，绝不静默回退到模拟视觉，也不会把异常记为 OK。
- WPF 顶部持续显示相机、视觉、PLC、存储当前模式。

### 海康相机

- MV-CH120-10UC USB3.0 枚举、连接、独占打开、连续采集、停止、断开。
- Mono8 优先，其他受支持格式经 MVS 转换为 Mono8。
- 线程安全保存最新帧，支持曝光、增益、保存当前图和异常释放。
- 真实 MVS 类已参与 Debug/Release x64 编译，不是缺失 SDK 的占位实现。

### HALCON 模板与检测

- 可冻结当前相机帧或加载本地图像。
- 可在 HALCON WPF 窗口交互绘制矩形 ROI。
- 使用 ROI 创建形状模板，保存/加载 `.shm`，并保存 `.shm.meta.json` 元数据。
- 支持模板匹配预览、最低分、角度起点/范围、最大匹配数、最大重叠和 greediness 参数。
- 实现缩放形状模板匹配、螺母数量、逐螺母内圆周长、公差、明暗动态阈值划痕、缺陷位置和耗时统计。
- 输出匹配中心、分数、缩放比例、内圆周长和划痕位置叠加；支持保存 HALCON 窗口结果图。
- 结果携带源图序号与采集时间；调度层校验结果与本周期图像一致后才允许回写。
- 支持在已知尺寸标定件上绘制长度标定线，计算 px/mm；标定后周长显示和历史记录保存为 mm，未标定时仅显示 px。

### PLC 与自动流程

- 保留软件 PLC；支持 S7.NetPlus 的 S7-1500 IP/Rack/Slot、DB2 绝对地址、超时和自动重连。
- 上升沿触发、产品编号、OK/NG、错误码、触发复位、重复周期互斥。
- 新增可配置 Busy/Complete 握手：默认 `DB2.DBX4.1` / `DB2.DBX4.2`。
- 自动流程：PLC 触发 → 当前相机帧 → 视觉检测 → 存原图 → PLC 回写 → SQLite → WPF 更新。
- 视觉异常回写 NG 与错误码 99，不会提前回写 OK。
- SQLite 写入失败会记录日志，但不会锁死采集/PLC 轮询线程，也不会篡改已经完成的真实视觉结果。
- 自动停止使用 CancellationToken，并确认后台轮询任务退出后才把状态标为停止。

### WPF 与数据

- 主界面已按参考 GitHub 的 WinForms 截图简化为：左侧设备、中间图像、右侧日志、下方结果与三列明细。
- 模板、参数、离线检测、历史统计收纳到折叠维护区和独立窗口，避免干扰生产操作。
- 真实相机控制、实时预览、曝光/增益、保存当前图。
- 冻结/恢复、离线图、ROI、模板制作/加载/预览、冻结/离线检测、结果图保存。
- 单次检测、模拟 PLC 触发、自动检测启动/停止、参数调整。
- OK/NG/Error、螺母数量、内圆周长、划痕、叠加图、历史、统计和日志。
- SQLite 自动建库，支持产品号、时间和结果查询及良品率统计。

## 2. 本机实际测试通过

- `dotnet restore .\WasherInspectionCodex.sln`：通过。
- Debug x64 完整解决方案构建：通过，0 警告、0 错误。
- Release x64 完整解决方案构建：通过，0 警告、0 错误。
- 构建日志确认：`HIK_MVS enabled (x64)`，托管 DLL 为 `D:\MVS\Development\DotNet\win64\netstandard2.0\MvCameraControl.Net.dll`。
- MVS 托管 DLL 文件版本：4.8.1.0；x64 原生目录 `C:\Program Files (x86)\Common Files\MVS\Runtime\Win64_x64` 存在。
- WPF Release 程序启动检查：主窗口标题为“螺母视觉检测系统”，进程有响应，可正常请求关闭。
- 此前同一项目已用 MV-CH120-10UC 实机验证：枚举、连接、4096×3000 Mono8 连续采集、停止和断开。此次没有改动相机实现核心。

## 3. 自动化/合成测试通过（不等同于真实产线验证）

Release x64 共 14 项测试，14 项全部通过；其中包括：

1. HALCON 原生运行时与图像对象。
2. 合成螺母 ROI 建模、`.shm` 保存、三螺母缩放形状匹配和内圆周长测量。
3. HALCON 离线 PNG 加载及尺寸保持。
4. HALCON 模式缺模板时明确失败且不返回 OK。
5. 模拟相机线程安全 Mono8 帧。
6. 模拟视觉螺母计数与内圆周长测量。
7. 软件 PLC 完整触发、回写和 SQLite/内存流程。
8. Busy/Complete 握手。
9. 视觉异常写错误码 99，记录 Error，不写 OK。
10. 数据库写入失败不死锁、不篡改检测判定。
11. SQLite 初始化、插入、过滤和统计。
12. 独立运行模式解析。
13. 用户提供的三螺母样图：识别 3 颗，提取 3 个内圆，周长约 207.6、207.6、218.7 px。
14. 合成亮划痕：HALCON 划痕项返回 NG。

## 4. 必须由用户现场联调

### 真实螺母 HALCON 参数

当前仓库没有现场标准螺母模板，因此没有虚构生产 `.shm`。请执行：

1. 连接海康相机并启动采集，调整镜头焦距、光源、曝光与低增益。
2. 放置标准 OK 螺母，点击“冻结当前帧”。
3. 点击“绘制 ROI”，只框一颗完整螺母，点击“制作模板”。算法自动使用 ROI 内接圆，减少背景纹理干扰。
4. 用“模板预览”检查位置与匹配分数。
5. 收集跨批次 OK、尺寸 NG、划痕 NG、缺件和偏位图像。
6. 调整匹配缩放、内孔灰度/面积/圆度、内圆周长像素范围和划痕参数，并用独立验证集统计误判/漏判。
7. 需要毫米尺寸时先用标定板求 px/mm；标定完成前不得把像素值当毫米。

### S7-PLCSIM Advanced

本机注册表未发现 S7-PLCSIM Advanced，因此真实 TCP 连接没有测试，不能标记为通过。代码已完整编译，软件 PLC 流程已自动化验证。现场需要：

1. 使用 PLCSIM Advanced 的 TCP/IP Adapter 模式，不使用仅内部通信的 Softbus。
2. TIA 中 DB2 关闭“优化的块访问”，允许 PUT/GET，并开放 TCP 102。
3. 建立 DB2：触发 0.0、产品 Word 2、OK 4.0、Busy 4.1、Complete 4.2、错误 Word 6。
4. 将 `PlcMode` 改为 `S7`，设置 IP/Rack/Slot，先用 `Test-NetConnection <IP> -Port 102` 检查网络。
5. 监控一次完整握手、断线重连、持续高触发、程序重启和 PLC 重启。

### 稳定性

- 真实相机 + HALCON + SQLite 建议至少连续运行 8 小时，并记录丢帧、内存、CPU、磁盘增长和重连次数。
- 需要在实际节拍下测试拔线、相机占用、曝光越界、磁盘满、模板损坏、PLC 断网和程序关闭。

## 5. 当前仍存在的问题与解决办法

| 问题 | 状态 | 解决办法 |
|---|---|---|
| 没有现场螺母 `.shm` | 预期的待联调项 | 使用 WPF 冻结 + ROI + 制作模板；模型文件已在 `.gitignore` 中，避免把现场模型误当通用模型 |
| 阈值和公差未按现场标定 | 预期的待联调项 | 用良/不良样本集调整界面参数，并保存到 `appsettings.local.json` |
| 尺寸只有像素 | 明确限制 | 使用标定板新增/确认 px/mm 后，才可启用物理单位 |
| 本机无 PLCSIM Advanced | 外部环境缺失 | 按 `docs/现场联调手册.md` 安装和配置；普通 PLCSIM Softbus 不能代替外部 S7.NetPlus TCP 端点 |
| 尚未做 8 小时稳定性 | 待现场执行 | 按上一节进行真实设备压力测试并保存日志 |

## 6. 启动和运行

```powershell
cd "D:\正运动控制\study\WasherInspection_Codex"
dotnet restore .\WasherInspectionCodex.sln
dotnet build .\WasherInspectionCodex.sln -c Release -p:Platform=x64
dotnet run --project .\WasherInspection.UI\WasherInspectionCodex.UI.csproj -c Release -p:Platform=x64
```

Visual Studio 中打开 `WasherInspectionCodex.sln`，选择 `Release | x64` 或 `Debug | x64`；启动配置已指向 `WasherInspectionCodex.UI`。

当前本机 `WasherInspection.UI\appsettings.local.json`（被 Git 忽略）使用：

```json
{
  "App": {
    "CameraMode": "Hik",
    "VisionMode": "Halcon",
    "PlcMode": "Simulation",
    "Storage": { "Provider": "SQLite" }
  }
}
```

若需要重新生成配置，可复制 `WasherInspection.UI\appsettings.hardware.example.json` 为 `appsettings.local.json`。模式改变后需重启 WPF 程序。

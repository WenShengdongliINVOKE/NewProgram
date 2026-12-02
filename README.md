# 小玩意 · 工业设备上位机

> **仓库结构**：解决方案 `小玩意.sln` 位于 `小玩意/` 目录，项目代码位于 `小玩意/小玩意/` 目录。
> 下文提及的相对路径（`Comm/`、`ini/`、`lib/` 等）均相对于项目目录 `小玩意/小玩意/`。

基于 .NET 8 + WPF 的产线设备上位机，用于统一接入 PLC、机器人、运动控制器与视觉相机，并向上对接 MES。

---

## 功能概览

| 模块 | 页面 | 说明 |
|---|---|---|
| 设备接入 | `ConnectDevice.xaml` | 左侧按品牌展开的导航树，右侧显示通讯参数、设备列表与实时点位；连接按配置自动建立，无需手动点击 |
| PLC 信息 | `PlcMessagePage.xaml` | 独立查看 PLC 的设备列表与点位数据（与连接设备页共用同一面板控件） |
| 机器人 | `AbbRobot.xaml` | 扫描并列出网段内的 ABB 控制器，展示 RAPID 变量与信号 |
| 轴控制 | `AxisControl.xaml` | 正运动控制器的单轴调试：使能、点动、绝对定位、回零、实时位置 |
| 视觉识别 | `VisionRecognition.xaml` | OpenCV 灰度化 / 二值化 / 连通域检测，支持相机实时与本地图片 |
| 天气 | `Weather.xaml` | 车间天气展示（附带效果） |

---

## 技术栈

- **框架**：.NET 8（`net8.0-windows`）+ WPF
- **MVVM**：CommunityToolkit.Mvvm
- **PLC 通讯**：S7netplus（西门子）、HslCommunication（三菱 / 松下 / 汇川 / 欧姆龙 / Modbus）- **Modbus RTU**：EasyModbusTCP + 自行拼装的报文与 CRC16 校验
- **机器视觉**：OpenCvSharp4
- **机器人**：ABB RobotStudio SDK（`lib/` 下的三个 DLL）
- **运动控制**：正运动 Zmotion SDK（`Zmotion/` 下的 `zauxdll.dll`、`zmotion.dll`）
- **日志**：NLog
- **表格读写**：ClosedXML、EPPlus、NPOI

---

## 目录结构

```
小玩意.sln
小玩意/
├── Comm/              通讯层
│   ├── Siemens.cs              西门子 S7
│   ├── SanLing.cs              三菱 MC（内部实为 PanasonicMcNet，见「已知限制」）
│   ├── ModbusComm.cs           Modbus RTU
│   ├── TcpClient.cs            TCP 文本客户端
│   ├── TcpServer.cs            TCP 服务端
│   ├── AbbRobotCommunication.cs ABB 机器人
│   ├── MesWebSocketClient.cs   MES 长连接客户端
│   ├── IPlccommiunctionCommand.cs  通讯统一接口
│   └── Message.cs / CheckSum.cs    Modbus 报文与校验
├── PlcModel/          PLC 品牌层（每个品牌一个类，实现 IPlcCommunicationModel）
├── ViewModel/         各页面的视图模型
├── Controls/          可复用控件（PlcDetailPanel）
├── Model/             数据模型
├── OpenCV/            图像处理
├── Zmotion/           正运动 SDK 与封装
├── ini/               配置文件目录
├── lib/               第三方 DLL（ABB SDK）
├── GIF/               提示动画素材
└── Styles.xaml        全局样式
```

---

## 配置文件

程序从 `ini/配置文件.xlsx` 读取设备与点位配置。文件共三张有效工作表，**顺序不能调整**（`ReadIniFile` 按工作表索引读取）：

### 1. 设备表

| 设备名称 | 连接方式 | 设备IP | CPU 型号 | 品牌 | 端口号 | 串口号 | 波特率 | 是否连接 |
|---|---|---|---|---|---|---|---|---|
| PLC1 | S7 | 192.168.0.10 | S71200 | Siemens | 102 | | | TRUE |
| PLC2 | MC | 192.168.0.20 | FX5U | SanLing | 6000 | | | FALSE |
| PLC3 | MEWTOCOL | 192.168.0.30 | FP7 | Panasonic | 5007 | | | FALSE |
| PLC4 | AM | 192.168.0.40 | AM400 | Inovance | 502 | | | FALSE |
| PLC5 | FINS | 192.168.0.50 | NX102 | Omron | 9600 | | | FALSE |
| PLC6 | ModbusTCP | 192.168.0.60 | HC5 | Hechuan | 502 | | | FALSE |
| 电表 | ModbusRTU | | Modbus | Modbus | | COM3 | 9600 | FALSE |

> **是否连接（第 9 列）**：写 `TRUE` 表示打开「连接设备」页时在后台自动连接，`FALSE` 或留空表示不连。
> 不区分大小写——读取时会去掉首尾空格并转成大写再比较，所以 `true`、`True ` 与 `TRUE` 等价。
>
> 标记为 `FALSE` 的设备**仍会照常出现在设备列表里，点位也照常展示**，只是「当前值」一列显示「未连接」。
> 现场调试阶段通常只接了其中几台，用这一列控制连接范围，可以避免程序在没接线的设备上逐台等驱动超时。

> **连接方式（第 2 列）直接写协议名称**，不再是「以太网 / 串口」这类介质描述：
>
> | 协议 | 写法 | 说明 |
> |---|---|---|
> | 西门子 S7 | `S7` | 默认端口 102 |
> | 三菱 MC | `MC` | 默认端口 6000 |
> | 松下 MEWTOCOL | `MEWTOCOL` | 默认端口 5007 |
> | 汇川 AM | `AM` | 默认端口 502 |
> | 欧姆龙 FINS | `FINS` | 默认端口 9600 |
> | Modbus TCP | `ModbusTCP` | 默认端口 502；禾川无专属协议，也写这个 |
> | Modbus RTU | `ModbusRTU` | 串口协议，需填串口号与波特率 |
> | 裸 TCP 文本 | `TCP` | 无协议格式，按行收发 |
> | ABB 机器人 | `ABB` | 走 RobotStudio SDK |
>
> 大小写、空格、连字符都不影响识别：`s7`、`S7 `、`Modbus TCP`、`modbus-tcp` 都能正确解析。
>
> 这一列改成协议名之后，协议不再依赖「型号等于协议」的假设——同一个厂商的设备也可以走别的协议
> （例如西门子通过 Modbus TCP 对接第三方网关），只要在这一列写对应的协议即可。
>
> 仍写着「以太网」「串口」或留空的老配置不会失效：解析不到协议名时会退回按设备型号推断，
> 推断结果会预填在「连接设备」页的协议下拉框里，识别不准时可以手动改。
>
> **连接参数按协议填写**：以太网协议填端口号（S7 常用 102、Modbus TCP 502、MC 6000、松下 5007、欧姆龙 9600），串口协议填串口号与波特率，另一类留空即可——界面会显示「未使用」，不会当成 0 或空值处理。

### 2. 变量表

| 设备名称 | 变量名称 | 数据类型 | DB地址 | 设备型号 |
|---|---|---|---|---|
| PLC1 | 启动信号 | Bool | DB1.0.0 | Siemens |
| PLC1 | 运行速度 | Int32 | DB1.2 | Siemens |
| PLC2 | 启动信号 | Bool | M100 | SanLing |

> **设备名称必须在第一列**：它同时是设备表与变量表的连接键。程序按它把点位分组，
> 「连接设备」页里选中哪台设备，下方点位区就取哪一组。放在其他列时无法判断归属。
>
> 数据类型只能是 `Bool` / `Int16` / `Int32` / `String` / `Real`，其它值会跳过该行并记一条错误日志（不会让整台设备的点位都加载失败）。

### 3. 机器人点位

| 机器人名称 | 数据名称 | 数据类型 | 所属程序 |
|---|---|---|---|

> 当前版本的读取代码尚未启用，先按格式填写。

仓库内提供了 `ini/PLC配置表.xlsx` 作为模板，字段含义与约束见其中的「填写说明」表。

**路径解析顺序**：优先当前工作目录下的 `小玩意\ini\配置文件.xlsx`，找不到则回退到 exe 同级的 `ini\配置文件.xlsx`。

---

## 构建与运行

### 环境要求

- Windows 10/11
- .NET 8 SDK
- Visual Studio 2022（可选，用于调试）

### 命令

```bash
dotnet build 小玩意.sln
```

首次运行前请确认：

1. `ini/配置文件.xlsx` 已就位（构建时会把源码 `ini` 同步到输出目录）
2. 若使用轴控制，`zauxdll.dll` 与 `zmotion.dll` 会随构建复制到 exe 同级目录

---

## 已知限制

| 项 | 说明 |
|---|---|
| 欧姆龙 FINS 参数 | 当前 HslCommunication 12.5.1 未公开网络号/节点号的 setter，节点号由驱动按 IP 推导，多级网络需自行扩展 |
| 三菱 | `SanLing.cs` 内部实际实例化的是 `PanasonicMcNet`（松下协议），接入真实三菱机型前需确认并改用 `MelsecMcNet` |
| 配置层 | 只解析出西门子设备，其余品牌尚无独立配置来源；三菱设备被塞进 `S7Model` 且缺少端口字段 |
| 机器人点位表 | `ReadExecl.cs` 中读取第 3 个工作表的代码被注释，`Sheet3` 恒为空 |
| 导航按钮 | 顶部的「轴信息」「加工中心信息」尚未绑定页面，点击会提示页面不存在 |
| 回零模式 | `AxisControl` 的回零模式默认 1，必须按具体机型手册确认，填错可能导致轴朝错误方向找原点 |

---

## 开发约定

- 注释使用中文，统一写明「作用」与「目的」两件事，避免只复述代码动作。
- 通讯类统一实现 `IPlccommiunctionCommand`，界面层只面向接口编程。
- PLC 品牌类统一实现 `IPlcCommunicationModel`，新增品牌时导航自动出现新条目，无需改动 XAML。
- 界面配色遵循 `Styles.xaml` 中的暖色渐变体系：页面底色 `#F5F5F5`、卡片白底圆角 8、主按钮使用 `ModernButtonStyle1`。

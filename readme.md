# RfidReads - RFID 标签读取器 & 服务管理

## 一、项目简介

RfidReads 是一个基于 **.NET 6 (net6.0-windows) WinForms** 的 Windows 桌面应用程序，用于：

1. **RFID 单标签读取**：通过 USB-HID 连接 UHF RFID 读写器，实时盘存（Inventory）标签并显示 EPC / TID / 天线号 / RSSI。
2. **WebSocket 数据分发**：左侧开始读卡时自动启动 WebSocket 服务（端口 **45000**），把读取到的标签信息实时广播给所有订阅者（**最多 5 个**，防止卡顿）。
3. **Java 服务管理**：内置 JRE 运行时与 `ds-sdk-admin.jar`（批量读写服务 SDK），可在界面上一键启动 / 停止该 Java 服务，并实时查看服务日志。

> **重要说明**：本项目的**所有页面与操作逻辑都集中在 `FormView` 中**（单窗体应用）。
> 程序入口 `Program.Main()` 直接 `Application.Run(new FormView())`。

## 二、技术栈

| 分类 | 内容 |
|------|------|
| 框架 | .NET 6，Windows Forms（`UseWindowsForms=true`） |
| RFID 驱动 | `libs/GReaderApi.dll`（GDotnet.Reader.Api，USB-HID 通信） |
| WebSocket | `System.Net.HttpListener` + `System.Net.WebSockets`（.NET 内置，端口 45000） |
| 嵌入式服务 | JRE 运行时 + `ds-sdk-admin.jar`（Spring Boot，端口 8000） |
| 本地依赖 DLL | `ModuleAPIJni.dll`、`PCOMM.DLL` 等（随 libs 目录复制到输出目录） |

## 三、目录结构

```
RfidReads/
├── RfidReads.sln                  # 解决方案文件
├── .gitignore                     # Git 忽略规则（构建输出/IDE/日志）
├── websocket-test.html            # WebSocket 测试客户端（浏览器直接打开）
├── build-installer.ps1            # ★ 一键打包：发布 + Inno Setup 编译 setup.exe
├── build-msi.ps1                  # ★ 一键打包：发布 + WiX v4 编译 .msi
├── installer/
│   ├── RfidReads-installer.iss    # Inno Setup 6 安装包脚本
│   └── wix/                       # WiX v4 MSI 工程
│       ├── RfidReads.wxs          # MSI 定义（快捷方式/防火墙/升级/URLACL）
│       └── RfidReads.wixproj      # WiX SDK 工程（自动收割 publish 目录）
├── publish/                       # dotnet publish 输出（脚本自动生成）
└── RfidReads/                     # 项目目录
    ├── Program.cs                 # 入口：启动 FormView
    ├── FormView.cs                # ★ 核心：全部页面与操作逻辑（UI 为纯代码构建）
    ├── FormView.Designer.cs       # FormView 的 partial 部分（Dispose / 基础初始化）
    ├── app.ico                    # 应用图标（exe 图标 + 窗体标题栏/任务栏图标 + 安装包图标）
    ├── Assets/app-icon.png        # 图标源文件（256px PNG，来源 icons8）
    ├── MainForm.cs                # 早期独立版"服务监控器"窗体（已被 FormView 取代，未使用）
    ├── UsbHidRfidRead.cs          # 控制台版 RFID 读卡示例（静态方法，未接入 UI）
    ├── Form1.cs / Form1.Designer.cs  # 模板遗留空窗体（未使用）
    ├── RfidReads.csproj           # 项目文件（引用 GReaderApi.dll，复制 libs/**）
    ├── libs/                      # 运行时依赖（GReaderApi.dll、Java runtime、jar 等）
    └── bin/                       # 编译输出（Debug / Release）
```

## 四、FormView 页面与操作逻辑（核心）

`FormView` 采用 `SplitContainer` **左右分栏**布局（各占约一半宽度），窗体标题
"RFID 标签读取器 - 服务管理"，默认 1200×700，最小 900×500。

### 4.1 左侧面板：📡 单标签读取器

**控件布局**（自上而下）：

- 标题栏 `📡单标签读取器`
- 控制按钮行（可换行）：`▶ 开始读卡` / `⏹ 停止读卡` / `🧪 模拟读卡` / 连接状态标签（⚪未连接 → 🟢已连接 → 🟣模拟中 → 🟡已停止 / 🔴连接失败） / WebSocket 状态标签（`🌐 WS:45000 订阅:N/5`）
- `当前标签数据` GroupBox（TableLayoutPanel 4 列 3 行）：
  - EPC、TID、天线、RSSI 四个只读文本框
  - 标签计数标签 `📊 已读取: N 个标签`
- **标签列表与读取日志**：由水平分割的 SplitContainer **上下各占一半**（默认均分，可拖动调整）：
  - `标签列表` GroupBox：ListBox，按 `时间 │ 天线N │ EPC:xxx` 格式逐条记录**去重后**的新标签
  - `读取日志` GroupBox：RichTextBox（深底绿字）输出彩色日志

**操作逻辑**：

1. **开始读卡**（`BtnRfidStart_Click`）：
   - `GClient.GetUsbHidList()` 枚举 USB-HID 设备；无设备则弹窗提示并终止。
   - `GClient.OpenUsbHid(devList[0], ...)` 连接第一个读写器（超时 3000ms）。
   - 订阅事件：`OnEncapedTagEpcLog`（标签数据回调）、`OnEncapedTagEpcOver`（一轮盘存结束回调）。
   - 先发 `MsgBaseStop` 清停旧任务，再发 `MsgBaseInventoryEpc`：
     - 天线 1~4 全开，`InventoryMode = Inventory`
     - `ReadTid`：Auto 模式，长度 6
   - 成功后置 `isRfidReading=true`，切换按钮可用状态，开始读卡，并自动**启动 WebSocket 服务**（见下）。
2. **标签回调**（`OnTagRead` → `UpdateTagDisplay`，内部做了 `Invoke` 跨线程处理）：
   - 更新 EPC/TID/天线/RSSI 显示框；
   - EPC 首次出现 → 加入 `rfidTagList`、追加列表项、计数 +1、写日志；重复读到则仅更新对应行的时间戳。
3. **停止读卡**（`StopRfidReading`）：发 `MsgBaseStop`，复位按钮与状态标签，并停止 WebSocket 服务。

### 4.1.1 WebSocket 数据分发（端口 45000）

- **生命周期**：点击 `▶ 开始读卡` 且盘存启动成功时自动启动（`StartWebSocketServer`）；`⏹ 停止读卡` 或关闭窗体时自动停止并断开全部订阅者。
- **地址**：优先绑定所有网卡 `ws://<本机IP>:45000/`（需管理员权限或 URLACL），无权限时自动降级为 `ws://localhost:45000/`（仅本机），日志中会提示实际地址。
- **订阅限制**：最多 **5** 个订阅者（`WsMaxSubscribers`）；超出的连接会收到一条 `{"error":"订阅者数量已达上限(5)"}` 消息后被服务端关闭，日志提示"订阅者已满"。
- **广播内容**：每次读到标签（含重复读取）都会推送给所有在线订阅者，JSON 格式：

```json
{"epc":"E20034120136FE0000012345","tid":"E20034120136FE000001234500001","antenna":"1","rssi":"-50","timestamp":"12:30:45.123","isNew":true}
```

- **连接管理**：每个订阅者有独立接收循环，正常关闭帧或异常断开都会自动从订阅列表移除并刷新 `🌐 WS:45000 订阅:N/5` 状态标签；发送失败的订阅者同样会被移除，避免阻塞广播。
- 界面左上控制行有实时状态标签显示当前订阅数。

### 4.1.2 模拟读卡（无设备测试，仅 Debug 版本）

> 该按钮通过 `#if DEBUG` 条件编译生成，**只在 Debug 编译时显示**；Release 发布版本中不出现，避免使用者误解。

手边没有 USB 读写器时，点击左侧 `🧪 模拟读卡` 即可测试完整链路：

- 每 **2 秒**生成一条随机标签数据（EPC 为 `E280/E200` 开头的 20 位 HEX，TID 24 位 HEX，天线 1~4，RSSI -31 ~ -69 dBm）；
- 50% 概率生成新 EPC、50% 概率从标签池（最多 6 个）中重复取用，以同时覆盖"新标签"与"重复读取"两条广播路径；
- 数据与真实读卡**共用同一处理管道** `UpdateTagDisplay`：界面刷新、日志、WebSocket 广播全部生效；
- 启动模拟时自动拉起 WebSocket 服务（45000 端口），可用 `websocket-test.html` 订阅验证；
- 再次点击 `⏹ 停止模拟` 结束；点击 `▶ 开始读卡` 会先自动停止模拟；关闭窗体时同步清理。

### 4.2 右侧面板：⚙️ 批量读写服务管理

**控件布局**（自上而下）：

- 标题栏 `⚙️批量读写服务管理`
- `服务状态`：状态标签（⛔未启动 / 🟢运行中(PID:xxx) / 已停止）
- `服务控制`：`▶ 启动服务` / `⏹ 停止服务`（初始禁用）/ `🗑 清空日志`
- `服务信息`：PID、端口（固定显示 8000）
- `Java 日志`：RichTextBox，实时回显 Java 进程 stdout/stderr

**操作逻辑**：

1. **构造时**调用 `ExtractResources()`：若 `程序目录\libs` 下不存在 `runtime\bin\java.exe` 或 `ds-sdk-admin.jar`，则从嵌入式资源解压 JRE 与 jar 到 libs 目录（已有则跳过，日志提示"检测到已存在的运行时环境"）。
2. **启动服务**（`BtnStart_Click`）：
   - 启动进程：`libs\runtime\bin\java.exe -Djava.library.path="libs" -jar "libs\ds-sdk-admin.jar" --server.port=8000`（隐藏窗口、重定向输出、工作目录为 libs）。
   - 异步读取 stdout / stderr 写入 Java 日志；启动成功后禁用启动按钮、启用停止按钮、启动 1 秒状态定时器（刷新 PID 显示）。
3. **停止服务**（`StopJavaProcess`）：`Kill()` 进程并等待最多 5 秒退出，复位按钮与状态。
4. **进程退出事件**（`JavaProcess_Exited`）：服务异常/自行退出时自动复位 UI 状态。

### 4.3 窗体级逻辑

- `FormView_Load`：延迟一帧把 `SplitterDistance` 设为窗体宽度一半（左右各占一半）。
- `FormView_Resize`：窗口缩放时保持左右各占一半（当前通过事件保持）。
- `FormClosing`（`MainForm_FormClosing`）：关闭窗体前依次 `StopJavaProcess()`、`StopRfidReading()` 并 `rfidClient.Close()` 释放连接。

## 五、构建与运行

### 环境要求

- Windows 10/11（x64）
- .NET 6 SDK（或 Visual Studio 2022，含".NET 桌面开发"工作负载）

### 构建运行

```bash
# 命令行方式
cd RfidReads
dotnet build
dotnet run

# 或直接用 Visual Studio 打开 RfidReads.sln，F5 运行
```

`csproj` 已配置 `libs\**\*` 以 `PreserveNewest` 方式复制到输出目录，`GReaderApi.dll` 为直接引用，无需手工拷贝。

### 使用步骤

1. 运行程序后，右侧先点击 `▶ 启动服务`，等待 Java 日志中出现服务就绪信息（端口 8000）。
2. 插入 RFID 读写器（USB-HID），左侧点击 `▶ 开始读卡`，标签数据与列表实时刷新；同时 WebSocket 服务自动监听 **45000** 端口，外部系统可订阅 `ws://<本机IP>:45000/`（或 `ws://localhost:45000/`）实时接收标签 JSON 数据（最多 5 个订阅者）。
3. **无设备测试**：直接点击 `🧪 模拟读卡`，程序每 2 秒自动生成随机标签数据并广播到 WebSocket，用项目根目录的 `websocket-test.html` 打开浏览器即可看到推送。
4. 点击 `⏹ 停止读卡` / `⏹ 停止服务` 可分别停止；直接关闭窗口也会自动清理两个进程/连接。

## 六、其他说明

- **应用图标**：`app.ico`（含 16~256 多尺寸）同时用于三处：
  1. **exe 文件图标**：csproj 中 `<ApplicationIcon>app.ico</ApplicationIcon>`（打包后资源管理器/任务栏显示）；
  2. **窗体标题栏/任务栏/Alt-Tab 图标**：FormView 构造函数从嵌入资源 `RfidReads.app.ico` 加载；
  3. 图标来源：[Icons8](https://icons8.com) "RFID Signal"（Fluency 风格，免费授权，需署名），源 PNG 备份在 `Assets/app-icon.png`。

- **MainForm.cs**：早期独立的"服务监控器 V1.0"（仅 Java 服务管理 + 解压嵌入式 JRE），功能已合并进 FormView 右侧面板，入口不再使用，保留作参考。
- **UsbHidRfidRead.cs**：源自 GReaderApi SDK 的控制台示例（`StartSigRfid()`），逻辑与 FormView 左侧读卡一致，未在 UI 中调用。
- **Form1.cs**：VS 模板遗留的空窗体，未使用。
- **日志文件**：`bin\...\logs\` 下为 Java 服务的运行日志（sys-info / sys-error / sys-warn 等）。
- RFID 回调函数内**不可阻塞**（SDK 要求），FormView 中所有 UI 更新均通过 `Invoke` 回到主线程执行。

## 七、打包发布

提供两套方案，产物互不影响：**Inno Setup**（中文向导 setup.exe，推荐日常分发）、**WiX Toolset**（标准 .msi，企业域环境批量部署）。

### 7.1 方案一：Inno Setup（推荐，setup.exe）

将编译产物加工成**中文安装向导的 setup.exe**（含卸载器、快捷方式、防火墙配置）。

#### 环境要求

1. .NET SDK（构建用）
2. [Inno Setup 6](https://jrsoftware.org/isdl.php)（安装包编译器），或命令行安装：`winget install JRSoftware.InnoSetup`
   - 注：中文语言包 `ChineseSimplified.isl` 在 6.3+ 官方自带；旧版本如编译报找不到语言文件，请升级到最新版

### 一键打包

```powershell
cd RfidReads
powershell -ExecutionPolicy Bypass -File build-installer.ps1
```

脚本执行三步：

1. `dotnet publish -c Release -r win-x64 --self-contained` → `publish\`（自包含 .NET 桌面运行时，目标机器**无需安装 .NET**；连同 libs/JRE 共约 545MB）
2. 自动定位 `ISCC.exe`（Inno Setup 编译器）
3. 编译 `installer\RfidReads-installer.iss` → 输出 `installer\output\RfidReads-Setup-1.0.0.exe`

### 安装包包含的行为

| 行为 | 说明 |
|------|------|
| 安装目录 | `C:\Program Files\RfidReads`（需管理员权限） |
| 快捷方式 | 开始菜单（默认）+ 桌面（可选勾选） |
| 防火墙放行 | 自动为 `RfidReads.exe` 与 `libs\runtime\bin\java.exe` 添加入站规则，端口 8000/45000 首次运行不再弹窗 |
| 局域网 WebSocket | 可选勾选"允许局域网设备订阅 WebSocket"（为 `http://+:45000/` 添加 URLACL，默认不勾选=仅本机可订阅） |
| 卸载 | 自动结束由安装目录启动的 java 进程（不影响系统其他 Java 程序）、删除防火墙规则与 URLACL、清理全部文件 |

### 版本升级 / 卸载

- 安装包使用固定 `AppId`，新版本覆盖安装即自动升级（`ignoreversion` 全量替换文件）
- 版本号在 `installer\RfidReads-installer.iss` 顶部的 `#define MyAppVersion` 修改

### 7.2 方案二：WiX Toolset（标准 MSI，企业批量部署）

产出标准 `.msi`，支持 GPO/SCCM 域策略推送、事务式安装回滚。

#### 环境要求

1. .NET SDK（构建用）
2. WiX v4 CLI：`dotnet tool install --global wix`（构建时自动还原 WixToolset.Sdk 与 Util 扩展）

#### 一键打包

```powershell
powershell -ExecutionPolicy Bypass -File build-msi.ps1
```

脚本同样先 `dotnet publish` 到 `publish\`，再通过 `installer\wix\RfidReads.wixproj` 自动收割（heat）整个 publish 目录，编译输出：

```
installer\wix\bin\Release\x64\RfidReads-Setup-1.0.0.msi
```

#### MSI 包含的行为

| 行为 | 说明 |
|------|------|
| 安装目录 | `C:\Program Files\RfidReads`（perMachine，需管理员） |
| 升级/降级 | `MajorUpgrade`：新版本覆盖升级，拒绝降级安装 |
| 开始菜单快捷方式 | "RFID 标签读取器"（ProgramMenuFolder） |
| 防火墙放行 | `util:FirewallException` 为 `RfidReads.exe` 与 `java.exe` 添加入站规则 |
| 局域网 WebSocket | 静默安装时启用：`msiexec /i RfidReads-Setup-1.0.0.msi LOCALWS=1`（默认仅本机订阅） |
| 卸载图标 | 控制面板"程序和功能"显示 app.ico |
| 版本号 | 修改 `RfidReads.wxs` 中 `Package@Version` 与 `wixproj` 中 `OutputName` |

> 与 Inno 版差异：MSI 无自定义中文向导页、桌面快捷方式勾选；卸载时不做 java 进程定向清理（受 MSI 事务模型限制，建议卸载前正常退出本程序——程序关窗时本就会自动停 Java 服务）。

### 7.3 两方案对比

| 维度 | Inno Setup（setup.exe） | WiX（.msi） |
|------|------------------------|-------------|
| 脚本复杂度 | 低（.iss 几十行） | 中高（XML + MSBuild 工程） |
| 安装界面 | 中文向导，可深度定制 | 标准 MSI UI，定制繁琐 |
| 压缩体积 | LZMA2 压缩率高，包更小 | MSI 压缩一般，包更大 |
| 企业部署 | 不支持域策略推送 | 支持 GPO/SCCM 批量推送 |
| 卸载清理 | 灵活（定向结束本目录 java 进程） | 受事务模型限制 |
| 日常分发 | ★ 推荐 | 合规/域环境必备 |

**结论**：给客户/同事直接安装用 Inno Setup 版；公司 IT 要求域环境统一下发时用 WiX 版。两者脚本都已入库，随时可出包。

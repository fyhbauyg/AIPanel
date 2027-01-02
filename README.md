# AIPanel

面向 Windows 的本地 AI 面板：深色 Fluent/WPF 界面，统一管理稠密模型、混合专家模型与图像模型，三选一进入各自的信息页和设置页。

> 版本：2.8.8  
> 平台：Windows 10/11 x64  
> 界面：WPF / Fluent 深色主题

直接下载：[最新 Release](https://github.com/fyhbauyg/AIPanel/releases/latest)

## 界面预览

模型主页：三选一入口，同时提供「开启自启」及三选一开机自启模型设置。

![模型主页](docs/home-page.png)

稠密模型信息页：服务状态、Token 生成速度曲线、Prompt 预填充速度曲线、GPU/内存、KVMem 缓存。

![信息页](docs/info-page.png)

设置页：每个参数都有推荐值、范围和说明。

![设置页](docs/settings-page.png)

图像网关信息页：

![图像网关信息页](docs/gateway-info.png)

图像网关设置页：

![图像网关设置页](docs/gateway-settings.png)

## 功能

### 三模型切换

- 打开软件默认进入模型主页，三选一：稠密模型、混合专家模型、图像模型
- 每个模型都有独立的信息页和设置页
- 首页只显示三个模型选择和「开启自启」，侧栏和其他选项全部隐藏
- 进入模型页后，侧栏只显示「信息」和「设置」，隐藏另外两个模型
- 模型页右上角只保留「返回主页面」，不再重复显示进入设置/信息的按钮
- 稠密模型：Qwen3.5-9B + llama.cpp KVMem
- 混合专家模型：Qwen4-35B-A3B + PolyStrata KVMem，默认监听 8080；稠密模型使用 8080/8081，图像网关使用 19488/19489
- 三个模型互斥：启动任一模型会自动停止另外两个，并等待端口释放后再启动
- 模型运行中时「启动」按钮自动变灰禁用，不再弹出“模型已经在运行”提示
- 运行中的按钮文字显示为「正在运行」；启动其他模型时先自动停止当前模型，其他模型的启动按钮保持可点击
- MoE 直接监听 `0.0.0.0:8080`，手机可通过 `http://192.168.100.1:8080` 连接，客户端仍可自行选择思考模式
- MoE 信息页的监听地址显示为真实的 `0.0.0.0:8080`
- 从托盘打开面板时按实际运行服务判断：即使模型是外部启动的，也跳到对应模型信息页
- 删除模型页左侧导航栏，避免与页内「信息/设置」标签重复；稠密页在顶部保留唯一的「信息/设置/返回主页面」入口
- MoE 和图像模型页隐藏页内标签栏，统一在右上角显示「信息 / 设置 / 返回主页面」
- MoE KV 类型与思考模式改为下拉列表
- 两个语言模型的上下文默认动态读取当前 GGUF 的原生上限（Qwen3.5-9B=262144，Qwen4-35B-A3B=1048576）
- MoE Host 配额与稠密模型一致：0/留空表示不限制（PolyStrata 上限 16777216 MiB）；不再把 0 当成非法值
- MoE Prefill 上限受 worker 限制为 1–4096
- 单实例运行：再次启动 AIPanel 时不会产生第二个托盘图标，而是唤起已存在面板的窗口
- 稠密模型与混合专家模型的客户端模型显示 ID 默认统一为 `qwen`，手机端使用同一个模型即可，不需要随后端切换
- 三个模型的设置页都提供可自定义的客户端模型显示 ID；图像模型默认仍为 `qwen-image-2.1-int8`，适配创作插件
- 混合专家信息页新增 Token 生成速度、Prompt 预填充速度、CPU 利用率曲线；图像信息页新增 GPU 显存占用、GPU 利用率、CPU 利用率曲线
- 图像模型：Qwen Image 2.1 + ComfyUI 图像网关
- 各模型页都提供「返回主页面」按钮
- 主页设置「开启自启」：
  - 关闭时，三个开机自启模型选项隐藏且被忽略
  - 开启后显示稠密 / 混合专家 / 图像三个选项，只能选择一个
  - Windows 登录后只启动所选的那一个模型
- 从托盘打开面板时，自动跳到当前运行模型的信息页；没有模型运行则显示主页

### 混合专家模型（PolyStrata）

- 独立信息页：服务状态、端口、模型别名、上下文、工作集 B、生成预留 R、Host 配额、KV 类型、MTP、思考模式和运行日志
- 独立设置页：PolyStrata 运行时根目录、Qwen4 GGUF、mmproj、模型别名、GPU UUID、端口、上下文、预算、预留、Host 配额、Prefill、最大输出、KV 类型、MTP、思考模式
- 默认运行时：`C:\AI\KVMem\kvmem-v0.20.poly2`
- 默认模型：`C:\AI\models\Qwen4-35B-A3B\Qwen4-35B-A3B-Uncensored-HauhauCS-Aggressive-Q8_K_P.gguf`
- 默认视觉投影：`C:\AI\models\Qwen4-35B-A3B\mmproj-Qwen4-35B-A3B-Uncensored-HauhauCS-Aggressive-f16.gguf`
- 在 6GB 显存机器上主要依靠 CPU / 磁盘专家运行，速度会比稠密模型慢

### 模型信息页

- 模型服务状态、Endpoint、模型别名的实时展示
- 从 KVMem worker 的 `/slots` 实时采样并绘制：
  - Token 生成速度曲线
  - Prompt 预填充速度曲线
- 当前请求状态、已生成 token、剩余 token
- 上下文占用、KVMem Host 缓存
- GPU 显存、GPU 利用率、GPU 温度
- 系统 CPU 利用率曲线与占用条
- 系统内存、模型进程内存
- 模型架构、层数、原生上下文、视觉投影状态
- 运行时长、日志展开/收起

### 模型设置页

- 选择 GGUF 模型后自动读取元数据
- 自动查找同目录 `mmproj-*.gguf`
- 支持 KVMem / llama.cpp worker 的完整参数表单
- 独立 CPU 与线程页签：
  - CPU 线程 `-t`
  - CPU 批处理线程 `-tb`
  - HTTP 工作线程 `--threads-http`
  - 仅 CPU 模式（`-ngl 0`）
  - 加载模式 `-lm` / `--load-mode`
  - CPU 溢出缓存 `--kvmem-cpu-gb`
- 每个字段显示推荐值、范围和说明
- 实时命令预览，API Key 自动隐藏
- 语言模型 API Key 支持：
  - 随机生成 32 位新密钥
  - 显示 / 隐藏当前密钥
  - 复制当前密钥
- 可选双端口：
  - 思考端口直连 worker
  - 不思考端口经本地反向代理，强制 `enable_thinking=false`
  - 默认 8081 思考 / 8080 不思考，可自定义
  - 关闭后恢复单端口模式
- Host 缓存填 `0` 或留空时保持为 `0`，不再自动替换为 4096；若同时填写 SSD 缓存目录和配额，面板会提示并隐式禁用 SSD，启动时不传 SSD 参数。改为正数 Host 缓存后 SSD 恢复生效
- KVMem 查询重放模式默认改为 `legacy`；`auto` 在当前 worker 的带 system prompt 短请求中可能丢失用户问题，`legacy` 已实测能正确看到用户提问
- 设置保存到 `C:\AI\ai_panel.settings.json`

### 托盘与开机自启

- 关闭主窗口时默认隐藏到系统托盘，不退出服务
- 托盘图标右键菜单：
  - 显示 AI 面板
  - 启动 / 停止稠密模型
  - 启动 / 停止混合专家模型
  - 启动 / 停止图像模型
  - 退出 AI 面板
- 主页「开机自启设置」提供「开启自启」开关；关闭时三个开机自启模型选项隐藏并忽略，开启后显示稠密 / 混合专家 / 图像三选一
- 三个开机自启模型选项只能选择一个；Windows 登录时只启动所选的那一个
- 每次从托盘打开面板，都会显示当前运行模型的信息页；没有模型运行则显示主页
- 开机自启写入当前用户的 `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`，启动时隐藏到托盘

### 图像网关

- 图像网关信息页：网关状态、模型 ID、ComfyUI 加载状态、能力列表、GPU、最近任务和日志
- 图像网关设置页：
  - API Key
  - 空闲释放秒数
  - ComfyUI 根目录、Python 解释器
  - `conserve_memory`
  - 保留 VRAM（GB，默认 1；范围 0–4；0 表示不预留，conserve_memory 开启时生效）
  - `use_sage_attention`
  - 视频服务端口
  - 模型 ID、质量/Turbo UNet、CLIP、VAE、ControlNet 补丁
- 图像网关设置页使用受限高度的滚动区域，底部保存栏固定在窗口内，底部权重字段可滚动查看
- 图像网关 API Key 支持随机生成、显示或隐藏和复制（至少 16 位）
- 保存到 `C:\AI\CreativeModels\gateway-config.json`，保存前备份到 `C:\AI\backups\gateway-config-*.json`
- 兼容 `dsh-qwen-studio` 3.1.3 的 `dsh-qwen` v1 协议

> 图像网关仍只支持 Qwen Image 2.1 兼容工作流；文件名可以配置，但不能把完全不同架构的图像模型直接塞进这个工作流。

## 默认目录约定

当前源码内置以下默认路径（位于 `MainWindow.xaml.cs` 顶部常量）：

```text
C:\AI\AIPanel.exe
C:\AI\ai_panel.settings.json

C:\AI\KVMem\workers\llamacpp\llama-kvmem-server.exe
C:\AI\KVMem\qwen_nothink_proxy.py
C:\AI\KVMem\kvmem-v0.20.poly2\tools\polystrata\server.py
C:\AI\KVMem\kvmem-v0.20.poly2\workers\polystrata\strata-poly.exe
C:\AI\models\<model>\*.gguf
C:\AI\models\Qwen4-35B-A3B\*.gguf

C:\AI\CreativeModels\qwen_gateway.py
C:\AI\CreativeModels\qwen_workflow.py
C:\AI\CreativeModels\gateway-config.json
C:\AI\CreativeModels\venv\Scripts\python.exe
```

如果你的目录不同，请修改 `MainWindow.xaml.cs` 顶部这些常量后重新构建：

```csharp
WorkerPath
ProxyScriptPath
DefaultModelPath
DefaultMmprojPath
GatewayDir
GatewayPy
GatewayPython
GatewayConfigPath
ConfigPath
```

## 依赖

### 构建依赖

- .NET SDK 8.0
- Windows Desktop Runtime（构建机通常随 SDK 安装）
- PowerShell（用于 `build.ps1`）

仓库不包含模型权重、KVMem worker、ComfyUI、Python Venv。

### 模型运行依赖

- KVMem llama.cpp worker（可执行文件位于 `C:\AI\KVMem\workers\llamacpp\llama-kvmem-server.exe`）
- KVMem PolyStrata 运行时（`C:\AI\KVMem\kvmem-v0.20.poly2`）
- GGUF 模型文件
- 可选 `mmproj-*.gguf`
- Python 3（双端口模式下的不思考代理脚本需要）

### 图像网关依赖

- Python + aiohttp + Pillow
- ComfyUI 与 Qwen Image 2.1 权重
- 本仓库 `gateway/` 下的 `qwen_gateway.py`、`qwen_workflow.py`
- `gateway-config.json`

## 构建

在仓库根目录执行：

```powershell
dotnet build -c Release
```

或生成单文件自包含版：

```powershell
.\build.ps1
```

输出：

```text
publish\AIPanel.exe
```

`publish`、`bin`、`obj`、`*.settings.json`、`gateway-config.json` 和日志文件已被 `.gitignore` 排除。

## 快速开始

### 1. 准备模型

把 KVMem worker 放到默认路径，并准备 GGUF 模型。

双端口模式还需要把仓库里的代理脚本复制到：

```text
C:\AI\KVMem\qwen_nothink_proxy.py
```

### 2. 启动面板

运行 `AIPanel.exe`。默认打开「信息」页。

进入「设置」：

- 选择模型文件，面板会自动查找同目录 `mmproj-*.gguf`
- 调整参数
- 点击「保存」，配置写入 `ai_panel.settings.json`

### 3. 启动模型

回到「信息」页点击「启动模型」。

双端口开启时：

- `8081`：思考
- `8080`：不思考（代理）

关闭双端口时使用「端口」字段的单端口模式。

### 4. 配置图像网关

把 `gateway/` 下的两个 Python 文件复制到 `C:\AI\CreativeModels`，并准备：

```powershell
Copy-Item .\config\gateway-config.example.json C:\AI\CreativeModels\gateway-config.json
```

编辑 `gateway-config.json`，把 `api_key` 改成至少 16 位的随机密钥。

在面板的「图像网关 → 设置」中确认路径、模型和端口，保存后点击「启动图像网关」。

如果使用 `dsh-qwen-studio` 3.1.3：

```text
接口地址：http://127.0.0.1:19488/v1
模型名：  qwen-image-2.1-int8
API Key： 与 gateway-config.json 中的 api_key 一致
```

## 图像网关后端说明

`gateway/` 中的 `qwen_gateway.py` 与 `qwen_workflow.py` 来自 **dsh-qwen-studio 3.1.3** 的 Apache-2.0 后端，并做了向后兼容的模型配置扩展：

- `gateway-config.json` 可选覆盖 `model_id`
- 可选覆盖质量/Turbo UNet、CLIP、VAE、ControlNet 文件名
- `/qwen/health` 额外返回 `model`

`dsh-qwen` 协议、端点、features、调度器和返回字段保持不变。插件要求的协议检查为：

```text
protocol: dsh-qwen
version: 1
features: lora, controlnet, mask, img2img, negative_prompt, guidance, progress, cancel,
          reference_edit, multi_image, turbo
schedulers: linear, flow_match_euler_discrete, seedvr2_euler
```

完整许可与上游声明见：

```text
gateway/LICENSE
gateway/NOTICE
gateway/LICENSES/
```

## 项目结构

```text
.
├─ AIPanel.csproj
├─ App.xaml / App.xaml.cs
├─ MainWindow.xaml / MainWindow.xaml.cs
├─ GgufReader.cs
├─ PanelSettings.cs
├─ SpeedChart.cs
├─ Assets/app.ico
├─ proxy/qwen_nothink_proxy.py
├─ gateway/qwen_gateway.py
├─ gateway/qwen_workflow.py
├─ gateway/LICENSE, NOTICE, LICENSES/
├─ config/gateway-config.example.json
├─ docs/
├─ .github/workflows/build.yml
└─ build.ps1
```

## 安全与隐私

- 仓库不包含真实 API Key、用户配置、模型权重和本机日志。
- `ai_panel.settings.json` 和 `gateway-config.json` 由运行时生成或由使用者自行配置，已加入 `.gitignore`。
- 网关默认只监听 `127.0.0.1`；模型双端口可绑定 `0.0.0.0`，局域网共享前请自行确认网络环境与 API Key。

## 许可

- 根目录项目代码：MIT License，见 `LICENSE`
- `gateway/` 下的后端衍生代码：Apache License 2.0，见 `gateway/LICENSE` 与 `gateway/NOTICE`
- `gateway/LICENSES/` 保留上游随包附带的第三方许可文件
- 模型权重、KVMem worker、ComfyUI、Python 环境不在本仓库内，各自遵循其原始许可

---

AIPanel 是一个本地工具，不提供模型权重，也不代表任何模型、插件或服务提供方的官方发行版。

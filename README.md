# AIPanel

面向 Windows 的本地 AI 面板：深色 Fluent/WPF 界面，用于管理 KVMem / llama.cpp 模型服务、查看实时 Token 速度与资源占用，并管理 Qwen Image 2.1 图像网关。

> 版本：2.5.4  
> 平台：Windows 10/11 x64  
> 界面：WPF / Fluent 深色主题

直接下载：[最新 Release](https://github.com/fyhbauyg/AIPanel/releases/latest)

## 界面预览

信息页：服务状态、Token 生成速度曲线、Prompt 预填充速度曲线、GPU/内存、KVMem 缓存。

![信息页](docs/info-page.png)

设置页：每个参数都有推荐值、范围和说明。

![设置页](docs/settings-page.png)

启动与托盘页：开机自启、自动启动语言模型、自动启动图像模型。

![启动与托盘](docs/tray-settings.png)

图像网关信息页：

![图像网关信息页](docs/gateway-info.png)

图像网关设置页：

![图像网关设置页](docs/gateway-settings.png)

## 功能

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
  - 启动 / 停止语言模型
  - 启动 / 停止图像网关
  - 退出 AI 面板
- 设置页「启动与托盘」提供三个开关：
  - 开机自启
  - 自动启动语言模型
  - 自动启动图像模型
- 开机自启关闭时，后两个开关自动变灰并忽略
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
C:\AI\models\<model>\*.gguf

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

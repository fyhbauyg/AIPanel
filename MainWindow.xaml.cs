using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using Ellipse = System.Windows.Shapes.Ellipse;
using WinForms = System.Windows.Forms;
using Drawing = System.Drawing;

namespace AIPanel;

public partial class MainWindow : Window
{
    private const string WorkerPath = @"C:\AI\KVMem\workers\llamacpp\llama-kvmem-server.exe";
    private const string ProxyScriptPath = @"C:\AI\KVMem\qwen_nothink_proxy.py";
    private const string DefaultModelPath = @"C:\AI\models\Qwen3.5-9B\Qwen3.5-9B-Q4_K_M.gguf";
    private const string DefaultMmprojPath = @"C:\AI\models\Qwen3.5-9B\mmproj-Qwen3.5-9B-Uncensored-HauhauCS-Aggressive-BF16.gguf";
    private const string GatewayDir = @"C:\AI\CreativeModels";
    private const string GatewayPy = @"C:\AI\CreativeModels\qwen_gateway.py";
    private const string GatewayPython = @"C:\AI\CreativeModels\venv\Scripts\python.exe";
    private const string GatewayConfigPath = @"C:\AI\CreativeModels\gateway-config.json";
    private const string ConfigPath = @"C:\AI\ai_panel.settings.json";
    private const int GatewayPort = 19488;
    private const int ComfyPort = 19489;
    private const int ChartPoints = 80;
    private const string AutoStartRegistryPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string AutoStartValueName = "AIPanel";

    private static readonly HttpClient Http = new(new SocketsHttpHandler { UseProxy = false })
    {
        Timeout = TimeSpan.FromSeconds(2)
    };

    private Process? _modelProcess;
    private Process? _proxyProcess;
    private Process? _gatewayProcess;
    private Process? _moeProcess;
    private Process? _moeProxyProcess;
    private int _activeModelPort = 18213;
    private int _activeProxyPort;
    private DispatcherTimer _statusTimer = null!;
    private DispatcherTimer _infoTimer = null!;
    private bool _loaded;
    private bool _closing;
    private bool _statusBusy;
    private bool _infoBusy;
    private string _detectedModelPath = "";
    private string? _buildError;
    private GgufSummary? _modelSummary;

    private readonly List<double> _decodeHistory = new();
    private readonly List<double> _prefillHistory = new();
    private readonly List<double> _cpuHistory = new();
    private readonly List<double> _moeDecodeHistory = new();
    private readonly List<double> _moePrefillHistory = new();
    private readonly List<double> _gwGpuMemHistory = new();
    private readonly List<double> _gwGpuUtilHistory = new();
    private DateTime? _lastSlotSampleUtc;
    private DateTime? _lastCpuSampleUtc;
    private ulong _lastCpuIdle;
    private ulong _lastCpuKernel;
    private ulong _lastCpuUser;
    private int _lastDecoded = -1;
    private int _lastPromptProcessed = -1;
    private DateTime? _modelStartedAt;
    private DateTime _lastGpuSampleUtc = DateTime.MinValue;
    private GpuMetrics? _lastGpuMetrics;
    private WinForms.NotifyIcon? _trayIcon;
    private WinForms.ContextMenuStrip? _trayMenu;
    private WinForms.ToolStripMenuItem? _trayShowItem;
    private WinForms.ToolStripMenuItem? _trayStartModelItem;
    private WinForms.ToolStripMenuItem? _trayStopModelItem;
    private WinForms.ToolStripMenuItem? _trayStartGatewayItem;
    private WinForms.ToolStripMenuItem? _trayStopGatewayItem;
    private WinForms.ToolStripMenuItem? _trayStartMoeItem;
    private WinForms.ToolStripMenuItem? _trayStopMoeItem;
    private WinForms.ToolStripMenuItem? _trayExitItem;
    private bool _startupMode;
    private bool _exitRequested;
    private bool _trayHintShown;
    private bool _suppressAutoStartEvents;

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetSystemTimes(out FILETIME idleTime, out FILETIME kernelTime, out FILETIME userTime);

    [StructLayout(LayoutKind.Sequential)]
    private struct FILETIME
    {
        public uint dwLowDateTime;
        public uint dwHighDateTime;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MEMORYSTATUSEX
    {
        public uint dwLength;
        public uint dwMemoryLoad;
        public ulong ullTotalPhys;
        public ulong ullAvailPhys;
        public ulong ullTotalPageFile;
        public ulong ullAvailPageFile;
        public ulong ullTotalVirtual;
        public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;
    }

    private readonly record struct GpuMetrics(int Utilization, long MemoryUsedMiB, long MemoryTotalMiB, double TemperatureC);

    private enum PageView
    {
        Home,
        Info,
        Settings,
        Moe,
        Gateway
    }

    public MainWindow(bool startupMode = false)
    {
        _startupMode = startupMode;
        InitializeComponent();
        ShowPage(PageView.Home);
        InitCombos();
        LoadConfig();
        LoadGatewayConfig();

        _statusTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1500) };
        _statusTimer.Tick += StatusTimer_Tick;
        _statusTimer.Start();

        _infoTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1500) };
        _infoTimer.Tick += InfoTimer_Tick;
        _infoTimer.Start();

        Loaded += MainWindow_Loaded;
    }

    private void InitCombos()
    {
        FaCombo.ItemsSource = new[] { "on", "off", "auto" };
        FaCombo.SelectedItem = "on";

        KvTypeCombo.ItemsSource = new[] { "f16", "f32", "q8_0", "q5_0", "q4_0" };
        KvTypeCombo.SelectedItem = "q4_0";

        MoeKvTypeBox.ItemsSource = new[] { "f16", "q8_0", "int8", "int8k", "fp8" };
        MoeKvTypeBox.SelectedItem = "q8_0";

        MoeThinkingBox.ItemsSource = new[] { "off", "on", "default" };
        MoeThinkingBox.SelectedItem = "off";

        BlockCombo.ItemsSource = new[] { "32", "64", "128" };
        BlockCombo.SelectedItem = "128";

        ScoreAggCombo.ItemsSource = new[] { "mean", "max" };
        ScoreAggCombo.SelectedItem = "max";

        MethodCombo.ItemsSource = new[] { "retrieval", "recency" };
        MethodCombo.SelectedItem = "retrieval";

        ReplayCombo.ItemsSource = new[] { "auto", "legacy" };
        ReplayCombo.SelectedItem = "legacy";

        PolicyCombo.ItemsSource = new[] { "user", "legacy" };
        PolicyCombo.SelectedItem = "user";

        LoadModeCombo.ItemsSource = new[] { "auto", "none", "mmap", "mlock", "mmap+mlock", "dio" };
        LoadModeCombo.SelectedItem = "auto";
    }

    private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        _loaded = true;
        _detectedModelPath = ModelPathBox.Text.Trim();
        UpdateModelInfoText();
        UpdateCommandPreview();
        ApplyAutoStartStateFromRegistry();
        UpdateDualPortUi();
        UpdateCpuOnlyUi();
        InitializeTrayIcon();
        HookEvents();
        if (_startupMode)
            HideToTray();
        else
            ShowPage(PageView.Home);
        await UpdateStatusAsync();
        await UpdateInfoAsync();
        await UpdateGatewayInfoAsync();
        await UpdateMoeMetricsAsync();
        UpdateMoeInfoUi();
        if (_startupMode && AutoStartCheck.IsChecked == true)
        {
            string backend = GetAutoStartBackend();
            if (backend == "dense")
                await StartModelAsync();
            else if (backend == "moe")
                await StartMoeAsync();
            else if (backend == "image")
                await StartGatewayAsync();
        }
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        try
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            int dark = 1;
            DwmSetWindowAttribute(hwnd, 20, ref dark, Marshal.SizeOf<int>());
            int corner = 2;
            DwmSetWindowAttribute(hwnd, 33, ref corner, Marshal.SizeOf<int>());
        }
        catch
        {
        }
    }

    // ---------- Window chrome ----------

    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2)
        {
            ToggleMaximize();
            return;
        }
        if (WindowState == WindowState.Maximized)
            WindowState = WindowState.Normal;
        try
        {
            DragMove();
        }
        catch
        {
        }
    }

    private void ToggleMaximize()
    {
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    }

    private void MinButton_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void MaxButton_Click(object sender, RoutedEventArgs e) => ToggleMaximize();

    private void CloseButton_Click(object sender, RoutedEventArgs e) => Close();

    protected override void OnStateChanged(EventArgs e)
    {
        base.OnStateChanged(e);
        if (MaxGlyph != null)
            MaxGlyph.Text = WindowState == WindowState.Maximized ? "\uE923" : "\uE922";
    }

    // ---------- Navigation ----------

    private void NavHome_Click(object sender, RoutedEventArgs e) => ShowPage(PageView.Home);

    private void NavInfo_Click(object sender, RoutedEventArgs e) => ShowModelTab(info: true);

    private void NavSettings_Click(object sender, RoutedEventArgs e) => ShowModelTab(info: false);

    private void ShowModelTab(bool info)
    {
        if (MoePage.Visibility == Visibility.Visible)
        {
            MoeTabs.SelectedIndex = info ? 0 : 1;
            UpdateNavSelection();
            return;
        }
        if (GatewayPage.Visibility == Visibility.Visible)
        {
            GatewayTabs.SelectedIndex = info ? 0 : 1;
            UpdateNavSelection();
            return;
        }
        ShowPage(info ? PageView.Info : PageView.Settings);
    }

    private void UpdateNavSelection()
    {
        bool info = InfoPage.Visibility == Visibility.Visible ||
                    (MoePage.Visibility == Visibility.Visible && MoeTabs.SelectedIndex == 0) ||
                    (GatewayPage.Visibility == Visibility.Visible && GatewayTabs.SelectedIndex == 0);
        bool settings = SettingsPage.Visibility == Visibility.Visible ||
                        (MoePage.Visibility == Visibility.Visible && MoeTabs.SelectedIndex == 1) ||
                        (GatewayPage.Visibility == Visibility.Visible && GatewayTabs.SelectedIndex == 1);
        NavInfo.Tag = info ? "active" : null;
        NavSettings.Tag = settings ? "active" : null;
        var primary = (Style)FindResource("PrimaryButtonStyle");
        var subtle = (Style)FindResource("SubtleButtonStyle");
        if (MoePage.Visibility == Visibility.Visible)
        {
            bool moeInfo = MoeTabs.SelectedIndex == 0;
            MoeInfoTabButton.Style = moeInfo ? primary : subtle;
            MoeSettingsTabButton.Style = moeInfo ? subtle : primary;
        }
        if (GatewayPage.Visibility == Visibility.Visible)
        {
            bool gwInfo = GatewayTabs.SelectedIndex == 0;
            GwInfoTabButton.Style = gwInfo ? primary : subtle;
            GwSettingsTabButton.Style = gwInfo ? subtle : primary;
        }
    }

    private void ShowPage(PageView page)
    {
        Sidebar.Visibility = Visibility.Collapsed;
        SidebarColumn.Width = new GridLength(0);
        HomePage.Visibility = page == PageView.Home ? Visibility.Visible : Visibility.Collapsed;
        InfoPage.Visibility = page == PageView.Info ? Visibility.Visible : Visibility.Collapsed;
        SettingsPage.Visibility = page == PageView.Settings ? Visibility.Visible : Visibility.Collapsed;
        MoePage.Visibility = page == PageView.Moe ? Visibility.Visible : Visibility.Collapsed;
        GatewayPage.Visibility = page == PageView.Gateway ? Visibility.Visible : Visibility.Collapsed;

        UpdateNavSelection();
    }

    private void HomeDenseInfo_Click(object sender, RoutedEventArgs e) => ShowPage(PageView.Info);

    private void HomeDenseSettings_Click(object sender, RoutedEventArgs e) => ShowPage(PageView.Settings);

    private void HomeMoeInfo_Click(object sender, RoutedEventArgs e)
    {
        ShowPage(PageView.Moe);
        MoeTabs.SelectedIndex = 0;
        UpdateNavSelection();
    }

    private void HomeMoeSettings_Click(object sender, RoutedEventArgs e)
    {
        ShowPage(PageView.Moe);
        MoeTabs.SelectedIndex = 1;
        UpdateNavSelection();
    }

    private void HomeImageInfo_Click(object sender, RoutedEventArgs e)
    {
        ShowPage(PageView.Gateway);
        GatewayTabs.SelectedIndex = 0;
        UpdateNavSelection();
    }

    private void HomeImageSettings_Click(object sender, RoutedEventArgs e)
    {
        ShowPage(PageView.Gateway);
        GatewayTabs.SelectedIndex = 1;
        UpdateNavSelection();
    }

    // ---------- Model selection ----------

    private void BrowseModel_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "选择 GGUF 模型文件",
            Filter = "GGUF 模型 (*.gguf)|*.gguf|所有文件 (*.*)|*.*",
            CheckFileExists = true
        };
        try
        {
            if (!string.IsNullOrWhiteSpace(ModelPathBox.Text))
            {
                var dir = Path.GetDirectoryName(ModelPathBox.Text.Trim());
                if (!string.IsNullOrWhiteSpace(dir) && Directory.Exists(dir))
                    dialog.InitialDirectory = dir;
            }
        }
        catch
        {
        }

        if (dialog.ShowDialog(this) == true)
            ApplyModelSelection(dialog.FileName, force: true);
    }

    private void ModelPathBox_LostFocus(object sender, RoutedEventArgs e)
    {
        ApplyModelSelection(ModelPathBox.Text.Trim(), force: false);
    }

    private void BrowseMmproj_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "选择视觉投影 mmproj 文件",
            Filter = "GGUF 视觉投影 (*.gguf)|*.gguf|所有文件 (*.*)|*.*",
            CheckFileExists = true
        };
        try
        {
            var model = ModelPathBox.Text.Trim();
            var dir = Path.GetDirectoryName(model);
            if (!string.IsNullOrWhiteSpace(dir) && Directory.Exists(dir))
                dialog.InitialDirectory = dir;
        }
        catch
        {
        }

        if (dialog.ShowDialog(this) == true)
        {
            MmprojPathBox.Text = dialog.FileName;
            UpdateCommandPreview();
        }
    }

    private void ClearMmproj_Click(object sender, RoutedEventArgs e)
    {
        MmprojPathBox.Text = "";
        UpdateCommandPreview();
    }

    private void ApplyModelSelection(string path, bool force)
    {
        path = path.Trim();
        if (ModelPathBox.Text != path)
            ModelPathBox.Text = path;

        if (path.Length == 0)
        {
            _detectedModelPath = "";
            UpdateModelInfoText();
            UpdateCommandPreview();
            return;
        }

        if (!File.Exists(path))
        {
            UpdateModelInfoText();
            UpdateCommandPreview();
            return;
        }

        bool changed = force || !string.Equals(path, _detectedModelPath, StringComparison.OrdinalIgnoreCase);
        _detectedModelPath = path;

        if (changed)
        {
            var info = GgufReader.TryRead(path);
            if (info != null && info.ContextLength > 0)
                ContextBox.Text = info.ContextLength.ToString(CultureInfo.InvariantCulture);

            var alias = SuggestAlias(path);
            if (alias.Length > 0)
                AliasBox.Text = alias;

            var mmproj = FindMmproj(path);
            if (mmproj.Length > 0)
                MmprojPathBox.Text = mmproj;
        }

        UpdateModelInfoText();
        UpdateCommandPreview();
    }

    private static string SuggestAlias(string modelPath)
    {
        var stem = Path.GetFileNameWithoutExtension(modelPath);
        foreach (var prefix in new[] { "Qwen3.5", "Qwen3.6", "Qwen3.8", "Qwen4", "Gemma4", "GLM-4.7", "GLM-4.6", "GPT-OSS" })
        {
            if (stem.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                return prefix.StartsWith("Qwen", StringComparison.OrdinalIgnoreCase) ? "qwen" : prefix;
        }
        return stem;
    }

    private static long ReadModelContextLimit(string modelPath)
    {
        string path = CleanPathValue(modelPath);
        if (path.Length == 0 || !File.Exists(path))
            return 0;
        return GgufReader.TryRead(path)?.ContextLength ?? 0;
    }

    private void ApplyMoeContextFromModel()
    {
        long maxContext = ReadModelContextLimit(MoeModelPathBox.Text);
        if (maxContext > 0)
            MoeContextBox.Text = maxContext.ToString(CultureInfo.InvariantCulture);
    }

    private static string FindMmproj(string modelPath)
    {
        try
        {
            var dir = Path.GetDirectoryName(modelPath);
            if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir))
                return "";

            var files = Directory.GetFiles(dir, "mmproj*.gguf", SearchOption.TopDirectoryOnly);
            if (files.Length == 0)
                files = Directory.GetFiles(dir, "*.gguf", SearchOption.TopDirectoryOnly)
                    .Where(f => Path.GetFileName(f).Contains("mmproj", StringComparison.OrdinalIgnoreCase))
                    .ToArray();
            if (files.Length == 0)
                return "";

            var modelStem = Path.GetFileNameWithoutExtension(modelPath);
            return files
                .OrderByDescending(f => Path.GetFileName(f).Contains(modelStem, StringComparison.OrdinalIgnoreCase))
                .ThenBy(f => f.Length)
                .FirstOrDefault() ?? "";
        }
        catch
        {
            return "";
        }
    }

    private void UpdateModelInfoText()
    {
        var path = ModelPathBox.Text.Trim();
        if (path.Length == 0)
        {
            _modelSummary = null;
            ModelInfoText.Text = "尚未选择模型文件";
            return;
        }
        if (!File.Exists(path))
        {
            _modelSummary = null;
            ModelInfoText.Text = "模型文件不存在：" + path;
            return;
        }

        var filename = Path.GetFileName(path);
        var info = GgufReader.TryRead(path);
        _modelSummary = info;
        if (info == null)
        {
            ModelInfoText.Text = $"已选择 {filename}（未能读取 GGUF 元数据）";
            return;
        }

        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(info.Name)) parts.Add(info.Name);
        if (!string.IsNullOrWhiteSpace(info.Architecture)) parts.Add("架构 " + info.Architecture);
        if (info.BlockCount > 0) parts.Add(info.BlockCount + " 层");
        if (info.ContextLength > 0) parts.Add("原生上下文 " + info.ContextLength.ToString("N0", CultureInfo.InvariantCulture));
        if (parts.Count == 0) parts.Add(filename);
        ModelInfoText.Text = "已识别：" + string.Join(" · ", parts);
    }

    // ---------- Command building ----------

    private List<string> BuildModelArgs(bool preview, out string? error)
    {
        _buildError = null;
        var args = BuildModelArgsCore(preview);
        error = _buildError;
        return args;
    }

    private List<string> BuildModelArgsCore(bool preview)
    {
        var args = new List<string>();
        bool dualPort = DualPortCheck.IsChecked == true;

        bool ReqIntBox(TextBox box, string name, int min, int max, out int value)
        {
            var text = box.Text.Trim();
            if (!int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out value) || value < min || value > max)
            {
                _buildError = $"{name} 需为 {min}–{max} 的整数";
                return false;
            }
            return true;
        }

        bool ReqIntText(string text, string name, int min, int max, out int value)
        {
            if (!int.TryParse(text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out value) || value < min || value > max)
            {
                _buildError = $"{name} 需为 {min}–{max} 的整数";
                return false;
            }
            return true;
        }

        bool ReqDoubleBox(TextBox box, string name, double min, double max, out double value)
        {
            if (!double.TryParse(box.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out value) || value < min || value > max)
            {
                _buildError = $"{name} 需为 {min}–{max} 的数字";
                return false;
            }
            return true;
        }

        string model = ModelPathBox.Text.Trim();
        model = CleanPathValue(model);
        if (model.Length == 0)
        {
            _buildError = "请选择模型文件";
            return args;
        }

        args.Add("-m");
        args.Add(model);

        string alias = AliasBox.Text.Trim();
        if (alias.Length > 0)
        {
            args.Add("-a");
            args.Add(alias);
        }

        string host = HostBox.Text.Trim();
        if (host.Length == 0)
        {
            _buildError = "监听地址不能为空";
            return args;
        }
        args.Add("--host");
        args.Add(host);

        int port;
        if (dualPort)
        {
            if (!ReqIntBox(ThinkPortBox, "思考端口", 1, 65535, out port))
                return args;
            if (!ReqIntBox(NoThinkPortBox, "不思考端口", 1, 65535, out int noThinkPort))
                return args;
            if (noThinkPort == port)
            {
                _buildError = "思考端口与不思考端口不能相同";
                return args;
            }
        }
        else if (!ReqIntBox(PortBox, "端口", 1, 65535, out port))
        {
            return args;
        }
        args.Add("--port");
        args.Add(port.ToString(CultureInfo.InvariantCulture));

        string apiKey = GetModelApiKey();
        if (apiKey.Length > 0)
        {
            args.Add("--api-key");
            args.Add(preview ? "********" : apiKey);
        }

        if (!ReqIntBox(ContextBox, "上下文长度", 1, 1048576, out int context))
            return args;
        args.Add("-c");
        args.Add(context.ToString(CultureInfo.InvariantCulture));

        int ngl = 0;
        if (CpuOnlyCheck.IsChecked != true)
        {
            if (!ReqIntBox(NglBox, "GPU 层数", 0, 9999, out ngl))
                return args;
        }
        args.Add("-ngl");
        args.Add(ngl.ToString(CultureInfo.InvariantCulture));

        var fa = FaCombo.SelectedItem as string ?? "on";
        args.Add("-fa");
        args.Add(fa);

        if (!ReqIntBox(BatchBox, "批大小 -b", 1, 65536, out int batch))
            return args;
        if (!ReqIntBox(UbatchBox, "微批 -ub", 1, 65536, out int ubatch))
            return args;
        if (ubatch > batch)
        {
            _buildError = "微批 -ub 不能大于批大小 -b";
            return args;
        }
        args.Add("-b");
        args.Add(batch.ToString(CultureInfo.InvariantCulture));
        args.Add("-ub");
        args.Add(ubatch.ToString(CultureInfo.InvariantCulture));

        if (!ReqIntBox(MaxTokensBox, "最大输出 token", 1, 1048576, out int maxTokens))
            return args;
        args.Add("-n");
        args.Add(maxTokens.ToString(CultureInfo.InvariantCulture));

        if (!ReqIntBox(ParallelBox, "并发槽位", 1, 4, out int parallel))
            return args;
        args.Add("-np");
        args.Add(parallel.ToString(CultureInfo.InvariantCulture));

        args.Add("--kv-dtype");
        args.Add(KvTypeCombo.SelectedItem as string ?? "q4_0");

        if (!ReqIntBox(ThreadsBox, "CPU 线程", 0, 1024, out int threads))
            return args;
        args.Add("-t");
        args.Add(threads.ToString(CultureInfo.InvariantCulture));

        if (!string.IsNullOrWhiteSpace(ThreadsBatchBox.Text))
        {
            if (!ReqIntBox(ThreadsBatchBox, "CPU 批处理线程", 1, 1024, out int threadsBatch))
                return args;
            args.Add("-tb");
            args.Add(threadsBatch.ToString(CultureInfo.InvariantCulture));
        }

        if (!ReqIntBox(ThreadsHttpBox, "HTTP 工作线程", 0, 1024, out int threadsHttp))
            return args;
        args.Add("--threads-http");
        args.Add(threadsHttp.ToString(CultureInfo.InvariantCulture));

        args.Add("-lm");
        args.Add(LoadModeCombo.SelectedItem as string ?? "auto");

        if (KvMemCheck.IsChecked != false)
        {
            args.Add("--kvmem");

            string diskPath = CleanPathValue(DiskPathBox.Text);
            if (!ReqIntBox(DiskMibBox, "SSD 配额", 0, 1048576, out int diskMib))
                return args;
            string hostText = HostMibBox.Text.Trim();
            int hostMib;
            if (hostText.Length == 0)
                hostMib = 0;
            else if (!ReqIntBox(HostMibBox, "KVMem Host 缓存", 0, 1048576, out hostMib))
                return args;
            // The worker rejects SSD when Host is 0/omitted. Keep the user's Host=0
            // and implicitly drop the SSD layer instead of silently changing Host.
            if (hostMib > 0 && diskMib > 0 && diskPath.Length == 0)
            {
                _buildError = "设置 SSD 配额时需要填写 SSD 缓存目录";
                return args;
            }
            bool diskEnabled = hostMib > 0 && diskPath.Length > 0 && diskMib > 0;

            if (!ReqIntText(BlockCombo.SelectedItem as string ?? "128", "KVMem 块大小", 1, 1048576, out int block))
                return args;
            args.Add("--kvmem-block-tokens");
            args.Add(block.ToString(CultureInfo.InvariantCulture));

            if (!ReqIntBox(BudgetBox, "KVMem 工作集 B", 0, 1048576, out int budget))
                return args;
            args.Add("--kvmem-budget");
            args.Add(budget.ToString(CultureInfo.InvariantCulture));

            if (!ReqIntBox(ReserveBox, "KVMem 生成预留 R", 0, 1048576, out int reserve))
                return args;
            args.Add("--kvmem-gen-reserve");
            args.Add(reserve.ToString(CultureInfo.InvariantCulture));

            if (hostMib > 0)
            {
                args.Add("--kvmem-host-mib");
                args.Add(hostMib.ToString(CultureInfo.InvariantCulture));
            }

            if (!ReqIntBox(SinkBox, "KVMem Sink", 0, 1048576, out int sink))
                return args;
            args.Add("--kvmem-sink-tokens");
            args.Add(sink.ToString(CultureInfo.InvariantCulture));

            if (!ReqIntBox(RecentBox, "KVMem Recent", 0, 1048576, out int recent))
                return args;
            args.Add("--kvmem-recent-tokens");
            args.Add(recent.ToString(CultureInfo.InvariantCulture));

            args.Add("--kvmem-method");
            args.Add(MethodCombo.SelectedItem as string ?? "retrieval");

            if (LrfuCheck.IsChecked == true)
            {
                args.Add("--kvmem-lrfu");
                if (!ReqDoubleBox(LambdaBox, "LRFU 衰减", 0, 1, out double lambda))
                    return args;
                args.Add("--kvmem-lrfu-lambda");
                args.Add(lambda.ToString("0.###", CultureInfo.InvariantCulture));
                if (!ReqDoubleBox(TopFracBox, "LRFU 命中比例", 0.0001, 1, out double topFrac))
                    return args;
                args.Add("--kvmem-lrfu-top-frac");
                args.Add(topFrac.ToString("0.###", CultureInfo.InvariantCulture));
            }

            args.Add("--kvmem-score-agg");
            args.Add(ScoreAggCombo.SelectedItem as string ?? "max");

            if (!ReqIntBox(QueryLastBox, "查询回退长度", 0, 1048576, out int queryLast))
                return args;
            args.Add("--kvmem-query-last");
            args.Add(queryLast.ToString(CultureInfo.InvariantCulture));

            if (!ReqIntBox(QueryMaxBox, "查询最大 token", 0, 1048576, out int queryMax))
                return args;
            args.Add("--kvmem-query-max-tokens");
            args.Add(queryMax.ToString(CultureInfo.InvariantCulture));

            args.Add("--kvmem-query-replay");
            args.Add(ReplayCombo.SelectedItem as string ?? "auto");

            args.Add("--kvmem-query-policy");
            args.Add(PolicyCombo.SelectedItem as string ?? "user");

            if (!ReqDoubleBox(GpuRatioBox, "GPU 预算比例", 0, 1, out double gpuRatio))
                return args;
            args.Add("--kvmem-gpu-ratio");
            args.Add(gpuRatio.ToString("0.###", CultureInfo.InvariantCulture));

            if (!ReqDoubleBox(CpuGbBox, "CPU 溢出缓存", 0, 1024, out double cpuGb))
                return args;
            args.Add("--kvmem-cpu-gb");
            args.Add(cpuGb.ToString("0.###", CultureInfo.InvariantCulture));

            if (diskEnabled)
            {
                args.Add("--kvmem-disk-path");
                args.Add(diskPath);
                args.Add("--kvmem-disk-mib");
                args.Add(diskMib.ToString(CultureInfo.InvariantCulture));
            }
        }
        else
        {
            args.Add("--no-kvmem");
        }

        string mmproj = CleanPathValue(MmprojPathBox.Text);
        if (mmproj.Length > 0)
        {
            args.Add("--mmproj");
            args.Add(mmproj);
            args.Add(MmprojCpuCheck.IsChecked == true ? "--no-mmproj-offload" : "--mmproj-offload");

            if (ImageMinBox.Text.Trim().Length > 0)
            {
                if (!ReqIntBox(ImageMinBox, "最小图像 token", 1, 1048576, out int imageMin))
                    return args;
                args.Add("--image-min-tokens");
                args.Add(imageMin.ToString(CultureInfo.InvariantCulture));
            }
            if (ImageMaxBox.Text.Trim().Length > 0)
            {
                if (!ReqIntBox(ImageMaxBox, "最大图像 token", 1, 1048576, out int imageMax))
                    return args;
                if (int.TryParse(ImageMinBox.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int imageMin2) && imageMax < imageMin2)
                {
                    _buildError = "最大图像 token 不能小于最小图像 token";
                    return args;
                }
                args.Add("--image-max-tokens");
                args.Add(imageMax.ToString(CultureInfo.InvariantCulture));
            }
        }

        if (dualPort)
        {
            args.Add("--enable-thinking");
            args.Add("--reasoning-budget");
            args.Add("-1");
        }
        else
        {
            if (!ReqIntBox(ReasoningBudgetBox, "思考预算", -1, 1048576, out int reasoningBudget))
                return args;
            args.Add("--reasoning-budget");
            args.Add(reasoningBudget.ToString(CultureInfo.InvariantCulture));

            string reasoningMsg = ReasoningMsgBox.Text.Trim();
            if (reasoningMsg.Length > 0)
            {
                args.Add("--reasoning-budget-message");
                args.Add(reasoningMsg);
            }
        }

        string extra = ExtraArgsBox.Text;
        if (!string.IsNullOrWhiteSpace(extra))
        {
            args.AddRange(SplitCommandLine(extra));
        }

        if (preview)
            MaskSecrets(args);

        return args;
    }

    private static void MaskSecrets(List<string> args)
    {
        for (int i = 0; i < args.Count - 1; i++)
        {
            if (args[i] == "--api-key")
                args[i + 1] = "********";
        }
    }

    private static List<string> SplitCommandLine(string text)
    {
        var result = new List<string>();
        var sb = new StringBuilder();
        bool inQuotes = false;
        foreach (char c in text)
        {
            if (c == '"')
            {
                inQuotes = !inQuotes;
                continue;
            }
            if (char.IsWhiteSpace(c) && !inQuotes)
            {
                if (sb.Length > 0)
                {
                    result.Add(sb.ToString());
                    sb.Clear();
                }
            }
            else
            {
                sb.Append(c);
            }
        }
        if (sb.Length > 0)
            result.Add(sb.ToString());
        return result;
    }

    private static string QuoteArg(string value)
    {
        if (value.Length == 0)
            return "\"\"";
        bool needQuotes = value.Any(char.IsWhiteSpace) || value.Contains('"');
        if (!needQuotes)
            return value;
        return "\"" + value.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
    }

    private static string CleanPathValue(string? value)
        => (value ?? "").Trim().Trim('"');

    private void UpdateSsdConflictUi()
    {
        if (SsdIgnoredWarningText == null)
            return;

        string hostText = HostMibBox.Text.Trim();
        bool hostZero = hostText.Length == 0 ||
                        (int.TryParse(hostText, NumberStyles.Integer, CultureInfo.InvariantCulture, out int hostMib) && hostMib == 0);
        bool ssdRequested = CleanPathValue(DiskPathBox.Text).Length > 0 &&
                            int.TryParse(DiskMibBox.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int diskMib) &&
                            diskMib > 0;
        SsdIgnoredWarningText.Visibility = KvMemCheck.IsChecked != false && hostZero && ssdRequested
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    private void UpdateCommandPreview()
    {
        if (!_loaded)
            return;
        UpdateSsdConflictUi();
        var args = BuildModelArgs(preview: true, out string? error);
        if (error != null)
        {
            CommandPreviewBox.Text = "# 参数有误：" + error;
            return;
        }
        string command = QuoteArg(WorkerPath) + " " + string.Join(" ", args.Select(QuoteArg));
        if (DualPortCheck.IsChecked == true &&
            int.TryParse(ThinkPortBox.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int thinkPort) &&
            int.TryParse(NoThinkPortBox.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int noThinkPort))
        {
            string host = HostBox.Text.Trim();
            if (host.Length == 0)
                host = "0.0.0.0";
            string proxyCmd = QuoteArg(ResolvePythonPath()) +
                              " -u " + QuoteArg(ProxyScriptPath) +
                              " --listen-host " + QuoteArg(host) +
                              " --listen-port " + noThinkPort.ToString(CultureInfo.InvariantCulture) +
                              " --upstream-host " + QuoteArg(GetProxyUpstreamHost(host)) +
                              " --upstream-port " + thinkPort.ToString(CultureInfo.InvariantCulture);
            command += Environment.NewLine + "# 不思考代理: " + proxyCmd;
        }
        CommandPreviewBox.Text = command;
    }

    private void ParamTabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loaded)
            UpdateCommandPreview();
    }

    private void HookEvents()
    {
        foreach (var box in new[]
        {
            ModelPathBox, MmprojPathBox, AliasBox, HostBox, PortBox, ContextBox, NglBox, MaxTokensBox,
            BatchBox, UbatchBox, ParallelBox, ThreadsBox, ThreadsBatchBox, ThreadsHttpBox, BudgetBox, ReserveBox, HostMibBox, SinkBox,
            RecentBox, LambdaBox, TopFracBox, QueryLastBox, QueryMaxBox, GpuRatioBox, CpuGbBox,
            DiskPathBox, DiskMibBox, ImageMinBox, ImageMaxBox, ReasoningBudgetBox, ReasoningMsgBox,
            ExtraArgsBox, ApiKeyVisibleBox
        })
        {
            box.TextChanged += (_, _) => UpdateCommandPreview();
        }

        foreach (var combo in new[] { FaCombo, KvTypeCombo, BlockCombo, ScoreAggCombo, MethodCombo, ReplayCombo, PolicyCombo, LoadModeCombo })
            combo.SelectionChanged += (_, _) => UpdateCommandPreview();

        foreach (var check in new[] { KvMemCheck, LrfuCheck, MmprojCpuCheck, CpuOnlyCheck })
        {
            check.Checked += (_, _) => UpdateCommandPreview();
            check.Unchecked += (_, _) => UpdateCommandPreview();
        }

        CpuOnlyCheck.Checked += (_, _) => UpdateCpuOnlyUi();
        CpuOnlyCheck.Unchecked += (_, _) => UpdateCpuOnlyUi();

        AutoStartCheck.Checked += (_, _) => AutoStartCheck_Changed();
        AutoStartCheck.Unchecked += (_, _) => AutoStartCheck_Changed();
        MoeModelPathBox.LostFocus += (_, _) => ApplyMoeContextFromModel();

        DualPortCheck.Checked += (_, _) =>
        {
            UpdateDualPortUi();
            UpdateCommandPreview();
        };
        DualPortCheck.Unchecked += (_, _) =>
        {
            UpdateDualPortUi();
            UpdateCommandPreview();
        };

        ApiKeyBox.PasswordChanged += (_, _) => UpdateCommandPreview();
    }

    private void UpdateDualPortUi()
    {
        bool dual = DualPortCheck.IsChecked == true;
        PortBox.IsEnabled = !dual;
        ReasoningBudgetBox.IsEnabled = !dual;
        ReasoningMsgBox.IsEnabled = !dual;
    }

    private void UpdateCpuOnlyUi()
    {
        NglBox.IsEnabled = CpuOnlyCheck.IsChecked != true;
        UpdateCommandPreview();
    }

    // ---------- API key tools ----------

    private static string GenerateRandomApiKey()
    {
        const string alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789_-";
        Span<byte> bytes = stackalloc byte[32];
        RandomNumberGenerator.Fill(bytes);
        var chars = new char[bytes.Length];
        for (int i = 0; i < bytes.Length; i++)
            chars[i] = alphabet[bytes[i] % alphabet.Length];
        return new string(chars);
    }

    private string GetModelApiKey()
        => ApiKeyVisibleBox.Visibility == Visibility.Visible ? ApiKeyVisibleBox.Text : ApiKeyBox.Password;

    private void SetModelApiKey(string value)
    {
        ApiKeyBox.Password = value;
        ApiKeyVisibleBox.Text = value;
    }

    private string GetGatewayApiKey()
        => GwApiKeyVisibleBox.Visibility == Visibility.Visible ? GwApiKeyVisibleBox.Text : GwApiKeyBox.Password;

    private void SetGatewayApiKey(string value)
    {
        GwApiKeyBox.Password = value;
        GwApiKeyVisibleBox.Text = value;
    }

    private static void CopyApiKey(string key, TextBlock status, string successMessage)
    {
        if (string.IsNullOrEmpty(key))
        {
            status.Text = "当前没有 API Key";
            return;
        }
        try
        {
            Clipboard.SetText(key);
            status.Text = successMessage;
        }
        catch (Exception ex)
        {
            status.Text = "复制失败：" + ex.Message;
        }
    }

    private void GenerateModelApiKey_Click(object sender, RoutedEventArgs e)
    {
        SetModelApiKey(GenerateRandomApiKey());
        ModelApiKeyStatusText.Text = "已生成 32 位新密钥 · 可复制或保存";
        UpdateCommandPreview();
    }

    private void ToggleModelApiKey_Click(object sender, RoutedEventArgs e)
    {
        if (ApiKeyVisibleBox.Visibility == Visibility.Visible)
        {
            ApiKeyBox.Password = ApiKeyVisibleBox.Text;
            ApiKeyVisibleBox.Visibility = Visibility.Collapsed;
            ApiKeyBox.Visibility = Visibility.Visible;
            ApiKeyRevealButton.Content = "显示";
        }
        else
        {
            ApiKeyVisibleBox.Text = ApiKeyBox.Password;
            ApiKeyVisibleBox.Visibility = Visibility.Visible;
            ApiKeyBox.Visibility = Visibility.Collapsed;
            ApiKeyRevealButton.Content = "隐藏";
        }
    }

    private void CopyModelApiKey_Click(object sender, RoutedEventArgs e)
        => CopyApiKey(GetModelApiKey(), ModelApiKeyStatusText, "模型 API Key 已复制到剪贴板");

    private void GenerateGatewayApiKey_Click(object sender, RoutedEventArgs e)
    {
        SetGatewayApiKey(GenerateRandomApiKey());
        GwApiKeyStatusText.Text = "已生成 32 位新密钥 · 保存并重启图像网关后生效";
        UpdateGatewayConfigInfo();
    }

    private void ToggleGatewayApiKey_Click(object sender, RoutedEventArgs e)
    {
        if (GwApiKeyVisibleBox.Visibility == Visibility.Visible)
        {
            GwApiKeyBox.Password = GwApiKeyVisibleBox.Text;
            GwApiKeyVisibleBox.Visibility = Visibility.Collapsed;
            GwApiKeyBox.Visibility = Visibility.Visible;
            GwApiKeyRevealButton.Content = "显示";
        }
        else
        {
            GwApiKeyVisibleBox.Text = GwApiKeyBox.Password;
            GwApiKeyVisibleBox.Visibility = Visibility.Visible;
            GwApiKeyBox.Visibility = Visibility.Collapsed;
            GwApiKeyRevealButton.Content = "隐藏";
        }
        UpdateGatewayConfigInfo();
    }

    private void CopyGatewayApiKey_Click(object sender, RoutedEventArgs e)
        => CopyApiKey(GetGatewayApiKey(), GwApiKeyStatusText, "图像网关 API Key 已复制到剪贴板");

    // ---------- Defaults and reset ----------

    private void ResetModel_Click(object sender, RoutedEventArgs e)
    {
        string currentModel = ModelPathBox.Text.Trim();
        AliasBox.Text = currentModel.Length > 0 ? SuggestAlias(currentModel) : "qwen";
        HostBox.Text = "127.0.0.1";
        PortBox.Text = "18213";
        DualPortCheck.IsChecked = true;
        ThinkPortBox.Text = "8081";
        NoThinkPortBox.Text = "8080";
        SetModelApiKey("");
        ModelApiKeyStatusText.Text = "已清空模型 API Key";
        long denseMaxContext = ReadModelContextLimit(currentModel);
        ContextBox.Text = (denseMaxContext > 0 ? denseMaxContext : 262144).ToString(CultureInfo.InvariantCulture);
        NglBox.Text = "99";
        MaxTokensBox.Text = "1024";
        BatchBox.Text = "512";
        UbatchBox.Text = "512";
        ParallelBox.Text = "1";
        FaCombo.SelectedItem = "on";
        KvTypeCombo.SelectedItem = "q4_0";
        ThreadsBox.Text = "0";
        ThreadsBatchBox.Text = "";
        ThreadsHttpBox.Text = "0";
        LoadModeCombo.SelectedItem = "auto";
        CpuOnlyCheck.IsChecked = false;

        KvMemCheck.IsChecked = true;
        BlockCombo.SelectedItem = "128";
        BudgetBox.Text = "8192";
        ReserveBox.Text = "1024";
        HostMibBox.Text = "4096";
        SinkBox.Text = "1024";
        RecentBox.Text = "1024";
        LrfuCheck.IsChecked = true;
        LambdaBox.Text = "0.5";
        TopFracBox.Text = "0.9";
        ScoreAggCombo.SelectedItem = "max";
        MethodCombo.SelectedItem = "retrieval";
        QueryLastBox.Text = "64";
        QueryMaxBox.Text = "512";
        ReplayCombo.SelectedItem = "legacy";
        PolicyCombo.SelectedItem = "user";
        GpuRatioBox.Text = "0.50";
        CpuGbBox.Text = "0";
        DiskPathBox.Text = "";
        DiskMibBox.Text = "0";

        MmprojCpuCheck.IsChecked = true;
        ImageMinBox.Text = "1024";
        ImageMaxBox.Text = "";
        ReasoningBudgetBox.Text = "0";
        ReasoningMsgBox.Text = "";
        ExtraArgsBox.Text = "";

        UpdateDualPortUi();
        UpdateCpuOnlyUi();
        UpdateCommandPreview();
    }

    private void SaveSettings_Click(object sender, RoutedEventArgs e)
    {
        BuildModelArgs(preview: true, out string? error);
        if (error != null)
        {
            MessageBox.Show(this, "参数有误：" + error, "AI 面板", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        SaveConfig();
        SettingsSavedText.Text = $"已保存 {DateTime.Now:HH:mm:ss} · 下次启动生效";
    }

    // ---------- Model process ----------

    private async void StartModel_Click(object sender, RoutedEventArgs e)
    {
        await StartModelAsync();
    }

    /// <summary>最多允许一个模型运行：启动目标模型前停止另外两个模型及其端口。</summary>
    private async Task<bool> StopOtherModelsAsync(string keep)
    {
        if (keep != "dense")
        {
            StopModelCore(refresh: false);
            KillPort(GetUiWorkerPort());
            int proxyPort = GetUiProxyPort();
            if (proxyPort > 0)
                KillPort(proxyPort);
        }
        if (keep != "moe")
        {
            StopMoeCore(refresh: false);
            KillPort(GetMoePort());
            KillPort(GetMoePort() + 1);
        }
        if (keep != "image")
        {
            StopGatewayCore(refresh: false);
        }

        var ports = new List<int>();
        if (keep != "dense")
        {
            ports.Add(GetUiWorkerPort());
            int proxyPort = GetUiProxyPort();
            if (proxyPort > 0)
                ports.Add(proxyPort);
        }
        if (keep != "moe")
        {
            ports.Add(GetMoePort());
            ports.Add(GetMoePort() + 1);
        }
        if (keep != "image")
        {
            ports.Add(GatewayPort);
            ports.Add(ComfyPort);
        }

        await Task.Delay(400);
        bool closed = await WaitPortsClosedAsync(ports, 20000);
        if (!_closing)
        {
            _ = UpdateStatusAsync();
            UpdateMoeInfoUi();
        }
        return closed;
    }

    private async Task<bool> WaitPortsClosedAsync(IEnumerable<int> ports, int timeoutMs)
    {
        int[] unique = ports.Where(p => p > 0).Distinct().ToArray();
        var sw = Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < timeoutMs)
        {
            bool anyOpen = false;
            foreach (int port in unique)
            {
                if (await PortOpenAsync(port, 100))
                {
                    anyOpen = true;
                    break;
                }
            }
            if (!anyOpen)
                return true;
            await Task.Delay(200);
        }
        return false;
    }

    private async Task StartModelAsync()
    {
        if (IsProcessAlive(_modelProcess))
        {
            return;
        }

        var args = BuildModelArgs(preview: false, out string? error);
        if (error != null)
        {
            MessageBox.Show(this, "参数有误：" + error, "AI 面板", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        string model = ModelPathBox.Text.Trim();
        if (!File.Exists(model))
        {
            MessageBox.Show(this, "模型文件不存在：\n" + model, "AI 面板", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        string mmproj = MmprojPathBox.Text.Trim();
        if (mmproj.Length > 0 && !File.Exists(mmproj))
        {
            MessageBox.Show(this, "mmproj 文件不存在：\n" + mmproj, "AI 面板", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        if (!File.Exists(WorkerPath))
        {
            MessageBox.Show(this, "KVMem worker 不存在：\n" + WorkerPath, "AI 面板", MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }

        bool dualPort = DualPortCheck.IsChecked == true;
        int port;
        int noThinkPort = 0;
        if (dualPort)
        {
            if (!int.TryParse(ThinkPortBox.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out port))
            {
                MessageBox.Show(this, "思考端口不是有效数字。", "AI 面板", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            if (!int.TryParse(NoThinkPortBox.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out noThinkPort))
            {
                MessageBox.Show(this, "不思考端口不是有效数字。", "AI 面板", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            if (port == noThinkPort)
            {
                MessageBox.Show(this, "思考端口与不思考端口不能相同。", "AI 面板", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            if (!File.Exists(ProxyScriptPath))
            {
                MessageBox.Show(this, "不思考代理脚本不存在：\n" + ProxyScriptPath, "AI 面板", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }
            if (!await StopOtherModelsAsync("dense"))
            {
                MessageBox.Show(this, "其他模型端口尚未释放，无法切换到稠密模型。请稍后重试。", "AI 面板", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            if (await PortOpenAsync(port))
            {
                MessageBox.Show(this, $"思考端口 {port} 已被占用。请先停止现有服务或修改端口。", "AI 面板", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            if (await PortOpenAsync(noThinkPort))
            {
                MessageBox.Show(this, $"不思考端口 {noThinkPort} 已被占用。请先停止现有服务或修改端口。", "AI 面板", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
        }
        else
        {
            if (!int.TryParse(PortBox.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out port))
            {
                MessageBox.Show(this, "端口不是有效数字。", "AI 面板", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            if (!await StopOtherModelsAsync("dense"))
            {
                MessageBox.Show(this, "其他模型端口尚未释放，无法切换到稠密模型。请稍后重试。", "AI 面板", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            if (await PortOpenAsync(port))
            {
                MessageBox.Show(this, $"端口 {port} 已被占用。请先停止现有服务或修改端口。", "AI 面板", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
        }

        SaveConfig();
        ModelLogBox.Text = "";
        AppendModelLog($"[{DateTime.Now:HH:mm:ss}] 启动模型：{Path.GetFileName(model)}");
        AppendModelLog("工作目录：" + (Path.GetDirectoryName(WorkerPath) ?? ""));
        if (dualPort)
            AppendModelLog($"双端口模式：{noThinkPort} 不思考（代理） / {port} 思考（直连）");

        var psi = new ProcessStartInfo
        {
            FileName = WorkerPath,
            WorkingDirectory = Path.GetDirectoryName(WorkerPath) ?? @"C:\AI\KVMem",
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        foreach (var a in args)
            psi.ArgumentList.Add(a);

        var process = new Process
        {
            StartInfo = psi,
            EnableRaisingEvents = true
        };
        process.OutputDataReceived += (_, e) => AppendModelLog(e.Data);
        process.ErrorDataReceived += (_, e) => AppendModelLog(e.Data);
        process.Exited += (_, _) =>
        {
            AppendModelLog($"[{DateTime.Now:HH:mm:ss}] 模型进程已退出（代码 {TryGetExitCode(process)}）");
            if (ReferenceEquals(_modelProcess, process))
            {
                _modelProcess = null;
                StopProxyOnly();
            }
            if (!_closing)
            {
                _ = UpdateStatusAsync();
                _ = UpdateInfoAsync();
            }
        };

        _modelProcess = process;
        _activeModelPort = port;
        try
        {
            process.Start();
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
        }
        catch (Exception ex)
        {
            _modelProcess = null;
            try { process.Dispose(); } catch { }
            AppendModelLog("启动失败：" + ex.Message);
            SetLogVisible(true);
            MessageBox.Show(this, "启动模型失败：\n" + ex.Message, "AI 面板", MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }

        _modelStartedAt = DateTime.Now;
        ResetMetrics(clearCharts: true);
        AppendModelLog($"[{DateTime.Now:HH:mm:ss}] 已启动，PID {process.Id}");

        if (dualPort)
        {
            bool proxyOk = await StartNoThinkProxyAsync(HostBox.Text.Trim(), port, noThinkPort);
            if (!proxyOk)
            {
                AppendModelLog("不思考代理启动失败，正在回滚模型进程。");
                StopModelCore(refresh: false);
                SetLogVisible(true);
                MessageBox.Show(this, "不思考代理启动失败。请查看日志中的 [proxy] 信息。", "AI 面板", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }
        }

        ShowPage(PageView.Info);
        await UpdateStatusAsync();
        await UpdateInfoAsync();
    }

    private static string ResolvePythonPath()
    {
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        foreach (var version in new[] { "Python313", "Python312", "Python311", "Python310" })
        {
            string candidate = Path.Combine(local, "Programs", "Python", version, "python.exe");
            if (File.Exists(candidate))
                return candidate;
        }
        return "python.exe";
    }

    private static string GetProxyUpstreamHost(string host)
    {
        if (host.Length == 0 || host == "0.0.0.0" || host == "::" || host == "0:0:0:0:0:0:0:0" || host == "localhost")
            return "127.0.0.1";
        return host;
    }

    private int GetUiWorkerPort()
    {
        if (DualPortCheck.IsChecked == true &&
            int.TryParse(ThinkPortBox.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int thinkPort) &&
            thinkPort > 0)
            return thinkPort;
        if (int.TryParse(PortBox.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int singlePort) &&
            singlePort > 0)
            return singlePort;
        return _activeModelPort > 0 ? _activeModelPort : 18213;
    }

    private int GetUiProxyPort()
    {
        if (int.TryParse(NoThinkPortBox.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int proxyPort) &&
            proxyPort > 0)
            return proxyPort;
        return _activeProxyPort;
    }

    private async Task<bool> StartNoThinkProxyAsync(string host, int thinkPort, int noThinkPort)
    {
        if (!File.Exists(ProxyScriptPath))
        {
            AppendModelLog("代理脚本不存在：" + ProxyScriptPath);
            return false;
        }

        string python = ResolvePythonPath();
        var psi = new ProcessStartInfo
        {
            FileName = python,
            WorkingDirectory = Path.GetDirectoryName(ProxyScriptPath) ?? @"C:\AI\KVMem",
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        psi.ArgumentList.Add("-u");
        psi.ArgumentList.Add(ProxyScriptPath);
        psi.ArgumentList.Add("--listen-host");
        psi.ArgumentList.Add(host);
        psi.ArgumentList.Add("--listen-port");
        psi.ArgumentList.Add(noThinkPort.ToString(CultureInfo.InvariantCulture));
        psi.ArgumentList.Add("--upstream-host");
        psi.ArgumentList.Add(GetProxyUpstreamHost(host));
        psi.ArgumentList.Add("--upstream-port");
        psi.ArgumentList.Add(thinkPort.ToString(CultureInfo.InvariantCulture));

        var proxy = new Process
        {
            StartInfo = psi,
            EnableRaisingEvents = true
        };
        proxy.OutputDataReceived += (_, e) =>
        {
            if (e.Data != null)
                AppendModelLog("[proxy] " + e.Data);
        };
        proxy.ErrorDataReceived += (_, e) =>
        {
            if (e.Data != null)
                AppendModelLog("[proxy] " + e.Data);
        };
        proxy.Exited += (_, _) =>
        {
            AppendModelLog($"[{DateTime.Now:HH:mm:ss}] 不思考代理已退出（代码 {TryGetExitCode(proxy)}）");
            if (ReferenceEquals(_proxyProcess, proxy))
                _proxyProcess = null;
            if (!_closing)
            {
                _ = UpdateStatusAsync();
                _ = UpdateInfoAsync();
            }
        };

        _proxyProcess = proxy;
        _activeProxyPort = noThinkPort;
        try
        {
            proxy.Start();
            proxy.BeginOutputReadLine();
            proxy.BeginErrorReadLine();
        }
        catch (Exception ex)
        {
            _proxyProcess = null;
            _activeProxyPort = 0;
            try { proxy.Dispose(); } catch { }
            AppendModelLog("不思考代理启动失败：" + ex.Message);
            return false;
        }

        for (int i = 0; i < 30; i++)
        {
            await Task.Delay(150);
            if (await PortOpenAsync(noThinkPort, 100))
            {
                AppendModelLog($"[{DateTime.Now:HH:mm:ss}] 不思考代理已就绪，PID {proxy.Id}");
                return true;
            }
            if (!IsProcessAlive(proxy))
                break;
        }

        AppendModelLog("不思考代理未能监听端口 " + noThinkPort);
        var failed = _proxyProcess;
        _proxyProcess = null;
        _activeProxyPort = 0;
        if (failed != null)
        {
            try
            {
                if (!failed.HasExited)
                    failed.Kill(entireProcessTree: true);
            }
            catch
            {
            }
        }
        KillPort(noThinkPort);
        return false;
    }

    private void StopProxyOnly()
    {
        var proxy = _proxyProcess;
        _proxyProcess = null;
        if (proxy != null)
        {
            try
            {
                if (!proxy.HasExited)
                    proxy.Kill(entireProcessTree: true);
            }
            catch
            {
            }
        }
        if (_activeProxyPort > 0)
        {
            KillPort(_activeProxyPort);
            _activeProxyPort = 0;
        }
    }

    private void StopModel_Click(object sender, RoutedEventArgs e)
    {
        StopModelCore(refresh: true);
    }

    private void StopModelCore(bool refresh)
    {
        var process = _modelProcess;
        _modelProcess = null;
        if (process != null)
        {
            try
            {
                if (!process.HasExited)
                    process.Kill(entireProcessTree: true);
            }
            catch
            {
            }
        }
        StopProxyOnly();
        KillPort(_activeModelPort);
        _modelStartedAt = null;
        if (!_closing)
            ResetMetrics(clearCharts: true);
        if (refresh && !_closing)
        {
            AppendModelLog($"[{DateTime.Now:HH:mm:ss}] 已请求停止模型");
            _ = UpdateStatusAsync();
            _ = UpdateInfoAsync();
        }
    }

    private void ToggleLog_Click(object sender, RoutedEventArgs e)
    {
        SetLogVisible(LogPanel.Visibility != Visibility.Visible);
    }

    private void OpenLog_Click(object sender, RoutedEventArgs e)
    {
        ShowPage(PageView.Info);
        SetLogVisible(true);
    }

    private void SetLogVisible(bool visible)
    {
        LogPanel.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        LogToggleButton.Content = visible ? "隐藏日志" : "显示日志";
    }

    private void AppendModelLog(string? line)
    {
        if (string.IsNullOrEmpty(line))
            return;
        if (!Dispatcher.HasShutdownStarted)
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (_closing)
                    return;
                if (ModelLogBox.Text.Length > 160000)
                    ModelLogBox.Text = ModelLogBox.Text[^80000..];
                ModelLogBox.AppendText(line + Environment.NewLine);
                ModelLogBox.ScrollToEnd();
            }));
        }
    }

    private static string TryGetExitCode(Process process)
    {
        try
        {
            return process.HasExited ? process.ExitCode.ToString(CultureInfo.InvariantCulture) : "unknown";
        }
        catch
        {
            return "unknown";
        }
    }

    // ---------- Gateway configuration and information ----------

    private void LoadGatewayConfig()
    {
        try
        {
            JsonObject? obj = null;
            if (File.Exists(GatewayConfigPath))
                obj = JsonNode.Parse(File.ReadAllText(GatewayConfigPath, Encoding.UTF8)) as JsonObject;
            obj ??= new JsonObject();

            SetGatewayApiKey(GetNodeString(obj, "api_key") ?? "");
            GwIdleBox.Text = GetNodeInt(obj, "idle_seconds", 600).ToString(CultureInfo.InvariantCulture);
            GwConserveCheck.IsChecked = GetNodeBool(obj, "conserve_memory", true);
            GwReserveVramBox.Text = GetNodeDouble(obj, "reserve_vram_gb", 1.0).ToString("0.###", CultureInfo.InvariantCulture);
            GwSageCheck.IsChecked = GetNodeBool(obj, "use_sage_attention", false);
            GwComfyRootBox.Text = GetNodeString(obj, "comfy_root") ?? @"C:\AI\CreativeModels\ComfyUI";
            GwPythonBox.Text = GetNodeString(obj, "python_executable") ?? GatewayPython;
            var videoPorts = GetNodeIntArray(obj, "video_ports");
            GwVideoPortsBox.Text = videoPorts.Count > 0 ? string.Join(",", videoPorts) : "8188,8189";
            GwModelIdBox.Text = GetNodeString(obj, "model_id") ?? "qwen-image-2.1-int8";
            GwQualityUnetBox.Text = GetNodeString(obj, "quality_unet") ?? "qwen_image_2.1_int8_convrot.safetensors";
            GwTurboUnetBox.Text = GetNodeString(obj, "turbo_unet") ?? "qwen_image_2.1_turbo_int8_convrot.safetensors";
            GwClipModelBox.Text = GetNodeString(obj, "clip_model") ?? "qwen3vl_8b_int8_convrot.safetensors";
            GwVaeModelBox.Text = GetNodeString(obj, "vae_model") ?? "qwen_image_2.1_vae_bf16.safetensors";
            GwControlPatchBox.Text = GetNodeString(obj, "control_patch") ?? "qwen_image_2.1_fun_controlnet_union_int8_convrot.safetensors";
        }
        catch
        {
            // Keep the built-in gateway defaults when the config is unreadable.
        }
        UpdateGatewayConfigInfo();
    }

    private void UpdateGatewayConfigInfo()
    {
        GwModelIdInfoText.Text = ValueOrDash(GwModelIdBox.Text);
        GwQualityInfoText.Text = ValueOrDash(GwQualityUnetBox.Text);
        GwTurboInfoText.Text = ValueOrDash(GwTurboUnetBox.Text);
        GwClipVaeInfoText.Text = $"{ValueOrDash(GwClipModelBox.Text)} · {ValueOrDash(GwVaeModelBox.Text)}";
        GwControlInfoText.Text = ValueOrDash(GwControlPatchBox.Text);
        GwInferenceInfoText.Text =
            $"空闲 {GwIdleBox.Text.Trim()}s · conserve {(GwConserveCheck.IsChecked == true ? "开" : "关")} · 保留 VRAM {ValueOrDash(GwReserveVramBox.Text)}GB · sage {(GwSageCheck.IsChecked == true ? "开" : "关")} · 视频端口 {ValueOrDash(GwVideoPortsBox.Text)}";
        GwApiKeyInfoText.Text = GetGatewayApiKey().Length >= 16 ? "已配置（隐藏）" : "未配置或不足 16 位";
        GwModelInfoText.Text = ValueOrDash(GwModelIdBox.Text);
        GwModelSubText.Text = "quality / turbo 预设";
    }

    private void UpdateGatewayInfoFromConfig()
    {
        UpdateGatewayConfigInfo();
    }

    private static string ValueOrDash(string? value)
    {
        string text = (value ?? "").Trim();
        return text.Length == 0 ? "—" : text;
    }

    private static string? GetNodeString(JsonObject? obj, string key)
    {
        if (obj == null || !obj.TryGetPropertyValue(key, out JsonNode? node) || node is not JsonValue value)
            return null;
        return value.TryGetValue<string>(out string? result) ? result : null;
    }

    private static bool GetNodeBool(JsonObject? obj, string key, bool fallback)
    {
        if (obj == null || !obj.TryGetPropertyValue(key, out JsonNode? node) || node is not JsonValue value)
            return fallback;
        return value.TryGetValue<bool>(out bool result) ? result : fallback;
    }

    private static double GetNodeDouble(JsonObject? obj, string key, double fallback)
    {
        if (obj == null || !obj.TryGetPropertyValue(key, out JsonNode? node) || node is not JsonValue value)
            return fallback;
        if (value.TryGetValue<double>(out double result))
            return result;
        if (value.TryGetValue<int>(out int intResult))
            return intResult;
        return fallback;
    }

    private static int GetNodeInt(JsonObject? obj, string key, int fallback)
    {
        if (obj == null || !obj.TryGetPropertyValue(key, out JsonNode? node) || node is not JsonValue value)
            return fallback;
        return value.TryGetValue<int>(out int result) ? result : fallback;
    }

    private static List<int> GetNodeIntArray(JsonObject? obj, string key)
    {
        var result = new List<int>();
        if (obj == null || !obj.TryGetPropertyValue(key, out JsonNode? node) || node is not JsonArray array)
            return result;
        foreach (var item in array)
        {
            if (item is JsonValue value && value.TryGetValue<int>(out int port))
                result.Add(port);
        }
        return result;
    }

    private static List<string> GetNodeStringArray(JsonObject? obj, string key)
    {
        var result = new List<string>();
        if (obj == null || !obj.TryGetPropertyValue(key, out JsonNode? node) || node is not JsonArray array)
            return result;
        foreach (var item in array)
        {
            if (item is JsonValue value && value.TryGetValue<string>(out string? text) && text != null)
                result.Add(text);
        }
        return result;
    }

    private async Task UpdateGatewayInfoAsync()
    {
        if (!_loaded)
            return;

        bool gwRunning = await PortOpenAsync(GatewayPort, 150);
        string apiKey = ReadGatewayApiKey();
        if (apiKey.Length < 16)
            apiKey = GetGatewayApiKey();

        string? healthJson = null;
        string? modelsJson = null;
        string? capabilityJson = null;
        if (gwRunning && apiKey.Length >= 16)
        {
            var healthTask = GetGatewayJsonAsync("/v1/qwen/health", apiKey);
            var modelsTask = GetGatewayJsonAsync("/v1/models", apiKey);
            var capabilityTask = GetGatewayJsonAsync("/v1/qwen/capabilities", apiKey);
            await Task.WhenAll(healthTask, modelsTask, capabilityTask);
            healthJson = healthTask.Result;
            modelsJson = modelsTask.Result;
            capabilityJson = capabilityTask.Result;
        }

        JsonObject? health = null;
        if (!string.IsNullOrWhiteSpace(healthJson))
            health = JsonNode.Parse(healthJson) as JsonObject;

        bool loaded = GetNodeBool(health, "loaded", false);
        bool busy = GetNodeBool(health, "busy", false);
        int idleSeconds = GetNodeInt(health, "idle_seconds", ParseIntOrDefault(GwIdleBox.Text.Trim(), 0));
        string? modelId = GetNodeString(health, "model");
        if (string.IsNullOrWhiteSpace(modelId) && !string.IsNullOrWhiteSpace(modelsJson))
        {
            var models = JsonNode.Parse(modelsJson) as JsonObject;
            if (models != null && models.TryGetPropertyValue("data", out JsonNode? dataNode) &&
                dataNode is JsonArray data && data.Count > 0 && data[0] is JsonObject first)
                modelId = GetNodeString(first, "id");
        }

        string capabilities = "—";
        if (!string.IsNullOrWhiteSpace(capabilityJson))
        {
            var caps = JsonNode.Parse(capabilityJson) as JsonObject;
            var features = GetNodeStringArray(caps, "features");
            var schedulers = GetNodeStringArray(caps, "schedulers");
            if (features.Count > 0 || schedulers.Count > 0)
                capabilities = "features: " + string.Join(", ", features) +
                               Environment.NewLine + "schedulers: " + string.Join(", ", schedulers);
        }

        GwServiceStateText.Text = gwRunning ? "运行中" : "未运行";
        GwServiceStateText.Foreground = LookupBrush(gwRunning ? "Green" : "TextPrimary");
        GwEndpointText.Text = $"127.0.0.1:{GatewayPort} · ComfyUI {ComfyPort}";
        GwModelInfoText.Text = ValueOrDash(modelId ?? GwModelIdBox.Text);
        GwModelSubText.Text = "quality / turbo 预设";
        GwLoadedText.Text = health != null ? (loaded ? "已加载" : "未加载") : "—";
        GwBusyText.Text = health != null ? (busy ? "生成中" : "空闲") : "—";
        GwIdleInfoText.Text = health != null ? $"空闲释放 {idleSeconds} 秒" : $"空闲释放 {ValueOrDash(GwIdleBox.Text)} 秒";
        GwBusySubText.Text = health == null ? (gwRunning ? "接口不可用" : "未运行") : (busy ? "任务进行中" : "队列空闲");
        GwCapabilitiesText.Text = capabilities;
        GwLatestJobText.Text = GetLatestGatewayJobSummary();
        GwApiKeyInfoText.Text = apiKey.Length >= 16 ? "已配置（隐藏）" : "未配置或不足 16 位";
        GwInferenceInfoText.Text =
            $"空闲 {GwIdleBox.Text.Trim()}s · conserve {(GwConserveCheck.IsChecked == true ? "开" : "关")} · 保留 VRAM {ValueOrDash(GwReserveVramBox.Text)}GB · sage {(GwSageCheck.IsChecked == true ? "开" : "关")} · 视频端口 {ValueOrDash(GwVideoPortsBox.Text)}";
        GwQualityInfoText.Text = ValueOrDash(GwQualityUnetBox.Text);
        GwTurboInfoText.Text = ValueOrDash(GwTurboUnetBox.Text);
        GwClipVaeInfoText.Text = $"{ValueOrDash(GwClipModelBox.Text)} · {ValueOrDash(GwVaeModelBox.Text)}";
        GwControlInfoText.Text = ValueOrDash(GwControlPatchBox.Text);
        GwModelIdInfoText.Text = ValueOrDash(modelId ?? GwModelIdBox.Text);

        if (_lastGpuMetrics == null || (DateTime.UtcNow - _lastGpuSampleUtc).TotalSeconds > 3)
        {
            _lastGpuMetrics = await ReadGpuMetricsAsync();
            _lastGpuSampleUtc = DateTime.UtcNow;
        }
        if (_lastGpuMetrics is GpuMetrics gpu && gpu.MemoryTotalMiB > 0)
        {
            GwGpuText.Text = $"{gpu.MemoryUsedMiB:N0} / {gpu.MemoryTotalMiB:N0} MiB · {gpu.Utilization}% · {gpu.TemperatureC:0.0} °C";
            AppendSample(_gwGpuMemHistory, gpu.MemoryUsedMiB);
            AppendSample(_gwGpuUtilHistory, gpu.Utilization);
            GwGpuMemChart.SetValues(_gwGpuMemHistory);
            GwGpuUtilChart.SetValues(_gwGpuUtilHistory);
            double memPeak = _gwGpuMemHistory.Count > 0 ? _gwGpuMemHistory.Max() : 0;
            double utilPeak = _gwGpuUtilHistory.Count > 0 ? _gwGpuUtilHistory.Max() : 0;
            GwGpuMemChartInfoText.Text = $"最近 80 个采样点 · 峰值 {memPeak:N0} MiB";
            GwGpuUtilChartInfoText.Text = $"最近 80 个采样点 · 峰值 {utilPeak:0}%";
        }
        else
            GwGpuText.Text = "—";
        GwCpuChart.SetValues(_cpuHistory);
        double gwCpuPeak = _cpuHistory.Count > 0 ? _cpuHistory.Max() : 0;
        GwCpuChartInfoText.Text = $"最近 80 个采样点（约 2 分钟） · 峰值 {gwCpuPeak:0}%";
    }

    private static async Task<string?> GetGatewayJsonAsync(string path, string apiKey)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, $"http://127.0.0.1:{GatewayPort}{path}");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
            using var response = await Http.SendAsync(request);
            if (!response.IsSuccessStatusCode)
                return null;
            return await response.Content.ReadAsStringAsync();
        }
        catch
        {
            return null;
        }
    }

    private static string ReadGatewayApiKey()
    {
        try
        {
            if (!File.Exists(GatewayConfigPath))
                return "";
            var obj = JsonNode.Parse(File.ReadAllText(GatewayConfigPath, Encoding.UTF8)) as JsonObject;
            return GetNodeString(obj, "api_key") ?? "";
        }
        catch
        {
            return "";
        }
    }

    private static string GetLatestGatewayJobSummary()
    {
        try
        {
            string jobsDir = Path.Combine(GatewayDir, "jobs");
            if (!Directory.Exists(jobsDir))
                return "—";
            var directories = Directory.GetDirectories(jobsDir)
                .OrderByDescending(Directory.GetLastWriteTimeUtc)
                .Take(20);
            foreach (var dir in directories)
            {
                string jobFile = Path.Combine(dir, "job.json");
                if (!File.Exists(jobFile))
                    continue;
                var job = JsonNode.Parse(File.ReadAllText(jobFile, Encoding.UTF8)) as JsonObject;
                if (job == null)
                    continue;
                string status = GetNodeString(job, "status") ?? "unknown";
                string id = GetNodeString(job, "id") ?? Path.GetFileName(dir);
                string shortId = id.Length >= 8 ? id[..8] : id;
                string elapsed = GetNodeDoubleText(job, "elapsed_seconds");
                string error = GetNodeString(job, "error") ?? "";
                if (error.Length > 0)
                    error = " · " + (error.Length > 60 ? error[..60] : error);
                return $"{status} · {shortId} · {elapsed}{error}";
            }
        }
        catch
        {
        }
        return "—";
    }

    private static string GetNodeDoubleText(JsonObject? obj, string key)
    {
        if (obj == null || !obj.TryGetPropertyValue(key, out JsonNode? node) || node is not JsonValue value)
            return "—";
        if (value.TryGetValue<double>(out double number))
            return number.ToString("0.0", CultureInfo.InvariantCulture) + "s";
        if (value.TryGetValue<int>(out int integer))
            return integer.ToString(CultureInfo.InvariantCulture) + "s";
        return "—";
    }

    private static bool TryParseVideoPorts(string text, out List<int> ports, out string? error)
    {
        ports = new List<int>();
        error = null;
        foreach (var raw in text.Split(new[] { ',', '，', ';', '；', ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries))
        {
            if (!int.TryParse(raw.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int port) || port < 1 || port > 65535)
            {
                error = "视频服务端口需为 1–65535 的数字，用逗号分隔";
                return false;
            }
            if (!ports.Contains(port))
                ports.Add(port);
        }
        if (ports.Count == 0)
        {
            error = "至少填写一个视频服务端口";
            return false;
        }
        return true;
    }

    private bool TryValidateGatewaySettings(out int idleSeconds, out List<int> videoPorts, out double reserveVramGb, out string? error)
    {
        idleSeconds = 0;
        videoPorts = new List<int>();
        reserveVramGb = 0;
        error = null;
        if (GetGatewayApiKey().Length < 16)
        {
            error = "API Key 至少 16 位";
            return false;
        }
        if (!int.TryParse(GwIdleBox.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out idleSeconds) ||
            idleSeconds < 6 || idleSeconds > 86400)
        {
            error = "空闲释放时间需为 6–86400 秒";
            return false;
        }
        if (!double.TryParse(GwReserveVramBox.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out reserveVramGb) ||
            reserveVramGb < 0 || reserveVramGb > 4)
        {
            error = "保留 VRAM 需为 0–4 的数值（单位 GB）";
            return false;
        }
        string comfyRoot = GwComfyRootBox.Text.Trim();
        if (comfyRoot.Length == 0 || !Path.IsPathRooted(comfyRoot) || !Directory.Exists(comfyRoot))
        {
            error = "ComfyUI 根目录不存在或不是绝对路径";
            return false;
        }
        string python = GwPythonBox.Text.Trim();
        if (python.Length == 0 || !Path.IsPathRooted(python) || !File.Exists(python))
        {
            error = "ComfyUI Python 解释器不存在或不是绝对路径";
            return false;
        }
        if (!TryParseVideoPorts(GwVideoPortsBox.Text, out videoPorts, out error))
            return false;
        if (string.IsNullOrWhiteSpace(GwModelIdBox.Text))
        {
            error = "模型 ID 不能为空";
            return false;
        }
        foreach (var (label, box) in new[]
        {
            ("质量模式 UNet", GwQualityUnetBox), ("Turbo 模式 UNet", GwTurboUnetBox),
            ("CLIP 模型", GwClipModelBox), ("VAE 模型", GwVaeModelBox), ("ControlNet 补丁", GwControlPatchBox)
        })
        {
            if (string.IsNullOrWhiteSpace(box.Text))
            {
                error = label + " 不能为空";
                return false;
            }
        }
        return true;
    }

    private static void BackupGatewayConfig()
    {
        if (!File.Exists(GatewayConfigPath))
            return;
        string backupDir = Path.Combine(@"C:\AI", "backups");
        Directory.CreateDirectory(backupDir);
        string dest = Path.Combine(backupDir, $"gateway-config-{DateTime.Now:yyyyMMdd-HHmmss}.json");
        File.Copy(GatewayConfigPath, dest, overwrite: false);
    }

    private void SaveGatewaySettings_Click(object sender, RoutedEventArgs e)
    {
        if (!TryValidateGatewaySettings(out int idleSeconds, out List<int> videoPorts, out double reserveVramGb, out string? error))
        {
            MessageBox.Show(this, "网关设置有误：" + error, "AI 面板", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        try
        {
            BackupGatewayConfig();
            JsonObject? obj = null;
            if (File.Exists(GatewayConfigPath))
                obj = JsonNode.Parse(File.ReadAllText(GatewayConfigPath, Encoding.UTF8)) as JsonObject;
            obj ??= new JsonObject();

            obj["api_key"] = GetGatewayApiKey();
            obj["idle_seconds"] = idleSeconds;
            obj["conserve_memory"] = GwConserveCheck.IsChecked == true;
            obj["reserve_vram_gb"] = reserveVramGb;
            obj["use_sage_attention"] = GwSageCheck.IsChecked == true;
            obj["comfy_root"] = GwComfyRootBox.Text.Trim();
            obj["python_executable"] = GwPythonBox.Text.Trim();
            var ports = new JsonArray();
            foreach (int port in videoPorts)
                ports.Add(port);
            obj["video_ports"] = ports;
            obj["model_id"] = GwModelIdBox.Text.Trim();
            obj["quality_unet"] = GwQualityUnetBox.Text.Trim();
            obj["turbo_unet"] = GwTurboUnetBox.Text.Trim();
            obj["clip_model"] = GwClipModelBox.Text.Trim();
            obj["vae_model"] = GwVaeModelBox.Text.Trim();
            obj["control_patch"] = GwControlPatchBox.Text.Trim();

            string json = obj.ToJsonString();
            File.WriteAllText(GatewayConfigPath, json, new UTF8Encoding(false));
            GwSettingsSavedText.Text = $"已保存 {DateTime.Now:HH:mm:ss} · 重启图像网关后生效";
            UpdateGatewayConfigInfo();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "保存网关设置失败：\n" + ex.Message, "AI 面板", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void OpenGatewayInfo_Click(object sender, RoutedEventArgs e)
    {
        GatewayTabs.SelectedIndex = 0;
    }

    // ---------- Gateway process ----------

    private async void StartGateway_Click(object sender, RoutedEventArgs e)
    {
        await StartGatewayAsync();
    }

    private async Task StartGatewayAsync()
    {
        if (IsProcessAlive(_gatewayProcess))
        {
            return;
        }
        string gatewayPython = GwPythonBox.Text.Trim();
        if (gatewayPython.Length == 0)
            gatewayPython = GatewayPython;
        if (!File.Exists(gatewayPython) || !File.Exists(GatewayPy))
        {
            MessageBox.Show(this, "图像网关文件不存在：\n" + gatewayPython + "\n" + GatewayPy, "AI 面板", MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }
        if (!await StopOtherModelsAsync("image"))
        {
            MessageBox.Show(this, "其他模型端口尚未释放，无法切换到图像模型。请稍后重试。", "AI 面板", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        if (await PortOpenAsync(GatewayPort))
        {
            MessageBox.Show(this, $"端口 {GatewayPort} 已被占用。请先停止现有网关。", "AI 面板", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        GatewayLogBox.Text = "";
        AppendGatewayLog($"[{DateTime.Now:HH:mm:ss}] 启动图像网关");
        AppendGatewayLog("命令：" + GatewayPython + " -u qwen_gateway.py");

        var psi = new ProcessStartInfo
        {
            FileName = gatewayPython,
            WorkingDirectory = GatewayDir,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        psi.ArgumentList.Add("-u");
        psi.ArgumentList.Add("qwen_gateway.py");

        var process = new Process
        {
            StartInfo = psi,
            EnableRaisingEvents = true
        };
        process.OutputDataReceived += (_, e) => AppendGatewayLog(e.Data);
        process.ErrorDataReceived += (_, e) => AppendGatewayLog(e.Data);
        process.Exited += (_, _) =>
        {
            AppendGatewayLog($"[{DateTime.Now:HH:mm:ss}] 网关进程已退出（代码 {TryGetExitCode(process)}）");
            if (ReferenceEquals(_gatewayProcess, process))
                _gatewayProcess = null;
            if (!_closing)
            {
                _ = UpdateStatusAsync();
                _ = UpdateGatewayInfoAsync();
            }
        };

        _gatewayProcess = process;
        try
        {
            process.Start();
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
        }
        catch (Exception ex)
        {
            _gatewayProcess = null;
            try { process.Dispose(); } catch { }
            AppendGatewayLog("启动失败：" + ex.Message);
            MessageBox.Show(this, "启动图像网关失败：\n" + ex.Message, "AI 面板", MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }

        AppendGatewayLog($"[{DateTime.Now:HH:mm:ss}] 已启动，PID {process.Id}");
        await UpdateStatusAsync();
        await UpdateGatewayInfoAsync();
    }

    private void StopGateway_Click(object sender, RoutedEventArgs e)
    {
        StopGatewayCore(refresh: true);
    }

    private void StopGatewayCore(bool refresh)
    {
        var process = _gatewayProcess;
        _gatewayProcess = null;
        if (process != null)
        {
            try
            {
                if (!process.HasExited)
                    process.Kill(entireProcessTree: true);
            }
            catch
            {
            }
        }
        KillPort(GatewayPort);
        KillPort(ComfyPort);
        _gwGpuMemHistory.Clear();
        _gwGpuUtilHistory.Clear();
        GwGpuMemChart.Clear();
        GwGpuUtilChart.Clear();
        if (refresh && !_closing)
        {
            AppendGatewayLog($"[{DateTime.Now:HH:mm:ss}] 已请求停止图像网关");
            _ = UpdateStatusAsync();
            _ = UpdateGatewayInfoAsync();
        }
    }

    private void AppendGatewayLog(string? line)
    {
        if (string.IsNullOrEmpty(line))
            return;
        if (!Dispatcher.HasShutdownStarted)
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (_closing)
                    return;
                if (GatewayLogBox.Text.Length > 160000)
                    GatewayLogBox.Text = GatewayLogBox.Text[^80000..];
                GatewayLogBox.AppendText(line + Environment.NewLine);
                GatewayLogBox.ScrollToEnd();
            }));
        }
    }

    // ---------- Mixture-of-Experts (PolyStrata) process ----------

    private async void StartMoe_Click(object sender, RoutedEventArgs e)
    {
        await StartMoeAsync();
    }

    private async void StopMoe_Click(object sender, RoutedEventArgs e)
    {
        StopMoeCore(refresh: true);
        await Task.CompletedTask;
    }

    private int GetMoePort()
    {
        if (int.TryParse(MoePortBox.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int port) && port > 0)
            return port;
        return 8080;
    }

    private async Task StartMoeAsync()
    {
        if (IsProcessAlive(_moeProcess))
        {
            return;
        }

        string runtimeRoot = CleanPathValue(MoeRuntimeBox.Text);
        if (runtimeRoot.Length == 0)
        {
            MessageBox.Show(this, "请填写 PolyStrata 运行时根目录。", "AI 面板", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        string python = Path.Combine(runtimeRoot, "runtime", "python", "python.exe");
        string server = Path.Combine(runtimeRoot, "tools", "polystrata", "server.py");
        string worker = Path.Combine(runtimeRoot, "workers", "polystrata", "strata-poly.exe");
        string source = Path.Combine(runtimeRoot, "backends", "polystrata");
        foreach (var required in new[] { python, server, worker })
        {
            if (!File.Exists(required))
            {
                MessageBox.Show(this, "PolyStrata 文件不存在：\n" + required, "AI 面板", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }
        }
        if (!Directory.Exists(source))
        {
            MessageBox.Show(this, "PolyStrata backend 目录不存在：\n" + source, "AI 面板", MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }

        string model = CleanPathValue(MoeModelPathBox.Text);
        if (model.Length == 0 || !File.Exists(model))
        {
            MessageBox.Show(this, "混合专家模型文件不存在：\n" + model, "AI 面板", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        string alias = MoeAliasBox.Text.Trim();
        if (alias.Length == 0)
            alias = "qwen";
        string gpuUuid = MoeGpuBox.Text.Trim();
        if (gpuUuid.Length == 0)
        {
            MessageBox.Show(this, "请填写 GPU UUID。", "AI 面板", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        bool ReadInt(TextBox box, string label, int min, int max, out int value)
        {
            if (!int.TryParse(box.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out value))
            {
                MessageBox.Show(this, label + "不是有效数字。", "AI 面板", MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }
            if (value < min || value > max)
            {
                MessageBox.Show(this, $"{label} 范围为 {min}–{max}。", "AI 面板", MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }
            return true;
        }

        string hostText = MoeHostMibBox.Text.Trim();
        int hostMib;
        if (hostText.Length == 0)
            hostMib = 0;
        else if (!ReadInt(MoeHostMibBox, "Host 配额", 0, 16777216, out hostMib))
            return;
        int hostArgMib = hostMib > 0 ? hostMib : 16777216;

        if (!ReadInt(MoePortBox, "监听端口", 1, 65534, out int port) ||
            !ReadInt(MoeContextBox, "上下文 -c", 1, 2147483647, out int context) ||
            !ReadInt(MoeBudgetBox, "工作集 B", 0, 2147483647, out int budget) ||
            !ReadInt(MoeReserveBox, "生成预留 R", 1, 2147483647, out int reserve) ||
            !ReadInt(MoePrefillBox, "Prefill 上限", 1, 4096, out int prefill) ||
            !ReadInt(MoeMaxTokensBox, "最大输出 token", 1, 2147483647, out int maxTokens) ||
            !ReadInt(MoeMtpBox, "MTP 草稿数", 0, 7, out int mtpDrafts))
        {
            return;
        }
        string kvType = (MoeKvTypeBox.SelectedItem as string ?? "").ToLowerInvariant();
        if (kvType != "f16" && kvType != "q8_0" && kvType != "int8" && kvType != "int8k" && kvType != "fp8")
        {
            MessageBox.Show(this, "KV 类型可选 f16 / q8_0 / int8 / int8k / fp8。", "AI 面板", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        string thinking = (MoeThinkingBox.SelectedItem as string ?? "").ToLowerInvariant();
        if (thinking != "off" && thinking != "on" && thinking != "default")
        {
            MessageBox.Show(this, "思考模式可选 off / on / default。", "AI 面板", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        if (!await StopOtherModelsAsync("moe"))
        {
            MessageBox.Show(this, "其他模型端口尚未释放，无法切换到混合专家模型。请稍后重试。", "AI 面板", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        if (await PortOpenAsync(port))
        {
            MessageBox.Show(this, $"端口 {port} 已被占用。请先停止现有服务或修改端口。", "AI 面板", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        SaveConfig();
        MoeLogBox.Text = "";
        AppendMoeLog($"[{DateTime.Now:HH:mm:ss}] 启动混合专家模型：{Path.GetFileName(model)}");
        AppendMoeLog("运行时：" + runtimeRoot);
        AppendMoeLog($"端口 {port} · Context {context} · B {budget} · R {reserve} · Host {(hostMib > 0 ? hostMib + " MiB" : "不限制（按 16 GiB 上限传入）")}");
        AppendMoeLog($"直接监听 0.0.0.0:{port}（局域网可访问，客户端可自行选择思考）");

        string mmproj = CleanPathValue(MoeMmprojBox.Text);
        string visionWorker = Path.Combine(runtimeRoot, "workers", "polystrata", "strata-vision.exe");
        bool useVision = mmproj.Length > 0 && File.Exists(mmproj) && File.Exists(visionWorker);

        var psi = new ProcessStartInfo
        {
            FileName = python,
            WorkingDirectory = runtimeRoot,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        psi.Environment["STRATA_ALLOWED_HOSTS"] = "*";
        psi.Environment.Remove("STRATA_API_KEY");
        psi.ArgumentList.Add("-u");
        psi.ArgumentList.Add(server);
        psi.ArgumentList.Add("--source");
        psi.ArgumentList.Add(source);
        psi.ArgumentList.Add("--worker");
        psi.ArgumentList.Add(worker);
        psi.ArgumentList.Add("--model");
        psi.ArgumentList.Add(model);
        psi.ArgumentList.Add("--model-alias");
        psi.ArgumentList.Add(alias);
        psi.ArgumentList.Add("--gpu");
        psi.ArgumentList.Add(gpuUuid);
        psi.ArgumentList.Add("--host");
        psi.ArgumentList.Add("0.0.0.0");
        psi.ArgumentList.Add("--port");
        psi.ArgumentList.Add(port.ToString(CultureInfo.InvariantCulture));
        psi.ArgumentList.Add("--context");
        psi.ArgumentList.Add(context.ToString(CultureInfo.InvariantCulture));
        psi.ArgumentList.Add("--budget");
        psi.ArgumentList.Add(budget.ToString(CultureInfo.InvariantCulture));
        psi.ArgumentList.Add("--reserve");
        psi.ArgumentList.Add(reserve.ToString(CultureInfo.InvariantCulture));
        psi.ArgumentList.Add("--host-mib");
        psi.ArgumentList.Add(hostArgMib.ToString(CultureInfo.InvariantCulture));
        psi.ArgumentList.Add("--prefill");
        psi.ArgumentList.Add(prefill.ToString(CultureInfo.InvariantCulture));
        psi.ArgumentList.Add("--max-tokens");
        psi.ArgumentList.Add(maxTokens.ToString(CultureInfo.InvariantCulture));
        psi.ArgumentList.Add("--kv-type");
        psi.ArgumentList.Add(kvType);
        psi.ArgumentList.Add("--mtp-drafts");
        psi.ArgumentList.Add(mtpDrafts.ToString(CultureInfo.InvariantCulture));
        psi.ArgumentList.Add("--thinking-mode");
        psi.ArgumentList.Add(thinking);
        if (useVision)
        {
            psi.ArgumentList.Add("--vision-worker");
            psi.ArgumentList.Add(visionWorker);
            psi.ArgumentList.Add("--mmproj");
            psi.ArgumentList.Add(mmproj);
            psi.ArgumentList.Add("--vision-device");
            psi.ArgumentList.Add("cpu");
        }
        else if (mmproj.Length > 0)
        {
            AppendMoeLog("未启用视觉：mmproj 或 strata-vision.exe 不存在；仅启动文本专家模型。");
        }

        var process = new Process
        {
            StartInfo = psi,
            EnableRaisingEvents = true
        };
        process.OutputDataReceived += (_, e) => AppendMoeLog(e.Data);
        process.ErrorDataReceived += (_, e) => AppendMoeLog(e.Data);
        process.Exited += (_, _) =>
        {
            AppendMoeLog($"[{DateTime.Now:HH:mm:ss}] 混合专家进程已退出（代码 {TryGetExitCode(process)}）");
            if (ReferenceEquals(_moeProcess, process))
                _moeProcess = null;
            if (!_closing)
            {
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (_closing)
                        return;
                    _ = UpdateStatusAsync();
                    UpdateMoeInfoUi();
                }));
            }
        };

        _moeProcess = process;
        try
        {
            process.Start();
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
        }
        catch (Exception ex)
        {
            _moeProcess = null;
            try { process.Dispose(); } catch { }
            AppendMoeLog("启动失败：" + ex.Message);
            MessageBox.Show(this, "启动混合专家模型失败：\n" + ex.Message, "AI 面板", MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }

        AppendMoeLog($"[{DateTime.Now:HH:mm:ss}] 已启动，PID {process.Id}");
        ShowPage(PageView.Moe);
        MoeTabs.SelectedIndex = 0;
        await UpdateStatusAsync();
        UpdateMoeInfoUi();
    }

    private async Task<bool> StartMoeProxyAsync(int listenPort, int upstreamPort)
    {
        if (!File.Exists(ProxyScriptPath))
        {
            AppendMoeLog("MoE 代理脚本不存在：" + ProxyScriptPath);
            return false;
        }

        string python = ResolvePythonPath();
        var psi = new ProcessStartInfo
        {
            FileName = python,
            WorkingDirectory = Path.GetDirectoryName(ProxyScriptPath) ?? @"C:\AI\KVMem",
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        psi.ArgumentList.Add("-u");
        psi.ArgumentList.Add(ProxyScriptPath);
        psi.ArgumentList.Add("--listen-host");
        psi.ArgumentList.Add("0.0.0.0");
        psi.ArgumentList.Add("--listen-port");
        psi.ArgumentList.Add(listenPort.ToString(CultureInfo.InvariantCulture));
        psi.ArgumentList.Add("--upstream-host");
        psi.ArgumentList.Add("127.0.0.1");
        psi.ArgumentList.Add("--upstream-port");
        psi.ArgumentList.Add(upstreamPort.ToString(CultureInfo.InvariantCulture));
        psi.ArgumentList.Add("--preserve-thinking");

        var proxy = new Process
        {
            StartInfo = psi,
            EnableRaisingEvents = true
        };
        proxy.OutputDataReceived += (_, e) =>
        {
            if (e.Data != null)
                AppendMoeLog("[moe-proxy] " + e.Data);
        };
        proxy.ErrorDataReceived += (_, e) =>
        {
            if (e.Data != null)
                AppendMoeLog("[moe-proxy] " + e.Data);
        };
        proxy.Exited += (_, _) =>
        {
            AppendMoeLog($"[{DateTime.Now:HH:mm:ss}] MoE 局域网代理已退出（代码 {TryGetExitCode(proxy)}）");
            if (ReferenceEquals(_moeProxyProcess, proxy))
                _moeProxyProcess = null;
            if (!_closing)
            {
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (!_closing)
                    {
                        _ = UpdateStatusAsync();
                        UpdateMoeInfoUi();
                    }
                }));
            }
        };

        _moeProxyProcess = proxy;
        try
        {
            proxy.Start();
            proxy.BeginOutputReadLine();
            proxy.BeginErrorReadLine();
        }
        catch (Exception ex)
        {
            _moeProxyProcess = null;
            try { proxy.Dispose(); } catch { }
            AppendMoeLog("MoE 局域网代理启动失败：" + ex.Message);
            return false;
        }

        for (int i = 0; i < 30; i++)
        {
            await Task.Delay(150);
            if (await PortOpenAsync(listenPort, 100))
            {
                AppendMoeLog($"[{DateTime.Now:HH:mm:ss}] MoE 局域网代理已就绪，PID {proxy.Id}");
                return true;
            }
            if (!IsProcessAlive(proxy))
                break;
        }

        AppendMoeLog($"MoE 局域网代理未能监听端口 {listenPort}");
        var failed = _moeProxyProcess;
        _moeProxyProcess = null;
        if (failed != null)
        {
            try
            {
                if (!failed.HasExited)
                    failed.Kill(entireProcessTree: true);
            }
            catch
            {
            }
        }
        return false;
    }

    private void StopMoeCore(bool refresh)
    {
        int port = GetMoePort();
        var proxy = _moeProxyProcess;
        _moeProxyProcess = null;
        if (proxy != null)
        {
            try
            {
                if (!proxy.HasExited)
                    proxy.Kill(entireProcessTree: true);
            }
            catch
            {
            }
        }
        var process = _moeProcess;
        _moeProcess = null;
        if (process != null)
        {
            try
            {
                if (!process.HasExited)
                    process.Kill(entireProcessTree: true);
            }
            catch
            {
            }
        }
        KillPort(port);
        KillPort(port + 1);
        _moeDecodeHistory.Clear();
        _moePrefillHistory.Clear();
        MoeDecodeChart.Clear();
        MoePrefillChart.Clear();
        if (refresh && !_closing)
        {
            AppendMoeLog($"[{DateTime.Now:HH:mm:ss}] 已请求停止混合专家模型");
            _ = UpdateStatusAsync();
            UpdateMoeInfoUi();
        }
    }

    private void SaveMoeSettings_Click(object sender, RoutedEventArgs e)
    {
        SaveConfig();
        UpdateMoeInfoUi();
        MoeSettingsSavedText.Text = "已保存混合专家设置；请重启混合专家服务";
    }

    private void ResetMoe_Click(object sender, RoutedEventArgs e)
    {
        MoeRuntimeBox.Text = @"C:\AI\KVMem\kvmem-v0.20.poly2";
        MoeModelPathBox.Text = @"C:\AI\models\Qwen4-35B-A3B\Qwen4-35B-A3B-Uncensored-HauhauCS-Aggressive-Q8_K_P.gguf";
        MoeMmprojBox.Text = @"C:\AI\models\Qwen4-35B-A3B\mmproj-Qwen4-35B-A3B-Uncensored-HauhauCS-Aggressive-f16.gguf";
        MoeAliasBox.Text = "qwen";
        MoeGpuBox.Text = "GPU-4ea5f6fd-7ccf-9d03-4898-c35bf3f2e810";
        MoePortBox.Text = "8080";
        long moeMaxContext = ReadModelContextLimit(MoeModelPathBox.Text);
        MoeContextBox.Text = (moeMaxContext > 0 ? moeMaxContext : 262144).ToString(CultureInfo.InvariantCulture);
        MoeBudgetBox.Text = "16384";
        MoeReserveBox.Text = "2048";
        MoeHostMibBox.Text = "4096";
        MoePrefillBox.Text = "1024";
        MoeMaxTokensBox.Text = "1024";
        MoeKvTypeBox.SelectedItem = "q8_0";
        MoeMtpBox.Text = "3";
        MoeThinkingBox.SelectedItem = "off";
        UpdateMoeInfoUi();
        SaveConfig();
        MoeSettingsSavedText.Text = "已恢复默认混合专家设置";
    }

    private void MoeTabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_loaded)
            return;
        if (_loaded && MoeTabs.SelectedIndex == 1)
            UpdateMoeInfoUi();
        UpdateNavSelection();
    }

    private void GatewayTabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_loaded)
            return;
        UpdateNavSelection();
    }

    private void AppendMoeLog(string? line)
    {
        if (string.IsNullOrEmpty(line))
            return;
        if (!Dispatcher.HasShutdownStarted)
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (_closing)
                    return;
                if (MoeLogBox.Text.Length > 160000)
                    MoeLogBox.Text = MoeLogBox.Text[^80000..];
                MoeLogBox.AppendText(line + Environment.NewLine);
                MoeLogBox.ScrollToEnd();
            }));
        }
    }

    private void UpdateMoeInfoUi()
    {
        if (MoeEndpointText == null)
            return;
        int port = GetMoePort();
        string model = CleanPathValue(MoeModelPathBox.Text);
        string mmproj = CleanPathValue(MoeMmprojBox.Text);
        MoeEndpointText.Text = $"0.0.0.0:{port}";
        MoeModelInfoText.Text = model.Length > 0 ? Path.GetFileName(model) : "Qwen4-35B-A3B";
        MoeContextInfoText.Text = MoeContextBox.Text.Trim();
        MoeBudgetInfoText.Text = $"B {MoeBudgetBox.Text.Trim()} · R {MoeReserveBox.Text.Trim()}";
        string hostLabel = (MoeHostMibBox.Text.Trim() is "" or "0")
            ? "不限制"
            : MoeHostMibBox.Text.Trim() + " MiB";
        string thinkingLabel = MoeThinkingBox.SelectedItem as string ?? "off";
        MoeKvInfoText.Text = $"{MoeKvTypeBox.SelectedItem as string ?? "q8_0"} · Host {hostLabel}";
        MoeConfigInfoText.Text =
            $"模型：{model}\n" +
            $"视觉投影：{(mmproj.Length > 0 ? mmproj : "未配置")}\n" +
            $"客户端模型显示 ID：{(MoeAliasBox.Text.Trim().Length > 0 ? MoeAliasBox.Text.Trim() : "qwen")} · 端口：{port} · GPU：{MoeGpuBox.Text.Trim()}\n" +
            $"上下文：{MoeContextBox.Text.Trim()} · 工作集 B：{MoeBudgetBox.Text.Trim()} · 生成预留 R：{MoeReserveBox.Text.Trim()} · Host：{hostLabel}\n" +
            $"Prefill：{MoePrefillBox.Text.Trim()} · 最大输出：{MoeMaxTokensBox.Text.Trim()} · KV：{MoeKvTypeBox.SelectedItem as string ?? "q8_0"} · MTP：{MoeMtpBox.Text.Trim()} · 思考：{thinkingLabel}";
        bool running = IsProcessAlive(_moeProcess);
        MoeStartButton.IsEnabled = !running;
        MoeStopButton.IsEnabled = running;
    }

    private async Task UpdateMoeMetricsAsync()
    {
        if (!_loaded)
            return;

        double decodeRate = 0;
        double prefillRate = 0;
        string liveSummary = "实时：未运行";
        int port = GetMoePort();
        if (await PortOpenAsync(port, 100))
        {
            try
            {
                string? json = null;
                using (var response = await Http.GetAsync($"http://127.0.0.1:{port}/metrics"))
                {
                    if (response.IsSuccessStatusCode)
                        json = await response.Content.ReadAsStringAsync();
                }
                if (!string.IsNullOrWhiteSpace(json))
                {
                    var root = JsonNode.Parse(json) as JsonObject;
                    var live = root?["live"] as JsonObject;
                    decodeRate = GetNodeDouble(live, "tok_s", 0);
                    prefillRate = GetNodeDouble(live, "prefill_tok_s_mean", 0);
                    string state = GetNodeString(live, "state") ?? "unknown";
                    double generated = GetNodeDouble(live, "generated", 0);
                    double maxTokens = GetNodeDouble(live, "max_tokens", 0);
                    liveSummary = state == "generating"
                        ? $"实时：生成中 · {decodeRate:0.0} tok/s · 已生成 {generated:0}/{maxTokens:0}"
                        : state == "reading" ? "实时：预填充中…"
                        : state == "idle" ? "实时：空闲"
                        : state == "unloaded" ? "实时：未加载"
                        : $"实时：{state}";
                }
            }
            catch
            {
            }
        }

        AppendSample(_moeDecodeHistory, decodeRate);
        AppendSample(_moePrefillHistory, prefillRate);
        MoeDecodeChart.SetValues(_moeDecodeHistory);
        MoePrefillChart.SetValues(_moePrefillHistory);
        MoeCpuChart.SetValues(_cpuHistory);
        MoeLiveInfoText.Text = liveSummary;
        double decodePeak = _moeDecodeHistory.Count > 0 ? _moeDecodeHistory.Max() : 0;
        double prefillPeak = _moePrefillHistory.Count > 0 ? _moePrefillHistory.Max() : 0;
        double cpuPeak = _cpuHistory.Count > 0 ? _cpuHistory.Max() : 0;
        MoeDecodeChartInfoText.Text = $"最近 80 个采样点 · 峰值 {decodePeak:0.0} tok/s";
        MoePrefillChartInfoText.Text = $"最近 80 个采样点 · 峰值 {prefillPeak:0.0} tok/s";
        MoeCpuChartInfoText.Text = $"最近 80 个采样点（约 2 分钟） · 峰值 {cpuPeak:0}%";
    }

    // ---------- Status and process/port helpers ----------

    private async void StatusTimer_Tick(object? sender, EventArgs e)
    {
        if (_statusBusy || !_loaded || _closing)
            return;
        _statusBusy = true;
        try
        {
            await UpdateStatusAsync();
        }
        catch
        {
        }
        finally
        {
            _statusBusy = false;
        }
    }

    private async Task UpdateStatusAsync()
    {
        if (!_loaded)
            return;

        bool modelProc = IsProcessAlive(_modelProcess);
        bool gwProc = IsProcessAlive(_gatewayProcess);
        bool moeProc = IsProcessAlive(_moeProcess);
        bool dualPort = DualPortCheck.IsChecked == true;
        int modelPort = modelProc ? _activeModelPort : GetUiWorkerPort();
        int proxyPort = modelProc && _activeProxyPort > 0 ? _activeProxyPort : (dualPort ? GetUiProxyPort() : 0);
        int moePort = GetMoePort();

        var modelTask = PortOpenAsync(modelPort);
        var gwTask = PortOpenAsync(GatewayPort);
        var comfyTask = PortOpenAsync(ComfyPort);
        var proxyTask = proxyPort > 0 ? PortOpenAsync(proxyPort) : Task.FromResult(false);
        var moeTask = PortOpenAsync(moePort);
        await Task.WhenAll(modelTask, gwTask, comfyTask, proxyTask, moeTask);

        bool modelPortOpen = modelTask.Result;
        bool gwPortOpen = gwTask.Result;
        bool comfyOpen = comfyTask.Result;
        bool proxyOpen = proxyTask.Result;
        bool moeOpen = moeTask.Result;
        bool moeServiceOpen = moeOpen && await IsMoeServiceAsync(moePort);

        bool modelRunning = modelProc || modelPortOpen;
        bool modelStarting = modelProc && !modelPortOpen;
        bool proxyNeeded = proxyPort > 0 && (dualPort || (modelProc && _activeProxyPort > 0));
        bool proxyOffline = proxyNeeded && !proxyOpen;
        string modelShort = modelStarting ? "启动中…" : !modelRunning ? "未运行" : proxyOffline ? "运行中（代理离线）" : "运行中";
        string modelSide = modelStarting ? "模型启动中…" : !modelRunning ? "模型未运行" : proxyOffline ? "模型运行中 · 代理离线" : "模型运行中";

        ModelStatusText.Text = modelShort;
        SideModelText.Text = modelSide;
        ModelStatusText.Foreground = LookupBrush(modelRunning ? "TextSecondary" : "Muted");
        SideModelText.Foreground = LookupBrush(modelRunning ? "TextSecondary" : "Muted");
        SetDot(ModelStatusDot, modelRunning, modelStarting);
        SetDot(SideModelDot, modelRunning, modelStarting);
        StartModelButton.IsEnabled = !(modelRunning || modelStarting);
        StopModelButton.IsEnabled = modelRunning || modelStarting;
        StartModelButton.Content = modelStarting ? "启动中…" : modelRunning ? "正在运行" : "启动模型";

        bool gwRunning = gwProc || gwPortOpen;
        bool gwStarting = gwProc && !gwPortOpen;
        string gwShort;
        if (gwStarting)
            gwShort = "网关启动中…";
        else if (gwRunning)
            gwShort = comfyOpen ? "网关运行中 · ComfyUI 运行中" : "网关运行中 · ComfyUI 未运行";
        else
            gwShort = "未运行";

        GwStatusText.Text = gwShort;
        SideGwText.Text = gwStarting ? "网关启动中…" : gwRunning ? "网关运行中" : "网关未运行";
        GwStatusText.Foreground = LookupBrush(gwRunning ? "TextSecondary" : "Muted");
        SideGwText.Foreground = LookupBrush(gwRunning ? "TextSecondary" : "Muted");
        SetDot(GwStatusDot, gwRunning, gwStarting);
        SetDot(SideGwDot, gwRunning, gwStarting);
        StartGatewayButton.IsEnabled = !(gwRunning || gwStarting);
        StopGatewayButton.IsEnabled = gwRunning || gwStarting;
        StartGatewayButton.Content = gwStarting ? "启动中…" : gwRunning ? "正在运行" : "启动图像网关";

        bool moeRunning = moeProc || moeServiceOpen;
        bool moeStarting = moeProc && !moeServiceOpen;
        string moeShort = moeStarting ? "启动中…" : moeRunning ? "运行中" : "未运行";
        MoeStatusText.Text = moeShort;
        MoeServiceStateText.Text = moeShort;
        MoeStatusText.Foreground = LookupBrush(moeRunning ? "TextSecondary" : "Muted");
        MoeServiceStateText.Foreground = LookupBrush(moeRunning ? "TextSecondary" : "Muted");
        SetDot(MoeStatusDot, moeRunning, moeStarting);
        MoeStartButton.IsEnabled = !(moeRunning || moeStarting);
        MoeStopButton.IsEnabled = moeRunning || moeStarting;
        MoeStartButton.Content = moeStarting ? "启动中…" : moeRunning ? "正在运行" : "启动混合专家";

        UpdateTrayStatus(modelRunning, modelStarting, gwRunning, gwStarting, moeRunning, moeStarting);
    }

    private static async Task<bool> IsMoeServiceAsync(int port)
    {
        try
        {
            using var response = await Http.GetAsync($"http://127.0.0.1:{port}/health");
            if (!response.IsSuccessStatusCode)
                return false;
            string text = await response.Content.ReadAsStringAsync();
            var json = JsonNode.Parse(text) as JsonObject;
            return string.Equals(GetNodeString(json, "service"), "strata", StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    // ---------- Information page ----------

    private async void InfoTimer_Tick(object? sender, EventArgs e)
    {
        if (_infoBusy || !_loaded || _closing)
            return;
        _infoBusy = true;
        try
        {
            await UpdateInfoAsync();
            await UpdateGatewayInfoAsync();
            await UpdateMoeMetricsAsync();
        }
        catch
        {
        }
        finally
        {
            _infoBusy = false;
        }
    }

    private async Task UpdateInfoAsync()
    {
        if (!_loaded)
            return;

        UpdateCpuUsage();

        bool modelProc = IsProcessAlive(_modelProcess);
        bool dualPort = DualPortCheck.IsChecked == true;
        int port = modelProc ? _activeModelPort : GetUiWorkerPort();
        int proxyPort = modelProc && _activeProxyPort > 0 ? _activeProxyPort : GetUiProxyPort();
        var modelPortTask = PortOpenAsync(port, 120);
        var proxyPortTask = dualPort && proxyPort > 0 ? PortOpenAsync(proxyPort, 120) : Task.FromResult(false);
        await Task.WhenAll(modelPortTask, proxyPortTask);
        bool modelPortOpen = modelPortTask.Result;
        bool proxyOpen = proxyPortTask.Result;
        bool running = modelProc || modelPortOpen;

        var summary = _modelSummary;
        InfoAliasText.Text = string.IsNullOrWhiteSpace(AliasBox.Text) ? "—" : AliasBox.Text.Trim();
        InfoModelFileText.Text = string.IsNullOrWhiteSpace(Path.GetFileName(ModelPathBox.Text.Trim()))
            ? "—" : Path.GetFileName(ModelPathBox.Text.Trim());
        if (summary != null)
        {
            InfoArchText.Text = string.IsNullOrWhiteSpace(summary.Architecture)
                ? "—"
                : $"{summary.Architecture} · {summary.BlockCount} 层";
            InfoNativeContextText.Text = summary.ContextLength > 0
                ? summary.ContextLength.ToString("N0", CultureInfo.InvariantCulture) + " token"
                : "—";
        }
        else
        {
            InfoArchText.Text = "—";
            InfoNativeContextText.Text = "—";
        }

        string mmproj = MmprojPathBox.Text.Trim();
        InfoVisionText.Text = mmproj.Length == 0
            ? "未配置"
            : "mmproj · " + (MmprojCpuCheck.IsChecked == true ? "CPU" : "GPU");
        InfoKvMemText.Text = KvMemCheck.IsChecked == true
            ? $"开启 · B {BudgetBox.Text.Trim()} / R {ReserveBox.Text.Trim()} / 块 {BlockCombo.SelectedItem}"
            : "关闭";
        InfoParallelText.Text = ParallelBox.Text.Trim() + " 槽位";
        InfoEndpointText.Text = dualPort && proxyPort > 0
            ? $"{proxyPort} 不思考 / {port} 思考 · {AliasBox.Text.Trim()}"
            : $"{HostBox.Text.Trim()}:{port} · {AliasBox.Text.Trim()}";
        if (!dualPort)
            InfoProxyText.Text = "未启用（单端口）";
        else
            InfoProxyText.Text = running && proxyOpen
                ? $"{proxyPort} 运行中（强制关闭思考）"
                : $"{proxyPort} 未运行";
        InfoUptimeText.Text = running && _modelStartedAt is DateTime started
            ? FormatUptime(DateTime.Now - started)
            : "—";
        InfoServiceStateText.Text = running ? "运行中" : "未运行";
        InfoServiceStateText.Foreground = LookupBrush(running ? "Green" : "TextPrimary");

        if (!running)
        {
            if (_lastSlotSampleUtc != null || _decodeHistory.Count > 0 || _prefillHistory.Count > 0)
                ResetMetrics(clearCharts: true);
            InfoRequestStateText.Text = "—";
            InfoRequestProgressText.Text = "模型未启动";
            InfoDecodeSpeedText.Text = "—";
            InfoDecodePeakText.Text = "峰值 —";
            InfoContextUsageText.Text = "当前请求 —";
            InfoSlotStateText.Text = "—";
            InfoSlotProgressText.Text = "—";
            InfoContextText.Text = FormatContext(ContextBox.Text.Trim());
            InfoHostCacheText.Text = "—";
            HostCacheBar.Value = 0;
            await UpdateResourceMetricsAsync();
            return;
        }

        string? slotsJson = await GetSlotsJsonAsync(port);
        if (string.IsNullOrWhiteSpace(slotsJson))
        {
            InfoRequestStateText.Text = "未知";
            InfoRequestProgressText.Text = "无法读取 /slots";
            InfoDecodeSpeedText.Text = "0.0 tok/s";
            InfoDecodePeakText.Text = "峰值 0.0 tok/s";
            InfoContextText.Text = FormatContext(ContextBox.Text.Trim());
            InfoContextUsageText.Text = "当前请求 —";
            await UpdateResourceMetricsAsync();
            return;
        }

        bool processing = false;
        int promptTokens = 0;
        int promptProcessed = 0;
        int nCtx = 0;
        int decoded = 0;
        int remain = 0;
        long hostBytes = 0;
        long hostBudgetBytes = 0;

        try
        {
            using var doc = JsonDocument.Parse(slotsJson);
            var root = doc.RootElement;
            if (root.ValueKind == JsonValueKind.Array && root.GetArrayLength() > 0)
            {
                var slot = root[0];
                processing = slot.TryGetProperty("is_processing", out var procProp) && procProp.ValueKind == JsonValueKind.True;
                promptTokens = GetInt(slot, "n_prompt_tokens");
                promptProcessed = GetInt(slot, "n_prompt_tokens_processed");
                nCtx = GetInt(slot, "n_ctx");

                if (slot.TryGetProperty("next_token", out var nt) && nt.ValueKind == JsonValueKind.Array && nt.GetArrayLength() > 0)
                {
                    var next = nt[0];
                    decoded = GetInt(next, "n_decoded");
                    remain = GetInt(next, "n_remain");
                }

                if (slot.TryGetProperty("kvmem", out var kv) && kv.ValueKind == JsonValueKind.Object &&
                    kv.TryGetProperty("storage", out var storage) && storage.ValueKind == JsonValueKind.Object)
                {
                    hostBytes = GetLong(storage, "host_payload_bytes");
                    hostBudgetBytes = GetLong(storage, "host_payload_budget_bytes");
                }
            }
        }
        catch
        {
        }

        DateTime now = DateTime.UtcNow;
        double decodeRate = 0;
        double prefillRate = 0;
        if (_lastSlotSampleUtc is DateTime previous && processing)
        {
            double dt = (now - previous).TotalSeconds;
            bool reset = (_lastDecoded >= 0 && decoded < _lastDecoded) ||
                         (_lastPromptProcessed >= 0 && promptProcessed < _lastPromptProcessed);
            if (!reset && dt > 0.05)
            {
                if (_lastDecoded >= 0 && decoded >= _lastDecoded)
                {
                    int delta = decoded - _lastDecoded;
                    if (delta > 0)
                        decodeRate = delta / dt;
                }
                if (_lastPromptProcessed >= 0 && promptProcessed >= _lastPromptProcessed)
                {
                    int delta = promptProcessed - _lastPromptProcessed;
                    if (delta > 0)
                        prefillRate = delta / dt;
                }
            }
        }

        _lastSlotSampleUtc = now;
        _lastDecoded = decoded;
        _lastPromptProcessed = promptProcessed;

        AppendSample(_decodeHistory, decodeRate);
        AppendSample(_prefillHistory, prefillRate);

        double decodePeak = _decodeHistory.Count > 0 ? _decodeHistory.Max() : 0;
        double prefillPeak = _prefillHistory.Count > 0 ? _prefillHistory.Max() : 0;

        DecodeSpeedChart.SetValues(_decodeHistory);
        PrefillSpeedChart.SetValues(_prefillHistory);
        DecodeChartInfoText.Text = $"最近 {ChartPoints} 个采样点（约 2 分钟）· 峰值 {decodePeak:0.0} tok/s";
        PrefillChartInfoText.Text = $"最近 {ChartPoints} 个采样点（约 2 分钟）· 峰值 {prefillPeak:0.0} tok/s";

        InfoDecodeSpeedText.Text = decodeRate.ToString("0.0", CultureInfo.InvariantCulture) + " tok/s";
        InfoDecodePeakText.Text = $"峰值 {decodePeak:0.0} tok/s";
        InfoRequestStateText.Text = processing ? "生成中" : "空闲";
        InfoRequestProgressText.Text = (promptTokens > 0 || decoded > 0)
            ? $"提示 {promptProcessed}/{promptTokens} · 已生成 {decoded}"
            : "等待请求";
        InfoSlotStateText.Text = processing ? "生成中" : "空闲";
        InfoSlotProgressText.Text = $"提示 {promptProcessed}/{promptTokens} · 已生成 {decoded} · 剩余 {remain}";

        int contextSize = nCtx > 0 ? nCtx : ParseIntOrDefault(ContextBox.Text.Trim(), 0);
        InfoContextText.Text = contextSize > 0 ? contextSize.ToString("N0", CultureInfo.InvariantCulture) : "—";
        InfoContextUsageText.Text = contextSize > 0
            ? $"{promptTokens + decoded:N0} / {contextSize:N0}"
            : "当前请求 —";

        double hostUsedMiB = hostBytes / 1048576.0;
        double hostBudgetMiB = hostBudgetBytes / 1048576.0;
        if (hostBudgetBytes > 0)
        {
            InfoHostCacheText.Text = $"{hostUsedMiB:0.0} / {hostBudgetMiB:0.0} MiB";
            HostCacheBar.Value = Math.Min(100, hostUsedMiB / hostBudgetMiB * 100);
        }
        else
        {
            InfoHostCacheText.Text = "—";
            HostCacheBar.Value = 0;
        }

        await UpdateResourceMetricsAsync();
    }

    private async Task UpdateResourceMetricsAsync()
    {
        // System memory.
        try
        {
            var mem = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
            if (GlobalMemoryStatusEx(ref mem))
            {
                double totalGb = mem.ullTotalPhys / 1073741824.0;
                double usedGb = (mem.ullTotalPhys - mem.ullAvailPhys) / 1073741824.0;
                double percent = totalGb > 0 ? usedGb / totalGb * 100 : 0;
                InfoSysMemText.Text = $"{usedGb:0.0} / {totalGb:0.0} GB ({percent:0}%)";
                SysMemBar.Value = Math.Min(100, percent);
            }
            else
            {
                InfoSysMemText.Text = "—";
                SysMemBar.Value = 0;
            }
        }
        catch
        {
            InfoSysMemText.Text = "—";
            SysMemBar.Value = 0;
        }

        // GPU metrics: nvidia-smi is comparatively expensive, refresh every ~3 seconds.
        if (_lastGpuMetrics == null || (DateTime.UtcNow - _lastGpuSampleUtc).TotalSeconds >= 3)
        {
            _lastGpuMetrics = await ReadGpuMetricsAsync();
            _lastGpuSampleUtc = DateTime.UtcNow;
        }

        if (_lastGpuMetrics is GpuMetrics gpu && gpu.MemoryTotalMiB > 0)
        {
            double memPercent = Math.Min(100, gpu.MemoryUsedMiB * 100.0 / gpu.MemoryTotalMiB);
            InfoGpuMemText.Text = $"{gpu.MemoryUsedMiB:N0} / {gpu.MemoryTotalMiB:N0} MiB";
            GpuMemBar.Value = memPercent;
            InfoGpuUtilText.Text = gpu.Utilization + "%";
            GpuUtilBar.Value = Math.Min(100, gpu.Utilization);
            InfoGpuTempText.Text = gpu.TemperatureC.ToString("0.0", CultureInfo.InvariantCulture) + " °C";
        }
        else
        {
            InfoGpuMemText.Text = "—";
            GpuMemBar.Value = 0;
            InfoGpuUtilText.Text = "—";
            GpuUtilBar.Value = 0;
            InfoGpuTempText.Text = "—";
        }

        long modelBytes = GetModelWorkingSetBytes();
        InfoModelMemText.Text = modelBytes > 0 ? FormatBytes(modelBytes) : "—";
    }

    private static ulong ToUInt64(FILETIME time)
        => ((ulong)time.dwHighDateTime << 32) | time.dwLowDateTime;

    private void UpdateCpuUsage()
    {
        if (!GetSystemTimes(out FILETIME idle, out FILETIME kernel, out FILETIME user))
        {
            InfoCpuText.Text = "—";
            CpuUsageBar.Value = 0;
            return;
        }

        ulong currentIdle = ToUInt64(idle);
        ulong currentKernel = ToUInt64(kernel);
        ulong currentUser = ToUInt64(user);
        double usage = 0;

        if (_lastCpuSampleUtc != null)
        {
            ulong idleDelta = currentIdle >= _lastCpuIdle ? currentIdle - _lastCpuIdle : 0;
            ulong kernelDelta = currentKernel >= _lastCpuKernel ? currentKernel - _lastCpuKernel : 0;
            ulong userDelta = currentUser >= _lastCpuUser ? currentUser - _lastCpuUser : 0;
            ulong total = kernelDelta + userDelta;
            if (total > 0)
                usage = Math.Clamp((double)(total - Math.Min(idleDelta, total)) / total * 100.0, 0, 100);
        }

        _lastCpuIdle = currentIdle;
        _lastCpuKernel = currentKernel;
        _lastCpuUser = currentUser;
        _lastCpuSampleUtc = DateTime.UtcNow;

        AppendSample(_cpuHistory, usage);
        double peak = _cpuHistory.Count > 0 ? _cpuHistory.Max() : 0;

        InfoCpuText.Text = usage.ToString("0.0", CultureInfo.InvariantCulture) + "%";
        CpuUsageBar.Value = usage;
        CpuUsageChart.SetValues(_cpuHistory);
        CpuChartInfoText.Text = $"最近 {ChartPoints} 个采样点（约 2 分钟）· 当前 {usage:0.0}% · 峰值 {peak:0.0}%";
    }

    private static async Task<string?> GetSlotsJsonAsync(int port)
    {
        try
        {
            return await Http.GetStringAsync($"http://127.0.0.1:{port}/slots");
        }
        catch
        {
            return null;
        }
    }

    private static async Task<GpuMetrics?> ReadGpuMetricsAsync()
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "nvidia-smi",
                Arguments = "--query-gpu=utilization.gpu,memory.used,memory.total,temperature.gpu --format=csv,noheader,nounits",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            using var p = Process.Start(psi);
            if (p == null)
                return null;
            string output = await p.StandardOutput.ReadToEndAsync();
            await p.WaitForExitAsync();
            if (p.ExitCode != 0)
                return null;

            foreach (var raw in output.Split('\n'))
            {
                var line = raw.Trim();
                if (line.Length == 0)
                    continue;
                var parts = line.Split(',');
                if (parts.Length < 4)
                    continue;
                if (!int.TryParse(parts[0].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int util))
                    continue;
                if (!long.TryParse(parts[1].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out long used))
                    continue;
                if (!long.TryParse(parts[2].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out long total))
                    continue;
                if (!double.TryParse(parts[3].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double temp))
                    continue;
                return new GpuMetrics(util, used, total, temp);
            }
        }
        catch
        {
        }
        return null;
    }

    private static long GetModelWorkingSetBytes()
    {
        try
        {
            var procs = Process.GetProcessesByName("llama-kvmem-server");
            long sum = 0;
            foreach (var p in procs)
            {
                try { sum += p.WorkingSet64; } catch { }
                finally { p.Dispose(); }
            }
            return sum;
        }
        catch
        {
            return 0;
        }
    }

    private static int GetInt(JsonElement obj, string name)
    {
        if (obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty(name, out var prop) &&
            prop.ValueKind == JsonValueKind.Number && prop.TryGetInt32(out int value))
            return value;
        return 0;
    }

    private static long GetLong(JsonElement obj, string name)
    {
        if (obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty(name, out var prop) &&
            prop.ValueKind == JsonValueKind.Number && prop.TryGetInt64(out long value))
            return value;
        return 0;
    }

    private static int ParseIntOrDefault(string text, int fallback)
        => int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) ? value : fallback;

    private static string FormatContext(string text)
    {
        int value = ParseIntOrDefault(text, 0);
        return value > 0 ? value.ToString("N0", CultureInfo.InvariantCulture) : (text.Length > 0 ? text : "—");
    }

    private static string FormatUptime(TimeSpan elapsed)
    {
        if (elapsed.TotalHours >= 1)
            return $"{(int)elapsed.TotalHours:00}:{elapsed.Minutes:00}:{elapsed.Seconds:00}";
        return $"{elapsed.Minutes:00}:{elapsed.Seconds:00}";
    }

    private static string FormatBytes(long bytes)
    {
        if (bytes >= 1073741824L)
            return (bytes / 1073741824.0).ToString("0.00", CultureInfo.InvariantCulture) + " GB";
        if (bytes >= 1048576L)
            return (bytes / 1048576.0).ToString("0", CultureInfo.InvariantCulture) + " MiB";
        return (bytes / 1024.0).ToString("0", CultureInfo.InvariantCulture) + " KiB";
    }

    private static void AppendSample(List<double> history, double value)
    {
        history.Add(value);
        while (history.Count > ChartPoints)
            history.RemoveAt(0);
    }

    private void ResetMetrics(bool clearCharts)
    {
        _lastSlotSampleUtc = null;
        _lastDecoded = -1;
        _lastPromptProcessed = -1;
        if (!clearCharts)
            return;
        _decodeHistory.Clear();
        _prefillHistory.Clear();
        DecodeSpeedChart.Clear();
        PrefillSpeedChart.Clear();
        DecodeChartInfoText.Text = "最近 80 个采样点（约 2 分钟）";
        PrefillChartInfoText.Text = "最近 80 个采样点（约 2 分钟）";
        InfoDecodeSpeedText.Text = "—";
        InfoDecodePeakText.Text = "峰值 —";
    }

    private Brush LookupBrush(string key) => (Brush)FindResource(key);

    private void SetDot(Ellipse dot, bool running, bool starting)
    {
        dot.Fill = LookupBrush(running ? "Green" : starting ? "Accent" : "Muted");
    }

    private static bool IsProcessAlive(Process? process)
    {
        if (process == null)
            return false;
        try
        {
            return !process.HasExited;
        }
        catch
        {
            return false;
        }
    }

    private static async Task<bool> PortOpenAsync(int port, int timeoutMs = 150)
    {
        if (port <= 0 || port > 65535)
            return false;
        try
        {
            using var client = new TcpClient();
            await client.ConnectAsync(IPAddress.Loopback, port).WaitAsync(TimeSpan.FromMilliseconds(timeoutMs));
            return client.Connected;
        }
        catch
        {
            return false;
        }
    }

    private static HashSet<int> PidsOnPort(int port)
    {
        var result = new HashSet<int>();
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "netstat",
                Arguments = "-ano -p TCP",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            using var p = Process.Start(psi);
            if (p == null)
                return result;
            string output = p.StandardOutput.ReadToEnd();
            p.WaitForExit(2000);

            foreach (var raw in output.Split('\n'))
            {
                var line = raw.Trim();
                if (!line.Contains("LISTENING", StringComparison.OrdinalIgnoreCase))
                    continue;
                var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length < 5)
                    continue;
                string local = parts[1];
                int colon = local.LastIndexOf(':');
                if (colon < 0)
                    continue;
                if (!int.TryParse(local[(colon + 1)..], NumberStyles.Integer, CultureInfo.InvariantCulture, out int pno) || pno != port)
                    continue;
                if (int.TryParse(parts[^1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int pid))
                    result.Add(pid);
            }
        }
        catch
        {
        }
        return result;
    }

    private static void KillPort(int port)
    {
        foreach (var pid in PidsOnPort(port))
        {
            if (pid == Environment.ProcessId)
                continue;
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = "taskkill",
                    Arguments = $"/F /T /PID {pid}",
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };
                using var p = Process.Start(psi);
                p?.WaitForExit(1500);
            }
            catch
            {
            }
        }
    }

    // ---------- Settings ----------

    private void LoadConfig()
    {
        try
        {
            if (!File.Exists(ConfigPath))
                return;
            var settings = JsonSerializer.Deserialize<PanelSettings>(File.ReadAllText(ConfigPath, Encoding.UTF8));
            if (settings == null)
                return;

            SetText(ModelPathBox, settings.ModelPath);
            SetText(MmprojPathBox, settings.MmprojPath);
            SetText(AliasBox, settings.Alias);
            if (AliasBox.Text.Trim() is "Qwen3.5" or "Qwen4")
                AliasBox.Text = "qwen";
            SetText(HostBox, settings.Host);
            SetText(PortBox, settings.Port);
            SetText(ThinkPortBox, settings.ThinkPort);
            SetText(NoThinkPortBox, settings.NoThinkPort);
            if (settings.DualPortEnabled.HasValue)
                DualPortCheck.IsChecked = settings.DualPortEnabled.Value;
            if (settings.ApiKey != null)
                SetModelApiKey(settings.ApiKey);
            SetText(ContextBox, settings.Context);
            SetText(NglBox, settings.Ngl);
            SetText(MaxTokensBox, settings.MaxTokens);
            SetText(BatchBox, settings.Batch);
            SetText(UbatchBox, settings.Ubatch);
            SetText(ParallelBox, settings.Parallel);
            SetCombo(FaCombo, settings.Fa);
            SetCombo(KvTypeCombo, settings.KvType);
            SetText(ThreadsBox, settings.Threads);
            SetText(ThreadsBatchBox, settings.ThreadsBatch);
            SetText(ThreadsHttpBox, settings.ThreadsHttp);
            SetCombo(LoadModeCombo, settings.LoadMode);
            if (settings.CpuOnly.HasValue)
                CpuOnlyCheck.IsChecked = settings.CpuOnly.Value;

            if (settings.KvMemEnabled.HasValue)
                KvMemCheck.IsChecked = settings.KvMemEnabled.Value;
            SetCombo(BlockCombo, settings.Block);
            SetText(BudgetBox, settings.Budget);
            SetText(ReserveBox, settings.Reserve);
            SetText(HostMibBox, settings.HostMib);
            SetText(SinkBox, settings.Sink);
            SetText(RecentBox, settings.Recent);
            if (settings.LrfuEnabled.HasValue)
                LrfuCheck.IsChecked = settings.LrfuEnabled.Value;
            SetText(LambdaBox, settings.Lambda);
            SetText(TopFracBox, settings.TopFrac);
            SetCombo(ScoreAggCombo, settings.ScoreAgg);
            SetCombo(MethodCombo, settings.Method);
            SetText(QueryLastBox, settings.QueryLast);
            SetText(QueryMaxBox, settings.QueryMax);
            SetCombo(ReplayCombo, settings.Replay);
            SetCombo(PolicyCombo, settings.Policy);
            SetText(GpuRatioBox, settings.GpuRatio);
            SetText(CpuGbBox, settings.CpuGb);
            SetText(DiskPathBox, settings.DiskPath);
            SetText(DiskMibBox, settings.DiskMib);

            if (settings.MmprojCpu.HasValue)
                MmprojCpuCheck.IsChecked = settings.MmprojCpu.Value;
            SetText(ImageMinBox, settings.ImageMin);
            SetText(ImageMaxBox, settings.ImageMax);
            SetText(ReasoningBudgetBox, settings.ReasoningBudget);
            SetText(ReasoningMsgBox, settings.ReasoningMsg);
            SetText(ExtraArgsBox, settings.ExtraArgs);
            SetText(MoeRuntimeBox, settings.MoeRuntimeRoot);
            SetText(MoeModelPathBox, settings.MoeModelPath);
            SetText(MoeMmprojBox, settings.MoeMmprojPath);
            SetText(MoeAliasBox, settings.MoeAlias);
            if (MoeAliasBox.Text.Trim() is "Qwen4" or "Qwen3.5")
                MoeAliasBox.Text = "qwen";
            SetText(MoeGpuBox, settings.MoeGpu);
            SetText(MoePortBox, settings.MoePort);
            if (MoePortBox.Text.Trim() == "18210")
                MoePortBox.Text = "8080";
            SetText(MoeContextBox, settings.MoeContext);
            if (MoeContextBox.Text.Trim().Length == 0)
                ApplyMoeContextFromModel();
            SetText(MoeBudgetBox, settings.MoeBudget);
            SetText(MoeReserveBox, settings.MoeReserve);
            SetText(MoeHostMibBox, settings.MoeHostMib);
            SetText(MoePrefillBox, settings.MoePrefill);
            SetText(MoeMaxTokensBox, settings.MoeMaxTokens);
            SetCombo(MoeKvTypeBox, settings.MoeKvType);
            SetText(MoeMtpBox, settings.MoeMtpDrafts);
            SetCombo(MoeThinkingBox, settings.MoeThinkingMode);
            if (!string.IsNullOrWhiteSpace(settings.AutoStartBackend))
                SetAutoStartBackend(settings.AutoStartBackend);
            else if (settings.AutoStartImageModel == true)
                SetAutoStartBackend("image");
            else
                SetAutoStartBackend("dense");
            UpdateMoeInfoUi();
        }
        catch
        {
        }
    }

    private void SaveConfig()
    {
        try
        {
            var settings = new PanelSettings
            {
                ModelPath = CleanPathValue(ModelPathBox.Text),
                MmprojPath = CleanPathValue(MmprojPathBox.Text),
                Alias = AliasBox.Text.Trim(),
                Host = HostBox.Text.Trim(),
                Port = PortBox.Text.Trim(),
                DualPortEnabled = DualPortCheck.IsChecked == true,
                ThinkPort = ThinkPortBox.Text.Trim(),
                NoThinkPort = NoThinkPortBox.Text.Trim(),
                ApiKey = GetModelApiKey(),
                Context = ContextBox.Text.Trim(),
                Ngl = NglBox.Text.Trim(),
                MaxTokens = MaxTokensBox.Text.Trim(),
                Batch = BatchBox.Text.Trim(),
                Ubatch = UbatchBox.Text.Trim(),
                Parallel = ParallelBox.Text.Trim(),
                Fa = FaCombo.SelectedItem as string,
                KvType = KvTypeCombo.SelectedItem as string,
                Threads = ThreadsBox.Text.Trim(),
                ThreadsBatch = ThreadsBatchBox.Text.Trim(),
                ThreadsHttp = ThreadsHttpBox.Text.Trim(),
                LoadMode = LoadModeCombo.SelectedItem as string,
                CpuOnly = CpuOnlyCheck.IsChecked == true,
                KvMemEnabled = KvMemCheck.IsChecked == true,
                Block = BlockCombo.SelectedItem as string,
                Budget = BudgetBox.Text.Trim(),
                Reserve = ReserveBox.Text.Trim(),
                HostMib = HostMibBox.Text.Trim(),
                Sink = SinkBox.Text.Trim(),
                Recent = RecentBox.Text.Trim(),
                LrfuEnabled = LrfuCheck.IsChecked == true,
                Lambda = LambdaBox.Text.Trim(),
                TopFrac = TopFracBox.Text.Trim(),
                ScoreAgg = ScoreAggCombo.SelectedItem as string,
                Method = MethodCombo.SelectedItem as string,
                QueryLast = QueryLastBox.Text.Trim(),
                QueryMax = QueryMaxBox.Text.Trim(),
                Replay = ReplayCombo.SelectedItem as string,
                Policy = PolicyCombo.SelectedItem as string,
                GpuRatio = GpuRatioBox.Text.Trim(),
                CpuGb = CpuGbBox.Text.Trim(),
                DiskPath = CleanPathValue(DiskPathBox.Text),
                DiskMib = DiskMibBox.Text.Trim(),
                MmprojCpu = MmprojCpuCheck.IsChecked == true,
                ImageMin = ImageMinBox.Text.Trim(),
                ImageMax = ImageMaxBox.Text.Trim(),
                ReasoningBudget = ReasoningBudgetBox.Text.Trim(),
                ReasoningMsg = ReasoningMsgBox.Text.Trim(),
                ExtraArgs = ExtraArgsBox.Text,
                AutoStartEnabled = AutoStartCheck.IsChecked == true,
                AutoStartBackend = GetAutoStartBackend(),
                AutoStartLanguageModel = GetAutoStartBackend() == "dense",
                AutoStartImageModel = GetAutoStartBackend() == "image",
                MoeRuntimeRoot = CleanPathValue(MoeRuntimeBox.Text),
                MoeModelPath = CleanPathValue(MoeModelPathBox.Text),
                MoeMmprojPath = CleanPathValue(MoeMmprojBox.Text),
                MoeAlias = MoeAliasBox.Text.Trim(),
                MoeGpu = MoeGpuBox.Text.Trim(),
                MoePort = MoePortBox.Text.Trim(),
                MoeContext = MoeContextBox.Text.Trim(),
                MoeBudget = MoeBudgetBox.Text.Trim(),
                MoeReserve = MoeReserveBox.Text.Trim(),
                MoeHostMib = MoeHostMibBox.Text.Trim(),
                MoePrefill = MoePrefillBox.Text.Trim(),
                MoeMaxTokens = MoeMaxTokensBox.Text.Trim(),
                MoeKvType = (MoeKvTypeBox.SelectedItem as string ?? "q8_0"),
                MoeMtpDrafts = MoeMtpBox.Text.Trim(),
                MoeThinkingMode = (MoeThinkingBox.SelectedItem as string ?? "off")
            };
            var json = JsonSerializer.Serialize(settings, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(ConfigPath, json, new UTF8Encoding(false));
        }
        catch
        {
        }
    }

    private static void SetText(TextBox box, string? value)
    {
        if (value != null)
            box.Text = value;
    }

    private static void SetCombo(ComboBox combo, string? value)
    {
        if (value == null)
            return;
        if (combo.ItemsSource is IEnumerable<string> items && items.Contains(value))
            combo.SelectedItem = value;
    }

    // ---------- Auto start and tray ----------

    private static bool IsAutoStartEnabled()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(AutoStartRegistryPath, writable: false);
            string? value = key?.GetValue(AutoStartValueName) as string;
            string? exe = Environment.ProcessPath;
            return !string.IsNullOrWhiteSpace(value) &&
                   !string.IsNullOrWhiteSpace(exe) &&
                   value.Contains(exe, StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    private static bool SetAutoStart(bool enabled)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(AutoStartRegistryPath);
            if (key == null)
                return false;
            if (enabled)
            {
                string? exe = Environment.ProcessPath;
                if (string.IsNullOrWhiteSpace(exe))
                    return false;
                key.SetValue(AutoStartValueName, "\"" + exe + "\" --startup", RegistryValueKind.String);
            }
            else
            {
                key.DeleteValue(AutoStartValueName, throwOnMissingValue: false);
            }
            return true;
        }
        catch
        {
            return false;
        }
    }

    private void ApplyAutoStartStateFromRegistry()
    {
        _suppressAutoStartEvents = true;
        AutoStartCheck.IsChecked = IsAutoStartEnabled();
        _suppressAutoStartEvents = false;
        UpdateAutoStartUi();
    }

    private void AutoStartCheck_Changed()
    {
        if (_suppressAutoStartEvents)
            return;
        bool enabled = AutoStartCheck.IsChecked == true;
        if (!SetAutoStart(enabled))
        {
            _suppressAutoStartEvents = true;
            AutoStartCheck.IsChecked = !enabled;
            _suppressAutoStartEvents = false;
            UpdateAutoStartUi();
            MessageBox.Show(this, "无法修改开机自启设置。", "AI 面板", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        UpdateAutoStartUi();
        SaveConfig();
    }

    private string GetAutoStartBackend()
    {
        if (AutoMoeCheck.IsChecked == true)
            return "moe";
        if (AutoImageCheck.IsChecked == true)
            return "image";
        return "dense";
    }

    private void SetAutoStartBackend(string? backend)
    {
        string value = (backend ?? "").Trim().ToLowerInvariant();
        AutoDenseCheck.IsChecked = value == "dense";
        AutoMoeCheck.IsChecked = value == "moe";
        AutoImageCheck.IsChecked = value == "image";
        if (AutoDenseCheck.IsChecked != true && AutoMoeCheck.IsChecked != true && AutoImageCheck.IsChecked != true)
            AutoDenseCheck.IsChecked = true;
    }

    private void AutoDenseCheck_Click(object sender, RoutedEventArgs e) => SelectAutoStartBackend("dense");

    private void AutoMoeCheck_Click(object sender, RoutedEventArgs e) => SelectAutoStartBackend("moe");

    private void AutoImageCheck_Click(object sender, RoutedEventArgs e) => SelectAutoStartBackend("image");

    private void SelectAutoStartBackend(string backend)
    {
        if (AutoStartCheck.IsChecked != true)
        {
            UpdateAutoStartUi();
            return;
        }
        SetAutoStartBackend(backend);
        UpdateAutoStartUi();
        SaveConfig();
    }

    private void UpdateAutoStartUi()
    {
        bool enabled = AutoStartCheck.IsChecked == true;
        AutoStartModelsPanel.Visibility = enabled ? Visibility.Visible : Visibility.Collapsed;
        AutoDenseCheck.IsEnabled = enabled;
        AutoMoeCheck.IsEnabled = enabled;
        AutoImageCheck.IsEnabled = enabled;
        if (enabled)
        {
            if (AutoDenseCheck.IsChecked != true && AutoMoeCheck.IsChecked != true && AutoImageCheck.IsChecked != true)
                AutoDenseCheck.IsChecked = true;
        }
    }

    private void InitializeTrayIcon()
    {
        if (_trayIcon != null)
            return;
        try
        {
            Drawing.Icon icon;
            try
            {
                string? path = Environment.ProcessPath;
                icon = (!string.IsNullOrWhiteSpace(path) ? Drawing.Icon.ExtractAssociatedIcon(path) : null)
                       ?? Drawing.SystemIcons.Application;
            }
            catch
            {
                icon = Drawing.SystemIcons.Application;
            }

            _trayMenu = new WinForms.ContextMenuStrip();
            _trayShowItem = new WinForms.ToolStripMenuItem("显示 AI 面板");
            _trayShowItem.Click += (_, _) => Dispatcher.Invoke(ShowFromTray);

            _trayStartModelItem = new WinForms.ToolStripMenuItem("启动语言模型");
            _trayStartModelItem.Click += (_, _) => Dispatcher.BeginInvoke(new Action(async () => await StartModelAsync()));
            _trayStopModelItem = new WinForms.ToolStripMenuItem("停止语言模型");
            _trayStopModelItem.Click += (_, _) => Dispatcher.BeginInvoke(new Action(() => StopModelCore(refresh: true)));

            _trayStartGatewayItem = new WinForms.ToolStripMenuItem("启动图像网关");
            _trayStartGatewayItem.Click += (_, _) => Dispatcher.BeginInvoke(new Action(async () => await StartGatewayAsync()));
            _trayStopGatewayItem = new WinForms.ToolStripMenuItem("停止图像网关");
            _trayStopGatewayItem.Click += (_, _) => Dispatcher.BeginInvoke(new Action(() => StopGatewayCore(refresh: true)));

            _trayStartMoeItem = new WinForms.ToolStripMenuItem("启动混合专家");
            _trayStartMoeItem.Click += (_, _) => Dispatcher.BeginInvoke(new Action(async () => await StartMoeAsync()));
            _trayStopMoeItem = new WinForms.ToolStripMenuItem("停止混合专家");
            _trayStopMoeItem.Click += (_, _) => Dispatcher.BeginInvoke(new Action(() => StopMoeCore(refresh: true)));

            _trayExitItem = new WinForms.ToolStripMenuItem("退出 AI 面板");
            _trayExitItem.Click += (_, _) => Dispatcher.Invoke(ExitFromTray);

            _trayMenu.Items.Add(_trayShowItem);
            _trayMenu.Items.Add(new WinForms.ToolStripSeparator());
            _trayMenu.Items.Add(_trayStartModelItem);
            _trayMenu.Items.Add(_trayStopModelItem);
            _trayMenu.Items.Add(new WinForms.ToolStripSeparator());
            _trayMenu.Items.Add(_trayStartGatewayItem);
            _trayMenu.Items.Add(_trayStopGatewayItem);
            _trayMenu.Items.Add(new WinForms.ToolStripSeparator());
            _trayMenu.Items.Add(_trayStartMoeItem);
            _trayMenu.Items.Add(_trayStopMoeItem);
            _trayMenu.Items.Add(new WinForms.ToolStripSeparator());
            _trayMenu.Items.Add(_trayExitItem);

            _trayIcon = new WinForms.NotifyIcon
            {
                Icon = icon,
                Text = "AI 面板",
                ContextMenuStrip = _trayMenu,
                Visible = true
            };
            _trayIcon.DoubleClick += (_, _) => Dispatcher.Invoke(ShowFromTray);
        }
        catch
        {
            _trayIcon = null;
        }
    }

    private void ShowFromTray()
    {
        ShowInTaskbar = true;
        if (!IsVisible)
            Show();
        if (WindowState == WindowState.Minimized)
            WindowState = WindowState.Normal;
        Activate();
        _ = ShowCurrentRunningModelInfoAsync();
    }

    public void ShowFromSecondInstance()
    {
        ShowFromTray();
    }

    private async Task ShowCurrentRunningModelInfoAsync()
    {
        bool denseRunning = IsProcessAlive(_modelProcess) || IsProcessAlive(_proxyProcess) ||
                            await PortOpenAsync(GetUiWorkerPort(), 120);
        if (denseRunning)
        {
            ShowPage(PageView.Info);
            return;
        }
        bool moeRunning = IsProcessAlive(_moeProcess) || await IsMoeServiceAsync(GetMoePort());
        if (moeRunning)
        {
            ShowPage(PageView.Moe);
            MoeTabs.SelectedIndex = 0;
            UpdateNavSelection();
            return;
        }
        bool gwRunning = IsProcessAlive(_gatewayProcess) || await PortOpenAsync(GatewayPort, 120);
        if (gwRunning)
        {
            ShowPage(PageView.Gateway);
            GatewayTabs.SelectedIndex = 0;
            UpdateNavSelection();
            return;
        }
        ShowPage(PageView.Home);
    }

    private void HideToTray()
    {
        if (_trayIcon == null)
        {
            WindowState = WindowState.Minimized;
            return;
        }
        ShowInTaskbar = false;
        Hide();
        if (!_trayHintShown)
        {
            _trayHintShown = true;
            _trayIcon.ShowBalloonTip(2500, "AI 面板", "已隐藏到系统托盘，双击图标可恢复。", WinForms.ToolTipIcon.Info);
        }
    }

    private void ExitFromTray()
    {
        _exitRequested = true;
        ShowFromTray();
        Close();
    }

    private void UpdateTrayStatus(bool modelRunning, bool modelStarting, bool gwRunning, bool gwStarting,
                                  bool moeRunning = false, bool moeStarting = false)
    {
        if (_trayIcon != null)
        {
            string model = modelStarting ? "启动中" : modelRunning ? "运行中" : "未运行";
            string moe = moeStarting ? "启动中" : moeRunning ? "运行中" : "未运行";
            string gateway = gwStarting ? "启动中" : gwRunning ? "运行中" : "未运行";
            string text = $"AI 面板 · 稠密{model} · 混合专家{moe} · 图像{gateway}";
            _trayIcon.Text = text.Length > 63 ? text[..63] : text;
        }
        if (_trayStartModelItem != null)
            _trayStartModelItem.Enabled = !modelRunning && !modelStarting;
        if (_trayStopModelItem != null)
            _trayStopModelItem.Enabled = modelRunning || modelStarting;
        if (_trayStartGatewayItem != null)
            _trayStartGatewayItem.Enabled = !gwRunning && !gwStarting;
        if (_trayStopGatewayItem != null)
            _trayStopGatewayItem.Enabled = gwRunning || gwStarting;
        if (_trayStartMoeItem != null)
            _trayStartMoeItem.Enabled = !moeRunning && !moeStarting;
        if (_trayStopMoeItem != null)
            _trayStopMoeItem.Enabled = moeRunning || moeStarting;
    }

    // ---------- Closing ----------

    protected override void OnClosing(CancelEventArgs e)
    {
        if (_closing)
        {
            base.OnClosing(e);
            return;
        }

        if (!_exitRequested && _trayIcon != null)
        {
            SaveConfig();
            e.Cancel = true;
            HideToTray();
            return;
        }

        bool hasOwnedService = IsProcessAlive(_modelProcess) || IsProcessAlive(_proxyProcess) ||
                               IsProcessAlive(_gatewayProcess) || IsProcessAlive(_moeProcess);
        if (hasOwnedService)
        {
            var result = MessageBox.Show(this,
                "关闭面板会停止由面板启动的模型/图像网关服务。\n\n是否继续？",
                "退出 AI 面板", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (result != MessageBoxResult.Yes)
            {
                e.Cancel = true;
                _exitRequested = false;
                return;
            }
        }

        SaveConfig();
        _closing = true;
        _statusTimer.Stop();
        _infoTimer.Stop();
        StopModelCore(refresh: false);
        StopGatewayCore(refresh: false);
        StopMoeCore(refresh: false);
        base.OnClosing(e);
    }

    protected override void OnClosed(EventArgs e)
    {
        _trayIcon?.Dispose();
        _trayIcon = null;
        _trayMenu?.Dispose();
        _trayMenu = null;
        base.OnClosed(e);
    }
}

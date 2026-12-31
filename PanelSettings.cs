namespace AIPanel;

public sealed class PanelSettings
{
    public string? ModelPath { get; set; }
    public string? MmprojPath { get; set; }
    public string? Alias { get; set; }
    public string? Host { get; set; }
    public string? Port { get; set; }
    public string? ApiKey { get; set; }
    public string? Context { get; set; }
    public string? Ngl { get; set; }
    public string? MaxTokens { get; set; }
    public string? Batch { get; set; }
    public string? Ubatch { get; set; }
    public string? Parallel { get; set; }
    public string? Fa { get; set; }
    public string? KvType { get; set; }
    public string? Threads { get; set; }
    public string? ThreadsBatch { get; set; }
    public string? ThreadsHttp { get; set; }
    public string? LoadMode { get; set; }
    public bool? CpuOnly { get; set; }
    public bool? KvMemEnabled { get; set; }
    public bool? DualPortEnabled { get; set; }
    public string? ThinkPort { get; set; }
    public string? NoThinkPort { get; set; }
    public string? Block { get; set; }
    public string? Budget { get; set; }
    public string? Reserve { get; set; }
    public string? HostMib { get; set; }
    public string? Sink { get; set; }
    public string? Recent { get; set; }
    public bool? LrfuEnabled { get; set; }
    public string? Lambda { get; set; }
    public string? TopFrac { get; set; }
    public string? ScoreAgg { get; set; }
    public string? Method { get; set; }
    public string? QueryLast { get; set; }
    public string? QueryMax { get; set; }
    public string? Replay { get; set; }
    public string? Policy { get; set; }
    public string? GpuRatio { get; set; }
    public string? CpuGb { get; set; }
    public string? DiskPath { get; set; }
    public string? DiskMib { get; set; }
    public bool? MmprojCpu { get; set; }
    public string? ImageMin { get; set; }
    public string? ImageMax { get; set; }
    public string? ReasoningBudget { get; set; }
    public string? ReasoningMsg { get; set; }
    public string? ExtraArgs { get; set; }
    public bool? AutoStartEnabled { get; set; }
    public bool? AutoStartLanguageModel { get; set; }
    public bool? AutoStartImageModel { get; set; }
}

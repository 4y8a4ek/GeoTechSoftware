namespace GeoTechSoftware.App.ViewModels;

public enum LogLevel { Info, Success, Warning, Error }

public sealed class ConsoleMessage
{
    public DateTime Time { get; init; } = DateTime.Now;
    public LogLevel Level { get; init; } = LogLevel.Info;
    public string Text { get; init; } = "";

    public string TimeText => Time.ToString("HH:mm:ss");

    public string LevelText => Level switch
    {
        LogLevel.Success => "OK",
        LogLevel.Warning => "WRN",
        LogLevel.Error => "ERR",
        _ => "INF"
    };

    public string LevelColor => Level switch
    {
        LogLevel.Success => "#4ec9b0",
        LogLevel.Warning => "#dcdcaa",
        LogLevel.Error => "#f48771",
        _ => "#858585"
    };

    public string TextColor => Level switch
    {
        LogLevel.Error => "#f48771",
        LogLevel.Warning => "#dcdcaa",
        _ => "#d4d4d4"
    };

    public string Display => $"[{TimeText}] {LevelText}  {Text}";
}
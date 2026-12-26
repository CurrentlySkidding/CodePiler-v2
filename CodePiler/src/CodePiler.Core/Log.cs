namespace CodePiler.Core;

public enum LogLevel { Info, Good, Warn, Error }

public interface ILog
{
    void Write(string text, LogLevel level = LogLevel.Info);
    void Progress(int percent, string what);
}

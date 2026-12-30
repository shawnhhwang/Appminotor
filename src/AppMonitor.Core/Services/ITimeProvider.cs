namespace AppMonitor.Core.Services;

public interface ITimeProvider
{
    DateTimeOffset UtcNow { get; }
}

public sealed class SystemTimeProvider : ITimeProvider
{
    public static readonly SystemTimeProvider Instance = new();
    public DateTimeOffset UtcNow => DateTimeOffset.UtcNow;
}

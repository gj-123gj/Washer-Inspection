using System.Collections.Concurrent;
using System.Text;
using WasherInspectionCodex.Core;

namespace WasherInspectionCodex.Persistence;

public sealed class FileLogService : ILogService, IDisposable
{
    private readonly string _directory;
    private readonly BlockingCollection<LogEntry> _queue = new(new ConcurrentQueue<LogEntry>());
    private readonly Task _writer;
    public event EventHandler<LogEntry>? EntryWritten;

    public FileLogService(string directory)
    {
        _directory = Path.GetFullPath(directory); Directory.CreateDirectory(_directory);
        _writer = Task.Run(WriterLoop);
    }
    public void Write(LogLevel level, string message, Exception? exception = null)
    {
        var entry = new LogEntry(DateTimeOffset.Now, level, message, exception?.ToString());
        if (!_queue.IsAddingCompleted) _queue.Add(entry);
        EntryWritten?.Invoke(this, entry);
    }
    private void WriterLoop()
    {
        foreach (var entry in _queue.GetConsumingEnumerable())
        {
            var path = Path.Combine(_directory, $"washer-{entry.Timestamp:yyyyMMdd}.log");
            File.AppendAllText(path, entry + Environment.NewLine, new UTF8Encoding(false));
        }
    }
    public void Dispose() { _queue.CompleteAdding(); try { _writer.Wait(TimeSpan.FromSeconds(2)); } catch { } _queue.Dispose(); }
}

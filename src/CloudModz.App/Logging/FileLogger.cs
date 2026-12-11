using System.Collections.Concurrent;
using System.IO;
using System.Text;
using Microsoft.Extensions.Logging;

namespace CloudModz.App.Logging;

/// <summary>Registro a archivo sin dependencias externas, con escritura serializada.</summary>
public sealed class FileLoggerProvider : ILoggerProvider
{
    private readonly string _directory;
    private readonly BlockingCollection<string> _queue = new(new ConcurrentQueue<string>());
    private readonly Thread _writer;
    private readonly string _path;

    public FileLoggerProvider(string directory)
    {
        _directory = directory;
        Directory.CreateDirectory(directory);
        _path = Path.Combine(directory, $"cloudmodz-{DateTime.Now:yyyyMMdd}.log");

        _writer = new Thread(WriteLoop) { IsBackground = true, Name = "CloudModz.LogWriter" };
        _writer.Start();
    }

    public ILogger CreateLogger(string categoryName) => new FileLogger(categoryName, Enqueue);

    private void Enqueue(string line)
    {
        if (!_queue.IsAddingCompleted) _queue.TryAdd(line);
    }

    private void WriteLoop()
    {
        var buffer = new StringBuilder();
        foreach (var line in _queue.GetConsumingEnumerable())
        {
            buffer.Clear();
            buffer.AppendLine(line);
            // Se agrupa lo que llegue en ráfaga para reducir aperturas de archivo.
            while (buffer.Length < 8192 && _queue.TryTake(out var more))
            {
                buffer.AppendLine(more);
            }

            try
            {
                File.AppendAllText(_path, buffer.ToString());
            }
            catch
            {
                // Nunca se rompe la aplicación por un fallo de registro.
            }
        }
    }

    public void Dispose()
    {
        _queue.CompleteAdding();
        _writer.Join(TimeSpan.FromSeconds(2));
        _queue.Dispose();
    }

    private sealed class FileLogger(string category, Action<string> write) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Information;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel)) return;

            var line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} [{logLevel}] {category}: {formatter(state, exception)}";
            if (exception is not null) line += Environment.NewLine + exception;
            write(line);
        }
    }
}

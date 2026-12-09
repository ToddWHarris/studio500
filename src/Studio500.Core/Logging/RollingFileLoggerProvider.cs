// Copyright (c) Bartlow Enterprises. All rights reserved.
// Minimal rolling file logger, so the server needs no extra logging library.
// Rolls when a file reaches maxFileBytes and keeps the newest maxFiles files.

using System.Collections.Concurrent;
using System.Text;
using Microsoft.Extensions.Logging;

namespace Studio500.Core.Logging;

public sealed class RollingFileLoggerProvider : ILoggerProvider
{
    private readonly string _directory;
    private readonly string _prefix;
    private readonly long _maxFileBytes;
    private readonly int _maxFiles;
    private readonly object _lock = new();
    private readonly ConcurrentDictionary<string, FileLogger> _loggers = new();
    private StreamWriter? _writer;
    private string? _currentPath;

    public RollingFileLoggerProvider(string directory, string prefix, long maxFileBytes, int maxFiles)
    {
        _directory = directory;
        _prefix = prefix;
        _maxFileBytes = Math.Max(64 * 1024, maxFileBytes);
        _maxFiles = Math.Max(1, maxFiles);
        Directory.CreateDirectory(directory);
    }

    public ILogger CreateLogger(string categoryName) => _loggers.GetOrAdd(categoryName, c => new FileLogger(this, c));

    internal void Write(string line)
    {
        lock (_lock)
        {
            try
            {
                if (_writer == null || _writer.BaseStream.Length >= _maxFileBytes)
                {
                    Roll();
                }
                _writer!.WriteLine(line);
                _writer.Flush();
            }
            catch
            {
                // Logging must never take the server down.
            }
        }
    }

    private void Roll()
    {
        _writer?.Dispose();
        _currentPath = Path.Combine(_directory, $"{_prefix}-{DateTime.Now:yyyyMMdd-HHmmss}.log");
        _writer = new StreamWriter(new FileStream(_currentPath, FileMode.Append, FileAccess.Write, FileShare.ReadWrite), new UTF8Encoding(false));
        var old = new DirectoryInfo(_directory).GetFiles(_prefix + "-*.log")
            .OrderByDescending(f => f.Name, StringComparer.Ordinal)
            .Skip(_maxFiles);
        foreach (FileInfo f in old)
        {
            try { f.Delete(); } catch { }
        }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            _writer?.Dispose();
            _writer = null;
        }
    }

    private sealed class FileLogger(RollingFileLoggerProvider owner, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Information;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel)) return;
            var sb = new StringBuilder();
            sb.Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff zzz"));
            sb.Append(' ').Append(logLevel.ToString().ToUpperInvariant()).Append(' ');
            sb.Append(category).Append(": ").Append(formatter(state, exception));
            if (exception != null) sb.Append(Environment.NewLine).Append(exception);
            owner.Write(sb.ToString());
        }
    }
}

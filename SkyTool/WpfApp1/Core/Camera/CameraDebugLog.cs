using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using System.Reflection;
using System.Threading.Channels;
using System.Threading;
using System.Threading.Tasks;

namespace InfiniteEnergy.Camera;

// A session has one background writer. Producers never wait for the disk and
// diagnostic failures never propagate into a controller or its restoration.
internal sealed class CameraDebugLog
{
    internal const int HistoryCapacity = 512;
    internal const int QueueCapacity = 4096;
    internal const long SegmentBytes = 8 * 1024 * 1024;
    private static readonly JsonSerializerOptions Json = CreateJson();
    private static JsonSerializerOptions CreateJson()
    {
        var resolver = new DefaultJsonTypeInfoResolver();
        resolver.Modifiers.Add(info =>
        {
            if (info.Kind != JsonTypeInfoKind.Object || info.Type.Namespace != typeof(CameraDebugLog).Namespace) return;
            // Camera settings intentionally expose internal init properties.
            // Include those values, excluding computed getters such as ForPhoto
            // that can recursively create another settings object.
            foreach (var property in info.Type.GetProperties(BindingFlags.Instance | BindingFlags.NonPublic))
            {
                if (property.GetMethod?.IsAssembly != true || property.SetMethod == null || property.GetIndexParameters().Length != 0) continue;
                var jsonProperty = info.CreateJsonPropertyInfo(property.PropertyType, property.Name);
                jsonProperty.Get = property.GetValue;
                info.Properties.Add(jsonProperty);
            }
        });
        return new JsonSerializerOptions { TypeInfoResolver = resolver, Converters = { new JsonStringEnumConverter() } };
    }
    private readonly object _gate = new();
    private readonly Queue<string> _history = new();
    private readonly Dictionary<string, string> _changes = new();
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly long _segmentBytes;
    private Sink _sink;
    private string _error = "";
    private int _segment;
    private long _omitted;
    private sealed class Sink(StreamWriter writer)
    {
        internal readonly StreamWriter Writer = writer;
        internal readonly Channel<string> Queue = Channel.CreateBounded<string>(new BoundedChannelOptions(QueueCapacity)
        { SingleReader = true, FullMode = BoundedChannelFullMode.Wait });
        internal Task Worker;
        internal long Dropped;
    }
    internal string Folder { get; }
    internal bool Enabled { get { lock (_gate) return _sink != null && !_sink.Worker.IsCompleted; } }
    internal string LastError { get { lock (_gate) return _error; } }

    internal CameraDebugLog(string root, long segmentBytes = SegmentBytes)
    {
        Folder = Path.Combine(Path.GetFullPath(root), $"{DateTime.Now:yyyyMMdd-HHmmss-fff}-PID{Environment.ProcessId}-{Guid.NewGuid():N}");
        _segmentBytes = Math.Max(256, segmentBytes);
    }

    internal void Record(string name, object data = null) => RecordCore(name, null, data);
    internal void Changed(string key, string name, object data) => RecordCore(name, key, data);
    private void RecordCore(string name, string key, object data)
    {
        try
        {
            string payload = JsonSerializer.Serialize(data, Json);
            lock (_gate)
            {
                if (key != null)
                {
                    if (_changes.TryGetValue(key, out var prior) && prior == payload) return;
                    _changes[key] = payload;
                }
                string line = Line(name, JsonSerializer.Deserialize<JsonElement>(payload));
                if (_history.Count == HistoryCapacity) { _history.Dequeue(); _omitted++; }
                _history.Enqueue(line);
                if (_sink != null && !_sink.Worker.IsCompleted && !_sink.Queue.Writer.TryWrite(line))
                    Interlocked.Increment(ref _sink.Dropped);
            }
        }
        catch { /* Logging cannot fail the action being observed. */ }
    }
    private string Line(string name, object data) => JsonSerializer.Serialize(new {
        Time = DateTimeOffset.Now, Utc = DateTimeOffset.UtcNow, ElapsedMs = _clock.ElapsedMilliseconds,
        Thread = Environment.CurrentManagedThreadId, Event = name, Data = data }, Json);

    internal bool Enable(object environment)
    {
        lock (_gate)
        {
            if (_sink != null) return !_sink.Worker.IsCompleted;
            StreamWriter writer = null;
            try
            {
                Directory.CreateDirectory(Folder);
                writer = OpenSegment();
                var sink = new Sink(writer);
                sink.Queue.Writer.TryWrite(Line("debug.enabled", new { Environment = environment, StartupEventsOmitted = _omitted }));
                foreach (var line in _history) sink.Queue.Writer.TryWrite(line);
                _error = "";
                _sink = sink;
                sink.Worker = Task.Run(() => WriteAsync(sink));
                return true;
            }
            catch (Exception ex) { writer?.Dispose(); _error = ex.ToString(); return false; }
        }
    }

    private StreamWriter OpenSegment() => new(new FileStream(Path.Combine(Folder, $"events-{++_segment:D4}.jsonl"),
        FileMode.CreateNew, FileAccess.Write, FileShare.Read, 65536, FileOptions.Asynchronous), new UTF8Encoding(false)) { AutoFlush = true };
    private async Task WriteAsync(Sink sink)
    {
        StreamWriter writer = sink.Writer;
        long bytes = 0;
        try
        {
            await foreach (var line in sink.Queue.Reader.ReadAllAsync().ConfigureAwait(false))
            {
                long dropped = Interlocked.Exchange(ref sink.Dropped, 0);
                if (dropped > 0)
                    await writer.WriteLineAsync(Line("debug.queue-overflow", new { Dropped = dropped })).ConfigureAwait(false);
                int length = Encoding.UTF8.GetByteCount(line) + Environment.NewLine.Length;
                if (bytes > 0 && bytes + length > _segmentBytes)
                {
                    await writer.DisposeAsync().ConfigureAwait(false);
                    writer = OpenSegment(); bytes = 0;
                }
                await writer.WriteLineAsync(line).ConfigureAwait(false);
                bytes += length;
            }
            long remaining = Interlocked.Exchange(ref sink.Dropped, 0);
            if (remaining > 0) await writer.WriteLineAsync(Line("debug.queue-overflow", new { Dropped = remaining })).ConfigureAwait(false);
            await writer.WriteLineAsync(Line("debug.writer-stopped", null)).ConfigureAwait(false);
        }
        catch (Exception ex) { lock (_gate) _error = ex.ToString(); }
        finally
        {
            try { await writer.DisposeAsync().ConfigureAwait(false); }
            catch (Exception ex) { lock (_gate) _error = ex.ToString(); }
            sink.Queue.Writer.TryComplete();
        }
    }
    internal async Task DisableAsync()
    {
        Sink sink;
        lock (_gate)
        {
            sink = _sink;
            if (sink == null) return;
            if (!sink.Queue.Writer.TryWrite(Line("debug.disabled", null))) Interlocked.Increment(ref sink.Dropped);
            sink.Queue.Writer.TryComplete();
        }
        await sink.Worker.ConfigureAwait(false);
        lock (_gate) { if (ReferenceEquals(_sink, sink)) _sink = null; }
    }
}

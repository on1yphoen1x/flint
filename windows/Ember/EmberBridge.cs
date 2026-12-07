using System;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace Flint.Ember;

public enum RecordingState
{
    Idle,
    Recording,
    Paused
}

/// Talks to Ember for Windows over \\.\pipe\ember-bridge using newline-delimited JSON.
public sealed class EmberBridge
{
    private const string PipeName = "ember-bridge";

    private readonly Dispatcher _dispatcher;
    private readonly CancellationTokenSource _cancel = new();
    private StreamWriter? _writer;
    private double _elapsedAnchor;
    private DateTimeOffset _anchorTime = DateTimeOffset.Now;
    private DispatcherTimer? _clipSavedTimer;

    public bool IsConnected { get; private set; }
    public RecordingState State { get; private set; } = RecordingState.Idle;
    public bool IsClipping { get; private set; }
    public DateTimeOffset? ClippingSince { get; private set; }
    public bool JustSavedClip { get; private set; }

    public bool IsRecording => State != RecordingState.Idle;

    public event Action? Changed;

    public EmberBridge(Dispatcher dispatcher)
    {
        _dispatcher = dispatcher;
    }

    public void Start() => _ = Task.Run(() => RunAsync(_cancel.Token));

    public void Stop() => _cancel.Cancel();

    public TimeSpan ElapsedAt(DateTimeOffset now)
    {
        var seconds = State == RecordingState.Recording
            ? _elapsedAnchor + Math.Max((now - _anchorTime).TotalSeconds, 0)
            : _elapsedAnchor;
        return TimeSpan.FromSeconds(seconds);
    }

    public TimeSpan ClippingElapsedAt(DateTimeOffset now) =>
        ClippingSince is { } since && now > since ? now - since : TimeSpan.Zero;

    public void TogglePause() => Send(State == RecordingState.Paused ? "resume" : "pause");
    public void StopRecording() => Send("stop");
    public void SaveClip() => Send("clip");
    public void StartRecording() => Send("record");
    public void StartClipping() => Send("startClipping");
    public void StopClipping() => Send("stopClipping");

    private void Send(string command)
    {
        var writer = _writer;
        if (writer == null)
            return;
        var line = JsonSerializer.Serialize(new { type = "command", command });
        _ = Task.Run(async () =>
        {
            try
            {
                await writer.WriteLineAsync(line);
            }
            catch (IOException)
            {
            }
            catch (ObjectDisposedException)
            {
            }
        });
    }

    private async Task RunAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            using (var pipe = new NamedPipeClientStream(".", PipeName, PipeDirection.InOut, PipeOptions.Asynchronous))
            {
                try
                {
                    await pipe.ConnectAsync(1000, token);
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested)
                {
                    return;
                }
                catch (Exception)
                {
                    await DelayQuietly(2000, token);
                    continue;
                }

                try
                {
                    using var reader = new StreamReader(pipe, new UTF8Encoding(false));
                    _writer = new StreamWriter(pipe, new UTF8Encoding(false)) { AutoFlush = true, NewLine = "\n" };
                    await _dispatcher.InvokeAsync(() =>
                    {
                        IsConnected = true;
                        Changed?.Invoke();
                    });
                    Send("status");

                    while (!token.IsCancellationRequested)
                    {
                        var line = await reader.ReadLineAsync(token);
                        if (line == null)
                            break;
                        Handle(line);
                    }
                }
                catch (Exception)
                {
                }
                finally
                {
                    _writer = null;
                    await _dispatcher.InvokeAsync(ResetDisconnected);
                }
            }
            await DelayQuietly(2000, token);
        }
    }

    private static async Task DelayQuietly(int milliseconds, CancellationToken token)
    {
        try
        {
            await Task.Delay(milliseconds, token);
        }
        catch (OperationCanceledException)
        {
        }
    }

    private void ResetDisconnected()
    {
        IsConnected = false;
        State = RecordingState.Idle;
        IsClipping = false;
        ClippingSince = null;
        _elapsedAnchor = 0;
        Changed?.Invoke();
    }

    private void Handle(string line)
    {
        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(line);
        }
        catch (JsonException)
        {
            return;
        }

        using (doc)
        {
            var root = doc.RootElement;
            var type = root.TryGetProperty("type", out var t) ? t.GetString() : null;
            if (type == "clipSaved")
            {
                _dispatcher.BeginInvoke(ShowClipSaved);
                return;
            }
            if (type != "state")
                return;

            var state = root.TryGetProperty("state", out var s) ? s.GetString() : "idle";
            var elapsed = root.TryGetProperty("elapsed", out var e) && e.TryGetDouble(out var ev) ? ev : 0;
            var sentAt = root.TryGetProperty("sentAt", out var sa) && sa.TryGetDouble(out var sav) ? sav : 0;
            var clipping = root.TryGetProperty("clipping", out var c) && c.ValueKind == JsonValueKind.True;
            var since = root.TryGetProperty("clippingSince", out var cs) && cs.TryGetDouble(out var csv) ? csv : 0;

            _dispatcher.BeginInvoke(() =>
            {
                State = state switch
                {
                    "recording" => RecordingState.Recording,
                    "paused" => RecordingState.Paused,
                    _ => RecordingState.Idle
                };
                _elapsedAnchor = elapsed;
                _anchorTime = sentAt > 0 ? DateTimeOffset.FromUnixTimeMilliseconds((long)(sentAt * 1000)) : DateTimeOffset.Now;
                IsClipping = clipping;
                ClippingSince = clipping && since > 0 ? DateTimeOffset.FromUnixTimeMilliseconds((long)(since * 1000)) : null;
                Changed?.Invoke();
            });
        }
    }

    private void ShowClipSaved()
    {
        JustSavedClip = true;
        Changed?.Invoke();
        _clipSavedTimer?.Stop();
        _clipSavedTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.2) };
        _clipSavedTimer.Tick += (_, _) =>
        {
            _clipSavedTimer.Stop();
            JustSavedClip = false;
            Changed?.Invoke();
        };
        _clipSavedTimer.Start();
    }
}

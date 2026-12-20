using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;

internal sealed class EngineBridge
{
    private readonly NativeWebView _web = new();
    private readonly Window _window;
    private readonly Dictionary<long, TaskCompletionSource<JsonElement>> _pending = new();
    private readonly Uri _source;
    private long _sequence;
    private string _epoch = "";
    private bool _ready;

    internal EngineBridge(string file)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(file);
        _source = new Uri(Path.GetFullPath(file));

        _window = new Window
        {
            Width = 64, Height = 64, ShowInTaskbar = false, ShowActivated = false,
            SystemDecorations = SystemDecorations.None, Opacity = 0,
            Position = new PixelPoint(-3000, -3000), Content = _web
        };

        _web.WebMessageReceived += (_, args) =>
        {
            if (args.Body is not string body)
                return;

            using var message = JsonDocument.Parse(body);
            var result = message.RootElement;
            if (result.GetProperty("epoch").GetString() == _epoch
                && _pending.TryGetValue(result.GetProperty("id").GetInt64(), out var completion))
                completion.TrySetResult(result.Clone());
        };
    }

    internal async Task StartAsync()
    {
        Invalidate();
        var loaded = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _web.NavigationCompleted += OnLoaded;

        try
        {
            _web.Navigate(new Uri(_source.AbsoluteUri + "?generation=" + _epoch));
            _window.Show();
            await loaded.Task.WaitAsync(TimeSpan.FromSeconds(30));
            _window.Hide();

            var check = await _web.InvokeScript("typeof engineRequest + ':' + typeof invokeCSharpAction");
            Console.WriteLine("Adapter " + check);
            var result = await RequestAsync("hello", null);
            _ready = result.Value.GetString() == "engine-probe/1";
            if (!_ready)
                throw new InvalidDataException("Wrong library version.");
        }
        finally
        {
            _web.NavigationCompleted -= OnLoaded;
        }

        void OnLoaded(object? sender, EventArgs args)
            => loaded.TrySetResult(true);
    }

    internal async Task<(JsonElement Value, double JsMs)> RequestAsync(string method, object? input,
        CancellationToken cancellation = default)
    {
        if (!_ready && method != "hello")
            throw new InvalidOperationException("Bridge not ready.");
        if (_pending.Count >= 32)
            throw new InvalidOperationException("Too many requests.");

        cancellation.ThrowIfCancellationRequested();
        var id = ++_sequence;
        var request = JsonSerializer.Serialize(new { epoch = _epoch, id, method, input });
        var completion = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending.Add(id, completion);

        try
        {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            deadline.CancelAfter(TimeSpan.FromSeconds(30));
            await _web.InvokeScript("void engineRequest(" + request + ")").WaitAsync(deadline.Token);
            var reply = await completion.Task.WaitAsync(deadline.Token);
            if (reply.TryGetProperty("error", out var error))
                throw new InvalidDataException(error.GetString());

            return (reply.GetProperty("value"), reply.GetProperty("ms").GetDouble());
        }
        finally
        {
            _pending.Remove(id);
        }
    }

    private void Invalidate()
    {
        _ready = false;
        _epoch = Guid.NewGuid().ToString("N");
        foreach (var pending in _pending.Values)
            pending.TrySetCanceled();

        _pending.Clear();
    }

    internal void Close()
    {
        Invalidate();
        _window.Content = null;
        _window.Close();
    }
}

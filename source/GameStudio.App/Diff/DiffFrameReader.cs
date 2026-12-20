using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Web.WebView2.Core;

namespace GameStudio.App
{
    // AI-only frame lifetime registry and bounded, request-owned native DOM reads.
    /// <summary>Tracks frame lifetimes and collects candidate responses from the page and its live child frames.</summary>
    internal sealed class DiffFrameReader : IDisposable
    {
        private readonly CoreWebView2 _core;
        private readonly Dictionary<CoreWebView2Frame, FrameState> _frames = new(ReferenceEqualityComparer.Instance);
        private readonly Dictionary<string, WatchState> _watches = new(StringComparer.Ordinal);
        private sealed class WatchState
        {
            public string Epoch { get; } = Guid.NewGuid().ToString("N");
            public ScanState? Scan { get; set; }
        }

        private ScanState? _scan;
        private string? _requestId;
        private string _epoch = "";
        private int _pageVersion;
        private int _lifecycleVersion;
        private bool _closed;

        public event Action<Exception>? DiagnosticErrorEvt;

        public int Version
            => _lifecycleVersion;

        public DiffFrameReader(CoreWebView2 core)
        {
            ArgumentNullException.ThrowIfNull(core);
            _core = core;
            _core.FrameCreated += OnFrameCreated;
            _core.NavigationStarting += OnPageNavigationStarting;
        }

        public void Stop(string id)
        {
            _watches.Remove(id);
            if (_requestId != id)
                return;

            _requestId = null;
            _scan = null;
        }

        public async Task<string> ReadAsync(object options, CancellationToken cancellation)
        {
            ArgumentNullException.ThrowIfNull(options);
            var config = JsonSerializer.SerializeToNode(options)!.AsObject();
            var id = config["id"]!.GetValue<string>();
            var mode = config["mode"]!.GetValue<string>();
            if (mode == "begin" || _watches.ContainsKey(id) == false)
                _watches[id] = new WatchState();

            var watch = _watches[id];
            _requestId = id;
            _epoch = watch.Epoch;
            _scan = watch.Scan;

            try
            {
                return await ReadCoreAsync(options, cancellation);
            }
            finally
            {
                if (_watches.TryGetValue(id, out var current) && ReferenceEquals(current, watch))
                    watch.Scan = _scan;
            }
        }

        private async Task<string> ReadCoreAsync(object options, CancellationToken cancellation)
        {
            ArgumentNullException.ThrowIfNull(options);
            cancellation.ThrowIfCancellationRequested();
            ObjectDisposedException.ThrowIf(_closed, this);
            var config = JsonSerializer.SerializeToNode(options)!.AsObject();
            var id = config["id"]!.GetValue<string>();
            var mode = config["mode"]!.GetValue<string>();

            if (mode == "begin")
            {
                _requestId = id;
                _scan = null;
            }
            else if (_requestId != id)
            {
                if (mode != "retry")
                    throw new OperationCanceledException(cancellation);

                _requestId = id;
            }

            if (mode == "retry")
                _scan = null;

            if (_scan == null)
                _scan = new ScanState(_pageVersion, _epoch);

            var scan = _scan;
            config["nativeFrames"] = true;
            config["nativeEpoch"] = _epoch;

            // Begin captures existing documents before the outgoing prompt is posted.
            // Poll performs one short JS allowance; the caller resumes asynchronously until this pass is complete.
            do
            {
                var subject = scan.Subjects[scan.Index];
                if (Live(subject, scan) == false)
                {
                    scan.Stale++;
                    scan.Index++;
                    continue;
                }

                config["nativeFrame"] = subject.Frame != null;

                config["mode"] = mode == "begin" && scan.StartedSubjects.Add(subject) == false
                    ? "poll"
                    : mode;

                config["nativeTransfer"] = true;
                config["candidateLimit"] = Math.Max(0, 4194304 - scan.Transferred);
                config["candidateCountLimit"] = Math.Max(0, 16 - scan.Copies);

                var expression = "(()=>{try{return (" + DiffResponseReader.Script + ")(" + config.ToJsonString()
                    + ");}catch(error){return {status:'script-error',scriptError:{name:String(error?.name||'Error'),message:String(error?.message||error),stack:String(error?.stack||'')}};}})()";

                string? raw;

                try
                {
                    raw = subject.Frame == null
                        ? await _core.ExecuteScriptAsync(expression)
                        : await subject.Frame.Frame.ExecuteScriptAsync(expression);
                }
                catch (COMException error) when (subject.Frame != null)
                {
                    DiagnosticErrorEvt?.Invoke(error);
                    raw = null;
                    scan.Unavailable++;
                }

                cancellation.ThrowIfCancellationRequested();
                if (_closed || _requestId != id || _epoch != scan.Epoch)
                    throw new OperationCanceledException(cancellation);

                if (_scan != scan || Live(subject, scan) == false)
                {
                    scan.Stale++;
                    if (_scan != scan)
                        return Waiting("scanning");

                    scan.Index++;
                    continue;
                }

                JsonObject? reply = null;
                if (raw != null && raw.Length <= 32 * 1024 * 1024)
                    reply = await Task.Run(() => JsonNode.Parse(raw) as JsonObject, cancellation);
                else if (raw != null)
                    scan.Oversize = true;

                cancellation.ThrowIfCancellationRequested();
                if (_closed || _requestId != id || _epoch != scan.Epoch)
                    throw new OperationCanceledException(cancellation);

                if (_scan != scan)
                    return Waiting("scanning");

                if (Live(subject, scan) == false)
                {
                    scan.Stale++;
                    scan.Index++;
                    continue;
                }

                if (reply == null && raw != null && scan.Oversize == false)
                    throw new InvalidDataException(
                        "The response scanner returned no object result; the browser may have rejected script execution.");

                if (reply != null)
                {
                    if (Text(reply, "status") == "script-error")
                    {
                        var scriptError = reply["scriptError"] as JsonObject;

                        var failure = new InvalidOperationException(
                            "Response scanner JavaScript failed: " + scriptError?["name"] + ": " + scriptError?["message"]);

                        failure.Data["javascriptException"] = scriptError?.ToJsonString();
                        failure.Data["nativeFrame"] = subject.Frame != null;

                        throw failure;
                    }
                    if (subject.Frame == null && Text(reply, "status") == "lost")
                    {
                        _scan = null;
                        return Waiting("lost");
                    }

                    if (Text(reply, "status") == "scanning")
                    {
                        if (mode != "begin")
                            return Waiting("scanning");

                        // Resume this document's initial walker after yielding to native input.
                        await Task.Delay(1, cancellation);

                        continue;
                    }

                    Collect(scan, subject, reply);
                    await AddChildrenAsync(scan, subject, reply, cancellation);
                    cancellation.ThrowIfCancellationRequested();
                    if (_closed || _requestId != id || _epoch != scan.Epoch)
                        throw new OperationCanceledException(cancellation);
                }

                scan.Index++;
                if (mode != "begin" || scan.Index >= scan.Subjects.Count)
                    break;

                await Task.Delay(1, cancellation);
            }
            while (scan.Index < scan.Subjects.Count);

            if (scan.Index < scan.Subjects.Count)
                return Waiting("scanning");

            _scan = null;
            var lifecycleVersion = _lifecycleVersion;
            var result = await FinishAsync(scan, mode == "begin", cancellation);
            cancellation.ThrowIfCancellationRequested();
            if (_closed || _requestId != id || _epoch != scan.Epoch)
                throw new OperationCanceledException(cancellation);

            if (lifecycleVersion != _lifecycleVersion || scan.PageVersion != _pageVersion)
                return Waiting("scanning");

            return result;
        }

        private async Task AddChildrenAsync(ScanState scan, ScanTargetDto parent, JsonObject reply, CancellationToken cancellation)
        {
            if (reply["frameHints"] is not JsonArray hints)
                return;

            foreach (var child in _frames.Values.Where(item => item.Parent == parent.Frame).ToArray())
            {
                if (scan.Subjects.Any(item => item.Frame == child))
                    continue;

                // FrameCreated may arrive after the initial NavigationStarting event.
                // Probe only missing initial identity during a pending bounded pass.
                if (child.Probed == false && scan.Probes < 4 && child.Frame.IsDestroyed() == 0)
                {
                    scan.Probes++;
                    var version = child.Version;
                    string? location = null;

                    try
                    {
                        location = await child.Frame.ExecuteScriptAsync("location.href.length<=2048?location.href:null");
                    }
                    catch (COMException error)
                    {
                        DiagnosticErrorEvt?.Invoke(error);
                        scan.Unavailable++;
                    }

                    cancellation.ThrowIfCancellationRequested();
                    if (_scan != scan || Live(parent, scan) == false)
                        return;

                    if (child.Version == version && child.Destroyed == false && location != null)
                    {
                        var address = JsonSerializer.Deserialize<string?>(location);
                        if (address != null)
                            child.Sources.Add(address);

                        child.Probed = true;
                    }
                }

                var matching = hints.OfType<JsonObject>().Where(hint => child.Sources.Contains(Text(hint, "src"))).ToArray();
                if (matching.Length == 0)
                {
                    scan.Unmatched++;
                    continue;
                }

                if (matching.Any(hint => hint["excluded"]?.GetValue<bool>() == true))
                {
                    scan.Excluded++;
                    continue;
                }

                if (scan.Subjects.Count >= 17 || child.Depth > 4)
                {
                    scan.Omitted++;
                    continue;
                }

                if (child.Ready && child.Destroyed == false)
                    scan.Subjects.Add(new ScanTargetDto(child, child.Version));
                else
                    scan.NotReady++;
            }
        }

        private void Collect(ScanState scan, ScanTargetDto subject, JsonObject reply)
        {
            if (reply["scan"] is JsonObject counts)
            {
                foreach (var field in counts)
                {
                    if (field.Value is JsonValue scalar && scalar.TryGetValue<long>(out var number))
                        scan.Counts[field.Key] = Math.Clamp(scan.Counts.GetValueOrDefault(field.Key) + number, 0, 1000000000);
                }

                scan.Partial |= counts["incomplete"]?.GetValue<bool>() == true;
            }

            scan.BaselinePartial |= reply["baselinePartial"]?.GetValue<bool>() == true;
            var status = Text(reply, "status");
            scan.Partial |= status == "partial";
            scan.Oversize |= status == "oversize";
            scan.Invalid |= status == "invalid";
            if (reply["diagnostics"] is JsonObject diagnostics)
                scan.Diagnostics = diagnostics.DeepClone();

            if (reply["patches"] is JsonArray candidates)
            {
                var newIndices = (reply["newCandidates"] as JsonArray)?.OfType<JsonValue>()
                    .Where(value => value.TryGetValue<int>(out _)).Select(value => value.GetValue<int>()).ToHashSet()
                    ?? new HashSet<int>();

                var candidateIndex = 0;
                foreach (var item in candidates.Take(17))
                {
                    var json = item?.GetValue<string>();

                    scan.Transferred += json?.Length
                        ?? 0;

                    scan.Copies++;
                    if (scan.Transferred > 4194304 || scan.Copies > 16)
                        scan.Oversize = true;
                    else
                        AddCandidate(scan, subject, json, newIndices.Contains(candidateIndex));
                    candidateIndex++;
                }
            }
            else
                AddCandidate(scan, subject, Text(reply, "patch"));

            if (reply["links"] is JsonArray links)
            {
                foreach (var item in links.OfType<JsonObject>().Take(17))
                {
                    var href = Text(item, "href");
                    // Child blob URLs require a frame-owned fetch capability we do not grant.
                    if (subject.Frame != null && Uri.TryCreate(href, UriKind.Absolute, out var address)
                        && address.Scheme is not ("https" or "http" or "data"))
                    {
                        scan.UnsupportedLinks++;
                        continue;
                    }

                    var duplicate = scan.Links.FindIndex(link => Text(link.Value, "href") == href);
                    if (duplicate >= 0)
                    {
                        if (Live(scan.Links[duplicate].Owner, scan) == false)
                            scan.Links[duplicate] = new ScannedLinkDto(subject, (JsonObject)item.DeepClone());

                        continue;
                    }

                    if (scan.Links.Count >= 16)
                    {
                        var replace = scan.Links.FindLastIndex(link => link.Value["exact"]?.GetValue<bool>() != true);
                        if (item["exact"]?.GetValue<bool>() != true || replace < 0)
                        {
                            if (item["exact"]?.GetValue<bool>() == true)
                                scan.Oversize = true;

                            scan.Omitted++;
                            continue;
                        }

                        scan.Links.RemoveAt(replace);
                    }

                    scan.Links.Add(new ScannedLinkDto(subject, (JsonObject)item.DeepClone()));
                }
            }
        }

        private void AddCandidate(ScanState scan, ScanTargetDto subject, string? json, bool newResponse = false)
        {
            if (string.IsNullOrEmpty(json))
                return;

            if (scan.Candidates.TryGetValue(json, out var owners))
            {
                owners.Add(subject);
                if (newResponse)
                    MarkNewCandidate(scan, subject, json);

                return;
            }

            if (json.Length > 2097152 || scan.Candidates.Count >= 16 || scan.Characters + json.Length > 4194304)
            {
                scan.Oversize = true;
                return;
            }

            scan.Characters += json.Length;
            scan.Candidates.Add(json, new List<ScanTargetDto> { subject });
            if (newResponse)
                MarkNewCandidate(scan, subject, json);
        }

        private static void MarkNewCandidate(ScanState scan, ScanTargetDto subject, string patch)
        {
            if (scan.NewCandidates.TryGetValue(patch, out var owners) == false)
            {
                owners = new List<ScanTargetDto>();
                scan.NewCandidates.Add(patch, owners);
            }
            owners.Add(subject);
        }

        private async Task<string> FinishAsync(ScanState scan, bool baseline, CancellationToken cancellation)
        {
            var candidates = scan.Candidates.Where(pair => pair.Value.Any(owner => Live(owner, scan))).Select(pair => pair.Key).ToArray();
            var links = scan.Links.Where(link => Live(link.Owner, scan)).Select(link => link.Value.DeepClone()).ToArray();
            var counts = new JsonObject();
            foreach (var field in scan.Counts)
                counts[field.Key] = field.Value;

            counts["incomplete"] = scan.Partial;
            counts["nativeFrameDocuments"] = scan.Subjects.Count - 1;
            counts["nativeFrameUnavailable"] = scan.Unavailable;
            counts["nativeFrameStale"] = scan.Stale;
            counts["nativeFrameOmitted"] = scan.Omitted;
            counts["nativeFrameUnmatched"] = scan.Unmatched;
            counts["nativeFrameExcluded"] = scan.Excluded;
            counts["nativeFrameNotReady"] = scan.NotReady;
            counts["nativeFrameUnsupportedLinks"] = scan.UnsupportedLinks;
            counts["candidates"] = candidates.Length;
            counts["candidateCharacters"] = candidates.Sum(item => item.Length);
            var status = "waiting";
            if (baseline == false)
            {
                if (scan.Oversize)
                    status = "oversize";
                else if (candidates.Length > 0)
                    status = "candidate";
                else if (scan.Invalid)
                    status = "invalid";
                else if (scan.Partial)
                    status = "partial";
            }

            return await Task.Run(() => new JsonObject
            {
                ["status"] = status, ["scan"] = counts, ["patches"] = new JsonArray(candidates.Select(item => (JsonNode?)JsonValue.Create(item)).ToArray()),
                ["newCandidates"] = new JsonArray(candidates.Select((patch, index) =>
                    scan.NewCandidates.TryGetValue(patch, out var owners) && owners.Any(owner => Live(owner, scan))
                        ? (JsonNode?)JsonValue.Create(index)
                        : null).Where(value => value != null).ToArray()),
                ["links"] = new JsonArray(links), ["diagnostics"] = scan.Diagnostics, ["baselinePartial"] = scan.BaselinePartial,
                ["snapshotPhase"] = baseline
                    ? "initial"
                    : "monitoring",
                ["baselineComplete"] = baseline && scan.BaselinePartial == false,
                ["snapshotCoverageComplete"] = baseline && scan.Stale == 0 && scan.Unavailable == 0 && scan.Omitted == 0 && scan.NotReady == 0
            }.ToJsonString(), cancellation);
        }

        private bool Live(ScanTargetDto subject, ScanState scan)
        {
            if (_closed || scan.PageVersion != _pageVersion)
                return false;

            for (var current = subject.Frame; current != null; current = current.Parent)
                if (current.Destroyed || (current == subject.Frame && current.Version != subject.Version)
                    || (current.Parent != null && current.Parent.Version != current.ParentVersion))
                    return false;

            return true;
        }

        private static string Text(JsonObject value, string key)
            => value[key] is JsonValue text && text.TryGetValue<string>(out var result)
                ? result
                : "";

        private static string Waiting(string status)
            => JsonSerializer.Serialize(new { status });

        private void OnPageNavigationStarting(object? sender, CoreWebView2NavigationStartingEventArgs args)
        {
            _pageVersion++;
            foreach (var watch in _watches.Values)
                watch.Scan = null;
            _lifecycleVersion++;
            _scan = null;
        }

        private void OnFrameCreated(object? sender, CoreWebView2FrameCreatedEventArgs args)
        {
            _lifecycleVersion++;
            // Retain one managed wrapper for identity, subscriptions and lifetime.
            var createdFrame = args.Frame;

            var parent = sender is CoreWebView2Frame frame && _frames.TryGetValue(frame, out var state)
                ? state
                : null;

            if (_closed || _frames.Count >= 64 || _frames.ContainsKey(createdFrame))
                return;

            var child = new FrameState(createdFrame, parent);
            _frames.Add(createdFrame, child);
            // Bind lifecycle callbacks to the retained wrapper, independently of sender identity.
            child.Created = (_, eventArgs) => OnFrameCreated(child.Frame, eventArgs);
            child.Navigating = (_, eventArgs) => OnFrameNavigationStarting(child.Frame, eventArgs);
            child.Loaded = (_, eventArgs) => OnFrameLoaded(child.Frame, eventArgs);
            child.Removed = (_, eventArgs) => OnFrameDestroyed(child.Frame, eventArgs);
            createdFrame.FrameCreated += child.Created;
            createdFrame.NavigationStarting += child.Navigating;
            createdFrame.DOMContentLoaded += child.Loaded;
            createdFrame.Destroyed += child.Removed;
        }

        private void OnFrameNavigationStarting(object? sender, CoreWebView2NavigationStartingEventArgs args)
        {
            if (sender is CoreWebView2Frame frame && _frames.TryGetValue(frame, out var state))
            {
                _lifecycleVersion++;
                state.Version++;
                state.Probed = false;
                state.Ready = false;
                if (args.Uri.Length <= 2048)
                {
                    if (state.Sources.Count >= 8)
                        state.Sources.Clear();

                    state.Sources.Add(args.Uri);
                }
            }
        }

        private void OnFrameLoaded(object? sender, CoreWebView2DOMContentLoadedEventArgs args)
        {
            if (sender is CoreWebView2Frame frame && _frames.TryGetValue(frame, out var state))
                state.Ready = true;
        }

        private void OnFrameDestroyed(object? sender, object args)
        {
            if (sender is CoreWebView2Frame frame && _frames.Remove(frame, out var state))
            {
                _lifecycleVersion++;
                state.Destroyed = true;
                // WebView2 forbids most native calls after Destroyed; drop ownership only.
            }
        }

        private void Unsubscribe(FrameState state)
        {
            var frame = state.Frame;
            if (frame.IsDestroyed() != 0)
                return;

            frame.FrameCreated -= state.Created;
            frame.NavigationStarting -= state.Navigating;
            frame.DOMContentLoaded -= state.Loaded;
            frame.Destroyed -= state.Removed;
        }

        public void Dispose()
        {
            if (_closed)
                return;

            _closed = true;
            _scan = null;
            _requestId = null;
            _watches.Clear();
            _core.FrameCreated -= OnFrameCreated;
            _core.NavigationStarting -= OnPageNavigationStarting;
            foreach (var state in _frames.Values.ToArray())
                Unsubscribe(state);

            _frames.Clear();
        }

        private sealed class FrameState
        {
            public CoreWebView2Frame Frame { get; }
            public FrameState? Parent { get; }
            public int ParentVersion { get; }
            public int Depth { get; }
            public HashSet<string> Sources { get; } = new(StringComparer.Ordinal);
            public int Version { get; set; }
            public bool Ready { get; set; } = true;
            public bool Probed { get; set; }
            public bool Destroyed { get; set; }
            public EventHandler<CoreWebView2FrameCreatedEventArgs>? Created { get; set; }
            public EventHandler<CoreWebView2NavigationStartingEventArgs>? Navigating { get; set; }
            public EventHandler<CoreWebView2DOMContentLoadedEventArgs>? Loaded { get; set; }
            public EventHandler<object>? Removed { get; set; }

            public FrameState(CoreWebView2Frame frame, FrameState? parent)
            {
                ArgumentNullException.ThrowIfNull(frame);
                Sources.Add("about:blank");
                Sources.Add("about:srcdoc");
                Frame = frame;
                Parent = parent;

                ParentVersion = parent?.Version
                    ?? 0;

                Depth = (parent?.Depth
                    ?? 0) + 1;
            }
        }

        private sealed record ScanTargetDto(FrameState? Frame, int Version);

        private sealed record ScannedLinkDto(ScanTargetDto Owner, JsonObject Value);

        private sealed class ScanState
        {
            public int PageVersion { get; }
            public string Epoch { get; }
            public List<ScanTargetDto> Subjects { get; } = new() { new ScanTargetDto(null, 0) };
            public HashSet<ScanTargetDto> StartedSubjects { get; } = new();
            public Dictionary<string, List<ScanTargetDto>> Candidates { get; } = new(StringComparer.Ordinal);
            public Dictionary<string, List<ScanTargetDto>> NewCandidates { get; } = new(StringComparer.Ordinal);
            public Dictionary<string, long> Counts { get; } = new(StringComparer.Ordinal);
            public List<ScannedLinkDto> Links { get; } = new();
            public JsonNode? Diagnostics { get; set; }
            public int Index { get; set; }
            public int Characters { get; set; }
            public int Transferred { get; set; }
            public int Copies { get; set; }
            public int Unavailable { get; set; }
            public int Probes { get; set; }
            public int Stale { get; set; }
            public int Omitted { get; set; }
            public int Unmatched { get; set; }
            public int Excluded { get; set; }
            public int NotReady { get; set; }
            public int UnsupportedLinks { get; set; }
            public bool BaselinePartial { get; set; }
            public bool Oversize { get; set; }
            public bool Invalid { get; set; }
            public bool Partial { get; set; }

            public ScanState(int pageVersion, string epoch)
            {
                ArgumentNullException.ThrowIfNull(epoch);
                PageVersion = pageVersion;
                Epoch = epoch;
            }
        }
    }
}

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using GameStudio.Core.Response;
using GameStudio.Engine;

namespace GameStudio.App
{
    /// <summary>Coordinates provider reads on the UI thread. Each binding survives navigation, but its in-flight work does not.</summary>
    internal sealed class ProviderResponseReader
    {
        private readonly IProviderResponsePage _page;
        private readonly Dictionary<string, ProviderResponseWatch> _watches = new(StringComparer.Ordinal);
        private readonly SemaphoreSlim _watchGate = new(1, 1);

        public ProviderResponseReader(IProviderResponsePage page)
        {
            _page = page
                ?? throw new ArgumentNullException(nameof(page));
        }

        public DiffReadStatusDto? LastDiffRead { get; private set; }
        public ProjectPacketDto? ActivePacket { get; private set; }

        public ProjectPacketDto? GetPacket(string id)
            => _watches.GetValueOrDefault(id)?.Packet;

        public bool Owns(ProjectPacketDto packet)
            => ReferenceEquals(_watches.GetValueOrDefault(packet.DiffId)?.Packet, packet);

        public DiffReadContextDto? GetReadContext(string diffId)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(diffId);

            return _watches.GetValueOrDefault(diffId)?.Context;
        }

        /// <summary>Retain listener identities so the next poll can discover the new document.</summary>
        public void PageChanged()
        {
            LastDiffRead = null;
            foreach (var watch in _watches.Values.ToArray())
                watch.PageChanged();
        }

        public void Close()
        {
            var watches = _watches.Values.ToArray();
            _watches.Clear();
            ActivePacket = null;
            LastDiffRead = null;

            foreach (var watch in watches)
                watch.Dispose();
        }

        public Task StopDiffWatchAsync(string diffId)
        {
            if (_watches.Remove(diffId, out var watch))
            {
                if (ReferenceEquals(ActivePacket, watch.Packet))
                    ActivePacket = null;

                _page.StopReading(diffId);
                watch.Dispose();
            }

            return Task.CompletedTask;
        }

        /// <summary>Runs an explicit idle-page check without consuming or stopping an existing listener.</summary>
        public async Task<IReadOnlyList<string>> DiscoverPatchesAsync(ProjectPacketDto packet, Func<bool> current, CancellationToken token)
        {
            ArgumentNullException.ThrowIfNull(packet);
            ArgumentNullException.ThrowIfNull(current);

            var id = packet.DiffId;
            if (_watches.ContainsKey(id) || _page.Source == null || !current())
                return Array.Empty<string>();
            var version = _page.Version;
            var source = _page.Source;

            bool Live()
                => current() && version == _page.Version && source == _page.Source
                    && Owns(packet);

            try
            {
                // A fresh retry includes existing replies. A new post would baseline them out.
                await RetryDiffWatchAsync(packet);
                if (!Live())
                    return Array.Empty<string>();
                var clipboard = new WindowsClipboardTextSource();
                var baseline = clipboard.Sequence;
                var result = await ReadCodeFromPageAsync(packet, token, Live);
                if (!Live())
                    return Array.Empty<string>();
                var candidates = await ReadCandidatesAsync(id, token, true);
                var bodies = new List<string>();
                foreach (var candidate in candidates)
                {
                    // DOM discovery supplies bodies. Downloads retain the complete marked document.
                    var marked = await Task.Run(() => PatchResponse.Marked(PatchResponse.Normalize(candidate), id), token);
                    if (marked.Count == 0)
                        bodies.Add(candidate);
                    else
                        bodies.AddRange(marked);
                }
                if (result.StartsWith("Copy requested", StringComparison.Ordinal))
                {
                    for (var attempt = 0; attempt < 20 && Live(); attempt++)
                    {
                        if (clipboard.Sequence != baseline)
                        {
                            var copied = await Task.Run(clipboard.Read, token);
                            if (copied.Sequence != baseline && copied.Text != null)
                            {
                                bodies.AddRange(PatchResponse.Marked(copied.Text, id));
                                break;
                            }
                        }
                        await Task.Delay(50, token);
                    }
                }

                return Live()
                    ? bodies.Distinct(StringComparer.Ordinal).ToArray()
                    : Array.Empty<string>();
            }
            finally
            {
                if (Owns(packet))
                    await StopDiffWatchAsync(id);
            }
        }

        public Task BeginDiffWatchAsync(ProjectPacketDto packet)
            => ArmDiffWatchAsync(packet, false);

        public Task RetryDiffWatchAsync(ProjectPacketDto packet)
            => ArmDiffWatchAsync(packet, true);

        private async Task ArmDiffWatchAsync(ProjectPacketDto packet, bool restarting)
        {
            ArgumentNullException.ThrowIfNull(packet);
            var version = _page.Version;
            ProviderResponseWatch? watch = null;
            await _watchGate.WaitAsync();

            try
            {
                if (version != _page.Version || _page.Source == null)
                    throw new OperationCanceledException("The agent page is no longer available.");

                watch = new ProviderResponseWatch(packet);
                if (_watches.Remove(packet.DiffId, out var previous))
                    previous.Dispose();

                _watches.Add(packet.DiffId, watch);
                ActivePacket = packet;
                var token = watch.Token;
                LastDiffRead = null;
                var snapshotStartedUtc = DateTimeOffset.UtcNow;

                var result = await _page.ReadResponseAsync(new
                {
                    mode = restarting
                        ? "retry"
                        : "begin",
                    id = packet.DiffId,
                    prompt = packet.LaunchMessage, recover = true
                }, token);

                token.ThrowIfCancellationRequested();

                if (result.GetProperty("status").GetString() is not ("waiting" or "candidate"))
                    throw new InvalidOperationException(
                        "The agent page changed before its initial snapshot finished. Nothing was posted; try again after navigation completes.");

                var source = _page.Source;

                var origin = Uri.TryCreate(source, UriKind.Absolute, out var address)
                    ? address.GetLeftPart(UriPartial.Authority)
                    : null;

                LastDiffRead = DiffReadStatusDto.FromReply(result, origin, snapshotStartedUtc: snapshotStartedUtc,
                    snapshotFinishedUtc: DateTimeOffset.UtcNow);
            }
            catch
            {
                if (watch != null && ReferenceEquals(watch, _watches.GetValueOrDefault(packet.DiffId)))
                    await StopDiffWatchAsync(packet.DiffId);

                throw;
            }
            finally
            {
                _watchGate.Release();
            }
        }

        public Task<IReadOnlyList<string>> ReadDiffCandidatesAsync(string diffId, CancellationToken cancellation)
            => ReadCandidatesAsync(diffId, cancellation, false);

        private async Task<IReadOnlyList<string>> ReadCandidatesAsync(string diffId, CancellationToken cancellation, bool oneShot)
        {
            if (!_watches.TryGetValue(diffId, out var watch))
                throw new OperationCanceledException(cancellation);

            // Capture the binding before queuing. A restart may reuse both the ID and packet.
            using var read = CancellationTokenSource.CreateLinkedTokenSource(cancellation, watch.Token);

            try
            {
                await _watchGate.WaitAsync(read.Token);

                try
                {
                    read.Token.ThrowIfCancellationRequested();
                    ActivePacket = watch.Packet;

                    // A nonblocking download can outlive this poll. Keep its original caller cancellation
                    // until the download session collects it or drops it on navigation or stop.
                    var downloadToken = oneShot
                        ? read.Token
                        : cancellation;

                    return await ReadDiffCandidatesCoreAsync(watch, read.Token, downloadToken, oneShot);
                }
                finally
                {
                    _watchGate.Release();
                }
            }
            catch (OperationCanceledException) when (!oneShot && !cancellation.IsCancellationRequested
                && read.IsCancellationRequested && ReferenceEquals(_watches.GetValueOrDefault(diffId), watch))
            {
                // Navigation cancelled this document's scan. The same listener will poll the new page.
                return Array.Empty<string>();
            }
        }

        private async Task<IReadOnlyList<string>> ReadDiffCandidatesCoreAsync(
            ProviderResponseWatch watch, CancellationToken cancellation, CancellationToken downloadToken, bool oneShot)
        {
            var diffId = watch.Packet.DiffId;
            JsonElement result = default;
            string? state = null;

            // Each script remains bounded to 8 ms / 2,500 nodes. Resume its retained
            // walker promptly instead of parking unfinished discovery for two seconds.
            var scanClock = Stopwatch.StartNew();
            var scanChunks = 0;

            while (true)
            {
                scanChunks++;
                result = await _page.ReadResponseAsync(new { mode = "poll", id = diffId, prompt = watch.Packet.LaunchMessage, recover = true }, cancellation);
                cancellation.ThrowIfCancellationRequested();
                state = result.GetProperty("status").GetString();

                if (state != "scanning")
                    break;

                await Task.Delay(1, cancellation);
            }

            var source = _page.Source;

            var origin = Uri.TryCreate(source, UriKind.Absolute, out var address) && address.UserInfo.Length == 0
                ? address.GetLeftPart(UriPartial.Authority)
                : null;

            if (state == "lost")
                throw new InvalidOperationException(
                    "Another request owns this page's response watch. No diff was applied.");

            var candidates = new List<string>();
            if (state == "candidate")
            {
                if (result.TryGetProperty("patches", out var copies))
                    candidates.AddRange(copies.EnumerateArray().Select(item => item.GetString()
                        ?? ""));
                else
                    candidates.Add(result.GetProperty("patch").GetString()
                        ?? "");
            }

            var newCandidates = result.TryGetProperty("newCandidates", out var observations)
                ? observations.EnumerateArray().Where(item => item.TryGetInt32(out var index) && index >= 0 && index < candidates.Count)
                    .Select(item => candidates[item.GetInt32()]).Distinct(StringComparer.Ordinal).ToArray()
                : Array.Empty<string>();

            var origins = candidates.Distinct(StringComparer.Ordinal).ToDictionary(value => value, _ => "page-dom", StringComparer.Ordinal);

            DiffLinkReadDto? downloads = null;
            if (diffId.StartsWith("resource-", StringComparison.Ordinal) == false
                && state is not ("scanning" or "oversize") && Uri.TryCreate(source, UriKind.Absolute, out var page))
            {
                var links = new List<DiffDownloadLinkDto>();
                if (result.TryGetProperty("links", out var elements))
                    foreach (var item in elements.EnumerateArray().Take(17))
                        links.Add(new DiffDownloadLinkDto(
                            item.GetProperty("href").GetString()
                                ?? "",
                            item.GetProperty("name").GetString()
                                ?? "",
                            item.GetProperty("text").GetString()
                                ?? "",
                            item.TryGetProperty("download", out var download) && download.ValueKind == JsonValueKind.True));
                var pageVersion = _page.Version;
                var bound = _page.BindDownloads(watch.Packet, pageVersion, page.OriginalString);
                downloads = await watch.Downloads.ReadAvailableAsync(page, pageVersion, links, bound, downloadToken, oneShot);
                cancellation.ThrowIfCancellationRequested();
                if (_page.Source != source)
                    throw new InvalidOperationException(
                        "The response page changed while reading a download.");
                foreach (var candidate in downloads.Candidates)
                    origins[candidate] = origins.ContainsKey(candidate)
                        ? "page-dom+download"
                        : "download";
                candidates.AddRange(downloads.Candidates);
            }
            LastDiffRead = DiffReadStatusDto.FromReply(result, origin, downloads, downloadDocumentVersion: _page.Version, discoveryChunks: scanChunks, discoveryMilliseconds: scanClock.ElapsedMilliseconds);
            watch.Context = new DiffReadContextDto(origins, LastDiffRead, newCandidates);

            return Array.AsReadOnly(candidates.Distinct(StringComparer.Ordinal).ToArray());
        }

        /// <summary>Only an explicit user action may expand a viewer or ask it to copy code.</summary>
        public async Task<string> ReadCodeFromPageAsync(ProjectPacketDto packet, CancellationToken cancellation, Func<bool> isCurrent)
        {
            ArgumentNullException.ThrowIfNull(packet);
            ArgumentNullException.ThrowIfNull(isCurrent);
            // The activity key identifies a card. The browser and the response markers use the listener binding.
            var diffId = packet.DiffId;
            var version = _page.Version;
            var frameVersion = _page.FrameVersion;

            if (await _watchGate.WaitAsync(TimeSpan.FromSeconds(5), cancellation) == false)
                return "Timed out waiting for the previous page read to finish. Try Check pages again.";

            try
            {
                cancellation.ThrowIfCancellationRequested();
                if (!isCurrent() || version != _page.Version || frameVersion != _page.FrameVersion
                    || !_watches.TryGetValue(diffId, out var watch) || !ReferenceEquals(watch.Packet, packet)
                    || !_page.CanInteract || _page.Source is not string address)
                    return "This request's agent page is no longer available.";

                string? epoch = null;
                using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellation, watch.Token);
                deadline.CancelAfter(TimeSpan.FromSeconds(5));
                var token = deadline.Token;

                var initial = await ExecuteAsync("inspect");
                if (initial.GetProperty("status").GetString() != "watch-ready")
                    return "The page's request listener is not ready. Try again after navigation finishes.";

                epoch = initial.TryGetProperty("epoch", out var identity)
                    ? identity.GetString()
                    : null;

                var expansion = await ExecuteAsync("expand");
                var expanded = expansion.GetProperty("status").GetString() == "expanded";
                if (expanded)
                    await Task.Delay(250, token);

                var copied = await ExecuteAsync("copy");
                var status = copied.GetProperty("status").GetString();

                return status switch
                {
                    "copy-requested" => "Copy requested from this code viewer. Studio will check any copied patch; nothing is applied automatically.",
                    "no-incomplete-viewer" when expanded => "The viewer was expanded. Studio will check its text on the next scan.",
                    "no-incomplete-viewer" => "No new incomplete code viewer with an identifiable Copy control was found. Try the page's own Copy button.",
                    "ambiguous-viewers" or "ambiguous-controls" => "More than one code viewer or control matches this request. Use the Copy button on the response you want.",
                    "page-changed" or "watch-unavailable" => "The page or request changed. Read code again from the current activity.",
                    _ => "This code viewer cannot be operated reliably. Use its own Copy button."
                };

                bool Current()
                    => isCurrent() && _page.Version == version && _page.FrameVersion == frameVersion
                        && _page.Source == address && _page.CanInteract && Owns(packet);

                Task<JsonElement> ExecuteAsync(string mode)
                    => _page.PerformActionAsync(mode, diffId, address, epoch, Current, token);
            }
            catch (OperationCanceledException) when (!cancellation.IsCancellationRequested && (version != _page.Version || !Owns(packet)))
            {
                return "This request's agent page is no longer available.";
            }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested == false)
            {
                return "The page did not respond in time. Use its Copy button, or try reading code again.";
            }
            finally
            {
                _watchGate.Release();
            }
        }
    }
}

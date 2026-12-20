using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using GameStudio.Core.Response;
using GameStudio.Engine;

namespace GameStudio.App
{
    /// <summary>Tracks an outgoing resource request and its response until the session is released.</summary>
    internal sealed class ResourceRequestSession : IAsyncDisposable
    {
        private readonly ResourceLibraryStore _library;
        private readonly AppLog _errorLog;
        private readonly CancellationTokenSource _lifetime = new();
        private readonly HashSet<string> _attempted = new(StringComparer.Ordinal);

        private readonly Channel<IReadOnlyList<string>> _clipboard = Channel.CreateBounded<IReadOnlyList<string>>(
            new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropOldest });

        private string? _lastDelivery;
        private bool _started;
        private Task _saving = Task.CompletedTask;
        private Task? _disposal;
        private bool _disposed;
        private bool _stagingDiscarded;
        public ProjectSessionView Owner { get; }
        public BrowserView Agent { get; }
        public string Provider { get; }
        public string TaskText { get; }
        public ProjectPacketDto Packet { get; }
        public string Id
            => Packet.DiffId;
        public bool IsListening { get; private set; }
        public bool IsSaving { get; private set; }
        public ResourceBundleDto? Bundle { get; private set; }
        public Task Completion { get; private set; } = Task.CompletedTask;
        public event Action? ChangedEvt;

        public ResourceRequestSession(ProjectSessionView owner, BrowserView agent, ResourceLibraryStore library,
            string provider, string task, string instructions, string id, AppLog errorLog)
        {
            _errorLog = errorLog
                ?? throw new ArgumentNullException(nameof(errorLog));

            Owner = owner
                ?? throw new ArgumentNullException(nameof(owner));

            Agent = agent
                ?? throw new ArgumentNullException(nameof(agent));

            _library = library
                ?? throw new ArgumentNullException(nameof(library));

            Provider = provider
                ?? throw new ArgumentNullException(nameof(provider));

            TaskText = task
                ?? throw new ArgumentNullException(nameof(task));

            Packet = new ProjectPacketDto(Array.Empty<string>(), instructions, "", id, owner.Name);
        }

        public void Start()
        {
            if (_disposed || _started)
                throw new InvalidOperationException(
                    "This resource request is already running or closed.");
            _started = true;
            IsListening = true;
            Completion = RunAsync();
        }

        public void Offer(IReadOnlyList<string> candidates)
        {
            ArgumentNullException.ThrowIfNull(candidates);
            if (IsListening)
                _clipboard.Writer.TryWrite(candidates);
        }

        public void Retry()
        {
            if (IsListening)
            {
                _attempted.Clear();
                if (_lastDelivery != null)
                    Offer(new[] { _lastDelivery });
            }
        }

        public async Task<ResourceBundleDto> SaveAsync(string name, bool global)
        {
            if (_disposed || Bundle == null || IsSaving)
                throw new InvalidOperationException(
                    "This resource is not available to save.");
            var bundle = Bundle;
            IsSaving = true;
            Owner.Activities.SetResourceState(Id, "applying", "Saving " + name + "…");

            var destination = global
                ? null
                : Owner.Name;

            var saving = _library.SaveAsync(bundle, name, destination, _lifetime.Token);
            var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _saving = completion.Task;

            try
            {
                var saved = await saving;
                Bundle = saved;
                Owner.Activities.SetResourceState(Id, "succeeded", "Saved " + saved.Name);

                try { await _library.DiscardAsync(Id); }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                {
                    await _errorLog.RecordErrorAsync("resource-staging-cleanup", error, Id, Provider, Owner.Name);

                    // A committed resource stays saved; bounded staging cleanup can retry.
                }

                return saved;
            }
            catch
            {
                Owner.Activities.SetResourceState(Id, "ready", bundle.Name + " — choose another name or retry saving.");

                throw;
            }
            finally
            {
                IsSaving = false;
                completion.TrySetResult();
                ChangedEvt?.Invoke();
            }
        }

        public ValueTask DisposeAsync()
        {
            if (_disposal?.IsFaulted == true)
                _disposal = null;

            return new ValueTask(_disposal ??= DisposeCoreAsync());
        }

        private async Task DisposeCoreAsync()
        {
            if (_stagingDiscarded)
                return;
            if (_disposed == false)
            {
                _disposed = true;
                _lifetime.Cancel();
                _clipboard.Writer.TryComplete();

                try { await Completion; }
                catch (OperationCanceledException) { }

                try { await _saving; }
                catch { /* Save reports its own outcome; disposal still releases staging. */ }

                await Agent.StopDiffWatchAsync(Id);
                _lifetime.Dispose();
            }

            await _library.DiscardAsync(Id);
            _stagingDiscarded = true;
        }

        private async Task RunAsync()
        {
            try
            {
                while (_lifetime.IsCancellationRequested == false)
                {
                    IReadOnlyList<string> bodies;
                    if (_clipboard.Reader.TryRead(out var copied))
                        bodies = copied;
                    else
                        bodies = await Agent.ReadDiffCandidatesAsync(Id, _lifetime.Token);
                    foreach (var body in bodies)
                    {
                        var fingerprint = await System.Threading.Tasks.Task.Run(
                            () => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(body))), _lifetime.Token);

                        if (_attempted.Contains(fingerprint))
                            continue;
                        if (_attempted.Count >= 128)
                            _attempted.Clear();
                        _attempted.Add(fingerprint);
                        _lastDelivery = body;

                        try
                        {
                            var reply = await System.Threading.Tasks.Task.Run(() => ResourceResponse.Parse(body), _lifetime.Token);
                            Owner.Activities.SetResourceState(Id, "processing", "Downloading " + reply.Name + "…");
                            await _library.CreateStagingAsync(Id, _lifetime.Token);
                            long total = 0;
                            foreach (var file in reply.Files)
                            {
                                _lifetime.Token.ThrowIfCancellationRequested();
                                Owner.Activities.SetResourceState(Id, "processing", "Collecting " + file.Filename + "…");
                                var path = await System.Threading.Tasks.Task.Run(() => _library.StagedFile(Id, file.Filename), _lifetime.Token);

                                try
                                {
                                    if (file.Content != null)
                                    {
                                        await File.WriteAllTextAsync(path, file.Content, new UTF8Encoding(false), _lifetime.Token);
                                    }
                                    else if (file.Download is Uri download)
                                    {
                                        await Agent.DownloadResourceAsync(Id, download, path,
                                            Math.Min(ResourceLibraryStore.MaximumFileBytes, ResourceLibraryStore.MaximumBundleBytes - total), _lifetime.Token);
                                    }
                                }
                                catch (Exception error) when (error is not OperationCanceledException || _lifetime.IsCancellationRequested == false)
                                {
                                    throw new IOException(
                                        file.Filename + ": " + error.Message, error);
                                }
                                total += await System.Threading.Tasks.Task.Run(() => new FileInfo(path).Length, _lifetime.Token);
                                if (total > ResourceLibraryStore.MaximumBundleBytes)
                                    throw new IOException(
                                        "The resource bundle exceeds 256 MiB.");
                            }
                            Bundle = await _library.CompleteAsync(Id, reply, Provider, _lifetime.Token);
                            await Agent.StopDiffWatchAsync(Id);
                            IsListening = false;
                            Owner.Activities.SetResourceState(Id, "ready", Bundle.Name + " — " + Bundle.Description);
                            ChangedEvt?.Invoke();

                            return;
                        }
                        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested)
                        {
                            throw;
                        }
                        catch (Exception error)
                        {
                            await _errorLog.RecordErrorAsync("resource-delivery", error, Id, Provider, Owner.Name);

                            await _library.DiscardAsync(Id);
                            Owner.Activities.SetResourceState(Id, "resource-error", "Resource delivery: " + error.Message);
                            ChangedEvt?.Invoke();
                        }
                    }
                    await System.Threading.Tasks.Task.Delay(TimeSpan.FromSeconds(2), _lifetime.Token);
                }
            }
            catch (OperationCanceledException) when (_lifetime.IsCancellationRequested)
            {
            }
            catch (Exception error)
            {
                await _errorLog.RecordErrorAsync("resource-listening", error, Id, Provider, Owner.Name);

                Owner.Activities.SetResourceState(Id, "resource-error", "Resource listening stopped: " + error.Message);
            }
            finally
            {
                IsListening = false;
                ChangedEvt?.Invoke();
            }
        }
    }
}

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;

using GameStudio.Engine;

namespace GameStudio.Platform
{
    // A future Android host supplies its explicitly granted filesystem-to-SAF document mapping.
    // Raw/private app paths never fall back to media deletion or a fabricated Trash directory.
    /// <summary>Delegates recoverable deletion to the Android document provider integration.</summary>
    public sealed class AndroidDocumentRecycleBin : IWorkspaceRecycleBin
    {
        private readonly Dictionary<string, string> _documents = new(StringComparer.Ordinal);

        public AndroidDocumentRecycleBin(IReadOnlyDictionary<string, string> documentUris)
        {
            if (documentUris == null)
                throw new ArgumentNullException(nameof(documentUris));
            foreach (var entry in documentUris)
            {
                if (Path.IsPathRooted(entry.Key) == false || Uri.TryCreate(entry.Value, UriKind.Absolute, out var uri) == false
                    || uri.Scheme != "content" || string.IsNullOrEmpty(uri.Host))
                    throw new ArgumentException("Supply explicitly granted folder document URIs for absolute workspace paths.", nameof(documentUris));
                _documents.Add(Path.GetFullPath(entry.Key).TrimEnd(Path.DirectorySeparatorChar), entry.Value);
            }
        }

        public void Recycle(string folder)
        {
            if (folder == null)
                throw new ArgumentNullException(nameof(folder));
            if (_documents.TryGetValue(Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar), out var document) == false)
                throw new PlatformNotSupportedException("This Android game has no granted trash-capable document provider. Nothing was permanently deleted.");
            var application = Type.GetType("Android.App.Application, Mono.Android", false);
            var version = Type.GetType("Android.OS.Build+VERSION, Mono.Android", false);
            var documents = Type.GetType("Android.Provider.DocumentsContract, Mono.Android", false);
            var uriType = Type.GetType("Android.Net.Uri, Mono.Android", false);
            if (application == null || version == null || documents == null || uriType == null
                || Convert.ToInt32(version.GetProperty("SdkInt")?.GetValue(null), CultureInfo.InvariantCulture) < 37)
                throw new PlatformNotSupportedException("Folder trashing requires Android API 37 and a supporting document provider.");

            var trash = documents.GetMethods(BindingFlags.Public | BindingFlags.Static)
                .SingleOrDefault(method => method.Name == "TrashDocument" && method.GetParameters().Length == 2)
                  ?? throw new PlatformNotSupportedException("The Android host bindings do not expose document trashing.");

            var context = application.GetProperty("Context")?.GetValue(null)
                  ?? throw new InvalidOperationException("The Android application context is unavailable.");

            var resolver = context.GetType().GetProperty("ContentResolver")?.GetValue(context)
                  ?? throw new InvalidOperationException("The Android content resolver is unavailable.");

            var uri = uriType.GetMethod("Parse", new[] { typeof(string) })!.Invoke(null, new object[] { document })!;
            VerifyDirectory(resolver, uri);

            try
            {
                if (trash.Invoke(null, new[] { resolver, uri }) == null)
                    throw new IOException("The Android provider did not confirm moving the game to Trash.");
            }
            catch (TargetInvocationException error)
            {
                throw new IOException("Android could not move the game to Trash. No permanent-deletion fallback was attempted.", error.InnerException
                    ?? error);
            }
        }

        private static void VerifyDirectory(object resolver, object uri)
        {
            var query = resolver.GetType().GetMethods().Single(method => method.Name == "Query" && method.GetParameters().Length == 5);

            var cursor = query.Invoke(resolver, new object?[] { uri, new[] { "flags", "mime_type" }, null, null, null })
                  ?? throw new IOException("The Android folder provider returned no metadata.");

            try
            {
                var type = cursor.GetType();
                var found = (bool)type.GetMethod("MoveToFirst")!.Invoke(cursor, null)!;

                var flags = found
                    ? (int)type.GetMethod("GetInt")!.Invoke(cursor, new object[] { 0 })!
                    : 0;

                var mime = found
                    ? (string?)type.GetMethod("GetString")!.Invoke(cursor, new object[] { 1 })
                    : null;

                if ((flags & 0x00010000) == 0 || mime != "vnd.android.document/directory")
                    throw new PlatformNotSupportedException("This Android folder provider does not support Trash. Nothing was permanently deleted.");
            }
            finally
            {
                try { cursor.GetType().GetMethod("Close")?.Invoke(cursor, null); }
                finally { (cursor as IDisposable)?.Dispose(); }
            }
        }
    }
}

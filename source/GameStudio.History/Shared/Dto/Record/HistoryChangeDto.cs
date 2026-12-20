using System;
using System.Linq;
using System.Text;

namespace GameStudio.History
{
    public sealed class HistoryChangeDto
    {
        private readonly byte[] _originalPatch;
        private readonly byte[] _legacyExtras;
        private byte[]? _verifiedBefore;
        private byte[]? _verifiedAfter;
        public HistoryMetadataDto Metadata { get; }
        public HistoryPayloadDto Undo { get; }
        public HistoryPayloadDto Redo { get; }

        public HistoryChangeDto(
            HistoryMetadataDto metadata,
            byte[] originalPatch,
            HistoryPayloadDto undo,
            HistoryPayloadDto redo,
            byte[]? legacyExtras = null)
        {
            Metadata = metadata
                ?? throw new ArgumentNullException(nameof(metadata));

            if (originalPatch == null)
                throw new ArgumentNullException(nameof(originalPatch));
            if (originalPatch.Length > HistoryLimits.OriginalPatchBytes)
                throw new ArgumentOutOfRangeException(nameof(originalPatch));

            if (legacyExtras != null && legacyExtras.Length > HistoryLimits.OriginalPatchBytes)
                throw new ArgumentOutOfRangeException(nameof(legacyExtras));

            _legacyExtras = legacyExtras?.ToArray()
                ?? Array.Empty<byte>();

            new UTF8Encoding(false, true).GetString(_legacyExtras);

            // Strict UTF-8 preserves exact bytes while guaranteeing overlay-readable text.
            new UTF8Encoding(false, true).GetString(originalPatch);
            _originalPatch = originalPatch.ToArray();

            Undo = undo
                ?? throw new ArgumentNullException(nameof(undo));

            Redo = redo
                ?? throw new ArgumentNullException(nameof(redo));
        }

        public byte[] CopyOriginalPatch()
            => _originalPatch.ToArray();

        public byte[] CopyLegacyExtras()
            => _legacyExtras.ToArray();

        public string SourceText
            => new UTF8Encoding(false, true).GetString(_originalPatch);

        public byte[] UndoGame(byte[] after)
        {
            if (_verifiedAfter != null && after.SequenceEqual(_verifiedAfter))
                return _verifiedBefore!.ToArray();

            return HistoryDeltaCodec.Restore(after, Undo, Metadata.After, Metadata.Before);
        }

        public byte[] RedoGame(byte[] before)
        {
            if (_verifiedBefore != null && before.SequenceEqual(_verifiedBefore))
                return _verifiedAfter!.ToArray();

            return HistoryDeltaCodec.Restore(before, Redo, Metadata.Before, Metadata.After);
        }

        internal HistoryChangeDto WithStatus(string operation, DateTimeOffset time)
        {
            var result = new HistoryChangeDto(Metadata.WithStatus(operation, time), _originalPatch, Undo, Redo, _legacyExtras);
            result._verifiedBefore = _verifiedBefore;
            result._verifiedAfter = _verifiedAfter;

            return result;
        }

        public static HistoryChangeDto Create(HistoryMetadataDto metadata, byte[] patch, byte[] before, byte[] after)
        {
            if (metadata == null)
                throw new ArgumentNullException(nameof(metadata));
            if (patch == null)
                throw new ArgumentNullException(nameof(patch));
            if (before == null)
                throw new ArgumentNullException(nameof(before));
            if (after == null)
                throw new ArgumentNullException(nameof(after));
            if (patch.Length > HistoryLimits.OriginalPatchBytes)
                throw new ArgumentOutOfRangeException(nameof(patch));

            before = before.ToArray();
            after = after.ToArray();
            HistoryIdentity.Verify(before, metadata.Before.Bytes, metadata.Before.Sha256);
            HistoryIdentity.Verify(after, metadata.After.Bytes, metadata.After.Sha256);

            var result = new HistoryChangeDto(
                metadata, patch, HistoryDeltaCodec.Encode(after, before), HistoryDeltaCodec.Encode(before, after));

            result.UndoGame(after);
            result.RedoGame(before);
            // The input copies above are already private and verified in both directions.
            result._verifiedBefore = before;
            result._verifiedAfter = after;

            return result;
        }
    }
}

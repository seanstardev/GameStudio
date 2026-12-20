using System;
using System.IO;
using VCDiff.Decoders;
using VCDiff.Encoders;
using VCDiff.Includes;
using VCDiff.Shared;

namespace GameStudio.History
{
    /// <summary>Encodes and restores changes between exact game byte sequences.</summary>
    public static class HistoryDeltaCodec
    {
        public static HistoryPayloadDto Encode(byte[] source, byte[] target)
        {
            if (source == null)
                throw new ArgumentNullException(nameof(source));
            if (target == null)
                throw new ArgumentNullException(nameof(target));
            if (source.Length > HistoryLimits.ImageBytes || target.Length > HistoryLimits.ImageBytes)
                throw new InvalidDataException(
                    "History image exceeds the permitted limit.");
            if (source.Length == 0 || target.Length == 0)
                return new HistoryPayloadDto("literal", target);

            using var dictionary = new MemoryStream(source, false);
            using var desired = new MemoryStream(target, false);
            using var output = new LimitedMemoryStream(HistoryLimits.PayloadBytes);
            using var encoder = new VcEncoder(dictionary, desired, output);

            if (encoder.Encode(checksumFormat: ChecksumFormat.SDCH) != VCDiffResult.SUCCESS)
                throw new InvalidDataException(
                    "VCDiff encoding failed.");

            return new HistoryPayloadDto("vcdiff", output.ToArray());
        }

        public static byte[] Restore(
            byte[] source,
            HistoryPayloadDto payload,
            ImageIdentityDto expected,
            ImageIdentityDto desired)
        {
            if (source == null)
                throw new ArgumentNullException(nameof(source));
            if (payload == null)
                throw new ArgumentNullException(nameof(payload));
            if (expected == null)
                throw new ArgumentNullException(nameof(expected));
            if (desired == null)
                throw new ArgumentNullException(nameof(desired));

            HistoryIdentity.Verify(source, expected.Bytes, expected.Sha256);
            var bytes = payload.CopyBytes();

            if (payload.Kind == "literal")
            {
                if (expected.Bytes != 0 && desired.Bytes != 0)
                    throw new InvalidDataException(
                        "Literal history is reserved for empty-image transitions.");

                HistoryIdentity.Verify(bytes, desired.Bytes, desired.Sha256);

                return bytes;
            }

            using var dictionary = new MemoryStream(source, false);
            using var delta = new MemoryStream(bytes, false);
            // The exact decoded length is already bounded by ImageIdentityDto.
            // Avoid repeatedly growing/copying ordinary game images while retaining
            // lazy growth for unusually large declarations.
            using var output = new LimitedMemoryStream(desired.Bytes, Math.Min(desired.Bytes, 8 * 1024 * 1024));
            using var decoder = new VcDecoder(dictionary, delta, output, maxTargetFileSize: Math.Max(1, desired.Bytes));
            var status = decoder.Decode(out var count);

            if (status != VCDiffResult.SUCCESS || count != desired.Bytes || delta.Position != delta.Length)
                throw new InvalidDataException(
                    "VCDiff decoding failed or did not consume the complete patch.");

            var result = output.ToArray();
            HistoryIdentity.Verify(result, desired.Bytes, desired.Sha256);

            return result;
        }
    }
}

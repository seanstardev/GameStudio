using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace GameStudio.Engine
{
    public sealed class SourceExportDto
    {
        public string SourceHash { get; }
        public string ReferenceHash { get; }
        public string Inventory { get; }
        public string Corpus { get; }
        public string ReferenceSection { get; }
        public IReadOnlyList<SourceDocumentDto> Documents { get; }
        private readonly string _reference;

        public IReadOnlyList<SourceAttachmentDto> ProjectAttachments(bool explicitLines = false, int? maxPartBytes = null,
            System.Threading.CancellationToken cancellation = default)
        {
            SourceUploadSize.Validate(maxPartBytes);

            var upload = new ProjectUpload(Guid.NewGuid());
            if (maxPartBytes.HasValue)
            {
                var result = SourceExport.Generate(new
                {
                    action = "parts", documents = SourceExport.Project(Documents), reference = _reference,
                    explicitLines, maxBytes = maxPartBytes.Value, uploadSet = upload.RequestId.ToString("N")
                }, cancellation);

                var count = result.GetArrayLength();
                if (count < 1 || count > SourceUploadSize.MaximumParts)
                    throw new InvalidDataException(
                        "The Game Engine Library returned an invalid source part count.");

                var parts = new List<SourceAttachmentDto>(count);
                foreach (var item in result.EnumerateArray())
                {
                    cancellation.ThrowIfCancellationRequested();
                    var name = upload.PartName(parts.Count + 1, count);
                    if (item.GetProperty("filename").GetString() != name)
                        throw new InvalidDataException(
                            "The Game Engine Library returned an unexpected source part name.");

                    parts.Add(new SourceAttachmentDto(name, item.GetProperty("text").GetString()!,
                        item.GetProperty("readOnly").GetBoolean(), upload.RequestId));
                }

                return parts.AsReadOnly();
            }

            cancellation.ThrowIfCancellationRequested();
            var source = Attachment(explicitLines: explicitLines);

            return Array.AsReadOnly(new[] { new SourceAttachmentDto(upload.ProjectName, upload.IdentifyProject(source.Text), source.ReadOnly, upload.RequestId) });
        }

        internal SourceExportDto(
            string sourceHash, string referenceHash, string inventory, string corpus,
            string referenceSection, IEnumerable<SourceDocumentDto> documents, string reference)
        {
            SourceHash = sourceHash
                ?? throw new ArgumentNullException(nameof(sourceHash));

            ReferenceHash = referenceHash
                ?? throw new ArgumentNullException(nameof(referenceHash));

            Inventory = inventory
                ?? throw new ArgumentNullException(nameof(inventory));

            Corpus = corpus
                ?? throw new ArgumentNullException(nameof(corpus));

            ReferenceSection = referenceSection
                ?? throw new ArgumentNullException(nameof(referenceSection));

            if (documents == null)
                throw new ArgumentNullException(nameof(documents));

            Documents = Array.AsReadOnly(documents.ToArray());

            _reference = reference
                ?? throw new ArgumentNullException(nameof(reference));
        }

        public SourceAttachmentDto Attachment(string? uid = null, bool explicitLines = false)
        {
            if (uid == null)
            {
                var text = explicitLines
                    ? SourceExport.Generate(new
                    {
                        action = "corpus", documents = SourceExport.Project(Documents), reference = _reference, explicitLines
                    }).GetString()!
                    : Corpus;

                return new SourceAttachmentDto("project.txt", text, false);
            }
            if (uid == SourceExport.ReferenceUid)
                return new SourceAttachmentDto("Game-Studio-reference.txt", ReferenceSection, true);

            var document = Documents.SingleOrDefault(item => item.Uid == uid)
                ?? throw new ArgumentException(
                    "Choose an available source document.", nameof(uid));

            return new SourceAttachmentDto(SourceAttachmentFormatter.Filename(document.Path), explicitLines
                ? ExplicitSourceFormatter.Section(document.Path, document.Text)
                : document.Section, false);
        }
    }
}

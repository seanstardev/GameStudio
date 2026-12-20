using System;

namespace GameStudio.Engine
{
    public sealed class AuthoredWriteResultDto
    {
        public GameRecordDto? Record { get; }
        public bool Saved { get; }
        public bool Deleted { get; }
        public ProjectMutationResultDto Mutation { get; }

        internal AuthoredWriteResultDto(GameRecordDto? record, bool saved, bool deleted, ProjectMutationResultDto mutation)
        {
            Record = record;
            Saved = saved;
            Deleted = deleted;

            Mutation = mutation
                ?? throw new ArgumentNullException(nameof(mutation));
        }
    }
}

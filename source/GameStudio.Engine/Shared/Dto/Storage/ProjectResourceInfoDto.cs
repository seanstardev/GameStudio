using System;

namespace GameStudio.Engine
{
    public sealed class ProjectResourceInfoDto
    {
        public long Length { get; }
        public DateTimeOffset ModifiedAt { get; }

        public ProjectResourceInfoDto(long length, DateTimeOffset modifiedAt)
        {
            if (length < 0)
                throw new ArgumentOutOfRangeException(nameof(length));

            Length = length;
            ModifiedAt = modifiedAt;
        }
    }
}

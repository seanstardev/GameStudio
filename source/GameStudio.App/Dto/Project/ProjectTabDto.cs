using System;

namespace GameStudio.App
{
    /// <summary>Identifies a game tab in the Studio workspace.</summary>
    internal sealed record ProjectTabDto
    {
        public string Id { get; }
        public string Name { get; }
        public bool Unread { get; }
        public bool Busy { get; }
        public bool Loading { get; private init; }
        public bool Fault { get; }
        public GamePreviewRecoveryEnum Recovery { get; }
        public string RecoveryStatus { get; }
        public bool HasPreview { get; }

        /// <summary>A reserved tab has no session, preview or activity until its game opens.</summary>
        public static ProjectTabDto Pending(string name)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(name);

            return new ProjectTabDto("loading:" + name, name, false, false, false, GamePreviewRecoveryEnum.None, "", false)
            {
                Loading = true
            };
        }

        public ProjectTabDto(string id, string name, bool unread, bool busy)
            : this(id, name, unread, busy, false)
        {
        }

        public ProjectTabDto(string id, string name, bool unread, bool busy, bool fault)
            : this(id, name, unread, busy, fault, GamePreviewRecoveryEnum.None,
                "Stop the game preview; keep the project open for editing.", true)
        {
        }

        public ProjectTabDto(string id, string name, bool unread, bool busy, bool fault,
            GamePreviewRecoveryEnum recovery, string recoveryStatus, bool hasPreview)
        {
            Id = id
                ?? throw new ArgumentNullException(nameof(id));

            Name = name
                ?? throw new ArgumentNullException(nameof(name));

            Unread = unread || fault;
            Fault = fault;
            Busy = busy;
            if (Enum.IsDefined(recovery) == false)
                throw new ArgumentOutOfRangeException(nameof(recovery));

            RecoveryStatus = recoveryStatus
                ?? throw new ArgumentNullException(nameof(recoveryStatus));

            Recovery = hasPreview
                ? recovery
                : GamePreviewRecoveryEnum.None;

            HasPreview = hasPreview;
        }
    }
}

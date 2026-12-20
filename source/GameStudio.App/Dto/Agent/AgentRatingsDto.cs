using System;

namespace GameStudio.App
{
    /// <summary>Carries the ratings associated with one agent.</summary>
    internal sealed record AgentRatingsDto
    {
        public int Availability { get; }
        public int Intelligence { get; }
        public int Speed { get; }
        public int Integration { get; }

        public AgentRatingsDto(int availability = 0, int intelligence = 0, int speed = 0, int integration = 0)
        {
            foreach (var value in new[] { availability, intelligence, speed, integration })
                if (value is < 0 or > 5)
                    throw new ArgumentOutOfRangeException(nameof(value),
                        "Agent ratings must be Unknown (0) or between 1 and 5.");

            Availability = availability;
            Intelligence = intelligence;
            Speed = speed;
            Integration = integration;
        }

        public int Get(AgentRatingEnum category)
            => category switch
            {
                AgentRatingEnum.Availability => Availability,
                AgentRatingEnum.Intelligence => Intelligence,
                AgentRatingEnum.Speed => Speed,
                AgentRatingEnum.Integration => Integration,
                _ => throw new ArgumentOutOfRangeException(nameof(category))
            };
    }
}

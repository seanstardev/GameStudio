using System;
using System.Collections.Generic;

namespace GameStudio.App
{
    // Manager-owned draft; only a saved catalog makes these values durable.
    /// <summary>Tracks changes to the ratings being edited before the agent is saved.</summary>
    internal sealed class AgentRatingsModel
    {
        private readonly Dictionary<string, Dictionary<AgentRatingEnum, int>> _ratings = new(StringComparer.Ordinal);

        public void Load(AgentDefinitionDto agent)
        {
            ArgumentNullException.ThrowIfNull(agent);
            foreach (var category in Enum.GetValues<AgentRatingEnum>())
                Set(agent.Id, category, agent.Ratings.Get(category));
        }

        public AgentRatingsDto Snapshot(string agentId)
            => new(Get(agentId, AgentRatingEnum.Availability), Get(agentId, AgentRatingEnum.Intelligence),
                Get(agentId, AgentRatingEnum.Speed), Get(agentId, AgentRatingEnum.Integration));

        public int Get(string agentId, AgentRatingEnum category)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(agentId);
            if (Enum.IsDefined(category) == false)
                throw new ArgumentOutOfRangeException(nameof(category));

            return _ratings.TryGetValue(agentId, out var agent) && agent.TryGetValue(category, out var value)
                ? value
                : 0;
        }

        public void Set(string agentId, AgentRatingEnum category, int value)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(agentId);
            if (Enum.IsDefined(category) == false)
                throw new ArgumentOutOfRangeException(nameof(category));
            if (value is < 0 or > 5)
                throw new ArgumentOutOfRangeException(nameof(value));

            if (_ratings.TryGetValue(agentId, out var agent) == false)
            {
                agent = new Dictionary<AgentRatingEnum, int>();
                _ratings.Add(agentId, agent);
            }
            agent[category] = value;
        }
    }
}

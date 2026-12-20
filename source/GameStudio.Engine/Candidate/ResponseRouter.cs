using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using GameStudio.Core.Response;

namespace GameStudio.Engine
{
    /// <summary>Routes a set of observed replies to the appropriate request before any change is applied.</summary>
    public static class ResponseRouter
    {
        public static Task<ResponseRoutingResultDto> RouteAsync(
            string text, IEnumerable<ResponseRouteDto> routes, int generation, CancellationToken cancellation = default)
        {
            if (text == null)
                throw new ArgumentNullException(nameof(text));
            if (routes == null)
                throw new ArgumentNullException(nameof(routes));

            var owned = routes.ToArray();

            if (owned.Any(route => route == null))
                throw new ArgumentException(
                    "Response routes cannot contain null.", nameof(routes));

            return Task.Run(() => Route(text, owned, generation, cancellation), cancellation);
        }

        private static ResponseRoutingResultDto Route(string text, ResponseRouteDto[] routes, int generation, CancellationToken cancellation)
        {
            if (text.Length > 4194304)
                return new ResponseRoutingResultDto(Array.Empty<RoutedResponseDto>(), 0, 0, true);

            var groups = routes.GroupBy(route => route.BindingId, StringComparer.Ordinal).ToArray();
            var ambiguous = groups.Count(group => group.Count() != 1);
            var echoes = 0;
            long characters = 0;
            var matches = new List<RoutedResponseDto>();

            foreach (var group in groups.Where(group => group.Count() == 1))
            {
                cancellation.ThrowIfCancellationRequested();
                var route = group.Single();
                var marked = PatchResponse.Marked(text, route.BindingId);
                var bodies = marked.Where(body => route.OutgoingPrompt.IndexOf(body, StringComparison.Ordinal) < 0).ToArray();
                echoes += marked.Count - bodies.Length;

                if (bodies.Length == 0)
                    continue;

                characters += bodies.Sum(body => (long)body.Length);

                if (bodies.Length > 16 || bodies.Any(body => body.Length > PatchRules.MaxCharacters) || characters > 4194304)
                    return new ResponseRoutingResultDto(Array.Empty<RoutedResponseDto>(), ambiguous, echoes, true);

                matches.Add(new RoutedResponseDto(generation, route.BindingId, bodies));
            }

            return new ResponseRoutingResultDto(matches, ambiguous, echoes, false);
        }
    }
}

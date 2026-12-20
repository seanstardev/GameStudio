using System;
using System.Linq;
using System.Threading.Tasks;
using GameStudio.Engine;

namespace GameStudio.EngineTests
{
    internal static class RoutingChecks
    {
        internal static async Task RunAsync()
        {
            const string body = "*** Begin Patch\n*** Delete File: x.js\n*** End Patch\n";
            var text = Marked("diff-one", body) + "\n" + Marked("diff-two", body);

            var routed = await ResponseRouter.RouteAsync(text, new[]
            {
                new ResponseRouteDto("diff-one", ""),
                new ResponseRouteDto("diff-two", "")
            }, 7);

            Program.Check(routed.Matches.Count == 2 && routed.Matches.All(item => item.Generation == 7 && item.Bodies.Single() == body), "Exact complete markers route independently to active bindings");

            var ambiguous = await ResponseRouter.RouteAsync(text, new[]
            {
                new ResponseRouteDto("diff-one", ""),
                new ResponseRouteDto("diff-one", ""),
                new ResponseRouteDto("diff-two", "")
            }, 8);

            Program.Check(ambiguous.AmbiguousBindings == 1 && ambiguous.Matches.Single().BindingId == "diff-two", "Ambiguous duplicate binding is excluded without misrouting another game");
            var echo = await ResponseRouter.RouteAsync(text, new[] { new ResponseRouteDto("diff-one", "task\n" + body) }, 9);

            Program.Check(echo.Matches.Count == 0 && echo.ExcludedPromptEchoes == 1, "Posted prompt echo exclusion remains explicit in routing result");
            var raw = await ResponseRouter.RouteAsync(body, new[] { new ResponseRouteDto("diff-one", "") }, 10);

            Program.Check(raw.Matches.Count == 0 && raw.LimitExceeded == false, "Raw clipboard/download text is not routed without known markers");
            var excessive = string.Join("\n", Enumerable.Range(0, 17).Select(index => Marked("diff-one", body + index + "\n")));
            var limit = await ResponseRouter.RouteAsync(excessive, new[] { new ResponseRouteDto("diff-one", "") }, 11);

            Program.Check(limit.LimitExceeded && limit.Matches.Count == 0, "Too many marked bodies reject the entire acquisition, not a partial prefix");
            var duplicate = await ResponseRouter.RouteAsync(Marked("diff-one", body) + "\n" + Marked("diff-one", body), new[] { new ResponseRouteDto("diff-one", "") }, 12);

            Program.Check(duplicate.Matches.Single().Bodies.Count == 1, "Identical bodies within one routed copy are owned and distinct");
        }

        private static string Marked(string id, string body)
            => "GAMESTUDIO_DIFF_BEGIN:" + id + "\n" + body + "GAMESTUDIO_DIFF_END:" + id + "\n";
    }
}

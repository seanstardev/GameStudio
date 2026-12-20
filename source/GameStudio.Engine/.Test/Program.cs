using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using GameStudio.Engine;

namespace GameStudio.EngineTests
{
    /// <summary>Runs Engine checks and dispatches isolated worker modes used by the test harness.</summary>
    internal static class Program
    {
        private static int _checks;

        public static async Task Main(string[] args)
        {
            GameStudio.Engine.ContainerCodec.Bridge = GameStudio.Engine.TestUserPlanner.Instance;

            if (args.Length == 1 && args[0] == "--record-oracle")
            {
                await RecordOracle.RunAsync();

                return;
            }

            if (args.Length == 1 && args[0] is "--reader-oracle" or "--publisher-oracle")
            {
                GameReaderOracle.Run(args[0] == "--publisher-oracle");

                return;
            }

            if (args.Length == 1 && args[0] == "--user-save-profile")
            {
                await UserSaveProfile.RunAsync();

                return;
            }

            if (args.Length == 1 && args[0] == "--golden-patches")
            {
                GoldenPatchChecks.Run();
                Console.WriteLine("PASS " + _checks + " golden patch checks.");

                return;
            }

            if (args.Length == 1 && args[0] == "--metadata")
            {
                await MetadataChecks.RunAsync();
                Console.WriteLine("PASS " + _checks + " metadata checks.");

                return;
            }

            if (args.Length > 0 && args[0] == "--multipart")
            {
                await MultipartChecks.RunAsync(args.Length > 1
                    ? args[1]
                    : null, args.Skip(2).ToArray());
                Console.WriteLine("PASS " + _checks + " multipart checks.");

                return;
            }

            if (args.Length == 1 && args[0] == "--candidates")
            {
                await CandidateChecks.RunAsync();
                Console.WriteLine("PASS " + _checks + " candidate policy checks.");

                return;
            }

            if (args.Length > 2 && args[0] == "--explicit-source-benchmark")
            {
                await ExplicitSourceChecks.BenchmarkAsync(args[1], args.Skip(2).ToArray());

                return;
            }

            if (args.Length == 1 && args[0] == "--explicit-source")
            {
                await ExplicitSourceChecks.RunAsync();

                await ExportChecks.RunAsync();

                await AiderExplicitChecks.RunAsync();
                Console.WriteLine("PASS " + _checks + " Explicit source, export and history checks.");

                return;
            }

            if (args.Length == 4 && args[0] == "--checkpoint-profile")
            {
                CheckpointProfile.Run(args[1], args[2], int.Parse(args[3]));

                return;
            }

            if (args.Length == 1 && args[0] == "--aider-explicit")
            {
                await AiderExplicitChecks.RunAsync();
                AiderUpstreamChecks.Run();
                Console.WriteLine("PASS " + _checks + " Aider Explicit and upstream checks.");

                return;
            }

            if (args.Length == 1 && args[0] == "--creation")
            {
                await CreationChecks.RunAsync();
                Console.WriteLine("PASS " + _checks + " creation checks.");

                return;
            }
            if (args.Length == 1 && args[0] == "--copy-game")
            {
                await ProjectCopyChecks.RunAsync();
                Console.WriteLine("PASS " + _checks + " game-copy checks.");

                return;
            }
            if (args.Length == 1 && args[0] == "--snapshots")
            {
                await ProjectPreviewChecks.RunAsync();

                await ProjectSnapshotChecks.RunAsync();
                Console.WriteLine("PASS " + _checks + " snapshot checks.");

                return;
            }
            if (args.Length == 1 && args[0] == "--resources")
            {
                await ResourceLibraryChecks.RunAsync();
                Console.WriteLine("PASS " + _checks + " resource-library checks.");

                return;
            }
            if (args.Length == 1 && args[0] == "--save-plan")
            {
                await CatalogEncodingChecks.RunAsync();

                await DataJsonFormatterChecks.RunAsync();

                await ContainerCompactionChecks.RunAsync();

                await CanonicalDataWriterChecks.RunAsync();

                await AuthoredReceiptChecks.RunAsync();
                Console.WriteLine("PASS " + _checks + " save-plan checks.");

                return;
            }

            if (args.Length == 3 && args[0] == "--data-user-audit")
            {
                DataUserStateAudit.Run(args[1], args[2]);

                return;
            }

            if (args.Length == 4 && args[0] == "--data-user-html")
            {
                System.IO.File.WriteAllBytes(args[2], DataUserCutoverTool.ConvertGame(System.IO.File.ReadAllBytes(args[1]), args[3]));

                return;
            }

            if (args.Length == 4 && args[0] == "--data-user-convert")
            {
                await DataUserCutoverTool.RunAsync(args[1], args[2], args[3]);

                return;
            }

            if (args.Length == 4 && args[0] == "--state-cutover")
            {
                await StateCutoverVerification.RunAsync(args[1], args[2], args[3]);

                return;
            }

            if (args.Length == 1 && args[0] == "--delete-game")
            {
                await WorkspaceDeletionChecks.RunAsync();
                Console.WriteLine("PASS " + _checks + " guarded game deletion checks.");

                return;
            }

            if (args.Length == 1 && args[0] == "--checkpoint-new-game")
            {
                await CheckpointGameChecks.RunAsync();
                Console.WriteLine("PASS " + _checks + " checkpoint new-game checks.");

                return;
            }

            if (args.Length == 1 && args[0] == "--checkpoints")
            {
                await CheckpointChecks.RunAsync();
                Console.WriteLine("PASS " + _checks + " checkpoint checks.");
                return;
            }

            if (args.Length >= 3 && args[0] == "--folder-cutover")
            {
                await FolderCutoverVerification.RunAsync(args[1], args[2], args.Length == 4 && args[3] == "exercise");

                return;
            }

            if (args.Length == 3 && args[0] == "--validation-benchmark")
            {
                await ValidationBenchmark.RunAsync(args[1], args[2]);

                return;
            }

            if (args.Length == 4 && args[0] == "--accepted-save-child")
            {
                await AcceptedSaveProcessChecks.StageAsync(args[1], args[2], args[3]);

                return;
            }
            if (args.Length == 3 && args[0] == "--recover-accepted-save")
            {
                await AcceptedSaveProcessChecks.RecoverAsync(args[1], args[2]);

                return;
            }

            if (args.Length == 1 && args[0] == "--authored-receipt")
            {
                await AuthoredReceiptChecks.RunAsync();
                Console.WriteLine("Authored receipt checks passed.");

                return;
            }

            await AuthoredReceiptChecks.RunAsync();

            await ValidationReuseChecks.RunAsync();

            AuthoredValidationReuseChecks.Run();

            await ResourceLibraryChecks.RunAsync();

            await ProjectSnapshotChecks.RunAsync();

            await ProjectCopyChecks.RunAsync();

            await AiderExplicitChecks.RunAsync();

            AiderUpstreamChecks.Run();
            PatchChecks();
            V4aUpstreamChecks.Run();
            V4aCompatibilityChecks.Run();
            ContextFeedbackChecks.Run();
            AnchorFeedbackChecks.Run();
            ContractChecks.Run();
            GoldenPatchChecks.Run();
            ContainerChecks.Run();

            await CatalogEncodingChecks.RunAsync();

            await DataJsonFormatterChecks.RunAsync();

            await ContainerCompactionChecks.RunAsync();

            CatalogWriteChecks.Run();
            await CanonicalDataWriterChecks.RunAsync();

            await StorageChecks.RunAsync();

            await CheckpointChecks.RunAsync();

            await CheckpointGameChecks.RunAsync();

            await WorkspaceDeletionChecks.RunAsync();

            await StateLayoutChecks.RunAsync();

            await HistoryOrderChecks.RunAsync();

            await HistoryChecks.RunAsync();

            await HistoryScanChecks.RunAsync();

            await AuthoringChecks.RunAsync();

            await ExplicitSourceChecks.RunAsync();

            await ExportChecks.RunAsync();

            await MultipartChecks.RunAsync();

            await PrivateRecordChecks.RunAsync();

            await MetadataChecks.RunAsync();

            await CandidateChecks.RunAsync();


            await HistoryRangeChecks.RunAsync();

            await DiagnosticChecks.RunAsync();

            await StorageProtocolChecks.RunAsync();

            await DiskEngineChecks.RunAsync();

            await MatchingChecks.RunAsync();

            await RoutingChecks.RunAsync();

            await PublicationChecks.RunAsync();

            await WindowsFileChecks.RunAsync();

            await LifetimeChecks.RunAsync();

            await ScopedStreamChecks.RunAsync();

            await QuotaChecks.RunAsync();

            await LinkGuardChecks.RunAsync();

            await MissingPathChecks.RunAsync();

            await AuthoringParityChecks.RunAsync();

            await WorkspaceChecks.RunAsync();

            await WorkspaceFailureChecks.RunAsync();
            Console.WriteLine("PASS " + _checks + " independent engine checks.");
        }

        private static void PatchChecks()
        {
            var aider = "a.js\n<<<<<<< SEARCH\nb\n=======\nB\n>>>>>>> REPLACE\n";
            var v4a = "*** Begin Patch\n*** Update File: a.js\n@@\n-b\n+B\n*** End Patch\n";

            foreach (var ending in new[] { "\n", "\r\n" })
            {
                foreach (var bom in new[] { "", "\uFEFF" })
                {
                    var parsed = PatchParser.Parse(bom + aider.Replace("\n", ending));
                    var hunk = parsed.Operations[0].Hunks[0];

                    Check(parsed.Format == PatchFormatEnum.Aider, "Aider dispatch");
                    Check(TextPatcher.ApplyAider("a\r\nb\r\nc", hunk, "a.js", 1) == "a\nB\nc\n", "Aider uses universal-newline text IO and finalizes nonempty matched text");

                    var other = PatchParser.Parse(bom + v4a.Replace("\n", ending));

                    Check(other.Format == PatchFormatEnum.V4a, "V4A dispatch");
                    Check(TextPatcher.ApplyV4a("a\r\nb\r\nc", other.Operations[0]) == "a\r\nB\r\nc\r\n", "V4A preserves CRLF and finalizes a missing terminator upstream-style");
                }
            }

            var block = AiderParser.Parse(aider).Operations[0];
            var mutation = (IList<string>)block.Hunks[0].Search;

            Expect<NotSupportedException>(() => mutation.Add("mutation"));
            Expect<ArgumentNullException>(() => AiderParser.Parse(null!));
            Expect<ArgumentNullException>(() => V4aParser.Parse(null!));
            Expect<ArgumentNullException>(() => TextPatcher.ApplyV4a(null!, block));
            Expect<ArgumentNullException>(() => new PatchPlanner(null!));
            Expect<ArgumentNullException>(() => new PrivateRecordStore(null!));
            Expect<ArgumentNullException>(() => new StudioMetadataStore(null!));
            Expect<ArgumentNullException>(() => new SourceExportStore(null!));
            Expect<ArgumentOutOfRangeException>(() => new PatchDiagnosticDto("bad-location", responseLine: 0));
            Expect<ArgumentOutOfRangeException>(() => new PatchDiagnosticDto("bad-range", sourceLine: 5, sourceEndLine: 4));

            Check(TextPatcher.ApplyAider("b\nb\n", block.Hunks[0], "a.js", 1) == "B\nb\n", "Aider replaces the first exact occurrence");
            Check(TextPatcher.ApplyAider(" b\n", block.Hunks[0], "a.js", 1) == " B\n", "Aider applies a uniform leading-indent correction");

            var missing = Rejected(() => AiderParser.Parse("a.js\n<<<<<<< SEARCH\na\n>>>>>>> REPLACE\n"));

            Check(missing.Diagnostic.ResponseLine == 2 && missing.Diagnostic.Code == "incomplete-block", "Incomplete SEARCH reports its actual opening, not an invented detection row");

            var noPrefix = Rejected(() => V4aParser.Parse(v4a.Replace("-b", "wrong")));

            Check(noPrefix.Diagnostic.ResponseLine == 4, "V4A reports offending prefix line");
            Check(noPrefix.Message.Contains("wrong"), "Syntax quotes offending patch line");

            var summary = V4aParser.Parse(v4a + "GAMESTUDIO_DIFF_SUMMARY: Change b.\n");

            Check(summary.Summary == "Change b.", "History summary retained");
            Check(V4aParser.Parse(v4a + "GAMESTUDIO_DIFF_SUMMARY:\n").Summary == "Source update", "Empty summary does not reject");
            Check(V4aParser.Parse(v4a).Summary == "Source update", "Absent summary does not reject");

            var many = "*** Begin Patch\n" + string.Concat(Enumerable.Range(0, 4097).Select(i => "*** Delete File: x" + i + ".js\n")) + "*** End Patch\n";
            var limit = Rejected(() => V4aParser.Parse(many));

            Check(limit.Diagnostic.ResponseLine == 4098, "Operation limit reports exceeding header");
            Check(PatchParser.ResponseBody("GAMESTUDIO_DIFF_BEGIN:diff-a\n" + v4a + "GAMESTUDIO_DIFF_END:diff-a\n") == v4a, "Response exact bookends");
            Rejected(() => PatchParser.ResponseBody("GAMESTUDIO_DIFF_BEGIN:diff-a\n" + v4a + "GAMESTUDIO_DIFF_END:diff-b\n"));
        }

        internal static void Check(bool value, string message)
        {
            if (value == false)
                throw new InvalidOperationException(
                    "FAIL " + message);

            _checks++;
        }

        internal static PatchRejectedException Rejected(Action action)
        {
            try
            {
                action();
            }
            catch (PatchRejectedException error)
            {
                _checks++;

                return error;
            }

            throw new InvalidOperationException(
                "Expected rejection.");
        }

        internal static void Expect<T>(Action action) where T : Exception
        {
            try
            {
                action();
            }
            catch (T)
            {
                _checks++;

                return;
            }

            throw new InvalidOperationException(
                "Expected " + typeof(T).Name);
        }
    }
}

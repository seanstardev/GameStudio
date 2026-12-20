using System;
using System.IO;

namespace GameStudio.History.Test
{
    /// <summary>Runs journal verification under a caller-supplied output directory.</summary>
    internal static class Program
    {
        private static void Main(string[] args)
        {
            if (args.Length == 3 && args[0] == "--metadata-audit")
            {
                MetadataAuditChecks.Run(args[1], args[2]);

                return;
            }
            if (args.Length == 3 && args[0] == "--metadata-compat")
            {
                var evidence = Path.Combine(Path.GetFullPath(args[2]), "compat-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(evidence);
                MetadataCompatibilityChecks.Run(evidence, args[1]);
                Console.WriteLine("PASS " + TestAssert.Count + " optional-metadata compatibility checks. " + evidence);

                return;
            }
            if (args.Length != 1)
                throw new ArgumentException(
                    "Supply an output directory or use --metadata-audit or --metadata-compat with input and output paths.", nameof(args));

            var root = Path.Combine(Path.GetFullPath(args[0]), "run-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            RecordChecks.Run();
            MetadataCompatibilityChecks.Run(root);
            InitializationChecks.Run(root);
            SessionChecks.Run(root);
            IndexReadChecks.Run(root);
            AdvancedChecks.Run(root);
            StagedCommitChecks.Run(root);
            LocalTransitionChecks.Run(root);
            CommitPlanChecks.Run(root);
            HistoryReadChecks.Run(root);
            RecoveryChecks.Run(root);
            PendingCorruptionChecks.Run(root);
            RangeRecoveryChecks.Run(root);
            FolderChecks.Run(root);
            AbandonedRedoChecks.Run(root);

            File.WriteAllText(Path.Combine(root, "verification.json"), "{\"checks\":" + TestAssert.Count + ",\"passed\":true}");
            Console.WriteLine("PASS " + TestAssert.Count + " checks. " + root);
        }
    }
}

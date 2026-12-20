using System;
using System.IO;
using System.Threading.Tasks;
using System.Xml;
using System.Xml.Linq;

namespace GameStudio.App
{
    /// <summary>Runs native service checks in an isolated fixture and reports the fixture path on failure.</summary>
    internal static class Program
    {
        public static async Task Main(string[] args)
        {
            GameStudio.Engine.ContainerCodec.Bridge = GameStudio.Engine.TestUserPlanner.Instance;

            StudioRuntime.Configure(new[] { "--authoring" });

            var root = Path.Combine(AppContext.BaseDirectory, "fixture-" + Guid.NewGuid());
            var project = Path.Combine(root, "Game & Studio");
            Directory.CreateDirectory(project);
            NativeProjectFixture.Directories(project);
            File.WriteAllText(Path.Combine(project, "Data", "index.html"), "first snapshot");
            File.WriteAllText(Path.Combine(project, "game.html"), "first snapshot");

            var failed = false;

            try
            {
                if (args.Length == 0 || args is ["--long-paths"])
                {
                    await LongPathTests.RunAsync(root);
                    if (args.Length != 0)
                        return;
                }
                if (args.Length == 1 && args[0] == "--multipart")
                {
                    await MultipartUploadTests.RunAsync(root);

                    return;
                }

                if (args.Length == 1 && args[0] == "--patch-observation")
                {
                    await PersistentListeningTests.RunObservationChecksAsync(root);

                    return;
                }

                if (args.Length == 1 && args[0] == "--explicit-format")
                {
                    ExplicitFormatTests.Run(root);

                    await FaultFormatTests.RunAsync(root);
                    AiderContractTests.Run(root);

                    return;
                }

                if (args.Length == 1 && args[0] == "--creation")
                {
                    CreationPacketChecks.Run(root);

                    return;
                }
                if (args.Length == 1 && args[0] == "--text-encoding")
                {
                    TextEncodingTests.Run(Directory.GetCurrentDirectory());

                    return;
                }

                if (args.Length == 1 && args[0] == "--fault-format")
                {
                    await FaultFormatTests.RunAsync(root);

                    await StagedUpdateTests.RunAsync(root);

                    ActivityFeedbackTests.Run(root);

                    return;
                }

                if (args.Length == 3 && args[0] == "--user-save-benchmark")
                {
                    await UserSaveBenchmark.RunAsync(root, args[1], args[2]);

                    return;
                }

                if (args.Length == 1 && args[0] == "--data-user-permissions")
                {
                    await DataUserPermissionTests.RunAsync(root);

                    return;
                }

                if (args.Length == 2 && args[0] == "--instruction-previews")
                {
                    InstructionPreviewTests.Run(root, args[1]);

                    return;
                }
                if (Array.IndexOf(args, "--staged-updates") >= 0)
                {
                    await StagedUpdateTests.RunAsync(root);

                    return;
                }
                if (args.Length == 3 && args[0] == "--save-profile")
                {
                    await SaveLatencyChecks.ProfileAsync(root, args[1], args[2]);

                    return;
                }
                if (args.Length == 3 && args[0] == "--save-benchmark")
                {
                    await SaveLatencyChecks.MeasureAsync(root, args[1], args[2]);

                    return;
                }
                if (Array.IndexOf(args, "--save-follow-up") >= 0)
                {
                    await SaveFollowUpTests.RunAsync(root);

                    return;
                }
                if (Array.IndexOf(args, "--aider-contract") >= 0)
                {
                    AiderContractTests.Run(root);

                    return;
                }
                if (Array.IndexOf(args, "--script-reader") >= 0)
                {
                    await BrowserScriptReaderTests.RunAsync();

                    return;
                }
                if (Array.IndexOf(args, "--error-reporting") >= 0)
                {
                    await ErrorReportingTests.RunAsync(root);

                    return;
                }
                if (Array.IndexOf(args, "--ignored-downloads") >= 0)
                {
                    await IgnoredDownloadTests.RunAsync(root);

                    return;
                }
                if (Array.IndexOf(args, "--native-services") >= 0)
                {
                    WorkspaceTests.Run(root);
                    await StorageTests.RunAsync(root);

                    await SaveFollowUpTests.RunAsync(root);

                    await HistoryCacheTests.RunAsync(root);

                    await ProjectResponsivenessTests.RunAsync(root);

                    await ProjectStudioStateTests.RunAsync(root);
                    SourceCachePublicationTests.Run(root);

                    return;
                }
                if (Array.IndexOf(args, "--progress") >= 0)
                {
                    for (var index = 0; index < 5; index++)
                    {
                        var fixture = Path.Combine(root, "progress-" + index);
                        Directory.CreateDirectory(fixture);
                        await DiffWatchProgressTests.RunAsync(fixture);
                    }

                    return;
                }
                if (Array.IndexOf(args, "--native-engine-current") >= 0)
                {
                    await NativeEngineCurrentTests.RunAsync(root);

                    return;
                }
                if (Array.IndexOf(args, "--agent-catalog") >= 0)
                {
                    ExplicitFormatTests.Run(root);

                    AgentCatalogTests.Run();

                    return;
                }

                if (Array.IndexOf(args, "--rejected-patches") >= 0)
                {
                    await RejectedPatchEvidenceTests.RunAsync(root);

                    return;
                }

                if (Array.IndexOf(args, "--phrase-book") >= 0)
                {
                    await PhraseBookTests.RunAsync(root);

                    return;
                }

                if (Array.IndexOf(args, "--source-attachments") >= 0)
                {
                    SourceAttachmentTests.Run(root);

                    return;
                }

                if (Array.IndexOf(args, "--studio-state") >= 0)
                {
                    await ProjectStudioStateTests.RunAsync(root);

                    return;
                }

                if (Array.IndexOf(args, "--listening") >= 0)
                {
                    await EditWorkflowTests.RunAsync(root);

                    return;
                }

                if (Array.IndexOf(args, "--publishing") >= 0)
                {
                    await PublishingTests.RunAsync(root);
                    return;
                }

                await PublishingTests.RunAsync(root);

                if (Array.IndexOf(args, "--linked-diffs") >= 0)
                {
                    await DiffLinkTests.RunAsync();
                    return;
                }
                if (Array.IndexOf(args, "--agent-availability") >= 0)
                {
                    await AgentAvailabilityTests.RunAsync(root);
                    return;
                }
                if (Array.IndexOf(args, "--prompt-library") >= 0)
                {
                    await PromptLibraryTests.RunAsync(root);
                    return;
                }

                TextEncodingTests.Run(Directory.GetCurrentDirectory());

                await DiffLinkTests.RunAsync();

                await ErrorReportingTests.RunAsync(root);

                await IgnoredDownloadTests.RunAsync(root);

                RejectedFaultNoticeTests.Run();

                await ProjectResponsivenessTests.RunAsync(root);
                if (Array.IndexOf(args, "--responsiveness") >= 0)
                    return;

                var settings = new AppSettings(root);
                settings.SaveTheme("Default");

                var xml = XDocument.Load(Path.Combine(root, "settings.xml"));
                Check(xml.Root?.Element("GameStudioFolder") == null, "Settings no longer retain a competing root selector");

                File.WriteAllText(Path.Combine(root, "settings.xml"), "<!DOCTYPE x [<!ENTITY e SYSTEM 'file:///x'>]><x>&e;</x>");

                try
                {
                    settings.LoadTheme();
                    throw new InvalidOperationException(
                        "Unsafe XML was accepted");
                }
                catch (XmlException)
                {
                    Console.WriteLine("PASS XML external entities rejected");
                }

                var content = await StudioContent.CreateAsync(project);
                Check(System.Text.Encoding.UTF8.GetString(await content.ReadAsync()) == "first snapshot", "Original local HTML read");
                File.WriteAllText(Path.Combine(project, "Data", "index.html"), "updated snapshot");
                Check(System.Text.Encoding.UTF8.GetString(await content.ReadAsync()) == "updated snapshot", "Reload reads current local bytes");
                Check(content.IndexUri.Scheme == "https" && content.IndexUri.IsLoopback == false && content.IndexUri.IsDefaultPort,
                    "Local content has a private HTTPS origin and no loopback listener");
                Check(BrowserSourcePolicy.IsStudioSource(content.IndexUri, new Uri(content.IndexUri, "/settings.xml").AbsoluteUri) == false,
                    "Other workspace files cannot be admitted as local wrapper content");

                await HandoffTests.RunAsync(root, project);

                await EditWorkflowTests.RunAsync(root);

                await SaveFollowUpTests.RunAsync(root);

                await HistoryCacheTests.RunAsync(root);

                await BrowserScriptReaderTests.RunAsync();

                await BrowserPostingTransportTests.RunAsync();

                WorkspaceTests.Run(root);
                await StorageTests.RunAsync(root);

                await PromptLibraryTests.RunAsync(root);

                await AgentAvailabilityTests.RunAsync(root);
            }
            catch
            {
                failed = true;
                Console.WriteLine("FAIL Fixture retained for diagnosis: " + root);
                throw;
            }
            finally
            {
                if (failed == false)
                    Directory.Delete(root, true);
            }
        }

        private static void Check(bool condition, string name)
        {
            if (condition == false)
                throw new InvalidOperationException(name);

            Console.WriteLine("PASS " + name);
        }
    }
}

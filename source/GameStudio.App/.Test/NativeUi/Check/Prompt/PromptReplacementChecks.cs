using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.VisualTree;
using Microsoft.Web.WebView2.Core;

namespace GameStudio.App.NativeUiTests
{
    internal static class PromptReplacementChecks
    {
        public static void Run()
        {
            var browser = (Control)Program.Create("BrowserView", "PromptReplaceFixture-" + Guid.NewGuid().ToString("N"));
            var address = new Uri("https://prompt-replacement.invalid/chat");
            browser.GetType().GetMethod("ConfigureAiOrigins")!.Invoke(browser, new object[] { address, address });
            var window = new Window { Width = 780, Height = 550, Content = browser, Position = new PixelPoint(-2900, 30), ShowActivated = true };
            var folder = Path.Combine(AppContext.BaseDirectory, "prompt-attachment-" + Guid.NewGuid().ToString("N"));
            FixtureFolders.Directories(folder);
            Directory.CreateDirectory(folder);
            var file = Path.Combine(folder, "fixture.txt");
            File.WriteAllText(file, "Owned attachment fixture.");
            window.Show();
            window.Activate();

            try
            {
                for (var attempt = 0; attempt < 200 && Program.Field(browser, "_controller") == null; attempt++)
                    Program.Pump(Task.Delay(50));

                var controller = Program.Field(browser, "_controller") as CoreWebView2Controller
                    ?? throw new InvalidOperationException("Private browser did not initialize.");

                var core = controller.CoreWebView2;
                core.AddWebResourceRequestedFilter("https://prompt-replacement.invalid/*", CoreWebView2WebResourceContext.All);

                core.WebResourceRequested += (_, args) =>
                {
                    const string html = "<!doctype html><style>body{margin:24px}textarea,input,[contenteditable]{display:block;width:600px;min-height:90px;margin:12px 0}</style><p id='transcript'>Earlier conversation</p><div id='attachment'>No attachment</div><textarea id='editor'>old web draft</textarea><script>window.uploads=[];window.inputEvents=0;document.addEventListener('input',()=>window.inputEvents++);for(const type of ['dragenter','dragover'])document.addEventListener(type,e=>e.preventDefault());document.addEventListener('drop',e=>{e.preventDefault();window.uploads=Array.from(e.dataTransfer.files,f=>f.name);document.getElementById('attachment').textContent=window.uploads.join(',');});</script>";
                    args.Response = core.Environment.CreateWebResourceResponse(new MemoryStream(Encoding.UTF8.GetBytes(html)), 200, "OK", "Content-Type: text/html; charset=utf-8");
                };

                browser.GetType().GetMethod("Navigate")!.Invoke(browser, new object[] { address });
                var ready = false;
                for (var attempt = 0; attempt < 200 && ready == false; attempt++)
                {
                    var read = core.ExecuteScriptAsync("document.querySelector('#editor')?.value==='old web draft'");
                    Program.Pump(read);
                    ready = read.Result == "true";
                    if (ready == false)
                        Program.Pump(Task.Delay(25));
                }
                Require(ready && core.Settings.IsWebMessageEnabled == false, "Owned composer fixture is ready without any provider bridge");

                var target = Locate();
                Require(Text("editor.value") == "old web draft" && Read("window.inputEvents") == "0", "Detection preserves the existing chat draft");
                var rejected = PostFiles(Array.Empty<string>(), target);

                try
                {
                    Program.Pump(rejected);
                }
                catch (Exception) when (rejected.IsFaulted)
                {
                }
                Require(rejected.IsFaulted && Text("editor.value") == "old web draft", "Rejected attachment handoff preserves the existing chat draft");
                var preparing = (Task)browser.GetType().GetMethod("BeginFilePreparationAsync")!.Invoke(browser, null)!;
                Program.Pump(preparing);
                var preparationPopup = (Popup)Program.Field(browser, "_uploadProgress");
                Require(preparationPopup.IsOpen && Read("window.uploads.length") == "0", "Preparation displays feedback before any files are sent");
                Require(preparationPopup.Child!.GetVisualDescendants().OfType<TextBlock>().Any(text => text.Text == "Preparing attachments…"),
                    "Preparation feedback explains its operation");

                using (var image = new Avalonia.Media.Imaging.RenderTargetBitmap(new PixelSize(250, 42)))
                {
                    image.Render(preparationPopup.Child!);
                    image.Save(Path.Combine(AppContext.BaseDirectory, "posting-feedback.png"));
                }

                var preparationSpinner = preparationPopup.Child!.GetVisualDescendants().OfType<Control>().Single(control => control.GetType().Name == "OverlaySpinnerView");
                var preparationHandler = Program.Field(preparationSpinner, "_handler");
                var rotationBefore = (double)Program.Field(preparationHandler, "_rotation");
                Require(rotationBefore > 0, "Preparation waits for a drawn spinner frame before allowing file work");
                System.Threading.Thread.Sleep(140);
                Require((double)Program.Field(preparationHandler, "_rotation") != rotationBefore, "Preparation spinner keeps animating while the UI thread is deliberately busy before file transport");
                browser.GetType().GetMethod("EndFilePreparation")!.Invoke(browser, null);
                Require(preparationPopup.IsOpen == false, "Ending preparation releases its progress popup");
                browser.IsVisible = false;
                browser.IsVisible = true;
                browser.GetType().GetMethod("SetAgentWorking")!.Invoke(browser, new object[] { true });
                Program.Pump(Task.Delay(40));
                Require(preparationPopup.IsOpen == false, "Agent work and visibility changes never reopen idle upload feedback");
                browser.GetType().GetMethod("SetAgentWorking")!.Invoke(browser, new object[] { false });
                var handoff = PostFiles(new[] { file }, target);
                var indicator = (Popup)Program.Field(browser, "_uploadProgress");
                Require(indicator.IsOpen && indicator.IsHitTestVisible == false, "File handoff displays a non-intercepting progress indicator");
                Require(indicator.Child!.GetVisualDescendants().OfType<TextBlock>().Any(text => text.Text == "Attaching files to chat…"),
                    "File handoff feedback identifies attachment work");
                Program.Pump(handoff);
                Require(indicator.IsOpen == false, "The progress indicator closes after Chromium acknowledges the drop");
                Require(Read("window.uploads.length") == "1" && Text("editor.value") == "old web draft", "Successful attachment-only handoff preserves the existing chat text");
                var resourceFiles = new string[5];
                for (var fileIndex = 0; fileIndex < resourceFiles.Length; fileIndex++)
                {
                    resourceFiles[fileIndex] = Path.Combine(folder, "resource-" + fileIndex + ".txt");
                    File.WriteAllText(resourceFiles[fileIndex], "Resource fixture " + fileIndex);
                }
                Program.Pump(PostFiles(resourceFiles, target));
                Require(Read("window.uploads.length") == "5", "Resource bundles can attach more than the retired four-file limit");
                var screenshot = Path.Combine(folder, "screenshot.png");
                File.WriteAllBytes(screenshot, Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+aX1cAAAAASUVORK5CYII="));
                Program.Pump(PostFiles(new[] { file, resourceFiles[0], screenshot }, target));
                Require(Text("JSON.stringify(window.uploads)") == "[\"fixture.txt\",\"resource-0.txt\",\"screenshot.png\"]"
                    && Text("editor.value") == "old web draft",
                    "A mixed two-text-file and screenshot drop delivers all three filenames without changing the draft");
                Program.Pump(PostFiles(new[] { file }, target));

                const string prompt = "Studio prompt: replace exactly\nSecond line — 你好 <&>";
                Require(Replace(prompt, target, true), "Studio prompt insertion succeeds after the attachment handoff");
                Require(Text("editor.value") == prompt && Read("window.inputEvents") != "0", "Native Chromium replaces the complete draft without an append prefix");
                Require(Text("document.querySelector('#transcript').textContent") == "Earlier conversation"
                    && Text("document.querySelector('#attachment').textContent") == "fixture.txt", "Replacement preserves conversation and attached-file UI outside the editor");

                // A multiline native insertion may create several browser undo units.
                for (var undo = 0; undo < 8 && Text("editor.value") != "old web draft"; undo++)
                {
                    Key("rawKeyDown", 2);
                    Key("keyUp", 0);
                }
                Require(Text("editor.value") == "old web draft", "Native Undo recovers the web draft replaced by the Studio prompt");

                Setup("<textarea id='editor'>Old fault draft</textarea>");
                const string faultText = "Patch rejected: copy the complete source line.\nReturn one complete patch.";

                Script("window.insertions=0;editor.addEventListener('input',()=>{if(editor.value!==" + JsonSerializer.Serialize(faultText)
                    + ")return;window.insertions++;const text=editor.value;editor.value='';setTimeout(()=>editor.value=text,350);});");

                var faultPost = ReplaceTask(faultText, Locate());

                Require(indicator.IsOpen && indicator.IsHitTestVisible == false, "Fault text insertion shows the existing bottom-centre progress indicator");
                Program.Pump(faultPost);
                Require(faultPost.Result && indicator.IsOpen == false && Read("window.insertions") == "1",
                    "Native input acknowledgement closes progress while the framework is still updating its editor");
                Program.Pump(Task.Delay(400));
                Require(Text("editor.value") == faultText, "Delayed framework rendering does not trigger another insertion");

                Setup("<textarea id='editor'>Immediately consumed draft</textarea>");
                Script("window.insertions=0;editor.addEventListener('input',()=>{window.insertions++;editor.value='';history.pushState({},'', '/conversation/accepted');});");
                var consumed = ReplaceTask("This must not be retried automatically", Locate());
                Program.Pump(consumed, 5);
                Require(consumed.Result && indicator.IsOpen == false && Read("window.insertions") == "1"
                    && Text("editor.value") == "" && Text("location.pathname") == "/conversation/accepted",
                    "Immediately consumed text and conversation-route changes cannot cause a stale confirmation fault or repeat insertion");
                Setup("<textarea id='editor'>Multiline draft</textarea>");
                Require(Replace("First fault line\nSecond fault line", Locate())
                    && Text("editor.value") == "First fault line\nSecond fault line", "Textarea receipt confirms all fault lines");

                Setup("<div id='editor' contenteditable='true'>Multiline draft</div>");
                Require(Replace("First fault line\nSecond fault line", Locate()), "Contenteditable receipt handles actual block/line-break markup");

                Setup("<input id='editor' value='partial input'>");
                Require(Replace("Input replacement", Locate()) && Text("editor.value") == "Input replacement", "Text inputs replace their selected draft exactly");
                Setup("<div id='editor' contenteditable='true'><p>old <b>rich draft</b></p></div>");
                Require(Replace("Rich replacement <&>", Locate()) && Text("editor.textContent") == "Rich replacement <&>", "Rich contenteditable replacement uses native editing rather than HTML assignment");
                VerifyScreenshotLast();
                Setup("<section id='shadow'></section>");
                Script("shadow.attachShadow({mode:'open'}).innerHTML='<div id=\"editor\" contenteditable=\"true\" style=\"display:block;width:500px;height:100px\">Shadow draft</div>'");
                Require(Replace("Shadow replacement", Locate()) && Text("shadow.shadowRoot.querySelector('#editor').textContent") == "Shadow replacement", "Open shadow-root composer text is replaced within its own selection");

                Setup("<textarea id='other'>Keep this draft</textarea><textarea id='editor'>Replace this draft</textarea>");
                Script("editor.focus()");
                Require(Replace("Focused replacement", Locate()) && Text("editor.value") == "Focused replacement" && Text("other.value") == "Keep this draft", "Only the deliberately focused editor is replaced when multiple editors exist");
                Setup("<textarea id='first'>First draft</textarea><textarea id='second'>Second draft</textarea>");
                Require(Replace("Must not insert", new Point(0.001, 0.001)) == false && Text("first.value") == "First draft" && Text("second.value") == "Second draft", "Ambiguous insertion leaves both drafts unchanged");

                Setup("<div style='position:absolute;inset:0 auto auto 0;opacity:0;pointer-events:none'><input id='title' value='Conversation title'></div><div style='display:none'><textarea>Hidden fallback</textarea></div><div id='editor' contenteditable='true' role='textbox'>Visible chat draft</div>");
                var legacyProbe = Probe(false);

                Require(legacyProbe.GetProperty("found").GetBoolean() == false
                    && legacyProbe.GetProperty("diagnostic").GetProperty("candidates").GetInt32() == 2,
                    "Switch-off candidate selection retains the former ambiguity with an invisible title input");
                var switches = browser.GetType().Assembly.GetType("GameStudio.App.DevelopmentSwitches")!;

                var expectedPointerFiltering = Array.IndexOf(Environment.GetCommandLineArgs(), "--expect-pointer-off") < 0;

                Require(Equals(switches.GetField("RequireUsablePromptCandidates")!.GetRawConstantValue(), expectedPointerFiltering)
                    && browser.GetType().GetField("DisableWebViewsForTesting") == null,
                    "The prompt experiment matches the expected compiled switch and existing browser isolation has one central declaration");
                if (expectedPointerFiltering)
                {
                    var detected = Locate();

                    Require(Read("document.activeElement===editor") == "true" && Text("editor.textContent") == "Visible chat draft"
                        && Text("title.value") == "Conversation title" && Read("window.inputEvents") == "0",
                        "Production targeting ignores the untouchable title field and selects the visible editor without changing either draft");
                    Require(detected.X > 0 && detected.Y > 0, "The selected chat editor supplies an exposed drop point");
                }
                else
                {
                    var legacyTarget = (Task)browser.GetType().GetMethod("FindPostTargetAsync")!.Invoke(browser, null)!;

                    Program.Pump(legacyTarget);
                    Require(legacyTarget.IsCompletedSuccessfully && HasTarget(legacyTarget) == false && Diagnostic(legacyTarget).Contains("ambiguous-editors", StringComparison.Ordinal)
                        && Text("editor.textContent") == "Visible chat draft" && Text("title.value") == "Conversation title",
                        "Turning off the one compiled constant restores production candidate ambiguity without changing either draft");
                }

                Setup("<textarea id='editor'>Covered candidate</textarea><div style='position:fixed;inset:0;background:#aaa'></div>");
                var blockedProbe = Probe(true);

                Require(blockedProbe.GetProperty("found").GetBoolean() == false
                    && blockedProbe.GetProperty("diagnostic").GetProperty("reason").GetString() == "no-exposed-editor-candidate"
                    && blockedProbe.GetProperty("diagnostic").GetProperty("unfilteredCandidates").GetInt32() == 1
                    && blockedProbe.GetProperty("diagnostic").GetProperty("candidates").GetInt32() == 0
                    && Read("document.activeElement===editor") == "false",
                    "Candidate filtering logs why its only editor was excluded without focusing the covered field");

                Setup("<textarea id='editor' style='height:240px'>Retained after Project upload</textarea><div style='position:fixed;left:140px;top:110px;width:280px;height:90px;background:#aaa'>Attachment overlay</div>");
                Script("editor.focus()");
                var exposed = Locate();

                Program.Pump(PostFiles(new[] { file }, exposed));
                Require(Read("window.uploads.length") == "1" && Text("editor.value") == "Retained after Project upload",
                    "A covered centre still permits attachment posting at another exposed editor point without replacing its text");

                Setup("<textarea id='editor' style='height:240px'>Fully covered draft</textarea><img style='position:fixed;inset:0;width:100%;height:100%;background:#aaa'>");
                Script("editor.focus();window.probeTicks=0;window.probeTimer=setInterval(()=>probeTicks++,0)");
                var heartbeatTicks = 0;
                var heartbeat = new Avalonia.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1) };
                heartbeat.Tick += (_, _) => heartbeatTicks++;
                heartbeat.Start();
                var clock = System.Diagnostics.Stopwatch.StartNew();
                var covered = (Task)browser.GetType().GetMethod("FindPostTargetAsync")!.Invoke(browser, null)!;

                Program.Pump(covered);
                heartbeat.Stop();
                Console.WriteLine("Covered lookup elapsed ms: " + clock.Elapsed.TotalMilliseconds + "; native heartbeat ticks: " + heartbeatTicks);
                Require(heartbeatTicks > 0, "Native UI continues dispatching while a covered-input lookup yields");
                Require(covered.IsCompletedSuccessfully && HasTarget(covered) == false && Diagnostic(covered).Contains("no-exposed-drop-point-on-16px-grid", StringComparison.Ordinal)
                    && Diagnostic(covered).Contains("pointsTested", StringComparison.Ordinal) && int.Parse(Read("window.probeTicks")) > 0,
                    "Fully covered editor reports the obstruction and point count, yields to page work and leaves the draft intact");
                Require(Message(covered).Contains("exposed place", StringComparison.Ordinal)
                    && Diagnostic(covered).Contains("Fully covered draft", StringComparison.Ordinal) == false,
                    "Obstruction warning explains the drop-point problem and diagnostics never include the draft text");
                Script("clearInterval(window.probeTimer)");
                Require(Text("editor.value") == "Fully covered draft", "Failed targeting does not mutate an existing draft");

                Setup("<textarea id='first'>First</textarea><textarea id='second'>Second</textarea>");
                var ambiguous = (Task)browser.GetType().GetMethod("FindPostTargetAsync")!.Invoke(browser, null)!;

                Program.Pump(ambiguous);
                Require(ambiguous.IsCompletedSuccessfully && HasTarget(ambiguous) == false && Diagnostic(ambiguous).Contains("ambiguous-editors", StringComparison.Ordinal),
                    "Multiple unfocused editors report ambiguity rather than an obstruction");

                Setup("<p>No input here</p>");
                var absent = (Task)browser.GetType().GetMethod("FindPostTargetAsync")!.Invoke(browser, null)!;

                Program.Pump(absent);
                Require(absent.IsCompletedSuccessfully && HasTarget(absent) == false && Diagnostic(absent).Contains("no-editable-field", StringComparison.Ordinal),
                    "A page without an editor reports no editable field");

                Setup("<textarea id='editor'>Guarded draft</textarea>");
                var invalid = ReplaceTask("Must not insert", new Point(double.NaN, 0));

                try
                {
                    Program.Pump(invalid);
                }
                catch (Exception) when (invalid.IsFaulted)
                {
                }
                Require(invalid.IsFaulted && Text("editor.value") == "Guarded draft", "Invalid target coordinates cannot select or replace a draft");
                Program.Pump((Task)browser.GetType().GetMethod("BeginFilePreparationAsync")!.Invoke(browser, null)!);
                browser.GetType().GetMethod("Navigate")!.Invoke(browser, new object[] { new Uri(address, "/new-page") });
                for (var attempt = 0; attempt < 100 && Read("document.querySelector('#editor')?.value") != "\"old web draft\""; attempt++)
                    Program.Pump(Task.Delay(30));
                Program.Pump(Task.Delay(80));
                Require(indicator.IsOpen == false, "Navigation releases the old page's posting feedback");
                browser.IsVisible = false;
                browser.IsVisible = true;
                Require(indicator.IsOpen == false, "Visibility changes cannot resurrect a prior navigation's posting feedback");
                browser.GetType().GetMethod("EndFilePreparation")!.Invoke(browser, null);
                Program.Pump((Task)browser.GetType().GetMethod("BeginFilePreparationAsync")!.Invoke(browser, null)!);
                Require(indicator.IsOpen, "Preparation feedback is visible before browser shutdown");
                browser.GetType().GetMethod("CloseBrowser")!.Invoke(browser, null);
                Require(indicator.IsOpen == false, "Closing a browser releases its progress popup even during preparation");
                browser.GetType().GetMethod("EndFilePreparation")!.Invoke(browser, null);
                Console.WriteLine("PASS Native prompt replacement, handoff ordering, editor isolation, shadow DOM, failure preservation and Undo.");

                JsonElement Probe(bool enabled)
                {
                    var script = (string)browser.GetType().Assembly.GetType("GameStudio.App.ComposerFocusScript")!
                        .GetField("FocusComposer")!.GetRawConstantValue()!;

                    var expression = "(" + script + ")(" + JsonSerializer.Serialize(new { mode = "locate", requireUsableCandidates = enabled }) + ")";

                    var task = core.CallDevToolsProtocolMethodAsync("Runtime.evaluate",
                        JsonSerializer.Serialize(new { expression, awaitPromise = true, returnByValue = true }));

                    Program.Pump(task);
                    using var document = JsonDocument.Parse(task.Result);

                    return document.RootElement.GetProperty("result").GetProperty("value").Clone();
                }

                object TargetResult(Task task)
                    => task.GetType().GetProperty("Result")!.GetValue(task)!;

                bool HasTarget(Task task)
                    => TargetResult(task).GetType().GetProperty("Target")!.GetValue(TargetResult(task)) is Point;

                string Diagnostic(Task task)
                    => (string)TargetResult(task).GetType().GetProperty("Diagnostic")!.GetValue(TargetResult(task))!;

                string Message(Task task)
                    => (string)TargetResult(task).GetType().GetProperty("Message")!.GetValue(TargetResult(task))!;

                Point Locate()
                {
                    var task = (Task)browser.GetType().GetMethod("FindPostTargetAsync")!.Invoke(browser, null)!;
                    Program.Pump(task);

                    return (Point)TargetResult(task).GetType().GetProperty("Target")!.GetValue(TargetResult(task))!;
                }

                void VerifyScreenshotLast()
                {
                    const string text = "Change the layout safely";
                    PrepareRequestPage();
                    Program.Pump(Request(new[] { file, resourceFiles[0], screenshot }, text, screenshot));
                    Require(Text("JSON.stringify(window.requestSteps)") == "[\"files:fixture.txt,resource-0.txt\",\"text\",\"files:screenshot.png\"]",
                        "Shared request posting attaches documents, inserts text, then attaches the screenshot alone");
                    Require(Text("editor.textContent") == text && Read("!!document.querySelector('#requestScreenshot')") == "true",
                        "Inline screenshot survives the final prompt and an editor that moves after insertion");
                    Require(Read("document.querySelector('#shift').getBoundingClientRect().height") == "160",
                        "The final image target is found again after the composer moves");
                    Require(Read("window.sent") == "0", "Staged request posting never presses Send");
                    PrepareRequestPage();
                    Program.Pump(Request(new[] { screenshot }, text, screenshot));
                    Require(Text("JSON.stringify(window.requestSteps)") == "[\"text\",\"files:screenshot.png\"]",
                        "Prompt-only requests also insert text before their screenshot");
                    PrepareRequestPage();
                    Program.Pump(Request(new[] { file }, text, null));
                    Require(Text("JSON.stringify(window.requestSteps)") == "[\"files:fixture.txt\",\"text\"]",
                        "Screenshot-off requests keep document-first posting without an image drop");
                    PrepareRequestPage();
                    Program.Pump(Request(Array.Empty<string>(), text, null));
                    Require(Text("JSON.stringify(window.requestSteps)") == "[\"text\"]", "Text-only requests require no file drop");
                    PrepareRequestPage();
                    Script("editor.addEventListener('drop',()=>editor.remove(),{once:true})");
                    var refused = Request(new[] { file, screenshot }, text, screenshot);
                    Program.Pump(refused);
                    Require(refused.Result == false && Text("JSON.stringify(window.requestSteps)") == "[\"files:fixture.txt\"]",
                        "Failed text insertion does not attempt the screenshot or repeat document posting");
                    PrepareRequestPage();
                    Script("editor.addEventListener('input',()=>editor.remove(),{once:true})");

                    try
                    {
                        Program.Pump(Request(new[] { file, screenshot }, text, screenshot));
                        throw new InvalidOperationException("Missing screenshot target was not reported.");
                    }
                    catch (InvalidOperationException error) when (error.Message.Contains("Use Snap", StringComparison.Ordinal))
                    {
                        Require(error.GetType().Name == "RequestScreenshotException",
                            "Late-image failures are distinguished so a posted request can keep its listener");
                        Require(Text("JSON.stringify(window.requestSteps)") == "[\"files:fixture.txt\",\"text\"]",
                            "Late screenshot failure explains separate Snap recovery without repeating text or documents");
                    }
                    foreach (var partCount in new[] { 16, 32 })
                    {
                        var uploadId = Guid.NewGuid().ToString("N")[..12];
                        var instruction = Path.Combine(folder, $"instruction-{uploadId}.txt");
                        File.WriteAllText(instruction, "Multipart upload fixture instructions.");

                        var multipart = Enumerable.Range(1, partCount).Select(index => Path.Combine(folder,
                            $"project-{uploadId}-" + index.ToString("0000") + "-of-" + partCount.ToString("0000") + ".txt")).ToArray();

                        foreach (var part in multipart)
                            File.WriteAllText(part, "Private multipart fixture.");
                        var documents = new[] { instruction }.Concat(multipart).ToArray();
                        PrepareRequestPage();
                        Program.Pump(Request(documents, text, null));
                        Require(Text("JSON.stringify(window.requestSteps)") == JsonSerializer.Serialize(new[] { "files:" + string.Join(',', documents.Select(Path.GetFileName)), "text" }),
                            "Multipart request preserves all " + documents.Length + " documents and their order above the old sixteen-file limit");
                        Require(Read("window.sent") == "0", "Multipart upload never presses Send");
                        PrepareRequestPage();
                        Program.Pump(Request(documents.Append(screenshot).ToArray(), text, screenshot));
                        Require(Text("JSON.stringify(window.requestSteps)") == JsonSerializer.Serialize(new[] { "files:" + string.Join(',', documents.Select(Path.GetFileName)), "text", "files:screenshot.png" }),
                            "Large multipart request still attaches its screenshot alone after text");
                    }
                    PrepareRequestPage();

                    var maximumRequestFiles = (int)browser.GetType().Assembly.GetType("GameStudio.App.ProjectTransfer")!
                        .GetField("MaximumRequestFiles")!.GetRawConstantValue()!;

                    var excessive = Enumerable.Repeat(file, maximumRequestFiles + 1).ToArray();

                    try
                    {
                        Program.Pump(Request(excessive, text, null));
                        throw new InvalidOperationException(
                            "An over-limit attachment list was accepted.");
                    }
                    catch (ArgumentException)
                    {
                        Require(Read("window.requestSteps.length") == "0", "Finite native request limit still rejects excessive lists before posting");
                    }
                    PrepareRequestPage();
                    var invalid = Request(new[] { file }, text, screenshot);

                    try
                    {
                        Program.Pump(invalid);
                        throw new InvalidOperationException("Invalid screenshot identity was not rejected.");
                    }
                    catch (ArgumentException)
                    {
                        Require(Read("window.requestSteps.length") == "0", "Invalid screenshot metadata fails before posting anything");
                    }

                    void PrepareRequestPage()
                    {
                        Setup("<div id='attachment'></div><div id='shift'></div><div id='editor' contenteditable='true'>Old draft</div>");
                        Script("window.requestSteps=[];window.sent=0;editor.addEventListener('input',()=>{requestSteps.push('text');"
                            + "editor.querySelectorAll('img').forEach(image=>image.remove());shift.style.height='160px';});"
                            + "editor.addEventListener('dragenter',event=>event.preventDefault());editor.addEventListener('dragover',event=>event.preventDefault());"
                            + "editor.addEventListener('drop',event=>{event.preventDefault();const names=Array.from(event.dataTransfer.files,file=>file.name);"
                            + "requestSteps.push('files:'+names.join(','));if(names.includes('screenshot.png')){const image=document.createElement('img');"
                            + "image.id='requestScreenshot';image.width=20;image.height=20;editor.append(image);}});");
                    }

                    Task<bool> Request(string[] paths, string message, string? image)
                        => (Task<bool>)browser.GetType().GetMethod("PostRequestAsync")!.Invoke(browser, new object?[] { paths, message, Locate(), image })!;
                }

                Task PostFiles(string[] paths, Point point)
                    => (Task)browser.GetType().GetMethod("PostFilesAsync")!.Invoke(browser, new object[] { paths, point })!;

                Task<bool> ReplaceTask(string text, Point point)
                    => (Task<bool>)browser.GetType().GetMethod("PostStudioPromptAsync")!.Invoke(browser, new object[] { text, point })!;

                bool Replace(string text, Point point, bool verifyProgress = false)
                {
                    var task = ReplaceTask(text, point);
                    if (verifyProgress)
                        Require(indicator.IsOpen && indicator.Child!.GetVisualDescendants().OfType<TextBlock>()
                            .Any(label => label.Text == "Inserting prompt into chat\u2026"),
                            "Prompt insertion feedback ends with the correct Unicode ellipsis");
                    Program.Pump(task);

                    return task.Result;
                }

                string Read(string expression)
                {
                    var task = core.ExecuteScriptAsync(expression);
                    Program.Pump(task);

                    return task.Result;
                }

                string Text(string expression)
                    => JsonSerializer.Deserialize<string>(Read(expression))
                        ?? throw new InvalidOperationException("Expected fixture text was missing.");

                void Script(string expression)
                    => Read(expression);

                void Setup(string markup)
                    => Script("document.body.innerHTML=" + JsonSerializer.Serialize(markup) + ";window.inputEvents=0;");

                void Key(string type, int modifiers)
                {
                    var task = core.CallDevToolsProtocolMethodAsync("Input.dispatchKeyEvent", JsonSerializer.Serialize(new
                    {
                        type, modifiers, key = "z", code = "KeyZ", windowsVirtualKeyCode = 90, nativeVirtualKeyCode = 90
                    }));

                    Program.Pump(task);
                }
            }
            finally
            {
                browser.GetType().GetMethod("CloseBrowser")!.Invoke(browser, null);
                window.Close();
                if (Path.GetFullPath(folder).StartsWith(AppContext.BaseDirectory, StringComparison.OrdinalIgnoreCase) == false)
                    throw new InvalidOperationException("Fixture cleanup escaped its private folder.");
                Directory.Delete(folder, true);
            }
        }

        private static void Require(bool condition, string message)
        {
            if (condition == false)
                throw new InvalidOperationException(message);

            Console.WriteLine("PASS " + message);
        }
    }
}

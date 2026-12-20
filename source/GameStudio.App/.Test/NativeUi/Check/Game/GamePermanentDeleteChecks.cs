using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;

namespace GameStudio.App.NativeUiTests
{
    internal static class GamePermanentDeleteChecks
    {
        internal static void Run()
        {
            var app = Assembly.Load("GameStudio.App");
            var target = Program.Create("ProjectDeletionInfoDto", "Private deletion fixture", new string('a', 64), 1, false, false, false, false);
            var show = app.GetType("GameStudio.App.GameDeleteDialog")!.GetMethod("ShowAsync")!;

            var recycleFailure = (Exception)Activator.CreateInstance(app.GetType("GameStudio.App.GameRecycleFailedException")!,
                BindingFlags.Instance | BindingFlags.NonPublic, null, new object[] { "Recycle Bin unavailable for this location.", new IOException(
                    "Private injected refusal") }, null)!;

            var owner = new Window { Width = 1000, Height = 720, Position = new PixelPoint(-3000, 20), ShowActivated = false };
            owner.Show();
            var recycleCalls = 0;
            var permanentCalls = 0;
            var failPermanent = false;
            var complete = new TaskCompletionSource<bool>();
            Window dialog = null!;

            try
            {
                var pending = Open(new IOException(
                    "The game became busy."));

                Click("DeleteGameNo");
                Program.Pump(pending);
                Require(recycleCalls == 0 && permanentCalls == 0, "Initial cancellation invokes neither deletion route");

                pending = Open(new IOException(
                    "The game became busy."));

                Click("DeleteGameYes");
                Until(() => Find<TextBlock>("DeleteGameError").IsVisible);
                Require(Find<Button>("DeleteGamePermanent").IsVisible == false, "Unverified/busy failures do not offer destructive fallback");
                Click("DeleteGameNo");
                Program.Pump(pending);
                pending = Open(recycleFailure);
                Click("DeleteGameYes");
                Until(() => Find<Button>("DeleteGamePermanent").IsVisible);
                Require(permanentCalls == 0, "Recycle failure explains the option without silently permanently deleting");
                Save("delete-recycle-failed.png");
                Click("DeleteGamePermanent");
                Require(permanentCalls == 0 && Find<Button>("DeleteGameNo").IsDefault
                    && dialog.GetVisualDescendants().OfType<TextBlock>().Any(text => text.Text?.Contains("This cannot be undone.", StringComparison.Ordinal) == true),
                    "Choosing the fallback requires a separate No-default permanent-deletion confirmation");
                Require(dialog.GetVisualDescendants().OfType<TextBlock>().Any(text => text.Text?.Contains("including 1 checkpoint.", StringComparison.Ordinal) == true)
                    && dialog.GetVisualDescendants().OfType<TextBlock>().All(text => text.Text?.Contains("saved progress", StringComparison.Ordinal) != true),
                    "Permanent confirmation includes the actual singular checkpoint and omits absent saved progress");
                Save("delete-permanent-confirm.png");
                Click("DeleteGameNo");
                Program.Pump(pending);
                Require(permanentCalls == 0, "Declining permanent deletion preserves the remaining game");
                pending = Open(recycleFailure);
                Click("DeleteGameYes");
                Until(() => Find<Button>("DeleteGamePermanent").IsVisible);
                Click("DeleteGamePermanent");
                Click("DeleteGamePermanent");
                Until(() => permanentCalls == 1);
                Require(Find<StackPanel>("DeleteGameProgress").IsVisible && Find<Button>("DeleteGameNo").IsEffectivelyEnabled == false,
                    "Explicit permanent acceptance paints spinner/progress and prevents repeat actions");
                Save("delete-permanent-progress.png");
                complete.SetResult(true);
                Program.Pump(pending);
                Require(dialog.IsVisible == false && permanentCalls == 1, "One confirmed permanent operation completes and closes the dialog");
                failPermanent = true;
                pending = Open(recycleFailure);
                Click("DeleteGameYes");
                Until(() => Find<Button>("DeleteGamePermanent").IsVisible);
                Click("DeleteGamePermanent");
                Click("DeleteGamePermanent");
                Until(() => Find<TextBlock>("DeleteGameError").IsVisible);
                Require(permanentCalls == 2 && Find<Button>("DeleteGamePermanent").IsVisible == false
                    && Find<Button>("DeleteGameNo").IsEffectivelyEnabled,
                    "A failed permanent operation reports its error and offers no blind destructive retry");
                Save("delete-permanent-failed.png");
                Click("DeleteGameNo");
                Program.Pump(pending);
            }
            finally
            {
                owner.Close();
            }

            Task Open(Exception failure)
            {
                Func<IProgress<string>, Task> recycle = _ =>
                {
                    recycleCalls++;
                    return Task.FromException(failure);
                };

                Func<IProgress<string>, Task> permanent = progress =>
                {
                    permanentCalls++;
                    progress.Report("Permanently deleting private fixture…");
                    if (failPermanent)
                        return Task.FromException(new IOException("Private permanent deletion failure; some files may already be removed."));
                    return complete.Task;
                };

                var task = (Task)show.Invoke(null, new object[] { owner, target, recycle, permanent })!;
                Until(() => owner.OwnedWindows.Any(item => item.Title == "Delete game?"));
                dialog = owner.OwnedWindows.Single(item => item.Title == "Delete game?");
                dialog.UpdateLayout();
                return task;
            }

            T Find<T>(string id) where T : Control
                => dialog.GetVisualDescendants().OfType<T>().Single(item => AutomationProperties.GetAutomationId(item) == id);

            void Click(string id)
                => Find<Button>(id).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

            void Save(string file)
            {
                dialog.UpdateLayout();
                using var bitmap = new RenderTargetBitmap(new PixelSize((int)dialog.ClientSize.Width, (int)dialog.ClientSize.Height));
                bitmap.Render(dialog);
                bitmap.Save(Path.Combine(AppContext.BaseDirectory, file));
            }
        }

        private static void Until(Func<bool> predicate)
        {
            var deadline = DateTime.UtcNow.AddSeconds(20);
            while (predicate() == false)
            {
                if (DateTime.UtcNow > deadline)
                    throw new TimeoutException(
                        "Permanent deletion UI did not settle.");
                Program.Pump(Task.Delay(20));
            }
        }

        private static void Require(bool passed, string message)
        {
            if (passed == false)
                throw new InvalidOperationException(message);
            Console.WriteLine("PASS " + message);
        }
    }
}

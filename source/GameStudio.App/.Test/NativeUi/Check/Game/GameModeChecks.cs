using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;

namespace GameStudio.App.NativeUiTests
{
    internal sealed class GameModeChecks : IDisposable
    {
        private readonly object _browser;
        private readonly EventInfo _event;
        private readonly Action<string> _handler;
        private readonly List<string> _warnings = new();
        private int _expectedWarnings;

        public GameModeChecks(object browser)
        {
            _browser = browser
                ?? throw new ArgumentNullException(nameof(browser));

            _event = browser.GetType().GetEvent("FailedEvt")
                ?? throw new InvalidOperationException(
                    "Browser failure reporting is unavailable.");

            _handler = message =>
            {
                if (message.Contains("Invalid trusted game mode state", StringComparison.Ordinal))
                    _warnings.Add(message);
            };

            _event.AddEventHandler(browser, _handler);
        }

        public void CheckNoWarnings(string operation)
        {
            Check(_warnings.Count == _expectedWarnings, operation + " emits no spurious trusted-mode warnings");
        }

        public void VerifyProtocol(CoreWebView2 core)
        {
            ArgumentNullException.ThrowIfNull(core);
            var host = (string)Program.Field(_browser, "_wrapperHostSessionId");
            var session = (string)Program.Field(_browser, "_gameStartupSession");
            var version = (long)Program.Field(_browser, "_gameModeVersion") + 1;
            Check(Request(host, session, version, "editor").GetProperty("value").GetProperty("accepted").GetBoolean(),
                "Valid current-session mode reports are accepted");
            Check((bool)Program.Field(_browser, "_gameEditorMode"), "Current-session Editor mode reaches native state");
            Check(Request(host, Guid.NewGuid().ToString(), version + 1000, "published").GetProperty("value").GetProperty("accepted").GetBoolean() == false,
                "A stale session is declined without adopting its mode");
            Check((long)Program.Field(_browser, "_gameModeVersion") == version && (bool)Program.Field(_browser, "_gameEditorMode"),
                "A stale high-version report cannot advance mode version or change Editor state");
            Check(Request(host, session, version, "published").GetProperty("value").GetProperty("accepted").GetBoolean() == false,
                "Duplicate mode versions remain declined");
            Check(Request(host, session, version - 1, "published").GetProperty("value").GetProperty("accepted").GetBoolean() == false,
                "Out-of-order mode versions remain declined");
            CheckNoWarnings("Valid and stale reports");

            Reject("wrong-host", session, version + 1, "published");
            Reject(host, "not-a-session", version + 1, "published");
            Reject(host, null, version + 1, "published");
            Reject(host, session, 0, "published");
            Reject(host, session, version + 1, "unsupported-mode");
            Check((long)Program.Field(_browser, "_gameModeVersion") == version && (bool)Program.Field(_browser, "_gameEditorMode"),
                "Invalid host, session, version and mode payloads leave native state untouched");
            Check(Request(host, session, version + 1, null).GetProperty("value").GetProperty("accepted").GetBoolean()
                && (bool)Program.Field(_browser, "_gameEditorMode") == false,
                "A valid current-session unknown mode still clears Editor state");
            Check(Request(host, session, version + 2, "editor").GetProperty("value").GetProperty("accepted").GetBoolean(),
                "Valid mode reporting continues after rejected input");
            CheckNoWarnings("Protocol validation");

            JsonElement Request(string hostSessionId, string? sessionId, long sentVersion, string? mode)
            {
                var payload = JsonSerializer.Serialize(new { hostSessionId, sessionId, version = sentVersion, mode });

                var reply = core.CallDevToolsProtocolMethodAsync("Runtime.evaluate", JsonSerializer.Serialize(new
                {
                    expression = "window.gameStudioDesktop.request('game-mode-state'," + payload + ")",
                    awaitPromise = true, returnByValue = true
                }));

                Program.Pump(reply);
                using var parsed = JsonDocument.Parse(reply.Result);

                return parsed.RootElement.GetProperty("result").GetProperty("value").Clone();
            }

            void Reject(string hostSessionId, string? sessionId, long sentVersion, string? mode)
            {
                var reply = Request(hostSessionId, sessionId, sentVersion, mode);
                _expectedWarnings++;
                Check(reply.GetProperty("ok").GetBoolean() == false && _warnings.Count == _expectedWarnings,
                    "Malformed or unauthorised mode input retains native fault reporting");
            }
        }

        public void Dispose()
            => _event.RemoveEventHandler(_browser, _handler);

        private static void Check(bool condition, string message)
        {
            if (condition == false)
                throw new InvalidOperationException(message);

            Console.WriteLine("PASS " + message);
        }
    }
}

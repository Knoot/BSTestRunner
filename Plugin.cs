using System;
using System.Diagnostics;
using System.IO;
using IPA;
using UnityEngine;

namespace BSTestRunner
{
    [Plugin(RuntimeOptions.SingleStartInit)]
    public sealed class Plugin
    {
        internal static IPA.Logging.Logger? Log { get; private set; }
        private GameObject? _owner;
        private RunJournal? _journal;

        [Init]
        public void Init(IPA.Logging.Logger logger) => Log = logger;

        [OnStart]
        public void Start()
        {
            try
            {
                string gameRoot = Path.GetDirectoryName(Application.dataPath) ?? Application.dataPath;
                string root = Path.Combine(gameRoot, "UserData", "BSTestRunner");
                string request = Path.Combine(root, "run-once.json");
                if (!File.Exists(request)) return; // No GameObject, coroutine, hooks or files when disarmed.

                string runId;
                using (var process = Process.GetCurrentProcess())
                    runId = DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff") + "-" + process.Id + "-" + Guid.NewGuid().ToString("N");
                string directory = Path.Combine(root, "runs", runId);
                Directory.CreateDirectory(directory);
                string claimed = Path.Combine(directory, "scenario.json");
                // Claim before executing: a crash or invalid configuration must not re-arm the next launch.
                File.Move(request, claimed);
                _journal = new RunJournal(directory);
                _journal.Start();
                Scenario scenario = Scenario.Load(claimed);
                string version = Application.version;
                bool is1408 = version == "1.40.8" || version.StartsWith("1.40.8_", StringComparison.Ordinal);
                bool is1441 = version == "1.44.1" || version.StartsWith("1.44.1_", StringComparison.Ordinal);
                if (!is1408 && !is1441)
                    throw new InvalidOperationException("Unsupported game version: " + version);
                // Until the 1.44.1 adapter is validated, only scene-based startup is allowed.
                if (is1441 && scenario.Name != "startup")
                    throw new InvalidOperationException("Only startup is supported on 1.44.1; selection/playback adapter is pending validation.");
                _owner = new GameObject("BSTestRunner");
                UnityEngine.Object.DontDestroyOnLoad(_owner);
                _owner.AddComponent<StartupRunner>().Begin(scenario, _journal);
            }
            catch (Exception ex)
            {
                Fail(ex);
                if (_owner != null) UnityEngine.Object.Destroy(_owner);
                _owner = null;
            }
        }

        internal void Fail(Exception ex)
        {
            Log?.Error("BSTestRunner failed: " + ex);
            try { _journal?.Finish("failed", ex.ToString()); }
            catch (Exception journalError) { Log?.Error("BSTestRunner journal failure: " + journalError); }
        }

        [OnExit]
        public void Stop()
        {
            try
            {
                if (_journal != null)
                {
                    if (!_journal.IsTerminal) _journal.Finish("interrupted", "Game exited before scenario completion.");
                    _journal.Event("game-exit-callback");
                }
            }
            catch (Exception ex) { Log?.Error("BSTestRunner exit journal failure: " + ex); }
            finally
            {
                if (_owner != null) UnityEngine.Object.Destroy(_owner);
                _owner = null;
            }
        }
    }
}

using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using Newtonsoft.Json;
using UnityEngine.SceneManagement;

namespace BSTestRunner
{
    internal sealed class RunJournal
    {
        private readonly Stopwatch _clock = Stopwatch.StartNew();
        private readonly string _directory;
        public bool IsTerminal { get; private set; }

        public RunJournal(string directory) => _directory = directory;
        public double ElapsedSeconds => _clock.Elapsed.TotalSeconds;

        public void Event(string stage, string detail = "")
        {
            var entry = new
            {
                utc = DateTime.UtcNow.ToString("O"),
                elapsedMs = _clock.Elapsed.TotalMilliseconds,
                stage,
                scene = SceneManager.GetActiveScene().name,
                detail
            };
            // Synchronous but only at coarse test phase boundaries, never per frame.
            File.AppendAllText(Path.Combine(_directory, "events.jsonl"),
                JsonConvert.SerializeObject(entry) + "\n", new UTF8Encoding(false));
            Plugin.Log?.Info("BSTestRunner " + stage + (detail.Length == 0 ? "" : ": " + detail));
        }

        public void Start()
        {
            File.WriteAllText(Path.Combine(_directory, "status.txt"), "running\n");
            Event("run-start", "game=" + UnityEngine.Application.version);
        }

        public void Finish(string status, string detail = "")
        {
            if (IsTerminal) return;
            Event(status, detail);
            File.WriteAllText(Path.Combine(_directory, "status.txt"), status + "\n");
            IsTerminal = true;
        }
    }
}

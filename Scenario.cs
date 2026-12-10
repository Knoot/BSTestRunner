using System;
using System.IO;
using System.Text.RegularExpressions;
using Newtonsoft.Json;

namespace BSTestRunner
{
    internal sealed class Scenario
    {
        [JsonProperty("scenario", Required = Required.Always)]
        public string Name { get; set; } = "";

        [JsonProperty("startupWaitSeconds", Required = Required.Always)]
        public int StartupWaitSeconds { get; set; }

        [JsonProperty("menuTimeoutSeconds", Required = Required.Always)]
        public int MenuTimeoutSeconds { get; set; }

        [JsonProperty("quitOnComplete", Required = Required.Always)]
        public bool QuitOnComplete { get; set; }

        [JsonProperty("songs")]
        public SongSpec[]? Songs { get; set; }

        [JsonProperty("selectSongIndex")]
        public int SelectSongIndex { get; set; }

        [JsonProperty("playTimeoutSeconds")]
        public int PlayTimeoutSeconds { get; set; } = 600;

        [JsonProperty("shutdownWaitSeconds")]
        public int ShutdownWaitSeconds { get; set; } = 30;

        [JsonIgnore]
        public bool IsSelection => Name == "select" || IsPlayback;

        [JsonIgnore]
        public bool IsPlayback => Name == "play-smoke" || IsPlaylist;

        [JsonIgnore]
        public bool IsPlaylist => Name == "playlist";

        [JsonProperty("betweenSongsWaitSeconds")]
        public int BetweenSongsWaitSeconds { get; set; }

        [JsonProperty("enduranceSeconds")]
        public int EnduranceSeconds { get; set; }

        public static Scenario Load(string path)
        {
            // Only a small, explicitly armed local scenario is accepted.
            if (new FileInfo(path).Length > 65536)
                throw new InvalidDataException("Scenario exceeds 64 KiB.");
            var scenario = JsonConvert.DeserializeObject<Scenario>(File.ReadAllText(path),
                new JsonSerializerSettings { MissingMemberHandling = MissingMemberHandling.Error });
            if (scenario == null || (scenario.Name != "startup" && scenario.Name != "select" && scenario.Name != "play-smoke" && scenario.Name != "playlist"))
                throw new InvalidDataException("Supported scenarios: startup, select, play-smoke, playlist.");
            if (scenario.StartupWaitSeconds < 0 || scenario.StartupWaitSeconds > 3600)
                throw new InvalidDataException("startupWaitSeconds must be between 0 and 3600.");
            if (scenario.MenuTimeoutSeconds < 1 || scenario.MenuTimeoutSeconds > 1800)
                throw new InvalidDataException("menuTimeoutSeconds must be between 1 and 1800.");
            if (scenario.IsSelection)
            {
                if (scenario.Songs == null || scenario.Songs.Length == 0 || scenario.Songs.Length > 64)
                    throw new InvalidDataException("Selection/playback requires 1–64 songs.");
                if (scenario.SelectSongIndex < 0 || scenario.SelectSongIndex >= scenario.Songs.Length)
                    throw new InvalidDataException("selectSongIndex is outside songs (zero-based).");
                foreach (var song in scenario.Songs)
                {
                    if (song == null) throw new InvalidDataException("Null song entry.");
                    song.Validate();
                }
                if (scenario.IsPlaylist && scenario.SelectSongIndex != 0)
                    throw new InvalidDataException("playlist requires selectSongIndex=0; every entry runs in order.");
            }
            else if (scenario.Songs != null || scenario.SelectSongIndex != 0)
                throw new InvalidDataException("startup does not accept song selection options.");
            if (scenario.PlayTimeoutSeconds < 1 || scenario.PlayTimeoutSeconds > 3600)
                throw new InvalidDataException("playTimeoutSeconds must be between 1 and 3600.");
            if (scenario.ShutdownWaitSeconds < 0 || scenario.ShutdownWaitSeconds > 3600)
                throw new InvalidDataException("shutdownWaitSeconds must be between 0 and 3600.");
            if (scenario.BetweenSongsWaitSeconds < 0 || scenario.BetweenSongsWaitSeconds > 3600 ||
                (!scenario.IsPlaylist && scenario.BetweenSongsWaitSeconds != 0))
                throw new InvalidDataException("betweenSongsWaitSeconds must be 0–3600 and nonzero only for playlist.");
            if (scenario.EnduranceSeconds != 0 && (!scenario.IsPlaylist || !scenario.QuitOnComplete ||
                scenario.EnduranceSeconds < 60 || scenario.EnduranceSeconds > 43200))
                throw new InvalidDataException("enduranceSeconds must be 0 or 60–43200; requires playlist and quitOnComplete=true.");
            return scenario;
        }
    }

    internal sealed class SongSpec
    {
        [JsonProperty("hash", Required = Required.Always)]
        public string Hash { get; set; } = "";
        [JsonProperty("songName", Required = Required.Always)]
        public string SongName { get; set; } = "";
        [JsonProperty("characteristic", Required = Required.Always)]
        public string Characteristic { get; set; } = "";
        [JsonProperty("difficulty", Required = Required.Always)]
        public string Difficulty { get; set; } = "";

        public void Validate()
        {
            if (Hash == null || !Regex.IsMatch(Hash, "\\A[0-9a-fA-F]{40}\\z"))
                throw new InvalidDataException("Invalid custom level SHA-1 hash.");
            if (string.IsNullOrWhiteSpace(SongName) || SongName.Length > 512 ||
                string.IsNullOrWhiteSpace(Characteristic) || Characteristic.Length > 128)
                throw new InvalidDataException("Missing or oversized song name/characteristic.");
            if (Difficulty != "Easy" && Difficulty != "Normal" && Difficulty != "Hard" &&
                Difficulty != "Expert" && Difficulty != "ExpertPlus")
                throw new InvalidDataException("Unsupported difficulty: " + Difficulty);
        }
    }
}

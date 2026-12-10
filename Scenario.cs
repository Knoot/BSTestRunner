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

        [JsonIgnore]
        public bool IsSelection => Name == "select";

        public static Scenario Load(string path)
        {
            // Only a small, explicitly armed local scenario is accepted.
            if (new FileInfo(path).Length > 65536)
                throw new InvalidDataException("Scenario exceeds 64 KiB.");
            var scenario = JsonConvert.DeserializeObject<Scenario>(File.ReadAllText(path),
                new JsonSerializerSettings { MissingMemberHandling = MissingMemberHandling.Error });
            if (scenario == null || (scenario.Name != "startup" && scenario.Name != "select"))
                throw new InvalidDataException("Supported scenarios: startup, select.");
            if (scenario.StartupWaitSeconds < 0 || scenario.StartupWaitSeconds > 3600)
                throw new InvalidDataException("startupWaitSeconds must be between 0 and 3600.");
            if (scenario.MenuTimeoutSeconds < 1 || scenario.MenuTimeoutSeconds > 1800)
                throw new InvalidDataException("menuTimeoutSeconds must be between 1 and 1800.");
            if (scenario.IsSelection)
            {
                if (scenario.Songs == null || scenario.Songs.Length == 0 || scenario.Songs.Length > 64)
                    throw new InvalidDataException("select requires 1–64 songs.");
                if (scenario.SelectSongIndex < 0 || scenario.SelectSongIndex >= scenario.Songs.Length)
                    throw new InvalidDataException("selectSongIndex is outside songs (zero-based).");
                foreach (var song in scenario.Songs)
                {
                    if (song == null) throw new InvalidDataException("Null song entry.");
                    song.Validate();
                }
                if (scenario.QuitOnComplete)
                    throw new InvalidDataException("select must leave the game open for inspection (quitOnComplete=false).");
            }
            else if (scenario.Songs != null || scenario.SelectSongIndex != 0)
                throw new InvalidDataException("startup does not accept song selection options.");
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

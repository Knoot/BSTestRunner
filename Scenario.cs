using System;
using System.IO;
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

        public static Scenario Load(string path)
        {
            // Only a small, explicitly armed local scenario is accepted.
            if (new FileInfo(path).Length > 65536)
                throw new InvalidDataException("Scenario exceeds 64 KiB.");
            var scenario = JsonConvert.DeserializeObject<Scenario>(File.ReadAllText(path),
                new JsonSerializerSettings { MissingMemberHandling = MissingMemberHandling.Error });
            if (scenario == null || !string.Equals(scenario.Name, "startup", StringComparison.Ordinal))
                throw new InvalidDataException("TR-0001 supports only the startup scenario.");
            if (scenario.StartupWaitSeconds < 0 || scenario.StartupWaitSeconds > 3600)
                throw new InvalidDataException("startupWaitSeconds must be between 0 and 3600.");
            if (scenario.MenuTimeoutSeconds < 1 || scenario.MenuTimeoutSeconds > 1800)
                throw new InvalidDataException("menuTimeoutSeconds must be between 1 and 1800.");
            return scenario;
        }
    }
}

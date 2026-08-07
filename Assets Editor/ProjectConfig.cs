using System.IO;
using Newtonsoft.Json;

namespace Assets_Editor
{
    // DigiEditor: configuraçao especifica do projeto DigiTibia. Guarda os caminhos
    // do client e do server pra: (1) auto-carregar os assets no boot, (2) espelhar
    // o appearances pro server no Compile (mata a copia manual). Le de um json ao
    // lado do exe (digieditor.json); se nao existir, usa os defaults abaixo.
    public class ProjectConfig
    {
        // pasta de assets do CLIENT (catalog-content.json + appearances)
        public string ClientAssetsPath { get; set; } =
            @"D:\OTServer\otclient-main_15_24\data\things\1524\";

        // appearances.dat que o SERVER le (Items::loadFromProtobuf). O Compile
        // espelha aqui automaticamente. Vazio = nao espelha.
        public string ServerAppearancesPath { get; set; } =
            @"D:\OTServer\DigiTibia\server\data\items\appearances.dat";

        // carregar os assets do projeto automaticamente ao abrir a tool
        public bool AutoLoadOnStartup { get; set; } = true;

        private static ProjectConfig _current;
        public static ProjectConfig Current => _current ??= Load();

        private static string ConfigPath =>
            Path.Combine(System.AppDomain.CurrentDomain.BaseDirectory, "digieditor.json");

        public static ProjectConfig Load()
        {
            try
            {
                if (File.Exists(ConfigPath))
                    return JsonConvert.DeserializeObject<ProjectConfig>(File.ReadAllText(ConfigPath))
                           ?? new ProjectConfig();
            }
            catch { }
            var cfg = new ProjectConfig();
            cfg.Save(); // grava os defaults na primeira vez pra o usuario poder editar
            return cfg;
        }

        public void Save()
        {
            try
            {
                File.WriteAllText(ConfigPath, JsonConvert.SerializeObject(this, Formatting.Indented));
            }
            catch { }
        }
    }
}

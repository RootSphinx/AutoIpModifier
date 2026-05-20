#nullable enable
using System.IO;
using System.Text.Json;

namespace AutoIpChanger.Script.Save;

public static class JsonSaver
{
    private static string ConfigPath => Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "config.json");

    public static void Save(Config config)
    {
        try
        {
            string json = JsonSerializer.Serialize(config, new JsonSerializerOptions
            {
                WriteIndented = true
            });
            File.WriteAllText(ConfigPath, json);
        }
        catch (Exception e)
        {
            Console.WriteLine(e);
            throw;
        }
        Console.WriteLine("已保存配置文件");
        Console.WriteLine(config);
    }
    public static bool Load(out Config config)
    {
        try
        {
            if (!File.Exists(ConfigPath))
            {
                config = null!;
                return false;
            }

            string json = File.ReadAllText(ConfigPath);
            config = JsonSerializer.Deserialize<Config>(json) ?? null!;
            Console.WriteLine("已加载配置文件");
            return config != null && !string.IsNullOrWhiteSpace(config.Interface);
        }
        catch (Exception)
        {
            config = null!;
            return false;
        }

    }
}

using AutoIpChanger.Script.Save;

namespace AutoIpChanger.Script;

public class Main
{
    public void Run()
    {
        if (!JsonSaver.Load(out Config config))
        {
            config = Config.CreateDefault();
            JsonSaver.Save(config);
            Console.WriteLine("已创建配置文件");
        }
        Console.WriteLine(config);
    }
}

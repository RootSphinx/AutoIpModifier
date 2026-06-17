using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace AutoIpChanger.Script.Save;

public static class Save
{
    private const string Section = "Setting";
    public static bool ReadKey(string  key, out string value)
    { 
        string filePath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "config.ini");
        StringBuilder sb = new StringBuilder(255);
        int result = ConfigUtil.GetPrivateProfileString(Section, key, "", sb, sb.Capacity, filePath);
        if (result > 0)
        {
            value = sb.ToString();
            return true;
        }
        else
        {
            value = string.Empty;
            return false;
        }
    }
    public static void WriteKey(string key, string value)
    {
        string filePath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "config.ini");
        ConfigUtil.WritePrivateProfileString(Section, key, value, filePath);
    }
    
    private static class ConfigUtil
    {
        // 声明INI文件的读操作函数
        [DllImport("kernel32")]
        public static extern int GetPrivateProfileString(string section, string key, string def, StringBuilder retVal,
            int size, string filePath);

        // 声明INI文件的写操作函数
        [DllImport("kernel32")]
        public static extern long WritePrivateProfileString(string section, string key, string val, string filePath);

    } 
}

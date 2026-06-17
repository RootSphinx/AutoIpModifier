using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using AutoIpChanger.Services;

namespace AutoIpChanger;

/// <summary>
/// Interaction logic for App.xaml
/// </summary>
public partial class App : Application
{
    private static bool _debugConsoleEnabled;
    static App()
    {
        AppDomain.CurrentDomain.AssemblyResolve += CurrentDomain_AssemblyResolve;
    }
        
    private static Assembly CurrentDomain_AssemblyResolve(object sender, ResolveEventArgs args)
    {
        var assemblyName = new AssemblyName(args.Name).Name;
        var dllPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "libs", $"{assemblyName}.dll");
            
        if (File.Exists(dllPath))
        {
            return Assembly.LoadFrom(dllPath);
        }
        return null;
    }
    protected override void OnStartup(StartupEventArgs e)
    {
        _debugConsoleEnabled = StartupArguments.IsDebugEnabled();
        if (_debugConsoleEnabled)
        {
            InitializeConsole();
        }

        Log("程序启动");
        if (e.Args.Length > 0)
        {
            Log($"启动参数: {string.Join(" ", e.Args)}");
        }

        base.OnStartup(e);
    }

    internal static void Log(string message)
    {
        if (!_debugConsoleEnabled)
        {
            return;
        }

        Console.WriteLine($"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {message}");
    }

    private static void InitializeConsole()
    {
        if (!AttachConsole(AttachParentProcess))
        {
            AllocConsole();
        }

        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

        uint outputCodePage = GetConsoleOutputCP();
        if (outputCodePage == 0)
        {
            outputCodePage = GetACP();
        }

        uint inputCodePage = GetConsoleCP();
        if (inputCodePage == 0)
        {
            inputCodePage = outputCodePage;
        }

        Encoding outputEncoding = Encoding.GetEncoding((int)outputCodePage);
        Encoding inputEncoding = Encoding.GetEncoding((int)inputCodePage);

        Console.OutputEncoding = outputEncoding;
        Console.InputEncoding = inputEncoding;
        Console.SetOut(new StreamWriter(Console.OpenStandardOutput(), outputEncoding) { AutoFlush = true });
        Console.SetError(new StreamWriter(Console.OpenStandardError(), outputEncoding) { AutoFlush = true });
    }

    private const uint AttachParentProcess = 0xFFFFFFFF;

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool AttachConsole(uint dwProcessId);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool AllocConsole();

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint GetConsoleOutputCP();

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint GetConsoleCP();

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint GetACP();
}

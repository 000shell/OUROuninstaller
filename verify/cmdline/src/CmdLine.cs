using System;
using System.IO;
using System.Reflection;

namespace OuroVerify;

public static class CmdLine
{
    // rust-anything compiles this file alone, so the original is loaded from the app's build output at run time.
    // Build the app first: bin\Release\x64\KlocTools.dll. OURO_KLOCTOOLS overrides the path.
    private static readonly Lazy<MethodInfo> Original = new(() =>
    {
        var path = Environment.GetEnvironmentVariable("OURO_KLOCTOOLS");
        if (string.IsNullOrEmpty(path))
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null && !File.Exists(Path.Combine(dir.FullName, "bin", "Release", "x64", "KlocTools.dll")))
                dir = dir.Parent;
            path = dir == null ? "KlocTools.dll" : Path.Combine(dir.FullName, "bin", "Release", "x64", "KlocTools.dll");
        }
        var type = Assembly.LoadFrom(path).GetType("Klocman.Tools.ProcessTools", true)!;
        return type.GetMethod("SeparateArgsFromCommand", new[] { typeof(string) })!;
    });

    /// <summary>
    /// Splits an uninstall command into the file to run and its arguments, the way OUROuninstaller's C# code does.
    /// Returns null when the command cannot be split (empty, or an unterminated quote).
    /// </summary>
    public static string[]? Split(string command)
    {
        object? result;
        try
        {
            result = Original.Value.Invoke(null, new object[] { command });
        }
        catch (TargetInvocationException ex) when (ex.InnerException is ArgumentException or FormatException)
        {
            return null;
        }
        var t = result!.GetType();
        var file = (string?)t.GetProperty("FileName")!.GetValue(result) ?? "";
        var args = (string?)t.GetProperty("Arguments")!.GetValue(result) ?? "";
        return new[] { file, args };
    }
}

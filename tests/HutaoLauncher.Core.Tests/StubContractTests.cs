using System.Text.RegularExpressions;

namespace HutaoLauncher.Core.Tests;

/// <summary>同步上游后，如果 IPC 协议变了，这里会失败，提醒同步修改 FpsUnlocker。</summary>
public class StubContractTests
{
    private static readonly string Source = Load("dllmain.cpp");

    private static string Load(string name)
    {
        using var stream = typeof(StubContractTests).Assembly.GetManifestResourceStream(name)!;
        return new StreamReader(stream).ReadToEnd();
    }

    private static string Normalize(string s) => Regex.Replace(s, @"\s+", " ").Trim();

    [Fact]
    public void SharedMemoryName_matches()
        => Assert.Contains("\"" + FpsUnlocker.SharedMemoryName.Replace(@"\", @"\\") + "\"", Source);

    [Fact]
    public void WindowClass_and_export_match()
    {
        Assert.Contains($"\"{FpsUnlocker.WindowClass}\"", Source);
        Assert.Matches($@"__declspec\(dllexport\)[^;{{]*\b{FpsUnlocker.HookExport}\(", Source);
    }

    [Fact]
    public void ErrorTitle_matches()
        => Assert.Matches($@"MessageBoxW\([^;]*L""{Regex.Escape(FpsUnlocker.ErrorTitle)}""", Load("Utils.cpp"));

    [Fact]
    public void IpcData_layout_matches()
    {
        var body = Regex.Match(Source, @"struct __declspec\(align\(8\)\) IPCData\s*\{([^}]*)\}").Groups[1].Value;
        Assert.Equal("IPCStatus Status; int32_t Framerate; bool PowerSave; bool UseMobileUI;", Normalize(body));
        var status = Regex.Match(Source, @"enum class IPCStatus : int8_t\s*\{([^}]*)\}").Groups[1].Value;
        Assert.Equal("None, Error, Ready", Normalize(status));
    }
}

using ShiftNote.Client;
using Xunit;

namespace ShiftNote.Host.Tests;

/// <summary>
/// Выбор команды для значения ShiftNote в HKCU\...\Run (P1-2): apphost — только путь к exe;
/// запуск через dotnet host — "dotnet.exe" + полный путь к ShiftNote.Client.dll; голый dotnet.exe
/// в реестр не попадает.
/// </summary>
public sealed class AutostartCommandBuilderTests : IDisposable
{
    private readonly string _directory;
    private readonly string _dllPath;

    public AutostartCommandBuilderTests()
    {
        _directory = Path.Combine(Path.GetTempPath(), "ShiftNote.HostTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_directory);
        _dllPath = Path.Combine(_directory, "ShiftNote.Client.dll");
        File.WriteAllBytes(_dllPath, Array.Empty<byte>());
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_directory, recursive: true);
        }
        catch
        {
            // временная папка теста не должна влиять на результат
        }
    }

    [Fact]
    public void ApphostExe_ProducesQuotedExePath()
    {
        const string exe = @"C:\Program Files\ShiftNote\ShiftNote.Client.exe";

        var command = AutostartCommandBuilder.Build(exe, Path.Combine(AppContext.BaseDirectory, "ShiftNote.Client.dll"));

        Assert.Equal($"\"{exe}\"", command);
    }

    [Fact]
    public void DotnetHost_WithExistingEntryAssembly_ProducesDotnetAndDllPath()
    {
        const string dotnet = @"C:\Program Files\dotnet\dotnet.exe";

        var command = AutostartCommandBuilder.Build(dotnet, _dllPath);

        Assert.Equal($"\"{dotnet}\" \"{_dllPath}\"", command);
        Assert.Contains("ShiftNote.Client.dll", command);
    }

    [Fact]
    public void DotnetHost_WithoutEntryAssembly_DoesNotWriteBareDotnetExe()
    {
        const string dotnet = @"C:\Program Files\dotnet\dotnet.exe";

        Assert.Null(AutostartCommandBuilder.Build(dotnet, null));
        Assert.Null(AutostartCommandBuilder.Build(dotnet, string.Empty));
        Assert.Null(AutostartCommandBuilder.Build(dotnet, Path.Combine(_directory, "missing.dll")));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(@"C:\Apps\ShiftNote.Client.dll")]
    [InlineData(@"C:\Apps\some-host")]
    public void NonExecutableProcessPath_ReturnsNull(string? processPath)
    {
        Assert.Null(AutostartCommandBuilder.Build(processPath, _dllPath));
    }

    [Fact]
    public void ApphostExe_IgnoresEntryAssembly()
    {
        var exe = Path.Combine(_directory, "ShiftNote.Client.exe");

        var command = AutostartCommandBuilder.Build(exe, entryAssemblyPath: null);

        Assert.Equal($"\"{exe}\"", command);
    }
}

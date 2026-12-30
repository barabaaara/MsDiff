using MsDiff.App.Services;

[assembly: Parallelize(Scope = ExecutionScope.MethodLevel)]

namespace MsDiff.Core.Tests;

/// <summary>利用者の設定や一時ファイルに触れないように、テスト用の保存先を使う。</summary>
[TestClass]
public static class TestSetup
{
    private static readonly string Folder = Path.Combine(Path.GetTempPath(), "MsDiff.Core.Tests", Guid.NewGuid().ToString("N"));

    [AssemblyInitialize]
    public static void Start(TestContext context) => Environment.SetEnvironmentVariable(DataFolder.VariableName, Folder);

    [AssemblyCleanup]
    public static void End()
    {
        if (Directory.Exists(Folder)) Directory.Delete(Folder, recursive: true);
    }
}

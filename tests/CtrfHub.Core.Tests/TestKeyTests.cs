using CtrfHub.Core.Analysis;
using CtrfHub.Core.Model;

namespace CtrfHub.Core.Tests;

public class TestKeyTests
{
    [Fact]
    public void TestId_wins_over_name()
    {
        var a = new TestResult { Name = "one", TestId = "t-1" };
        var b = new TestResult { Name = "renamed", TestId = "t-1", FilePath = "x.ts" };
        Assert.Equal(TestKey.For(a), TestKey.For(b));
    }

    [Fact]
    public void Browser_and_parameters_separate_otherwise_equal_tests()
    {
        var chrome = new TestResult { Name = "login", Suite = ["auth"], Browser = "chromium" };
        var firefox = new TestResult { Name = "login", Suite = ["auth"], Browser = "firefox" };
        Assert.NotEqual(TestKey.For(chrome), TestKey.For(firefox));
    }

    [Fact]
    public void File_path_is_normalised()
    {
        var a = new TestResult { Name = "x", FilePath = "./tests\\a.spec.ts" };
        var b = new TestResult { Name = "x", FilePath = "tests/a.spec.ts" };
        Assert.Equal(TestKey.For(a), TestKey.For(b));
    }
}

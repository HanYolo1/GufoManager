using GufoManager.Core.Util;

namespace GufoManager.Tests;

public class AppNamesTests
{
    [Theory]
    [InlineData("Code", "VS Code")]
    [InlineData("hermes", "Hermes")]
    [InlineData("python", "Python")]
    [InlineData("myTool", "MyTool")]
    [InlineData("Shared", "Shared")]
    public void Process_names_show_as_people_know_them(string process, string shown) => Assert.Equal(shown, AppNames.Display(process));
}

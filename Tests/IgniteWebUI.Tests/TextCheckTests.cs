using IgniteWebUI.Services.Files;
using Xunit;

namespace IgniteWebUI.Tests;

public class TextCheckTests
{
    [Theory]
    [InlineData("a.xml", "<?xml version=\"1.0\" encoding=\"utf-16\"?>\n<a><b /></a>")] // Many mods write this into UTF-8 files.
    [InlineData("a.xml", "<!DOCTYPE a [<!ENTITY x SYSTEM \"file:///c:/x\">]>\n<a />")]
    [InlineData("a.xml", "")]
    [InlineData("a.json", "{ /* note */ \"a\": [1, 2,], }")]
    [InlineData("a.txt", "{ < anything")]
    [InlineData("a.cfg", "[section]\nkey=<value")]
    public void GoodFiles_HaveNoMistake(string name, string text) => Assert.Null(TextCheck.Find(name, text));

    [Theory]
    [InlineData("a.xml", "<a>\n<b>\n</a>", 3)]
    [InlineData("a.cfg", "<a>\n<b></c>\n</a>", 2)]
    [InlineData("a.XML", "hello", 1)]
    [InlineData("a.json", "{\n\"a\": 1\n\"b\": 2 }", 3)]
    [InlineData("a.json", "{", 1)]
    public void Mistakes_ComeWithTheirLine(string name, string text, int line)
    {
        var mistake = TextCheck.Find(name, text);
        Assert.Equal(line, mistake?.Line);
        Assert.DoesNotContain("LineNumber", mistake!.Message);
        Assert.DoesNotContain(" Line ", mistake.Message);
    }
}

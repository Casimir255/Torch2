using System.Reflection;
using System.Reflection.Emit;
using Torch2.API.Utils;
using Xunit;

namespace Torch2.API.Tests;

public class ProgramVersionTests
{
    [Theory]
    [InlineData("1.1.0+b0e5112846008e6eb9ed8d53bb9f3c01efa1c13c", "1.1.0")]
    [InlineData("1.1.0.57", "1.1.0.57")]
    [InlineData("1.2.0-beta1+b0e5112", "1.2.0-beta1")]
    public void Of_LeavesOutTheCommit(string version, string shown)
    {
        var attribute = new CustomAttributeBuilder(typeof(AssemblyInformationalVersionAttribute).GetConstructor([typeof(string)])!, [version]);
        var program = AssemblyBuilder.DefineDynamicAssembly(new AssemblyName("Program"), AssemblyBuilderAccess.Run, [attribute]);

        Assert.Equal(shown, ProgramVersion.Of(program));
    }
}

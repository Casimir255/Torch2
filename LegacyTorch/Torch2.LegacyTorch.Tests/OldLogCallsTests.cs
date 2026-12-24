using System.Reflection;
using Mono.Cecil;
using Mono.Cecil.Cil;
using NLog;
using NLog.Config;
using NLog.Targets;
using Xunit;

namespace Torch2.LegacyTorch.Tests;

public sealed class OldLogCallsTests
{
    private static readonly AssemblyNameReference OldNLog = AssemblyNameReference.Parse("NLog, Version=4.0.0.0, Culture=neutral, PublicKeyToken=5120e14c03d0593c");

    [Fact]
    public void OldCalls_StillLog()
    {
        var log = new MemoryTarget { Layout = "${logger}|${level}|${message}|${exception:format=Message}" };
        LogManager.Setup().LoadConfiguration(c => c.ForLogger().WriteTo(log));

        var changed = OldLogCalls.Replace(MakePlugin(CallOldMethods));
        Assembly.Load(changed).GetType("Plugin")!.GetMethod("Run")!.Invoke(null, new object[] { LogManager.GetLogger("Plugin"), new Exception("reason") });

        Assert.Equal(new[] { "Plugin|Fatal|It failed|reason", "Startup|Error|It failed too|reason" }, log.Logs);
    }

    [Fact]
    public void OtherLibraries_StayTheSame()
    {
        var plugin = MakePlugin((module, code) => code.Emit(OpCodes.Ret));
        Assert.Same(plugin, OldLogCalls.Replace(plugin));

        var noLibrary = new byte[] { 1, 2, 3 };
        Assert.Same(noLibrary, OldLogCalls.Replace(noLibrary));
    }

    private static void CallOldMethods(ModuleDefinition module, ILProcessor code)
    {
        var text = module.TypeSystem.String;
        var exception = module.ImportReference(typeof(Exception));
        var fluent = new TypeReference("NLog.Fluent", "Log", module, OldNLog);
        var builder = new TypeReference("NLog.Fluent", "LogBuilder", module, OldNLog);

        code.Emit(OpCodes.Ldarg_0);
        code.Emit(OpCodes.Ldstr, "It failed");
        code.Emit(OpCodes.Ldarg_1);
        code.Emit(OpCodes.Callvirt, Method("Fatal", new TypeReference("NLog", "Logger", module, OldNLog), module.TypeSystem.Void, true, text, exception));

        code.Emit(OpCodes.Ldstr, @"C:\Plugin\Startup.cs");
        code.Emit(OpCodes.Call, Method("Error", fluent, builder, false, text));
        code.Emit(OpCodes.Ldstr, "It failed too");
        code.Emit(OpCodes.Callvirt, Method("Message", builder, builder, true, text));
        code.Emit(OpCodes.Ldarg_1);
        code.Emit(OpCodes.Callvirt, Method("Exception", builder, builder, true, exception));
        code.Emit(OpCodes.Ldnull);
        code.Emit(OpCodes.Ldnull);
        code.Emit(OpCodes.Ldc_I4_0);
        code.Emit(OpCodes.Callvirt, Method("Write", builder, module.TypeSystem.Void, true, text, text, module.TypeSystem.Int32));
        code.Emit(OpCodes.Ret);
    }

    private static MethodReference Method(string name, TypeReference type, TypeReference returns, bool isInstance, params TypeReference[] parameters)
    {
        var method = new MethodReference(name, returns, type) { HasThis = isInstance };
        foreach (var parameter in parameters)
            method.Parameters.Add(new ParameterDefinition(parameter));
        return method;
    }

    /// <summary>A library with the method Plugin.Run(Logger, Exception), made for NLog 4.</summary>
    private static byte[] MakePlugin(Action<ModuleDefinition, ILProcessor> write)
    {
        var library = AssemblyDefinition.CreateAssembly(new AssemblyNameDefinition("OldPlugin" + Guid.NewGuid().ToString("N"), new Version(1, 0)), "OldPlugin", ModuleKind.Dll);
        var module = library.MainModule;
        module.AssemblyReferences.Add(OldNLog);
        var type = new TypeDefinition("", "Plugin", Mono.Cecil.TypeAttributes.Public | Mono.Cecil.TypeAttributes.Class, module.TypeSystem.Object);
        module.Types.Add(type);
        var run = new MethodDefinition("Run", Mono.Cecil.MethodAttributes.Public | Mono.Cecil.MethodAttributes.Static, module.TypeSystem.Void);
        run.Parameters.Add(new ParameterDefinition(new TypeReference("NLog", "Logger", module, OldNLog)));
        run.Parameters.Add(new ParameterDefinition(module.ImportReference(typeof(Exception))));
        type.Methods.Add(run);
        write(module, run.Body.GetILProcessor());
        using var stream = new MemoryStream();
        library.Write(stream);
        return stream.ToArray();
    }
}

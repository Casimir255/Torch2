using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;
using NLog;

namespace Torch2.LegacyTorch
{
    /// <summary>
    /// Torch had NLog 4, and the server has a newer one without some old methods. Plugins that call those would fail when
    /// they log something, often while they handle an error. Their calls are led to <see cref="OldLogMethods"/> and
    /// <see cref="NLog.Fluent.Log"/> here. All other plugins stay as they are.
    /// </summary>
    internal static class OldLogCalls
    {
        private const string FluentNamespace = "NLog.Fluent";

        public static byte[] Replace(byte[] library)
        {
            try
            {
                using var module = ModuleDefinition.ReadModule(new MemoryStream(library));
                if (!module.AssemblyReferences.Any(r => r.Name == "NLog"))
                    return library;

                var fluent = module.GetTypeReferences().Where(t => t.Namespace == FluentNamespace && t.Scope.Name == "NLog").ToList();
                var calls = FindCalls(module);
                if (fluent.Count == 0 && calls.Count == 0)
                    return library;

                if (fluent.Count > 0)
                {
                    var own = AssemblyNameReference.Parse(typeof(OldLogMethods).Assembly.FullName);
                    module.AssemblyReferences.Add(own);
                    fluent.ForEach(t => t.Scope = own);
                }

                foreach (var call in calls)
                {
                    call.OpCode = OpCodes.Call;
                    call.Operand = module.ImportReference(typeof(OldLogMethods).GetMethod(((MethodReference)call.Operand).Name));
                }

                using var changed = new MemoryStream();
                module.Write(changed);
                return changed.ToArray();
            }
            catch (Exception ex) when (ex is BadImageFormatException or IOException or NotSupportedException or AssemblyResolutionException)
            {
                // It isn't a .NET library, or one that is protected against changes.
                return library;
            }
        }

        private static List<Instruction> FindCalls(ModuleDefinition module) => module.GetTypes().SelectMany(t => t.Methods).Where(m => m.HasBody)
            .SelectMany(m => m.Body.Instructions).Where(i => i.Operand is MethodReference method && IsOld(method)).ToList();

        private static bool IsOld(MethodReference method) =>
            method.DeclaringType.FullName == "NLog.Logger"
            && method.Parameters.Count == 2
            && method.Parameters[0].ParameterType.FullName == "System.String"
            && method.Parameters[1].ParameterType.FullName == "System.Exception"
            && typeof(OldLogMethods).GetMethod(method.Name) != null;
    }

    /// <summary>What <see cref="Logger"/> had in NLog 4.</summary>
    public static class OldLogMethods
    {
        public static void Trace(Logger logger, string message, Exception exception) => logger.Trace(exception, message);
        public static void Debug(Logger logger, string message, Exception exception) => logger.Debug(exception, message);
        public static void Info(Logger logger, string message, Exception exception) => logger.Info(exception, message);
        public static void Warn(Logger logger, string message, Exception exception) => logger.Warn(exception, message);
        public static void Error(Logger logger, string message, Exception exception) => logger.Error(exception, message);
        public static void Fatal(Logger logger, string message, Exception exception) => logger.Fatal(exception, message);

        public static void TraceException(Logger logger, string message, Exception exception) => logger.Trace(exception, message);
        public static void DebugException(Logger logger, string message, Exception exception) => logger.Debug(exception, message);
        public static void InfoException(Logger logger, string message, Exception exception) => logger.Info(exception, message);
        public static void WarnException(Logger logger, string message, Exception exception) => logger.Warn(exception, message);
        public static void ErrorException(Logger logger, string message, Exception exception) => logger.Error(exception, message);
        public static void FatalException(Logger logger, string message, Exception exception) => logger.Fatal(exception, message);
    }
}

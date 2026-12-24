using System.Reflection;

namespace Torch2.API.Utils
{
    public static class ProgramVersion
    {
        /// <summary>The version to show to people, such as 1.1.0 for a release or 1.1.0.57 for a build after it.</summary>
        public static string Of(Assembly program)
        {
            var version = program.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "";
            return version.Split('+')[0]; // The rest is the commit.
        }
    }
}

using System.Reflection;

namespace Nucleus
{
    internal static class ModInfo
    {
        /// <summary>Plugin GUID. Never change it after the first release (config file name, Harmony id, other mods' dependencies).</summary>
        public const string Guid = "com.projectnucleus.ai";

        public const string Name = "Project Nucleus";

        /// <summary>The only place the version is set; the csproj reads it from here. Every commit that changes the mod raises the last number.</summary>
        public const string Version = "1.0.2";

        /// <summary>
        /// Version and commit of this dll, "0.22.10+079c40d1b2"; ".dirty" at the end = built with uncommitted changes in src, "+unknown" =
        /// built without git. For logs only: the plugin version and the network handshake use <see cref="Version"/>.
        /// </summary>
        public static readonly string Build = typeof(ModInfo).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? Version + "+unknown";
    }
}

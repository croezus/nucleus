using System;
using System.IO;
using BepInEx;

namespace Nucleus.Core
{
    /// <summary>
    /// The folder of everything the mod writes besides its settings: <c>BepInEx\Nucleus logs</c> (logs, traces, terrain cache, exports).
    /// Up to 0.22.103 it was <c>BepInEx\Nucleus</c>: the first use renames that one, so logs and the terrain cache are kept.
    /// </summary>
    internal static class ModFolder
    {
        private const string Name = "Nucleus logs";
        private const string OldName = "Nucleus";

        private static readonly string Root = Resolve();

        /// <summary>Path of a subfolder. It is not created here.</summary>
        public static string Sub(string name) => Path.Combine(Root, name);

        private static string Resolve()
        {
            string root = Path.Combine(Paths.BepInExRootPath, Name);
            string old = Path.Combine(Paths.BepInExRootPath, OldName);
            try
            {
                if (Directory.Exists(old) && !Directory.Exists(root))
                {
                    Directory.Move(old, root);
                }
            }
            catch (Exception)
            {
                // A file in it is open, or another game process was faster: the new folder starts empty, the old one stays.
            }
            return root;
        }
    }
}

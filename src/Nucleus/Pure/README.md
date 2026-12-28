# Pure

Code in this folder must not reference `UnityEngine`, BepInEx, Harmony or the game (`Assembly-CSharp`).
It is compiled twice: into the mod, and into `tests/Nucleus.Tests` (net8.0, xUnit), which runs it outside the game.

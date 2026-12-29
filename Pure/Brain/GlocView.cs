namespace Nucleus.Pure.Brain
{
    /// <summary>The G-LOC model as the debug UI shows it (GL1, tracker #132).</summary>
    public static class GlocView
    {
        /// <summary>A pilot not stepped this long has recovered, as <c>GlocControl</c> takes it at the next step, s.</summary>
        public const float RestedSeconds = 10f;

        /// <summary>What is left until the pilot passes out: 1 = rested, 0.5 = the player's screen starts to darken, 0 = out.</summary>
        public static float Reserve(float blood, float idleSeconds = 0f)
        {
            if (idleSeconds > RestedSeconds)
            {
                return 1f;
            }
            float left = (blood - GlocModel.OutLevel) / (1f - GlocModel.OutLevel);
            return left < 0f ? 0f : left > 1f ? 1f : left;
        }
    }
}

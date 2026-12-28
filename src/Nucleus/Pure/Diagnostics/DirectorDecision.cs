using Nucleus.Pure.Director;

namespace Nucleus.Pure.Diagnostics
{
    public enum DecisionCategory : byte
    {
        Request,
        RiskCheck,
        Package,
        Push,
        Assign,
        Release,
        Sortie,
    }

    public enum DecisionTone : byte
    {
        Neutral,
        Good,
        Warn,
        Bad,
    }

    /// <summary>
    /// One human-readable AI Director decision kept in a live per-faction ring buffer for the Debug UI
    /// (works even when disk tracing is off).
    /// </summary>
    public struct DirectorDecision
    {
        public double Time;
        public DecisionCategory Category;
        public DecisionTone Tone;
        public int RequestId;
        public int PackageId;
        public uint BotId;
        public string Title;
        public string Detail;
    }

    /// <summary>
    /// One SortieFactory spawn / block / refusal decision kept in a live per-faction ring buffer.
    /// </summary>
    public struct SortieDecision
    {
        public double Time;
        public DecisionTone Tone;
        public int RequestId;
        public MissionType Role;
        public string Outcome;
        public string Detail;
    }
}

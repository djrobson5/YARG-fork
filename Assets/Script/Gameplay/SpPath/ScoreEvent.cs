// NO UnityEngine REFERENCES IN THIS FOLDER.
//
// Everything under Assets/Script/Gameplay/SpPath/ is compiled by link into
// tools/SpPathTests/SpPathTests.csproj, which has no Unity assemblies available. One stray
// `using UnityEngine;` and the verification harness stops compiling. See docs/sp-path-design.md §3.

namespace YARG.Gameplay.SpPath
{
    /// <summary>
    /// A single point award the engine makes, at the tick it is committed and with the combo
    /// multiplier that was current at that instant.
    /// </summary>
    /// <remarks>
    /// The engine commits points in three places for 5-fret guitar (YARG.Core 0ddc6667 on):
    /// <list type="bullet">
    /// <item><c>GuitarEngine.AddScore(GuitarNote)</c> — the note itself, at <c>note.Tick</c>.</item>
    /// <item><c>BaseEngine.RebaseSustains</c> — the piece of each held sustain since it was last
    /// paid, on every note hit and at both edges of a Star Power window.</item>
    /// <item><c>BaseEngine.UpdateSustains</c> (and <c>HitNote</c>, for a sustain a note cuts) —
    /// what is left of the sustain, at its burst tick.</item>
    /// </list>
    /// All go through <c>AddScore(int)</c>, which does
    /// <c>CommittedScore += score * ScoreMultiplier</c>. So the committed score with no Star Power
    /// is <c>Σ Points × Multiplier</c> over these events. A window doubles the ones inside it and
    /// cuts the sustains held across its edges, which
    /// <c>ScoreModel.SustainWindowAdjustment</c> accounts for.
    /// </remarks>
    public readonly struct ScoreEvent
    {
        /// <summary>Index into the post-modifier note list this award belongs to.</summary>
        public readonly int NoteIndex;

        /// <summary>Quarter tick at which the points are committed.</summary>
        public readonly uint Tick;

        /// <summary>
        /// <see cref="Tick"/> converted to measure-tick space with
        /// <c>SyncTrack.QuarterTickToMeasureTick</c> (<c>SyncTrack.cs:325</c>). Star Power lives
        /// entirely in this space — the drain is 1:1 with measure ticks
        /// (<c>BaseEngine.Generic.cs:1073-1076</c>) — so this is the coordinate the window model
        /// compares against.
        /// </summary>
        public readonly uint MeasureTick;

        /// <summary>Un-multiplied point value.</summary>
        public readonly int Points;

        /// <summary>
        /// Combo multiplier at commit time, <em>without</em> the Star Power doubling —
        /// <c>min(combo / 10 + 1, MaxMultiplier)</c> (<c>BaseEngine.cs:447-450</c>).
        /// </summary>
        public readonly int Multiplier;

        /// <summary>What produced this award. Notes sort before sustain bursts at the same tick.</summary>
        public readonly ScoreEventKind Kind;

        public ScoreEvent(int noteIndex, uint tick, uint measureTick, int points, int multiplier,
            ScoreEventKind kind)
        {
            NoteIndex = noteIndex;
            Tick = tick;
            MeasureTick = measureTick;
            Points = points;
            Multiplier = multiplier;
            Kind = kind;
        }

        public int Value => Points * Multiplier;

        public override string ToString() =>
            $"[{Tick}] note {NoteIndex} {Kind}: {Points} x{Multiplier} = {Value}";
    }

    public enum ScoreEventKind
    {
        /// <summary>
        /// Awarded inside <c>HitNote</c>, after <c>IncrementCombo()</c> and
        /// <c>UpdateMultiplier()</c> (<c>Guitar/GuitarEngine.cs:257-276</c>) — so a note is scored
        /// at the multiplier its own combo increment produced.
        /// </summary>
        Note = 0,

        /// <summary>
        /// The last piece of a sustain. Awarded inside <c>UpdateSustains</c>, which runs
        /// <em>after</em> <c>CheckForNoteHit</c> in the same engine pass. A sustain bursting on
        /// the same tick as a note therefore uses the multiplier that note produced.
        /// </summary>
        SustainBurst = 1,

        /// <summary>
        /// A piece of a sustain paid before its burst: at a note hit while it is held, or at a
        /// Star Power edge. See <c>ScoreModel.WalkSustain</c>.
        /// </summary>
        SustainRebase = 2,
    }
}

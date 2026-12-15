// NO UnityEngine REFERENCES IN THIS FOLDER. See ScoreEvent.cs for why.

using System;
using System.Collections.Generic;
using YARG.Core.Chart;

namespace YARG.Gameplay.SpPath
{
    /// <summary>
    /// A Unity-free reimplementation of YARG's 5-fret scoring for a full-combo run, built once
    /// per player from the post-modifier note track.
    /// <para/>
    /// Slice 2 of <c>docs/sp-path-design.md</c>: it reproduces <c>TotalScore</c> exactly for a
    /// perfect run with Star Power suppressed. A Star Power window (slice 3) doubles a contiguous
    /// run of <see cref="Events"/> and cuts the sustains held across its two edges
    /// (<see cref="SustainWindowAdjustment"/>); those two together are the whole substrate the
    /// optimizer works on.
    /// <para/>
    /// The constants below are duplicated from <c>BaseEngine</c>, where they are
    /// <c>protected const</c> and therefore unreadable from <c>Assets/Script</c>. The bot-run
    /// verification test in <c>tools/SpPathTests</c> is the drift guard.
    /// </summary>
    public sealed class ScoreModel
    {
        /// <summary><c>BaseEngine.cs:11</c></summary>
        public const int POINTS_PER_NOTE = 50;

        /// <summary><c>BaseEngine.cs:12</c>. Not used by 5-fret; kept so a later pro-guitar/keys
        /// extension does not have to rediscover it.</summary>
        public const int POINTS_PER_PRO_NOTE = POINTS_PER_NOTE + 10;

        /// <summary><c>BaseEngine.cs:13</c></summary>
        public const int POINTS_PER_BEAT = 25;

        /// <summary><c>BaseEngine.cs:17</c></summary>
        public const int STAR_POWER_MAX_MEASURES = 8;

        /// <summary><c>BaseEngine.cs:20</c></summary>
        public const int SUSTAIN_BURST_FRACTION = 4;

        /// <summary>Solo bonus rate, <c>BaseEngine.Generic.cs:1196</c> and <c>:1315</c>.</summary>
        public const int SOLO_POINTS_PER_NOTE = 100;

        /// <summary>Solo bonuses are floored to a multiple of this, <c>BaseEngine.Generic.cs:1199</c>.</summary>
        public const int SOLO_BONUS_ROUNDING = 50;

        /// <summary>Below this hit ratio a solo pays nothing, <c>BaseEngine.Generic.cs:1186</c>.</summary>
        public const double SOLO_MINIMUM_PERCENT = 0.6;

        // ---------------------------------------------------------------------------------

        private readonly List<ScoreEvent> _events;
        private readonly List<ScoringNote> _scoringNotes;
        private readonly List<TickSpan> _starPowerSustains;

        // Everything the sustain walk needs: the sustains in tick order, the running maximum of
        // their end ticks (so the ones open at a tick can be found without a full scan), and the
        // tick and fret mask of every note that takes a combo step.
        private readonly Sustain[] _sustains;
        private readonly uint[] _sustainMaxEnd;
        private readonly uint[] _comboTicks;
        private readonly int[] _comboMasks;
        private readonly double _ticksPerSustainPoint;

        private ScoreModel(SyncTrack syncTrack, int maxMultiplier, List<ScoreEvent> noteEvents,
            List<ScoringNote> scoringNotes, List<TickSpan> starPowerSustains, int soloBonusTotal,
            List<Sustain> sustains, uint[] comboTicks, int[] comboMasks, double ticksPerSustainPoint)
        {
            SyncTrack = syncTrack;
            MaxMultiplier = maxMultiplier;
            _scoringNotes = scoringNotes;
            _starPowerSustains = starPowerSustains;
            SoloBonusTotal = soloBonusTotal;
            _comboTicks = comboTicks;
            _comboMasks = comboMasks;
            _ticksPerSustainPoint = ticksPerSustainPoint;

            sustains.Sort((a, b) => a.Tick.CompareTo(b.Tick));
            _sustains = sustains.ToArray();
            _sustainMaxEnd = new uint[_sustains.Length];

            var events = new List<ScoreEvent>(noteEvents);
            var pieces = new List<ScoreEvent>();
            uint maxEnd = 0;
            for (int i = 0; i < _sustains.Length; i++)
            {
                pieces.Clear();
                long baseline = WalkSustain(_sustains[i], false, 0, 0, pieces);
                _sustains[i] = _sustains[i].WithBaseline(baseline, pieces.ToArray());
                events.AddRange(pieces);

                maxEnd = Math.Max(maxEnd, _sustains[i].TickEnd);
                _sustainMaxEnd[i] = maxEnd;
            }

            events.Sort(CompareEvents);
            _events = events;

            TicksPerQuarterSpBar = syncTrack.MeasureResolution * 2;
            TicksPerHalfSpBar = TicksPerQuarterSpBar * 2;
            TicksPerFullSpBar = TicksPerQuarterSpBar * 4;

            int total = 0;
            foreach (var e in events)
            {
                total += e.Value;
            }

            CommittedScore = total;
        }

        public SyncTrack SyncTrack { get; }

        /// <summary>Read from the live engine parameters, never hardcoded — bass is 6, not 4.</summary>
        public int MaxMultiplier { get; }

        /// <summary><c>BaseEngine.cs:168-170</c></summary>
        public uint TicksPerQuarterSpBar { get; }

        public uint TicksPerHalfSpBar { get; }

        public uint TicksPerFullSpBar { get; }

        /// <summary>Every point award, ordered by commit tick then note-before-sustain.</summary>
        public IReadOnlyList<ScoreEvent> Events => _events;

        /// <summary>
        /// The notes a full combo actually scores, in order — the original note list minus BRE
        /// notes. Star Power activations are indexed into <em>this</em> list by the optimizer and
        /// reported back as <see cref="ScoringNote.NoteIndex"/>, an index into the post-modifier
        /// note track.
        /// </summary>
        public IReadOnlyList<ScoringNote> ScoringNotes => _scoringNotes;

        /// <summary>
        /// Every sustain a full combo holds whose note carries <c>NoteFlags.StarPower</c>, as the
        /// quarter-tick span <c>[Tick, TickEnd]</c> it is held over — one per sustained child of a
        /// disjoint chord, as the engine starts them. In chart order by start, possibly
        /// overlapping. Whammying one of these is the only way to gain Star Power from a sustain
        /// (<c>IsStarPowerSustainActive</c>, <c>BaseEngine.Generic.cs:1113-1122</c>); see
        /// <c>docs/sp-path-design.md</c>, "Whammy".
        /// </summary>
        public IReadOnlyList<TickSpan> StarPowerSustains => _starPowerSustains;

        /// <summary>Combo steps a full combo takes — one per scoring note (chords count once).</summary>
        public int ComboSteps => _scoringNotes.Count;

        /// <summary>
        /// <c>CommittedScore</c> for a full-combo run with no Star Power ever active.
        /// </summary>
        public int CommittedScore { get; }

        /// <summary>
        /// Solo bonuses for a full combo. Not combo-scaled and not SP-scaled
        /// (<c>BaseEngine.Generic.cs:1181-1204</c>), so this is a fixed offset for every path.
        /// </summary>
        public int SoloBonusTotal { get; }

        /// <summary>
        /// <c>TotalScore</c> for a perfect run that never activates Star Power.
        /// <c>BaseStats.TotalScore = CommittedScore + PendingScore + SoloBonuses + CodaBonuses</c>
        /// (<c>BaseStats.cs:34</c>); <c>PendingScore</c> is zero once every sustain has burst, and
        /// coda bonuses are out of the model (see <c>docs/sp-path-design.md</c> §1.6).
        /// </summary>
        public int ProjectPerfectScore() => CommittedScore + SoloBonusTotal;

        // ---------------------------------------------------------------------------------

        public static ScoreModel Build(InstrumentDifficulty<GuitarNote> track, SyncTrack syncTrack,
            int maxMultiplier)
        {
            if (track is null) throw new ArgumentNullException(nameof(track));
            if (syncTrack is null) throw new ArgumentNullException(nameof(syncTrack));

            var notes = track.Notes;

            // BaseEngine.Generic.cs:106-107
            double ticksPerSustainPoint = syncTrack.Resolution / (double) POINTS_PER_BEAT;
            uint sustainBurstThreshold = syncTrack.Resolution / SUSTAIN_BURST_FRACTION;

            var noteEvents = new List<ScoreEvent>(notes.Count);
            var sustains = new List<Sustain>();
            var scoringNotes = new List<ScoringNote>(notes.Count);
            var starPowerSustains = new List<TickSpan>();

            // Ticks and fret masks of the notes that take a combo step, in order — the sustain
            // walk resolves the multiplier at every payout from these, and a note on a held
            // sustain's fret cuts it.
            var comboTicks = new List<uint>(notes.Count);
            var comboMasks = new List<int>(notes.Count);

            for (int i = 0; i < notes.Count; i++)
            {
                var note = notes[i];

                // BRE notes are never scored and never take a combo step
                // (Guitar/GuitarEngine.cs:247-252, BaseEngine.Generic.cs:76-98).
                //
                // DIVERGENCE: the engine's skip is *conditional* — `if (CodaHasStarted &&
                // note.IsBigRockEnding)` (Guitar/GuitarEngine.cs:247). This skip is
                // unconditional. On a chart where the coda never starts (no coda phrase, or the
                // player never reaches it), the engine would score those notes and count them as
                // combo steps, while this model drops them. Kept unconditional deliberately: a
                // BRE without a coda is malformed charting, and modelling `CodaHasStarted` would
                // require simulating the coda phrase.
                //
                // TODO(slice 3): the drawntotheflame fixture has 0 BRE notes, so neither branch is
                // exercised. The synthetic fixture slice 3 adds must include a BRE — both with and
                // without a coda — to pin which side of this divergence is real.
                if (note.IsBigRockEnding)
                {
                    continue;
                }

                // The note is scored at the multiplier its own combo increment produced
                // (Guitar/GuitarEngine.cs:270-274: IncrementCombo, then UpdateMultiplier, then
                // AddScore), so the combo value is the number of steps *including* this one.
                int multiplier = MultiplierForCombo(comboTicks.Count + 1, maxMultiplier);

                int notePoints = POINTS_PER_NOTE * (1 + note.ChildNotes.Count);
                uint noteMeasureTick = syncTrack.QuarterTickToMeasureTick(note.Tick);
                noteEvents.Add(new ScoreEvent(i, note.Tick, noteMeasureTick, notePoints, multiplier,
                    ScoreEventKind.Note));

                // The phrase is credited at the note carrying IsStarPowerEnd
                // (Guitar/GuitarEngine.cs:263-267), not at Phrase.TickEnd.
                scoringNotes.Add(new ScoringNote(i, note.Tick, noteMeasureTick, note.IsStarPowerEnd));

                // Guitar/GuitarEngine.cs:278-296: a disjoint chord starts one sustain per sustained
                // child (AllNotes includes the parent); anything else starts at most one.
                if (note.IsDisjoint)
                {
                    foreach (var child in note.AllNotes)
                    {
                        if (child.IsSustain)
                        {
                            AddSustain(sustains, i, child, sustainBurstThreshold);
                            AddStarPowerSustain(starPowerSustains, child);
                        }
                    }
                }
                else if (note.IsSustain)
                {
                    AddSustain(sustains, i, note, sustainBurstThreshold);
                    AddStarPowerSustain(starPowerSustains, note);
                }

                comboTicks.Add(note.Tick);
                comboMasks.Add(note.NoteMask);
            }

            int soloBonus = CalculateFullComboSoloBonus(notes);

            return new ScoreModel(syncTrack, maxMultiplier, noteEvents, scoringNotes, starPowerSustains,
                soloBonus, sustains, comboTicks.ToArray(), comboMasks.ToArray(), ticksPerSustainPoint);
        }

        private static void AddStarPowerSustain(List<TickSpan> into, GuitarNote note)
        {
            // The sustain is in ActiveSustains from its note's hit logic until the update at
            // TickEnd (BaseEngine.Generic.cs:1003-1007, which the engine queues exactly at
            // :221-226), so that is the span whammy can earn over.
            if (note.IsStarPower && note.TickEnd > note.Tick)
            {
                into.Add(new TickSpan(note.Tick, note.TickEnd));
            }
        }

        // ---------------------------------------------------------------------------------

        /// <summary>
        /// <c>BaseEngine.cs:447-450</c>, minus the Star Power doubling.
        /// <paramref name="combo"/> is <c>BaseStats.Combo</c> at the moment the points are
        /// committed, i.e. *after* the hit note's own increment.
        /// <para/>
        /// Note this is off by one from <c>CalculateChartScores</c>
        /// (<c>Guitar/GuitarEngine.cs:414</c>), which reads the combo *before* the increment. That
        /// is why <c>BaseScore</c> is not the same number as a full-combo no-SP run's
        /// <c>CommittedScore</c>; the engine's live behaviour is what this model reproduces.
        /// </summary>
        private static int MultiplierForCombo(int combo, int maxMultiplier) =>
            Math.Min(combo / 10 + 1, maxMultiplier);

        private static void AddSustain(List<Sustain> into, int noteIndex, GuitarNote note,
            uint sustainBurstThreshold)
        {
            if (note.TickLength == 0)
            {
                return;
            }

            // IsSustainBursted (BaseEngine.Generic.cs): a sustain too short for a burst is paid
            // as soon as CurrentTick >= note.Tick, i.e. in the same pass that hit the note.
            uint burstTick = note.TickLength < sustainBurstThreshold
                ? note.Tick
                : note.TickEnd - sustainBurstThreshold;

            // YargFiveFretGuitarEngine.HitNote: the mask a later note has to overlap to cut it.
            int mask = note.IsDisjoint ? note.DisjointMask : note.NoteMask;

            into.Add(new Sustain(noteIndex, note.Tick, note.TickEnd, burstTick, mask));
        }

        /// <summary>
        /// Walks one sustain through every engine pass that pays it, and returns what it pays.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Since YARG.Core 0ddc6667 a sustain is paid in pieces. <c>RebaseSustains</c> pays the
        /// piece since the last cut, rounded up, and it runs on every note hit (through
        /// <c>UpdateMultiplier</c>, after the combo step), on a Star Power activation and on a
        /// Star Power release (both before <c>IsStarPowerActive</c> flips). The burst then pays
        /// whatever is left through to <c>TickEnd</c>. A note on the sustain's own fret cuts it in
        /// <c>HitNote</c>, before the combo step, and ends it.
        /// </para>
        /// <para>
        /// A pass runs Star Power first (release, then activation), then hit logic, then
        /// <c>UpdateSustains</c>, so that is the order the walk takes a tick in. Nothing pays a
        /// sustain after its burst: the stock engine pays the last piece twice there, and the
        /// game runs the engines in <c>Gameplay/SustainFix</c>, which do not.
        /// </para>
        /// </remarks>
        /// <param name="windowed">Whether a Star Power window is open over <c>[start, release)</c>.</param>
        /// <param name="start">Quarter tick of the pass the window activates on.</param>
        /// <param name="release">Quarter tick of the pass the window releases on.</param>
        /// <param name="record">If not null, receives one event per payout.</param>
        private long WalkSustain(in Sustain sustain, bool windowed, uint start, uint release,
            List<ScoreEvent> record)
        {
            long total = 0;
            uint baseTick = sustain.Tick;
            uint last = sustain.Tick;

            // First combo note after the sustain's own, which is also the number of combo steps
            // taken before any tick up to that note's.
            int next = CountAtOrBefore(_comboTicks, sustain.Tick);

            while (true)
            {
                uint tick = sustain.BurstTick;
                if (next < _comboTicks.Length && _comboTicks[next] < tick)
                {
                    tick = _comboTicks[next];
                }

                if (windowed)
                {
                    if (start > last && start < tick) tick = start;
                    if (release > last && release < tick) tick = release;
                }

                bool noteHere = next < _comboTicks.Length && _comboTicks[next] == tick;
                int before = MultiplierForCombo(next, MaxMultiplier);
                int after = MultiplierForCombo(noteHere ? next + 1 : next, MaxMultiplier);

                if (windowed && tick == release && tick > baseTick)
                {
                    total += Pay(sustain, tick, tick - baseTick, before * 2, ScoreEventKind.SustainRebase, record);
                    baseTick = tick;
                }

                if (windowed && tick == start && tick > baseTick)
                {
                    total += Pay(sustain, tick, tick - baseTick, before, ScoreEventKind.SustainRebase, record);
                    baseTick = tick;
                }

                int starPower = windowed && start <= tick && tick < release ? 2 : 1;

                if (noteHere)
                {
                    if ((_comboMasks[next] & sustain.Mask) != 0)
                    {
                        uint to = tick >= sustain.BurstTick ? sustain.TickEnd : tick;
                        return total + Pay(sustain, tick, to - baseTick, before * starPower,
                            ScoreEventKind.SustainRebase, record);
                    }

                    if (tick > baseTick)
                    {
                        total += Pay(sustain, tick, tick - baseTick, after * starPower,
                            ScoreEventKind.SustainRebase, record);
                        baseTick = tick;
                    }

                    next++;
                }

                if (tick == sustain.BurstTick)
                {
                    return total + Pay(sustain, tick, sustain.TickEnd - baseTick, after * starPower,
                        ScoreEventKind.SustainBurst, record);
                }

                last = tick;
            }
        }

        private long Pay(in Sustain sustain, uint tick, uint ticks, int multiplier, ScoreEventKind kind,
            List<ScoreEvent> record)
        {
            int points = (int) Math.Ceiling(ticks / _ticksPerSustainPoint);
            if (points <= 0)
            {
                return 0;
            }

            record?.Add(new ScoreEvent(sustain.NoteIndex, tick, SyncTrack.QuarterTickToMeasureTick(tick),
                points, multiplier, kind));
            return (long) points * multiplier;
        }

        /// <summary>
        /// What a Star Power window over <c>[start, release)</c> adds on top of doubling every
        /// event whose tick falls inside it: the correction for the sustains the window's two
        /// edges cut. Zero when neither edge lands inside a sustain.
        /// </summary>
        /// <remarks>
        /// A sustain wholly inside or wholly outside the window pays the same pieces either way,
        /// so doubling its events by tick is exact. One that is open at an edge is cut there and
        /// its pieces change, so it is walked again with the window and the difference from what
        /// the event sums already credit it is returned. Each window is corrected on its own; two
        /// windows cutting the same piece of one sustain would need a joint walk, which can only
        /// differ while the combo multiplier is still ramping.
        /// </remarks>
        public long SustainWindowAdjustment(uint start, uint release)
        {
            if (release <= start)
            {
                return 0;
            }

            long adjustment = 0;
            for (int pass = 0; pass < 2; pass++)
            {
                uint edge = pass == 0 ? start : release;

                // Sustains with Tick < edge <= TickEnd, found from the last one starting before it
                int i = CountBefore(edge) - 1;
                for (; i >= 0 && _sustainMaxEnd[i] >= edge; i--)
                {
                    ref readonly var sustain = ref _sustains[i];
                    if (sustain.TickEnd < edge)
                    {
                        continue;
                    }

                    // Open at both edges: already corrected on the first pass
                    if (pass == 1 && sustain.Tick < start && sustain.TickEnd >= start)
                    {
                        continue;
                    }

                    long credited = sustain.Baseline + sustain.BaselineIn(start, release);
                    adjustment += WalkSustain(sustain, true, start, release, null) - credited;
                }
            }

            return adjustment;
        }

        /// <summary>Number of sustains starting before <paramref name="tick"/>.</summary>
        private int CountBefore(uint tick)
        {
            int lo = 0;
            int hi = _sustains.Length;
            while (lo < hi)
            {
                int mid = (lo + hi) / 2;
                if (_sustains[mid].Tick < tick)
                {
                    lo = mid + 1;
                }
                else
                {
                    hi = mid;
                }
            }

            return lo;
        }

        /// <summary>Number of entries in the (ascending) list that are &lt;= <paramref name="tick"/>.</summary>
        private static int CountAtOrBefore(uint[] ascendingTicks, uint tick)
        {
            int lo = 0;
            int hi = ascendingTicks.Length;
            while (lo < hi)
            {
                int mid = (lo + hi) / 2;
                if (ascendingTicks[mid] <= tick)
                {
                    lo = mid + 1;
                }
                else
                {
                    hi = mid;
                }
            }

            return lo;
        }

        private static int CompareEvents(ScoreEvent a, ScoreEvent b)
        {
            int byTick = a.Tick.CompareTo(b.Tick);
            if (byTick != 0) return byTick;

            int byKind = ((int) a.Kind).CompareTo((int) b.Kind);
            if (byKind != 0) return byKind;

            return a.NoteIndex.CompareTo(b.NoteIndex);
        }

        /// <summary>
        /// Replicates <c>GetSoloSections</c> (<c>BaseEngine.Generic.cs:1394-1428</c>) and
        /// <c>EndSolo</c> (<c>:1181-1204</c>) for a full combo, where every solo pays
        /// <c>100 x NoteCount</c> (the hit ratio is 1, so the clamp is 1 and the floor-to-50 is a
        /// no-op). Guitar constructs with <c>isChordSeparate: false</c>, so a chord counts once.
        /// </summary>
        private static int CalculateFullComboSoloBonus(IReadOnlyList<GuitarNote> notes)
        {
            if (notes.Count == 0)
            {
                return 0;
            }

            int total = 0;
            int i = 0;
            while (i < notes.Count)
            {
                bool isStart = notes[i].IsSoloStart || (i == 0 && notes[i].IsSolo);
                if (!isStart)
                {
                    i++;
                    continue;
                }

                int soloNoteCount = 0;
                while (true)
                {
                    soloNoteCount++;
                    bool isEnd = notes[i].IsSoloEnd ||
                        (i == notes.Count - 1 && notes[i].IsSolo);
                    if (isEnd || i + 1 == notes.Count)
                    {
                        break;
                    }

                    i++;
                }

                double points = SOLO_POINTS_PER_NOTE * soloNoteCount;
                points -= points % SOLO_BONUS_ROUNDING;
                total += (int) points;

                i++;
            }

            return total;
        }

        /// <summary>
        /// One combo step: a note the engine will actually score, with the two coordinates the
        /// Star Power window model needs and whether it completes a Star Power phrase.
        /// </summary>
        /// <summary>A half-open quarter-tick range, <c>[Start, End)</c>.</summary>
        public readonly struct TickSpan
        {
            public readonly uint Start;
            public readonly uint End;

            public TickSpan(uint start, uint end)
            {
                Start = start;
                End = end;
            }

            public override string ToString() => $"[{Start}, {End})";
        }

        public readonly struct ScoringNote
        {
            /// <summary>Index into the post-modifier note track.</summary>
            public readonly int NoteIndex;

            /// <summary>Quarter tick of the note.</summary>
            public readonly uint Tick;

            /// <summary>Measure tick of the note — the Star Power coordinate space.</summary>
            public readonly uint MeasureTick;

            /// <summary>
            /// The note carries <c>IsStarPowerEnd</c>, so hitting it awards
            /// <c>TicksPerQuarterSpBar</c> (<c>Guitar/GuitarEngine.cs:263-267</c>).
            /// </summary>
            public readonly bool IsPhraseEnd;

            public ScoringNote(int noteIndex, uint tick, uint measureTick, bool isPhraseEnd)
            {
                NoteIndex = noteIndex;
                Tick = tick;
                MeasureTick = measureTick;
                IsPhraseEnd = isPhraseEnd;
            }
        }

        private readonly struct Sustain
        {
            public readonly int NoteIndex;
            public readonly uint Tick;
            public readonly uint TickEnd;
            public readonly uint BurstTick;
            public readonly int Mask;

            /// <summary>What the sustain pays with no Star Power, and the payouts that make it up.</summary>
            public readonly long Baseline;
            private readonly ScoreEvent[] _pieces;

            public Sustain(int noteIndex, uint tick, uint tickEnd, uint burstTick, int mask)
                : this(noteIndex, tick, tickEnd, burstTick, mask, 0, Array.Empty<ScoreEvent>())
            {
            }

            private Sustain(int noteIndex, uint tick, uint tickEnd, uint burstTick, int mask,
                long baseline, ScoreEvent[] pieces)
            {
                NoteIndex = noteIndex;
                Tick = tick;
                TickEnd = tickEnd;
                BurstTick = burstTick;
                Mask = mask;
                Baseline = baseline;
                _pieces = pieces;
            }

            public Sustain WithBaseline(long baseline, ScoreEvent[] pieces) =>
                new Sustain(NoteIndex, Tick, TickEnd, BurstTick, Mask, baseline, pieces);

            /// <summary>The no-Star-Power value of the payouts at ticks in <c>[from, to)</c>.</summary>
            public long BaselineIn(uint from, uint to)
            {
                long total = 0;
                foreach (var piece in _pieces)
                {
                    if (piece.Tick >= from && piece.Tick < to)
                    {
                        total += piece.Value;
                    }
                }

                return total;
            }
        }
    }
}

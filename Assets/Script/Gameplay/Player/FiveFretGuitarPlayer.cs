using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using YARG.Core;
using YARG.Core.Audio;
using YARG.Core.Game;
using YARG.Core.Chart;
using YARG.Core.Engine;
using YARG.Core.Engine.Guitar;
using YARG.Core.Engine.Guitar.Engines;
using YARG.Core.Input;
using YARG.Core.Logging;
using YARG.Core.Replays;
using YARG.Gameplay.HUD;
using YARG.Gameplay.SingleWhammy;
using YARG.Gameplay.StrumRebound;
using YARG.Gameplay.TremoloLanes;
using YARG.Gameplay.SustainFix;
using YARG.Gameplay.SpPath;
using YARG.Gameplay.Visuals;
using YARG.Helpers;
using YARG.Helpers.Extensions;
using YARG.Playback;
using YARG.Player;
using YARG.Settings;
using YARG.Themes;
using Random = UnityEngine.Random;

namespace YARG.Gameplay.Player
{
    public class FiveFretGuitarPlayer : TrackPlayer<GuitarEngine, GuitarNote>
    {
        private const double SUSTAIN_END_MUTE_THRESHOLD = 0.1;

        private const double DEDICATED_OPEN_FLASH_HOLD_DURATION = 0.05;

        private const int SHIFT_INDICATOR_MEASURES_BEFORE = 5;

        public bool UsingOpenLane { get; private set; }

        // Record of the most recent time that each BRE lane has been lit up by any of the actions that map to it
        protected Dictionary<int, double> FretToMostRecentTime;
        protected virtual Dictionary<int, double> CreateFretToMostRecentTime() => new()
        {
            { (int)FiveFretGuitarFret.Open,      0 }, // We'll also use this for driving the dedicated open fret's "flashing" effect, like on drums
            { (int)FiveFretGuitarFret.Green,     0 },
            { (int)FiveFretGuitarFret.Red,       0 },
            { (int)FiveFretGuitarFret.Yellow,    0 },
            { (int)FiveFretGuitarFret.Blue,      0 },
            { (int)FiveFretGuitarFret.Orange,    0 },
        };


        // Key is an int corresponding to a FiveFretGuitarFret (or SixFretGuitarFret on 6F)
        // Value is the fret's lateral position on the fret array
        protected Dictionary<int, int> HighwayOrdering;

        // Used to control fret brightness for the dedicated open lane
        protected bool _openSustaining = false;

        protected virtual int GetFretIndex(int action)
        {
            return action switch
            {
                (int)GuitarAction.Fret1 => (int)FiveFretGuitarFret.Green,
                (int)GuitarAction.Fret2 => (int)FiveFretGuitarFret.Red,
                (int)GuitarAction.Fret3 => (int)FiveFretGuitarFret.Yellow,
                (int)GuitarAction.Fret4 => (int)FiveFretGuitarFret.Blue,
                (int)GuitarAction.Fret5 => (int)FiveFretGuitarFret.Orange,
                YargFiveFretGuitarEngine.OPEN_BRE_INPUT => (int)FiveFretGuitarFret.Open,
                _                  => throw new ArgumentOutOfRangeException(nameof(action))
            };
        }

        protected float GetLanePositionOrCentered(int fret)
        {
            if (HighwayOrdering.ContainsKey(fret))
            {
                return HighwayOrdering[fret];
            }

            return (LaneCount - 1) / 2;
        }

        public int GetLanePosition(FiveFretGuitarFret fret)
        {
            return HighwayOrdering[(int)fret];
        }

        public override bool ShouldUpdateInputsOnResume => true;

        /// <summary>
        /// The frets, and nothing else.
        /// </summary>
        /// <remarks>
        /// <see cref="GuitarAction.StrumUp"/>, <see cref="GuitarAction.StrumDown"/> and
        /// <see cref="GuitarAction.StarPower"/> are momentary - the engine acts on the press
        /// itself - and <see cref="GuitarAction.Whammy"/> is an axis, so none of them may be
        /// re-asserted at a rewind marker. Solo frets latch like the main five.
        /// </remarks>
        protected override bool IsHeldStateAction(int action)
        {
            var guitarAction = (GuitarAction) action;
            return guitarAction is
                >= GuitarAction.Fret1 and <= GuitarAction.Fret6 or
                >= GuitarAction.Fret11 and <= GuitarAction.Fret15;
        }

        protected override bool IsStarPowerAction(int action)
        {
            return (GuitarAction) action == GuitarAction.StarPower;
        }

        /// See <see cref="StarMultiplierThresholds"/>
        private static float[] GuitarStarMultiplierThresholds => new[]
        {
            0.06f, 0.12f, 0.2f, 0.47f, 0.78f, 1.15f
        };

        /// See <see cref="StarMultiplierThresholds"/>
        protected static float[] BassStarMultiplierThresholds => new[]
        {
            0.05f, 0.1f, 0.19f, 0.47f, 0.78f, 1.15f
        };

        public GuitarEngineParameters EngineParams { get; protected set; }

        /// <summary>
        /// The front end of the hit window plus the strum leniency, which is how far ahead of a
        /// note a guitar strum can legitimately land.
        /// </summary>
        /// <remarks>
        /// With the default preset that is 0.070 s of front end plus 0.050 s of strum leniency, so
        /// a note only 0.1 s after a rewind's section marker is normally strummed before the
        /// marker. Dropping that strum is what made the section's first note unhittable.
        /// <c>InfiniteFrontEnd</c> (the Casual preset) has no bound to add, so it takes the cap.
        /// </remarks>
        public override double LeadInInputGrace
        {
            get
            {
                if (EngineParams is null)
                {
                    return base.LeadInInputGrace;
                }

                if (EngineParams.InfiniteFrontEnd)
                {
                    return LEAD_IN_GRACE_CAP;
                }

                // StrumLeniency is stored unscaled; the engine scales it at construction by
                // handing the song speed to StrumLeniencyTimer (GuitarEngine.SetSpeed). The front
                // end in the base window is already scaled, by HitWindow.Scale, which
                // BaseEngine.SetSpeed sets to the same song speed - so scale this by the same
                // number and the two halves of the grace stay in step at any speed.
                double scale = HitWindow is not null ? HitWindow.Scale : 1;

                return Math.Min(LEAD_IN_GRACE_CAP,
                    base.LeadInInputGrace + (EngineParams.StrumLeniency * scale));
            }
        }

        private double TimeFromSpawnToStrikeline => SpawnTimeOffset - (-STRIKE_LINE_POS / NoteSpeed);

        public struct RangeShiftIndicator
        {
            public double Time;
            public bool RightSide;
            public int Offset;
            public bool RangeIndicator;
        }

        private FiveFretRangeShift[] _allRangeShiftEvents;
        private readonly Queue<FiveFretRangeShift> _rangeShiftEventQueue = new();
        private FiveFretRangeShift CurrentRange { get; set; }
        private readonly Queue<RangeShiftIndicator> _shiftIndicators = new();
        private int _shiftIndicatorIndex;
        private bool _fretPulseStarting;
        private double _fretPulseStartTime;

        private List<int> _activeFrets = new(5);

        [Header("Five Fret Specific")]
        [SerializeField]
        protected FretArray _fretArray;
        [SerializeField]
        private Pool _shiftIndicatorPool;
        [SerializeField]
        private Pool _rangeIndicatorPool;

        protected override float[] StarMultiplierThresholds { get; set; } =
            GuitarStarMultiplierThresholds;

        public float WhammyFactor { get; protected set; }

        protected int _sustainCount;

        protected SongStem _stem;
        private double _practiceSectionStartTime;

        public override void Initialize(int index, YargPlayer player, SongChart chart, TrackView trackView, StemMixer mixer, int? currentHighScore)
        {
            _stem = player.Profile.CurrentInstrument.ToSongStems().First();
            if (_stem == SongStem.Bass && mixer[SongStem.Bass] == null)
            {
                _stem = SongStem.Rhythm;
            }

            base.Initialize(index, player, chart, trackView, mixer, currentHighScore);
        }

        protected override InstrumentDifficulty<GuitarNote> GetNotes(SongChart chart)
        {
            var track = chart.GetFiveFretTrack(Player.Profile.CurrentInstrument).Clone();
            var difficulty = track.GetDifficulty(Player.Profile.CurrentDifficulty);

            // This runs before the engine exists, on the player's own copy of the track. A
            // replay carries the setting it was recorded with; see TremoloLaneParameters
            bool lanesEnabled;
            if (Player.IsReplay)
            {
                _tremoloLaneStretch = TremoloLaneParameters.Decode(Player.EngineParameterOverride);
                lanesEnabled = Player.EngineParameterOverride.EnableLanes;
            }
            else
            {
                _tremoloLaneStretch = (int) SettingsManager.Settings.DetectTremoloLanes.Value;
                lanesEnabled = GetEnginePreset().EnableLanes;
            }

            if (!lanesEnabled)
            {
                _tremoloLaneStretch = 0;
            }

            if (_tremoloLaneStretch > 0)
            {
                TremoloLaneDetector.Apply(difficulty, chart.SyncTrack.Resolution, _tremoloLaneStretch);
            }

            return difficulty;
        }

        /// <summary>The instrument that counts as "bass" for star multiplier threshold purposes.</summary>
        protected virtual Instrument GetBassInstrument() => Instrument.FiveFretBass;

        /// <summary>The engine preset to use for this guitar variant.</summary>
        protected virtual EnginePreset.FiveFretGuitarPreset GetEnginePreset() => Player.EnginePreset.FiveFretGuitar;

        /// <summary>Creates the concrete guitar engine instance.</summary>
        protected virtual GuitarEngine BuildEngine(GuitarEngineParameters parameters)
            => SingleWhammyParameters.IsEnabled(parameters)
                ? new SingleWhammyFiveFretGuitarEngine(NoteTrack, SyncTrack, parameters, Player.Profile.IsBot)
                : new SustainFixFiveFretGuitarEngine(NoteTrack, SyncTrack, parameters, Player.Profile.IsBot);

        /// <summary>
        /// Logs the phrases the model is counting on next to the ones the engine says exist, so a
        /// disagreement between the two shows up in the log rather than as a mysterious plan.
        /// </summary>
        /// <remarks>
        /// Both sides read <c>IsStarPowerEnd</c> off the same post-modifier note track — the model
        /// at <c>ScoreModel.Build</c>, the engine at <c>Guitar/GuitarEngine.cs:263-267</c> — so the
        /// counts should always match. Unison bonuses are modelled as of 2026-09-04
        /// (<see cref="GetUnisonPhrases"/>), so the unison count is logged next to them: it is the
        /// number of phrases the plan expects the engine to pay <em>twice</em> on. Whammy
        /// (<c>docs/sp-path-design.md</c> §1.6) is still unmodelled, so the player's meter can
        /// still run ahead of the plan's — never behind it.
        /// </remarks>
        private void LogStarPowerPathPhrases(StarPowerPath path)
        {
            var ticks = path.PhraseEndTicks;
            int preview = Math.Min(ticks.Count, 12);
            var listed = new System.Text.StringBuilder();
            for (int i = 0; i < preview; i++)
            {
                if (i > 0)
                {
                    listed.Append(", ");
                }

                listed.Append(ticks[i]);
                listed.Append(" (");
                listed.Append(SyncTrack.TickToTime(ticks[i]).ToString("0.000"));
                listed.Append("s)");
            }

            if (ticks.Count > preview)
            {
                listed.Append(", … +");
                listed.Append(ticks.Count - preview);
                listed.Append(" more");
            }

            int engineTotal = Engine is null ? -1 : Engine.EngineStats.TotalStarPowerPhrases;
            int engineUnisons = EngineContainer?.UnisonPhrases?.Count ?? -1;
            YargLogger.LogInfo(
                $"SP path ({Player.Profile.CurrentInstrument}): model counts {ticks.Count} " +
                $"Star Power phrase(s), engine reports {engineTotal}; " +
                $"{path.UnisonPhraseEndTicks.Count} of them are unisons paying a second quarter " +
                $"bar (engine container lists {engineUnisons} unison phrase(s)); quarter bar = " +
                $"{path.TicksPerQuarterSpBar} tick(s). Phrase-end ticks: {listed}. " +
                (path.AssumesWhammy
                    ? "The plan assumes full whammy on every Star Power sustain, so the player's " +
                      "meter usually runs a little behind it."
                    : "Whammy is not modelled, so the player's meter can run ahead of the plan's."));
        }

        private static string DescribeWhammy(StarPowerPath path) =>
            path.AssumesWhammy ? "full whammy" : "no whammy";

        /// <summary>
        /// The player's own Star Power phrases that are part of a unison, in the plain tick-range
        /// form the Unity-free model takes.
        /// </summary>
        /// <remarks>
        /// <c>EngineManager.EngineContainer.UnisonPhrases</c> is the authority, because it is
        /// literally the list the award path matches a phrase hit against
        /// (<c>ParticipantToPhrase[EngineId]</c>, <c>EngineManager.UnisonEvent.cs:340-346</c>). It
        /// is built once at <c>Register</c> from this player's own post-modifier note track and
        /// the whole chart (<c>EngineManager.GetUnisonPhrases</c>), so it does not depend on which
        /// other players happen to be in the run — which is why a single-player run still gets the
        /// bonus, and why the plan is right to assume every unison is awarded: the participant set
        /// the engine counts successes against holds only the registered engines
        /// (<c>UnisonEvent.Success</c>, <c>:122-140</c>).
        /// <para/>
        /// The container is created in <see cref="CreateEngine"/>, which runs before every call
        /// site of this method (<c>TrackPlayer.Initialize</c> and the practice-section rebuild at
        /// <c>TrackPlayer.cs:1615-1628</c>), but the null guard stays: a missing container must
        /// cost the plan its unison bonuses, not the whole overlay.
        /// </remarks>
        private List<SpUnisonPhrase> GetUnisonPhrases()
        {
            var phrases = EngineContainer?.UnisonPhrases;
            if (phrases is null || phrases.Count == 0)
            {
                return null;
            }

            var ranges = new List<SpUnisonPhrase>(phrases.Count);
            foreach (var phrase in phrases)
            {
                ranges.Add(new SpUnisonPhrase(phrase.Tick, phrase.TickEnd));
            }

            return ranges;
        }

        /// <summary>
        /// Whether the Star Power path optimizer understands this player's note track.
        /// </summary>
        /// <remarks>
        /// Only the five-fret highway is modelled (<c>docs/sp-path-design.md</c>), and
        /// <see cref="SixFretGuitarPlayer"/> inherits from this class, so it turns this off.
        /// </remarks>
        protected virtual bool SupportsStarPowerPath => true;

        /// <summary>
        /// Computes the optimal Star Power path for this player's current note track.
        /// </summary>
        /// <remarks>
        /// 5-fret is the only instrument the optimizer models
        /// (<c>docs/sp-path-design.md</c> §"Decisions"), so this is the only player that overrides
        /// it. Everything the model needs is read live: the post-modifier
        /// <see cref="TrackPlayer{TEngine,TNote}.NoteTrack"/> and the
        /// <see cref="EngineParams"/> the engine was actually constructed with.
        /// </remarks>
        public override void RecomputeStarPowerPath()
        {
            if (!StarPowerPathEnabled)
            {
                return;
            }

            // SixFretGuitarPlayer derives from this one (see its own TODO about the coupling), so
            // it would otherwise inherit a path solved by a model that only knows the five-fret
            // highway. Refuse rather than extend: docs/sp-path-design.md scopes the optimizer to
            // 5-fret, so a 6-fret player simply gets no overlay.
            if (!SupportsStarPowerPath)
            {
                SetStarPowerPath(null);
                return;
            }

            // The overlay is off in practice entirely: InterceptInput below swallows every Star
            // Power input while GameManager.IsPractice, so a path could never be followed there.
            // GameManager.InitializeStarPowerPaths already refuses to enable it, but a practice
            // section change re-enters here, so hold the line at both ends.
            if (GameManager.IsPractice)
            {
                SetStarPowerPath(null);
                return;
            }

            if (NoteTrack is null || NoteTrack.Notes.Count == 0 || EngineParams is null)
            {
                SetStarPowerPath(null);
                return;
            }

            // An engine preset with NoStarPowerOverlap strips a whole phrase once any of its notes
            // is hit during Star Power (StripStarPower, BaseEngine.Generic.cs:1164), which the model
            // does not reproduce, so a path there would be wrong. No stock preset sets it; only a
            // custom one can. See docs/sp-path-design.md, "Requires Star Power overlap".
            if (EngineParams.NoStarPowerOverlap)
            {
                YargLogger.LogFormatInfo(
                    "SP path ({0}): skipped, the engine preset does not allow Star Power overlap",
                    Player.Profile.CurrentInstrument);
                SetStarPowerPath(null);
                return;
            }

            try
            {
                var stopwatch = System.Diagnostics.Stopwatch.StartNew();
                // Single whammy earns exactly what full whammy does (SingleWhammyTests), so it
                // implies the whammy plan. Read from the parameters so a replay plans as it was played.
                bool assumeWhammy = SettingsManager.Settings.StarPowerPathWhammy.Value ||
                    SingleWhammyParameters.IsEnabled(EngineParams);
                var path = SpPathOptimizer.Optimize(NoteTrack, SyncTrack, EngineParams,
                    assumeWhammy, GetUnisonPhrases());
                stopwatch.Stop();

                if (path.Activations.Count == 0)
                {
                    YargLogger.LogFormatInfo(
                        "SP path ({0}): no activations — projected {1}, {2} unison phrase(s), " +
                        "{3}, {4} state(s), solved in {5:0.0} ms",
                        Player.Profile.CurrentInstrument, path.ProjectedScore,
                        path.UnisonPhraseEndTicks.Count, DescribeWhammy(path), path.StateCount,
                        stopwatch.Elapsed.TotalMilliseconds);
                }
                else
                {
                    var first = path.Activations[0];
                    // Interpolated rather than LogFormatInfo, which tops out at ten arguments.
                    YargLogger.LogInfo(
                        $"SP path ({Player.Profile.CurrentInstrument}): {path.Activations.Count} " +
                        $"activation(s), first at tick {first.ActivationTick} " +
                        $"({first.ActivationTime:0.000}s, note {first.NoteIndex}), projected " +
                        $"{path.ProjectedScore} (+{path.ScoreGainOverNoActivations} over no Star " +
                        $"Power), {path.UnisonPhraseEndTicks.Count} unison phrase(s), " +
                        $"{DescribeWhammy(path)}, {path.StateCount} state(s), solved in " +
                        $"{stopwatch.Elapsed.TotalMilliseconds:0.0} ms");
                }

                LogStarPowerPathPhrases(path);

                SetStarPowerPath(path);
            }
            catch (Exception e)
            {
                // The overlay is cosmetic; a model that trips over an odd chart must not take the
                // song down with it.
                YargLogger.LogException(e, "SP path: the optimizer failed, hiding the overlay");
                SetStarPowerPath(null);
            }
        }

        /// <summary>
        /// The lanes the Star Power path's activation note occupies, so the marker can ring the
        /// note(s) the player actually has to hit.
        /// </summary>
        /// <remarks>
        /// Full-width notes — open notes without a dedicated lane, and wildcards — contribute
        /// nothing: they already span the highway, which is exactly what the marker's band does,
        /// so a ring around them would only draw a second copy of the band.
        /// </remarks>
        protected override void GetActivationLaneXPositions(int noteIndex, List<float> xPositions)
        {
            if (Notes is null || noteIndex < 0 || noteIndex >= Notes.Count)
            {
                return;
            }

            foreach (var note in Notes[noteIndex].AllNotes)
            {
                if (NoteIsFullWidth(note))
                {
                    continue;
                }

                // Centred rather than thrown: a fret with no highway position must not take the
                // song down over a cosmetic ring.
                float lane = GetLanePositionOrCentered(note.Fret);

                // The same arithmetic TrackElement.GetElementX does; duplicated because that is
                // protected on the element, not the player.
                xPositions.Add(TRACK_WIDTH / LaneCount * (lane + 1)
                    - TRACK_WIDTH / 2f - 1f / LaneCount);
            }
        }

        protected override GuitarEngine CreateEngine()
        {
            // If on bass, replace the star multiplier threshold
            bool isBass = Player.Profile.CurrentInstrument == GetBassInstrument();
            if (isBass)
            {
                StarMultiplierThresholds = BassStarMultiplierThresholds;
            }

            if (!Player.IsReplay)
            {
                EngineParams = GetEnginePreset().Create(StarMultiplierThresholds, SoloBonusStarMultiplierThresholds, isBass);
                if (SettingsManager.Settings.SingleWhammy.Value && !Player.Profile.IsBot)
                {
                    EngineParams = SingleWhammyParameters.WithSingleWhammy(EngineParams);
                }

                if (_tremoloLaneStretch > 0)
                {
                    // The replay stores the lane window rounded to the microsecond, so play
                    // on the rounded value too and the replay runs on exactly what this did
                    EngineParams = TremoloLaneParameters.Strip(
                        TremoloLaneParameters.Encode(EngineParams, _tremoloLaneStretch));
                }
            }
            else
            {
                // The engine runs on the plain parameters; the tremolo lane code is only
                // for the replay file
                EngineParams = TremoloLaneParameters.Strip(
                    (GuitarEngineParameters)Player.EngineParameterOverride);
            }

            FretToMostRecentTime = CreateFretToMostRecentTime();

            if (EngineContainer != null)
            {
                GameManager.EngineManager.Unregister(EngineContainer);
                EngineContainer = null;
            }

            var engine = BuildEngine(EngineParams);
            EngineContainer = GameManager.EngineManager.Register(engine, NoteTrack, Chart, Player.RockMeterPreset);

            HitWindow = EngineParams.HitWindow;

            YargLogger.LogFormatDebug("Note count: {0}", NoteTrack.Notes.Count);

            engine.OnNoteHit += OnNoteHit;
            engine.OnNoteMissed += OnNoteMissed;
            engine.OnOverstrum += OnOverhit;

            engine.OnSustainStart += OnSustainStart;
            engine.OnSustainEnd += OnSustainEnd;

            engine.OnSoloStart += OnSoloStart;
            engine.OnSoloEnd += OnSoloEnd;

            engine.OnCodaStart += OnCodaStart;
            engine.OnCodaEnd += OnCodaEnd;

            engine.OnStarPowerPhraseHit += OnStarPowerPhraseHit;
            engine.OnStarPowerPhraseMissed += OnStarPowerPhraseMissed;
            engine.OnStarPowerStatus += OnStarPowerStatus;
            engine.OnStarPowerReady += OnStarPowerReady;

            engine.OnCountdownChange += OnCountdownChange;

            EngineContainer.OnHappinessOverFail += OnHappinessOverFail;
            EngineContainer.OnHappinessNearFail += OnHappinessNearFail;

            return engine;
        }

        protected override void FinishInitialization()
        {
            base.FinishInitialization();

            MakeHighwayOrdering();

            InitializeIndicatorStripes();
            InitializeFretArray();

            if (Player.Profile.RangeEnabled)
            {
                _allRangeShiftEvents = FiveFretRangeShift.GetRangeShiftEvents(NoteTrack);
                InitializeRangeShift();
            }

            LaneElement.DefineLaneScale(Player.Profile.CurrentInstrument, LaneCount);

            GameManager.BeatEventHandler.Visual.Subscribe(_fretArray.PulseFretColors, BeatEventType.StrongBeat);
        }

        protected virtual void InitializeIndicatorStripes()
        {
            IndicatorStripes.Initialize(Player.EnginePreset.FiveFretGuitar);
        }

        protected virtual void InitializeFretArray()
        {
            _fretArray.Initialize(
                HighwayOrdering,
                LaneCount,
                null,
                Player.ColorProfile.FiveFretGuitar,
                Player.ThemePreset,
                VisualStyle.FiveFretGuitar
            );
        }

        protected override void ResetDifficulty(double time)
        {
            Engine.ReplaceChart(NoteTrack);

            if (Player.Profile.RangeEnabled)
            {
                _allRangeShiftEvents = FiveFretRangeShift.GetRangeShiftEvents(NoteTrack);
                ResetRangeShift(GameManager.VisualTime);
            }

            _fretArray.ResetAll();
            base.ResetDifficulty(time);
        }

        public override void ResetPracticeSection()
        {
            base.ResetPracticeSection();
            ResetRangeShift(_practiceSectionStartTime);

            _fretArray.ResetAll();
        }

        public override void SetPracticeSection(uint start, uint end)
        {
            base.SetPracticeSection(start, end);

            // This will set the current range correctly
            _practiceSectionStartTime = SyncTrack.TickToTime(start);
            ResetRangeShift(_practiceSectionStartTime);
        }

        protected override void ResetLastHitTimes()
        {
            foreach (var fret in HighwayOrdering.Keys)
            {
                FretToMostRecentTime[fret] = 0;
            }
        }

        public override void SetReplayTime(double time)
        {
            ResetRangeShift(time);
            base.SetReplayTime(time);
        }

        protected override void UpdateVisuals(double visualTime)
        {
            // Update coda lane emissions if necessary
            if (Engine.IsCodaActive)
            {
                UpdateBreLaneEmissions(visualTime);
            }

            base.UpdateVisuals(visualTime);
            UpdateRangeShift(visualTime);
            UpdateFretArray();
        }

        /// <summary>
        /// Sets the emission color of BRE lanes depending on the currently available score value.
        /// One BRE lane per fret, lit by the most recent time that fret was pressed.
        /// </summary>
        protected virtual void UpdateBreLaneEmissions(double visualTime)
        {
            foreach (var (breLaneIndex, highwayOrderingIndex) in HighwayOrdering)
            {
                var mostRecentTime = FretToMostRecentTime[breLaneIndex];
                var normalizedTimeSinceLastHit = CodaSection.GetNormalizedTimeSinceLastHit(visualTime, mostRecentTime);
                BRELanes[highwayOrderingIndex].SetEmissionColor(normalizedTimeSinceLastHit);
            }
        }

        public void UpdateRangeShift(double visualTime)
        {
            if (!_rangeShiftEventQueue.TryPeek(out var nextShift))
            {
                return;
            }

            if (_shiftIndicators.TryPeek(out var shiftIndicator) && shiftIndicator.Time <= visualTime + SpawnTimeOffset)
            {
                // The range indicator is dealt with in its own function
                if (shiftIndicator.RangeIndicator)
                {
                    SpawnRangeIndicator(nextShift);
                    return;
                }
                if (!_shiftIndicatorPool.CanSpawnAmount(1))
                {
                    return;
                }

                var poolable = _shiftIndicatorPool.TakeWithoutEnabling();
                if (poolable == null)
                {
                    YargLogger.LogWarning("Attempted to spawn shift indicator, but it's at its cap!");
                    return;
                }

                YargLogger.LogDebug("Shift indicator spawned!");

                ((GuitarShiftIndicatorElement) poolable).RangeShiftIndicator = shiftIndicator;
                poolable.EnableFromPool();

                _shiftIndicators.Dequeue();

                if (!_fretPulseStarting)
                {
                    _fretPulseStarting = true;
                    _fretPulseStartTime = nextShift.Time - (nextShift.BeatDuration * SHIFT_INDICATOR_MEASURES_BEFORE);
                }
            }

            if (_fretPulseStarting && _fretPulseStartTime <= visualTime)
            {
                for (var i = nextShift.Position; i < nextShift.Position + nextShift.Size; i++)
                {
                    _fretArray.SetFretColorPulse(i, true, (float) nextShift.BeatDuration);
                }

                _fretPulseStarting = false;
            }


            // Turn off the pulsing and switch active frets now that we're in the new range
            if (nextShift.Time <= visualTime)
            {
                _rangeShiftEventQueue.Dequeue();
                foreach (var fretIndex in HighwayOrdering.Keys)
                {
                    _fretArray.SetFretColorPulse(fretIndex, false, (float) nextShift.BeatDuration);
                }

                _fretPulseStarting = false;
                CurrentRange = nextShift;
                SetActiveFretsForShiftEvent(nextShift);
            }
        }

        private void ResetRangeShift(double time)
        {
            if (!Player.Profile.RangeEnabled)
            {
                return;
            }

            // Despawn shift indicators and rebuild the shift queues based on the replay time
            _rangeShiftEventQueue.Clear();
            _shiftIndicators.Clear();
            _shiftIndicatorPool.ReturnAllObjects();
            _rangeIndicatorPool.ReturnAllObjects();
            InitializeRangeShift(time);

        }

        protected virtual void UpdateFretArray()
        {
            for (var action = GuitarAction.GreenFret; action <= GetFretActionMax(); action++)
            {
                _fretArray.SetPressed(GetFretIndex((int)action), Engine.IsFretHeld(action));
            }

            if (UsingOpenLane) {
                var openInputDelta = GameManager.VisualTime - FretToMostRecentTime[(int)FiveFretGuitarFret.Open];


                _fretArray.SetPressedImpulse(
                    (int) FiveFretGuitarFret.Open,
                    _openSustaining || (openInputDelta < DEDICATED_OPEN_FLASH_HOLD_DURATION),
                    Fret.AnimType.CorrectNormal
                );
            }
        }

        protected virtual GuitarAction GetFretActionMax() => GuitarAction.OrangeFret;

        private void SpawnRangeIndicator(FiveFretRangeShift nextShift)
        {
            if (!_rangeIndicatorPool.CanSpawnAmount(1))
            {
                return;
            }

            var poolable = _rangeIndicatorPool.TakeWithoutEnabling();
            if (poolable == null)
            {
                YargLogger.LogWarning("Attempted to spawn range indicator, but it's at its cap!");
                return;
            }

            YargLogger.LogDebug("Range indicator spawned!");

            ((GuitarRangeIndicatorElement) poolable).RangeShift = nextShift;
            poolable.EnableFromPool();

            _shiftIndicators.Dequeue();
        }

        public override void SetStemMuteState(bool muted)
        {
            if (IsStemMuted != muted)
            {
                GameManager.ChangeStemMuteState(_stem, muted);
                IsStemMuted = muted;
            }
        }

        public override void SetStarPowerFX(bool active)
        {
            GameManager.ChangeStemReverbState(_stem, active);
        }

        protected override void ResetVisuals()
        {
            base.ResetVisuals();

            StrikelineAnimator.SetSustaining(false);
            _fretArray.ResetAll();
        }

        protected override void InitializeSpawnedNote(IPoolable poolable, GuitarNote note)
        {
            ((FiveFretGuitarNoteElement) poolable).NoteRef = note;
        }

        protected override void InitializeSpawnedLane(LaneElement lane, GuitarNote note)
        {
            lane.SetAppearance(
                Player.Profile.CurrentInstrument,
                note.LaneNote,
                GetLanePositionOrCentered(note.Fret),
                LaneCount,
                Player.ColorProfile.FiveFretGuitar.GetNoteColor(note.Fret).ToUnityColor()
            );
        }

        // TrackPlayer doesn't know how each player subclass handles highway orderings; all it knows
        // is the number of BRE lanes. It's naively giving us laneIndices from 0 to n, where n is
        // LaneCount-1. 0 represents the left side of the highway and n represents the right. That's
        // the position that's represented by the values in _highwayOrdering, but we want to operate
        // over the dictionary keys, not values. Thus, we need to answer the question of "what fret
        // lives at the position we're being given?"
        protected override void InitializeBRELane(LaneElement lane, int laneIndex)
        {
            int lanedFret = -1;

            foreach (var (fret, position) in HighwayOrdering)
            {
                if (position == laneIndex)
                {
                    lanedFret = fret;
                    break;
                }
            }

            if (lanedFret == -1)
            {
                YargLogger.LogError("Tried to make a BRE lane for a fret with no highway position.");
                return;
            }


            lane.SetAppearance(
                Player.Profile.CurrentInstrument,
                lanedFret,
                laneIndex,
                LaneCount,
                Player.ColorProfile.FiveFretGuitar.GetNoteColor(lanedFret).ToUnityColor());
        }

        protected override void ModifyLaneFromNote(LaneElement lane, GuitarNote note)
        {
            if (NoteIsFullWidth(note))
            {
                lane.ToggleFullWidth(true);
            }
            else
            {
                lane.MultiplyScale(0.85f);
            }
        }

        protected override void RescaleLanesForBRE()
        {
            LaneElement.DefineLaneScale(Player.Profile.CurrentInstrument, LaneCount, true);
        }

        private void OnLaneHit(int action)
        {
            var asFret = GetFretIndex(action);

            FretToMostRecentTime[asFret] = GameManager.VisualTime;

            if (asFret is (int)FiveFretGuitarFret.Open && !UsingOpenLane)
            {
                _fretArray.PlayFullWidthHitAnimation();
            }
            else
            {
                _fretArray.PlayCodaHitAnimation((int) asFret);
            }
        }

        protected override void OnCodaStart(CodaSection coda)
        {
            base.OnCodaStart(coda);
            CurrentCoda.OnLaneHit += OnLaneHit;

            CurrentCoda.SetLaneIndexes(new()
            {
                // Open forwards its inputs to the green scoring zone
                { YargFiveFretGuitarEngine.OPEN_BRE_INPUT, (int)FiveFretGuitarFret.Green },
                { (int)GuitarAction.GreenFret, (int)FiveFretGuitarFret.Green },
                { (int)GuitarAction.RedFret, (int)FiveFretGuitarFret.Red },
                { (int)GuitarAction.YellowFret, (int)FiveFretGuitarFret.Yellow },
                { (int)GuitarAction.BlueFret, (int)FiveFretGuitarFret.Blue },
                { (int)GuitarAction.OrangeFret, (int)FiveFretGuitarFret.Orange },
            });

            _fretArray.SetBreMode(true);
        }

        protected override void OnCodaEnd(CodaSection coda)
        {
            base.OnCodaEnd(coda);
            CurrentCoda.OnLaneHit -= OnLaneHit;

            _fretArray.SetBreMode(false);
        }

        protected override void OnNoteHit(int index, GuitarNote chordParent)
        {
            base.OnNoteHit(index, chordParent);

            if (GameManager.Paused) return;

            foreach (var note in chordParent.AllNotes)
            {
                (NotePool.GetByKey(note) as FiveFretGuitarNoteElement)?.HitNote();

                if (NoteIsFullWidth(note))
                {
                    _fretArray.PlayFullWidthHitAnimation();
                }
                else
                {
                    if (note.Fret is (int) FiveFretGuitarFret.Open)
                    {
                        FretToMostRecentTime[(int)FiveFretGuitarFret.Open] = GameManager.VisualTime;
                    }

                    _fretArray.PlayHitAnimation(note.Fret);
                }
            }
        }

        protected override void OnNoteMissed(int index, GuitarNote chordParent)
        {
            base.OnNoteMissed(index, chordParent);

            foreach (var note in chordParent.AllNotes)
            {
                (NotePool.GetByKey(note) as FiveFretGuitarNoteElement)?.MissNote();
            }
        }

        protected override void OnOverhit()
        {
            base.OnOverhit();

            if (GameManager.IsSeekingReplay)
            {
                return;
            }

            if (SettingsManager.Settings.OverstrumAndOverhitSoundEffects.Value)
            {
                const int MIN = (int) SfxSample.Overstrum1;
                const int MAX = (int) SfxSample.Overstrum4;

                var randomOverstrum = (SfxSample) Random.Range(MIN, MAX + 1);
                GlobalAudioHandler.PlaySoundEffect(randomOverstrum);
            }

            // To check if held frets are valid
            GuitarNote currentNote = null;
            if (Engine.NoteIndex < Notes.Count)
            {
                var note = Notes[Engine.NoteIndex];

                // Don't take the note if it's not within the hit window
                // TODO: Make BaseEngine.IsNoteInWindow public and use that instead
                var (frontEnd, backEnd) = Engine.CalculateHitWindow();
                if (Engine.CurrentTime >= (note.Time + frontEnd) && Engine.CurrentTime <= (note.Time + backEnd))
                {
                    currentNote = note;
                }
            }

            // Play miss animation for every held fret that does not match the current note
            bool anyHeld = false;
            for (var action = GuitarAction.GreenFret; action <= GetFretActionMax(); action++)
            {
                if (!Engine.IsFretHeld(action))
                {
                    continue;
                }

                anyHeld = true;

                if (currentNote == null || (currentNote.NoteMask & (1 << (int) action)) == 0)
                {
                    _fretArray.PlayMissAnimation(GetFretIndex((int)action));
                }
            }

            // Play open-strum miss if no frets are held
            if (!anyHeld)
            {
                if (UsingOpenLane)
                {
                    _fretArray.PlayMissAnimation((int)FiveFretGuitarFret.Open);
                    FretToMostRecentTime[(int)FiveFretGuitarFret.Open] = GameManager.VisualTime;
                }
                else
                {
                    _fretArray.PlayFullWidthMissAnimation();
                }
            }
        }

        protected virtual void OnSustainStart(GuitarNote parent)
        {
            foreach (var note in parent.AllNotes)
            {
                if (parent.IsDisjoint && parent != note) continue;

                if (note.Fret is (int) FiveFretGuitarFret.Open)
                {
                    _openSustaining = true;
                }

                if (NoteIsFullWidth(note))
                {
                    if (note.Fret is (int) FiveFretGuitarFret.Open)
                    {
                        StrikelineAnimator.SetParticleColor(Player.ColorProfile.FiveFretGuitar.GetNoteColor(note.Fret).ToUnityColor());
                    }
                    else
                    {
                        StrikelineAnimator.SetParticleRainbow();
                    }

                    StrikelineAnimator.SetSustaining(true);
                }
                else
                {
                    _fretArray.SetSustained(note.Fret, true);
                }

                _sustainCount++;
            }
        }

        protected virtual void OnSustainEnd(GuitarNote parent, double timeEnded, bool finished)
        {
            NoteSustainEnded(parent, !parent.IsDisjoint);

            foreach (var note in parent.AllNotes)
            {
                if (parent.IsDisjoint && parent != note) continue;

                (NotePool.GetByKey(note) as FiveFretGuitarNoteElement)?.SustainEnd(finished);

                if (note.Fret is (int) FiveFretGuitarFret.Open)
                {
                    _openSustaining = false;
                }

                if (NoteIsFullWidth(note))
                {
                    StrikelineAnimator.SetSustaining(false);
                }
                else
                {
                    _fretArray.SetSustained(note.Fret, false);
                }

                _sustainCount--;
            }

            if (!finished)
            {
                if (!parent.IsDisjoint || _sustainCount == 0)
                {
                    SetStemMuteState(true);
                }
            }

            if (_sustainCount == 0)
            {
                WhammyFactor = 0;
                GameManager.ChangeStemWhammyPitch(_stem, 0);
            }
        }

        protected override void OnStarPowerPhraseMissed()
        {
            base.OnStarPowerPhraseMissed();
            foreach (var note in NotePool.AllSpawned)
            {
                (note as FiveFretGuitarNoteElement)?.OnStarPowerUpdated();
            }
        }

        private readonly StrumReboundFilter _strumReboundFilter = new();

        /// <summary>
        /// The average stretch length tremolo lanes were detected with on this player's track,
        /// or 0 if detection didn't run. Set in <see cref="GetNotes"/>.
        /// </summary>
        private int _tremoloLaneStretch;

        protected override bool InterceptInput(ref GameInput input)
        {
            // Ignore SP in practice mode
            if (input.GetAction<GuitarAction>() == GuitarAction.StarPower && GameManager.IsPractice) return true;

            // Drop the opposite strum a strum bar sends when it swings back past centre. Done
            // here so neither the engine nor the replay ever sees it.
            var action = input.GetAction<GuitarAction>();
            if (action is GuitarAction.StrumUp or GuitarAction.StrumDown)
            {
                double window = SettingsManager.Settings.StrumReboundFilter.Value / 1000.0;
                if (_strumReboundFilter.ShouldDrop(action == GuitarAction.StrumUp, input.Button,
                    input.Time, window))
                {
                    return true;
                }
            }

            return false;
        }

        protected override void OnInputQueued(GameInput input)
        {
            base.OnInputQueued(input);

            // Update the whammy factor
            if (_sustainCount > 0 && input.GetAction<GuitarAction>() == GuitarAction.Whammy)
            {
                WhammyFactor = Mathf.Clamp01(input.Axis);
                GameManager.ChangeStemWhammyPitch(_stem, WhammyFactor);
            }
        }

        public override (ReplayFrame Frame, ReplayStats Stats) ConstructReplayData()
        {
            var frameParams = _tremoloLaneStretch > 0
                ? TremoloLaneParameters.Encode(EngineParams, _tremoloLaneStretch)
                : EngineParams;
            var frame = new ReplayFrame(Player.Profile, frameParams, Engine.EngineStats, ReplayInputs.ToArray());
            return (frame, Engine.EngineStats.ConstructReplayStats(Player.Profile.Name, Player.IsReplay));
        }


        private void InitializeRangeShift(double time = 0)
        {
            var firstShiftAfterFirstNote = false;
            _rangeShiftEventQueue.Clear();
            // Default to all frets on
            SetDefaultActiveFrets();

            // No range shifts, so just return
            if (_allRangeShiftEvents.Length < 1)
            {
                return;
            }

            // Now that we know there is at least one range shift, figure out if it is after the first note
            if (Notes.Count > 0 && _allRangeShiftEvents[0].Time > Notes[0].Time)
            {
                firstShiftAfterFirstNote = true;
            }

            if (_allRangeShiftEvents.Length == 1)
            {
                // There are no actual shifts (or we aren't shifting because of range compression), but we should dim unused frets
                CurrentRange = _allRangeShiftEvents[0];
                // If the range shift is after the first note, leave all the frets on because chart is broke
                if (!firstShiftAfterFirstNote)
                {
                    SetActiveFretsForShiftEvent(CurrentRange);
                }

                return;
            }

            // Turns out that we have range shifts that need indicators
            var firstEvent = _allRangeShiftEvents[0];

            FiveFretRangeShift mostRecentEvent = firstEvent;

            // Only queue range shifts that happen after time
            for (int i = 1; i < _allRangeShiftEvents.Length; i++)
            {
                FiveFretRangeShift e = _allRangeShiftEvents[i];
                // These have no visible effect on the track, so we just
                // want to make sure any that are current or in the future are queued
                // and to figure out which was the most recent event
                if (e.Time >= time)
                {
                    _rangeShiftEventQueue.Enqueue(e);
                    continue;
                }

                if (e.Time > mostRecentEvent.Time)
                {
                    mostRecentEvent = e;
                }
            }

            CurrentRange = mostRecentEvent;
            if (time < mostRecentEvent.Time)
            {
                // If we get here, the only range shifts are in the future
                SetDefaultActiveFrets();
            }
            else
            {
                SetActiveFretsForShiftEvent(CurrentRange);
            }

            // Figure out where the indicators should go
            var beatlines = Beatlines
                .Where(i => i.Type is BeatlineType.Measure or BeatlineType.Strong)
                .ToList();

            _shiftIndicators.Clear();
            var lastShiftRange = mostRecentEvent;
            int beatlineIndex = 0;

            foreach (var shift in _rangeShiftEventQueue.ToList())
            {
                if (shift.Position == lastShiftRange.Position && shift.Size == lastShiftRange.Size)
                {
                    continue;
                }

                // When shift.Position and lastShiftRange.Position are the same, this result doesn't matter because
                // the shift indicator won't be displayed, so it's OK that neither of these are <= or >=
                var shiftRight = Player.Profile.LeftyFlip
                    ? shift.Position < lastShiftRange.Position
                    : shift.Position > lastShiftRange.Position;

                double lastBeatTime = 0;
                double firstBeatTime = double.MaxValue;

                // Find the first beatline index after the range shift
                for (; beatlineIndex < beatlines.Count; beatlineIndex++)
                {
                    if (beatlines[beatlineIndex].Time > shift.Time)
                    {
                        lastBeatTime = beatlines[beatlineIndex].Time;
                        break;
                    }
                }

                // Add the indicators before the range shift
                // While we're doing this, figure out the time between beats
                for (int i = SHIFT_INDICATOR_MEASURES_BEFORE; i > 0; i--)
                {
                    var realIndex = beatlineIndex - i;

                    // If the indicator is before any measures, skip
                    if (realIndex < 0)
                    {
                        break;
                    }

                    firstBeatTime = beatlines[realIndex].Time < firstBeatTime ? beatlines[realIndex].Time : firstBeatTime;

                    _shiftIndicators.Enqueue(new RangeShiftIndicator
                    {
                        Time = beatlines[realIndex].Time,
                        RightSide = shiftRight,
                        Offset = shift.Position < lastShiftRange.Position ? shift.Position - 1 : 5 - shift.Position - shift.Size + 1,
                        RangeIndicator = i == 1 && !(shift.Position == lastShiftRange.Position && shift.Size == lastShiftRange.Size),
                    });
                }

                lastShiftRange = shift;

                // In case we have no samples for this shift event, 0.5 is a reasonable default
                shift.BeatDuration = firstBeatTime < double.MaxValue ? (lastBeatTime - firstBeatTime) / SHIFT_INDICATOR_MEASURES_BEFORE : 0.5;
            }
        }

        public bool NoteIsFullWidth(GuitarNote note)
        {
            return note.Fret switch
            {
                (int) FiveFretGuitarFret.Open => !UsingOpenLane,
                (int) FiveFretGuitarFret.Wildcard => true,
                _ => false
            };
        }

        private void SetActiveFretsForShiftEvent(FiveFretRangeShift range)
        {
            var newFrets = new List<int>();

            int start = range.Position;
            int end = start + range.Size;
            for (int i = start; i < end; i++)
            {
                newFrets.Add(i);
            }

            if (!newFrets.SequenceEqual(_activeFrets))
            {
                _activeFrets = newFrets;
                _fretArray.UpdateFretActiveState(_activeFrets);
            }
        }

        private void SetDefaultActiveFrets()
        {
            var newFrets = new List<int>();
            foreach (var fretIdx in HighwayOrdering.Keys)
            {
                newFrets.Add(fretIdx);
            }

            if (!newFrets.SequenceEqual(_activeFrets))
            {
                _activeFrets = newFrets;
                _fretArray.UpdateFretActiveState(_activeFrets);
            }
        }

        protected virtual void MakeHighwayOrdering()
        {
            UsingOpenLane = GryboHighwayHelpers.ShouldUseOpenLane(Player.Profile.OpenLaneDisplayType, NoteTrack.Notes);

            LaneCount = UsingOpenLane ? 6 : 5;
            BRELanes = new LaneElement[LaneCount];

            switch ((UsingOpenLane, Player.Profile.LeftyFlip))
            {
                case (false, false):
                    HighwayOrdering = GryboHighwayHelpers.DEFAULT_HIGHWAY_ORDERING;
                    break;
                case (false, true):
                    HighwayOrdering = GryboHighwayHelpers.LEFTY_HIGHWAY_ORDERING;
                    break;
                case (true, false):
                    HighwayOrdering = GryboHighwayHelpers.OPEN_LANE_HIGHWAY_ORDERING;
                    break;
                case (true, true):
                    HighwayOrdering = GryboHighwayHelpers.OPEN_LANE_LEFTY_HIGHWAY_ORDERING;
                    break;
            }
        }
    }
}

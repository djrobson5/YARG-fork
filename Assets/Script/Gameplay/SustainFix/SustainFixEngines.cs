// NO UnityEngine REFERENCES IN THIS FOLDER: tools/SpPathTests compiles it headlessly.

using System;
using YARG.Core.Chart;
using YARG.Core.Engine;
using YARG.Core.Engine.Guitar;
using YARG.Core.Engine.Guitar.Engines;
using YARG.Core.Engine.Keys;
using YARG.Core.Engine.Keys.Engines;

namespace YARG.Gameplay.SustainFix
{
    // LOCAL FIX, to be dropped when upstream fixes it in YARG.Core (0ddc6667 has the bug).
    //
    // A sustain's burst pays it through to TickEnd and sets HasFinishedScoring, but leaves BaseTick
    // where the last rebase put it. RebaseSustains has no HasFinishedScoring guard, so any rebase
    // between the burst and the sustain leaving ActiveSustains - which every note hit triggers
    // through UpdateMultiplier - pays the final segment a second time. A sustain that ends on the
    // next note's tick is enough.
    //
    // The fork never modifies YARG.Core, so the game runs these subclasses instead of the stock
    // engines. YARG.Core's ReplayAnalyzer still re-simulates on the stock ones and so scores the
    // same inputs higher, which makes any replay with a sustain instrument in it unverifiable
    // (AppliesTo) until the fix is upstream.
    public static class SustainFix
    {
        /// <summary>
        /// Whether a player with these engine parameters runs one of the engines below, and so
        /// cannot be reproduced by the stock replay analyzer.
        /// </summary>
        public static bool AppliesTo(BaseEngineParameters parameters) =>
            parameters is GuitarEngineParameters or KeysEngineParameters;

        /// <summary>
        /// Moves the base tick of every sustain that has already been paid in full up to the
        /// rebase tick, so the stock <c>RebaseSustains</c> finds nothing left to pay on it.
        /// </summary>
        public static void SkipFinishedSustains<TNote>(SustainList<TNote> sustains, uint baseTick)
            where TNote : Note<TNote>
        {
            for (int i = 0; i < sustains.Count; i++)
            {
                ref var sustain = ref sustains[i];
                if (sustain.HasFinishedScoring)
                {
                    sustain.BaseTick = Math.Clamp(baseTick, sustain.Note.Tick, sustain.Note.TickEnd);
                }
            }
        }
    }

    public class SustainFixFiveFretGuitarEngine : YargFiveFretGuitarEngine
    {
        public SustainFixFiveFretGuitarEngine(InstrumentDifficulty<GuitarNote> chart,
            SyncTrack syncTrack, GuitarEngineParameters engineParameters, bool isBot)
            : base(chart, syncTrack, engineParameters, isBot)
        {
        }

        protected override void RebaseSustains(uint baseTick)
        {
            SustainFix.SkipFinishedSustains(ActiveSustains, baseTick);
            base.RebaseSustains(baseTick);
        }
    }

    public class SustainFixSixFretGuitarEngine : YargSixFretGuitarEngine
    {
        public SustainFixSixFretGuitarEngine(InstrumentDifficulty<GuitarNote> chart,
            SyncTrack syncTrack, GuitarEngineParameters engineParameters, bool isBot)
            : base(chart, syncTrack, engineParameters, isBot)
        {
        }

        protected override void RebaseSustains(uint baseTick)
        {
            SustainFix.SkipFinishedSustains(ActiveSustains, baseTick);
            base.RebaseSustains(baseTick);
        }
    }

    public class SustainFixFiveLaneKeysEngine : YargFiveLaneKeysEngine
    {
        public SustainFixFiveLaneKeysEngine(InstrumentDifficulty<GuitarNote> chart,
            SyncTrack syncTrack, KeysEngineParameters engineParameters, bool isBot)
            : base(chart, syncTrack, engineParameters, isBot)
        {
        }

        protected override void RebaseSustains(uint baseTick)
        {
            SustainFix.SkipFinishedSustains(ActiveSustains, baseTick);
            base.RebaseSustains(baseTick);
        }
    }

    public class SustainFixProKeysEngine : YargProKeysEngine
    {
        public SustainFixProKeysEngine(InstrumentDifficulty<ProKeysNote> chart,
            SyncTrack syncTrack, KeysEngineParameters engineParameters, bool isBot)
            : base(chart, syncTrack, engineParameters, isBot)
        {
        }

        protected override void RebaseSustains(uint baseTick)
        {
            SustainFix.SkipFinishedSustains(ActiveSustains, baseTick);
            base.RebaseSustains(baseTick);
        }
    }
}

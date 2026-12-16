// NO UnityEngine REFERENCES IN THIS FOLDER: tools/SpPathTests compiles it headlessly.

using System;
using System.Collections.Generic;
using YARG.Core.Chart;
using YARG.Core.Engine;
using YARG.Core.Engine.Guitar;

namespace YARG.Gameplay.TremoloLanes
{
    /// <summary>How readily <see cref="TremoloLaneDetector"/> turns a fast passage into lanes.</summary>
    public enum TremoloLaneDetection
    {
        Off = 0,

        /// <summary>Same-fret stretches in a passage must average 4 notes.</summary>
        Standard = 4,

        /// <summary>Same-fret stretches in a passage must average 8 notes.</summary>
        LongOnly = 8,
    }

    /// <summary>
    /// Marks tremolo lanes on a five-fret chart whose author marked none.
    /// <para/>
    /// Lanes are a charted feature: the engine and the highway only act on the
    /// <see cref="NoteFlags.Tremolo"/>, <see cref="NoteFlags.LaneStart"/> and
    /// <see cref="NoteFlags.LaneEnd"/> note flags, which YARG.Core's loader sets from the chart's
    /// lane markers. Charts made before Rock Band 3 have no markers, so their tremolo passages
    /// play as plain notes. This sets the same flags the loader would, on a player's own copy of
    /// the track, so everything downstream is stock.
    /// <para/>
    /// <b>The rule.</b> A <i>passage</i> is a run of evenly spaced notes, <see cref="MIN_NOTES"/>
    /// or more, spaced between <see cref="MIN_GAP_SECONDS"/> and <see cref="MAX_GAP_SECONDS"/>.
    /// Inside it, each <i>stretch</i> of one repeated fret or chord, two notes or longer, becomes
    /// a lane; a lane ends where the next begins, which the engine supports. A passage only
    /// qualifies when <see cref="MIN_LANE_SHARE"/> of its notes sit in such stretches and the
    /// stretches average the chosen length, which is what tells a tremolo with the odd two-note
    /// detour from a riff that changes fret every couple of notes.
    /// <para/>
    /// The numbers come from a survey of 602 charted tremolo lanes (see
    /// <c>docs/open-items.md</c>): charters mark lanes from about 50 to 143 ms a note.
    /// </summary>
    public static class TremoloLaneDetector
    {
        public const int MIN_NOTES = 12;
        public const double MIN_GAP_SECONDS = 0.040;
        public const double MAX_GAP_SECONDS = 0.125;
        public const double MIN_LANE_SHARE = 0.8;

        /// <summary>
        /// Flags the detected lanes on <paramref name="track"/> in place.
        /// </summary>
        /// <param name="resolution">The chart's ticks per quarter note.</param>
        /// <param name="minAverageStretch">The average same-fret stretch a passage needs.</param>
        /// <returns>The number of lanes marked. Zero if the track already has charted lanes.</returns>
        public static int Apply(InstrumentDifficulty<GuitarNote> track, uint resolution,
            int minAverageStretch)
        {
            var notes = track.Notes;
            if (minAverageStretch <= 0 || notes.Count < MIN_NOTES)
            {
                return 0;
            }

            // A chart whose author used lanes is left exactly as authored
            foreach (var note in notes)
            {
                if (note.IsLane)
                {
                    return 0;
                }
            }

            // Two ticks at the usual 480, so a run quantised a tick off still counts as even
            long tolerance = Math.Max(1, resolution / 240);

            int lanes = 0;
            int i = 0;
            while (i < notes.Count - 1)
            {
                // A passage can't open on a tap any more than continue through one
                if (notes[i].IsTap)
                {
                    i++;
                    continue;
                }

                long gap = (long) notes[i + 1].Tick - notes[i].Tick;

                int j = i;
                while (j < notes.Count - 1 && CanFollow(notes[j], notes[j + 1], gap, tolerance))
                {
                    j++;
                }

                if (j == i)
                {
                    i++;
                    continue;
                }

                int marked = MarkPassage(notes, i, j, minAverageStretch);
                lanes += marked;

                // The last note of a run can open the next one at a different spacing, but not
                // once it has been made the end of a lane
                i = marked > 0 ? j + 1 : j;
            }

            return lanes;
        }

        private static bool CanFollow(GuitarNote previous, GuitarNote next, long gap, long tolerance)
        {
            if (Math.Abs(((long) next.Tick - previous.Tick) - gap) > tolerance)
            {
                return false;
            }

            // The loader zeroes sustains inside a lane, which would change the score. A sustain
            // can only close a passage
            if (HasSustain(previous))
            {
                return false;
            }

            // Tap sections are not strummed. A hammer-on may only open a stretch (a fret change
            // this fast is a natural one); a forced one on a repeated note is not a strum either
            if (next.IsTap || (next.NoteMask == previous.NoteMask && !next.IsStrum))
            {
                return false;
            }

            return true;
        }

        private static bool HasSustain(GuitarNote note)
        {
            foreach (var child in note.AllNotes)
            {
                if (child.IsSustain)
                {
                    return true;
                }
            }

            return false;
        }

        private static int MarkPassage(List<GuitarNote> notes, int first, int last,
            int minAverageStretch)
        {
            int count = last - first + 1;
            if (count < MIN_NOTES)
            {
                return 0;
            }

            double averageGap = (notes[last].Time - notes[first].Time) / (count - 1);
            if (averageGap < MIN_GAP_SECONDS || averageGap > MAX_GAP_SECONDS)
            {
                return 0;
            }

            // Measure the stretches before touching anything
            int stretches = 0;
            int notesInLanes = 0;
            for (int start = first; start <= last;)
            {
                int end = StretchEnd(notes, start, last);
                stretches++;
                if (end > start)
                {
                    notesInLanes += end - start + 1;
                }

                start = end + 1;
            }

            if (notesInLanes < MIN_LANE_SHARE * count || count < (long) minAverageStretch * stretches)
            {
                return 0;
            }

            int lanes = 0;
            for (int start = first; start <= last;)
            {
                int end = StretchEnd(notes, start, last);
                if (end > start)
                {
                    MarkLane(notes, start, end);
                    lanes++;
                }

                start = end + 1;
            }

            return lanes;
        }

        private static int StretchEnd(List<GuitarNote> notes, int start, int last)
        {
            int end = start;
            while (end < last && notes[end + 1].NoteMask == notes[start].NoteMask)
            {
                end++;
            }

            return end;
        }

        // The same flags MoonSongLoader.GuitarFinalPass sets for a charted tremolo
        private static void MarkLane(List<GuitarNote> notes, int start, int end)
        {
            for (int n = start; n <= end; n++)
            {
                foreach (var child in notes[n].AllNotes)
                {
                    child.ActivateFlag(NoteFlags.Tremolo);
                }
            }

            foreach (var child in notes[start].AllNotes)
            {
                child.ActivateFlag(NoteFlags.LaneStart);
            }

            foreach (var child in notes[end].AllNotes)
            {
                child.ActivateFlag(NoteFlags.LaneEnd);
            }
        }
    }

    /// <summary>
    /// Carries the detection setting in a replay, so a replay plays back with the lanes it was
    /// recorded with whatever the setting is now.
    /// <para/>
    /// The replay format belongs to YARG.Core, which the fork never modifies, so the value rides
    /// in a parameter replays already store: <see cref="HitWindowSettings.LaneAutohitWindow"/> is
    /// rounded to the microsecond and the average stretch length is added in nanoseconds. A
    /// stock engine reading the replay sees a window a few nanoseconds longer, which changes
    /// nothing. The fork's own engines never see it: the player keeps the plain parameters for
    /// the engine and only the replay frame gets the encoded copy.
    /// </summary>
    public static class TremoloLaneParameters
    {
        private const double MICRO = 1e-6;
        private const double NANO = 1e-9;
        private const int MAX_CODE = 64;

        /// <returns>The average stretch length the replay was recorded with, or 0 for none.</returns>
        public static int Decode(BaseEngineParameters parameters)
        {
            double window = parameters.HitWindow.LaneAutohitWindow;
            double code = (window - RoundToMicro(window)) / NANO;
            int rounded = (int) Math.Round(code);

            // Anything that isn't a whole, small number of nanoseconds is just an odd window
            return rounded is >= 1 and <= MAX_CODE && Math.Abs(code - rounded) < 0.01 ? rounded : 0;
        }

        /// <summary>The parameters to store in a replay recorded with detection on.</summary>
        public static GuitarEngineParameters Encode(GuitarEngineParameters p, int minAverageStretch)
        {
            int code = Math.Clamp(minAverageStretch, 0, MAX_CODE);
            return WithLaneAutohitWindow(p, RoundToMicro(p.HitWindow.LaneAutohitWindow) + code * NANO);
        }

        /// <summary>The parameters an engine should run on: the stored ones without the code.</summary>
        public static GuitarEngineParameters Strip(GuitarEngineParameters p) =>
            Decode(p) == 0 ? p : WithLaneAutohitWindow(p, RoundToMicro(p.HitWindow.LaneAutohitWindow));

        private static double RoundToMicro(double seconds) => Math.Round(seconds / MICRO) * MICRO;

        // The copies go through the public constructors because the fields are readonly. A field
        // upstream adds later would be dropped silently, so TremoloLaneTests compares every
        // public field of a copy against its source.
        private static GuitarEngineParameters WithLaneAutohitWindow(GuitarEngineParameters p,
            double laneAutohitWindow)
        {
            var w = p.HitWindow;
            var hitWindow = new HitWindowSettings(w.MaxWindow, w.MinWindow, w.FrontToBackRatio,
                w.IsDynamic, w.DynamicWindowSlope, w.DynamicWindowScale, w.DynamicWindowGamma,
                laneAutohitWindow, w.LaneProximityProtectionWindow)
            {
                Scale = w.Scale
            };

            return new GuitarEngineParameters(hitWindow, p.MaxMultiplier, p.StarPowerWhammyBuffer,
                p.SustainDropLeniency, p.StarMultiplierThresholds,
                p.SoloBonusStarMultiplierThresholds, p.HopoLeniency, p.StrumLeniency,
                p.StrumLeniencySmall, p.InfiniteFrontEnd, p.AntiGhosting, p.SoloTaps,
                p.NoStarPowerOverlap, p.EnableLanes)
            {
                SongSpeed = p.SongSpeed
            };
        }
    }
}

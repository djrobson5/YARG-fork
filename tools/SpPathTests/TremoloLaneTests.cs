using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Melanchall.DryWetMidi.Common;
using Melanchall.DryWetMidi.Core;
using NUnit.Framework;
using YARG.Core.Chart;
using YARG.Core.Engine;
using YARG.Core.Engine.Guitar;
using YARG.Core.Input;
using YARG.Gameplay.SingleWhammy;
using YARG.Gameplay.SustainFix;
using YARG.Gameplay.TremoloLanes;

namespace YARG.SpPathTests;

/// <summary>
/// The tremolo lane detector, on charts shaped like the passages it was designed from. Each
/// chart is built as a MIDI in memory and parsed by YARG's own loader, so hammer-ons and
/// sustains are the loader's, not the test's.
/// </summary>
[TestFixture]
public class TremoloLaneTests
{
    private const int Resolution = 480;
    private const long PassageStart = 1920;

    private const byte Green = 96, Red = 97, Yellow = 98, Blue = 99, Orange = 100;
    private const byte TremoloMarker = 126;
    private const byte ForceStrumMarker = 102;

    private const int Standard = (int) TremoloLaneDetection.Standard;
    private const int LongOnly = (int) TremoloLaneDetection.LongOnly;

    /// <summary>One stretch of a passage: the frets struck together, and how many times.</summary>
    private readonly record struct Stretch(byte[] Frets, int Count, int SustainAt = -1);

    private static Stretch S(byte fret, int count) => new(new[] { fret }, count);

    private sealed class Chart
    {
        public InstrumentDifficulty<GuitarNote> Notes = null!;
        public SyncTrack Sync = null!;
    }

    /// <param name="gapTicks">Ticks between notes.</param>
    /// <param name="gapMs">Milliseconds between notes, set through the tempo.</param>
    private static Chart Build(IEnumerable<Stretch> stretches, long gapTicks, double gapMs,
        (long Start, long End)? marker = null, bool forceStrumOnChange = false)
    {
        var events = new List<(long Tick, int Order, MidiEvent Event)>();
        void AddNote(byte note, long tick, long length)
        {
            events.Add((tick, 1, new NoteOnEvent((SevenBitNumber) note, (SevenBitNumber) 100)));
            events.Add((tick + length, 0, new NoteOffEvent((SevenBitNumber) note, (SevenBitNumber) 0)));
        }

        long tick = PassageStart;
        foreach (var stretch in stretches)
        {
            if (forceStrumOnChange && tick != PassageStart)
            {
                AddNote(ForceStrumMarker, tick, 40);
            }

            for (int n = 0; n < stretch.Count; n++)
            {
                foreach (byte fret in stretch.Frets)
                {
                    // 100 ticks is a sustain under the 60-tick cutoff below; 40 is not
                    AddNote(fret, tick, n == stretch.SustainAt ? 100 : 40);
                }

                tick += gapTicks;
            }
        }

        if (marker is { } m)
        {
            AddNote(TremoloMarker, m.Start, m.End - m.Start);
        }

        var guitar = new TrackChunk();
        guitar.Events.Add(new SequenceTrackNameEvent("PART GUITAR"));
        long previous = 0;
        foreach (var e in events.OrderBy(e => e.Tick).ThenBy(e => e.Order))
        {
            e.Event.DeltaTime = e.Tick - previous;
            previous = e.Tick;
            guitar.Events.Add(e.Event);
        }

        long microsecondsPerQuarter = (long) (gapMs * 1000.0 * Resolution / gapTicks);
        var sync = new TrackChunk();
        sync.Events.Add(new SequenceTrackNameEvent("tremolo"));
        sync.Events.Add(new SetTempoEvent(microsecondsPerQuarter));
        sync.Events.Add(new TimeSignatureEvent(4, 4));

        var midi = new MidiFile { TimeDivision = new TicksPerQuarterNoteTimeDivision(Resolution) };
        midi.Chunks.Add(sync);
        midi.Chunks.Add(guitar);

        var settings = ParseSettings.Default_Midi;
        settings.SustainCutoffThreshold = 60;
        var chart = SongChart.FromMidi(in settings, midi);
        return new Chart
        {
            Notes = chart.FiveFretGuitar.GetDifficulty(YARG.Core.Difficulty.Expert),
            Sync = chart.SyncTrack,
        };
    }

    private static int Detect(Chart chart, int stretch = Standard) =>
        TremoloLaneDetector.Apply(chart.Notes, (uint) Resolution, stretch);

    /// <summary>The lanes on a track, as (first note index, last note index).</summary>
    private static List<(int First, int Last)> Lanes(Chart chart)
    {
        var lanes = new List<(int, int)>();
        int start = -1;
        for (int i = 0; i < chart.Notes.Notes.Count; i++)
        {
            var note = chart.Notes.Notes[i];
            if (note.IsLaneStart)
            {
                Assert.That(start, Is.EqualTo(-1), $"Lane start at {i} inside a lane.");
                start = i;
            }

            if (start != -1)
            {
                Assert.That(note.AllNotes.ToEnumerable().All(child => child.IsTremolo), Is.True,
                    $"Note {i} is inside a lane but not flagged.");
            }
            else
            {
                Assert.That(note.IsLane, Is.False, $"Note {i} is flagged outside a lane.");
            }

            if (note.IsLaneEnd)
            {
                Assert.That(start, Is.Not.EqualTo(-1), $"Lane end at {i} outside a lane.");
                lanes.Add((start, i));
                start = -1;
            }
        }

        Assert.That(start, Is.EqualTo(-1), "A lane never ended.");
        return lanes;
    }

    // -------------------------------------------------------------------------------------

    /// <summary>
    /// Creep's first passage: sixteenth triplets at 109 ms, one fret at a time, with a natural
    /// hammer-on at every fret change.
    /// </summary>
    [Test]
    public void CreepShape_BecomesOneLanePerFret()
    {
        var chart = Build(new[] { S(Green, 21), S(Red, 23), S(Yellow, 25), S(Blue, 4) }, 80, 109);

        Assert.That(chart.Notes.Notes[21].IsHopo, Is.True, "The fixture needs the hammer-on.");
        Assert.That(Detect(chart), Is.EqualTo(4));
        Assert.That(Lanes(chart), Is.EqualTo(new[] { (0, 20), (21, 43), (44, 68), (69, 72) }));
    }

    /// <summary>
    /// The passage in '23': long stretches with two-note detours, sixteenths at 106 ms.
    /// </summary>
    [TestCase(Standard)]
    [TestCase(LongOnly)]
    public void TwentyThreeShape_KeepsItsTwoNoteDetours(int stretch)
    {
        var chart = Build(new[]
        {
            S(Yellow, 32), S(Green, 32), S(Blue, 28), S(Orange, 4),
            S(Blue, 26), S(Orange, 2), S(Blue, 2), S(Orange, 2),
        }, 120, 106);

        Assert.That(Detect(chart, stretch), Is.EqualTo(8));
        Assert.That(Lanes(chart).TakeLast(3), Is.EqualTo(new[] { (122, 123), (124, 125), (126, 127) }));
    }

    /// <summary>A riff that changes fret every two notes is not a tremolo.</summary>
    [Test]
    public void RiffOfTwoNoteStretches_IsLeftAlone()
    {
        var stretches = new List<Stretch> { S(Blue, 10) };
        for (int i = 0; i < 12; i++)
        {
            stretches.Add(S(i % 2 == 0 ? Orange : Green, 2));
            stretches.Add(S(i % 2 == 0 ? Green : Yellow, 2));
        }

        var chart = Build(stretches, 80, 86);

        Assert.That(Detect(chart), Is.EqualTo(0));
        Assert.That(Lanes(chart), Is.Empty);
    }

    /// <summary>A stretch that passes at 4 a stretch but not at 8.</summary>
    [Test]
    public void LongOnly_RejectsWhatStandardAccepts()
    {
        Stretch[] Passage() => new[] { S(Green, 6), S(Red, 6), S(Yellow, 6), S(Blue, 6) };

        Assert.That(Detect(Build(Passage(), 80, 90), Standard), Is.EqualTo(4));
        Assert.That(Detect(Build(Passage(), 80, 90), LongOnly), Is.EqualTo(0));
    }

    [TestCase(36, 0, TestName = "Spacing_36ms_IsTooFastToBeStrummed")]
    [TestCase(50, 1, TestName = "Spacing_50ms_IsALane")]
    [TestCase(124, 1, TestName = "Spacing_124ms_IsALane")]
    [TestCase(130, 0, TestName = "Spacing_130ms_IsTooSlow")]
    public void Spacing(double gapMs, int lanes)
    {
        Assert.That(Detect(Build(new[] { S(Green, 24) }, 80, gapMs)), Is.EqualTo(lanes));
    }

    [TestCase(11, 0)]
    [TestCase(12, 1)]
    public void Length(int notes, int lanes)
    {
        Assert.That(Detect(Build(new[] { S(Green, notes) }, 80, 100)), Is.EqualTo(lanes));
    }

    /// <summary>Repeated chords are a tremolo too, flagged on every note of the chord.</summary>
    [Test]
    public void RepeatedChord_IsALane()
    {
        var chart = Build(new[] { new Stretch(new[] { Green, Red }, 16) }, 120, 118);

        Assert.That(Detect(chart), Is.EqualTo(1));
        Assert.That(Lanes(chart), Is.EqualTo(new[] { (0, 15) }));
        Assert.That(chart.Notes.Notes[0].ChildNotes[0].IsLaneStart, Is.True);
    }

    /// <summary>
    /// The loader zeroes sustains inside a charted lane, which would change the score, so a
    /// sustain may only end a passage.
    /// </summary>
    [Test]
    public void Sustain_EndsThePassageAndKeepsItsLength()
    {
        var chart = Build(new[] { new Stretch(new[] { Green }, 30, SustainAt: 15) }, 120, 100);

        Assert.That(chart.Notes.Notes[15].IsSustain, Is.True, "The fixture needs the sustain.");
        Assert.That(Detect(chart), Is.EqualTo(2));
        Assert.That(Lanes(chart), Is.EqualTo(new[] { (0, 15), (16, 29) }));
        Assert.That(chart.Notes.Notes[15].TickLength, Is.GreaterThan(0u));
    }

    /// <summary>A chart whose author used lanes is left exactly as authored.</summary>
    [Test]
    public void ChartedLanes_AreNotAddedTo()
    {
        // The marker covers the first 16 notes of 40
        var chart = Build(new[] { S(Green, 40) }, 80, 100,
            marker: (PassageStart, PassageStart + 16 * 80 - 40));

        var before = Lanes(chart);
        Assert.That(before, Is.EqualTo(new[] { (0, 15) }), "The fixture needs a charted lane.");
        Assert.That(Detect(chart), Is.EqualTo(0));
        Assert.That(Lanes(chart), Is.EqualTo(before));
    }

    [Test]
    public void Detection_IsIdempotent()
    {
        var chart = Build(new[] { S(Green, 21), S(Red, 23) }, 80, 109);

        Assert.That(Detect(chart), Is.EqualTo(2));
        var lanes = Lanes(chart);
        Assert.That(Detect(chart), Is.EqualTo(0));
        Assert.That(Lanes(chart), Is.EqualTo(lanes));
    }

    // -------------------------------------------------------------------------------------

    /// <summary>
    /// The point of the feature, end to end on the engine the game runs: strumming every
    /// 150 ms under notes 109 ms apart misses notes on the plain chart and hits them all once
    /// the lanes are detected.
    /// </summary>
    [TestCase(false)]
    [TestCase(true)]
    public void Engine_ForgivesUnevenStrumming_OnlyWithDetectedLanes(bool detect)
    {
        var chart = Build(new[] { S(Green, 40), S(Red, 40) }, 80, 109);
        if (detect)
        {
            Assert.That(Detect(chart), Is.EqualTo(2));
        }

        var notes = chart.Notes.Notes;
        var engine = new SustainFixFiveFretGuitarEngine(chart.Notes, chart.Sync,
            ChartFixtures.GuitarParams(), isBot: false);

        var inputs = new List<GameInput>
        {
            GameInput.Create(notes[0].Time - 0.5, GuitarAction.GreenFret, true),
            // The fret change, on time: red is a hammer-on, so fretting it is enough
            GameInput.Create(notes[40].Time, GuitarAction.RedFret, true),
            GameInput.Create(notes[40].Time + 0.001, GuitarAction.GreenFret, false),
        };

        bool up = false;
        for (double t = notes[0].Time; t < notes[^1].Time + 0.05; t += 0.150)
        {
            var action = up ? GuitarAction.StrumUp : GuitarAction.StrumDown;
            inputs.Add(GameInput.Create(t, action, true));
            inputs.Add(GameInput.Create(t + 0.030, action, false));
            up = !up;
        }

        foreach (var input in inputs.OrderBy(input => input.Time))
        {
            var queued = input;
            engine.QueueInput(ref queued);
        }

        BotRunner.RunToEnd(engine, chart.Notes);

        var stats = engine.EngineStats;
        TestContext.Out.WriteLine($"detect={detect}: hit {stats.NotesHit}/{stats.TotalNotes}, " +
            $"overstrums {stats.Overstrums}");

        if (detect)
        {
            Assert.That(stats.NotesHit, Is.EqualTo(80));
            Assert.That(stats.Overstrums, Is.EqualTo(0));
        }
        else
        {
            Assert.That(stats.NotesHit, Is.LessThan(80));
        }
    }

    private static readonly Stretch[] TwentyThree =
    {
        S(Yellow, 32), S(Green, 32), S(Blue, 28), S(Orange, 4),
        S(Blue, 26), S(Orange, 2), S(Blue, 2), S(Orange, 2),
    };

    private static GuitarAction FretAction(GuitarNote note) => note.Fret switch
    {
        1 => GuitarAction.GreenFret,
        2 => GuitarAction.RedFret,
        3 => GuitarAction.YellowFret,
        4 => GuitarAction.BlueFret,
        _ => GuitarAction.OrangeFret,
    };

    /// <summary>
    /// Plays the '23' passage, whose fret changes are forced strums: a strum on every note,
    /// <paramref name="strumOffset"/> off the beat, with each fret change made
    /// <paramref name="fretOffset"/> seconds off its note.
    /// </summary>
    private static (int Hit, int Overstrums) PlayTwentyThree(bool detect, double strumOffset,
        double fretOffset, double strumEvery = 0)
    {
        var chart = Build(TwentyThree, 120, 106, forceStrumOnChange: true);
        var notes = chart.Notes.Notes;
        Assert.That(notes[32].IsStrum, Is.True, "The fixture needs forced strums on the changes.");
        if (detect)
        {
            Assert.That(Detect(chart), Is.EqualTo(8));
        }

        var inputs = new List<GameInput>
        {
            GameInput.Create(notes[0].Time - 0.5, FretAction(notes[0]), true),
        };

        bool up = false;
        for (int i = 0; i < notes.Count; i++)
        {
            if (i > 0 && notes[i].NoteMask != notes[i - 1].NoteMask)
            {
                double change = notes[i].Time + fretOffset;
                inputs.Add(GameInput.Create(change, FretAction(notes[i]), true));
                inputs.Add(GameInput.Create(change + 0.001, FretAction(notes[i - 1]), false));
            }

            if (strumEvery > 0)
            {
                continue;
            }

            var action = up ? GuitarAction.StrumUp : GuitarAction.StrumDown;
            inputs.Add(GameInput.Create(notes[i].Time + strumOffset, action, true));
            inputs.Add(GameInput.Create(notes[i].Time + strumOffset + 0.030, action, false));
            up = !up;
        }

        // A player keeping their own, slower pace instead of following the notes
        for (double t = notes[0].Time; strumEvery > 0 && t < notes[^1].Time + 0.05; t += strumEvery)
        {
            var action = up ? GuitarAction.StrumUp : GuitarAction.StrumDown;
            inputs.Add(GameInput.Create(t, action, true));
            inputs.Add(GameInput.Create(t + 0.030, action, false));
            up = !up;
        }

        var engine = new SustainFixFiveFretGuitarEngine(chart.Notes, chart.Sync,
            ChartFixtures.GuitarParams(), isBot: false);
        foreach (var input in inputs.OrderBy(input => input.Time))
        {
            var queued = input;
            engine.QueueInput(ref queued);
        }

        BotRunner.RunToEnd(engine, chart.Notes);
        return (engine.EngineStats.NotesHit, engine.EngineStats.Overstrums);
    }

    /// <summary>
    /// Detection must never make a passage play worse than the plain chart does, including
    /// across forced-strum fret changes made a little early or late, where the lane being left
    /// is still active.
    /// </summary>
    [TestCase(0.000, -0.010, TestName = "TwentyThree_ExactPlayer")]
    [TestCase(0.000, -0.040, TestName = "TwentyThree_FretChangeEarly")]
    [TestCase(0.000, 0.020, TestName = "TwentyThree_FretChangeLate")]
    [TestCase(0.020, -0.010, TestName = "TwentyThree_StrumsLate")]
    [TestCase(-0.020, -0.030, TestName = "TwentyThree_StrumsEarly")]
    [TestCase(0.000, -0.080, TestName = "TwentyThree_FretChangeVeryEarly")]
    [TestCase(0.000, 0.060, TestName = "TwentyThree_FretChangeVeryLate")]
    [TestCase(0.045, -0.010, TestName = "TwentyThree_StrumsVeryLate")]
    [TestCase(0.000, -0.010, 0.120, TestName = "TwentyThree_OwnPace120ms")]
    [TestCase(0.000, -0.010, 0.150, TestName = "TwentyThree_OwnPace150ms")]
    [TestCase(0.000, 0.040, 0.150, TestName = "TwentyThree_OwnPace150ms_FretLate")]
    [TestCase(0.000, -0.010, 0.095, TestName = "TwentyThree_OwnPaceTooFast")]
    public void TwentyThree_DetectionIsNeverWorse(double strumOffset, double fretOffset,
        double strumEvery = 0)
    {
        var plain = PlayTwentyThree(false, strumOffset, fretOffset, strumEvery);
        var laned = PlayTwentyThree(true, strumOffset, fretOffset, strumEvery);
        TestContext.Out.WriteLine($"plain {plain.Hit}/128 overstrums {plain.Overstrums}; " +
            $"lanes {laned.Hit}/128 overstrums {laned.Overstrums}");

        Assert.Multiple(() =>
        {
            Assert.That(laned.Hit, Is.GreaterThanOrEqualTo(plain.Hit));
            Assert.That(laned.Overstrums, Is.LessThanOrEqualTo(plain.Overstrums));
        });
    }

    // -------------------------------------------------------------------------------------

    [Test]
    public void Parameters_RoundTripTheSetting()
    {
        var stock = ChartFixtures.GuitarParams();
        var standard = TremoloLaneParameters.Encode(stock, Standard);
        var longOnly = TremoloLaneParameters.Encode(stock, LongOnly);

        Assert.Multiple(() =>
        {
            Assert.That(TremoloLaneParameters.Decode(stock), Is.EqualTo(0));
            Assert.That(TremoloLaneParameters.Decode(standard), Is.EqualTo(Standard));
            Assert.That(TremoloLaneParameters.Decode(longOnly), Is.EqualTo(LongOnly));
            Assert.That(TremoloLaneParameters.Decode(TremoloLaneParameters.Encode(longOnly, Standard)),
                Is.EqualTo(Standard), "Encoding again replaces the code.");

            var stripped = TremoloLaneParameters.Strip(standard);
            Assert.That(TremoloLaneParameters.Decode(stripped), Is.EqualTo(0));
            Assert.That(stripped.HitWindow.LaneAutohitWindow,
                Is.EqualTo(stock.HitWindow.LaneAutohitWindow).Within(1e-12));
            Assert.That(TremoloLaneParameters.Strip(stock), Is.SameAs(stock));

            // What a stock engine reading the replay sees: under 100 ns of extra window
            Assert.That(longOnly.HitWindow.LaneAutohitWindow - stock.HitWindow.LaneAutohitWindow,
                Is.InRange(0, 1e-7));
        });
    }

    /// <summary>A replay can carry single whammy and tremolo detection at once.</summary>
    [Test]
    public void Parameters_ComposeWithSingleWhammy()
    {
        var stock = ChartFixtures.GuitarParams();
        var both = TremoloLaneParameters.Encode(SingleWhammyParameters.WithSingleWhammy(stock), Standard);
        var other = SingleWhammyParameters.WithSingleWhammy(TremoloLaneParameters.Encode(stock, Standard));

        Assert.Multiple(() =>
        {
            foreach (var p in new[] { both, other })
            {
                Assert.That(TremoloLaneParameters.Decode(p), Is.EqualTo(Standard));
                Assert.That(SingleWhammyParameters.IsEnabled(p), Is.True);
                Assert.That(SingleWhammyParameters.IsEnabled(TremoloLaneParameters.Strip(p)), Is.True);
            }
        });
    }

    [TestCase(0.160)]
    [TestCase(0.1234567)]
    [TestCase(0.0)]
    [TestCase(0.07 * 0.9)]
    public void Parameters_PlainWindowsDecodeAsOff(double laneAutohitWindow)
    {
        var w = ChartFixtures.GuitarParams().HitWindow;
        var hitWindow = new HitWindowSettings(w.MaxWindow, w.MinWindow, w.FrontToBackRatio,
            w.IsDynamic, w.DynamicWindowSlope, w.DynamicWindowScale, w.DynamicWindowGamma,
            laneAutohitWindow, w.LaneProximityProtectionWindow);
        var p = new GuitarEngineParameters(hitWindow, 4, 0.25, 0.1, new[] { 1f }, new[] { 1f },
            0.08, 0.05, 0.025, false, true, false, false, true);

        Assert.That(TremoloLaneParameters.Decode(p), Is.EqualTo(0));
    }

    /// <summary>
    /// The copies go through the public constructors, so a field upstream adds would be dropped
    /// silently. This compares every public field but the one the code rides in.
    /// </summary>
    [Test]
    public void Parameters_CopyEveryOtherField()
    {
        var source = ChartFixtures.GuitarParams(isBass: true);
        source.SongSpeed = 1.25;
        source.HitWindow.Scale = 0.9;
        var copy = TremoloLaneParameters.Encode(source, Standard);

        AssertSameFields(source, copy, nameof(BaseEngineParameters.HitWindow));
        AssertSameFields(source.HitWindow, copy.HitWindow, nameof(HitWindowSettings.LaneAutohitWindow));
    }

    private static void AssertSameFields<T>(T source, T copy, string except)
    {
        var fields = typeof(T).GetFields(BindingFlags.Public | BindingFlags.Instance)
            .Where(field => field.Name != except)
            .ToList();

        Assert.That(fields, Is.Not.Empty);
        Assert.Multiple(() =>
        {
            foreach (var field in fields)
            {
                Assert.That(field.GetValue(copy), Is.EqualTo(field.GetValue(source)),
                    $"{typeof(T).Name}.{field.Name}");
            }
        });
    }
}

internal static class TremoloLaneTestExtensions
{
    public static IEnumerable<GuitarNote> ToEnumerable(this Note<GuitarNote>.AllNotesEnumerator notes)
    {
        var list = new List<GuitarNote>();
        foreach (var note in notes)
        {
            list.Add(note);
        }

        return list;
    }
}

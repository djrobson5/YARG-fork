using NUnit.Framework;
using YARG.Gameplay.StrumRebound;

namespace YARG.SpPathTests;

/// <summary>
/// The strum rebound filter, against the pattern recorded from an InfinaKore guitar on
/// 2026-12-15: down, then 50 to 70 ms later a flip to up that holds for 70 ms.
/// </summary>
[TestFixture]
public class StrumReboundFilterTests
{
    private const double Window = 0.090;
    private const bool Up = true;
    private const bool Down = false;

    [Test]
    public void ARebound_IsDroppedWithItsRelease()
    {
        var filter = new StrumReboundFilter();

        Assert.Multiple(() =>
        {
            Assert.That(filter.ShouldDrop(Down, true, 10.000, Window), Is.False, "the strum");
            Assert.That(filter.ShouldDrop(Down, false, 10.060, Window), Is.False, "its release");
            Assert.That(filter.ShouldDrop(Up, true, 10.060, Window), Is.True, "the rebound");
            Assert.That(filter.ShouldDrop(Up, false, 10.130, Window), Is.True, "the rebound's release");
        });
    }

    [Test]
    public void ARebound_IsDroppedWhicheverOrderItsTwoInputsArriveIn()
    {
        var filter = new StrumReboundFilter();
        filter.ShouldDrop(Down, true, 10.000, Window);

        Assert.Multiple(() =>
        {
            // The up press first, while down is still held, then down's release
            Assert.That(filter.ShouldDrop(Up, true, 10.050, Window), Is.True);
            Assert.That(filter.ShouldDrop(Down, false, 10.050, Window), Is.False);
            Assert.That(filter.ShouldDrop(Up, false, 10.120, Window), Is.True);
        });
    }

    /// <summary>
    /// The other shape a rebound takes: one 10 ms report of rest between the two directions.
    /// </summary>
    [Test]
    public void AReboundAfterOneReportOfRest_IsDropped()
    {
        var filter = new StrumReboundFilter();
        filter.ShouldDrop(Down, true, 10.000, Window);
        filter.ShouldDrop(Down, false, 10.030, Window);

        Assert.Multiple(() =>
        {
            Assert.That(filter.ShouldDrop(Up, true, 10.040, Window), Is.True);
            Assert.That(filter.ShouldDrop(Up, false, 10.050, Window), Is.True);
        });
    }

    /// <summary>
    /// A real tremolo stroke can also show a single report of rest, but it comes at least 80 ms
    /// after the stroke before it.
    /// </summary>
    [Test]
    public void ARealStrokeAfterOneReportOfRest_Counts()
    {
        var filter = new StrumReboundFilter();
        filter.ShouldDrop(Down, true, 10.000, Window);
        filter.ShouldDrop(Down, false, 10.070, Window);

        Assert.That(filter.ShouldDrop(Up, true, 10.080, Window), Is.False);
    }

    /// <summary>
    /// The tremolo case: real alternate strokes arrived as little as 60 ms apart, well inside
    /// the window, but with the bar at rest in between.
    /// </summary>
    [Test]
    public void AFastAlternateStroke_WithTheBarAtRestInBetween_Counts()
    {
        var filter = new StrumReboundFilter();
        filter.ShouldDrop(Down, true, 10.000, Window);
        filter.ShouldDrop(Down, false, 10.040, Window);

        Assert.Multiple(() =>
        {
            // Two reports of rest, 60 ms after the down-stroke
            Assert.That(filter.ShouldDrop(Up, true, 10.060, Window), Is.False);
            Assert.That(filter.ShouldDrop(Up, false, 10.100, Window), Is.False);
            Assert.That(filter.ShouldDrop(Down, true, 10.120, Window), Is.False);
        });
    }

    [Test]
    public void TheReboundDoesNotBecomeTheLastStrum()
    {
        var filter = new StrumReboundFilter();
        filter.ShouldDrop(Down, true, 10.000, Window);
        filter.ShouldDrop(Down, false, 10.060, Window);
        filter.ShouldDrop(Up, true, 10.060, Window);
        filter.ShouldDrop(Up, false, 10.130, Window);

        // A down-strum straight after: same direction as the last strum that counted
        Assert.That(filter.ShouldDrop(Down, true, 10.140, Window), Is.False);
    }

    [Test]
    public void AStraightFlipAfterTheWindow_Counts()
    {
        var filter = new StrumReboundFilter();
        filter.ShouldDrop(Down, true, 10.000, Window);
        filter.ShouldDrop(Down, false, 10.100, Window);

        Assert.Multiple(() =>
        {
            Assert.That(filter.ShouldDrop(Up, true, 10.100, Window), Is.False);
            Assert.That(filter.ShouldDrop(Up, false, 10.160, Window), Is.False);
        });
    }

    [Test]
    public void StrumsInTheSameDirection_AreNeverDropped()
    {
        var filter = new StrumReboundFilter();
        filter.ShouldDrop(Down, true, 10.000, Window);
        filter.ShouldDrop(Down, false, 10.010, Window);

        Assert.That(filter.ShouldDrop(Down, true, 10.020, Window), Is.False);
    }

    [Test]
    public void AWindowOfZero_TurnsTheFilterOff()
    {
        var filter = new StrumReboundFilter();
        filter.ShouldDrop(Down, true, 10.000, 0);

        // A straight flip, which any window would drop
        Assert.That(filter.ShouldDrop(Up, true, 10.050, 0), Is.False);
    }

    [Test]
    public void TimeGoingBackwards_IsNotARebound()
    {
        var filter = new StrumReboundFilter();
        filter.ShouldDrop(Down, true, 10.000, Window);

        // After a rewind the next strum is earlier than the last one
        Assert.That(filter.ShouldDrop(Up, true, 4.000, Window), Is.False);
    }

    [Test]
    public void AReleaseWithNoDroppedPress_Passes()
    {
        var filter = new StrumReboundFilter();

        Assert.That(filter.ShouldDrop(Up, false, 1.0, Window), Is.False);
    }
}

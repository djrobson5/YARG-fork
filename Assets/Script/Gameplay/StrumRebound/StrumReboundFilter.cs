// NO UnityEngine REFERENCES IN THIS FOLDER: tools/SpPathTests compiles it headlessly.

using System;

namespace YARG.Gameplay.StrumRebound
{
    /// <summary>
    /// Drops the opposite-direction strum a strum bar sends when it swings back past centre.
    /// </summary>
    /// <remarks>
    /// Measured on an InfinaKore guitar (2026-12-15): a hard down-strum reports down, then 40 to
    /// 70 ms later flips straight to up for 70 ms, and the same the other way round. The game's
    /// own debounce cannot catch it, because that is per binding and the rebound arrives on the
    /// other one.
    /// <para/>
    /// Timing alone cannot tell a rebound from fast alternate strumming: in a tremolo the same
    /// guitar sent real strokes 60 to 90 ms apart. What tells them apart is how long the bar
    /// reported being at rest in between. A rebound flips straight from one direction to the
    /// other in a single report, or with one 10 ms report of rest. A real stroke never flipped
    /// straight (0 of 686 across two recordings), and when it showed only one report of rest it
    /// came at least 80 ms after the strum before it, where such a rebound came within 60 ms.
    /// <para/>
    /// So a strum is dropped, along with its release, when it is in the opposite direction to
    /// the last strum that counted and either flips straight to it within the window, or
    /// follows a single report of rest within <see cref="NEAR_FLIP_MAX_GAP_SECONDS"/> (and the
    /// window). Strums in the same direction are never touched.
    /// </remarks>
    public sealed class StrumReboundFilter
    {
        private bool   _hasLastPress;
        private bool   _lastPressWasUp;
        private double _lastPressTime;

        // Whether the last strum that counted is still held, and when it was let go if not
        private bool   _lastPressHeld;
        private double _lastPressReleaseTime;

        private bool _droppedUp;
        private bool _droppedDown;

        /// <summary>
        /// How far apart a release and the opposite press may be and still count as one report.
        /// Both come from the same device event, so in practice they carry the same time.
        /// </summary>
        private const double SAME_REPORT_SECONDS = 0.002;

        /// <summary>
        /// The longest rest that is still a single report. The guitar reports every 10 ms.
        /// </summary>
        private const double NEAR_FLIP_REST_SECONDS = 0.012;

        /// <summary>
        /// How soon after the last strum a strum that follows a single report of rest has to
        /// start to be a rebound: half way between the slowest such rebound recorded (60 ms)
        /// and the fastest such real stroke (80 ms).
        /// </summary>
        public const double NEAR_FLIP_MAX_GAP_SECONDS = 0.070;

        /// <summary>
        /// Whether this strum input is a rebound and should not reach the engine.
        /// </summary>
        /// <param name="isUp">True for strum up, false for strum down.</param>
        /// <param name="pressed">True for the press, false for the release.</param>
        /// <param name="time">The input's time, in seconds.</param>
        /// <param name="windowSeconds">The rebound window. Zero or less turns the filter off.</param>
        public bool ShouldDrop(bool isUp, bool pressed, double time, double windowSeconds)
        {
            ref bool dropped = ref (isUp ? ref _droppedUp : ref _droppedDown);

            if (!pressed)
            {
                // The release of a press the engine never saw
                if (dropped)
                {
                    dropped = false;
                    return true;
                }

                if (_hasLastPress && _lastPressWasUp == isUp)
                {
                    _lastPressHeld = false;
                    _lastPressReleaseTime = time;
                }

                return false;
            }

            if (windowSeconds > 0 && _hasLastPress && _lastPressWasUp != isUp)
            {
                // A negative gap means time went backwards (a rewind or restart), so the last
                // press says nothing about this one.
                double gap = time - _lastPressTime;
                double rest = _lastPressHeld ? 0 : Math.Abs(time - _lastPressReleaseTime);
                bool straightFlip = rest <= SAME_REPORT_SECONDS;
                bool nearFlip = rest <= NEAR_FLIP_REST_SECONDS && gap < NEAR_FLIP_MAX_GAP_SECONDS;
                if (gap >= 0 && gap < windowSeconds && (straightFlip || nearFlip))
                {
                    dropped = true;
                    return true;
                }
            }

            dropped = false;
            _hasLastPress = true;
            _lastPressWasUp = isUp;
            _lastPressTime = time;
            _lastPressHeld = true;
            return false;
        }
    }
}

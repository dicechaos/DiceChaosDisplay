using System.Windows;

namespace DiceChaosDisplay.Services;

public readonly record struct TouchDownOutcome(
    bool EnteredMultiTouch,
    bool ShouldCancelRecentSingleStroke,
    bool StartLongPressTimer);

public readonly record struct TouchMoveOutcome(
    bool HasManipulationDelta,
    Point PrevMidpoint,
    Point CurrMidpoint,
    double ScaleRatio,
    bool CancelLongPress);

/// <summary>
/// Pure, unit-testable multi-touch gesture and long-press state machine for the Dice Chaos Display canvas.
/// Separates 1-finger tool painting/tapping from 2-finger pinch-zoom + pan and stationary press-and-hold,
/// preventing staggered finger placement or lifting from smearing Fog of War or triggering rogue taps.
/// </summary>
public sealed class TouchGestureProcessor
{
    public const double LongPressMovementThresholdDips = 12.0;
    public const double LongPressDurationMs = 480.0;
    public const double StaggeredMultiTouchCancelWindowMs = 220.0;
    public const double MinPinchSpanDips = 8.0;

    private readonly Dictionary<int, Point> _activeContacts = new();
    private readonly List<int> _contactOrder = new();

    private int? _primaryTouchId;
    private Point _singleStartPt;
    private DateTime _singleStartUtc;
    private bool _hasMovedPastLongPressThreshold;
    private bool _longPressTriggered;

    private bool _isMultiTouchActive;
    private bool _isSuppressingPointerTool;
    private Point _lastPinchMidpoint;
    private double _lastPinchSpan;

    public int ActiveTouchCount => _activeContacts.Count;
    public bool IsMultiTouchActive => _isMultiTouchActive;
    public bool IsSuppressingPointerTool => _isSuppressingPointerTool;
    public bool LongPressTriggered => _longPressTriggered;

    public TouchDownOutcome OnTouchDown(int touchId, Point screenPt, DateTime utcNow)
    {
        if (!_activeContacts.ContainsKey(touchId))
        {
            _contactOrder.Add(touchId);
        }
        _activeContacts[touchId] = screenPt;

        if (_activeContacts.Count == 1 && !_isSuppressingPointerTool)
        {
            _primaryTouchId = touchId;
            _singleStartPt = screenPt;
            _singleStartUtc = utcNow;
            _hasMovedPastLongPressThreshold = false;
            _longPressTriggered = false;
            return new TouchDownOutcome(
                EnteredMultiTouch: false,
                ShouldCancelRecentSingleStroke: false,
                StartLongPressTimer: true);
        }

        if (_activeContacts.Count >= 2)
        {
            bool newlyEntered = !_isMultiTouchActive;
            bool cancelRecent = newlyEntered
                && _primaryTouchId.HasValue
                && (utcNow - _singleStartUtc).TotalMilliseconds <= StaggeredMultiTouchCancelWindowMs;

            _isMultiTouchActive = true;
            _isSuppressingPointerTool = true;
            _hasMovedPastLongPressThreshold = true;
            (_lastPinchMidpoint, _lastPinchSpan) = ComputePrimaryPairMetrics();

            return new TouchDownOutcome(
                EnteredMultiTouch: newlyEntered,
                ShouldCancelRecentSingleStroke: cancelRecent,
                StartLongPressTimer: false);
        }

        return new TouchDownOutcome(false, false, false);
    }

    public TouchMoveOutcome OnTouchMove(int touchId, Point screenPt)
    {
        if (!_activeContacts.ContainsKey(touchId))
            return new TouchMoveOutcome(false, default, default, 1.0, false);

        _activeContacts[touchId] = screenPt;

        if (_isMultiTouchActive && _activeContacts.Count >= 2)
        {
            var (currMid, currSpan) = ComputePrimaryPairMetrics();
            Point prevMid = _lastPinchMidpoint;
            double prevSpan = _lastPinchSpan;

            double scaleRatio = (prevSpan >= MinPinchSpanDips && currSpan >= MinPinchSpanDips)
                ? Math.Clamp(currSpan / prevSpan, 0.5, 2.0)
                : 1.0;

            _lastPinchMidpoint = currMid;
            _lastPinchSpan = currSpan;

            bool moved = (currMid - prevMid).Length > 0.05 || Math.Abs(scaleRatio - 1.0) > 0.0005;
            return new TouchMoveOutcome(
                HasManipulationDelta: moved,
                PrevMidpoint: prevMid,
                CurrMidpoint: currMid,
                ScaleRatio: scaleRatio,
                CancelLongPress: true);
        }

        if (_activeContacts.Count == 1 && _primaryTouchId == touchId && !_hasMovedPastLongPressThreshold)
        {
            if ((screenPt - _singleStartPt).Length > LongPressMovementThresholdDips)
            {
                _hasMovedPastLongPressThreshold = true;
                return new TouchMoveOutcome(false, default, default, 1.0, CancelLongPress: true);
            }
        }

        return new TouchMoveOutcome(false, default, default, 1.0, CancelLongPress: false);
    }

    public Point? TryTriggerLongPress(DateTime utcNow)
    {
        if (_activeContacts.Count != 1
            || _isMultiTouchActive
            || _isSuppressingPointerTool
            || _hasMovedPastLongPressThreshold
            || _longPressTriggered
            || !_primaryTouchId.HasValue
            || !_activeContacts.TryGetValue(_primaryTouchId.Value, out Point currentPt))
        {
            return null;
        }

        if ((utcNow - _singleStartUtc).TotalMilliseconds < LongPressDurationMs)
        {
            return null;
        }

        _longPressTriggered = true;
        _isSuppressingPointerTool = true;
        return currentPt;
    }

    public void OnTouchUpOrLeave(int touchId)
    {
        _activeContacts.Remove(touchId);
        _contactOrder.Remove(touchId);

        if (_activeContacts.Count >= 2 && _isMultiTouchActive)
        {
            // Re-anchor remaining pair smoothly so lifting a 3rd finger doesn't jump
            (_lastPinchMidpoint, _lastPinchSpan) = ComputePrimaryPairMetrics();
            return;
        }

        if (_activeContacts.Count == 0)
        {
            Reset();
        }
        else if (_isMultiTouchActive)
        {
            // Keep suppressing single-finger pointer tool until ALL fingers lift!
            _isMultiTouchActive = false;
            _isSuppressingPointerTool = true;
        }
    }

    public void Reset()
    {
        _activeContacts.Clear();
        _contactOrder.Clear();
        _primaryTouchId = null;
        _hasMovedPastLongPressThreshold = false;
        _longPressTriggered = false;
        _isMultiTouchActive = false;
        _isSuppressingPointerTool = false;
        _lastPinchMidpoint = default;
        _lastPinchSpan = 0.0;
    }

    private (Point Midpoint, double Span) ComputePrimaryPairMetrics()
    {
        Point a = _activeContacts[_contactOrder[0]];
        Point b = _activeContacts[_contactOrder[1]];
        Point mid = new((a.X + b.X) * 0.5, (a.Y + b.Y) * 0.5);
        double span = (b - a).Length;
        return (mid, span);
    }
}

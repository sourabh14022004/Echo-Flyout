using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Runtime.CompilerServices;

namespace TaskbarMediaWidget.Dashboard;

/// <summary>
/// Smooth mouse-wheel momentum for <see cref="ScrollViewer"/>.
/// Opt in with <c>dash:SmoothScroll.IsEnabled="True"</c>.
///
/// ── Why this class exists ────────────────────────────────────────────────────
///
/// WPF's ScrollViewer (2006 design) knows only WM_MOUSEWHEEL — the Win32 message
/// designed for mechanical click-detent mice. Its default behaviour:
///   • Scrolls by SystemParameters.WheelScrollLines *lines* per detent, with no
///     pixel-exact mapping and no momentum — produces a jarring jump each click.
///   • Has no concept of precision touchpads, velocity, or inertia.
///
/// Modern smooth scrolling in Edge / Explorer / Settings comes from WM_POINTER —
/// the OS delivers real touchpad contact data with native inertia already applied.
/// App.config (Switch.System.Windows.Input.Stylus.EnablePointerSupport=true)
/// opts WPF into this modern pipeline, and ScrollViewer.PanningMode="VerticalFirst"
/// connects it so precision touchpads get the exact same OS inertia as a browser,
/// respecting the user's Windows touchpad sensitivity setting automatically.
///
/// This class therefore only handles the remaining gap: physical discrete
/// mouse-wheel detents.  It converts each click into an initial velocity and
/// decays it each display frame via CompositionTarget.Rendering — a
/// physics-based ease-out that starts briskly and coasts to a smooth stop.
///
/// ── Speed contract ───────────────────────────────────────────────────────────
///
/// Total scroll distance per one full 120-unit mouse detent is:
///
///     WheelScrollLines  ×  LineHeightPx
///
/// where WheelScrollLines is the user's Windows "Mouse Properties → Wheel"
/// setting (default 3; this machine is 6).  This matches what a plain WPF app
/// would scroll, but with momentum instead of a jump.
///
/// The momentum velocity is normalised so total travel = WheelScrollLines × LineHeightPx,
/// regardless of DecayPerFrame, ensuring the speed setting is always honoured:
///
///     kick = totalTravel × (1 − DecayPerFrame)
///     total = kick / (1 − DecayPerFrame) = totalTravel  ✓
///
/// ── Behaviour by input device ────────────────────────────────────────────────
///
///   Precision trackpad (laptop / external)
///       → PanningMode + EnablePointerSupport → native OS inertia. No code here.
///         Speed matches Windows touchpad sensitivity setting out of the box.
///
///   Standard physical mouse wheel
///       → Momentum glide. Total travel = WheelScrollLines × LineHeightPx.
///         Respects the Windows "lines per scroll" preference.
///
///   High-resolution / rapid-fire mouse wheel
///       → Direct pixel scroll with no momentum (sub-120 delta or rapid stream).
///         Same per-unit distance as the momentum path, just without coasting.
/// </summary>
public static class SmoothScroll
{
    // ── Tuning ───────────────────────────────────────────────────────────────

    /// <summary>
    /// Approximate pixel height of one content "line".
    /// Used to convert WheelScrollLines (a line-count preference) into pixels.
    /// 20 px matches a typical UI row (label + comfortable padding).
    /// </summary>
    private const double LineHeightPx = 20.0;

    /// <summary>
    /// Fraction of velocity kept each display frame.
    /// 0.82 at 60 Hz ≈ 160 ms half-life — snappy but with a visible coast.
    /// Lower = stops faster; higher = longer glide.
    /// </summary>
    private const double DecayPerFrame = 0.82;

    /// <summary>Momentum stops when |velocity| drops below this many px/frame.</summary>
    private const double StopThreshold = 0.5;

    /// <summary>
    /// Events closer together than this (ms) are treated as a continuous
    /// high-resolution stream — applies direct scroll with no momentum.
    /// </summary>
    private const long ContinuousStreamMs = 50;

    /// <summary>
    /// Pixels scrolled per 120 delta units for high-resolution / precision touchpad
    /// streams. Kept independent of <c>WheelScrollLines</c> (a mouse-wheel setting)
    /// because Windows already bakes the user's Touchpad Scroll Speed and
    /// Accelerated Scrolling settings into the incoming <c>WM_MOUSEWHEEL</c> deltas.
    /// </summary>
    private const double HighResPixelsPerDetent = 28.0;

    // ── Per-ScrollViewer state ────────────────────────────────────────────────

    private sealed class ScrollState
    {
        public double    Velocity;       // px/frame; positive = scroll down
        public long      LastEventMs;
        public EventHandler? RenderHandler; // non-null ↔ CompositionTarget.Rendering hooked
    }

    // ConditionalWeakTable auto-removes dead entries when the ScrollViewer is GC'd.
    private static readonly ConditionalWeakTable<ScrollViewer, ScrollState>
        States = new();

    private static readonly Stopwatch Clock = Stopwatch.StartNew();

    // ── Attached dependency property: opt-in ─────────────────────────────────

    public static readonly DependencyProperty IsEnabledProperty =
        DependencyProperty.RegisterAttached(
            "IsEnabled", typeof(bool), typeof(SmoothScroll),
            new PropertyMetadata(false, OnIsEnabledChanged));

    public static void SetIsEnabled(DependencyObject d, bool value) =>
        d.SetValue(IsEnabledProperty, value);

    public static bool GetIsEnabled(DependencyObject d) =>
        (bool)d.GetValue(IsEnabledProperty);

    // ── Activation / deactivation ─────────────────────────────────────────────

    private static void OnIsEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not ScrollViewer sv) return;

        if ((bool)e.NewValue)
        {
            sv.CanContentScroll = false; // pixel-exact scrolling, not item-snapping
            sv.PreviewMouseWheel += OnPreviewMouseWheel;
            sv.Unloaded += OnUnloaded;
        }
        else
        {
            sv.PreviewMouseWheel -= OnPreviewMouseWheel;
            sv.Unloaded -= OnUnloaded;
            Detach(sv);
        }
    }

    private static void OnUnloaded(object sender, RoutedEventArgs e)
    {
        if (sender is ScrollViewer sv) Detach(sv);
    }

    private static void Detach(ScrollViewer sv)
    {
        if (States.TryGetValue(sv, out var state))
            StopMomentum(sv, state);
    }

    // ── Event handler ─────────────────────────────────────────────────────────

    private static void OnPreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (sender is not ScrollViewer sv) return;
        if (sv.ScrollableHeight <= 0) return;

        int delta = e.Delta;
        if (delta == 0) return;

        var state = States.GetOrCreateValue(sv);

        long nowMs  = Clock.ElapsedMilliseconds;
        long gapMs  = nowMs - state.LastEventMs;
        state.LastEventMs = nowMs;

        // ── Resolve the target total travel for this input quantum ───────────
        //
        // For WheelScrollLines=-1 ("scroll one screen at a time"), use the
        // ScrollViewer's visible viewport height so a single notch moves one page.
        double totalTravel = ResolveScrollDistance(sv, Math.Abs(delta) / 120.0);

        // ── High-resolution / rapid-stream wheel ─────────────────────────────
        // Sub-120 deltas or rapid-fire events (some gaming mice, some drivers):
        // apply directly without momentum so it stays proportional.
        bool isHighRes =
            Math.Abs(delta) < 120 ||
            delta % 120 != 0 ||
            (gapMs > 0 && gapMs < ContinuousStreamMs);

        if (isHighRes)
        {
            StopMomentum(sv, state);
            // Precision touchpads already bake OS scroll speed & acceleration into delta,
            // so scale directly with HighResPixelsPerDetent rather than WheelScrollLines.
            double px = -(delta / 120.0) * HighResPixelsPerDetent;
            sv.ScrollToVerticalOffset(Math.Clamp(sv.VerticalOffset + px, 0, sv.ScrollableHeight));
            e.Handled = true;
            return;
        }

        // ── Standard discrete detent — momentum glide ─────────────────────────
        //
        // Normalised kick formula:
        //   total travel = kick / (1 − decay) = totalTravel
        //   ⟹  kick = totalTravel × (1 − decay)
        //
        // This guarantees the total coasted distance equals exactly
        // WheelScrollLines × LineHeightPx — the Windows scroll preference —
        // regardless of what DecayPerFrame is tuned to.
        double direction = delta > 0 ? -1.0 : 1.0;
        double kick = direction * totalTravel * (1.0 - DecayPerFrame);
        state.Velocity += kick;

        StartMomentum(sv, state);
        e.Handled = true;
    }

    /// <summary>
    /// Returns the target total scroll distance in pixels for <paramref name="notches"/>
    /// full 120-unit wheel notches, respecting the Windows scroll preference.
    /// </summary>
    private static double ResolveScrollDistance(ScrollViewer sv, double notches)
    {
        int lines = SystemParameters.WheelScrollLines;

        if (lines < 0)
        {
            // "Scroll one screen at a time" — use the visible viewport height.
            return notches * Math.Max(sv.ViewportHeight - LineHeightPx, LineHeightPx);
        }

        return notches * Math.Max(1, lines) * LineHeightPx;
    }

    // ── Momentum engine: CompositionTarget.Rendering ──────────────────────────
    //
    // Fires once per display frame (60 / 120 / 144 Hz), in sync with WPF's render
    // cycle.  Exponential decay each frame = ease-out curve whose total distance is
    // independent of refresh rate (since we're accumulating velocity, not time).

    private static void StartMomentum(ScrollViewer sv, ScrollState state)
    {
        if (state.RenderHandler != null) return; // already running

        state.RenderHandler = (_, _) => FrameTick(sv, state);
        CompositionTarget.Rendering += state.RenderHandler;
    }

    private static void StopMomentum(ScrollViewer sv, ScrollState state)
    {
        if (state.RenderHandler == null) return;
        CompositionTarget.Rendering -= state.RenderHandler;
        state.RenderHandler = null;
        state.Velocity = 0;
    }

    private static void FrameTick(ScrollViewer sv, ScrollState state)
    {
        if (Math.Abs(state.Velocity) < StopThreshold)
        {
            StopMomentum(sv, state);
            return;
        }

        double next = Math.Clamp(sv.VerticalOffset + state.Velocity, 0, sv.ScrollableHeight);
        sv.ScrollToVerticalOffset(next);
        state.Velocity *= DecayPerFrame;

        // Stop accumulating at content boundaries.
        if (next <= 0 || next >= sv.ScrollableHeight)
            StopMomentum(sv, state);
    }
}

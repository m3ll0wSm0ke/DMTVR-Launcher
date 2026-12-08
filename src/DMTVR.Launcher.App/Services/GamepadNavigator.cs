using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace DMTVR.Launcher.App.Services;

/// <summary>
/// Controller navigation (Xbox pads, and the Steam Deck: Steam Input shows its controls to Proton as an Xbox pad).
/// D-pad / left stick move between buttons, A presses, B goes back, Start / Menu opens or closes Settings, the right
/// stick scrolls, LB / RB jump between the main sections. A ring shows which button has focus while the pad is in use.
/// Reads XInput directly (no extra package); with no pad connected it does nothing.
/// </summary>
public sealed class GamepadNavigator
{
    readonly Window m_Window;
    readonly Func<FrameworkElement> m_ActiveLayer;
    readonly Action m_Back;
    readonly Action m_Menu;
    readonly DispatcherTimer m_Timer;
    ushort m_Previous;
    FocusNavigationDirection? m_Held;
    DateTime m_NextRepeat;
    FocusRing? m_Ring;
    bool m_PadActive;
    int m_FailedPolls;
    Point m_LastMouse;

    public GamepadNavigator(Window window, Func<FrameworkElement> activeLayer, Action back, Action menu)
    {
        m_Window = window; m_ActiveLayer = activeLayer; m_Back = back; m_Menu = menu;
        m_Timer = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(16) };
        m_Timer.Tick += (_, _) =>
        {
            // A pad problem must never take the launcher down: log once and stop reading the pad.
            try { Poll(); }
            catch (Exception e) { m_Timer.Stop(); Failed?.Invoke(e); }
        };
        // The mouse takes over again: hide the ring until the pad is used.
        // (WPF also sends a mouse move when a panel slides under a still cursor: only a real move counts.)
        window.PreviewMouseMove += (_, e) =>
        {
            var at = e.GetPosition(window);
            bool moved = (at - m_LastMouse).Length > 3;
            m_LastMouse = at;
            if (moved && m_PadActive) { m_PadActive = false; m_Ring?.Remove(); }
        };
        window.PreviewGotKeyboardFocus += (_, e) => { if (m_PadActive && e.NewFocus is FrameworkElement f) ShowRing(f); };
    }

    public void Start() => m_Timer.Start();

    /// <summary>Raised (once) if reading the pad fails; the navigator stops, the launcher carries on.</summary>
    public event Action<Exception>? Failed;

    /// <summary>Test aid (debug demos): pad states fed in place of XInput, one per poll; null = no pad.</summary>
    public Func<(ushort Buttons, short LeftX, short LeftY, short RightY)?>? FakePad { get; set; }

    void Poll()
    {
        if (!m_Window.IsActive && FakePad is null) { m_Previous = 0; m_Held = null; return; }
        XInput.Gamepad pad = default;
        if (FakePad is not null)
        {
            if (FakePad() is not { } f) return;
            pad = new XInput.Gamepad { Buttons = f.Buttons, LeftX = f.LeftX, LeftY = f.LeftY, RightY = f.RightY };
        }
        else if (!XInput.TryRead(out pad))
        {
            // No pad (or no XInput at all): check less often.
            if (++m_FailedPolls > 60) m_Timer.Interval = TimeSpan.FromMilliseconds(500);
            return;
        }
        if (m_FailedPolls > 0) { m_FailedPolls = 0; m_Timer.Interval = TimeSpan.FromMilliseconds(16); }

        ushort down = pad.Buttons;
        ushort pressed = (ushort)(down & ~m_Previous);
        m_Previous = down;

        // Direction: D-pad or left stick, with key-repeat while held.
        FocusNavigationDirection? dir =
            (down & XInput.DpadUp) != 0 || pad.LeftY > 16000 ? FocusNavigationDirection.Up :
            (down & XInput.DpadDown) != 0 || pad.LeftY < -16000 ? FocusNavigationDirection.Down :
            (down & XInput.DpadLeft) != 0 || pad.LeftX < -16000 ? FocusNavigationDirection.Left :
            (down & XInput.DpadRight) != 0 || pad.LeftX > 16000 ? FocusNavigationDirection.Right : null;
        var now = DateTime.UtcNow;
        if (dir != m_Held)
        {
            m_Held = dir;
            if (dir is { } d) { Move(d); m_NextRepeat = now.AddMilliseconds(380); }
        }
        else if (dir is { } d && now >= m_NextRepeat)
        {
            Move(d);
            m_NextRepeat = now.AddMilliseconds(110);
        }

        if ((pressed & XInput.A) != 0) Activate();
        if ((pressed & XInput.B) != 0) { Wake(); m_Back(); AfterLayerChange(); }
        if ((pressed & (XInput.Start | XInput.Back)) != 0) { Wake(); m_Menu(); AfterLayerChange(); }
        if ((pressed & XInput.RightShoulder) != 0) Move(FocusNavigationDirection.Next);
        if ((pressed & XInput.LeftShoulder) != 0) Move(FocusNavigationDirection.Previous);

        // Right stick scrolls whatever scrolls around the focused button (release notes, Settings).
        // (int): a stick pushed all the way reads -32768, and Math.Abs of that short overflows (owner's Steam Deck crash).
        if (Math.Abs((int)pad.RightY) > 9000 && FindScroller() is { } sv)
            sv.ScrollToVerticalOffset(sv.VerticalOffset - pad.RightY / 32767.0 * 18);
    }

    /// <summary>A panel opened or closed: once it's laid out, make sure focus (and the ring) is inside what's showing.</summary>
    void AfterLayerChange() => m_Window.Dispatcher.BeginInvoke(() =>
    {
        EnsureFocusInLayer();
        if (m_PadActive && Keyboard.FocusedElement is FrameworkElement f) ShowRing(f);
    }, DispatcherPriority.ContextIdle);

    void Wake()
    {
        if (m_PadActive) return;
        m_PadActive = true;
        if (Keyboard.FocusedElement is FrameworkElement f && IsInside(f, m_ActiveLayer())) ShowRing(f);
    }

    void Move(FocusNavigationDirection d)
    {
        bool wasActive = m_PadActive;
        Wake();
        // The first press only shows where you are (if something sensible already has focus).
        if (!EnsureFocusInLayer() && wasActive && Keyboard.FocusedElement is UIElement current)
        {
            var before = Keyboard.FocusedElement;
            current.MoveFocus(new TraversalRequest(d));
            // Never wander out of the panel that's open (Settings, the install panel).
            if (Keyboard.FocusedElement is DependencyObject now && !IsInside(now, m_ActiveLayer()) && before is IInputElement b) b.Focus();
        }
    }

    /// <summary>Puts focus on the first button of the open layer if it's elsewhere. True if it moved.</summary>
    bool EnsureFocusInLayer()
    {
        var layer = m_ActiveLayer();
        if (Keyboard.FocusedElement is DependencyObject f && IsInside(f, layer) && f is UIElement { IsVisible: true }) return false;
        var first = FirstFocusable(layer);
        if (first is null) return false;
        first.Focus();
        if (m_PadActive && first is FrameworkElement fe) ShowRing(fe);
        return true;
    }

    void Activate()
    {
        bool wasActive = m_PadActive;
        Wake();
        if (EnsureFocusInLayer() && !wasActive) return;
        switch (Keyboard.FocusedElement)
        {
            case RadioButton r: r.IsChecked = true; break;
            case ToggleButton t: t.IsChecked = !(t.IsChecked ?? false); break;
            case ButtonBase b when b.IsEnabled:
                if (UIElementAutomationPeer.CreatePeerForElement(b)?.GetPattern(PatternInterface.Invoke) is IInvokeProvider invoke) invoke.Invoke();
                break;
        }
    }

    ScrollViewer? FindScroller()
    {
        DependencyObject? d = Keyboard.FocusedElement as DependencyObject;
        while (d is not null && d is not ScrollViewer) d = VisualTreeHelper.GetParent(d);
        return d as ScrollViewer ?? Find<ScrollViewer>(m_ActiveLayer());
    }

    static T? Find<T>(DependencyObject root) where T : class
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var c = VisualTreeHelper.GetChild(root, i);
            if (c is T t && c is UIElement { IsVisible: true }) return t;
            if (Find<T>(c) is { } found) return found;
        }
        return null;
    }

    static UIElement? FirstFocusable(DependencyObject root)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var c = VisualTreeHelper.GetChild(root, i);
            if (c is UIElement { IsVisible: true, IsEnabled: true, Focusable: true } u && c is ButtonBase) return u;
            if (c is UIElement { IsVisible: false }) continue;
            if (FirstFocusable(c) is { } found) return found;
        }
        return null;
    }

    static bool IsInside(DependencyObject child, DependencyObject parent)
    {
        for (var d = child; d is not null; d = VisualTreeHelper.GetParent(d) ?? LogicalTreeHelper.GetParent(d))
            if (d == parent) return true;
        return false;
    }

    void ShowRing(FrameworkElement target)
    {
        m_Ring?.Remove();
        m_Ring = FocusRing.Attach(target);
    }

    /// <summary>An accent outline around the focused control (drawn on top, whatever the control's own template).</summary>
    sealed class FocusRing : Adorner
    {
        static readonly Pen Ring = MakePen();
        static Pen MakePen() { var p = new Pen(new SolidColorBrush(Color.FromRgb(0x2E, 0xE6, 0xC8)), 2.5); p.Freeze(); return p; }
        AdornerLayer? m_Layer;

        FocusRing(UIElement e) : base(e) { IsHitTestVisible = false; }

        public static FocusRing? Attach(FrameworkElement e)
        {
            var layer = AdornerLayer.GetAdornerLayer(e);
            if (layer is null) return null;
            var r = new FocusRing(e) { m_Layer = layer };
            layer.Add(r);
            return r;
        }

        public void Remove() => m_Layer?.Remove(this);

        protected override void OnRender(DrawingContext dc)
        {
            var size = AdornedElement.RenderSize;
            dc.DrawRoundedRectangle(null, Ring, new Rect(-3, -3, size.Width + 6, size.Height + 6), 6, 6);
        }
    }

    /// <summary>XInput (pad 0-3, first connected one). Wine / Proton ship xinput1_4 and xinput1_3.</summary>
    static class XInput
    {
        public const ushort DpadUp = 0x0001, DpadDown = 0x0002, DpadLeft = 0x0004, DpadRight = 0x0008,
            Start = 0x0010, Back = 0x0020, LeftShoulder = 0x0100, RightShoulder = 0x0200, A = 0x1000, B = 0x2000;

        [StructLayout(LayoutKind.Sequential)]
        public struct Gamepad { public ushort Buttons; public byte LeftTrigger, RightTrigger; public short LeftX, LeftY, RightX, RightY; }

        [StructLayout(LayoutKind.Sequential)]
        struct State { public uint Packet; public Gamepad Pad; }

        [DllImport("xinput1_4.dll", EntryPoint = "XInputGetState")] static extern uint Get14(uint user, out State s);
        [DllImport("xinput1_3.dll", EntryPoint = "XInputGetState")] static extern uint Get13(uint user, out State s);
        [DllImport("xinput9_1_0.dll", EntryPoint = "XInputGetState")] static extern uint Get910(uint user, out State s);

        static int s_Api = -1;   // which dll works; -2 = none

        public static bool TryRead(out Gamepad pad)
        {
            pad = default;
            if (s_Api == -2) return false;
            for (uint user = 0; user < 4; user++)
            {
                if (Call(user, out var s) == 0) { pad = s.Pad; return true; }
                if (s_Api == -2) return false;
            }
            return false;
        }

        static uint Call(uint user, out State s)
        {
            s = default;
            for (int api = s_Api < 0 ? 0 : s_Api; api < 3; api++)
            {
                try
                {
                    var r = api switch { 0 => Get14(user, out s), 1 => Get13(user, out s), _ => Get910(user, out s) };
                    s_Api = api;
                    return r;
                }
                catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { if (s_Api >= 0) break; }
            }
            s_Api = -2;
            return 1;
        }
    }
}

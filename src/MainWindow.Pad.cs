using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace Checkpoint;

public partial class MainWindow
{
    private Gamepad? _pad;

    private void StartGamepad()
    {
        _pad = new Gamepad();
        _pad.Changed += OnPad;
        Activated += (_, _) => UpdatePad();
        Deactivated += (_, _) => UpdatePad();
        LibraryPage.PadStateChanged += UpdatePad;
        UpdatePad();
    }

    private void UpdatePad()
    {
        if (_pad != null) _pad.Active = _settings.Controller && (IsActive || LibraryPage.GameRunning || LibraryPage.OverlayVisible);
    }

    private void OnPad(Pad before, Pad now)
    {
        if (!_settings.Controller) { UpdatePad(); return; }
        bool Hit(Pad button) => Gamepad.Pressed(before, now, button);

        if (Hit(Gamepad.Combos[Math.Clamp(_settings.PadCombo, 0, Gamepad.Combos.Length - 1)]))
        {
            LibraryPage.ToggleOverlay();
            UpdatePad();
        }
        else if (LibraryPage.OverlayVisible)
        {
            if (Hit(Pad.Down)) LibraryPage.MoveOverlay(1);
            if (Hit(Pad.Up)) LibraryPage.MoveOverlay(-1);
            if (Hit(Pad.A)) LibraryPage.ConfirmOverlay();
            if (Hit(Pad.B)) { LibraryPage.ToggleOverlay(); UpdatePad(); }
        }
        else if (IsActive)
        {
            if (Hit(Pad.Up)) Move(FocusNavigationDirection.Up);
            if (Hit(Pad.Down)) Move(FocusNavigationDirection.Down);
            if (Hit(Pad.Left)) Move(FocusNavigationDirection.Left);
            if (Hit(Pad.Right)) Move(FocusNavigationDirection.Right);
            if (Hit(Pad.A)) Press();
            if (Hit(Pad.B)) { TabGames.IsChecked = true; LibraryPage.Back(); }
        }
    }

    private void Move(FocusNavigationDirection direction)
    {
        if (Keyboard.FocusedElement is UIElement element && element != this) element.MoveFocus(new TraversalRequest(direction));
        else LibraryPage.FocusList();
    }

    private void Press()
    {
        switch (Keyboard.FocusedElement)
        {
            case RadioButton radio: radio.IsChecked = true; break;
            case ToggleButton toggle:
                toggle.IsChecked = toggle.IsChecked != true;
                toggle.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                break;
            case ButtonBase button: button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); break;
            case ListBoxItem item: item.IsSelected = true; break;
        }
    }
}

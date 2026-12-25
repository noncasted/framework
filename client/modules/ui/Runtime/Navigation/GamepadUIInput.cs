using Global.Inputs;
using UnityEngine;
using UnityEngine.EventSystems;

namespace Global.UI;

// The input of the uGUI event system (StandaloneInputModule.inputOverride), added to the object of the event
// system by UINavigation for the lifetime of its scope.
// - The navigation of the module comes from the gamepad by meaning (IGamepadReader): the d-pad and the left stick
//   move the selection (GamepadNavigation), A submits, B cancels. A substituted reader drives the UI too, and the
//   d-pad works on every platform (its axes differ). The keyboard does not navigate: the menus never had it, and
//   any key takes the scheme to KeyboardMouse, which drops the selection.
// - In the Gamepad scheme the mouse is reported far off the screen: what it hovered gets its pointer exit, so a
//   hover and a selection are never seen at once. A held mouse button gives the real position back at once (the
//   click takes the scheme back to KeyboardMouse).
// - Everything else (the mouse in other schemes, touches, the composition of the IME) forwards to the previous
//   override if there was one, otherwise to the base Input.
public class GamepadUIInput : BaseInput
{
    private static readonly Vector2 OffScreen = new(-100000f, -100000f);

    private IInputScheme _scheme;
    private IGamepadReader _gamepad;
    private InputOptions _options;
    private StandaloneInputModule _module;
    private BaseInput _previous;

    private int _suppressedSubmitFrame = -1;
    private bool _isMoveSuppressed;

    public override string compositionString => _previous != null ? _previous.compositionString : base.compositionString;

    public override IMECompositionMode imeCompositionMode
    {
        get => _previous != null ? _previous.imeCompositionMode : base.imeCompositionMode;
        set
        {
            if (_previous != null)
                _previous.imeCompositionMode = value;
            else
                base.imeCompositionMode = value;
        }
    }

    public override Vector2 compositionCursorPos
    {
        get => _previous != null ? _previous.compositionCursorPos : base.compositionCursorPos;
        set
        {
            if (_previous != null)
                _previous.compositionCursorPos = value;
            else
                base.compositionCursorPos = value;
        }
    }

    public override bool mousePresent => _previous != null ? _previous.mousePresent : base.mousePresent;

    public override Vector2 mousePosition => IsMouseHidden() == true
        ? OffScreen
        : _previous != null ? _previous.mousePosition : base.mousePosition;

    public override Vector2 mouseScrollDelta => _previous != null ? _previous.mouseScrollDelta : base.mouseScrollDelta;

    public override float mouseScrollDeltaPerTick => _previous != null ? _previous.mouseScrollDeltaPerTick : base.mouseScrollDeltaPerTick;

    public override bool touchSupported => _previous != null ? _previous.touchSupported : base.touchSupported;

    public override int touchCount => _previous != null ? _previous.touchCount : base.touchCount;

    public void Construct(
        IInputScheme scheme,
        IGamepadReader gamepad,
        InputOptions options,
        StandaloneInputModule module,
        BaseInput previous = null)
    {
        _scheme = scheme;
        _gamepad = gamepad;
        _options = options;
        _module = module;
        _previous = previous;

        module.inputOverride = this;
    }

    // The press that has just put the selection on a button (a window opened, the scheme switched) must not press
    // it too: the submit of this frame and of the next one is dropped (the module may have read this frame before
    // the selection was made), the move - until the direction is let go.
    public void SuppressPress()
    {
        _suppressedSubmitFrame = Time.frameCount;
        _isMoveSuppressed = true;
    }

    public override bool GetMouseButtonDown(int button)
    {
        return _previous != null ? _previous.GetMouseButtonDown(button) : base.GetMouseButtonDown(button);
    }

    public override bool GetMouseButtonUp(int button)
    {
        return _previous != null ? _previous.GetMouseButtonUp(button) : base.GetMouseButtonUp(button);
    }

    public override bool GetMouseButton(int button)
    {
        return _previous != null ? _previous.GetMouseButton(button) : base.GetMouseButton(button);
    }

    public override Touch GetTouch(int index)
    {
        return _previous != null ? _previous.GetTouch(index) : base.GetTouch(index);
    }

    public override float GetAxisRaw(string axisName)
    {
        if (axisName == _module.horizontalAxis)
            return GetMove().x;

        if (axisName == _module.verticalAxis)
            return GetMove().y;

        return _previous != null ? _previous.GetAxisRaw(axisName) : base.GetAxisRaw(axisName);
    }

    public override bool GetButtonDown(string buttonName)
    {
        if (buttonName == _module.submitButton)
            return Time.frameCount - _suppressedSubmitFrame > 1 && _gamepad.WasPressed(GamepadButton.A) == true;

        if (buttonName == _module.cancelButton)
            return _gamepad.WasPressed(GamepadButton.B);

        return _previous != null ? _previous.GetButtonDown(buttonName) : base.GetButtonDown(buttonName);
    }

    private Vector2 GetMove()
    {
        var direction = GamepadNavigation.GetDirection(_gamepad, _options);

        if (direction == Vector2Int.zero)
            _isMoveSuppressed = false;

        if (_isMoveSuppressed == true)
            return Vector2.zero;

        return direction;
    }

    private bool IsMouseHidden()
    {
        if (_scheme.Current.Value != InputSchemeType.Gamepad)
            return false;

        return GetMouseButton(0) == false && GetMouseButton(1) == false && GetMouseButton(2) == false;
    }
}

using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

/// Единый ввод для мыши (редактор) и касания (Android).
/// Работает и со старым Input Manager, и с новым Input System.
public static class PointerInput
{
    public static bool Down, Held, Up, Rotate;
    public static Vector2 Pos;

    public static void Poll()
    {
#if ENABLE_INPUT_SYSTEM
        Rotate = Keyboard.current != null &&
                 (Keyboard.current.rKey.wasPressedThisFrame || Keyboard.current.spaceKey.wasPressedThisFrame);
        if (Mouse.current != null && Mouse.current.rightButton.wasPressedThisFrame)
            Rotate = true;

        var p = Pointer.current;
        if (p == null) { Down = Held = Up = false; return; }
        Down = p.press.wasPressedThisFrame;
        Held = p.press.isPressed;
        Up = p.press.wasReleasedThisFrame;
        Pos = p.position.ReadValue();
#else
        Down = Input.GetMouseButtonDown(0);
        Held = Input.GetMouseButton(0);
        Up = Input.GetMouseButtonUp(0);
        Rotate = Input.GetKeyDown(KeyCode.R) || Input.GetKeyDown(KeyCode.Space) || Input.GetMouseButtonDown(1);
        Pos = Input.mousePosition;
#endif
    }
}

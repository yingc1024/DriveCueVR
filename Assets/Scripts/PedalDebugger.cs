using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;

/// <summary>
/// Temporary diagnostic script — attach to any GameObject, connect T300, run game.
/// Prints all non-zero axis values from ALL input devices every 0.5 seconds.
///
/// Steps:
///   1. Run game with T300 connected
///   2. Don't touch anything — note which axes show non-zero (rest values)
///   3. Press ONLY the RIGHT pedal (gas) — note which axis changes
///   4. Press ONLY the MIDDLE pedal (brake) — note which axis changes
///   5. Press ONLY the LEFT pedal (clutch) — note which axis changes
///   6. Copy the console output and send to me
///   7. Remove this script when done
/// </summary>
public class PedalDebugger : MonoBehaviour
{
    private float timer = 0f;

    void Update()
    {
        timer += Time.deltaTime;
        if (timer < 0.5f) return;
        timer = 0f;

        foreach (var device in InputSystem.devices)
        {
            // Skip keyboard, mouse, touchscreen
            if (device is Keyboard || device is Mouse || device is Touchscreen)
                continue;

            foreach (var control in device.allControls)
            {
                if (control is AxisControl axis)
                {
                    float val = axis.ReadValue();
                    if (Mathf.Abs(val) > 0.01f)
                    {
                        Debug.Log($"[{device.name}] {control.path} = {val:F4}");
                    }
                }
            }
        }
    }
}

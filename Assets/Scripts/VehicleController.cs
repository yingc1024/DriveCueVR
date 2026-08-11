using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// Vehicle controller with universal input support.
///
/// Uses Unity New Input System's InputAction with multiple bindings,
/// so any connected device automatically works:
///   - Keyboard: W/↑ = throttle, S/↓/Space = brake, A/D/←/→ = steer
///   - Quest 3 controller: right trigger = throttle, left trigger = brake,
///                         left thumbstick X = steer
///   - Gamepad (Xbox/PS): right trigger = throttle, left trigger = brake,
///                        left stick X = steer
///   - Steering wheel + pedals (Logitech G29, Thrustmaster, etc.):
///                        wheel axis = steer, pedal axes = throttle/brake
///
/// No configuration needed — all bindings are active simultaneously.
/// Whichever device provides input gets used.
/// </summary>
public class VehicleController : MonoBehaviour
{
    [Header("Speed Settings")]
    public float maxSpeed = 8.9f;           // m/s (≈32 km/h, London 20mph limit)
    public float acceleration = 3f;          // m/s²
    public float brakeForce = 6f;            // m/s² (rampTime handles onset smoothing)
    public float drag = 1f;                  // natural deceleration when no input

    [Header("Steering Settings")]
    public float maxSteerAngle = 30f;        // degrees
    public float steerSpeed = 60f;           // degrees per second (keyboard/button)
    public float steerReturnSpeed = 90f;     // auto-center speed when no input
    [Tooltip("Invert joystick/wheel steering axis only (does not affect keyboard or XR controller)")]
    public bool invertWheelSteering = true;

    [Header("Lateral Movement")]
    public float lateralSensitivity = 2f;

    [Tooltip("Maximum lateral offset from centre of lane")]
    public float maxLateralOffset = 4.5f;

    [Header("Steering Wheel Model (optional)")]
    public Transform steeringWheelModel;
    public float wheelModelMaxAngle = 450f;

    [Header("Motion Sickness Reduction")]
    [Tooltip("Darken peripheral vision during speed changes to reduce vestibular-visual conflict")]
    public bool enableVignette = true;
    [Tooltip("How much to restrict FOV during max braking (0=none, 1=full tunnel)")]
    [Range(0f, 0.6f)]
    public float maxBrakeVignetteIntensity = 0.4f;
    [Tooltip("How much to restrict FOV during acceleration (typically lower than brake)")]
    [Range(0f, 0.4f)]
    public float maxAccelVignetteIntensity = 0.25f;
    [Tooltip("Seconds for throttle input to ramp from 0→1 (reduces acceleration jerk)")]
    [Range(0.1f, 1.5f)]
    public float throttleRampTime = 0.5f;
    [Tooltip("Seconds for brake input to ramp from 0→1 (higher = softer deceleration onset)")]
    [Range(0.1f, 1.5f)]
    public float brakeRampTime = 0.4f;

    // ─── Runtime state ───
    [HideInInspector] public float currentSpeed;
    [HideInInspector] public float currentSteerAngle;
    [HideInInspector] public float lateralPosition;
    [HideInInspector] public float currentVignetteIntensity;

    private bool isBraking;
    private float smoothedThrottle;
    private float smoothedBrake;

    // ─── Input Actions ───
    private InputAction throttleAction;
    private InputAction brakeAction;
    private InputAction steerAction;
    private InputControl<float> t300ThrottleControl;

    void OnEnable()
    {
        // ── Throttle: value 0-1 ──
        throttleAction = new InputAction("Throttle", InputActionType.Value);
        // Keyboard
        throttleAction.AddBinding("<Keyboard>/w");
        throttleAction.AddBinding("<Keyboard>/upArrow");
        // Quest 3 / Gamepad: right trigger
        throttleAction.AddBinding("<Gamepad>/rightTrigger");
        throttleAction.AddBinding("<XRController>{RightHand}/trigger");
        // T300 gas pedal: handled via t300ThrottleControl in Update()

        // ── Brake: value 0-1 ──
        brakeAction = new InputAction("Brake", InputActionType.Value);
        // Keyboard
        brakeAction.AddBinding("<Keyboard>/space");
        brakeAction.AddBinding("<Keyboard>/s");
        brakeAction.AddBinding("<Keyboard>/downArrow");
        // Quest 3 / Gamepad: left trigger
        brakeAction.AddBinding("<Gamepad>/leftTrigger");
        brakeAction.AddBinding("<XRController>{LeftHand}/trigger");
        // Steering wheel pedals (T300 brake pedal — match any HID device with Y axis)
        brakeAction.AddBinding("<HID>/stick/y");
        brakeAction.AddBinding("<Joystick>/stick/y");

        // ── Steer: value -1 to +1 ──
        steerAction = new InputAction("Steer", InputActionType.Value);
        // Keyboard: composite 1D axis
        steerAction.AddCompositeBinding("1DAxis")
            .With("Negative", "<Keyboard>/a")
            .With("Positive", "<Keyboard>/d");
        steerAction.AddCompositeBinding("1DAxis")
            .With("Negative", "<Keyboard>/leftArrow")
            .With("Positive", "<Keyboard>/rightArrow");
        // Quest 3 / Gamepad: left thumbstick X
        steerAction.AddBinding("<Gamepad>/leftStick/x");
        steerAction.AddBinding("<XRController>{LeftHand}/thumbstick/x");
        // Steering wheel rotation (HID joystick X axis — inverted for T300)
        // steerAction.AddBinding("<Joystick>/stick/x").WithProcessor("invert");
        steerAction.AddBinding("<Joystick>/stick/x");

        throttleAction.Enable();
        brakeAction.Enable();
        steerAction.Enable();

        // Find T300 gas pedal rZ control on any device
        foreach (var device in InputSystem.devices)
        {
            var rz = device.TryGetChildControl<InputControl<float>>("rz");
            if (rz != null)
            {
                t300ThrottleControl = rz;
                Debug.Log("Found T300 throttle on: " + device.name);
                break;
            }
        }
    }

    void OnDisable()
    {
        throttleAction?.Disable();
        brakeAction?.Disable();
        steerAction?.Disable();

        throttleAction?.Dispose();
        brakeAction?.Dispose();
        steerAction?.Dispose();
    }

    void Update()
    {
        float dt = Time.deltaTime;

        // ── Read input from whichever device is active ──
        float throttleInput = throttleAction.ReadValue<float>();
        // T300 pedal: rZ goes 1(released)→-1(pressed), remap to 0→1
        if (t300ThrottleControl != null)
        {
            float raw = t300ThrottleControl.ReadValue();
            float mapped = Mathf.Clamp01((1f - raw) * 0.5f);
            if (mapped < 0.05f) mapped = 0f;  // deadzone
            if (mapped > throttleInput) throttleInput = mapped;
        }
        float brakeInput = brakeAction.ReadValue<float>();
        float steerInput = steerAction.ReadValue<float>();

        // DEBUG: remove after confirming axes
        if (Time.frameCount % 60 == 0)
            Debug.Log($"[INPUT] throttle={throttleInput:F3} brake={brakeInput:F3} steer={steerInput:F3}");

        // ── Acceleration buffer: smooth throttle only ──
        float tRamp = 1f / Mathf.Max(throttleRampTime, 0.01f);
        smoothedThrottle = Mathf.MoveTowards(smoothedThrottle, throttleInput, tRamp * dt);

        isBraking = brakeInput > 0.1f;

        // ── Throttle / Brake (binary brake: full force once pedal detected) ──
        if (isBraking)
        {
            currentSpeed -= brakeForce * brakeInput * dt;
        }
        else if (smoothedThrottle > 0.01f)
        {
            currentSpeed += acceleration * smoothedThrottle * dt;
        }
        else
        {
            currentSpeed -= drag * dt;
        }

        currentSpeed = Mathf.Clamp(currentSpeed, 0f, maxSpeed);

        // ── Speed-change vignette (motion sickness reduction) ──
        if (enableVignette)
        {
            float targetVignette;
            if (isBraking)
                targetVignette = brakeInput * maxBrakeVignetteIntensity;
            else if (smoothedThrottle > 0.1f && currentSpeed < maxSpeed * 0.95f)
                targetVignette = smoothedThrottle * maxAccelVignetteIntensity;
            else
                targetVignette = 0f;

            currentVignetteIntensity = Mathf.MoveTowards(
                currentVignetteIntensity, targetVignette, dt * 3f);
        }

        // ── Steering ──
        // For analog input (thumbstick, wheel): directly set angle proportionally
        // For digital input (keyboard): ramp angle over time
        bool isAnalogSteer = Mathf.Abs(steerInput) > 0.01f && Mathf.Abs(steerInput) < 0.99f;

        if (isAnalogSteer)
        {
            // Analog: direct proportional mapping
            currentSteerAngle = steerInput * maxSteerAngle;
        }
        else if (Mathf.Abs(steerInput) > 0.01f)
        {
            // Digital (keyboard): ramp over time
            currentSteerAngle += Mathf.Sign(steerInput) * steerSpeed * dt;
            currentSteerAngle = Mathf.Clamp(currentSteerAngle, -maxSteerAngle, maxSteerAngle);
        }
        else
        {
            // No input: auto-center
            currentSteerAngle = Mathf.MoveTowards(currentSteerAngle, 0f, steerReturnSpeed * dt);
        }

        // ── Apply movement ──
        float forwardDelta = currentSpeed * dt;
        float lateralDelta = (currentSteerAngle / maxSteerAngle) * lateralSensitivity * (currentSpeed / maxSpeed) * dt;

        transform.position += new Vector3(lateralDelta, 0, forwardDelta);

        // Clamp lateral position to lane boundaries
        if (maxLateralOffset > 0f)
        {
            float clampedX = Mathf.Clamp(transform.position.x, -maxLateralOffset, maxLateralOffset);
            transform.position = new Vector3(clampedX, transform.position.y, transform.position.z);
        }

        lateralPosition = transform.position.x;

        // ── Steering wheel model ──
        if (steeringWheelModel != null)
        {
            float visualAngle = (currentSteerAngle / maxSteerAngle) * wheelModelMaxAngle;
            steeringWheelModel.localRotation = Quaternion.Euler(0, 0, visualAngle);
        }
    }

    public float GetSpeedKmh() => currentSpeed * 3.6f;
    public float GetSpeedMph() => currentSpeed * 2.237f;
    public bool IsBraking() => isBraking;
    public bool IsThrottling() => smoothedThrottle > 0.01f;

    public void ForceStop()
    {
        currentSpeed = 0f;
    }
}




// using UnityEngine;
// using UnityEngine.InputSystem;

// /// <summary>
// /// Vehicle controller with universal input support.
// ///
// /// Uses Unity New Input System's InputAction with multiple bindings,
// /// so any connected device automatically works:
// ///   - Keyboard: W/↑ = throttle, S/↓/Space = brake, A/D/←/→ = steer
// ///   - Quest 3 controller: right trigger = throttle, left trigger = brake,
// ///                         left thumbstick X = steer
// ///   - Gamepad (Xbox/PS): right trigger = throttle, left trigger = brake,
// ///                        left stick X = steer
// ///   - Steering wheel + pedals (Logitech G29, Thrustmaster, etc.):
// ///                        wheel axis = steer, pedal axes = throttle/brake
// ///
// /// No configuration needed — all bindings are active simultaneously.
// /// Whichever device provides input gets used.
// /// </summary>
// public class VehicleController : MonoBehaviour
// {
//     [Header("Speed Settings")]
//     public float maxSpeed = 8.9f;           // m/s (≈32 km/h, London 20mph limit)
//     public float acceleration = 3f;          // m/s²
//     public float brakeForce = 4.5f;          // m/s² (~0.45g, normal urban braking)
//     public float drag = 1f;                  // natural deceleration when no input

//     [Header("Steering Settings")]
//     public float maxSteerAngle = 30f;        // degrees
//     public float steerSpeed = 60f;           // degrees per second (keyboard/button)
//     public float steerReturnSpeed = 90f;     // auto-center speed when no input
//     [Tooltip("Invert joystick/wheel steering axis only (does not affect keyboard or XR controller)")]
//     public bool invertWheelSteering = true;

//     [Header("Lateral Movement")]
//     public float lateralSensitivity = 2f;

//     [Header("Steering Wheel Model (optional)")]
//     public Transform steeringWheelModel;
//     public float wheelModelMaxAngle = 450f;

//     [Header("Motion Sickness Reduction")]
//     [Tooltip("Darken peripheral vision during speed changes to reduce vestibular-visual conflict")]
//     public bool enableVignette = true;
//     [Tooltip("How much to restrict FOV during max braking (0=none, 1=full tunnel)")]
//     [Range(0f, 0.6f)]
//     public float maxBrakeVignetteIntensity = 0.4f;
//     [Tooltip("How much to restrict FOV during acceleration (typically lower than brake)")]
//     [Range(0f, 0.4f)]
//     public float maxAccelVignetteIntensity = 0.25f;
//     [Tooltip("Seconds for throttle input to ramp from 0→1 (reduces acceleration jerk)")]
//     [Range(0.1f, 1.5f)]
//     public float throttleRampTime = 0.5f;
//     [Tooltip("Seconds for brake input to ramp from 0→1 (higher = softer deceleration onset)")]
//     [Range(0.1f, 1.5f)]
//     public float brakeRampTime = 0.4f;

//     // ─── Runtime state ───
//     [HideInInspector] public float currentSpeed;
//     [HideInInspector] public float currentSteerAngle;
//     [HideInInspector] public float lateralPosition;
//     [HideInInspector] public float currentVignetteIntensity;

//     private bool isBraking;
//     private float smoothedThrottle;
//     private float smoothedBrake;

//     // ─── Input Actions ───
//     private InputAction throttleAction;
//     private InputAction brakeAction;
//     private InputAction steerAction;

//     void OnEnable()
//     {
//         // ── Throttle: value 0-1 ──
//         throttleAction = new InputAction("Throttle", InputActionType.Value);
//         // Keyboard
//         throttleAction.AddBinding("<Keyboard>/w");
//         throttleAction.AddBinding("<Keyboard>/upArrow");
//         // Quest 3 / Gamepad: right trigger
//         throttleAction.AddBinding("<Gamepad>/rightTrigger");
//         throttleAction.AddBinding("<XRController>{RightHand}/trigger");
//         // Steering wheel pedals (HID joystick — gas pedal typically on Y+ or rZ axis)
//         throttleAction.AddBinding("<Joystick>/stick/y");

//         // ── Brake: value 0-1 ──
//         brakeAction = new InputAction("Brake", InputActionType.Value);
//         // Keyboard
//         brakeAction.AddBinding("<Keyboard>/space");
//         brakeAction.AddBinding("<Keyboard>/s");
//         brakeAction.AddBinding("<Keyboard>/downArrow");
//         // Quest 3 / Gamepad: left trigger
//         brakeAction.AddBinding("<Gamepad>/leftTrigger");
//         brakeAction.AddBinding("<XRController>{LeftHand}/trigger");
//         // Steering wheel pedals (brake pedal)
//         brakeAction.AddBinding("<Joystick>/stick/rz");

//         // ── Steer: value -1 to +1 ──
//         steerAction = new InputAction("Steer", InputActionType.Value);
//         // Keyboard: composite 1D axis
//         steerAction.AddCompositeBinding("1DAxis")
//             .With("Negative", "<Keyboard>/a")
//             .With("Positive", "<Keyboard>/d");
//         steerAction.AddCompositeBinding("1DAxis")
//             .With("Negative", "<Keyboard>/leftArrow")
//             .With("Positive", "<Keyboard>/rightArrow");
//         // Quest 3 / Gamepad: left thumbstick X
//         steerAction.AddBinding("<Gamepad>/leftStick/x");
//         steerAction.AddBinding("<XRController>{LeftHand}/thumbstick/x");
//         // Steering wheel rotation (HID joystick X axis — inverted for T300)
//         steerAction.AddBinding("<Joystick>/stick/x").WithProcessor("invert");

//         throttleAction.Enable();
//         brakeAction.Enable();
//         steerAction.Enable();
//     }

//     void OnDisable()
//     {
//         throttleAction?.Disable();
//         brakeAction?.Disable();
//         steerAction?.Disable();

//         throttleAction?.Dispose();
//         brakeAction?.Dispose();
//         steerAction?.Dispose();
//     }

//     void Update()
//     {
//         float dt = Time.deltaTime;

//         // ── Read input from whichever device is active ──
//         float throttleInput = throttleAction.ReadValue<float>();
//         float brakeInput = brakeAction.ReadValue<float>();
//         float steerInput = steerAction.ReadValue<float>();

//         // ── Acceleration buffer: smooth inputs to reduce jerk ──
//         float tRamp = 1f / Mathf.Max(throttleRampTime, 0.01f);
//         // float bRamp = 1f / Mathf.Max(brakeRampTime, 0.01f);
//         smoothedThrottle = Mathf.MoveTowards(smoothedThrottle, throttleInput, tRamp * dt);
//         // smoothedBrake = Mathf.MoveTowards(smoothedBrake, brakeInput, bRamp * dt);

//         isBraking = brakeInput > 0.1f;   // raw input for immediate detection

//         // ── Throttle / Brake (using smoothed inputs) ──
//         if (isBraking)
//         {
//             currentSpeed -= brakeForce * brakeInput * dt;
//         }
//         else if (smoothedThrottle > 0.01f)
//         {
//             currentSpeed += acceleration * smoothedThrottle * dt;
//         }
//         else
//         {
//             currentSpeed -= drag * dt;
//         }

//         currentSpeed = Mathf.Clamp(currentSpeed, 0f, maxSpeed);

//         // ── Speed-change vignette (motion sickness reduction) ──
//         if (enableVignette)
//         {
//             float targetVignette;
//             if (isBraking)
//                 targetVignette = brakeInput * maxBrakeVignetteIntensity;
//             else if (smoothedThrottle > 0.1f && currentSpeed < maxSpeed * 0.95f)
//                 targetVignette = smoothedThrottle * maxAccelVignetteIntensity;
//             else
//                 targetVignette = 0f;

//             currentVignetteIntensity = Mathf.MoveTowards(
//                 currentVignetteIntensity, targetVignette, dt * 3f);
//         }

//         // ── Steering ──
//         // For analog input (thumbstick, wheel): directly set angle proportionally
//         // For digital input (keyboard): ramp angle over time
//         bool isAnalogSteer = Mathf.Abs(steerInput) > 0.01f && Mathf.Abs(steerInput) < 0.99f;

//         if (isAnalogSteer)
//         {
//             // Analog: direct proportional mapping
//             currentSteerAngle = steerInput * maxSteerAngle;
//         }
//         else if (Mathf.Abs(steerInput) > 0.01f)
//         {
//             // Digital (keyboard): ramp over time
//             currentSteerAngle += Mathf.Sign(steerInput) * steerSpeed * dt;
//             currentSteerAngle = Mathf.Clamp(currentSteerAngle, -maxSteerAngle, maxSteerAngle);
//         }
//         else
//         {
//             // No input: auto-center
//             currentSteerAngle = Mathf.MoveTowards(currentSteerAngle, 0f, steerReturnSpeed * dt);
//         }

//         // ── Apply movement ──
//         float forwardDelta = currentSpeed * dt;
//         float lateralDelta = (currentSteerAngle / maxSteerAngle) * lateralSensitivity * (currentSpeed / maxSpeed) * dt;

//         transform.position += new Vector3(lateralDelta, 0, forwardDelta);
//         lateralPosition = transform.position.x;

//         // ── Steering wheel model ──
//         if (steeringWheelModel != null)
//         {
//             float visualAngle = (currentSteerAngle / maxSteerAngle) * wheelModelMaxAngle;
//             steeringWheelModel.localRotation = Quaternion.Euler(0, 0, -visualAngle);
//         }
//     }

//     public float GetSpeedKmh() => currentSpeed * 3.6f;
//     public float GetSpeedMph() => currentSpeed * 2.237f;
//     public bool IsBraking() => isBraking;

//     public void ForceStop()
//     {
//         currentSpeed = 0f;
//     }
// }

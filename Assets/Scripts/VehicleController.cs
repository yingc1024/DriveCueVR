using UnityEngine;
using UnityEngine.InputSystem;

public class VehicleController : MonoBehaviour
{
    [Header("Speed Settings")]
    public float maxSpeed = 8.9f;           // m/s (≈32 km/h, London 20mph limit)
    public float acceleration = 3f;          // m/s²
    public float brakeForce = 6f;            // m/s²
    public float drag = 1f;                  // natural deceleration when no input

    [Header("Steering Settings")]
    public float maxSteerAngle = 30f;        // degrees
    public float steerSpeed = 60f;           // degrees per second (keyboard/button)
    public float steerReturnSpeed = 90f;     // auto-center speed when no input

    [Header("Lateral Movement")]
    public float lateralSensitivity = 2f;

    [Header("Steering Wheel Model (optional)")]
    public Transform steeringWheelModel;
    public float wheelModelMaxAngle = 450f;

    [Header("Motion Sickness Reduction")]
    [Tooltip("Darken peripheral vision during braking to reduce vestibular-visual conflict")]
    public bool enableBrakeVignette = true;
    [Tooltip("How much to restrict FOV during max braking (0=none, 1=full tunnel)")]
    [Range(0f, 0.6f)]
    public float maxVignetteIntensity = 0.4f;

    // ─── Runtime state ───
    [HideInInspector] public float currentSpeed;
    [HideInInspector] public float currentSteerAngle;
    [HideInInspector] public float lateralPosition;
    [HideInInspector] public float currentVignetteIntensity;

    private bool isBraking;

    // ─── Input Actions ───
    private InputAction throttleAction;
    private InputAction brakeAction;
    private InputAction steerAction;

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
        // Steering wheel pedals (HID joystick — gas pedal typically on Y+ or rZ axis)
        // throttleAction.AddBinding("<Joystick>/stick/y");
        throttleAction.AddBinding("<Joystick>/rz").WithProcessor("scale(factor=-1),normalize(min=-1,max=1,zero=-1)");

        // ── Brake: value 0-1 ──
        brakeAction = new InputAction("Brake", InputActionType.Value);
        // Keyboard
        brakeAction.AddBinding("<Keyboard>/space");
        brakeAction.AddBinding("<Keyboard>/s");
        brakeAction.AddBinding("<Keyboard>/downArrow");
        // Quest 3 / Gamepad: left trigger
        brakeAction.AddBinding("<Gamepad>/leftTrigger");
        brakeAction.AddBinding("<XRController>{LeftHand}/trigger");
        // Steering wheel pedals (brake pedal)
        brakeAction.AddBinding("<Joystick>/stick/y").WithProcessor("normalize(min=-1,max=1,zero=-1)");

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
        // Steering wheel rotation (HID joystick X axis)
        steerAction.AddBinding("<Joystick>/stick/x").WithProcessor("scale(factor=4)");

        throttleAction.Enable();
        brakeAction.Enable();
        steerAction.Enable();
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

        if (Time.frameCount % 30 == 0)
        {
            float t = throttleAction.ReadValue<float>();
            float b = brakeAction.ReadValue<float>();
            float s = steerAction.ReadValue<float>();
            Debug.Log($"T={t:F3}, B={b:F3}, S={s:F3}");
        }

        float dt = Time.deltaTime;

        // ── Read input from whichever device is active ──
        float throttleInput = throttleAction.ReadValue<float>();
        float brakeInput = brakeAction.ReadValue<float>();
        float steerInput = steerAction.ReadValue<float>();

        isBraking = brakeInput > 0.1f;

        // ── Throttle / Brake ──
        if (isBraking)
        {
            currentSpeed -= brakeForce * brakeInput * dt;
        }
        else if (throttleInput > 0.01f)
        {
            currentSpeed += acceleration * throttleInput * dt;
        }
        else
        {
            currentSpeed -= drag * dt;
        }

        currentSpeed = Mathf.Clamp(currentSpeed, 0f, maxSpeed);

        // ── Brake vignette (motion sickness reduction) ──
        if (enableBrakeVignette)
        {
            float targetVignette = isBraking ? brakeInput * maxVignetteIntensity : 0f;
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
        lateralPosition = transform.position.x;

        // ── Steering wheel model ──
        if (steeringWheelModel != null)
        {
            float visualAngle = (currentSteerAngle / maxSteerAngle) * wheelModelMaxAngle;
            steeringWheelModel.localRotation = Quaternion.Euler(0, 0, -visualAngle);
        }
    }

    public float GetSpeedKmh() => currentSpeed * 3.6f;
    public float GetSpeedMph() => currentSpeed * 2.237f;
    public bool IsBraking() => isBraking;

    public void ForceStop()
    {
        currentSpeed = 0f;
    }
}

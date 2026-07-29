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
    public float steerSpeed = 60f;           // degrees per second
    public float steerReturnSpeed = 90f;     // auto-center speed when no input

    [Header("Lateral Movement")]
    public float lateralSensitivity = 2f;

    [Header("Steering Wheel Model (optional)")]
    public Transform steeringWheelModel;
    public float wheelModelMaxAngle = 450f;

    // ─── Runtime state ───
    [HideInInspector] public float currentSpeed;
    [HideInInspector] public float currentSteerAngle;
    [HideInInspector] public float lateralPosition;

    private bool isBraking;

    void Update()
    {
        Keyboard kb = Keyboard.current;
        if (kb == null) return;

        float dt = Time.deltaTime;

        // ── Read input ──
        float throttleInput = 0f;
        if (kb.wKey.isPressed || kb.upArrowKey.isPressed)
            throttleInput = 1f;

        isBraking = kb.spaceKey.isPressed || kb.sKey.isPressed || kb.downArrowKey.isPressed;

        float steerInput = 0f;
        if (kb.dKey.isPressed || kb.rightArrowKey.isPressed)
            steerInput = 1f;
        else if (kb.aKey.isPressed || kb.leftArrowKey.isPressed)
            steerInput = -1f;

        // ── Throttle / Brake ──
        if (isBraking)
        {
            currentSpeed -= brakeForce * dt;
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

        // ── Steering ──
        if (Mathf.Abs(steerInput) > 0.01f)
        {
            currentSteerAngle += steerInput * steerSpeed * dt;
            currentSteerAngle = Mathf.Clamp(currentSteerAngle, -maxSteerAngle, maxSteerAngle);
        }
        else
        {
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
            steeringWheelModel.localRotation = Quaternion.Euler(0, 0, visualAngle);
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
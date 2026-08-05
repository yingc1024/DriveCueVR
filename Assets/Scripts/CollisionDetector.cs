using UnityEngine;
using System.Collections.Generic;

public class CollisionDetector : MonoBehaviour
{
    [Header("Fade Transition")]
    public FadeScreen fadeScreen;

    [Header("Data")]
    public DataLogger dataLogger;

    [Header("Prediction Settings")]
    [Tooltip("Collision zone half-width: (player half-width + NPC half-width). " +
             "Player ~1m + NPC ~1m = 2m")]
    public float collisionHalfWidth = 2f;

    [Tooltip("Minimum player speed (m/s) for prediction to run. " +
             "Below this, the player is effectively stopped.")]
    public float minPredictionSpeed = 0.5f;

    private VehicleController vehicleController;
    private int collisionCount = 0;
    private HashSet<GameObject> hitVehicles = new HashSet<GameObject>();

    void Start()
    {
        vehicleController = GetComponent<VehicleController>();

        // Collider matches actual vehicle size — accurate physics fallback
        Collider col = GetComponent<Collider>();
        if (col == null)
        {
            BoxCollider box = gameObject.AddComponent<BoxCollider>();
            box.size = new Vector3(2f, 1.5f, 4f);
            box.center = new Vector3(0, 0.75f, 0);
            box.isTrigger = true;
        }

        Rigidbody rb = GetComponent<Rigidbody>();
        if (rb == null)
        {
            rb = gameObject.AddComponent<Rigidbody>();
            rb.isKinematic = true;
            rb.useGravity = false;
        }
    }

    // ═══════════════════════════════════════════════════════════
    //  Layer 1: Physics-based prediction (20 Hz — lightweight)
    // ═══════════════════════════════════════════════════════════

    void Update()
    {
        if (vehicleController == null) return;
        if (fadeScreen != null && fadeScreen.IsFading()) return;

        float playerSpeed = vehicleController.currentSpeed;
        if (playerSpeed < minPredictionSpeed) return;

        float playerZ = transform.position.z;
        float playerX = transform.position.x;
        float maxDecel = vehicleController.brakeForce;    // actual max deceleration from vehicle
        float stoppingDist = (playerSpeed * playerSpeed) / (2f * maxDecel);

        // Check all active NPC vehicles
        HazardMover[] npcs = FindObjectsByType<HazardMover>(FindObjectsSortMode.None);

        foreach (var mover in npcs)
        {
            GameObject npc = mover.gameObject;
            if (hitVehicles.Contains(npc)) continue;

            float npcZ = npc.transform.position.z;
            float dZ = npcZ - playerZ;

            // Already past the intersection
            if (dZ <= 0f) continue;

            // Player CAN still stop in time → no prediction needed
            if (stoppingDist <= dZ) continue;

            // ── Player CANNOT stop before the intersection ──
            // Now check: will NPC be in the lane when the player arrives?

            // NPC velocity along X axis
            Vector3 npcPos = npc.transform.position;
            Vector3 toTarget = mover.targetPosition - npcPos;
            float npcDirX = toTarget.x;
            float npcVelX = (Mathf.Abs(npcDirX) > 0.01f)
                ? Mathf.Sign(npcDirX) * mover.speed
                : 0f;

            // Time window: player arrives between t_noBrake and t_maxBrake
            float tNoBrake = dZ / playerSpeed;

            // t_maxBrake: solve  v*t - 0.5*a*t² = dZ  →  0.5*a*t² - v*t + dZ = 0
            // t = (v - sqrt(v² - 2*a*dZ)) / a
            float discriminant = playerSpeed * playerSpeed - 2f * maxDecel * dZ;
            // discriminant > 0 guaranteed because stoppingDist > dZ → v² > 2*a*dZ
            float tMaxBrake = (playerSpeed - Mathf.Sqrt(discriminant)) / maxDecel;

            // NPC predicted X at both extreme arrival times
            float npcX_early = npcPos.x + npcVelX * tNoBrake;
            float npcX_late  = npcPos.x + npcVelX * tMaxBrake;

            // Conservative: collision unavoidable ONLY if NPC is in lane
            // at BOTH arrival extremes (regardless of braking effort)
            bool earlyCollision = Mathf.Abs(npcX_early - playerX) < collisionHalfWidth;
            bool lateCollision  = Mathf.Abs(npcX_late  - playerX) < collisionHalfWidth;

            if (earlyCollision && lateCollision)
            {
                // ── UNAVOIDABLE COLLISION ──
                RegisterCollision(npc);
                Debug.Log("CollisionDetector [PREDICTED]: " + npc.name +
                    " | stoppingDist=" + stoppingDist.ToString("F1") +
                    "m > remaining=" + dZ.ToString("F1") + "m" +
                    " | npcX@early=" + npcX_early.ToString("F1") +
                    " npcX@late=" + npcX_late.ToString("F1") +
                    " | playerX=" + playerX.ToString("F1"));
                break;
            }
        }
    }

    // ═══════════════════════════════════════════════════════════
    //  Layer 2: Physics fallback (accurate collider)
    // ═══════════════════════════════════════════════════════════

    void OnTriggerEnter(Collider other)
    {
        GameObject npcRoot = other.transform.root.gameObject;
        bool isHazard = npcRoot.name.StartsWith("HazardVehicle_");
        bool isPractice = npcRoot.name.StartsWith("PracticeVehicle_");

        if ((isHazard || isPractice) && !hitVehicles.Contains(npcRoot))
        {
            RegisterCollision(npcRoot);
            Debug.Log("CollisionDetector [PHYSICS]: " + npcRoot.name);
        }
    }

    // ═══════════════════════════════════════════════════════════
    //  Shared collision handling
    // ═══════════════════════════════════════════════════════════

    void RegisterCollision(GameObject npc)
    {
        hitVehicles.Add(npc);
        collisionCount++;

        float speed = vehicleController != null ? vehicleController.currentSpeed : 0f;
        bool isHazard = npc.name.StartsWith("HazardVehicle_");

        Debug.LogWarning("COLLISION with " + npc.name +
            " | Total: " + collisionCount +
            " | Speed: " + (speed * 3.6f).ToString("F1") + " km/h");

        // Record collision data (experiment only, not practice)
        if (isHazard && dataLogger != null)
            dataLogger.OnHazardCollision(npc.name, speed);

        // Trigger black screen + cleanup
        if (fadeScreen != null)
        {
            fadeScreen.TriggerFade(transform, npc, vehicleController);
        }
        else
        {
            Debug.LogError("CollisionDetector: fadeScreen is NULL!");
            if (vehicleController != null) vehicleController.ForceStop();
        }
    }

    public int GetCollisionCount() { return collisionCount; }
}

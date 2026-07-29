using UnityEngine;
using System.Collections.Generic;

public class CollisionDetector : MonoBehaviour
{
    [Header("Fade Transition")]
    public FadeScreen fadeScreen;              // drag in the FadeScreen component

    [Header("Data")]
    public DataLogger dataLogger;

    private VehicleController vehicleController;
    private int collisionCount = 0;
    private HashSet<GameObject> hitVehicles = new HashSet<GameObject>();

    void Start()
    {
        vehicleController = GetComponent<VehicleController>();

        // Ensure vehicle has a collider and rigidbody for trigger detection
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

    void OnTriggerEnter(Collider other)
    {
        // Walk up to the root NPC object to deduplicate child colliders
        GameObject npcRoot = other.transform.root.gameObject;
        if (npcRoot.name.StartsWith("HazardVehicle_") && !hitVehicles.Contains(npcRoot))
        {
            hitVehicles.Add(npcRoot);
            collisionCount++;
            Debug.LogWarning("COLLISION with " + npcRoot.name +
                           " | Total collisions: " + collisionCount +
                           " | Speed: " + (vehicleController != null ? vehicleController.GetSpeedKmh().ToString("F1") + " km/h" : "N/A"));

            // Notify DataLogger
            if (dataLogger != null)
                dataLogger.OnHazardCollision(npcRoot.name,
                    vehicleController != null ? vehicleController.currentSpeed : 0f);

            // Trigger fade-to-black transition instead of showing the collision
            if (fadeScreen != null)
            {
                fadeScreen.TriggerFade(transform, npcRoot, vehicleController);
            }
            else
            {
                // Fallback: no fade screen set up, just stop
                if (vehicleController != null)
                    vehicleController.ForceStop();
            }
        }
    }

    public int GetCollisionCount()
    {
        return collisionCount;
    }
}

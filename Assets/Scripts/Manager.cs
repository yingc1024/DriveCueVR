using UnityEngine;
using System.Collections.Generic;

public class Manager : MonoBehaviour
{
    [Header("References")]
    public Transform vehicle;
    public GameObject hazardVehiclePrefab;      // NPC car/van prefab
    public GameObject occludingTruckPrefab;      // large truck for high-risk occlusion
    public DataLogger dataLogger;
    public GameObject roiMarkerPrefab;           // ROI tracking marker prefab

    [Header("Warning")]
    public int warningMode = 0;                  // 0=none, 1=voice, 2=voice+ROI
    public AudioClip warningLeftClip;            // "Attention left"
    public AudioClip warningRightClip;           // "Attention right"

    [Header("NPC Vehicle Settings")]
    public float npcSpawnDistance = 40f;          // how far down the side road NPC starts
    public float npcMinSpeed = 4f;               // m/s, clamp lower bound
    public float npcMaxSpeed = 10f;              // m/s, clamp upper bound
    public float destroyDistance = 50f;           // NPC target: pass through to other side

    [Header("Timing")]
    public float triggerDistance = 55f;           // spawn NPC when player is this far from junction

    [Header("Occluding Truck Placement")]
    public float truckOffsetX = 5f;              // lateral distance from road center
    public float truckOffsetZ = 8f;              // longitudinal offset from junction center

    [Header("Trial Distribution (per block)")]
    public int lowRiskCount = 4;
    public int highRiskCount = 4;
    public int fillerCount = 4;

    [Header("Random Seed")]
    public int seed = 42;

    // ─── Runtime ───
    private List<TrialData> trials = new List<TrialData>();
    private bool initialized = false;
    private VehicleController vehicleController;

    public enum TrialType
    {
        LowRisk,
        HighRisk,
        Filler
    }

    private class TrialData
    {
        public string name;
        public float junctionZ;
        public TrialType type;
        public int spawnSide;           // -1 = left, 1 = right
        public bool triggered;
        public GameObject hazardVehicle;
        public List<GameObject> occludingTrucks = new List<GameObject>();
    }

    void Start()
    {
        Random.InitState(seed);
        vehicleController = vehicle != null ? vehicle.GetComponent<VehicleController>() : null;

        // Find all junctions in the scene
        List<GameObject> junctions = new List<GameObject>();
        GameObject[] allObjects = GameObject.FindObjectsByType<GameObject>(FindObjectsSortMode.None);
        foreach (var obj in allObjects)
        {
            if (obj.name.StartsWith("Junction_"))
                junctions.Add(obj);
        }
        junctions.Sort((a, b) => a.transform.position.z.CompareTo(b.transform.position.z));

        if (junctions.Count == 0)
        {
            Debug.LogError("ExperimentManager_Vehicle: no junctions found.");
            return;
        }

        Debug.Log("ExperimentManager_Vehicle: found " + junctions.Count + " junctions." +
                  " | warningMode=" + warningMode);

        // Build condition pool: 4 Low + 4 High + 4 Filler = 12
        List<TrialType> conditions = new List<TrialType>();
        for (int i = 0; i < lowRiskCount; i++) conditions.Add(TrialType.LowRisk);
        for (int i = 0; i < highRiskCount; i++) conditions.Add(TrialType.HighRisk);
        for (int i = 0; i < fillerCount; i++) conditions.Add(TrialType.Filler);

        // If more junctions than conditions, pad with fillers
        while (conditions.Count < junctions.Count)
            conditions.Add(TrialType.Filler);

        // If fewer junctions than conditions, trim (shouldn't happen with 12+12)
        while (conditions.Count > junctions.Count)
            conditions.RemoveAt(conditions.Count - 1);

        // Shuffle
        for (int i = conditions.Count - 1; i > 0; i--)
        {
            int j = Random.Range(0, i + 1);
            var temp = conditions[i];
            conditions[i] = conditions[j];
            conditions[j] = temp;
        }

        // Assign to junctions, counterbalance hazard direction (alternate L/R)
        int lastSide = Random.value > 0.5f ? 1 : -1;

        for (int i = 0; i < junctions.Count; i++)
        {
            TrialData trial = new TrialData();
            trial.name = junctions[i].name;
            trial.junctionZ = junctions[i].transform.position.z;
            trial.type = conditions[i];

            if (trial.type == TrialType.LowRisk || trial.type == TrialType.HighRisk)
            {
                trial.spawnSide = -lastSide;   // alternate
                lastSide = trial.spawnSide;
            }
            else
            {
                trial.spawnSide = 0;            // filler, no vehicle
            }

            trial.triggered = false;
            trials.Add(trial);

            Debug.Log("  " + trial.name + " (Z=" + trial.junctionZ.ToString("F0") + ") -> " +
                      trial.type + (trial.spawnSide != 0 ? " [" + (trial.spawnSide > 0 ? "R" : "L") + "]" : ""));
        }

        // Pre-place occluding trucks for HighRisk trials
        for (int i = 0; i < trials.Count; i++)
        {
            if (trials[i].type == TrialType.HighRisk)
                PlaceOccludingTrucks(i);
        }

        initialized = true;
    }

    void Update()
    {
        if (!initialized || vehicle == null) return;

        float vehicleZ = vehicle.position.z;
        float vehicleSpeed = vehicleController != null ? vehicleController.currentSpeed : 8.9f;

        for (int i = 0; i < trials.Count; i++)
        {
            if (trials[i].triggered) continue;
            if (trials[i].type == TrialType.Filler)
            {
                // Mark filler as triggered when passed
                if (trials[i].junctionZ - vehicleZ < 0)
                    trials[i].triggered = true;
                continue;
            }

            float distToJunction = trials[i].junctionZ - vehicleZ;
            if (distToJunction <= 0) continue;

            if (distToJunction <= triggerDistance)
            {
                trials[i].triggered = true;
                SpawnHazardVehicle(i, vehicleSpeed);
            }
        }
    }

    void SpawnHazardVehicle(int index, float playerSpeed)
    {
        var trial = trials[index];
        int side = trial.spawnSide;

        // NPC starts on the side road, drives across the junction
        float startX = side * npcSpawnDistance;
        float endX = -side * destroyDistance;
        float z = trial.junctionZ;

        Vector3 spawnPos = new Vector3(startX, 0, z);
        Vector3 targetPos = new Vector3(endX, 0, z);

        // Calculate NPC speed: arrive at junction center (x=0)
        // at the same time as the player (without braking)
        float playerArrivalTime = (trial.junctionZ - vehicle.position.z) / Mathf.Max(playerSpeed, 1f);
        float calculatedSpeed = npcSpawnDistance / Mathf.Max(playerArrivalTime, 0.5f);
        float npcSpeed = Mathf.Clamp(calculatedSpeed, npcMinSpeed, npcMaxSpeed);

        Quaternion rot = Quaternion.LookRotation(new Vector3(-side, 0, 0));

        GameObject npc = Instantiate(hazardVehiclePrefab, spawnPos, rot);
        string npcKey = "HazardVehicle_" + trial.name;
        npc.name = npcKey;

        HazardMover mover = npc.AddComponent<HazardMover>();
        mover.targetPosition = targetPos;
        mover.speed = npcSpeed;

        // Ensure collider for collision detection
        if (npc.GetComponent<Collider>() == null)
        {
            BoxCollider col = npc.AddComponent<BoxCollider>();
            col.size = new Vector3(2f, 1.5f, 4.5f);
            col.center = new Vector3(0, 0.75f, 0);
            col.isTrigger = true;
        }
        else
        {
            npc.GetComponent<Collider>().isTrigger = true;
        }

        trial.hazardVehicle = npc;

        // ── Voice warning ──
        if (warningMode >= 1)
        {
            AudioClip clip = (side == -1) ? warningLeftClip : warningRightClip;
            if (clip != null)
                AudioSource.PlayClipAtPoint(clip, vehicle.position);
        }

        // ── Visual ROI marker ──
        if (warningMode >= 2 && roiMarkerPrefab != null)
        {
            GameObject marker = Instantiate(roiMarkerPrefab);
            ROIMarker roi = marker.GetComponent<ROIMarker>();
            if (roi == null) roi = marker.AddComponent<ROIMarker>();
            roi.target = npc.transform;
            roi.driver = vehicle;
        }

        // ── Notify DataLogger ──
        if (dataLogger != null)
        {
            string riskLevel = trial.type == TrialType.HighRisk ? "HighRisk" : "LowRisk";
            dataLogger.OnHazardSpawn(trial.name, riskLevel, warningMode, side, npc.transform);
        }

        Debug.Log("Trial triggered: " + trial.name + " [" + trial.type +
                 "] | warning=" + warningMode +
                 " | speed: " + (playerSpeed * 3.6f).ToString("F1") + " km/h" +
                 " | side: " + (side > 0 ? "R" : "L") +
                 " | npcSpeed: " + (npcSpeed * 3.6f).ToString("F1") + " km/h");
    }

    void PlaceOccludingTrucks(int index)
    {
        var trial = trials[index];
        if (occludingTruckPrefab == null) return;

        float jZ = trial.junctionZ;

        // Trucks parked laterally (横向) on both sides of junction,
        // rotated 90° so the long body blocks line of sight into side roads.

        GameObject truckL = Instantiate(occludingTruckPrefab,
            new Vector3(-truckOffsetX, 0, jZ - truckOffsetZ),
            Quaternion.Euler(0, 90f, 0));
        truckL.name = "OccludingTruck_L_" + trial.name;
        trial.occludingTrucks.Add(truckL);

        GameObject truckR = Instantiate(occludingTruckPrefab,
            new Vector3(truckOffsetX, 0, jZ - truckOffsetZ),
            Quaternion.Euler(0, -90f, 0));
        truckR.name = "OccludingTruck_R_" + trial.name;
        trial.occludingTrucks.Add(truckR);

        Debug.Log("Placed occluding trucks at Junction Z=" + jZ.ToString("F0"));
    }
}

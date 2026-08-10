using UnityEngine;
using System.Collections.Generic;

public class Manager : MonoBehaviour
{
    [Header("References")]
    public Transform vehicle;
    public GameObject hazardVehiclePrefab;
    public GameObject occludingTruckPrefab;
    public DataLogger dataLogger;
    public GameObject roiMarkerPrefab;

    [Header("Warning")]
    public int warningMode = 0;                  // 0=none, 1=voice, 2=voice+ROI
    [Tooltip("Voice clip for left-side hazards (e.g. 'Attention left'). Assign in Inspector.")]
    public AudioClip warningClipLeft;
    [Tooltip("Voice clip for right-side hazards (e.g. 'Attention right'). Assign in Inspector.")]
    public AudioClip warningClipRight;

    [Header("NPC Vehicle Settings")]
    public float npcSpawnDistance = 40f;
    public float npcMinSpeed = 4f;
    public float npcMaxSpeed = 10f;
    public float destroyDistance = 50f;

    [Header("Timing")]
    public float warningTriggerDistance = 80f;    // voice + ROI fire here (~6s at 48km/h)
    public float triggerDistance = 60f;           // NPC spawns here (~4.5s at 48km/h)

    [Header("Occluding Truck Placement")]
    public float truckOffsetX = 5f;
    public float truckOffsetZ = 8f;

    [Header("Completion")]
    [Tooltip("How far past a junction centre the vehicle must travel before the trial is marked done.")]
    public float junctionClearance = 15f;

    [Header("Trial Distribution (per block)")]
    public int lowRiskCount = 3;
    public int highRiskCount = 3;
    public int fillerCount = 2;
    public int fillerOccludedCount = 2;   // occluded catch trials (no NPC)

    [Header("Random Seed")]
    public int seed = 42;

    // ─── Runtime ───
    private List<TrialData> trials = new List<TrialData>();
    private bool initialized = false;
    private bool blockComplete = false;
    private VehicleController vehicleController;
    private AudioSource warningAudioSource;

    public enum TrialType
    {
        LowRisk,
        HighRisk,
        Filler,
        FillerOccluded   // trucks present but NO NPC — prevents "occlusion = danger" pattern
    }

    private class TrialData
    {
        public string name;
        public float junctionZ;
        public TrialType type;
        public int spawnSide;           // -1 = left, 1 = right
        public bool warningFired;       // has warning (beep/ROI) been triggered
        public bool npcSpawned;         // has NPC vehicle been spawned
        public bool triggered;          // fully done (passed junction)
        public GameObject hazardVehicle;
        public GameObject roiMarker;    // reference for linking ROI to NPC later
        public List<GameObject> occludingTrucks = new List<GameObject>();
    }

    void Start()
    {
        // ── Auto-read from SessionManager if available ──
        if (SessionManager.Instance != null)
        {
            warningMode = SessionManager.Instance.GetWarningMode();
            if (dataLogger != null)
            {
                dataLogger.participantID = SessionManager.Instance.GetParticipantID();
                dataLogger.blockNumber = SessionManager.Instance.GetBlockNumber();
                dataLogger.warningMode = warningMode;
            }
            Debug.Log("ExperimentManager: auto-configured from SessionManager" +
                " | P" + SessionManager.Instance.GetParticipantID() +
                " | Block " + SessionManager.Instance.GetBlockNumber() +
                " | warningMode=" + warningMode);
        }

        // ── Set up warning audio ──
        SetupWarningAudio();

        // Per-participant/block seed for unique but reproducible randomization
        if (SessionManager.Instance != null)
        {
            int pid = SessionManager.Instance.GetParticipantID();
            int block = SessionManager.Instance.GetBlockNumber();
            Random.InitState(pid * 10 + block);
        }
        else
        {
            Random.InitState(seed);
        }
        vehicleController = vehicle != null ? vehicle.GetComponent<VehicleController>() : null;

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
            Debug.LogError("Manager: no junctions found.");
            return;
        }

        Debug.Log("Manager: found " + junctions.Count + " junctions." +
                  " | warningMode=" + warningMode +
                  " | warningDist=" + warningTriggerDistance + " | npcDist=" + triggerDistance);

        // Build condition pool
        List<TrialType> conditions = new List<TrialType>();
        for (int i = 0; i < lowRiskCount; i++) conditions.Add(TrialType.LowRisk);
        for (int i = 0; i < highRiskCount; i++) conditions.Add(TrialType.HighRisk);
        for (int i = 0; i < fillerCount; i++) conditions.Add(TrialType.Filler);
        for (int i = 0; i < fillerOccludedCount; i++) conditions.Add(TrialType.FillerOccluded);

        while (conditions.Count < junctions.Count)
            conditions.Add(TrialType.Filler);
        while (conditions.Count > junctions.Count)
            conditions.RemoveAt(conditions.Count - 1);

        // Constrained shuffle: no more than 2 consecutive trials of the same type
        conditions = ConstrainedShuffle(conditions);

        // Assign to junctions
        int lastSide = Random.value > 0.5f ? 1 : -1;

        for (int i = 0; i < junctions.Count; i++)
        {
            TrialData trial = new TrialData();
            trial.name = junctions[i].name;
            trial.junctionZ = junctions[i].transform.position.z;
            trial.type = conditions[i];

            if (trial.type == TrialType.LowRisk || trial.type == TrialType.HighRisk)
            {
                trial.spawnSide = -lastSide;
                lastSide = trial.spawnSide;
            }
            else
            {
                trial.spawnSide = 0;
            }

            trial.warningFired = false;
            trial.npcSpawned = false;
            trial.triggered = false;
            trials.Add(trial);

            Debug.Log("  " + trial.name + " (Z=" + trial.junctionZ.ToString("F0") + ") -> " +
                      trial.type + (trial.spawnSide != 0 ? " [" + (trial.spawnSide > 0 ? "R" : "L") + "]" : ""));
        }

        // Pre-place occluding trucks for HighRisk and FillerOccluded trials
        for (int i = 0; i < trials.Count; i++)
        {
            if (trials[i].type == TrialType.HighRisk || trials[i].type == TrialType.FillerOccluded)
                PlaceOccludingTrucks(i);
        }

        initialized = true;
    }

    void Update()
    {
        if (!initialized || vehicle == null || blockComplete) return;

        float vehicleZ = vehicle.position.z;
        float vehicleSpeed = vehicleController != null ? vehicleController.currentSpeed : 8.9f;

        bool anyRemaining = false;

        for (int i = 0; i < trials.Count; i++)
        {
            var trial = trials[i];
            if (trial.triggered) continue;

            anyRemaining = true;

            if (trial.type == TrialType.Filler || trial.type == TrialType.FillerOccluded)
            {
                if (vehicleZ >= trial.junctionZ + junctionClearance)
                    trial.triggered = true;
                continue;
            }

            float distToJunction = trial.junctionZ - vehicleZ;
            if (distToJunction < -junctionClearance)
            {
                trial.triggered = true;
                continue;
            }

            // Phase 1: Fire warning (voice + ROI) at warningTriggerDistance
            if (!trial.warningFired && distToJunction <= warningTriggerDistance)
            {
                trial.warningFired = true;
                FireWarning(i);
            }

            // Phase 2: Spawn NPC vehicle at triggerDistance (later)
            if (!trial.npcSpawned && distToJunction <= triggerDistance)
            {
                trial.npcSpawned = true;
                SpawnHazardVehicle(i, vehicleSpeed);
            }
        }

        // ── All trials done → block complete ──
        if (!anyRemaining && !blockComplete)
        {
            blockComplete = true;

            // Save data for this block
            if (dataLogger != null)
                dataLogger.SaveAllData();

            // Notify SessionManager to handle block transition
            if (SessionManager.Instance != null)
                SessionManager.Instance.OnBlockComplete();

            Debug.Log("ExperimentManager: Block complete.");
        }
    }

    void FireWarning(int index)
    {
        var trial = trials[index];
        int side = trial.spawnSide;

        // ── Directional voice warning (warningMode 1 or 2) ──
        //    side == -1 → "Attention left"   side == 1 → "Attention right"
        if (warningMode >= 1)
        {
            AudioClip clip = (side == -1) ? warningClipLeft : warningClipRight;
            if (clip != null && warningAudioSource != null)
            {
                warningAudioSource.PlayOneShot(clip);
            }
            else
            {
                Debug.LogWarning("FireWarning: missing voice clip for side=" +
                                 (side == -1 ? "Left" : "Right"));
            }
            Debug.Log("Warning fired: " + trial.name +
                      " | voice (Attention " + (side == -1 ? "left" : "right") + ")");
        }

        // ── Visual ROI marker (Phase 1: fixed position indicating direction) ──
        if (warningMode >= 2 && roiMarkerPrefab != null)
        {
            // Place ROI at junction edge on the hazard side,
            // indicating where the vehicle will come from.
            float indicatorX = side * (truckOffsetX + 5f);
            Vector3 indicatorPos = new Vector3(indicatorX, 3f, trial.junctionZ);

            GameObject marker = Instantiate(roiMarkerPrefab, indicatorPos, Quaternion.identity);
            ROIMarker roi = marker.GetComponent<ROIMarker>();
            if (roi == null) roi = marker.AddComponent<ROIMarker>();

            // Phase 1: no target yet, ROI stays at fixed position facing driver
            roi.target = null;
            roi.driver = vehicle;
            roi.fixedPosition = indicatorPos;

            trial.roiMarker = marker;

            Debug.Log("ROI placed (fixed): " + trial.name + " at X=" + indicatorX.ToString("F0"));
        }
    }

    void SpawnHazardVehicle(int index, float playerSpeed)
    {
        var trial = trials[index];
        int side = trial.spawnSide;

        float startX = side * npcSpawnDistance;
        float endX = -side * destroyDistance;
        float z = trial.junctionZ;

        Vector3 spawnPos = new Vector3(startX, 0, z);
        Vector3 targetPos = new Vector3(endX, 0, z);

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

        // ── Phase 2: Switch ROI from fixed position to dynamic tracking ──
        if (trial.roiMarker != null)
        {
            ROIMarker roi = trial.roiMarker.GetComponent<ROIMarker>();
            if (roi != null)
            {
                roi.target = npc.transform;   // now tracks the actual vehicle
                Debug.Log("ROI switched to tracking: " + trial.name);
            }
        }

        // ── Notify DataLogger ──
        if (dataLogger != null)
        {
            string riskLevel = trial.type == TrialType.HighRisk ? "HighRisk" : "LowRisk";
            dataLogger.OnHazardSpawn(trial.name, riskLevel, warningMode, side, npc.transform);
        }

        Debug.Log("NPC spawned: " + trial.name + " [" + trial.type +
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

    // ═══════════════════════════════════════════════════════════
    //  Warning audio setup
    // ═══════════════════════════════════════════════════════════

    /// <summary>
    /// Creates a 2D (non-spatialized) AudioSource on the vehicle for voice playback.
    /// Direction is conveyed by clip content ("Attention left" / "Attention right"),
    /// not by spatial positioning.
    /// Assign warningClipLeft and warningClipRight in Inspector.
    /// </summary>
    void SetupWarningAudio()
    {
        if (vehicle == null) return;

        warningAudioSource = vehicle.gameObject.AddComponent<AudioSource>();
        warningAudioSource.spatialBlend = 0f;   // 0 = fully 2D (direction is semantic)
        warningAudioSource.playOnAwake = false;
        warningAudioSource.volume = 0.8f;

        if (warningClipLeft == null || warningClipRight == null)
        {
            Debug.LogWarning("Manager: warningClipLeft or warningClipRight not assigned! " +
                             "Assign 'Attention left' and 'Attention right' audio clips in Inspector.");
        }
    }

    // ═══════════════════════════════════════════════════════════
    //  Constrained randomization
    // ═══════════════════════════════════════════════════════════

    /// <summary>
    /// Shuffle trial types with constraint: no more than 2 consecutive same type.
    /// Uses Fisher-Yates + rejection: reshuffles if constraint is violated.
    /// With 12 items and 4 types this converges within a few attempts.
    /// </summary>
    List<TrialType> ConstrainedShuffle(List<TrialType> source)
    {
        List<TrialType> result = new List<TrialType>(source);
        int maxAttempts = 100;

        for (int attempt = 0; attempt < maxAttempts; attempt++)
        {
            // Fisher-Yates shuffle
            for (int i = result.Count - 1; i > 0; i--)
            {
                int j = Random.Range(0, i + 1);
                var temp = result[i];
                result[i] = result[j];
                result[j] = temp;
            }

            if (CheckNoTripleConsecutive(result))
            {
                Debug.Log("ConstrainedShuffle: valid sequence found on attempt " + (attempt + 1));
                return result;
            }
        }

        Debug.LogWarning("ConstrainedShuffle: max attempts reached, using last shuffle.");
        return result;
    }

    bool CheckNoTripleConsecutive(List<TrialType> list)
    {
        for (int i = 2; i < list.Count; i++)
        {
            if (list[i] == list[i - 1] && list[i] == list[i - 2])
                return false;
        }
        return true;
    }

}
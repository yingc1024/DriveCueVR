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
    public int warningMode = 0;                  // 0=none, 1=beep, 2=beep+ROI
    [Tooltip("Non-directional warning beep (mono). If empty, a 1000Hz tone is generated at runtime.")]
    public AudioClip beepClip;

    [Header("NPC Vehicle Settings")]
    public float npcSpawnDistance = 40f;
    public float npcMinSpeed = 4f;
    public float npcMaxSpeed = 10f;
    public float destroyDistance = 50f;

    [Header("Timing")]
    public float warningTriggerDistance = 45f;    // beep + ROI fire here (~5s at 32km/h)
    public float triggerDistance = 40f;           // NPC spawns here (~4.5s at 32km/h)

    [Header("Occluding Truck Placement")]
    public float truckOffsetX = 5f;
    public float truckOffsetZ = 8f;

    [Header("Completion")]
    [Tooltip("How far past a junction centre the vehicle must travel before the trial is marked done.")]
    public float junctionClearance = 15f;

    [Header("Trial Distribution (per block)")]
    public int lowRiskCount = 4;
    public int highRiskCount = 4;
    public int fillerCount = 2;
    public int fillerOccludedCount = 2;   // occluded catch trials (no NPC)

    [Header("Random Seed")]
    public int seed = 42;

    // ─── Runtime ───
    private List<TrialData> trials = new List<TrialData>();
    private bool initialized = false;
    private bool blockComplete = false;
    private VehicleController vehicleController;
    private AudioSource beepAudioSource;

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

        // ── Set up beep audio ──
        SetupBeepAudio();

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

            // Phase 1: Fire warning (beep + ROI) at warningTriggerDistance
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

        // ── Non-directional beep (warningMode 1 or 2) ──
        if (warningMode >= 1)
        {
            if (beepAudioSource != null && beepClip != null)
            {
                beepAudioSource.PlayOneShot(beepClip);
            }
            Debug.Log("Warning fired: " + trial.name + " | beep (non-directional)");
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
    //  Beep audio setup
    // ═══════════════════════════════════════════════════════════

    /// <summary>
    /// Creates a non-spatialized AudioSource on the vehicle for playing beeps.
    /// If no beepClip is assigned in Inspector, generates a 1000Hz tone at runtime.
    /// </summary>
    void SetupBeepAudio()
    {
        if (vehicle == null) return;

        // Create AudioSource on the vehicle — NOT spatialized (non-directional)
        beepAudioSource = vehicle.gameObject.AddComponent<AudioSource>();
        beepAudioSource.spatialBlend = 0f;   // 0 = fully 2D (non-directional)
        beepAudioSource.playOnAwake = false;
        beepAudioSource.volume = 0.8f;

        // If no clip assigned, generate one procedurally
        if (beepClip == null)
        {
            beepClip = GenerateBeepClip();
            Debug.Log("Manager: generated 1000Hz beep clip at runtime");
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

    /// <summary>
    /// Generates a 1000Hz beep pattern: 3 beeps × 150ms with 100ms gaps.
    /// Matches standard ADAS warning tone characteristics.
    /// </summary>
    AudioClip GenerateBeepClip()
    {
        int sampleRate = 44100;
        float freq = 1000f;              // Hz
        float beepDuration = 0.15f;      // seconds per beep
        float gapDuration = 0.10f;       // seconds between beeps
        int numBeeps = 3;
        float amplitude = 0.7f;
        int fadeSamples = (int)(sampleRate * 0.005f);  // 5ms fade to prevent clicks

        int beepSamples = (int)(sampleRate * beepDuration);
        int gapSamples = (int)(sampleRate * gapDuration);
        int totalSamples = numBeeps * beepSamples + (numBeeps - 1) * gapSamples;

        float[] data = new float[totalSamples];
        int offset = 0;

        for (int b = 0; b < numBeeps; b++)
        {
            for (int i = 0; i < beepSamples; i++)
            {
                float t = (float)i / sampleRate;
                float val = amplitude * Mathf.Sin(2f * Mathf.PI * freq * t);

                // Fade in/out to prevent clicks
                if (i < fadeSamples)
                    val *= (float)i / fadeSamples;
                else if (i > beepSamples - fadeSamples)
                    val *= (float)(beepSamples - i) / fadeSamples;

                data[offset + i] = val;
            }
            offset += beepSamples;

            // Gap (silence) — already 0 by default
            if (b < numBeeps - 1)
                offset += gapSamples;
        }

        AudioClip clip = AudioClip.Create("WarningBeep", totalSamples, 1, sampleRate, false);
        clip.SetData(data, 0);
        return clip;
    }
}
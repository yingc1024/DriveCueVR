using UnityEngine;
using System.Collections.Generic;
using System.IO;
using System.Text;

/// <summary>
/// DataLogger for the cross-traffic intersection experiment.
///
/// Records two types of data:
/// 1. Trial event data — one row per hazard vehicle encounter (BRT, TTC, collision, etc.)
/// 2. Continuous driving data — sampled every 100ms (speed, position, braking state)
///
/// API (called by other scripts):
///   OnHazardSpawn()     — called by ExperimentManager_Vehicle when NPC spawns
///   OnHazardCollision() — called by CollisionDetector on collision
///   OnTrialEnd()        — called by HazardVehicleMover when NPC is destroyed
///   SaveAllData()       — called on application quit or end of block
/// </summary>
public class DataLogger : MonoBehaviour
{
    [Header("References")]
    public Transform vehicle;

    [Header("Experiment Info")]
    public int participantID = 1;
    public int blockNumber = 1;                // current block (1, 2, or 3)
    public int warningMode = 0;                // 0=none, 1=voice, 2=voice+ROI

    [Header("Output")]
    public string customOutputPath = "";       // leave empty = Application.persistentDataPath

    [Header("Sampling")]
    public float sampleInterval = 0.1f;        // continuous sampling every 100ms

    // ─── Runtime ───
    private VehicleController vehicleController;
    private float sampleTimer;
    private bool logging = false;
    private bool dataSaved = false;

    // ─── Per-trial event data ───
    private class TrialRecord
    {
        public string trialName;
        public string riskLevel;               // LowRisk / HighRisk
        public int warningMode;                // 0 / 1 / 2
        public string hazardSide;              // Left / Right
        public float hazardSpawnTime;          // Time.time when NPC appeared
        public float firstBrakeTime;           // Time.time when driver first braked (-1 if never)
        public float brakeRT;                  // firstBrakeTime - hazardSpawnTime
        public float speedAtSpawn;             // car speed (m/s) when NPC appeared
        public float speedAtBrake;             // car speed (m/s) when driver first braked
        public float minTTC;                   // minimum time-to-collision recorded
        public float junctionZ;                // Z position of the junction centre
        public float distZAtBrake;             // distance from junction when first braked (m)
        public float minDistToJunction;        // distance to junction at first stop (m)
        public bool collided;
        public float collisionSpeed;           // speed at collision (m/s)
        public bool brakeRecorded;             // has first brake already been logged
        public bool firstStopRecorded;         // has first stop distance been logged
        public float throttleReleaseTime;      // Time.time when driver first released throttle (-1 if never)
        public float throttleRT;               // throttleReleaseTime - hazardSpawnTime
        public bool throttleReleaseRecorded;   // has throttle release been logged
        public bool wasThrottling;             // was throttle pressed at spawn time
        public Transform npcTransform;         // live reference for TTC calculation
    }

    private Dictionary<string, TrialRecord> activeTrials = new Dictionary<string, TrialRecord>();
    private List<TrialRecord> completedTrials = new List<TrialRecord>();

    // ─── Continuous driving data ───
    private List<string> continuousData = new List<string>();

    void Start()
    {
        vehicleController = vehicle != null ? vehicle.GetComponent<VehicleController>() : null;

        continuousData.Add("time,posZ,speed_ms,speed_kmh,lateral_x,is_braking,is_throttle");
        logging = true;
        Debug.Log("DataLogger: started | P" + participantID +
                  " Block=" + blockNumber + " Warning=" + warningMode);
    }

    void Update()
    {
        if (!logging || vehicleController == null) return;

        // ── Continuous sampling ──
        sampleTimer += Time.deltaTime;
        if (sampleTimer >= sampleInterval)
        {
            sampleTimer -= sampleInterval;
            RecordContinuousSample();
        }

        // ── Check for first brake in active trials ──
        if (vehicleController.IsBraking())
        {
            foreach (var kvp in activeTrials)
            {
                TrialRecord rec = kvp.Value;
                if (!rec.brakeRecorded)
                {
                    rec.firstBrakeTime = Time.time;
                    rec.brakeRT = rec.firstBrakeTime - rec.hazardSpawnTime;
                    rec.speedAtBrake = vehicleController.currentSpeed;
                    rec.distZAtBrake = rec.junctionZ - vehicle.position.z;
                    rec.brakeRecorded = true;

                    Debug.Log("DataLogger: Brake for " + rec.trialName +
                             " | BRT: " + rec.brakeRT.ToString("F3") + "s" +
                             " | distZ: " + rec.distZAtBrake.ToString("F1") + "m" +
                             " | Speed: " + (rec.speedAtBrake * 3.6f).ToString("F1") + " km/h");
                }
            }
        }

        // ── Check for first throttle release in active trials ──
        if (!vehicleController.IsThrottling())
        {
            foreach (var kvp in activeTrials)
            {
                TrialRecord rec = kvp.Value;
                if (!rec.throttleReleaseRecorded && rec.wasThrottling)
                {
                    rec.throttleReleaseTime = Time.time;
                    rec.throttleRT = rec.throttleReleaseTime - rec.hazardSpawnTime;
                    rec.throttleReleaseRecorded = true;

                    Debug.Log("DataLogger: ThrottleRelease for " + rec.trialName +
                             " | TRT: " + rec.throttleRT.ToString("F3") + "s");
                }
            }
        }

        // ── Update TTC and min distance for active trials ──
        foreach (var kvp in activeTrials)
        {
            TrialRecord rec = kvp.Value;

            // Record distance to junction at first stop (speed < 0.1 m/s)
            if (!rec.firstStopRecorded && vehicleController.currentSpeed < 0.1f)
            {
                float distZStop = rec.junctionZ - vehicle.position.z;
                if (distZStop > 0)
                {
                    rec.minDistToJunction = distZStop;
                    rec.firstStopRecorded = true;
                }
            }

            // TTC: time until player reaches the junction Z
            if (rec.npcTransform != null && vehicleController.currentSpeed > 0.1f)
            {
                float distZ = rec.junctionZ - vehicle.position.z;
                if (distZ > 0)
                {
                    float ttc = distZ / vehicleController.currentSpeed;
                    if (ttc < rec.minTTC)
                        rec.minTTC = ttc;
                }
            }
        }
    }

    void RecordContinuousSample()
    {
        string line = Time.time.ToString("F2") + "," +
                      vehicle.position.z.ToString("F2") + "," +
                      vehicleController.currentSpeed.ToString("F3") + "," +
                      vehicleController.GetSpeedKmh().ToString("F1") + "," +
                      vehicleController.lateralPosition.ToString("F3") + "," +
                      (vehicleController.IsBraking() ? "1" : "0") + "," +
                      (vehicleController.IsThrottling() ? "1" : "0");
        continuousData.Add(line);
    }

    // ─── Called by ExperimentManager_Vehicle when hazard vehicle spawns ───
    public void OnHazardSpawn(string trialName, string riskLevel, int warningMode, int side, Transform npcTransform)
    {
        TrialRecord rec = new TrialRecord();
        rec.trialName = trialName;
        rec.riskLevel = riskLevel;
        rec.warningMode = warningMode;
        rec.hazardSide = (side == -1) ? "Left" : "Right";
        rec.hazardSpawnTime = Time.time;
        rec.speedAtSpawn = vehicleController != null ? vehicleController.currentSpeed : 0f;
        rec.firstBrakeTime = -1f;
        rec.brakeRT = -1f;
        rec.speedAtBrake = -1f;
        rec.minTTC = float.MaxValue;
        rec.junctionZ = npcTransform.position.z;       // NPC spawns at junction Z
        rec.distZAtBrake = -1f;
        rec.minDistToJunction = float.MaxValue;
        rec.collided = false;
        rec.collisionSpeed = 0f;
        rec.brakeRecorded = false;
        rec.firstStopRecorded = false;
        rec.throttleReleaseTime = -1f;
        rec.throttleRT = -1f;
        rec.throttleReleaseRecorded = false;
        rec.wasThrottling = vehicleController != null && vehicleController.IsThrottling();
        rec.npcTransform = npcTransform;

        string npcKey = "HazardVehicle_" + trialName;
        activeTrials[npcKey] = rec;

        Debug.Log("DataLogger: trial started - " + trialName +
                 " [" + riskLevel + " | W=" + warningMode + " | " + rec.hazardSide + "]" +
                 " | speed: " + (rec.speedAtSpawn * 3.6f).ToString("F1") + " km/h");
    }

    // ─── Called by CollisionDetector when collision occurs ───
    public void OnHazardCollision(string npcName, float speed)
    {
        if (activeTrials.ContainsKey(npcName))
        {
            activeTrials[npcName].collided = true;
            activeTrials[npcName].collisionSpeed = speed;

            Debug.Log("DataLogger: collision - " + npcName +
                     " | speed: " + (speed * 3.6f).ToString("F1") + " km/h");
        }
    }

    // ─── Called by HazardVehicleMover when NPC reaches target / is destroyed ───
    public void OnTrialEnd(string npcName)
    {
        if (activeTrials.ContainsKey(npcName))
        {
            TrialRecord rec = activeTrials[npcName];
            if (rec.minTTC == float.MaxValue) rec.minTTC = -1f;
            if (rec.minDistToJunction == float.MaxValue) rec.minDistToJunction = -1f;
            completedTrials.Add(rec);
            activeTrials.Remove(npcName);

            Debug.Log("DataLogger: trial ended - " + rec.trialName +
                     " | BRT: " + (rec.brakeRT >= 0 ? rec.brakeRT.ToString("F3") + "s" : "no brake") +
                     " | minTTC: " + (rec.minTTC >= 0 ? rec.minTTC.ToString("F3") + "s" : "NA") +
                     " | collided: " + rec.collided);
        }
    }

    // ─── Save all data to CSV files ───
    public void SaveAllData()
    {
        if (dataSaved) return;
        dataSaved = true;

        string timestamp = System.DateTime.Now.ToString("yyyyMMdd_HHmmss");
        string baseFolder = !string.IsNullOrEmpty(customOutputPath) ? customOutputPath : Application.persistentDataPath;
        string folder = Path.Combine(baseFolder, "P" + participantID);

        // Ensure the per-participant folder exists
        if (!Directory.Exists(folder))
            Directory.CreateDirectory(folder);

        string prefix = "P" + participantID + "_B" + blockNumber + "_W" + warningMode;

        // 1. Trial events CSV
        string trialPath = Path.Combine(folder, prefix + "_trials_" + timestamp + ".csv");
        StringBuilder sb = new StringBuilder();
        sb.AppendLine("participant,block,trial_name,risk_level,warning_mode,hazard_side," +
                      "brake_rt_s,throttle_rt_s,speed_at_spawn_ms,speed_at_brake_ms,min_ttc_s," +
                      "dist_at_brake_m,min_dist_to_junction_m," +
                      "collided,collision_speed_ms");

        // Flush any still-active trials
        foreach (var kvp in activeTrials)
        {
            TrialRecord r = kvp.Value;
            if (r.minTTC == float.MaxValue) r.minTTC = -1f;
            if (r.minDistToJunction == float.MaxValue) r.minDistToJunction = -1f;
            completedTrials.Add(r);
        }
        activeTrials.Clear();

        foreach (var r in completedTrials)
        {
            sb.AppendLine(
                participantID + "," +
                blockNumber + "," +
                r.trialName + "," +
                r.riskLevel + "," +
                r.warningMode + "," +
                r.hazardSide + "," +
                (r.brakeRT >= 0 ? r.brakeRT.ToString("F3") : "NA") + "," +
                (r.throttleRT >= 0 ? r.throttleRT.ToString("F3") : "NA") + "," +
                r.speedAtSpawn.ToString("F3") + "," +
                (r.speedAtBrake >= 0 ? r.speedAtBrake.ToString("F3") : "NA") + "," +
                (r.minTTC >= 0 ? r.minTTC.ToString("F3") : "NA") + "," +
                (r.distZAtBrake >= 0 ? r.distZAtBrake.ToString("F1") : "NA") + "," +
                (r.minDistToJunction >= 0 ? r.minDistToJunction.ToString("F1") : "NA") + "," +
                (r.collided ? "1" : "0") + "," +
                (r.collided ? r.collisionSpeed.ToString("F3") : "NA")
            );
        }

        File.WriteAllText(trialPath, sb.ToString());
        Debug.Log("DataLogger: trial data saved to " + trialPath);

        // 2. Continuous driving data CSV
        string contPath = Path.Combine(folder, prefix + "_continuous_" + timestamp + ".csv");
        File.WriteAllLines(contPath, continuousData.ToArray());
        Debug.Log("DataLogger: continuous data saved to " + contPath);
    }

    void OnApplicationQuit()
    {
        SaveAllData();
    }
}

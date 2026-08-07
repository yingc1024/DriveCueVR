using UnityEngine;
using UnityEngine.SceneManagement;
using System.Collections;
using System.Collections.Generic;

public class GuidanceManager : MonoBehaviour
{
    [Header("References")]
    public Transform vehicle;
    public GameObject hazardVehiclePrefab;
    public TutorialUI tutorialUI;

    [Header("Scene Transition")]
    public string experimentSceneName = "ExperimentScene";
    public float transitionDelay = 3f;         // seconds after last event before transitioning

    [Header("Completion")]
    [Tooltip("How far past a junction the vehicle must travel before it counts as cleared.")]
    public float junctionClearance = 15f;

    [Header("NPC Settings")]
    public float npcSpawnDistance = 40f;
    public float npcMinSpeed = 4f;
    public float npcMaxSpeed = 10f;
    public float destroyDistance = 50f;
    public float triggerDistance = 55f;

    // ─── Tutorial prompts triggered by Z position ───
    [System.Serializable]
    public class TutorialPrompt
    {
        public float triggerZ;                 // show when vehicle passes this Z
        public string message;
        public float duration = 6f;
        [HideInInspector] public bool fired;
    }

    [Header("Tutorial Prompts")]
    public List<TutorialPrompt> prompts = new List<TutorialPrompt>();

    // ─── Practice junctions ───
    private List<PracticeJunction> practiceJunctions = new List<PracticeJunction>();
    private VehicleController vehicleController;
    private bool allPracticeDone = false;
    private bool transitioning = false;

    private class PracticeJunction
    {
        public string name;
        public float junctionZ;
        public int spawnSide;
        public bool triggered;
    }

    void Start()
    {
        vehicleController = vehicle != null ? vehicle.GetComponent<VehicleController>() : null;

        // Set up default prompts if none configured in Inspector
        if (prompts.Count == 0)
        {
            prompts.Add(new TutorialPrompt {
                triggerZ = 20f,
                message = "Press the gas pedal to accelerate.\nRelease to slow down.",
                duration = 7f
            });
            prompts.Add(new TutorialPrompt {
                triggerZ = 120f,
                message = "Turn the steering wheel to steer left and right.\nStay in your lane.",
                duration = 7f
            });
            prompts.Add(new TutorialPrompt {
                triggerZ = 250f,
                message = "Press the brake pedal to stop.\nTry braking now.",
                duration = 6f
            });
        }

        // Find practice junctions (same naming convention as main scene)
        List<GameObject> junctions = new List<GameObject>();
        GameObject[] allObjects = GameObject.FindObjectsByType<GameObject>(FindObjectsSortMode.None);
        foreach (var obj in allObjects)
        {
            if (obj.name.StartsWith("Junction_"))
                junctions.Add(obj);
        }
        junctions.Sort((a, b) => a.transform.position.z.CompareTo(b.transform.position.z));

        int side = -1;
        for (int i = 0; i < junctions.Count; i++)
        {
            PracticeJunction pj = new PracticeJunction();
            pj.name = junctions[i].name;
            pj.junctionZ = junctions[i].transform.position.z;
            pj.spawnSide = side;
            pj.triggered = false;
            practiceJunctions.Add(pj);
            side = -side;   // alternate L/R
        }

        // Add prompt before first practice junction if junctions exist
        if (practiceJunctions.Count > 0)
        {
            float firstJZ = practiceJunctions[0].junctionZ;
            prompts.Add(new TutorialPrompt {
                triggerZ = firstJZ - 120f,
                message = "A vehicle may cross the intersection ahead.\nBrake if necessary to avoid a collision.",
                duration = 8f
            });
        }

        Debug.Log("GuidanceManager: " + prompts.Count + " prompts, " +
                  practiceJunctions.Count + " practice junctions.");
    }

    void Update()
    {
        if (vehicle == null) return;

        float vehicleZ = vehicle.position.z;
        float vehicleSpeed = vehicleController != null ? vehicleController.currentSpeed : 8.9f;

        // ── Check tutorial prompts ──
        foreach (var prompt in prompts)
        {
            if (!prompt.fired && vehicleZ >= prompt.triggerZ)
            {
                prompt.fired = true;
                if (tutorialUI != null)
                    tutorialUI.ShowMessage(prompt.message, prompt.duration);
            }
        }

        // ── Check practice junctions ──
        bool anyRemaining = false;
        foreach (var pj in practiceJunctions)
        {
            if (pj.triggered)
                continue;

            anyRemaining = true;

            float dist = pj.junctionZ - vehicleZ;
            if (dist < -junctionClearance)
            {
                pj.triggered = true;
                continue;
            }

            if (dist > 0 &&dist <= triggerDistance)
            {
                pj.triggered = true;
                SpawnPracticeVehicle(pj, vehicleSpeed);
            }
        }

        // ── All practice done → transition ──
        if (!anyRemaining && !allPracticeDone)
        {
            allPracticeDone = true;
            StartCoroutine(TransitionToExperiment());
        }
    }

    void SpawnPracticeVehicle(PracticeJunction pj, float playerSpeed)
    {
        int side = pj.spawnSide;

        float startX = side * npcSpawnDistance;
        float endX = -side * destroyDistance;

        Vector3 spawnPos = new Vector3(startX, 0, pj.junctionZ);
        Vector3 targetPos = new Vector3(endX, 0, pj.junctionZ);

        float playerArrivalTime = (pj.junctionZ - vehicle.position.z) / Mathf.Max(playerSpeed, 1f);
        float calculatedSpeed = npcSpawnDistance / Mathf.Max(playerArrivalTime, 0.5f);
        float npcSpeed = Mathf.Clamp(calculatedSpeed, npcMinSpeed, npcMaxSpeed);

        Quaternion rot = Quaternion.LookRotation(new Vector3(-side, 0, 0));

        GameObject npc = Instantiate(hazardVehiclePrefab, spawnPos, rot);
        npc.name = "PracticeVehicle_" + pj.name;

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

        Debug.Log("Practice vehicle spawned at " + pj.name +
                 " | side: " + (side > 0 ? "R" : "L") +
                 " | npcSpeed: " + (npcSpeed * 3.6f).ToString("F1") + " km/h");
    }

    IEnumerator TransitionToExperiment()
    {
        // Show completion message
        if (tutorialUI != null)
            tutorialUI.ShowMessage("Practice complete.\nThe experiment will begin shortly.", 4f);

        yield return new WaitForSeconds(transitionDelay + 4f);

        // Load experiment scene
        Debug.Log("GuidanceManager: loading experiment scene '" + experimentSceneName + "'");
        SceneManager.LoadScene(experimentSceneName);
    }
}

using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.InputSystem;
using UnityEngine.UI;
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

    // ─── Experimenter-controlled transition ───
    private bool waitingForExperimenter = false;
    private InputAction spaceAction;
    private InputAction repeatAction;
    private Canvas pauseCanvas;
    private Text pauseText;

    private class PracticeJunction
    {
        public string name;
        public float junctionZ;
        public int spawnSide;
        // public bool triggered;
        public bool npcSpawned;
        public bool cleared;
    }

    void OnEnable()
    {
        spaceAction = new InputAction("Space", InputActionType.Button);
        spaceAction.AddBinding("<Keyboard>/space");
        spaceAction.Enable();

        repeatAction = new InputAction("Repeat", InputActionType.Button);
        repeatAction.AddBinding("<Keyboard>/r");
        repeatAction.Enable();
    }

    void OnDisable()
    {
        spaceAction?.Disable();
        spaceAction?.Dispose();
        repeatAction?.Disable();
        repeatAction?.Dispose();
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
            // pj.triggered = false;
            pj.npcSpawned = false;
            pj.cleared = false;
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
        // ── Experimenter input during pause ──
        if (waitingForExperimenter)
        {
            if (spaceAction.WasPressedThisFrame())
            {
                waitingForExperimenter = false;
                HidePauseScreen();
                Debug.Log("GuidanceManager: → Block 1");
                SceneManager.LoadScene(experimentSceneName);
            }
            else if (repeatAction.WasPressedThisFrame())
            {
                waitingForExperimenter = false;
                HidePauseScreen();
                Debug.Log("GuidanceManager: → Repeat practice");
                SceneManager.LoadScene(SceneManager.GetActiveScene().name);
            }
            return;   // don't process driving logic while paused
        }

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
            if (pj.cleared)
                continue;

            anyRemaining = true;

            float dist = pj.junctionZ - vehicleZ;
            if (dist < -junctionClearance)
            {
                pj.cleared = true;
                continue;
            }

            if (dist < -junctionClearance)
            {
                pj.cleared = true;
                continue;
            }

            if (!pj.npcSpawned && dist <= triggerDistance)
            {
                pj.npcSpawned = true;
                SpawnPracticeVehicle(pj, vehicleSpeed);
            }
        }

        // ── All practice done → pause for experimenter ──
        if (!anyRemaining && !allPracticeDone)
        {
            allPracticeDone = true;
            if (vehicleController != null) vehicleController.ForceStop();
            StartCoroutine(ShowPracticeComplete());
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

    // ═══════════════════════════════════════════════════════════
    //  Practice complete → experimenter-controlled transition
    // ═══════════════════════════════════════════════════════════

    IEnumerator ShowPracticeComplete()
    {
        // Brief message via TutorialUI first
        if (tutorialUI != null)
            tutorialUI.ShowMessage("Practice complete.", 3f);

        yield return new WaitForSeconds(3f);

        // Show pause screen and wait for experimenter
        ShowPauseScreen(
            "Practice complete.\n\n" +
            "Experimenter:\n" +
            "SPACE — Start Block 1\n" +
            "R — Repeat practice"
        );
        waitingForExperimenter = true;
    }

    // ═══════════════════════════════════════════════════════════
    //  Pause screen UI (same approach as SessionManager)
    // ═══════════════════════════════════════════════════════════

    void ShowPauseScreen(string message)
    {
        if (pauseCanvas == null)
            CreatePauseUI();

        pauseCanvas.gameObject.SetActive(true);
        if (pauseText != null)
            pauseText.text = message;
    }

    void HidePauseScreen()
    {
        if (pauseCanvas != null)
            pauseCanvas.gameObject.SetActive(false);
    }

    void CreatePauseUI()
    {
        GameObject canvasObj = new GameObject("PauseCanvas_Guidance");
        canvasObj.transform.SetParent(transform);

        pauseCanvas = canvasObj.AddComponent<Canvas>();

        GameObject centerEye = GameObject.Find("CenterEyeAnchor");
        if (centerEye != null)
        {
            canvasObj.transform.SetParent(centerEye.transform, false);
            canvasObj.transform.localPosition = new Vector3(0, 0, 2f);
            canvasObj.transform.localScale = new Vector3(0.002f, 0.002f, 0.002f);
            pauseCanvas.renderMode = RenderMode.WorldSpace;
            RectTransform canvasRect = canvasObj.GetComponent<RectTransform>();
            canvasRect.sizeDelta = new Vector2(1600, 900);
        }
        else
        {
            pauseCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
        }

        pauseCanvas.sortingOrder = 1000;
        canvasObj.AddComponent<CanvasScaler>();

        // Dark background
        GameObject bg = new GameObject("Background");
        bg.transform.SetParent(canvasObj.transform, false);
        Image bgImage = bg.AddComponent<Image>();
        bgImage.color = new Color(0, 0, 0, 0.9f);
        bgImage.raycastTarget = false;
        RectTransform bgRect = bg.GetComponent<RectTransform>();
        bgRect.anchorMin = Vector2.zero;
        bgRect.anchorMax = Vector2.one;
        bgRect.sizeDelta = Vector2.zero;

        // Message text
        GameObject textObj = new GameObject("PauseText");
        textObj.transform.SetParent(canvasObj.transform, false);
        pauseText = textObj.AddComponent<Text>();
        pauseText.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        if (pauseText.font == null)
            pauseText.font = Resources.GetBuiltinResource<Font>("Arial.ttf");
        pauseText.fontSize = 36;
        pauseText.alignment = TextAnchor.MiddleCenter;
        pauseText.color = Color.white;
        pauseText.horizontalOverflow = HorizontalWrapMode.Wrap;
        pauseText.raycastTarget = false;

        RectTransform textRect = textObj.GetComponent<RectTransform>();
        textRect.anchorMin = new Vector2(0.1f, 0.1f);
        textRect.anchorMax = new Vector2(0.9f, 0.9f);
        textRect.sizeDelta = Vector2.zero;

        pauseCanvas.gameObject.SetActive(false);
    }
}

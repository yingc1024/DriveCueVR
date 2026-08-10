using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using UnityEngine.SceneManagement;
using System.Collections;

/// <summary>
/// Manages the full experiment session: Latin square counterbalancing,
/// block progression, and between-block pauses (for NASA-TLX).
///
/// Place in the Guidance scene. Persists across all scene loads.
/// Experimenter enters participantID once — everything else is automatic.
///
/// Latin square (3 conditions × 3 orderings):
///   Order A (P1, P4, P7...): No warning → Voice → Voice+ROI
///   Order B (P2, P5, P8...): Voice → Voice+ROI → No warning
///   Order C (P3, P6, P9...): Voice+ROI → No warning → Voice
///
/// Flow:
///   Guidance scene → Block 1 → Pause (NASA-TLX) → Block 2 → Pause → Block 3 → End
///
/// Between blocks: press Space (experimenter) to start next block.
/// </summary>
public class SessionManager : MonoBehaviour
{
    [Header("Participant")]
    public int participantID = 1;

    [Header("Scene Names")]
    public string experimentSceneName = "ExperimentScene";

    [Header("Pause Screen UI (auto-created if empty)")]
    public Canvas pauseCanvas;
    public Text pauseText;

    // ─── Latin square ───
    private static readonly int[,] latinSquare = new int[,]
    {
        { 0, 1, 2 },   // Order A
        { 1, 2, 0 },   // Order B
        { 2, 0, 1 },   // Order C
    };

    // ─── Runtime ───
    private int currentBlock = 0;           // 0, 1, 2
    private int[] blockOrder;               // warningMode for each block
    private bool waitingForNextBlock = false;
    private bool experimentComplete = false;

    private static SessionManager instance;

    // ─── Public API (read by ExperimentManager & DataLogger) ───
    public int GetWarningMode()    => blockOrder[currentBlock];
    public int GetBlockNumber()    => currentBlock + 1;
    public int GetParticipantID()  => participantID;

    public static SessionManager Instance => instance;

    private InputAction spaceAction;

    void OnEnable()
    {
        spaceAction = new InputAction("Space", InputActionType.Button);
        spaceAction.AddBinding("<Keyboard>/space");
        spaceAction.Enable();
    }

    void OnDisable()
    {
        spaceAction?.Disable();
        spaceAction?.Dispose();
    }

    void Awake()
    {
        // Singleton — persist across scenes
        if (instance != null && instance != this)
        {
            Destroy(gameObject);
            return;
        }
        instance = this;
        DontDestroyOnLoad(gameObject);

        // Calculate block order from Latin square
        int orderIndex = (participantID - 1) % 3;
        blockOrder = new int[]
        {
            latinSquare[orderIndex, 0],
            latinSquare[orderIndex, 1],
            latinSquare[orderIndex, 2]
        };

        string[] modeNames = { "No Warning", "Voice", "Voice+ROI" };
        Debug.Log("SessionManager: P" + participantID +
            " | Order " + (char)('A' + orderIndex) +
            " | Block1=" + modeNames[blockOrder[0]] +
            " → Block2=" + modeNames[blockOrder[1]] +
            " → Block3=" + modeNames[blockOrder[2]]);
    }

    void Update()
    {
        // Allow Space to quit early when experiment is complete
        if (experimentComplete && spaceAction.WasPressedThisFrame())
        {
            QuitApplication();
            return;
        }

        if (waitingForNextBlock && spaceAction.WasPressedThisFrame())
        {
            waitingForNextBlock = false;
            HidePauseScreen();
            LoadExperimentBlock();
        }
    }

    /// <summary>
    /// Called by ExperimentManager_Vehicle when all trials in a block are done.
    /// </summary>
    public void OnBlockComplete()
    {
        currentBlock++;

        if (currentBlock >= 3)
        {
            experimentComplete = true;
            ShowPauseScreen("Experiment complete.\nThank you for participating!\n\nParticipant: P" + participantID +
                "\n\n<size=20>Application will close in 10 seconds...\nOr press SPACE to close now.</size>");
            Debug.Log("SessionManager: ALL BLOCKS COMPLETE for P" + participantID);
            StartCoroutine(AutoQuitAfterDelay(10f));
            return;
        }

        string[] modeNames = { "No Warning", "Voice", "Voice+ROI" };
        ShowPauseScreen(
            "Block " + currentBlock + " of 3 complete.\n\n" +
            "Please complete the NASA-TLX questionnaire now.\n\n" +
            "Next block: " + modeNames[blockOrder[currentBlock]] + "\n\n" +
            "<size=20>Experimenter: press SPACE to start next block</size>"
        );

        waitingForNextBlock = true;
        Debug.Log("SessionManager: Block " + currentBlock + " complete. Waiting for experimenter...");
    }

    void LoadExperimentBlock()
    {
        Debug.Log("SessionManager: Loading block " + (currentBlock + 1) +
            " | warningMode=" + blockOrder[currentBlock]);
        SceneManager.LoadScene(experimentSceneName);
    }

    // ═══════════════════════════════════════════════════════════
    //  Pause screen (auto-created if not assigned)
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
        GameObject canvasObj = new GameObject("PauseCanvas_Session");
        canvasObj.transform.SetParent(transform);

        pauseCanvas = canvasObj.AddComponent<Canvas>();
        // pauseCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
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

    // ═══════════════════════════════════════════════════════════
    //  Auto-quit after experiment ends
    // ═══════════════════════════════════════════════════════════

    IEnumerator AutoQuitAfterDelay(float seconds)
    {
        yield return new WaitForSeconds(seconds);
        QuitApplication();
    }

    void QuitApplication()
    {
        Debug.Log("SessionManager: Quitting application.");
#if UNITY_EDITOR
        UnityEditor.EditorApplication.isPlaying = false;
#else
        Application.Quit();
#endif
    }
}

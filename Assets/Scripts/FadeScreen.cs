using UnityEngine;
using UnityEngine.UI;
using System.Collections;

public class FadeScreen : MonoBehaviour
{
    [Header("UI (auto-created if left empty)")]
    public Image fadeImage;                        // full-screen black Image
    public Text crashText;                         // message shown during black screen

    [Header("Timing")]
    public float holdTime = 2.5f;                  // seconds to stay black (longer for reading)
    public float fadeInTime = 1.0f;                // seconds to fade back to scene
    public float textFadeTime = 0.4f;              // crash text fade in/out speed

    [Header("Post-Collision Repositioning")]
    public float repositionOffsetZ = 30f;

    [Header("Crash Messages")]
    [TextArea(2, 4)]
    public string[] crashMessages = new string[]
    {
        "A collision occurred.\nThe vehicle will now reset."
    };

    private bool isFading = false;

    void Start()
    {
        // ── Auto-create fade UI if not manually assigned ──
        if (fadeImage == null)
        {
            Debug.LogWarning("FadeScreen: fadeImage not assigned — auto-creating under CenterEyeAnchor...");
            AutoCreateFadeUI();
        }

        if (fadeImage != null)
        {
            SetFadeAlpha(0f);
            Debug.Log("FadeScreen: ready. Canvas renderMode=" +
                (fadeImage.canvas != null ? fadeImage.canvas.renderMode.ToString() : "N/A") +
                " | sortingOrder=" +
                (fadeImage.canvas != null ? fadeImage.canvas.sortingOrder.ToString() : "N/A"));
        }
        else
        {
            Debug.LogError("FadeScreen: fadeImage is STILL null after auto-create! Black screen will NOT work.");
        }

        if (crashText != null)
        {
            crashText.color = new Color(1, 1, 1, 0);
            crashText.text = "";
        }
    }

    public void TriggerFade(Transform player, GameObject npcRoot, VehicleController vc)
    {
        if (isFading)
        {
            Debug.LogWarning("FadeScreen: already fading, skipping.");
            return;
        }
        StartCoroutine(FadeSequence(player, npcRoot, vc));
    }

    IEnumerator FadeSequence(Transform player, GameObject npcRoot, VehicleController vc)
    {
        isFading = true;

        // ── Phase 1: INSTANT black ──
        SetFadeAlpha(1f);

        if (vc != null) vc.ForceStop();

        // Pick random crash message
        string msg = crashMessages.Length > 0
            ? crashMessages[Random.Range(0, crashMessages.Length)]
            : "Oops! Collision detected.";

        // Wait one frame to ensure black renders
        yield return null;

        // ── Phase 2: Clean up scene behind black screen ──
        if (npcRoot != null) Destroy(npcRoot);
        if (player != null) player.position += Vector3.forward * repositionOffsetZ;

        // Fade in crash text
        if (crashText != null)
        {
            crashText.text = msg;
            float t = 0f;
            while (t < textFadeTime)
            {
                t += Time.deltaTime;
                crashText.color = new Color(1, 1, 1, Mathf.Clamp01(t / textFadeTime));
                yield return null;
            }
            crashText.color = Color.white;
        }

        // Hold black + text
        yield return new WaitForSeconds(holdTime);

        // Fade out crash text
        if (crashText != null)
        {
            float t = 0f;
            while (t < textFadeTime)
            {
                t += Time.deltaTime;
                crashText.color = new Color(1, 1, 1, 1f - Mathf.Clamp01(t / textFadeTime));
                yield return null;
            }
            crashText.color = new Color(1, 1, 1, 0);
            crashText.text = "";
        }

        // ── Phase 3: Gradual fade back to scene ──
        float timer = 0f;
        while (timer < fadeInTime)
        {
            timer += Time.deltaTime;
            SetFadeAlpha(1f - Mathf.Clamp01(timer / fadeInTime));
            yield return null;
        }
        SetFadeAlpha(0f);

        isFading = false;
    }

    void SetFadeAlpha(float alpha)
    {
        if (fadeImage != null)
        {
            Color c = fadeImage.color;
            c.a = alpha;
            fadeImage.color = c;
        }
    }

    public bool IsFading() { return isFading; }

    // ═══════════════════════════════════════════════════════════
    //  Auto-create: guarantees fade works even without manual setup
    // ═══════════════════════════════════════════════════════════

    void AutoCreateFadeUI()
    {
        Transform parent = FindCameraAnchor();
        if (parent == null)
        {
            Debug.LogError("FadeScreen: Cannot find CenterEyeAnchor or MainCamera — auto-create failed.");
            return;
        }

        // ── Canvas ──
        GameObject canvasObj = new GameObject("FadeCanvas_Auto");
        canvasObj.transform.SetParent(parent, false);
        canvasObj.transform.localPosition = new Vector3(0, 0, 0.5f);    // 50cm — outside Quest 3 near clip
        canvasObj.transform.localScale = new Vector3(0.001f, 0.001f, 0.001f);

        Canvas canvas = canvasObj.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        canvas.sortingOrder = 999;

        RectTransform canvasRect = canvasObj.GetComponent<RectTransform>();
        canvasRect.sizeDelta = new Vector2(3000, 3000);

        // ── Black panel (full-screen) ──
        GameObject panelObj = new GameObject("FadePanel_Auto");
        panelObj.transform.SetParent(canvasObj.transform, false);

        fadeImage = panelObj.AddComponent<Image>();
        fadeImage.color = new Color(0, 0, 0, 0);
        fadeImage.raycastTarget = false;

        RectTransform panelRect = panelObj.GetComponent<RectTransform>();
        panelRect.anchorMin = Vector2.zero;
        panelRect.anchorMax = Vector2.one;
        panelRect.sizeDelta = Vector2.zero;
        panelRect.anchoredPosition = Vector2.zero;

        // ── Crash text (centered on top of black panel) ──
        if (crashText == null)
        {
            GameObject textObj = new GameObject("CrashText_Auto");
            textObj.transform.SetParent(canvasObj.transform, false);

            crashText = textObj.AddComponent<Text>();
            crashText.font = GetSafeFont();
            crashText.fontSize = 60;
            crashText.alignment = TextAnchor.MiddleCenter;
            crashText.horizontalOverflow = HorizontalWrapMode.Wrap;
            crashText.verticalOverflow = VerticalWrapMode.Overflow;
            crashText.color = new Color(1, 1, 1, 0);
            crashText.text = "";
            crashText.raycastTarget = false;

            RectTransform textRect = textObj.GetComponent<RectTransform>();
            textRect.anchorMin = new Vector2(0.15f, 0.3f);
            textRect.anchorMax = new Vector2(0.85f, 0.7f);
            textRect.sizeDelta = Vector2.zero;
            textRect.anchoredPosition = Vector2.zero;
        }

        Debug.Log("FadeScreen: Auto-created fade UI under " + parent.name);
    }

    Transform FindCameraAnchor()
    {
        // Prefer VR CenterEyeAnchor
        GameObject go = GameObject.Find("CenterEyeAnchor");
        if (go != null) return go.transform;

        // Fallback: main camera
        if (Camera.main != null) return Camera.main.transform;
        return null;
    }

    Font GetSafeFont()
    {
        Font f = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        if (f == null) f = Resources.GetBuiltinResource<Font>("Arial.ttf");
        return f;
    }
}

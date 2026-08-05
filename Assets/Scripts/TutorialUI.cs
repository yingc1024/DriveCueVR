using UnityEngine;
using UnityEngine.UI;
using System.Collections;

public class TutorialUI : MonoBehaviour
{
    [Header("UI")]
    public Text tutorialText;
    public Image backgroundImage;          // semi-transparent dark background

    [Header("Timing")]
    public float fadeInTime = 0.5f;
    public float fadeOutTime = 0.5f;

    [Header("Background Style")]
    public Color backgroundColor = new Color(0f, 0f, 0f, 0.75f);
    public int cornerRadius = 30;

    private Coroutine currentCoroutine;
    private Color textColor;

    void Start()
    {
        if (tutorialText != null)
        {
            textColor = tutorialText.color;
            SetAlpha(0f);
            tutorialText.text = "";
        }
        else
        {
            Debug.LogError("TutorialUI: tutorialText not assigned! Drag PromptText into this field.");
        }

        if (backgroundImage != null)
        {
            backgroundImage.sprite = CreateRoundedRectSprite(128, 128, cornerRadius);
            backgroundImage.type = Image.Type.Sliced;
            backgroundImage.color = new Color(backgroundColor.r, backgroundColor.g, backgroundColor.b, 0f);
        }
        else
        {
            Debug.LogWarning("TutorialUI: backgroundImage not assigned — text will have no background.");
        }
    }

    /// <summary>
    /// Show a message that auto-dismisses after the given duration.
    /// </summary>
    public void ShowMessage(string message, float displayDuration = 8f)
    {
        if (tutorialText == null) return;

        if (currentCoroutine != null)
            StopCoroutine(currentCoroutine);

        currentCoroutine = StartCoroutine(MessageSequence(message, displayDuration));
    }

    IEnumerator MessageSequence(string message, float displayDuration)
    {
        tutorialText.text = message;

        // Fade in (text + background together)
        float timer = 0f;
        while (timer < fadeInTime)
        {
            timer += Time.deltaTime;
            SetAlpha(Mathf.Clamp01(timer / fadeInTime));
            yield return null;
        }
        SetAlpha(1f);

        // Hold
        yield return new WaitForSeconds(displayDuration);

        // Fade out
        timer = 0f;
        while (timer < fadeOutTime)
        {
            timer += Time.deltaTime;
            SetAlpha(1f - Mathf.Clamp01(timer / fadeOutTime));
            yield return null;
        }
        SetAlpha(0f);
        tutorialText.text = "";

        currentCoroutine = null;
    }

    void SetAlpha(float alpha)
    {
        if (tutorialText != null)
        {
            Color c = textColor;
            c.a = alpha;
            tutorialText.color = c;
        }

        if (backgroundImage != null)
        {
            Color c = backgroundColor;
            c.a = backgroundColor.a * alpha;
            backgroundImage.color = c;
        }
    }

    /// <summary>
    /// Generates a rounded-rectangle 9-sliced sprite at runtime.
    /// </summary>
    Sprite CreateRoundedRectSprite(int width, int height, int radius)
    {
        radius = Mathf.Min(radius, width / 2, height / 2);
        Texture2D tex = new Texture2D(width, height, TextureFormat.RGBA32, false);
        Color[] pixels = new Color[width * height];

        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                bool inside = true;

                if (x < radius && y < radius)
                    inside = Vector2.Distance(new Vector2(x, y), new Vector2(radius, radius)) <= radius;
                else if (x >= width - radius && y < radius)
                    inside = Vector2.Distance(new Vector2(x, y), new Vector2(width - radius - 1, radius)) <= radius;
                else if (x < radius && y >= height - radius)
                    inside = Vector2.Distance(new Vector2(x, y), new Vector2(radius, height - radius - 1)) <= radius;
                else if (x >= width - radius && y >= height - radius)
                    inside = Vector2.Distance(new Vector2(x, y), new Vector2(width - radius - 1, height - radius - 1)) <= radius;

                pixels[y * width + x] = inside ? Color.white : Color.clear;
            }
        }

        tex.SetPixels(pixels);
        tex.Apply();

        Vector4 border = new Vector4(radius, radius, radius, radius);
        return Sprite.Create(tex, new Rect(0, 0, width, height),
            new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect, border);
    }
}

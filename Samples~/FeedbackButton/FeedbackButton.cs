using System;
using System.Collections.Generic;
using UnityEngine;
using Xpo.Feedback;

/// <summary>
/// A drop-in "Feedback" button and form, drawn with Unity's immediate-mode GUI, so it needs no
/// prefab, canvas or extra package. Add it to any GameObject (e.g. the one with
/// <see cref="FeedbackSetup"/>). Players open it with the corner button or the hotkey; your own
/// menu can call <see cref="Open"/>.
/// </summary>
/// <remarks>
/// It's meant to get you going. For a form that matches your game's look, build it with your
/// own UI and call <c>XpoFeedback.Client.SendFeedbackAsync</c>; see the package README.
/// </remarks>
[AddComponentMenu("Xpo/Feedback Button")]
public sealed class FeedbackButton : MonoBehaviour
{
    public enum ScreenCorner
    {
        TopLeft,
        TopRight,
        BottomLeft,
        BottomRight,
    }

    [Header("Button")]
    [Tooltip("Show the corner button. Turn off to open the form only from your own menu or the hotkey.")]
    public bool showButton = true;
    public ScreenCorner corner = ScreenCorner.BottomRight;
    public string buttonLabel = "Feedback";
    [Tooltip("Key that opens and closes the form (None to disable).")]
    public KeyCode hotkey = KeyCode.F8;

    [Header("Form")]
    public string title = "Send feedback";
    public string prompt = "What do you think? Tell us about bugs, ideas, or anything else.";
    [Tooltip("Shown as choices and sent as the feedback category (lowercased).")]
    public string[] categories = { "Bug", "Idea", "Other" };
    public bool askForRating = true;
    public string ratingPrompt = "Your rating (optional)";
    public string sendLabel = "Send";
    public string cancelLabel = "Cancel";
    public string thanksMessage = "Thanks! Your feedback was sent.";
    public string failedMessage = "Couldn't send your feedback. Please try again later.";

    [Header("Behavior")]
    [Tooltip("Set Time.timeScale to 0 while the form is open.")]
    public bool pauseGameWhileOpen = true;
    [Tooltip("UI scale; 0 picks one from the screen's DPI.")]
    public float uiScale;

    /// <summary>Called just before sending, e.g. to add the current level to the metadata.</summary>
    public event Action<UserFeedback> BeforeSend;

    public bool IsOpen { get; private set; }

    private enum State { Editing, Sending, Sent, Failed }

    private State _state;
    private string _message = "";
    private int _category;
    private int _rating = -1;
    private float _closeAt = -1;
    private float _savedTimeScale = 1;
    private CursorLockMode _savedLockState;
    private bool _savedCursorVisible;
    private GUIStyle _wrap, _title, _text;
    private float _styleScale;

    /// <summary>Open the form.</summary>
    public void Open()
    {
        if (IsOpen) return;
        IsOpen = true;
        _state = State.Editing;
        _closeAt = -1;
        _savedLockState = Cursor.lockState;
        _savedCursorVisible = Cursor.visible;
        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;
        if (pauseGameWhileOpen)
        {
            _savedTimeScale = Time.timeScale;
            Time.timeScale = 0;
        }
    }

    /// <summary>Close the form (the text typed so far is kept unless it was sent).</summary>
    public void Close()
    {
        if (!IsOpen) return;
        IsOpen = false;
        Cursor.lockState = _savedLockState;
        Cursor.visible = _savedCursorVisible;
        if (pauseGameWhileOpen) Time.timeScale = _savedTimeScale;
    }

    public void Toggle()
    {
        if (IsOpen) Close();
        else Open();
    }

    private void OnDisable() => Close();

    private void Update()
    {
        if (IsOpen && _closeAt > 0 && Time.unscaledTime >= _closeAt) Close();
    }

    private float Scale
    {
        get
        {
            if (uiScale > 0) return uiScale;
            var dpi = Screen.dpi > 0 ? Screen.dpi : 96f;
            return Mathf.Clamp(dpi / 120f, 1f, 3f);
        }
    }

    private void OnGUI()
    {
        var e = Event.current;
        if (hotkey != KeyCode.None && e.type == EventType.KeyDown && e.keyCode == hotkey)
        {
            Toggle();
            e.Use();
        }

        var scale = Scale;
        GUI.matrix = Matrix4x4.TRS(Vector3.zero, Quaternion.identity, new Vector3(scale, scale, 1));
        var width = Screen.width / scale;
        var height = Screen.height / scale;
        EnsureStyles(scale);

        if (!IsOpen)
        {
            if (showButton) DrawCornerButton(width, height);
            return;
        }

        // Dim the game behind the form.
        var previous = GUI.color;
        GUI.color = new Color(0, 0, 0, 0.5f);
        GUI.DrawTexture(new Rect(0, 0, width, height), Texture2D.whiteTexture);
        GUI.color = previous;

        var panelWidth = Mathf.Min(460, width - 24);
        var panelHeight = Mathf.Min(askForRating ? 400 : 340, height - 24);
        var panel = new Rect((width - panelWidth) / 2, (height - panelHeight) / 2, panelWidth, panelHeight);
        GUI.color = new Color(0.13f, 0.14f, 0.16f, 0.97f);
        GUI.DrawTexture(panel, Texture2D.whiteTexture);
        GUI.color = previous;
        GUILayout.BeginArea(new Rect(panel.x + 16, panel.y + 12, panel.width - 32, panel.height - 24));
        DrawForm();
        GUILayout.EndArea();
    }

    private void DrawCornerButton(float width, float height)
    {
        var size = new Vector2(110, 32);
        const float margin = 12;
        var x = corner == ScreenCorner.TopLeft || corner == ScreenCorner.BottomLeft ? margin : width - size.x - margin;
        var y = corner == ScreenCorner.TopLeft || corner == ScreenCorner.TopRight ? margin : height - size.y - margin;
        if (GUI.Button(new Rect(x, y, size.x, size.y), buttonLabel)) Open();
    }

    private void DrawForm()
    {
        GUILayout.Label(title, _title);
        GUILayout.Space(6);

        if (_state == State.Sent)
        {
            GUILayout.FlexibleSpace();
            GUILayout.Label(thanksMessage, _wrap);
            GUILayout.FlexibleSpace();
            if (GUILayout.Button("OK", GUILayout.Height(30))) Close();
            return;
        }

        var enabled = _state != State.Sending;
        GUI.enabled = enabled;
        GUILayout.Label(prompt, _wrap);
        if (categories != null && categories.Length > 0)
        {
            GUILayout.Space(4);
            _category = GUILayout.Toolbar(Mathf.Clamp(_category, 0, categories.Length - 1), categories, GUILayout.Height(26));
        }
        GUILayout.Space(6);
        _message = GUILayout.TextArea(_message ?? "", 10_000, _text, GUILayout.ExpandHeight(true), GUILayout.MinHeight(90));

        if (askForRating)
        {
            GUILayout.Space(6);
            GUILayout.Label(ratingPrompt);
            GUILayout.BeginHorizontal();
            for (var n = 1; n <= 5; n++)
            {
                var selected = _rating == n;
                // Clicking the selected rating again clears it.
                if (GUILayout.Toggle(selected, n.ToString(), "Button", GUILayout.Height(26)) != selected)
                    _rating = selected ? -1 : n;
            }
            GUILayout.EndHorizontal();
        }

        if (_state == State.Failed)
        {
            GUILayout.Space(4);
            var color = GUI.color;
            GUI.color = new Color(1f, 0.55f, 0.5f);
            GUILayout.Label(failedMessage, _wrap);
            GUI.color = color;
        }

        GUILayout.Space(8);
        GUILayout.BeginHorizontal();
        GUILayout.FlexibleSpace();
        if (GUILayout.Button(cancelLabel, GUILayout.Width(100), GUILayout.Height(30))) Close();
        GUI.enabled = enabled && !string.IsNullOrWhiteSpace(_message) && XpoFeedback.IsInitialized;
        if (GUILayout.Button(_state == State.Sending ? "…" : sendLabel, GUILayout.Width(100), GUILayout.Height(30))) Send();
        GUI.enabled = true;
        GUILayout.EndHorizontal();
    }

    private async void Send()
    {
        var client = XpoFeedback.Client;
        if (client == null)
        {
            Debug.LogWarning("[Xpo Feedback] Initialize the client (FeedbackSetup or XpoFeedback.Initialize) before sending feedback.", this);
            return;
        }

        var feedback = new UserFeedback(_message.Trim())
        {
            Category = categories != null && categories.Length > 0 ? categories[Mathf.Clamp(_category, 0, categories.Length - 1)].ToLowerInvariant() : null,
            Rating = _rating > 0 ? _rating : (int?)null,
            Metadata = new Dictionary<string, object>
            {
                ["source"] = "feedback_button",
                ["play_time_seconds"] = Mathf.RoundToInt(Time.realtimeSinceStartup),
            },
        };
        try
        {
            BeforeSend?.Invoke(feedback);
        }
        catch (Exception ex)
        {
            Debug.LogException(ex, this);
        }

        _state = State.Sending;
        try
        {
            await client.SendFeedbackAsync(feedback);
            _state = State.Sent;
            _message = "";
            _rating = -1;
            _closeAt = Time.unscaledTime + 2.5f;
        }
        catch (Exception ex)
        {
            Debug.LogWarning("[Xpo Feedback] " + ex.Message, this);
            _state = State.Failed;
        }
    }

    private void EnsureStyles(float scale)
    {
        if (_wrap != null && Mathf.Approximately(_styleScale, scale)) return;
        _styleScale = scale;
        _wrap = new GUIStyle(GUI.skin.label) { wordWrap = true };
        _title = new GUIStyle(GUI.skin.label) { fontSize = 18, fontStyle = FontStyle.Bold };
        _text = new GUIStyle(GUI.skin.textArea) { wordWrap = true, fontSize = 14, padding = new RectOffset(8, 8, 6, 6) };
    }
}

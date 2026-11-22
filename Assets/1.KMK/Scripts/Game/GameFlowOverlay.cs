using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;

/// <summary>
/// 프로토타입 마무리용 공통 오버레이. 씬에 배치하지 않아도 실행 시 자동으로 1개 생성됩니다.
///  - 게임 종료(트로피 3개 / 라운드 제한) 시 최종 결과 화면
///  - ESC 메뉴: 로비로 나가기 / 게임 종료
///  - 게임 도중 호스트와 연결이 끊기면 안내 후 로비 복귀
/// NetworkBootstrap이 없는 씬(각 파트 단독 테스트 씬)에서는 아무것도 하지 않습니다.
/// </summary>
public sealed class GameFlowOverlay : MonoBehaviour
{
    private const int   LobbySceneBuildIndex = 0;
    private const float ReferenceHeight      = 720f;   // 이 높이 기준으로 UI를 비례 확대
    private const float RefreshInterval      = 0.5f;

    private readonly List<NetworkPlayer> _standings = new();

    private GameSession _session;
    private EventSystem _blockedEventSystem;
    private float       _nextRefresh;
    private bool        _menuOpen;
    private bool        _wasRunning;
    private bool        _leaving;

    private Font     _font;
    private GUIStyle _titleStyle;
    private GUIStyle _labelStyle;
    private GUIStyle _rowStyle;
    private GUIStyle _buttonStyle;
    private GUIStyle _boxStyle;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void CreateOnStartup()
    {
        var go = new GameObject(nameof(GameFlowOverlay));
        DontDestroyOnLoad(go);
        go.AddComponent<GameFlowOverlay>();
    }

    // ── 상태 판정 ────────────────────────────────────────────────────

    private static bool InLobbyScene =>
        SceneManager.GetActiveScene().buildIndex == LobbySceneBuildIndex;

    private bool SessionValid =>
        _session != null && _session.Object != null && _session.Object.IsValid;

    private bool GameOver => SessionValid && _session.Phase == GamePhase.GameOver;

    /// <summary>게임 중이었는데 Runner가 사라짐 = 호스트 종료/네트워크 끊김. (로비에서는 LobbyUIView가 처리)</summary>
    private bool Disconnected => _wasRunning && !IsRunnerAlive() && !InLobbyScene && !_leaving;

    private bool ModalVisible => _menuOpen || GameOver || Disconnected;

    private static bool IsRunnerAlive()
    {
        var bootstrap = NetworkBootstrap.Instance;
        return bootstrap != null && bootstrap.IsRunning;
    }

    // ── 갱신 ────────────────────────────────────────────────────────

    private void Update()
    {
        if (NetworkBootstrap.Instance == null)
        {
            _menuOpen = false;
            SetSceneUiBlocked(false);
            return;
        }

        if (IsRunnerAlive()) _wasRunning = true;
        else if (InLobbyScene) _wasRunning = false;

        if (Input.GetKeyDown(KeyCode.Escape) && !GameOver && !Disconnected)
            _menuOpen = !_menuOpen;

        if (Time.unscaledTime >= _nextRefresh)
        {
            _nextRefresh = Time.unscaledTime + RefreshInterval;
            if (!SessionValid) _session = FindAnyObjectByType<GameSession>();
            if (GameOver) RefreshStandings();
        }

        // 종료 직후 첫 프레임부터 순위가 보이도록 (주기 갱신을 기다리지 않음)
        if (GameOver && _standings.Count == 0) RefreshStandings();

        // 오버레이가 떠 있는 동안 뒤쪽 UGUI(카드, 갈림길 버튼 등)가 함께 눌리지 않게 막음
        SetSceneUiBlocked(ModalVisible);
    }

    private void RefreshStandings()
    {
        _standings.Clear();
        foreach (var p in FindObjectsByType<NetworkPlayer>(FindObjectsSortMode.None))
            if (p != null && p.Object != null && p.Object.IsValid) _standings.Add(p);
        _standings.Sort(GameSession.ComparePlacement);
    }

    private void SetSceneUiBlocked(bool blocked)
    {
        if (blocked)
        {
            if (_blockedEventSystem != null) return;
            var current = EventSystem.current;
            if (current == null) return;
            current.enabled = false;
            _blockedEventSystem = current;
        }
        else if (_blockedEventSystem != null)
        {
            _blockedEventSystem.enabled = true;
            _blockedEventSystem = null;
        }
    }

    // ── 나가기 ──────────────────────────────────────────────────────

    private async void ReturnToLobby()
    {
        if (_leaving) return;
        _leaving  = true;
        _menuOpen = false;

        var bootstrap = NetworkBootstrap.Instance;
        if (bootstrap != null)
        {
            try { await bootstrap.Shutdown(); }
            catch (System.Exception e) { Debug.LogException(e); }

            // 로비 씬이 자기 NetworkBootstrap으로 새로 시작하도록 기존 것은 제거
            if (bootstrap != null) Destroy(bootstrap.gameObject);
        }

        if (this != null) StartCoroutine(LoadLobbyNextFrame());
    }

    private IEnumerator LoadLobbyNextFrame()
    {
        yield return null;   // 위 Destroy가 반영된 뒤 로드

        _session    = null;
        _wasRunning = false;
        _standings.Clear();
        SceneManager.LoadScene(LobbySceneBuildIndex);
        _leaving = false;
    }

    private static void QuitGame()
    {
#if UNITY_EDITOR
        UnityEditor.EditorApplication.isPlaying = false;
#else
        Application.Quit();
#endif
    }

    // ── 그리기 (IMGUI) ──────────────────────────────────────────────

    private void OnGUI()
    {
        if (NetworkBootstrap.Instance == null || !ModalVisible) return;

        EnsureStyles();

        float scale = Screen.height / ReferenceHeight;
        float width = Screen.width / scale;
        GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1f));

        Color previous = GUI.color;
        GUI.color = new Color(0f, 0f, 0f, 0.6f);
        GUI.DrawTexture(new Rect(0f, 0f, width, ReferenceHeight), Texture2D.whiteTexture);
        GUI.color = previous;

        if (Disconnected)      DrawDisconnected(width);
        else if (GameOver)     DrawResult(width);
        else                   DrawMenu(width);
    }

    private void DrawResult(float width)
    {
        float height = 250f + _standings.Count * 34f;
        BeginPanel(width, 520f, height);

        GUILayout.Label("게임 종료", _titleStyle);

        NetworkPlayer winner = FindBySlot(_session.WinnerSlot);
        string winnerName = winner != null ? winner.PlayerName.ToString() : $"Slot {_session.WinnerSlot}";
        GUILayout.Label($"우승: {winnerName}", _titleStyle);

        bool byTrophies = winner != null && winner.Trophies >= GameSession.TrophiesToWin;
        GUILayout.Label(
            byTrophies
                ? $"트로피 {GameSession.TrophiesToWin}개를 먼저 모았습니다!"
                : $"{GameSession.MaxRounds}라운드 종료 — 트로피, 코인 순으로 순위를 정했습니다.",
            _labelStyle);

        GUILayout.Space(10f);
        for (int i = 0; i < _standings.Count; i++)
        {
            NetworkPlayer p = _standings[i];
            if (p == null) continue;
            GUILayout.Label($"{i + 1}위   {p.PlayerName}     트로피 {p.Trophies}   코인 {p.Coins}", _rowStyle);
        }

        GUILayout.FlexibleSpace();
        DrawExitButtons();
        EndPanel();
    }

    private void DrawMenu(float width)
    {
        BeginPanel(width, 360f, InLobbyScene ? 190f : 240f);

        GUILayout.Label("메뉴", _titleStyle);
        GUILayout.FlexibleSpace();

        if (GUILayout.Button("계속하기", _buttonStyle)) _menuOpen = false;
        if (!InLobbyScene && GUILayout.Button("로비로 나가기", _buttonStyle)) ReturnToLobby();
        if (GUILayout.Button("게임 종료", _buttonStyle)) QuitGame();

        EndPanel();
    }

    private void DrawDisconnected(float width)
    {
        BeginPanel(width, 440f, 220f);

        GUILayout.Label("연결이 끊어졌습니다", _titleStyle);
        GUILayout.Label("호스트가 나갔거나 네트워크가 끊겼습니다.", _labelStyle);

        GUILayout.FlexibleSpace();
        DrawExitButtons();
        EndPanel();
    }

    private void DrawExitButtons()
    {
        GUILayout.BeginHorizontal();
        if (GUILayout.Button("로비로 돌아가기", _buttonStyle)) ReturnToLobby();
        if (GUILayout.Button("게임 종료", _buttonStyle)) QuitGame();
        GUILayout.EndHorizontal();
    }

    private void BeginPanel(float screenWidth, float width, float height)
    {
        var rect = new Rect((screenWidth - width) * 0.5f, (ReferenceHeight - height) * 0.5f, width, height);

        // 기본 box 스킨은 반투명이라 뒤 화면과 글자가 겹쳐 보임 → 불투명한 바탕을 먼저 깔아줌
        Color previous = GUI.color;
        GUI.color = new Color(0.08f, 0.09f, 0.12f, 0.96f);
        GUI.DrawTexture(rect, Texture2D.whiteTexture);
        GUI.color = previous;

        GUILayout.BeginArea(rect, _boxStyle);
    }

    private static void EndPanel() => GUILayout.EndArea();

    private NetworkPlayer FindBySlot(int slot)
    {
        foreach (var p in _standings)
            if (p != null && p.SlotIndex == slot) return p;
        return null;
    }

    private void EnsureStyles()
    {
        if (_titleStyle != null) return;

        // 기본 IMGUI 폰트는 빌드에서 한글이 빠질 수 있어 OS 한글 폰트를 직접 지정
        _font = Font.CreateDynamicFontFromOSFont(new[] { "Malgun Gothic", "맑은 고딕", "Arial" }, 20);

        _boxStyle = new GUIStyle(GUI.skin.box) { padding = new RectOffset(24, 24, 20, 20) };

        _titleStyle = new GUIStyle(GUI.skin.label)
        {
            font = _font, fontSize = 28, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter,
        };
        _labelStyle = new GUIStyle(GUI.skin.label)
        {
            font = _font, fontSize = 17, alignment = TextAnchor.MiddleCenter, wordWrap = true,
        };
        _rowStyle = new GUIStyle(GUI.skin.label)
        {
            font = _font, fontSize = 20, alignment = TextAnchor.MiddleCenter,
        };
        _buttonStyle = new GUIStyle(GUI.skin.button)
        {
            font = _font, fontSize = 19, fixedHeight = 44f, margin = new RectOffset(6, 6, 6, 6),
        };
    }
}

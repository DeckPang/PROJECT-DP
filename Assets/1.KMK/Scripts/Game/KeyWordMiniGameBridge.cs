using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// CMK KeyWord 로직에 Fusion 입력과 진행 상태만 연결합니다.
/// GameSession이 없는 단독 실행에서는 CMK 원본 코드가 그대로 동작합니다.
/// </summary>
[DefaultExecutionOrder(-100)]
public class KeyWordMiniGameBridge : MonoBehaviour
{
    private const float LaneSpacing = 1.2f;

    private static readonly KeyCode[] Keys =
    {
        KeyCode.W, KeyCode.A, KeyCode.S, KeyCode.D,
    };

    private static readonly Color[] SlotColors =
    {
        Color.red, Color.blue, Color.green, Color.yellow,
    };

    private readonly List<NetworkPlayer> _players = new();
    private readonly Dictionary<int, Transform> _visuals = new();

    private KeyWord _view;
    private GameSession _session;
    private NetworkPlayer _activePlayer;
    private Transform _followCamera;
    private Vector3 _cameraLocalPosition;
    private Quaternion _cameraLocalRotation;
    private Vector3 _cameraLocalScale;
    private Vector3 _startPosition;
    private int _shownSlot = -1;
    private int _shownProgress = -1;
    private GamePhase _shownPhase = (GamePhase)byte.MaxValue;

    private void Awake()
    {
        _view = GetComponent<KeyWord>();
        if (_view == null)
        {
            enabled = false;
            return;
        }

        _view.SetExternalControl(true);
    }

    private void Start()
    {
        _session = FindAnyObjectByType<GameSession>();
        if (_session == null)
        {
            _view.SetExternalControl(false);
            enabled = false;
            return;
        }

        RefreshPlayers();
        BuildPlayerVisuals();

        if (_session.HasStateAuthority)
            _session.BeginMiniGameRound();
    }

    private void OnDestroy()
    {
        if (_view != null) _view.ClearExternalView();
    }

    private void Update()
    {
        if (_session == null) return;

        SelectActiveOwnedPlayer();
        FollowActivePlayer();

        if (_session.Phase == GamePhase.MiniGame)
            HandleInput();

        RefreshSequenceUi();
        RefreshPlayerVisuals();
    }

    private void RefreshPlayers()
    {
        _players.Clear();
        _players.AddRange(FindObjectsByType<NetworkPlayer>(FindObjectsSortMode.None));
        _players.Sort((a, b) => a.SlotIndex.CompareTo(b.SlotIndex));
    }

    private void BuildPlayerVisuals()
    {
        if (_view.player == null || _players.Count == 0) return;

        _startPosition = _view.player.position;
        Camera mainCamera = _view.player.GetComponentInChildren<Camera>();
        if (mainCamera != null)
        {
            _followCamera = mainCamera.transform;
            _cameraLocalPosition = _followCamera.localPosition;
            _cameraLocalRotation = _followCamera.localRotation;
            _cameraLocalScale = _followCamera.localScale;
        }

        for (int i = 0; i < _players.Count; i++)
        {
            NetworkPlayer networkPlayer = _players[i];
            Transform visual = i == 0
                ? _view.player
                : Instantiate(_view.player.gameObject, _view.player.parent).transform;

            if (i > 0)
            {
                foreach (Camera camera in visual.GetComponentsInChildren<Camera>(true))
                    camera.enabled = false;
                foreach (AudioListener listener in visual.GetComponentsInChildren<AudioListener>(true))
                    listener.enabled = false;
            }

            visual.name = $"KeyWordPlayer_Slot{networkPlayer.SlotIndex}";
            Collider collider = visual.GetComponent<Collider>();
            if (collider != null) collider.enabled = false;

            Renderer renderer = visual.GetComponentInChildren<Renderer>();
            if (renderer != null)
                renderer.material.color = SlotColors[networkPlayer.SlotIndex % SlotColors.Length];

            _visuals[networkPlayer.SlotIndex] = visual;
        }
    }

    private void FollowActivePlayer()
    {
        if (_followCamera == null || _activePlayer == null) return;
        if (!_visuals.TryGetValue(_activePlayer.SlotIndex, out Transform visual)) return;
        if (_followCamera.parent == visual) return;

        _followCamera.SetParent(visual, false);
        _followCamera.localPosition = _cameraLocalPosition;
        _followCamera.localRotation = _cameraLocalRotation;
        _followCamera.localScale = _cameraLocalScale;
    }

    private void SelectActiveOwnedPlayer()
    {
        for (int i = 0; i < _players.Count && i < 4; i++)
        {
            if (!Input.GetKeyDown((KeyCode)((int)KeyCode.Alpha1 + i))) continue;
            NetworkPlayer selected = _players[i];
            if (selected.HasInputAuthority && selected.MiniGameRank <= 0)
                _activePlayer = selected;
        }

        if (_activePlayer != null &&
            _activePlayer.HasInputAuthority &&
            _activePlayer.MiniGameRank <= 0)
            return;

        _activePlayer = null;
        foreach (NetworkPlayer player in _players)
        {
            if (player != null && player.HasInputAuthority && player.MiniGameRank <= 0)
            {
                _activePlayer = player;
                break;
            }
        }
    }

    private void HandleInput()
    {
        if (_activePlayer == null) return;

        for (int keyIndex = 0; keyIndex < Keys.Length; keyIndex++)
        {
            if (!Input.GetKeyDown(Keys[keyIndex])) continue;
            _activePlayer.RPC_SubmitMiniGameKey(keyIndex);
            return;
        }
    }

    private void RefreshSequenceUi()
    {
        int slot = _activePlayer != null ? _activePlayer.SlotIndex : -1;
        int progress = _activePlayer != null ? _activePlayer.MiniGameProgress : -1;
        GamePhase phase = _session.Phase;
        if (_shownSlot == slot && _shownProgress == progress && _shownPhase == phase) return;

        bool needsFullRefresh = _shownSlot != slot || _shownPhase != GamePhase.MiniGame;
        _shownSlot = slot;
        _shownProgress = progress;
        _shownPhase = phase;

        if (_activePlayer == null || phase != GamePhase.MiniGame)
        {
            _view.ClearExternalView();
            return;
        }

        if (needsFullRefresh)
            _view.ConfigureExternalView(progress, index => GetExpectedKey(slot, index));
        else
            _view.SyncExternalProgress(progress, index => GetExpectedKey(slot, index));
    }

    private KeyCode GetExpectedKey(int slot, int progress)
    {
        int keyIndex = _session.GetExpectedMiniGameKey(slot, progress);
        return Keys[keyIndex];
    }

    private void RefreshPlayerVisuals()
    {
        float center = (_players.Count - 1) * 0.5f;
        for (int i = 0; i < _players.Count; i++)
        {
            NetworkPlayer networkPlayer = _players[i];
            if (!_visuals.TryGetValue(networkPlayer.SlotIndex, out Transform visual)) continue;

            Vector3 laneStart = _startPosition +
                Vector3.forward * ((i - center) * LaneSpacing);
            _view.PlacePlayerAtProgress(
                visual,
                laneStart,
                networkPlayer.MiniGameProgress);
        }
    }

    private void OnGUI()
    {
        if (_session == null) return;

        GUILayout.BeginArea(new Rect(20f, 20f, 430f, 260f), GUI.skin.box);
        GUILayout.Label("KEYWORD NETWORK RACE");

        if (_session.Phase == GamePhase.MiniGame)
            GUILayout.Label($"남은 시간: {_session.MiniGameSecondsRemaining:0.0}초");
        else if (_session.Phase == GamePhase.ShowingMiniGameResult)
            GUILayout.Label("미니게임 종료 - 보드로 돌아갑니다.");
        else
            GUILayout.Label("미니게임 준비 중...");

        if (_activePlayer != null && _session.Phase == GamePhase.MiniGame)
        {
            string devText = CountOwnedPlayers() > 1 ? " (1~4로 조작 슬롯 변경)" : string.Empty;
            GUILayout.Label($"조작: Slot {_activePlayer.SlotIndex}{devText}");
            GUILayout.Label("화면에 표시된 WASD를 순서대로 누르세요.");
        }

        GUILayout.Space(8f);
        foreach (NetworkPlayer player in _players)
        {
            string rank = player.MiniGameRank > 0 ? $"{player.MiniGameRank}등" : "진행 중";
            GUILayout.Label(
                $"Slot {player.SlotIndex}  {player.MiniGameProgress}/{GameSession.MiniGameTargetCount}  {rank}");
        }

        GUILayout.EndArea();
    }

    private int CountOwnedPlayers()
    {
        int count = 0;
        foreach (NetworkPlayer player in _players)
            if (player != null && player.HasInputAuthority) count++;
        return count;
    }
}

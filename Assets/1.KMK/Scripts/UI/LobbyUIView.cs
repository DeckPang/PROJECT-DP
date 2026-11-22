using Fusion;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 로비 UI 뷰. LobbyController/LobbyState를 구독해 화면을 그립니다.
/// 입력은 LobbyController에 직접 호출, 출력은 SlotsChanged 이벤트 구독.
/// </summary>
public class LobbyUIView : MonoBehaviour
{
    [SerializeField] private LobbyController controller;

    [Header("패널")]
    [SerializeField] private GameObject initialPanel;
    [SerializeField] private GameObject createRoomPanel;
    [SerializeField] private GameObject lobbyRoomPanel;

    [Header("InitialPanel")]
    [SerializeField] private Button          showCreateRoomButton;
    [SerializeField] private Button          joinButton;
    [SerializeField] private TextMeshProUGUI initialStatusText;

    [Header("CreateRoomPanel")]
    [SerializeField] private TMP_InputField  roomNameInput;
    [SerializeField] private Button          createRoomButton;
    [SerializeField] private Button          backButton;

    [Header("LobbyRoomPanel")]
    [SerializeField] private TextMeshProUGUI  roomNameText;    // 방 이름 표시
    [SerializeField] private PlayerSlotView[] slotViews;       // 인스펙터에서 4개 연결
    [SerializeField] private Button           startButton;
    [SerializeField] private Button           readyButton;
    [SerializeField] private TextMeshProUGUI  readyButtonText;
    [SerializeField] private Button           exitButton;
    [SerializeField] private TextMeshProUGUI  playerCountText;

    private LobbyState _state;
    private bool       _joinMode;   // 방 이름 패널이 "참가" 용도로 열렸는가
    private bool       _leaving;    // 내가 직접 나가는 중인가

    // ── 생명주기 ────────────────────────────────────────────────────

    private void Start()
    {
        showCreateRoomButton.onClick.AddListener(OnClickShowCreateRoom);
        joinButton          .onClick.AddListener(OnClickJoin);
        createRoomButton    .onClick.AddListener(OnClickCreateRoom);
        backButton          .onClick.AddListener(OnClickBack);
        startButton         .onClick.AddListener(OnClickStart);
        readyButton         .onClick.AddListener(OnClickReady);
        exitButton          .onClick.AddListener(OnClickExit);

        controller.LobbyStateReady    += OnLobbyStateReady;
        controller.LobbyDisconnected  += OnDisconnected;

        ShowInitialPanel();
    }

    private void OnDestroy()
    {
        if (controller != null)
        {
            controller.LobbyStateReady   -= OnLobbyStateReady;
            controller.LobbyDisconnected -= OnDisconnected;
        }
        UnbindState();
    }

    // ── 상태 구독 ──────────────────────────────────────────────────

    private void OnLobbyStateReady(LobbyState state)
    {
        UnbindState();
        _state = state;
        _state.SlotsChanged += RefreshSlots;
        RefreshSlots();
    }

    private void UnbindState()
    {
        if (_state == null) return;
        _state.SlotsChanged -= RefreshSlots;
        _state = null;
    }

    // ── UI 갱신 ────────────────────────────────────────────────────

    private void RefreshSlots()
    {
        if (_state == null) return;

        int mySlot = controller.GetMySlot();   // 내 슬롯 번호 미리 계산
        int occupied = 0;
        for (int i = 0; i < slotViews.Length && i < LobbyState.MaxSlots; i++)
        {
            var s = _state.Slots[i];
            if (s.Occupied)
            {
                slotViews[i].SetOccupied(s.Name.ToString(), s.Ready, isHost: i == 0, isMe: i == mySlot);
                occupied++;
            }
            else
            {
                slotViews[i].SetEmpty();
            }
        }

        if (playerCountText != null)
            playerCountText.text = $"{occupied} / {LobbyState.MaxSlots}";

        if (mySlot > 0 && readyButtonText != null)
        {
            bool myReady = _state.Slots[mySlot].Ready;
            readyButtonText.text = myReady ? "준비 취소" : "준비";
        }

        if (controller.IsHost && startButton != null)
            startButton.interactable = _state.CanStart();
    }

    // ── 버튼 핸들러 ────────────────────────────────────────────────

    // 방 이름 입력 패널은 "방 만들기"와 "참가하기"가 함께 씁니다.
    // (참가도 방 이름을 받아야 호스트가 지은 이름의 방에 들어갈 수 있음. 둘 다 비우면 기본 방.)
    private void OnClickShowCreateRoom() => ShowRoomNamePanel(joinMode: false);
    private void OnClickJoin()           => ShowRoomNamePanel(joinMode: true);

    private void ShowRoomNamePanel(bool joinMode)
    {
        _joinMode = joinMode;

        initialPanel   .SetActive(false);
        createRoomPanel.SetActive(true);

        var label = createRoomButton.GetComponentInChildren<TMP_Text>(true);
        if (label != null) label.text = joinMode ? "참가하기" : "방 생성";
    }

    private void OnClickBack()
    {
        createRoomPanel.SetActive(false);
        initialPanel   .SetActive(true);
    }

    /// <summary>방 이름 확정 버튼 — 모드에 따라 방 생성 또는 참가.</summary>
    private async void OnClickCreateRoom()
    {
        string room = roomNameInput != null ? roomNameInput.text.Trim() : "";
        bool   join = _joinMode;

        // 상태 문구는 InitialPanel에 있으므로, 연결하는 동안은 그 패널로 돌아가 진행 상황을 보여줌
        ShowInitialPanel();
        showCreateRoomButton.interactable = false;
        joinButton          .interactable = false;
        SetInitialStatus(join ? "참가 중..." : "방 생성 중...");

        var result = join ? await controller.Join(room) : await controller.Host(room);
        if (this == null) return;   // 연결 도중 씬이 바뀐 경우

        showCreateRoomButton.interactable = true;
        joinButton          .interactable = true;

        if (result.Ok)
            ShowLobbyRoomPanel();
        else
            SetInitialStatus($"{(join ? "참가" : "방 생성")} 실패: {DescribeFailure(result.ShutdownReason)}");
    }

    private static string DescribeFailure(ShutdownReason reason)
    {
        switch (reason)
        {
            case ShutdownReason.GameNotFound:        return "해당 이름의 방이 없습니다.";
            case ShutdownReason.GameIsFull:          return "방이 가득 찼습니다.";
            case ShutdownReason.GameClosed:          return "이미 게임이 시작된 방입니다.";
            case ShutdownReason.GameIdAlreadyExists: return "같은 이름의 방이 이미 있습니다.";
            default:                                 return reason.ToString();
        }
    }

    private void OnClickReady() => controller.ToggleMyReady();
    private void OnClickStart() => controller.StartGame();

    private async void OnClickExit()
    {
        _leaving = true;
        exitButton.interactable = false;

        await controller.Leave();
        if (this == null) return;

        exitButton.interactable = true;
        _leaving = false;

        UnbindState();
        ShowInitialPanel();
    }

    // ── 패널 전환 ──────────────────────────────────────────────────

    private void ShowInitialPanel()
    {
        initialPanel   .SetActive(true);
        createRoomPanel.SetActive(false);
        lobbyRoomPanel .SetActive(false);

        joinButton      .interactable = true;
        createRoomButton.interactable = true;
        SetInitialStatus("");
        ResetAllSlots();
    }

    private void ShowLobbyRoomPanel()
    {
        initialPanel   .SetActive(false);
        createRoomPanel.SetActive(false);
        lobbyRoomPanel .SetActive(true);

        bool isHost = controller.IsHost;
        if (startButton != null) startButton.gameObject.SetActive(isHost);
        if (readyButton != null) readyButton.gameObject.SetActive(!isHost);
        if (startButton != null) startButton.interactable = false;

        if (roomNameText != null) roomNameText.text = controller.SessionName;
    }

    private void OnDisconnected()
    {
        UnbindState();
        ShowInitialPanel();
        if (!_leaving) SetInitialStatus("연결이 끊어졌습니다.");   // 직접 나간 경우엔 안내 불필요
    }

    // ── 유틸 ───────────────────────────────────────────────────────

    private void ResetAllSlots()
    {
        if (slotViews == null) return;
        foreach (var slot in slotViews) slot?.SetEmpty();
    }

    private void SetInitialStatus(string msg)
    {
        if (initialStatusText != null) initialStatusText.text = msg;
    }
}

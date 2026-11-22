using UnityEngine;
using UnityEngine.Serialization;
using UnityEngine.UI;

public sealed class TrophyController : MonoBehaviour
{
    [SerializeField] private float verticalOffset = 0.15f;
    [FormerlySerializedAs("trophyVisual")]
    [SerializeField] private GameObject trophyPrefab;
    [SerializeField] private GameObject choicePanel;
    [SerializeField] private Button yesButton;
    [SerializeField] private Button noButton;

    private Renderer[] _renderers;
    private GameObject _trophyVisual;
    private GameSession _session;
    private BoardManager _boardManager;
    private NetworkPlayer _activePlayer;
    private int _shownNodeId = int.MinValue;
    private bool _responseSent;

    private void Awake()
    {
        if (trophyPrefab == null || choicePanel == null || yesButton == null || noButton == null)
        {
            Debug.LogError("[TrophyController] 인스펙터 참조가 연결되지 않았습니다.");
            enabled = false;
            return;
        }

        _trophyVisual = Instantiate(trophyPrefab, transform);
        _trophyVisual.name = "Trophy";
        _renderers = _trophyVisual.GetComponentsInChildren<Renderer>(true);
        foreach (Collider trophyCollider in _trophyVisual.GetComponentsInChildren<Collider>(true))
            trophyCollider.enabled = false;

        yesButton.onClick.AddListener(OnClickYes);
        noButton.onClick.AddListener(OnClickNo);
        SetChoicePanelVisible(false);
        SetTrophyVisible(false);
    }

    private void OnDestroy()
    {
        if (yesButton != null) yesButton.onClick.RemoveListener(OnClickYes);
        if (noButton != null) noButton.onClick.RemoveListener(OnClickNo);
    }

    private void Update()
    {
        if (_session == null)
            _session = FindAnyObjectByType<GameSession>();
        if (_boardManager == null)
            _boardManager = FindAnyObjectByType<BoardManager>();

        RefreshTrophyPosition();
        RefreshPurchasePrompt();
        RefreshChoicePanel();
    }

    private void RefreshTrophyPosition()
    {
        if (_session == null ||
            _session.Object == null ||
            !_session.Object.IsValid ||
            _boardManager == null)
            return;

        int nodeId = _session.TrophyNodeId;
        if (_shownNodeId == nodeId) return;

        var node = _boardManager.GetNodeById(nodeId);
        if (node == null)
        {
            SetTrophyVisible(false);
            return;
        }

        _shownNodeId = nodeId;
        _trophyVisual.transform.position = node.transform.position + Vector3.up * verticalOffset;
        SetTrophyVisible(true);
    }

    private void RefreshPurchasePrompt()
    {
        if (_responseSent)
        {
            if (!IsNetworkPlayerValid(_activePlayer) || !_activePlayer.IsTrophyPurchasePending)
            {
                _responseSent = false;
                _activePlayer = null;
            }
            return;
        }

        if (IsNetworkPlayerValid(_activePlayer) &&
            _activePlayer.HasInputAuthority &&
            _activePlayer.IsTrophyPurchasePending)
            return;

        _activePlayer = null;
        foreach (NetworkPlayer player in FindObjectsByType<NetworkPlayer>(FindObjectsSortMode.None))
        {
            if (!IsNetworkPlayerValid(player) ||
                !player.HasInputAuthority ||
                !player.IsTrophyPurchasePending)
                continue;

            _activePlayer = player;
            break;
        }
    }

    private void RefreshChoicePanel()
    {
        bool shouldShow = _activePlayer != null && !_responseSent;
        SetChoicePanelVisible(shouldShow);

        yesButton.interactable = shouldShow && _activePlayer.Coins >= GameSession.TrophyPrice;
        noButton.interactable = shouldShow;
    }

    private void OnClickYes() => Respond(true);
    private void OnClickNo() => Respond(false);

    private void Respond(bool buy)
    {
        if (_activePlayer == null) return;
        _responseSent = true;
        SetChoicePanelVisible(false);
        _activePlayer.RPC_RespondTrophyPurchase(buy);
    }

    private void SetChoicePanelVisible(bool visible)
    {
        if (choicePanel.activeSelf != visible)
            choicePanel.SetActive(visible);
    }

    private void SetTrophyVisible(bool visible)
    {
        if (_renderers == null) return;
        foreach (Renderer renderer in _renderers)
            if (renderer != null) renderer.enabled = visible;
    }

    private static bool IsNetworkPlayerValid(NetworkPlayer player)
    {
        return player != null && player.Object != null && player.Object.IsValid;
    }
}

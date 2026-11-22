using System.Collections.Generic;
using TMPro;
using UnityEngine;

/// <summary>
/// CMK Survival 로직에 Fusion 입력과 상태만 연결합니다.
/// GameSession이 없는 단독 실행에서는 CMK 원본 코드가 그대로 동작합니다.
/// </summary>
[DefaultExecutionOrder(-200)]
public sealed class SurvivalMiniGameBridge : MonoBehaviour
{
    private const float InputSendInterval = 0.05f;
    private const float PlayerSpawnRadius = 2.5f;
    private static readonly int IsRunHash = Animator.StringToHash("IsRun");

    [SerializeField] private GameObject dogPrefab;

    private static readonly Color[] SlotColors =
    {
        Color.red, Color.blue, Color.green, Color.yellow,
    };

    private readonly List<NetworkPlayer> _players = new();
    private readonly Dictionary<int, GameObject> _visuals = new();
    private readonly Dictionary<int, Player_Move> _moves = new();
    private readonly Dictionary<int, Animator> _animators = new();
    private readonly Dictionary<Player_Move, int> _slotsByMove = new();
    private readonly Dictionary<int, ShieldSpawn> _shieldSpawns = new();
    private readonly Dictionary<int, ShieldSkill> _shieldSkills = new();
    private readonly Dictionary<ShieldSkill, int> _slotsByShield = new();
    private readonly Dictionary<int, int> _seenShieldRequests = new();
    private readonly Dictionary<int, Bullet> _bullets = new();
    private readonly Dictionary<int, Vector3> _pendingReflections = new();

    private GameSession _session;
    private Player_Move _playerTemplate;
    private SpawnerManager _sourceSpawner;
    private TMP_Text _timerText;
    private TMP_Text _gameOverText;
    private int _activeOwnedSlot = -1;
    private int _nextBulletId = 1;
    private float _nextInputSend;

    private void Awake()
    {
        _session = FindAnyObjectByType<GameSession>();
        if (_session == null)
        {
            enabled = false;
            return;
        }

        _playerTemplate = FindAnyObjectByType<Player_Move>();
        _sourceSpawner = FindAnyObjectByType<SpawnerManager>();
        if (_playerTemplate == null || _sourceSpawner == null || dogPrefab == null)
        {
            Debug.LogError("[SurvivalMiniGameBridge] Player, SpawnerManager 또는 Dog 프리팹 참조가 없습니다.");
            enabled = false;
            return;
        }

        ConfigureOriginalManagers();
    }

    private void Start()
    {
        if (!enabled) return;

        _session.SurvivalSpawnerSpawned += OnNetworkSpawnerSpawned;
        _session.SurvivalBulletReflected += OnNetworkBulletReflected;
        if (_session.HasStateAuthority)
            _sourceSpawner.SpawnerCreated += OnHostSpawnerCreated;

        RefreshPlayers();
        BuildPlayerVisuals();

        if (_session.HasStateAuthority)
            _session.BeginSurvivalMiniGameRound();
    }

    private void OnDestroy()
    {
        if (_session != null)
        {
            _session.SurvivalSpawnerSpawned -= OnNetworkSpawnerSpawned;
            _session.SurvivalBulletReflected -= OnNetworkBulletReflected;
        }
        if (_sourceSpawner != null)
            _sourceSpawner.SpawnerCreated -= OnHostSpawnerCreated;

        foreach (Player_Move move in _moves.Values)
            if (move != null) move.Hit -= OnPlayerHit;
        foreach (ShieldSkill skill in _shieldSkills.Values)
            if (skill != null) skill.BulletReflected -= OnBulletReflectedByShield;
    }

    private void Update()
    {
        if (_session == null) return;

        RemoveDestroyedBullets();
        RefreshRemoteVisuals();
        RefreshClientShieldViews();
        RefreshUi();

        if (_session.Phase != GamePhase.MiniGame) return;

        SelectActiveOwnedPlayer();
        SendLocalInput();

        if (_session.HasStateAuthority)
            ApplyHostInputs();
    }

    private void LateUpdate()
    {
        if (_session == null || !_session.HasStateAuthority ||
            _session.Phase != GamePhase.MiniGame) return;

        foreach (NetworkPlayer player in _players)
        {
            if (player == null || player.MiniGameRank > 0) continue;
            if (_visuals.TryGetValue(player.SlotIndex, out GameObject visual))
                player.SetSurvivalPosition(visual.transform.position);
        }
    }

    private void ConfigureOriginalManagers()
    {
        bool isHost = _session.HasStateAuthority;
        foreach (GameTimer timer in FindObjectsByType<GameTimer>(FindObjectsSortMode.None))
            timer.enabled = isHost;
        foreach (SpawnerManager spawner in FindObjectsByType<SpawnerManager>(FindObjectsSortMode.None))
            spawner.enabled = isHost;
        foreach (GameOverManager gameOver in FindObjectsByType<GameOverManager>(FindObjectsSortMode.None))
        {
            gameOver.enabled = false;
            if (gameOver.gameOverText == null) continue;
            _gameOverText = gameOver.gameOverText;
            _gameOverText.gameObject.SetActive(false);
        }
        foreach (timeUI timerUi in FindObjectsByType<timeUI>(FindObjectsSortMode.None))
        {
            timerUi.enabled = false;
            if (timerUi.text != null) _timerText = timerUi.text;
        }
    }

    private void RefreshPlayers()
    {
        _players.Clear();
        _players.AddRange(FindObjectsByType<NetworkPlayer>(FindObjectsSortMode.None));
        _players.Sort((a, b) => a.SlotIndex.CompareTo(b.SlotIndex));
    }

    private void BuildPlayerVisuals()
    {
        Vector3 center = _sourceSpawner.transform.position;
        var spawnedVisuals = new List<GameObject> { _playerTemplate.gameObject };
        for (int i = 1; i < _players.Count; i++)
            spawnedVisuals.Add(Instantiate(_playerTemplate.gameObject));

        for (int i = 0; i < _players.Count; i++)
        {
            NetworkPlayer player = _players[i];
            GameObject visual = spawnedVisuals[i];
            visual.name = $"SurvivalPlayer_Slot{player.SlotIndex}";
            visual.SetActive(true);

            float angle = _players.Count > 0 ? Mathf.PI * 2f * i / _players.Count : 0f;
            Vector3 start = center + new Vector3(
                Mathf.Cos(angle) * PlayerSpawnRadius,
                _playerTemplate.transform.position.y - center.y,
                Mathf.Sin(angle) * PlayerSpawnRadius);
            visual.transform.position = start;

            Player_Move move = visual.GetComponent<Player_Move>();
            if (move != null)
            {
                move.SetExternalControl(true);
                move.enabled = _session.HasStateAuthority;
                move.Hit += OnPlayerHit;
                _moves[player.SlotIndex] = move;
                _slotsByMove[move] = player.SlotIndex;
            }

            ShieldSpawn shieldSpawn = visual.GetComponent<ShieldSpawn>();
            if (shieldSpawn != null)
            {
                shieldSpawn.SetExternalControl(true);
                shieldSpawn.enabled = _session.HasStateAuthority;
                if (shieldSpawn.shield_obj != null) shieldSpawn.shield_obj.SetActive(false);
                _shieldSpawns[player.SlotIndex] = shieldSpawn;
            }

            ShieldSkill shieldSkill = visual.GetComponentInChildren<ShieldSkill>(true);
            if (shieldSkill != null)
            {
                shieldSkill.SetExternalControl(true);
                shieldSkill.enabled = _session.HasStateAuthority;
                shieldSkill.BulletReflected += OnBulletReflectedByShield;
                _shieldSkills[player.SlotIndex] = shieldSkill;
                _slotsByShield[shieldSkill] = player.SlotIndex;
            }

            Rigidbody body = visual.GetComponent<Rigidbody>();
            if (body != null)
            {
                body.isKinematic = !_session.HasStateAuthority;
                body.detectCollisions = _session.HasStateAuthority;
            }

            foreach (Collider collider in visual.GetComponentsInChildren<Collider>(true))
                collider.enabled = _session.HasStateAuthority;

            AttachDogVisual(visual, player.SlotIndex);

            _seenShieldRequests[player.SlotIndex] = player.SurvivalShieldRequestSequence;
            if (_session.HasStateAuthority) player.SetSurvivalPosition(start);
            _visuals[player.SlotIndex] = visual;
        }
    }

    private void SelectActiveOwnedPlayer()
    {
        for (int i = 0; i < _players.Count && i < 4; i++)
        {
            if (!Input.GetKeyDown((KeyCode)((int)KeyCode.Alpha1 + i))) continue;
            NetworkPlayer selected = _players[i];
            if (selected.HasInputAuthority && selected.MiniGameRank <= 0)
                _activeOwnedSlot = selected.SlotIndex;
        }

        NetworkPlayer active = FindPlayer(_activeOwnedSlot);
        if (active != null && active.HasInputAuthority && active.MiniGameRank <= 0) return;

        _activeOwnedSlot = -1;
        foreach (NetworkPlayer player in _players)
        {
            if (player == null || !player.HasInputAuthority || player.MiniGameRank > 0) continue;
            _activeOwnedSlot = player.SlotIndex;
            break;
        }
    }

    private void SendLocalInput()
    {
        NetworkPlayer player = FindPlayer(_activeOwnedSlot);
        if (player == null) return;

        Vector2 movement = new(
            Input.GetAxisRaw("Horizontal"),
            Input.GetAxisRaw("Vertical"));
        Vector3 aim = GetMouseWorldPoint(player.SurvivalPosition.y);

        if (Time.time >= _nextInputSend)
        {
            _nextInputSend = Time.time + InputSendInterval;
            player.RPC_SubmitSurvivalInput(movement, aim);
        }

        if (Input.GetMouseButtonDown(0))
            player.RPC_ActivateSurvivalShield(aim);
    }

    private void ApplyHostInputs()
    {
        foreach (NetworkPlayer player in _players)
        {
            if (player == null || player.MiniGameRank > 0) continue;

            if (_moves.TryGetValue(player.SlotIndex, out Player_Move move))
                move.SetExternalInput(player.SurvivalMoveInput, player.SurvivalAim);
            if (_shieldSkills.TryGetValue(player.SlotIndex, out ShieldSkill shieldSkill))
                shieldSkill.SetExternalAim(player.SurvivalAim);

            int seen = _seenShieldRequests[player.SlotIndex];
            if (seen == player.SurvivalShieldRequestSequence) continue;
            _seenShieldRequests[player.SlotIndex] = player.SurvivalShieldRequestSequence;

            if (_shieldSpawns.TryGetValue(player.SlotIndex, out ShieldSpawn shieldSpawn) &&
                shieldSpawn.TryActivate())
            {
                player.StartSurvivalShield(shieldSpawn.data.Duration);
            }
        }
    }

    private void OnPlayerHit(Player_Move move, Bullet bullet)
    {
        if (!_session.HasStateAuthority || _session.Phase != GamePhase.MiniGame) return;
        if (!_slotsByMove.TryGetValue(move, out int slot)) return;

        NetworkPlayer player = FindPlayer(slot);
        if (player != null) _session.RegisterSurvivalElimination(player);
    }

    private void OnHostSpawnerCreated(GameObject spawnerObject)
    {
        if (!_session.HasStateAuthority || spawnerObject == null) return;

        int bulletId = _nextBulletId++;
        ConfigureBulletSpawner(spawnerObject, bulletId);
        _session.BroadcastSurvivalSpawner(bulletId, spawnerObject.transform.position);
    }

    private void OnNetworkSpawnerSpawned(int bulletId, Vector3 position)
    {
        if (_session.HasStateAuthority) return;

        GameObject spawnerObject = Instantiate(
            _sourceSpawner.spawnerPrefab,
            position,
            Quaternion.identity);
        ConfigureBulletSpawner(spawnerObject, bulletId);
    }

    private void ConfigureBulletSpawner(GameObject spawnerObject, int bulletId)
    {
        BulletSpawner bulletSpawner = spawnerObject.GetComponent<BulletSpawner>();
        if (bulletSpawner == null) return;

        bulletSpawner.SetSyncId(bulletId);
        bulletSpawner.BulletCreated += OnBulletCreated;
    }

    private void OnBulletCreated(Bullet bullet)
    {
        if (bullet == null || bullet.SyncId < 0) return;
        _bullets[bullet.SyncId] = bullet;

        if (!_pendingReflections.TryGetValue(bullet.SyncId, out Vector3 direction)) return;
        bullet.Reflect(direction);
        _pendingReflections.Remove(bullet.SyncId);
    }

    private void OnBulletReflectedByShield(ShieldSkill shield, Bullet bullet, Vector3 direction)
    {
        if (!_session.HasStateAuthority || bullet == null || bullet.SyncId < 0) return;
        if (!_slotsByShield.ContainsKey(shield)) return;
        _session.BroadcastSurvivalBulletReflection(bullet.SyncId, direction);
    }

    private void OnNetworkBulletReflected(int bulletId, Vector3 direction)
    {
        if (_bullets.TryGetValue(bulletId, out Bullet bullet) && bullet != null)
            bullet.Reflect(direction);
        else
            _pendingReflections[bulletId] = direction;
    }

    private void RemoveDestroyedBullets()
    {
        var missing = new List<int>();
        foreach (var pair in _bullets)
            if (pair.Value == null) missing.Add(pair.Key);
        foreach (int bulletId in missing)
            _bullets.Remove(bulletId);
    }

    private void RefreshRemoteVisuals()
    {
        foreach (NetworkPlayer player in _players)
        {
            if (!_visuals.TryGetValue(player.SlotIndex, out GameObject visual)) continue;
            bool alive = player.MiniGameRank <= 0;
            if (_animators.TryGetValue(player.SlotIndex, out Animator animator))
                animator.SetBool(IsRunHash, alive && player.SurvivalMoveInput.sqrMagnitude > 0.001f);
            if (visual.activeSelf != alive) visual.SetActive(alive);
            if (!alive || _session.HasStateAuthority) continue;

            if (_moves.TryGetValue(player.SlotIndex, out Player_Move move))
            {
                float lerp = Mathf.Clamp01(Time.deltaTime * 15f);
                move.ApplyExternalPose(player.SurvivalPosition, player.SurvivalAim, lerp);
            }
        }
    }

    private void RefreshClientShieldViews()
    {
        if (_session.HasStateAuthority) return;

        foreach (NetworkPlayer player in _players)
        {
            if (!_shieldSpawns.TryGetValue(player.SlotIndex, out ShieldSpawn shieldSpawn) ||
                shieldSpawn.shield_obj == null) continue;

            bool active = player.MiniGameRank <= 0 && player.IsSurvivalShieldActive;
            if (shieldSpawn.shield_obj.activeSelf != active)
                shieldSpawn.shield_obj.SetActive(active);
        }
    }

    private void RefreshUi()
    {
        if (_timerText != null)
            _timerText.text = _session.MiniGameSecondsRemaining.ToString("F1");

        if (_gameOverText == null) return;
        bool finished = _session.Phase == GamePhase.ShowingMiniGameResult;
        if (_gameOverText.gameObject.activeSelf != finished)
            _gameOverText.gameObject.SetActive(finished);
        if (!finished) return;

        NetworkPlayer localPlayer = FindPlayer(_activeOwnedSlot);
        if (localPlayer == null || !localPlayer.HasInputAuthority)
        {
            foreach (NetworkPlayer player in _players)
            {
                if (player == null || !player.HasInputAuthority) continue;
                localPlayer = player;
                break;
            }
        }

        if (localPlayer == null)
            _gameOverText.text = "RESULT";
        else if (localPlayer.MiniGameRank == 1)
            _gameOverText.text = "YOU WIN!\nRANK 1";
        else
            _gameOverText.text = $"YOU LOSE\nRANK {localPlayer.MiniGameRank}";
    }

    private NetworkPlayer FindPlayer(int slot)
    {
        foreach (NetworkPlayer player in _players)
            if (player != null && player.SlotIndex == slot) return player;
        return null;
    }

    private static Vector3 GetMouseWorldPoint(float y)
    {
        Camera camera = Camera.main;
        if (camera == null) return Vector3.forward;

        Ray ray = camera.ScreenPointToRay(Input.mousePosition);
        Plane plane = new(Vector3.up, new Vector3(0f, y, 0f));
        return plane.Raycast(ray, out float distance)
            ? ray.GetPoint(distance)
            : ray.GetPoint(30f);
    }

    private static void Tint(GameObject visual, int slot)
    {
        Color color = SlotColors[slot % SlotColors.Length];
        foreach (Renderer renderer in visual.GetComponentsInChildren<Renderer>(true))
        {
            var properties = new MaterialPropertyBlock();
            renderer.GetPropertyBlock(properties);
            properties.SetColor("_BaseColor", color);
            properties.SetColor("_Color", color);
            renderer.SetPropertyBlock(properties);
        }
    }

    private void AttachDogVisual(GameObject visual, int slot)
    {
        MeshRenderer originalRenderer = visual.GetComponent<MeshRenderer>();
        if (originalRenderer != null)
            originalRenderer.enabled = false;

        GameObject dog = Instantiate(dogPrefab, visual.transform);
        dog.name = "Dog";
        dog.transform.localPosition = new Vector3(0f, -0.21f, 0f);
        dog.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);
        dog.transform.localScale = Vector3.one * 0.5f;
        Tint(dog, slot);

        foreach (Collider collider in dog.GetComponentsInChildren<Collider>(true))
            collider.enabled = false;

        Animator animator = dog.GetComponentInChildren<Animator>(true);
        if (animator == null) return;

        animator.SetBool(IsRunHash, false);
        _animators[slot] = animator;
    }

    private void OnGUI()
    {
        if (_session == null) return;

        GUILayout.BeginArea(new Rect(20f, 20f, 390f, 110f), GUI.skin.box);
        GUILayout.Label($"SURVIVAL NETWORK - {_session.MiniGameSecondsRemaining:0.0}s");
        GUILayout.Label($"조작 슬롯: {_activeOwnedSlot} (직접 테스트는 1~4로 변경)");
        GUILayout.Label("WASD 이동 / 마우스 조준 / 좌클릭 방어막");
        GUILayout.EndArea();
    }
}

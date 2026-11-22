using System;
using System.Collections.Generic;
using UnityEngine;
using TMPro;
using Random = UnityEngine.Random;

public class KeyWord : MonoBehaviour
{
    [SerializeField]
    private KeyWordSettings setting;

    [Header("Player")]
    public Transform player;            // Player 위치

    [Header("UI")]
    public GameObject KeyWordPrefabs;   // 화면에 나타날 단어 UI
    public Transform uiDistance;        // 기준 위치

    public int CurrentCount = 0;
    private int index = 0;

    Queue<KeyCode> keyQueue = new Queue<KeyCode>();
    Queue<GameObject> uiQueue = new Queue<GameObject>();
    KeyCode[] keys = { KeyCode.W, KeyCode.A, KeyCode.S, KeyCode.D };
    private bool externalControl;

    public KeyWordSettings Settings => setting;

    public void SetExternalControl(bool value)
    {
        externalControl = value;
        if (value) ClearExternalView();
    }

    public void ConfigureExternalView(int progress, Func<int, KeyCode> keyProvider)
    {
        ClearExternalView();
        if (setting == null || keyProvider == null) return;

        CurrentCount = Mathf.Clamp(progress, 0, setting.TotalCount);
        index = CurrentCount;
        int visibleCount = Mathf.Min(setting.StartCount, setting.TotalCount - CurrentCount);
        for (int i = 0; i < visibleCount; i++)
            AddKey(keyProvider(CurrentCount + i));
    }

    public void SyncExternalProgress(int progress, Func<int, KeyCode> keyProvider)
    {
        if (!externalControl || setting == null || keyProvider == null) return;
        if (progress < CurrentCount || progress > CurrentCount + 1)
        {
            ConfigureExternalView(progress, keyProvider);
            return;
        }

        while (CurrentCount < progress)
        {
            if (keyQueue.Count > 0) RemoveKey();
            CurrentCount++;

            int nextIndex = CurrentCount + setting.StartCount - 1;
            if (nextIndex < setting.TotalCount)
                AddKey(keyProvider(nextIndex));
        }
    }

    public void ClearExternalView()
    {
        keyQueue.Clear();
        while (uiQueue.Count > 0)
        {
            GameObject item = uiQueue.Dequeue();
            if (item != null) Destroy(item);
        }
        CurrentCount = 0;
        index = 0;
    }

    public void PlacePlayerAtProgress(Transform target, Vector3 startPosition, int progress)
    {
        if (target == null || setting == null) return;
        target.position = startPosition + Vector3.right * (progress * setting.moveDistance);
    }

    // Start is called once before the first execution of Update after the MonoBehaviour is created
    void Start()
    {
        if (externalControl) return;

        for (int i = 0; i < setting.StartCount; i++)
        {
            AddKey();
        }
    }

    // Update is called once per frame
    void Update()
    {
        if (externalControl) return;
        if (keyQueue.Count == 0) return;

        if (Input.GetKeyDown(keyQueue.Peek()))
        {
            RemoveKey();
            MoveForward();

            CurrentCount++;
            if (CurrentCount + setting.StartCount <= setting.TotalCount)
            {
                AddKey();
            }
            else if (CurrentCount >= setting.TotalCount)
            {
                Debug.Log("Win");
            }
        }
    }

    void AddKey() // 뒤에 붙일 Key
    {
        KeyCode new_key = keys[Random.Range(0, keys.Length)]; // WASD 중 랜덤하게 저장
        AddKey(new_key);
    }

    void AddKey(KeyCode new_key)
    {
        keyQueue.Enqueue(new_key); // 그 값을 뒤에 붙임

        GameObject obj = Instantiate(KeyWordPrefabs); // UI Prefab을 생성
        obj.transform.SetParent(uiDistance, false);
        obj.GetComponent<TMP_Text>().text = new_key.ToString();
        obj.GetComponent<RectTransform>().anchoredPosition = new Vector2(index * setting.Spacing, 0);

        index++;
        uiQueue.Enqueue(obj); // 생성한 UI도 뒤에 붙임
    }

    void RemoveKey() // Player가 맞춘 KeyWord를 제거
    {
        keyQueue.Dequeue(); // 앞에 단어 제거

        GameObject obj = uiQueue.Dequeue();
        Destroy(obj); // UI도 제거
    }

    void MoveForward()
    {
        player.position += Vector3.right * setting.moveDistance;
    }
}

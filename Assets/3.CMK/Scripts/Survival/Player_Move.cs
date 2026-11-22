using System;
using UnityEngine;

public class Player_Move : MonoBehaviour
{
    public PlayerData data;

    private bool gameOver;
    private Rigidbody rb;
    private bool externalControl;
    private Vector2 externalMoveInput;
    private Vector3 externalLookTarget;

    public event Action<Player_Move, Bullet> Hit;

    public void SetExternalControl(bool value)
    {
        externalControl = value;
    }

    public void SetExternalInput(Vector2 moveInput, Vector3 lookTarget)
    {
        externalMoveInput = Vector2.ClampMagnitude(moveInput, 1f);
        externalLookTarget = lookTarget;
    }

    public void ApplyExternalPose(Vector3 position, Vector3 lookTarget, float positionLerp)
    {
        transform.position = Vector3.Lerp(transform.position, position, positionLerp);
        externalLookTarget = lookTarget;
        Look();
    }

    void Start()
    {
        gameOver = false;
        rb = GetComponent<Rigidbody>();
        PlayerLifeManager.Instance.RegisterPlayer(gameObject);
    }

    void Update()
    {
        if (gameOver != true)
        {
            Move();
            Look();
        }
    }

    private void OnCollisionEnter(Collision collision)
    {
        Bullet bullet = collision.collider.GetComponent<Bullet>();
        if (bullet != null && !gameOver)
        {
            gameOver = true;

            Vector3 dir = (transform.position - collision.transform.position).normalized;
            dir.y = data.knockbackUpForce;

            rb.AddForce(dir * data.knockbackForce, ForceMode.Impulse);

            PlayerLifeManager.Instance.OnPlayerDied(gameObject);
            Hit?.Invoke(this, bullet);
            // 여기에 게임 오버 이벤트(UI 표시 등)를 추가하면 좋습니다.
            Debug.Log("Game Over!");
        }
    }

    void Move()
    {
        float h = externalControl ? externalMoveInput.x : Input.GetAxis("Horizontal");
        float v = externalControl ? externalMoveInput.y : Input.GetAxis("Vertical");

        Vector3 pos = transform.position; // 현재 위치

        if (pos.magnitude > data.moveRange) // 원점으로부터 moveRange를 넘었을 때
        {
            transform.position = pos.normalized * data.moveRange;
        }

        // 월드 좌표 기준 이동
        Vector3 move = new Vector3(h, 0, v);

        rb.MovePosition(rb.position + move * data.speed * Time.deltaTime);
    }

    void Look()
    {
        Vector3 target;
        if (externalControl)
        {
            target = externalLookTarget;
        }
        else
        {
            Ray ray = Camera.main.ScreenPointToRay(Input.mousePosition);
            if (!Physics.Raycast(ray, out RaycastHit hit)) return;
            target = hit.point;
        }

        Vector3 direction = target - transform.position;
        direction.y = 0f;

        // 너무 가까우면 회전 안함
        if (direction.sqrMagnitude < data.stopDistance * data.stopDistance)
            return;

        Quaternion targetRot = Quaternion.LookRotation(direction);

        // 부드럽게 회전
        transform.rotation = Quaternion.Lerp(
            transform.rotation,
            targetRot,
            data.rotateSpeed * Time.deltaTime
        );
    }
}

using System;
using UnityEngine;

public class ShieldSkill : MonoBehaviour
{
    private bool externalControl;
    private Vector3 externalAim;

    public event Action<ShieldSkill, Bullet, Vector3> BulletReflected;

    public void SetExternalControl(bool value)
    {
        externalControl = value;
    }

    public void SetExternalAim(Vector3 aim)
    {
        externalAim = aim;
    }

    void OnTriggerEnter(Collider col)
    {
        if (col.CompareTag("Bullet"))
        {
            Bullet bullet = col.GetComponent<Bullet>();

            if (bullet != null)
            {
                Vector3 targetPoint;
                if (externalControl)
                {
                    targetPoint = externalAim;
                }
                else
                {
                    // 마우스 위치 Ray 생성
                    Ray ray = Camera.main.ScreenPointToRay(Input.mousePosition);
                    if (Physics.Raycast(ray, out RaycastHit hit))
                        targetPoint = hit.point;
                    else
                        targetPoint = ray.origin + ray.direction * 100f;
                }

                // 쉴드 → 마우스 위치 방향 계산
                Vector3 dir = (targetPoint - transform.position).normalized;

                bullet.Reflect(dir);
                BulletReflected?.Invoke(this, bullet, dir);
            }
        }
    }
}

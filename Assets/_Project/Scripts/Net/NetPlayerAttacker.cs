using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Civilization.Net
{
    public sealed class NetPlayerAttacker : NetworkBehaviour
    {
        private const int Damage = 10;
        private const float AttackRange = 3f;
        private const float AttackCooldownSeconds = 0.5f;

        private float _nextAttackTime;

        private void Update()
        {
            if (!IsOwner)
            {
                return;
            }

            if (Keyboard.current != null && Keyboard.current.fKey.wasPressedThisFrame)
            {
                RequestAttackRpc();
            }
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        private void RequestAttackRpc()
        {
            if (!IsServer || Time.time < _nextAttackTime)
            {
                return;
            }

            NetMonster nearest = FindNearestLivingMonster();
            if (nearest == null)
            {
                return;
            }

            _nextAttackTime = Time.time + AttackCooldownSeconds;
            nearest.TakeDamage(Damage);
        }

        private NetMonster FindNearestLivingMonster()
        {
            NetMonster nearest = null;
            float nearestSqrDistance = AttackRange * AttackRange;
            Vector3 origin = transform.position;

            NetMonster[] monsters = FindObjectsByType<NetMonster>(
                FindObjectsInactive.Exclude,
                FindObjectsSortMode.None);

            for (int i = 0; i < monsters.Length; i++)
            {
                NetMonster monster = monsters[i];
                if (monster == null || !monster.IsSpawned || monster.Hp.Value <= 0)
                {
                    continue;
                }

                float sqrDistance = (monster.transform.position - origin).sqrMagnitude;
                if (sqrDistance > nearestSqrDistance)
                {
                    continue;
                }

                nearest = monster;
                nearestSqrDistance = sqrDistance;
            }

            return nearest;
        }
    }
}

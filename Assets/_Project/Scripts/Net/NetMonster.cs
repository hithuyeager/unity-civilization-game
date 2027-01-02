using System.Collections;
using Unity.Netcode;
using UnityEngine;

namespace Civilization.Net
{
    public sealed class NetMonster : NetworkBehaviour
    {
        private const int MaxHp = 50;
        private const float MoveSpeed = 2f;
        private const float StopDistance = 1.5f;
        private const float RespawnDelaySeconds = 5f;

        public NetworkVariable<int> Hp = new NetworkVariable<int>(
            MaxHp,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        private Renderer[] _renderers = new Renderer[0];
        private Collider[] _colliders = new Collider[0];
        private bool _presentationCached;
        private Coroutine _respawnCoroutine;

        private void Awake()
        {
            CachePresentation();
        }

        public override void OnNetworkSpawn()
        {
            Hp.OnValueChanged += HandleHpChanged;
            ApplyVisibility(Hp.Value > 0);
        }

        public override void OnNetworkDespawn()
        {
            Hp.OnValueChanged -= HandleHpChanged;

            if (_respawnCoroutine != null)
            {
                StopCoroutine(_respawnCoroutine);
                _respawnCoroutine = null;
            }
        }

        private void Update()
        {
            if (!IsServer || Hp.Value <= 0)
            {
                return;
            }

            Transform nearestPlayer = FindNearestPlayerTransform();
            if (nearestPlayer == null)
            {
                return;
            }

            Vector3 position = transform.position;
            Vector3 target = nearestPlayer.position;
            target.y = position.y;

            Vector3 delta = target - position;
            float distance = delta.magnitude;
            if (distance <= StopDistance)
            {
                return;
            }

            float step = Mathf.Min(MoveSpeed * Time.deltaTime, distance - StopDistance);
            transform.position = position + (delta / distance) * step;
        }

        public void TakeDamage(int amount)
        {
            if (!IsServer || amount <= 0 || Hp.Value <= 0)
            {
                return;
            }

            Hp.Value = Mathf.Max(0, Hp.Value - amount);
            if (Hp.Value == 0)
            {
                if (_respawnCoroutine != null)
                {
                    StopCoroutine(_respawnCoroutine);
                }

                _respawnCoroutine = StartCoroutine(RespawnAfterDelay());
            }
        }

        private IEnumerator RespawnAfterDelay()
        {
            yield return new WaitForSeconds(RespawnDelaySeconds);

            _respawnCoroutine = null;
            if (!IsServer || !IsSpawned)
            {
                yield break;
            }

            Hp.Value = MaxHp;
        }

        private Transform FindNearestPlayerTransform()
        {
            NetworkManager networkManager = NetworkManager.Singleton;
            if (networkManager == null)
            {
                return null;
            }

            Transform nearest = null;
            float nearestSqrDistance = float.PositiveInfinity;
            Vector3 position = transform.position;
            var clients = networkManager.ConnectedClientsList;

            for (int i = 0; i < clients.Count; i++)
            {
                NetworkClient client = clients[i];
                if (client == null || client.PlayerObject == null)
                {
                    continue;
                }

                Transform candidate = client.PlayerObject.transform;
                Vector3 delta = candidate.position - position;
                delta.y = 0f;
                float sqrDistance = delta.sqrMagnitude;

                if (sqrDistance < nearestSqrDistance)
                {
                    nearestSqrDistance = sqrDistance;
                    nearest = candidate;
                }
            }

            return nearest;
        }

        private void HandleHpChanged(int previousValue, int newValue)
        {
            ApplyVisibility(newValue > 0);
        }

        private void ApplyVisibility(bool visible)
        {
            CachePresentation();

            for (int i = 0; i < _renderers.Length; i++)
            {
                if (_renderers[i] != null)
                {
                    _renderers[i].enabled = visible;
                }
            }

            for (int i = 0; i < _colliders.Length; i++)
            {
                if (_colliders[i] != null)
                {
                    _colliders[i].enabled = visible;
                }
            }
        }

        private void CachePresentation()
        {
            if (_presentationCached)
            {
                return;
            }

            _renderers = GetComponentsInChildren<Renderer>(true);
            _colliders = GetComponentsInChildren<Collider>(true);
            _presentationCached = true;
        }

        private void OnGUI()
        {
            if (!IsClient)
            {
                return;
            }

            GUI.Label(new Rect(200f, 50f, 240f, 24f), "Monster HP: " + Hp.Value);
        }
    }
}

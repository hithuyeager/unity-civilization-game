using Civilization.Player;
using Unity.Netcode;
using UnityEngine;

namespace Civilization.Net
{
    /// <summary>
    /// Server-authoritative nighttime vampire raider. Clients only receive its replicated
    /// transform and health through the NetworkObject.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(NetworkObject))]
    public sealed class NetVampireRaider : NetworkBehaviour
    {
        public static readonly Vector3 VampireScale = new Vector3(0.85f, 1.05f, 0.85f);
        public static readonly Color VampireColor = new Color(0.85f, 0.05f, 0.2f, 1f);

        private readonly NetworkVariable<float> _hp = new NetworkVariable<float>(
            60f,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        private readonly NetworkVariable<float> _maxHp = new NetworkVariable<float>(
            60f,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        private NetLandManager _landManager;
        private Material _runtimeMaterial;
        private float _configuredMaxHp = 60f;
        private float _configuredMoveSpeed = 3.5f;
        private float _configuredAttackDamage = 12f;
        private float _configuredAttackIntervalSeconds = 1f;
        private float _configuredAttackRange = 2f;
        private float _attackCooldownRemaining;
        private bool _configured;
        private bool _isDead;

        public bool IsAlive => IsSpawned && !_isDead && _hp.Value > 0f;
        public float CurrentHp => _hp.Value;
        public float MaxHp => _maxHp.Value;

        /// <summary>
        /// Server-only configuration called after instantiation and before NetworkObject.Spawn().
        /// </summary>
        public void Configure(
            float maxHp,
            float moveSpeed,
            float attackDamage,
            float attackIntervalSeconds,
            float attackRange,
            NetLandManager landManager)
        {
            _configuredMaxHp = IsFinite(maxHp) ? Mathf.Max(0.01f, maxHp) : 60f;
            _configuredMoveSpeed = IsFinite(moveSpeed) ? Mathf.Max(0f, moveSpeed) : 0f;
            _configuredAttackDamage = IsFinite(attackDamage) ? Mathf.Max(0f, attackDamage) : 0f;
            _configuredAttackIntervalSeconds = IsFinite(attackIntervalSeconds)
                ? Mathf.Max(0.01f, attackIntervalSeconds)
                : 0.01f;
            _configuredAttackRange = IsFinite(attackRange) ? Mathf.Max(0f, attackRange) : 0f;
            _landManager = landManager;
            _configured = true;
        }

        public override void OnNetworkSpawn()
        {
            if (IsServer)
            {
                if (_landManager == null)
                {
                    _landManager = FindAnyObjectByType<NetLandManager>();
                }

                _isDead = false;
                _attackCooldownRemaining = 0f;
                _maxHp.Value = _configuredMaxHp;
                _hp.Value = _configuredMaxHp;
            }

            ApplyPresentation();
        }

        public override void OnDestroy()
        {
            if (_runtimeMaterial != null)
            {
                Destroy(_runtimeMaterial);
                _runtimeMaterial = null;
            }

            base.OnDestroy();
        }

        private void Update()
        {
            if (!IsServer || !IsSpawned || !_configured || _isDead)
            {
                return;
            }

            float deltaTime = Time.deltaTime;
            if (!IsFinite(deltaTime) || deltaTime <= 0f)
            {
                return;
            }

            if (_attackCooldownRemaining > 0f)
            {
                _attackCooldownRemaining = Mathf.Max(0f, _attackCooldownRemaining - deltaTime);
            }

            NetPlayerCombat target = FindNearestLivingPlayer();
            if (target == null)
            {
                return;
            }

            Vector3 targetPosition = target.transform.position;
            float distance = FlatDistance(transform.position, targetPosition);
            if (distance <= _configuredAttackRange)
            {
                if (IsMovementBlockedByWall(transform.position, targetPosition))
                {
                    return;
                }

                FacePoint(targetPosition);
                if (_attackCooldownRemaining <= 0f)
                {
                    target.ApplyDamage(_configuredAttackDamage);
                    _attackCooldownRemaining = _configuredAttackIntervalSeconds;
                }

                return;
            }

            FacePoint(targetPosition);
            Vector3 movementPoint = new Vector3(targetPosition.x, transform.position.y, targetPosition.z);
            Vector3 nextPosition = Vector3.MoveTowards(
                transform.position,
                movementPoint,
                _configuredMoveSpeed * deltaTime);
            nextPosition.y = transform.position.y;
            if (!IsFinite(nextPosition) ||
                IsMovementBlockedByWall(transform.position, nextPosition))
            {
                return;
            }

            transform.position = nextPosition;
        }

        private NetPlayerCombat FindNearestLivingPlayer()
        {
            NetPlayerCombat nearest = null;
            float nearestDistanceSquared = float.PositiveInfinity;
            Vector3 origin = transform.position;
            NetPlayerCombat[] players = FindObjectsByType<NetPlayerCombat>(FindObjectsInactive.Exclude);
            for (int i = 0; i < players.Length; i++)
            {
                NetPlayerCombat player = players[i];
                if (player == null || !player.IsSpawned || !player.IsAlive)
                {
                    continue;
                }

                ThirdPersonLandMover mover = player.GetComponent<ThirdPersonLandMover>();
                if (mover != null && mover.IsDragonAirborne)
                {
                    continue;
                }

                float distanceSquared = FlatDistanceSquared(origin, player.transform.position);
                if (distanceSquared >= nearestDistanceSquared)
                {
                    continue;
                }

                nearest = player;
                nearestDistanceSquared = distanceSquared;
            }

            return nearest;
        }

        private bool IsMovementBlockedByWall(Vector3 from, Vector3 to)
        {
            if (_landManager == null)
            {
                _landManager = FindAnyObjectByType<NetLandManager>();
            }

            return _landManager != null &&
                   _landManager.ServerIsMovementBlockedByWall(from, to);
        }

        /// <summary>
        /// Server-only damage entry point used by player melee.
        /// </summary>
        public void TakeDamage(float amount, ulong attackerClientId)
        {
            if (!IsServer || !IsSpawned || _isDead || !IsFinite(amount) || amount <= 0f)
            {
                return;
            }

            float remaining = Mathf.Max(0f, _hp.Value - amount);
            _hp.Value = remaining;
            if (remaining <= 0f)
            {
                Die();
            }
        }

        private void Die()
        {
            if (_isDead)
            {
                return;
            }

            _isDead = true;
            _hp.Value = 0f;
            if (NetworkObject != null && NetworkObject.IsSpawned)
            {
                NetworkObject.Despawn(true);
            }
        }

        private void ApplyPresentation()
        {
            Transform visual = transform.Find("Visual");
            if (visual != null)
            {
                visual.localScale = VampireScale;
            }

            Renderer renderer = GetComponentInChildren<Renderer>(true);
            if (renderer == null)
            {
                return;
            }

            if (_runtimeMaterial == null)
            {
                _runtimeMaterial = renderer.material;
            }

            if (_runtimeMaterial != null)
            {
                _runtimeMaterial.color = VampireColor;
                _runtimeMaterial.EnableKeyword("_EMISSION");
                _runtimeMaterial.SetColor("_EmissionColor", VampireColor);
                _runtimeMaterial.globalIlluminationFlags =
                    MaterialGlobalIlluminationFlags.RealtimeEmissive;
            }
        }

        private void FacePoint(Vector3 point)
        {
            Vector3 direction = point - transform.position;
            direction.y = 0f;
            if (direction.sqrMagnitude <= 0.0001f)
            {
                return;
            }

            transform.rotation = Quaternion.LookRotation(direction, Vector3.up);
        }

        private void OnGUI()
        {
            if (!IsSpawned)
            {
                return;
            }

            Camera camera = Camera.main;
            if (camera == null)
            {
                return;
            }

            Vector3 screen = camera.WorldToScreenPoint(transform.position + Vector3.up * 2.5f);
            if (screen.z <= 0f)
            {
                return;
            }

            GUI.Label(
                new Rect(screen.x - 60f, Screen.height - screen.y - 10f, 140f, 22f),
                $"VAMPIRE HP: {_hp.Value:0}/{_maxHp.Value:0}");
        }

        private static float FlatDistance(Vector3 first, Vector3 second)
        {
            float dx = first.x - second.x;
            float dz = first.z - second.z;
            return Mathf.Sqrt(dx * dx + dz * dz);
        }

        private static float FlatDistanceSquared(Vector3 first, Vector3 second)
        {
            float dx = first.x - second.x;
            float dz = first.z - second.z;
            return dx * dx + dz * dz;
        }

        private static bool IsFinite(Vector3 value)
        {
            return IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z);
        }

        private static bool IsFinite(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }
    }
}

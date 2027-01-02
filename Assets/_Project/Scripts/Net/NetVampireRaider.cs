using System.Collections.Generic;
using Civilization.DayNight;
using Civilization.Player;
using Civilization.World;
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

        private readonly List<OwnerSegment> _ownerSegments = new List<OwnerSegment>();
        private readonly List<NightRaidWallCandidate> _wallCandidates =
            new List<NightRaidWallCandidate>();
        private readonly List<NightRaidDefenderCandidate> _defenderCandidates =
            new List<NightRaidDefenderCandidate>();
        private readonly List<NightRaidDefenderCandidate> _reachableDefenders =
            new List<NightRaidDefenderCandidate>();

        private NetLandManager _landManager;
        private HexGridManager _gridManager;
        private Material _runtimeMaterial;
        private float _configuredMaxHp = 60f;
        private float _configuredMoveSpeed = 3.5f;
        private float _configuredAttackDamage = 12f;
        private float _configuredWallDamage = 15f;
        private float _configuredAttackIntervalSeconds = 1f;
        private float _configuredAttackRange = 2f;
        private float _configuredBreachInsetDistance = 2.5f;
        private float _attackCooldownRemaining;
        private ulong _ownerId;
        private bool _configured;
        private bool _isDead;

        private readonly struct OwnerSegment
        {
            public OwnerSegment(
                WallEdgeKey key,
                bool isGate,
                float hp,
                Vector3 start,
                Vector3 end,
                Vector3 midpoint,
                Vector3 outward)
            {
                Key = key;
                IsGate = isGate;
                Hp = hp;
                Start = start;
                End = end;
                Midpoint = midpoint;
                Outward = outward;
            }

            public WallEdgeKey Key { get; }
            public bool IsGate { get; }
            public float Hp { get; }
            public Vector3 Start { get; }
            public Vector3 End { get; }
            public Vector3 Midpoint { get; }
            public Vector3 Outward { get; }
        }

        public bool IsAlive => IsSpawned && !_isDead && _hp.Value > 0f;
        public float CurrentHp => _hp.Value;
        public float MaxHp => _maxHp.Value;
        public ulong OwnerId => _ownerId;

        /// <summary>
        /// Server-only configuration called after instantiation and before NetworkObject.Spawn().
        /// </summary>
        public void Configure(
            float maxHp,
            float moveSpeed,
            float attackDamage,
            float wallDamage,
            float attackIntervalSeconds,
            float attackRange,
            float breachInsetDistance,
            ulong ownerId,
            NetLandManager landManager)
        {
            _configuredMaxHp = IsFinite(maxHp) ? Mathf.Max(0.01f, maxHp) : 60f;
            _configuredMoveSpeed = IsFinite(moveSpeed) ? Mathf.Max(0f, moveSpeed) : 0f;
            _configuredAttackDamage = IsFinite(attackDamage) ? Mathf.Max(0f, attackDamage) : 0f;
            _configuredWallDamage = IsFinite(wallDamage) ? Mathf.Max(0f, wallDamage) : 0f;
            _configuredAttackIntervalSeconds = IsFinite(attackIntervalSeconds)
                ? Mathf.Max(0.01f, attackIntervalSeconds)
                : 0.01f;
            _configuredAttackRange = IsFinite(attackRange) ? Mathf.Max(0f, attackRange) : 0f;
            _configuredBreachInsetDistance = IsFinite(breachInsetDistance)
                ? Mathf.Max(0f, breachInsetDistance)
                : 0f;
            _ownerId = ownerId;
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

                if (_gridManager == null)
                {
                    _gridManager = FindAnyObjectByType<HexGridManager>();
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

            if (_landManager == null)
            {
                _landManager = FindAnyObjectByType<NetLandManager>();
            }

            if (_gridManager == null)
            {
                _gridManager = FindAnyObjectByType<HexGridManager>();
            }

            if (_attackCooldownRemaining > 0f)
            {
                _attackCooldownRemaining = Mathf.Max(0f, _attackCooldownRemaining - deltaTime);
            }

            SelectTarget();

            NightRaidTargetKind targetKind = CurrentTarget.Kind;
            if (!TryResolveTargetPoint(targetKind, out Vector3 attackPoint, out Vector3 movementPoint))
            {
                CurrentTarget = NightRaidTargetDecision.None;
                return;
            }

            float distanceToAttackPoint = NightRaidTargeting.FlatDistance(transform.position, attackPoint);
            if (distanceToAttackPoint <= _configuredAttackRange)
            {
                FacePoint(attackPoint);
                if (_attackCooldownRemaining <= 0f)
                {
                    ExecuteAttack(targetKind);
                }

                return;
            }

            FacePoint(movementPoint);
            Vector3 nextPosition = Vector3.MoveTowards(
                transform.position,
                movementPoint,
                _configuredMoveSpeed * deltaTime);
            if (!IsFinite(nextPosition))
            {
                return;
            }

            nextPosition.y = transform.position.y;
            if (IsMovementBlockedByWall(transform.position, nextPosition))
            {
                return;
            }

            transform.position = nextPosition;
        }

        private NightRaidTargetDecision CurrentTarget { get; set; } = NightRaidTargetDecision.None;

        private void SelectTarget()
        {
            if (_landManager == null || _gridManager == null)
            {
                CurrentTarget = NightRaidTargetDecision.None;
                return;
            }

            BuildOwnerSegments();
            _wallCandidates.Clear();
            bool hasBreach = false;
            for (int i = 0; i < _ownerSegments.Count; i++)
            {
                OwnerSegment segment = _ownerSegments[i];
                _wallCandidates.Add(new NightRaidWallCandidate(
                    segment.Key,
                    segment.IsGate,
                    segment.Hp,
                    segment.Hp,
                    segment.Start,
                    segment.End,
                    segment.Midpoint));
                if (segment.Hp <= 0f)
                {
                    hasBreach = true;
                }
            }

            _defenderCandidates.Clear();
            NetNpc[] guards = FindObjectsByType<NetNpc>(
                FindObjectsInactive.Exclude,
                FindObjectsSortMode.None);
            for (int i = 0; i < guards.Length; i++)
            {
                NetNpc guard = guards[i];
                if (guard == null || !guard.IsSpawned || guard.OwnerId.Value != _ownerId)
                {
                    continue;
                }

                if (guard.ServerTryGetVampireDefender(out DefenderHandle handle, out Vector3 position))
                {
                    _defenderCandidates.Add(new NightRaidDefenderCandidate(handle, position));
                }
            }

            NetWildMonster[] monsters = FindObjectsByType<NetWildMonster>(
                FindObjectsInactive.Exclude,
                FindObjectsSortMode.None);
            for (int i = 0; i < monsters.Length; i++)
            {
                NetWildMonster monster = monsters[i];
                if (monster == null ||
                    !monster.IsSpawned ||
                    monster.GateDefenseOwnerKey != _ownerId)
                {
                    continue;
                }

                if (monster.ServerTryGetVampireDefender(out DefenderHandle handle, out Vector3 position))
                {
                    _defenderCandidates.Add(new NightRaidDefenderCandidate(handle, position));
                }
            }

            bool isInsideTerritory = IsPointInsideOwnerTerritory(transform.position);
            bool hasBreachSegment = TryGetNearestBreachSegment(transform.position, out _, out _, out _);

            _reachableDefenders.Clear();
            for (int i = 0; i < _defenderCandidates.Count; i++)
            {
                NightRaidDefenderCandidate defender = _defenderCandidates[i];
                if (IsTargetReachable(defender.Position, hasBreach, hasBreachSegment))
                {
                    _reachableDefenders.Add(defender);
                }
            }

            bool playerReachable = IsPlayerTargetable(out Vector3 playerPosition) &&
                                   IsTargetReachable(playerPosition, hasBreach, hasBreachSegment);

            CurrentTarget = NightRaidTargeting.SelectTarget(
                transform.position,
                isInsideTerritory,
                hasBreach,
                _wallCandidates,
                _reachableDefenders,
                playerReachable);
        }

        private void BuildOwnerSegments()
        {
            _ownerSegments.Clear();
            if (_landManager == null || _gridManager == null)
            {
                return;
            }

            HashSet<HexCoord> outsideHexes =
                LandPurchaseRules.FindOutsideHexes(_gridManager.Tiles, _gridManager.NeighborDirections);
            var exposedKeys = new List<WallEdgeKey>();
            var validGateKeys = new HashSet<WallEdgeKey>();
            NetLandWallRules.BuildOwnerPerimeter(
                _gridManager.Tiles,
                _gridManager.NeighborDirections,
                _ownerId,
                outsideHexes,
                exposedKeys,
                validGateKeys);
            bool hasGate = _landManager.TryGetGateKey(_ownerId, out WallEdgeKey gateKey);
            for (int i = 0; i < exposedKeys.Count; i++)
            {
                WallEdgeKey key = exposedKeys[i];
                bool isGate = hasGate && key.Equals(gateKey);
                float hp = _landManager.TryGetWallHp(_ownerId, key, out float storedHp)
                    ? storedHp
                    : 1f;
                TerritoryGeometry.GetHexEdgeGeometry(
                    _gridManager.HexToWorld(key.Hex),
                    _gridManager.HexRadius,
                    key.EdgeIndex,
                    out Vector3 start,
                    out Vector3 end,
                    out Vector3 midpoint,
                    out Vector3 outward);
                _ownerSegments.Add(new OwnerSegment(
                    key,
                    isGate,
                    hp,
                    start,
                    end,
                    midpoint,
                    outward));
            }
        }

        private bool IsPointInsideOwnerTerritory(Vector3 position)
        {
            if (_gridManager == null || _landManager == null)
            {
                return false;
            }

            HexCoord coord = _gridManager.WorldToHex(position);
            return _landManager.TryGetOwner(coord, out ulong ownerId) && ownerId == _ownerId;
        }

        private bool TryGetNearestBreachSegment(
            Vector3 from,
            out WallEdgeKey key,
            out Vector3 midpoint,
            out Vector3 outward)
        {
            key = default;
            midpoint = default;
            outward = default;
            bool found = false;
            float bestDistanceSquared = float.PositiveInfinity;
            for (int i = 0; i < _ownerSegments.Count; i++)
            {
                OwnerSegment segment = _ownerSegments[i];
                if (segment.Hp > 0f)
                {
                    continue;
                }

                Vector3 point = NightRaidTargeting.ClosestPointOnSegmentXZ(
                    from,
                    segment.Start,
                    segment.End);
                float distanceSquared = NightRaidTargeting.FlatDistanceSquared(from, point);
                bool closer = distanceSquared < bestDistanceSquared - 0.000001f;
                bool tieAndEarlier = Mathf.Abs(distanceSquared - bestDistanceSquared) <= 0.000001f &&
                                     NightRaidTargeting.CompareWallKeys(segment.Key, key) < 0;
                if (!found || closer || tieAndEarlier)
                {
                    found = true;
                    bestDistanceSquared = distanceSquared;
                    key = segment.Key;
                    midpoint = segment.Midpoint;
                    outward = segment.Outward;
                }
            }

            return found;
        }

        private bool IsTargetReachable(Vector3 targetPosition, bool hasBreach, bool hasBreachSegment)
        {
            if (_landManager == null)
            {
                return true;
            }

            if (!IsMovementBlockedByWall(transform.position, targetPosition))
            {
                return true;
            }

            if (!hasBreach || !hasBreachSegment ||
                !TryGetNearestBreachSegment(transform.position, out _, out Vector3 midpoint, out Vector3 outward))
            {
                return false;
            }

            Vector3 passage = midpoint - outward * _configuredBreachInsetDistance;
            passage.y = transform.position.y;
            if (!IsFinite(passage))
            {
                return false;
            }

            return !IsMovementBlockedByWall(transform.position, passage) &&
                   !IsMovementBlockedByWall(passage, targetPosition);
        }

        private NetPlayerCombat FindOwnerPlayer()
        {
            NetPlayerCombat[] players = FindObjectsByType<NetPlayerCombat>(FindObjectsInactive.Exclude);
            for (int i = 0; i < players.Length; i++)
            {
                NetPlayerCombat player = players[i];
                if (player != null && player.IsSpawned &&
                    NetPlayerIdentity.ResolveOwnerKey(player) == _ownerId)
                {
                    return player;
                }
            }

            return null;
        }

        private bool IsPlayerTargetable(out Vector3 playerPosition)
        {
            playerPosition = default;
            NetPlayerCombat player = FindOwnerPlayer();
            if (player == null || !player.IsAlive)
            {
                return false;
            }

            ThirdPersonLandMover mover = player.GetComponent<ThirdPersonLandMover>();
            if (mover != null && mover.IsDragonAirborne)
            {
                return false;
            }

            playerPosition = player.transform.position;
            return true;
        }

        private bool TryResolveTargetPoint(
            NightRaidTargetKind targetKind,
            out Vector3 attackPoint,
            out Vector3 movementPoint)
        {
            attackPoint = transform.position;
            movementPoint = transform.position;

            switch (targetKind)
            {
                case NightRaidTargetKind.WallSegment:
                    if (!TryFindOwnerSegment(CurrentTarget.WallKey, out OwnerSegment segment) ||
                        segment.Hp <= 0f)
                    {
                        return false;
                    }

                    attackPoint = NightRaidTargeting.ClosestPointOnSegmentXZ(
                        transform.position,
                        segment.Start,
                        segment.End);
                    movementPoint = attackPoint;
                    return true;

                case NightRaidTargetKind.Defender:
                    if (!TryResolveDefender(
                            CurrentTarget.DefenderHandle,
                            out Vector3 defenderPosition,
                            out _,
                            out _))
                    {
                        return false;
                    }

                    attackPoint = defenderPosition;
                    movementPoint = ResolveMovementPoint(defenderPosition);
                    return true;

                case NightRaidTargetKind.Player:
                    if (!IsPlayerTargetable(out Vector3 playerPosition))
                    {
                        return false;
                    }

                    attackPoint = playerPosition;
                    movementPoint = ResolveMovementPoint(playerPosition);
                    return true;

                default:
                    return false;
            }
        }

        private bool TryFindOwnerSegment(WallEdgeKey key, out OwnerSegment segment)
        {
            for (int i = 0; i < _ownerSegments.Count; i++)
            {
                if (_ownerSegments[i].Key.Equals(key))
                {
                    segment = _ownerSegments[i];
                    return true;
                }
            }

            segment = default;
            return false;
        }

        private bool TryResolveDefender(
            DefenderHandle handle,
            out Vector3 position,
            out NetNpc guardTarget,
            out NetWildMonster dragonTarget)
        {
            position = default;
            guardTarget = null;
            dragonTarget = null;
            NetNpc[] guards = FindObjectsByType<NetNpc>(
                FindObjectsInactive.Exclude,
                FindObjectsSortMode.None);
            for (int i = 0; i < guards.Length; i++)
            {
                NetNpc guard = guards[i];
                if (guard == null || !guard.IsSpawned || guard.OwnerId.Value != _ownerId)
                {
                    continue;
                }

                if (guard.ServerTryGetVampireDefender(out DefenderHandle guardHandle, out Vector3 guardPosition) &&
                    guardHandle.Equals(handle))
                {
                    position = guardPosition;
                    guardTarget = guard;
                    return true;
                }
            }

            NetWildMonster[] monsters = FindObjectsByType<NetWildMonster>(
                FindObjectsInactive.Exclude,
                FindObjectsSortMode.None);
            for (int i = 0; i < monsters.Length; i++)
            {
                NetWildMonster monster = monsters[i];
                if (monster == null ||
                    !monster.IsSpawned ||
                    monster.GateDefenseOwnerKey != _ownerId)
                {
                    continue;
                }

                if (monster.ServerTryGetVampireDefender(out DefenderHandle monsterHandle, out Vector3 monsterPosition) &&
                    monsterHandle.Equals(handle))
                {
                    position = monsterPosition;
                    dragonTarget = monster;
                    return true;
                }
            }

            return false;
        }

        private Vector3 ResolveMovementPoint(Vector3 targetPosition)
        {
            if (_landManager == null ||
                !IsMovementBlockedByWall(transform.position, targetPosition))
            {
                return targetPosition;
            }

            if (TryGetNearestBreachSegment(
                    transform.position,
                    out _,
                    out Vector3 midpoint,
                    out Vector3 outward))
            {
                Vector3 passage = midpoint - outward * _configuredBreachInsetDistance;
                passage.y = transform.position.y;
                if (IsFinite(passage))
                {
                    return passage;
                }
            }

            return targetPosition;
        }

        private void ExecuteAttack(NightRaidTargetKind targetKind)
        {
            switch (targetKind)
            {
                case NightRaidTargetKind.WallSegment:
                    if (_landManager != null &&
                        _landManager.DamageSegment(
                            _ownerId,
                            CurrentTarget.WallKey,
                            _configuredWallDamage))
                    {
                        _attackCooldownRemaining = _configuredAttackIntervalSeconds;
                    }

                    break;

                case NightRaidTargetKind.Defender:
                    if (TryResolveDefender(
                            CurrentTarget.DefenderHandle,
                            out _,
                            out NetNpc guardTarget,
                            out NetWildMonster dragonTarget))
                    {
                        bool applied = false;
                        if (guardTarget != null)
                        {
                            applied = guardTarget.ServerApplyVampireDamage(_configuredAttackDamage);
                        }
                        else if (dragonTarget != null)
                        {
                            applied = dragonTarget.ServerApplyVampireDamage(_configuredAttackDamage);
                        }

                        if (applied)
                        {
                            _attackCooldownRemaining = _configuredAttackIntervalSeconds;
                        }
                    }

                    break;

                case NightRaidTargetKind.Player:
                    if (IsPlayerTargetable(out _))
                    {
                        NetPlayerCombat player = FindOwnerPlayer();
                        if (player != null && player.IsAlive)
                        {
                            player.ApplyDamage(_configuredAttackDamage);
                            _attackCooldownRemaining = _configuredAttackIntervalSeconds;
                        }
                    }

                    break;
            }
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
        /// Server-only damage entry point used by player melee, guards and the gate Dragon.
        /// </summary>
        public void TakeDamage(float amount, ulong attackerOwnerKey)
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
            if (!IsClient || !IsSpawned)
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

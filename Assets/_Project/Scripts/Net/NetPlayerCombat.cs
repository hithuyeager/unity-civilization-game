using System.Collections.Generic;
using Civilization.Core;
using Civilization.Player;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Civilization.Net
{
    /// <summary>
    /// Server-authoritative per-player health, melee combo and house respawn.
    /// The owner presses J to request an attack; the server validates and resolves it.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(NetworkObject))]
    public sealed class NetPlayerCombat : NetworkBehaviour
    {
        private const float RespawnClearance = 1f;
        private const float GroundProbeUp = 50f;
        private const float GroundProbeDown = 100f;
        private const float MaxEnergy = 100f;
        private const float BerryEnergyRestore = 20f;
        private const float HealingHerbHealthRestore = 25f;
        private const float HomeInteractRange = 3.5f;
        private const float TeleportCastSeconds = 5f;
        private const float CastMoveTolerance = 0.1f;
        private const float CastJumpTolerance = 0.08f;
        private const float WildCaptureRange = 4f;
        private const float HorseCaptureHpThreshold = 0.35f;
        private const float HorseCaptureSuccessChance = 0.7f;
        private const float CaptureMessageSeconds = 3f;
        private const float ClanMessageSeconds = 4f;
        private const float ActionMessageSeconds = 4f;

        private static readonly string[] HelpKeyLines =
        {
            "W/A/S/D - Move",
            "E - Gather resource",
            "M - Deposit bag to clan store",
            "O - Withdraw clan store to bag",
            "J - Attack",
            "1 - Eat berries",
            "2 - Use healing herb",
            "F - Restore at Home / Attack",
            "T - Teleport Home",
            "C - Capture wild monster",
            "B - Place Home",
            "N - Place NPC house",
            "K - Cycle NPC gather resource",
            "G - Place Stable",
            "V - Mount / Dismount horse",
            "L - Buy standing hex",
            "R - Repair nearest wall",
            "U - Upgrade clan",
            "H - Toggle help panel"
        };

        private readonly NetworkList<int> _capturedSpecies = new NetworkList<int>(
            default,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        private string _captureMessage;
        private float _captureMessageUntil;
        private string _clanMessage;
        private float _clanMessageUntil;
        private string _lastActionMessage;
        private float _lastActionMessageUntil;
        private bool _showHelpPanel = true;
        private GUIStyle _helpMessageStyle;

        private readonly NetworkVariable<float> _health = new NetworkVariable<float>(
            NetCombatRules.MaxHealth,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        private readonly NetworkVariable<float> _energy = new NetworkVariable<float>(
            MaxEnergy,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        private readonly NetworkVariable<float> _teleportCastRemaining = new NetworkVariable<float>(
            0f,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        private readonly NetworkVariable<bool> _isMounted = new NetworkVariable<bool>(
            false,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        private int _comboIndex;
        private float _lastAttackTime = float.NegativeInfinity;
        private float _respawnProtectedUntil = float.NegativeInfinity;
        private Vector3 _initialPosition;
        private bool _hasInitialPosition;
        private NetResourceGatherer _resourceGatherer;
        private NetLandPlayer _landPlayer;
        private NetBuilder _builder;
        private ThirdPersonLandMover _mover;
        private GameObject _mountedVisual;
        private bool _isTeleportCasting;
        private float _teleportCastEndTime;
        private Vector3 _teleportCastAnchor;

        public float Health => _health.Value;
        public float MaxHealth => NetCombatRules.MaxHealth;
        public float Energy => _energy.Value;
        public float MaxEnergyValue => MaxEnergy;

        public void RequestSpendEnergy(float amount)
        {
            if (amount <= 0f)
            {
                return;
            }

            if (IsServer)
            {
                ApplyEnergySpend(amount);
                return;
            }

            if (IsOwner)
            {
                RequestSpendEnergyRpc(amount);
            }
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        private void RequestSpendEnergyRpc(float amount)
        {
            if (!IsServer || !IsSpawned)
            {
                return;
            }

            ApplyEnergySpend(amount);
        }

        private void ApplyEnergySpend(float amount)
        {
            if (!IsAlive || amount <= 0f || float.IsNaN(amount) || float.IsInfinity(amount))
            {
                return;
            }

            _energy.Value = Mathf.Max(0f, _energy.Value - amount);
        }
        public bool IsAlive => _health.Value > 0f;
        public bool IsMounted => _isMounted.Value;
        public bool IsRespawnProtected => Time.time < _respawnProtectedUntil;

        public void ShowClanMessage(string message)
        {
            _clanMessage = message;
            _clanMessageUntil = Time.time + ClanMessageSeconds;
            _lastActionMessage = message;
            _lastActionMessageUntil = Time.time + ActionMessageSeconds;
        }

        public override void OnNetworkSpawn()
        {
            _resourceGatherer = GetComponent<NetResourceGatherer>();
            _landPlayer = GetComponent<NetLandPlayer>();
            _builder = GetComponent<NetBuilder>();
            _mover = GetComponent<ThirdPersonLandMover>();

            _isMounted.OnValueChanged += HandleMountedChanged;
            RefreshMountedVisual(_isMounted.Value);
            if (IsOwner && _mover != null)
            {
                _mover.SetNetworkMounted(_isMounted.Value);
            }

            if (!IsServer)
            {
                return;
            }

            _health.Value = NetCombatRules.MaxHealth;
            _energy.Value = MaxEnergy;
            _comboIndex = 0;
            _lastAttackTime = float.NegativeInfinity;
            _respawnProtectedUntil = float.NegativeInfinity;
            _initialPosition = transform.position;
            _hasInitialPosition = true;
            _isTeleportCasting = false;
            _teleportCastRemaining.Value = 0f;
            _capturedSpecies.Clear();
            _isMounted.Value = false;
        }

        public override void OnNetworkDespawn()
        {
            _isMounted.OnValueChanged -= HandleMountedChanged;
            if (_mountedVisual != null)
            {
                Destroy(_mountedVisual);
                _mountedVisual = null;
            }
        }

        private void HandleMountedChanged(bool previousValue, bool currentValue)
        {
            RefreshMountedVisual(currentValue);
            if (IsOwner && _mover != null)
            {
                _mover.SetNetworkMounted(currentValue);
            }
        }

        private void RefreshMountedVisual(bool mounted)
        {
            if (mounted)
            {
                if (_mountedVisual == null)
                {
                    _mountedVisual = BuildMountedHorseVisual();
                }

                if (_mountedVisual != null)
                {
                    _mountedVisual.SetActive(true);
                }

                return;
            }

            if (_mountedVisual != null)
            {
                Destroy(_mountedVisual);
                _mountedVisual = null;
            }
        }

        private GameObject BuildMountedHorseVisual()
        {
            return CreateVisualCube(
                transform,
                "Mounted Horse",
                new Vector3(0f, -0.65f, 0f),
                new Vector3(0.9f, 0.7f, 1.6f),
                new Color(0.48f, 0.27f, 0.12f));
        }

        private static GameObject CreateVisualCube(
            Transform parent,
            string objectName,
            Vector3 localPosition,
            Vector3 localScale,
            Color color)
        {
            GameObject visual = GameObject.CreatePrimitive(PrimitiveType.Cube);
            visual.name = objectName;
            visual.transform.SetParent(parent, false);
            visual.transform.localPosition = localPosition;
            visual.transform.localScale = localScale;
            Renderer renderer = visual.GetComponent<Renderer>();
            if (renderer != null)
            {
                renderer.material.color = color;
            }

            Collider visualCollider = visual.GetComponent<Collider>();
            if (visualCollider != null)
            {
                visualCollider.enabled = false;
                Destroy(visualCollider);
            }

            return visual;
        }

        private void Update()
        {
            if (IsSpawned && IsServer)
            {
                UpdateTeleportCast();
            }

            if (!IsSpawned || !IsOwner)
            {
                return;
            }

            Keyboard keyboard = Keyboard.current;
            if (keyboard == null)
            {
                return;
            }

            if (keyboard.jKey.wasPressedThisFrame)
            {
                RequestAttackRpc();
            }

            if (keyboard.digit1Key.wasPressedThisFrame)
            {
                RequestEatBerriesRpc();
            }

            if (keyboard.digit2Key.wasPressedThisFrame)
            {
                RequestUseHealingHerbRpc();
            }

            if (keyboard.fKey.wasPressedThisFrame)
            {
                RequestRestoreAtHomeRpc();
            }

            if (keyboard.tKey.wasPressedThisFrame)
            {
                RequestStartTeleportCastRpc();
            }

            if (keyboard.cKey.wasPressedThisFrame)
            {
                RequestCaptureWildMonsterRpc();
            }

            if (keyboard.vKey.wasPressedThisFrame)
            {
                RequestToggleMountRpc();
            }

            if (keyboard.hKey.wasPressedThisFrame)
            {
                _showHelpPanel = !_showHelpPanel;
            }
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        private void RequestToggleMountRpc()
        {
            if (!IsServer || !IsSpawned || !IsAlive)
            {
                return;
            }

            if (_isMounted.Value)
            {
                ServerSetMounted(false);
                return;
            }

            if (!CanMountHorseOnServer())
            {
                return;
            }

            ServerSetMounted(true);
        }

        private bool CanMountHorseOnServer()
        {
            if (!IsAlive || _builder == null || !_builder.HasStable || _builder.OwnedHorseCount <= 0)
            {
                return false;
            }

            if (_mover != null && _mover.IsDragonActive)
            {
                return false;
            }

            return _builder.ServerIsNearOwnedStable(transform.position);
        }

        private void ServerSetMounted(bool mounted)
        {
            if (!IsServer || !IsSpawned)
            {
                return;
            }

            if (_isMounted.Value == mounted)
            {
                return;
            }

            _isMounted.Value = mounted;
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        private void RequestCaptureWildMonsterRpc()
        {
            if (!IsServer || !IsSpawned || !IsAlive || _isMounted.Value)
            {
                return;
            }

            NetWildMonster nearestAny = null;
            NetWildMonster nearestCapturable = null;
            float rangeSqr = WildCaptureRange * WildCaptureRange;
            float nearestAnySqr = rangeSqr;
            float nearestCapturableSqr = rangeSqr;
            Vector3 origin = transform.position;
            NetWildMonster[] monsters = FindObjectsByType<NetWildMonster>(FindObjectsInactive.Exclude);

            for (int i = 0; i < monsters.Length; i++)
            {
                NetWildMonster monster = monsters[i];
                if (monster == null || !monster.IsSpawned || !monster.IsAlive)
                {
                    continue;
                }

                float distanceSquared = (monster.transform.position - origin).sqrMagnitude;
                if (distanceSquared > rangeSqr)
                {
                    continue;
                }

                if (distanceSquared <= nearestAnySqr)
                {
                    nearestAnySqr = distanceSquared;
                    nearestAny = monster;
                }

                bool capturable = monster.Species == Civilization.Monsters.MonsterSpecies.Horse
                    ? CanCaptureHorse(monster)
                    : monster.CanBeCaptured;
                if (capturable && distanceSquared <= nearestCapturableSqr)
                {
                    nearestCapturableSqr = distanceSquared;
                    nearestCapturable = monster;
                }
            }

            if (nearestCapturable == null)
            {
                if (nearestAny != null &&
                    nearestAny.Species == Civilization.Monsters.MonsterSpecies.Horse)
                {
                    AttemptCaptureHorse(nearestAny);
                    return;
                }

                ShowCaptureMessageRpc(
                    nearestAny != null
                        ? "Monster is not weakened enough to capture."
                        : "No weakened wild monster in range.");
                return;
            }

            if (nearestCapturable.Species == Civilization.Monsters.MonsterSpecies.Horse)
            {
                AttemptCaptureHorse(nearestCapturable);
                return;
            }

            var species = nearestCapturable.Species;
            if (!nearestCapturable.TryCapture())
            {
                ShowCaptureMessageRpc("Monster is not weakened enough to capture.");
                return;
            }

            _capturedSpecies.Add((int)species);
            ShowCaptureMessageRpc($"Captured {NetCombatRules.GetDisplayName(species)}!");
        }

        private bool CanCaptureHorse(NetWildMonster horse)
        {
            if (horse == null || _builder == null || !_builder.HasStable)
            {
                return false;
            }

            if (_builder.OwnedHorseCount >= _builder.ServerGetHorseLimit())
            {
                return false;
            }

            return horse.IsHorseCapturable(HorseCaptureHpThreshold);
        }

        private void AttemptCaptureHorse(NetWildMonster horse)
        {
            if (_builder == null || !_builder.HasStable)
            {
                ShowCaptureMessageRpc("Build a Stable first (G)");
                return;
            }

            int horseLimit = _builder.ServerGetHorseLimit();
            int ownedCount = _builder.OwnedHorseCount;
            if (ownedCount >= horseLimit)
            {
                ShowCaptureMessageRpc($"Horse limit reached ({ownedCount}/{horseLimit})");
                return;
            }

            if (!horse.IsHorseCapturable(HorseCaptureHpThreshold))
            {
                ShowCaptureMessageRpc(
                    $"Weaken the horse below {HorseCaptureHpThreshold * 100f:0.#}% HP first");
                return;
            }

            if (!horse.TryCaptureHorse(HorseCaptureHpThreshold, HorseCaptureSuccessChance))
            {
                ShowCaptureMessageRpc("Capture failed - the horse was lost");
                return;
            }

            _builder.ServerIncrementOwnedHorses();
            ShowCaptureMessageRpc("Captured Horse!");
        }

        [Rpc(SendTo.Owner, InvokePermission = RpcInvokePermission.Server)]
        private void ShowCaptureMessageRpc(string message)
        {
            _captureMessage = message;
            _captureMessageUntil = Time.time + CaptureMessageSeconds;
            _lastActionMessage = message;
            _lastActionMessageUntil = Time.time + ActionMessageSeconds;
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        private void RequestRestoreAtHomeRpc()
        {
            if (!IsServer || !IsSpawned || !IsAlive)
            {
                return;
            }

            if (!NetBuilder.TryGetServerHomePlacement(
                    OwnerClientId,
                    out Vector3 homePosition,
                    out _,
                    out _))
            {
                return;
            }

            Vector3 offset = transform.position - homePosition;
            offset.y = 0f;
            if (offset.sqrMagnitude > HomeInteractRange * HomeInteractRange)
            {
                return;
            }

            _health.Value = NetCombatRules.MaxHealth;
            _energy.Value = MaxEnergy;
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        private void RequestStartTeleportCastRpc()
        {
            if (!IsServer || !IsSpawned || !IsAlive || _isTeleportCasting)
            {
                return;
            }

            if (!NetBuilder.TryGetServerHomePlacement(
                    OwnerClientId,
                    out _,
                    out _,
                    out _))
            {
                return;
            }

            _isTeleportCasting = true;
            _teleportCastEndTime = Time.time + TeleportCastSeconds;
            _teleportCastAnchor = transform.position;
            _teleportCastRemaining.Value = TeleportCastSeconds;
        }

        private void UpdateTeleportCast()
        {
            if (!_isTeleportCasting)
            {
                return;
            }

            if (!IsAlive || !NetBuilder.TryGetServerHomePlacement(
                    OwnerClientId,
                    out _,
                    out _,
                    out _))
            {
                CancelTeleportCast();
                return;
            }

            Vector3 offset = transform.position - _teleportCastAnchor;
            float horizontalSqr = offset.x * offset.x + offset.z * offset.z;
            if (horizontalSqr > CastMoveTolerance * CastMoveTolerance ||
                Mathf.Abs(offset.y) > CastJumpTolerance)
            {
                CancelTeleportCast();
                return;
            }

            float remaining = _teleportCastEndTime - Time.time;
            if (remaining > 0f)
            {
                _teleportCastRemaining.Value = remaining;
                return;
            }

            _isTeleportCasting = false;
            _teleportCastRemaining.Value = 0f;
            ServerSetMounted(false);
            Vector3 teleportPosition = ResolveRespawnPosition();
            transform.position = teleportPosition;
            if (IsOwner)
            {
                TeleportLocal(teleportPosition);
            }
            else
            {
                TeleportOwnerRpc(teleportPosition);
            }
        }

        private void CancelTeleportCast()
        {
            if (!_isTeleportCasting)
            {
                return;
            }

            _isTeleportCasting = false;
            _teleportCastRemaining.Value = 0f;
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        private void RequestEatBerriesRpc()
        {
            if (!IsServer || !IsSpawned || !IsAlive || _resourceGatherer == null || _energy.Value >= MaxEnergy)
            {
                return;
            }

            if (_resourceGatherer.TrySpend(ItemIds.Berries, 1))
            {
                _energy.Value = Mathf.Min(MaxEnergy, _energy.Value + BerryEnergyRestore);
            }
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        private void RequestUseHealingHerbRpc()
        {
            if (!IsServer || !IsSpawned || !IsAlive || _resourceGatherer == null || _health.Value >= NetCombatRules.MaxHealth)
            {
                return;
            }

            if (_resourceGatherer.TrySpend(ItemIds.HealingHerb, 1))
            {
                _health.Value = Mathf.Min(NetCombatRules.MaxHealth, _health.Value + HealingHerbHealthRestore);
            }
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        private void RequestAttackRpc()
        {
            if (!IsServer || !IsSpawned || !IsAlive || _isMounted.Value)
            {
                return;
            }

            if (Time.time - _lastAttackTime < NetCombatRules.AttackCooldownSeconds)
            {
                return;
            }

            if (_comboIndex != 0 && Time.time - _lastAttackTime > NetCombatRules.ComboResetSeconds)
            {
                _comboIndex = 0;
            }

            float damage = NetCombatRules.GetComboDamage(_comboIndex);
            _lastAttackTime = Time.time;
            _comboIndex = NetCombatRules.GetNextComboIndex(_comboIndex);

            NetWildMonster nearestMonster = FindNearestLivingMonster();
            NetPlayerCombat nearestPlayer = FindNearestLivingPlayer();
            if (nearestPlayer != null && (nearestMonster == null ||
                (nearestPlayer.transform.position - transform.position).sqrMagnitude <
                (nearestMonster.transform.position - transform.position).sqrMagnitude))
            {
                nearestPlayer.ApplyDamage(damage);
                return;
            }

            if (nearestMonster != null)
            {
                nearestMonster.TakeDamage(damage, OwnerClientId);
                return;
            }

            NetLandManager landManager = FindAnyObjectByType<NetLandManager>();
            if (landManager != null)
            {
                landManager.TryDamageNearestEnemyWall(OwnerClientId, transform.position, transform.forward, damage);
            }
        }

        /// <summary>
        /// Server-only damage entry point used by wild monsters and player melee.
        /// </summary>
        public void ApplyDamage(float amount)
        {
            if (!IsServer || !IsSpawned || !IsAlive || IsRespawnProtected || amount <= 0f ||
                float.IsNaN(amount) || float.IsInfinity(amount))
            {
                return;
            }

            CancelTeleportCast();
            _health.Value = Mathf.Max(0f, _health.Value - amount);
            if (_health.Value <= 0f)
            {
                RespawnAtHouse();
            }
        }

        private NetWildMonster FindNearestLivingMonster()
        {
            NetWildMonster nearest = null;
            float nearestDistanceSquared = NetCombatRules.AttackRange * NetCombatRules.AttackRange;
            Vector3 origin = transform.position;
            NetWildMonster[] monsters = FindObjectsByType<NetWildMonster>(FindObjectsInactive.Exclude);

            for (int i = 0; i < monsters.Length; i++)
            {
                NetWildMonster monster = monsters[i];
                if (monster == null || !monster.IsSpawned || !monster.IsAlive)
                {
                    continue;
                }

                if (!IsTargetInFront(monster.transform.position))
                {
                    continue;
                }

                float distanceSquared = (monster.transform.position - origin).sqrMagnitude;
                if (distanceSquared > nearestDistanceSquared)
                {
                    continue;
                }

                nearest = monster;
                nearestDistanceSquared = distanceSquared;
            }

            return nearest;
        }

        private NetPlayerCombat FindNearestLivingPlayer()
        {
            NetPlayerCombat nearest = null;
            float nearestDistanceSquared = NetCombatRules.AttackRange * NetCombatRules.AttackRange;
            Vector3 origin = transform.position;
            NetPlayerCombat[] players = FindObjectsByType<NetPlayerCombat>(FindObjectsInactive.Exclude);

            for (int i = 0; i < players.Length; i++)
            {
                NetPlayerCombat player = players[i];
                if (player == null || player == this || !player.IsSpawned || !player.IsAlive || player.IsRespawnProtected)
                {
                    continue;
                }

                if (!IsTargetInFront(player.transform.position))
                {
                    continue;
                }

                float distanceSquared = (player.transform.position - origin).sqrMagnitude;
                if (distanceSquared > nearestDistanceSquared)
                {
                    continue;
                }

                nearest = player;
                nearestDistanceSquared = distanceSquared;
            }

            return nearest;
        }

        private bool IsTargetInFront(Vector3 targetPosition)
        {
            Vector3 toTarget = targetPosition - transform.position;
            toTarget.y = 0f;
            if (toTarget.sqrMagnitude <= 0.0001f)
            {
                return true;
            }

            Vector3 forward = transform.forward;
            forward.y = 0f;
            if (forward.sqrMagnitude <= 0.0001f)
            {
                return true;
            }

            return Vector3.Dot(forward.normalized, toTarget.normalized) > NetCombatRules.AttackFacingDotMin;
        }

        private void RespawnAtHouse()
        {
            CancelTeleportCast();
            ServerSetMounted(false);
            Vector3 respawnPosition = ResolveRespawnPosition();
            _health.Value = NetCombatRules.MaxHealth;
            _energy.Value = MaxEnergy;
            _respawnProtectedUntil = Time.time + NetCombatRules.RespawnProtectionSeconds;
            transform.position = respawnPosition;

            if (IsOwner)
            {
                TeleportLocal(respawnPosition);
            }
            else
            {
                TeleportOwnerRpc(respawnPosition);
            }
        }

        private Vector3 ResolveRespawnPosition()
        {
            if (NetBuilder.TryGetServerHomePlacement(
                    OwnerClientId,
                    out Vector3 homePosition,
                    out Quaternion homeRotation,
                    out Vector3 homeVisualSize))
            {
                if (TryFindRespawnPosition(homePosition, homeRotation, homeVisualSize, out Vector3 position))
                {
                    return position;
                }
            }

            return _hasInitialPosition ? _initialPosition : transform.position;
        }

        private bool TryFindRespawnPosition(
            Vector3 homePosition,
            Quaternion homeRotation,
            Vector3 visualSize,
            out Vector3 position)
        {
            position = default;
            float halfHeight = Mathf.Max(0f, visualSize.y) * 0.5f;
            float halfWidth = Mathf.Max(0f, visualSize.x) * 0.5f;
            float halfDepth = Mathf.Max(0f, visualSize.z) * 0.5f;
            float homeMinY = homePosition.y - halfHeight;
            CharacterController controller = GetComponent<CharacterController>();
            float radius = controller != null ? Mathf.Max(0.01f, controller.radius) : 0.5f;
            float height = controller != null ? Mathf.Max(0.01f, controller.height) : 2f;
            Vector3 center = controller != null ? controller.center : Vector3.zero;
            float skinWidth = controller != null ? Mathf.Max(0f, controller.skinWidth) : 0.08f;

            Vector3 forward = homeRotation * Vector3.forward;
            forward.y = 0f;
            forward = forward.sqrMagnitude > 0.001f ? forward.normalized : Vector3.forward;

            for (int directionIndex = 0; directionIndex < 8; directionIndex++)
            {
                Vector3 direction = Quaternion.AngleAxis(directionIndex * 45f, Vector3.up) * forward;
                Vector3 localDirection = Quaternion.Inverse(homeRotation) * direction;
                float projectedBounds =
                    halfWidth * Mathf.Abs(localDirection.x) +
                    halfDepth * Mathf.Abs(localDirection.z);
                float offset = projectedBounds + RespawnClearance + radius;

                for (int distanceStep = 0; distanceStep < 4; distanceStep++)
                {
                    Vector3 groundProbe = homePosition +
                                          direction * (offset + distanceStep * radius * 2f);
                    if (!TryGetGroundPoint(
                            groundProbe,
                            homeMinY,
                            controller,
                            out Vector3 groundPoint,
                            out Collider groundCollider))
                    {
                        continue;
                    }

                    Vector3 candidate = new Vector3(
                        groundProbe.x,
                        groundPoint.y + height * 0.5f - center.y + skinWidth,
                        groundProbe.z);
                    if (HasClearance(candidate, radius, height, center, groundCollider, controller))
                    {
                        position = candidate;
                        return true;
                    }
                }
            }

            return false;
        }

        private bool TryGetGroundPoint(
            Vector3 groundProbe,
            float homeMinY,
            CharacterController controller,
            out Vector3 groundPoint,
            out Collider groundCollider)
        {
            groundPoint = default;
            groundCollider = null;
            RaycastHit[] hits = Physics.RaycastAll(
                groundProbe + Vector3.up * GroundProbeUp,
                Vector3.down,
                GroundProbeDown,
                Physics.DefaultRaycastLayers,
                QueryTriggerInteraction.Ignore);

            float closestDistance = float.PositiveInfinity;
            for (int i = 0; i < hits.Length; i++)
            {
                RaycastHit hit = hits[i];
                if (hit.collider == null ||
                    hit.collider == controller ||
                    hit.collider.transform == transform ||
                    hit.collider.transform.IsChildOf(transform) ||
                    hit.normal.y < 0.5f ||
                    hit.point.y > homeMinY + 0.75f ||
                    hit.distance >= closestDistance)
                {
                    continue;
                }

                closestDistance = hit.distance;
                groundPoint = hit.point;
                groundCollider = hit.collider;
            }

            return groundCollider != null;
        }

        private bool HasClearance(
            Vector3 position,
            float radius,
            float height,
            Vector3 center,
            Collider groundCollider,
            CharacterController controller)
        {
            float capsuleRadius = Mathf.Max(0.01f, radius - 0.08f);
            float halfSegment = Mathf.Max(0f, height * 0.5f - capsuleRadius);
            Vector3 capsuleCenter = position + center;
            Collider[] overlaps = Physics.OverlapCapsule(
                capsuleCenter - Vector3.up * halfSegment,
                capsuleCenter + Vector3.up * halfSegment,
                capsuleRadius,
                Physics.DefaultRaycastLayers,
                QueryTriggerInteraction.Ignore);

            for (int i = 0; i < overlaps.Length; i++)
            {
                Collider overlap = overlaps[i];
                if (overlap == null || overlap == groundCollider || overlap == controller)
                {
                    continue;
                }

                if (overlap.transform == transform || overlap.transform.IsChildOf(transform))
                {
                    continue;
                }

                return false;
            }

            return true;
        }

        [Rpc(SendTo.Owner, InvokePermission = RpcInvokePermission.Server)]
        private void TeleportOwnerRpc(Vector3 position)
        {
            TeleportLocal(position);
        }

        private void TeleportLocal(Vector3 position)
        {
            CharacterController controller = GetComponent<CharacterController>();
            bool controllerWasEnabled = controller != null && controller.enabled;
            try
            {
                if (controllerWasEnabled)
                {
                    controller.enabled = false;
                }

                transform.position = position;
            }
            finally
            {
                if (controllerWasEnabled)
                {
                    controller.enabled = true;
                }
            }
        }

        private void OnGUI()
        {
            if (!IsSpawned || !IsOwner)
            {
                return;
            }

            const float width = 260f;
            const float rowHeight = 20f;
            int resourceCount = NetResourceGatherer.ResourceCount;
            float x = Screen.width - width - 20f;
            float y = 20f;
            bool showCast = _teleportCastRemaining.Value > 0f;
            bool showMessage = !string.IsNullOrEmpty(_captureMessage) && Time.time < _captureMessageUntil;
            bool showClanMessage = !string.IsNullOrEmpty(_clanMessage) && Time.time < _clanMessageUntil;
            float height = 24f + 110f + (showCast ? 22f : 0f) + (showMessage ? 22f : 0f) +
                           (showClanMessage ? 22f : 0f) + resourceCount * rowHeight + 8f;
            GUI.Box(new Rect(x, y, width, height), "Player");

            float lineY = y + 24f;
            GUI.Label(
                new Rect(x + 10f, lineY, width - 20f, 22f),
                $"Health: {_health.Value:0}/{MaxHealth:0}");
            lineY += 22f;
            GUI.Label(
                new Rect(x + 10f, lineY, width - 20f, 22f),
                $"Energy: {_energy.Value:0}/{MaxEnergy:0}");
            lineY += 22f;
            int clanLevel = _landPlayer != null ? _landPlayer.ClanLevel : 1;
            GUI.Label(
                new Rect(x + 10f, lineY, width - 20f, 22f),
                $"Clan Level: {clanLevel}");
            lineY += 22f;
            GUI.Label(
                new Rect(x + 10f, lineY, width - 20f, 22f),
                $"Captured: {_capturedSpecies.Count}");
            lineY += 22f;
            int ownedHorses = _builder != null ? _builder.OwnedHorseCount : 0;
            string stableStatus = _builder != null && _builder.HasStable ? "Stable" : "No Stable";
            GUI.Label(
                new Rect(x + 10f, lineY, width - 20f, 22f),
                $"Horses: {ownedHorses} ({stableStatus})");
            lineY += 22f;
            if (showCast)
            {
                GUI.Label(
                    new Rect(x + 10f, lineY, width - 20f, 22f),
                    $"Teleporting home in {Mathf.CeilToInt(_teleportCastRemaining.Value)}s");
                lineY += 22f;
            }
            if (showMessage)
            {
                GUI.Label(
                    new Rect(x + 10f, lineY, width - 20f, 22f),
                    _captureMessage);
                lineY += 22f;
            }
            if (showClanMessage)
            {
                GUI.Label(
                    new Rect(x + 10f, lineY, width - 20f, 22f),
                    _clanMessage);
                lineY += 22f;
            }

            for (int i = 0; i < resourceCount; i++)
            {
                string itemId = NetResourceGatherer.ResourceIdAt(i);
                int bag = _resourceGatherer != null ? _resourceGatherer.GetBagAmount(itemId) : 0;
                int clan = _resourceGatherer != null ? _resourceGatherer.GetClanStoreAmount(itemId) : 0;
                GUI.Label(
                    new Rect(x + 10f, lineY, width - 20f, rowHeight),
                    $"{itemId}  bag: {bag}  clan: {clan}");
                lineY += rowHeight;
            }

            if (!_showHelpPanel)
            {
                return;
            }

            const float panelWidth = 320f;
            const float panelRowHeight = 20f;
            bool showLastAction = !string.IsNullOrEmpty(_lastActionMessage) &&
                                  Time.time < _lastActionMessageUntil;
            NetLandManager landManager = FindAnyObjectByType<NetLandManager>();
            bool homePlaced = landManager != null &&
                              landManager.CountOwnedBy(OwnerClientId) > 0;
            List<Vector3> npcHousePositions = new List<Vector3>();
            List<string> gatherResources = new List<string>();
            NetNpc[] npcs = FindObjectsByType<NetNpc>(FindObjectsInactive.Exclude);
            for (int i = 0; i < npcs.Length; i++)
            {
                NetNpc npc = npcs[i];
                if (npc == null || !npc.IsSpawned || npc.OwnerId.Value != OwnerClientId)
                {
                    continue;
                }

                Vector3 housePosition = npc.HomePosition.Value;
                bool knownHouse = false;
                for (int j = 0; j < npcHousePositions.Count; j++)
                {
                    if ((npcHousePositions[j] - housePosition).sqrMagnitude < 0.0001f)
                    {
                        knownHouse = true;
                        break;
                    }
                }

                if (!knownHouse)
                {
                    npcHousePositions.Add(housePosition);
                }

                if (!npc.IsFemale.Value)
                {
                    continue;
                }

                string resourceName =
                    NpcHouseGatherResources.GetDisplayName(npc.GatherItemId.Value.ToString());
                if (!gatherResources.Contains(resourceName))
                {
                    gatherResources.Add(resourceName);
                }
            }

            string gatherResource = gatherResources.Count > 0
                ? string.Join(", ", gatherResources)
                : "None";
            float panelHeight = 24f + 22f + HelpKeyLines.Length * panelRowHeight + 10f + 22f +
                                9 * panelRowHeight + (showLastAction ? 40f : 0f) + 8f;
            float panelX = x - panelWidth - 10f;
            float panelY = 20f;
            GUI.Box(new Rect(panelX, panelY, panelWidth, panelHeight), "Help & Status");
            float panelLineY = panelY + 24f;
            GUI.Label(new Rect(panelX + 10f, panelLineY, panelWidth - 20f, 22f), "Keys");
            panelLineY += 22f;
            for (int i = 0; i < HelpKeyLines.Length; i++)
            {
                GUI.Label(
                    new Rect(panelX + 10f, panelLineY, panelWidth - 20f, panelRowHeight),
                    HelpKeyLines[i]);
                panelLineY += panelRowHeight;
            }

            panelLineY += 10f;
            GUI.Label(new Rect(panelX + 10f, panelLineY, panelWidth - 20f, 22f), "Status");
            panelLineY += 22f;
            GUI.Label(
                new Rect(panelX + 10f, panelLineY, panelWidth - 20f, panelRowHeight),
                $"Health: {_health.Value:0}/{MaxHealth:0}");
            panelLineY += panelRowHeight;
            GUI.Label(
                new Rect(panelX + 10f, panelLineY, panelWidth - 20f, panelRowHeight),
                $"Energy: {_energy.Value:0}/{MaxEnergy:0}");
            panelLineY += panelRowHeight;
            GUI.Label(
                new Rect(panelX + 10f, panelLineY, panelWidth - 20f, panelRowHeight),
                $"Clan Level: {clanLevel}");
            panelLineY += panelRowHeight;
            GUI.Label(
                new Rect(panelX + 10f, panelLineY, panelWidth - 20f, panelRowHeight),
                $"Captured monsters: {_capturedSpecies.Count}");
            panelLineY += panelRowHeight;
            GUI.Label(
                new Rect(panelX + 10f, panelLineY, panelWidth - 20f, panelRowHeight),
                $"Horses: {ownedHorses}");
            panelLineY += panelRowHeight;
            GUI.Label(
                new Rect(panelX + 10f, panelLineY, panelWidth - 20f, panelRowHeight),
                $"Mounted: {(_isMounted.Value ? "Yes" : "No")}");
            panelLineY += panelRowHeight;
            GUI.Label(
                new Rect(panelX + 10f, panelLineY, panelWidth - 20f, panelRowHeight),
                $"Home placed: {(homePlaced ? "Yes" : "No")}");
            panelLineY += panelRowHeight;
            GUI.Label(
                new Rect(panelX + 10f, panelLineY, panelWidth - 20f, panelRowHeight),
                $"NPC houses: {npcHousePositions.Count}");
            panelLineY += panelRowHeight;
            GUI.Label(
                new Rect(panelX + 10f, panelLineY, panelWidth - 20f, panelRowHeight),
                $"Gather resource: {gatherResource}");
            panelLineY += panelRowHeight;
            if (showLastAction)
            {
                if (_helpMessageStyle == null)
                {
                    _helpMessageStyle = new GUIStyle(GUI.skin.label) { wordWrap = true };
                }

                GUI.Label(
                    new Rect(panelX + 10f, panelLineY, panelWidth - 20f, 40f),
                    _lastActionMessage,
                    _helpMessageStyle);
            }
        }
    }
}

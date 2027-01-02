using System.Collections.Generic;
using Civilization.Core;
using Civilization.Player;
using Civilization.World;
using Unity.Collections;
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
        private const float DodgeEnergyCost = 20f;
        private const float DodgeSpeed = 20f;
        private const float DodgeDuration = 0.18f;
        private const float DodgeInvulnerabilitySeconds = 0.3f;
        private const float DodgeCooldownSeconds = 0.8f;
        private const float BerryEnergyRestore = 20f;
        private const float HealingHerbHealthRestore = 25f;
        private const float HomeInteractRange = 3.5f;
        private const float TeleportCastSeconds = 5f;
        private const float CastMoveTolerance = 0.1f;
        private const float CastJumpTolerance = 0.08f;
        private const float WildCaptureRange = 4f;
        private const float BossCaptureRange = 6f;
        private const float HorseCaptureHpThreshold = 0.35f;
        private const float HorseCaptureSuccessChance = 0.7f;
        private const float CaptureMessageSeconds = 3f;
        private const float ClanMessageSeconds = 4f;
        private const float ActionMessageSeconds = 4f;
        private const float GateInteractionRange = 5f;
        private const float GateGuardClearance = 0.45f;
        private const float GateBossMaxHeight = 2.4f;
        private const float GateBossMaxWidth = 2.4f;
        private const float GateBossMaxDepth = 2.4f;
        private const float GateBossMinimumScale = 0.15f;
        private const float GateBossClearance = 0.25f;
        private const string DragonBossId = Civilization.Monsters.BossIds.Dragon;
        private const float DragonFlightDurationSeconds = 60f;
        private const float DragonLowEnergyWarningThreshold = 0.25f;
        private const float DragonLowHealthWarningThreshold = 0.25f;
        private const float DragonDepletedLockoutSeconds = 10f;
        private const float DragonLandingRechargePerSecond = 0.10f;
        private const float DragonShotEnergyCost = 0.15f;
        private const float DragonShotCooldownSeconds = 2f;
        private const float DragonEnergyEpsilon = 0.0001f;
        private const float DragonDefaultMaxHp = 200f;
        private const float DragonHealDurationSeconds = 90f;
        private const float DragonHpEpsilon = 0.0001f;
        private const float DragonFireRange = 18f;
        private const float DragonFireDamage = 25f;
        private const int DragonFireOverlapBufferSize = 64;
        private const float DragonFireVisualDuration = 0.18f;
        private const float DragonCallDistance = 3f;
        private const float DragonDismountSideOffset = 1.8f;
        private const string DragonMapPlaneName = "Plane (1)";
        private const float DragonLandingMapPadding = 6f;
        private const float DragonLandingSearchRadius = 90f;
        private const float DragonLandingSearchStep = 2.5f;
        private const int DragonLandingSearchDirections = 12;
        private const float DragonLandingClearanceRadius = 1f;
        private const float DragonLandingClearanceHeight = 2.2f;
        private const float DragonLandingProbeLift = 1f;
        private const float DragonLandingProbeDistance = 220f;
        private const float DragonLandingGroundNormal = 0.7f;
        private const int DragonLandingGroundBufferSize = 16;
        private const int DragonLandingOverlapBufferSize = 64;
        private static readonly Vector3 MountedDragonVisualOffset = new Vector3(0f, -0.45f, 0.25f);
        private static readonly Vector3 MountedDragonVisualScale = new Vector3(2.4f, 1f, 3.2f);
        private static readonly Vector3 CalledDragonVisualOffset = new Vector3(0f, -0.35f, 0f);
        private static readonly Color DragonVisualColor = new Color(0.62f, 0.14f, 0.1f);
        private static readonly Color DragonFireVisualColor = new Color(1f, 0.45f, 0.1f, 1f);
        private static readonly Color DragonHpBarColor = new Color(0.78f, 0.18f, 0.16f);
        private static readonly Color DragonEnergyBarColor = new Color(0.58f, 0.28f, 0.78f);
        private static readonly Color DragonLowBarColor = new Color(0.92f, 0.48f, 0.12f);
        private static readonly Color DragonLowTextColor = new Color(1f, 0.82f, 0.25f);
        private static readonly Color DragonBarBackgroundColor = new Color(0.12f, 0.12f, 0.12f, 0.9f);
        private static readonly Color DragonPanelBackgroundColor = new Color(0.05f, 0.05f, 0.05f, 0.72f);
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        private const int TestSpawnDog = 1;
        private const int TestSpawnBird = 2;
        private const int TestSpawnHorse = 3;
        private const int TestSpawnBoss = 4;
#endif

        private static readonly string[] HelpKeyLines =
        {
            "W/A/S/D - Move",
            "Q / Alt - Dodge (20 Energy)",
            "E - Gather resource",
            "M - Deposit bag to clan store",
            "O - Withdraw clan store to bag",
            "J - Attack (monsters/guards)",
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
            "X - Call / Dismiss Dragon",
            "Z - Mount / Dismount Dragon",
            "Space - Take off / ascend on Dragon",
            "LeftCtrl - Descend on Dragon",
            "J - Dragon fire while mounted",
            "L - Buy standing hex",
            "R - Repair nearest wall",
            "U - Upgrade clan",
            "P - Gate assignments",
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            "F1 - Test spawn Dog (host)",
            "F2 - Test spawn Bird (host)",
            "F3 - Test spawn Horse (host)",
            "F4 - Test spawn next ground boss (host)",
            "F5 - Test night raid (host)",
#endif
            "H - Toggle help panel"
        };

        private readonly NetworkList<int> _capturedSpecies = new NetworkList<int>(
            default,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        private readonly NetworkList<FixedString64Bytes> _capturedBossIds =
            new NetworkList<FixedString64Bytes>(
                default,
                NetworkVariableReadPermission.Everyone,
                NetworkVariableWritePermission.Server);

        private readonly NetworkList<FixedString64Bytes> _capturedBossNames =
            new NetworkList<FixedString64Bytes>(
                default,
                NetworkVariableReadPermission.Everyone,
                NetworkVariableWritePermission.Server);

        private readonly NetworkVariable<FixedString64Bytes> _gateBossId =
            new NetworkVariable<FixedString64Bytes>(
                default,
                NetworkVariableReadPermission.Everyone,
                NetworkVariableWritePermission.Server);

        private readonly NetworkVariable<FixedString64Bytes> _playerName =
            new NetworkVariable<FixedString64Bytes>(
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
        private bool _showGatePanel;
        private bool _previousCursorVisible;
        private CursorLockMode _previousCursorLockState;
        private SimpleFollowCamera _blockedGateCamera;
        private NetLandManager _gateLandManager;
        private HexGridManager _gateGridManager;
        private NetWildMonster _gateBossDisplay;
        private bool _hasRememberedGateBossFrame;
        private GateFrame _rememberedGateBossFrame;
        private readonly Collider[] _gateObstacleResults = new Collider[128];
        private GUIStyle _helpMessageStyle;
        private GUIStyle _dragonBarLabelStyle;
        private GUIStyle _dragonStatusStyle;
        private GUIStyle _dragonRecoveryStyle;
        private float _dragonHpDisplay;
        private float _dragonEnergyDisplay;
        private bool _dragonHudInitialized;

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

        private readonly NetworkVariable<int> _dragonPhase = new NetworkVariable<int>(
            (int)DragonFlightPhase.Stored,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        private readonly NetworkVariable<Vector3> _dragonCalledPosition = new NetworkVariable<Vector3>(
            default,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        private readonly NetworkVariable<float> _dragonEnergy = new NetworkVariable<float>(
            1f,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        private readonly NetworkVariable<float> _dragonHp = new NetworkVariable<float>(
            DragonDefaultMaxHp,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        private readonly NetworkVariable<float> _dragonMaxHp = new NetworkVariable<float>(
            DragonDefaultMaxHp,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        private int _comboIndex;
        private float _lastAttackTime = float.NegativeInfinity;
        private float _dodgeReadyTime = float.NegativeInfinity;
        private float _dodgeEndTime = float.NegativeInfinity;
        private float _dodgeInvulnerableUntil = float.NegativeInfinity;
        private float _respawnProtectedUntil = float.NegativeInfinity;
        private Vector3 _initialPosition;
        private bool _hasInitialPosition;
        private NetResourceGatherer _resourceGatherer;
        private NetLandPlayer _landPlayer;
        private NetBuilder _builder;
        private ThirdPersonLandMover _mover;
        private GameObject _mountedVisual;
        private GameObject _dragonVisual;
        private GameObject _fireVfx;
        private Material _fireVfxMaterial;
        private float _fireVfxRemaining;
        private CharacterController _characterController;
        private DragonFlightSession _dragonSession;
        private DragonLandingResolver _dragonLandingResolver;
        private HexGridManager _dragonGridManager;
        private Bounds _dragonMapBounds;
        private bool _hasDragonMapBounds;
        private readonly HashSet<NetWildMonster> _dragonFireTargets = new HashSet<NetWildMonster>();
        private readonly Collider[] _dragonFireOverlapHits = new Collider[DragonFireOverlapBufferSize];
        private bool _isTeleportCasting;
        private bool _dragonDowned;
        private float _teleportCastEndTime;
        private Vector3 _teleportCastAnchor;

        public float Health => _health.Value;
        public float MaxHealth => NetCombatRules.MaxHealth;
        public float Energy => _energy.Value;
        public float MaxEnergyValue => MaxEnergy;
        public int ClanLevel => _landPlayer != null ? _landPlayer.ClanLevel : 1;
        private ulong OwnOwnerKey => NetPlayerIdentity.ResolveOwnerKey(this);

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
        public bool IsDragonActive => (DragonFlightPhase)_dragonPhase.Value != DragonFlightPhase.Stored;
        public float DragonHealth => _dragonHp.Value;
        public float DragonMaxHealth => _dragonMaxHp.Value;
        public bool IsDragonMounted
        {
            get
            {
                DragonFlightPhase phase = (DragonFlightPhase)_dragonPhase.Value;
                return phase == DragonFlightPhase.MountedGrounded ||
                       phase == DragonFlightPhase.Flying ||
                       phase == DragonFlightPhase.ForcedGlide;
            }
        }
        public bool IsRespawnProtected => Time.time < _respawnProtectedUntil;
        public bool IsInvulnerable => Time.time < _dodgeInvulnerableUntil;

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
            if (IsOwner && _mover != null)
            {
                _mover.NetworkDragonLandingRequested += HandleNetworkDragonLandingRequested;
            }

            _characterController = GetComponent<CharacterController>();
            _dragonSession = new DragonFlightSession(new DragonFlightSettings(
                DragonFlightDurationSeconds,
                DragonLowEnergyWarningThreshold,
                DragonDepletedLockoutSeconds,
                DragonLandingRechargePerSecond,
                DragonShotEnergyCost,
                DragonShotCooldownSeconds));
            _dragonLandingResolver = new DragonLandingResolver();

            _isMounted.OnValueChanged += HandleMountedChanged;
            RefreshMountedVisual(_isMounted.Value);
            if (IsOwner && _mover != null)
            {
                _mover.SetNetworkMounted(_isMounted.Value);
            }

            _dragonPhase.OnValueChanged += HandleDragonPhaseChanged;
            _dragonCalledPosition.OnValueChanged += HandleDragonCalledPositionChanged;
            RefreshDragonVisual(_dragonPhase.Value);
            RefreshDragonOwnerState();

            if (!IsServer)
            {
                return;
            }

            _health.Value = NetCombatRules.MaxHealth;
            _energy.Value = MaxEnergy;
            _playerName.Value = default;
            NetButtons netButtons = FindAnyObjectByType<NetButtons>();
            if (netButtons != null &&
                netButtons.TryGetPlayerName(OwnerClientId, out string playerName))
            {
                _playerName.Value = new FixedString64Bytes(playerName);
            }
            _comboIndex = 0;
            _lastAttackTime = float.NegativeInfinity;
            _dodgeReadyTime = float.NegativeInfinity;
            _dodgeEndTime = float.NegativeInfinity;
            _dodgeInvulnerableUntil = float.NegativeInfinity;
            _respawnProtectedUntil = float.NegativeInfinity;
            _initialPosition = transform.position;
            _hasInitialPosition = true;
            _isTeleportCasting = false;
            _teleportCastRemaining.Value = 0f;
            _capturedSpecies.Clear();
            _capturedBossIds.Clear();
            _capturedBossNames.Clear();
            _gateBossId.Value = default;
            DestroyGateBossDisplay();
            _hasRememberedGateBossFrame = false;
            _isMounted.Value = false;
            _dragonMaxHp.Value = ResolveDragonMaxHp();
            _dragonHp.Value = _dragonMaxHp.Value;
            _dragonSession.ResetToStoredFull();
            _dragonEnergy.Value = _dragonSession.Energy;
            _dragonCalledPosition.Value = default;
            _dragonPhase.Value = (int)DragonFlightPhase.Stored;
            _dragonDowned = false;
            DestroyDragonVisual();
            RefreshDragonOwnerState();
        }

        public override void OnNetworkDespawn()
        {
            if (IsServer)
            {
                DestroyGateBossDisplay();
            }

            CloseGatePanel();
            _gateLandManager = null;
            _gateGridManager = null;
            _isMounted.OnValueChanged -= HandleMountedChanged;
            _dragonPhase.OnValueChanged -= HandleDragonPhaseChanged;
            _dragonCalledPosition.OnValueChanged -= HandleDragonCalledPositionChanged;
            if (IsOwner && _mover != null)
            {
                _mover.NetworkDragonLandingRequested -= HandleNetworkDragonLandingRequested;
                _mover.SetNetworkDragonState(false, false, DragonFlightPhase.Stored);
            }

            if (_mountedVisual != null)
            {
                Destroy(_mountedVisual);
                _mountedVisual = null;
            }

            DestroyDragonVisual();
            DestroyDragonFireVisual();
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

        private void HandleDragonPhaseChanged(int previousValue, int currentValue)
        {
            RefreshDragonVisual(currentValue);
            RefreshDragonOwnerState();
        }

        private void HandleDragonCalledPositionChanged(Vector3 previousValue, Vector3 currentValue)
        {
            if ((DragonFlightPhase)_dragonPhase.Value == DragonFlightPhase.Called)
            {
                RefreshDragonVisual(_dragonPhase.Value);
            }
        }

        private void RefreshDragonOwnerState()
        {
            if (!IsOwner || _mover == null)
            {
                return;
            }

            DragonFlightPhase phase = (DragonFlightPhase)_dragonPhase.Value;
            _mover.SetNetworkDragonState(
                phase != DragonFlightPhase.Stored,
                IsDragonMountedPhase(phase),
                phase);
        }

        private void HandleNetworkDragonLandingRequested()
        {
            if (!IsOwner || !IsSpawned)
            {
                return;
            }

            RequestDragonLandingRpc();
        }

        private static bool IsDragonMountedPhase(DragonFlightPhase phase)
        {
            return phase == DragonFlightPhase.MountedGrounded ||
                   phase == DragonFlightPhase.Flying ||
                   phase == DragonFlightPhase.ForcedGlide;
        }

        private void RefreshDragonVisual(int phaseValue)
        {
            DragonFlightPhase phase = (DragonFlightPhase)phaseValue;
            if (phase == DragonFlightPhase.Stored)
            {
                DestroyDragonVisual();
                return;
            }

            if (_dragonVisual == null)
            {
                _dragonVisual = CreateVisualCube(
                    transform,
                    "Dragon Runtime Visual",
                    MountedDragonVisualOffset,
                    MountedDragonVisualScale,
                    DragonVisualColor);
            }

            if (_dragonVisual == null)
            {
                return;
            }

            if (phase == DragonFlightPhase.Called)
            {
                if (_dragonVisual.transform.parent != null)
                {
                    _dragonVisual.transform.SetParent(null, true);
                }

                _dragonVisual.transform.SetPositionAndRotation(
                    _dragonCalledPosition.Value + CalledDragonVisualOffset,
                    Quaternion.Euler(0f, transform.eulerAngles.y, 0f));
                _dragonVisual.transform.localScale = MountedDragonVisualScale;
                return;
            }

            _dragonVisual.transform.SetParent(transform, false);
            _dragonVisual.transform.localPosition = MountedDragonVisualOffset;
            _dragonVisual.transform.localRotation = Quaternion.identity;
            _dragonVisual.transform.localScale = MountedDragonVisualScale;
        }

        private void DestroyDragonVisual()
        {
            if (_dragonVisual == null)
            {
                return;
            }

            Destroy(_dragonVisual);
            _dragonVisual = null;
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
            UpdateDragonFireVisual(Time.deltaTime);

            if (IsSpawned && IsServer)
            {
                UpdateTeleportCast();
                UpdateGateBoss();
                UpdateDragonSession();
            }

            if (!IsSpawned || !IsOwner)
            {
                return;
            }

            UpdateDragonHudSmoothing(Time.deltaTime);

            Keyboard keyboard = Keyboard.current;
            if (keyboard == null)
            {
                return;
            }

            if (keyboard.qKey.wasPressedThisFrame ||
                keyboard.leftAltKey.wasPressedThisFrame ||
                keyboard.rightAltKey.wasPressedThisFrame)
            {
                RequestDodgeRpc();
            }

            if (keyboard.jKey.wasPressedThisFrame)
            {
                if (IsDragonMounted)
                {
                    RequestDragonFireRpc();
                }
                else
                {
                    RequestAttackRpc();
                }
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

            if (keyboard.xKey.wasPressedThisFrame)
            {
                RequestDragonXActionRpc();
            }

            if (keyboard.zKey.wasPressedThisFrame)
            {
                RequestDragonZActionRpc();
            }

            if (keyboard.spaceKey.wasPressedThisFrame &&
                (DragonFlightPhase)_dragonPhase.Value == DragonFlightPhase.MountedGrounded)
            {
                RequestDragonTakeOffRpc();
            }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
            if (keyboard.f1Key.wasPressedThisFrame)
            {
                RequestTestSpawnRpc(TestSpawnDog);
            }

            if (keyboard.f2Key.wasPressedThisFrame)
            {
                RequestTestSpawnRpc(TestSpawnBird);
            }

            if (keyboard.f3Key.wasPressedThisFrame)
            {
                RequestTestSpawnRpc(TestSpawnHorse);
            }

            if (keyboard.f4Key.wasPressedThisFrame)
            {
                RequestTestSpawnRpc(TestSpawnBoss);
            }

            if (keyboard.f5Key.wasPressedThisFrame)
            {
                RequestTestNightRaidRpc();
            }
#endif

            if (keyboard.hKey.wasPressedThisFrame)
            {
                _showHelpPanel = !_showHelpPanel;
            }

            bool nearOwnGate = TryGetOwnGateFrame(out GateFrame ownGateFrame) &&
                               GateAssignmentRules.IsNearGate(
                                   transform.position,
                                   ownGateFrame,
                                   GateInteractionRange);
            if (_showGatePanel && !nearOwnGate)
            {
                CloseGatePanel();
            }

            if (keyboard.pKey.wasPressedThisFrame && nearOwnGate)
            {
                if (_showGatePanel)
                {
                    CloseGatePanel();
                }
                else
                {
                    OpenGatePanel();
                }
            }
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        private void RequestTestSpawnRpc(int spawnKind)
        {
            if (!IsServer || !IsSpawned)
            {
                return;
            }

            NetworkManager manager = NetworkManager.Singleton;
            if (manager == null || !manager.IsHost || OwnerClientId != manager.LocalClientId)
            {
                return;
            }

            NetCombatSpawner spawner = FindAnyObjectByType<NetCombatSpawner>();
            if (spawner == null)
            {
                Debug.LogError("[NetPlayerCombat] Test spawn failed: no NetCombatSpawner in the scene.");
                return;
            }

            spawner.ServerTestSpawn(spawnKind, transform);
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        private void RequestTestNightRaidRpc()
        {
            if (!IsServer || !IsSpawned)
            {
                return;
            }

            NetworkManager manager = NetworkManager.Singleton;
            if (manager == null || !manager.IsHost || OwnerClientId != manager.LocalClientId)
            {
                return;
            }

            NetCombatSpawner spawner = FindAnyObjectByType<NetCombatSpawner>();
            if (spawner == null)
            {
                Debug.LogError("[NetPlayerCombat] Test night raid failed: no NetCombatSpawner in the scene.");
                return;
            }

            spawner.ServerStartTestNightRaid(OwnOwnerKey);
        }

        private bool TryGetOwnGateFrame(out GateFrame frame)
        {
            if (_gateLandManager == null)
            {
                _gateLandManager = FindAnyObjectByType<NetLandManager>();
            }

            if (_gateGridManager == null)
            {
                _gateGridManager = FindAnyObjectByType<HexGridManager>();
            }

            return NetNpc.TryGetGateFrame(
                _gateLandManager,
                _gateGridManager,
                OwnOwnerKey,
                out frame);
        }

        private void OpenGatePanel()
        {
            if (_showGatePanel)
            {
                return;
            }

            _showGatePanel = true;
            _previousCursorVisible = Cursor.visible;
            _previousCursorLockState = Cursor.lockState;
            Cursor.visible = true;
            Cursor.lockState = CursorLockMode.None;
            _blockedGateCamera = FindAnyObjectByType<SimpleFollowCamera>();
            if (_blockedGateCamera != null)
            {
                _blockedGateCamera.SetPointerInputBlocked(true);
            }
        }

        private void CloseGatePanel()
        {
            if (!_showGatePanel)
            {
                return;
            }

            _showGatePanel = false;
            if (_blockedGateCamera != null)
            {
                _blockedGateCamera.SetPointerInputBlocked(false);
                _blockedGateCamera = null;
            }

            Cursor.visible = _previousCursorVisible;
            Cursor.lockState = _previousCursorLockState;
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

            if ((_dragonSession != null && _dragonSession.HasActiveDragon) ||
                IsDragonActive ||
                (_mover != null && _mover.IsDragonActive))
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
        private void RequestDragonXActionRpc()
        {
            if (!IsServer || !IsSpawned || _dragonSession == null)
            {
                return;
            }

            switch (_dragonSession.Phase)
            {
                case DragonFlightPhase.Stored:
                    ServerTryCallDragon();
                    break;
                case DragonFlightPhase.Called:
                    ServerTryDismissDragon();
                    break;
                default:
                    ShowCaptureMessageRpc("Land and dismount the Dragon first");
                    break;
            }
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        private void RequestDragonZActionRpc()
        {
            if (!IsServer || !IsSpawned || _dragonSession == null)
            {
                return;
            }

            switch (_dragonSession.Phase)
            {
                case DragonFlightPhase.Called:
                    ServerTryMountDragon();
                    break;
                case DragonFlightPhase.MountedGrounded:
                    ServerTryDismountDragon();
                    break;
                case DragonFlightPhase.Flying:
                case DragonFlightPhase.ForcedGlide:
                    ShowCaptureMessageRpc("Land before dismounting");
                    break;
                case DragonFlightPhase.Stored:
                    if (HasCapturedDragon())
                    {
                        ShowCaptureMessageRpc("Call the Dragon first (X)");
                    }
                    break;
            }
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        private void RequestDragonTakeOffRpc()
        {
            if (!IsServer || !IsSpawned || _dragonSession == null)
            {
                return;
            }

            if (_dragonSession.Phase != DragonFlightPhase.MountedGrounded)
            {
                return;
            }

            if (_dragonSession.IsLockedOut)
            {
                ShowCaptureMessageRpc($"Dragon is resting ({_dragonSession.LockoutRemaining:0.0}s)");
                return;
            }

            if (_dragonSession.Energy <= DragonEnergyEpsilon)
            {
                ShowCaptureMessageRpc("Dragon is out of energy");
                return;
            }

            if (!_dragonSession.TryTakeOff())
            {
                ShowCaptureMessageRpc("Dragon cannot take off yet");
                return;
            }

            SyncDragonEnergyFromSession();
            ServerSetDragonPhase(DragonFlightPhase.Flying);
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        private void RequestDragonLandingRpc()
        {
            if (!IsServer || !IsSpawned || _dragonSession == null)
            {
                return;
            }

            ServerTryLandDragon();
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        private void RequestDragonFireRpc()
        {
            if (!IsServer || !IsSpawned || _dragonSession == null)
            {
                return;
            }

            if (!_dragonSession.IsMounted)
            {
                return;
            }

            if (!_dragonSession.TryFire())
            {
                ShowDragonFireRefusal();
                return;
            }

            SyncDragonEnergyFromSession();
            ServerSetDragonPhase(_dragonSession.Phase);
            ServerResolveDragonFireBurst();
        }

        private bool ServerTryLandDragon()
        {
            if (_dragonSession == null || !_dragonSession.IsAirborneMounted)
            {
                return false;
            }

            if (!TryResolveDragonSafeGround(transform.position, out Vector3 safePosition))
            {
                return false;
            }

            if (!_dragonSession.TryLand())
            {
                return false;
            }

            if (_dragonDowned)
            {
                _dragonSession.TryDismount();
                _dragonDowned = false;
                ServerMovePlayerToPosition(safePosition);
                ServerCleanupDragonPreserveTimers();
                ShowCaptureMessageRpc("Dragon is down - stored for recovery");
                return true;
            }

            _dragonCalledPosition.Value = safePosition;
            ServerMovePlayerToPosition(safePosition);
            ServerSetDragonPhase(DragonFlightPhase.MountedGrounded);
            return true;
        }

        private void ShowDragonFireRefusal()
        {
            if (_dragonSession == null)
            {
                return;
            }

            if (_dragonSession.IsGliding)
            {
                ShowCaptureMessageRpc("Dragon is gliding - cannot fire");
            }
            else if (_dragonSession.IsLockedOut)
            {
                ShowCaptureMessageRpc($"Dragon is resting ({_dragonSession.LockoutRemaining:0.0}s)");
            }
            else if (_dragonSession.CooldownRemaining > 0f)
            {
                ShowCaptureMessageRpc($"Dragon fire recharging ({_dragonSession.CooldownRemaining:0.0}s)");
            }
            else
            {
                ShowCaptureMessageRpc("Not enough Dragon energy");
            }
        }

        private void ServerResolveDragonFireBurst()
        {
            _dragonFireTargets.Clear();
            Vector3 origin = transform.position;
            int hitCount = Physics.OverlapSphereNonAlloc(
                origin,
                DragonFireRange,
                _dragonFireOverlapHits,
                ~0,
                QueryTriggerInteraction.Ignore);
            Vector3 forward = transform.forward;
            forward.y = 0f;
            forward = forward.sqrMagnitude > 0.001f ? forward.normalized : Vector3.forward;
            Vector3 nearestTargetPoint = origin + forward * Mathf.Min(DragonFireRange, 8f);
            float nearestDistanceSquared = float.PositiveInfinity;
            bool damagedAnyTarget = false;

            for (int i = 0; i < hitCount; i++)
            {
                Collider hit = _dragonFireOverlapHits[i];
                if (hit == null)
                {
                    continue;
                }

                NetWildMonster monster = hit.GetComponentInParent<NetWildMonster>();
                if (monster == null || !_dragonFireTargets.Add(monster))
                {
                    continue;
                }

                if (!monster.IsAlive ||
                    monster.IsBoss ||
                    monster.IsGateDisplay ||
                    monster.Species != Civilization.Monsters.MonsterSpecies.Dog)
                {
                    continue;
                }

                Vector3 monsterPosition = monster.transform.position;
                float monsterDx = monsterPosition.x - origin.x;
                float monsterDz = monsterPosition.z - origin.z;
                float monsterDistanceSquared = monsterDx * monsterDx + monsterDz * monsterDz;
                if (monsterDistanceSquared > DragonFireRange * DragonFireRange)
                {
                    continue;
                }

                monster.TakeDamage(DragonFireDamage, OwnOwnerKey);
                damagedAnyTarget = true;
                if (monsterDistanceSquared < nearestDistanceSquared)
                {
                    nearestDistanceSquared = monsterDistanceSquared;
                    nearestTargetPoint = monsterPosition;
                }
            }

            NetPlayerCombat[] players = FindObjectsByType<NetPlayerCombat>(FindObjectsInactive.Exclude);
            for (int i = 0; i < players.Length; i++)
            {
                NetPlayerCombat player = players[i];
                if (player == null || player == this || !player.IsSpawned || !player.IsAlive)
                {
                    continue;
                }

                Vector3 playerPosition = player.transform.position;
                float playerDistanceSquared = (playerPosition - origin).sqrMagnitude;
                if (playerDistanceSquared > DragonFireRange * DragonFireRange)
                {
                    continue;
                }

                if (player.IsDragonMounted)
                {
                    if (player.DragonHealth <= 0f)
                    {
                        continue;
                    }

                    player.ApplyDragonDamage(DragonFireDamage);
                }
                else
                {
                    if (player.IsRespawnProtected)
                    {
                        continue;
                    }

                    player.ApplyDamage(DragonFireDamage);
                }

                damagedAnyTarget = true;
                float playerDx = playerPosition.x - origin.x;
                float playerDz = playerPosition.z - origin.z;
                float playerHorizontalDistanceSquared = playerDx * playerDx + playerDz * playerDz;
                if (playerHorizontalDistanceSquared < nearestDistanceSquared)
                {
                    nearestDistanceSquared = playerHorizontalDistanceSquared;
                    nearestTargetPoint = playerPosition;
                }
            }

            SpawnDragonFireVisual(origin, nearestTargetPoint, damagedAnyTarget);
            SpawnDragonFireVisualRpc(origin, nearestTargetPoint, damagedAnyTarget);
        }

        [Rpc(SendTo.NotServer, InvokePermission = RpcInvokePermission.Server)]
        private void SpawnDragonFireVisualRpc(Vector3 origin, Vector3 targetPoint, bool hitTarget)
        {
            SpawnDragonFireVisual(origin, targetPoint, hitTarget);
        }

        private void SpawnDragonFireVisual(Vector3 origin, Vector3 targetPoint, bool hitTarget)
        {
            DestroyDragonFireVisual();

            Vector3 direction = targetPoint - origin;
            direction.y = 0f;
            if (direction.sqrMagnitude < 0.001f)
            {
                direction = transform.forward;
                direction.y = 0f;
            }

            direction = direction.sqrMagnitude > 0.001f ? direction.normalized : Vector3.forward;
            float length = hitTarget
                ? Mathf.Clamp(Vector3.Distance(origin, targetPoint), 2f, DragonFireRange)
                : Mathf.Min(6f, DragonFireRange);
            Vector3 center = origin + direction * (length * 0.5f);
            center.y = origin.y + 0.15f;

            _fireVfx = GameObject.CreatePrimitive(PrimitiveType.Cube);
            _fireVfx.name = "Dragon Fire Burst";
            Collider collider = _fireVfx.GetComponent<Collider>();
            if (collider != null)
            {
                collider.enabled = false;
                Destroy(collider);
            }

            _fireVfx.transform.position = center;
            _fireVfx.transform.rotation = Quaternion.LookRotation(direction, Vector3.up);
            _fireVfx.transform.localScale = new Vector3(0.35f, 0.35f, Mathf.Max(0.5f, length));
            Renderer fireRenderer = _fireVfx.GetComponent<Renderer>();
            if (fireRenderer != null)
            {
                _fireVfxMaterial = fireRenderer.material;
                _fireVfxMaterial.color = DragonFireVisualColor;
            }

            _fireVfxRemaining = Mathf.Max(0.01f, DragonFireVisualDuration);
        }

        private void UpdateDragonFireVisual(float deltaTime)
        {
            if (_fireVfx == null)
            {
                return;
            }

            _fireVfxRemaining -= deltaTime;
            if (_fireVfxRemaining <= 0f)
            {
                DestroyDragonFireVisual();
            }
        }

        private void DestroyDragonFireVisual()
        {
            if (_fireVfx != null)
            {
                Destroy(_fireVfx);
                _fireVfx = null;
            }

            if (_fireVfxMaterial != null)
            {
                Destroy(_fireVfxMaterial);
                _fireVfxMaterial = null;
            }

            _fireVfxRemaining = 0f;
        }

        private bool HasCapturedDragon()
        {
            return HasCapturedBoss(DragonBossId);
        }

        private bool ServerTryCallDragon()
        {
            if (_dragonSession == null || _dragonSession.Phase != DragonFlightPhase.Stored)
            {
                return false;
            }

            if (!HasCapturedDragon())
            {
                ShowCaptureMessageRpc("Capture the Dragon first");
                return false;
            }

            if (IsDragonRecovering())
            {
                ShowCaptureMessageRpc(
                    $"Dragon is recovering ({GetDragonRecoverySecondsRemaining():0.0}s until full)");
                return false;
            }

            if (!IsAlive)
            {
                ShowCaptureMessageRpc("Cannot call Dragon while dead");
                return false;
            }

            if (_isMounted.Value || (_mover != null && _mover.IsMounted))
            {
                ShowCaptureMessageRpc("Dismount your horse first");
                return false;
            }

            if (TryGetDragonGateBlockReason(out string gateReason))
            {
                ShowCaptureMessageRpc(gateReason);
                return false;
            }

            if (!TryResolveDragonCallPosition(out Vector3 safePosition))
            {
                ShowCaptureMessageRpc("No safe ground for the Dragon");
                return false;
            }

            if (!_dragonSession.TryBeginCall())
            {
                return false;
            }

            _dragonCalledPosition.Value = safePosition;
            ServerSetDragonPhase(DragonFlightPhase.Called);
            return true;
        }

        private bool ServerTryDismissDragon()
        {
            if (_dragonSession == null || _dragonSession.Phase != DragonFlightPhase.Called)
            {
                return false;
            }

            if (!_dragonSession.TryDismissCall())
            {
                return false;
            }

            _dragonCalledPosition.Value = default;
            ServerSetDragonPhase(DragonFlightPhase.Stored);
            return true;
        }

        private bool ServerTryMountDragon()
        {
            if (_dragonSession == null || _dragonSession.Phase != DragonFlightPhase.Called)
            {
                return false;
            }

            if (!_dragonSession.TryMount())
            {
                return false;
            }

            Vector3 targetPosition = _dragonCalledPosition.Value;
            float dx = transform.position.x - targetPosition.x;
            float dz = transform.position.z - targetPosition.z;
            if (dx * dx + dz * dz > 0.0625f ||
                Mathf.Abs(transform.position.y - targetPosition.y) > 0.5f)
            {
                ServerMovePlayerToPosition(targetPosition);
            }

            ServerSetDragonPhase(DragonFlightPhase.MountedGrounded);
            return true;
        }

        private bool ServerTryDismountDragon()
        {
            if (_dragonSession == null || _dragonSession.Phase != DragonFlightPhase.MountedGrounded)
            {
                return false;
            }

            Vector3 dragonGroundPosition = transform.position;
            Vector3 exitPosition = dragonGroundPosition;
            bool hasExitPosition = false;
            Vector3 right = transform.right;
            right.y = 0f;
            if (right.sqrMagnitude > 0.001f)
            {
                right.Normalize();
                Vector3 preferredExit = dragonGroundPosition + right * DragonDismountSideOffset;
                hasExitPosition = TryResolveDragonSafeGround(preferredExit, out exitPosition);
            }

            if (!hasExitPosition)
            {
                hasExitPosition = TryResolveDragonSafeGround(dragonGroundPosition, out exitPosition);
            }

            if (!hasExitPosition)
            {
                ShowCaptureMessageRpc("No safe ground to dismount");
                return false;
            }

            if (!_dragonSession.TryDismount())
            {
                return false;
            }

            _dragonCalledPosition.Value = dragonGroundPosition;
            ServerMovePlayerToPosition(exitPosition);
            ServerSetDragonPhase(DragonFlightPhase.Called);
            return true;
        }

        private void ServerSetDragonPhase(DragonFlightPhase phase)
        {
            if (!IsServer || !IsSpawned)
            {
                return;
            }

            int phaseValue = (int)phase;
            if (_dragonPhase.Value != phaseValue)
            {
                _dragonPhase.Value = phaseValue;
            }
        }

        private void UpdateDragonSession()
        {
            if (!IsServer || !IsSpawned || _dragonSession == null)
            {
                return;
            }

            _dragonSession.Tick(Time.deltaTime);
            if (_dragonDowned && _dragonSession.Phase == DragonFlightPhase.Flying)
            {
                _dragonSession.TryForceGlide();
            }

            SyncDragonEnergyFromSession();
            TickDragonHealth(Time.deltaTime);
            ServerSetDragonPhase(_dragonSession.Phase);
            if (!_hasDragonMapBounds)
            {
                CacheDragonMapBounds();
            }
        }

        private void SyncDragonEnergyFromSession()
        {
            if (!IsServer || _dragonSession == null)
            {
                return;
            }

            _dragonEnergy.Value = _dragonSession.Energy;
        }

        private float ResolveDragonMaxHp()
        {
            NetCombatSpawner spawner = FindAnyObjectByType<NetCombatSpawner>();
            if (spawner != null &&
                spawner.TryGetDefinition(
                    DragonBossId,
                    out Civilization.Monsters.BossDefinition definition) &&
                definition != null &&
                definition.MaxHp > 0f &&
                !float.IsNaN(definition.MaxHp) &&
                !float.IsInfinity(definition.MaxHp))
            {
                return definition.MaxHp;
            }

            return DragonDefaultMaxHp;
        }

        private bool IsDragonRecovering()
        {
            return _dragonMaxHp.Value > 0f &&
                   _dragonHp.Value < _dragonMaxHp.Value - DragonHpEpsilon;
        }

        private float GetDragonRecoverySecondsRemaining()
        {
            float maxHp = Mathf.Max(0.01f, _dragonMaxHp.Value);
            float missingHp = Mathf.Max(0f, maxHp - _dragonHp.Value);
            return DragonHealDurationSeconds * missingHp / maxHp;
        }

        private void TickDragonHealth(float deltaTime)
        {
            if (!IsServer || _dragonSession == null ||
                !(deltaTime > 0f) || float.IsNaN(deltaTime) || float.IsInfinity(deltaTime))
            {
                return;
            }

            if (_dragonSession.Phase != DragonFlightPhase.Stored)
            {
                return;
            }

            float maxHp = Mathf.Max(0.01f, _dragonMaxHp.Value);
            float currentHp = _dragonHp.Value;
            if (currentHp >= maxHp - DragonHpEpsilon)
            {
                if (currentHp < maxHp)
                {
                    _dragonHp.Value = maxHp;
                }

                return;
            }

            float healPerSecond = maxHp / DragonHealDurationSeconds;
            _dragonHp.Value = Mathf.Min(maxHp, currentHp + healPerSecond * deltaTime);
        }

        private void ServerCleanupDragonPreserveTimers()
        {
            if (!IsServer || !IsSpawned)
            {
                return;
            }

            _dragonSession?.ReturnToStored();
            _dragonDowned = false;
            SyncDragonEnergyFromSession();
            DestroyDragonFireVisual();
            _dragonCalledPosition.Value = default;
            ServerSetDragonPhase(DragonFlightPhase.Stored);
        }

        private bool TryGetDragonGateBlockReason(out string reason)
        {
            reason = string.Empty;
            string assignedBossId = (_gateBossId.Value.ToString() ?? string.Empty).Trim();
            if (string.Equals(assignedBossId, DragonBossId, System.StringComparison.Ordinal))
            {
                reason = "Dragon is assigned to the gate";
                return true;
            }

            if (_gateBossDisplay != null &&
                _gateBossDisplay.IsSpawned &&
                _gateBossDisplay.IsGateDefender &&
                string.Equals(
                    (_gateBossDisplay.BossId ?? string.Empty).Trim(),
                    DragonBossId,
                    System.StringComparison.Ordinal) &&
                string.Equals(
                    _gateBossDisplay.GateDefenseStateDisplay,
                    "Down",
                    System.StringComparison.Ordinal))
            {
                reason = "Dragon is resting at the gate";
                return true;
            }

            return false;
        }

        private bool TryResolveDragonCallPosition(out Vector3 safePosition)
        {
            Vector3 forward = transform.forward;
            forward.y = 0f;
            forward = forward.sqrMagnitude > 0.001f ? forward.normalized : Vector3.forward;
            Vector3 preferred = transform.position + forward * Mathf.Max(0f, DragonCallDistance);
            if (TryResolveDragonSafeGround(preferred, out safePosition))
            {
                return true;
            }

            return TryResolveDragonSafeGround(transform.position, out safePosition);
        }

        private bool TryResolveDragonSafeGround(Vector3 origin, out Vector3 safePosition)
        {
            if (_dragonLandingResolver == null)
            {
                _dragonLandingResolver = new DragonLandingResolver();
            }

            if (_dragonGridManager == null)
            {
                _dragonGridManager = FindAnyObjectByType<HexGridManager>();
            }

            if (!_hasDragonMapBounds)
            {
                CacheDragonMapBounds();
            }

            DragonLandingSettings settings = new DragonLandingSettings(
                DragonLandingMapPadding,
                DragonLandingSearchRadius,
                DragonLandingSearchStep,
                DragonLandingSearchDirections,
                DragonLandingClearanceRadius,
                DragonLandingClearanceHeight,
                DragonLandingProbeLift,
                DragonLandingProbeDistance,
                DragonLandingGroundNormal,
                DragonLandingGroundBufferSize,
                DragonLandingOverlapBufferSize);
            return _dragonLandingResolver.TryFindNearestSafeGround(
                origin,
                _characterController,
                transform,
                _dragonGridManager,
                _hasDragonMapBounds,
                _dragonMapBounds,
                settings,
                out safePosition);
        }

        private void CacheDragonMapBounds()
        {
            if (!string.IsNullOrEmpty(DragonMapPlaneName))
            {
                GameObject plane = GameObject.Find(DragonMapPlaneName);
                Renderer planeRenderer = plane != null ? plane.GetComponent<Renderer>() : null;
                if (planeRenderer != null)
                {
                    _dragonMapBounds = planeRenderer.bounds;
                    _hasDragonMapBounds = _dragonMapBounds.size.x > 0f && _dragonMapBounds.size.z > 0f;
                    if (_hasDragonMapBounds)
                    {
                        return;
                    }
                }
            }

            if (_dragonGridManager == null)
            {
                _dragonGridManager = FindAnyObjectByType<HexGridManager>();
            }

            if (_dragonGridManager != null &&
                _dragonGridManager.Tiles != null &&
                _dragonGridManager.Tiles.Count > 0)
            {
                bool initialized = false;
                Bounds bounds = default;
                float radius = Mathf.Max(1f, _dragonGridManager.HexRadius);
                foreach (KeyValuePair<HexCoord, HexTileData> entry in _dragonGridManager.Tiles)
                {
                    Vector3 center = _dragonGridManager.HexToWorld(entry.Key);
                    Bounds tileBounds = new Bounds(center, new Vector3(radius * 2f, 1f, radius * 2f));
                    if (!initialized)
                    {
                        bounds = tileBounds;
                        initialized = true;
                    }
                    else
                    {
                        bounds.Encapsulate(tileBounds);
                    }
                }

                if (initialized)
                {
                    _dragonMapBounds = bounds;
                    _hasDragonMapBounds = true;
                }
            }
        }

        private void ServerMovePlayerToPosition(Vector3 position)
        {
            CharacterController controller = _characterController != null
                ? _characterController
                : GetComponent<CharacterController>();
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

            if (IsOwner)
            {
                TeleportLocal(position);
            }
            else
            {
                TeleportOwnerRpc(position);
            }
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        private void RequestCaptureWildMonsterRpc()
        {
            if (!IsServer || !IsSpawned || !IsAlive || _isMounted.Value || IsDragonMounted)
            {
                return;
            }

            NetWildMonster nearestAny = null;
            NetWildMonster nearestCapturable = null;
            float wildRangeSqr = WildCaptureRange * WildCaptureRange;
            float nearestAnySqr = float.PositiveInfinity;
            float nearestCapturableSqr = float.PositiveInfinity;
            NetWildMonster nearestBoss = null;
            NetWildMonster nearestCapturableBoss = null;
            float bossRangeSqr = BossCaptureRange * BossCaptureRange;
            float nearestBossSqr = float.PositiveInfinity;
            float nearestCapturableBossSqr = float.PositiveInfinity;
            Vector3 origin = transform.position;
            NetWildMonster[] monsters = FindObjectsByType<NetWildMonster>(FindObjectsInactive.Exclude);

            for (int i = 0; i < monsters.Length; i++)
            {
                NetWildMonster monster = monsters[i];
                if (monster == null || !monster.IsSpawned || !monster.IsAlive ||
                    monster.IsGateDisplay)
                {
                    continue;
                }

                float distanceSquared = (monster.transform.position - origin).sqrMagnitude;
                if (monster.IsBoss)
                {
                    if (distanceSquared > bossRangeSqr)
                    {
                        continue;
                    }

                    if (distanceSquared <= nearestBossSqr)
                    {
                        nearestBossSqr = distanceSquared;
                        nearestBoss = monster;
                    }

                    if (monster.CanBeBossCaptured() && distanceSquared <= nearestCapturableBossSqr)
                    {
                        nearestCapturableBossSqr = distanceSquared;
                        nearestCapturableBoss = monster;
                    }

                    continue;
                }

                if (distanceSquared > wildRangeSqr)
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

            if (nearestCapturableBoss != null &&
                (nearestCapturable == null || nearestCapturableBossSqr < nearestCapturableSqr))
            {
                AttemptCaptureBoss(nearestCapturableBoss);
                return;
            }

            if (nearestCapturable == null)
            {
                if (nearestBoss != null &&
                    (nearestAny == null || nearestBossSqr < nearestAnySqr))
                {
                    ShowBossCaptureRefusal(nearestBoss);
                    return;
                }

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

        private void AttemptCaptureBoss(NetWildMonster boss)
        {
            if (boss == null || !boss.IsBoss || !boss.IsAlive)
            {
                return;
            }

            string bossId = boss.BossId;
            if (string.IsNullOrWhiteSpace(bossId) && boss.BossDefinition != null)
            {
                bossId = boss.BossDefinition.Id;
            }

            bossId = bossId != null ? bossId.Trim() : string.Empty;
            if (string.IsNullOrEmpty(bossId))
            {
                ShowCaptureMessageRpc("Cannot capture this boss.");
                return;
            }

            if (HasCapturedBoss(bossId))
            {
                ShowCaptureMessageRpc("Boss is already captured.");
                return;
            }

            string displayName = GetBossDisplayName(boss);
            if (!boss.TryCaptureBoss())
            {
                ShowBossCaptureRefusal(boss);
                return;
            }

            _capturedBossIds.Add(new FixedString64Bytes(bossId));
            _capturedBossNames.Add(new FixedString64Bytes(displayName));
            ShowCaptureMessageRpc($"Captured {displayName}!");
        }

        private bool HasCapturedBoss(string bossId)
        {
            for (int i = 0; i < _capturedBossIds.Count; i++)
            {
                if (string.Equals(
                        _capturedBossIds[i].ToString(),
                        bossId,
                        System.StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }

        private static string GetBossDisplayName(NetWildMonster boss)
        {
            string displayName = boss != null ? boss.BossDisplayName : string.Empty;
            if (string.IsNullOrWhiteSpace(displayName) &&
                boss != null &&
                boss.BossDefinition != null)
            {
                displayName = boss.BossDefinition.DisplayName;
            }

            if (string.IsNullOrWhiteSpace(displayName) && boss != null)
            {
                displayName = boss.BossId;
            }

            return string.IsNullOrWhiteSpace(displayName) ? "Boss" : displayName.Trim();
        }

        private void ShowBossCaptureRefusal(NetWildMonster boss)
        {
            string displayName = GetBossDisplayName(boss);
            float threshold = boss != null ? boss.BossCaptureThreshold : 0.35f;
            ShowCaptureMessageRpc($"Weaken the {displayName} below {threshold * 100f:0.#}% HP first");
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
            if (!IsServer || !IsSpawned || !IsAlive || IsDragonActive)
            {
                return;
            }

            if (!NetBuilder.TryGetServerHomePlacement(
                    OwnOwnerKey,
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
                    OwnOwnerKey,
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
                    OwnOwnerKey,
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
            ServerCleanupDragonPreserveTimers();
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
        private void RequestDodgeRpc()
        {
            if (!IsServer || !IsSpawned || !IsAlive)
            {
                return;
            }

            if (_isMounted.Value || IsDragonMounted ||
                (_mover != null && (_mover.IsMounted || _mover.IsDragonMounted)))
            {
                return;
            }

            if (Time.time < _dodgeReadyTime || _energy.Value < DodgeEnergyCost)
            {
                return;
            }

            _energy.Value = Mathf.Max(0f, _energy.Value - DodgeEnergyCost);
            _dodgeInvulnerableUntil = Time.time + DodgeInvulnerabilitySeconds;
            _dodgeReadyTime = Time.time + DodgeCooldownSeconds;
            _dodgeEndTime = Time.time + DodgeDuration;
            if (IsOwner)
            {
                StartLocalDodge();
            }
            else
            {
                PlayDodgeOwnerRpc();
            }
        }

        [Rpc(SendTo.Owner, InvokePermission = RpcInvokePermission.Server)]
        private void PlayDodgeOwnerRpc()
        {
            StartLocalDodge();
        }

        private void StartLocalDodge()
        {
            if (!IsOwner || _mover == null)
            {
                return;
            }

            _mover.StartDodge(_mover.GetDodgeDirection(), DodgeSpeed, DodgeDuration);
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        private void RequestAttackRpc()
        {
            if (!IsServer || !IsSpawned || !IsAlive || _isMounted.Value || IsDragonMounted)
            {
                return;
            }

            if (Time.time < _dodgeEndTime)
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

            Vector3 origin = transform.position;
            NetWildMonster nearestBoss = FindNearestLivingBoss();
            NetWildMonster nearestMonster = FindNearestLivingMonster();
            NetPlayerCombat nearestPlayer = FindNearestLivingPlayer();
            NetNpc nearestGuard = FindNearestAttackableGuard();
            NetVampireRaider nearestVampire = FindNearestLivingVampire();
            float bossDistanceSq = nearestBoss != null
                ? (nearestBoss.transform.position - origin).sqrMagnitude
                : float.PositiveInfinity;
            float monsterDistanceSq = nearestMonster != null
                ? (nearestMonster.transform.position - origin).sqrMagnitude
                : float.PositiveInfinity;
            float playerDistanceSq = nearestPlayer != null
                ? (nearestPlayer.transform.position - origin).sqrMagnitude
                : float.PositiveInfinity;
            float guardDistanceSq = nearestGuard != null
                ? (nearestGuard.transform.position - origin).sqrMagnitude
                : float.PositiveInfinity;
            float vampireDistanceSq = nearestVampire != null
                ? (nearestVampire.transform.position - origin).sqrMagnitude
                : float.PositiveInfinity;
            float nearestHostileDistanceSq = Mathf.Min(
                vampireDistanceSq,
                Mathf.Min(
                    monsterDistanceSq,
                    Mathf.Min(playerDistanceSq, guardDistanceSq)));
            if (nearestBoss != null &&
                (float.IsPositiveInfinity(nearestHostileDistanceSq) ||
                 bossDistanceSq < nearestHostileDistanceSq))
            {
                _lastAttackTime = Time.time;
                nearestBoss.TakeDamage(NetCombatRules.BossDamage, OwnOwnerKey);
                return;
            }

            float damage = NetCombatRules.GetComboDamage(_comboIndex);
            _lastAttackTime = Time.time;
            _comboIndex = NetCombatRules.GetNextComboIndex(_comboIndex);
            if (nearestGuard != null &&
                guardDistanceSq <= playerDistanceSq &&
                guardDistanceSq <= monsterDistanceSq &&
                guardDistanceSq <= vampireDistanceSq)
            {
                nearestGuard.ServerApplyDamage(damage, OwnOwnerKey);
                return;
            }

            if (nearestVampire != null &&
                vampireDistanceSq <= playerDistanceSq &&
                vampireDistanceSq <= monsterDistanceSq &&
                vampireDistanceSq <= guardDistanceSq)
            {
                nearestVampire.TakeDamage(damage, OwnOwnerKey);
                return;
            }

            if (nearestPlayer != null &&
                playerDistanceSq <= monsterDistanceSq &&
                playerDistanceSq <= vampireDistanceSq &&
                playerDistanceSq <= guardDistanceSq)
            {
                nearestPlayer.ApplyDamage(damage);
                return;
            }

            if (nearestMonster != null)
            {
                nearestMonster.TakeDamage(damage, OwnOwnerKey);
                return;
            }

            NetLandManager landManager = FindAnyObjectByType<NetLandManager>();
            if (landManager != null)
            {
                landManager.TryDamageNearestEnemyWall(OwnOwnerKey, transform.position, transform.forward, damage);
            }
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        private void RequestSetGuardRpc(ulong npcNetworkObjectId, bool assign)
        {
            if (!IsServer || !IsSpawned || !IsAlive)
            {
                return;
            }

            if (!TryGetOwnGateFrame(out GateFrame frame) ||
                !GateAssignmentRules.IsNearGate(transform.position, frame, GateInteractionRange))
            {
                return;
            }

            NetNpc target = null;
            NetNpc[] npcs = FindObjectsByType<NetNpc>(
                FindObjectsInactive.Exclude,
                FindObjectsSortMode.None);
            for (int i = 0; i < npcs.Length; i++)
            {
                NetNpc npc = npcs[i];
                if (npc != null && npc.IsSpawned && npc.NetworkObjectId == npcNetworkObjectId)
                {
                    target = npc;
                    break;
                }
            }

            if (target == null || target.IsFemale.Value || target.OwnerId.Value != OwnOwnerKey)
            {
                return;
            }

            if (!assign)
            {
                target.ServerRemoveGuard();
                return;
            }

            if (target.GuardAssigned.Value)
            {
                return;
            }

            int assignedCount = 0;
            bool[] usedSlots = new bool[GateAssignmentRules.MaxGuardCount];
            for (int i = 0; i < npcs.Length; i++)
            {
                NetNpc npc = npcs[i];
                if (npc == null || !npc.IsSpawned || npc.IsFemale.Value ||
                    npc.OwnerId.Value != OwnOwnerKey || !npc.GuardAssigned.Value)
                {
                    continue;
                }

                assignedCount++;
                int slot = npc.ServerGuardSlotIndex;
                if (slot >= 0 && slot < usedSlots.Length)
                {
                    usedSlots[slot] = true;
                }
            }

            if (assignedCount >= GateAssignmentRules.MaxGuardCount)
            {
                return;
            }

            int freeSlot = -1;
            for (int i = 0; i < usedSlots.Length; i++)
            {
                if (!usedSlots[i])
                {
                    freeSlot = i;
                    break;
                }
            }

            if (freeSlot < 0)
            {
                return;
            }

            target.ServerTryAssignGuard(freeSlot);
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        private void RequestSetGateBossRpc(FixedString64Bytes bossIdBytes, bool assign)
        {
            if (!IsServer || !IsSpawned || !IsAlive)
            {
                return;
            }

            if (!TryGetOwnGateFrame(out GateFrame frame) ||
                !GateAssignmentRules.IsNearGate(transform.position, frame, GateInteractionRange))
            {
                return;
            }

            string bossId = (bossIdBytes.ToString() ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(bossId))
            {
                return;
            }

            if (!assign)
            {
                if (!string.Equals(
                        _gateBossId.Value.ToString() ?? string.Empty,
                        bossId,
                        System.StringComparison.Ordinal))
                {
                    return;
                }

                _gateBossId.Value = default;
                DestroyGateBossDisplay();
                _hasRememberedGateBossFrame = false;
                return;
            }

            if (!HasCapturedBoss(bossId))
            {
                return;
            }

            if (string.Equals(bossId, DragonBossId, System.StringComparison.Ordinal) &&
                (IsDragonActive || (_dragonSession != null && _dragonSession.HasActiveDragon)))
            {
                ShowCaptureMessageRpc("Dismiss the Dragon first");
                return;
            }

            NetCombatSpawner spawner = FindAnyObjectByType<NetCombatSpawner>();
            if (spawner == null ||
                !spawner.TryGetDefinition(bossId, out _))
            {
                return;
            }

            string currentBossId = _gateBossId.Value.ToString() ?? string.Empty;
            if (!string.IsNullOrEmpty(currentBossId) &&
                !string.Equals(currentBossId, bossId, System.StringComparison.Ordinal))
            {
                return;
            }

            if (string.IsNullOrEmpty(currentBossId))
            {
                _gateBossId.Value = new FixedString64Bytes(bossId);
            }

            if (_gateBossDisplay == null &&
                !TrySpawnGateBossDisplay(bossId, frame.Midpoint))
            {
                _gateBossId.Value = default;
                return;
            }

            LayoutGateBossDisplay(frame);
            _rememberedGateBossFrame = frame;
            _hasRememberedGateBossFrame = true;
        }

        private void UpdateGateBoss()
        {
            if (!IsServer || !IsSpawned)
            {
                return;
            }

            string assignedBossId = _gateBossId.Value.ToString() ?? string.Empty;
            if (string.IsNullOrEmpty(assignedBossId))
            {
                if (_gateBossDisplay != null)
                {
                    DestroyGateBossDisplay();
                }

                _hasRememberedGateBossFrame = false;
                return;
            }

            if (_gateBossDisplay == null &&
                !TrySpawnGateBossDisplay(assignedBossId, transform.position))
            {
                return;
            }

            if (!TryGetOwnGateFrame(out GateFrame frame))
            {
                return;
            }

            if (!_hasRememberedGateBossFrame ||
                GateAssignmentRules.HasFrameChanged(
                    _hasRememberedGateBossFrame,
                    _rememberedGateBossFrame,
                    frame))
            {
                LayoutGateBossDisplay(frame);
                _rememberedGateBossFrame = frame;
                _hasRememberedGateBossFrame = true;
            }
        }

        private bool TrySpawnGateBossDisplay(string bossId, Vector3 position)
        {
            NetCombatSpawner spawner = FindAnyObjectByType<NetCombatSpawner>();
            if (spawner == null)
            {
                return false;
            }

            NetWildMonster display = spawner.ServerSpawnGateBoss(bossId, position);
            if (display == null)
            {
                return false;
            }

            display.ServerConfigureGateDefense(OwnOwnerKey);
            _gateBossDisplay = display;
            return true;
        }

        private void DestroyGateBossDisplay()
        {
            if (_gateBossDisplay == null)
            {
                _gateBossDisplay = null;
                return;
            }

            NetworkObject networkObject = _gateBossDisplay.NetworkObject;
            if (networkObject != null && networkObject.IsSpawned)
            {
                networkObject.Despawn(true);
            }
            else if (_gateBossDisplay != null)
            {
                Destroy(_gateBossDisplay.gameObject);
            }

            _gateBossDisplay = null;
        }

        private void LayoutGateBossDisplay(GateFrame frame)
        {
            if (_gateBossDisplay == null)
            {
                return;
            }

            if (!TryGetGateInnerHex(out HexCoord innerHex) ||
                !_gateBossDisplay.TryGetGateLocalBounds(out Bounds localBounds) ||
                !GateAssignmentRules.TryCalculateBossDesiredScale(
                    localBounds,
                    GateBossMaxHeight,
                    GateBossMaxWidth,
                    GateBossMaxDepth,
                    out float desiredScale))
            {
                return;
            }

            Quaternion outwardRotation = Quaternion.LookRotation(frame.Outward, Vector3.up);
            float corridorHalfWidth = frame.ClearWidth * 0.5f + GateGuardClearance;
            float minimumScale = GateAssignmentRules.CalculateMinimumBossScale(
                desiredScale,
                GateBossMinimumScale);
            for (int scaleStep = 0; scaleStep < GateAssignmentRules.BossScaleStepCount; scaleStep++)
            {
                float scale = GateAssignmentRules.CalculateBossScaleStep(
                    desiredScale,
                    minimumScale,
                    scaleStep);
                if (!TryCalculateGateBossBounds(
                        localBounds,
                        Vector3.zero,
                        outwardRotation,
                        scale,
                        out Bounds originBounds))
                {
                    continue;
                }

                for (int depthIndex = 0; depthIndex < GateAssignmentRules.ExtraOffsetCount; depthIndex++)
                {
                    for (int lateralIndex = 0; lateralIndex < GateAssignmentRules.ExtraOffsetCount; lateralIndex++)
                    {
                        for (int sideIndex = 0; sideIndex < 2; sideIndex++)
                        {
                            if (!GateAssignmentRules.TryCalculateBossPlacementPosition(
                                    frame,
                                    originBounds,
                                    corridorHalfWidth,
                                    GateBossClearance,
                                    depthIndex,
                                    lateralIndex,
                                    sideIndex,
                                    out Vector3 position))
                            {
                                continue;
                            }

                            if (!TryCalculateGateBossBounds(
                                    localBounds,
                                    position,
                                    outwardRotation,
                                    scale,
                                    out Bounds candidateBounds))
                            {
                                continue;
                            }

                            position = GateAssignmentRules.AlignBossToGateGround(
                                position,
                                frame.Midpoint.y,
                                candidateBounds.min.y);
                            if (!TryCalculateGateBossBounds(
                                    localBounds,
                                    position,
                                    outwardRotation,
                                    scale,
                                    out candidateBounds))
                            {
                                continue;
                            }

                            if (!IsGateBossPlacementValid(candidateBounds, frame, corridorHalfWidth, innerHex))
                            {
                                continue;
                            }

                            _gateBossDisplay.ServerSetGatePose(position, outwardRotation, scale);
                            return;
                        }
                    }
                }

                if (Mathf.Approximately(scale, minimumScale))
                {
                    break;
                }
            }
        }

        private static bool TryCalculateGateBossBounds(
            Bounds localBounds,
            Vector3 position,
            Quaternion rotation,
            float scale,
            out Bounds bounds)
        {
            Matrix4x4 matrix = Matrix4x4.TRS(position, rotation, Vector3.one * scale);
            return GateAssignmentRules.TryTransformBounds(matrix, localBounds, out bounds);
        }

        private bool IsGateBossPlacementValid(
            Bounds bounds,
            GateFrame frame,
            float corridorHalfWidth,
            HexCoord innerHex)
        {
            return GateAssignmentRules.KeepsPassageClear(bounds, frame, corridorHalfWidth) &&
                   IsGateBossInsideHex(bounds, innerHex) &&
                   !OverlapsGateBossObstacle(bounds);
        }

        private bool IsGateBossInsideHex(Bounds bounds, HexCoord innerHex)
        {
            if (_gateGridManager == null)
            {
                return false;
            }

            for (int xIndex = 0; xIndex < 2; xIndex++)
            {
                float x = xIndex == 0 ? bounds.min.x : bounds.max.x;
                for (int zIndex = 0; zIndex < 2; zIndex++)
                {
                    float z = zIndex == 0 ? bounds.min.z : bounds.max.z;
                    if (!_gateGridManager.WorldToHex(new Vector3(x, bounds.center.y, z)).Equals(innerHex))
                    {
                        return false;
                    }
                }
            }

            return _gateGridManager.WorldToHex(bounds.center).Equals(innerHex);
        }

        private bool OverlapsGateBossObstacle(Bounds bounds)
        {
            Vector3 halfExtents = bounds.extents + Vector3.one * 0.05f;
            int hitCount = Physics.OverlapBoxNonAlloc(
                bounds.center,
                halfExtents,
                _gateObstacleResults,
                Quaternion.identity,
                ~0,
                QueryTriggerInteraction.Collide);
            for (int i = 0; i < hitCount; i++)
            {
                Collider collider = _gateObstacleResults[i];
                if (collider == null)
                {
                    continue;
                }

                if (_gateBossDisplay != null &&
                    (collider.transform == _gateBossDisplay.transform ||
                     collider.transform.IsChildOf(_gateBossDisplay.transform)))
                {
                    continue;
                }

                if (collider.GetComponentInParent<ResourceNode>() != null ||
                    IsGateBossBuildingCollider(collider))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool IsGateBossBuildingCollider(Collider collider)
        {
            Transform current = collider.transform;
            while (current != null)
            {
                if (GateAssignmentRules.IsBuildingName(current.name))
                {
                    return true;
                }

                current = current.parent;
            }

            return false;
        }

        private bool TryGetGateInnerHex(out HexCoord innerHex)
        {
            if (_gateLandManager == null)
            {
                _gateLandManager = FindAnyObjectByType<NetLandManager>();
            }

            if (_gateGridManager == null)
            {
                _gateGridManager = FindAnyObjectByType<HexGridManager>();
            }

            if (_gateLandManager != null &&
                _gateLandManager.TryGetGateKey(OwnOwnerKey, out WallEdgeKey gateKey))
            {
                innerHex = gateKey.Hex;
                return true;
            }

            innerHex = default;
            return false;
        }

        /// <summary>
        /// Server-only damage entry point used by wild monsters and player melee.
        /// </summary>
        public void ApplyDamage(float amount)
        {
            if (!IsServer || !IsSpawned || !IsAlive || IsRespawnProtected || IsInvulnerable || amount <= 0f ||
                float.IsNaN(amount) || float.IsInfinity(amount))
            {
                return;
            }

            CancelTeleportCast();
            if (_dragonSession != null &&
                _dragonSession.Phase == DragonFlightPhase.ForcedGlide)
            {
                return;
            }

            if (_dragonSession != null &&
                (_dragonSession.Phase == DragonFlightPhase.MountedGrounded ||
                 _dragonSession.Phase == DragonFlightPhase.Flying) &&
                _dragonHp.Value > 0f)
            {
                ApplyDragonDamage(amount);
                return;
            }

            _health.Value = Mathf.Max(0f, _health.Value - amount);
            if (_health.Value <= 0f)
            {
                RespawnAtHouse();
            }
        }

        private void ApplyDragonDamage(float amount)
        {
            if (!IsServer || !IsSpawned || _dragonSession == null || amount <= 0f ||
                float.IsNaN(amount) || float.IsInfinity(amount))
            {
                return;
            }

            if (_dragonHp.Value <= 0f ||
                _dragonSession.Phase == DragonFlightPhase.ForcedGlide)
            {
                return;
            }

            _dragonHp.Value = Mathf.Max(0f, _dragonHp.Value - amount);
            if (_dragonHp.Value <= 0f)
            {
                ServerHandleDragonDefeat();
            }
        }

        private void ServerHandleDragonDefeat()
        {
            if (!IsServer || !IsSpawned || _dragonSession == null)
            {
                return;
            }

            _dragonHp.Value = 0f;
            if (_dragonSession.Phase == DragonFlightPhase.Flying)
            {
                if (!_dragonDowned && _dragonSession.TryForceGlide())
                {
                    _dragonDowned = true;
                    SyncDragonEnergyFromSession();
                    ServerSetDragonPhase(_dragonSession.Phase);
                    ShowCaptureMessageRpc("Dragon is down - gliding to land");
                    return;
                }
            }

            bool dismounted = false;
            if (_dragonSession.Phase == DragonFlightPhase.MountedGrounded)
            {
                dismounted = ServerTryDismountDragon();
            }

            if (!dismounted)
            {
                Vector3 fallbackPosition = transform.position;
                if (TryResolveDragonSafeGround(transform.position, out Vector3 safePosition))
                {
                    fallbackPosition = safePosition;
                }

                ServerMovePlayerToPosition(fallbackPosition);
            }

            ServerCleanupDragonPreserveTimers();
            ShowCaptureMessageRpc("Dragon is down - stored for recovery");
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
                if (monster == null || !monster.IsSpawned || !monster.IsAlive || monster.IsBoss)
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

        private NetWildMonster FindNearestLivingBoss()
        {
            NetWildMonster nearest = null;
            float nearestDistanceSquared =
                NetCombatRules.BossInteractionRange * NetCombatRules.BossInteractionRange;
            Vector3 origin = transform.position;
            NetWildMonster[] monsters = FindObjectsByType<NetWildMonster>(FindObjectsInactive.Exclude);

            for (int i = 0; i < monsters.Length; i++)
            {
                NetWildMonster monster = monsters[i];
                if (monster == null || !monster.IsSpawned || !monster.IsAlive ||
                    !monster.IsBoss)
                {
                    continue;
                }

                if (monster.IsGateDisplay && !monster.ServerCanBeAttackedBy(OwnOwnerKey))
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

        private NetVampireRaider FindNearestLivingVampire()
        {
            NetVampireRaider nearest = null;
            float nearestDistanceSquared = NetCombatRules.AttackRange * NetCombatRules.AttackRange;
            Vector3 origin = transform.position;
            NetVampireRaider[] vampires = FindObjectsByType<NetVampireRaider>(FindObjectsInactive.Exclude);

            for (int i = 0; i < vampires.Length; i++)
            {
                NetVampireRaider vampire = vampires[i];
                if (vampire == null || !vampire.IsSpawned || !vampire.IsAlive)
                {
                    continue;
                }

                if (!IsTargetInFront(vampire.transform.position))
                {
                    continue;
                }

                float distanceSquared = (vampire.transform.position - origin).sqrMagnitude;
                if (distanceSquared > nearestDistanceSquared)
                {
                    continue;
                }

                nearest = vampire;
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

        private NetNpc FindNearestAttackableGuard()
        {
            NetNpc nearest = null;
            float nearestDistanceSquared = NetCombatRules.AttackRange * NetCombatRules.AttackRange;
            Vector3 origin = transform.position;
            NetNpc[] npcs = FindObjectsByType<NetNpc>(FindObjectsInactive.Exclude);

            for (int i = 0; i < npcs.Length; i++)
            {
                NetNpc npc = npcs[i];
                if (npc == null || !npc.IsSpawned || !npc.ServerCanBeAttackedBy(OwnOwnerKey))
                {
                    continue;
                }

                if (!IsTargetInFront(npc.transform.position))
                {
                    continue;
                }

                float distanceSquared = (npc.transform.position - origin).sqrMagnitude;
                if (distanceSquared > nearestDistanceSquared)
                {
                    continue;
                }

                nearest = npc;
                nearestDistanceSquared = distanceSquared;
            }

            return nearest;
        }

        private NetWildMonster FindOwnGateDefender()
        {
            NetWildMonster[] monsters = FindObjectsByType<NetWildMonster>(
                FindObjectsInactive.Exclude,
                FindObjectsSortMode.None);
            for (int i = 0; i < monsters.Length; i++)
            {
                NetWildMonster monster = monsters[i];
                if (monster != null &&
                    monster.IsSpawned &&
                    monster.IsGateDefender &&
                    monster.GateDefenseOwnerKey == OwnOwnerKey)
                {
                    return monster;
                }
            }

            return null;
        }

        private static string GetGuardStateDisplay(NetNpc guard)
        {
            if (guard == null)
            {
                return "None";
            }

            switch (guard.Mode)
            {
                case NetNpc.GuardMode.Idle:
                    return "Home";
                case NetNpc.GuardMode.Guarding:
                    return "Guarding";
                case NetNpc.GuardMode.Chasing:
                    return "Chasing";
                case NetNpc.GuardMode.Returning:
                    return "Returning";
                case NetNpc.GuardMode.Down:
                    return "Down";
                default:
                    return guard.Mode.ToString();
            }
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
            if (_resourceGatherer != null)
            {
                _resourceGatherer.ServerApplyDeathResourceLoss();
            }
            ServerSetMounted(false);
            ServerCleanupDragonPreserveTimers();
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
                    OwnOwnerKey,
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

        private string GetCapturedBossNames()
        {
            if (_capturedBossNames.Count == 0)
            {
                return "None";
            }

            List<string> names = new List<string>(_capturedBossNames.Count);
            for (int i = 0; i < _capturedBossNames.Count; i++)
            {
                string name = _capturedBossNames[i].ToString();
                if (!string.IsNullOrWhiteSpace(name))
                {
                    names.Add(name);
                }
            }

            return names.Count > 0 ? string.Join(", ", names) : "None";
        }

        private void OnGUI()
        {
            if (!IsClient || !IsSpawned || !IsOwner)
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
            string capturedBossNames = GetCapturedBossNames();
            float height = 24f + 132f + 22f + (showCast ? 22f : 0f) + (showMessage ? 22f : 0f) +
                           (showClanMessage ? 22f : 0f) + resourceCount * rowHeight + 8f;
            GUI.Box(new Rect(x, y, width, height), "Player");

            float lineY = y + 24f;
            GUI.Label(
                new Rect(x + 10f, lineY, width - 20f, 22f),
                $"Name: {_playerName.Value.ToString()}");
            lineY += 22f;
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
            GUI.Label(
                new Rect(x + 10f, lineY, width - 20f, 22f),
                $"Captured bosses: {capturedBossNames}");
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

            DrawDragonHud();
            DrawGatePanel();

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
                              landManager.CountOwnedBy(OwnOwnerKey) > 0;
            List<Vector3> npcHousePositions = new List<Vector3>();
            List<string> gatherResources = new List<string>();
            int guardCount = 0;
            int guardActive = 0;
            int guardDown = 0;
            int guardIdle = 0;
            float guardHealthTotal = 0f;
            float guardMaxHealthTotal = 0f;
            NetNpc firstGuard = null;
            NetNpc[] npcs = FindObjectsByType<NetNpc>(FindObjectsInactive.Exclude);
            for (int i = 0; i < npcs.Length; i++)
            {
                NetNpc npc = npcs[i];
                if (npc == null || !npc.IsSpawned || npc.OwnerId.Value != OwnOwnerKey)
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
                    if (!npc.GuardAssigned.Value)
                    {
                        continue;
                    }

                    guardCount++;
                    if (firstGuard == null)
                    {
                        firstGuard = npc;
                    }
                    guardHealthTotal += npc.GuardHealth.Value;
                    guardMaxHealthTotal += npc.GuardMaxHealth.Value;
                    if (npc.GuardIsDown.Value || npc.Mode == NetNpc.GuardMode.Down)
                    {
                        guardDown++;
                    }
                    else if (npc.Mode == NetNpc.GuardMode.Idle)
                    {
                        guardIdle++;
                    }
                    else
                    {
                        guardActive++;
                    }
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
            string guardState = "None";
            if (guardCount == 1 && firstGuard != null)
            {
                guardState = GetGuardStateDisplay(firstGuard);
            }
            else if (guardCount > 0)
            {
                guardState = $"{guardActive} active, {guardDown} down, {guardIdle} home";
            }
            string guardHp = guardCount > 0
                ? $"{guardHealthTotal:0}/{guardMaxHealthTotal:0}"
                : "None";
            float panelHeight = 24f + 22f + HelpKeyLines.Length * panelRowHeight + 10f + 22f +
                                13 * panelRowHeight + (showLastAction ? 40f : 0f) + 8f;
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
                $"Captured bosses: {capturedBossNames}");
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
            GUI.Label(
                new Rect(panelX + 10f, panelLineY, panelWidth - 20f, panelRowHeight),
                $"Guards: {guardCount}/{GateAssignmentRules.MaxGuardCount}");
            panelLineY += panelRowHeight;
            GUI.Label(
                new Rect(panelX + 10f, panelLineY, panelWidth - 20f, panelRowHeight),
                $"Guard state: {guardState}");
            panelLineY += panelRowHeight;
            GUI.Label(
                new Rect(panelX + 10f, panelLineY, panelWidth - 20f, panelRowHeight),
                $"Guard HP: {guardHp}");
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

        private void UpdateDragonHudSmoothing(float deltaTime)
        {
            float maxHp = Mathf.Max(0.01f, _dragonMaxHp.Value);
            float targetHp = Mathf.Clamp(_dragonHp.Value, 0f, maxHp);
            float targetEnergy = Mathf.Clamp01(_dragonEnergy.Value);
            if (!_dragonHudInitialized || !IsDragonMounted || !(deltaTime > 0f))
            {
                _dragonHpDisplay = targetHp;
                _dragonEnergyDisplay = targetEnergy;
                _dragonHudInitialized = true;
                return;
            }

            float blend = 1f - Mathf.Exp(-14f * deltaTime);
            _dragonHpDisplay = Mathf.Lerp(_dragonHpDisplay, targetHp, blend);
            _dragonEnergyDisplay = Mathf.Lerp(_dragonEnergyDisplay, targetEnergy, blend);
            if (Mathf.Abs(_dragonHpDisplay - targetHp) < 0.01f)
            {
                _dragonHpDisplay = targetHp;
            }

            if (Mathf.Abs(_dragonEnergyDisplay - targetEnergy) < 0.0005f)
            {
                _dragonEnergyDisplay = targetEnergy;
            }
        }

        private static float GetDragonHudScale()
        {
            float scale = Mathf.Min(Screen.width / 1920f, Screen.height / 1080f);
            return Mathf.Clamp(scale, 0.55f, 2f);
        }

        private GUIStyle GetDragonBarLabelStyle(float scale)
        {
            if (_dragonBarLabelStyle == null)
            {
                _dragonBarLabelStyle = new GUIStyle(GUI.skin.label);
            }

            _dragonBarLabelStyle.fontSize = Mathf.Max(12, Mathf.RoundToInt(20f * scale));
            _dragonBarLabelStyle.fontStyle = FontStyle.Bold;
            _dragonBarLabelStyle.alignment = TextAnchor.MiddleCenter;
            _dragonBarLabelStyle.wordWrap = false;
            _dragonBarLabelStyle.normal.textColor = Color.white;
            return _dragonBarLabelStyle;
        }

        private GUIStyle GetDragonStatusStyle(float scale, Color color)
        {
            if (_dragonStatusStyle == null)
            {
                _dragonStatusStyle = new GUIStyle(GUI.skin.label);
            }

            _dragonStatusStyle.fontSize = Mathf.Max(11, Mathf.RoundToInt(17f * scale));
            _dragonStatusStyle.fontStyle = FontStyle.Bold;
            _dragonStatusStyle.alignment = TextAnchor.MiddleCenter;
            _dragonStatusStyle.wordWrap = false;
            _dragonStatusStyle.normal.textColor = color;
            return _dragonStatusStyle;
        }

        private GUIStyle GetDragonRecoveryStyle(float scale, Color color)
        {
            if (_dragonRecoveryStyle == null)
            {
                _dragonRecoveryStyle = new GUIStyle(GUI.skin.label);
            }

            _dragonRecoveryStyle.fontSize = Mathf.Max(11, Mathf.RoundToInt(17f * scale));
            _dragonRecoveryStyle.fontStyle = FontStyle.Bold;
            _dragonRecoveryStyle.alignment = TextAnchor.MiddleCenter;
            _dragonRecoveryStyle.wordWrap = false;
            _dragonRecoveryStyle.normal.textColor = color;
            return _dragonRecoveryStyle;
        }

        private void DrawDragonHud()
        {
            if (!IsSpawned || !IsOwner)
            {
                return;
            }

            DragonFlightPhase phase = (DragonFlightPhase)_dragonPhase.Value;
            if (phase == DragonFlightPhase.Stored)
            {
                DrawDragonStoredRecoveryHud();
                return;
            }

            if (!IsDragonMounted)
            {
                return;
            }

            float scale = GetDragonHudScale();
            float maxHp = Mathf.Max(0.01f, _dragonMaxHp.Value);
            float currentHp = Mathf.Clamp(_dragonHp.Value, 0f, maxHp);
            float currentEnergy = Mathf.Clamp01(_dragonEnergy.Value);
            float hpRatio = Mathf.Clamp01(_dragonHpDisplay / maxHp);
            float energyRatio = Mathf.Clamp01(_dragonEnergyDisplay);
            bool hpLow = currentHp > DragonHpEpsilon &&
                         currentHp / maxHp <= DragonLowHealthWarningThreshold;
            bool energyLow = currentEnergy <= DragonLowEnergyWarningThreshold;

            float barHeight = 34f * scale;
            float gap = 10f * scale;
            float padding = 14f * scale;
            float statusHeight = 24f * scale;
            float panelWidth = Mathf.Min(640f * scale, Screen.width - 40f * scale);
            float panelHeight = padding * 2f + barHeight * 2f + gap + statusHeight;
            Rect panel = new Rect(
                (Screen.width - panelWidth) * 0.5f,
                Screen.height - 24f * scale - panelHeight,
                panelWidth,
                panelHeight);

            Color previousColor = GUI.color;
            GUI.color = DragonPanelBackgroundColor;
            GUI.DrawTexture(panel, Texture2D.whiteTexture);
            GUI.color = previousColor;

            GUIStyle barLabelStyle = GetDragonBarLabelStyle(scale);
            Rect hpRect = new Rect(
                panel.x + padding,
                panel.y + padding,
                panel.width - padding * 2f,
                barHeight);
            Rect energyRect = new Rect(
                hpRect.x,
                hpRect.yMax + gap,
                hpRect.width,
                barHeight);
            string hpLabel =
                $"Dragon HP: {Mathf.RoundToInt(_dragonHpDisplay):0} / {Mathf.RoundToInt(maxHp):0}";
            string energyLabel =
                $"Dragon Flight Energy: {Mathf.RoundToInt(_dragonEnergyDisplay * 100f):0}%";
            DrawDragonBar(
                hpRect,
                hpRatio,
                hpLow ? DragonLowBarColor : DragonHpBarColor,
                hpLabel,
                barLabelStyle);
            DrawDragonBar(
                energyRect,
                energyRatio,
                energyLow ? DragonLowBarColor : DragonEnergyBarColor,
                energyLabel,
                barLabelStyle);

            string statusText;
            bool warning = false;
            if (phase == DragonFlightPhase.ForcedGlide)
            {
                statusText = "FORCED GLIDE - LAND NOW (FIRE DISABLED)";
                warning = true;
            }
            else if (currentHp <= DragonHpEpsilon)
            {
                statusText = "DRAGON KNOCKED DOWN";
                warning = true;
            }
            else if (phase == DragonFlightPhase.MountedGrounded &&
                     currentEnergy <= DragonEnergyEpsilon)
            {
                statusText = "RESTING - ENERGY DEPLETED, WAIT FOR RECOVERY";
                warning = true;
            }
            else if (hpLow && energyLow)
            {
                statusText = "LOW DRAGON HP & LOW FLIGHT ENERGY";
                warning = true;
            }
            else if (hpLow)
            {
                statusText = "LOW DRAGON HP";
                warning = true;
            }
            else if (energyLow)
            {
                statusText = phase == DragonFlightPhase.MountedGrounded
                    ? "LOW FLIGHT ENERGY - GROUNDED RECHARGE"
                    : "LOW FLIGHT ENERGY - LAND SOON";
                warning = true;
            }
            else if (phase == DragonFlightPhase.MountedGrounded)
            {
                statusText = "LANDED - SPACE TAKE OFF, Z DISMOUNT";
            }
            else
            {
                statusText = "FLYING - SPACE ASCEND, LEFTCTRL DESCEND, J FIRE";
            }

            Rect statusRect = new Rect(
                panel.x + padding,
                energyRect.yMax + gap * 0.5f,
                panel.width - padding * 2f,
                statusHeight);
            GUI.Label(
                statusRect,
                statusText,
                GetDragonStatusStyle(scale, warning ? DragonLowTextColor : Color.white));
        }

        private void DrawDragonStoredRecoveryHud()
        {
            float maxHp = Mathf.Max(0.01f, _dragonMaxHp.Value);
            float hp = Mathf.Clamp(_dragonHp.Value, 0f, maxHp);
            float energy = Mathf.Clamp01(_dragonEnergy.Value);
            bool hpRecovering = hp < maxHp - DragonHpEpsilon;
            bool energyRecovering = energy < 1f - DragonEnergyEpsilon;
            if (!hpRecovering && !energyRecovering)
            {
                return;
            }

            float hpSeconds = hpRecovering
                ? DragonHealDurationSeconds * (maxHp - hp) / maxHp
                : 0f;
            float energySeconds = energyRecovering
                ? energy <= DragonEnergyEpsilon
                    ? DragonDepletedLockoutSeconds
                    : (1f - energy) / Mathf.Max(0.0001f, DragonLandingRechargePerSecond)
                : 0f;
            float secondsLeft = Mathf.Max(hpSeconds, energySeconds);
            bool knockedDown = hp <= DragonHpEpsilon;
            string state = knockedDown
                ? "Dragon knocked down"
                : energy <= DragonEnergyEpsilon
                    ? "Dragon resting"
                    : "Dragon recovering";
            string text = $"{state} - {Mathf.Max(0, Mathf.CeilToInt(secondsLeft))}s until ready";
            float scale = GetDragonHudScale();
            GUIStyle style = GetDragonRecoveryStyle(
                scale,
                knockedDown || energy <= DragonEnergyEpsilon ? DragonLowTextColor : Color.white);
            Vector2 textSize = style.CalcSize(new GUIContent(text));
            float paddingX = 14f * scale;
            float paddingY = 6f * scale;
            float width = Mathf.Min(
                Screen.width - 20f * scale,
                textSize.x + paddingX * 2f);
            float height = textSize.y + paddingY * 2f;
            Rect background = new Rect(
                (Screen.width - width) * 0.5f,
                Screen.height - 24f * scale - height,
                width,
                height);

            Color previousColor = GUI.color;
            GUI.color = DragonPanelBackgroundColor;
            GUI.DrawTexture(background, Texture2D.whiteTexture);
            GUI.color = previousColor;
            GUI.Label(background, text, style);
        }

        private static void DrawDragonBar(
            Rect rect,
            float ratio,
            Color fillColor,
            string label,
            GUIStyle labelStyle)
        {
            Color previousColor = GUI.color;
            GUI.color = DragonBarBackgroundColor;
            GUI.DrawTexture(rect, Texture2D.whiteTexture);
            GUI.color = fillColor;
            float fillWidth = rect.width * Mathf.Clamp01(ratio);
            if (fillWidth > 0f)
            {
                GUI.DrawTexture(
                    new Rect(rect.x, rect.y, fillWidth, rect.height),
                    Texture2D.whiteTexture);
            }

            GUI.color = previousColor;
            GUI.Label(rect, label, labelStyle);
        }

        private void DrawGatePanel()
        {
            if (!_showGatePanel)
            {
                return;
            }

            if (!TryGetOwnGateFrame(out GateFrame frame) ||
                !GateAssignmentRules.IsNearGate(transform.position, frame, GateInteractionRange))
            {
                CloseGatePanel();
                return;
            }

            List<NetNpc> males = new List<NetNpc>();
            NetNpc[] npcs = FindObjectsByType<NetNpc>(
                FindObjectsInactive.Exclude,
                FindObjectsSortMode.None);
            int assignedCount = 0;
            for (int i = 0; i < npcs.Length; i++)
            {
                NetNpc npc = npcs[i];
                if (npc == null || !npc.IsSpawned || npc.IsFemale.Value ||
                    npc.OwnerId.Value != OwnOwnerKey)
                {
                    continue;
                }

                males.Add(npc);
                if (npc.GuardAssigned.Value)
                {
                    assignedCount++;
                }
            }

            List<string> bossIds = new List<string>();
            List<string> bossNames = new List<string>();
            for (int i = 0; i < _capturedBossIds.Count; i++)
            {
                string bossId = _capturedBossIds[i].ToString();
                if (string.IsNullOrWhiteSpace(bossId))
                {
                    continue;
                }

                bossIds.Add(bossId);
                string bossName = i < _capturedBossNames.Count
                    ? _capturedBossNames[i].ToString()
                    : string.Empty;
                bossNames.Add(string.IsNullOrWhiteSpace(bossName) ? bossId : bossName);
            }

            const float width = 380f;
            float height = 132f +
                           Mathf.Max(1, males.Count) * 28f +
                           Mathf.Max(1, bossIds.Count) * 28f;
            Rect panel = new Rect(Screen.width * 0.5f - width * 0.5f, 96f, width, height);
            GUI.Box(panel, "Gate Assignments (P to close)");

            float labelX = panel.x + 16f;
            float buttonX = panel.x + width - 122f;
            float rowY = panel.y + 30f;
            float rowWidth = width - 32f;
            GUI.Label(
                new Rect(labelX, rowY, rowWidth, 24f),
                $"Guards: {assignedCount}/{GateAssignmentRules.MaxGuardCount}");
            rowY += 26f;

            if (males.Count == 0)
            {
                GUI.Label(new Rect(labelX, rowY, rowWidth, 24f), "No male NPCs");
                rowY += 28f;
            }
            else
            {
                for (int i = 0; i < males.Count; i++)
                {
                    NetNpc male = males[i];
                    string displayName = male.DisplayName.Value.ToString();
                    if (string.IsNullOrEmpty(displayName))
                    {
                        displayName = $"Male NPC {male.NpcId.Value}";
                    }

                    bool assigned = male.GuardAssigned.Value;
                    GUI.Label(new Rect(labelX, rowY, buttonX - labelX - 8f, 24f), displayName);
                    if (assigned)
                    {
                        if (GUI.Button(new Rect(buttonX, rowY, 106f, 24f), "Remove"))
                        {
                            RequestSetGuardRpc(male.NetworkObjectId, false);
                        }
                    }
                    else if (assignedCount < GateAssignmentRules.MaxGuardCount)
                    {
                        if (GUI.Button(new Rect(buttonX, rowY, 106f, 24f), "Assign"))
                        {
                            RequestSetGuardRpc(male.NetworkObjectId, true);
                        }
                    }
                    else
                    {
                        GUI.enabled = false;
                        GUI.Button(new Rect(buttonX, rowY, 106f, 24f), "Full");
                        GUI.enabled = true;
                    }

                    rowY += 28f;
                }
            }

            rowY += 6f;
            string assignedBossId = _gateBossId.Value.ToString() ?? string.Empty;
            GUI.Label(
                new Rect(labelX, rowY, rowWidth, 24f),
                $"Gate Boss: {(string.IsNullOrEmpty(assignedBossId) ? "None" : "Assigned")} (max 1)");
            rowY += 26f;

            NetWildMonster gateDefender = FindOwnGateDefender();
            string gateDefenderState = gateDefender != null
                ? $"{gateDefender.GateDefenseStateDisplay} HP: {gateDefender.GateDefenseHp:0}/{gateDefender.GateDefenseMaxHp:0}"
                : "None";
            GUI.Label(
                new Rect(labelX, rowY, rowWidth, 24f),
                $"Gate Boss state: {gateDefenderState}");
            rowY += 26f;

            if (bossIds.Count == 0)
            {
                GUI.Label(new Rect(labelX, rowY, rowWidth, 24f), "No captured bosses");
                return;
            }

            for (int i = 0; i < bossIds.Count; i++)
            {
                string bossId = bossIds[i];
                bool assigned = string.Equals(
                    assignedBossId,
                    bossId,
                    System.StringComparison.Ordinal);
                GUI.Label(new Rect(labelX, rowY, buttonX - labelX - 8f, 24f), bossNames[i]);
                if (assigned)
                {
                    if (GUI.Button(new Rect(buttonX, rowY, 106f, 24f), "Remove"))
                    {
                        RequestSetGateBossRpc(new FixedString64Bytes(bossId), false);
                    }
                }
                else if (string.IsNullOrEmpty(assignedBossId))
                {
                    if (GUI.Button(new Rect(buttonX, rowY, 106f, 24f), "Assign"))
                    {
                        RequestSetGateBossRpc(new FixedString64Bytes(bossId), true);
                    }
                }
                else
                {
                    GUI.enabled = false;
                    GUI.Button(new Rect(buttonX, rowY, 106f, 24f), "Full");
                    GUI.enabled = true;
                }

                rowY += 28f;
            }
        }
    }
}

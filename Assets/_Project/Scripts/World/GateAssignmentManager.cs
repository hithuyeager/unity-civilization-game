using System;
using System.Collections.Generic;
using Civilization.Building;
using Civilization.Clan;
using Civilization.Core;
using Civilization.DayNight;
using Civilization.Monsters;
using Civilization.Player;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Civilization.World
{
    /// <summary>
    /// Keeps gate guard and boss assignments in GameState and mirrors them with non-blocking visuals.
    /// </summary>
    public sealed class GateAssignmentManager : MonoBehaviour
    {
        private static readonly float[] ExtraOffsets = { 0f, 0.75f, 1.5f, 2.5f, 4f };

        [SerializeField, Min(1f)] private float interactionRange = 5f;
        [SerializeField, Min(0f)] private float guardClearance = 0.45f;
        [SerializeField, Min(0.5f)] private float bossMaxHeight = 2.4f;
        [SerializeField, Min(0.5f)] private float bossMaxWidth = 2.4f;
        [SerializeField, Min(0.5f)] private float bossMaxDepth = 2.4f;
        [SerializeField, Min(0.02f)] private float minimumBossScale = 0.15f;
        [SerializeField, Min(0f)] private float bossClearance = 0.25f;
        [Header("Gate boss combat")]
        [SerializeField, Min(0f)] private float bossFightRange = 15f;
        [SerializeField, Min(0f)] private float bossFightDamage = 80f;
        [SerializeField, Min(0.01f)] private float bossFightAttackInterval = 3f;
        [SerializeField, Min(0f)] private float bossFightAttackDistance = 5f;
        [SerializeField, Min(0f)] private float bossFightMoveSpeed = 6f;
        [SerializeField, Min(0f)] private float bossFightHeight = 4f;
        [SerializeField, Min(0f)] private float bossSoloTriggerRange = 10f;
        [Header("Gate boss duty health")]
        [SerializeField, Min(1f)] private float bossDutyBaseMaxHp = 500f;
        [SerializeField, Min(0f)] private float bossDutyHpBonusPerClanLevelAbove1 = 0.2f;
        [Header("Defender recovery and downtime")]
        [SerializeField, Range(0f, 1f)] private float defenderHealFractionPerSecond = 0.05f;
        [SerializeField, Min(0f)] private float defenderHealDelaySeconds = 10f;
        [SerializeField, Min(0.01f)] private float guardKnockoutSeconds = 60f;
        [SerializeField, Min(0.01f)] private float bossRestSeconds = 300f;

        private enum BossFightSource
        {
            None,
            Guard,
            Autonomous
        }

        private BossFightSource _bossFightSource;
        private readonly HashSet<string> _stationedGuardIds = new(StringComparer.Ordinal);
        private readonly Collider[] _obstacleResults = new Collider[128];
        private ThirdPersonLandMover _playerMover;
        private DragonFlightController _dragonFlightController;
        private NpcManager _npcManager;
        private LandPurchaseManager _landPurchaseManager;
        private BossSpawner _bossSpawner;
        private GameSaveManager _saveManager;
        private HexGridManager _gridManager;
        private SimpleFollowCamera _followCamera;
        private Transform _stationRoot;
        private GameObject _bossDisplay;
        private GateBossDefender _bossDefender;
        private Bounds _bossDisplayLocalBounds;
        private bool _hasBossDisplayLocalBounds;
        private string _bossDisplayId = "";
        private bool _restored;
        private bool _panelOpen;
        private bool _previousCursorVisible;
        private CursorLockMode _previousCursorLockState;
        private SimpleFollowCamera _blockedCamera;
        private bool _hasRememberedFrame;
        private Vector3 _rememberedMidpoint;
        private Vector3 _rememberedAlong;
        private Vector3 _rememberedOutward;
        private float _rememberedClearWidth;
        private float _nextBossLayoutTime;
        private GameState _clanLevelState;
        private int _clanLevel = ClanCombatScaling.MinClanLevel;
        private GateDefenseSession _defense;

        internal int ClanLevel => _clanLevel;
        internal GateDefenseSession Defense => _defense;

        private readonly struct GateFrame
        {
            public GateFrame(Vector3 midpoint, Vector3 along, Vector3 outward, float clearWidth)
            {
                Midpoint = midpoint;
                Along = along;
                Outward = outward;
                ClearWidth = clearWidth;
            }

            public Vector3 Midpoint { get; }
            public Vector3 Along { get; }
            public Vector3 Outward { get; }
            public float ClearWidth { get; }
        }

        public bool IsNearGate { get; private set; }
        public bool IsPanelOpen => _panelOpen;
        public IReadOnlyList<NpcData> Npcs =>
            _npcManager != null ? _npcManager.Npcs : Array.Empty<NpcData>();
        public int GuardCount => State != null && State.GateGuardNpcIds != null
            ? State.GateGuardNpcIds.Count
            : 0;
        public string AssignedBossId => State != null ? State.GateBossId ?? "" : "";
        private GameState State => _playerMover != null ? _playerMover.State : null;

        private void Awake()
        {
            _defense = new GateDefenseSession(
                defenderHealFractionPerSecond,
                defenderHealDelaySeconds,
                guardKnockoutSeconds,
                bossRestSeconds);
            _playerMover = GetComponent<ThirdPersonLandMover>();
            _dragonFlightController = GetComponent<DragonFlightController>();
            _npcManager = FindAnyObjectByType<NpcManager>();
            _landPurchaseManager = FindAnyObjectByType<LandPurchaseManager>();
            _bossSpawner = FindAnyObjectByType<BossSpawner>();
            _saveManager = GetComponent<GameSaveManager>();
            _gridManager = FindAnyObjectByType<HexGridManager>();
            _followCamera = FindAnyObjectByType<SimpleFollowCamera>();

            if (_playerMover != null)
            {
                _playerMover.Teleported += HandleTeleported;
            }

            if (_npcManager == null ||
                _landPurchaseManager == null ||
                _bossSpawner == null ||
                _saveManager == null ||
                _gridManager == null)
            {
                Debug.LogError("GateAssignmentManager is missing required world references.", this);
                enabled = false;
                return;
            }

            var rootObject = new GameObject("Gate Assignments");
            _stationRoot = rootObject.transform;
        }

        private void OnDestroy()
        {
            if (_clanLevelState != null)
            {
                _clanLevelState.ClanLevelChanged -= HandleClanLevelChanged;
                _clanLevelState = null;
            }

            if (_playerMover != null)
            {
                _playerMover.Teleported -= HandleTeleported;
            }

            ClosePanel();
            ClearBossDisplay();
            if (_stationRoot != null)
            {
                Destroy(_stationRoot.gameObject);
            }
        }

        private void OnDisable()
        {
            ClosePanel();
            if (_bossDefender != null)
            {
                _bossDefender.CancelFight();
            }
        }

        private void Update()
        {
            _defense?.Tick(Time.deltaTime);
            if (!_restored || _playerMover == null || State == null)
            {
                return;
            }

            GameState state = State;
            bool hasFrame = TryGetGateFrame(out GateFrame frame);
            IsNearGate = hasFrame &&
                         FlatDistanceSquared(_playerMover.transform.position, frame.Midpoint) <=
                         interactionRange * interactionRange;

            if (_panelOpen && !IsNearGate)
            {
                ClosePanel();
            }

            Keyboard keyboard = Keyboard.current;
            if (IsNearGate && keyboard != null && keyboard.pKey.wasPressedThisFrame)
            {
                if (_panelOpen)
                {
                    ClosePanel();
                }
                else
                {
                    OpenPanel();
                }
            }

            bool frameChanged = hasFrame && HasFrameChanged(frame);
            bool layoutCheckDue = Time.unscaledTime >= _nextBossLayoutTime;
            if (!hasFrame && _bossDefender != null)
            {
                _bossDefender.CancelFight();
            }

            if (frameChanged || layoutCheckDue)
            {
                SynchronizeStations(state, frame, hasFrame, frameChanged);
            }

            UpdateBossFight();
        }

        private void UpdateBossFight()
        {
            if (_bossDefender == null)
            {
                _bossFightSource = BossFightSource.None;
                return;
            }

            if (!_bossDefender.IsEngaged)
            {
                _bossFightSource = BossFightSource.None;
            }

            IDefenderTarget target = _bossDefender.Target;
            if (target != null)
            {
                if (_bossFightSource == BossFightSource.Guard &&
                    !_npcManager.IsGuardTargeting(target))
                {
                    _bossDefender.EndFight();
                }
                else if (_bossFightSource == BossFightSource.Autonomous &&
                         !IsAutonomousTargetValid(target))
                {
                    _bossDefender.EndFight();
                }
            }

            if (_bossFightSource != BossFightSource.None || _bossDefender.IsEngaged)
            {
                return;
            }

            if (_npcManager.HasLivingGuard())
            {
                _npcManager.ForEachGuardTarget(OfferGuardTarget);
                return;
            }

            IDefenderTarget autonomousTarget = FindAutonomousTarget();
            if (autonomousTarget == null)
            {
                return;
            }

            _bossDefender.JoinFight(autonomousTarget);
            if (_bossDefender.Target != null)
            {
                _bossFightSource = BossFightSource.Autonomous;
            }
        }

        private void OfferGuardTarget(IDefenderTarget target)
        {
            if (_bossDefender == null || _bossFightSource != BossFightSource.None)
            {
                return;
            }

            _bossDefender.JoinFight(target);
            if (_bossDefender.Target != null)
            {
                _bossFightSource = BossFightSource.Guard;
            }
        }

        private IDefenderTarget FindAutonomousTarget()
        {
            if (!TryGetBossTriggerGeometry(out Vector3 midpoint, out Vector3 wallCheckStart))
            {
                return null;
            }

            WildMonster[] monsters = FindObjectsByType<WildMonster>(FindObjectsInactive.Exclude);
            VampireRaider[] vampires = FindObjectsByType<VampireRaider>(FindObjectsInactive.Exclude);
            return _npcManager.FindNearestHostileTarget(
                midpoint,
                wallCheckStart,
                bossSoloTriggerRange,
                monsters,
                vampires);
        }

        private bool IsAutonomousTargetValid(IDefenderTarget target)
        {
            if (!TryGetBossTriggerGeometry(out Vector3 midpoint, out Vector3 wallCheckStart))
            {
                return false;
            }

            return _npcManager.IsHostileTargetValid(
                target,
                midpoint,
                wallCheckStart,
                bossSoloTriggerRange);
        }

        private bool TryGetBossTriggerGeometry(out Vector3 midpoint, out Vector3 wallCheckStart)
        {
            Vector3 outward;
            if (TryGetGateFrame(out GateFrame frame))
            {
                midpoint = frame.Midpoint;
                outward = frame.Outward;
            }
            else if (_hasRememberedFrame)
            {
                midpoint = _rememberedMidpoint;
                outward = _rememberedOutward;
            }
            else
            {
                midpoint = default;
                wallCheckStart = default;
                return false;
            }

            float outsideDistance = NpcManager.NpcScale * 0.5f + guardClearance;
            wallCheckStart = midpoint + outward * outsideDistance;
            wallCheckStart.y = midpoint.y;
            return true;
        }

        /// <summary>
        /// Reconciles visual stations with state after a load or new-world reset.
        /// Returns whether invalid assignments were removed from state.
        /// </summary>
        public bool RestoreFromState(GameState state)
        {
            if (state == null)
            {
                return false;
            }

            state.EnsureInitialized();
            _defense?.Reset();
            SubscribeToClanLevel(state);
            ClosePanel();
            ClearBossDisplay();
            _stationedGuardIds.Clear();
            _hasRememberedFrame = false;
            _restored = true;

            bool changed = PruneInvalidAssignments(state);
            bool hasFrame = TryGetGateFrame(out GateFrame frame);
            SynchronizeStations(state, frame, hasFrame, true);
            return changed;
        }

        private void SubscribeToClanLevel(GameState state)
        {
            if (state == null || ReferenceEquals(state, _clanLevelState))
            {
                return;
            }

            if (_clanLevelState != null)
            {
                _clanLevelState.ClanLevelChanged -= HandleClanLevelChanged;
            }

            _clanLevelState = state;
            _clanLevel = state.ClanLevel;
            _clanLevelState.ClanLevelChanged += HandleClanLevelChanged;
        }

        private void HandleClanLevelChanged(int clanLevel)
        {
            _clanLevel = clanLevel;
            if (_defense == null || State == null || string.IsNullOrEmpty(State.GateBossId))
            {
                return;
            }

            DefenderHandle bossHandle = DefenderHandle.ForBoss(State.GateBossId);
            _defense.SetMaxHp(bossHandle, CalculateBossDutyMaxHp());
            _bossDefender?.RefreshFromDefense();
        }

        public bool IsGuardAssigned(string stableId)
        {
            GameState state = State;
            return state != null &&
                   !string.IsNullOrWhiteSpace(stableId) &&
                   state.GateGuardNpcIds.Contains(stableId.Trim());
        }

        /// <summary>
        /// Assigns an existing male NPC to the gate and saves the change.
        /// </summary>
        public bool AssignGuard(string stableId)
        {
            GameState state = State;
            if (!_restored ||
                state == null ||
                !_npcManager.TryGetMale(stableId, out _, out _) ||
                !state.AssignGateGuard(stableId))
            {
                return false;
            }

            SynchronizeCurrentStations(state, false);
            _saveManager.SaveNow();
            return true;
        }

        /// <summary>
        /// Removes a gate guard, returns it home, and saves the change.
        /// </summary>
        public bool RemoveGuard(string stableId)
        {
            GameState state = State;
            if (!_restored || state == null || !state.RemoveGateGuard(stableId))
            {
                return false;
            }

            SynchronizeCurrentStations(state, false);
            _saveManager.SaveNow();
            return true;
        }

        /// <summary>
        /// Gets whether the supplied boss is currently assigned to gate duty.
        /// </summary>
        public bool IsBossAssigned(string bossId)
        {
            GameState state = State;
            return state != null &&
                   !string.IsNullOrWhiteSpace(bossId) &&
                   string.Equals(state.GateBossId, bossId.Trim(), StringComparison.Ordinal);
        }

        /// <summary>
        /// Gets whether the supplied gate boss is knocked out or resting from gate duty.
        /// </summary>
        public bool IsBossRestingOrDown(string bossId)
        {
            if (_defense == null || string.IsNullOrWhiteSpace(bossId))
            {
                return false;
            }

            DefenderHandle handle = DefenderHandle.ForBoss(bossId.Trim());
            return _defense.IsDown(handle);
        }

        /// <summary>
        /// Assigns a captured boss to the gate and saves the change.
        /// </summary>
        public bool AssignBoss(string bossId)
        {
            GameState state = State;
            if (string.Equals((bossId ?? "").Trim(), BossIds.Dragon, StringComparison.Ordinal) &&
                _dragonFlightController != null &&
                _dragonFlightController.IsActive)
            {
                Civilization.UI.PlayerVitalsHud.ShowRefusedAction("Dismiss the Dragon first");
                return false;
            }

            if (!_restored ||
                state == null ||
                !state.IsBossCaptured(bossId) ||
                !_bossSpawner.TryGetDefinition(bossId, out _) ||
                !state.AssignGateBoss(bossId))
            {
                return false;
            }

            ClearBossDisplay();
            SynchronizeCurrentStations(state, true);
            _saveManager.SaveNow();
            return true;
        }

        /// <summary>
        /// Removes the gate boss display without returning the boss to the wild and saves the change.
        /// </summary>
        public bool RemoveBoss()
        {
            GameState state = State;
            if (!_restored || state == null || !state.ClearGateBoss())
            {
                return false;
            }

            SynchronizeCurrentStations(state, true);
            _saveManager.SaveNow();
            return true;
        }

        private void SynchronizeCurrentStations(GameState state, bool forceBossLayout)
        {
            bool hasFrame = TryGetGateFrame(out GateFrame frame);
            SynchronizeStations(state, frame, hasFrame, forceBossLayout);
        }

        private void SynchronizeStations(
            GameState state,
            GateFrame frame,
            bool hasFrame,
            bool forceBossLayout)
        {
            SyncGuards(state, frame, hasFrame);
            if (!hasFrame)
            {
                ClearBossDisplay();
                _hasRememberedFrame = false;
                _nextBossLayoutTime = Time.unscaledTime + 0.3f;
                return;
            }

            RememberFrame(frame);
            SyncBossDisplay(state, frame, forceBossLayout);
            _nextBossLayoutTime = Time.unscaledTime + 0.3f;
        }

        private void SyncGuards(GameState state, GateFrame frame, bool hasFrame)
        {
            if (!hasFrame)
            {
                ReturnAllStationedGuards();
                return;
            }

            var desired = state.GateGuardNpcIds;
            var noLongerAssigned = new List<string>();
            foreach (string stationedId in _stationedGuardIds)
            {
                if (!desired.Contains(stationedId))
                {
                    noLongerAssigned.Add(stationedId);
                }
            }

            for (int i = 0; i < noLongerAssigned.Count; i++)
            {
                string stableId = noLongerAssigned[i];
                _npcManager.ReturnMaleHome(stableId);
                _stationedGuardIds.Remove(stableId);
            }

            float halfOpening = frame.ClearWidth * 0.5f;
            float guardRadius = NpcManager.NpcScale * 0.5f;
            float lateralDistance = halfOpening + guardClearance + guardRadius;
            float outsideDistance = guardRadius + guardClearance;
            Quaternion outwardRotation = Quaternion.LookRotation(frame.Outward, Vector3.up);

            for (int i = 0; i < desired.Count && i < 2; i++)
            {
                string stableId = desired[i];
                if (!_npcManager.TryGetMale(stableId, out _, out _))
                {
                    _npcManager.ReturnMaleHome(stableId);
                    _stationedGuardIds.Remove(stableId);
                    continue;
                }

                float side = i == 0 ? -1f : 1f;
                Vector3 position = frame.Midpoint +
                                   frame.Along * (side * lateralDistance) +
                                   frame.Outward * outsideDistance;
                position.y = frame.Midpoint.y + NpcManager.NpcScale;
                if (_npcManager.StationMale(stableId, position, outwardRotation))
                {
                    _stationedGuardIds.Add(stableId);
                }
            }
        }

        private void ReturnAllStationedGuards()
        {
            foreach (string stableId in _stationedGuardIds)
            {
                _npcManager.ReturnMaleHome(stableId);
            }

            _stationedGuardIds.Clear();
        }

        private void SyncBossDisplay(GameState state, GateFrame frame, bool forceLayout)
        {
            string desiredBossId = state.GateBossId ?? "";
            if (string.IsNullOrEmpty(desiredBossId) ||
                !state.IsBossCaptured(desiredBossId) ||
                !_bossSpawner.TryGetDefinition(desiredBossId, out _))
            {
                ClearBossDisplay();
                return;
            }

            bool created = false;
            if (_bossDisplay == null || _bossDisplayId != desiredBossId)
            {
                ClearBossDisplay();
                GameObject postObject = new("Gate Boss Post");
                Transform postTransform = postObject.transform;
                postTransform.SetParent(_stationRoot, false);
                postTransform.localPosition = Vector3.zero;
                postTransform.localRotation = Quaternion.identity;
                postTransform.localScale = Vector3.one;

                GameObject motionObject = new("Motion");
                Transform motionTransform = motionObject.transform;
                motionTransform.SetParent(postTransform, false);
                motionTransform.localPosition = Vector3.zero;
                motionTransform.localRotation = Quaternion.identity;
                motionTransform.localScale = Vector3.one;

                if (!_bossSpawner.TryCreateCapturedBossDisplay(
                        desiredBossId,
                        motionTransform,
                        out GameObject visual))
                {
                    Destroy(postObject);
                    Debug.LogError(
                        $"Could not create a gate display for captured boss '{desiredBossId}'.",
                        this);
                    return;
                }

                _bossDisplay = postObject;
                _bossDisplayId = desiredBossId;
                _hasBossDisplayLocalBounds = TryCacheBossLocalBounds(visual);
                DefenderHandle bossHandle = DefenderHandle.ForBoss(desiredBossId);
                _defense.RegisterOrUpdateMaxHp(bossHandle, CalculateBossDutyMaxHp());
                _bossDefender = postObject.AddComponent<GateBossDefender>();
                _bossDefender.Initialize(
                    motionTransform,
                    this,
                    bossHandle,
                    bossFightRange,
                    bossFightDamage,
                    bossFightAttackInterval,
                    bossFightAttackDistance,
                    bossFightMoveSpeed,
                    bossFightHeight);
                created = true;
            }

            LayoutBossDisplay(frame, created || forceLayout);
        }

        private void LayoutBossDisplay(GateFrame frame, bool forceSearch)
        {
            if (_bossDisplay == null)
            {
                return;
            }

            if (!_landPurchaseManager.TryGetGateHexes(out HexCoord innerHex, out _))
            {
                CancelBossFight();
                _bossDisplay.SetActive(false);
                return;
            }

            float corridorHalfWidth = frame.ClearWidth * 0.5f + guardClearance;
            if (!forceSearch &&
                _bossDisplay.activeSelf &&
                TryCalculateBossBounds(out Bounds currentBounds) &&
                IsPlacementValid(currentBounds, frame, corridorHalfWidth, innerHex))
            {
                return;
            }

            CancelBossFight();
            _bossDisplay.SetActive(true);
            _bossDisplay.transform.localPosition = Vector3.zero;
            _bossDisplay.transform.localRotation = Quaternion.identity;
            _bossDisplay.transform.localScale = Vector3.one;
            if (!TryCalculateBossBounds(out Bounds baseBounds) ||
                baseBounds.size.x <= 0.001f ||
                baseBounds.size.y <= 0.001f ||
                baseBounds.size.z <= 0.001f)
            {
                _bossDisplay.SetActive(false);
                return;
            }

            float desiredScale = Mathf.Min(
                1f,
                Mathf.Min(
                    bossMaxHeight / baseBounds.size.y,
                    bossMaxWidth / baseBounds.size.x,
                    bossMaxDepth / baseBounds.size.z));
            if (desiredScale <= 0.0001f || !IsFinite(desiredScale))
            {
                _bossDisplay.SetActive(false);
                return;
            }

            Quaternion outwardRotation = Quaternion.LookRotation(frame.Outward, Vector3.up);
            float minimumScale = Mathf.Min(desiredScale, Mathf.Max(0.02f, minimumBossScale));
            for (int scaleStep = 0; scaleStep < 14; scaleStep++)
            {
                float scale = scaleStep == 13
                    ? minimumScale
                    : Mathf.Max(minimumScale, desiredScale * Mathf.Pow(0.82f, scaleStep));
                _bossDisplay.transform.localScale = Vector3.one * scale;
                _bossDisplay.transform.localRotation = outwardRotation;
                _bossDisplay.transform.localPosition = Vector3.zero;
                if (!TryCalculateBossBounds(out Bounds originBounds))
                {
                    continue;
                }

                Vector3 extents = originBounds.extents;
                float halfAlong = Mathf.Abs(frame.Along.x) * extents.x +
                                  Mathf.Abs(frame.Along.z) * extents.z;
                float halfDepth = Mathf.Abs(frame.Outward.x) * extents.x +
                                  Mathf.Abs(frame.Outward.z) * extents.z;

                for (int depthIndex = 0; depthIndex < ExtraOffsets.Length; depthIndex++)
                {
                    float inwardDistance = halfDepth + bossClearance + ExtraOffsets[depthIndex];
                    for (int lateralIndex = 0; lateralIndex < ExtraOffsets.Length; lateralIndex++)
                    {
                        float lateralDistance = corridorHalfWidth + halfAlong +
                                                bossClearance + ExtraOffsets[lateralIndex];
                        for (int sideIndex = 0; sideIndex < 2; sideIndex++)
                        {
                            float side = sideIndex == 0 ? 1f : -1f;
                            Vector3 targetCenter = frame.Midpoint +
                                                   frame.Along * (side * lateralDistance) -
                                                   frame.Outward * inwardDistance;
                            targetCenter.y = frame.Midpoint.y;
                            Vector3 position = targetCenter - new Vector3(
                                originBounds.center.x,
                                0f,
                                originBounds.center.z);
                            _bossDisplay.transform.localPosition = position;
                            if (!TryCalculateBossBounds(out Bounds candidateBounds))
                            {
                                continue;
                            }

                            position.y += frame.Midpoint.y - candidateBounds.min.y;
                            _bossDisplay.transform.localPosition = position;
                            if (!TryCalculateBossBounds(out candidateBounds))
                            {
                                continue;
                            }

                            if (!IsPlacementValid(candidateBounds, frame, corridorHalfWidth, innerHex))
                            {
                                continue;
                            }

                            _bossDisplay.SetActive(true);
                            _nextBossLayoutTime = Time.unscaledTime + 0.3f;
                            return;
                        }
                    }
                }

                if (Mathf.Approximately(scale, minimumScale))
                {
                    break;
                }
            }

            _bossDisplay.SetActive(false);
            _nextBossLayoutTime = Time.unscaledTime + 0.3f;
        }

        private bool IsPlacementValid(
            Bounds bounds,
            GateFrame frame,
            float corridorHalfWidth,
            HexCoord innerHex)
        {
            return KeepsPassageClear(bounds, frame, corridorHalfWidth) &&
                   IsInsideHex(bounds, innerHex) &&
                   !OverlapsObstacle(bounds);
        }

        private bool KeepsPassageClear(Bounds bounds, GateFrame frame, float corridorHalfWidth)
        {
            float lateralCenter = Vector3.Dot(bounds.center - frame.Midpoint, frame.Along);
            float halfAlong = Mathf.Abs(frame.Along.x) * bounds.extents.x +
                              Mathf.Abs(frame.Along.z) * bounds.extents.z;
            return Mathf.Abs(lateralCenter) - halfAlong >= corridorHalfWidth - 0.001f;
        }

        private bool IsInsideHex(Bounds bounds, HexCoord innerHex)
        {
            for (int xIndex = 0; xIndex < 2; xIndex++)
            {
                float x = xIndex == 0 ? bounds.min.x : bounds.max.x;
                for (int zIndex = 0; zIndex < 2; zIndex++)
                {
                    float z = zIndex == 0 ? bounds.min.z : bounds.max.z;
                    if (!_gridManager.WorldToHex(new Vector3(x, bounds.center.y, z)).Equals(innerHex))
                    {
                        return false;
                    }
                }
            }

            return _gridManager.WorldToHex(bounds.center).Equals(innerHex);
        }

        private bool OverlapsObstacle(Bounds bounds)
        {
            Vector3 halfExtents = bounds.extents + Vector3.one * 0.05f;
            int hitCount = Physics.OverlapBoxNonAlloc(
                bounds.center,
                halfExtents,
                _obstacleResults,
                Quaternion.identity,
                ~0,
                QueryTriggerInteraction.Collide);
            for (int i = 0; i < hitCount; i++)
            {
                Collider collider = _obstacleResults[i];
                if (collider == null)
                {
                    continue;
                }

                if (_landPurchaseManager.IsPerimeterCollider(collider) ||
                    collider.GetComponentInParent<ResourceNode>() != null ||
                    IsBuildingCollider(collider))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool IsBuildingCollider(Collider collider)
        {
            Transform current = collider.transform;
            while (current != null)
            {
                if (current.GetComponent<HomeBuilding>() != null ||
                    current.name == "Home" ||
                    current.name == "NPC House" ||
                    current.name == "Stable" ||
                    current.name == "Stable Barn")
                {
                    return true;
                }

                current = current.parent;
            }

            return false;
        }

        private bool TryCacheBossLocalBounds(GameObject visual)
        {
            if (_bossDisplay == null || visual == null)
            {
                return false;
            }

            Renderer[] renderers = visual.GetComponentsInChildren<Renderer>(false);
            Transform postTransform = _bossDisplay.transform;
            bool hasBounds = false;
            Bounds localBounds = default;
            for (int i = 0; i < renderers.Length; i++)
            {
                Renderer renderer = renderers[i];
                if (renderer == null ||
                    !renderer.enabled ||
                    !renderer.gameObject.activeInHierarchy)
                {
                    continue;
                }

                Bounds rendererBounds = renderer.bounds;
                Vector3 min = rendererBounds.min;
                Vector3 max = rendererBounds.max;
                for (int cornerIndex = 0; cornerIndex < 8; cornerIndex++)
                {
                    Vector3 corner = new(
                        (cornerIndex & 1) == 0 ? min.x : max.x,
                        (cornerIndex & 2) == 0 ? min.y : max.y,
                        (cornerIndex & 4) == 0 ? min.z : max.z);
                    Vector3 localCorner = postTransform.InverseTransformPoint(corner);
                    if (!hasBounds)
                    {
                        localBounds = new Bounds(localCorner, Vector3.zero);
                        hasBounds = true;
                    }
                    else
                    {
                        localBounds.Encapsulate(localCorner);
                    }
                }
            }

            _bossDisplayLocalBounds = localBounds;
            return hasBounds;
        }

        private bool TryCalculateBossBounds(out Bounds bounds)
        {
            bounds = default;
            if (!_hasBossDisplayLocalBounds || _bossDisplay == null)
            {
                return false;
            }

            Transform postTransform = _bossDisplay.transform;
            Bounds localBounds = _bossDisplayLocalBounds;
            Vector3 localMin = localBounds.min;
            Vector3 localMax = localBounds.max;
            bool hasBounds = false;
            for (int cornerIndex = 0; cornerIndex < 8; cornerIndex++)
            {
                Vector3 corner = new(
                    (cornerIndex & 1) == 0 ? localMin.x : localMax.x,
                    (cornerIndex & 2) == 0 ? localMin.y : localMax.y,
                    (cornerIndex & 4) == 0 ? localMin.z : localMax.z);
                Vector3 worldCorner = postTransform.TransformPoint(corner);
                if (!hasBounds)
                {
                    bounds = new Bounds(worldCorner, Vector3.zero);
                    hasBounds = true;
                }
                else
                {
                    bounds.Encapsulate(worldCorner);
                }
            }

            return hasBounds;
        }

        private void CancelBossFight()
        {
            if (_bossDefender != null)
            {
                _bossDefender.CancelFight();
            }
        }

        private bool PruneInvalidAssignments(GameState state)
        {
            bool changed = false;
            for (int i = state.GateGuardNpcIds.Count - 1; i >= 0; i--)
            {
                if (!_npcManager.TryGetMale(state.GateGuardNpcIds[i], out _, out _))
                {
                    state.GateGuardNpcIds.RemoveAt(i);
                    changed = true;
                }
            }

            if (!string.IsNullOrEmpty(state.GateBossId) &&
                (!state.IsBossCaptured(state.GateBossId) ||
                 !_bossSpawner.TryGetDefinition(state.GateBossId, out _)))
            {
                state.GateBossId = string.Empty;
                changed = true;
            }

            return changed;
        }

        private bool TryGetGateFrame(out GateFrame frame)
        {
            if (_landPurchaseManager != null &&
                _landPurchaseManager.TryGetGateFrame(
                    out Vector3 midpoint,
                    out Vector3 along,
                    out Vector3 outward,
                    out float clearWidth))
            {
                frame = new GateFrame(midpoint, along, outward, clearWidth);
                return true;
            }

            frame = default;
            return false;
        }

        private bool HasFrameChanged(GateFrame frame)
        {
            return !_hasRememberedFrame ||
                   _rememberedMidpoint != frame.Midpoint ||
                   _rememberedAlong != frame.Along ||
                   _rememberedOutward != frame.Outward ||
                   !Mathf.Approximately(_rememberedClearWidth, frame.ClearWidth);
        }

        private void RememberFrame(GateFrame frame)
        {
            _hasRememberedFrame = true;
            _rememberedMidpoint = frame.Midpoint;
            _rememberedAlong = frame.Along;
            _rememberedOutward = frame.Outward;
            _rememberedClearWidth = frame.ClearWidth;
        }

        private float CalculateBossDutyMaxHp()
        {
            return ClanCombatScaling.ScaleDefenderHealth(
                bossDutyBaseMaxHp,
                _clanLevel,
                bossDutyHpBonusPerClanLevelAbove1);
        }

        internal void RegisterGuardDefender(string stableId, float maxHp)
        {
            _defense?.RegisterOrUpdateMaxHp(DefenderHandle.ForGuard(stableId), maxHp);
        }

        internal void SetDefenderMaxHp(DefenderHandle handle, float maxHp)
        {
            _defense?.SetMaxHp(handle, maxHp);
        }

        internal bool IsDefenderDown(DefenderHandle handle)
        {
            return _defense != null && _defense.IsDown(handle);
        }

        internal bool TryGetDefenderHealth(
            DefenderHandle handle,
            out GateDefenseSession.HealthSnapshot health)
        {
            if (_defense != null && _defense.TryGetHealth(handle, out health))
            {
                return true;
            }

            health = default;
            return false;
        }

        /// <summary>
        /// Resolves a conscious, currently assigned defender to its live world position.
        /// </summary>
        internal bool TryGetAvailableDefenderPosition(DefenderHandle handle, out Vector3 position)
        {
            position = default;
            GameState state = State;
            if (_defense == null || state == null || !_defense.IsAvailable(handle))
            {
                return false;
            }

            if (handle.Kind == DefenderKind.Guard)
            {
                return state.GateGuardNpcIds.Contains(handle.Id) &&
                       _npcManager.TryGetStationedGuardPosition(handle.Id, out position);
            }

            if (state.GateBossId != handle.Id ||
                _bossDefender == null ||
                _bossDisplay == null ||
                !_bossDisplay.activeInHierarchy)
            {
                return false;
            }

            position = _bossDefender.TargetPosition;
            return true;
        }

        /// <summary>
        /// Applies a conscious defender's attack and lets the Dog record a valid attacker.
        /// </summary>
        internal bool TryDefenderAttackDog(DefenderHandle handle, WildMonster dog, float damage)
        {
            if (dog == null ||
                !TryGetAvailableDefenderPosition(handle, out _) ||
                !dog.TakeDamageFromDefender(damage, handle))
            {
                return false;
            }

            return true;
        }

        /// <summary>
        /// Applies a conscious defender's attack to a Dog or vampire target.
        /// </summary>
        internal bool TryDefenderAttackTarget(DefenderHandle handle, IDefenderTarget target, float damage)
        {
            if (target == null ||
                !target.IsTargetable ||
                !TryGetAvailableDefenderPosition(handle, out _))
            {
                return false;
            }

            if (target is WildMonster dog)
            {
                return TryDefenderAttackDog(handle, dog, damage);
            }

            return target.TakeDamageFromDefender(damage, handle);
        }

        /// <summary>
        /// Applies a Dog's retaliation damage through the runtime defense session.
        /// </summary>
        internal bool TryDogAttackDefender(DefenderHandle handle, float damage)
        {
            return ApplyDefenderDamage(handle, damage);
        }

        /// <summary>
        /// Applies a vampire's attack through the runtime defense session.
        /// </summary>
        internal bool TryVampireAttackDefender(DefenderHandle handle, float damage)
        {
            return ApplyDefenderDamage(handle, damage);
        }

        private bool ApplyDefenderDamage(DefenderHandle handle, float damage)
        {
            if (_defense == null || !TryGetAvailableDefenderPosition(handle, out _))
            {
                return false;
            }

            GateDefenseSession.DamageResult result = _defense.ApplyDamage(handle, damage);
            if (!result.Applied)
            {
                return false;
            }

            if (result.KnockedOut)
            {
                HandleDefenderKnockedOut(handle);
            }

            return true;
        }

        /// <summary>
        /// Invokes the visitor for every conscious, currently assigned defender and its world position.
        /// </summary>
        internal void ForEachAvailableDefender(Action<DefenderHandle, Vector3> visitor)
        {
            if (visitor == null || _defense == null || State == null)
            {
                return;
            }

            for (int i = 0; i < State.GateGuardNpcIds.Count; i++)
            {
                string guardId = State.GateGuardNpcIds[i];
                DefenderHandle guardHandle = DefenderHandle.ForGuard(guardId);
                if (TryGetAvailableDefenderPosition(guardHandle, out Vector3 guardPosition))
                {
                    visitor(guardHandle, guardPosition);
                }
            }

            string bossId = State.GateBossId;
            if (!string.IsNullOrEmpty(bossId))
            {
                DefenderHandle bossHandle = DefenderHandle.ForBoss(bossId);
                if (TryGetAvailableDefenderPosition(bossHandle, out Vector3 bossPosition))
                {
                    visitor(bossHandle, bossPosition);
                }
            }
        }

        private void HandleDefenderKnockedOut(DefenderHandle handle)
        {
            if (handle.Kind == DefenderKind.Guard)
            {
                _npcManager.NotifyGuardKnockedOut(handle.Id);
                Debug.Log($"Gate guard '{handle.Id}' was knocked out.", this);
                return;
            }

            _bossDefender?.NotifyKnockedOut();
            Debug.Log($"Gate boss '{handle.Id}' was knocked out.", this);
        }

        private void ClearBossDisplay()
        {
            CancelBossFight();
            if (_bossDisplay != null)
            {
                _bossDisplay.SetActive(false);
                Destroy(_bossDisplay);
            }

            _bossDisplay = null;
            _bossDefender = null;
            _bossFightSource = BossFightSource.None;
            _hasBossDisplayLocalBounds = false;
            _bossDisplayLocalBounds = default;
            _bossDisplayId = "";
        }

        private void OpenPanel()
        {
            if (_panelOpen)
            {
                return;
            }

            _panelOpen = true;
            _previousCursorVisible = Cursor.visible;
            _previousCursorLockState = Cursor.lockState;
            Cursor.visible = true;
            Cursor.lockState = CursorLockMode.None;

            _blockedCamera = _followCamera != null
                ? _followCamera
                : FindAnyObjectByType<SimpleFollowCamera>();
            if (_blockedCamera != null)
            {
                _blockedCamera.SetPointerInputBlocked(true);
            }
        }

        private void ClosePanel()
        {
            if (!_panelOpen)
            {
                return;
            }

            _panelOpen = false;
            if (_blockedCamera != null)
            {
                _blockedCamera.SetPointerInputBlocked(false);
                _blockedCamera = null;
            }

            Cursor.visible = _previousCursorVisible;
            Cursor.lockState = _previousCursorLockState;
        }

        private void HandleTeleported()
        {
            ClosePanel();
        }

        private static float FlatDistanceSquared(Vector3 first, Vector3 second)
        {
            float dx = first.x - second.x;
            float dz = first.z - second.z;
            return dx * dx + dz * dz;
        }

        private static bool IsFinite(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }
    }
}

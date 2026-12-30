using Civilization.Building;
using Civilization.Core;
using Civilization.Monsters;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Civilization.Player
{
    /// <summary>
    /// Captures nearby weakened bosses or wild monsters using keyboard input.
    /// </summary>
    public sealed class PlayerMonsterInteractor : MonoBehaviour
    {
        private const float InteractionRange = 4f;

        [Header("Horse capture")]
        [SerializeField, Range(0f, 1f)] private float horseCaptureHpThreshold = 0.35f;
        [SerializeField, Range(0f, 1f)] private float horseCaptureSuccessChance = 0.7f;

        [Header("Boss capture")]
        [SerializeField, Min(0f)] private float bossInteractionRange = 6f;

        private readonly Collider[] _overlapResults = new Collider[32];
        private readonly MonsterBag _bag = new();
        private ThirdPersonLandMover _mover;
        private GameState _state;
        private BuildManager _buildManager;
        private GameSaveManager _saveManager;
        private BossSpawner _bossSpawner;

        /// <summary>
        /// Gets the captured monster bag.
        /// </summary>
        public MonsterBag Bag => _bag;

        private void Awake()
        {
            _mover = GetComponent<ThirdPersonLandMover>();
            _state = _mover != null ? _mover.State : null;
            _buildManager = GetComponent<BuildManager>();
            if (_buildManager == null)
            {
                _buildManager = FindAnyObjectByType<BuildManager>();
            }

            _saveManager = GetComponent<GameSaveManager>();
            if (_saveManager == null)
            {
                _saveManager = FindAnyObjectByType<GameSaveManager>();
            }

            _bossSpawner = FindAnyObjectByType<BossSpawner>();
        }

        private void Update()
        {
            Keyboard keyboard = Keyboard.current;
            if (keyboard == null ||
                (_mover != null && (_mover.IsMounted || _mover.IsDragonMounted)))
            {
                return;
            }

            if (keyboard.cKey.wasPressedThisFrame)
            {
                CaptureNearestTarget();
            }
        }

        private void CaptureNearestTarget()
        {
            WildMonster nearestWild = FindNearestWildMonster(
                out float nearestWildDistanceSquared,
                out WildMonster capturableWild,
                out float capturableWildDistanceSquared);
            Boss nearestBoss = FindNearestBoss(
                out float nearestBossDistanceSquared,
                out Boss capturableBoss,
                out float capturableBossDistanceSquared);

            if (capturableBoss != null &&
                (capturableWild == null || capturableBossDistanceSquared < capturableWildDistanceSquared))
            {
                _bossSpawner.TryCaptureBoss(capturableBoss);
                return;
            }

            if (capturableWild != null)
            {
                CaptureWildMonster(capturableWild);
                return;
            }

            if (nearestBoss != null &&
                (nearestWild == null || nearestBossDistanceSquared < nearestWildDistanceSquared))
            {
                ShowBossCaptureRefusal(nearestBoss);
                return;
            }

            if (nearestWild == null)
            {
                return;
            }

            if (nearestWild.Data != null && nearestWild.Data.Species == MonsterSpecies.Horse)
            {
                CaptureHorse(nearestWild);
                return;
            }

            Debug.Log("Monster is not weakened enough to capture.", this);
        }

        private void CaptureWildMonster(WildMonster monster)
        {
            if (!monster.TryCapture())
            {
                Debug.Log("Monster is not weakened enough to capture.", this);
                return;
            }

            _bag.AddMonster(monster.Data);
            Destroy(monster.gameObject);
            _bag.LogBag();
        }

        private void ShowBossCaptureRefusal(Boss boss)
        {
            BossDefinition definition = boss.Definition;
            string displayName = string.IsNullOrWhiteSpace(definition.DisplayName)
                ? definition.Id
                : definition.DisplayName;
            float threshold = Mathf.Clamp01(definition.CaptureThreshold);
            Civilization.UI.PlayerVitalsHud.ShowRefusedAction(
                $"Weaken the {displayName} below {threshold * 100f:0.#}% HP first");
        }

        private bool CanCaptureWildMonster(WildMonster monster)
        {
            if (monster == null || monster.Data == null || monster.IsCaptured || monster.IsDead)
            {
                return false;
            }

            if (monster.Data.Species != MonsterSpecies.Horse)
            {
                return monster.CanCapture();
            }

            if (_state == null || _buildManager == null)
            {
                return false;
            }

            _state.EnsureInitialized();
            if (!_state.HasStable || _state.OwnedHorses.Count >= _buildManager.HorseLimit)
            {
                return false;
            }

            return monster.IsHorseCapturable(Mathf.Clamp01(horseCaptureHpThreshold));
        }

        private bool CanCaptureBoss(Boss boss)
        {
            return _bossSpawner != null && _bossSpawner.CanCaptureBoss(boss);
        }

        private void CaptureHorse(WildMonster horse)
        {
            if (_state == null || _buildManager == null)
            {
                Debug.LogError("Horse capture requires player state and BuildManager references.", this);
                return;
            }

            _state.EnsureInitialized();
            if (!_state.HasStable)
            {
                Civilization.UI.PlayerVitalsHud.ShowRefusedAction("Build a Stable first (G)");
                return;
            }

            int horseLimit = _buildManager.HorseLimit;
            int ownedCount = _state.OwnedHorses.Count;
            if (ownedCount >= horseLimit)
            {
                Civilization.UI.PlayerVitalsHud.ShowRefusedAction($"Horse limit reached ({ownedCount}/{horseLimit})");
                return;
            }

            float hpThreshold = Mathf.Clamp01(horseCaptureHpThreshold);
            if (!horse.IsHorseCapturable(hpThreshold))
            {
                Civilization.UI.PlayerVitalsHud.ShowRefusedAction(
                    $"Weaken the horse below {hpThreshold * 100f:0.#}% HP first");
                return;
            }

            if (!horse.TryCaptureHorse(hpThreshold, Mathf.Clamp01(horseCaptureSuccessChance)))
            {
                Civilization.UI.PlayerVitalsHud.ShowRefusedAction("Capture failed - the horse was lost");
                Debug.Log("Horse capture failed. The horse was lost.", this);
                return;
            }

            MonsterData wildData = horse.Data;
            _state.OwnedHorses.Add(new MonsterData
            {
                Id = wildData.Id,
                Species = MonsterSpecies.Horse,
                CurrentHp = wildData.CurrentHp,
                MaxHp = wildData.MaxHp,
                Position = _state.StablePosition,
                IsCaptured = true
            });
            _buildManager.RefreshStableHorseVisuals(_state);
            _saveManager?.SaveNow();
            Debug.Log($"Captured Horse {wildData.Id}. Owned horses: {_state.OwnedHorses.Count}/{horseLimit}.", this);
            Destroy(horse.gameObject);
        }

        private WildMonster FindNearestWildMonster(
            out float nearestDistanceSquared,
            out WildMonster nearestCapturable,
            out float capturableDistanceSquared)
        {
            int hitCount = Physics.OverlapSphereNonAlloc(
                transform.position,
                InteractionRange,
                _overlapResults);

            WildMonster nearestMonster = null;
            float maxDistanceSquared = InteractionRange * InteractionRange;
            nearestDistanceSquared = maxDistanceSquared;
            nearestCapturable = null;
            capturableDistanceSquared = maxDistanceSquared;

            for (int i = 0; i < hitCount; i++)
            {
                Collider hit = _overlapResults[i];
                if (hit == null)
                {
                    continue;
                }

                WildMonster monster = hit.GetComponent<WildMonster>();
                if (monster == null || monster.IsCaptured || monster.IsDead)
                {
                    continue;
                }

                float distanceSquared = (monster.transform.position - transform.position).sqrMagnitude;
                if (distanceSquared > maxDistanceSquared)
                {
                    continue;
                }

                if (distanceSquared <= nearestDistanceSquared)
                {
                    nearestDistanceSquared = distanceSquared;
                    nearestMonster = monster;
                }

                if (distanceSquared <= capturableDistanceSquared && CanCaptureWildMonster(monster))
                {
                    capturableDistanceSquared = distanceSquared;
                    nearestCapturable = monster;
                }
            }

            return nearestMonster;
        }

        private Boss FindNearestBoss(
            out float nearestDistanceSquared,
            out Boss nearestCapturable,
            out float capturableDistanceSquared)
        {
            float range = Mathf.Max(0f, bossInteractionRange);
            int hitCount = Physics.OverlapSphereNonAlloc(
                transform.position,
                range,
                _overlapResults);

            Boss nearestBoss = null;
            float maxDistanceSquared = range * range;
            nearestDistanceSquared = maxDistanceSquared;
            nearestCapturable = null;
            capturableDistanceSquared = maxDistanceSquared;

            for (int i = 0; i < hitCount; i++)
            {
                Collider hit = _overlapResults[i];
                if (hit == null)
                {
                    continue;
                }

                Boss boss = hit.GetComponent<Boss>();
                if (boss == null || !boss.IsAlive)
                {
                    continue;
                }

                float distanceSquared = (boss.transform.position - transform.position).sqrMagnitude;
                if (distanceSquared > maxDistanceSquared)
                {
                    continue;
                }

                if (distanceSquared <= nearestDistanceSquared)
                {
                    nearestDistanceSquared = distanceSquared;
                    nearestBoss = boss;
                }

                if (distanceSquared <= capturableDistanceSquared && CanCaptureBoss(boss))
                {
                    capturableDistanceSquared = distanceSquared;
                    nearestCapturable = boss;
                }
            }

            return nearestBoss;
        }
    }
}

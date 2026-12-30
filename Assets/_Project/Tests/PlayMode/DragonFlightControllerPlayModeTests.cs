#if UNITY_INCLUDE_TESTS
using System.Collections.Generic;
using System.Reflection;
using Civilization.Monsters;
using Civilization.Player;
using Civilization.UI;
using Civilization.World;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Civilization.Tests
{
    public sealed class DragonFlightControllerPlayModeTests
    {
        private sealed class TestPlayer
        {
            public GameObject Root;
            public CharacterController CharacterController;
            public ThirdPersonLandMover Mover;
            public DragonFlightController Controller;
            public GameState State;
        }

        private readonly List<GameObject> _createdObjects = new();
        private readonly List<GameObject> _previouslyActiveRoots = new();
        private GameObject _ground;

        [SetUp]
        public void SetUp()
        {
            _createdObjects.Clear();
            _previouslyActiveRoots.Clear();

            Scene scene = SceneManager.GetActiveScene();
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                if (root != null && root.activeSelf)
                {
                    _previouslyActiveRoots.Add(root);
                    root.SetActive(false);
                }
            }

            _ground = GameObject.CreatePrimitive(PrimitiveType.Cube);
            _ground.name = "Plane (1)";
            _ground.transform.position = new Vector3(0f, -0.5f, 0f);
            _ground.transform.localScale = new Vector3(200f, 1f, 200f);
            Physics.SyncTransforms();
        }

        [TearDown]
        public void TearDown()
        {
            for (int i = _createdObjects.Count - 1; i >= 0; i--)
            {
                if (_createdObjects[i] != null)
                {
                    Object.DestroyImmediate(_createdObjects[i]);
                }
            }

            _createdObjects.Clear();

            if (_ground != null)
            {
                Object.DestroyImmediate(_ground);
                _ground = null;
            }

            for (int i = 0; i < _previouslyActiveRoots.Count; i++)
            {
                if (_previouslyActiveRoots[i] != null)
                {
                    _previouslyActiveRoots[i].SetActive(true);
                }
            }

            _previouslyActiveRoots.Clear();
            Physics.SyncTransforms();
        }

        [Test]
        public void CallIsRefusedWhenUncapturedOnHorseOrGateAssigned()
        {
            TestPlayer player = CreatePlayer(captured: false);
            Assert.IsFalse(player.Controller.TryCallDragon());
            Assert.AreEqual(DragonFlightPhase.Stored, player.Controller.Phase);

            player.State.CapturedBossIds.Add(BossIds.Dragon);
            SetField(player.Mover, "_isMounted", true);
            Assert.IsFalse(player.Controller.TryCallDragon());
            Assert.AreEqual(DragonFlightPhase.Stored, player.Controller.Phase);
            SetField(player.Mover, "_isMounted", false);

            player.State.GateBossId = BossIds.Dragon;
            Assert.IsFalse(player.Controller.TryCallDragon());
            Assert.AreEqual(DragonFlightPhase.Stored, player.Controller.Phase);
            player.State.GateBossId = "";

            Assert.IsTrue(player.Controller.TryCallDragon());
            Assert.AreEqual(DragonFlightPhase.Called, player.Controller.Phase);
            Assert.IsNotNull(player.Controller.DragonVisual);

            Assert.IsTrue(player.Controller.TryDismissDragon());
            Assert.AreEqual(DragonFlightPhase.Stored, player.Controller.Phase);
            Assert.IsNull(player.Controller.DragonVisual);
        }

        [Test]
        public void MountTakeOffFireAndDeathCleanupPreserveTimers()
        {
            TestPlayer player = CreatePlayer(captured: true);
            Assert.IsTrue(player.Controller.TryCallDragon());
            Assert.IsTrue(player.Controller.TryMountDragon());
            Assert.AreEqual(DragonFlightPhase.MountedGrounded, player.Controller.Phase);
            Assert.IsTrue(player.Mover.IsDragonMounted);
            Assert.IsNotNull(player.Controller.DragonVisual);
            Assert.AreSame(player.Root.transform, player.Controller.DragonVisual.transform.parent);

            Assert.IsTrue(player.Controller.TryTakeOff());
            Assert.AreEqual(DragonFlightPhase.Flying, player.Controller.Phase);

            float energyBefore = player.Controller.Energy;
            Assert.IsTrue(player.Controller.TryFireDragon());
            Assert.AreEqual(energyBefore - 0.15f, player.Controller.Energy, 0.001f);
            Assert.AreEqual(2f, player.Controller.CooldownRemaining, 0.001f);

            float energyAfterFirstShot = player.Controller.Energy;
            Assert.IsFalse(player.Controller.TryFireDragon());
            Assert.AreEqual(energyAfterFirstShot, player.Controller.Energy, 0.001f);
            Assert.AreEqual(2f, player.Controller.CooldownRemaining, 0.001f);

            player.State.SetHealth(0f);

            Assert.AreEqual(DragonFlightPhase.Stored, player.Controller.Phase);
            Assert.IsFalse(player.Mover.IsDragonMounted);
            Assert.IsNull(player.Controller.DragonVisual);
            Assert.AreEqual(energyAfterFirstShot, player.Controller.Energy, 0.001f);
            Assert.AreEqual(2f, player.Controller.CooldownRemaining, 0.001f);
            Assert.IsTrue(player.State.IsBossCaptured(BossIds.Dragon));

            player.Controller.ResetForLoad();
            Assert.AreEqual(DragonFlightPhase.Stored, player.Controller.Phase);
            Assert.AreEqual(1f, player.Controller.Energy, 0.0001f);
            Assert.AreEqual(0f, player.Controller.CooldownRemaining, 0.0001f);
            Assert.AreEqual(0f, player.Controller.LockoutRemaining, 0.0001f);
            Assert.IsTrue(player.State.IsBossCaptured(BossIds.Dragon));
        }

        [Test]
        public void FireBurstDamagesOnlyHostileDogs()
        {
            TestPlayer player = CreatePlayer(captured: true);
            Assert.IsTrue(player.Controller.TryCallDragon());
            Assert.IsTrue(player.Controller.TryMountDragon());
            Assert.IsTrue(player.Controller.TryTakeOff());

            Vector3 origin = player.Root.transform.position;
            WildMonster dog = CreateMonster(
                player.Root.transform,
                MonsterSpecies.Dog,
                origin + new Vector3(0f, 0f, 5f),
                captured: false);
            WildMonster bird = CreateMonster(
                player.Root.transform,
                MonsterSpecies.Bird,
                origin + new Vector3(2f, 0f, 5f),
                captured: false);
            WildMonster capturedDog = CreateMonster(
                player.Root.transform,
                MonsterSpecies.Dog,
                origin + new Vector3(-2f, 0f, 5f),
                captured: true);

            GameObject wall = GameObject.CreatePrimitive(PrimitiveType.Cube);
            wall.name = "Dragon Fire Test Wall";
            wall.transform.position = origin + new Vector3(0f, 1f, 4f);
            wall.transform.localScale = new Vector3(1f, 3f, 1f);
            _createdObjects.Add(wall);
            Physics.SyncTransforms();

            Assert.IsTrue(player.Controller.TryFireDragon());
            Assert.AreEqual(75f, dog.Data.CurrentHp, 0.001f);
            Assert.AreEqual(100f, bird.Data.CurrentHp, 0.001f);
            Assert.AreEqual(100f, capturedDog.Data.CurrentHp, 0.001f);
            Assert.AreEqual(100f, player.State.Health, 0.001f);
            Assert.AreEqual(0.85f, player.Controller.Energy, 0.001f);
        }

        [Test]
        public void DismountUsesNearestSafeGroundWhenSideExitIsBlocked()
        {
            TestPlayer player = CreatePlayer(captured: true);
            Assert.IsTrue(player.Controller.TryCallDragon());
            Assert.IsTrue(player.Controller.TryMountDragon());
            Assert.AreEqual(DragonFlightPhase.MountedGrounded, player.Controller.Phase);

            Vector3 dragonPosition = player.Root.transform.position;
            Vector3 right = player.Root.transform.right;
            right.y = 0f;
            right.Normalize();
            Vector3 preferredExit = dragonPosition + right * 1.8f;

            GameObject wall = GameObject.CreatePrimitive(PrimitiveType.Cube);
            wall.name = "Dismount Test Wall";
            wall.transform.position = new Vector3(preferredExit.x, 1.5f, preferredExit.z);
            wall.transform.localScale = new Vector3(1f, 3f, 1f);
            _createdObjects.Add(wall);
            Physics.SyncTransforms();

            Assert.IsTrue(player.Controller.TryDismountDragon());
            Assert.AreEqual(DragonFlightPhase.Called, player.Controller.Phase);

            Vector3 exitPosition = player.Root.transform.position;
            float dx = exitPosition.x - wall.transform.position.x;
            float dz = exitPosition.z - wall.transform.position.z;
            Assert.Greater(Mathf.Sqrt(dx * dx + dz * dz), 0.9f);
            Assert.Greater(exitPosition.y, 0.5f);
        }

        [Test]
        public void DragonFlightHudIsVisibleOnlyWhileMounted()
        {
            TestPlayer player = CreatePlayer(captured: true);
            DragonFlightController controller = player.Controller;
            DragonFlightSession session = controller.Session;
            Assert.IsNotNull(session);

            Assert.AreEqual(DragonFlightPhase.Stored, controller.Phase);
            SetField(session, "<Energy>k__BackingField", 0.4f);
            SetField(session, "<LockoutRemaining>k__BackingField", 5f);
            Assert.IsFalse(controller.IsMounted);
            Assert.IsFalse(PlayerVitalsHud.ShouldShowDragonFlightHud(controller));

            Assert.IsTrue(controller.TryCallDragon());
            Assert.AreEqual(DragonFlightPhase.Called, controller.Phase);
            SetField(session, "<Energy>k__BackingField", 0.4f);
            SetField(session, "<LockoutRemaining>k__BackingField", 5f);
            Assert.IsFalse(controller.IsMounted);
            Assert.IsFalse(PlayerVitalsHud.ShouldShowDragonFlightHud(controller));

            SetField(session, "<LockoutRemaining>k__BackingField", 0f);
            Assert.IsTrue(controller.TryMountDragon());
            Assert.AreEqual(DragonFlightPhase.MountedGrounded, controller.Phase);
            SetField(session, "<Energy>k__BackingField", 0.4f);
            SetField(session, "<LockoutRemaining>k__BackingField", 5f);
            Assert.IsTrue(controller.IsMounted);
            Assert.IsTrue(PlayerVitalsHud.ShouldShowDragonFlightHud(controller));

            SetField(session, "<LockoutRemaining>k__BackingField", 0f);
            Assert.IsTrue(controller.TryTakeOff());
            Assert.AreEqual(DragonFlightPhase.Flying, controller.Phase);
            Assert.IsTrue(PlayerVitalsHud.ShouldShowDragonFlightHud(controller));

            session.Tick(0.4f * 60f);
            Assert.AreEqual(DragonFlightPhase.ForcedGlide, controller.Phase);
            Assert.IsTrue(controller.IsMounted);
            Assert.IsTrue(PlayerVitalsHud.ShouldShowDragonFlightHud(controller));
        }

        private TestPlayer CreatePlayer(bool captured)
        {
            GameObject root = new GameObject("Dragon Test Player");
            root.SetActive(false);
            root.transform.position = new Vector3(0f, 1.08f, 0f);
            _createdObjects.Add(root);

            CharacterController controller = root.AddComponent<CharacterController>();
            controller.height = 2f;
            controller.radius = 0.5f;
            controller.center = Vector3.zero;
            controller.skinWidth = 0.08f;
            controller.stepOffset = 0.3f;

            ThirdPersonLandMover mover = root.AddComponent<ThirdPersonLandMover>();
            PlayerGatherer gatherer = root.AddComponent<PlayerGatherer>();
            SetField(gatherer, "itemDefinitions", System.Array.Empty<Civilization.Core.ItemDefinition>());
            DragonFlightController dragonController = root.AddComponent<DragonFlightController>();

            GameState state = mover.State;
            state.EnsureInitialized();
            state.Position = root.transform.position;
            state.SetHealth(state.MaxHealth);
            state.SetEnergy(state.MaxEnergy);
            if (captured)
            {
                state.CapturedBossIds.Add(BossIds.Dragon);
            }

            root.SetActive(true);
            Physics.SyncTransforms();

            return new TestPlayer
            {
                Root = root,
                CharacterController = controller,
                Mover = mover,
                Controller = dragonController,
                State = state
            };
        }

        private WildMonster CreateMonster(
            Transform playerTransform,
            MonsterSpecies species,
            Vector3 position,
            bool captured)
        {
            GameObject root = new GameObject($"Dragon Fire Test {species}");
            root.transform.position = position;
            CapsuleCollider collider = root.AddComponent<CapsuleCollider>();
            collider.radius = 0.5f;
            collider.height = 2f;
            WildMonster monster = root.AddComponent<WildMonster>();
            _createdObjects.Add(root);

            monster.Initialize(
                species,
                100f,
                1f,
                playerTransform,
                new Bounds(Vector3.zero, new Vector3(200f, 20f, 200f)));
            if (captured)
            {
                monster.Data.IsCaptured = true;
            }

            return monster;
        }

        private static void SetField(object target, string fieldName, object value)
        {
            FieldInfo field = target.GetType().GetField(
                fieldName,
                BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.IsNotNull(field, $"Missing field '{fieldName}'.");
            field.SetValue(target, value);
        }
    }
}
#endif

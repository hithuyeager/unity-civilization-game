using Civilization.Player;
using Civilization.World;
using NUnit.Framework;
using UnityEngine;

namespace Civilization.Tests
{
    public sealed class DragonLandingResolverTests
    {
        private const float BaseX = 5000f;
        private const float BaseZ = 5000f;

        private GameObject _ground;
        private GameObject _wall;

        [TearDown]
        public void TearDown()
        {
            if (_wall != null)
            {
                Object.DestroyImmediate(_wall);
                _wall = null;
            }

            if (_ground != null)
            {
                Object.DestroyImmediate(_ground);
                _ground = null;
            }

            Physics.SyncTransforms();
        }

        private Bounds CreateGround()
        {
            _ground = GameObject.CreatePrimitive(PrimitiveType.Cube);
            _ground.name = "Dragon Landing Test Ground";
            _ground.transform.position = new Vector3(BaseX, -0.5f, BaseZ);
            _ground.transform.localScale = new Vector3(80f, 1f, 80f);
            Physics.SyncTransforms();
            return new Bounds(
                new Vector3(BaseX, 0f, BaseZ),
                new Vector3(80f, 1f, 80f));
        }

        private static DragonLandingSettings CreateSettings()
        {
            return new DragonLandingSettings(
                2f,
                10f,
                1f,
                12,
                0.5f,
                2f,
                1f,
                60f,
                0.7f,
                8,
                16);
        }

        [Test]
        public void SelectsClearGroundAtOriginWhenUnobstructed()
        {
            Bounds bounds = CreateGround();
            DragonLandingResolver resolver = new DragonLandingResolver();
            Vector3 origin = new Vector3(BaseX, 1f, BaseZ);

            bool found = resolver.TryFindNearestSafeGround(
                origin,
                null,
                null,
                null,
                true,
                bounds,
                CreateSettings(),
                out Vector3 result);

            Assert.IsTrue(found);
            Assert.AreEqual(BaseX, result.x, 0.05f);
            Assert.AreEqual(BaseZ, result.z, 0.05f);
            Assert.AreEqual(1f, result.y, 0.05f);
        }

        [Test]
        public void RejectsObstructedPositionAndFindsNearestClearGround()
        {
            Bounds bounds = CreateGround();
            _wall = GameObject.CreatePrimitive(PrimitiveType.Cube);
            _wall.name = "Dragon Landing Test Wall";
            _wall.transform.position = new Vector3(BaseX, 1.5f, BaseZ);
            _wall.transform.localScale = new Vector3(1f, 3f, 1f);
            Physics.SyncTransforms();

            DragonLandingResolver resolver = new DragonLandingResolver();
            Vector3 origin = new Vector3(BaseX, 1f, BaseZ);

            bool found = resolver.TryFindNearestSafeGround(
                origin,
                null,
                null,
                null,
                true,
                bounds,
                CreateSettings(),
                out Vector3 result);

            Assert.IsTrue(found);
            float dx = result.x - BaseX;
            float dz = result.z - BaseZ;
            Assert.Greater(Mathf.Sqrt(dx * dx + dz * dz), 0.9f);
            Assert.AreEqual(1f, result.y, 0.05f);
        }

        [Test]
        public void KeepsCandidateInsidePaddedMapBounds()
        {
            Bounds bounds = CreateGround();
            DragonLandingResolver resolver = new DragonLandingResolver();
            Vector3 origin = new Vector3(bounds.min.x + 1.2f, 1f, BaseZ);

            bool found = resolver.TryFindNearestSafeGround(
                origin,
                null,
                null,
                null,
                true,
                bounds,
                CreateSettings(),
                out Vector3 result);

            Assert.IsTrue(found);
            Assert.GreaterOrEqual(result.x, bounds.min.x + 2f - 0.01f);
            Assert.LessOrEqual(result.x, bounds.max.x - 2f + 0.01f);
            Assert.GreaterOrEqual(result.z, bounds.min.z + 2f - 0.01f);
            Assert.LessOrEqual(result.z, bounds.max.z - 2f + 0.01f);
        }

        [Test]
        public void ReturnsFalseWhenNoGroundExists()
        {
            DragonLandingResolver resolver = new DragonLandingResolver();
            bool found = resolver.TryFindNearestSafeGround(
                new Vector3(BaseX, 1f, BaseZ),
                null,
                null,
                null,
                false,
                default,
                CreateSettings(),
                out _);

            Assert.IsFalse(found);
        }
    }
}

using System.Reflection;
using Civilization.Player;
using NUnit.Framework;
using UnityEngine;

namespace Civilization.Tests
{
    public sealed class SimpleFollowCameraTests
    {
        private GameObject _cameraObject;
        private GameObject _targetObject;
        private GameObject _obstacle;

        [TearDown]
        public void TearDown()
        {
            if (_obstacle != null)
            {
                Object.DestroyImmediate(_obstacle);
            }

            if (_cameraObject != null)
            {
                Object.DestroyImmediate(_cameraObject);
            }

            if (_targetObject != null)
            {
                Object.DestroyImmediate(_targetObject);
            }

            Physics.SyncTransforms();
        }

        private SimpleFollowCamera CreateCamera(Vector3 targetPosition, Vector3 offset)
        {
            _targetObject = new GameObject("Camera Test Target");
            _targetObject.transform.position = targetPosition;

            _cameraObject = new GameObject("Camera Test Rig");
            SimpleFollowCamera follow = _cameraObject.AddComponent<SimpleFollowCamera>();
            SetField(follow, "target", _targetObject.transform);
            SetField(follow, "offset", offset);
            SetField(follow, "lookAtHeight", 1.4f);
            SetField(follow, "smoothTime", 0.35f);
            SetField(follow, "collisionBufferSize", 16);
            return follow;
        }

        [Test]
        public void SnapToTargetPlacesCameraAndPreservesConfiguration()
        {
            Vector3 targetPosition = new Vector3(8500f, 50f, 8500f);
            Vector3 offset = new Vector3(0f, 5f, -9f);
            SimpleFollowCamera follow = CreateCamera(targetPosition, offset);

            follow.SnapToTarget();

            Assert.AreSame(_targetObject.transform, follow.Target);
            Assert.AreEqual(0.35f, follow.SmoothTime, 0.0001f);
            Vector3 expected = targetPosition + offset;
            Assert.AreEqual(expected.x, _cameraObject.transform.position.x, 0.02f);
            Assert.AreEqual(expected.y, _cameraObject.transform.position.y, 0.02f);
            Assert.AreEqual(expected.z, _cameraObject.transform.position.z, 0.02f);

            RaycastHit[] firstBuffer = GetField<RaycastHit[]>(follow, "_collisionHits");
            Assert.IsNotNull(firstBuffer);
            Assert.AreEqual(16, firstBuffer.Length);

            follow.SnapToTarget();
            RaycastHit[] secondBuffer = GetField<RaycastHit[]>(follow, "_collisionHits");
            Assert.AreSame(firstBuffer, secondBuffer);
        }

        [Test]
        public void SnapToTargetShortensDistanceWhenObstacleBlocksView()
        {
            Vector3 targetPosition = new Vector3(8600f, 50f, 8600f);
            Vector3 offset = new Vector3(0f, 2f, -9f);
            SimpleFollowCamera follow = CreateCamera(targetPosition, offset);

            _obstacle = GameObject.CreatePrimitive(PrimitiveType.Cube);
            _obstacle.name = "Camera Test Obstacle";
            _obstacle.transform.position = targetPosition + new Vector3(0f, 1.4f, -4.5f);
            _obstacle.transform.localScale = new Vector3(4f, 4f, 1f);
            Physics.SyncTransforms();

            follow.SnapToTarget();

            float expectedDistance = offset.magnitude;
            float actualDistance = Vector3.Distance(
                _cameraObject.transform.position,
                targetPosition);
            Assert.Less(actualDistance, expectedDistance - 1f);
            Assert.GreaterOrEqual(actualDistance, follow.MinimumDistance - 0.01f);
        }

        private static void SetField(object target, string fieldName, object value)
        {
            FieldInfo field = target.GetType().GetField(
                fieldName,
                BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.IsNotNull(field, $"Missing field '{fieldName}'.");
            field.SetValue(target, value);
        }

        private static T GetField<T>(object target, string fieldName)
        {
            FieldInfo field = target.GetType().GetField(
                fieldName,
                BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.IsNotNull(field, $"Missing field '{fieldName}'.");
            return (T)field.GetValue(target);
        }
    }
}

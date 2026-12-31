using Civilization.Clan;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

namespace Civilization.Net
{
    /// <summary>
    /// Networked visual/state representation of a house NPC. No movement yet.
    /// </summary>
    public sealed class NetNpc : NetworkBehaviour
    {
        public readonly NetworkVariable<int> NpcId = new NetworkVariable<int>(
            0, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        public readonly NetworkVariable<ulong> OwnerId = new NetworkVariable<ulong>(
            0UL, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        public readonly NetworkVariable<bool> IsFemale = new NetworkVariable<bool>(
            false, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        public readonly NetworkVariable<Vector3> Position = new NetworkVariable<Vector3>(
            default, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        public readonly NetworkVariable<Vector3> HomePosition = new NetworkVariable<Vector3>(
            default, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        public readonly NetworkVariable<Quaternion> HomeRotation = new NetworkVariable<Quaternion>(
            Quaternion.identity, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        public readonly NetworkVariable<float> VisualScale = new NetworkVariable<float>(
            1f, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        public readonly NetworkVariable<Color> NpcColor = new NetworkVariable<Color>(
            Color.white, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        public readonly NetworkVariable<FixedString64Bytes> StableId = new NetworkVariable<FixedString64Bytes>(
            default, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        public readonly NetworkVariable<FixedString64Bytes> DisplayName = new NetworkVariable<FixedString64Bytes>(
            default, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        public readonly NetworkVariable<FixedString64Bytes> CurrentJob = new NetworkVariable<FixedString64Bytes>(
            default, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        private Renderer _renderer;
        private Material _material;

        private void Awake()
        {
            _renderer = GetComponent<Renderer>();
        }

        public override void OnNetworkSpawn()
        {
            NpcColor.OnValueChanged += HandleColorChanged;
            Position.OnValueChanged += HandlePositionChanged;
            HomeRotation.OnValueChanged += HandleRotationChanged;
            VisualScale.OnValueChanged += HandleScaleChanged;
            DisplayName.OnValueChanged += HandleDisplayNameChanged;
            ApplyVisuals();
        }

        public override void OnNetworkDespawn()
        {
            NpcColor.OnValueChanged -= HandleColorChanged;
            Position.OnValueChanged -= HandlePositionChanged;
            HomeRotation.OnValueChanged -= HandleRotationChanged;
            VisualScale.OnValueChanged -= HandleScaleChanged;
            DisplayName.OnValueChanged -= HandleDisplayNameChanged;
        }

        /// <summary>
        /// Server-only. Called before the NetworkObject is spawned so the initial
        /// state is included for existing clients and all late joiners.
        /// </summary>
        public void ConfigureServer(
            int npcId,
            ulong ownerId,
            bool isFemale,
            Vector3 position,
            Vector3 homePosition,
            Quaternion homeRotation,
            float visualScale,
            Color color,
            string stableId,
            string displayName,
            string currentJob)
        {
            NpcId.Value = npcId;
            OwnerId.Value = ownerId;
            IsFemale.Value = isFemale;
            Position.Value = position;
            HomePosition.Value = homePosition;
            HomeRotation.Value = homeRotation;
            VisualScale.Value = visualScale > 0f ? visualScale : 1f;
            NpcColor.Value = color;
            StableId.Value = string.IsNullOrEmpty(stableId)
                ? default
                : new FixedString64Bytes(stableId);
            DisplayName.Value = new FixedString64Bytes(displayName ?? string.Empty);
            CurrentJob.Value = new FixedString64Bytes(currentJob ?? "None");
            ApplyVisuals();
        }

        public NpcData ToNpcData()
        {
            string stableId = StableId.Value.ToString();
            return new NpcData
            {
                NpcId = NpcId.Value,
                StableId = string.IsNullOrEmpty(stableId) ? null : stableId,
                Name = DisplayName.Value.ToString(),
                Position = Position.Value,
                HomePosition = HomePosition.Value,
                HomeRotation = HomeRotation.Value,
                OwnerId = OwnerId.Value,
                CurrentJob = CurrentJob.Value.ToString(),
                IsFemale = IsFemale.Value
            };
        }

        private void ApplyVisuals()
        {
            ApplyTransform();
            ApplyDisplayName();
            ApplyColor();
        }

        private void ApplyTransform()
        {
            float scale = VisualScale.Value > 0f ? VisualScale.Value : 1f;
            transform.SetPositionAndRotation(Position.Value, HomeRotation.Value);
            transform.localScale = Vector3.one * scale;
        }

        private void ApplyDisplayName()
        {
            string displayName = DisplayName.Value.ToString();
            if (!string.IsNullOrEmpty(displayName))
            {
                gameObject.name = displayName;
            }
        }

        private void ApplyColor()
        {
            if (_renderer == null)
            {
                _renderer = GetComponent<Renderer>();
            }

            if (_renderer == null)
            {
                return;
            }

            if (_material == null)
            {
                _material = _renderer.material;
            }

            _material.color = NpcColor.Value;
        }

        private void HandleColorChanged(Color previous, Color current)
        {
            ApplyColor();
        }

        private void HandlePositionChanged(Vector3 previous, Vector3 current)
        {
            ApplyTransform();
        }

        private void HandleRotationChanged(Quaternion previous, Quaternion current)
        {
            ApplyTransform();
        }

        private void HandleScaleChanged(float previous, float current)
        {
            ApplyTransform();
        }

        private void HandleDisplayNameChanged(FixedString64Bytes previous, FixedString64Bytes current)
        {
            ApplyDisplayName();
        }
    }
}

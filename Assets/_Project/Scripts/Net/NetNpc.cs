using System;
using Civilization.Clan;
using Civilization.World;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

namespace Civilization.Net
{
    /// <summary>
    /// Networked visual/state representation of a house NPC. The server moves
    /// gatherer NPCs straight to resource nodes and delivers to the owner's clan store.
    /// </summary>
    public sealed class NetNpc : NetworkBehaviour
    {
        [SerializeField, Min(0.1f)] private float moveSpeed = 3f;
        [SerializeField, Min(0.1f)] private float gatherSeconds = 1f;
        [SerializeField, Min(0.1f)] private float arrivalDistance = 0.25f;
        [SerializeField, Min(1)] private int gatherAmount = 2;
        [SerializeField, Min(0f)] private float idleSeconds = 2f;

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
        private ResourceNode _targetNode;
        private ServerPhase _phase = ServerPhase.Waiting;
        private float _timer;
        private int _carriedAmount;
        private string _carriedItemId;

        private enum ServerPhase { Waiting, ToNode, Gathering, ToHome }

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

            if (IsServer)
            {
                _phase = ServerPhase.Waiting;
                _timer = 0f;
                _carriedAmount = 0;
                _carriedItemId = null;
                _targetNode = null;
            }
        }

        public override void OnNetworkDespawn()
        {
            NpcColor.OnValueChanged -= HandleColorChanged;
            Position.OnValueChanged -= HandlePositionChanged;
            HomeRotation.OnValueChanged -= HandleRotationChanged;
            VisualScale.OnValueChanged -= HandleScaleChanged;
            DisplayName.OnValueChanged -= HandleDisplayNameChanged;
        }

        private void Update()
        {
            if (!IsSpawned || !IsServer || !IsGatherer())
            {
                return;
            }

            ServerTick();
        }

        private void ServerTick()
        {
            if (_phase == ServerPhase.Waiting)
            {
                _timer -= Time.deltaTime;
                if (_timer <= 0f)
                {
                    StartTrip();
                }
                return;
            }

            if (_phase == ServerPhase.Gathering)
            {
                if (_targetNode == null || !_targetNode.IsAvailable)
                {
                    StartTrip();
                    return;
                }

                _timer -= Time.deltaTime;
                if (_timer > 0f)
                {
                    return;
                }

                string itemId = _targetNode.ItemId;
                int gathered = _targetNode.Gather(gatherAmount);
                if (gathered <= 0)
                {
                    StartTrip();
                    return;
                }

                _carriedItemId = itemId;
                _carriedAmount += gathered;
                _phase = ServerPhase.ToHome;
                _timer = 0f;
                return;
            }

            if (_phase == ServerPhase.ToNode)
            {
                if (_targetNode == null || !_targetNode.IsAvailable)
                {
                    StartTrip();
                    return;
                }

                if (!MoveTowards(_targetNode.transform.position))
                {
                    return;
                }

                _phase = ServerPhase.Gathering;
                _timer = gatherSeconds;
                return;
            }

            if (_phase == ServerPhase.ToHome)
            {
                if (!MoveTowards(HomePosition.Value))
                {
                    return;
                }

                _timer -= Time.deltaTime;
                if (_timer > 0f)
                {
                    return;
                }

                if (TryDeliverToClanStore())
                {
                    StartTrip();
                }
                else
                {
                    _timer = Mathf.Max(idleSeconds, 0.1f);
                }
            }
        }

        private void StartTrip()
        {
            if (_carriedAmount > 0)
            {
                _phase = ServerPhase.ToHome;
                _timer = 0f;
                return;
            }

            NetWorldResources world = FindAnyObjectByType<NetWorldResources>();
            ResourceNode node = world != null
                ? world.FindNearestAvailableNode(transform.position, float.PositiveInfinity)
                : null;
            if (node == null)
            {
                _phase = ServerPhase.Waiting;
                _timer = Mathf.Max(idleSeconds, 0.1f);
                return;
            }

            _targetNode = node;
            _phase = ServerPhase.ToNode;
            _timer = 0f;
        }

        private bool MoveTowards(Vector3 destination)
        {
            Vector3 current = transform.position;
            Vector3 target = new Vector3(destination.x, current.y, destination.z);
            Vector3 next = Vector3.MoveTowards(current, target, moveSpeed * Time.deltaTime);
            if (next != current)
            {
                transform.position = next;
                Position.Value = next;
            }

            return Vector3.Distance(next, target) <= arrivalDistance;
        }

        private bool TryDeliverToClanStore()
        {
            if (_carriedAmount <= 0)
            {
                return true;
            }

            if (string.IsNullOrEmpty(_carriedItemId))
            {
                return false;
            }

            if (!NetResourceGatherer.ServerAddClanItemForOwner(
                    OwnerId.Value, _carriedItemId, _carriedAmount))
            {
                return false;
            }

            _carriedAmount = 0;
            _carriedItemId = null;
            return true;
        }

        private bool IsGatherer()
        {
            string job = CurrentJob.Value.ToString();
            return !string.IsNullOrEmpty(job) &&
                job.IndexOf("gather", StringComparison.OrdinalIgnoreCase) >= 0;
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

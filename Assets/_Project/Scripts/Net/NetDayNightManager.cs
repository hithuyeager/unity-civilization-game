using System;
using Civilization.DayNight;
using Unity.Netcode;
using UnityEngine;

namespace Civilization.Net
{
    /// <summary>
    /// The single shared day/night clock for NetWorld. The server advances the clock and
    /// publishes its full state; every client, including late joiners, only reads that state.
    /// Duration fields are editable on the server's scene component for quick testing.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(NetworkObject))]
    public sealed class NetDayNightManager : NetworkBehaviour
    {
        public const float DefaultDayDurationSeconds = 300f;
        public const float DefaultNightDurationSeconds = 90f;
        public const float DefaultWarningDurationSeconds = 30f;

        [Header("Cycle Timing (seconds, server authoritative)")]
        [SerializeField, Min(1f)] private float dayDurationSeconds = DefaultDayDurationSeconds;
        [SerializeField, Min(1f)] private float nightDurationSeconds = DefaultNightDurationSeconds;
        [SerializeField, Min(0f)] private float warningDurationSeconds = DefaultWarningDurationSeconds;

        private NetworkVariable<NetDayNightState> _state = new NetworkVariable<NetDayNightState>(
            default,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        private NetDayNightServerClock _serverClock;
        private bool _ready;

        public event Action NightStarted;
        public event Action DayStarted;

        public bool IsReady => IsSpawned && _ready;
        public bool IsServerClockRunning => IsServer && IsSpawned && _serverClock != null;
        public NetDayNightState State => _state.Value;

        public DayNightPhase Phase => IsReady ? State.Phase : DayNightPhase.Day;
        public bool IsDay => !IsReady || State.IsDay;
        public bool IsNight => IsReady && State.IsNight;
        public bool IsWarning => IsReady && State.IsWarning;

        public float DayDurationSeconds => IsReady ? State.DayDurationSeconds : ConfiguredDayDurationSeconds;
        public float NightDurationSeconds => IsReady ? State.NightDurationSeconds : ConfiguredNightDurationSeconds;

        public float WarningDurationSeconds => IsReady
            ? State.WarningDurationSeconds
            : Mathf.Min(ConfiguredWarningDurationSeconds, ConfiguredDayDurationSeconds);

        public float CycleElapsedSeconds => IsReady ? State.CycleElapsedSeconds : 0f;
        public float PhaseElapsedSeconds => IsReady ? State.PhaseElapsedSeconds : 0f;
        public float PhaseRemainingSeconds => IsReady ? State.PhaseRemainingSeconds : 0f;
        public float TimeUntilNightSeconds => IsReady ? State.TimeUntilNightSeconds : 0f;
        public float TimeUntilDaySeconds => IsReady ? State.TimeUntilDaySeconds : 0f;
        public float WarningRemainingSeconds => IsReady ? State.WarningRemainingSeconds : 0f;
        public float PhaseProgress01 => IsReady ? State.PhaseProgress01 : 0f;
        public float WarningProgress01 => IsReady ? State.WarningProgress01 : 0f;

        private float ConfiguredDayDurationSeconds => Mathf.Max(1f, dayDurationSeconds);
        private float ConfiguredNightDurationSeconds => Mathf.Max(1f, nightDurationSeconds);
        private float ConfiguredWarningDurationSeconds => Mathf.Max(0f, warningDurationSeconds);

        public override void OnNetworkSpawn()
        {
            _ready = false;
            _serverClock = null;

            if (IsServer)
            {
                _serverClock = new NetDayNightServerClock(
                    ConfiguredDayDurationSeconds,
                    ConfiguredNightDurationSeconds,
                    ConfiguredWarningDurationSeconds);
                _state.Value = _serverClock.CurrentState;
            }

            _ready = true;
        }

        public override void OnNetworkDespawn()
        {
            _ready = false;
            _serverClock = null;
        }

        private void Update()
        {
            if (!IsServer || !IsSpawned || _serverClock == null)
            {
                return;
            }

            PublishState(_serverClock.Advance(Time.deltaTime));
        }

        private void PublishState(NetDayNightState state)
        {
            DayNightPhase previousPhase = _state.Value.Phase;
            if (!_state.Value.Equals(state))
            {
                _state.Value = state;
            }

            if (previousPhase == state.Phase)
            {
                return;
            }

            if (state.Phase == DayNightPhase.Night)
            {
                NightStarted?.Invoke();
            }
            else if (previousPhase == DayNightPhase.Night)
            {
                DayStarted?.Invoke();
            }
        }
    }
}

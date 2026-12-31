using Civilization.Player;
using Unity.Netcode;
using UnityEngine;

namespace Civilization.Net
{
    public sealed class NetRealPlayer : NetworkBehaviour
    {
        public override void OnNetworkSpawn()
        {
            ThirdPersonLandMover mover = GetComponent<ThirdPersonLandMover>();

            if (IsOwner)
            {
                if (mover != null)
                {
                    NetPlayerCombat combat = GetComponent<NetPlayerCombat>();
                    if (combat != null)
                    {
                        mover.SetEnergyProvider(new CombatEnergyProvider(combat));
                    }
                    mover.SetNetworkMountedControl(true);
                    mover.enabled = true;
                }

                SimpleFollowCamera followCamera = FindAnyObjectByType<SimpleFollowCamera>();
                if (followCamera != null)
                {
                    followCamera.SetTarget(transform);
                }

                return;
            }

            if (mover != null)
            {
                mover.enabled = false;
            }

            CharacterController controller = GetComponent<CharacterController>();
            if (controller != null)
            {
                controller.enabled = false;
            }
        }

        private sealed class CombatEnergyProvider : IMoverEnergyProvider
        {
            private readonly NetPlayerCombat _combat;

            public CombatEnergyProvider(NetPlayerCombat combat)
            {
                _combat = combat;
            }

            public float Energy => _combat.Energy;

            public float MaxEnergy => _combat.MaxEnergyValue;

            public void SpendEnergy(float amount)
            {
                _combat.RequestSpendEnergy(amount);
            }
        }
    }
}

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
    }
}

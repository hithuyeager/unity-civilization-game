using Unity.Netcode;
using UnityEngine;

namespace Civilization.Net
{
    public sealed class NetClanStore : NetworkBehaviour
    {
        public NetworkVariable<int> Wood = new NetworkVariable<int>(
            0,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server);

        private void OnGUI()
        {
            if (!IsClient)
            {
                return;
            }

            GUI.Label(new Rect(200f, 20f, 240f, 24f), "Clan wood: " + Wood.Value);
        }
    }
}

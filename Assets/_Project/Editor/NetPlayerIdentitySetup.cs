using Civilization.Net;
using Unity.Netcode;
using UnityEditor;
using UnityEngine;

namespace Civilization.Editor
{
    public static class NetPlayerIdentitySetup
    {
        private const string PlayerPrefabPath = "Assets/_Project/NetWorldPlayer.prefab";

        [MenuItem("Tools/Setup Net Player Identity")]
        public static void SetupPlayerIdentity()
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PlayerPrefabPath);
            if (prefab == null)
            {
                Debug.LogError($"[NetPlayerIdentitySetup] Player prefab '{PlayerPrefabPath}' was not found.");
                return;
            }

            GameObject root = PrefabUtility.LoadPrefabContents(PlayerPrefabPath);
            if (root == null)
            {
                Debug.LogError($"[NetPlayerIdentitySetup] Could not load '{PlayerPrefabPath}' for editing.");
                return;
            }

            try
            {
                if (root.GetComponent<NetworkObject>() == null)
                {
                    Debug.LogError("[NetPlayerIdentitySetup] The player prefab has no NetworkObject.");
                    return;
                }

                if (root.GetComponent<NetPlayerIdentity>() != null)
                {
                    Debug.Log("[NetPlayerIdentitySetup] NetPlayerIdentity is already present on the player prefab.");
                    return;
                }

                root.AddComponent<NetPlayerIdentity>();
                GameObject saved = PrefabUtility.SaveAsPrefabAsset(root, PlayerPrefabPath);
                if (saved == null)
                {
                    Debug.LogError($"[NetPlayerIdentitySetup] Could not save '{PlayerPrefabPath}'.");
                    return;
                }

                Debug.Log("[NetPlayerIdentitySetup] Added NetPlayerIdentity and saved the player prefab.");
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }
    }
}

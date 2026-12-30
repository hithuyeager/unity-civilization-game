using Unity.Netcode;
using UnityEngine;

public class NetButtons : MonoBehaviour
{
    void OnGUI()
    {
        var net = NetworkManager.Singleton;
        if (net == null || net.IsListening) return;
        if (GUI.Button(new Rect(20, 20, 150, 40), "Host")) net.StartHost();
        if (GUI.Button(new Rect(20, 70, 150, 40), "Client")) net.StartClient();
    }
}
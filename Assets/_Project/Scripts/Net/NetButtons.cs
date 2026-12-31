using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using UnityEngine;

public class NetButtons : MonoBehaviour
{
    const string DefaultIp = "127.0.0.1";
    const ushort Port = 7777;

    string ip = DefaultIp;
    string message = "";
    bool wasClient;
    bool clientConnected;
    bool intentionalStop;

    void Start()
    {
        var net = NetworkManager.Singleton;
        if (net == null) return;
        net.OnClientConnectedCallback += OnClientConnected;
        net.OnClientDisconnectCallback += OnClientDisconnected;
        net.OnTransportFailure += OnTransportFailure;
    }

    void OnDestroy()
    {
        var net = NetworkManager.Singleton;
        if (net == null) return;
        net.OnClientConnectedCallback -= OnClientConnected;
        net.OnClientDisconnectCallback -= OnClientDisconnected;
        net.OnTransportFailure -= OnTransportFailure;
    }

    void OnGUI()
    {
        var net = NetworkManager.Singleton;
        if (net == null) return;

        if (net.IsListening)
        {
            string status = net.IsServer ? "Connected (Host)" : (net.IsConnectedClient ? "Connected" : "Connecting...");
            GUI.Label(new Rect(20, 20, 300, 30), status);
            if (GUI.Button(new Rect(20, 60, 150, 40), "Disconnect"))
            {
                intentionalStop = true;
                net.Shutdown();
            }
            return;
        }

        ip = GUI.TextField(new Rect(20, 20, 150, 30), ip);
        if (GUI.Button(new Rect(20, 60, 150, 40), "Host"))
        {
            var transport = GetTransport(net);
            if (transport != null)
            {
                message = "";
                wasClient = false;
                clientConnected = false;
                intentionalStop = false;
                transport.SetConnectionData("0.0.0.0", Port);
                net.StartHost();
            }
        }
        if (GUI.Button(new Rect(20, 110, 150, 40), "Client"))
        {
            var transport = GetTransport(net);
            if (transport != null)
            {
                string address = ip.Trim();
                if (address.Length == 0) address = DefaultIp;
                message = "";
                wasClient = true;
                clientConnected = false;
                intentionalStop = false;
                transport.SetConnectionData(address, Port);
                net.StartClient();
            }
        }
        if (!string.IsNullOrEmpty(message))
            GUI.Label(new Rect(20, 160, 400, 30), message);
    }

    UnityTransport GetTransport(NetworkManager net)
    {
        return net.NetworkConfig.NetworkTransport as UnityTransport;
    }

    void OnClientConnected(ulong clientId)
    {
        var net = NetworkManager.Singleton;
        if (net == null || !wasClient || net.IsServer) return;
        clientConnected = true;
    }

    void OnClientDisconnected(ulong clientId)
    {
        var net = NetworkManager.Singleton;
        if (net == null || !wasClient || net.IsServer || intentionalStop) return;
        ReturnToMenu(net, clientConnected ? "Disconnected from host." : "Connection failed.");
    }

    void OnTransportFailure()
    {
        var net = NetworkManager.Singleton;
        if (net == null || !wasClient || net.IsServer || intentionalStop) return;
        ReturnToMenu(net, clientConnected ? "Disconnected from host." : "Connection failed.");
    }

    void ReturnToMenu(NetworkManager net, string text)
    {
        message = text;
        wasClient = false;
        clientConnected = false;
        intentionalStop = true;
        if (net.IsListening) net.Shutdown();
    }
}

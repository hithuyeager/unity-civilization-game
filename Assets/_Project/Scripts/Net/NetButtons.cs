using System;
using System.Collections.Generic;
using System.Text;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using UnityEngine;

public class NetButtons : MonoBehaviour
{
    const string DefaultIp = "127.0.0.1";
    const ushort Port = 7777;
    const int MinNameLength = 3;
    const int MaxNameLength = 16;

    string ip = DefaultIp;
    string playerName = "";
    string message = "";
    bool wasClient;
    bool clientConnected;
    bool intentionalStop;

    readonly Dictionary<ulong, string> playerNames = new Dictionary<ulong, string>();

    void Start()
    {
        var net = NetworkManager.Singleton;
        if (net == null) return;
        net.NetworkConfig.ConnectionApproval = true;
        net.ConnectionApprovalCallback += OnConnectionApproval;
        net.OnClientConnectedCallback += OnClientConnected;
        net.OnClientDisconnectCallback += OnClientDisconnected;
        net.OnTransportFailure += OnTransportFailure;
    }

    void OnDestroy()
    {
        var net = NetworkManager.Singleton;
        if (net == null) return;
        net.ConnectionApprovalCallback -= OnConnectionApproval;
        net.OnClientConnectedCallback -= OnClientConnected;
        net.OnClientDisconnectCallback -= OnClientDisconnected;
        net.OnTransportFailure -= OnTransportFailure;
        playerNames.Clear();
    }

    public bool TryGetPlayerName(ulong clientId, out string name)
    {
        return playerNames.TryGetValue(clientId, out name);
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
                if (net.IsServer) playerNames.Clear();
                net.Shutdown();
            }
            return;
        }

        GUI.Label(new Rect(20, 5, 150, 20), "Name (3-16 letters/digits)");
        playerName = GUI.TextField(new Rect(20, 25, 150, 30), playerName);
        GUI.Label(new Rect(20, 60, 150, 20), "IP");
        ip = GUI.TextField(new Rect(20, 80, 150, 30), ip);
        if (GUI.Button(new Rect(20, 120, 150, 40), "Host"))
        {
            var transport = GetTransport(net);
            if (transport != null)
            {
                if (!TryValidateName(playerName, out string error))
                {
                    message = error;
                }
                else
                {
                    message = "";
                    wasClient = false;
                    clientConnected = false;
                    intentionalStop = false;
                    playerNames.Clear();
                    playerNames[0UL] = playerName;
                    net.NetworkConfig.ConnectionData = Encoding.UTF8.GetBytes(playerName);
                    transport.SetConnectionData("0.0.0.0", Port);
                    net.StartHost();
                    if (!net.IsListening)
                    {
                        playerNames.Remove(0UL);
                        message = "Host failed to start.";
                    }
                }
            }
        }
        if (GUI.Button(new Rect(20, 170, 150, 40), "Client"))
        {
            var transport = GetTransport(net);
            if (transport != null)
            {
                if (!TryValidateName(playerName, out string error))
                {
                    message = error;
                }
                else
                {
                    string address = ip.Trim();
                    if (address.Length == 0) address = DefaultIp;
                    message = "";
                    wasClient = true;
                    clientConnected = false;
                    intentionalStop = false;
                    net.NetworkConfig.ConnectionData = Encoding.UTF8.GetBytes(playerName);
                    transport.SetConnectionData(address, Port);
                    net.StartClient();
                }
            }
        }
        if (!string.IsNullOrEmpty(message))
            GUI.Label(new Rect(20, 220, 400, 30), message);
    }

    UnityTransport GetTransport(NetworkManager net)
    {
        return net.NetworkConfig.NetworkTransport as UnityTransport;
    }

    void OnConnectionApproval(
        NetworkManager.ConnectionApprovalRequest request,
        NetworkManager.ConnectionApprovalResponse response)
    {
        string requestedName = request.Payload != null
            ? Encoding.UTF8.GetString(request.Payload)
            : string.Empty;
        if (!TryValidateName(requestedName, out string error))
        {
            if (request.ClientNetworkId == 0UL &&
                playerNames.TryGetValue(0UL, out string hostName) &&
                TryValidateName(hostName, out _))
            {
                requestedName = hostName;
            }
            else
            {
                response.Approved = false;
                response.CreatePlayerObject = false;
                response.Pending = false;
                response.Reason = error;
                return;
            }
        }

        if (IsNameTaken(requestedName, request.ClientNetworkId))
        {
            response.Approved = false;
            response.CreatePlayerObject = false;
            response.Pending = false;
            response.Reason = "That name is already connected.";
            return;
        }

        playerNames[request.ClientNetworkId] = requestedName;
        response.Approved = true;
        response.CreatePlayerObject = true;
        response.Pending = false;
    }

    bool IsNameTaken(string name, ulong clientId)
    {
        foreach (KeyValuePair<ulong, string> entry in playerNames)
        {
            if (entry.Key == clientId) continue;
            if (string.Equals(entry.Value, name, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    static bool TryValidateName(string name, out string error)
    {
        if (string.IsNullOrEmpty(name))
        {
            error = "Name is required.";
            return false;
        }

        if (name.Length < MinNameLength || name.Length > MaxNameLength)
        {
            error = "Name must be 3-16 letters or digits.";
            return false;
        }

        for (int i = 0; i < name.Length; i++)
        {
            char c = name[i];
            bool isLetter = (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z');
            bool isDigit = c >= '0' && c <= '9';
            if (!isLetter && !isDigit)
            {
                error = "Name must be 3-16 letters or digits.";
                return false;
            }
        }

        error = "";
        return true;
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
        if (net == null) return;
        if (net.IsServer)
        {
            playerNames.Remove(clientId);
            return;
        }
        if (!wasClient || net.IsServer || intentionalStop) return;
        string reason = net.DisconnectReason;
        if (string.IsNullOrEmpty(reason))
            reason = clientConnected ? "Disconnected from host." : "Connection failed.";
        ReturnToMenu(net, reason);
    }

    void OnTransportFailure()
    {
        var net = NetworkManager.Singleton;
        if (net == null || !wasClient || net.IsServer || intentionalStop) return;
        string reason = net.DisconnectReason;
        if (string.IsNullOrEmpty(reason))
            reason = clientConnected ? "Disconnected from host." : "Connection failed.";
        ReturnToMenu(net, reason);
    }

    void ReturnToMenu(NetworkManager net, string text)
    {
        message = text;
        wasClient = false;
        clientConnected = false;
        intentionalStop = true;
        if (net.IsServer) playerNames.Clear();
        if (net.IsListening) net.Shutdown();
    }
}

using System;
using System.Collections.Generic;
using System.Text;
using Civilization.Net;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using UnityEngine;

public class NetButtons : MonoBehaviour
{
    const string DefaultIp = "127.0.0.1";
    const ushort Port = 7777;
    const int MinNameLength = 3;
    const int MaxNameLength = 16;
    const string PayloadSeparator = "\n";

    string ip = DefaultIp;
    string playerName = "";
    string message = "";
    bool wasClient;
    bool clientConnected;
    bool intentionalStop;
    ServerCommandLineOptions launchOptions = ServerCommandLine.Parse(null);
    ushort serverPort = ServerCommandLine.DefaultPort;

    readonly NetServerRuntime serverRuntime = new NetServerRuntime();
    readonly Dictionary<ulong, string> playerNames = new Dictionary<ulong, string>();
    readonly Dictionary<ulong, string> clientGuids = new Dictionary<ulong, string>();
    readonly HashSet<string> activeGuids = new HashSet<string>(StringComparer.Ordinal);
    readonly Dictionary<ulong, ulong> clientOwnerKeys = new Dictionary<ulong, ulong>();
    readonly PlayerIdentityRegistry registry = new PlayerIdentityRegistry();

    public static bool TryGetServerOwnerKeyForClient(ulong clientId, out ulong ownerKey)
    {
        ownerKey = PlayerIdentityRegistry.NoOwnerKey;
        NetButtons buttons = FindFirstObjectByType<NetButtons>();
        if (buttons == null)
        {
            return false;
        }

        return buttons.clientOwnerKeys.TryGetValue(clientId, out ownerKey) &&
               ownerKey != PlayerIdentityRegistry.NoOwnerKey;
    }

    void Start()
    {
        var net = NetworkManager.Singleton;
        if (net == null) return;
        net.NetworkConfig.ConnectionApproval = true;
        net.ConnectionApprovalCallback += OnConnectionApproval;
        net.OnClientConnectedCallback += OnClientConnected;
        net.OnClientDisconnectCallback += OnClientDisconnected;
        net.OnTransportFailure += OnTransportFailure;
        net.OnServerStopped += OnServerStopped;

        launchOptions = ServerCommandLine.Parse(Environment.GetCommandLineArgs());
        bool autoStart = launchOptions.ServerRequested;
#if UNITY_SERVER
        autoStart = true;
#endif
        if (autoStart)
        {
            StartDedicatedServer(launchOptions);
        }
    }

    void OnDestroy()
    {
        var net = NetworkManager.Singleton;
        if (net != null)
        {
            net.ConnectionApprovalCallback -= OnConnectionApproval;
            net.OnClientConnectedCallback -= OnClientConnected;
            net.OnClientDisconnectCallback -= OnClientDisconnected;
            net.OnTransportFailure -= OnTransportFailure;
            net.OnServerStopped -= OnServerStopped;
        }

        serverRuntime.Restore();
        ResetServerSession();
    }

    public bool TryGetPlayerName(ulong clientId, out string name)
    {
        return playerNames.TryGetValue(clientId, out name);
    }

    void OnGUI()
    {
        var net = NetworkManager.Singleton;
        if (net == null) return;

        bool isHeadless = IsHeadless();
        if (net.IsListening && net.IsServer && !net.IsClient)
        {
            if (isHeadless) return;
            GUI.Label(new Rect(20, 20, 300, 30), "Server running, port " + serverPort);
            if (GUI.Button(new Rect(20, 60, 150, 40), "Stop"))
            {
                intentionalStop = true;
                net.Shutdown();
            }
            return;
        }

        if (net.IsListening)
        {
            string status = net.IsServer ? "Connected (Host)" : (net.IsConnectedClient ? "Connected" : "Connecting...");
            GUI.Label(new Rect(20, 20, 300, 30), status);
            if (GUI.Button(new Rect(20, 60, 150, 40), "Disconnect"))
            {
                intentionalStop = true;
                if (net.IsServer) ResetServerSession();
                net.Shutdown();
            }
            return;
        }

        if (isHeadless) return;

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
                else if (!TryGetLocalGuid(out string localGuid, out string guidError))
                {
                    message = guidError;
                }
                else
                {
                    message = "";
                    wasClient = false;
                    clientConnected = false;
                    intentionalStop = false;
                    ResetServerSession();
                    if (!registry.TryGetOrCreateOwnerKey(localGuid, out ulong hostOwnerKey))
                    {
                        message = "Host failed to assign a player identity.";
                    }
                    else
                    {
                        playerNames[0UL] = playerName;
                        clientGuids[0UL] = localGuid;
                        activeGuids.Add(localGuid);
                        clientOwnerKeys[0UL] = hostOwnerKey;
                        net.NetworkConfig.ConnectionData = BuildConnectionPayload(playerName, localGuid);
                        transport.SetConnectionData("0.0.0.0", Port);
                        net.StartHost();
                        if (!net.IsListening)
                        {
                            ResetServerSession();
                            message = "Host failed to start.";
                        }
                        else
                        {
                            Debug.Log($"[Net] Server started on port {Port} (host).");
                        }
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
                else if (!TryGetLocalGuid(out string localGuid, out string guidError))
                {
                    message = guidError;
                }
                else
                {
                    string address = ip.Trim();
                    if (address.Length == 0) address = DefaultIp;
                    message = "";
                    wasClient = true;
                    clientConnected = false;
                    intentionalStop = false;
                    net.NetworkConfig.ConnectionData = BuildConnectionPayload(playerName, localGuid);
                    transport.SetConnectionData(address, Port);
                    net.StartClient();
                }
            }
        }
#if UNITY_EDITOR
        if (GUI.Button(new Rect(180, 170, 150, 40), "Server"))
        {
            StartDedicatedServer(launchOptions);
        }
#endif
        if (!string.IsNullOrEmpty(message))
            GUI.Label(new Rect(20, 220, 400, 30), message);
    }

    static bool IsHeadless()
    {
        return Application.isBatchMode ||
               SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null;
    }

    void StartDedicatedServer(ServerCommandLineOptions options)
    {
        var net = NetworkManager.Singleton;
        if (net == null || net.IsListening) return;

        wasClient = false;
        clientConnected = false;
        intentionalStop = false;
        message = "";
        if (serverRuntime.TryStart(net, options, ResetServerSession, out ushort port, out string error))
        {
            serverPort = port;
            Debug.Log($"[Net] Server started on port {port}.");
        }
        else
        {
            message = error;
            Debug.LogError("[Net] " + error);
        }
    }

    UnityTransport GetTransport(NetworkManager net)
    {
        return net.NetworkConfig.NetworkTransport as UnityTransport;
    }

    bool TryGetLocalGuid(out string guid, out string error)
    {
        string profile = PlayerIdentityProfile.Resolve();
        if (PlayerIdentityStore.LoadOrCreateGuid(
                Application.persistentDataPath,
                profile,
                out guid,
                out string storeError))
        {
            error = "";
            return true;
        }

        error = $"Could not load player identity: {storeError}";
        return false;
    }

    static byte[] BuildConnectionPayload(string name, string guid)
    {
        return Encoding.UTF8.GetBytes(name + PayloadSeparator + guid);
    }

    static void TryParseConnectionPayload(byte[] payload, out string name, out string guid)
    {
        name = string.Empty;
        guid = string.Empty;
        if (payload == null || payload.Length == 0)
        {
            return;
        }

        string text = Encoding.UTF8.GetString(payload);
        int separator = text.IndexOf(PayloadSeparator, StringComparison.Ordinal);
        if (separator < 0)
        {
            name = text;
            return;
        }

        name = text.Substring(0, separator);
        guid = text.Substring(separator + PayloadSeparator.Length);
    }

    static void RejectConnection(
        NetworkManager.ConnectionApprovalResponse response,
        ulong clientId,
        string requestedName,
        string reason)
    {
        response.Approved = false;
        response.CreatePlayerObject = false;
        response.Pending = false;
        response.Reason = reason;
        string namePart = string.IsNullOrEmpty(requestedName) ? string.Empty : $" '{requestedName}'";
        Debug.Log($"[Net] Rejected client {clientId}{namePart}: {reason}");
    }

    void OnConnectionApproval(
        NetworkManager.ConnectionApprovalRequest request,
        NetworkManager.ConnectionApprovalResponse response)
    {
        NetworkManager net = NetworkManager.Singleton;
        if (net != null && net.IsHost &&
            request.ClientNetworkId == net.LocalClientId &&
            clientGuids.TryGetValue(request.ClientNetworkId, out _) &&
            clientOwnerKeys.TryGetValue(request.ClientNetworkId, out ulong hostOwnerKey) &&
            hostOwnerKey != PlayerIdentityRegistry.NoOwnerKey)
        {
            response.Approved = true;
            response.CreatePlayerObject = true;
            response.Pending = false;
            return;
        }

        TryParseConnectionPayload(request.Payload, out string requestedName, out string requestedGuid);
        if (!TryValidateName(requestedName, out string nameError))
        {
            RejectConnection(response, request.ClientNetworkId, requestedName, nameError);
            return;
        }

        if (!PlayerGuidRules.TryNormalize(requestedGuid, out string normalizedGuid, out string guidError))
        {
            RejectConnection(response, request.ClientNetworkId, requestedName, guidError);
            return;
        }

        if (activeGuids.Contains(normalizedGuid))
        {
            RejectConnection(response, request.ClientNetworkId, requestedName, "That player identity is already connected.");
            return;
        }

        if (IsNameTaken(requestedName, request.ClientNetworkId))
        {
            RejectConnection(response, request.ClientNetworkId, requestedName, "That name is already connected.");
            return;
        }

        if (!registry.TryGetOrCreateOwnerKey(normalizedGuid, out ulong ownerKey))
        {
            RejectConnection(response, request.ClientNetworkId, requestedName, "That player identity is invalid.");
            return;
        }

        playerNames[request.ClientNetworkId] = requestedName;
        clientGuids[request.ClientNetworkId] = normalizedGuid;
        activeGuids.Add(normalizedGuid);
        clientOwnerKeys[request.ClientNetworkId] = ownerKey;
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
        if (net == null) return;
        if (net.IsServer)
        {
            string joinedName = playerNames.TryGetValue(clientId, out string name) ? name : "unknown";
            Debug.Log($"[Net] Player joined: {joinedName} (client {clientId}).");
            return;
        }
        if (!wasClient || net.IsServer) return;
        clientConnected = true;
    }

    void OnClientDisconnected(ulong clientId)
    {
        var net = NetworkManager.Singleton;
        if (net == null) return;
        if (net.IsServer)
        {
            string leftName = playerNames.TryGetValue(clientId, out string name) ? name : "unknown";
            Debug.Log($"[Net] Player left: {leftName} (client {clientId}).");
            playerNames.Remove(clientId);
            if (clientGuids.TryGetValue(clientId, out string guid))
            {
                clientGuids.Remove(clientId);
                activeGuids.Remove(guid);
            }
            clientOwnerKeys.Remove(clientId);
            return;
        }
        if (!wasClient || net.IsServer || intentionalStop) return;
        string reason = net.DisconnectReason;
        if (string.IsNullOrEmpty(reason))
            reason = clientConnected ? "Disconnected from host." : "Connection failed.";
        ReturnToMenu(net, reason);
    }

    void OnServerStopped(bool wasHost)
    {
        serverRuntime.Restore();
        ResetServerSession();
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
        if (net.IsServer) ResetServerSession();
        if (net.IsListening) net.Shutdown();
    }

    void ResetServerSession()
    {
        playerNames.Clear();
        clientGuids.Clear();
        activeGuids.Clear();
        clientOwnerKeys.Clear();
        registry.Clear();
    }
}

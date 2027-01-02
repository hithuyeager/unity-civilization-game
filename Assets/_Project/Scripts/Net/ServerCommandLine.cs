using System;
using System.Globalization;

namespace Civilization.Net
{
    public readonly struct ServerCommandLineOptions
    {
        public ServerCommandLineOptions(
            bool serverRequested,
            ushort port,
            bool portSpecified,
            bool portInvalid,
            string invalidPortValue)
        {
            ServerRequested = serverRequested;
            Port = port;
            PortSpecified = portSpecified;
            PortInvalid = portInvalid;
            InvalidPortValue = invalidPortValue ?? string.Empty;
        }

        public bool ServerRequested { get; }
        public ushort Port { get; }
        public bool PortSpecified { get; }
        public bool PortInvalid { get; }
        public string InvalidPortValue { get; }
    }

    public static class ServerCommandLine
    {
        public const ushort DefaultPort = 7777;

        private const string ServerFlag = "-server";
        private const string PortFlag = "-port";

        public static ServerCommandLineOptions Parse(string[] args)
        {
            bool serverRequested = false;
            ushort port = DefaultPort;
            bool portSpecified = false;
            bool portInvalid = false;
            string invalidPortValue = string.Empty;

            if (args != null)
            {
                for (int i = 0; i < args.Length; i++)
                {
                    string arg = args[i];
                    if (string.IsNullOrEmpty(arg))
                    {
                        continue;
                    }

                    if (string.Equals(arg, ServerFlag, StringComparison.OrdinalIgnoreCase))
                    {
                        serverRequested = true;
                        continue;
                    }

                    if (!string.Equals(arg, PortFlag, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    portSpecified = true;
                    if (i + 1 >= args.Length || IsFlag(args[i + 1]))
                    {
                        port = DefaultPort;
                        portInvalid = true;
                        invalidPortValue = string.Empty;
                        continue;
                    }

                    string value = args[++i];
                    if (ushort.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out ushort parsed) &&
                        parsed != 0)
                    {
                        port = parsed;
                        portInvalid = false;
                        invalidPortValue = string.Empty;
                    }
                    else
                    {
                        port = DefaultPort;
                        portInvalid = true;
                        invalidPortValue = value ?? string.Empty;
                    }
                }
            }

            return new ServerCommandLineOptions(
                serverRequested,
                port,
                portSpecified,
                portInvalid,
                invalidPortValue);
        }

        private static bool IsFlag(string value)
        {
            return string.Equals(value, ServerFlag, StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(value, PortFlag, StringComparison.OrdinalIgnoreCase);
        }
    }
}

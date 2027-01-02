using System;
using System.Diagnostics;
using UnityEngine;

namespace Civilization.Net
{
    public static class PlayerIdentityProfile
    {
        private const string EditorProfile = "editor";
        private const string DefaultBuildProfile = "default";
        private const string VirtualCloneFlag = "--virtual-project-clone";

        public static string Resolve()
        {
            string[] arguments = Environment.GetCommandLineArgs();
            if (Application.isEditor)
            {
                string virtualId = GetArgumentValue(arguments, "-vpId");
                bool isVirtualClone =
                    HasArgument(arguments, VirtualCloneFlag) ||
                    !string.IsNullOrWhiteSpace(virtualId);
                if (!isVirtualClone)
                {
                    return EditorProfile;
                }

                if (!string.IsNullOrWhiteSpace(virtualId))
                {
                    return EditorProfile + "-" + virtualId;
                }

                string instanceName = GetArgumentValue(arguments, "-name");
                if (!string.IsNullOrWhiteSpace(instanceName))
                {
                    return EditorProfile + "-" + instanceName;
                }

                return EditorProfile + "-vp-" + Process.GetCurrentProcess().Id;
            }

            string profile = GetArgumentValue(arguments, "-profile");
            return string.IsNullOrWhiteSpace(profile) ? DefaultBuildProfile : profile;
        }

        private static bool HasArgument(string[] arguments, string expected)
        {
            for (int i = 0; i < arguments.Length; i++)
            {
                if (string.Equals(arguments[i], expected, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }

        private static string GetArgumentValue(string[] arguments, string name)
        {
            string equalsPrefix = name + "=";
            for (int i = 0; i < arguments.Length; i++)
            {
                string argument = arguments[i];
                if (string.Equals(argument, name, StringComparison.Ordinal))
                {
                    return i + 1 < arguments.Length ? arguments[i + 1] : null;
                }

                if (argument.StartsWith(equalsPrefix, StringComparison.Ordinal))
                {
                    return argument.Substring(equalsPrefix.Length);
                }
            }

            return null;
        }
    }
}

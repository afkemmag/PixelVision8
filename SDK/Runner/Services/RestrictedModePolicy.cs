//
// Copyright (c) Jesse Freeman, Pixel Vision 8. All rights reserved.
//
// Licensed under the Microsoft Public License (MS-PL) except for a few
// portions of the code. See LICENSE file in the project root for full
// license information. Third-party libraries used by Pixel Vision 8 are
// under their own licenses. Please refer to those libraries for details
// on the license they use.
//

using System;
using System.Collections.Generic;

namespace PixelVision8.Runner
{
    /// <summary>
    ///     Decisions for the opt-in restricted mode (BIOS setting <c>"RestrictedMode": "True"</c>).
    ///     Restricted mode is an in-process hardening layer for game disks. It is NOT a security
    ///     boundary: game code still runs inside the runner process. See Docs/security.md.
    /// </summary>
    public static class RestrictedModePolicy
    {
        /// <summary>BIOS key that turns restricted mode on. Absent or anything but "true" means off.</summary>
        public const string BiosKey = "RestrictedMode";

        /// <summary>Virtual mount that holds Pixel Vision OS (boot, load, error and editor tools).</summary>
        public const string SystemRoot = "/PixelVisionOS/";

        public const string CSharpRefusedMessage =
            "Restricted mode is on, so this C# disk was not compiled or run. C# game code always runs with " +
            "full access to your computer. Turn off RestrictedMode in the BIOS only if you trust this disk.";

        public static bool IsEnabled(string biosValue) =>
            bool.TryParse(biosValue?.Trim(), out var enabled) && enabled;

        /// <summary>
        ///     True when <paramref name="path" /> is a Pixel Vision OS tool under the /PixelVisionOS/ mount.
        ///     These keep full access in restricted mode. Anything else, including paths that only look
        ///     similar (other case, "." or ".." segments, backslashes), is treated as a game.
        /// </summary>
        public static bool IsSystemPath(string path)
        {
            if (string.IsNullOrEmpty(path) || !path.StartsWith(SystemRoot, StringComparison.Ordinal))
                return false;

            if (path.IndexOf('\\') >= 0) return false;

            var segments = path.Substring(SystemRoot.Length).Split('/');
            for (var i = 0; i < segments.Length; i++)
            {
                var segment = segments[i];
                // Only the trailing slash of a directory may produce an empty segment.
                if (segment.Length == 0 && i != segments.Length - 1) return false;
                if (segment == "." || segment == "..") return false;
            }

            return true;
        }

        /// <summary>
        ///     Mirrors DesktopRunner.ConfigureEngine: only a disk whose runnerType is set and is not
        ///     "csharp" gets a Lua game chip. Everything else goes to the Roslyn C# compiler.
        /// </summary>
        public static bool UsesLuaRunner(IDictionary<string, string> metaData) =>
            metaData != null && metaData.TryGetValue("runnerType", out var runnerType) && runnerType != "csharp";
    }
}

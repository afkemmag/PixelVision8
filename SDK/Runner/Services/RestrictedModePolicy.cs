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
    ///     Opt-in restricted mode (BIOS <c>"RestrictedMode": "True"</c>): in-process hardening for game
    ///     disks, NOT a security boundary. See Docs/security.md.
    /// </summary>
    public static class RestrictedModePolicy
    {
        /// <summary>BIOS key; only "true" (any case) turns restricted mode on.</summary>
        public const string BiosKey = "RestrictedMode";

        /// <summary>Virtual mount that holds Pixel Vision OS (boot, load, error and editor tools).</summary>
        public const string SystemRoot = "/PixelVisionOS/";

        public const string CSharpRefusedMessage =
            "Restricted mode is on, so this C# disk was not compiled or run. C# game code always runs with " +
            "full access to your computer. Turn off RestrictedMode in the BIOS only if you trust this disk.";

        public static bool IsEnabled(string biosValue) =>
            bool.TryParse(biosValue?.Trim(), out var enabled) && enabled;

        /// <summary>
        ///     True for an OS tool under /PixelVisionOS/ (full access). Lookalike paths (other case,
        ///     "." or ".." segments, backslashes) return false.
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

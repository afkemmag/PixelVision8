using System;
using MoonSharp.Interpreter;

namespace PixelVision8.Runner
{
    public partial class LuaService
    {
        /// <summary>
        ///     The complete list of LuaService globals a restricted game disk gets. Everything here is
        ///     read-only information or controller state. Game chip APIs (drawing, sound, input, the game's
        ///     own save data, LoadScript/AddScript, ...) are registered by LuaGameChip and are not affected.
        /// </summary>
        public static readonly string[] RestrictedGameApis =
        {
            "ControllerConnected", "SystemName", "SystemVersion", "CurrentTime", "OperatingSystem"
        };

        partial void RegisterRestrictedServices(Script luaScript)
        {
            // print() goes to the runner log, as in RegisterDebug. DebuggerAttached is not registered:
            // it only exists while the runner is loading, which is the LoadTool, never a game.
            luaScript.Options.DebugPrint = runner.DisplayWarning;

            luaScript.Globals["ControllerConnected"] = new Func<int, bool>(runner.IsControllerConnected);
            luaScript.Globals["SystemName"] = new Func<string>(() => runner.systemName);
            luaScript.Globals["SystemVersion"] = new Func<string>(() => runner.SystemVersion);
            luaScript.Globals["CurrentTime"] = new Func<string>(CurrentTime);
            luaScript.Globals["OperatingSystem"] = new Func<string>(OperatingSystem);
        }
    }
}

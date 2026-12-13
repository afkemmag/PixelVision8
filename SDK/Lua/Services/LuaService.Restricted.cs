using System;
using MoonSharp.Interpreter;

namespace PixelVision8.Runner
{
    public partial class LuaService
    {
        /// <summary>
        ///     All LuaService globals a restricted game gets: read-only info and controller state.
        ///     Game chip APIs come from LuaGameChip and are unaffected.
        /// </summary>
        public static readonly string[] RestrictedGameApis =
        {
            "ControllerConnected", "SystemName", "SystemVersion", "CurrentTime", "OperatingSystem"
        };

        partial void RegisterRestrictedServices(Script luaScript)
        {
            // print() goes to the runner log. DebuggerAttached is left out: only the LoadTool uses it.
            luaScript.Options.DebugPrint = runner.DisplayWarning;

            luaScript.Globals["ControllerConnected"] = new Func<int, bool>(runner.IsControllerConnected);
            luaScript.Globals["SystemName"] = new Func<string>(() => runner.systemName);
            luaScript.Globals["SystemVersion"] = new Func<string>(() => runner.SystemVersion);
            luaScript.Globals["CurrentTime"] = new Func<string>(CurrentTime);
            luaScript.Globals["OperatingSystem"] = new Func<string>(OperatingSystem);
        }
    }
}

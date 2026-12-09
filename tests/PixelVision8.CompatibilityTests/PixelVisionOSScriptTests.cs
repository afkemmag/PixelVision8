using System.Text.RegularExpressions;
using MoonSharp.Interpreter;
using PixelVision8.Runner;
using PixelVision8.Workspace;
using Xunit;

namespace PixelVision8.CompatibilityTests;

// Pixel Vision OS tools ship as Lua under Disks/PixelVisionOS/System and are loaded through
// ScriptLoaderUtil with the tool mounted at /Game and the OS libraries at /PixelVisionOS/Libs.
// These tests follow every LoadScript() from each tool's code.lua through that same loader, so a
// missing or misnamed script, or Lua that no longer compiles, fails here instead of at boot.
[CollectionDefinition("PixelVisionOS scripts", DisableParallelization = true)]
public class PixelVisionOSFixtureCollection { }

[Collection("PixelVisionOS scripts")]
public class PixelVisionOSScriptTests
{
    private static readonly string OSRoot = Path.Combine(AppContext.BaseDirectory, "Fixtures", "PixelVisionOS");
    private static readonly WorkspacePath Game = WorkspacePath.Parse("/Game/");
    private static readonly WorkspacePath OS = WorkspacePath.Parse("/PixelVisionOS/");
    private static readonly Regex LoadScriptCall = new(@"^\s*LoadScript\s*\(\s*""([^""]+)""\s*\)", RegexOptions.Multiline);

    public static TheoryData<string> Tools()
    {
        var data = new TheoryData<string>();
        foreach (var dir in Directory.GetDirectories(Path.Combine(OSRoot, "Tools")).OrderBy(d => d, StringComparer.Ordinal))
            if (File.Exists(Path.Combine(dir, "code.lua")))
                data.Add(Path.GetFileName(dir));
        return data;
    }

    [Fact]
    public void OSToolsArePackagedForTheTests()
    {
        Assert.True(Directory.Exists(Path.Combine(OSRoot, "Libs")), $"Missing {OSRoot}/Libs");
        Assert.NotEmpty(Tools());
    }

    [Theory]
    [MemberData(nameof(Tools))]
    public void EveryLoadedScriptResolvesAndCompiles(string tool)
    {
        using var workspace = new WorkspaceService(new(Game, new PhysicalFileSystem(Path.Combine(OSRoot, "Tools", tool))));
        workspace.AddMount(new(OS, new PhysicalFileSystem(OSRoot)));
        workspace.osLibPath = OS.AppendDirectory("Libs");
        var loader = new ScriptLoaderUtil(workspace);

        var problems = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var pending = new Queue<(string Name, string From)>();
        pending.Enqueue(("code", "runner"));

        while (pending.Count > 0)
        {
            var (name, from) = pending.Dequeue();
            var file = loader.ResolveFileName(name, null);
            if (!seen.Add(file)) continue;

            var source = loader.LoadFile(file, null) as string;
            if (string.IsNullOrEmpty(source))
            {
                problems.Add($"{file} (loaded from {from}) does not resolve");
                continue;
            }

            try
            {
                // Compile only: the loader already applied PV8's +=/!= rewrites.
                new Script(CoreModules.None).LoadString(source, null, file);
            }
            catch (SyntaxErrorException e)
            {
                problems.Add($"{file} does not compile: {e.DecoratedMessage}");
            }

            foreach (Match m in LoadScriptCall.Matches(source))
                pending.Enqueue((m.Groups[1].Value, file));
        }

        Assert.True(problems.Count == 0, $"{tool}:\n" + string.Join("\n", problems));
    }
}

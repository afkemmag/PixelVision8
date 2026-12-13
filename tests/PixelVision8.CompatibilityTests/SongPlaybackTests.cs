using MoonSharp.Interpreter;
using PixelVision8.Player;
using PixelVision8.Runner;
using PixelVision8.Workspace;
using Xunit;

namespace PixelVision8.CompatibilityTests;

// Song playback order in the real MusicChip. A small Lua disk (code.lua + music.json) is loaded the
// way the Desktop runner loads a game: mounted at /Game, parsed by LoadService (SystemParser reads
// music.json), code.lua run through ScriptLoaderUtil. The game calls the public Lua APIs
// (PlayPatterns / PlaySong) and the test advances the engine one beat per Update, recording the
// pattern the sequencer loads. The patterns have no notes, so no audio device is needed.
//
// A song's "end" is exclusive: it is the number of song positions that play (v1.0.18's AtEnd() is
// currentPos >= end, and the Music tool's end buttons and music.json files use it that way, e.g.
// "end":1 with 100 patterns plays only the first). A song without an explicit end must play all of
// its patterns.
[Collection("Example disks")]
public sealed class SongPlaybackTests : IDisposable
{
    private static readonly string AppRoot = Path.Combine(AppContext.BaseDirectory, "Fixtures", "App");
    private static readonly WorkspacePath Game = WorkspacePath.Parse("/Game/");
    private static readonly WorkspacePath App = WorkspacePath.Parse("/App/");

    private readonly string diskDir = Path.Combine(Path.GetTempPath(), "pv8-song-" + Guid.NewGuid().ToString("N"));

    // Song 0: three distinct patterns, no "end" (hand-written or older music.json).
    // Song 1: same patterns with an authored "end":2, so only the first two positions play.
    // Song 2: the Music tool's own format: 100 positions, "end":1, so only position 0 plays.
    private const string MusicJson = """
        {
          "MusicChip": {
            "version": "v2",
            "songs": [
              { "songName": "NoEnd", "patterns": [1, 2, 3] },
              { "songName": "EndTwo", "start": 0, "end": 2, "patterns": [1, 2, 3] },
              { "songName": "ToolSong", "start": 0, "end": 1, "patterns": [4, 5, 6, 7, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0] }
            ]
          }
        }
        """;

    // Each test function is called from C# so the test can drive Update between calls.
    private const string CodeLua = """
        function PlayThree(loop) PlayPatterns({1, 2, 3}, loop) end
        function PlayTwo(loop) PlayPatterns({1, 2}, loop) end
        function PlaySongId(id, loop) PlaySong(id, loop, 0) end
        function CurrentPosition() return SongData()["pattern"] end
        function Init() end
        function Update(timeDelta) end
        function Draw() end
        """;

    public SongPlaybackTests()
    {
        Directory.CreateDirectory(diskDir);
        File.WriteAllText(Path.Combine(diskDir, "music.json"), MusicJson);
        File.WriteAllText(Path.Combine(diskDir, "code.lua"), CodeLua);
    }

    public void Dispose()
    {
        try { Directory.Delete(diskDir, true); }
        catch (IOException) { }
    }

    [Fact]
    public void PlayPatternsLoopsThroughEveryPatternIncludingTheLast()
    {
        var (engine, chip) = LoadDisk();
        Call(chip, "PlayThree", true);

        Assert.Equal(new[] { 1, 2, 3, 1, 2, 3, 1 }, PatternsPlayed(engine, 7));
        Assert.True(engine.MusicChip.songCurrentlyPlaying);
    }

    [Fact]
    public void PlayPatternsWithoutLoopPlaysTheLastPatternThenStops()
    {
        var (engine, chip) = LoadDisk();
        Call(chip, "PlayTwo", false);

        Assert.Equal(new[] { 1, 2 }, PatternsPlayed(engine, 5));
        Assert.False(engine.MusicChip.songCurrentlyPlaying);
    }

    [Fact]
    public void SongDataReportsEveryPatternPosition()
    {
        var (engine, chip) = LoadDisk();
        Call(chip, "PlayThree", true);

        var positions = new List<int>();
        for (var i = 0; i < 5 * 33 && positions.Count < 4; i++)
        {
            engine.Update(200);
            var pos = (int)chip.LuaScript.Call(chip.LuaScript.Globals["CurrentPosition"]).Number;
            if (positions.Count == 0 || positions[^1] != pos) positions.Add(pos);
        }

        Assert.Equal(new[] { 0, 1, 2, 0 }, positions);
        Assert.Equal(3, engine.MusicChip.songData["patterns"]);
    }

    [Fact]
    public void SongWithoutExplicitEndPlaysAllOfItsPatterns()
    {
        var (engine, chip) = LoadDisk();
        Assert.Equal(3, engine.MusicChip.songs[0].end);

        Call(chip, "PlaySongId", 0, true);

        Assert.Equal(new[] { 1, 2, 3, 1 }, PatternsPlayed(engine, 4));
    }

    [Fact]
    public void AuthoredSongEndIsKept()
    {
        var (engine, chip) = LoadDisk();
        Assert.Equal(2, engine.MusicChip.songs[1].end);
        Assert.Equal(1, engine.MusicChip.songs[2].end);

        Call(chip, "PlaySongId", 1, true);
        Assert.Equal(new[] { 1, 2, 1, 2 }, PatternsPlayed(engine, 4));

        Call(chip, "PlaySongId", 2, true);
        Assert.Equal(new[] { 4 }, PatternsPlayed(engine, 3).Distinct());
    }

    [Fact]
    public void PlaySongAndUpdateSongIgnoreIdsPastTheLastSong()
    {
        var (engine, chip) = LoadDisk();
        var music = engine.MusicChip;
        var total = music.totalSongs;

        // Lua: PlaySong(TotalSongs) used to throw IndexOutOfRangeException.
        var error = Record.Exception(() => Call(chip, "PlaySongId", total, false));
        Assert.Null(error);
        Assert.False(music.songCurrentlyPlaying);

        Assert.Null(Record.Exception(() => music.UpdateSong(total, new[] { 1 })));
        Assert.Null(Record.Exception(() => music.PlaySong(total)));
        Assert.Null(Record.Exception(() => music.PlaySong(-1)));

        // The last real song id still plays.
        Call(chip, "PlaySongId", total - 1, false);
        Assert.True(music.songCurrentlyPlaying);
    }

    // Records up to maxPatterns pattern loads (the first one included), or fewer if the song stops.
    private static List<int> PatternsPlayed(PixelVision engine, int maxPatterns)
    {
        var music = engine.MusicChip;
        var played = new List<int> { music.currentPattern };
        var last = music.SequencerBeatNumber;

        // One beat per Update: 200ms is longer than a 120 BPM beat and below the 10s reset delta.
        for (var i = 0; i < (maxPatterns + 1) * 33 && music.songCurrentlyPlaying && played.Count < maxPatterns; i++)
        {
            engine.Update(200);
            if (music.SequencerBeatNumber <= last && music.songCurrentlyPlaying) played.Add(music.currentPattern);
            last = music.SequencerBeatNumber;
        }

        return played;
    }

    private static void Call(LuaGameChip chip, string name, params object[] args)
    {
        try
        {
            chip.LuaScript.Call(chip.LuaScript.Globals[name], args);
        }
        catch (InterpreterException e)
        {
            throw new InvalidOperationException(e.DecoratedMessage ?? e.Message, e);
        }
    }

    private (PixelVision, LuaGameChip) LoadDisk()
    {
        using var workspace = new WorkspaceService(new(Game, new PhysicalFileSystem(diskDir)));
        workspace.AddMount(new(App, new PhysicalFileSystem(AppRoot)));
        workspace.osLibPath = App.AppendDirectory("Libs");

        var engine = new PixelVision(new[]
        {
            typeof(ColorChip).FullName, typeof(SpriteChip).FullName, typeof(TilemapChip).FullName,
            typeof(FontChip).FullName, typeof(ControllerChip).FullName, typeof(MouseInputChip).FullName,
            typeof(KeyboardInputChip).FullName, typeof(DisplayChip).FullName, typeof(SoundChip).FullName,
            typeof(MusicChip).FullName
        });
        var chip = new LuaGameChip();
        engine.ActivateChip("GameChip", chip);
        chip.LuaScript.Options.ScriptLoader = new ScriptLoaderUtil(workspace);

        var files = workspace.GetGameEntities(Game).ToList();
        files.AddRange(workspace.GetEntities(App.AppendDirectory("Fonts")).Select(p => p.Path));
        var loadService = new LoadService(new WorkspaceFileLoadHelper(workspace));
        loadService.ParseFiles(files.ToArray(), engine, FileFlags.System | FileFlags.Colors | FileFlags.Fonts | FileFlags.Music);
        loadService.LoadAll();

        chip.LoadScript(chip.DefaultScriptPath);
        engine.ResetGame();
        engine.RunGame();
        return (engine, chip);
    }
}

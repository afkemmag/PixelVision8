using MoonSharp.Interpreter;
using PixelVision8.Runner;
using PixelVision8.Workspace;
using Xunit;

namespace PixelVision8.CompatibilityTests;

// Runs the shipped lume.lua (loaded through the PV8 script loader) in MoonSharp 2.0.0.
// MoonSharp's pattern matcher never gives back match depth (limit 200), so lazy '.-'
// patterns threw "pattern too complex" once the input was ~65-99 characters long.
[Collection("PixelVisionOS scripts")]
public class LumeLongStringTests
{
    // The v2.2.3 implementations lume.lua shipped with, kept verbatim as the reference for
    // inputs short enough for MoonSharp to match.
    private const string Reference = """
        local function pesc(s) return (s:gsub("[%(%)%.%%%+%-%*%?%[%]%^%$]", "%%%1")) end
        function ref_split(str, sep)
          if not sep then return lume.array(str:gmatch("([%S]+)")) end
          return lume.array((str..sep):gmatch("(.-)("..pesc(sep)..")"))
        end
        function ref_trim(str, chars)
          if not chars then return str:match("^[%s]*(.-)[%s]*$") end
          chars = pesc(chars)
          return str:match("^[" .. chars .. "]*(.-)[" .. chars .. "]*$")
        end
        function ref_format(str, vars)
          if not vars then return str end
          local f = function(x) return tostring(vars[x] or vars[tonumber(x)] or "{" .. x .. "}") end
          return (str:gsub("{(.-)}", f))
        end
        function ser(...)
          local n, v = select('#', ...), ...
          if type(v) == 'table' then return n .. ':{' .. #v .. ':' .. table.concat(v, '\1') .. '}' end
          return n .. ':' .. tostring(v)
        end
        """;

    private static Script LoadLume()
    {
        var root = Path.Combine(AppContext.BaseDirectory, "Fixtures", "PixelVisionOS");
        var os = WorkspacePath.Parse("/PixelVisionOS/");
        using var workspace = new WorkspaceService(new(os, new PhysicalFileSystem(root)));
        workspace.osLibPath = os.AppendDirectory("Libs");
        var loader = new ScriptLoaderUtil(workspace);
        var lua = new Script(CoreModules.Preset_Complete);
        var path = loader.ResolveFileName("lume", null);
        var source = loader.LoadFile(path, null) as string;
        Assert.False(string.IsNullOrEmpty(source), $"Missing Lua script {path}");
        lua.DoString(source!, null, path);
        lua.DoString(Reference);
        return lua;
    }

    private static string Run(Script lua, string code)
    {
        try { return lua.DoString(code).String; }
        catch (InterpreterException e) { throw new Xunit.Sdk.XunitException(e.DecoratedMessage ?? e.Message); }
    }

    [Fact]
    public void ShortInputsGiveTheSameResultsAsTheOriginalPatterns()
    {
        var lua = LoadLume();
        var mismatches = Run(lua, """
            local bad = {}
            local function same(name, a, b) if a ~= b then bad[#bad+1] = name .. ' got ' .. a .. ' want ' .. b end end
            local splits = {
              {'a,b,c', ','}, {'', ','}, {',', ','}, {'a,,b,', ','}, {'aaa', 'aa'}, {'aaaa', 'aa'},
              {'a--b--', '--'}, {'x.y.', '.'}, {'50%off%', '%'}, {'a]b]', ']'}, {'[a[b', '['},
              {'one  two', ' '}, {'a^b$c', '^'}, {'a(b)c', ')('}, {'ab', 'abc'}, {'a\nb\n', '\n'},
              {'  a b  c ', nil}, {'', nil}, {'\ta\nb ', nil},
            }
            for i, c in ipairs(splits) do
              same('split ' .. i, ser(lume.split(c[1], c[2])), ser(ref_split(c[1], c[2])))
            end
            local trims = {
              {'  a b  ', nil}, {'', nil}, {'   ', nil}, {'\t\na\r\n', nil}, {'a', nil}, {'ab', nil},
              {'--a-b--', '-'}, {'xxyx', 'xy'}, {'xxyxz', 'xy'}, {'[a]', '[]'}, {'^^a^', '^'},
              {'%a%', '%'}, {'..a.b..', '.'}, {'aaa', 'a'}, {' a ', ' '}, {'  a  ', 'b'},
            }
            for i, c in ipairs(trims) do
              same('trim ' .. i, ser(lume.trim(c[1], c[2])), ser(ref_trim(c[1], c[2])))
            end
            local formats = {
              {'{a} {b}', {a = 1, b = 'x'}}, {'{1}-{2}', {'p', 'q'}}, {'{missing}', {}}, {'{', {}},
              {'}{a}{', {a = 1}}, {'{a{b}c}', {}}, {'{}', {[''] = 'e'}}, {'no vars', nil},
              {'{a}{a}{', {a = '{a}'}}, {'x{2}y', {'one', 'two'}}, {'{{a}}', {a = 'A'}}, {'', {}},
              {'{a} {', {a = false}},
            }
            for i, c in ipairs(formats) do
              same('format ' .. i, ser(lume.format(c[1], c[2])), ser(ref_format(c[1], c[2])))
            end
            return table.concat(bad, '\n')
            """);
        Assert.Equal("", mismatches);
    }

    [Theory]
    [InlineData(",")]
    [InlineData("--")]
    [InlineData(".")]
    [InlineData("%")]
    [InlineData("]")]
    [InlineData("ab")]
    public void SplitHandlesLongStrings(string sep)
    {
        var lua = LoadLume();
        var parts = new[] { new string('x', 200), "", "short", new string('y', 300), "" };
        lua.Globals["str"] = string.Join(sep, parts);
        lua.Globals["sep"] = sep;
        var result = Run(lua, "return table.concat(lume.split(str, sep), '\\1') .. '\\2' .. #lume.split(str, sep)");
        Assert.Equal(string.Join("\u0001", parts) + "\u0002" + parts.Length, result);
    }

    [Fact]
    public void SplitOnWhitespaceHandlesLongStrings()
    {
        var lua = LoadLume();
        lua.Globals["str"] = "  " + new string('x', 300) + " \t " + new string('y', 150) + "\n";
        Assert.Equal(new string('x', 300) + "|" + new string('y', 150), Run(lua, "return table.concat(lume.split(str), '|')"));
    }

    [Theory]
    [InlineData(null, " \t", "a b")]
    [InlineData("-", "--", "a-b")]
    [InlineData("xy", "xyyx", "a x b")]
    public void TrimHandlesLongStrings(string? chars, string pad, string core)
    {
        var lua = LoadLume();
        var middle = core + new string('m', 250) + core;
        var padding = string.Concat(Enumerable.Repeat(pad, 150 / pad.Length));
        lua.Globals["str"] = padding + middle + padding;
        lua.Globals["chars"] = chars;
        Assert.Equal(middle, Run(lua, "return lume.trim(str, chars)"));
        lua.Globals["str"] = padding + padding;
        Assert.Equal("", Run(lua, "return lume.trim(str, chars)"));
    }

    [Fact]
    public void FormatHandlesLongKeysAndUnclosedBraces()
    {
        var lua = LoadLume();
        var key = new string('k', 200);
        var tail = new string('t', 300);
        lua.Globals["key"] = key;
        lua.Globals["tail"] = tail;
        Assert.Equal("value!", Run(lua, "return lume.format('{' .. key .. '}!', {[key] = 'value'})"));
        Assert.Equal("1 {" + tail, Run(lua, "return lume.format('{x} {' .. tail, {x = 1})"));
        Assert.Equal(tail + " 1 {missing}", Run(lua, "return lume.format(tail .. ' {x} {missing}', {x = 1})"));
    }
}

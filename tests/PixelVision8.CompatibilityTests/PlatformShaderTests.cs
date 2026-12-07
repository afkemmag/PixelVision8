using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Xna.Framework.Graphics;
using Xunit;

namespace PixelVision8.CompatibilityTests;

/// <summary>
///     CPU-only checks for the committed CRT/sprite shader binaries. Nothing here compiles or runs a
///     shader: the GPU output of crt-lottes-mg is not covered. These tests make a MonoGame upgrade fail
///     loudly unless the .mgfxo files are deliberately regenerated for the new effect format.
/// </summary>
public class PlatformShaderTests
{
    private static readonly string Effects = Path.Combine(AppContext.BaseDirectory, "Fixtures", "Effects");

    // SHA-256 of the committed binaries and of the .fx sources with line endings normalized to LF
    // (Windows checkouts with core.autocrlf rewrite the .fx files, never the binary .mgfxo files).
    [Theory]
    [InlineData("crt-lottes-mg.ogl.mgfxo", "7C976E6E8DBD793E4B4F928664D43CAACD02CBB9E6F1530C8474C335BC3620DB")]
    [InlineData("SpriteEffect.ogl.mgfxo", "F54E408BC48B1901F57D38B60059A9355B3C9B63B135069AD9966021C1C14E8C")]
    [InlineData("crt-lottes-mg.fx", "BD67934E750191F07580FD510CDD199FC0F07C845AC220CA01E1C8D12279F337")]
    [InlineData("SpriteEffect.fx", "896207F7ACDECC38119078AEF77B63420ACFD856037E72B039DF4A1991AAA541")]
    public void ShaderFilesArePinned(string file, string expected)
    {
        var bytes = File.ReadAllBytes(Path.Combine(Effects, file));
        if (file.EndsWith(".fx", StringComparison.Ordinal))
            bytes = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(bytes).Replace("\r\n", "\n"));
        var actual = Convert.ToHexString(SHA256.HashData(bytes));
        Assert.True(expected == actual,
            $"{file} changed (expected {expected}, got {actual}). Regenerate both .mgfxo files from the .fx sources " +
            "with the dotnet-mgfxc version matching MonoGame (see Effects/README.md), then update these pins.");
    }

    [Theory]
    [InlineData("crt-lottes-mg.ogl.mgfxo")]
    [InlineData("SpriteEffect.ogl.mgfxo")]
    public void CommittedEffectsMatchTheLoadedFrameworkFormat(string file)
    {
        // MgfxEffect.Read also fails unless it consumes the file exactly, so a layout change is caught too.
        var effect = MgfxEffect.Read(File.ReadAllBytes(Path.Combine(Effects, file)));

        var header = typeof(Effect).GetNestedType("MGFXHeader", BindingFlags.NonPublic)
                     ?? throw new InvalidOperationException("Effect.MGFXHeader not found; MonoGame effect loader changed.");
        var frameworkVersion = (int)header.GetField("MGFXVersion")!.GetRawConstantValue()!;
        var shader = typeof(Effect).Assembly.GetType("Microsoft.Xna.Framework.Graphics.Shader", true)!;
        var frameworkProfile = (int)shader.GetProperty("Profile", BindingFlags.Static | BindingFlags.Public)!.GetValue(null)!;

        // MonoGame.Framework.DesktopGL 3.8.6.1 loads MGFX v11 (MGFXMinVersion 10); the committed files are dotnet-mgfxc
        // 3.8.6.1 output. Both checks must move together: bumping MonoGame without regenerating the effects fails here.
        Assert.Equal(11, effect.Version);
        Assert.Equal(11, frameworkVersion);
        Assert.True(frameworkVersion == effect.Version,
            $"{file} is MGFX v{effect.Version} but the referenced framework loads v{frameworkVersion}; regenerate the effect.");
        // 0 is MonoGame's OpenGL profile (DesktopGL); a DirectX build would need *.dx11.mgfxo files.
        Assert.Equal(0, effect.Profile);
        Assert.Equal(frameworkProfile, effect.Profile);
    }

    // SHA-256 of each embedded GLSL blob. These are the same hashes as the blobs inside the MGFX v9 files built for
    // MonoGame 3.8.0/MonoVision (git show 9d8fe6d:Content/Effects/...): regenerating with dotnet-mgfxc 3.8.6.1 changed
    // only the container, so the CRT/sprite output on the GPU is unchanged. A compiler bump that rewrites the
    // GLSL fails here and needs a visual check of the CRT filter before the pins move.
    [Theory]
    [InlineData("crt-lottes-mg.ogl.mgfxo", "1807BC8C598A6CE94233B25E003A3CEE2312FEDD5F41B9FDF13067378A1BF55B")]
    [InlineData("SpriteEffect.ogl.mgfxo",
        "FD9765D9B66A9C57D1A1BC7A51535FEA50688160D28A31EF1E19E909C55839F7",
        "1BCC75D15B48478D61058036C1423A16079D8B2CA978EA55CE9A089D79A24C14")]
    public void CompiledShaderCodeIsPinned(string file, params string[] expected)
    {
        var effect = MgfxEffect.Read(File.ReadAllBytes(Path.Combine(Effects, file)));
        Assert.Equal(expected, effect.Shaders.Select(s => Convert.ToHexString(SHA256.HashData(s.Code))));
    }

    [Fact]
    public void CrtEffectExposesTheParametersTheDisplayTargetSets()
    {
        var effect = MgfxEffect.Read(File.ReadAllBytes(Path.Combine(Effects, "crt-lottes-mg.ogl.mgfxo")));

        // DisplayTarget.MonoVision.cs indexes crtOn, warp, textureSize and videoSize without null checks and
        // brightboost/hardPix with null-conditional access: a missing name is a crash or a silent no-op.
        // Class 0 = scalar, 1 = vector, 3 = object; type 3 = Single, 7 = Texture2D.
        Assert.Equal(new[]
            {
                "warp:1:3:1x2", "hardPix:0:3:1x1", "brightboost:0:3:1x1", "textureSize:1:3:1x2", "videoSize:1:3:1x2",
                "crtOn:0:3:1x1", "screen:3:7:0x0", "colorPallete:3:7:0x0"
            },
            effect.Parameters.Select(p => $"{p.Name}:{p.Class}:{p.Type}:{p.Rows}x{p.Columns}"));

        // The compiled OpenGL effect does NOT keep the .fx initializers (warp=(0.008,0.01), hardPix=-10,
        // brightboost=1): every default is zero, so the runner's UseCrt/Brightness/Sharpness setters are what
        // make the CRT look right. A compiler that starts emitting defaults changes behaviour; pin it.
        Assert.All(effect.Parameters.Where(p => p.Type == 3), p => Assert.All(p.Data!, value => Assert.Equal(0f, value)));

        var buffer = Assert.Single(effect.ConstantBuffers);
        Assert.Equal(("ps_uniforms_vec4", 96), (buffer.Name, buffer.SizeInBytes));
        Assert.Equal(Enumerable.Range(0, 6).Select(i => (i, i * 16)), buffer.Members);

        var pixelShader = Assert.Single(effect.Shaders);
        Assert.False(pixelShader.IsVertex);
        // Render() draws the game frame through SpriteBatch (texture slot 0) and binds the palette to slot 1.
        Assert.Equal(new[] { ("screen", 0, 0), ("colorPallete", 1, 1) },
            pixelShader.Samplers.Select(s => (effect.Parameters[s.Parameter].Name, (int)s.TextureSlot, (int)s.SamplerSlot)));
        var technique = Assert.Single(effect.Techniques);
        var pass = Assert.Single(technique.Passes);
        Assert.Equal((-1, 0), (pass.VertexShader, pass.PixelShader)); // vertex stage comes from SpriteBatch
        // v11 records where each shader came from; a relative path keeps the build machine out of the binary.
        Assert.Equal(("Effects/crt-lottes-mg.fx", "main_fragment"), (pixelShader.SourceFile, pixelShader.EntryPoint));
        Assert.False(pass.HasBlend || pass.HasDepth || pass.HasRaster);

        // Global uniforms in the source: everything except the unused outputSize must survive compilation.
        var source = File.ReadAllText(Path.Combine(Effects, "crt-lottes-mg.fx"));
        var uniforms = Regex.Matches(source, @"^float[234]?\s+(\w+)\s*(?:=|;)", RegexOptions.Multiline)
            .Select(m => m.Groups[1].Value).ToArray();
        Assert.Equal(new[] { "warp", "hardPix", "brightboost", "textureSize", "videoSize", "outputSize", "crtOn" }, uniforms);
        Assert.Equal(uniforms.Where(u => u != "outputSize"),
            effect.Parameters.Where(p => p.Type == 3).Select(p => p.Name));
    }

    [Fact]
    public void SpriteEffectKeepsTheSpriteBatchLayout()
    {
        var effect = MgfxEffect.Read(File.ReadAllBytes(Path.Combine(Effects, "SpriteEffect.ogl.mgfxo")));

        Assert.Equal(new[] { "MatrixTransform:2:3:4x4", "Texture:3:7:0x0" },
            effect.Parameters.Select(p => $"{p.Name}:{p.Class}:{p.Type}:{p.Rows}x{p.Columns}"));
        var buffer = Assert.Single(effect.ConstantBuffers);
        Assert.Equal(("vs_uniforms_vec4", 64), (buffer.Name, buffer.SizeInBytes));
        Assert.Equal(new[] { (false, 1), (true, 0) }, effect.Shaders.Select(s => (s.IsVertex, s.Samplers.Count)));
        Assert.Equal(new[] { "SpritePixelShader", "SpriteVertexShader" }, effect.Shaders.Select(s => s.EntryPoint));
        Assert.All(effect.Shaders, s => Assert.Equal("Effects/SpriteEffect.fx", s.SourceFile));
        Assert.Equal(new[] { "vs_v0", "vs_v1", "vs_v2" }, effect.Shaders[1].Attributes);
        var technique = Assert.Single(effect.Techniques);
        Assert.Equal("SpriteBatch", technique.Name);
        var pass = Assert.Single(technique.Passes);
        Assert.Equal((1, 0), (pass.VertexShader, pass.PixelShader));
    }
}

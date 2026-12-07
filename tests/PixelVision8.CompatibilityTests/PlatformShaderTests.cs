using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Xna.Framework.Graphics;
using Xunit;

namespace PixelVision8.CompatibilityTests;

/// <summary>
///     CPU-only checks for the committed CRT/sprite shader binaries. Nothing here compiles or runs a
///     shader: the GPU output of crt-lottes-mg is not covered. These tests make a MonoGame/MonoVision
///     upgrade fail loudly unless the .mgfxo files are deliberately regenerated for the new effect format.
/// </summary>
public class PlatformShaderTests
{
    private static readonly string Effects = Path.Combine(AppContext.BaseDirectory, "Fixtures", "Effects");

    // SHA-256 of the committed binaries and of the .fx sources with line endings normalized to LF
    // (Windows checkouts with core.autocrlf rewrite the .fx files, never the binary .mgfxo files).
    [Theory]
    [InlineData("crt-lottes-mg.ogl.mgfxo", "D7441BDDDC226E24D038C4A0C5FFAD3EBA67E7FFFE7AB97DE2DA83B73D9EC863")]
    [InlineData("SpriteEffect.ogl.mgfxo", "556FEEB34BCB79887C6442BEDB4794A408BB976AE63342D1B612D5E30270FE31")]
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
            "with the effect compiler matching the MonoGame/MonoVision version, then update these pins.");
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

        Assert.Equal(9, effect.Version);
        Assert.True(frameworkVersion == effect.Version,
            $"{file} is MGFX v{effect.Version} but the referenced framework loads v{frameworkVersion}; regenerate the effect.");
        // 0 is MonoGame's OpenGL profile (DesktopGL); a DirectX build would need *.dx11.mgfxo files.
        Assert.Equal(0, effect.Profile);
        Assert.Equal(frameworkProfile, effect.Profile);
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
        Assert.Equal((255, 0), ((int)pass.VertexShader, (int)pass.PixelShader)); // vertex stage comes from SpriteBatch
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
        Assert.Equal(new[] { "vs_v0", "vs_v1", "vs_v2" }, effect.Shaders[1].Attributes);
        var technique = Assert.Single(effect.Techniques);
        Assert.Equal("SpriteBatch", technique.Name);
        var pass = Assert.Single(technique.Passes);
        Assert.Equal((1, 0), ((int)pass.VertexShader, (int)pass.PixelShader));
    }
}

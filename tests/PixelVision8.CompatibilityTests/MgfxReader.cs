#nullable enable
using System.Text;

namespace PixelVision8.CompatibilityTests;

/// <summary>
///     Minimal CPU-only reader for MonoGame's compiled effect format, mirroring
///     Microsoft.Xna.Framework.Graphics.Effect.ReadEffect and the Shader(GraphicsDevice, int, BinaryReader)
///     constructor. It never touches a GraphicsDevice; it only walks the binary so tests can pin the
///     parameter/sampler/technique layout the runner depends on. Every read is little-endian, matching
///     BinaryReader on all supported platforms.
///     <list type="bullet">
///         <item>MGFX v11 (MonoGame 3.8.6, current): 32-bit counts and shader indices, per-shader source file
///         and entry point strings, and the "MGFX" signature repeated as a 4-byte tail.</item>
///         <item>MGFX v9 (MonoGame 3.8.0 / MonoVision fork, previous): byte counts and shader indices (255 = none),
///         7-bit encoded parameter counts, no shader names and no tail. Kept so the old binaries in git history
///         can still be decoded and compared with the regenerated ones.</item>
///     </list>
///     Any other version is rejected: a new format must be read from the MonoGame source before it is trusted.
/// </summary>
internal sealed class MgfxEffect
{
    public static readonly int[] SupportedVersions = { 9, 11 };

    public required int Version { get; init; }
    public required int Profile { get; init; }
    public required int EffectKey { get; init; }
    public required List<MgfxConstantBuffer> ConstantBuffers { get; init; }
    public required List<MgfxShader> Shaders { get; init; }
    public required List<MgfxParameter> Parameters { get; init; }
    public required List<MgfxTechnique> Techniques { get; init; }

    public MgfxParameter Parameter(string name) =>
        Parameters.SingleOrDefault(p => p.Name == name)
        ?? throw new KeyNotFoundException($"Effect has no parameter '{name}'. Found: {string.Join(", ", Parameters.Select(p => p.Name))}");

    public static MgfxEffect Read(byte[] bytes)
    {
        using var reader = new BinaryReader(new MemoryStream(bytes, false), Encoding.UTF8);
        var signature = Encoding.ASCII.GetString(reader.ReadBytes(4));
        if (signature != "MGFX")
            throw new InvalidDataException($"Not an MGFX effect (signature '{signature}').");

        var version = (int)reader.ReadByte();
        if (!SupportedVersions.Contains(version))
            throw new InvalidDataException(
                $"MGFX v{version} is not understood by this reader (supports {string.Join(", ", SupportedVersions)}).");
        var legacy = version < 10;
        var profile = (int)reader.ReadByte();
        var effectKey = reader.ReadInt32();

        // v9 stored counts and indices as single bytes; v10+ stores them as Int32.
        int Count() => legacy ? reader.ReadByte() : reader.ReadInt32();
        int ShaderIndex() => legacy ? reader.ReadByte() : reader.ReadInt32();

        var buffers = new List<MgfxConstantBuffer>();
        var bufferCount = Count();
        for (var c = 0; c < bufferCount; c++)
        {
            var name = reader.ReadString();
            var size = reader.ReadInt16();
            var parameterCount = Count();
            var members = new List<(int Parameter, int Offset)>();
            for (var i = 0; i < parameterCount; i++)
                members.Add((Count(), reader.ReadUInt16()));
            buffers.Add(new(name, size, members));
        }

        var shaders = new List<MgfxShader>();
        var shaderCount = Count();
        for (var s = 0; s < shaderCount; s++)
        {
            var isVertex = reader.ReadBoolean();
            // v11 adds the source file and entry point (Shader.SourceFile/Entrypoint) before the bytecode.
            var sourceFile = version > 10 ? reader.ReadString() : null;
            var entryPoint = version > 10 ? reader.ReadString() : null;
            var code = reader.ReadBytes(reader.ReadInt32());
            // Sampler, cbuffer and attribute tables keep byte counts in every supported version.
            var samplers = new List<MgfxSampler>();
            var samplerCount = reader.ReadByte();
            for (var i = 0; i < samplerCount; i++)
            {
                var type = reader.ReadByte();
                var textureSlot = reader.ReadByte();
                var samplerSlot = reader.ReadByte();
                var hasState = reader.ReadBoolean();
                if (hasState)
                    // AddressU/V/W, border RGBA, filter, max anisotropy, max mip level, mip LOD bias.
                    reader.ReadBytes(3 + 4 + 1 + 4 + 4 + 4);
                samplers.Add(new(reader.ReadString(), type, textureSlot, samplerSlot, hasState, reader.ReadByte()));
            }

            var cbuffers = new List<int>();
            var cbufferCount = reader.ReadByte();
            for (var i = 0; i < cbufferCount; i++) cbuffers.Add(reader.ReadByte());

            var attributes = new List<string>();
            var attributeCount = reader.ReadByte();
            for (var i = 0; i < attributeCount; i++)
            {
                attributes.Add(reader.ReadString());
                reader.ReadBytes(1 + 1 + 2); // usage, index, location
            }

            shaders.Add(new(isVertex, sourceFile, entryPoint, code, samplers, cbuffers, attributes));
        }

        var parameters = ReadParameters(reader, legacy);

        var techniques = new List<MgfxTechnique>();
        var techniqueCount = Count();
        for (var t = 0; t < techniqueCount; t++)
        {
            var name = reader.ReadString();
            SkipAnnotations(reader, legacy);
            var passes = new List<MgfxPass>();
            var passCount = Count();
            for (var p = 0; p < passCount; p++)
            {
                var passName = reader.ReadString();
                SkipAnnotations(reader, legacy);
                var vertex = ShaderIndex();
                var pixel = ShaderIndex();
                // No shader is 255 in v9 and -1 in v11; normalize so assertions are format independent.
                if (legacy && vertex == byte.MaxValue) vertex = -1;
                if (legacy && pixel == byte.MaxValue) pixel = -1;
                var hasBlend = reader.ReadBoolean();
                if (hasBlend) reader.ReadBytes(3 + 4 + 3 + 4 + 4);
                var hasDepth = reader.ReadBoolean();
                if (hasDepth) reader.ReadBytes(4 + 1 + 1 + 1 + 4 + 1 + 1 + 1 + 1 + 4 + 1 + 4 + 1);
                var hasRaster = reader.ReadBoolean();
                if (hasRaster) reader.ReadBytes(1 + 4 + 1 + 1 + 1 + 4);
                passes.Add(new(passName, vertex, pixel, hasBlend, hasDepth, hasRaster));
            }

            techniques.Add(new(name, passes));
        }

        // Effect's constructor checks this tail to "ensure we parsed the content correctly" (v10+).
        if (!legacy)
        {
            var tail = Encoding.ASCII.GetString(reader.ReadBytes(4));
            if (tail != "MGFX")
                throw new InvalidDataException($"MGFX tail signature missing (got '{tail}'); format drifted.");
        }

        if (reader.BaseStream.Position != reader.BaseStream.Length)
            throw new InvalidDataException(
                $"MGFX reader stopped at {reader.BaseStream.Position} of {reader.BaseStream.Length} bytes; format drifted.");

        return new MgfxEffect
        {
            Version = version, Profile = profile, EffectKey = effectKey, ConstantBuffers = buffers, Shaders = shaders,
            Parameters = parameters, Techniques = techniques
        };
    }

    private static void SkipAnnotations(BinaryReader reader, bool legacy)
    {
        var count = legacy ? reader.ReadByte() : reader.ReadInt32();
        if (count != 0)
            // Effect.ReadAnnotations only reads the count; non-zero counts would desync the stream.
            throw new InvalidDataException("MGFX annotations are not supported by the MonoGame reader.");
    }

    private static List<MgfxParameter> ReadParameters(BinaryReader reader, bool legacy)
    {
        var count = legacy ? reader.Read7BitEncodedInt() : reader.ReadInt32();
        var result = new List<MgfxParameter>(count);
        for (var i = 0; i < count; i++)
        {
            var parameterClass = reader.ReadByte();
            var type = reader.ReadByte();
            var name = reader.ReadString();
            var semantic = reader.ReadString();
            SkipAnnotations(reader, legacy);
            var rows = reader.ReadByte();
            var columns = reader.ReadByte();
            var elements = ReadParameters(reader, legacy);
            var members = ReadParameters(reader, legacy);
            float[]? data = null;
            // OpenGL MGFX stores Bool (1), Int32 (2) and Single (3) defaults as floats.
            if (elements.Count == 0 && members.Count == 0 && type is 1 or 2 or 3)
            {
                data = new float[rows * columns];
                for (var j = 0; j < data.Length; j++) data[j] = reader.ReadSingle();
            }

            result.Add(new(name, semantic, parameterClass, type, rows, columns, elements, members, data));
        }

        return result;
    }
}

internal sealed record MgfxConstantBuffer(string Name, int SizeInBytes, List<(int Parameter, int Offset)> Members);

internal sealed record MgfxSampler(string Name, byte Type, byte TextureSlot, byte SamplerSlot, bool HasState, byte Parameter);

internal sealed record MgfxShader(bool IsVertex, string? SourceFile, string? EntryPoint, byte[] Code, List<MgfxSampler> Samplers,
    List<int> ConstantBuffers, List<string> Attributes);

internal sealed record MgfxParameter(string Name, string Semantic, byte Class, byte Type, int Rows, int Columns,
    List<MgfxParameter> Elements, List<MgfxParameter> Members, float[]? Data);

internal sealed record MgfxTechnique(string Name, List<MgfxPass> Passes);

internal sealed record MgfxPass(string Name, int VertexShader, int PixelShader, bool HasBlend, bool HasDepth,
    bool HasRaster);

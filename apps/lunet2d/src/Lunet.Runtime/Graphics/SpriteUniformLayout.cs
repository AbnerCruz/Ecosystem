using System.Runtime.InteropServices;
using System.Text;
using Lunet.Graphics;

namespace Lunet.Runtime.Graphics;

internal sealed class SpriteUniformLayout
{
    private const uint SpirvMagic = 0x07230203;
    private const int MaxBytes = 16384;
    private readonly record struct Field(string Name, int Offset, int Components);
    private readonly List<Field> _fields = [];
    private readonly float[] _values;

    public SpriteUniformLayout(ReadOnlySpan<uint> words)
    {
        if (words.Length < 5 || words[0] != SpirvMagic) throw InvalidLayout();
        uint block = 0;
        var names = new Dictionary<(uint, uint), string>();
        var offsets = new Dictionary<(uint, uint), uint>();
        var floats = new HashSet<uint>();
        var vectors = new Dictionary<uint, (uint Base, uint Count)>();
        var structs = new Dictionary<uint, uint[]>();

        for (int at = 5; at < words.Length;)
        {
            int count = (int)(words[at] >> 16);
            if (count <= 0 || count > words.Length - at) throw InvalidLayout();
            var data = words.Slice(at + 1, count - 1);
            switch (words[at] & 0xFFFF)
            {
                case 5 when data.Length >= 2: // OpName
                    if (ReadName(data[1..]) == "LunetSpriteUniforms") block = data[0];
                    break;
                case 6 when data.Length >= 3: // OpMemberName
                    names[(data[0], data[1])] = ReadName(data[2..]);
                    break;
                case 22 when data.Length == 2 && data[1] == 32: // OpTypeFloat
                    floats.Add(data[0]);
                    break;
                case 23 when data.Length == 3: // OpTypeVector
                    vectors[data[0]] = (data[1], data[2]);
                    break;
                case 30 when data.Length >= 1: // OpTypeStruct
                    structs[data[0]] = data[1..].ToArray();
                    break;
                case 72 when data.Length == 4 && data[2] == 35: // OpMemberDecorate Offset
                    offsets[(data[0], data[1])] = data[3];
                    break;
            }
            at += count;
        }

        int end = 0;
        if (block != 0)
        {
            if (!structs.TryGetValue(block, out var members)) throw InvalidLayout();
            for (int i = 0; i < members.Length; i++)
            {
                var key = (block, (uint)i);
                if (!names.TryGetValue(key, out string? name) || !offsets.TryGetValue(key, out uint offset))
                    throw InvalidLayout();
                if (offset >= MaxBytes || offset % sizeof(float) != 0) throw InvalidLayout();
                uint type = members[i];
                int size = 0;
                if (floats.Contains(type)) size = 1;
                else if (vectors.TryGetValue(type, out var vector) && floats.Contains(vector.Base) && vector.Count is >= 2 and <= 4)
                    size = (int)vector.Count;
                if (size == 0) throw new ShaderCompileException($"O uniform {name} precisa ser float, vec2, vec3 ou vec4 para os materiais de sprite wgpu.");
                _fields.Add(new Field(name, (int)offset / sizeof(float), size));
                end = Math.Max(end, (int)offset + size * sizeof(float));
            }
        }
        if (end > MaxBytes) throw InvalidLayout();
        _values = new float[((end + 15) & ~15) / sizeof(float)];
    }

    public ReadOnlySpan<float> Pack(IReadOnlyDictionary<string, float[]>? values)
    {
        Array.Clear(_values);
        if (values is null) return _values;
        foreach (var field in _fields)
        {
            if (!values.TryGetValue(field.Name, out var value)) continue;
            if (value.Length != field.Components)
                throw new ArgumentException($"O uniform {field.Name} exige {field.Components} componentes.");
            value.CopyTo(_values.AsSpan(field.Offset, field.Components));
        }
        return _values;
    }

    private static string ReadName(ReadOnlySpan<uint> words)
    {
        var bytes = MemoryMarshal.AsBytes(words);
        int end = bytes.IndexOf((byte)0);
        if (end < 0) throw InvalidLayout();
        return Encoding.UTF8.GetString(bytes[..end]);
    }

    private static ShaderCompileException InvalidLayout() => new("Layout SPIR-V inválido para os uniforms de sprite.");
}

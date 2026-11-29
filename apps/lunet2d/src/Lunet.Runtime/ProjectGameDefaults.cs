using System.Text.Json;
using Lunet.Graphics;

namespace Lunet.Runtime;

/// <summary>Valores iniciais do projeto, substituíveis por configuração explícita em C#.</summary>
public sealed record ProjectGameDefaults(int Width, int Height, int UpdatesPerSecond, string Scaling)
{
    internal void Apply(GameConfiguration configuration) =>
        configuration.ApplyProjectDefaults(Width, Height, UpdatesPerSecond, Scaling switch
        {
            "Fit" => ViewportScalingMode.Fit,
            "Fill" => ViewportScalingMode.Fill,
            _ => throw new InvalidDataException("lunet.json: viewportScaling deve ser Fit ou Fill."),
        });

    public static ProjectGameDefaults FromManifest(JsonElement root)
    {
        JsonElement Find(string name)
        {
            JsonElement value = default;
            foreach (var property in root.EnumerateObject())
                if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase)) value = property.Value;
            return value;
        }
        int Read(string name, int fallback)
        {
            var value = Find(name);
            return value.ValueKind == JsonValueKind.Undefined ? fallback : value.GetInt32();
        }
        var mode = Find("viewportScaling");
        return new(Read("virtualWidth", 360), Read("virtualHeight", 640), Read("updatesPerSecond", 60),
            mode.ValueKind == JsonValueKind.Undefined ? "Fit" : mode.GetString() ?? "");
    }
}

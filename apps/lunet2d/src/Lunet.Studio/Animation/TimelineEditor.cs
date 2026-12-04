using System.Text.Json;
using System.Text.Json.Nodes;
using Lunet.Content;

namespace Lunet.Studio.Animation;

public sealed class TimelineEditor
{
    public const string InitialJson = """
        {
          "version": 1,
          "name": "Animação",
          "duration": 1,
          "wrap": "once",
          "tracks": [],
          "events": []
        }
        """;

    private static readonly JsonSerializerOptions Display = new(JsonSerializerOptions.Default) { WriteIndented = true };
    private readonly List<string> _undo = [];
    private readonly List<string> _redo = [];

    public TimelineEditor(string source)
    {
        Clip = AnimationClip.Parse(source);
        Source = source;
    }

    public AnimationClip Clip { get; private set; }
    public string Source { get; private set; }
    public IReadOnlyList<double> KeyTimes(int track) => Tracks(Parse())[track]!["keys"]!.AsArray()
        .Select(key => key!["seconds"]!.GetValue<double>()).ToArray();

    public (bool Step, Ease Ease) KeyCurve(int track, double seconds)
    {
        var key = Tracks(Parse())[track]!["keys"]!.AsArray()
            .First(key => key!["seconds"]!.GetValue<double>() == seconds)!;
        var step = key["step"]?.GetValue<bool>() ?? false;
        string ease = key["ease"]?.ToString() ?? "";
        return (step, Enum.TryParse(ease, ignoreCase: true, out Ease result) ? result : Ease.Linear);
    }

    public void Settings(string name, double duration, AnimationWrap wrap) => Edit(root =>
    {
        root["name"] = name;
        root["duration"] = duration;
        root["wrap"] = wrap.ToString();
    });

    public void AddTrack(string target, string property, AnimationValueType kind)
    {
        var values = kind switch
        {
            AnimationValueType.Vector2 => new JsonArray(0, 0),
            AnimationValueType.Vector3 => new JsonArray(0, 0, 0),
            AnimationValueType.Vector4 => new JsonArray(0, 0, 0, 0),
            AnimationValueType.Quaternion => new JsonArray(0, 0, 0, 1),
            _ => new JsonArray(0)
        };
        Edit(root => Tracks(root).Add(new JsonObject
        {
            ["target"] = target,
            ["property"] = property,
            ["kind"] = kind.ToString(),
            ["keys"] = new JsonArray(new JsonObject { ["seconds"] = 0, ["values"] = values })
        }));
    }

    public void RemoveTrack(int track) => Edit(root => Tracks(root).RemoveAt(track));

    public void SetKey(int track, double seconds, IReadOnlyList<float> values, bool step, Ease ease)
    {
        Edit(root =>
        {
            var keys = Tracks(root)[track]!["keys"]!.AsArray();
            var at = 0;
            while (at < keys.Count && keys[at]!["seconds"]!.GetValue<double>() < seconds) at++;
            var key = at < keys.Count && keys[at]!["seconds"]!.GetValue<double>() == seconds
                ? keys[at]!.AsObject() : new JsonObject();
            key["seconds"] = seconds;
            key["values"] = new JsonArray(values.Select(value => (JsonNode?)JsonValue.Create(value)).ToArray());
            key["step"] = step;
            key["ease"] = ease.ToString();
            if (key.Parent is null) keys.Insert(at, key);
        });
    }

    /// <summary>Moves a key in time and sets its values in one undoable step, keeping its curve (a drag on the timeline).</summary>
    public void MoveKey(int track, double from, double to, IReadOnlyList<float> values)
    {
        var (step, ease) = KeyCurve(track, from);
        if (from == to) { SetKey(track, to, values, step, ease); return; }
        Edit(root =>
        {
            var keys = Tracks(root)[track]!["keys"]!.AsArray();
            for (int i = 0; i < keys.Count; i++)
                if (keys[i]!["seconds"]!.GetValue<double>() is var s && (s == from || s == to)) keys.RemoveAt(i--);
            int at = 0;
            while (at < keys.Count && keys[at]!["seconds"]!.GetValue<double>() < to) at++;
            keys.Insert(at, new JsonObject
            {
                ["seconds"] = to,
                ["values"] = new JsonArray(values.Select(value => (JsonNode?)JsonValue.Create(value)).ToArray()),
                ["step"] = step,
                ["ease"] = ease.ToString()
            });
        });
    }

    public void RemoveKey(int track, double seconds) => Edit(root =>
    {
        var keys = Tracks(root)[track]!["keys"]!.AsArray();
        for (int i = 0; i < keys.Count; i++)
        {
            if (keys[i]!["seconds"]!.GetValue<double>() != seconds) continue;
            keys.RemoveAt(i);
            break;
        }
    });

    public void AddEvent(double seconds, string name, string payload) => Edit(root =>
    {
        if (root["events"] is null) root["events"] = new JsonArray();
        root["events"]!.AsArray().Add(new JsonObject
        {
            ["seconds"] = seconds,
            ["name"] = name,
            ["payload"] = string.IsNullOrWhiteSpace(payload) ? null : JsonNode.Parse(payload)
        });
    });

    public bool Undo() => Restore(_undo, _redo);
    public bool Redo() => Restore(_redo, _undo);

    private JsonObject Parse() => JsonNode.Parse(Source)!.AsObject();

    private static JsonArray Tracks(JsonObject document)
    {
        if (document["tracks"] is null) document["tracks"] = new JsonArray();
        return document["tracks"]!.AsArray();
    }

    private void Edit(Action<JsonObject> mutate)
    {
        var root = Parse();
        mutate(root);
        var next = root.ToJsonString(Display);
        if (next == Source) return;
        var clip = AnimationClip.Parse(next);
        _undo.Add(Source);
        if (_undo.Count > 64) _undo.RemoveAt(0);
        _redo.Clear();
        (Source, Clip) = (next, clip);
    }

    private bool Restore(List<string> from, List<string> to)
    {
        if (from.Count == 0) return false;
        string source = from[^1];
        from.RemoveAt(from.Count - 1);
        to.Add(Source);
        (Source, Clip) = (source, AnimationClip.Parse(source));
        return true;
    }
}

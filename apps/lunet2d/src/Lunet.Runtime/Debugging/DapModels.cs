using System.Text.Json;
using System.Text.Json.Serialization;

namespace Lunet.Runtime.Debugging;

/// <summary>Subconjunto DAP (12 requests) para o depurador embutido Lunet (LUN-R05).</summary>
public static class DapRequests
{
    public const string Initialize = "initialize";
    public const string Launch = "launch";
    public const string SetBreakpoints = "setBreakpoints";
    public const string ConfigurationDone = "configurationDone";
    public const string Threads = "threads";
    public const string StackTrace = "stackTrace";
    public const string Scopes = "scopes";
    public const string Variables = "variables";
    public const string Continue = "continue";
    public const string Next = "next";
    public const string StepIn = "stepIn";
    public const string StepOut = "stepOut";
    public const string Disconnect = "disconnect";
    public const string Pause = "pause";
}

public sealed class DapRequest
{
    public DapRequest(string command, int seq = 1, JsonElement? arguments = null)
    {
        Command = command;
        Seq = seq;
        Arguments = arguments;
    }

    public string Command { get; }
    public int Seq { get; }
    public JsonElement? Arguments { get; }
}

public sealed class DapResponse
{
    public DapResponse(bool success, string command, int requestSeq, object? body = null, string? message = null)
    {
        Success = success;
        Command = command;
        RequestSeq = requestSeq;
        Body = body;
        Message = message;
    }

    public bool Success { get; }
    public string Command { get; }
    public int RequestSeq { get; }
    public object? Body { get; }
    public string? Message { get; }
}

public sealed class DapEvent
{
    public DapEvent(string eventType, object? body = null)
    {
        Event = eventType;
        Body = body;
    }

    public string Event { get; }
    public object? Body { get; }
}

public sealed class DapLaunchArgs
{
    public byte[] Assembly { get; init; } = [];
    public byte[]? Symbols { get; init; }
    public string TypeName { get; init; } = "";
    public string MethodName { get; init; } = "Run";
    public object?[]? Arguments { get; init; }
}

public sealed class DapSetBreakpointsArgs
{
    public string SourcePath { get; init; } = "";
    public int[] Lines { get; init; } = [];
}

internal static class DapJson
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public static T? Deserialize<T>(JsonElement? element)
    {
        if (element is null) return default;
        return element.Value.Deserialize<T>(Options);
    }
}

using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace TiaMcpServer.Plc;

/// <summary>One culture's text of a software-unit comment.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class PlcUnitText
{
    private string _culture = string.Empty;
    private string _text = string.Empty;

    [JsonRequired]
    [Description(
        "Culture name of a project language, e.g. en-US (case-insensitive). Each culture may appear once."
    )]
    public string Culture
    {
        get => _culture;
        set => _culture = value ?? throw new JsonException("culture must not be null.");
    }

    [JsonRequired]
    [Description("Comment text for that culture; an empty string clears it.")]
    public string Text
    {
        get => _text;
        set => _text = value ?? throw new JsonException("text must not be null.");
    }
}

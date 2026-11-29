using System.Text.Json;
using GnomeDesigner.Core;

namespace GnomeDesigner.Tests;

internal static class AdvancedQualityTests
{
    private static void Require(bool valid, string message)
    {
        if (!valid) throw new InvalidOperationException(message);
    }

    public static void PixelMapping()
    {
        Require(PixelSampleMapping.Map(0, 0, 100, 100, 200, 100) == null, "Letterbox sampled as image.");
        Require(PixelSampleMapping.Map(0, 25, 100, 100, 200, 100) == (0, 0), "Image origin incorrect.");
        Require(PixelSampleMapping.Map(99, 74, 100, 100, 200, 100) == (198, 98), "Physical coordinates incorrect.");
        Require(PixelSampleMapping.Map(100, 74, 100, 100, 200, 100) == null, "Out-of-bounds pixel accepted.");
        Require(PixelSampleMapping.Map(0, 0, 0, 0, 200, 100) == null, "Invalid viewport accepted.");
    }

    public static void AtspiProtocol()
    {
        var json = """
            {"status":"ok","nodes":[{"path":"0/1","depth":1,"name":"Save","description":"Save document","role":"push button","accessibleId":"save","states":["focused"],"relations":[],"actions":["click"],"bounds":{"x":10,"y":20,"width":30,"height":40},"widgetKey":"n2"}],"errors":[],"truncated":false}
            """;
        var result = JsonSerializer.Deserialize<AccessibleTree>(json, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        Require(result.Nodes[0].WidgetKey == "n2" && result.Nodes[0].Bounds?.Width == 30 && result.Nodes[0].States.Contains("focused"), "Native metadata was lost in transport.");
    }

    public static void FocusProtocol()
    {
        var result = JsonSerializer.Deserialize<FocusMeasurement>("""{"status":"unknown","key":null,"reason":"No distinct focus target."}""", new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        Require(result.Status == "unknown" && !result.MeetsAreaReference, "Unknown focus measurement became successful.");
    }
}

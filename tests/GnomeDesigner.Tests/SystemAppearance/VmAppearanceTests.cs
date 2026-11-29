using System.Text.Json;
using GnomeDesigner.Core;

namespace GnomeDesigner.Tests;

internal static class VmAppearanceTests
{
    private static void Require(bool value, string message)
    {
        if (!value) throw new InvalidOperationException(message);
    }

    public static void LetterboxAndInput()
    {
        var viewport = VmViewport.Fit(1000, 1000, 800, 400);
        Require(viewport.Y == 250 && viewport.Height == 500, "Fit ignored letterboxing.");
        Require(viewport.Point(500, 100) == null, "Letterbox accepted pointer.");
        Require(viewport.Point(500, 500) == (400d, 200d), "Image point did not map.");
        Require(viewport.Absolute(0, 250) == (0, 0), "Origin mapping failed.");
        Require(viewport.Absolute(999.99, 749.99) == (32767, 32767), "End mapping failed.");
        Require(VmViewport.Fit(0, 0, 1, 1).Absolute(0, 0) == null, "Empty viewport accepted pointer.");
    }

    public static void SceneSelection()
    {
        using var json = JsonDocument.Parse("""
            {"protocol":1,"mode":"gdm","timestamp":100,"monitors":1,"width":800,"height":600,"root":{
            "name":"stage","type":"Stage","x":0,"y":0,"width":800,"height":600,"visible":true,"mapped":true,"children":[
              {"type":"Button","classes":"login-button","pseudo":"hover","x":100,"y":100,"width":90,"height":40,"visible":true,"mapped":true,"children":[]},
              {"type":"Button","classes":"hidden","x":100,"y":100,"width":90,"height":40,"visible":false,"mapped":true,"children":[]}]}}
            """);
        var scene = VmScene.Parse(json.RootElement);
        var hit = scene.Hit(150, 120);
        Require(hit?.Key == "stage/0" && hit.Selectors().Contains(".login-button:hover"), "Styled visible actor not selected.");
        Require(scene.Hit(900, 600) == null, "Out-of-stage selection accepted.");
        Require(scene.Hit(300, 300)?.Key == "stage", "Stage fallback lost.");
    }

    public static void AssetSuggestions()
    {
        var paths = VmAssetReferences.Find("a {background-image:url('resource:///org/test/icon.svg');} b { background-image: url(resource:///org/test/icon.svg); } c { background-image:url(https://example.com/image.png); } d { background-image:url(resource:///org/test/file.css); }");
        Require(paths.SequenceEqual(new[] { "/org/test/icon.svg" }), "Asset references were not restricted and deduplicated.");
    }
}

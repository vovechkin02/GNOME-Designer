namespace GnomeDesigner.Core;

/// <summary>Versioned upstream control identities and visual-only fixtures.</summary>
public sealed record MajorisControlProfile(string Name, NativeControl Control, string Fixture, string[] ExpectedTypes);

/// <summary>Built-in opt-in profiles; selection does not install or execute application logic.</summary>
public static class MajorisControlProfiles
{
    public static MajorisControlProfile[] Create() =>
    [
        new("Majoris ImageKit", new("ImageKitGtk", "2.0", ["ImageView"]), "image.ui", ["ImageKitView"]),
        new("Majoris Media", new("MediaKitGtk", "1.0", ["MediaView", "MediaControls"]), "media.ui", ["MediaKitView", "MediaKitControls"]),
        new("Majoris Toolbar", new("MajorisUi", "0", ["Toolbar", "ToolbarGroup"], 4, "toolbar-abi"), "toolbar.ui", ["MajorisUiToolbar", "MajorisUiToolbarGroup"])
    ];
}

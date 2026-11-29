namespace GnomeDesigner.Core;

/// <summary>Owns a single duplex renderer connection, independently of its launch mechanism.</summary>
internal interface IRendererConnection : IDisposable
{
    bool HasExited { get; }
    TextReader Output { get; }
    TextWriter Input { get; }
}

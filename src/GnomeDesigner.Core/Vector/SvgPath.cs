namespace GnomeDesigner.Core;

/// <summary>Absolute SVG path segment; shorthand curves are expanded without changing geometry.</summary>
public sealed record SvgSegment(char Kind, SvgPoint End, SvgPoint Control1 = default, SvgPoint Control2 = default,
    double RadiusX = 0, double RadiusY = 0, double Rotation = 0, bool LargeArc = false, bool Sweep = false);

/// <summary>Parses and edits SVG path commands without flattening Bezier curves or elliptical arcs.</summary>
public sealed class SvgPath
{
    public List<SvgSegment> Segments { get; } = [];

    public static SvgPath Parse(string text)
    {
        var result = new SvgPath();
        var i = 0;
        var command = '\0';
        var current = new SvgPoint();
        var start = current;
        double Number() => SvgNumbers.Read(text, ref i);
        bool Flag()
        {
            SvgNumbers.Skip(text, ref i);
            if (i >= text.Length || text[i] is not ('0' or '1')) throw new FormatException("Expected SVG arc flag.");
            return text[i++] == '1';
        }
        SvgPoint Point(bool relative)
        {
            var point = new SvgPoint(Number(), Number());
            return relative ? current + point : point;
        }
        while (true)
        {
            SvgNumbers.Skip(text, ref i);
            if (i == text.Length) break;
            if (char.IsAsciiLetter(text[i])) command = text[i++];
            else if (command == '\0') throw new FormatException($"Expected path command at {i}.");
            var relative = char.IsLower(command);
            var kind = char.ToUpperInvariant(command);
            if (result.Segments.Count == 0 && kind != 'M') throw new FormatException("A path must begin with moveto.");
            var previous = result.Segments.LastOrDefault();
            SvgSegment segment;
            switch (kind)
            {
                case 'M':
                    start = Point(relative);
                    segment = new('M', start);
                    command = relative ? 'l' : 'L';
                    break;
                case 'L': segment = new('L', Point(relative)); break;
                case 'H': segment = new('L', new(Number() + (relative ? current.X : 0), current.Y)); break;
                case 'V': segment = new('L', new(current.X, Number() + (relative ? current.Y : 0))); break;
                case 'C':
                    var c1 = Point(relative); var c2 = Point(relative);
                    segment = new('C', Point(relative), c1, c2);
                    break;
                case 'S':
                    var reflected = previous?.Kind == 'C' ? current * 2 - previous.Control2 : current;
                    var control = Point(relative);
                    segment = new('C', Point(relative), reflected, control);
                    break;
                case 'Q':
                    var q = Point(relative);
                    segment = new('Q', Point(relative), q);
                    break;
                case 'T':
                    segment = new('Q', Point(relative), previous?.Kind == 'Q' ? current * 2 - previous.Control1 : current);
                    break;
                case 'A':
                    var rx = Number(); var ry = Number(); var rotation = Number(); var large = Flag(); var sweep = Flag();
                    segment = new('A', Point(relative), RadiusX: Math.Abs(rx), RadiusY: Math.Abs(ry), Rotation: rotation, LargeArc: large, Sweep: sweep);
                    break;
                case 'Z': segment = new('Z', start); command = '\0'; break;
                default: throw new FormatException($"Unsupported path command {command}.");
            }
            result.Segments.Add(segment);
            current = segment.End;
        }
        return result;
    }

    public string Serialize()
    {
        static string P(SvgPoint p) => $"{SvgNumbers.Format(p.X)} {SvgNumbers.Format(p.Y)}";
        return string.Join(" ", Segments.Select(s => s.Kind switch
        {
            'Z' => "Z",
            'C' => $"C {P(s.Control1)} {P(s.Control2)} {P(s.End)}",
            'Q' => $"Q {P(s.Control1)} {P(s.End)}",
            'A' => $"A {SvgNumbers.Format(s.RadiusX)} {SvgNumbers.Format(s.RadiusY)} {SvgNumbers.Format(s.Rotation)} {(s.LargeArc ? 1 : 0)} {(s.Sweep ? 1 : 0)} {P(s.End)}",
            _ => $"{s.Kind} {P(s.End)}"
        }));
    }

    public SvgPoint StartOf(int index) => index == 0 ? default : Segments[index - 1].End;

    public void MoveHandle(int index, int handle, SvgPoint point)
    {
        var segment = Segments[index];
        if (segment.Kind == 'Z') throw new InvalidOperationException("Select the subpath's opening node instead.");
        if (handle == 1 && segment.Kind is 'C' or 'Q') Segments[index] = segment with { Control1 = point };
        else if (handle == 2 && segment.Kind == 'C') Segments[index] = segment with { Control2 = point };
        else if (handle == 0)
        {
            var delta = point - segment.End;
            // Move the adjacent handles with their anchor; independent handle drags remain possible.
            Segments[index] = segment with { End = point, Control2 = segment.Kind == 'C' ? segment.Control2 + delta : segment.Control2 };
            if (index + 1 < Segments.Count && Segments[index + 1].Kind is 'C' or 'Q')
            {
                var next = Segments[index + 1];
                Segments[index + 1] = next with { Control1 = next.Control1 + delta };
            }
            if (segment.Kind == 'M')
                for (var n = index + 1; n < Segments.Count && Segments[n].Kind != 'M'; n++)
                    if (Segments[n].Kind == 'Z') Segments[n] = Segments[n] with { End = point };
        }
        else throw new InvalidOperationException("Invalid path handle.");
    }

    public void Split(int index, double t = .5)
    {
        if (index <= 0 || t <= 0 || t >= 1) throw new ArgumentOutOfRangeException(nameof(index));
        var s = Segments[index];
        var a = StartOf(index);
        SvgSegment first, second;
        switch (s.Kind)
        {
            case 'L': case 'Z':
                first = new('L', SvgPoint.Lerp(a, s.End, t)); second = s; break;
            case 'Q':
                var q0 = SvgPoint.Lerp(a, s.Control1, t); var q1 = SvgPoint.Lerp(s.Control1, s.End, t);
                first = new('Q', SvgPoint.Lerp(q0, q1, t), q0); second = s with { Control1 = q1 }; break;
            case 'C':
                var b0 = SvgPoint.Lerp(a, s.Control1, t); var b1 = SvgPoint.Lerp(s.Control1, s.Control2, t); var b2 = SvgPoint.Lerp(s.Control2, s.End, t);
                var c0 = SvgPoint.Lerp(b0, b1, t); var c1 = SvgPoint.Lerp(b1, b2, t);
                first = new('C', SvgPoint.Lerp(c0, c1, t), b0, c0); second = s with { Control1 = c1, Control2 = b2 }; break;
            case 'A':
                if (a == s.End) throw new InvalidOperationException("An omitted, zero-length arc cannot be split.");
                if (SvgArc.TryCreate(a, s) is { } arc)
                {
                    first = s with { End = arc.At(t), RadiusX = arc.Rx, RadiusY = arc.Ry, LargeArc = Math.Abs(arc.Delta * t) > Math.PI };
                    second = s with { RadiusX = arc.Rx, RadiusY = arc.Ry, LargeArc = Math.Abs(arc.Delta * (1 - t)) > Math.PI };
                }
                else { first = new('L', SvgPoint.Lerp(a, s.End, t)); second = new('L', s.End); }
                break;
            default: throw new InvalidOperationException("A moveto cannot be split.");
        }
        Segments[index] = second;
        Segments.Insert(index, first);
    }

    /// <summary>Extends the current open subpath without rewriting previous segment geometry.</summary>
    public void Append(string kind, SvgPoint endpoint)
    {
        if (Segments.Count == 0 || Segments[^1].Kind == 'Z') throw new InvalidOperationException("Select a path with an open subpath.");
        var start = Segments[^1].End;
        var delta = endpoint - start;
        var normal = new SvgPoint(-delta.Y, delta.X) * .25;
        var segment = kind switch
        {
            "line" => new SvgSegment('L', endpoint),
            "cubic" => new SvgSegment('C', endpoint, SvgPoint.Lerp(start, endpoint, 1.0 / 3) + normal, SvgPoint.Lerp(start, endpoint, 2.0 / 3) - normal),
            "quadratic" => new SvgSegment('Q', endpoint, SvgPoint.Lerp(start, endpoint, .5) + normal),
            "arc" => new SvgSegment('A', endpoint, RadiusX: Math.Max(Math.Abs(delta.X) / 2, 1), RadiusY: Math.Max(Math.Abs(delta.Y) / 2, 1), Sweep: true),
            _ => throw new ArgumentException("Unknown path extension.")
        };
        Segments.Add(segment);
    }

    public void CloseSubpath()
    {
        if (Segments.Count == 0 || Segments[^1].Kind is 'M' or 'Z') throw new InvalidOperationException("Select a nonempty open subpath.");
        var start = Segments.Last(s => s.Kind == 'M').End;
        Segments.Add(new('Z', start));
    }

    public void OpenSubpath()
    {
        if (Segments.Count == 0 || Segments[^1].Kind != 'Z') throw new InvalidOperationException("The last subpath is not closed.");
        Segments.RemoveAt(Segments.Count - 1);
    }

    public void RemoveNode(int index)
    {
        if (index <= 0 || index >= Segments.Count || Segments[index].Kind is 'M' or 'Z') throw new InvalidOperationException("Cannot remove a subpath boundary.");
        Segments.RemoveAt(index);
    }
}

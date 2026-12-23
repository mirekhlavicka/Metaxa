using System.Buffers.Binary;
using System.Globalization;
using System.Text;

namespace Metaxa.Meshing.Sdf;

/// <summary>
/// PLY files (Stanford polygon format): ASCII, binary little endian and binary big endian. Read are the vertices' x, y, z
/// and the faces' vertex_indices (or vertex_index); all other properties and elements (normals, colours, edges, ...) are
/// skipped. Faces with more than 3 corners are split into triangles. As for STL, vertices with identical coordinates are
/// merged (exporters repeat them along texture and normal seams, which would leave the mesh open there); vertices no
/// face uses are dropped (they would count in the bounding box). Everything wrong is a <see cref="FormatException"/>.
/// </summary>
public static class Ply
{
    private enum Scalar { Int8, UInt8, Int16, UInt16, Int32, UInt32, Float32, Float64 }

    /// <summary>A property; a list has the type of its count too.</summary>
    private sealed record Property(string Name, Scalar Type, Scalar? Count);

    private sealed record Element(string Name, int Count, List<Property> Properties);

    /// <summary>A PLY file starts with a line "ply".</summary>
    public static bool IsPly(ReadOnlySpan<byte> data)
        => data.Length > 3 && data[..3].SequenceEqual("ply"u8) && data[3] is (byte)'\n' or (byte)'\r' or (byte)' ';

    public static TriangleMesh Read(byte[] data)
    {
        var (elements, reader) = ReadHeader(data);
        double[]? xyz = null;
        TriangleMeshBuilder? builder = null;
        foreach (var element in elements)
        {
            if (element.Properties.Count == 0) continue;
            if (element.Count > data.Length) throw new FormatException($"The PLY file is too short for {element.Count} of \"{element.Name}\".");
            if (element.Name == "vertex") xyz = ReadVertices(reader, element);
            else if (element.Name == "face")
                builder = ReadFaces(reader, element, xyz ?? throw new FormatException("The PLY file has its faces before its vertices."));
            else
                for (int i = 0; i < element.Count; i++)
                    foreach (var p in element.Properties) reader.Skip(p);
        }
        if (xyz is null) throw new FormatException("The PLY file has no vertices.");
        if (builder is null || builder.TriangleCount == 0) throw new FormatException("The PLY file has no faces (a point cloud?).");
        return builder.ToMesh();
    }

    private static double[] ReadVertices(Reader reader, Element element)
    {
        var axis = element.Properties.Select(p => p.Count is null ? p.Name switch { "x" => 0, "y" => 1, "z" => 2, _ => -1 } : -1).ToArray();
        if (axis.Count(a => a >= 0) != 3 || !axis.Contains(0) || !axis.Contains(1) || !axis.Contains(2))
            throw new FormatException("The vertices of the PLY file have no x, y, z.");
        var xyz = new double[3L * element.Count];
        for (int i = 0; i < element.Count; i++)
            for (int k = 0; k < axis.Length; k++)
            {
                if (axis[k] >= 0) xyz[3 * i + axis[k]] = reader.Next(element.Properties[k].Type);
                else reader.Skip(element.Properties[k]);
            }
        return xyz;
    }

    private static TriangleMeshBuilder ReadFaces(Reader reader, Element element, double[] xyz)
    {
        int list = element.Properties.FindIndex(p => p.Count is not null && p.Name is "vertex_indices" or "vertex_index");
        if (list < 0 || element.Properties[list].Count is not { } countType)
            throw new FormatException("The faces of the PLY file have no list vertex_indices.");
        var indexType = element.Properties[list].Type;
        var builder = new TriangleMeshBuilder(element.Count);
        var merged = new int[xyz.Length / 3];               // the vertex in the result; -1 = not used so far
        Array.Fill(merged, -1);
        var face = new List<int>();
        for (int i = 0; i < element.Count; i++)
            for (int k = 0; k < element.Properties.Count; k++)
            {
                if (k != list) { reader.Skip(element.Properties[k]); continue; }
                face.Clear();
                int n = reader.ListLength(countType);
                for (int j = 0; j < n; j++)
                {
                    double index = reader.Next(indexType);
                    if (!(index >= 0 && index < merged.Length)) throw new FormatException($"Face {i} of the PLY file uses a vertex that does not exist.");
                    int v = (int)index;
                    if (merged[v] < 0) merged[v] = builder.Vertex(xyz[3 * v], xyz[3 * v + 1], xyz[3 * v + 2]);
                    face.Add(merged[v]);
                }
                AddPolygon(builder, face);
            }
        return builder;
    }

    /// <summary>
    /// Splits a polygon into the triangles around one of its corners: the first one from which no triangle is folded over
    /// (against the polygon's normal), else the best. Right for convex polygons and all plane quadrilaterals.
    /// </summary>
    private static void AddPolygon(TriangleMeshBuilder builder, List<int> face)
    {
        int n = face.Count, apex = 0;
        if (n > 3)
        {
            // the area vector of the polygon (twice)
            var (x0, y0, z0) = builder.Point(face[0]);
            double nx = 0, ny = 0, nz = 0;
            for (int i = 1; i + 1 < n; i++) { var c = Cross(0, i, i + 1); nx += c.X; ny += c.Y; nz += c.Z; }
            double best = double.NegativeInfinity;
            for (int a = 0; a < n && best < 0; a++)
            {
                double worst = double.PositiveInfinity;
                for (int i = 1; i + 1 < n; i++)
                {
                    var c = Cross(a, (a + i) % n, (a + i + 1) % n);
                    worst = Math.Min(worst, c.X * nx + c.Y * ny + c.Z * nz);
                }
                if (worst > best) (best, apex) = (worst, a);
            }
        }
        for (int i = 1; i + 1 < n; i++) builder.Triangle(face[apex], face[(apex + i) % n], face[(apex + i + 1) % n]);

        (double X, double Y, double Z) Cross(int a, int b, int c)
        {
            var (p, q, r) = (builder.Point(face[a]), builder.Point(face[b]), builder.Point(face[c]));
            double ux = q.X - p.X, uy = q.Y - p.Y, uz = q.Z - p.Z, vx = r.X - p.X, vy = r.Y - p.Y, vz = r.Z - p.Z;
            return (uy * vz - uz * vy, uz * vx - ux * vz, ux * vy - uy * vx);
        }
    }

    // ------------------------------------------------------------------ header

    private static (List<Element> Elements, Reader Reader) ReadHeader(byte[] data)
    {
        if (!IsPly(data)) throw new FormatException("Not a PLY file.");
        var elements = new List<Element>();
        string? format = null;
        int pos = 0;
        while (true)
        {
            int end = pos;
            while (end < data.Length && data[end] is not ((byte)'\n' or (byte)'\r')) end++;
            if (end == data.Length) throw new FormatException("The PLY header has no end_header.");
            string line = Encoding.ASCII.GetString(data, pos, end - pos);
            // "\r\n" is one line end; after a single "\r" a "\n" can only be data if the file uses "\r" alone, which nobody writes
            pos = data[end] == '\r' && end + 1 < data.Length && data[end + 1] == '\n' ? end + 2 : end + 1;

            var w = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (w.Length == 0) continue;
            switch (w[0])
            {
                case "ply" or "comment" or "obj_info":
                    break;
                case "format" when w.Length >= 2:
                    format = w[1];
                    break;
                case "element" when w.Length == 3 && int.TryParse(w[2], NumberStyles.None, CultureInfo.InvariantCulture, out int count):
                    elements.Add(new Element(w[1], count, []));
                    break;
                case "property" when w.Length == 3 && elements.Count > 0:
                    elements[^1].Properties.Add(new Property(w[2], Type(w[1]), null));
                    break;
                case "property" when w.Length == 5 && w[1] == "list" && elements.Count > 0:
                    elements[^1].Properties.Add(new Property(w[4], Type(w[3]), Type(w[2])));
                    break;
                case "end_header":
                    return (elements, format switch
                    {
                        "ascii" => new Reader(data, pos, ascii: true, bigEndian: false),
                        "binary_little_endian" => new Reader(data, pos, ascii: false, bigEndian: false),
                        "binary_big_endian" => new Reader(data, pos, ascii: false, bigEndian: true),
                        _ => throw new FormatException($"Unknown PLY format \"{format}\"."),
                    });
                default:
                    throw new FormatException($"Bad line in the PLY header: {(line.Length > 80 ? line[..80] : line)}");
            }
        }
    }

    private static Scalar Type(string name) => name switch
    {
        "char" or "int8" => Scalar.Int8,
        "uchar" or "uint8" => Scalar.UInt8,
        "short" or "int16" => Scalar.Int16,
        "ushort" or "uint16" => Scalar.UInt16,
        "int" or "int32" => Scalar.Int32,
        "uint" or "uint32" => Scalar.UInt32,
        "float" or "float32" => Scalar.Float32,
        "double" or "float64" => Scalar.Float64,
        _ => throw new FormatException($"Unknown type \"{name}\" in the PLY header."),
    };

    // ------------------------------------------------------------------ data

    /// <summary>Reads the numbers after the header one by one.</summary>
    private sealed class Reader(byte[] data, int start, bool ascii, bool bigEndian)
    {
        private int _pos = start;

        public double Next(Scalar type)
        {
            if (ascii)
            {
                var token = Token();
                return double.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out double value) ? value
                    : throw new FormatException($"Bad number in the PLY file: {Encoding.ASCII.GetString(token[..Math.Min(token.Length, 40)])}");
            }
            var b = Take(Size(type));
            return type switch
            {
                Scalar.Int8 => (sbyte)b[0],
                Scalar.UInt8 => b[0],
                Scalar.Int16 => bigEndian ? BinaryPrimitives.ReadInt16BigEndian(b) : BinaryPrimitives.ReadInt16LittleEndian(b),
                Scalar.UInt16 => bigEndian ? BinaryPrimitives.ReadUInt16BigEndian(b) : BinaryPrimitives.ReadUInt16LittleEndian(b),
                Scalar.Int32 => bigEndian ? BinaryPrimitives.ReadInt32BigEndian(b) : BinaryPrimitives.ReadInt32LittleEndian(b),
                Scalar.UInt32 => bigEndian ? BinaryPrimitives.ReadUInt32BigEndian(b) : BinaryPrimitives.ReadUInt32LittleEndian(b),
                Scalar.Float32 => bigEndian ? BinaryPrimitives.ReadSingleBigEndian(b) : BinaryPrimitives.ReadSingleLittleEndian(b),
                _ => bigEndian ? BinaryPrimitives.ReadDoubleBigEndian(b) : BinaryPrimitives.ReadDoubleLittleEndian(b),
            };
        }

        public int ListLength(Scalar type)
        {
            double n = Next(type);
            return n >= 0 && n <= data.Length - _pos ? (int)n : throw new FormatException("Bad list length in the PLY file, or the file is too short.");
        }

        public void Skip(Property p)
        {
            int n = p.Count is { } count ? ListLength(count) : 1;
            for (int i = 0; i < n; i++)
            {
                if (ascii) Token();
                else Take(Size(p.Type));
            }
        }

        private static int Size(Scalar type) => type switch
        {
            Scalar.Int8 or Scalar.UInt8 => 1,
            Scalar.Int16 or Scalar.UInt16 => 2,
            Scalar.Float64 => 8,
            _ => 4,
        };

        private ReadOnlySpan<byte> Take(int bytes)
        {
            if (data.Length - _pos < bytes) throw new FormatException("The PLY file ends too early.");
            _pos += bytes;
            return data.AsSpan(_pos - bytes, bytes);
        }

        private ReadOnlySpan<byte> Token()
        {
            while (_pos < data.Length && data[_pos] <= ' ') _pos++;
            int from = _pos;
            while (_pos < data.Length && data[_pos] > ' ') _pos++;
            return _pos > from ? data.AsSpan(from, _pos - from) : throw new FormatException("The PLY file ends too early.");
        }
    }
}

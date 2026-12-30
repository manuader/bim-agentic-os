using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using Bim.Core;

namespace Bim.Gltf;

// P8-73: BIM-IR Project -> binary STL, for Rhino, Blender, slicers and 3D printing without any of them installed. The
// triangles are exactly the glTF exporter's (GltfExporter.Triangles: same validation, same refusals with GltfExportException
// codes, same float32 positions in the same frame), so an STL, an OBJ and a glTF of one project have equal triangles and
// triangle counts. Metres, Y-up like the glTF and the OBJ (BIM (x, y, z) -> (x, z, -y)). Layout (little-endian):
//   - 80-byte header: the ASCII text Header(project) ("bim-agentic-os.stl/1 <project id D> r<revision>"), padded with
//     spaces (0x20) to 80 bytes; it never starts with "solid", so no reader takes it for ASCII STL;
//   - uint32 triangle count;
//   - per triangle, meshed elements in element order and each element's triangles in index order: float32 normal
//     (FacetNormal of the three vertices, right-hand rule on the winding a -> b -> c), three float32 vertices x y z, uint16
//     attribute byte count 0.
// Deterministic: no timestamps, no culture, no floating-point state beyond IEEE double arithmetic.
// P8-74: Export(project, zUp: true) writes BIM-native Z-up instead (Rhino and 3D-printing convention): each glTF-frame
// float32 vertex (x', y', z') becomes (x', -z', y') = BIM (x, y, z), exact in float32, with -0 written as +0; the normal is
// FacetNormal of those vertices. The rotation is proper, so winding and outward orientation are kept. Header, count and
// layout are unchanged; Export(project) is byte-identical to before.
public static class StlExporter
{
    public const string Schema = "bim-agentic-os.stl/1";
    public const int HeaderBytes = 80;
    public const int TriangleBytes = 50;

    public sealed record Result(byte[] Bytes, int Groups, int Triangles);

    // The header text before padding; at most 21 + 36 + 2 + 11 = 70 ASCII characters.
    public static string Header(Project project) =>
        Schema + " " + project.Id.ToString("D") + " r" + project.Revision.ToString(CultureInfo.InvariantCulture);

    public static Result Export(Project project) => Export(project, zUp: false);

    public static Result Export(Project project, bool zUp)
    {
        var meshes = GltfExporter.Triangles(project);
        if (zUp) meshes = meshes.Select(m => (m.Element, ZUp(m.Positions), m.Indices)).ToList();
        var triangles = meshes.Sum(m => m.Indices.Length / 3);
        var bytes = new byte[HeaderBytes + 4 + (long)triangles * TriangleBytes];
        var header = Encoding.ASCII.GetBytes(Header(project));
        bytes.AsSpan(0, HeaderBytes).Fill((byte)' ');
        header.CopyTo(bytes, 0);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(HeaderBytes), (uint)triangles);
        var at = HeaderBytes + 4;
        foreach (var (_, positions, indices) in meshes)
        {
            for (var t = 0; t < indices.Length; t += 3)
            {
                int a = (int)indices[t] * 3, b = (int)indices[t + 1] * 3, c = (int)indices[t + 2] * 3;
                var (nx, ny, nz) = FacetNormal(positions[a], positions[a + 1], positions[a + 2], positions[b], positions[b + 1], positions[b + 2],
                    positions[c], positions[c + 1], positions[c + 2]);
                at = Put(bytes, at, nx); at = Put(bytes, at, ny); at = Put(bytes, at, nz);
                foreach (var v in new[] { a, b, c })
                {
                    at = Put(bytes, at, positions[v]); at = Put(bytes, at, positions[v + 1]); at = Put(bytes, at, positions[v + 2]);
                }
                BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(at), 0);
                at += 2;
            }
        }
        return new Result(bytes, meshes.Count, triangles);
    }

    // Unit normal of the triangle a -> b -> c: (b - a) x (c - a) in double from the float32 vertices, divided by its length,
    // then rounded to float32. A degenerate triangle (zero or non-finite cross-product length) gets the zero vector. Negative
    // zero components are written as +0.
    public static (float X, float Y, float Z) FacetNormal(float ax, float ay, float az, float bx, float by, float bz, float cx, float cy, float cz)
    {
        double ux = (double)bx - ax, uy = (double)by - ay, uz = (double)bz - az;
        double vx = (double)cx - ax, vy = (double)cy - ay, vz = (double)cz - az;
        double x = uy * vz - uz * vy, y = uz * vx - ux * vz, z = ux * vy - uy * vx;
        var length = Math.Sqrt(x * x + y * y + z * z);
        if (!(length > 0) || double.IsInfinity(length)) return (0f, 0f, 0f);
        return (Clean((float)(x / length)), Clean((float)(y / length)), Clean((float)(z / length)));
    }

    static float Clean(float value) => value == 0f ? 0f : value;

    // glTF Y-up float32 positions (x', y', z') -> BIM Z-up (x', -z', y'), with -0 written as +0.
    internal static float[] ZUp(float[] positions)
    {
        var result = new float[positions.Length];
        for (var v = 0; v + 2 < positions.Length; v += 3)
        {
            result[v] = Clean(positions[v]);
            result[v + 1] = Clean(-positions[v + 2]);
            result[v + 2] = Clean(positions[v + 1]);
        }
        return result;
    }

    static int Put(byte[] bytes, int at, float value)
    {
        BinaryPrimitives.WriteSingleLittleEndian(bytes.AsSpan(at), value);
        return at + 4;
    }
}

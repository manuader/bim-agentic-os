using System.Globalization;
using System.Text;
using Bim.Core;

namespace Bim.Gltf;

// P8-72: BIM-IR Project -> Wavefront OBJ text, for Blender and Rhino without either installed. The triangles are exactly
// the glTF exporter's (GltfExporter.Triangles: same validation, same refusals with GltfExportException codes, same float32
// positions), so an OBJ and a glTF of one project have equal vertex and triangle counts. Metres, Y-up like the glTF
// (BIM (x, y, z) -> (x, z, -y)), which is the OBJ import default of Blender. Layout: two comment lines, then per meshed
// element in element order one `o` and one `g` line named "<kind>_<id>", its `v x y z` lines and its `f a b c` lines
// (1-based indices into the file's whole vertex list). Deterministic: invariant culture, fixed number text, "\n" only,
// UTF-8 without BOM, no timestamps.
// P8-74: Export(project, zUp: true) writes BIM-native Z-up instead (Rhino convention): each vertex is the glTF-frame
// (x', y', z') as (x', -z', y') = BIM (x, y, z), and the second comment line ends "; units m; up Z (BIM x, y, z)"; every
// other line (o, g, f, counts) is the default's. A proper rotation, so face winding is kept. Export(project) is
// byte-identical to before.
public static class ObjExporter
{
    public const string Schema = "bim-agentic-os.obj/1";

    public sealed record Result(byte[] Bytes, int Groups, int Vertices, int Faces);

    public static Result Export(Project project) => Export(project, zUp: false);

    public static Result Export(Project project, bool zUp)
    {
        var meshes = GltfExporter.Triangles(project);
        if (zUp) meshes = meshes.Select(m => (m.Element, StlExporter.ZUp(m.Positions), m.Indices)).ToList();
        var text = new StringBuilder();
        text.Append("# ").Append(Schema).Append(' ').Append(GltfExporter.Generator).Append('\n');
        text.Append("# project ").Append(project.Id.ToString("D")).Append(" revision ").Append(project.Revision.ToString(CultureInfo.InvariantCulture))
            .Append(zUp ? "; units m; up Z (BIM x, y, z)\n" : "; units m; up Y (BIM x, y, z -> x, z, -y)\n");
        int vertices = 0, faces = 0;
        foreach (var (element, positions, indices) in meshes)
        {
            var name = element.Kind + "_" + element.Id.ToString("D");
            text.Append("o ").Append(name).Append('\n').Append("g ").Append(name).Append('\n');
            for (var v = 0; v < positions.Length; v += 3)
                text.Append("v ").Append(N(positions[v])).Append(' ').Append(N(positions[v + 1])).Append(' ').Append(N(positions[v + 2])).Append('\n');
            for (var f = 0; f < indices.Length; f += 3)
                text.Append("f ").Append(I(vertices + indices[f] + 1)).Append(' ').Append(I(vertices + indices[f + 1] + 1)).Append(' ').Append(I(vertices + indices[f + 2] + 1)).Append('\n');
            vertices += positions.Length / 3;
            faces += indices.Length / 3;
        }
        return new Result(new UTF8Encoding(false).GetBytes(text.ToString()), meshes.Count, vertices, faces);
    }

    static string I(long value) => value.ToString(CultureInfo.InvariantCulture);

    // Fixed-point text of the float32 value, at most 9 decimals (sub-nanometre; every coordinate is within +/-1e4 m), no
    // exponent, and zero always "0" (never "-0").
    static string N(float value)
    {
        var text = ((double)value).ToString("0.#########", CultureInfo.InvariantCulture);
        return text == "-0" ? "0" : text;
    }
}

#nullable enable
using System.Security.Cryptography;
using System.Text.Json;
using Bim.Core;
using Bim.Gltf;

namespace Bim.Cli;

// P8-72 `export-obj project.json output.obj [--z-up]` (P8-74 --z-up: BIM-native Z-up, see ObjExporter): BIM-IR (bounded input, BoundedInput) to a new Wavefront OBJ text file
// (adapters/gltf/Bim.Gltf/ObjExporter.cs, the glTF exporter's triangles). The output path follows export-gltf's rules
// (GltfExportCommand.OutputProblem) with the one extension .obj, and the file is created exclusively (GltfExporter.WriteNew).
// Every refusal prints one {"status":"failed","code"[,"detail"]} envelope, exits 1 and writes nothing.
internal static class ObjExportCommand
{
    public const string Usage = "usage: export-obj project.json output.obj [--z-up]";

    public static void Run(string[] args)
    {
        // P8-74: an optional --z-up, only as the last argument and only once; paths may not be flag-shaped ("--...").
        var zUp = args.Length == 4 && args[3] == "--z-up";
        if ((args.Length != 3 && !zUp) || args[1].StartsWith("--", StringComparison.Ordinal) || args[2].StartsWith("--", StringComparison.Ordinal)) throw new ArgumentException(Usage);
        // Output is checked before the input is read, so a bad path costs no parse.
        if (GltfExportCommand.OutputProblem(args[2], [".obj"], out _) is string refused) { Fail(refused, null); return; }
        var text = BoundedInput.ReadText(args[1]);
        Project? project;
        try { project = JsonSerializer.Deserialize<Project>(text); }
        catch (JsonException) { Fail("bim_ir_json_invalid", null); return; }
        // A lone surrogate escape ("\ud800") is valid JSON but not text; if reading it throws InvalidOperationException, the same refusal.
        catch (InvalidOperationException) { Fail("bim_ir_json_invalid", null); return; }
        ObjExporter.Result obj;
        try { obj = ObjExporter.Export(project!, zUp); }
        catch (GltfExportException e) { Fail(e.Code, e.Detail); return; }
        try { GltfExporter.WriteNew(obj.Bytes, args[2]); }
        catch (GltfExportException e) { Fail(e.Code, null); return; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Fail("output_io_error", e.GetType().Name); return; }
        // P8-74: "up":"z" is appended only for --z-up, so the default line is unchanged.
        Console.WriteLine(zUp
            ? JsonSerializer.Serialize(new
            {
                status = "succeeded",
                format = "obj",
                output = args[2],
                bytes = obj.Bytes.LongLength,
                sha256 = Convert.ToHexString(SHA256.HashData(obj.Bytes)),
                elements = project!.Elements.Length,
                groups = obj.Groups,
                vertices = obj.Vertices,
                faces = obj.Faces,
                up = "z",
            })
            : JsonSerializer.Serialize(new
            {
                status = "succeeded",
                format = "obj",
                output = args[2],
                bytes = obj.Bytes.LongLength,
                sha256 = Convert.ToHexString(SHA256.HashData(obj.Bytes)),
                elements = project!.Elements.Length,
                groups = obj.Groups,
                vertices = obj.Vertices,
                faces = obj.Faces,
            }));
    }

    static void Fail(string code, string? detail)
    {
        Console.WriteLine(detail is null ? JsonSerializer.Serialize(new { status = "failed", code }) : JsonSerializer.Serialize(new { status = "failed", code, detail }));
        Environment.ExitCode = 1;
    }
}

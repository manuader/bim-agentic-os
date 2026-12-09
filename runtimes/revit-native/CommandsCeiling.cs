using Bim.Core;
using System.Globalization;
using System.Text;
using System.Text.Json;
namespace Bim.Revit;

// query.ceiling_types and ceiling.create (P9-10) readback checks and readback JSON, in millimetres. Autodesk-free on
// purpose: tests/revit-commands source-links this file. CommandsExecutorCeiling.cs reads the Revit facts.

// Family: the system family ("Basic Ceiling", "Compound Ceiling"); WidthMm: the layer structure's thickness, null for a
// type without one.
public sealed record CeilingTypeRow(string Family, string Name, string UniqueId, double? WidthMm);
// Nullable values are parameters that could not be read.
public sealed record ObservedCeiling(string UniqueId, string LevelUid, string TypeUid, double? AreaMm2, double? HeightOffsetMm);

public static class CommandReadbackCeiling
{
    static string F(double value) => value.ToString("R", CultureInfo.InvariantCulture);

    // Null when the readback matches, else a plain-English mismatch; the executor then rolls the group back.
    public static string? Ceiling(string levelUid, string typeUid, CeilingCreateArgs args, ObservedCeiling observed)
    {
        if (observed.LevelUid != levelUid) return "ceiling level is " + observed.LevelUid + ", expected " + levelUid;
        if (observed.TypeUid != typeUid) return "ceiling type is " + observed.TypeUid + ", expected " + typeUid;
        if (observed.HeightOffsetMm is not { } offset || !CommandGeometry.Near(offset, args.HeightOffset.Millimetres))
            return "ceiling height offset is " + (observed.HeightOffsetMm is { } o ? F(o) : "unreadable") + " mm, expected " + F(args.HeightOffset.Millimetres);
        var expected = CommandGeometry.PolygonAreaMm2(args.Boundary);
        if (observed.AreaMm2 is not { } area || !(Math.Abs(area - expected) <= 1 + 1e-9 * expected))
            return "ceiling area is " + (observed.AreaMm2 is { } a ? F(a) : "unreadable") + " mm2, expected " + F(expected);
        return null;
    }

    static string Json(Action<Utf8JsonWriter> write)
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer)) write(writer);
        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    static void Number(Utf8JsonWriter writer, string name, double? value)
    {
        if (value is { } number && double.IsFinite(number)) writer.WriteNumber(name, number); else writer.WriteNull(name);
    }

    // "reference" is the "Family: Type" text ceiling.create accepts as type.
    public static string CeilingTypesJson(IEnumerable<CeilingTypeRow> rows) => Json(writer =>
    {
        writer.WriteStartObject();
        writer.WriteStartArray("ceiling_types");
        foreach (var row in rows.OrderBy(row => row.Family, StringComparer.Ordinal).ThenBy(row => row.Name, StringComparer.Ordinal).ThenBy(row => row.UniqueId, StringComparer.Ordinal))
        {
            writer.WriteStartObject();
            writer.WriteString("family", row.Family);
            writer.WriteString("name", row.Name);
            writer.WriteString("reference", CommandReferences.Qualified(row.Family, row.Name));
            writer.WriteString("unique_id", row.UniqueId);
            Number(writer, "width_mm", row.WidthMm);
            writer.WriteEndObject();
        }
        writer.WriteEndArray();
        writer.WriteEndObject();
    });

    public static string CeilingJson(ObservedCeiling ceiling) => Json(writer =>
    {
        writer.WriteStartObject();
        writer.WriteStartObject("ceiling");
        writer.WriteString("unique_id", ceiling.UniqueId);
        writer.WriteString("level_unique_id", ceiling.LevelUid);
        writer.WriteString("type_unique_id", ceiling.TypeUid);
        Number(writer, "area_mm2", ceiling.AreaMm2);
        Number(writer, "height_offset_mm", ceiling.HeightOffsetMm);
        writer.WriteEndObject();
        writer.WriteEndObject();
    });
}

using Bim.Core;
using System.Globalization;
using System.Text;
using System.Text.Json;
namespace Bim.Revit;

// foundation.create_slab (P9-82) executor decisions, readback check and readback JSON. Autodesk-free on purpose:
// tests/revit-commands source-links this file. CommandsExecutorFoundationSlab.cs reads the Revit facts (the floor
// types and their IsFoundationSlab flag, the created slab) and calls Floor.Create.

// What the add-in reads back from the created slab. IsFoundationSlab: its FloorType's flag; AreaMm2: HOST_AREA_COMPUTED;
// HeightOffsetMm: FLOOR_HEIGHTABOVELEVEL_PARAM; null when Revit gives no value.
public sealed record ObservedFoundationSlab(string UniqueId, string LevelUid, string TypeUid, string? TypeName, bool? IsFoundationSlab, double? AreaMm2, double? HeightOffsetMm);

public static class CommandRulesFoundationSlab
{
    // The type to use: slabs are the document's foundation slab types, floors its other floor types. Without a reference,
    // the first foundation slab type by name (ordinal, then UniqueId); none at all is foundation_slab_type_missing. A
    // reference naming only an ordinary floor type is type_not_foundation_slab; one naming nothing is reference_not_found
    // with the foundation slab types listed. Returns the index into slabs. Always before any write.
    public static int PickType(string? reference, IReadOnlyList<CommandCandidate> slabs, IReadOnlyList<CommandCandidate> floors, string field = "args.type")
    {
        if (reference is not null && CommandReferences.Count(reference, slabs) == 0 && CommandReferences.Count(reference, floors) > 0)
            throw new RevitCommandException(RevitFoundationSlabCodes.TypeNotFoundationSlab, field, "'" + reference + "' is a floor type, not a foundation slab type; " + Available(slabs));
        if (slabs.Count == 0)
            throw new RevitCommandException(RevitFoundationSlabCodes.TypeMissing, field, "this document has no foundation slab type (a floor type whose Foundation Slab flag is set); nothing was changed; load or duplicate one (Structure > Foundation: Slab) and run again");
        if (reference is null)
        {
            var first = 0;
            for (var i = 1; i < slabs.Count; i++)
            {
                var order = string.CompareOrdinal(slabs[i].Name, slabs[first].Name);
                if (order < 0 || (order == 0 && string.CompareOrdinal(slabs[i].UniqueId, slabs[first].UniqueId) < 0)) first = i;
            }
            return first;
        }
        if (CommandReferences.Count(reference, slabs) == 0)
            throw new RevitCommandException(RevitCommandCodes.ReferenceNotFound, field, "no foundation slab type " + (RevitCommandProtocol.IsUniqueId(reference) ? "with UniqueId " : "named ") + reference + "; " + Available(slabs));
        return CommandReferences.Resolve(reference, slabs, field, "foundation slab type");
    }

    static string Available(IReadOnlyList<CommandCandidate> slabs) => slabs.Count == 0
        ? "the document has no foundation slab type"
        : "foundation slab types: " + string.Join(", ", slabs.Select(slab => slab.Name).OrderBy(name => name, StringComparer.Ordinal).Take(20));
}

// Returns null when the readback matches, else a plain-English mismatch; the executor then rolls the whole transaction
// group back and answers transaction_failed with that text.
public static class CommandReadbackFoundationSlab
{
    public static string? Slab(string levelUid, string typeUid, double expectedAreaMm2, double? expectedOffsetMm, ObservedFoundationSlab observed)
    {
        if (observed.LevelUid != levelUid) return "foundation slab level is " + observed.LevelUid + ", expected " + levelUid;
        if (observed.TypeUid != typeUid) return "foundation slab type is " + observed.TypeUid + ", expected " + typeUid;
        if (observed.IsFoundationSlab != true) return "the slab's type " + (observed.TypeName ?? observed.TypeUid) + " is " + (observed.IsFoundationSlab is null ? "not readable as" : "not") + " a foundation slab type";
        if (observed.AreaMm2 is not { } area || !(Math.Abs(area - expectedAreaMm2) <= 1 + 1e-9 * expectedAreaMm2))
            return "foundation slab area is " + (observed.AreaMm2 is { } a ? F(a) : "unreadable") + " mm2, expected " + F(expectedAreaMm2);
        if (expectedOffsetMm is { } offset && (observed.HeightOffsetMm is not { } actual || !(Math.Abs(actual - offset) <= RevitFoundationSlabRules.OffsetToleranceMm)))
            return "foundation slab height offset is " + (observed.HeightOffsetMm is { } h ? F(h) : "unreadable") + " mm, expected " + F(offset);
        return null;
    }

    static string F(double value) => value.ToString("0.###", CultureInfo.InvariantCulture);

    // ---- Readback JSON (snake_case, millimetres) ----

    public static string SlabJson(ObservedFoundationSlab observed)
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteStartObject("foundation_slab");
            writer.WriteString("unique_id", observed.UniqueId);
            writer.WriteString("level_unique_id", observed.LevelUid);
            writer.WriteString("type_unique_id", observed.TypeUid);
            if (observed.TypeName is null) writer.WriteNull("type_name"); else writer.WriteString("type_name", observed.TypeName);
            if (observed.IsFoundationSlab is { } isSlab) writer.WriteBoolean("is_foundation_slab", isSlab); else writer.WriteNull("is_foundation_slab");
            if (observed.AreaMm2 is { } area) writer.WriteNumber("area_mm2", area); else writer.WriteNull("area_mm2");
            if (observed.HeightOffsetMm is { } offset) writer.WriteNumber("height_offset_mm", offset); else writer.WriteNull("height_offset_mm");
            writer.WriteEndObject();
            writer.WriteEndObject();
        }
        return Encoding.UTF8.GetString(buffer.ToArray());
    }
}

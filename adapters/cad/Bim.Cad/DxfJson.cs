using System.Text;
using System.Text.Json;
namespace Bim.Cad;

// Canonical JSON for the drawing model (dxf_model_version 1) and wall pairs: compact, fixed member order, layers and
// blocks in model order (sorted by name), entities in file order, numbers as shortest round-trip invariant doubles
// (-0 as 0, non-finite as null). The same model serializes to the same bytes whatever the current culture. Optional
// members appear only when set: an insert's columns/rows/column_spacing/row_spacing for a MINSERT array and an
// unsupported entry's reason; without them the output is the same as before they existed. P6-97: an ellipse is kind
// "ellipse" with center, major_axis, ratio, start_param and end_param (radians). P6-98: a spline is kind "spline" with
// degree, closed, periodic, knots, control_points and, only when present, weights and fit_points. P6-114: a hatch is kind
// "hatch" with pattern, solid, associative, style, pattern_type, elevation, extrusion, seed_points and loops (flags,
// source_boundaries, edges: type line/bulge/arc, source edge type, start, end, and bulge or center, axis_u, axis_v,
// start_param, end_param). P6-115: a point is kind "point" with location, elevation, thickness and extrusion; a SOLID or
// TRACE is kind "solid" or "trace" with corners (four, file order), loop (drawing order 1-2-4-3, or three points for a
// triangle), closed (always true), elevation, thickness and extrusion. P6-116: a DIMENSION is kind "dimension" with block,
// style (null when absent), dimension_type (group 70 as read), dimension_kind (linear, aligned, angular, diameter,
// radius, angular3p, ordinate or unknown), defpoint, text_midpoint (null when absent), defpoint2/defpoint3/defpoint4
// (13, 14, 15) and defpoint5 (16), measurement and text_override only when present, rotation_deg, elevation and extrusion.
// P6-117: clone_point (12) after defpoint5, and horizontal_direction_deg (51), text_rotation_deg (53), leader_length (40),
// line_spacing_factor (41), attachment_point (71) and line_spacing_style (72) after rotation_deg, each only when present.
public static class DxfJson
{
    public const int ModelVersion = 1;

    public static string Serialize(DxfDrawing drawing)
    {
        ArgumentNullException.ThrowIfNull(drawing);
        return Write(writer =>
        {
            writer.WriteStartObject();
            writer.WriteNumber("dxf_model_version", ModelVersion);
            writer.WriteString("source", drawing.SourceFile);
            if (drawing.InsUnits is { } code) writer.WriteNumber("insunits", code); else writer.WriteNull("insunits");
            writer.WriteString("units", drawing.Units.ToString().ToLowerInvariant());
            Number(writer, "metres_per_unit", drawing.MetresPerUnit);
            writer.WriteStartArray("layers");
            foreach (var layer in drawing.Layers)
            {
                writer.WriteStartObject();
                writer.WriteString("name", layer.Name);
                writer.WriteNumber("color", layer.Color);
                writer.WriteString("linetype", layer.LineType);
                writer.WriteBoolean("frozen", layer.Frozen);
                writer.WriteBoolean("off", layer.Off);
                writer.WriteBoolean("declared", layer.Declared);
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
            writer.WriteStartArray("blocks");
            foreach (var block in drawing.Blocks)
            {
                writer.WriteStartObject();
                writer.WriteString("name", block.Name);
                Point(writer, "base", block.BasePoint);
                writer.WriteString("handle", block.Handle);
                writer.WriteNumber("line", block.Line);
                writer.WriteStartArray("entities");
                foreach (var entity in block.Entities) Entity(writer, entity);
                writer.WriteEndArray();
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
            writer.WriteStartArray("entities");
            foreach (var entity in drawing.Entities) Entity(writer, entity);
            writer.WriteEndArray();
            writer.WriteStartArray("unsupported");
            foreach (var provenance in drawing.Unsupported)
            {
                writer.WriteStartObject();
                Provenance(writer, provenance);
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
            writer.WriteStartArray("warnings");
            foreach (var warning in drawing.Warnings)
            {
                writer.WriteStartObject();
                writer.WriteString("code", warning.Code);
                writer.WriteNumber("line", warning.Line);
                writer.WriteString("message", warning.Message);
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
            writer.WriteEndObject();
        });
    }

    public static string Serialize(IReadOnlyList<WallPair> pairs)
    {
        ArgumentNullException.ThrowIfNull(pairs);
        return Write(writer =>
        {
            writer.WriteStartArray();
            foreach (var pair in pairs)
            {
                writer.WriteStartObject();
                Side(writer, "a", pair.A);
                Side(writer, "b", pair.B);
                Number(writer, "thickness", pair.Thickness);
                Number(writer, "overlap", pair.Overlap);
                Number(writer, "angle_deviation_deg", pair.AngleDeviationDegrees);
                Number(writer, "confidence", pair.Confidence);
                Point(writer, "centerline_start", pair.CenterlineStart);
                Point(writer, "centerline_end", pair.CenterlineEnd);
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
        });
    }

    private static string Write(Action<Utf8JsonWriter> body)
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer)) body(writer);
        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    private static void Side(Utf8JsonWriter writer, string name, WallSide side)
    {
        writer.WriteStartObject(name);
        Provenance(writer, side.Source);
        if (side.SegmentIndex is { } index) writer.WriteNumber("segment", index); else writer.WriteNull("segment");
        Point(writer, "start", side.Start);
        Point(writer, "end", side.End);
        writer.WriteEndObject();
    }

    private static void Provenance(Utf8JsonWriter writer, DxfProvenance p)
    {
        writer.WriteString("type", p.EntityType);
        writer.WriteString("handle", p.Handle);
        writer.WriteString("layer", p.Layer);
        writer.WriteNumber("line", p.Line);
        writer.WriteBoolean("paper_space", p.PaperSpace);
        writer.WriteBoolean("invisible", p.Invisible);
        writer.WriteStartArray("insert_path");
        foreach (var handle in p.InsertPath) writer.WriteStringValue(handle);
        writer.WriteEndArray();
        if (p.Reason is { } reason) writer.WriteString("reason", reason);
    }

    private static void Entity(Utf8JsonWriter writer, DxfEntity entity)
    {
        writer.WriteStartObject();
        Provenance(writer, entity.Provenance);
        switch (entity)
        {
            case DxfLine line:
                writer.WriteString("kind", "line");
                Point(writer, "start", line.Start);
                Point(writer, "end", line.End);
                break;
            case DxfArc arc:
                writer.WriteString("kind", "arc");
                Point(writer, "center", arc.Center);
                Number(writer, "radius", arc.Radius);
                Number(writer, "start_angle_deg", arc.StartAngleDegrees);
                Number(writer, "end_angle_deg", arc.EndAngleDegrees);
                break;
            case DxfCircle circle:
                writer.WriteString("kind", "circle");
                Point(writer, "center", circle.Center);
                Number(writer, "radius", circle.Radius);
                break;
            case DxfEllipse ellipse:
                // P6-97: parameters in radians; equal parameters (both 0) mean the full ellipse.
                writer.WriteString("kind", "ellipse");
                Point(writer, "center", ellipse.Center);
                Point(writer, "major_axis", ellipse.MajorAxis);
                Number(writer, "ratio", ellipse.Ratio);
                Number(writer, "start_param", ellipse.StartParameter);
                Number(writer, "end_param", ellipse.EndParameter);
                break;
            case DxfSpline spline:
                writer.WriteString("kind", "spline");
                writer.WriteNumber("degree", spline.Degree);
                writer.WriteBoolean("closed", spline.Closed);
                writer.WriteBoolean("periodic", spline.Periodic);
                Numbers(writer, "knots", spline.Knots);
                Points(writer, "control_points", spline.ControlPoints);
                if (spline.Weights.Count > 0) Numbers(writer, "weights", spline.Weights);
                if (spline.FitPoints.Count > 0) Points(writer, "fit_points", spline.FitPoints);
                break;
            case DxfHatch hatch:
                writer.WriteString("kind", "hatch");
                writer.WriteString("pattern", hatch.PatternName);
                writer.WriteBoolean("solid", hatch.Solid);
                writer.WriteBoolean("associative", hatch.Associative);
                writer.WriteNumber("style", hatch.Style);
                writer.WriteNumber("pattern_type", hatch.PatternType);
                Number(writer, "elevation", hatch.Elevation);
                writer.WriteStartArray("extrusion");
                Value(writer, hatch.ExtrusionX);
                Value(writer, hatch.ExtrusionY);
                Value(writer, hatch.ExtrusionZ);
                writer.WriteEndArray();
                writer.WriteNumber("seed_points", hatch.SeedPointCount);
                writer.WriteStartArray("loops");
                foreach (var loop in hatch.Loops)
                {
                    writer.WriteStartObject();
                    writer.WriteNumber("flags", loop.Flags);
                    writer.WriteNumber("source_boundaries", loop.SourceBoundaryCount);
                    writer.WriteStartArray("edges");
                    foreach (var edge in loop.Edges)
                    {
                        writer.WriteStartObject();
                        writer.WriteString("type", edge.Kind switch { DxfHatchEdgeKind.Line => "line", DxfHatchEdgeKind.Bulge => "bulge", _ => "arc" });
                        writer.WriteNumber("source", edge.SourceType);
                        Point(writer, "start", edge.Start);
                        Point(writer, "end", edge.End);
                        if (edge.Kind == DxfHatchEdgeKind.Bulge) Number(writer, "bulge", edge.Bulge);
                        if (edge.Kind == DxfHatchEdgeKind.Arc)
                        {
                            Point(writer, "center", edge.Center);
                            Point(writer, "axis_u", edge.AxisU);
                            Point(writer, "axis_v", edge.AxisV);
                            Number(writer, "start_param", edge.StartParameter);
                            Number(writer, "end_param", edge.EndParameter);
                        }
                        writer.WriteEndObject();
                    }
                    writer.WriteEndArray();
                    writer.WriteEndObject();
                }
                writer.WriteEndArray();
                break;
            case DxfPoint point:
                writer.WriteString("kind", "point");
                Point(writer, "location", point.Location);
                Number(writer, "elevation", point.Elevation);
                Number(writer, "thickness", point.Thickness);
                if (point.AngleDegrees is { } angle) Number(writer, "angle_deg", angle);
                Extrusion(writer, point.ExtrusionX, point.ExtrusionY, point.ExtrusionZ);
                break;
            case DxfSolid solid:
                writer.WriteString("kind", solid.IsTrace ? "trace" : "solid");
                Points(writer, "corners", solid.Corners);
                Points(writer, "loop", solid.Loop);
                writer.WriteBoolean("closed", true);
                Number(writer, "elevation", solid.Elevation);
                Number(writer, "thickness", solid.Thickness);
                Extrusion(writer, solid.ExtrusionX, solid.ExtrusionY, solid.ExtrusionZ);
                break;
            case DxfDimension dimension:
                writer.WriteString("kind", "dimension");
                writer.WriteString("block", dimension.BlockName);
                writer.WriteString("style", dimension.Style);
                writer.WriteNumber("dimension_type", dimension.DimensionType);
                writer.WriteString("dimension_kind", DimensionKind(dimension.Kind));
                Point(writer, "defpoint", dimension.DefinitionPoint);
                if (dimension.TextMidpoint is { } midpoint) Point(writer, "text_midpoint", midpoint); else writer.WriteNull("text_midpoint");
                if (dimension.DefinitionPoint2 is { } p2) Point(writer, "defpoint2", p2);
                if (dimension.DefinitionPoint3 is { } p3) Point(writer, "defpoint3", p3);
                if (dimension.DefinitionPoint4 is { } p4) Point(writer, "defpoint4", p4);
                if (dimension.ArcPoint is { } p5) Point(writer, "defpoint5", p5);
                if (dimension.ClonePoint is { } clone) Point(writer, "clone_point", clone);
                if (dimension.Measurement is { } measurement) Number(writer, "measurement", measurement);
                if (dimension.TextOverride is { } textOverride) writer.WriteString("text_override", textOverride);
                Number(writer, "rotation_deg", dimension.RotationDegrees);
                if (dimension.HorizontalDirectionDegrees is { } horizontal) Number(writer, "horizontal_direction_deg", horizontal);
                if (dimension.TextRotationDegrees is { } textRotation) Number(writer, "text_rotation_deg", textRotation);
                if (dimension.LeaderLength is { } leader) Number(writer, "leader_length", leader);
                if (dimension.LineSpacingFactor is { } factor) Number(writer, "line_spacing_factor", factor);
                if (dimension.AttachmentPoint is { } attachment) writer.WriteNumber("attachment_point", attachment);
                if (dimension.LineSpacingStyle is { } spacing) writer.WriteNumber("line_spacing_style", spacing);
                Number(writer, "elevation", dimension.Elevation);
                Extrusion(writer, dimension.ExtrusionX, dimension.ExtrusionY, dimension.ExtrusionZ);
                break;
            case DxfPolyline polyline:
                writer.WriteString("kind", "polyline");
                writer.WriteBoolean("closed", polyline.Closed);
                writer.WriteStartArray("vertices");
                foreach (var vertex in polyline.Vertices)
                {
                    writer.WriteStartArray();
                    Value(writer, vertex.Point.X);
                    Value(writer, vertex.Point.Y);
                    Value(writer, vertex.Bulge);
                    writer.WriteEndArray();
                }
                writer.WriteEndArray();
                break;
            case DxfText text:
                writer.WriteString("kind", text.IsMText ? "mtext" : "text");
                Point(writer, "insertion", text.Insertion);
                Number(writer, "height", text.Height);
                Number(writer, "rotation_deg", text.RotationDegrees);
                writer.WriteString("value", text.Value);
                writer.WriteString("plain_text", text.PlainText);
                break;
            case DxfInsert insert:
                writer.WriteString("kind", "insert");
                writer.WriteString("block", insert.BlockName);
                Point(writer, "insertion", insert.Insertion);
                Number(writer, "scale_x", insert.ScaleX);
                Number(writer, "scale_y", insert.ScaleY);
                Number(writer, "rotation_deg", insert.RotationDegrees);
                if (insert.IsArray)
                {
                    writer.WriteNumber("columns", insert.Columns);
                    writer.WriteNumber("rows", insert.Rows);
                    Number(writer, "column_spacing", insert.ColumnSpacing);
                    Number(writer, "row_spacing", insert.RowSpacing);
                }
                writer.WriteStartArray("attributes");
                foreach (var attribute in insert.Attributes) Entity(writer, attribute);
                writer.WriteEndArray();
                break;
            case DxfAttribute attribute:
                writer.WriteString("kind", attribute.IsDefinition ? "attdef" : "attrib");
                writer.WriteString("tag", attribute.Tag);
                Point(writer, "insertion", attribute.Insertion);
                Number(writer, "height", attribute.Height);
                Number(writer, "rotation_deg", attribute.RotationDegrees);
                writer.WriteString("value", attribute.Value);
                writer.WriteString("plain_text", attribute.PlainText);
                writer.WriteNumber("flags", attribute.Flags);
                if (attribute.Prompt is { } prompt) writer.WriteString("prompt", prompt);
                writer.WriteString("insert_handle", attribute.InsertHandle);
                break;
            default:
                writer.WriteString("kind", "other");
                break;
        }
        writer.WriteEndObject();
    }

    private static string DimensionKind(DxfDimensionKind kind) => kind switch
    {
        DxfDimensionKind.Linear => "linear",
        DxfDimensionKind.Aligned => "aligned",
        DxfDimensionKind.Angular => "angular",
        DxfDimensionKind.Diameter => "diameter",
        DxfDimensionKind.Radius => "radius",
        DxfDimensionKind.Angular3Point => "angular3p",
        DxfDimensionKind.Ordinate => "ordinate",
        _ => "unknown",
    };

    private static void Point(Utf8JsonWriter writer, string name, Point2 point)
    {
        writer.WriteStartArray(name);
        Value(writer, point.X);
        Value(writer, point.Y);
        writer.WriteEndArray();
    }

    private static void Extrusion(Utf8JsonWriter writer, double x, double y, double z)
    {
        writer.WriteStartArray("extrusion");
        Value(writer, x);
        Value(writer, y);
        Value(writer, z);
        writer.WriteEndArray();
    }

    private static void Numbers(Utf8JsonWriter writer, string name, IReadOnlyList<double> values)
    {
        writer.WriteStartArray(name);
        foreach (var value in values) Value(writer, value);
        writer.WriteEndArray();
    }

    private static void Points(Utf8JsonWriter writer, string name, IReadOnlyList<Point2> points)
    {
        writer.WriteStartArray(name);
        foreach (var point in points)
        {
            writer.WriteStartArray();
            Value(writer, point.X);
            Value(writer, point.Y);
            writer.WriteEndArray();
        }
        writer.WriteEndArray();
    }

    private static void Number(Utf8JsonWriter writer, string name, double? value)
    {
        writer.WritePropertyName(name);
        if (value is { } v) Value(writer, v); else writer.WriteNullValue();
    }

    private static void Value(Utf8JsonWriter writer, double value)
    {
        if (!double.IsFinite(value)) writer.WriteNullValue();
        else writer.WriteNumberValue(value == 0 ? 0.0 : value);
    }
}

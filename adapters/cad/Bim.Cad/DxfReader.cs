using System.Globalization;
using System.Text;
namespace Bim.Cad;

// Reader for ASCII DXF written with the BCL only: the file is split into lines (LF, CRLF or CR), read as
// (group code, value) pairs up to "0 EOF", grouped into sections and code-0 records, and turned into the drawing model.
// It reads $INSUNITS from HEADER, the LAYER table from TABLES, BLOCKS and ENTITIES; other sections are skipped.
// Entities with a non-default extrusion direction are placed through their OCS (OcsFrame); those left out of the
// plan by it are listed in Unsupported with a reason. A classic POLYLINE (P6-96, the only polyline of R12) is read with
// its VERTEX records up to SEQEND as the DxfPolyline an equivalent LWPOLYLINE gives. An ELLIPSE (P6-97) is read as a
// DxfEllipse, a SPLINE (P6-98) as a DxfSpline and a HATCH (P6-114) as a DxfHatch with its closed boundary loops. A POINT
// (P6-115) is read as a DxfPoint and a SOLID or TRACE as a DxfSolid. A DIMENSION (P6-116) is read as a DxfDimension (its
// *D block is read as any block, but nothing places it). MINSERT counts and spacings are kept on the DxfInsert.
// Every refusal is a DxfFormatException with a stable code; every step is linear in the input, so it never hangs.
// Text is decoded as UTF-8 (AutoCAD 2007+), falling back to Latin-1 when the bytes are not valid UTF-8.
public static class DxfReader
{
    private const string BinarySentinel = "AutoCAD Binary DXF";

    public static DxfDrawing ReadFile(string path, DxfReadOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        options ??= new DxfReadOptions();
        var info = new FileInfo(path);
        if (!info.Exists) throw new FileNotFoundException("DXF file not found", path);
        if (info.Length > options.MaxBytes) throw TooLarge(info.Length, options);
        return Parse(File.ReadAllBytes(path), Path.GetFileName(path), options);
    }

    public static DxfDrawing Parse(byte[] bytes, string sourceFile, DxfReadOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        ArgumentNullException.ThrowIfNull(sourceFile);
        options ??= new DxfReadOptions();
        if (bytes.Length > options.MaxBytes) throw TooLarge(bytes.Length, options);
        if (bytes.Length == 0) throw new DxfFormatException("empty", 0, "DXF input is empty");
        var sentinel = Encoding.ASCII.GetBytes(BinarySentinel);
        if (bytes.AsSpan().StartsWith(sentinel) || Array.IndexOf(bytes, (byte)0) >= 0)
            throw new DxfFormatException("binary-dxf", 0, "binary DXF (or binary data) is not supported; save the drawing as ASCII DXF");
        var offset = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF ? 3 : 0;
        string text;
        try { text = new UTF8Encoding(false, true).GetString(bytes, offset, bytes.Length - offset); }
        catch (DecoderFallbackException) { text = Encoding.Latin1.GetString(bytes, offset, bytes.Length - offset); }
        return ParseText(text, sourceFile);
    }

    public static DxfDrawing Parse(string text, string sourceFile, DxfReadOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(sourceFile);
        options ??= new DxfReadOptions();
        long size = Encoding.UTF8.GetByteCount(text);
        if (size > options.MaxBytes) throw TooLarge(size, options);
        if (text.Length > 0 && text[0] == '﻿') text = text[1..];
        if (text.StartsWith(BinarySentinel, StringComparison.Ordinal) || text.Contains('\0', StringComparison.Ordinal))
            throw new DxfFormatException("binary-dxf", 0, "binary DXF (or binary data) is not supported; save the drawing as ASCII DXF");
        return ParseText(text, sourceFile);
    }

    private static DxfFormatException TooLarge(long size, DxfReadOptions options) =>
        new("too-large", 0, "DXF input of " + size.ToString(CultureInfo.InvariantCulture) + " bytes exceeds the limit of " + options.MaxBytes.ToString(CultureInfo.InvariantCulture));

    private static DxfDrawing ParseText(string text, string sourceFile)
    {
        if (text.AsSpan().Trim().IsEmpty) throw new DxfFormatException("empty", 0, "DXF input is empty");
        var invalidText = DxfTextFormat.ReplaceLoneSurrogates(ref text);
        var pairs = Tokenize(text);
        var state = new ParseState(sourceFile);
        if (invalidText) state.Warn("invalid-text", 0, "lone UTF-16 surrogates in the input replaced with U+FFFD");
        var i = 0;
        var strayReported = false;
        while (true)
        {
            if (i >= pairs.Count) throw new DxfFormatException("missing-eof", pairs.Count > 0 ? pairs[^1].Line + 1 : 0, "DXF ends without 0/EOF (truncated file)");
            var pair = pairs[i];
            if (pair.Code == 0 && pair.Name == "EOF") break;
            if (pair.Code == 0 && pair.Name == "SECTION")
            {
                if (i + 1 >= pairs.Count || pairs[i + 1].Code != 2)
                    throw new DxfFormatException("malformed-structure", pair.Line, "SECTION is not followed by a group 2 section name");
                var name = pairs[i + 1].Name;
                var section = ReadSection(pairs, i + 2, pair.Line, name);
                i = section.Next;
                switch (name)
                {
                    case "HEADER": state.ReadHeader(section.Leading); break;
                    case "TABLES": state.ReadTables(section.Records); break;
                    case "BLOCKS": state.ReadBlocks(section.Records); break;
                    case "ENTITIES": state.ReadEntities(section.Records); break;
                    default: break;
                }
                continue;
            }
            if (!strayReported)
            {
                state.Warn("stray-group", pair.Line, "group outside any SECTION ignored");
                strayReported = true;
            }
            i++;
        }
        return state.Build();
    }

    // Lines are split at LF, CRLF or CR. Pairs are read until "0 EOF"; anything after it is ignored.
    private static List<DxfPair> Tokenize(string text)
    {
        var pairs = new List<DxfPair>();
        var position = 0;
        var lineNumber = 0;
        string? NextLine()
        {
            if (position >= text.Length) return null;
            var start = position;
            while (position < text.Length && text[position] != '\n' && text[position] != '\r') position++;
            var line = text[start..position];
            if (position < text.Length)
            {
                if (text[position] == '\r' && position + 1 < text.Length && text[position + 1] == '\n') position += 2;
                else position++;
            }
            lineNumber++;
            return line;
        }
        while (true)
        {
            var codeLine = NextLine();
            if (codeLine is null) break;
            var codeLineNumber = lineNumber;
            if (!int.TryParse(codeLine.AsSpan().Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var code) || code < -5 || code > 1071)
                throw new DxfFormatException("malformed-group-code", codeLineNumber, "group code line is not an integer DXF group code in -5..1071");
            var value = NextLine() ?? throw new DxfFormatException("missing-value", codeLineNumber, "group code without a value line (truncated file)");
            var pair = new DxfPair(code, value, codeLineNumber);
            pairs.Add(pair);
            if (code == 0 && pair.Name == "EOF") break;
        }
        return pairs;
    }

    private static Section ReadSection(List<DxfPair> pairs, int start, int sectionLine, string name)
    {
        var leading = new List<DxfPair>();
        var records = new List<DxfRecord>();
        DxfRecord? current = null;
        for (var i = start; i < pairs.Count; i++)
        {
            var pair = pairs[i];
            if (pair.Code == 0)
            {
                var type = pair.Name;
                if (type == "ENDSEC") return new Section(leading, records, i + 1);
                if (type == "EOF" || type == "SECTION")
                    throw new DxfFormatException("unterminated-section", pair.Line, "section " + name + " starting at line " + sectionLine.ToString(CultureInfo.InvariantCulture) + " has no ENDSEC");
                current = new DxfRecord(type, pair.Line, new List<DxfPair>());
                records.Add(current);
            }
            else if (current is null) leading.Add(pair);
            else current.Groups.Add(pair);
        }
        throw new DxfFormatException("missing-eof", pairs.Count > 0 ? pairs[^1].Line + 1 : 0, "DXF ends inside section " + name + " (truncated file)");
    }

    private sealed record Section(List<DxfPair> Leading, List<DxfRecord> Records, int Next);

    private sealed class ParseState(string sourceFile)
    {
        private readonly List<DxfWarning> warnings = new();
        private readonly List<DxfEntity> entities = new();
        private readonly List<DxfProvenance> unsupported = new();
        private readonly Dictionary<string, DxfLayer> layers = new(StringComparer.OrdinalIgnoreCase);
        private readonly SortedSet<string> usedLayers = new(StringComparer.OrdinalIgnoreCase);
        private readonly List<DxfBlock> blocks = new();
        private readonly HashSet<string> blockNames = new(StringComparer.OrdinalIgnoreCase);
        private int? insUnits;

        public void Warn(string code, int line, string message) => warnings.Add(new DxfWarning(code, line, message));

        // A modelled entity rejected for its extrusion direction or POLYLINE kind (provenance carries the reason).
        public void AddUnsupported(DxfProvenance provenance) => unsupported.Add(provenance);

        public void ReadHeader(List<DxfPair> groups)
        {
            for (var k = 0; k < groups.Count; k++)
            {
                if (groups[k].Code != 9 || groups[k].Name != "$INSUNITS") continue;
                if (k + 1 < groups.Count && groups[k + 1].Code == 70) insUnits = DxfValues.Int(groups[k + 1]);
                else Warn("header-invalid", groups[k].Line, "$INSUNITS without a group 70 value");
            }
        }

        public void ReadTables(List<DxfRecord> records)
        {
            string? table = null;
            foreach (var record in records)
            {
                switch (record.Type)
                {
                    case "TABLE": table = record.First(2)?.Name; break;
                    case "ENDTAB": table = null; break;
                    case "LAYER" when table == "LAYER": ReadLayer(record); break;
                    default: break;
                }
            }
        }

        private void ReadLayer(DxfRecord record)
        {
            var name = record.First(2)?.Value.Trim() ?? "";
            if (name.Length == 0) { Warn("layer-invalid", record.Line, "LAYER entry without a name ignored"); return; }
            var color = record.First(62) is { } c ? DxfValues.Int(c) : 7;
            var flags = record.First(70) is { } f ? DxfValues.Int(f) : 0;
            var lineType = record.First(6)?.Value.Trim() ?? "";
            if (!layers.TryAdd(name, new DxfLayer(name, color == int.MinValue ? int.MaxValue : Math.Abs(color), lineType, (flags & 1) != 0, color < 0, true)))
                Warn("duplicate-layer", record.Line, "duplicate LAYER entry " + name + " ignored");
        }

        public void ReadBlocks(List<DxfRecord> records)
        {
            BlockBuilder? current = null;
            for (var i = 0; i < records.Count; i++)
            {
                var record = records[i];
                if (record.Type == "BLOCK")
                {
                    if (current is not null) { Warn("block-unterminated", current.Line, "BLOCK " + current.Name + " has no ENDBLK"); Finish(current); }
                    var name = (record.First(2) ?? record.First(3))?.Value.Trim() ?? "";
                    var x = record.First(10) is { } bx ? DxfValues.Number(bx) : 0;
                    var y = record.First(20) is { } by ? DxfValues.Number(by) : 0;
                    current = new BlockBuilder(name, new Point2(x, y), record.First(5)?.Value.Trim(), record.Line)
                    {
                        BaseZ = record.First(30) is { } bz ? DxfValues.Number(bz) : 0,
                    };
                }
                else if (record.Type == "ENDBLK")
                {
                    if (current is null) Warn("stray-endblk", record.Line, "ENDBLK without BLOCK ignored");
                    else { Finish(current); current = null; }
                }
                else if (current is null) Warn("entity-outside-block", record.Line, record.Type + " outside BLOCK/ENDBLK ignored");
                else if (Next(records, ref i) is { } entity) current.Entities.Add(entity);
            }
            if (current is not null) { Warn("block-unterminated", current.Line, "BLOCK " + current.Name + " has no ENDBLK"); Finish(current); }
        }

        private void Finish(BlockBuilder block)
        {
            if (block.Name.Length == 0) { Warn("block-invalid", block.Line, "BLOCK without a name ignored"); return; }
            if (!blockNames.Add(block.Name)) { Warn("duplicate-block", block.Line, "duplicate BLOCK " + block.Name + " ignored"); return; }
            blocks.Add(new DxfBlock(block.Name, block.BasePoint, block.Handle, block.Line, block.Entities.ToArray()) { BaseZ = block.BaseZ });
        }

        public void ReadEntities(List<DxfRecord> records)
        {
            for (var i = 0; i < records.Count; i++)
            {
                if (Next(records, ref i) is { } entity) entities.Add(entity);
            }
        }

        // Builds records[i]; for an INSERT also the ATTRIBs and for a POLYLINE the VERTEX records that follow it up to
        // SEQEND, leaving i on the last record consumed. Every record is visited once, so malformed sequences cannot loop.
        private DxfEntity? Next(List<DxfRecord> records, ref int i)
        {
            var record = records[i];
            if (record.Type == "ATTRIB")
            {
                Warn("attrib-orphan", record.Line, "ATTRIB not following an INSERT ignored");
                return null;
            }
            if (record.Type == "VERTEX")
            {
                Warn("vertex-orphan", record.Line, "VERTEX not following a POLYLINE ignored");
                return null;
            }
            if (record.Type == "POLYLINE") return NextPolyline(records, ref i);
            if (record.Type is "ELLIPSE" or "SPLINE" or "HATCH" or "POINT" or "SOLID" or "TRACE" or "DIMENSION")
            {
                // P6-97: an ELLIPSE was skipped as unsupported before, so a group of it that is not a finite number does
                // not refuse the file: the ellipse alone is skipped with ellipse-non-finite. P6-98: so is a SPLINE, with
                // spline-non-finite. P6-114: so is a HATCH, with hatch-non-finite. P6-115: so are a POINT, a SOLID and a
                // TRACE, with point-non-finite, solid-non-finite and trace-non-finite. P6-116: so is a DIMENSION, with
                // dimension-non-finite.
                try { return Build(record); }
                catch (DxfFormatException error) when (error.Code == "bad-number")
                {
                    Warn(record.Type.ToLowerInvariant() + "-non-finite", record.Line, record.Type + " " + error.Message + "; entity skipped");
                    return null;
                }
            }
            var entity = Build(record);
            if (record.Type != "INSERT") return entity;
            var follows = record.First(66) is { } flag && DxfValues.Int(flag) == 1;
            var key = record.First(5)?.Value.Trim() is { Length: > 0 } handle ? handle : "@" + record.Line.ToString(CultureInfo.InvariantCulture);
            var attributes = new List<DxfAttribute>();
            var j = i + 1;
            for (; j < records.Count && records[j].Type == "ATTRIB"; j++)
            {
                if (Build(records[j]) is DxfAttribute attribute) attributes.Add(attribute with { InsertHandle = key, BlockName = record.First(2)?.Value.Trim() });
            }
            var any = j > i + 1;
            if (j < records.Count && records[j].Type == "SEQEND" && (follows || any)) j++;
            else if (follows) Warn("attrib-unterminated", record.Line, "INSERT attribute sequence has no SEQEND; it ends at the next entity");
            if (any && !follows) Warn("attributes-flag-missing", record.Line, "ATTRIBs follow an INSERT without the attributes-follow flag (66 = 1); attached");
            if (entity is null && attributes.Count > 0)
                Warn("attributes-dropped", record.Line, "INSERT not read; its " + attributes.Count.ToString(CultureInfo.InvariantCulture) + " ATTRIBs are dropped");
            i = j - 1;
            return entity is DxfInsert insert && attributes.Count > 0 ? insert with { Attributes = attributes.ToArray() } : entity;
        }

        // P6-96: a POLYLINE and the VERTEX records right after it. The chain ends at its SEQEND or, with a warning, at the
        // first other record, which is then read as usual. Before P6-96 these numbers were not read, so one that is not a
        // number still does not fail the file: the polyline alone is skipped as entity-invalid.
        private DxfEntity? NextPolyline(List<DxfRecord> records, ref int i)
        {
            var record = records[i];
            var j = i + 1;
            while (j < records.Count && records[j].Type == "VERTEX") j++;
            var vertices = records.GetRange(i + 1, j - i - 1);
            if (j < records.Count && records[j].Type == "SEQEND") j++;
            else Warn("polyline-unterminated", record.Line, "POLYLINE vertex sequence has no SEQEND; it ends at the next entity");
            i = j - 1;
            try { return Build(record, vertices); }
            catch (DxfFormatException error) when (error.Code == "bad-number")
            {
                Warn("entity-invalid", record.Line, "POLYLINE " + error.Message + "; entity skipped");
                return null;
            }
        }

        private DxfEntity? Build(DxfRecord record, List<DxfRecord>? vertices = null)
        {
            var layerGroup = record.First(8)?.Value.Trim();
            var layer = string.IsNullOrEmpty(layerGroup) ? "0" : layerGroup;
            var provenance = new DxfProvenance(sourceFile, record.First(5)?.Value.Trim(), layer, record.Type, record.Line)
            {
                PaperSpace = record.First(67) is { } space && DxfValues.Int(space) == 1,
                Invisible = record.First(60) is { } visibility && DxfValues.Int(visibility) == 1,
            };
            if (record.Type == "SEQEND") return null;
            usedLayers.Add(layer);
            var entity = vertices is null ? DxfEntityBuilder.Build(record, provenance, this) : DxfEntityBuilder.BuildPolyline(record, vertices, provenance, this);
            if (entity is null && !DxfEntityBuilder.IsModelled(record.Type)) unsupported.Add(provenance);
            return entity;
        }

        public DxfDrawing Build()
        {
            foreach (var name in usedLayers)
            {
                if (!layers.ContainsKey(name)) layers[name] = new DxfLayer(name, 7, "", false, false, false);
            }
            var units = DxfUnits.Unspecified;
            double? metres = null;
            if (insUnits is { } code)
            {
                if (code >= 0 && code <= 21)
                {
                    units = (DxfUnits)code;
                    metres = DxfValues.MetresPerUnit(units);
                }
                else
                {
                    units = DxfUnits.Unknown;
                    Warn("units-unknown", 0, "$INSUNITS " + code.ToString(CultureInfo.InvariantCulture) + " is not a known unit code");
                }
            }
            return new DxfDrawing(sourceFile, insUnits, units, metres,
                layers.Values.OrderBy(l => l.Name, StringComparer.Ordinal).ToArray(),
                blocks.OrderBy(b => b.Name, StringComparer.Ordinal).ToArray(),
                entities.ToArray(), unsupported.ToArray(), warnings.ToArray());
        }
    }

    private sealed class BlockBuilder(string name, Point2 basePoint, string? handle, int line)
    {
        public string Name { get; } = name;
        public Point2 BasePoint { get; } = basePoint;
        public double BaseZ { get; init; }
        public string? Handle { get; } = handle;
        public int Line { get; } = line;
        public List<DxfEntity> Entities { get; } = new();
    }

    private static class DxfEntityBuilder
    {
        public static bool IsModelled(string type) => type is "LINE" or "ARC" or "CIRCLE" or "ELLIPSE" or "SPLINE" or "HATCH" or "POINT" or "SOLID" or "TRACE" or "DIMENSION" or "LWPOLYLINE" or "POLYLINE" or "TEXT" or "MTEXT" or "INSERT" or "ATTRIB" or "ATTDEF";

        public static DxfEntity? Build(DxfRecord r, DxfProvenance p, ParseState state)
        {
            switch (r.Type)
            {
                case "LINE":
                    {
                        if (r.First(10) is not { } x1 || r.First(20) is not { } y1 || r.First(11) is not { } x2 || r.First(21) is not { } y2) return Invalid(r, state, "LINE without both end points");
                        // P6-38: LINE end points are world coordinates (no OCS); their z is kept for near +-Z inserts.
                        return new DxfLine(p, new Point2(DxfValues.Number(x1), DxfValues.Number(y1)), new Point2(DxfValues.Number(x2), DxfValues.Number(y2)))
                        {
                            StartZ = DxfValues.OptionalZ(r, 30),
                            EndZ = DxfValues.OptionalZ(r, 31),
                        };
                    }
                case "CIRCLE":
                case "ARC":
                    {
                        if (r.First(10) is not { } cx || r.First(20) is not { } cy || r.First(40) is not { } rr) return Invalid(r, state, r.Type + " without centre or radius");
                        var center = new Point2(DxfValues.Number(cx), DxfValues.Number(cy));
                        var radius = DxfValues.Number(rr);
                        if (!(radius > 0)) return Invalid(r, state, r.Type + " radius must be positive");
                        var frame = OcsFrame.Read(r);
                        if (!frame.IsHorizontal) return NotPlanar(p, state, frame);
                        var mirror = frame.Kind == OcsKind.Mirrored;
                        var centerZ = frame.ToWorld(center.X, center.Y, DxfValues.OptionalZ(r, 30)).Z;
                        center = frame.Place(center, r, 30);
                        if (r.Type == "CIRCLE") return new DxfCircle(p, center, radius) { Elevation = centerZ };
                        if (r.First(50) is not { } sa || r.First(51) is not { } ea) return Invalid(r, state, "ARC without start or end angle");
                        double start = DxfValues.Number(sa), end = DxfValues.Number(ea);
                        if (mirror) (start, end) = (180 - end, 180 - start);
                        return new DxfArc(p, center, radius, DxfValues.NormaliseDegrees(start), DxfValues.NormaliseDegrees(end)) { Elevation = centerZ };
                    }
                case "ELLIPSE":
                    return BuildEllipse(r, p, state);
                case "SPLINE":
                    return BuildSpline(r, p, state);
                case "HATCH":
                    {
                        // P6-114: boundary paths in the hatch's OCS (see DxfHatchReader); a tilted or zero extrusion is
                        // typed unsupported like other entities.
                        var frame = OcsFrame.Read(r);
                        if (!frame.IsHorizontal) return NotPlanar(p, state, frame);
                        return DxfHatchReader.Read(r, p, frame, state.Warn);
                    }
                case "POINT":
                    return BuildPoint(r, p, state);
                case "SOLID":
                case "TRACE":
                    return BuildSolid(r, p, state);
                case "DIMENSION":
                    return BuildDimension(r, p, state);
                case "LWPOLYLINE":
                    {
                        var vertices = new List<DxfVertex>();
                        double x = 0, y = 0, bulge = 0;
                        var open = false;
                        int? declared = null;
                        var flags = 0;
                        foreach (var g in r.Groups)
                        {
                            switch (g.Code)
                            {
                                case 10:
                                    if (open) vertices.Add(new DxfVertex(new Point2(x, y), bulge));
                                    x = DxfValues.Number(g); y = 0; bulge = 0; open = true;
                                    break;
                                case 20: if (open) y = DxfValues.Number(g); break;
                                case 42: if (open) bulge = DxfValues.Number(g); break;
                                case 70: flags = DxfValues.Int(g); break;
                                case 90: declared = DxfValues.Int(g); break;
                                default: break;
                            }
                        }
                        if (open) vertices.Add(new DxfVertex(new Point2(x, y), bulge));
                        if (InvalidVertices(r, vertices, state)) return null;
                        if (declared is { } count && count != vertices.Count)
                            state.Warn("vertex-count-mismatch", r.Line, "LWPOLYLINE declares " + count.ToString(CultureInfo.InvariantCulture) + " vertices but has " + vertices.Count.ToString(CultureInfo.InvariantCulture));
                        return PlanarPolyline(r, p, state, vertices, (flags & 1) != 0, 38);
                    }
                case "TEXT":
                case "MTEXT":
                    {
                        var mtext = r.Type == "MTEXT";
                        if (r.First(10) is not { } tx || r.First(20) is not { } ty) return Invalid(r, state, r.Type + " without insertion point");
                        var frame = OcsFrame.Read(r);
                        if (!frame.IsHorizontal) return NotPlanar(p, state, frame);
                        var insertion = new Point2(DxfValues.Number(tx), DxfValues.Number(ty));
                        var height = r.First(40) is { } h ? DxfValues.Number(h) : 0;
                        double rotation = 0;
                        if (r.First(50) is { } rot) rotation = DxfValues.Number(rot);
                        else if (mtext && r.First(11) is { } dx && r.First(21) is { } dy) rotation = Math.Atan2(DxfValues.Number(dy), DxfValues.Number(dx)) * 180 / Math.PI;
                        string value;
                        if (mtext)
                        {
                            var builder = new StringBuilder();
                            foreach (var g in r.Groups) if (g.Code == 3) builder.Append(g.Value);
                            builder.Append(r.First(1)?.Value ?? "");
                            value = builder.ToString();
                        }
                        else value = r.First(1)?.Value ?? "";
                        // MTEXT 10/20 is in world coordinates; TEXT is in the entity's OCS.
                        var textZ = DxfValues.OptionalZ(r, 30);
                        if (!mtext) textZ = frame.ToWorld(insertion.X, insertion.Y, textZ).Z;
                        if (!mtext)
                        {
                            insertion = frame.Place(insertion, r, 30);
                            if (frame.Kind == OcsKind.Mirrored) rotation = 180 - rotation;
                        }
                        var plain = DxfTextFormat.PlainText(value);
                        if (mtext)
                        {
                            plain = DxfTextFormat.PlainMText(value, out var invalid);
                            if (invalid) state.Warn("invalid-text", r.Line, "MTEXT \\U+ escape of a lone surrogate replaced with U+FFFD");
                        }
                        return new DxfText(p, insertion, height, DxfValues.NormaliseDegrees(rotation), value, plain, mtext) { Elevation = textZ };
                    }
                case "ATTRIB":
                case "ATTDEF":
                    {
                        var definition = r.Type == "ATTDEF";
                        var tag = r.First(2)?.Value.Trim() ?? "";
                        if (tag.Length == 0) return Invalid(r, state, r.Type + " without a tag");
                        if (r.First(10) is not { } ax || r.First(20) is not { } ay) return Invalid(r, state, r.Type + " without insertion point");
                        var frame = OcsFrame.Read(r);
                        if (!frame.IsHorizontal) return NotPlanar(p, state, frame);
                        var insertion = new Point2(DxfValues.Number(ax), DxfValues.Number(ay));
                        var horizontal = r.First(72) is { } h72 ? DxfValues.Int(h72) : 0;
                        var vertical = r.First(74) is { } v74 ? DxfValues.Int(v74) : 0;
                        var justified = false;
                        if ((horizontal is 1 or 2 or 4 || vertical != 0) && r.First(11) is { } jx && r.First(21) is { } jy)
                        {
                            insertion = new Point2(DxfValues.Number(jx), DxfValues.Number(jy));
                            justified = true;
                        }
                        var height = r.First(40) is { } ah ? DxfValues.Number(ah) : 0;
                        var rotation = r.First(50) is { } ar ? DxfValues.Number(ar) : 0;
                        var flags = r.First(70) is { } af ? DxfValues.Int(af) : 0;
                        var value = r.First(1)?.Value ?? "";
                        // P6-40: the group 11 point of a justified ATTRIB/ATTDEF takes its z from group 31 (like ezdxf's
                        // align_point), both for its world z and for placing it through a near +-Z OCS of its own.
                        // P6-42: in a near +-Z OCS that z moves XY, so group 31 (and group 30, which the unjustified
                        // reading refuses through the same OCS) must be finite numbers, like every z group placed there
                        // (bad-number otherwise). Under an exact +-Z OCS the z only feeds Elevation and, like the other
                        // P6-38 z groups, a non-finite value reads as 0.
                        double attributeZ;
                        if (justified && !frame.Exact)
                        {
                            if (r.First(30) is { } az) _ = DxfValues.Number(az);
                            var world = frame.ToWorld(insertion.X, insertion.Y, r.First(31) is { } aw ? DxfValues.Number(aw) : 0);
                            attributeZ = world.Z;
                            insertion = new Point2(world.X, world.Y);
                        }
                        else
                        {
                            attributeZ = frame.ToWorld(insertion.X, insertion.Y, DxfValues.OptionalZ(r, justified ? 31 : 30)).Z;
                            insertion = frame.Place(insertion, r, 30);
                        }
                        if (frame.Kind == OcsKind.Mirrored) rotation = 180 - rotation;
                        string plain;
                        // A multi-line attribute (embedded MTEXT after group 101) keeps MTEXT codes in its value.
                        if (r.First(101) is not null)
                        {
                            plain = DxfTextFormat.PlainMText(value, out var invalid);
                            if (invalid) state.Warn("invalid-text", r.Line, "MTEXT \\U+ escape of a lone surrogate replaced with U+FFFD");
                        }
                        else plain = DxfTextFormat.PlainText(value);
                        var provenance = (flags & 1) != 0 ? p with { Invisible = true } : p;
                        return new DxfAttribute(provenance, tag, insertion, height, DxfValues.NormaliseDegrees(rotation), value, plain, definition)
                        {
                            Prompt = definition ? r.First(3)?.Value ?? "" : null,
                            Flags = flags,
                            Elevation = attributeZ,
                        };
                    }
                case "INSERT":
                    {
                        var name = r.First(2)?.Value.Trim() ?? "";
                        if (name.Length == 0) return Invalid(r, state, "INSERT without a block name");
                        var insertion = new Point2(r.First(10) is { } ix ? DxfValues.Number(ix) : 0, r.First(20) is { } iy ? DxfValues.Number(iy) : 0);
                        var sx = r.First(41) is { } gx ? DxfValues.Number(gx) : 1;
                        var sy = r.First(42) is { } gy ? DxfValues.Number(gy) : 1;
                        var rotation = r.First(50) is { } gr ? DxfValues.Number(gr) : 0;
                        // P6-38: a zero Z scale (group 43) is refused like a zero X or Y scale; a negative one is kept
                        // (a mirror in z, like a negative 41/42).
                        var sz = r.First(43) is { } gz ? DxfValues.Number(gz) : 1;
                        if (sx == 0 || sy == 0 || sz == 0) return Invalid(r, state, "INSERT with a zero scale factor");
                        // MINSERT: column/row counts 70/71 (absent or 0 mean 1; negative is read as 1 with a warning) and
                        // spacings 44/45.
                        var columns = r.First(70) is { } gc ? DxfValues.Int(gc) : 1;
                        var rows = r.First(71) is { } gw ? DxfValues.Int(gw) : 1;
                        if (columns < 0 || rows < 0)
                            state.Warn("minsert-invalid", r.Line, "INSERT with a negative column or row count; read as 1");
                        columns = Math.Max(columns, 1);
                        rows = Math.Max(rows, 1);
                        var columnSpacing = r.First(44) is { } gs ? DxfValues.Number(gs) : 0;
                        var rowSpacing = r.First(45) is { } gt ? DxfValues.Number(gt) : 0;
                        var frame = OcsFrame.Read(r);
                        if (!frame.IsHorizontal) return NotPlanar(p, state, frame);
                        // P6-34: the insertion's world height and the normal's horizontal part, for nested inserts.
                        var height = frame.ToWorld(insertion.X, insertion.Y, r.First(30) is { } gh ? DxfValues.Number(gh) : 0).Z;
                        insertion = frame.Place(insertion, r, 30);
                        if (frame.Kind == OcsKind.Mirrored) { rotation = -rotation; sx = -sx; columnSpacing = -columnSpacing; }
                        return new DxfInsert(p, name, insertion, sx, sy, DxfValues.NormaliseDegrees(rotation))
                        {
                            Columns = columns,
                            Rows = rows,
                            ColumnSpacing = columnSpacing,
                            RowSpacing = rowSpacing,
                            Elevation = height,
                            ZAxisXY = frame.Exact ? default : new Point2(frame.Normal.X, frame.Normal.Y),
                            ZAxisZ = frame.Normal.Z,
                            ScaleZ = sz,
                        };
                    }
                default:
                    return null;
            }
        }

        // True, with the entity-invalid warning, when an LWPOLYLINE or 2D POLYLINE has too few vertices or an absurd bulge.
        private static bool InvalidVertices(DxfRecord r, List<DxfVertex> vertices, ParseState state)
        {
            if (vertices.Count < 2) Invalid(r, state, r.Type + " needs at least two vertices");
            else if (vertices.Any(v => Math.Abs(v.Bulge) > DxfGeometry.MaxBulge)) Invalid(r, state, r.Type + " bulge magnitude above " + DxfGeometry.MaxBulge.ToString(CultureInfo.InvariantCulture));
            else return false;
            return true;
        }

        // An LWPOLYLINE or 2D POLYLINE from its OCS vertices; elevationCode is the group of r with its OCS elevation.
        private static DxfEntity? PlanarPolyline(DxfRecord r, DxfProvenance p, ParseState state, List<DxfVertex> vertices, bool closed, int elevationCode)
        {
            var frame = OcsFrame.Read(r);
            // P6-36: the plane's world height, used only under an enclosing near +-Z insert.
            var planeZ = frame.IsHorizontal ? frame.ToWorld(0, 0, r.First(elevationCode) is { } pz ? DxfValues.Number(pz) : 0).Z : 0;
            if (frame.Kind == OcsKind.Mirrored) vertices = vertices.Select(v => new DxfVertex(frame.Place(v.Point, r, elevationCode), -v.Bulge)).ToList();
            else if (frame.Kind == OcsKind.World && !frame.Exact) vertices = vertices.Select(v => new DxfVertex(frame.Place(v.Point, r, elevationCode), v.Bulge)).ToList();
            else if (frame.Kind == OcsKind.Tilted)
            {
                // Straight segments in a tilted plane stay a plan polyline only when every vertex lands at the
                // same world height (the polyline runs along the plane's horizontal direction).
                if (vertices.Any(v => v.Bulge != 0)) return NotPlanar(p, state, frame);
                var elevation = r.First(elevationCode) is { } el ? DxfValues.Number(el) : 0;
                var world = vertices.Select(v => frame.ToWorld(v.Point.X, v.Point.Y, elevation)).ToArray();
                if (!Level(world)) return NotPlanar(p, state, frame);
                vertices = world.Select(w => new DxfVertex(new Point2(w.X, w.Y), 0)).ToList();
                planeZ = world[0].Z;
            }
            else if (frame.Kind == OcsKind.Invalid) return NotPlanar(p, state, frame);
            return new DxfPolyline(p, vertices.ToArray(), closed) { Elevation = planeZ };
        }

        // Whether world points share one height, within OcsFrame.Tolerance of their size.
        private static bool Level(OcsVector[] world)
        {
            var size = Math.Max(1, world.Max(w => Math.Max(Math.Abs(w.X), Math.Max(Math.Abs(w.Y), Math.Abs(w.Z)))));
            return world.All(w => Math.Abs(w.Z - world[0].Z) <= OcsFrame.Tolerance * size);
        }

        // P6-96: a classic POLYLINE from its VERTEX records. Group 70 of the POLYLINE: 1 closed, 2 curve-fit, 4 spline-fit,
        // 8 3D polyline, 16 polygon mesh, 64 polyface mesh. A 2D polyline's vertices are OCS points at the POLYLINE's own
        // group 30 (a VERTEX's group 30 is not read); a 3D one's are world points joined by straight segments (no OCS, no
        // bulges). Fitted polylines also store their spline frame control points (VERTEX 70 bit 16), not on the curve.
        public static DxfEntity? BuildPolyline(DxfRecord r, List<DxfRecord> records, DxfProvenance p, ParseState state)
        {
            var flags = r.First(70) is { } f ? DxfValues.Int(f) : 0;
            if ((flags & 16) != 0) return NotPlan(p, state, "polyline-mesh", "is a polygon mesh");
            if ((flags & 64) != 0) return NotPlan(p, state, "polyline-polyface", "is a polyface mesh");
            var spatial = (flags & 8) != 0;
            var vertices = new List<DxfVertex>(records.Count);
            var heights = new List<double>();
            foreach (var record in records)
            {
                var kind = record.First(70) is { } k ? DxfValues.Int(k) : 0;
                if ((flags & 6) != 0 && (kind & 16) != 0) continue;
                if (record.First(10) is not { } x || record.First(20) is not { } y) return Invalid(r, state, "POLYLINE with a VERTEX without a point");
                var bulge = record.First(42) is { } b ? DxfValues.Number(b) : 0;
                vertices.Add(new DxfVertex(new Point2(DxfValues.Number(x), DxfValues.Number(y)), spatial ? 0 : bulge));
                if (spatial) heights.Add(record.First(30) is { } z ? DxfValues.Number(z) : 0);
            }
            if (InvalidVertices(r, vertices, state)) return null;
            var closed = (flags & 1) != 0;
            if (!spatial) return PlanarPolyline(r, p, state, vertices, closed, 30);
            if (!Level(vertices.Select((v, k) => new OcsVector(v.Point.X, v.Point.Y, heights[k])).ToArray()))
                return NotPlan(p, state, "polyline-3d", "is a 3D polyline whose vertices do not share one height");
            return new DxfPolyline(p, vertices.ToArray(), closed) { Elevation = heights[0] };
        }

        // P6-97: an ELLIPSE. Its centre (10/20/30) and the end point of its major axis relative to the centre (11/21/31)
        // are WCS points; 40 is the ratio of the minor to the major axis, in (0, 1] (default 1); 41/42 the start and end
        // parameters in radians (default 0 and 2 pi; a span within 1e-9 of 0 or a turn is the full ellipse); the curve
        // runs counter-clockwise about the extrusion direction 210/220/230 (minor axis = extrusion x major axis * 40).
        // Every group is read as a finite number (a value that is not is ellipse-non-finite, see Next). A tilted or zero
        // extrusion is typed unsupported like other entities (ocs-non-planar, ocs-invalid); a major axis not in the plane
        // the extrusion gives (its component along it above 1e-9 of its length) is typed unsupported ellipse-tilted.
        private static DxfEntity? BuildEllipse(DxfRecord r, DxfProvenance p, ParseState state)
        {
            if (r.First(10) is not { } cx || r.First(20) is not { } cy || r.First(11) is not { } ux || r.First(21) is not { } uy) return Invalid(r, state, "ELLIPSE without centre or major axis end point");
            var center = new OcsVector(DxfValues.Number(cx), DxfValues.Number(cy), r.First(30) is { } cz ? DxfValues.Number(cz) : 0);
            var axis = new OcsVector(DxfValues.Number(ux), DxfValues.Number(uy), r.First(31) is { } uz ? DxfValues.Number(uz) : 0);
            var ratio = r.First(40) is { } g40 ? DxfValues.Number(g40) : 1;
            var start = r.First(41) is { } g41 ? DxfValues.Number(g41) : 0;
            var end = r.First(42) is { } g42 ? DxfValues.Number(g42) : 2 * Math.PI;
            var frame = OcsFrame.Read(r);
            if (!(ratio > 0 && ratio <= 1))
            {
                state.Warn("ellipse-ratio-invalid", r.Line, "ELLIPSE axis ratio (group 40) " + ratio.ToString("R", CultureInfo.InvariantCulture) + " is outside (0, 1]; entity skipped");
                return null;
            }
            // The length divided by the largest component first, so a finite axis of any size has a finite length.
            var largest = Math.Max(Math.Abs(axis.X), Math.Max(Math.Abs(axis.Y), Math.Abs(axis.Z)));
            if (!(largest > 0)) return Invalid(r, state, "ELLIPSE major axis has no length");
            var length = largest * Math.Sqrt(Math.Pow(axis.X / largest, 2) + Math.Pow(axis.Y / largest, 2) + Math.Pow(axis.Z / largest, 2));
            if (!frame.IsHorizontal) return NotPlanar(p, state, frame);
            var n = frame.Normal;
            if (Math.Abs(axis.X * n.X + axis.Y * n.Y + axis.Z * n.Z) > OcsFrame.Tolerance * length)
                return NotPlan(p, state, "ellipse-tilted", "major axis (11/21/31) is not in the plane of its extrusion direction (210/220/230)");
            var full = DxfGeometry.IsFullTurn(start, end);
            var plan = new Point2(center.X, center.Y);
            var major = new Point2(axis.X, axis.Y);
            DxfEllipse? ellipse;
            if (frame.Exact)
            {
                // Exact +Z: as written; exact -Z: traced clockwise seen from +Z, so the parameters turn round.
                ellipse = frame.Kind == OcsKind.Mirrored
                    ? DxfGeometry.Normalised(p, plan, major, ratio, -end, -start, full)
                    : DxfGeometry.Normalised(p, plan, major, ratio, start, end, full);
            }
            else
            {
                // Near +-Z: the projection of the ellipse onto XY, from its projected major and minor axes.
                var minor = n.Cross(axis);
                ellipse = DxfGeometry.Ellipse(p, plan, major, new Point2(minor.X * ratio, minor.Y * ratio), start, end, full);
            }
            if (ellipse is null)
            {
                state.Warn("ellipse-non-finite", r.Line, "ELLIPSE axes are not finite numbers in plan; entity skipped");
                return null;
            }
            return ellipse with { Elevation = center.Z };
        }

        // P6-115: a POINT. 10/20 (required) and 30 are its WCS location, so the extrusion 210/220/230 does not move it; 39
        // is its thickness. Every one of these groups is read as a finite number (point-non-finite otherwise, see Next).
        // P6-120: 50 (optional) is the X-axis angle, read as a finite number too and normalised to [0, 360); it is kept
        // as read whatever the extrusion (which is kept as read as well).
        private static DxfEntity? BuildPoint(DxfRecord r, DxfProvenance p, ParseState state)
        {
            if (r.First(10) is not { } x || r.First(20) is not { } y) return Invalid(r, state, "POINT without a location");
            var location = new Point2(DxfValues.Number(x), DxfValues.Number(y));
            return new DxfPoint(p, location)
            {
                Elevation = Optional(r, 30, 0),
                Thickness = Optional(r, 39, 0),
                AngleDegrees = r.First(50) is { } angle ? DxfValues.NormaliseDegrees(DxfValues.Number(angle)) : null,
                ExtrusionX = Optional(r, 210, 0),
                ExtrusionY = Optional(r, 220, 0),
                ExtrusionZ = Optional(r, 230, 1),
            };
        }

        // P6-115: a SOLID or TRACE. Corners 1-3 (10/20, 11/21, 12/22) are required, corner 4 (13/23) is optional (corner 3
        // again when both are absent; one without the other is entity-invalid); each corner's z (30..33, default 0), the
        // thickness 39 and the extrusion 210/220/230 are read as finite numbers (solid-/trace-non-finite otherwise, see
        // Next). The corners are OCS points: a tilted or zero extrusion is typed unsupported like other entities; under
        // an exact +-Z one their x and y are kept (x mirrored for -Z), under a near +-Z one each corner with its own z goes
        // through the frame. A corner that is not finite in plan (overflow) skips the entity with solid-/trace-non-finite.
        private static DxfEntity? BuildSolid(DxfRecord r, DxfProvenance p, ParseState state)
        {
            if (r.First(10) is not { } x1 || r.First(20) is not { } y1 || r.First(11) is not { } x2 || r.First(21) is not { } y2 || r.First(12) is not { } x3 || r.First(22) is not { } y3)
                return Invalid(r, state, r.Type + " without its first three corners (10/20, 11/21, 12/22)");
            var x4 = r.First(13);
            var y4 = r.First(23);
            if ((x4 is null) != (y4 is null)) return Invalid(r, state, r.Type + " corner 4 needs both 13 and 23");
            var raw = new List<OcsVector>(4)
            {
                new(DxfValues.Number(x1), DxfValues.Number(y1), Optional(r, 30, 0)),
                new(DxfValues.Number(x2), DxfValues.Number(y2), Optional(r, 31, 0)),
                new(DxfValues.Number(x3), DxfValues.Number(y3), Optional(r, 32, 0)),
            };
            raw.Add(x4 is { } gx && y4 is { } gy ? new OcsVector(DxfValues.Number(gx), DxfValues.Number(gy), Optional(r, 33, 0)) : raw[2]);
            var thickness = Optional(r, 39, 0);
            var frame = OcsFrame.Read(r);
            if (!frame.IsHorizontal) return NotPlanar(p, state, frame);
            var corners = raw.Select(c =>
            {
                if (frame.Exact) return frame.Kind == OcsKind.Mirrored ? new Point2(-c.X, c.Y) : new Point2(c.X, c.Y);
                var w = frame.ToWorld(c.X, c.Y, c.Z);
                return new Point2(w.X, w.Y);
            }).ToArray();
            if (corners.Any(c => !double.IsFinite(c.X) || !double.IsFinite(c.Y))) return Skip(r, state, r.Type.ToLowerInvariant() + "-non-finite", "corners are not finite in plan");
            return new DxfSolid(p, corners)
            {
                Elevation = frame.ToWorld(raw[0].X, raw[0].Y, raw[0].Z).Z,
                Thickness = thickness,
                ExtrusionX = Optional(r, 210, 0),
                ExtrusionY = Optional(r, 220, 0),
                ExtrusionZ = Optional(r, 230, 1),
            };
        }

        // P6-116: the numeric groups of a DIMENSION that are read; each one present must be a finite number (70 an integer).
        // P6-117: also 12/22/32, 40, 41, 51, 53, and 71/72 as integers.
        private static readonly int[] DimensionNumbers = { 10, 20, 30, 11, 21, 31, 12, 22, 32, 13, 23, 33, 14, 24, 34, 15, 25, 35, 16, 26, 36, 40, 41, 42, 50, 51, 53, 210, 220, 230 };

        // P6-116: a DIMENSION. 10/20 (required), 13/23, 14/24 and 15/25 are WCS points (their z 30..35 checked, 30 kept as
        // the elevation); 11/21 (text midpoint) and 16/26 are OCS points placed through the frame with their own z 31/36;
        // 2 block name, 3 style, 70 type, 42 measurement, 1 text override and 50 rotation are kept. Every group of
        // DimensionNumbers and 70 that is present is checked first (dimension-non-finite otherwise, see Next), so a bad
        // value is reported whatever the extrusion; then a tilted or zero extrusion is typed unsupported like other
        // entities; an OCS point that is not finite in plan (overflow) skips the dimension with dimension-non-finite.
        // P6-117: 12/22 (clone insertion point, OCS with z 32) like 11; 51 like 50; 53 relative to 50 (-r under exact -Z);
        // 40, 41, 71 and 72 as read (71/72 must be integers, any value kept).
        private static DxfEntity? BuildDimension(DxfRecord r, DxfProvenance p, ParseState state)
        {
            foreach (var g in r.Groups)
            {
                if (g.Code is 70 or 71 or 72) DxfValues.Int(g);
                else if (Array.IndexOf(DimensionNumbers, g.Code) >= 0) DxfValues.Number(g);
            }
            if (r.First(10) is not { } x || r.First(20) is not { } y) return Invalid(r, state, "DIMENSION without a definition point (10/20)");
            var frame = OcsFrame.Read(r);
            if (!frame.IsHorizontal) return NotPlanar(p, state, frame);
            Point2? Wcs(int code) => r.First(code) is { } gx && r.First(code + 10) is { } gy ? (Point2?)new Point2(DxfValues.Number(gx), DxfValues.Number(gy)) : null;
            Point2? OcsPoint(int code)
            {
                if (r.First(code) is not { } gx || r.First(code + 10) is not { } gy) return null;
                double ox = DxfValues.Number(gx), oy = DxfValues.Number(gy);
                if (frame.Exact) return frame.Kind == OcsKind.Mirrored ? new Point2(-ox, oy) : new Point2(ox, oy);
                var w = frame.ToWorld(ox, oy, Optional(r, code + 20, 0));
                return new Point2(w.X, w.Y);
            }
            var text = OcsPoint(11);
            var arc = OcsPoint(16);
            if ((text is { } t && !(double.IsFinite(t.X) && double.IsFinite(t.Y))) || (arc is { } a && !(double.IsFinite(a.X) && double.IsFinite(a.Y))))
                return Skip(r, state, "dimension-non-finite", "text midpoint (11/21) or arc point (16/26) is not finite in plan");
            var clone = OcsPoint(12);
            if (clone is { } c && !(double.IsFinite(c.X) && double.IsFinite(c.Y)))
                return Skip(r, state, "dimension-non-finite", "clone insertion point (12/22) is not finite in plan");
            var rotation = Optional(r, 50, 0);
            if (frame.Kind == OcsKind.Mirrored) rotation = 180 - rotation;
            double? horizontal = r.First(51) is { } h ? DxfValues.Number(h) : null;
            double? textRotation = r.First(53) is { } tr ? DxfValues.Number(tr) : null;
            if (frame.Kind == OcsKind.Mirrored)
            {
                if (horizontal is { } hv) horizontal = 180 - hv;
                if (textRotation is { } tv) textRotation = -tv;
            }
            var name = r.First(2)?.Value.Trim();
            var style = r.First(3)?.Value.Trim();
            return new DxfDimension(p, string.IsNullOrEmpty(name) ? null : name, r.First(70) is { } type ? DxfValues.Int(type) : 0, new Point2(DxfValues.Number(x), DxfValues.Number(y)))
            {
                Style = string.IsNullOrEmpty(style) ? null : style,
                TextMidpoint = text,
                DefinitionPoint2 = Wcs(13),
                DefinitionPoint3 = Wcs(14),
                DefinitionPoint4 = Wcs(15),
                ArcPoint = arc,
                Measurement = r.First(42) is { } m ? (double?)DxfValues.Number(m) : null,
                TextOverride = r.First(1)?.Value,
                RotationDegrees = DxfValues.NormaliseDegrees(rotation),
                ClonePoint = clone,
                HorizontalDirectionDegrees = horizontal is { } hd ? DxfValues.NormaliseDegrees(hd) : null,
                TextRotationDegrees = textRotation is { } td ? DxfValues.NormaliseDegrees(td) : null,
                LeaderLength = r.First(40) is { } leader ? DxfValues.Number(leader) : null,
                LineSpacingFactor = r.First(41) is { } factor ? DxfValues.Number(factor) : null,
                AttachmentPoint = r.First(71) is { } attachment ? DxfValues.Int(attachment) : null,
                LineSpacingStyle = r.First(72) is { } spacing ? DxfValues.Int(spacing) : null,
                Elevation = Optional(r, 30, 0),
                ExtrusionX = Optional(r, 210, 0),
                ExtrusionY = Optional(r, 220, 0),
                ExtrusionZ = Optional(r, 230, 1),
            };
        }

        private static double Optional(DxfRecord r, int code, double fallback) => r.First(code) is { } g ? DxfValues.Number(g) : fallback;

        // P6-98: the highest degree a SPLINE may have (ObjectARX: 11).
        private const int MaxSplineDegree = 11;

        // P6-98: a SPLINE. Groups: 70 flags (1 closed, 2 periodic; 4 rational and 8 planar are implied by the data), 71
        // degree (default 3), 72/73/74 the declared knot, control point and fit point counts, 40 one knot each, 41 one
        // weight each (all or none), 10/20/30 one WCS control point each, 11/21/31 one WCS fit point each; 42/43/44
        // tolerances, 12/22/32 and 13/23/33 tangents and the normal 210/220/230 are only checked to be numbers (the
        // control points are WCS, so the normal does not move them). Every group is read as a finite number or integer
        // (a value that is not is spline-non-finite, see Next). In order: no points is entity-invalid; fit points without
        // control points are typed unsupported spline-fit-only (never re-fitted); a declared count that differs from the
        // groups found is spline-count-mismatch; a degree outside 1..11 or fewer than degree + 1 control points is
        // spline-degree-invalid; a knot vector whose length is not control points + degree + 1, that decreases or whose
        // domain [knot degree, knot control points] is empty is spline-knots-invalid; weights not one per control point
        // or not all positive are spline-weights-invalid; control points whose heights differ by more than 1e-9 of their
        // extent are typed unsupported spline-non-planar; a curve whose ends are not finite (overflow) is
        // spline-non-finite. Each skips the spline alone.
        private static DxfEntity? BuildSpline(DxfRecord r, DxfProvenance p, ParseState state)
        {
            int flags = 0, degree = 3;
            int? declaredKnots = null, declaredControl = null, declaredFit = null;
            var knots = new List<double>();
            var weights = new List<double>();
            var control = new List<OcsVector>();
            var fit = new List<OcsVector>();
            foreach (var g in r.Groups)
            {
                switch (g.Code)
                {
                    case 70: flags = DxfValues.Int(g); break;
                    case 71: degree = DxfValues.Int(g); break;
                    case 72: declaredKnots = DxfValues.Int(g); break;
                    case 73: declaredControl = DxfValues.Int(g); break;
                    case 74: declaredFit = DxfValues.Int(g); break;
                    case 40: knots.Add(DxfValues.Number(g)); break;
                    case 41: weights.Add(DxfValues.Number(g)); break;
                    case 10: control.Add(new OcsVector(DxfValues.Number(g), 0, 0)); break;
                    case 11: fit.Add(new OcsVector(DxfValues.Number(g), 0, 0)); break;
                    case 20: case 30: case 21: case 31:
                        {
                            var value = DxfValues.Number(g);
                            var points = g.Code is 20 or 30 ? control : fit;
                            if (points.Count == 0) break;
                            points[^1] = g.Code is 20 or 21 ? points[^1] with { Y = value } : points[^1] with { Z = value };
                            break;
                        }
                    case 12: case 22: case 32: case 13: case 23: case 33: case 42: case 43: case 44: case 210: case 220: case 230:
                        DxfValues.Number(g);
                        break;
                    default: break;
                }
            }
            if (control.Count == 0 && fit.Count == 0) return Invalid(r, state, "SPLINE without control or fit points");
            if (control.Count == 0) return NotPlan(p, state, "spline-fit-only", "has fit points (11/21/31) but no control points (10/20/30), and fit points are not re-fitted");
            if ((declaredKnots is { } dk && dk != knots.Count) || (declaredControl is { } dc && dc != control.Count) || (declaredFit is { } df && df != fit.Count))
                return Skip(r, state, "spline-count-mismatch", "declares " + Count(declaredKnots) + " knots, " + Count(declaredControl) + " control points and " + Count(declaredFit)
                    + " fit points (72/73/74) but has " + I(knots.Count) + ", " + I(control.Count) + " and " + I(fit.Count));
            if (degree < 1 || degree > MaxSplineDegree || control.Count < degree + 1)
                return Skip(r, state, "spline-degree-invalid", "degree " + I(degree) + " needs to be in 1.." + I(MaxSplineDegree) + " with at least degree + 1 control points; it has " + I(control.Count));
            var domainEmpty = knots.Count == control.Count + degree + 1 && !(knots[degree] < knots[control.Count]);
            if (knots.Count != control.Count + degree + 1 || domainEmpty || Enumerable.Range(1, knots.Count - 1).Any(k => knots[k] < knots[k - 1]))
                return Skip(r, state, "spline-knots-invalid", "has " + I(knots.Count) + " knots for " + I(control.Count) + " control points of degree " + I(degree)
                    + " (needs " + I(control.Count + degree + 1) + ", non-decreasing, with a non-empty domain)");
            if (weights.Count > 0 && (weights.Count != control.Count || weights.Any(w => !(w > 0))))
                return Skip(r, state, "spline-weights-invalid", "has " + I(weights.Count) + " weights for " + I(control.Count) + " control points (needs one positive weight each, or none)");
            double low = control.Min(c => c.Z), high = control.Max(c => c.Z);
            var plan = control.Select(c => new Point2(c.X, c.Y)).ToArray();
            var spread = high - low;
            if (spread > OcsFrame.Tolerance * Math.Max(DxfGeometry.Extent(plan), spread))
                return NotPlan(p, state, "spline-non-planar", "control points (10/20/30) are at different heights, so it is not in a horizontal plane");
            var spline = new DxfSpline(p, degree, knots.ToArray(), plan, weights.ToArray(), fit.Select(f => new Point2(f.X, f.Y)).ToArray(), (flags & 1) != 0, (flags & 2) != 0)
            {
                Elevation = control[0].Z,
            };
            if (!DxfGeometry.SplineFinite(spline)) return Skip(r, state, "spline-non-finite", "curve is not finite in plan");
            return spline;
        }

        private static string I(int value) => value.ToString(CultureInfo.InvariantCulture);

        private static string Count(int? declared) => declared is { } value ? I(value) : "any";

        private static DxfEntity? Skip(DxfRecord r, ParseState state, string code, string message)
        {
            state.Warn(code, r.Line, r.Type + " " + message + "; entity skipped");
            return null;
        }

        // Records a POLYLINE of a kind that is not a plan polyline (or a tilted ELLIPSE, or a non-planar or fit-point-only
        // SPLINE) as typed unsupported, once, with a warning.
        private static DxfEntity? NotPlan(DxfProvenance p, ParseState state, string code, string what)
        {
            state.Warn(code, p.Line, p.EntityType + " " + what + "; typed unsupported");
            state.AddUnsupported(p with { Reason = code });
            return null;
        }

        // Records an entity whose extrusion direction leaves it out of the plan as typed unsupported, with a warning.
        private static DxfEntity? NotPlanar(DxfProvenance p, ParseState state, OcsFrame frame)
        {
            var invalid = frame.Kind == OcsKind.Invalid;
            var code = invalid ? "ocs-invalid" : "ocs-non-planar";
            state.Warn(code, p.Line, p.EntityType + (invalid
                ? " has a zero extrusion direction (210/220/230); typed unsupported"
                : " extrusion direction is not parallel to Z, so it is not planar in the plan; typed unsupported"));
            state.AddUnsupported(p with { Reason = code });
            return null;
        }

        private static DxfEntity? Invalid(DxfRecord r, ParseState state, string message)
        {
            state.Warn("entity-invalid", r.Line, message + "; entity skipped");
            return null;
        }
    }
}

internal enum OcsKind
{
    World,
    Mirrored,
    Tilted,
    Invalid,
}

internal readonly record struct OcsVector(double X, double Y, double Z)
{
    public OcsVector Cross(OcsVector o) => new(Y * o.Z - Z * o.Y, Z * o.X - X * o.Z, X * o.Y - Y * o.X);

    public OcsVector Normalised()
    {
        var length = Math.Sqrt(X * X + Y * Y + Z * Z);
        return new(X / length, Y / length, Z / length);
    }
}

// The object coordinate system of an entity from its extrusion direction N (groups 210/220/230, default (0,0,1)), by
// the AutoCAD arbitrary axis algorithm: Ax = normalise(Wy x N) when |Nx| < 1/64 and |Ny| < 1/64, else
// normalise(Wz x N); Ay = normalise(N x Ax); an OCS point (x, y, z) is world x Ax + y Ay + z N. N exactly +-Z is the
// world plane (World) or the world plane mirrored in X (Mirrored: Ax = (-1,0,0)), Exact. N whose horizontal part is
// at most NearTolerance of its length (float noise) is also World/Mirrored, but its points are placed through the
// computed axes (projected to XY; angles keep the exact-axis meaning, an error of at most about NearTolerance rad).
// Any other N is Tilted; a zero vector is Invalid.
internal sealed record OcsFrame(OcsKind Kind, bool Exact, OcsVector AxisX, OcsVector AxisY, OcsVector Normal)
{
    // Relative height tolerance for a tilted polyline to count as horizontal.
    public const double Tolerance = 1e-9;

    // Relative horizontal part of N up to which N counts as +-Z.
    public const double NearTolerance = 1e-6;

    public bool IsHorizontal => Kind is OcsKind.World or OcsKind.Mirrored;

    public OcsVector ToWorld(double x, double y, double z) => new(
        x * AxisX.X + y * AxisY.X + z * Normal.X,
        x * AxisX.Y + y * AxisY.Y + z * Normal.Y,
        x * AxisX.Z + y * AxisY.Z + z * Normal.Z);

    // An OCS point of a World/Mirrored frame in world XY; the elevation group is read only when the frame is not exact.
    public Point2 Place(Point2 p, DxfRecord r, int elevationCode)
    {
        if (Exact) return Kind == OcsKind.Mirrored ? new Point2(-p.X, p.Y) : p;
        var z = r.First(elevationCode) is { } g ? DxfValues.Number(g) : 0;
        var w = ToWorld(p.X, p.Y, z);
        return new Point2(w.X, w.Y);
    }

    public static OcsFrame Read(DxfRecord r)
    {
        var ex = r.First(210) is { } a ? DxfValues.Number(a) : 0;
        var ey = r.First(220) is { } b ? DxfValues.Number(b) : 0;
        var ez = r.First(230) is { } c ? DxfValues.Number(c) : 1;
        var scale = Math.Max(Math.Abs(ex), Math.Max(Math.Abs(ey), Math.Abs(ez)));
        if (!(scale > 0)) return new OcsFrame(OcsKind.Invalid, false, default, default, default);
        var n = new OcsVector(ex / scale, ey / scale, ez / scale).Normalised();
        var horizontal = Math.Sqrt(n.X * n.X + n.Y * n.Y);
        if (horizontal == 0)
            return n.Z < 0
                ? new OcsFrame(OcsKind.Mirrored, true, new OcsVector(-1, 0, 0), new OcsVector(0, 1, 0), new OcsVector(0, 0, -1))
                : new OcsFrame(OcsKind.World, true, new OcsVector(1, 0, 0), new OcsVector(0, 1, 0), new OcsVector(0, 0, 1));
        var axisX = (Math.Abs(n.X) < 1.0 / 64 && Math.Abs(n.Y) < 1.0 / 64 ? new OcsVector(0, 1, 0).Cross(n) : new OcsVector(0, 0, 1).Cross(n)).Normalised();
        var axisY = n.Cross(axisX).Normalised();
        var kind = horizontal > NearTolerance ? OcsKind.Tilted : n.Z < 0 ? OcsKind.Mirrored : OcsKind.World;
        return new OcsFrame(kind, false, axisX, axisY, n);
    }
}

internal readonly record struct DxfPair(int Code, string Value, int Line)
{
    public string Name => Value.Trim();
}

internal sealed record DxfRecord(string Type, int Line, List<DxfPair> Groups)
{
    public DxfPair? First(int code)
    {
        foreach (var group in Groups) if (group.Code == code) return group;
        return null;
    }
}

internal static class DxfValues
{
    public static double Number(DxfPair pair)
    {
        if (!double.TryParse(pair.Value.AsSpan().Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var value) || !double.IsFinite(value))
            throw new DxfFormatException("bad-number", pair.Line + 1, "group " + pair.Code.ToString(CultureInfo.InvariantCulture) + " value is not a finite number");
        return value;
    }

    // P6-38: a z group read only for DxfExploder's near +-Z shift (LINE 30/31, CIRCLE/ARC/TEXT/MTEXT/ATTRIB/ATTDEF 30;
    // P6-40: 31 of a justified ATTRIB/ATTDEF in an exact +-Z OCS). These were never read before P6-38, so a value that
    // is not a finite number still does not fail the file: it reads as 0, like an absent group.
    public static double OptionalZ(DxfRecord r, int code) =>
        r.First(code) is { } pair && double.TryParse(pair.Value.AsSpan().Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && double.IsFinite(value) ? value : 0;

    public static int Int(DxfPair pair)
    {
        if (!int.TryParse(pair.Value.AsSpan().Trim(), NumberStyles.AllowLeadingSign | NumberStyles.AllowLeadingWhite | NumberStyles.AllowTrailingWhite, CultureInfo.InvariantCulture, out var value))
            throw new DxfFormatException("bad-number", pair.Line + 1, "group " + pair.Code.ToString(CultureInfo.InvariantCulture) + " value is not an integer");
        return value;
    }

    public static double NormaliseDegrees(double degrees)
    {
        var value = degrees % 360;
        if (value < 0) value += 360;
        if (value >= 360 || value == 0) value = 0;
        return value;
    }

    public static double? MetresPerUnit(DxfUnits units) => units switch
    {
        DxfUnits.Inches => 0.0254,
        DxfUnits.Feet => 0.3048,
        DxfUnits.Miles => 1609.344,
        DxfUnits.Millimetres => 0.001,
        DxfUnits.Centimetres => 0.01,
        DxfUnits.Metres => 1,
        DxfUnits.Kilometres => 1000,
        DxfUnits.Microinches => 2.54e-8,
        DxfUnits.Mils => 2.54e-5,
        DxfUnits.Yards => 0.9144,
        DxfUnits.Angstroms => 1e-10,
        DxfUnits.Nanometres => 1e-9,
        DxfUnits.Microns => 1e-6,
        DxfUnits.Decimetres => 0.1,
        DxfUnits.Decametres => 10,
        DxfUnits.Hectometres => 100,
        DxfUnits.Gigametres => 1e9,
        DxfUnits.AstronomicalUnits => 149597870700,
        DxfUnits.LightYears => 9460730472580800,
        DxfUnits.Parsecs => 3.0856775814913673e16,
        DxfUnits.UsSurveyFeet => 1200.0 / 3937.0,
        _ => null,
    };
}

// Plain-text forms of TEXT (%%d, %%p, %%c control codes) and MTEXT (inline formatting codes) values.
internal static class DxfTextFormat
{
    // TEXT/ATTRIB control codes: %%d degree, %%p plus-minus, %%c diameter, %%% percent, %%nnn the character with that
    // (Latin-1) code, %%u/%%o/%%k underline/overline/strike toggles removed; any other %% is kept as written.
    // Caret codes as in MTEXT: ^J/^M newline, ^I space, "^ " a caret.
    public static string PlainText(string value)
    {
        if (!value.Contains("%%", StringComparison.Ordinal) && !value.Contains('^', StringComparison.Ordinal)) return value;
        var builder = new StringBuilder(value.Length);
        for (var i = 0; i < value.Length; i++)
        {
            var consumed = Percent(value, i, builder);
            if (consumed == 0) consumed = Caret(value, i, builder);
            if (consumed > 0) i += consumed - 1;
            else builder.Append(value[i]);
        }
        return builder.ToString();
    }

    private static int Caret(string value, int i, StringBuilder builder)
    {
        if (value[i] != '^' || i + 1 >= value.Length) return 0;
        switch (value[i + 1])
        {
            case 'J': case 'M': builder.Append('\n'); return 2;
            case 'I': builder.Append(' '); return 2;
            case ' ': builder.Append('^'); return 2;
            default: return 0;
        }
    }

    // Appends the meaning of a %% code at value[i] and returns its length, or 0 (nothing appended) when there is none.
    private static int Percent(string value, int i, StringBuilder builder)
    {
        if (value[i] != '%' || i + 2 >= value.Length || value[i + 1] != '%') return 0;
        var code = value[i + 2];
        switch (code)
        {
            case 'd': case 'D': builder.Append('°'); return 3;
            case 'p': case 'P': builder.Append('±'); return 3;
            case 'c': case 'C': builder.Append('Ø'); return 3;
            case '%': builder.Append('%'); return 3;
            case 'u': case 'U': case 'o': case 'O': case 'k': case 'K': return 3;
            default:
                if (i + 4 < value.Length && char.IsAsciiDigit(value[i + 2]) && char.IsAsciiDigit(value[i + 3]) && char.IsAsciiDigit(value[i + 4]))
                {
                    var number = (value[i + 2] - '0') * 100 + (value[i + 3] - '0') * 10 + (value[i + 4] - '0');
                    if (number is >= 32 and <= 255) { builder.Append((char)number); return 5; }
                }
                return 0;
        }
    }
    // Replaces unpaired UTF-16 surrogates (which no JSON or UTF-8 writer accepts) with U+FFFD; true when any was found.
    public static bool ReplaceLoneSurrogates(ref string text)
    {
        StringBuilder? builder = null;
        for (var i = 0; i < text.Length; i++)
        {
            var ch = text[i];
            var lone = char.IsHighSurrogate(ch) ? !(i + 1 < text.Length && char.IsLowSurrogate(text[i + 1])) : char.IsLowSurrogate(ch);
            if (char.IsHighSurrogate(ch) && !lone)
            {
                builder?.Append(ch).Append(text[i + 1]);
                i++;
                continue;
            }
            if (lone) builder ??= new StringBuilder(text, 0, i, text.Length);
            builder?.Append(lone ? '\uFFFD' : ch);
        }
        if (builder is null) return false;
        text = builder.ToString();
        return true;
    }

    // MTEXT inline codes: \P (and \X) newline, \~ space, \\ \{ \} literal, {} grouping dropped, \L \l \O \o \K \k \N
    // dropped, \S a^b; / a/b; / a#b; stacking as "a/b" (or the non-empty side alone: m\S2^; is m2), \U+XXXX, value
    // codes (\A \C \c \F \f \H \h \Q \q \T \t \W \w \p) skipped to their ';' (to the end when unterminated), %% codes
    // as in PlainText, caret codes ^J/^M newline, ^I space, "^ " a caret. Single pass, linear in the value.
    public static string PlainMText(string value, out bool invalid)
    {
        invalid = false;
        var builder = new StringBuilder(value.Length);
        for (var i = 0; i < value.Length; i++)
        {
            var ch = value[i];
            if (ch == '{' || ch == '}') continue;
            if (ch == '%')
            {
                var consumed = Percent(value, i, builder);
                if (consumed > 0) { i += consumed - 1; continue; }
            }
            if (ch == '^' && Caret(value, i, builder) is > 0 and var caret) { i += caret - 1; continue; }
            if (ch != '\\' || i + 1 >= value.Length) { builder.Append(ch); continue; }
            var code = value[++i];
            switch (code)
            {
                case 'P': case 'X': builder.Append('\n'); break;
                case '~': builder.Append(' '); break;
                case '\\': case '{': case '}': builder.Append(code); break;
                case 'L': case 'l': case 'O': case 'o': case 'K': case 'k': case 'N': break;
                case 'S':
                    {
                        var end = value.IndexOf(';', i + 1);
                        var stacked = end < 0 ? value[(i + 1)..] : value[(i + 1)..end];
                        var split = stacked.IndexOfAny(StackSeparators);
                        if (split < 0) builder.Append(stacked);
                        else
                        {
                            var top = stacked[..split];
                            var bottom = stacked[(split + 1)..];
                            builder.Append(top.Length == 0 ? bottom : bottom.Length == 0 ? top : top + "/" + bottom);
                        }
                        i = end < 0 ? value.Length - 1 : end;
                        break;
                    }
                case 'U' when i + 5 < value.Length && value[i + 1] == '+' && int.TryParse(value.AsSpan(i + 2, 4), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var codePoint):
                    if (codePoint >= 0xD800 && codePoint <= 0xDFFF) { builder.Append('\uFFFD'); invalid = true; }
                    else builder.Append((char)codePoint);
                    i += 5;
                    break;
                case 'A': case 'C': case 'c': case 'F': case 'f': case 'H': case 'h': case 'Q': case 'q': case 'T': case 't': case 'W': case 'w': case 'p':
                    {
                        var end = value.IndexOf(';', i + 1);
                        i = end < 0 ? value.Length - 1 : end;
                        break;
                    }
                default: builder.Append(code); break;
            }
        }
        return builder.ToString();
    }

    private static readonly char[] StackSeparators = { '^', '/', '#' };
}

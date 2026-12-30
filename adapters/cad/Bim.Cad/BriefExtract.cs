using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Bim.Core;
namespace Bim.Cad;

// P6-05: room labels and area texts of a DXF drawing or PDF page to a draft project brief (see BriefDraft). Nothing is
// persisted and neither the BIM-IR nor the brief schema changes; the result is a proposal with an uncertainty report.
//
// 1. Texts. TEXT/MTEXT plain text (DXF, after exploding INSERTs; explosion warnings are explode-warning, a failed
//    explosion is explode-limit and falls back to top-level entities) or shown PDF strings (PdfPage.ToDxfEntities),
//    filtered by TextLayers, paper space and visibility, in drawing order. A text longer than MaxTextLength is
//    text-too-long; a text equal (after whitespace collapsing) to an earlier one of the same height whose insertion is
//    within 1 % of that height is duplicate-text and dropped (grid lookup, linear time).
//    ReadText splits each text into an area token (a minus sign touching the number at the start of the text or after
//    ':' / '=' makes it negative; a spaced dash as in "Cocina - 12 m2" is a separator; number with decimal comma or point,
//    optional thousands separators "1.234,5" / "1,234.5", unit m², m2, m^2, mt2, mts2, sq m, sqm; a single separator is
//    always decimal, and "1.234" / "1,234" (non-zero integer part, exactly three fraction digits) is area-ambiguous) and
//    a label (the rest, minus an area prefix Sup., Superficie, Surface, Área/Area or S:, that has a letter other than
//    units, at most MaxLabelLength characters and MaxLabelWords words). Areas outside (0, MaxAreaSquareMetres] are
//    area-invalid.
// 2. Regions. Closed LWPOLYLINEs and POLYLINEs, full ELLIPSEs and (P6-114) HATCHes (their outer loop, the area of the
//    filled part; see HatchRegion; a hatch without loops is reported hatch-no-loop) (DXF) or closed subpaths (PDF), filtered by RegionLayers, paper space and visibility,
//    and, unless IncludeBlockRegions, not drawn through a block insert or Form XObject; bulges tessellated for
//    containment and integrated exactly for area (gross: holes are not subtracted); an ellipse is tessellated into 64
//    points for containment and has the area pi a b (P6-97); an open elliptical arc that would otherwise be read is
//    reported ellipse-open. P6-98: a SPLINE whose curve is closed (ends within 1e-9 of its control points' extent) is a
//    region whose polygon and area are those of its flattening (DxfGeometry.FlattenSpline with distance SplineTolerance
//    = 1e-5 of that extent; since P6-99 every curve point is within it of its chord segment, for any degree, because
//    the chord's Bezier control points are; the last point dropped when it repeats the first, at most MaxSplinePoints =
//    16384 points; one needing more, or a chord still too far after 10 halvings, is reported spline-flattening-limit,
//    one with a curve point that is not finite spline-non-finite, and neither is a region nor counts vertices); the
//    flattened area is within about the distance times the perimeter of the curve's. An open spline that would otherwise
//    be read is reported spline-open at its start point, or spline-ends-apart when it has the closed flag (P6-99: never
//    closed by an undrawn straight line). P6-100: a spline whose curve jumps farther than
//    the flattening distance at an interior knot of multiplicity degree + 1 is reported spline-discontinuous (pieces
//    that meet within it are flattened as one outline); a closed outline (polyline, ellipse or spline) whose points are
//    finite but whose area, in drawing units or in square metres, is not a finite number is reported
//    region-area-non-finite at its first point, is not a region, adds nothing to the region vertex count and never trips
//    region-limit: an outline over a limit is built first, charged to MaxWork, to find out. An ellipse's pi a b is taken
//    without squaring a semi-axis when the square overflows (P6-101: a b first, then pi). P6-101: the shoelace of a
//    polygon (polyline or flattened spline) is taken relative to its first vertex. P6-102: when that area overflows it
//    is taken at half scale (times 4) when every value halves exactly (otherwise, a subnormal value, it is reported), so
//    a wide thin outline whose width overflows has its finite area; a bulged segment whose chord length squares to an
//    overflow keeps its arc (length without squares), and an outline with a bulged segment whose arc centre, radius or
//    points overflow or underflow (a radius of 0) is reported region-area-non-finite (message about the bulge;
//    otherwise the message names the outline's extent and says its area cannot be computed in double precision).
//    P6-103: a chord whose squared length underflows gradually has its length without squares too; an outline with a
//    vertex that is not a finite number is reported region-area-non-finite with a message about the vertex, at its
//    first finite vertex; a bulged segment whose arc radius overflows with |bulge| at most 1e-9 is reported with a
//    message naming a nearly straight bulged segment (a unit square with one bulge 1e-310 is refused, not area 1); arc
//    points of a bulge up to 1 in size are taken from the chord, so a huge radius (bulge 1e-100) keeps them on it.
//    P6-104: the area between a bulged segment's arc and its chord is taken from the chord without squaring the radius
//    (a unit square with one bulge 1e-160 or 1e-300 is a region of area 1), and a bulged segment whose chord overflows
//    is reported with a message naming its chord. P6-105: a bulged segment without a finite centre stays refused (its
//    segment has no arc; on an overflowing chord it has none at half scale either), and a finite centre whose radius
//    underflows to 0 is reported with the message of an arc that cannot be computed. P6-107: an outline whose bulge loses
//    its centre under a uniform insert scale, mirrored or not, is refused after the arc-centre-lost explode-warning: as
//    nearly straight for a bulge at most 1e-9, otherwise (P6-108: bulge 1e-8 on a chord of 1e301) as an arc that cannot
//    be computed. P6-109: a uniform scale whose squares overflow (1e200) is a similarity too, so the exploder warns such
//    a lost centre the same way (never arc-tessellated). A centre that appears under a downscale is read as drawn: a
//    square of side 1e10 whose bulge 1e-300 has no centre in its block (offset 2.5e309) has, scaled 1e-10 (mirrored or
//    not), vertex bulges 1e-300 (negated under the mirror), 0, 0, 0 and a placed centre (0.5, 2.5e299; x negated under
//    the mirror), with no explode-warning, so it is a region. Without a scale (MetresPerUnit option, DXF units or PDF
//    calibration) the report starts with uncalibrated and region areas are unknown; with one, regions smaller than
//    MinRegionAreaSquareMetres are ignored. A
//    text belongs to the smallest region holding its insertion point. A region that also holds a label whose smallest
//    region is another one encloses a labelled region.
// 3. Labels. A label is kept when it has a room word (built-in es/en vocabulary plus RoomWords, case- and
//    accent-insensitive, plural -s/-es accepted, multi-word RoomWords matched as phrases, common es abbreviations dorm,
//    hab, coc, lav, dep, est, circ, liv, com), or when it lies in a region that holds no room-word label and encloses no
//    labelled region (label-outside-vocabulary; frames and outlines are thus never rooms). Dropped labels free their
//    area token, if any. An outer region is one enclosing the smallest region of a kept label (a plain unlabelled
//    polyline such as furniture inside a room does not make the room outer).
// 4. Areas. A kept label with its own area token uses it (area-same-text). The other labels take free area texts
//    greedily by distance (then label and area order): candidates share the smallest region (an outer region also
//    needs the distance cut), or both lie outside every region, within PairDistanceTextHeights x the larger text height
//    (area-nearby). At most MaxPairCandidates candidates are considered (pair-limit). Unused area texts are orphan-area.
// 5. Rooms. A region holding exactly one kept label (as smallest region) that is not an outer region is that room's
//    region; otherwise shared-region or outer-region (no region area). Without a stated area the room takes its region
//    area as an inferred target (area-from-region) or has none (area-missing). A stated area off the region area by more
//    than AreaMismatchTolerance is area-mismatch; the stated area stays the target. Labels whose slug repeats an earlier
//    one are duplicate-label (both kept; the later gets the first free -2, -3 suffix that is not another label's own
//    slug). Regions holding no kept label are unlabelled-region.
// Confidence starts at 1 and is multiplied by: label-outside-vocabulary 0.7, area-nearby 0.95, area-ambiguous 0.7,
// no-region 0.9, shared-region 0.9, outer-region 0.9, area-from-region 0.8, area-missing 0.6, area-mismatch 0.6,
// duplicate-label 0.8. Ids are slugs of the label (lowercase, accents removed, other characters to '-'); see Slug for
// labels whose only words are in a non-Latin script (P6-11). Every text,
// region vertex, containment edge test and pairing candidate counts against MaxWork. Limit entries (explode-limit,
// pair-limit, region-limit, text-limit, work-limit) and uncalibrated are always reported, outside the
// MaxUncertainties cap. Malformed text never throws.
// P6-06: attributes placed through an INSERT (ATTRIB, or a constant ATTDEF) are texts too, with their tag. A name-tag
// value (NameTags) is a room label even outside the vocabulary (room-tag) when its insert has an area tag or a room-like
// block name (RoomBlockWords); an area-tag value (AreaTags) is only an area, a bare number there being square metres
// (area-unitless 0.9), or square feet in an imperial drawing (area-square-feet 0.9), and pairs first with the name
// attribute of the same insert at any distance (area-attribute, no nearby penalty); a name stating its own area
// consumes it. Other tags are read as ordinary texts.
public static class BriefExtract
{
    private const double Unitless = 0.9;
    private const double OutsideVocabulary = 0.7, Nearby = 0.95, Ambiguous = 0.7, NoRegion = 0.9, Shared = 0.9, Outer = 0.9, FromRegion = 0.8, Missing = 0.6, Mismatch = 0.6, Duplicate = 0.8;
    private const int MaxReadLength = 4096;
    private const int ArcSteps = 16;

    // P6-103: largest |bulge| (sagitta 5e-10 of the chord) of a bulged segment named nearly straight when its arc radius
    // overflows (a unit chord with bulge 1e-310, radius 2.5e309, is refused as a nearly straight arc).
    private const double NearlyStraightBulge = 1e-9;
    private const int EllipseSteps = 64;
    private const double SplineTolerance = 1e-5;
    private const int MaxSplinePoints = 16_384;
    private const int MaxSlugLength = 56;

    private static readonly Regex AreaPattern = new(
        @"(?<sign>(?<=(?:\A|[:=])\s*)[-\u2212])?(?<!\d)(?<!\d[.,])(?<num>\d{1,3}(?:\.\d{3})+,\d{1,4}|\d{1,3}(?:,\d{3})+\.\d{1,4}|\d{1,7}(?:[.,]\d{1,4})?)\s*(?:m²|m2|m\^2|mts?\.?\s?2|mts?²|sq\.?\s?m|sqm)(?![\p{L}\d])\.?",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(500));
    private static readonly Regex PrefixPattern = new(
        @"(?<!\p{L})(?:sup(?:erficie)?\.?|surface|[aá]rea|s(?=\s*[:=]))\s*[:=]?\s*\z",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(500));
    private static readonly Regex AmbiguousPattern = new(@"\A[1-9]\d{0,2}[.,]\d{3}\z", RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(500));
    private static readonly Regex BareNumberPattern = new(
        @"\A(?:\d{1,3}(?:\.\d{3})+,\d{1,4}|\d{1,3}(?:,\d{3})+\.\d{1,4}|\d{1,7}(?:[.,]\d{1,4})?)\z",
        RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(500));
    // Attribute tags (folded, letters and digits only) naming a room-tag block's room name and room area.
    private static readonly HashSet<string> NameTags = new(StringComparer.Ordinal)
    {
        "name", "roomname", "spacename", "nombre", "nombrelocal", "local", "ambiente", "espacio", "nombreambiente", "nombreespacio",
    };
    private static readonly HashSet<string> AreaTags = new(StringComparer.Ordinal)
    {
        "area", "roomarea", "spacearea", "sup", "superficie", "surface", "m2", "sqm", "areaambiente", "superficielocal",
    };
    // Block-name tokens that mark a room-tag block (a name tag there is a room tag even without an area tag). The folded
    // block name is split at every non-letter (_ - space digits); a token matches as the word itself or the word joined
    // with "tag" (ROOMTAG, TAGROOM). Whole tokens only, so BATHROOM_SINK or LOCALIZACION do not match ("rotulo" is a
    // title block in es-AR drawings and is not a room word).
    private static readonly HashSet<string> RoomBlockWords = new(StringComparer.Ordinal) { "room", "space", "local", "ambiente", "espacio", "recinto", "habitacion" };
    private const double SquareFoot = 0.09290304;
    private const double SquareFeet = 0.9;
    private static readonly HashSet<string> UnitWords = new(StringComparer.Ordinal)
    {
        "m", "mm", "cm", "dm", "km", "m2", "mt", "mts", "mt2", "mts2", "sq", "sqm", "ft", "sqft", "in", "yd", "x", "ha", "metro", "metros", "cuadrado", "cuadrados", "square", "feet", "foot",
    };
    // P6-11: unit words of non-Latin labels (ScriptKey tokens), never a script word: Cyrillic м, м2, кв (кв. м), мм, см,
    // км; Greek τ.μ. (τ, μ, τμ); CJK 平方米, 平米, 米. "12 кв. м" is therefore not a room label.
    private static readonly HashSet<string> ScriptUnitWords = new(StringComparer.Ordinal) { "м", "м2", "кв", "квм", "мм", "см", "км", "τ", "μ", "τμ", "平方米", "平米", "米" };
    private static readonly HashSet<string> AlwaysReported = new(StringComparer.Ordinal) { "explode-limit", "pair-limit", "region-limit", "text-limit", "uncalibrated", "work-limit" };
    private static readonly char[] LabelTrim = { ' ', '-', '–', ':', ';', ',', '.', '=', '(', ')', '[', ']', '/', '*', '+', '_' };

    private static readonly string[] Vocabulary =
    {
        // es
        "dormitorio", "habitacion", "cuarto", "suite", "cocina", "kitchenette", "bano", "toilette", "aseo", "living", "estar", "comedor", "sala",
        "lavadero", "lavanderia", "garaje", "cochera", "hall", "recibidor", "vestibulo", "pasillo", "circulacion", "estudio", "oficina",
        "escritorio", "deposito", "baulera", "vestidor", "placard", "balcon", "terraza", "patio", "galeria", "quincho", "dependencia", "palier",
        "despensa", "biblioteca", "escalera",
        // common plan abbreviations (es)
        "dorm", "hab", "coc", "lav", "dep", "est", "circ", "liv", "com",
        // en
        "bedroom", "bed", "kitchen", "bathroom", "bath", "toilet", "wc", "lavatory", "lounge", "dining", "family", "laundry", "utility", "garage",
        "hallway", "corridor", "entrance", "entry", "foyer", "study", "office", "den", "storage", "store", "closet", "wardrobe", "pantry", "balcony",
        "terrace", "porch", "room", "library", "stair", "stairs", "playroom",
    };

    public static BriefDraft FromDxf(DxfDrawing drawing, BriefExtractOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(drawing);
        options ??= new BriefExtractOptions();
        Validate(options);
        var report = new Report(options.MaxUncertainties);
        IReadOnlyList<DxfEntity> entities;
        try
        {
            var exploded = drawing.Explode(options.ExplodeOptions);
            entities = exploded.Entities;
            foreach (var warning in exploded.Warnings) report.Add("explode-warning", warning.Code + " at line " + I(warning.Line) + ": " + warning.Message, null, null);
        }
        catch (DxfFormatException error)
        {
            report.Add("explode-limit", "block explosion stopped (" + error.Code + ": " + error.Message + "); only top-level entities were read", null, null);
            // Top-level inserts keep their own ATTRIBs, already in world coordinates.
            var fallback = new List<DxfEntity>();
            foreach (var entity in drawing.Entities)
            {
                fallback.Add(entity);
                if (entity is DxfInsert insert)
                    foreach (var attribute in insert.Attributes)
                    {
                        // As when exploded: layer 0 takes the insert's layer; paper space and invisibility are inherited.
                        var own = attribute.Provenance;
                        var provenance = own with
                        {
                            Layer = own.Layer == "0" ? insert.Provenance.Layer : own.Layer,
                            // A MINSERT's ATTRIBs are read once, as its first cell's (as exploding names them).
                            InsertPath = attribute.InsertHandle is { } key ? new[] { insert.IsArray ? DxfInsertPath.Cell(key, 0, 0) : key } : own.InsertPath,
                            PaperSpace = own.PaperSpace || insert.Provenance.PaperSpace,
                            Invisible = own.Invisible || insert.Provenance.Invisible,
                        };
                        fallback.Add(attribute with { Provenance = provenance });
                    }
            }
            entities = fallback;
        }
        return Extract(entities, drawing.SourceFile, "dxf", options.MetresPerUnit ?? drawing.MetresPerUnit, null, options, report);
    }

    // Calibrated pages are read in millimetres (MetresPerUnit 0.001); without a calibration region areas are unknown.
    public static BriefDraft FromPdf(PdfDocument document, int pageNumber, PdfCalibration? calibration = null, BriefExtractOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(document);
        options ??= new BriefExtractOptions();
        Validate(options);
        var page = document.Pages.FirstOrDefault(p => p.Number == pageNumber) ?? throw new ArgumentOutOfRangeException(nameof(pageNumber), "the document has no page " + I(pageNumber));
        var entities = page.ToDxfEntities(calibration);
        return Extract(entities, document.SourceFile, "pdf", calibration is null ? options.MetresPerUnit : 0.001, pageNumber, options, new Report(options.MaxUncertainties));
    }

    // Splits one text into a label and an area (see the class comment). Null, blank or over-long (more than 4096 UTF-16
    // code units) input reads as nothing; lone surrogates become U+FFFD and control characters spaces.
    public static BriefTextReading ReadText(string? text, int maxLabelLength = 64, int maxLabelWords = 6)
    {
        if (text is null || text.Length > MaxReadLength || maxLabelLength < 1 || maxLabelWords < 1) return new BriefTextReading(null, null, null);
        var ambiguous = false;
        var clean = Sanitize(text);
        var rest = clean;
        double? area = null;
        string? token = null;
        Match? match = null;
        try { match = AreaPattern.Match(clean); }
        catch (RegexMatchTimeoutException) { match = null; }
        if (match is { Success: true } && TryNumber(match.Groups["num"].Value, out var value))
        {
            var number = match.Groups["num"].Value;
            area = match.Groups["sign"].Success ? -value : value;
            token = match.Value.Trim();
            try { ambiguous = AmbiguousPattern.IsMatch(number); }
            catch (RegexMatchTimeoutException) { ambiguous = true; }
            var before = clean[..match.Index];
            try { before = PrefixPattern.Replace(before, ""); }
            catch (RegexMatchTimeoutException) { }
            rest = before + " " + clean[(match.Index + match.Length)..];
        }
        return new BriefTextReading(Label(rest, maxLabelLength, maxLabelWords), area, token, ambiguous);
    }

    private static BriefDraft Extract(IReadOnlyList<DxfEntity> entities, string sourceFile, string format, double? metresPerUnit, int? page, BriefExtractOptions options, Report report)
    {
        var budget = new Budget(options.MaxWork, report);
        var file = BriefParser.IsText(sourceFile) ? sourceFile : "drawing";
        var scale = metresPerUnit is { } mpu && mpu > 0 && double.IsFinite(mpu) ? mpu : (double?)null;
        if (scale is null) report.Add("uncalibrated", "the drawing has no length scale (no DXF units, no PDF calibration, no MetresPerUnit); region areas are unknown", null, null);
        HashSet<string>? textLayers = options.TextLayers is null ? null : new HashSet<string>(options.TextLayers.Where(l => l is not null), StringComparer.OrdinalIgnoreCase);
        HashSet<string>? regionLayers = options.RegionLayers is null ? null : new HashSet<string>(options.RegionLayers.Where(l => l is not null), StringComparer.OrdinalIgnoreCase);
        var words = new HashSet<string>(Vocabulary, StringComparer.Ordinal);
        var phrases = new List<string>();
        foreach (var word in options.RoomWords)
            if (word is not null && Fold(word) is { Length: > 0 } folded)
            {
                if (folded.Contains(' ', StringComparison.Ordinal)) phrases.Add(folded);
                else words.Add(folded);
            }
        bool Visible(DxfProvenance p) => !(p.PaperSpace && !options.IncludePaperSpace) && !(p.Invisible && !options.IncludeInvisible);
        BriefTextSource Source(DxfProvenance p, Point2 at, string? text) =>
            new(file, format, p.Handle, p.Layer, p.EntityType, p.Line, page, p.InsertPath, at, text);

        // 1. Texts.
        var texts = new List<TextItem>();
        var seen = new Dictionary<(string Text, long Cell, long X, long Y), TextItem>();
        var textCount = 0;
        // A name tag counts as a room tag only in an insert that also has an area tag or whose block name is room-like.
        var roomGroups = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entity in entities)
        {
            if (entity is not DxfAttribute { InsertHandle: not null } tagged) continue;
            var groupKey = string.Join(">", tagged.Provenance.InsertPath);
            if (AreaTags.Contains(TagKey(tagged.Tag)) || (tagged.BlockName is { } block && IsRoomBlock(block))) roomGroups.Add(groupKey);
        }
        var imperial = scale is { } unit && (unit == 0.0254 || unit == 0.3048 || unit == 1200.0 / 3937.0 || unit == 0.9144);
        foreach (var entity in entities)
        {
            // TEXT/MTEXT, or an attribute placed through an INSERT (ATTRIB, or the ATTDEF default for a tag it lacks).
            string? tag = null, group = null;
            var role = TagRole.None;
            if (entity is DxfAttribute { InsertHandle: not null } attribute)
            {
                tag = attribute.Tag;
                group = string.Join(">", attribute.Provenance.InsertPath);
                var key = TagKey(tag);
                role = NameTags.Contains(key) && roomGroups.Contains(group) ? TagRole.Name : AreaTags.Contains(key) ? TagRole.Area : TagRole.None;
            }
            else if (entity is not DxfText) continue;
            var text = entity as DxfText;
            var provenance = text?.Provenance ?? entity.Provenance;
            var insertion = text?.Insertion ?? ((DxfAttribute)entity).Insertion;
            var rawHeight = text?.Height ?? ((DxfAttribute)entity).Height;
            if (!Visible(provenance) || (textLayers is not null && !textLayers.Contains(provenance.Layer))) continue;
            if (!budget.Spend()) break;
            if (++textCount > options.MaxTexts)
            {
                report.Add("text-limit", "more than " + I(options.MaxTexts) + " texts; the rest were not read", null, null);
                break;
            }
            if (!Finite(insertion)) continue;
            var plain = (text?.PlainText ?? ((DxfAttribute)entity).PlainText) ?? "";
            if (plain.Length > options.MaxTextLength)
            {
                report.Add("text-too-long", "text of " + I(plain.Length) + " characters exceeds MaxTextLength", null, null, Source(provenance, insertion, Display(plain[..options.MaxTextLength])) with { Tag = tag });
                continue;
            }
            var display = Display(plain);
            if (display.Length == 0) continue;
            var height = double.IsFinite(rawHeight) ? Math.Abs(rawHeight) : 0;
            var source = Source(provenance, insertion, display) with { Tag = tag };
            // Same text and height, insertion within 1 % of the height: looked up in the 3x3 neighbouring grid cells.
            var cell = Math.Max(0.01 * height, 1e-6);
            var cellBits = BitConverter.DoubleToInt64Bits(cell);
            var qx = Math.Floor(insertion.X / cell);
            var qy = Math.Floor(insertion.Y / cell);
            var quantised = Math.Abs(qx) < 4e18 && Math.Abs(qy) < 4e18;
            TextItem? copy = null;
            if (quantised)
                for (var dx = -1L; dx <= 1 && copy is null; dx++)
                    for (var dy = -1L; dy <= 1 && copy is null; dy++)
                        if (seen.TryGetValue((display, cellBits, (long)qx + dx, (long)qy + dy), out var earlier)
                            && Math.Abs(earlier.Source.At.X - insertion.X) <= cell && Math.Abs(earlier.Source.At.Y - insertion.Y) <= cell) copy = earlier;
            if (copy is not null)
            {
                report.Add("duplicate-text", "text '" + display + "' repeats an earlier text at the same point; the copy is ignored", null, null, source, copy.Source);
                continue;
            }
            var reading = ReadText(plain, options.MaxLabelLength, options.MaxLabelWords);
            var area = reading.AreaSquareMetres;
            var label = reading.Label;
            var ambiguous = reading.AreaAmbiguous;
            var unitless = false;
            if (role == TagRole.Area)
            {
                // The value of an area tag is an area only; a bare number there is read as square metres.
                label = null;
                var bare = display.Trim();
                bool isBare;
                try { isBare = area is null && BareNumberPattern.IsMatch(bare); }
                catch (RegexMatchTimeoutException) { isBare = false; }
                if (isBare && TryNumber(bare, out var number))
                {
                    area = imperial ? number * SquareFoot : number;
                    unitless = true;
                    try { ambiguous = AmbiguousPattern.IsMatch(bare); }
                    catch (RegexMatchTimeoutException) { ambiguous = true; }
                }
            }
            if (area is { } stated && !(stated > 0 && stated <= options.MaxAreaSquareMetres))
            {
                report.Add("area-invalid", "area " + F(stated) + " m2 is outside (0, " + F(options.MaxAreaSquareMetres) + "]", null, stated, source);
                area = null;
            }
            var item = new TextItem(texts.Count, source, height, label, area, area is not null && ambiguous)
            {
                Group = group,
                Role = role,
                Unitless = area is not null && unitless,
                SquareFeet = area is not null && unitless && imperial,
            };
            if (quantised) seen.TryAdd((display, cellBits, (long)qx, (long)qy), item);
            if (item.Label is not null || item.Area is not null) texts.Add(item);
        }

        // 2. Regions.
        var regions = new List<Region>();
        var vertexCount = 0;
        foreach (var entity in entities)
        {
            if (budget.Exhausted) break;
            // P6-97: a full ellipse is a region too (EllipseSteps vertices); an open one on a region layer is reported.
            DxfProvenance provenance;
            int count;
            if (entity is DxfPolyline { Closed: true } closedPolyline) (provenance, count) = (closedPolyline.Provenance, closedPolyline.Vertices.Count);
            else if (entity is DxfEllipse ellipseEntity) (provenance, count) = (ellipseEntity.Provenance, EllipseSteps);
            else if (entity is DxfSpline splineEntity) (provenance, count) = (splineEntity.Provenance, 0);
            else if (entity is DxfHatch hatchEntity) (provenance, count) = (hatchEntity.Provenance, 0);
            else continue;
            if (!Visible(provenance) || (regionLayers is not null && !regionLayers.Contains(provenance.Layer))) continue;
            if (provenance.InsertPath.Count > 0 && !options.IncludeBlockRegions) continue;
            if (entity is DxfEllipse { IsFull: false } open)
            {
                if (!budget.Spend()) break;
                report.Add("ellipse-open", "an elliptical arc is open, so it is not a region", null, null, Source(provenance, open.Center, null));
                continue;
            }
            // P6-98: a closed spline is flattened first, so its vertex count is known before the limits are checked.
            IReadOnlyList<Point2>? flattened = null;
            if (entity is DxfSpline spline)
            {
                if (!budget.Spend()) break;
                // P6-99: the closed flag on a spline whose drawn ends are apart is reported, never closed by a straight line.
                if (!spline.IsClosedCurve)
                {
                    if (spline.Closed)
                        report.Add("spline-ends-apart", "a spline has the closed flag but its drawn ends are farther apart than " + F(DxfGeometry.SplineClosure) + " of its extent, so it is not a region", null, null, Source(provenance, spline.Start, null));
                    else
                        report.Add("spline-open", "a spline is open, so it is not a region", null, null, Source(provenance, spline.Start, null));
                    continue;
                }
                flattened = spline.Flatten(SplineTolerance * spline.Extent, MaxSplinePoints, out var failure);
                if (flattened is null)
                {
                    // P6-99: a curve point that overflows between finite ends is reported before any vertex is counted.
                    if (failure == "spline-non-finite")
                        report.Add("spline-non-finite", "a spline has a curve point that is not a finite number, so it is not a region", null, null, Source(provenance, spline.Start, null));
                    // P6-100: a jump at a knot of multiplicity p + 1 is not a curve to flatten, nor a flattening limit.
                    else if (failure == "spline-discontinuous")
                        report.Add("spline-discontinuous", "a spline jumps farther than " + F(SplineTolerance) + " of its extent at a knot of multiplicity degree + 1, so it is not a region", null, null, Source(provenance, spline.Start, null));
                    else
                        report.Add("spline-flattening-limit", "a spline needs more than " + I(MaxSplinePoints) + " points, or more than " + I(DxfGeometry.SplineDepth) + " halvings of a chord, to be flattened within " + F(SplineTolerance) + " of its extent, so it is not a region", null, null, Source(provenance, spline.Start, null));
                    continue;
                }
                if (!budget.Spend(flattened.Count)) break;
                count = flattened.Count;
            }
            // P6-114: a hatch's outline is its outer loop and its area that of the filled part (see HatchRegion).
            (List<Point2> Points, double AreaUnits)? hatchOutline = null;
            if (entity is DxfHatch hatch)
            {
                if (!budget.Spend()) break;
                if (hatch.Loops.Count == 0)
                {
                    report.Add("hatch-no-loop", "a hatch has no closed boundary loop (its open, degenerate, truncated or spline-edged loops were skipped by the reader), so it is not a region", null, null, Source(provenance, default, null));
                    continue;
                }
                hatchOutline = HatchRegion(hatch, budget);
                if (budget.Exhausted) break;
                if (hatchOutline is not { } outlined) continue;
                count = outlined.Points.Count;
            }
            if (count < 2) continue;
            var outlineFailure = OutlineFailure.None;
            (List<Point2> Points, double AreaUnits)? Outline(Budget work)
            {
                outlineFailure = OutlineFailure.None;
                return entity switch
                {
                    DxfEllipse whole => EllipseRegion(whole, work),
                    DxfSpline => SplineRegion(flattened!),
                    DxfHatch => hatchOutline,
                    _ => BuildRegion((DxfPolyline)entity, regions.Count, work, out outlineFailure),
                };
            }
            // P6-100: finite points whose area (in drawing units, or in square metres with the scale) is not a finite
            // number are reported at their first point and add nothing to the region vertex count.
            bool Overflows((List<Point2> Points, double AreaUnits)? candidate) =>
                candidate is { } b && (!double.IsFinite(b.AreaUnits) || (scale is { } f && !double.IsFinite(b.AreaUnits * f * f)));
            // P6-102: the message names the extent (not the coordinates: since P6-101 a small outline far away is a region),
            // or the bulged segment whose arc has no usable centre, radius or point; it does not claim the true area is
            // infinite (it may be finite, only not computable here). P6-103: a vertex that is not a finite number is named
            // as a vertex (the source is then the first finite vertex), and a bulged segment whose arc radius overflows
            // with |bulge| at most NearlyStraightBulge as a nearly straight arc. P6-104: a bulged segment whose chord
            // overflows is named for its chord.
            void ReportOverflow(List<Point2> outline)
            {
                var message = outlineFailure == OutlineFailure.Vertex
                    ? "a closed outline has a vertex that is not a finite number, so it is not a region"
                    : outlineFailure == OutlineFailure.Chord
                    ? "a closed outline has a bulged segment whose chord (the distance between its end points) is too long for double precision, so it is not a region"
                    : outlineFailure == OutlineFailure.NearlyStraight
                    ? "a closed outline has a nearly straight bulged segment (bulge at most 1e-9 in size) whose arc radius is too large for double precision, so it is not a region"
                    : outlineFailure == OutlineFailure.Arc
                    ? "a closed outline has a bulged segment whose arc cannot be computed in double precision (its centre, radius or points overflow or underflow), so it is not a region"
                    : "a closed outline's area cannot be computed in double precision (its extent is too large, or its detail too fine at that extent), so it is not a region";
                report.Add("region-area-non-finite", message, null, null, Source(provenance, outline[0], null));
            }
            if (regions.Count >= options.MaxRegions || vertexCount + count > options.MaxRegionVertices)
            {
                // P6-100: an outline over a limit is first built, charged to MaxWork like any other; one whose area
                // overflows is reported and skipped, so it neither trips the limit nor hides later regions. When MaxWork
                // runs out while building it, the extraction stops with work-limit alone.
                var probe = Outline(budget);
                if (budget.Exhausted) break;
                if (Overflows(probe))
                {
                    ReportOverflow(probe!.Value.Points);
                    continue;
                }
                report.Add("region-limit", "more than " + I(options.MaxRegions) + " regions or " + I(options.MaxRegionVertices) + " region vertices; the rest were not read", null, null);
                break;
            }
            var region = Outline(budget);
            if (Overflows(region))
            {
                ReportOverflow(region!.Value.Points);
                continue;
            }
            vertexCount += count;
            if (region is not { } built) continue;
            var (points, areaUnits) = built;
            double? squareMetres = scale is { } s ? areaUnits * s * s : null;
            if (squareMetres is { } m2 && (!double.IsFinite(m2) || m2 < options.MinRegionAreaSquareMetres)) continue;
            double minX = points.Min(p => p.X), maxX = points.Max(p => p.X), minY = points.Min(p => p.Y), maxY = points.Max(p => p.Y);
            regions.Add(new Region(regions.Count, Source(provenance, new Point2((minX + maxX) / 2, (minY + maxY) / 2), null), points, minX, minY, maxX, maxY, areaUnits, squareMetres));
        }

        // Containment of every text: the smallest region holding its insertion point.
        foreach (var item in texts)
        {
            if (budget.Exhausted) break;
            foreach (var region in regions)
            {
                if (!Contains(region, item.Source.At, budget)) continue;
                item.Containing.Add(region);
                if (item.Smallest is null || region.AreaUnits < item.Smallest.AreaUnits) item.Smallest = region;
            }
        }

        // 3. Labels.
        // The NAME-like attribute of a room-tag block counts as a room word.
        foreach (var item in texts) item.InVocabulary = item.Label is not null && (item.Role == TagRole.Name || HasRoomWord(item.Label, words, phrases));
        // A label without a room word is kept only in a region that holds no room-word label and encloses no region
        // holding a label (a frame or building outline around labelled rooms).
        static IEnumerable<int> Around(TextItem t) => t.Containing.Where(r => !ReferenceEquals(r, t.Smallest)).Select(r => r.Index);
        var vocabularyRegions = new HashSet<int>(texts.Where(t => t.InVocabulary).SelectMany(t => t.Containing.Select(r => r.Index)));
        var framing = new HashSet<int>(texts.Where(t => t.Label is not null).SelectMany(Around));
        foreach (var item in texts)
            item.Kept = item.Label is not null && (item.InVocabulary || (item.Smallest is { } region && !vocabularyRegions.Contains(region.Index) && !framing.Contains(region.Index)));
        // Outer regions enclose the smallest region of a kept label.
        var outer = new HashSet<int>(texts.Where(t => t.Kept).SelectMany(Around));
        var labels = texts.Where(t => t.Kept).ToList();

        // 4. Areas: own token first, then the area attribute of the same insert, then greedy nearest free area text.
        var free = texts.Where(t => t.Area is not null && !(t.Kept)).ToList();
        var tagAreas = new Dictionary<string, TextItem>(StringComparer.Ordinal);
        foreach (var area in free)
            if (area.Role == TagRole.Area && area.Group is { } key) tagAreas.TryAdd(key, area);
        foreach (var label in labels)
        {
            if (label.Role != TagRole.Name || label.Group is not { } key || !tagAreas.TryGetValue(key, out var area) || area.PairedTo is not null) continue;
            // A name that states its own area consumes the insert's area attribute, so it cannot pair elsewhere.
            area.PairedTo = label;
            if (label.Area is not null) continue;
            label.PairedArea = area;
            label.AttributeArea = true;
        }
        var candidates = new List<(double Distance, TextItem Label, TextItem Area)>();
        var pairLimit = false;
        foreach (var label in labels)
        {
            if (label.Area is not null || label.PairedArea is not null || budget.Exhausted || pairLimit) continue;
            foreach (var area in free)
            {
                if (area.PairedTo is not null) continue;
                if (!budget.Spend()) break;
                var distance = (label.Source.At - area.Source.At).Length;
                var reach = options.PairDistanceTextHeights * Math.Max(label.Height, area.Height);
                var near = reach > 0 && distance <= reach;
                // In a room region any distance pairs; in an outer region or outside every region the distance cut applies.
                var paired = label.Smallest is not null
                    ? ReferenceEquals(label.Smallest, area.Smallest) && (!outer.Contains(label.Smallest.Index) || near)
                    : area.Smallest is null && near;
                if (!paired || !double.IsFinite(distance)) continue;
                if (candidates.Count >= options.MaxPairCandidates)
                {
                    report.Add("pair-limit", "more than " + I(options.MaxPairCandidates) + " label/area pairing candidates; pairing used the first ones only", null, null);
                    pairLimit = true;
                    break;
                }
                candidates.Add((distance, label, area));
            }
        }
        foreach (var (_, label, area) in candidates.OrderBy(c => c.Distance).ThenBy(c => c.Label.Order).ThenBy(c => c.Area.Order))
        {
            if (label.PairedArea is not null || area.PairedTo is not null) continue;
            label.PairedArea = area;
            area.PairedTo = label;
        }

        // 5. Rooms.
        var perRegion = labels.Where(l => l.Smallest is not null).GroupBy(l => l.Smallest!.Index).ToDictionary(g => g.Key, g => g.Count());
        var labelled = new HashSet<int>(labels.SelectMany(l => l.Containing.Select(r => r.Index)));
        var usedIds = new HashSet<string>(StringComparer.Ordinal);
        // Natural slugs are reserved first, so a later "Baño 2" keeps bano-2 even after two "Baño" labels.
        var natural = new HashSet<string>(labels.Select(l => Slug(Truncate(l.Label!, 2048))), StringComparer.Ordinal);
        var firstBySlug = new Dictionary<string, Draft>(StringComparer.Ordinal);
        var reportedShared = new HashSet<int>();
        var drafts = new List<Draft>();
        foreach (var label in labels)
        {
            var name = Truncate(label.Label!, 2048);
            var slug = Slug(name);
            var id = slug;
            if (usedIds.Contains(id))
            {
                var n = 2;
                do id = slug + "-" + I(n++); while (usedIds.Contains(id) || natural.Contains(id));
            }
            usedIds.Add(id);
            var draft = new Draft(id, name, label);
            drafts.Add(draft);

            if (label.Role == TagRole.Name) draft.Notes.Add("room-tag");
            if (!label.InVocabulary) { draft.Confidence *= OutsideVocabulary; draft.Notes.Add("label-outside-vocabulary"); }
            if (label.Area is { } own) { draft.Stated = own; draft.AreaSource = label.Source; draft.Notes.Add("area-same-text"); }
            else if (label.AttributeArea && label.PairedArea is { } tagged) { draft.Stated = tagged.Area; draft.AreaSource = tagged.Source; draft.Notes.Add("area-attribute"); }
            else if (label.PairedArea is { } near) { draft.Stated = near.Area; draft.AreaSource = near.Source; draft.Confidence *= Nearby; draft.Notes.Add("area-nearby"); }
            if (label.Area is null && label.PairedArea is { Unitless: true }) { draft.Confidence *= Unitless; draft.Notes.Add("area-unitless"); }
            if (label.Area is null && label.PairedArea is { SquareFeet: true }) { draft.Confidence *= SquareFeet; draft.Notes.Add("area-square-feet"); }
            if ((label.Area is not null ? label.Ambiguous : label.PairedArea?.Ambiguous == true) && draft.Stated is { } doubtful)
            {
                draft.Confidence *= Ambiguous;
                draft.Notes.Add("area-ambiguous");
                report.Add("area-ambiguous", "area " + F(doubtful) + " m2 was read with a decimal separator but may be a thousands group", id, doubtful, draft.AreaSource!);
            }

            Region? region = null;
            if (label.Smallest is not { } smallest) { draft.Confidence *= NoRegion; draft.Notes.Add("no-region"); }
            else if (perRegion[smallest.Index] > 1)
            {
                draft.Confidence *= Shared;
                draft.Notes.Add("shared-region");
                if (reportedShared.Add(smallest.Index))
                {
                    var sources = new List<BriefTextSource> { smallest.Source };
                    sources.AddRange(labels.Where(l => ReferenceEquals(l.Smallest, smallest)).Select(l => l.Source));
                    report.Add("shared-region", "region holds " + I(perRegion[smallest.Index]) + " labels; its area is not attributed to any of them", null, smallest.SquareMetres, sources.ToArray());
                }
            }
            else if (outer.Contains(smallest.Index)) { draft.Confidence *= Outer; draft.Notes.Add("outer-region"); }
            else region = smallest;
            draft.Region = region;
            draft.RegionArea = region?.SquareMetres;

            if (draft.Stated is null)
            {
                if (draft.RegionArea is { } inferred)
                {
                    draft.Confidence *= FromRegion;
                    draft.Notes.Add("area-from-region");
                    report.Add("area-from-region", "no area text for '" + name + "'; the region area " + F(inferred) + " m2 is the inferred target", id, inferred, label.Source, region!.Source);
                }
                else
                {
                    draft.Confidence *= Missing;
                    draft.Notes.Add("area-missing");
                    report.Add("area-missing", "no area text and no attributable region area for '" + name + "'", id, null, label.Source);
                }
            }
            else if (draft.RegionArea is { } regionArea && Math.Abs(draft.Stated.Value - regionArea) > options.AreaMismatchTolerance * regionArea)
            {
                draft.Confidence *= Mismatch;
                draft.Notes.Add("area-mismatch");
                report.Add("area-mismatch", "stated " + F(draft.Stated.Value) + " m2 differs from the region area " + F(regionArea) + " m2 by more than " + F(options.AreaMismatchTolerance * 100) + " %", id, regionArea,
                    label.Source, draft.AreaSource!, region!.Source);
            }

            if (firstBySlug.TryGetValue(slug, out var first))
            {
                if (!first.Duplicated) { first.Duplicated = true; first.Confidence *= Duplicate; first.Notes.Add("duplicate-label"); }
                draft.Duplicated = true;
                draft.Confidence *= Duplicate;
                draft.Notes.Add("duplicate-label");
                report.Add("duplicate-label", "label '" + name + "' repeats '" + first.Name + "' (" + first.Id + ")", id, null, first.Label.Source, label.Source);
            }
            else firstBySlug[slug] = draft;
        }

        foreach (var area in free.Where(a => a.PairedTo is null))
            report.Add("orphan-area", "area text " + F(area.Area!.Value) + " m2 has no label", null, area.Area, area.Source);
        foreach (var region in regions.Where(r => !labelled.Contains(r.Index)))
            report.Add("unlabelled-region", "closed region holds no room label", null, region.SquareMetres, region.Source);

        var proposals = drafts.Select(d => new BriefRoomProposal(d.Id, d.Name, d.Stated, d.RegionArea, d.Confidence, d.Label.Source, d.AreaSource, d.Region?.Source, d.Notes.ToArray())).ToArray();
        var rooms = drafts.Select(d =>
        {
            var provenance = new BriefProvenance(BriefSource.Document, d.Confidence, Reference(d.Label.Source), page);
            BriefValue<double>? target = d.Stated is { } stated
                ? new BriefValue<double>(stated, new BriefProvenance(BriefSource.Document, d.Confidence, Reference(d.AreaSource!), page))
                : d.RegionArea is { } inferred ? new BriefValue<double>(inferred, new BriefProvenance(BriefSource.Inferred, d.Confidence, Reference(d.Region!.Source), page)) : null;
            return new BriefRoom(d.Id, d.Name, TargetAreaSquareMetres: target, Provenance: provenance);
        }).ToArray();
        var briefName = options.Name is { } given && BriefParser.IsText(given) ? given : Truncate("Brief draft from " + file, 2048);
        var brief = new ProjectBrief(ProjectBrief.CurrentVersion, briefName, new BriefConstraints(), rooms, Array.Empty<BriefAdjacency>());
        return new BriefDraft(file, format, scale, brief, proposals, report.Sorted(), BriefValidator.Validate(brief));
    }

    // P6-97: a full ellipse as a region: EllipseSteps points at equal parameter steps for containment (the polygon lies
    // inside the ellipse) and the exact area pi a b, a and b its semi-axes.
    private static (List<Point2> Points, double AreaUnits)? EllipseRegion(DxfEllipse ellipse, Budget budget)
    {
        var points = new List<Point2>(EllipseSteps);
        for (var k = 0; k < EllipseSteps; k++)
        {
            if (!budget.Spend()) return null;
            points.Add(ellipse.PointAt(2 * Math.PI * k / EllipseSteps));
        }
        var major = ellipse.MajorAxis.Length;
        var area = Math.PI * major * major * ellipse.Ratio;
        if (!double.IsFinite(area))
        {
            // P6-100: a squared semi-axis can overflow while pi a b does not; the length is taken without squares.
            // P6-101: a b first, then pi, so a semi-axis between MaxValue / pi and MaxValue does not overflow pi a.
            var axis = ellipse.MajorAxis;
            var size = Math.Max(Math.Abs(axis.X), Math.Abs(axis.Y));
            var length = size * Math.Sqrt((axis.X / size) * (axis.X / size) + (axis.Y / size) * (axis.Y / size));
            area = Math.PI * (length * (length * ellipse.Ratio));
        }
        if (points.Any(p => !Finite(p))) return null;
        // P6-100: an area that is not finite is returned for the caller to report (region-area-non-finite).
        if (!double.IsFinite(area)) return (points, area);
        if (!(area > 0)) return null;
        return (points, area);
    }

    // P6-114: a hatch as a region. The outer loop is the largest by area of the loops flagged outermost (92 bit 16), else
    // of those flagged external (bit 1), else of all; its flattening (DxfHatchLoop.Flatten) is the polygon for containment.
    // The area is the filled part: the outer loop's exact area minus or plus every other loop whose first point lies
    // inside the outer polygon, by its depth (1 + the other such loops holding that point): style 0 (normal, odd parity)
    // subtracts odd depths and adds even ones, style 1 (outer) subtracts depth 1 only, style 2 (ignore) none. Null when
    // the polygon is not usable or the area is not positive; an area that is not finite is returned for the caller to
    // report (region-area-non-finite). Every loop's edges and every containment test's polygon points count as work.
    private static (List<Point2> Points, double AreaUnits)? HatchRegion(DxfHatch hatch, Budget budget)
    {
        var loops = hatch.Loops;
        var polygons = new List<List<Point2>>(loops.Count);
        var areas = new double[loops.Count];
        for (var i = 0; i < loops.Count; i++)
        {
            if (!budget.Spend(loops[i].Edges.Count + 1)) return null;
            polygons.Add(loops[i].Flatten().ToList());
            areas[i] = Math.Abs(loops[i].SignedArea);
        }
        var outer = -1;
        foreach (var pick in new Func<DxfHatchLoop, bool>[] { l => l.IsOutermost, l => l.IsExternal, _ => true })
        {
            for (var i = 0; i < loops.Count; i++)
                if (pick(loops[i]) && (outer < 0 || areas[i] > areas[outer])) outer = i;
            if (outer >= 0) break;
        }
        if (outer < 0) return null;
        var points = polygons[outer];
        if (points.Count < 3 || points.Any(p => !Finite(p))) return null;
        var area = areas[outer];
        if (hatch.Style != 2)
        {
            var inside = new List<int>();
            for (var i = 0; i < loops.Count; i++)
            {
                if (i == outer || polygons[i].Count == 0) continue;
                if (InPolygon(points, polygons[i][0], budget)) inside.Add(i);
                if (budget.Exhausted) return null;
            }
            foreach (var i in inside)
            {
                var depth = 1;
                foreach (var j in inside)
                    if (j != i && InPolygon(polygons[j], polygons[i][0], budget)) depth++;
                if (budget.Exhausted) return null;
                if (hatch.Style == 1 && depth > 1) continue;
                area += depth % 2 == 1 ? -areas[i] : areas[i];
            }
        }
        if (!double.IsFinite(area)) return (points, area);
        if (!(area > 0)) return null;
        return (points, area);
    }

    // P6-114: even-odd test of a point against a polygon (its vertices count as work).
    private static bool InPolygon(List<Point2> polygon, Point2 point, Budget budget)
    {
        if (!budget.Spend(polygon.Count)) return false;
        var inside = false;
        for (int i = 0, j = polygon.Count - 1; i < polygon.Count; j = i++)
        {
            Point2 a = polygon[i], b = polygon[j];
            if ((a.Y > point.Y) != (b.Y > point.Y) && point.X < (b.X - a.X) * (point.Y - a.Y) / (b.Y - a.Y) + a.X) inside = !inside;
        }
        return inside;
    }

    // P6-98: a closed spline as a region: its flattening (the last point dropped when it repeats the first; otherwise the
    // closing chord joins them) for containment and the shoelace area of that polygon (P6-101: relative to its first point).
    private static (List<Point2> Points, double AreaUnits)? SplineRegion(IReadOnlyList<Point2> flattened)
    {
        var points = flattened.ToList();
        if (points.Count > 1 && points[^1] == points[0]) points.RemoveAt(points.Count - 1);
        double shoelace = 0;
        for (var i = 0; i < points.Count; i++)
            shoelace += Cross(points[i], points[(i + 1) % points.Count], points[0]);
        var area = Math.Abs(shoelace / 2);
        // P6-102: as for a polyline, an extent that overflows while the area does not is taken at half scale.
        if (!double.IsFinite(area) && points.Count > 0)
        {
            double half = 0;
            for (var i = 0; i < points.Count; i++)
                half += Cross(points[i] * 0.5, points[(i + 1) % points.Count] * 0.5, points[0] * 0.5);
            area = points.All(HalvesExactly) ? Math.Abs(half / 2) * 4 : double.PositiveInfinity;
        }
        if (points.Count < 3 || points.Any(p => !Finite(p))) return null;
        // P6-100: an area that is not finite is returned for the caller to report (region-area-non-finite).
        if (!double.IsFinite(area)) return (points, area);
        if (!(area > 0)) return null;
        return (points, area);
    }

    // P6-102: whether halving both coordinates loses nothing (false for an odd subnormal value).
    private static bool HalvesExactly(Point2 p) => (p.X * 0.5) * 2 == p.X && (p.Y * 0.5) * 2 == p.Y;

    // P6-101: the shoelace term of the edge a -> b taken relative to the origin o (the outline's first vertex), so the
    // products are of coordinate differences: an outline far from the drawing origin has a finite area when its own size
    // allows one (a 1 m square at 1e155 is 1 m2). The area is the same up to the last place of rounding.
    private static double Cross(Point2 a, Point2 b, Point2 o) => (a.X - o.X) * (b.Y - o.Y) - (b.X - o.X) * (a.Y - o.Y);

    // P6-102: failure is set when a bulged segment has no finite arc (its centre, radius or a tessellated point is not
    // a finite number); the outline is then returned with an infinite area for the caller to report. P6-103: a vertex
    // that is not a finite number (an insert whose scale overflows can place one) is failure Vertex, checked first, and
    // the outline is returned as its first finite vertex alone (the drawing origin when none is) with an infinite area;
    // an arc whose radius overflows with |bulge| at most NearlyStraightBulge is failure NearlyStraight. Arc points of a
    // segment with |bulge| at most 1 are taken from the chord (DxfGeometry.ArcPoint), so a huge radius keeps them exact.
    // P6-104: a bulged segment whose chord overflows is failure Chord; the segment area is taken from the chord
    // (DxfGeometry.SegmentArea), so a unit square with one bulge 1e-160 or 1e-300 is a region of area 1.
    private static (List<Point2> Points, double AreaUnits)? BuildRegion(DxfPolyline polyline, int index, Budget budget, out OutlineFailure failure)
    {
        failure = OutlineFailure.None;
        if (polyline.Vertices.Any(v => !Finite(v.Point)))
        {
            failure = OutlineFailure.Vertex;
            return (new List<Point2> { polyline.Vertices.Select(v => v.Point).FirstOrDefault(Finite) }, double.PositiveInfinity);
        }
        var points = new List<Point2>();
        double shoelace = 0, segments = 0, halfShoelace = 0, halfSegments = 0;
        var halfExact = true;
        Point2? origin = null;
        foreach (var segment in polyline.Segments())
        {
            if (!Finite(segment.Start) || !Finite(segment.End)) return null;
            if (!budget.Spend()) return null;
            points.Add(segment.Start);
            origin ??= segment.Start;
            shoelace += Cross(segment.Start, segment.End, origin.Value);
            halfShoelace += Cross(segment.Start * 0.5, segment.End * 0.5, origin.Value * 0.5);
            halfExact &= HalvesExactly(segment.Start) && HalvesExactly(segment.End);
            // P6-104: a bulged segment whose chord itself overflows is named for its chord (its centre is then not finite).
            // P6-105: a bulged segment without a finite centre stays refused, not measured from its chord: its segment
            // (DxfGeometry.Segment) has no arc, so every reader of the outline's segments sees a straight edge, and the
            // brief measures only the arcs the segments have. P6-106: the exploder keeps such a bulge under a uniform
            // insert scale (no warning) and draws it straight with arc-drawn-straight only under a non-uniform insert scale.
            // P6-107: a uniform insert scale that takes away a centre the block's segment had (bulge 1e-300 on a unit
            // chord scaled 1e10) keeps the bulge with an arc-centre-lost warning (here an explode-warning), and the
            // outline is refused here as nearly straight; a rotated uniform insert of bulge 1e-310 is refused so, unwarned.
            // A unit square with one bulge 1e-310 is refused so (centre offset and radius 2.5e309 overflow). On an
            // overflowing chord it is not measured at half scale either: on a chord c above MaxValue the segment area is
            // at least about |b| c^2 / 3, finite only for |b| below about 3 / MaxValue, and then the radius at half scale
            // (c / 2) / (4 |b|) is far above MaxValue, so the segment has no centre at half scale too.
            if (segment.Center is null && segment.Bulge != 0 && double.IsFinite(segment.Bulge) && segment.Start != segment.End && failure == OutlineFailure.None)
                failure = !Finite(segment.End - segment.Start) ? OutlineFailure.Chord
                    : Math.Abs(segment.Bulge) <= NearlyStraightBulge ? OutlineFailure.NearlyStraight : OutlineFailure.Arc;
            // P6-102: a centre with a radius that underflows to 0 (or is not finite) is no drawable arc either. P6-104: a
            // finite centre has a finite radius (both are about the chord / (4 bulge)), so this is an underflow: Arc.
            // P6-105: the centre is finite because its offset from the chord midpoint, c / 2 (1 - b^2) / (2 b), is never
            // larger than the radius c (1 + b^2) / (4 |b|) (exactly 0 for bulge 1), so it underflows with the radius: a
            // bulge-1 chord (0,0) -> (5e-324, 5e-324) has its midpoint as centre and a radius of half a subnormal unit, 0.
            if (segment.Center is not null && !(segment.Radius > 0 && double.IsFinite(segment.Radius)) && failure == OutlineFailure.None)
                failure = OutlineFailure.Arc;
            if (segment.Center is { } center && segment.Radius > 0 && double.IsFinite(segment.Radius))
            {
                var sweep = 4 * Math.Atan(segment.Bulge);
                // P6-104: the segment area from the chord, without squaring the radius (R^2 overflows for a unit chord with
                // bulge 1e-160 while theta - sin theta is 0, which made the area NaN).
                segments += DxfGeometry.SegmentArea(segment.Start, segment.End, segment.Bulge);
                halfSegments += DxfGeometry.SegmentArea(segment.Start * 0.5, segment.End * 0.5, segment.Bulge);
                halfExact &= (segment.Radius * 0.5) * 2 == segment.Radius;
                var startAngle = Math.Atan2(segment.Start.Y - center.Y, segment.Start.X - center.X);
                for (var k = 1; k < ArcSteps; k++)
                {
                    if (!budget.Spend()) return null;
                    // P6-103: up to half a turn the point is taken from the chord, not centre + radius (cos, sin).
                    if (Math.Abs(segment.Bulge) <= 1)
                    {
                        points.Add(DxfGeometry.ArcPoint(segment.Start, segment.End, segment.Bulge, (double)k / ArcSteps));
                        continue;
                    }
                    var angle = startAngle + sweep * k / ArcSteps;
                    points.Add(new Point2(center.X + segment.Radius * Math.Cos(angle), center.Y + segment.Radius * Math.Sin(angle)));
                }
            }
        }
        var area = Math.Abs(shoelace / 2 + segments);
        // P6-102: an outline whose extent (a coordinate difference or a product of two) overflows while its area does
        // not: the area is taken at half scale and multiplied by 4 (exact, as halving is unless a value is subnormal).
        // A value that does not halve exactly (subnormal) would make that area wrong: it is then not computed (reported).
        if (!double.IsFinite(area)) area = halfExact ? Math.Abs(halfShoelace / 2 + halfSegments) * 4 : double.PositiveInfinity;
        // P6-102: an arc that cannot be drawn is not dropped silently: the outline is reported, never a straight-sided region.
        if (points.Any(p => !Finite(p)) && failure == OutlineFailure.None) failure = OutlineFailure.Arc;
        if (failure != OutlineFailure.None) return (points, double.PositiveInfinity);
        if (points.Count < 3) return null;
        // P6-100: an area that is not finite is returned for the caller to report (region-area-non-finite).
        if (!double.IsFinite(area)) return (points, area);
        if (!(area > 0)) return null;
        return (points, area);
    }

    // Even-odd ray casting against the tessellated outline.
    private static bool Contains(Region region, Point2 point, Budget budget)
    {
        if (point.X < region.MinX || point.X > region.MaxX || point.Y < region.MinY || point.Y > region.MaxY) return false;
        var inside = false;
        var points = region.Points;
        for (int i = 0, j = points.Count - 1; i < points.Count; j = i++)
        {
            if (!budget.Spend()) return false;
            var a = points[i];
            var b = points[j];
            if ((a.Y > point.Y) != (b.Y > point.Y) && point.X < (b.X - a.X) * (point.Y - a.Y) / (b.Y - a.Y) + a.X) inside = !inside;
        }
        return inside;
    }

    private static bool HasRoomWord(string label, HashSet<string> words, List<string> phrases)
    {
        var folded = Fold(label);
        foreach (var phrase in phrases)
            if ((" " + folded + " ").Contains(" " + phrase + " ", StringComparison.Ordinal)) return true;
        foreach (var token in folded.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (words.Contains(token)) return true;
            if (token.Length > 3 && token.EndsWith('s') && words.Contains(token[..^1])) return true;
            if (token.Length > 4 && token.EndsWith("es", StringComparison.Ordinal) && words.Contains(token[..^2])) return true;
        }
        return false;
    }

    // Lowercase, accents removed, every non-letter-or-digit run a single space.
    private static string Fold(string text)
    {
        var decomposed = text.ToLowerInvariant().Normalize(NormalizationForm.FormD);
        var builder = new StringBuilder(decomposed.Length);
        foreach (var ch in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark) continue;
            builder.Append(ch is >= 'a' and <= 'z' or >= '0' and <= '9' ? ch : ' ');
        }
        return string.Join(' ', builder.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }

    private static bool IsRoomBlock(string name)
    {
        foreach (var token in Fold(name).Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            foreach (var part in token.Split(Digits, StringSplitOptions.RemoveEmptyEntries))
            {
                var word = part.Length > 3 && part.EndsWith("tag", StringComparison.Ordinal) ? part[..^3] : part.Length > 3 && part.StartsWith("tag", StringComparison.Ordinal) ? part[3..] : part;
                if (RoomBlockWords.Contains(word)) return true;
            }
        }
        return false;
    }

    private static readonly char[] Digits = { '0', '1', '2', '3', '4', '5', '6', '7', '8', '9' };

    private static string TagKey(string tag) => Fold(tag).Replace(" ", "", StringComparison.Ordinal);

    // Room id stem of a label, also the P6-08 BriefPlanner duplicate-group key.
    // Latin labels: Fold with spaces as '-', at most MaxSlugLength characters ("room" when nothing is left).
    // P6-11 fallback: when Fold leaves only unit words and digits (or nothing) and the label holds a script word (a
    // ScriptKey token, not a ScriptUnitWords entry, with at least two letters of a non-Latin script: Greek, Cyrillic,
    // Armenian, Hebrew, Arabic, Indic, Thai, Georgian, Hangul, Kana, Han; see IsScriptLetter), the stem is "room_" + the
    // first 16 lowercase hex digits of SHA-256 over the UTF-8 of ScriptKey(label). It is a hash rather than a
    // transliteration so that no culture- or table-dependent romanisation is needed; it is deterministic and
    // culture-invariant (invariant lowercasing, Unicode normalisation; no current culture); case, punctuation and Greek
    // accent variants ("Кухня"/"КУХНЯ.", "Σαλόνι"/"ΣΑΛΟΝΙ", "Χώρος"/"ΧΩΡΟΣ") share it, so they group as duplicate-label
    // here and in BriefPlanner exactly like Latin slugs; and it cannot collide with a Latin slug, which only ever holds
    // [a-z0-9-] and never '_'. Symbols and stray letters (Ø from %%c, ordinals º/ª, ß, µ, a lone α, Δ or Σ) are not a
    // script word, so such texts are still not labels, as before P6-11. Every label that had a Latin slug before P6-11
    // keeps it (such a label always has a non-unit Latin token). Known limitation: mixed-script labels therefore slug
    // to their Latin part only, so "Кухня WC" and "Ванная WC" are both "wc" and group as duplicate-label.
    internal static string Slug(string name)
    {
        var folded = Fold(name);
        if (UnitsOnly(folded) && HasScriptWord(name)) return ScriptSlug(name);
        var slug = folded.Replace(' ', '-');
        if (slug.Length > MaxSlugLength) slug = slug[..MaxSlugLength].TrimEnd('-');
        return slug.Length == 0 ? "room" : slug;
    }

    private static string? Label(string rest, int maxLength, int maxWords)
    {
        var label = Collapse(rest).Trim(LabelTrim);
        if (label.Length == 0 || label.Length > maxLength || !label.EnumerateRunes().Any(Rune.IsLetter)) return null;
        if (label.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length > maxWords) return null;
        // Letters that are only units ("120 sq ft", "3 x 4 m", "12 м²") do not make a label. P6-11: a script word (see
        // Slug) also makes one.
        if (UnitsOnly(Fold(label)) && !HasScriptWord(label)) return null;
        return label;
    }

    private static bool UnitsOnly(string folded) => folded.Split(' ', StringSplitOptions.RemoveEmptyEntries).All(t => UnitWords.Contains(t) || t.All(char.IsAsciiDigit));

    private static bool HasScriptWord(string text)
    {
        foreach (var token in ScriptKey(text).Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (ScriptUnitWords.Contains(token)) continue;
            var letters = 0;
            foreach (var rune in token.EnumerateRunes())
                if (IsScriptLetter(rune) && ++letters >= 2) return true;
        }
        return false;
    }

    // A letter of a non-Latin script block (Latin-1 symbols such as Ø, º, ª, ß and µ are not).
    private static bool IsScriptLetter(Rune rune) => Rune.IsLetter(rune) && rune.Value is
        >= 0x0370 and <= 0x03FF or >= 0x1F00 and <= 0x1FFF // Greek
        or >= 0x0400 and <= 0x052F or >= 0x1C80 and <= 0x1C8F or >= 0x2DE0 and <= 0x2DFF or >= 0xA640 and <= 0xA69F // Cyrillic
        or >= 0x0530 and <= 0x08FF // Armenian, Hebrew, Arabic, Syriac, Thaana
        or >= 0x0900 and <= 0x0DFF // Indic
        or >= 0x0E00 and <= 0x0EFF // Thai, Lao
        or >= 0x10A0 and <= 0x10FF or >= 0x1C90 and <= 0x1CBF // Georgian
        or >= 0x1100 and <= 0x11FF or >= 0x3130 and <= 0x318F or >= 0xAC00 and <= 0xD7AF // Hangul
        or >= 0x3040 and <= 0x30FF or >= 0x31F0 and <= 0x31FF // Kana
        or >= 0x3400 and <= 0x4DBF or >= 0x4E00 and <= 0x9FFF or >= 0xF900 and <= 0xFAFF or >= 0x20000 and <= 0x3FFFF; // Han

    private static bool IsGreek(Rune rune) => rune.Value is >= 0x0370 and <= 0x03FF or >= 0x1F00 and <= 0x1FFF;

    // Invariant lowercase label decomposed (NFD); combining marks after a Greek letter dropped (tonos, dialytika, as
    // Fold drops Latin accents) and final sigma as sigma, so Greek case variants match; other marks (Cyrillic й's breve,
    // Indic vowel signs) kept; letters, decimal digits and kept marks retained, every other run one space; recomposed
    // (NFC), so decomposed and precomposed input give the same key.
    private static string ScriptKey(string text)
    {
        var builder = new StringBuilder(text.Length);
        var afterGreek = false;
        foreach (var rune in text.ToLowerInvariant().Normalize(NormalizationForm.FormD).EnumerateRunes())
        {
            var category = Rune.GetUnicodeCategory(rune);
            if (category == UnicodeCategory.NonSpacingMark && afterGreek) continue;
            var current = rune.Value == 0x03C2 ? new Rune(0x03C3) : rune;
            if (Rune.IsLetter(current)) { builder.Append(current.ToString()); afterGreek = IsGreek(current); }
            else if (Rune.IsDigit(current) || category is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark) builder.Append(current.ToString());
            else { builder.Append(' '); afterGreek = false; }
        }
        return string.Join(' ', builder.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries)).Normalize(NormalizationForm.FormC);
    }

    private static string ScriptSlug(string name) =>
        "room_" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(ScriptKey(name))), 0, 8).ToLowerInvariant();

    // "1.234,5" and "1,234.5": the last separator is decimal and the others group thousands; a lone separator is decimal.
    private static bool TryNumber(string token, out double value)
    {
        var comma = token.LastIndexOf(',');
        var dot = token.LastIndexOf('.');
        string normalized;
        if (comma >= 0 && dot >= 0) normalized = comma > dot ? token.Replace(".", "", StringComparison.Ordinal).Replace(',', '.') : token.Replace(",", "", StringComparison.Ordinal);
        else normalized = token.Replace(',', '.');
        return double.TryParse(normalized, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out value) && double.IsFinite(value);
    }

    // Lone surrogates to U+FFFD, carriage returns to newlines, other control characters to spaces.
    private static string Sanitize(string text)
    {
        var builder = new StringBuilder(text.Length);
        for (var i = 0; i < text.Length; i++)
        {
            var ch = text[i];
            if (char.IsHighSurrogate(ch) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1])) { builder.Append(ch).Append(text[++i]); continue; }
            if (char.IsSurrogate(ch)) builder.Append('�');
            else if (ch == '\r' || ch == '\n') builder.Append('\n');
            else if (char.IsControl(ch)) builder.Append(' ');
            else builder.Append(ch);
        }
        return builder.ToString();
    }

    private static string Collapse(string text) => string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    private static string Display(string text) => Collapse(Sanitize(text));

    private static string Truncate(string text, int length)
    {
        if (text.Length <= length) return text;
        var cut = char.IsHighSurrogate(text[length - 1]) ? length - 1 : length;
        return text[..cut];
    }

    private static string Reference(BriefTextSource source)
    {
        var builder = new StringBuilder(source.SourceFile);
        if (source.Page is { } page) builder.Append(" page ").Append(I(page));
        else builder.Append(" line ").Append(I(source.Line));
        if (source.Handle is { } handle) builder.Append(" handle ").Append(handle);
        builder.Append(' ').Append(source.EntityType);
        if (source.Tag is { } tag) builder.Append(" tag ").Append(tag);
        if (source.Text is { } text) builder.Append(" \"").Append(text).Append('"');
        return Truncate(builder.ToString(), BriefParser.MaxStringChars);
    }

    private static void Validate(BriefExtractOptions options)
    {
        static void Require(bool condition, string name, string rule) { if (!condition) throw new ArgumentOutOfRangeException(name, name + " must be " + rule); }
        Require(double.IsFinite(options.PairDistanceTextHeights) && options.PairDistanceTextHeights >= 0, nameof(options.PairDistanceTextHeights), "finite and non-negative");
        Require(double.IsFinite(options.AreaMismatchTolerance) && options.AreaMismatchTolerance >= 0, nameof(options.AreaMismatchTolerance), "finite and non-negative");
        Require(double.IsFinite(options.MinRegionAreaSquareMetres) && options.MinRegionAreaSquareMetres >= 0, nameof(options.MinRegionAreaSquareMetres), "finite and non-negative");
        Require(double.IsFinite(options.MaxAreaSquareMetres) && options.MaxAreaSquareMetres > 0, nameof(options.MaxAreaSquareMetres), "finite and positive");
        Require(options.MaxTexts >= 1, nameof(options.MaxTexts), "at least 1");
        Require(options.MaxTextLength is >= 1 and <= MaxReadLength, nameof(options.MaxTextLength), "within 1..4096");
        Require(options.MaxLabelLength is >= 1 and <= BriefParser.MaxStringChars, nameof(options.MaxLabelLength), "within 1..2048");
        Require(options.MaxLabelWords >= 1, nameof(options.MaxLabelWords), "at least 1");
        Require(options.MaxRegions >= 0, nameof(options.MaxRegions), "non-negative");
        Require(options.MaxRegionVertices >= 0, nameof(options.MaxRegionVertices), "non-negative");
        Require(options.MaxWork >= 1, nameof(options.MaxWork), "at least 1");
        Require(options.MaxUncertainties >= 1, nameof(options.MaxUncertainties), "at least 1");
        Require(options.MaxPairCandidates >= 0, nameof(options.MaxPairCandidates), "non-negative");
        Require(options.MetresPerUnit is null || (double.IsFinite(options.MetresPerUnit.Value) && options.MetresPerUnit.Value > 0), nameof(options.MetresPerUnit), "null or finite and positive");
        ArgumentNullException.ThrowIfNull(options.RoomWords);
    }

    private static bool Finite(Point2 p) => double.IsFinite(p.X) && double.IsFinite(p.Y);
    private static string I(int value) => value.ToString(CultureInfo.InvariantCulture);
    private static string F(double value) => value.ToString("R", CultureInfo.InvariantCulture);

    private sealed class TextItem
    {
        public TextItem(int order, BriefTextSource source, double height, string? label, double? area, bool ambiguous)
        {
            Ambiguous = ambiguous;
            Order = order;
            Source = source;
            Height = height;
            Label = label;
            Area = area;
        }

        public int Order { get; }
        public BriefTextSource Source { get; }
        public double Height { get; }
        public string? Label { get; }
        public double? Area { get; }
        public bool Ambiguous { get; }
        public List<Region> Containing { get; } = new();
        public Region? Smallest { get; set; }
        public bool InVocabulary { get; set; }
        public bool Kept { get; set; }
        public TextItem? PairedArea { get; set; }
        public TextItem? PairedTo { get; set; }
        public string? Group { get; init; }
        public TagRole Role { get; init; }
        public bool Unitless { get; init; }
        public bool SquareFeet { get; init; }
        public bool AttributeArea { get; set; }
    }

    private enum TagRole { None, Name, Area }

    // P6-103: why a closed polyline is reported region-area-non-finite instead of becoming a region.
    private enum OutlineFailure { None, Vertex, Chord, NearlyStraight, Arc }

    private sealed record Region(int Index, BriefTextSource Source, IReadOnlyList<Point2> Points, double MinX, double MinY, double MaxX, double MaxY, double AreaUnits, double? SquareMetres);

    private sealed class Draft
    {
        public Draft(string id, string name, TextItem label)
        {
            Id = id;
            Name = name;
            Label = label;
        }

        public string Id { get; }
        public string Name { get; }
        public TextItem Label { get; }
        public double Confidence { get; set; } = 1;
        public double? Stated { get; set; }
        public BriefTextSource? AreaSource { get; set; }
        public Region? Region { get; set; }
        public double? RegionArea { get; set; }
        public bool Duplicated { get; set; }
        public List<string> Notes { get; } = new();
    }

    private sealed class Budget
    {
        private long _left;
        private readonly Report _report;

        public Budget(long limit, Report report)
        {
            _left = limit;
            _report = report;
        }

        public bool Exhausted { get; private set; }

        // P6-98: units at once (a spline's flattened points), stopping at the first unit over the limit.
        public bool Spend(int units)
        {
            for (var k = 0; k < units; k++)
                if (!Spend()) return false;
            return true;
        }

        public bool Spend()
        {
            if (Exhausted) return false;
            if (--_left >= 0) return true;
            Exhausted = true;
            _report.Add("work-limit", "MaxWork reached; the extraction stopped early and is incomplete", null, null);
            return false;
        }
    }

    private sealed class Report
    {
        private readonly int _max;
        private readonly List<BriefExtractUncertainty> _items = new();
        private bool _capped;
        private int _counted;

        public Report(int max) => _max = max;

        public void Add(string code, string message, string? roomId, double? value, params BriefTextSource[] sources)
        {
            // Limit and scale entries are always kept and do not count against the cap.
            var always = AlwaysReported.Contains(code);
            if (!always && _counted >= _max) { _capped = true; return; }
            if (!always) _counted++;
            _items.Add(new BriefExtractUncertainty(code, message, roomId, value, sources));
        }

        public IReadOnlyList<BriefExtractUncertainty> Sorted()
        {
            var sorted = _items.OrderBy(u => u.Code, StringComparer.Ordinal).ToList();
            if (_capped) sorted.Add(new BriefExtractUncertainty("uncertainty-limit", "more than " + _max.ToString(CultureInfo.InvariantCulture) + " uncertainties; the report is truncated", null, null, Array.Empty<BriefTextSource>()));
            return sorted;
        }
    }
}

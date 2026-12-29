using Bim.Cad;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Point2 = Bim.Cad.Point2;

// P6-30 block regions under a general extrusion normal, and an ezdxf cross-check of MINSERT cell placement.
//
// Documented choice for a non-axis extrusion normal (pinned here): an INSERT or MINSERT whose extrusion N is not
// parallel to Z (e.g. (0.6,0,0.8) or (0.01,0,1)) is NOT projected to world XY. The rejection depends only on the
// horizontal part of N exceeding 1e-6, not on which arbitrary-axis branch applies; the 1/64 branch (Ax = Wy x N) is
// covered by the OcsFrame axes check against ezdxf and by the placed near-Z insert N1. DxfReader reports it: one ocs-non-planar warning at the entity's line and a typed
// Unsupported entry (handle, INSERT, Reason "ocs-non-planar"); DxfExploder places none of its cells, so BriefExtract
// with IncludeBlockRegions takes no region from it (a label at the XY centre the projection reading would give gets no
// region and an area-missing uncertainty). A normal within 1e-6 of +-Z (here (2e-7,0,-1), also the 1/64 branch) is
// kept and placed through the computed arbitrary axes, including the elevation (group 30) times N.
//
// ezdxf cross-check: tests/cad/tools/minsert_ezdxf_centres.py (its --check runs in CI since P6-46) builds the same block
// and inserts with ezdxf 1.4.2 (MIT; tag v1.4.2, commit 8240df5793daf2fd7db95d118a78e17ec92043ec, imported from a
// source checkout under Python 3 with numpy 2.5.3) and prints, per MINSERT cell (Insert.multi_insert, row-major), the
// four WCS corners of the cell's outline (virtual_entities + ezdxf.path.make_path) and their mean; and the OCS axes
// ezdxf.math.OCS gives for the normals used. Those values are the constants below; DxfReader + DxfExploder, and
// OcsFrame, must equal them within 1e-6. Cases: R1 rotated 30 scaled 2x1.5; S1 rotated 135 with mirroring X scale
// -1.25 and negative row spacing; M1 in the mirrored OCS (0,0,-1) rotated 45; N1 near-Z mirrored (2e-7,0,-1) at
// elevation 500 rotated 60, Y scale 2. Block RECT has base point (100,50). Unit-tested evidence only.
//
// P6-32 (sections RunBulge and RunCli below):
//   * Bulge outline and nested chains under near +-Z normals: BulgeDrawing() (block ARCH, base (50,20), closed
//     LWPOLYLINE with bulges 0.4 and -0.25; block NEST, base (10,10), holding INSERT NA of ARCH and INSERT NB of ARCH
//     under near -Z (1e-7,0,-1)) placed through B1 (ARCH under (2e-7,-1e-7,-1), elevation 300, X scale -2, 40 deg),
//     C1 (NEST under near +Z (-3e-7,4e-7,1), 15 deg, scale 0.8) and MINSERT D1 (NEST under (0,2e-7,-1), -30 deg, two
//     columns 9000 apart). Each of the seven outlines' WCS corners and segment midpoints (the arc midpoint for a bulged
//     segment, so bulge sign and size are both checked) equal ezdxf 1.4.2 (same offline generator, P6-32 section)
//     within 1e-6; the bulges survive (no arc-tessellated warning) and flip sign under the mirroring placements.
//   * cad-brief CLI pin: the P6-30 Drawing() through the real Release CLI (interfaces/cli Bim.Cli.dll, built by
//     scripts/verify.ps1 before tests/cad runs) with and without --include-block-regions writes exactly the bytes of the
//     same document built in process (P6-41: through CadBriefDocument.FromDxf, as the CLI); both digests pinned.
//   * Documented limit (pinned): the dropped tilted inserts' ocs-non-planar reader warnings are NOT in the brief's
//     uncertainty list. BriefExtract reports only explode warnings, never DxfDrawing.Warnings/Unsupported, and adding
//     them would change existing brief bytes: the checked-in minsert-ocs.dxf already has a dropped INSERT (handle 85,
//     extrusion (0,1,0), ocs-non-planar) and its BriefExtract output is pinned byte for byte (BriefNonAsciiTests digest
//     799C995C1C1F14A7, re-checked here). Callers read the drop from DxfDrawing.Warnings and DxfDrawing.Unsupported.
//
// P6-34 (sections RunBulgeParity, RunChain and RunCliPrecondition at the end):
//   * Bulge sign parity for every D1 cell (both columns, NA and NB), not only D1[0,0].
//   * ChainDrawing(): a near-Z chain three levels deep, every level at a non-zero elevation (E1 > TM > MA: TOP under
//     (-1e-7,3e-7,-1) at z 4000 holding MID under (2e-7,0,1) at z -2500 holding ARCH under (1e-7,2e-7,-1) at z 1500),
//     and a MINSERT with 2 columns and 3 rows inside a chain (F1 > GA: GRID under near +Z holding the MINSERT of ARCH
//     under near -Z). The seven outlines' corners and segment midpoints equal ezdxf 1.4.2 (offline generator, P6-34
//     section: composed Insert.matrix44() of every level, MINSERT cells from multi_insert()) within 1e-6. A nested
//     insertion's block z reaches world XY through the enclosing insert's normal (z times its horizontal part, about
//     1e-3 mm for E1), which a projection that drops the nested elevation misses.
//   * cad-brief CLI precondition: a missing Release Bim.Cli.dll is reported as the named failure "cli precondition"
//     (and the CLI checks are skipped) instead of an unexpected exception; a self-test points it at a missing path.
//   * The brief's exclusion of reader warnings stays the documented limit above; the proposed opt-in is written up in
//     docs/contracts/module-contracts.md (cad-brief section), not implemented.
//
// P6-36 (section RunZ at the end): the near-Z chain remainder. ZDrawing() places the ARCH outline through seven cases,
// each under an enclosing near +-Z normal (where one unit of block z moves world XY by the normal's horizontal part):
// H1 > HM a 2x2 MINSERT at elevation 1800 inside a near +Z insert at elevation 2000; X1 > XE / XF exact -Z (elevation
// -3000) and exact +Z (elevation 2200) nested inserts under a near -Z insert; Z1 > ZA Z scale 2.5 (group 43); K1 BLOCK
// base point z 900; L1 / L2 leaf LWPOLYLINE elevation (group 38) 1200 in +Z and 800 in an exact -Z OCS; W1 > CL all of
// them combined (Z scales 1.5 and 0.8, base z -400, elevations 1000/600, leaf elevation 1200). The eleven outlines'
// corners and segment midpoints equal ezdxf 1.4.2 (offline generator, P6-36 section z_main: composed Insert.matrix44()
// of every level, MINSERT cells from multi_insert(); virtual_entities() agrees within 1e-9 for the cases without a
// MINSERT) within 1e-6. Removing each case's z feature moves its outline by 2.5e-4 (H1) to 9e-4 (X1 > XE) in ezdxf, so
// every case exercises it. H1 and X1 already held after P6-34 (pinned); Z1, K1, L1, L2 and W1 were off by 6e-4, 2.7e-4,
// 3.6e-4, 2.4e-4 and 5.7e-4 before P6-36 made DxfReader keep groups 43, BLOCK 30 and 38 and DxfExploder use them.
//
// P6-38 (section RunLeaf at the end): leaf z under near +-Z inserts. LeafDrawing() places block LZ (a LINE with z
// 1500/-700, CIRCLEs and ARCs in +Z, exact -Z and near -Z OCSs, TEXT in +Z and exact -Z, MTEXT, a constant ATTDEF, the
// P6-30 tilted LWPOLYLINE whose plane is at world z 460, and a heavy POLYLINE) under Q1 (near +Z) and Q2 (near -Z, Z
// scale -1.5), and an ATTRIB at z 1900 of a nested INSERT under Q3 (near -Z). Every point (line ends, centres, arc ends
// and midpoints, insertion points, polyline vertices) equals ezdxf 1.4.2 (generator section P6-38 leaf_main: composed
// Insert.matrix44() applied to the leaf point; the entity's own transform() and, for the ATTRIB, virtual_entities()
// agree within 1e-9) within 1e-6. Since P6-96 that includes the heavy POLYLINE (closed, elevation 800), which was pinned
// as not modelled before. Documented limits pinned: the explode consumes the z members (every placed copy has
// StartZ/EndZ/Elevation 0, model-space entities keep theirs); CadToBimIr's candidate copies drop them (same draft bytes
// at any z). INSERT group 43 = 0 is refused entity-invalid like 41/42 = 0; a negative 43 is kept. A z group that is
// not a finite number reads as 0.
//
// P6-43 (RunCli, reader-options pin): InProcessDocument reads the drawing with CliDxfReadOptions, the in-process copy of
// CadCommand's DXF reader options, and that copy is pinned against interfaces/cli/CadCommand.cs: the source names
// DxfReadOptions and DxfReader. once each, the DXF read is the statement CliDxfRead (MaxInputBytes only) and
// MaxInputBytes is declared once as a product of integers equal to CliMaxInputBytes (32 MiB). How the source is read
// changed in P6-45 (code only, whitespace removed; below); P6-43 itself counted on the source as written.
// Self-tests: an extra reader argument, a commented-out copy beside a changed read and a changed cap are each caught.
// The options are pinned rather than shared because CadCommand reads the input once for cad-draft and cad-brief (the
// reason recorded for the PDF reader options in the cad-brief contract).
// P6-45 (one pin style): the pin reads CadCommand.cs through the same comment/literal stripper as the PDF reader-option
// pin (one stripper, no copy; since P6-49 CodePins.StripCommentsAndLiterals (tests/cad/CodePins.cs), called directly by
// both pins), so the counts are of code only and a comment naming DxfReadOptions or DxfReader. does not fail it; the read is matched as one statement
// with all whitespace removed (a reformatted statement passes; the "dxf" literal is stripped, as the PDF pin strips
// "pdf"); and the always-true self-comparison is replaced by the in-process copy against new DxfReadOptions(cap) with
// the cap parsed from CadCommand.cs, which fails when either side changes. Self-tests: // and /* */ comments naming both
// tokens and the read over several lines pass; a second DxfReader. call in code is caught.
// P6-47 (pin tidy): the pin label named the stripper it used (P6-49 then moved it to the shared helper
// CodePins.StripCommentsAndLiterals (tests/cad/CodePins.cs), and the label names that); the MaxInputBytes= count skips a
// MaxInputBytes == comparison (self-tests: a comparison in code passes, a second assignment is caught); the PDF
// reader-option pin in PdfType3GlyphListTests matches stripped code with all whitespace removed, as this pin does.
//
// P6-44 (section RunJustified at the end): justified TEXT (72 = 1/2/4, 73 != 0) keeps its group 10 point, ezdxf 1.4.2
// places it on group 11 (documented limit, measured and pinned); a non-finite group 30 and 31 on a justified near-Z
// attribute fail at group 30's line; the A1/J1/K1 constants are cross-referenced.
// P6-44 generator check, run in CI since P6-46: the engineering-gates ifc job (Linux, Python 3.12) installs the pinned
// ezdxf==1.4.2 from PyPI into its own venv and, with EZDXF_DISABLE_C_EXT=1 (the pure-Python ezdxf, as in the source
// checkout the constants were made with), runs tests/cad/tools/minsert_ezdxf_centres.py --check, which compares the
// constant rows the generator prints with this file both ways (a row matches by its names and its full number list,
// exact doubles) and exits 1 on any difference or on a planted self-test it does not catch. Offline, the same check:
//     PYTHONPATH=<ezdxf v1.4.2 checkout, commit 8240df57>/src python3 tests/cad/tools/minsert_ezdxf_centres.py --check
// P6-50 (generation environment, pinned by RunJustified and stated the same way in the generator's docstring): the
// constants are the pure-Python ezdxf 1.4.2 values with numpy 2.5.3. Evidence for that generation version: the offline
// environment the generator is run in (re-measured in relay293: Python 3.13.18, numpy 2.5.3, pyparsing 3.3.3,
// typing_extensions 4.16.0, fonttools 4.67.0) reproduces every row, and CI run 45718082997 (main 36398c0, Python
// 3.12.16, pip's numpy==2.5.3, EZDXF_DISABLE_C_EXT=1) reproduced all 164 rows exactly (0 failures). The CI step
// installs ezdxf==1.4.2 numpy==2.5.3 pyparsing==3.3.3 typing_extensions==4.16.0 fonttools==4.69.1 (the other
// dependencies at the versions pip resolved in CI run 45725166224, printed by the step with numpy's). P6-52: offline
// fonttools 4.69.1 matches CI (relay297: with the fonttools tag 4.69.1 source checkout on PYTHONPATH, PyPI being
// blocked offline, the check reproduced all 164 rows, as with 4.67.0). Of the pure-Python run's output, every output
// line but the caught self-tests is annotated, 20 lines an annotation, at most 9 annotations, then one line with the
// count of the lines left over (errors when the run fails, notices otherwise). With the wheel's C extensions four rows
// differ in the last bits: C1>NB, X1>XF, Z1>ZA, W1>CL. They are pinned (C_EXT_DRIFT in the generator): under the C
// extensions a differing row outside them fails that run and the step, named after "new C-extension drift rows: ".
// P6-52: under the C extensions a row drifts only when its name has exactly one generated row not committed and one
// committed row not produced; every other failure (a missing table, an extra, duplicated or unused row, a label) is
// kept beside the drift failures, after "kept under the C extensions: ", and fails; a pinned row that stops drifting is
// named after "pinned C-extension drift rows no longer drifting: ", which the step turns into a warning annotation;
// check_main's C-extension path is self-tested on planted files (a new drift row, a missing table, an extra row, an
// unused row committed, a pinned row that stops drifting). P6-54: a pinned row with kept failures is not named as no
// longer drifting but listed after "; kept as failures: " on the "C-extension drift: " line, self-tested by planting a
// pinned row drifting and committed twice (exit 1, its failures kept). The step's notice prints the CPU model (from
// /proc/cpuinfo) and the exact Python version (all of sys.version). P6-62: the caught self-tests left out of the
// annotations are the lines labelled "self-test planted " (a planted copy) and "self-test checked " (the CLI and
// separator checks, which plant nothing). This paragraph and its copy in the other file are compared whole by
// RunJustified (comment markers, line breaks and the lead-in parenthetical aside).
internal static class MinsertEzdxfTests
{
    private const double Eps = 1e-6;
    private const string FileName = "minsert-ezdxf.dxf";

    private static string F(double value) => value.ToString("R", CultureInfo.InvariantCulture);
    private static bool Near(double a, double b) => Math.Abs(a - b) <= Eps;
    private static string P(Point2 p) => "(" + F(p.X) + "," + F(p.Y) + ")";
    private static string G(string spec) => string.Concat(spec.Split('|').Select(item => { var space = item.IndexOf(' ', StringComparison.Ordinal); return item[..space] + "\n" + item[(space + 1)..] + "\n"; }));
    private static string Text(string handle, double x, double y, string value) => G("0 TEXT|5 " + handle + "|8 ROOM-TEXT|10 " + F(x) + "|20 " + F(y) + "|40 200|1 " + value);

    // Same parameters as CASES and TILTED in tests/cad/tools/minsert_ezdxf_centres.py.
    private static string Drawing() =>
        G("0 SECTION|2 HEADER|9 $INSUNITS|70 4|0 ENDSEC")
        + G("0 SECTION|2 BLOCKS|0 BLOCK|5 B1|8 0|2 RECT|70 0|10 100|20 50|30 0")
        + G("0 LWPOLYLINE|5 B2|8 0|90 4|70 1|10 100|20 50|10 2100|20 50|10 2100|20 1550|10 100|20 1550")
        + G("0 ENDBLK|5 B3|8 0|0 ENDSEC")
        + G("0 SECTION|2 ENTITIES")
        + G("0 INSERT|5 R1|8 ROOMS|2 RECT|10 1000|20 2000|30 0|41 2|42 1.5|50 30|70 3|71 2|44 5000|45 3000")
        + G("0 INSERT|5 S1|8 ROOMS|2 RECT|10 40000|20 2000|30 0|41 -1.25|42 0.75|50 135|70 2|71 3|44 3500|45 -2000")
        + G("0 INSERT|5 M1|8 ROOMS|2 RECT|10 -80000|20 2000|30 0|41 1.5|42 1|50 45|70 3|71 2|44 4000|45 2500|210 0|220 0|230 -1")
        + G("0 INSERT|5 N1|8 ROOMS|2 RECT|10 -120000|20 2000|30 500|41 1|42 2|50 60|70 2|71 2|44 3000|45 4000|210 2e-7|220 0|230 -1")
        + G("0 INSERT|5 T1|8 ROOMS|2 RECT|10 10000|20 50000|30 0|210 0.6|220 0|230 0.8")
        + G("0 INSERT|5 T2|8 ROOMS|2 RECT|10 20000|20 60000|30 0|50 30|70 2|71 2|44 4000|45 3000|210 0.6|220 0|230 0.8")
        + G("0 INSERT|5 T3|8 ROOMS|2 RECT|10 160000|20 40000|30 0|70 2|71 2|44 4000|45 3000|210 0.01|220 0|230 1")
        // Labels at ezdxf cell centres of placed cells, and decoys at the XY centres the projection reading of the
        // tilted inserts would give.
        + Text("L1", 9329.804845413264, 11572.354790610807, "Comedor")
        + Text("L2", 43314.56303681194, 3546.796083845572, "Oficina")
        + Text("L3", 78409.00974233028, 8187.184335382291, "Estudio")
        + Text("L4", 119299.03820567428, 6214.101615137755, "Lavadero")
        + Text("L5", -40600.0, 11000.0, "Despensa")
        + Text("L6", -48919.615242270665, 20491.02540378444, "Deposito")
        + Text("L7", 164991.75061869854, 43750.0, "Baulera")
        + G("0 ENDSEC|0 EOF");

    // ezdxf 1.4.2 cell outlines: (insert path, centre x, centre y, corners x0,y0..x3,y3 in the block's vertex order).
    private static readonly (string Path, double X, double Y, double[] Corners)[] Cells =
    {
        ("R1[0,0]", 2169.5508075688776, 3974.278579257493, new[] { 1000.0, 2000.0, 4464.101615137754, 3999.999999999999, 3339.1016151377553, 5948.557158514986, -124.99999999999977, 3948.5571585149864 }),
        ("R1[0,1]", 6499.677826491071, 6474.278579257493, new[] { 5330.127018922193, 4500.0, 8794.228634059948, 6499.999999999999, 7669.2286340599485, 8448.557158514986, 4205.127018922194, 6448.557158514986 }),
        ("R1[0,2]", 10829.804845413262, 8974.278579257492, new[] { 9660.254037844386, 6999.999999999999, 13124.35565298214, 8999.999999999998, 11999.35565298214, 10948.557158514985, 8535.254037844386, 8948.557158514985 }),
        ("R1[1,0]", 669.5508075688781, 6572.35479061081, new[] { -499.9999999999994, 4598.0762113533165, 2964.1016151377553, 6598.076211353316, 1839.1016151377557, 8546.633369868303, -1624.999999999999, 6546.633369868303 }),
        ("R1[1,1]", 4999.677826491072, 9072.35479061081, new[] { 3830.1270189221937, 7098.0762113533165, 7294.2286340599485, 9098.076211353316, 6169.228634059949, 11046.633369868303, 2705.127018922194, 9046.633369868303 }),
        ("R1[1,2]", 9329.804845413264, 11572.354790610807, new[] { 8160.254037844386, 9598.076211353315, 11624.355652982142, 11598.076211353313, 10499.355652982142, 13546.633369868301, 7035.254037844386, 11546.633369868301 }),
        ("S1[0,0]", 40486.13591206575, 718.3689590993824, new[] { 40000.0, 1999.9999999999998, 41767.76695296637, 232.233047033631, 40972.2718241315, -563.2620818012351, 39204.50487116513, 1204.5048711651339 }),
        ("S1[0,1]", 38011.26217791283, 3193.2426932522985, new[] { 37525.12626584708, 4474.873734152916, 39292.89321881345, 2707.1067811865473, 38497.39808997858, 1911.6116523516812, 36729.63113701221, 3679.37860531805 }),
        ("S1[1,0]", 41900.349474438844, 2132.5825214724773, new[] { 41414.213562373094, 3414.2135623730946, 43181.98051533946, 1646.4466094067257, 42386.485386504595, 850.9514805718595, 40618.718433538226, 2618.7184335382285 }),
        ("S1[1,1]", 39425.47574028593, 4607.456255625394, new[] { 38939.33982822018, 5889.087296526011, 40707.10678118655, 4121.320343559642, 39911.61165235168, 3325.8252147247767, 38143.844699385314, 5093.592167691146 }),
        ("S1[2,0]", 43314.56303681194, 3546.796083845572, new[] { 42828.42712474619, 4828.427124746189, 44596.19407771256, 3060.6601717798208, 43800.69894887769, 2265.1650429449546, 42032.93199591132, 4032.9319959113236 }),
        ("S1[2,1]", 40839.689302659026, 6021.669817998489, new[] { 40353.553390593275, 7303.300858899106, 42121.320343559644, 5535.533905932738, 41325.82521472478, 4740.038777097871, 39558.05826175841, 6507.80573006424 }),
        ("M1[0,0]", 79469.6699141101, 3590.990257669732, new[] { 80000.0, 2000.0, 77878.67965644036, 4121.320343559642, 78939.33982822018, 5181.980515339464, 81060.66017177983, 3060.660171779821 }),
        ("M1[0,1]", 76641.24278936391, 6419.417382415921, new[] { 77171.57287525381, 4828.427124746189, 75050.25253169418, 6949.747468305832, 76110.912703474, 8010.407640085653, 78232.23304703365, 5889.0872965260105 }),
        ("M1[0,2]", 73812.81566461772, 9247.844507162112, new[] { 74343.14575050763, 7656.8542494923795, 72221.82540694799, 9778.174593052023, 73282.4855787278, 10838.834764831843, 75403.80592228746, 8717.5144212722 }),
        ("M1[1,0]", 81237.43686707647, 5358.7572106361, new[] { 81767.76695296637, 3767.766952966369, 79646.44660940673, 5889.087296526011, 80707.10678118655, 6949.747468305833, 82828.4271247462, 4828.42712474619 }),
        ("M1[1,1]", 78409.00974233028, 8187.184335382291, new[] { 78939.33982822018, 6596.194077712559, 76818.01948466054, 8717.5144212722, 77878.67965644036, 9778.174593052023, 80000.00000000001, 7656.85424949238 }),
        ("M1[1,2]", 75580.58261758409, 11015.611460128479, new[] { 76110.912703474, 9424.621202458748, 73989.59235991436, 11545.94154601839, 75050.25253169418, 12606.60171779821, 77171.57287525383, 10485.281374238568 }),
        ("N1[0,0]", 120799.03820567425, 3616.025403784439, new[] { 120000.0000999976, 2000.0, 119000.00009999763, 3732.050807568877, 121598.0763113509, 5232.050807568878, 122598.07631135089, 3500.0000000000005 }),
        ("N1[0,1]", 119299.03820567428, 6214.101615137755, new[] { 118500.00009999763, 4598.0762113533165, 117500.00009999766, 6330.127018922193, 120098.07631135092, 7830.127018922194, 121098.07631135092, 6098.0762113533165 }),
        ("N1[1,0]", 124263.13982081194, 5616.025403784441, new[] { 123464.10171513529, 4000.0000000000014, 122464.10171513532, 5732.050807568879, 125062.17792648857, 7232.0508075688795, 126062.17792648857, 5500.000000000002 }),
        ("N1[1,1]", 122763.13982081198, 8214.101615137755, new[] { 121964.10171513536, 6598.0762113533165, 120964.10171513536, 8330.127018922194, 123562.17792648861, 9830.127018922194, 124562.17792648861, 8098.0762113533165 }),
    };

    // ezdxf.math.OCS axes (ux, uy) of the normals used.
    private static readonly (double[] Normal, double[] Ax, double[] Ay)[] Axes =
    {
        (new[] { 0.6, 0.0, 0.8 }, new[] { 0.0, 1.0, 0.0 }, new[] { -0.8, 0.0, 0.6 }),
        (new[] { 0.01, 0.0, 1.0 }, new[] { 0.9999500037496877, 0.0, -0.009999500037496877 }, new[] { -0.0, 1.0, 0.0 }),
        (new[] { 2e-7, 0.0, -1.0 }, new[] { -0.99999999999998, 0.0, -1.99999999999996e-07 }, new[] { 0.0, 1.0, 0.0 }),
        (new[] { 0.0, 0.0, -1.0 }, new[] { -1.0, 0.0, 0.0 }, new[] { 0.0, 1.0, 0.0 }),
    };

    // Shoelace area in m2 of millimetre corners (independent of the extractor).
    private static double Area(double[] c)
    {
        double twice = 0;
        for (var i = 0; i < 4; i++) twice += c[2 * i] * c[(2 * i + 3) % 8] - c[(2 * i + 2) % 8] * c[2 * i + 1];
        return Math.Abs(twice) / 2 * 1e-6;
    }

    public static void Run(Action<bool, string, string> check)
    {
        void C(bool condition, string name, string detail = "") => check(condition, "minsert-ezdxf " + name, detail);
        var bytes = new UTF8Encoding(false).GetBytes(Drawing());

        // ---------- OcsFrame equals ezdxf's arbitrary axis algorithm ----------
        try
        {
            foreach (var (n, ax, ay) in Axes)
            {
                var record = new DxfRecord("INSERT", 1, new List<DxfPair> { new(210, F(n[0]), 1), new(220, F(n[1]), 1), new(230, F(n[2]), 1) });
                var frame = OcsFrame.Read(record);
                var got = "Ax (" + F(frame.AxisX.X) + "," + F(frame.AxisX.Y) + "," + F(frame.AxisX.Z) + ") Ay (" + F(frame.AxisY.X) + "," + F(frame.AxisY.Y) + "," + F(frame.AxisY.Z) + ") kind " + frame.Kind;
                var ok = Near(frame.AxisX.X, ax[0]) && Near(frame.AxisX.Y, ax[1]) && Near(frame.AxisX.Z, ax[2])
                    && Near(frame.AxisY.X, ay[0]) && Near(frame.AxisY.Y, ay[1]) && Near(frame.AxisY.Z, ay[2]);
                var horizontal = Math.Abs(n[0]) <= 1e-6 && Math.Abs(n[1]) <= 1e-6;
                C(ok && frame.IsHorizontal == horizontal,
                    "OCS axes of N (" + F(n[0]) + "," + F(n[1]) + "," + F(n[2]) + ") equal ezdxf within 1e-6 and the frame is " + (horizontal ? "horizontal" : "tilted"), got);
            }
        }
        catch (Exception error)
        {
            C(false, "OCS unexpected exception", error.GetType().Name + ": " + error.Message);
        }

        // ---------- reader: tilted inserts reported, placed inserts kept ----------
        // T1/T2/T3 are rejected because N's horizontal part exceeds 1e-6 (whatever the axis branch); the 1/64 branch
        // itself is covered by the OcsFrame axes check above and by N1's cells below.
        DxfDrawing? drawing = null;
        try
        {
            drawing = DxfReader.Parse(bytes, FileName);
            var warnings = string.Join(",", drawing.Warnings.Select(w => w.Code + "@" + w.Line.ToString(CultureInfo.InvariantCulture)));
            var unsupported = string.Join(",", drawing.Unsupported.Select(u => u.Handle + ":" + u.EntityType + ":" + u.Reason));
            C(drawing.Warnings.Count == 3 && drawing.Warnings.All(w => w.Code == "ocs-non-planar")
                    && unsupported == "T1:INSERT:ocs-non-planar,T2:INSERT:ocs-non-planar,T3:INSERT:ocs-non-planar"
                    && drawing.Warnings.Select(w => w.Line).SequenceEqual(drawing.Unsupported.Select(u => u.Line)),
                "the INSERT and MINSERTs under (0.6,0,0.8) and (0.01,0,1) are reported (ocs-non-planar warning + typed unsupported at their lines), not projected",
                "warnings " + warnings + " unsupported " + unsupported);
            var inserts = string.Join(",", drawing.Entities.OfType<DxfInsert>().Select(i => i.Provenance.Handle));
            C(inserts == "R1,S1,M1,N1", "the axis-aligned and near-Z inserts are kept", inserts);
        }
        catch (Exception error)
        {
            C(false, "reader unexpected exception", error.GetType().Name + ": " + error.Message);
        }

        // ---------- exploder: every cell equals ezdxf within 1e-6 ----------
        try
        {
            if (drawing is null) throw new InvalidOperationException("no drawing");
            var x = drawing.Explode();
            var outlines = x.Entities.OfType<DxfPolyline>().ToList();
            C(x.Warnings.Count == 0 && outlines.Count == Cells.Length && x.Entities.Count == Cells.Length + 7,
                "22 cell outlines and 7 labels, no explode warnings; nothing from T1/T2/T3",
                outlines.Count.ToString(CultureInfo.InvariantCulture) + " outlines, " + x.Entities.Count.ToString(CultureInfo.InvariantCulture) + " entities, warnings " + string.Join(",", x.Warnings.Select(w => w.Code))
                + " paths " + string.Join(",", outlines.Select(o => string.Join(">", o.Provenance.InsertPath))));
            C(!x.Entities.Any(e => e.Provenance.InsertPath.Any(p => p.StartsWith('T'))), "no exploded entity comes from a tilted insert", "");
            foreach (var (path, cx, cy, corners) in Cells)
            {
                var cell = outlines.Where(o => o.Provenance.InsertPath.Count == 1 && o.Provenance.InsertPath[0] == path).ToList();
                if (cell.Count != 1 || cell[0].Vertices.Count != 4)
                {
                    C(false, path + " outline equals ezdxf", "found " + cell.Count.ToString(CultureInfo.InvariantCulture) + " outlines");
                    continue;
                }
                var v = cell[0].Vertices.Select(vertex => vertex.Point).ToList();
                var mean = new Point2(v.Average(p => p.X), v.Average(p => p.Y));
                var cornersOk = Enumerable.Range(0, 4).All(i => Near(v[i].X, corners[2 * i]) && Near(v[i].Y, corners[2 * i + 1]));
                var worst = Enumerable.Range(0, 4).Max(i => Math.Max(Math.Abs(v[i].X - corners[2 * i]), Math.Abs(v[i].Y - corners[2 * i + 1])));
                C(Near(mean.X, cx) && Near(mean.Y, cy) && cornersOk && cell[0].Closed,
                    path + " cell centre (" + F(cx) + "," + F(cy) + ") and corners equal ezdxf 1.4.2 within 1e-6",
                    "DxfExploder centre " + P(mean) + " corners " + string.Join(";", v.Select(P)) + " max corner error " + F(worst));
            }
        }
        catch (Exception error)
        {
            C(false, "exploder unexpected exception", error.GetType().Name + ": " + error.Message);
        }

        // ---------- BriefExtract block regions ----------
        try
        {
            if (drawing is null) throw new InvalidOperationException("no drawing");
            var draft = BriefExtract.FromDxf(drawing, new BriefExtractOptions { IncludeBlockRegions = true });
            string Show(BriefRoomProposal? room) => room is null ? "null" : room.Id + " region " + (room.Region is { } r ? string.Join(">", r.InsertPath) + " at " + P(r.At) : "none") + " area " + (room.RegionAreaSquareMetres is { } a ? F(a) : "none");
            foreach (var (id, path) in new[] { ("comedor", "R1[1,2]"), ("oficina", "S1[2,0]"), ("estudio", "M1[1,1]"), ("lavadero", "N1[0,1]") })
            {
                var expected = Cells.Single(c => c.Path == path);
                var area = Area(expected.Corners);
                var room = draft.Rooms.FirstOrDefault(r => r.Id == id);
                C(room is { Region: { } region } && region.InsertPath.SequenceEqual(new[] { path }) && Near(region.At.X, expected.X) && Near(region.At.Y, expected.Y)
                        && room.RegionAreaSquareMetres is { } m2 && m2 > 0 && Near(m2, area),
                    id + " takes the region of cell " + path + ": centre and area " + F(area) + " m2 of the ezdxf outline",
                    Show(room));
            }
            foreach (var id in new[] { "despensa", "deposito", "baulera" })
            {
                var room = draft.Rooms.FirstOrDefault(r => r.Id == id);
                C(room is { Region: null, RegionAreaSquareMetres: null } && draft.Uncertainties.Any(u => u.Code == "area-missing" && u.RoomId == id),
                    id + " (label at the XY projection of a tilted insert) gets no region and an area-missing uncertainty",
                    Show(room) + " uncertainties " + string.Join(",", draft.Uncertainties.Where(u => u.RoomId == id).Select(u => u.Code)));
            }
            var without = BriefExtract.FromDxf(drawing);
            C(without.Rooms.Count == 7 && without.Rooms.All(r => r.Region is null), "without IncludeBlockRegions no room has a region",
                string.Join(" | ", without.Rooms.Select(Show)));
        }
        catch (Exception error)
        {
            C(false, "brief unexpected exception", error.GetType().Name + ": " + error.Message);
        }

        RunBulge(C);
        RunBulgeParity(C);
        RunChain(C);
        RunZ(C);
        RunLeaf(C);
        RunFollow(C);
        RunAligned(C);
        RunJustified(C);
        if (RunCliPrecondition(C)) RunCli(C, bytes);
    }

    // ---------- P6-32: bulge outline and nested chains under near +-Z normals ----------

    // Same parameters as BULGE_* and NEST_INNER in tests/cad/tools/minsert_ezdxf_centres.py.
    private static string BulgeDrawing() =>
        G("0 SECTION|2 HEADER|9 $INSUNITS|70 4|0 ENDSEC")
        + G("0 SECTION|2 BLOCKS|0 BLOCK|5 A0|8 0|2 ARCH|70 0|10 50|20 20|30 0")
        + G("0 LWPOLYLINE|5 A1|8 0|90 4|70 1|10 50|20 20|10 1050|20 20|42 0.4|10 1050|20 820|10 50|20 820|42 -0.25")
        + G("0 ENDBLK|5 A2|8 0")
        + G("0 BLOCK|5 N0|8 0|2 NEST|70 0|10 10|20 10|30 0")
        + G("0 INSERT|5 NA|8 0|2 ARCH|10 300|20 200|30 0|41 1.5|42 1.5|50 25")
        + G("0 INSERT|5 NB|8 0|2 ARCH|10 -2000|20 1500|30 0|41 1.25|42 1.25|50 70|210 1e-7|220 0|230 -1")
        + G("0 ENDBLK|5 N1|8 0|0 ENDSEC")
        + G("0 SECTION|2 ENTITIES")
        + G("0 INSERT|5 B1|8 ROOMS|2 ARCH|10 5000|20 3000|30 300|41 -2|42 2|50 40|210 2e-7|220 -1e-7|230 -1")
        + G("0 INSERT|5 C1|8 ROOMS|2 NEST|10 60000|20 5000|30 0|41 0.8|42 0.8|50 15|210 -3e-7|220 4e-7|230 1")
        + G("0 INSERT|5 D1|8 ROOMS|2 NEST|10 -30000|20 8000|30 0|41 1|42 1|50 -30|70 2|71 1|44 9000|45 0|210 0|220 2e-7|230 -1")
        + G("0 ENDSEC|0 EOF");

    // ezdxf 1.4.2 outlines: (insert path, WCS corners x0,y0..x3,y3 in vertex order, WCS segment midpoints x0,y0..x3,y3
    // with segment k from corner k to corner k+1, the closing segment last). Under C1 ezdxf exploded NB itself (it could
    // not transform the nested near -Z INSERT as a whole); the outline is the same geometry.
    private static readonly (string Path, double[] Corners, double[] Midpoints)[] BulgeOutlines =
    {
        ("B1", new[] { -4999.99993999984, 2999.999969999986, -3467.911053761941, 1714.4247506269135, -2439.450878263473, 2940.0958596172723, -3971.5397645013722, 4225.6710789903445 }, new[] { -4233.95549688089, 2357.2123603134496, -2708.546744214643, 2121.568270022401, -3205.495321382423, 3582.8834693038084, -4332.560963626816, 3484.278002557858 }),
        ("C1>NA", new[] { 60184.75429684144, 5206.866744059306, 61104.007628584266, 5978.211875683091, 60486.931523285304, 6713.614541077251, 59567.67819154249, 5942.269409453465 }, new[] { 60644.38096271285, 5592.539309871199, 60942.55010901364, 6469.328429439978, 60027.304857413896, 6327.9419752653575, 59968.141577366245, 5651.702589918764 }),
        ("C1>NB", new[] { 61229.24161368798, 6563.423504739337, 60655.66517733707, 7382.575549028245, 61310.98681276826, 7841.4366981090825, 61884.56324911916, 7022.284653820174 }, new[] { 60942.45339551252, 6972.999526883791, 60891.55376523652, 7743.070450654889, 61597.77503094371, 7431.860675964628, 61499.54478776848, 6874.769283708647 }),
        ("D1[0,0]>NA", new[] { 29653.85263290251, 8019.544826718887, 28159.56058576489, 7888.811212597402, 28054.973694467702, 9084.244850307474, 29549.26574160532, 9214.978464428956 }, new[] { 28906.7066093337, 7954.178019658144, 27868.18041257428, 8465.610653193, 28802.119718036512, 9149.611657368216, 29452.129982540155, 8604.188284161772 }),
        ("D1[0,0]>NB", new[] { 27531.609446468967, 8295.377851638696, 27314.549224385304, 9526.38754290392, 26329.7414713731, 9352.739365237017, 26546.80169345676, 8121.729673971789 }, new[] { 27423.079335427137, 8910.882697271307, 26787.415712345817, 9636.525004672905, 26438.27158241493, 8737.234519604404, 27017.499547754494, 8331.654731931765 }),
        ("D1[0,1]>NA", new[] { 21859.623998842562, 3519.5448267189745, 20365.331951704942, 3388.81121259749, 20260.745060407753, 4584.244850307561, 21755.03710754537, 4714.978464429045 }, new[] { 21112.477975273752, 3454.178019658232, 20073.95177851433, 3965.610653193088, 21007.89108397656, 4649.611657368303, 21657.901348480205, 4104.188284161861 }),
        ("D1[0,1]>NB", new[] { 19737.380812409025, 3795.3778516387865, 19520.32059032536, 5026.387542904012, 18535.512837313156, 4852.739365237108, 18752.57305939682, 3621.729673971881 }, new[] { 19628.85070136719, 4410.8826972714, 18993.187078285868, 5136.525004672995, 18644.04294835499, 4237.234519604494, 19223.270913694552, 3831.654731931857 }),
    };

    // The midpoint of the segment from a to b with bulge (tan of a quarter of the included angle, positive
    // counter-clockwise): the chord midpoint moved by bulge/2 times the chord turned clockwise.
    private static Point2 SegmentMidpoint(Point2 a, Point2 b, double bulge) =>
        new((a.X + b.X) / 2 + bulge / 2 * (b.Y - a.Y), (a.Y + b.Y) / 2 - bulge / 2 * (b.X - a.X));

    private static void RunBulge(Action<bool, string, string> c)
    {
        try
        {
            var drawing = DxfReader.Parse(new UTF8Encoding(false).GetBytes(BulgeDrawing()), "bulge-ezdxf.dxf");
            var x = drawing.Explode();
            var outlines = x.Entities.OfType<DxfPolyline>().ToList();
            var paths = string.Join(",", outlines.Select(o => string.Join(">", o.Provenance.InsertPath)));
            c(drawing.Warnings.Count == 0 && drawing.Unsupported.Count == 0 && x.Warnings.Count == 0 && outlines.Count == BulgeOutlines.Length
                    && paths == string.Join(",", BulgeOutlines.Select(o => o.Path)),
                "bulge: near +-Z inserts B1, C1, D1 and nested NB are kept; seven outlines, bulges not tessellated",
                "reader warnings " + string.Join(",", drawing.Warnings.Select(w => w.Code)) + " explode warnings " + string.Join(",", x.Warnings.Select(w => w.Code)) + " paths " + paths);
            foreach (var (path, corners, midpoints) in BulgeOutlines)
            {
                var outline = outlines.Where(o => string.Join(">", o.Provenance.InsertPath) == path).ToList();
                if (outline.Count != 1 || outline[0].Vertices.Count != 4 || !outline[0].Closed)
                {
                    c(false, "bulge: " + path + " outline equals ezdxf", "found " + outline.Count.ToString(CultureInfo.InvariantCulture) + " outlines");
                    continue;
                }
                var v = outline[0].Vertices;
                var mids = Enumerable.Range(0, 4).Select(i => SegmentMidpoint(v[i].Point, v[(i + 1) % 4].Point, v[i].Bulge)).ToList();
                var worst = Enumerable.Range(0, 4).Max(i => new[]
                {
                    Math.Abs(v[i].Point.X - corners[2 * i]), Math.Abs(v[i].Point.Y - corners[2 * i + 1]),
                    Math.Abs(mids[i].X - midpoints[2 * i]), Math.Abs(mids[i].Y - midpoints[2 * i + 1]),
                }.Max());
                c(worst <= Eps && v[0].Bulge == 0 && v[2].Bulge == 0 && v[1].Bulge != 0 && v[3].Bulge != 0,
                    "bulge: " + path + " corners and segment (arc) midpoints equal ezdxf 1.4.2 within 1e-6",
                    "corners " + string.Join(";", v.Select(p => P(p.Point))) + " bulges " + string.Join(";", v.Select(p => F(p.Bulge)))
                    + " midpoints " + string.Join(";", mids.Select(P)) + " max error " + F(worst));
            }
            // Bulge sign: B1 is mirrored twice (near -Z and X scale -2), so it keeps 0.4/-0.25; NB under C1 (near +Z) is
            // mirrored once (its own near -Z) and flips; NA under D1 (near -Z) flips; NB under D1 is mirrored twice.
            string Bulges(string path) => string.Join("/", outlines.Single(o => string.Join(">", o.Provenance.InsertPath) == path).Vertices.Where(p => p.Bulge != 0).Select(p => F(p.Bulge)));
            var signs = string.Join(" ", new[] { "B1", "C1>NA", "C1>NB", "D1[0,0]>NA", "D1[0,0]>NB" }.Select(p => p + "=" + Bulges(p)));
            c(signs == "B1=0.4/-0.25 C1>NA=0.4/-0.25 C1>NB=-0.4/0.25 D1[0,0]>NA=-0.4/0.25 D1[0,0]>NB=0.4/-0.25",
                "bulge: the bulge sign follows the parity of the mirrors in the chain", signs);
        }
        catch (Exception error)
        {
            c(false, "bulge unexpected exception", error.GetType().Name + ": " + error.Message);
        }
    }

    // ---------- P6-32: cad-brief CLI pin and the dropped inserts' reader warnings ----------

    // First 16 hex digits of the SHA-256 of the cad-brief document of Drawing() (with / without the flag), and the
    // in-process uncertainty codes; measured in CI by the P6-32 probe run 44825236825 (identical on Linux and Windows).
    // P6-101: the shoelace is taken relative to each outline's first vertex, which changes the last places of the
    // rotated block regions' areas, so PinnedWithFlag was re-measured (run 49506295513, identical on Linux and Windows;
    // before: 8411ECC467B1097C). Probe runs 49511269439 and 49520407019 (main) and 49511290953 and 49520414041 (P6-101)
    // printed the whole document: only region areas differ (room RegionAreaSquareMetres, brief target values,
    // ValueSquareMetres of area-from-region and unlabelled-region, and the area in the area-from-region messages), in the
    // last places: the rooms 9 -> 9.000000000000002, 2.812499999999993 -> 2.8125000000000027, 4.50000000000006 ->
    // 4.500000000000011 and 6 -> 5.999999999999995 m2 (exact: 9, 2.8125, 4.5, 6); over the 22 cells the largest error
    // fell from 6e-14 to 1.1e-14 m2. PinnedWithout has no region and is unchanged.
    private const string PinnedWithFlag = "F8D80851562E080B";
    private const string PinnedWithout = "A8F37BBE600200F5";
    private const string PinnedCodesWithFlag = "area-from-regionx4,area-missingx3,unlabelled-regionx18";
    private const string PinnedCodesWithout = "area-missingx7";

    private static string Hash16(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes))[..16];

    private static string RepoRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
            if (File.Exists(Path.Combine(directory.FullName, "AGENTS.md"))) return directory.FullName;
        throw new DirectoryNotFoundException("repository root with AGENTS.md not found above " + AppContext.BaseDirectory);
    }

    // The document CadCommand writes for a DXF cad-brief without a scale option (interfaces/cli/CadCommand.cs), built in
    // process through the same public entry point (P6-41: CadBriefDocument.FromDxf, then ToUtf8Bytes) with the CLI's
    // 32 MiB reader cap, so no document member or serializer setting is mirrored here. No independent mirror is kept:
    // the CLI digests PinnedWithFlag / PinnedWithout (measured before the builder existed) still pin the bytes, and the
    // P6-39 block of tests/cad/PdfType3GlyphListTests.cs keeps the hand-built mirror for the shared document layout.
    private static byte[] InProcessDocument(byte[] bytes, string file, bool includeBlockRegions)
    {
        var drawing = DxfReader.Parse(bytes, file, CliDxfReadOptions);
        return CadBriefDocument.FromDxf(file, bytes, drawing, new BriefExtractOptions { IncludeBlockRegions = includeBlockRegions }).ToUtf8Bytes();
    }

    // P6-43: the in-process copy of CadCommand's DXF reader options, pinned against CadCommand.cs by ReaderOptionsProblems.
    private const int CliMaxInputBytes = 32 * 1024 * 1024;
    private static readonly DxfReadOptions CliDxfReadOptions = new(CliMaxInputBytes);
    // The DXF read as CadCommand.cs writes it: the self-tests find it by this text and, P6-45, the pin matches it as one
    // statement of stripped code with whitespace squeezed (the "dxf" literal stripped to ""). P6-49: that squeezed form is
    // derived from this one (CodePins), so no hand-written compact copy is kept.
    private const string CliDxfRead = "if (format == \"dxf\") drawing = DxfReader.Parse(bytes, sourceFile, new DxfReadOptions(MaxInputBytes));";
    private const string CliCapPrefix = "public const int MaxInputBytes = ";

    // Null when CadCommand.cs code (comments and literals stripped, P6-45) reads a DXF with exactly the options of
    // CliDxfReadOptions. P6-49: stripped by CodePins.StripCommentsAndLiterals (tests/cad/CodePins.cs, the one stripper
    // shared with the PDF reader-option pin, called directly), counted squeezed at identifier boundaries (CodePins).
    private static string? ReaderOptionsProblems(string source)
    {
        var code = CodePins.Squeeze(CodePins.StripCommentsAndLiterals(source.Replace("\r\n", "\n", StringComparison.Ordinal)));
        var readStatement = CodePins.Squeeze(CodePins.StripCommentsAndLiterals(CliDxfRead));
        var capDeclaration = CodePins.Squeeze(CliCapPrefix);
        var problems = new List<string>();
        if (CodePins.Count(code, "DxfReadOptions") != 1) problems.Add("'DxfReadOptions' x" + CodePins.Count(code, "DxfReadOptions").ToString(CultureInfo.InvariantCulture) + " (want 1)");
        if (CodePins.Count(code, "DxfReader.") != 1) problems.Add("'DxfReader.' x" + CodePins.Count(code, "DxfReader.").ToString(CultureInfo.InvariantCulture) + " (want 1)");
        if (CodePins.Count(code, readStatement) != 1) problems.Add("the DXF read statement is not exactly '" + CliDxfRead + "' (whitespace aside) x" + CodePins.Count(code, readStatement).ToString(CultureInfo.InvariantCulture));
        var capCount = CodePins.Count(code, capDeclaration);
        long? cap = null;
        if (capCount == 1)
        {
            var start = CodePins.IndexOf(code, capDeclaration) + capDeclaration.Length;
            var end = code.IndexOf(';', start);
            var factors = end < 0 ? Array.Empty<string>() : code[start..end].Split('*');
            if (factors.Length > 0 && factors.All(f => f.Length > 0 && f.All(char.IsAsciiDigit) && f.Length < 10))
                cap = factors.Aggregate(1L, (product, f) => product * long.Parse(f, CultureInfo.InvariantCulture));
        }
        // P6-47: assignments only; a MaxInputBytes == comparison reads the cap and is not counted. P6-49: nor is an
        // expression-bodied MaxInputBytes => or another identifier ending in MaxInputBytes (identifier boundary). P6-51:
        // counted by CodePins.Assignments, so a compound assignment (+=, -=, ??= ...) counts too and a comparison
        // (!=, <=, >=) does not.
        var assigned = CodePins.Assignments(code, "MaxInputBytes");
        if (assigned != 1 || cap is null)
            problems.Add("MaxInputBytes assigned x" + assigned.ToString(CultureInfo.InvariantCulture) + ", declared x" + capCount.ToString(CultureInfo.InvariantCulture) + " as " + (cap?.ToString(CultureInfo.InvariantCulture) ?? "unparsed") + " (want one declaration, one integer product)");
        // P6-45: replaces the always-true CliDxfReadOptions == new DxfReadOptions(CliMaxInputBytes); this one compares the
        // in-process copy with the options CadCommand's parsed cap gives, so it fails when either side changes.
        else if (new DxfReadOptions(cap.Value) != CliDxfReadOptions)
            problems.Add("in-process copy " + CliDxfReadOptions + " != CadCommand's DxfReadOptions(MaxInputBytes) with MaxInputBytes as " + cap.Value.ToString(CultureInfo.InvariantCulture));
        return problems.Count > 0 ? string.Join("; ", problems) : null;
    }

    private static void RunCli(Action<bool, string, string> c, byte[] bytes)
    {
        // ---------- P6-43: CadCommand's DXF reader options against the in-process copy ----------
        try
        {
            var cadCommandPath = Path.Combine(RepoRoot(), "interfaces", "cli", "CadCommand.cs");
            var cadCommand = File.Exists(cadCommandPath) ? File.ReadAllText(cadCommandPath) : "";
            c(cadCommand.Length > 0 && ReaderOptionsProblems(cadCommand) is null,
                "p6-43 reader options: CadCommand.cs code (comments and literals stripped, P6-45, by the shared CodePins.StripCommentsAndLiterals, P6-49) reads a DXF with DxfReadOptions(MaxInputBytes) only, the in-process copy equals DxfReadOptions of CadCommand's parsed MaxInputBytes (32 MiB)",
                cadCommandPath + " " + (cadCommand.Length == 0 ? "missing" : ReaderOptionsProblems(cadCommand) ?? "pins hold") + " in-process " + CliDxfReadOptions);
            const string realCall = "new DxfReadOptions(MaxInputBytes)";
            foreach (var (tag, label, drifted, expect) in new[]
            {
                ("p6-43", "an extra reader argument", cadCommand.Replace(realCall, "new DxfReadOptions(MaxInputBytes) with { MaxBytes = 1024 }", StringComparison.Ordinal), "the DXF read statement"),
                ("p6-43", "a commented-out copy beside a changed read", cadCommand.Replace(CliDxfRead, CliDxfRead.Replace("(MaxInputBytes)", "(64 * 1024 * 1024)", StringComparison.Ordinal) + " // " + CliDxfRead, StringComparison.Ordinal), "the DXF read statement"),
                ("p6-43", "a /* */ commented-out copy beside a changed read", cadCommand.Replace(CliDxfRead, CliDxfRead.Replace("(MaxInputBytes)", "(64 * 1024 * 1024)", StringComparison.Ordinal) + " /* " + CliDxfRead + " */", StringComparison.Ordinal), "the DXF read statement"),
                ("p6-43", "a second DxfReader. call in code", cadCommand.Replace(CliDxfRead, CliDxfRead + " var again = DxfReader.Parse(bytes, sourceFile);", StringComparison.Ordinal), "'DxfReader.' x2"),
                ("p6-43", "a changed cap", cadCommand.Replace(CliCapPrefix + "32 * 1024 * 1024;", CliCapPrefix + "16 * 1024 * 1024;", StringComparison.Ordinal), "in-process copy DxfReadOptions { MaxBytes = 33554432 } != CadCommand's DxfReadOptions(MaxInputBytes) with MaxInputBytes as 16777216"),
                // P6-47: the == exclusion of the MaxInputBytes= count does not drop a second assignment.
                ("p6-47", "a second MaxInputBytes assignment in code", cadCommand.Replace(CliDxfRead, "MaxInputBytes = 1024; " + CliDxfRead, StringComparison.Ordinal), "MaxInputBytes assigned x2"),
                // P6-51: a compound assignment (+=, -=, ??=) changes the cap too and counts as an assignment.
                ("p6-51", "a MaxInputBytes += compound assignment in code", cadCommand.Replace(CliDxfRead, "MaxInputBytes += 1024; " + CliDxfRead, StringComparison.Ordinal), "MaxInputBytes assigned x2"),
                ("p6-51", "a MaxInputBytes -= compound assignment in code", cadCommand.Replace(CliDxfRead, "MaxInputBytes -= 1024; " + CliDxfRead, StringComparison.Ordinal), "MaxInputBytes assigned x2"),
                ("p6-51", "a MaxInputBytes ??= compound assignment in code", cadCommand.Replace(CliDxfRead, "MaxInputBytes ??= 1024; " + CliDxfRead, StringComparison.Ordinal), "MaxInputBytes assigned x2"),
            })
                c(cadCommand.Length > 0 && drifted != cadCommand && ReaderOptionsProblems(drifted) is { } caught && caught.Contains(expect, StringComparison.Ordinal),
                    tag + " reader options self-test: " + label + " in CadCommand.cs is caught",
                    drifted == cadCommand ? "self-test anchor not found" : ReaderOptionsProblems(drifted) ?? "not caught");
            // P6-45 self-tests: what must not fail the pin. A // and a /* */ comment naming DxfReadOptions and DxfReader.
            // beside the read, and the read statement reformatted over several lines.
            foreach (var (tag, label, tolerated) in new[]
            {
                ("p6-45", "a // comment naming DxfReadOptions and DxfReader.", cadCommand.Replace(CliDxfRead, "// DxfReader.Parse with DxfReadOptions(MaxInputBytes) (pinned by tests/cad)\n            " + CliDxfRead, StringComparison.Ordinal)),
                ("p6-45", "a /* */ comment naming DxfReadOptions and DxfReader.", cadCommand.Replace(CliDxfRead, CliDxfRead + " /* not DxfReader.ReadFile, no other DxfReadOptions */", StringComparison.Ordinal)),
                ("p6-45", "the read statement reformatted over several lines", cadCommand.Replace(CliDxfRead, "if (format == \"dxf\")\n                drawing = DxfReader.Parse(\n                    bytes,\n                    sourceFile,\n                    new DxfReadOptions( MaxInputBytes ));", StringComparison.Ordinal)),
                // P6-47: a comparison reads MaxInputBytes; it neither declares nor assigns it.
                ("p6-47", "a MaxInputBytes == comparison in code", cadCommand.Replace(CliDxfRead, "var atCap = MaxInputBytes == bytes.Length; " + CliDxfRead, StringComparison.Ordinal)),
                // P6-49: identifier boundaries; another identifier ending in MaxInputBytes is not the cap.
                ("p6-49", "an OtherMaxInputBytes = assignment in code", cadCommand.Replace(CliDxfRead, "var OtherMaxInputBytes = 5; " + CliDxfRead, StringComparison.Ordinal)),
                // P6-49: an expression-bodied MaxInputBytes => (here a property of another type) is not an assignment.
                ("p6-49", "an expression-bodied MaxInputBytes => in code", cadCommand.Replace(CliCapPrefix + "32 * 1024 * 1024;", CliCapPrefix + "32 * 1024 * 1024;\n    private sealed class Limits { public int MaxInputBytes => CadCommand.MaxInputBytes; }", StringComparison.Ordinal)),
                // P6-51: the compound-assignment count does not take a comparison (>=, <=, !=) for an assignment.
                ("p6-51", "MaxInputBytes >=, <= and != comparisons in code", cadCommand.Replace(CliDxfRead, "var bounds = MaxInputBytes >= bytes.Length && MaxInputBytes <= int.MaxValue && MaxInputBytes != 0; " + CliDxfRead, StringComparison.Ordinal)),
            })
                c(cadCommand.Length > 0 && tolerated != cadCommand && ReaderOptionsProblems(tolerated) is null,
                    tag + " reader options self-test: " + label + " in CadCommand.cs does not fail the pin",
                    tolerated == cadCommand ? "self-test anchor not found" : ReaderOptionsProblems(tolerated) ?? "tolerated");
        }
        catch (Exception error)
        {
            c(false, "p6-43 reader options unexpected exception", error.GetType().Name + ": " + error.Message);
        }

        // ---------- documented limit: reader warnings of dropped inserts are not brief uncertainties ----------
        try
        {
            var drawing = DxfReader.Parse(bytes, FileName);
            var dropped = string.Join(",", drawing.Warnings.Select(w => w.Code + "@" + w.Line.ToString(CultureInfo.InvariantCulture)));
            var draft = BriefExtract.FromDxf(drawing, new BriefExtractOptions { IncludeBlockRegions = true });
            var plain = BriefExtract.FromDxf(drawing);
            bool Mentions(BriefDraft d) => d.Uncertainties.Any(u => u.Code.Contains("ocs", StringComparison.Ordinal) || u.Message.Contains("non-planar", StringComparison.Ordinal)
                || u.Message.Contains("extrusion", StringComparison.Ordinal) || u.Sources.Any(s => s.Handle is "T1" or "T2" or "T3" || s.InsertPath.Any(p => p.StartsWith('T'))));
            var codes = string.Join(",", draft.Uncertainties.GroupBy(u => u.Code).Select(g => g.Key + "x" + g.Count().ToString(CultureInfo.InvariantCulture)));
            var plainCodes = string.Join(",", plain.Uncertainties.GroupBy(u => u.Code).Select(g => g.Key + "x" + g.Count().ToString(CultureInfo.InvariantCulture)));
            c(drawing.Warnings.Count == 3 && drawing.Warnings.All(w => w.Code == "ocs-non-planar") && !Mentions(draft) && !Mentions(plain) && codes == PinnedCodesWithFlag && plainCodes == PinnedCodesWithout,
                "limit: the three ocs-non-planar reader warnings of the dropped T1/T2/T3 are not in the brief uncertainty list (codes pinned)",
                "reader " + dropped + " codes with flag " + codes + " without " + plainCodes);

            // The reason: an existing pinned brief already has a dropped tilted INSERT, so surfacing reader warnings
            // would change its bytes.
            var fixture = DxfReader.ReadFile(Path.Combine(RepoRoot(), "tests", "cad", "fixtures", "minsert-ocs.dxf"));
            var ocsBrief = BriefExtract.FromDxf(fixture);
            var unsupported = string.Join(",", fixture.Unsupported.Select(u => u.Handle + ":" + u.EntityType + ":" + u.Reason));
            var digest = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(ocsBrief))))[..16];
            c(fixture.Unsupported.Any(u => u.Handle == "85" && u.EntityType == "INSERT" && u.Reason == "ocs-non-planar") && !Mentions(ocsBrief) && digest == "799C995C1C1F14A7",
                "limit reason: minsert-ocs.dxf drops INSERT 85 as ocs-non-planar and its brief, pinned 799C995C1C1F14A7, does not report it",
                "unsupported " + unsupported + " digest " + digest + " codes " + string.Join(",", ocsBrief.Uncertainties.Select(u => u.Code)));
        }
        catch (Exception error)
        {
            c(false, "limit unexpected exception", error.GetType().Name + ": " + error.Message);
        }

        // ---------- the real cad-brief CLI writes the in-process bytes ----------
        try
        {
            var root = RepoRoot();
            var cliDll = CliDllPath(root);
            var dotnet = Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") is { Length: > 0 } host ? host : "dotnet";
            if (!File.Exists(cliDll)) throw new FileNotFoundException("CLI binary missing (scripts/verify.ps1 builds interfaces/cli first)", cliDll);
            var scratch = Path.Combine(Path.GetTempPath(), "bim-cad-p632-" + Environment.ProcessId.ToString(CultureInfo.InvariantCulture));
            if (Directory.Exists(scratch)) Directory.Delete(scratch, true);
            Directory.CreateDirectory(scratch);
            try
            {
                var input = Path.Combine(scratch, FileName);
                File.WriteAllBytes(input, bytes);
                foreach (var (flag, pinned) in new[] { (true, PinnedWithFlag), (false, PinnedWithout) })
                {
                    var name = flag ? "with --include-block-regions" : "without the flag";
                    var output = Path.Combine(scratch, flag ? "brief-flag.json" : "brief-plain.json");
                    var start = new ProcessStartInfo(dotnet) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, StandardOutputEncoding = new UTF8Encoding(false) };
                    foreach (var argument in new[] { cliDll, "cad-brief", input, output }.Concat(flag ? new[] { "--include-block-regions" } : Array.Empty<string>()))
                        start.ArgumentList.Add(argument);
                    using var process = Process.Start(start) ?? throw new InvalidOperationException("CLI process did not start: " + dotnet);
                    var stdout = process.StandardOutput.ReadToEndAsync();
                    var stderr = process.StandardError.ReadToEndAsync();
                    if (!process.WaitForExit(180000))
                    {
                        try { process.Kill(true); } catch (Exception e) when (e is InvalidOperationException or Win32Exception or NotSupportedException) { }
                        c(false, "cli " + name + " finishes", "timed out");
                        continue;
                    }
                    process.WaitForExit();
                    var envelopeText = stdout.Result.Trim();
                    var written = File.Exists(output) ? File.ReadAllBytes(output) : Array.Empty<byte>();
                    var expected = InProcessDocument(bytes, FileName, flag);
                    var firstDiff = Enumerable.Range(0, Math.Min(written.Length, expected.Length)).FirstOrDefault(i => written[i] != expected[i], -1);
                    var context = firstDiff < 0 ? "" : " cli '" + Encoding.UTF8.GetString(written, firstDiff, Math.Min(120, written.Length - firstDiff)) + "' in-process '" + Encoding.UTF8.GetString(expected, firstDiff, Math.Min(120, expected.Length - firstDiff)) + "'";
                    c(process.ExitCode == 0 && written.Length > 0 && written.AsSpan().SequenceEqual(expected),
                        "cli " + name + ": cad-brief writes exactly the in-process BriefExtract document bytes",
                        "exit " + process.ExitCode.ToString(CultureInfo.InvariantCulture) + " stdout " + envelopeText + " stderr " + stderr.Result.Trim() + " cli " + written.Length.ToString(CultureInfo.InvariantCulture)
                        + " bytes " + (written.Length > 0 ? Hash16(written) : "-") + " in-process " + expected.Length.ToString(CultureInfo.InvariantCulture) + " bytes " + Hash16(expected) + " first difference " + firstDiff.ToString(CultureInfo.InvariantCulture) + context);
                    var envelopeOk = false;
                    try
                    {
                        using var envelope = JsonDocument.Parse(envelopeText);
                        var e = envelope.RootElement;
                        envelopeOk = e.GetProperty("status").GetString() == "succeeded" && e.GetProperty("kind").GetString() == "cad-brief"
                            && e.GetProperty("bytes").GetInt64() == written.LongLength && e.GetProperty("sha256").GetString() == Convert.ToHexString(SHA256.HashData(written))
                            && e.GetProperty("rooms").GetInt32() == 7 && !e.GetProperty("persisted").GetBoolean();
                    }
                    catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException) { }
                    c(envelopeOk, "cli " + name + ": the envelope names the written bytes, their sha256 and 7 rooms", envelopeText);
                    var text = Encoding.UTF8.GetString(written);
                    c(written.Length > 0 && Hash16(written) == pinned && !text.Contains("non-planar", StringComparison.Ordinal) && !text.Contains("ocs-", StringComparison.Ordinal),
                        "cli " + name + ": document digest pinned " + pinned + " and no reader warning in it",
                        "digest " + (written.Length > 0 ? Hash16(written) : "-") + " bytes " + written.Length.ToString(CultureInfo.InvariantCulture));
                }
            }
            finally
            {
                try { Directory.Delete(scratch, true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            }
        }
        catch (Exception error)
        {
            c(false, "cli unexpected exception", error.GetType().Name + ": " + error.Message);
        }
    }

    // ---------- P6-34: bulge sign parity for every D1 cell ----------

    // D1 (NEST under near -Z) mirrors once; NA inside it adds no mirror and NB (near -Z) a second one. Every cell of the
    // MINSERT carries the same parity, so both columns flip NA and keep NB.
    private static void RunBulgeParity(Action<bool, string, string> c)
    {
        try
        {
            var drawing = DxfReader.Parse(new UTF8Encoding(false).GetBytes(BulgeDrawing()), "bulge-ezdxf.dxf");
            var outlines = drawing.Explode().Entities.OfType<DxfPolyline>().ToList();
            foreach (var column in new[] { 0, 1 })
            {
                foreach (var (inner, expected) in new[] { ("NA", "-0.4/0.25"), ("NB", "0.4/-0.25") })
                {
                    var path = "D1[0," + column.ToString(CultureInfo.InvariantCulture) + "]>" + inner;
                    var outline = outlines.Where(o => string.Join(">", o.Provenance.InsertPath) == path).ToList();
                    var got = outline.Count == 1 ? string.Join("/", outline[0].Vertices.Where(v => v.Bulge != 0).Select(v => F(v.Bulge))) : outline.Count.ToString(CultureInfo.InvariantCulture) + " outlines";
                    var mirrors = (inner == "NB" ? 2 : 1).ToString(CultureInfo.InvariantCulture);
                    c(got == expected, "parity: " + path + " (" + mirrors + " mirror(s) in the chain) has bulges " + expected, got);
                }
            }
        }
        catch (Exception error)
        {
            c(false, "parity unexpected exception", error.GetType().Name + ": " + error.Message);
        }
    }

    // ---------- P6-34: a three-level near-Z chain with elevations and a MINSERT inside a chain ----------

    // Same parameters as CHAIN_BLOCKS and CHAIN_CASES in tests/cad/tools/minsert_ezdxf_centres.py.
    private static string ChainDrawing() =>
        G("0 SECTION|2 HEADER|9 $INSUNITS|70 4|0 ENDSEC")
        + G("0 SECTION|2 BLOCKS|0 BLOCK|5 A0|8 0|2 ARCH|70 0|10 50|20 20|30 0")
        + G("0 LWPOLYLINE|5 A1|8 0|90 4|70 1|10 50|20 20|10 1050|20 20|42 0.4|10 1050|20 820|10 50|20 820|42 -0.25")
        + G("0 ENDBLK|5 A2|8 0")
        + G("0 BLOCK|5 M0|8 0|2 MID|70 0|10 10|20 10|30 0")
        + G("0 INSERT|5 MA|8 0|2 ARCH|10 400|20 -300|30 1500|41 1.2|42 1.2|50 35|210 1e-7|220 2e-7|230 -1")
        + G("0 ENDBLK|5 M1|8 0")
        + G("0 BLOCK|5 P0|8 0|2 TOP|70 0|10 -20|20 40|30 0")
        + G("0 INSERT|5 TM|8 0|2 MID|10 2500|20 1200|30 -2500|41 0.9|42 0.9|50 -50|210 2e-7|220 0|230 1")
        + G("0 ENDBLK|5 P1|8 0")
        + G("0 BLOCK|5 G0|8 0|2 GRID|70 0|10 0|20 0|30 0")
        + G("0 INSERT|5 GA|8 0|2 ARCH|10 -600|20 900|30 0|41 0.7|42 0.7|50 10|70 2|71 3|44 1500|45 -1100|210 0|220 1e-7|230 -1")
        + G("0 ENDBLK|5 G1|8 0|0 ENDSEC")
        + G("0 SECTION|2 ENTITIES")
        + G("0 INSERT|5 E1|8 ROOMS|2 TOP|10 70000|20 -15000|30 4000|41 1.1|42 1.1|50 20|210 -1e-7|220 3e-7|230 -1")
        + G("0 INSERT|5 F1|8 ROOMS|2 GRID|10 -60000|20 -20000|30 0|41 1.3|42 1.3|50 25|210 -2e-7|220 1e-7|230 1")
        + G("0 ENDSEC|0 EOF");

    // ezdxf 1.4.2 outlines (generator section P6-34): (insert path, WCS corners x0,y0..x3,y3, WCS segment midpoints).
    private static readonly (string Path, double[] Corners, double[] Midpoints)[] ChainOutlines =
    {
        ("E1>TM>MA", new[] { -71663.43998071413, -12915.705693017644, -71161.36948576615, -11839.01204201814, -72022.72440656577, -11437.355646059777, -72524.79490151376, -12514.049297059284 }, new[] { -71412.40473324014, -12377.35886751789, -71511.71566697428, -11465.912859879038, -72273.75965403976, -11975.70247155953, -72043.91039161915, -12607.208129938515 }),
        ("F1>GA[0,0]", new[] { -59787.543292347225, -18609.977645009283, -60666.53579427026, -18845.50297605258, -60854.9560591049, -18142.308974514137, -59975.96355718186, -17906.783643470844 }, new[] { -60227.03954330874, -18727.74031053093, -60901.38472699527, -18531.590028250284, -60415.45980814338, -18024.54630899249, -59969.65267495685, -18281.933177344396 }),
        ("F1>GA[0,1]", new[] { -61671.098653610876, -19114.674782959195, -62550.09115553392, -19350.200114002488, -62738.51142036855, -18647.00611246405, -61859.51891844551, -18411.480781420756 }, new[] { -62110.5949045724, -19232.437448480843, -62784.94008825892, -19036.287166200196, -62299.01516940703, -18529.243446942404, -61853.208036220494, -18786.630315294304 }),
        ("F1>GA[1,0]", new[] { -59417.432057850645, -19991.25157660265, -60296.42455977367, -20226.77690764594, -60484.84482460831, -19523.582906107502, -59605.852322685256, -19288.05757506421 }, new[] { -59856.92830881216, -20109.014242124296, -60531.27349249868, -19912.86395984365, -60045.348573646785, -19405.820240585854, -59599.54144046025, -19663.207108937757 }),
        ("F1>GA[1,1]", new[] { -61300.987419114295, -20495.94871455256, -62179.979921037324, -20731.474045595856, -62368.400185871964, -20028.280044057414, -61489.40768394893, -19792.754713014125 }, new[] { -61740.48367007581, -20613.711380074208, -62414.82885376233, -20417.56109779356, -61928.90393491044, -19910.51737853577, -61483.096801723914, -20167.904246887672 }),
        ("F1>GA[2,0]", new[] { -59047.32082335405, -21372.525508196013, -59926.31332527709, -21608.05083923931, -60114.73359011172, -20904.85683770087, -59235.741088188675, -20669.331506657578 }, new[] { -59486.81707431557, -21490.28817371766, -60161.16225800209, -21294.137891437018, -59675.2373391502, -20787.094172179226, -59229.43020596367, -21044.481040531125 }),
        ("F1>GA[2,1]", new[] { -60930.87618461771, -21877.22264614593, -61809.86868654074, -22112.74797718922, -61998.28895137538, -21409.55397565078, -61119.29644945233, -21174.028644607486 }, new[] { -61370.37243557922, -21994.985311667573, -62044.71761926575, -21798.835029386926, -61558.79270041386, -21291.791310129134, -61112.985567227326, -21549.178178481037 }),
    };

    private static void RunChain(Action<bool, string, string> c)
    {
        try
        {
            var drawing = DxfReader.Parse(new UTF8Encoding(false).GetBytes(ChainDrawing()), "chain-ezdxf.dxf");
            var x = drawing.Explode();
            var outlines = x.Entities.OfType<DxfPolyline>().ToList();
            var paths = string.Join(",", outlines.Select(o => string.Join(">", o.Provenance.InsertPath)));
            c(drawing.Warnings.Count == 0 && drawing.Unsupported.Count == 0 && x.Warnings.Count == 0 && outlines.Count == ChainOutlines.Length
                    && paths == string.Join(",", ChainOutlines.Select(o => o.Path)),
                "chain: E1>TM>MA and the six F1>GA cells are kept and exploded row-major; bulges not tessellated",
                "reader warnings " + string.Join(",", drawing.Warnings.Select(w => w.Code)) + " explode warnings " + string.Join(",", x.Warnings.Select(w => w.Code)) + " paths " + paths);
            foreach (var (path, corners, midpoints) in ChainOutlines)
            {
                var outline = outlines.Where(o => string.Join(">", o.Provenance.InsertPath) == path).ToList();
                if (outline.Count != 1 || outline[0].Vertices.Count != 4 || !outline[0].Closed)
                {
                    c(false, "chain: " + path + " outline equals ezdxf", "found " + outline.Count.ToString(CultureInfo.InvariantCulture) + " outlines");
                    continue;
                }
                var v = outline[0].Vertices;
                var mids = Enumerable.Range(0, 4).Select(i => SegmentMidpoint(v[i].Point, v[(i + 1) % 4].Point, v[i].Bulge)).ToList();
                var worst = Enumerable.Range(0, 4).Max(i => new[]
                {
                    Math.Abs(v[i].Point.X - corners[2 * i]), Math.Abs(v[i].Point.Y - corners[2 * i + 1]),
                    Math.Abs(mids[i].X - midpoints[2 * i]), Math.Abs(mids[i].Y - midpoints[2 * i + 1]),
                }.Max());
                c(worst <= Eps,
                    "chain: " + path + " corners and segment (arc) midpoints equal ezdxf 1.4.2 within 1e-6",
                    "corners " + string.Join(";", v.Select(p => P(p.Point))) + " bulges " + string.Join(";", v.Select(p => F(p.Bulge)))
                    + " midpoints " + string.Join(";", mids.Select(P)) + " max error " + F(worst));
            }
            // E1 mirrors (near -Z), TM does not, MA does: two mirrors keep 0.4/-0.25. F1 (near +Z) does not mirror and
            // GA (near -Z) does: every GA cell flips.
            foreach (var (path, _, _) in ChainOutlines)
            {
                var outline = outlines.Where(o => string.Join(">", o.Provenance.InsertPath) == path).ToList();
                var got = outline.Count == 1 ? string.Join("/", outline[0].Vertices.Where(p => p.Bulge != 0).Select(p => F(p.Bulge))) : "-";
                var expected = path.StartsWith("E1", StringComparison.Ordinal) ? "0.4/-0.25" : "-0.4/0.25";
                c(got == expected, "chain: " + path + " bulge sign follows the mirror parity (" + expected + ")", got);
            }
        }
        catch (Exception error)
        {
            c(false, "chain unexpected exception", error.GetType().Name + ": " + error.Message);
        }
    }

    // ---------- P6-34: the cad-brief CLI checks' named precondition ----------

    private static string CliDllPath(string root) => Path.Combine(root, "interfaces", "cli", "bin", "Release", "net8.0", "Bim.Cli.dll");

    // Null when the Release Bim.Cli.dll exists, else the named precondition failure (scripts/verify.ps1 builds
    // interfaces/cli in Release before tests/cad runs; running tests/cad alone skips that).
    internal static string? CliPreconditionFailure(string cliDll) =>
        File.Exists(cliDll) ? null : "precondition failed: Release Bim.Cli.dll not found at " + cliDll + " (build interfaces/cli in Release first; scripts/verify.ps1 does)";

    // Reports the precondition as its own named check and returns whether the CLI checks can run.
    private static bool RunCliPrecondition(Action<bool, string, string> c)
    {
        try
        {
            var missing = Path.Combine(Path.GetTempPath(), "bim-cad-p634-" + Environment.ProcessId.ToString(CultureInfo.InvariantCulture), "Release", "Bim.Cli.dll");
            var selfTest = CliPreconditionFailure(missing);
            c(selfTest is not null && selfTest.StartsWith("precondition failed: Release Bim.Cli.dll not found at ", StringComparison.Ordinal) && selfTest.Contains(missing, StringComparison.Ordinal),
                "cli precondition self-test: a missing Release Bim.Cli.dll is named as a precondition failure with its path", selfTest ?? "null");
            var failure = CliPreconditionFailure(CliDllPath(RepoRoot()));
            c(failure is null, "cli precondition: the Release Bim.Cli.dll the cad-brief CLI checks run exists", failure ?? "");
            return failure is null;
        }
        catch (Exception error)
        {
            c(false, "cli precondition unexpected exception", error.GetType().Name + ": " + error.Message);
            return false;
        }
    }

    // ---------- P6-36: MINSERT at elevation, exact under near-Z, Z scale, base z and leaf z ----------

    // Same parameters as Z_BLOCKS and Z_CASES in tests/cad/tools/minsert_ezdxf_centres.py.
    private const string ZArch = "90 4|70 1|10 50|20 20|10 1050|20 20|42 0.4|10 1050|20 820|10 50|20 820|42 -0.25";

    private static string ZDrawing() =>
        G("0 SECTION|2 HEADER|9 $INSUNITS|70 4|0 ENDSEC")
        + G("0 SECTION|2 BLOCKS|0 BLOCK|5 A0|8 0|2 ARCH|70 0|10 50|20 20|30 0")
        + G("0 LWPOLYLINE|5 A1|8 0|" + ZArch) + G("0 ENDBLK|5 A2|8 0")
        + G("0 BLOCK|5 B0|8 0|2 HOLD|70 0|10 5|20 -5|30 0")
        + G("0 INSERT|5 HM|8 0|2 ARCH|10 300|20 -200|30 1800|41 0.6|42 0.6|50 20|70 2|71 2|44 1400|45 -1000|210 1e-7|220 -2e-7|230 -1")
        + G("0 ENDBLK|5 B2|8 0")
        + G("0 BLOCK|5 C0|8 0|2 XHOLD|70 0|10 0|20 0|30 0")
        + G("0 INSERT|5 XE|8 0|2 ARCH|10 -400|20 700|30 -3000|50 40|210 0|220 0|230 -1")
        + G("0 INSERT|5 XF|8 0|2 ARCH|10 2600|20 -900|30 2200|41 0.9|42 0.9|50 -15")
        + G("0 ENDBLK|5 C2|8 0")
        + G("0 BLOCK|5 D0|8 0|2 ZHOLD|70 0|10 0|20 0|30 0")
        + G("0 INSERT|5 ZA|8 0|2 ARCH|10 800|20 600|30 2000|50 30")
        + G("0 ENDBLK|5 D2|8 0")
        + G("0 BLOCK|5 G0|8 0|2 BASEZ|70 0|10 50|20 20|30 900")
        + G("0 LWPOLYLINE|5 G1|8 0|" + ZArch) + G("0 ENDBLK|5 G2|8 0")
        + G("0 BLOCK|5 J0|8 0|2 ELEV|70 0|10 50|20 20|30 0")
        + G("0 LWPOLYLINE|5 J1|8 0|38 1200|" + ZArch) + G("0 ENDBLK|5 J2|8 0")
        + G("0 BLOCK|5 N0|8 0|2 ELEVM|70 0|10 50|20 20|30 0")
        + G("0 LWPOLYLINE|5 N1|8 0|38 800|" + ZArch + "|210 0|220 0|230 -1") + G("0 ENDBLK|5 N2|8 0")
        + G("0 BLOCK|5 P0|8 0|2 CMID|70 0|10 5|20 5|30 -400")
        + G("0 INSERT|5 CL|8 0|2 ELEV|10 -700|20 300|30 600|41 1.1|42 1.1|43 0.8|50 -25|210 2e-7|220 1e-7|230 1")
        + G("0 ENDBLK|5 P2|8 0|0 ENDSEC")
        + G("0 SECTION|2 ENTITIES")
        + G("0 INSERT|5 H1|8 ROOMS|2 HOLD|10 90000|20 30000|30 2000|41 1.1|42 1.1|50 15|210 3e-7|220 -2e-7|230 1")
        + G("0 INSERT|5 X1|8 ROOMS|2 XHOLD|10 -90000|20 40000|30 500|50 25|210 2e-7|220 3e-7|230 -1")
        + G("0 INSERT|5 Z1|8 ROOMS|2 ZHOLD|10 30000|20 -70000|30 0|43 2.5|50 10|210 -2e-7|220 1e-7|230 1")
        + G("0 INSERT|5 K1|8 ROOMS|2 BASEZ|10 -30000|20 -60000|30 0|50 30|210 2e-7|220 -3e-7|230 -1")
        + G("0 INSERT|5 L1|8 ROOMS|2 ELEV|10 10000|20 80000|30 0|50 -20|210 -3e-7|220 -1e-7|230 1")
        + G("0 INSERT|5 L2|8 ROOMS|2 ELEVM|10 60000|20 80000|30 0|50 50|210 1e-7|220 3e-7|230 1")
        + G("0 INSERT|5 W1|8 ROOMS|2 CMID|10 -60000|20 90000|30 1000|43 1.5|50 35|210 -2e-7|220 -2e-7|230 -1")
        + G("0 ENDSEC|0 EOF");

    // ezdxf 1.4.2 outlines (generator section P6-36): (insert path, WCS corners x0,y0..x3,y3, WCS segment midpoints).
    private static readonly (string Path, double[] Corners, double[] Midpoints)[] ZOutlines =
    {
        ("H1>HM[0,0]", new[] { 89731.44892419793, 29705.97474936806, 89073.96042345738, 29763.497539581535, 89119.97865562815, 30289.48834017397, 89777.46715636872, 30231.9655499605 }, new[] { 89402.70467382765, 29734.736144474795, 88991.77137942427, 30035.696586311908, 89448.72290599844, 30260.726945067236, 89688.70919020927, 29974.722428685625 }),
        ("H1>HM[0,1]", new[] { 88197.30908913666, 29840.19459319949, 87539.82058839613, 29897.71738341296, 87585.83882056692, 30423.708184005398, 88243.32732130746, 30366.185393791933 }, new[] { 87868.5648387664, 29868.955988306225, 87457.63154436303, 30169.916430143334, 87914.5830709372, 30394.946788898666, 88154.56935514799, 30108.94227251706 }),
        ("H1>HM[1,0]", new[] { 89635.57760717547, 28610.160581467142, 88978.08910643494, 28667.68337168061, 89024.1073386057, 29193.67417227305, 89681.59583934625, 29136.151382059583 }, new[] { 89306.8333568052, 28638.921976573874, 88895.90006240184, 28939.882418410984, 89352.85158897597, 29164.91277716632, 89592.8378731868, 28878.908260784712 }),
        ("H1>HM[1,1]", new[] { 88101.4377721142, 28744.380425298576, 87443.94927137367, 28801.903215512044, 87489.96750354445, 29327.894016104485, 88147.45600428498, 29270.371225891016 }, new[] { 87772.69352174393, 28773.14182040531, 87361.76022734058, 29074.10226224242, 87818.71175391471, 29299.13262099775, 88058.69803812553, 29013.128104616142 }),
        ("X1>XE", new[] { 89933.3103683996, 40803.4638056201, 90899.23619468864, 41062.28285072262, 90692.18095860658, 41835.02351175384, 89726.25513231753, 41576.20446665134 }, new[] { 90416.27328154413, 40932.873328171365, 90950.25670885385, 41490.06422845463, 90209.21804546205, 41705.61398920259, 89926.37533298746, 41215.71604064597 }),
        ("X1>XF", new[] { 87263.24385813392, 40283.13128219101, 86376.91688042293, 40439.41464209124, 86501.94356834306, 41148.476224260005, 87388.27054605406, 40992.192864359764 }, new[] { 86820.08036927842, 40361.27296214113, 86297.61790794924, 40818.95077075966, 86945.10705719856, 41070.33454430988, 87237.12450432288, 40653.29040926541 }),
        ("Z1>ZA", new[] { 30683.656295807607, -69270.19630605883, 31449.700738926585, -68627.4086963723, 30935.470651177377, -68014.5731418771, 30169.4262080584, -68657.36075156365 }, new[] { 31066.678517367094, -68948.80250121557, 31315.15280595102, -68218.14490157485, 30552.44842961789, -68335.96694672038, 30503.145696244897, -68899.49976784259 }),
        ("K1", new[] { 29999.9998199958, -59999.999729997326, 29133.97441621141, -59499.99972999735, 29533.974416211444, -58807.179406969815, 30399.999819995835, -59307.1794069698 }, new[] { 29566.987118103607, -59749.99972999733, 29195.410351605922, -59073.589568483585, 29966.98711810364, -59057.17940696981, 30113.39727961738, -59603.58956848357 }),
        ("L1", new[] { 9999.999639997153, 79999.99987999962, 10939.69226078303, 79657.97973667395, 11213.30837544353, 80409.73383330267, 10273.61575465765, 80751.75397662833 }, new[] { 10469.845950390092, 79828.98980833679, 11226.851137439022, 79979.1335620562, 10743.46206505059, 80580.7439049655, 10230.776959405986, 80341.6749139814 }),
        ("L2", new[] { 59935.72115902867, 79923.39531568454, 59292.93354934215, 79157.35087256558, 58680.09799484697, 79671.58096031478, 59322.88560453347, 80437.62540343375 }, new[] { 59614.327354185414, 79540.37309412507, 58883.66975454472, 79291.89880554116, 59001.49179969022, 80054.60318187426, 59565.02462081242, 80103.90591524725 }),
        ("W1>CL", new[] { 60746.70628584495, 89837.27798417951, 59663.4177575316, 90028.29097961317, 59816.228153878525, 90894.92180226393, 60899.516682191876, 90703.90880683027 }, new[] { 60205.062021688274, 89932.78448189635, 59566.49679117492, 90492.16847020794, 60357.8724180352, 90799.41530454709, 60714.78263118708, 90289.69469504825 }),
    };

    private static void RunZ(Action<bool, string, string> c)
    {
        try
        {
            var drawing = DxfReader.Parse(new UTF8Encoding(false).GetBytes(ZDrawing()), "z-ezdxf.dxf");
            var x = drawing.Explode();
            var outlines = x.Entities.OfType<DxfPolyline>().ToList();
            var paths = string.Join(",", outlines.Select(o => string.Join(">", o.Provenance.InsertPath)));
            c(drawing.Warnings.Count == 0 && drawing.Unsupported.Count == 0 && x.Warnings.Count == 0 && outlines.Count == ZOutlines.Length
                    && paths == string.Join(",", ZOutlines.Select(o => o.Path)),
                "z: the eleven H1/X1/Z1/K1/L1/L2/W1 outlines are kept and exploded in order; bulges not tessellated",
                "reader warnings " + string.Join(",", drawing.Warnings.Select(w => w.Code)) + " explode warnings " + string.Join(",", x.Warnings.Select(w => w.Code)) + " paths " + paths);
            foreach (var (path, corners, midpoints) in ZOutlines)
            {
                var outline = outlines.Where(o => string.Join(">", o.Provenance.InsertPath) == path).ToList();
                if (outline.Count != 1 || outline[0].Vertices.Count != 4 || !outline[0].Closed)
                {
                    c(false, "z: " + path + " outline equals ezdxf", "found " + outline.Count.ToString(CultureInfo.InvariantCulture) + " outlines");
                    continue;
                }
                var v = outline[0].Vertices;
                var mids = Enumerable.Range(0, 4).Select(i => SegmentMidpoint(v[i].Point, v[(i + 1) % 4].Point, v[i].Bulge)).ToList();
                var worst = Enumerable.Range(0, 4).Max(i => new[]
                {
                    Math.Abs(v[i].Point.X - corners[2 * i]), Math.Abs(v[i].Point.Y - corners[2 * i + 1]),
                    Math.Abs(mids[i].X - midpoints[2 * i]), Math.Abs(mids[i].Y - midpoints[2 * i + 1]),
                }.Max());
                c(worst <= Eps,
                    "z: " + path + " corners and segment (arc) midpoints equal ezdxf 1.4.2 within 1e-6",
                    "corners " + string.Join(";", v.Select(p => P(p.Point))) + " midpoints " + string.Join(";", mids.Select(P)) + " max error " + F(worst));
            }
        }
        catch (Exception error)
        {
            c(false, "z unexpected exception", error.GetType().Name + ": " + error.Message);
        }
    }

    // ---------- P6-38: leaf z under near +-Z inserts, heavy POLYLINE, Z scale validation, z members after explode ----------

    // Same parameters as LEAF_Z, TAG_INSERT, TAG_ATTRIB and LEAF_CASES in tests/cad/tools/minsert_ezdxf_centres.py, plus
    // the model-space tilted LWPOLYLINE MP (a copy of LP) and LINE ML, read but never placed.
    private static string LeafDrawing() =>
        G("0 SECTION|2 HEADER|9 $INSUNITS|70 4|0 ENDSEC")
        + G("0 SECTION|2 BLOCKS|0 BLOCK|5 Z0|8 0|2 LZ|70 0|10 40|20 -30|30 0")
        + G("0 LINE|5 LA|8 0|10 100|20 200|30 1500|11 900|21 250|31 -700")
        + G("0 CIRCLE|5 LC|8 0|10 300|20 400|30 1100|40 150")
        + G("0 CIRCLE|5 LD|8 0|10 300|20 400|30 600|40 120|210 0|220 0|230 -1")
        + G("0 ARC|5 LE|8 0|10 500|20 -300|30 900|40 200|50 10|51 130")
        + G("0 ARC|5 LF|8 0|10 -200|20 100|30 700|40 250|50 20|51 200|210 0|220 0|230 -1")
        + G("0 ARC|5 LG|8 0|10 250|20 -150|30 500|40 90|50 0|51 90|210 1e-7|220 -1e-7|230 -1")
        + G("0 TEXT|5 LT|8 0|10 50|20 60|30 1300|40 100|50 15|1 Sala")
        + G("0 TEXT|5 LU|8 0|10 120|20 -80|30 400|40 100|50 30|1 Cocina|210 0|220 0|230 -1")
        + G("0 MTEXT|5 LM|8 0|10 700|20 800|30 -1600|40 120|1 Bano")
        + G("0 ATTDEF|5 LK|8 0|10 400|20 100|30 2100|40 80|1 X|3 K?|2 K|70 2")
        + G("0 LWPOLYLINE|5 LP|8 0|90 2|70 0|38 200|10 100|20 500|10 1300|20 500|210 0.6|220 0|230 0.8")
        + G("0 POLYLINE|5 LH|8 0|66 1|10 0|20 0|30 800|70 1")
        + G("0 VERTEX|5 V1|8 0|10 0|20 0|30 0|0 VERTEX|5 V2|8 0|10 1000|20 0|30 0|0 VERTEX|5 V3|8 0|10 1000|20 600|30 0|0 SEQEND|5 V4|8 0")
        + G("0 ENDBLK|5 Z1|8 0")
        + G("0 BLOCK|5 T0|8 0|2 TAG|70 0|10 0|20 0|30 0|0 LINE|5 T1|8 0|10 0|20 0|11 500|21 0|0 ENDBLK|5 T2|8 0")
        + G("0 BLOCK|5 H0|8 0|2 LHOLD|70 0|10 10|20 20|30 0")
        + G("0 INSERT|5 TI|8 0|2 TAG|66 1|10 2000|20 1000|30 1200|50 20")
        + G("0 ATTRIB|5 TA|8 0|10 2100|20 1050|30 1900|40 150|1 Living|2 ROOM|70 0|0 SEQEND|5 TS|8 0")
        + G("0 ENDBLK|5 H2|8 0|0 ENDSEC")
        + G("0 SECTION|2 ENTITIES")
        + G("0 INSERT|5 Q1|8 ROOMS|2 LZ|10 50000|20 20000|30 700|41 1.2|42 1.2|50 25|210 3e-7|220 -2e-7|230 1")
        + G("0 INSERT|5 Q2|8 ROOMS|2 LZ|10 -40000|20 30000|30 -300|41 0.9|42 0.9|43 -1.5|50 -40|210 -2e-7|220 1e-7|230 -1")
        + G("0 INSERT|5 Q3|8 ROOMS|2 LHOLD|10 20000|20 -50000|30 0|50 10|210 2e-7|220 3e-7|230 -1")
        + G("0 LWPOLYLINE|5 MP|8 0|90 2|70 0|38 200|10 100|20 500|10 1300|20 500|210 0.6|220 0|230 0.8")
        + G("0 LINE|5 ML|8 0|10 0|20 0|30 75|11 10|21 0|31 -25")
        + G("0 ENDSEC|0 EOF");

    // ezdxf 1.4.2 WCS points (generator section P6-38 leaf_main): (top insert, leaf handle, point, x, y). ROOM is the
    // ATTRIB TA of INSERT TI inside LHOLD. Each point moves by 7e-5 to 6.3e-4 in ezdxf when its z is dropped.
    private static readonly (string Top, string Handle, string Label, double X, double Y)[] LeafPoints =
    {
        ("Q1", "LA", "start", 49948.61218042518, 20280.569024067045),
        ("Q1", "LA", "end", 50793.30990027591, 20740.661462560303),
        ("Q1", "LC", "center", 50064.69754649622, 20599.5113557736),
        ("Q1", "LD", "center", 49412.15542982984, 20295.226547320304),
        ("Q1", "LE", "center", 50637.21069524714, 19939.641237480595),
        ("Q1", "LE", "start", 50833.807185876496, 20077.299582204843),
        ("Q1", "LE", "mid", 50616.293316987714, 20178.727965022612),
        ("Q1", "LE", "end", 50419.69682635836, 20041.069620298364),
        ("Q1", "LF", "center", 50108.08264627845, 20222.526721031532),
        ("Q1", "LF", "start", 49809.22423685094, 20196.379998207234),
        ("Q1", "LF", "mid", 50081.93592345417, 20521.38513045905),
        ("Q1", "LF", "end", 50406.94105570596, 20248.673443855827),
        ("Q1", "LG", "center", 49745.46205953642, 19722.4204545592),
        ("Q1", "LG", "start", 49647.58081853646, 19676.777682291206),
        ("Q1", "LG", "mid", 49643.97525649154, 19759.358630038372),
        ("Q1", "LG", "end", 49699.81928726842, 19820.301695559156),
        ("Q1", "LT", "insert", 49965.23352117541, 20102.95226014045),
        ("Q1", "LU", "insert", 49851.34609059236, 19864.478766523192),
        ("Q1", "LM", "insert", 50296.8677086383, 21237.396399186717),
        ("Q1", "LK", "insert", 50325.59735516724, 20323.954543849297),
        ("Q1", "LP", "v0", 49586.04970894535, 19979.098370268894),
        ("Q1", "LP", "v1", 48977.47941203885, 21284.181583601643),
        ("Q1", "LH", "v0", 49941.283418798535, 20012.34110376937),
        ("Q1", "LH", "v1", 51028.852763242496, 20519.483017858198),
        ("Q1", "LH", "v2", 50724.567614789245, 21172.024624524573),
        ("Q2", "LA", "start", 39825.57707486626, 30123.86041380241),
        ("Q2", "LA", "end", 39245.09897338471, 29695.52566476846),
        ("Q2", "LC", "center", 39571.98718536127, 30146.046703820248),
        ("Q2", "LD", "center", 39985.65067464552, 30493.152268050977),
        ("Q2", "LE", "center", 39839.05531970236, 29547.736964911717),
        ("Q2", "LE", "start", 39683.17074702116, 29457.736964911717),
        ("Q2", "LE", "mid", 39683.17074702117, 29637.736964911717),
        ("Q2", "LE", "end", 39839.05531970236, 29727.736964911717),
        ("Q2", "LF", "center", 39814.48329985734, 29997.065859049915),
        ("Q2", "LF", "start", 39926.98329985734, 30191.92157490141),
        ("Q2", "LF", "mid", 39619.627584005844, 30109.56585904991),
        ("Q2", "LF", "end", 39701.98329985734, 29802.210143198416),
        ("Q2", "LG", "center", 40269.35856595343, 30085.034747873753),
        ("Q2", "LG", "start", 40331.408165846064, 30137.100544258363),
        ("Q2", "LG", "mid", 40276.41818111599, 30165.726518419182),
        ("Q2", "LG", "end", 40217.29276956882, 30147.084347766388),
        ("Q2", "LT", "insert", 39941.040253627114, 30056.264286405312),
        ("Q2", "LU", "insert", 40139.23578224482, 30058.089445854363),
        ("Q2", "LM", "insert", 39064.8068363513, 30190.419568855927),
        ("Q2", "LK", "insert", 39676.59614009593, 29881.363669306338),
        ("Q2", "LP", "v0", 40145.41484728474, 30274.749932434497),
        ("Q2", "LP", "v1", 39451.204228823306, 31102.07793100299),
        ("Q2", "LH", "v0", 40010.22263449054, 30043.823403912782),
        ("Q2", "LH", "v1", 39320.78263568346, 29465.3145551949),
        ("Q2", "LH", "v2", 38973.67732645275, 29878.978554479145),
        ("Q3", "ROOM", "insert", -21879.39020079522, -48622.722753071364),
    };

    // A z member of a Bim.Cad entity by name (StartZ/EndZ of a LINE, Elevation of the others); null when it has none.
    private static double? Member(object entity, string name) => (entity, name) switch
    {
        (DxfLine line, "StartZ") => line.StartZ,
        (DxfLine line, "EndZ") => line.EndZ,
        (DxfCircle circle, "Elevation") => circle.Elevation,
        (DxfArc arc, "Elevation") => arc.Elevation,
        (DxfText text, "Elevation") => text.Elevation,
        (DxfAttribute attribute, "Elevation") => attribute.Elevation,
        (DxfPolyline polyline, "Elevation") => polyline.Elevation,
        _ => null,
    };

    private static Point2 At(Point2 center, double radius, double degrees) =>
        new(center.X + radius * Math.Cos(degrees * Math.PI / 180), center.Y + radius * Math.Sin(degrees * Math.PI / 180));

    private static Dictionary<string, Point2> LeafPointsOf(DxfEntity entity)
    {
        var points = new Dictionary<string, Point2>(StringComparer.Ordinal);
        switch (entity)
        {
            case DxfLine line: points["start"] = line.Start; points["end"] = line.End; break;
            case DxfCircle circle: points["center"] = circle.Center; break;
            case DxfArc arc:
                var span = arc.EndAngleDegrees - arc.StartAngleDegrees;
                if (span <= 0) span += 360;
                points["center"] = arc.Center;
                points["start"] = At(arc.Center, arc.Radius, arc.StartAngleDegrees);
                points["mid"] = At(arc.Center, arc.Radius, arc.StartAngleDegrees + span / 2);
                points["end"] = At(arc.Center, arc.Radius, arc.EndAngleDegrees);
                break;
            case DxfText text: points["insert"] = text.Insertion; break;
            case DxfAttribute attribute: points["insert"] = attribute.Insertion; break;
            case DxfPolyline polyline:
                for (var k = 0; k < polyline.Vertices.Count; k++) points["v" + k.ToString(CultureInfo.InvariantCulture)] = polyline.Vertices[k].Point;
                break;
        }
        return points;
    }

    private static double Distance(Point2 a, double x, double y) => Math.Max(Math.Abs(a.X - x), Math.Abs(a.Y - y));

    private static void RunLeaf(Action<bool, string, string> c)
    {
        try
        {
            var text = LeafDrawing();
            var drawing = DxfReader.Parse(new UTF8Encoding(false).GetBytes(text), "leaf-ezdxf.dxf");
            var x = drawing.Explode();
            var unsupported = string.Join(",", drawing.Unsupported.Select(u => u.Handle + ":" + u.EntityType + ":" + (u.Reason ?? "null")));
            c(drawing.Warnings.Count == 0 && x.Warnings.Count == 0 && unsupported.Length == 0,
                "leaf: no reader or explode warning and nothing unsupported (P6-96: the heavy POLYLINE LH is modelled)",
                "reader " + string.Join(",", drawing.Warnings.Select(w => w.Code)) + " explode " + string.Join(",", x.Warnings.Select(w => w.Code)) + " unsupported " + unsupported);

            // Every ezdxf point within 1e-6; an arc's end points as an unordered pair (a mirror swaps the end angles).
            foreach (var group in LeafPoints.GroupBy(p => (p.Top, p.Handle)))
            {
                var (top, handle) = group.Key;
                var leafHandle = handle == "ROOM" ? "TA" : handle;
                var found = x.Entities.Where(e => e.Provenance.Handle == leafHandle && e.Provenance.InsertPath.Count > 0 && e.Provenance.InsertPath[0] == top).ToList();
                var name = "leaf: " + top + " " + handle + " (" + (found.Count == 1 ? found[0].Provenance.EntityType : "?") + ")";
                if (found.Count != 1)
                {
                    c(false, name + " equals ezdxf 1.4.2 within 1e-6", "found " + found.Count.ToString(CultureInfo.InvariantCulture) + " entities");
                    continue;
                }
                var got = LeafPointsOf(found[0]);
                var expected = group.ToDictionary(p => p.Label, p => (p.X, p.Y));
                var worst = 0.0;
                foreach (var (label, (ex, ey)) in expected)
                {
                    if (!got.TryGetValue(label, out var point)) { worst = double.PositiveInfinity; continue; }
                    if (label is "start" or "end" && found[0] is DxfArc)
                    {
                        var other = got[label == "start" ? "end" : "start"];
                        var (ox, oy) = expected[label == "start" ? "end" : "start"];
                        worst = Math.Max(worst, Math.Min(Math.Max(Distance(point, ex, ey), Distance(other, ox, oy)), Math.Max(Distance(other, ex, ey), Distance(point, ox, oy))));
                    }
                    else worst = Math.Max(worst, Distance(point, ex, ey));
                }
                c(worst <= Eps && got.Count == expected.Count, name + " equals ezdxf 1.4.2 within 1e-6",
                    string.Join(" ", got.Select(kv => kv.Key + "=" + P(kv.Value))) + " max error " + F(worst));
            }
            var heavy = x.Entities.Where(e => e.Provenance.Handle is "LH" or "V1" or "V2" or "V3").ToList();
            c(heavy.Count == 2 && heavy.All(e => e is DxfPolyline { Closed: true, Vertices.Count: 3 } && e.Provenance.Handle == "LH" && e.Provenance.EntityType == "POLYLINE"),
                "leaf: the heavy POLYLINE LH (elevation 800) is placed once per insert as one closed polyline, its VERTEX records never on their own",
                string.Join(",", x.Entities.Select(e => e.Provenance.Handle)));

            // What the reader keeps: z members in the coordinates each entity lives in.
            var lz = drawing.Blocks.Single(b => b.Name == "LZ").Entities.ToDictionary(e => e.Provenance.Handle!, StringComparer.Ordinal);
            var room = drawing.Blocks.Single(b => b.Name == "LHOLD").Entities.OfType<DxfInsert>().Single().Attributes.Single();
            var read = new (string Name, object Entity, string Member, double Expected, double Tolerance)[]
            {
                ("LA", lz["LA"], "StartZ", 1500, 0), ("LA", lz["LA"], "EndZ", -700, 0), ("LC", lz["LC"], "Elevation", 1100, 0),
                ("LD", lz["LD"], "Elevation", -600, 0), ("LE", lz["LE"], "Elevation", 900, 0), ("LF", lz["LF"], "Elevation", -700, 0),
                ("LG", lz["LG"], "Elevation", -500, 1e-4), ("LT", lz["LT"], "Elevation", 1300, 0), ("LU", lz["LU"], "Elevation", -400, 0),
                ("LM", lz["LM"], "Elevation", -1600, 0), ("LK", lz["LK"], "Elevation", 2100, 0), ("TA", room, "Elevation", 1900, 0),
                ("LP", lz["LP"], "Elevation", 460, 1e-9), ("LH", lz["LH"], "Elevation", 800, 0),
            };
            foreach (var (name, entity, member, expected, tolerance) in read)
            {
                var value = Member(entity, member);
                c(value is { } v && Math.Abs(v - expected) <= tolerance, "leaf: reader keeps " + name + " " + member + " = " + F(expected) + (tolerance > 0 ? " within " + F(tolerance) : ""),
                    value is null ? "no member" : F(value.Value));
            }
            // P6-30 tilted LWPOLYLINE: its Elevation is the world z of its plane (0.6 * 500 + 0.8 * 200), not group 38.
            var mp = drawing.Entities.OfType<DxfPolyline>().Single(e => e.Provenance.Handle == "MP");
            c(Math.Abs(mp.Elevation - 460) <= 1e-9 && Distance(mp.Vertices[0].Point, -280, 100) <= 1e-9 && Distance(mp.Vertices[1].Point, -280, 1300) <= 1e-9,
                "leaf: the model-space tilted LWPOLYLINE MP keeps Elevation 460 (world z of its plane; group 38 is 200) and its world XY",
                F(mp.Elevation) + " " + string.Join(";", mp.Vertices.Select(v => P(v.Point))));

            // Pinned: the explode consumes the z members; a placed copy reports 0, a model-space entity keeps them.
            var placedZ = x.Entities.Where(e => e.Provenance.InsertPath.Count > 0)
                .SelectMany(e => new[] { "StartZ", "EndZ", "Elevation" }.Select(m => (e, m, Member(e, m))).Where(t => t.Item3 is not null))
                .Where(t => t.Item3 != 0).Select(t => t.e.Provenance.Handle + "." + t.m + "=" + F(t.Item3!.Value)).ToList();
            var placedTypes = x.Entities.Where(e => e.Provenance.InsertPath.Count > 0).Select(e => e.GetType().Name).Distinct().OrderBy(n => n, StringComparer.Ordinal);
            var everyMember = x.Entities.Where(e => e.Provenance.InsertPath.Count > 0 && e is not DxfInsert).All(e => Member(e, e is DxfLine ? "StartZ" : "Elevation") is not null);
            c(placedZ.Count == 0 && everyMember, "leaf: limit pinned: every placed copy (" + string.Join(",", placedTypes) + ") has its z members 0",
                string.Join(",", placedZ) + " every type has a z member " + everyMember);
            var ml = x.Entities.Single(e => e.Provenance.Handle == "ML");
            var mpx = x.Entities.Single(e => e.Provenance.Handle == "MP");
            c(Member(ml, "StartZ") == 75 && Member(ml, "EndZ") == -25 && Member(mpx, "Elevation") is { } mpz && Math.Abs(mpz - 460) <= 1e-9,
                "leaf: model-space LINE ML (z 75/-25) and LWPOLYLINE MP (460) keep their z members through the explode",
                F(Member(ml, "StartZ") ?? double.NaN) + "/" + F(Member(ml, "EndZ") ?? double.NaN) + " " + F(Member(mpx, "Elevation") ?? double.NaN));
        }
        catch (Exception error)
        {
            c(false, "leaf unexpected exception", error.GetType().Name + ": " + error.Message);
        }

        // INSERT group 43: zero refused like a zero 41/42; negative kept (a mirror in z, like a negative 41/42).
        try
        {
            var text = G("0 SECTION|2 HEADER|9 $INSUNITS|70 4|0 ENDSEC")
                + G("0 SECTION|2 BLOCKS|0 BLOCK|5 B0|8 0|2 BOX|70 0|10 0|20 0|30 0|0 LINE|5 B1|8 0|10 0|20 0|11 100|21 0|0 ENDBLK|5 B2|8 0|0 ENDSEC")
                + G("0 SECTION|2 ENTITIES|0 INSERT|5 S0|8 0|2 BOX|10 0|20 0|43 0|0 INSERT|5 SN|8 0|2 BOX|10 500|20 0|43 -2|0 INSERT|5 SX|8 0|2 BOX|10 900|20 0|41 0|0 ENDSEC|0 EOF");
            var lines = text.Split('\n');
            int LineOfHandle(string handle) => Array.IndexOf(lines, handle) - 2;
            var drawing = DxfReader.Parse(new UTF8Encoding(false).GetBytes(text), "zscale.dxf");
            var warnings = string.Join(",", drawing.Warnings.Select(w => w.Code + "@" + w.Line.ToString(CultureInfo.InvariantCulture) + ":" + w.Message));
            var expected = "entity-invalid@" + LineOfHandle("S0").ToString(CultureInfo.InvariantCulture) + ":INSERT with a zero scale factor; entity skipped,"
                + "entity-invalid@" + LineOfHandle("SX").ToString(CultureInfo.InvariantCulture) + ":INSERT with a zero scale factor; entity skipped";
            c(warnings == expected && drawing.Entities.Count == 1 && drawing.Entities[0] is DxfInsert { ScaleZ: -2.0 } sn && sn.Provenance.Handle == "SN",
                "zscale: INSERT group 43 = 0 is refused entity-invalid like 41 = 0; 43 = -2 is kept",
                warnings + " entities " + string.Join(",", drawing.Entities.Select(e => e.Provenance.Handle + (e is DxfInsert i ? ":" + F(i.ScaleZ) : ""))));
            var placed = drawing.Explode().Entities.OfType<DxfLine>().ToList();
            c(placed.Count == 1 && P(placed[0].Start) == "(500,0)" && P(placed[0].End) == "(600,0)", "zscale: the negative-Z-scale insert places its block unchanged in plan",
                string.Join(";", placed.Select(l => P(l.Start) + "-" + P(l.End))));

            // A z group that is not a number never failed a file (it was not read); it still does not, and reads as 0.
            var bad = DxfReader.Parse(new UTF8Encoding(false).GetBytes(G("0 SECTION|2 ENTITIES|0 LINE|5 BZ|8 0|10 0|20 0|30 abc|11 10|21 0|31 1e999|0 TEXT|5 BT|8 0|10 1|20 2|30 x|40 100|1 T|0 ENDSEC|0 EOF")), "badz.dxf");
            c(bad.Warnings.Count == 0 && bad.Entities.Count == 2 && Member(bad.Entities[0], "StartZ") == 0 && Member(bad.Entities[0], "EndZ") == 0 && Member(bad.Entities[1], "Elevation") == 0,
                "zscale: a non-numeric or non-finite z group (LINE 30/31, TEXT 30) still reads, as z 0, without a warning",
                string.Join(",", bad.Warnings.Select(w => w.Code)) + " entities " + bad.Entities.Count.ToString(CultureInfo.InvariantCulture));
        }
        catch (Exception error)
        {
            c(false, "zscale unexpected exception", error.GetType().Name + ": " + error.Message);
        }

        // CadToBimIr: its scaled candidate copies drop the z members (pinned); a wall drawing gives the same draft
        // bytes whatever the z of its LINEs and LWPOLYLINEs (heights come from the options, not the drawing).
        try
        {
            string Walls(string z) => G("0 SECTION|2 HEADER|9 $INSUNITS|70 4|0 ENDSEC|0 SECTION|2 ENTITIES")
                + G("0 LINE|5 W1|8 WALLS|10 0|20 0|30 " + z + "|11 5000|21 0|31 " + z)
                + G("0 LINE|5 W2|8 WALLS|10 0|20 200|30 " + z + "|11 5000|21 200|31 " + z)
                + G("0 LWPOLYLINE|5 W3|8 WALLS|90 2|70 0|38 " + z + "|10 0|20 1000|10 5000|20 1000")
                + G("0 LINE|5 W4|8 WALLS|10 0|20 1200|30 " + z + "|11 5000|21 1200|31 " + z)
                + G("0 ENDSEC|0 EOF");
            var options = new CadToBimIrOptions(Guid.Parse("6f0c6a52-4d3b-4a8e-9b51-2f6f9d0e7a11"));
            var flat = CadToBimIr.FromDxf(DxfReader.Parse(new UTF8Encoding(false).GetBytes(Walls("0")), "walls-z.dxf"), options);
            var high = CadToBimIr.FromDxf(DxfReader.Parse(new UTF8Encoding(false).GetBytes(Walls("2500")), "walls-z.dxf"), options);
            var a = JsonSerializer.Serialize(flat);
            var b = JsonSerializer.Serialize(high);
            c(flat.Walls.Count > 0 && a == b, "draft: limit pinned: CadToBimIr ignores LINE z and LWPOLYLINE elevation (same draft bytes at z 0 and 2500)",
                flat.Walls.Count.ToString(CultureInfo.InvariantCulture) + " walls; " + a.Length.ToString(CultureInfo.InvariantCulture) + " vs " + b.Length.ToString(CultureInfo.InvariantCulture) + " chars; equal " + (a == b));
        }
        catch (Exception error)
        {
            c(false, "draft z unexpected exception", error.GetType().Name + ": " + error.Message);
        }
    }

    // ---------- P6-40: near-Z leaf z follow-ups: identity placements, justified text, MINSERT ATTRIBs ----------
    //
    // FollowDrawing() mirrors FOLLOW_* in tests/cad/tools/minsert_ezdxf_centres.py (section P6-40 follow_main), plus
    // block IDB placed by IQ with an identity XY transform (insertion 0, base 0, no rotation or scale) and the
    // model-space LINE FM, both checked here only (no ezdxf constant: an identity placement moves nothing).
    // * Identity placement: IQ's copies (LINE z 500/-300, CIRCLE, ARC, TEXT, LWPOLYLINE 38, constant ATTDEF, ATTRIB) and
    //   IN's LINE N1 (z 0 to 800 under a near +Z normal at the origin: only its end moves, 2.4e-4 in ezdxf) are placed
    //   copies, so their z members are 0 like every other placed copy; FM (model space) is the object the reader made.
    // * Justified TEXT (72 != 0): DxfReader keeps the group 10 point, which equals ezdxf's transformed insert. Justified
    //   ATTRIB/ATTDEF (72 1/2/4 or 74 != 0): DxfReader keeps the group 11 point, which must take its z from group 31
    //   (ezdxf's transformed align_point): JL/JN/JS have 31 != 30 and are 2.1e-4/5.7e-5..1.2e-4/1.5e-4 off when the z
    //   of group 30 is used; JK/JM/JR have 31 = 30.
    // * MINSERT ATTRIBs: every cell of MI (+Z, ATTRIB z 1900) and MJ (exact -Z, ATTRIB OCS z 700) inside MHOLD under M1
    //   (near +Z, scale 1.1) and M2 (near -Z, Z scale -1.5) equals ezdxf's multi_insert() cells (2.1e-4..8.6e-4 move
    //   when the ATTRIB z is dropped).
    // * A non-finite INSERT group 43 is refused like a non-finite 41/42 (typed bad-number at the value's line).
    // * CadToBimIr's candidate copies (Input.AddCandidate, private, reached by reflection) have z members 0.
    private static string FollowDrawing() =>
        G("0 SECTION|2 HEADER|9 $INSUNITS|70 4|0 ENDSEC")
        + G("0 SECTION|2 BLOCKS|0 BLOCK|5 D0|8 0|2 IDB|70 0|10 0|20 0|30 0")
        + G("0 LINE|5 I1|8 0|10 10|20 20|30 500|11 300|21 20|31 -300")
        + G("0 CIRCLE|5 I2|8 0|10 100|20 100|30 200|40 50")
        + G("0 ARC|5 I3|8 0|10 200|20 0|30 150|40 40|50 0|51 90")
        + G("0 TEXT|5 I4|8 0|10 5|20 5|30 350|40 50|1 T")
        + G("0 LWPOLYLINE|5 I5|8 0|90 2|70 0|38 250|10 0|20 300|10 400|20 300")
        + G("0 ATTDEF|5 I6|8 0|10 30|20 40|30 400|40 50|1 K|3 K?|2 IK|70 2")
        + G("0 ENDBLK|5 D1|8 0")
        + G("0 BLOCK|5 N0|8 0|2 IDN|70 0|10 0|20 0|30 0|0 LINE|5 N1|8 0|10 0|20 0|30 0|11 1000|21 0|31 800|0 ENDBLK|5 N2|8 0")
        + G("0 BLOCK|5 J0|8 0|2 JZ|70 0|10 40|20 -30|30 0")
        + G("0 TEXT|5 JT|8 0|10 50|20 60|30 1300|11 150|21 60|31 1300|40 100|72 1|1 JT")
        + G("0 TEXT|5 JU|8 0|10 120|20 -80|30 400|11 220|21 -80|31 400|40 100|72 2|1 JU|210 0|220 0|230 -1")
        + G("0 ATTDEF|5 JK|8 0|10 400|20 100|30 2100|11 460|21 100|31 2100|40 100|1 X|3 JK?|2 JK|70 2|72 1")
        + G("0 ATTDEF|5 JL|8 0|10 300|20 300|30 1000|11 350|21 320|31 1700|40 100|1 X|3 JL?|2 JL|70 2|72 4")
        + G("0 ATTDEF|5 JM|8 0|10 -150|20 250|30 800|11 -90|21 250|31 800|40 100|1 X|3 JM?|2 JM|70 2|72 2|74 1|210 0|220 0|230 -1")
        + G("0 ATTDEF|5 JN|8 0|10 250|20 -150|30 500|11 300|21 -120|31 900|40 100|1 X|3 JN?|2 JN|70 2|74 2|210 1e-7|220 -1e-7|230 -1")
        + G("0 ENDBLK|5 JE|8 0")
        + G("0 BLOCK|5 T0|8 0|2 TAG|70 0|10 0|20 0|30 0|0 LINE|5 T1|8 0|10 0|20 0|11 500|21 0|0 ENDBLK|5 T2|8 0")
        + G("0 BLOCK|5 H0|8 0|2 JHOLD|70 0|10 10|20 20|30 0")
        + G("0 INSERT|5 JI|8 0|2 TAG|66 1|10 2000|20 1000|30 1200|50 20")
        + G("0 ATTRIB|5 JR|8 0|10 2100|20 1050|30 1900|11 2160|21 1050|31 1900|40 150|1 JR|2 R|70 0|72 1")
        + G("0 ATTRIB|5 JS|8 0|10 2000|20 900|30 1900|11 2050|21 950|31 1400|40 150|1 JS|2 S|70 0|74 2|0 SEQEND|5 JQ|8 0")
        + G("0 ENDBLK|5 H1|8 0")
        + G("0 BLOCK|5 K0|8 0|2 MHOLD|70 0|10 0|20 0|30 0")
        + G("0 INSERT|5 MI|8 0|2 TAG|66 1|10 1000|20 500|30 1200|50 30|70 2|71 3|44 3000|45 2000")
        + G("0 ATTRIB|5 MA|8 0|10 1100|20 550|30 1900|40 120|1 MA|2 ROOM|70 0|0 SEQEND|5 MS|8 0")
        + G("0 INSERT|5 MJ|8 0|2 TAG|66 1|10 -2000|20 800|30 600|50 15|70 3|71 2|44 2500|45 -1500|210 0|220 0|230 -1")
        + G("0 ATTRIB|5 MB|8 0|10 -1900|20 850|30 700|40 120|1 MB|2 ROOM|70 0|210 0|220 0|230 -1|0 SEQEND|5 MT|8 0")
        + G("0 ENDBLK|5 K1|8 0|0 ENDSEC")
        + G("0 SECTION|2 ENTITIES")
        + G("0 INSERT|5 IQ|8 ROOMS|2 IDB|66 1|10 0|20 0|30 0")
        + G("0 ATTRIB|5 IA|8 0|10 50|20 50|30 600|40 50|1 v|2 IA|70 0|0 SEQEND|5 IS|8 0")
        + G("0 INSERT|5 IN|8 ROOMS|2 IDN|10 0|20 0|30 0|210 3e-7|220 -2e-7|230 1")
        + G("0 INSERT|5 J1|8 ROOMS|2 JZ|10 50000|20 20000|30 700|41 1.2|42 1.2|50 25|210 3e-7|220 -2e-7|230 1")
        + G("0 INSERT|5 J2|8 ROOMS|2 JZ|10 -40000|20 30000|30 -300|41 0.9|42 0.9|43 -1.5|50 -40|210 -2e-7|220 1e-7|230 -1")
        + G("0 INSERT|5 J3|8 ROOMS|2 JHOLD|10 20000|20 -50000|30 0|50 10|210 2e-7|220 3e-7|230 -1")
        + G("0 INSERT|5 M1|8 ROOMS|2 MHOLD|10 70000|20 10000|30 400|41 1.1|42 1.1|50 35|210 -3e-7|220 2e-7|230 1")
        + G("0 INSERT|5 M2|8 ROOMS|2 MHOLD|10 -70000|20 -10000|30 0|43 -1.5|50 -20|210 2e-7|220 -3e-7|230 -1")
        + G("0 LINE|5 FM|8 0|10 0|20 0|30 75|11 10|21 0|31 -25")
        + G("0 ENDSEC|0 EOF");

    // ezdxf 1.4.2 WCS points (generator section P6-40 follow_main): (insert path, leaf handle, x, y). N1 is the LINE end;
    // the others are insertion points (TEXT group 10, ATTRIB/ATTDEF group 11 when justified, else group 10).
    private static readonly (string Path, string Handle, double X, double Y)[] FollowPoints =
    {
        ("IN", "N1", 1000.000239999955, -0.0001599999999999896),
        ("J1", "JT", 49965.23352117541, 20102.95226014045),
        ("J1", "JU", 49851.34609059236, 19864.478766523192),
        ("J1", "JK", 50390.851515833885, 20354.383058694628),
        ("J1", "JL", 50159.64754684552, 20537.862783922526),
        ("J1", "JM", 49912.378701276306, 20329.87653214835),
        ("J1", "JN", 49675.86927868, 19729.69049597098),
        ("J2", "JT", 39941.040253627114, 30056.264286405312),
        ("J2", "JU", 40139.23578224482, 30058.089445854363),
        ("J2", "JK", 39635.2297401675, 29846.653138383263),
        ("J2", "JL", 39583.79607331835, 30061.96597147979),
        ("J2", "JM", 39803.54534241844, 30164.117847229943),
        ("J2", "JN", 40286.475175995, 30134.643399555905),
        ("J3>JI", "JR", -21938.478665975952, -48612.30386241135),
        ("J3>JI", "JS", -21847.514730911298, -48729.88608725592),
        ("M1>MI[0,0]", "MA", 70644.1595395948, 11189.614934779383),
        ("M1>MI[0,1]", "MA", 72038.79980333922, 14180.430632000269),
        ("M1>MI[1,0]", "MA", 68650.2824081143, 12119.375110608904),
        ("M1>MI[1,1]", "MA", 70044.92267185873, 15110.19080782979),
        ("M1>MI[2,0]", "MA", 66656.40527663383, 13049.135286438424),
        ("M1>MI[2,1]", "MA", 68051.04554037825, 16039.95098365931),
        ("M1>MJ[0,0]", "MB", 71175.73389457329, 11964.681853383656),
        ("M1>MJ[0,1]", "MB", 68591.57918741209, 11024.126459238087),
        ("M1>MJ[0,2]", "MB", 66007.4244802509, 10083.571065092516),
        ("M1>MJ[1,0]", "MB", 71740.06713106052, 10414.189029086938),
        ("M1>MJ[1,1]", "MB", 69155.91242389934, 9473.633634941367),
        ("M1>MJ[1,2]", "MB", 66571.75771673814, 8533.078240795798),
        ("M2>MI[0,0]", "MA", 68778.22646830442, -9859.390361225544),
        ("M2>MI[0,1]", "MA", 65823.80320926789, -9338.445828224776),
        ("M2>MI[1,0]", "MA", 69125.5228236384, -7889.774855201214),
        ("M2>MI[1,1]", "MA", 66171.09956460186, -7368.830322200449),
        ("M2>MI[2,0]", "MA", 69472.81917897236, -5920.159349176888),
        ("M2>MI[2,1]", "MA", 66518.39591993584, -5399.21481617612),
        ("M2>MJ[0,0]", "MB", 67923.86710867801, -9851.099859650307),
        ("M2>MJ[0,1]", "MB", 69971.74721940054, -8417.158768772755),
        ("M2>MJ[0,2]", "MB", 72019.62733012307, -6983.217677895203),
        ("M2>MJ[1,0]", "MB", 68784.23176320449, -11079.827926083739),
        ("M2>MJ[1,1]", "MB", 70832.11187392702, -9645.886835206187),
        ("M2>MJ[1,2]", "MB", 72879.99198464955, -8211.945744328637),
    };

    private static string ZMembers(DxfEntity e) => e switch
    {
        DxfLine l => "StartZ=" + F(l.StartZ) + " EndZ=" + F(l.EndZ),
        _ => Member(e, "Elevation") is { } z ? "Elevation=" + F(z) : "none",
    };

    private static bool ZeroZ(DxfEntity e) => e is DxfLine l ? l.StartZ == 0 && l.EndZ == 0 : Member(e, "Elevation") is null or 0.0;

    private static void RunFollow(Action<bool, string, string> c)
    {
        try
        {
            var text = FollowDrawing();
            var drawing = DxfReader.Parse(new UTF8Encoding(false).GetBytes(text), "follow-ezdxf.dxf");
            var x = drawing.Explode();
            c(drawing.Warnings.Count == 0 && drawing.Unsupported.Count == 0 && x.Warnings.Count == 0,
                "follow: no reader or explode warning and nothing unsupported",
                "reader " + string.Join(",", drawing.Warnings.Select(w => w.Code + "@" + w.Line.ToString(CultureInfo.InvariantCulture))) + " explode " + string.Join(",", x.Warnings.Select(w => w.Code)));

            // Identity placement: the same XY as read, z members 0 like every other placed copy.
            var idb = drawing.Blocks.Single(b => b.Name == "IDB").Entities.ToDictionary(e => e.Provenance.Handle!, StringComparer.Ordinal);
            var iq = x.Entities.Where(e => e.Provenance.InsertPath.SequenceEqual(new[] { "IQ" })).ToList();
            var iqHandles = string.Join(",", iq.Select(e => e.Provenance.Handle).OrderBy(h => h, StringComparer.Ordinal));
            var sameXY = iq.Where(e => idb.ContainsKey(e.Provenance.Handle!) && e is not DxfAttribute).All(e =>
            {
                var a = LeafPointsOf(e);
                var b = LeafPointsOf(idb[e.Provenance.Handle!]);
                return a.Count == b.Count && a.All(kv => b.TryGetValue(kv.Key, out var q) && q == kv.Value);
            });
            var readZ = string.Join(" ", idb.Values.Select(e => e.Provenance.Handle + ":" + ZMembers(e)));
            c(iqHandles == "I1,I2,I3,I4,I5,I6,IA" && sameXY && idb.Values.Where(e => e is not DxfAttribute).All(e => !ZeroZ(e)),
                "follow: IQ is an identity placement: its copies of I1..I5 keep the read XY exactly (the read ones have z)",
                "placed " + iqHandles + " same XY " + sameXY + " read " + readZ);
            c(iq.Count == 7 && iq.All(ZeroZ),
                "follow: an identity placement zeroes the z members like every other placed copy (IQ: LINE, CIRCLE, ARC, TEXT, LWPOLYLINE, ATTDEF, ATTRIB)",
                string.Join(" ", iq.Select(e => e.Provenance.Handle + ":" + ZMembers(e))));
            var n1 = x.Entities.Where(e => e.Provenance.Handle == "N1").ToList();
            c(n1.Count == 1 && n1[0] is DxfLine { StartZ: 0.0, EndZ: 0.0 } nl && nl.Start == new Point2(0, 0),
                "follow: IN's LINE N1 (identity XY under a near +Z normal, z 0 to 800) is a placed copy with z members 0 and its start unmoved",
                string.Join(";", n1.Select(e => ZMembers(e) + (e is DxfLine l ? " start " + P(l.Start) : ""))));
            var fm = drawing.Entities.Single(e => e.Provenance.Handle == "FM");
            var fmx = x.Entities.Where(e => e.Provenance.Handle == "FM").ToList();
            c(fmx.Count == 1 && ReferenceEquals(fmx[0], fm) && fm is DxfLine { StartZ: 75.0, EndZ: -25.0 },
                "follow: the model-space LINE FM passes through the explode as the reader's own object, z 75/-25 kept",
                string.Join(";", fmx.Select(e => ZMembers(e) + " same object " + ReferenceEquals(e, fm))));

            // Every ezdxf point within 1e-6 (N1: the LINE end; the others: the insertion point).
            foreach (var (path, handle, ex, ey) in FollowPoints)
            {
                var found = x.Entities.Where(e => e.Provenance.Handle == handle && string.Join(">", e.Provenance.InsertPath) == path).ToList();
                var name = "follow: " + path + " " + handle + " (" + (found.Count == 1 ? found[0].Provenance.EntityType : "?") + ")";
                if (found.Count != 1)
                {
                    c(false, name + " equals ezdxf 1.4.2 within 1e-6", "found " + found.Count.ToString(CultureInfo.InvariantCulture) + " entities; paths "
                        + string.Join(",", x.Entities.Where(e => e.Provenance.Handle == handle).Select(e => string.Join(">", e.Provenance.InsertPath))));
                    continue;
                }
                var got = LeafPointsOf(found[0]);
                var label = handle == "N1" ? "end" : "insert";
                var ok = got.TryGetValue(label, out var point);
                var error = ok ? Distance(point, ex, ey) : double.PositiveInfinity;
                c(error <= Eps && ZeroZ(found[0]), name + " " + label + " equals ezdxf 1.4.2 within 1e-6 and the copy's z members are 0",
                    (ok ? P(point) : "no " + label) + " expected (" + F(ex) + "," + F(ey) + ") error " + F(error) + " " + ZMembers(found[0]));
            }
            var cells = x.Entities.Count(e => e.Provenance.Handle is "MA" or "MB");
            c(cells == 24, "follow: 24 MINSERT ATTRIB copies (MI 2x3 and MJ 3x2 under M1 and M2)", cells.ToString(CultureInfo.InvariantCulture));

            // What the reader keeps for a justified ATTRIB/ATTDEF: the group 11 point with the z of group 31.
            var jz = drawing.Blocks.Single(b => b.Name == "JZ").Entities.ToDictionary(e => e.Provenance.Handle!, StringComparer.Ordinal);
            var js = drawing.Blocks.Single(b => b.Name == "JHOLD").Entities.OfType<DxfInsert>().Single().Attributes.ToDictionary(a => a.Provenance.Handle!, StringComparer.Ordinal);
            var kept = new (string Name, DxfEntity Entity, double X, double Y, double Z, double Tolerance)[]
            {
                ("JT", jz["JT"], 50, 60, 1300, 0), ("JU", jz["JU"], -120, -80, -400, 0), ("JK", jz["JK"], 460, 100, 2100, 0),
                ("JL", jz["JL"], 350, 320, 1700, 0), ("JM", jz["JM"], 90, 250, -800, 0), ("JN", jz["JN"], -299.99991, -120.00009, -900.000018, 1e-8),
                ("JR", js["JR"], 2160, 1050, 1900, 0), ("JS", js["JS"], 2050, 950, 1400, 0),
            };
            foreach (var (name, entity, ex, ey, ez, tolerance) in kept)
            {
                var point = LeafPointsOf(entity)["insert"];
                var z = Member(entity, "Elevation")!.Value;
                c(Distance(point, ex, ey) <= Math.Max(tolerance, 1e-9) && Math.Abs(z - ez) <= Math.Max(tolerance, 1e-9),
                    "follow: reader keeps " + name + " at (" + F(ex) + "," + F(ey) + ") z " + F(ez) + (entity is DxfText ? " (TEXT: group 10)" : " (justified: group 11, z of group 31)"),
                    P(point) + " z " + F(z));
            }
        }
        catch (Exception error)
        {
            c(false, "follow unexpected exception", error.GetType().Name + ": " + error.Message);
        }

        // A non-finite group 43 is refused like a non-finite 41/42: the file fails with a typed bad-number at the value.
        try
        {
            string Scaled(string group) => G("0 SECTION|2 BLOCKS|0 BLOCK|5 B0|8 0|2 BOX|70 0|10 0|20 0|30 0|0 LINE|5 B1|8 0|10 0|20 0|11 100|21 0|0 ENDBLK|5 B2|8 0|0 ENDSEC")
                + G("0 SECTION|2 ENTITIES|0 INSERT|5 S0|8 0|2 BOX|10 0|20 0|" + group + "|0 ENDSEC|0 EOF");
            foreach (var group in new[] { "43 NaN", "43 inf", "43 -Infinity", "43 1e999", "41 NaN", "42 1e999" })
            {
                var text = Scaled(group);
                var expectedLine = Array.IndexOf(text.Split('\n'), group[3..]) + 1;
                string outcome;
                try
                {
                    var d = DxfReader.Parse(new UTF8Encoding(false).GetBytes(text), "scale-nonfinite.dxf");
                    outcome = "parsed: " + d.Entities.Count.ToString(CultureInfo.InvariantCulture) + " entities, warnings " + string.Join(",", d.Warnings.Select(w => w.Code));
                }
                catch (DxfFormatException e)
                {
                    outcome = e.Code + "@" + e.Line.ToString(CultureInfo.InvariantCulture) + ":" + e.Message;
                }
                c(outcome.StartsWith("bad-number@" + expectedLine.ToString(CultureInfo.InvariantCulture) + ":group " + group[..2] + " value is not a finite number", StringComparison.Ordinal),
                    "follow: INSERT group " + group + " is refused bad-number at line " + expectedLine.ToString(CultureInfo.InvariantCulture) + " (non-finite 43 like 41/42)", outcome);
            }
        }
        catch (Exception error)
        {
            c(false, "follow nonfinite unexpected exception", error.GetType().Name + ": " + error.Message);
        }

        // CadToBimIr's candidate copies, directly: Input.AddCandidate scales a LINE and an LWPOLYLINE that carry z and
        // the copies it keeps have z members 0 (the drop is pinned, not only its effect on draft bytes).
        try
        {
            const System.Reflection.BindingFlags Any = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
            var inputType = typeof(CadToBimIr).GetNestedType("Input", System.Reflection.BindingFlags.NonPublic) ?? throw new InvalidOperationException("CadToBimIr.Input not found");
            var budgetType = typeof(CadToBimIr).GetNestedType("Budget", System.Reflection.BindingFlags.NonPublic) ?? throw new InvalidOperationException("CadToBimIr.Budget not found");
            var add = inputType.GetMethod("AddCandidate", Any) ?? throw new InvalidOperationException("Input.AddCandidate not found");
            var provenance = new DxfProvenance("cand.dxf", "W1", "WALLS", "LINE", 3);
            var line = new DxfLine(provenance, new Point2(1, 2), new Point2(5, 2)) { StartZ = 500, EndZ = -300 };
            var polyline = new DxfPolyline(provenance with { Handle = "W2", EntityType = "LWPOLYLINE" }, new[] { new DxfVertex(new Point2(0, 3), 0), new DxfVertex(new Point2(4, 3), 0) }, false) { Elevation = 250 };
            foreach (var factor in new[] { 1.0, 1000.0 })
            {
                var budget = Activator.CreateInstance(budgetType, Any, null, new object[] { 1_000_000L }, CultureInfo.InvariantCulture);
                var input = Activator.CreateInstance(inputType, Any, null, new object?[] { "cand.dxf", "dxf", factor, 1000, budget }, CultureInfo.InvariantCulture);
                add.Invoke(input, new object?[] { line, factor, 0, null });
                add.Invoke(input, new object?[] { polyline, factor, 0, null });
                var candidates = (List<DxfEntity>)(inputType.GetProperty("Candidates", Any)?.GetValue(input) ?? throw new InvalidOperationException("Input.Candidates not found"));
                var ok = candidates.Count == 2 && candidates[0] is DxfLine { StartZ: 0.0, EndZ: 0.0 } l && l.Start == new Point2(factor, 2 * factor) && l.End == new Point2(5 * factor, 2 * factor)
                    && candidates[1] is DxfPolyline { Elevation: 0.0 } p && p.Vertices[1].Point == new Point2(4 * factor, 3 * factor);
                c(ok, "follow: draft: limit pinned directly: CadToBimIr's candidate copies scaled by " + F(factor) + " drop the z members (LINE 500/-300, LWPOLYLINE 250 -> 0)",
                    string.Join(" ", candidates.Select(e => e.Provenance.Handle + ":" + ZMembers(e) + " " + string.Join(";", LeafPointsOf(e).Values.Select(P)))));
            }
        }
        catch (Exception error)
        {
            c(false, "follow draft candidates unexpected exception", (error.InnerException ?? error).GetType().Name + ": " + (error.InnerException ?? error).Message);
        }
    }

    // ---------- P6-42: near-Z text follow-ups: strict 30/31, aligned/fit text, Relabel's attribute arm, handles ----------
    //
    // AlignedDrawing() mirrors ALIGN_* in tests/cad/tools/minsert_ezdxf_centres.py (section P6-42 align_main).
    // * Aligned / fit text (72 = 3 / 5): ezdxf's Text.get_placement() gives the group 10 point (insert) as p1 for ALIGNED
    //   and FIT (group 11 is the second point p2); DxfReader keeps the group 10 point with the z of group 30 for TEXT and
    //   for ATTRIB/ATTDEF (justified only for 72 = 1/2/4 or 74 != 0). Every leaf has 31 != 30, so taking the z of group
    //   31 would be 1.2e-4..3.6e-4 off; the group 11 point (p2) is not modelled (documented limit, pinned below).
    // * Strict 30/31: a justified ATTRIB/ATTDEF in its own near +-Z OCS places its group 11 point with the z of group 31,
    //   so a non-finite 31 (and a non-finite 30, which the unjustified reading refuses through the same OCS) fails the
    //   file with a typed bad-number like every other z group that moves XY in a near +-Z OCS (group 30 of a TEXT or an
    //   unjustified ATTDEF, group 38). Under an exact +-Z OCS the z only feeds Elevation, so a non-finite 30/31 still reads
    //   as 0 (the P6-38 tolerance, pinned both ways).
    // * Relabel's DxfAttribute arm (a non-definition attribute placed by an identity transform) is not reachable from
    //   DxfReader output (an ATTRIB without its INSERT is dropped as attrib-orphan, also inside a block; block entities
    //   hold only ATTDEFs, which EmitBlock routes through EmitAttribute), but it is reachable through the public API: a
    //   hand-built DxfBlock holding an attribute with IsDefinition false. Kept and pinned (the copy's Elevation is 0).
    // * Handles: every group 5 value of FollowDrawing() and AlignedDrawing() is unique (case-insensitive).
    private static string AlignedDrawing() =>
        G("0 SECTION|2 HEADER|9 $INSUNITS|70 4|0 ENDSEC")
        + G("0 SECTION|2 BLOCKS|0 BLOCK|5 A0|8 0|2 AF|70 0|10 40|20 -30|30 0")
        + G("0 TEXT|5 FA|8 0|10 50|20 60|30 1300|11 450|21 60|31 1700|40 100|72 3|1 FA")
        + G("0 TEXT|5 FF|8 0|10 120|20 -80|30 400|11 520|21 -80|31 900|40 100|72 5|1 FF|210 0|220 0|230 -1")
        + G("0 TEXT|5 FN|8 0|10 -200|20 150|30 600|11 200|21 150|31 1100|40 100|72 3|1 FN|210 1e-7|220 -1e-7|230 1")
        + G("0 ATTDEF|5 FB|8 0|10 300|20 300|30 1000|11 700|21 300|31 1700|40 100|1 X|3 FB?|2 FB|70 2|72 3|210 -1e-7|220 2e-7|230 -1")
        + G("0 ATTDEF|5 FG|8 0|10 -150|20 250|30 800|11 250|21 250|31 1200|40 100|1 X|3 FG?|2 FG|70 2|72 5")
        + G("0 ENDBLK|5 A9|8 0")
        + G("0 BLOCK|5 T0|8 0|2 TAG|70 0|10 0|20 0|30 0|0 LINE|5 T1|8 0|10 0|20 0|11 500|21 0|0 ENDBLK|5 T2|8 0")
        + G("0 BLOCK|5 H0|8 0|2 AHOLD|70 0|10 10|20 20|30 0")
        + G("0 INSERT|5 AI|8 0|2 TAG|66 1|10 2000|20 1000|30 1200|50 20")
        + G("0 ATTRIB|5 FR|8 0|10 2100|20 1050|30 1900|11 2500|21 1050|31 1400|40 150|1 FR|2 R|70 0|72 3")
        + G("0 ATTRIB|5 FS|8 0|10 -2000|20 900|30 1900|11 -1600|21 900|31 2600|40 150|1 FS|2 S|70 0|72 5|210 0|220 0|230 -1|0 SEQEND|5 AQ|8 0")
        + G("0 ENDBLK|5 H1|8 0|0 ENDSEC")
        + G("0 SECTION|2 ENTITIES")
        + G("0 INSERT|5 A1|8 ROOMS|2 AF|10 50000|20 20000|30 700|41 1.2|42 1.2|50 25|210 3e-7|220 -2e-7|230 1")
        + G("0 INSERT|5 A2|8 ROOMS|2 AF|10 -40000|20 30000|30 -300|41 0.9|42 0.9|43 -1.5|50 -40|210 -2e-7|220 1e-7|230 -1")
        + G("0 INSERT|5 A3|8 ROOMS|2 AHOLD|10 20000|20 -50000|30 0|50 10|210 2e-7|220 3e-7|230 -1")
        + G("0 ENDSEC|0 EOF");

    // ezdxf 1.4.2 WCS points (generator section P6-42 align_main): the transformed group 10 point of each 72 = 3/5 leaf.
    private static readonly (string Path, string Handle, double X, double Y)[] AlignedPoints =
    {
        ("A1", "FA", 49965.23352117541, 20102.95226014045),
        ("A1", "FF", 49851.34609059236, 19864.478766523192),
        ("A1", "FN", 49647.69829847912, 20074.048127792546),
        ("A1", "FB", 49462.869291053445, 20186.469859675566),
        ("A1", "FG", 49651.362538609756, 20208.162152767036),
        ("A2", "FA", 39941.040253627114, 30056.264286405312),
        ("A2", "FF", 40139.23578224482, 30058.089445854363),
        ("A2", "FN", 40061.334240288415, 30262.94112740048),
        ("A2", "FB", 40043.501392759565, 30424.208523909132),
        ("A2", "FG", 39969.01142213214, 30302.959730922234),
        ("A3>AI", "FR", -21879.39020079522, -48622.722753071364),
        ("A3>AI", "FS", -21806.95741214403, -48787.80987378988),
    };

    // The group 5 values of a G()-built drawing, in file order.
    private static List<string> HandlesOf(string text)
    {
        var lines = text.Split('\n');
        var handles = new List<string>();
        for (var k = 0; k + 1 < lines.Length; k += 2)
            if (lines[k] == "5") handles.Add(lines[k + 1]);
        return handles;
    }

    private static void RunAligned(Action<bool, string, string> c)
    {
        // Handles of the P6-40 and P6-42 drawings are unique.
        foreach (var (name, text) in new[] { ("FollowDrawing", FollowDrawing()), ("AlignedDrawing", AlignedDrawing()) })
        {
            var handles = HandlesOf(text);
            var duplicates = handles.GroupBy(h => h, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1).Select(g => g.Key + "x" + g.Count().ToString(CultureInfo.InvariantCulture)).ToList();
            c(handles.Count > 10 && duplicates.Count == 0, "aligned: " + name + "() group 5 handles are unique (" + handles.Count.ToString(CultureInfo.InvariantCulture) + ")",
                "duplicates " + string.Join(",", duplicates));
        }

        // Aligned / fit text: every ezdxf point within 1e-6, and what the reader keeps.
        try
        {
            var drawing = DxfReader.Parse(new UTF8Encoding(false).GetBytes(AlignedDrawing()), "aligned-ezdxf.dxf");
            var x = drawing.Explode();
            c(drawing.Warnings.Count == 0 && drawing.Unsupported.Count == 0 && x.Warnings.Count == 0,
                "aligned: no reader or explode warning and nothing unsupported",
                "reader " + string.Join(",", drawing.Warnings.Select(w => w.Code + "@" + w.Line.ToString(CultureInfo.InvariantCulture))) + " explode " + string.Join(",", x.Warnings.Select(w => w.Code)));
            foreach (var (path, handle, ex, ey) in AlignedPoints)
            {
                var found = x.Entities.Where(e => e.Provenance.Handle == handle && string.Join(">", e.Provenance.InsertPath) == path).ToList();
                var name = "aligned: " + path + " " + handle + " (" + (found.Count == 1 ? found[0].Provenance.EntityType : "?") + ")";
                if (found.Count != 1)
                {
                    c(false, name + " group 10 point equals ezdxf 1.4.2 within 1e-6", "found " + found.Count.ToString(CultureInfo.InvariantCulture));
                    continue;
                }
                var got = LeafPointsOf(found[0]);
                var ok = got.TryGetValue("insert", out var point);
                var error = ok ? Distance(point, ex, ey) : double.PositiveInfinity;
                c(error <= Eps && ZeroZ(found[0]), name + " group 10 point equals ezdxf 1.4.2 within 1e-6 and the copy's z members are 0",
                    (ok ? P(point) : "no insert") + " expected (" + F(ex) + "," + F(ey) + ") error " + F(error) + " " + ZMembers(found[0]));
            }
            var af = drawing.Blocks.Single(b => b.Name == "AF").Entities.ToDictionary(e => e.Provenance.Handle!, StringComparer.Ordinal);
            var ai = drawing.Blocks.Single(b => b.Name == "AHOLD").Entities.OfType<DxfInsert>().Single().Attributes.ToDictionary(a => a.Provenance.Handle!, StringComparer.Ordinal);
            // Near-Z leaves: the OCS point moves by z x 1e-7 or so; 1e-3 still tells group 10 from group 11 (400 away)
            // and the z of group 30 from that of 31 (400..700 away).
            var kept = new (string Name, DxfEntity Entity, double X, double Y, double Z, double Tolerance)[]
            {
                ("FA", af["FA"], 50, 60, 1300, 0), ("FF", af["FF"], -120, -80, -400, 0), ("FN", af["FN"], -200, 150, 600, 1e-3),
                ("FB", af["FB"], -300, 300, -1000, 1e-3), ("FG", af["FG"], -150, 250, 800, 0),
                ("FR", ai["FR"], 2100, 1050, 1900, 0), ("FS", ai["FS"], 2000, 900, -1900, 0),
            };
            foreach (var (name, entity, ex, ey, ez, tolerance) in kept)
            {
                var point = LeafPointsOf(entity)["insert"];
                var z = Member(entity, "Elevation")!.Value;
                c(Distance(point, ex, ey) <= Math.Max(tolerance, 1e-9) && Math.Abs(z - ez) <= Math.Max(tolerance, 1e-9),
                    "aligned: reader keeps " + name + " (" + entity.Provenance.EntityType + " 72 = 3/5) at its group 10 point (" + F(ex) + "," + F(ey) + ") with the z of group 30 (" + F(ez) + "); group 11 is not modelled",
                    P(point) + " z " + F(z));
            }
        }
        catch (Exception error)
        {
            c(false, "aligned unexpected exception", error.GetType().Name + ": " + error.Message);
        }

        // Strict 30/31 under a near +-Z OCS of the attribute's own; the exact +-Z tolerance pinned the other way.
        try
        {
            const string NearPlus = "|210 1e-7|220 -1e-7|230 1";
            const string NearMinus = "|210 2e-7|220 1e-7|230 -1";
            const string MinusZ = "|210 0|220 0|230 -1";
            string Definition(string z30, string z31, string justify, string ocs) =>
                G("0 SECTION|2 BLOCKS|0 BLOCK|5 B0|8 0|2 BOX|70 0|10 0|20 0|30 0")
                + G("0 ATTDEF|5 B1|8 0|10 100|20 50|30 " + z30 + "|11 160|21 70|31 " + z31 + "|40 100|1 X|3 P?|2 P|70 2" + justify + ocs)
                + G("0 ENDBLK|5 B2|8 0|0 ENDSEC|0 SECTION|2 ENTITIES|0 INSERT|5 S0|8 0|2 BOX|10 0|20 0|0 ENDSEC|0 EOF");
            string Attribute(string z30, string z31, string justify, string ocs) =>
                G("0 SECTION|2 BLOCKS|0 BLOCK|5 B0|8 0|2 BOX|70 0|10 0|20 0|30 0|0 LINE|5 B1|8 0|10 0|20 0|11 100|21 0|0 ENDBLK|5 B2|8 0|0 ENDSEC")
                + G("0 SECTION|2 ENTITIES|0 INSERT|5 S0|8 0|2 BOX|66 1|10 0|20 0")
                + G("0 ATTRIB|5 S1|8 0|10 100|20 50|30 " + z30 + "|11 160|21 70|31 " + z31 + "|40 100|1 v|2 P|70 0" + justify + ocs + "|0 SEQEND|5 S2|8 0|0 ENDSEC|0 EOF");
            // (label, text, the non-finite value's text or null when the file must parse, expected Elevation when it parses)
            var cases = new (string Label, string Text, string? Bad, double Elevation)[]
            {
                ("ATTDEF 72 1 near +Z 31 NaN", Definition("500", "NaN", "|72 1", NearPlus), "NaN", 0),
                ("ATTDEF 72 1 near +Z 31 inf", Definition("500", "inf", "|72 1", NearPlus), "inf", 0),
                ("ATTDEF 72 1 near +Z 31 1e999", Definition("500", "1e999", "|72 1", NearPlus), "1e999", 0),
                ("ATTDEF 72 1 near +Z 30 NaN", Definition("NaN", "700", "|72 1", NearPlus), "NaN", 0),
                ("ATTDEF 74 2 near -Z 31 -Infinity", Definition("500", "-Infinity", "|74 2", NearMinus), "-Infinity", 0),
                ("ATTDEF 74 2 near -Z 30 1e999", Definition("1e999", "700", "|74 2", NearMinus), "1e999", 0),
                ("ATTRIB 72 4 near +Z 31 NaN", Attribute("500", "NaN", "|72 4", NearPlus), "NaN", 0),
                ("ATTRIB 72 2 near -Z 30 inf", Attribute("inf", "700", "|72 2", NearMinus), "inf", 0),
                // Control: the unjustified reading already refused a non-finite 30 through a near-Z OCS.
                ("ATTDEF 72 0 near +Z 30 NaN (control)", Definition("NaN", "700", "", NearPlus), "NaN", 0),
                // Tolerated: under an exact +-Z OCS a non-finite z reads as 0 (Elevation only, no XY effect).
                ("ATTDEF 72 1 +Z 31 NaN (tolerated)", Definition("500", "NaN", "|72 1", ""), null, 0),
                ("ATTDEF 72 1 exact -Z 31 inf (tolerated)", Definition("500", "inf", "|72 1", MinusZ), null, 0),
                ("ATTRIB 74 1 +Z 31 1e999 (tolerated)", Attribute("500", "1e999", "|74 1", ""), null, 0),
                ("ATTDEF 72 1 +Z 30 NaN (not read when justified)", Definition("NaN", "700", "|72 1", ""), null, 700),
                ("ATTDEF 72 0 +Z 30 NaN (tolerated)", Definition("NaN", "700", "", ""), null, 0),
                // Not read: an unjustified attribute's 31 in a near-Z OCS.
                ("ATTRIB 72 0 near +Z 31 NaN (not read when unjustified)", Attribute("500", "NaN", "", NearPlus), null, 500),
            };
            foreach (var (label, text, bad, elevation) in cases)
            {
                string outcome;
                DxfAttribute? read = null;
                try
                {
                    var d = DxfReader.Parse(new UTF8Encoding(false).GetBytes(text), "strict-z.dxf");
                    read = d.Blocks.SelectMany(b => b.Entities).OfType<DxfAttribute>().Concat(d.Entities.OfType<DxfInsert>().SelectMany(i => i.Attributes)).SingleOrDefault();
                    outcome = "parsed: warnings " + string.Join(",", d.Warnings.Select(w => w.Code)) + " elevation " + (read is null ? "none" : F(read.Elevation));
                }
                catch (DxfFormatException e)
                {
                    outcome = e.Code + "@" + e.Line.ToString(CultureInfo.InvariantCulture) + ":" + e.Message;
                }
                if (bad is not null)
                {
                    var lines = text.Split('\n');
                    var line = Array.IndexOf(lines, bad) + 1;
                    var code = lines[line - 2];
                    c(outcome.StartsWith("bad-number@" + line.ToString(CultureInfo.InvariantCulture) + ":group " + code + " value is not a finite number", StringComparison.Ordinal),
                        "aligned: strict z: " + label + " is refused bad-number at line " + line.ToString(CultureInfo.InvariantCulture) + " (group " + code + ")", outcome);
                }
                else
                {
                    c(read is not null && Math.Abs(read.Elevation - elevation) <= 1e-3 && outcome.StartsWith("parsed: warnings  ", StringComparison.Ordinal),
                        "aligned: strict z: " + label + " parses with Elevation " + F(elevation), outcome);
                }
            }
        }
        catch (Exception error)
        {
            c(false, "aligned strict z unexpected exception", error.GetType().Name + ": " + error.Message);
        }

        // Relabel's DxfAttribute arm: unreachable from DxfReader output, reachable through a hand-built DxfBlock.
        try
        {
            var orphan = DxfReader.Parse(new UTF8Encoding(false).GetBytes(
                G("0 SECTION|2 BLOCKS|0 BLOCK|5 B0|8 0|2 BOX|70 0|10 0|20 0|30 0|0 ATTRIB|5 B1|8 0|10 5|20 6|30 500|40 50|1 v|2 T|70 0|0 ATTDEF|5 B3|8 0|10 7|20 8|30 400|40 50|1 K|3 K?|2 K|70 2|0 ENDBLK|5 B2|8 0|0 ENDSEC")
                + G("0 SECTION|2 ENTITIES|0 INSERT|5 S0|8 0|2 BOX|10 0|20 0|0 ENDSEC|0 EOF")), "orphan.dxf");
            var held = orphan.Blocks.Single().Entities;
            c(held.Count == 1 && held[0] is DxfAttribute { IsDefinition: true } && orphan.Warnings.Select(w => w.Code).SequenceEqual(new[] { "attrib-orphan" }),
                "aligned: relabel: DxfReader keeps no ATTRIB in a block (an ATTRIB without its INSERT is dropped as attrib-orphan), so the arm is not reached from a read file",
                "block " + string.Join(",", held.Select(e => e.Provenance.EntityType + (e is DxfAttribute a ? ":" + a.IsDefinition : ""))) + " warnings " + string.Join(",", orphan.Warnings.Select(w => w.Code)));

            var provenance = new DxfProvenance("hand.dxf", "HA", "0", "ATTRIB", 3);
            var attribute = new DxfAttribute(provenance, "T", new Point2(5, 6), 50, 0, "v", "v", false) { Elevation = 500 };
            var block = new DxfBlock("HB", new Point2(0, 0), "HB0", 1, new DxfEntity[] { attribute });
            foreach (var (insertion, label) in new[] { (new Point2(0, 0), "identity"), (new Point2(10, 0), "moved") })
            {
                var insert = new DxfInsert(new DxfProvenance("hand.dxf", "HQ", "ROOMS", "INSERT", 9), "HB", insertion, 1, 1, 0);
                var drawing = new DxfDrawing("hand.dxf", 4, DxfUnits.Millimetres, 0.001, Array.Empty<DxfLayer>(), new[] { block }, new DxfEntity[] { insert, attribute }, Array.Empty<DxfProvenance>(), Array.Empty<DxfWarning>());
                var x = drawing.Explode();
                var placed = x.Entities.Where(e => e.Provenance.InsertPath.Count == 1).ToList();
                var top = x.Entities.Where(e => e.Provenance.InsertPath.Count == 0).ToList();
                c(x.Warnings.Count == 0 && placed.Count == 1 && placed[0] is DxfAttribute { IsDefinition: false, Elevation: 0.0 } pa && pa.Insertion == new Point2(5 + insertion.X, 6)
                    && pa.Provenance.Layer == "ROOMS" && pa.Provenance.InsertPath[0] == "HQ"
                    && top.Count == 1 && ReferenceEquals(top[0], attribute),
                    "aligned: relabel: a hand-built block's non-definition attribute placed by an " + label + " insert is a placed copy with Elevation 0 (Relabel's DxfAttribute arm is reachable through the public API); the model-space one is the object itself",
                    string.Join(" ", x.Entities.Select(e => e.Provenance.Handle + "[" + string.Join(">", e.Provenance.InsertPath) + "]:" + ZMembers(e) + " " + string.Join(";", LeafPointsOf(e).Values.Select(P)))));
            }
        }
        catch (Exception error)
        {
            c(false, "aligned relabel unexpected exception", error.GetType().Name + ": " + error.Message);
        }
    }

    // ---------- P6-44: near-Z text: justified TEXT placement, 30/31 error order, A1/J1 cross-reference, generator check ----------
    //
    // JustifiedDrawing() mirrors JUST_* in tests/cad/tools/minsert_ezdxf_centres.py (section P6-44 justify_main).
    // * Justified TEXT (72 = 1/2/4 or 73 != 0, not aligned/fit): ezdxf 1.4.2's Text.get_placement() places it on the
    //   group 11 point (align_point, falling back to group 10 when 11 is absent). DxfReader keeps the group 10 point with
    //   the z of group 30. Documented limit, pinned: DxfText has no justification member, so its Insertion stays the
    //   left baseline start (AutoCAD writes it recomputed from 11; ezdxf's set_placement writes 10 = 11), which with
    //   RotationDegrees and Height describes the text for a left-aligned reading; taking group 11 would need a model
    //   change (a serialized alignment member) and moves room labels by up to half the text width. Every placed copy
    //   equals ezdxf's transformed group 10 point within 1e-6, and lies exactly ezdxf's measured distance (62..131 mm
    //   here) from ezdxf's placement point; TG (no group 11) equals both. Justified ATTRIB/ATTDEF keep group 11 (P6-40).
    // * Error order: a justified ATTRIB/ATTDEF in its own near +-Z OCS checks group 30 first, so when both 30 and 31 are
    //   non-finite the bad-number is at group 30's line, also when 31 comes first in the file; a justified TEXT reads
    //   only 30 (a non-finite 31 alone parses). Under an exact +-Z OCS both read as 0 (P6-38/P6-42 tolerance).
    // * Cross-reference: P6-42's A1/A2 FA/FF constants, P6-40's J1/J2 JT/JU constants and this section's K1/K2 TA/TB
    //   group 10 constants are the same ezdxf numbers for the same insert and leaf parameters (checked here exactly).
    // * Generator check: the offline-only reason in the file header is pinned here, with the generator's --check mode.
    private static string JustifiedDrawing() =>
        G("0 SECTION|2 HEADER|9 $INSUNITS|70 4|0 ENDSEC")
        + G("0 SECTION|2 BLOCKS|0 BLOCK|5 K0|8 0|2 JB|70 0|10 40|20 -30|30 0")
        + G("0 TEXT|5 TA|8 0|10 50|20 60|30 1300|11 150|21 60|31 1700|40 100|72 1|1 TA")
        + G("0 TEXT|5 TB|8 0|10 120|20 -80|30 400|11 220|21 -80|31 900|40 100|72 2|1 TB|210 0|220 0|230 -1")
        + G("0 TEXT|5 TC|8 0|10 -200|20 150|30 600|11 -100|21 180|31 1100|40 100|72 4|1 TC|210 1e-7|220 -1e-7|230 1")
        + G("0 TEXT|5 TD|8 0|10 300|20 300|30 1000|11 300|21 420|31 1000|40 100|72 0|73 1|1 TD")
        + G("0 TEXT|5 TE|8 0|10 -150|20 250|30 800|11 -60|21 250|31 1200|40 100|72 1|73 3|1 TE|210 -1e-7|220 2e-7|230 -1")
        + G("0 TEXT|5 TF|8 0|10 250|20 -150|30 500|11 330|21 -110|31 500|40 100|72 2|73 2|1 TF|210 0|220 0|230 -1")
        + G("0 TEXT|5 TG|8 0|10 400|20 100|30 2100|40 100|72 1|1 TG")
        + G("0 ENDBLK|5 K9|8 0|0 ENDSEC")
        + G("0 SECTION|2 ENTITIES")
        + G("0 INSERT|5 K1|8 ROOMS|2 JB|10 50000|20 20000|30 700|41 1.2|42 1.2|50 25|210 3e-7|220 -2e-7|230 1")
        + G("0 INSERT|5 K2|8 ROOMS|2 JB|10 -40000|20 30000|30 -300|41 0.9|42 0.9|43 -1.5|50 -40|210 -2e-7|220 1e-7|230 -1")
        + G("0 ENDSEC|0 EOF");

    // ezdxf 1.4.2 WCS points (generator section P6-44 justify_main): (insert path, leaf handle, transformed group 10
    // point x, y, transformed Text.get_placement() p1 x, y).
    private static readonly (string Path, string Handle, double X, double Y, double PX, double PY)[] JustifiedPoints =
    {
        ("K1", "TA", 49965.23352117541, 20102.95226014045, 50073.990575619806, 20153.66637154933),
        ("K1", "TB", 49851.34609059236, 19864.478766523192, 49742.589006147966, 19813.76467511431),
        ("K1", "TC", 49647.69829847912, 20074.048127792546, 49741.241205236416, 20157.389270513377),
        ("K1", "TD", 50115.4117079051, 20490.754441329205, 50054.554678214445, 20621.26276266248),
        ("K1", "TE", 49977.6326937947, 20360.305180433414, 49879.751248720626, 20314.66255488529),
        ("K1", "TF", 49745.46197980086, 19722.42048358057, 49638.17075568179, 19725.35190423122),
        ("K1", "TG", 50325.59735516724, 20323.954543849297, 50325.59735516724, 20323.954543849297),
        ("K2", "TA", 39941.040253627114, 30056.264286405312, 39872.09637374641, 29998.413341533524),
        ("K2", "TB", 40139.23578224482, 30058.089445854363, 40208.179632125524, 30115.94040572615),
        ("K2", "TC", 40061.334240288415, 30262.94112740048, 39975.03511939962, 30225.773304095466),
        ("K2", "TD", 39629.83804023306, 30077.10271893954, 39560.416978386915, 30159.83551879639),
        ("K2", "TE", 39762.17890508381, 30129.407472897965, 39824.22836627334, 30181.473407578127),
        ("K2", "TF", 40269.35857149999, 30085.03481127119, 40301.37341745584, 30158.893119120905),
        ("K2", "TG", 39676.59614009593, 29881.363669306338, 39676.59614009593, 29881.363669306338),
    };

    // The pairs (code, value) of the record with the given group 5 handle in a G()-built drawing, without 5, 2 and 1.
    private static List<string> RecordOf(string text, string handle)
    {
        var lines = text.Split('\n');
        var pairs = new List<(string Code, string Value)>();
        for (var k = 0; k + 1 < lines.Length; k += 2) pairs.Add((lines[k], lines[k + 1]));
        var at = pairs.FindIndex(p => p.Code == "5" && p.Value == handle);
        if (at < 1) return new List<string> { "missing " + handle };
        var record = new List<string> { pairs[at - 1].Value };
        for (var k = at + 1; k < pairs.Count && pairs[k].Code != "0"; k++)
            if (pairs[k].Code is not ("5" or "2" or "1")) record.Add(pairs[k].Code + " " + pairs[k].Value);
        return record;
    }

    // The header lines that record how CI runs the ezdxf generator check (pinned by RunJustified).
    private static readonly string[] GeneratorCheck =
    {
        "// P6-44 generator check, run in CI since P6-46: the engineering-gates ifc job (Linux, Python 3.12)"
            + " installs the pinned",
        "// ezdxf==1.4.2 from PyPI into its own venv and, with EZDXF_DISABLE_C_EXT=1 (the pure-Python ezdxf, as in"
            + " the source",
        "// checkout the constants were made with), runs tests/cad/tools/minsert_ezdxf_centres.py --check, which"
            + " compares the",
        "// constant rows the generator prints with this file both ways (a row matches by its names and its full"
            + " number list,",
        "// exact doubles) and exits 1 on any difference or on a planted self-test it does not catch. Offline, the"
            + " same check:",
        "//     PYTHONPATH=<ezdxf v1.4.2 checkout, commit 8240df57>/src python3"
            + " tests/cad/tools/minsert_ezdxf_centres.py --check",
    };

    private static void RunJustified(Action<bool, string, string> c)
    {
        var text = JustifiedDrawing();
        {
            var handles = HandlesOf(text);
            var duplicates = handles.GroupBy(h => h, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1)
                .Select(g => g.Key).ToList();
            c(handles.Count > 10 && duplicates.Count == 0, "justified: JustifiedDrawing() group 5 handles are unique ("
                + handles.Count.ToString(CultureInfo.InvariantCulture) + ")", "duplicates " + string.Join(",", duplicates));
        }

        // Justified TEXT: the group 10 point equals ezdxf's transformed insert; ezdxf's placement point is group 11.
        try
        {
            var drawing = DxfReader.Parse(new UTF8Encoding(false).GetBytes(text), "justified-ezdxf.dxf");
            var x = drawing.Explode();
            c(drawing.Warnings.Count == 0 && drawing.Unsupported.Count == 0 && x.Warnings.Count == 0,
                "justified: no reader or explode warning and nothing unsupported",
                "reader " + string.Join(",", drawing.Warnings.Select(w => w.Code + "@"
                    + w.Line.ToString(CultureInfo.InvariantCulture))) + " explode " + string.Join(",",
                    x.Warnings.Select(w => w.Code)));
            foreach (var (path, handle, ex, ey, px, py) in JustifiedPoints)
            {
                var found = x.Entities.Where(e => e.Provenance.Handle == handle
                    && string.Join(">", e.Provenance.InsertPath) == path).ToList();
                var name = "justified: " + path + " " + handle;
                if (found.Count != 1 || found[0] is not DxfText placed)
                {
                    c(false, name + " is one placed TEXT", "found " + found.Count.ToString(CultureInfo.InvariantCulture));
                    continue;
                }
                var error = Distance(placed.Insertion, ex, ey);
                c(error <= Eps && ZeroZ(placed), name
                    + " group 10 point equals ezdxf 1.4.2's transformed insert within 1e-6 and the copy's z members are 0",
                    P(placed.Insertion) + " expected (" + F(ex) + "," + F(ey) + ") error " + F(error) + " "
                        + ZMembers(placed));
                var offset = Distance(placed.Insertion, px, py);
                var measured = Math.Max(Math.Abs(ex - px), Math.Abs(ey - py));
                c(Math.Abs(offset - measured) <= Eps && (handle == "TG" ? measured == 0 : measured > 50),
                    name + (handle == "TG"
                        ? " (no group 11) is at ezdxf's placement point p1"
                        : " limit pinned: not at ezdxf's placement point p1 (group 11), off by the measured "
                            + F(Math.Round(measured, 3)) + " mm"),
                    "placement (" + F(px) + "," + F(py) + ") offset " + F(offset) + " measured " + F(measured));
            }
            var jb = drawing.Blocks.Single(b => b.Name == "JB").Entities.ToDictionary(e => e.Provenance.Handle!,
                StringComparer.Ordinal);
            // Near-Z leaves: the OCS point moves by z x 1e-7 or so; 1e-3 still tells group 10 from group 11 (>= 30 away)
            // and the z of group 30 from that of 31 (400..500 away for TC/TE).
            var kept = new (string Name, double X, double Y, double Z, double Tolerance)[]
            {
                ("TA", 50, 60, 1300, 0), ("TB", -120, -80, -400, 0), ("TC", -200, 150, 600, 1e-3), ("TD", 300, 300, 1000, 0),
                ("TE", 150, 250, -800, 1e-3), ("TF", -250, -150, -500, 0), ("TG", 400, 100, 2100, 0),
            };
            foreach (var (name, ex, ey, ez, tolerance) in kept)
            {
                var entity = (DxfText)jb[name];
                c(Distance(entity.Insertion, ex, ey) <= Math.Max(tolerance, 1e-9)
                    && Math.Abs(entity.Elevation - ez) <= Math.Max(tolerance, 1e-9),
                    "justified: reader keeps TEXT " + name + " at its group 10 point (" + F(ex) + "," + F(ey)
                        + ") with the z of group 30 (" + F(ez) + "); group 11 is not modelled",
                    P(entity.Insertion) + " z " + F(entity.Elevation));
            }
        }
        catch (Exception error)
        {
            c(false, "justified unexpected exception", error.GetType().Name + ": " + error.Message);
        }

        // Cross-reference: A1/A2 FA/FF (P6-42), J1/J2 JT/JU (P6-40) and K1/K2 TA/TB (P6-44) share one set of numbers.
        try
        {
            var aligned = AlignedDrawing();
            var follow = FollowDrawing();
            foreach (var (a, j, k) in new[] { ("A1", "J1", "K1"), ("A2", "J2", "K2") })
            {
                var ra = RecordOf(aligned, a);
                var rj = RecordOf(follow, j);
                var rk = RecordOf(text, k);
                c(ra.SequenceEqual(rj) && rj.SequenceEqual(rk), "justified: cross-reference: inserts " + a + ", " + j
                    + " and " + k + " have the same parameters",
                    string.Join(" ", ra) + " | " + string.Join(" ", rj) + " | " + string.Join(" ", rk));
                foreach (var (fa, jt, ta) in new[] { ("FA", "JT", "TA"), ("FF", "JU", "TB") })
                {
                    string Leaf(List<string> record) => string.Join(" ", record
                        .Where(g => g.Split(' ')[0] is "10" or "20" or "30" or "210" or "220" or "230"));
                    var la = Leaf(RecordOf(aligned, fa));
                    var lj = Leaf(RecordOf(follow, jt));
                    var lk = Leaf(RecordOf(text, ta));
                    var pa = AlignedPoints.Where(p => p.Path == a && p.Handle == fa).Select(p => (p.X, p.Y)).ToList();
                    var pj = FollowPoints.Where(p => p.Path == j && p.Handle == jt).Select(p => (p.X, p.Y)).ToList();
                    var pk = JustifiedPoints.Where(p => p.Path == k && p.Handle == ta).Select(p => (p.X, p.Y)).ToList();
                    c(la == lj && lj == lk && pa.Count == 1 && pj.Count == 1 && pk.Count == 1
                        && pa[0] == pj[0] && pj[0] == pk[0],
                        "justified: cross-reference: " + a + " " + fa + " (P6-42), " + j + " " + jt + " (P6-40) and " + k
                            + " " + ta + " (P6-44) have the same group 10/20/30 and OCS and the same ezdxf constant",
                        la + " | " + lj + " | " + lk + "; " + string.Join(";", pa.Concat(pj).Concat(pk).Select(p => "("
                            + F(p.X) + "," + F(p.Y) + ")")));
                }
            }
        }
        catch (Exception error)
        {
            c(false, "justified cross-reference unexpected exception", error.GetType().Name + ": " + error.Message);
        }

        // Error order when both group 30 and 31 are non-finite: group 30's line, whatever the file order.
        try
        {
            const string NearPlus = "|210 1e-7|220 -1e-7|230 1";
            const string NearMinus = "|210 2e-7|220 1e-7|230 -1";
            const string MinusZ = "|210 0|220 0|230 -1";
            string Definition(string z, string justify, string ocs) =>
                G("0 SECTION|2 BLOCKS|0 BLOCK|5 B0|8 0|2 BOX|70 0|10 0|20 0|30 0")
                + G("0 ATTDEF|5 B1|8 0|10 100|20 50|" + z + "|40 100|1 X|3 P?|2 P|70 2" + justify + ocs)
                + G("0 ENDBLK|5 B2|8 0|0 ENDSEC|0 SECTION|2 ENTITIES|0 INSERT|5 S0|8 0|2 BOX|10 0|20 0|0 ENDSEC|0 EOF");
            string Attribute(string z, string justify, string ocs) =>
                G("0 SECTION|2 BLOCKS|0 BLOCK|5 B0|8 0|2 BOX|70 0|10 0|20 0|30 0|0 LINE|5 B1|8 0|10 0|20 0|11 100|21 0|0 ENDBLK|5 B2|8 0|0 ENDSEC")
                + G("0 SECTION|2 ENTITIES|0 INSERT|5 S0|8 0|2 BOX|66 1|10 0|20 0")
                + G("0 ATTRIB|5 S1|8 0|10 100|20 50|" + z + "|40 100|1 v|2 P|70 0" + justify + ocs
                    + "|0 SEQEND|5 S2|8 0|0 ENDSEC|0 EOF");
            string Plain(string z, string justify, string ocs) =>
                G("0 SECTION|2 ENTITIES|0 TEXT|5 X1|8 0|10 100|20 50|" + z + "|40 100|1 T" + justify + ocs
                    + "|0 ENDSEC|0 EOF");
            // (label, text, group code whose value line is reported, its value; null code when the file must parse)
            var cases = new (string Label, string Text, string? Code, string? Value)[]
            {
                ("ATTDEF 72 1 near +Z 30 NaN, 31 inf", Definition("30 NaN|11 160|21 70|31 inf", "|72 1", NearPlus), "30",
                    "NaN"),
                ("ATTDEF 74 2 near -Z 30 1e999, 31 -Infinity", Definition("30 1e999|11 160|21 70|31 -Infinity", "|74 2",
                    NearMinus), "30", "1e999"),
                ("ATTDEF 72 4 near +Z 31 -1e999 written before 30 1e999", Definition("11 160|21 70|31 -1e999|30 1e999",
                    "|72 4", NearPlus), "30", "1e999"),
                ("ATTRIB 72 2 near -Z 30 inf, 31 NaN", Attribute("30 inf|11 160|21 70|31 NaN", "|72 2", NearMinus), "30",
                    "inf"),
                ("ATTRIB 74 1 near +Z 31 NaN written before 30 -inf", Attribute("11 160|21 70|31 NaN|30 -inf", "|74 1",
                    NearPlus), "30", "-inf"),
                ("TEXT 72 1 near +Z 30 NaN, 31 inf", Plain("30 NaN|11 160|21 70|31 inf", "|72 1", NearPlus), "30", "NaN"),
                ("TEXT 72 2 near -Z 31 inf only (31 not read for TEXT)", Plain("30 500|11 160|21 70|31 inf", "|72 2",
                    NearMinus), null, null),
                ("ATTDEF 72 1 exact -Z 30 NaN, 31 inf (tolerated)", Definition("30 NaN|11 160|21 70|31 inf", "|72 1",
                    MinusZ), null, null),
                ("ATTRIB 74 2 +Z 30 1e999, 31 NaN (tolerated)", Attribute("30 1e999|11 160|21 70|31 NaN", "|74 2", ""), null,
                    null),
                // P6-46: vertical-only justification. TEXT's vertical group is 73 (its 30 is placed through the OCS, 31
                // never read); ATTRIB/ATTDEF's is 74, their 73 is the field length, so 73 alone leaves them unjustified
                // (group 10 with the z of group 30 placed, 31 never read).
                ("TEXT 73 1 (vertical only) near +Z 30 NaN, 31 inf", Plain("30 NaN|11 160|21 70|31 inf", "|73 1", NearPlus),
                    "30", "NaN"),
                ("TEXT 73 3 (vertical only) near -Z 31 -inf written before 30 1e999", Plain("11 160|21 70|31 -inf|30 1e999",
                    "|73 3", NearMinus), "30", "1e999"),
                ("ATTDEF 73 2 only (field length, not justified) near +Z 30 NaN, 31 inf",
                    Definition("30 NaN|11 160|21 70|31 inf", "|73 2", NearPlus), "30", "NaN"),
                ("ATTRIB 73 1 only (field length, not justified) near -Z 30 500, 31 NaN (31 not read)",
                    Attribute("30 500|11 160|21 70|31 NaN", "|73 1", NearMinus), null, null),
            };
            foreach (var (label, drawingText, code, value) in cases)
            {
                string outcome;
                try
                {
                    var d = DxfReader.Parse(new UTF8Encoding(false).GetBytes(drawingText), "order-z.dxf");
                    var z = d.Entities.OfType<DxfText>().Select(t => t.Elevation)
                        .Concat(d.Blocks.SelectMany(b => b.Entities).OfType<DxfAttribute>()
                        .Concat(d.Entities.OfType<DxfInsert>().SelectMany(i => i.Attributes)).Select(a => a.Elevation))
                        .ToList();
                    outcome = "parsed: warnings " + string.Join(",", d.Warnings.Select(w => w.Code)) + " elevations "
                        + string.Join(",", z.Select(F));
                }
                catch (DxfFormatException e)
                {
                    outcome = e.Code + "@" + e.Line.ToString(CultureInfo.InvariantCulture) + ":" + e.Message;
                }
                if (code is not null)
                {
                    var lines = drawingText.Split('\n');
                    var line = Enumerable.Range(0, lines.Length - 1).First(k => lines[k] == code && lines[k + 1] == value)
                        + 2;
                    var other = Enumerable.Range(0, lines.Length - 1).Where(k => lines[k] == "31").Select(k => k
                        + 2).DefaultIfEmpty(0).First();
                    c(outcome.StartsWith("bad-number@" + line.ToString(CultureInfo.InvariantCulture) + ":group " + code
                        + " value is not a finite number", StringComparison.Ordinal),
                        "justified: error order: " + label + " is refused bad-number at group " + code + "'s line "
                            + line.ToString(CultureInfo.InvariantCulture) + " (group 31 at line "
                            + other.ToString(CultureInfo.InvariantCulture) + ")", outcome);
                }
                else
                {
                    c(outcome.StartsWith("parsed: warnings  elevations ", StringComparison.Ordinal),
                        "justified: error order: " + label + " parses", outcome);
                }
            }
        }
        catch (Exception error)
        {
            c(false, "justified error order unexpected exception", error.GetType().Name + ": " + error.Message);
        }

        // Generator check (P6-46): run in CI by the ifc job, recorded in this file's header; the generator has the
        // two-way --check mode with planted self-tests.
        try
        {
            var root = RepoRoot();
            var source = File.ReadAllText(Path.Combine(root, "tests", "cad", "MinsertEzdxfTests.cs")).Replace("\r\n", "\n",
                StringComparison.Ordinal);
            var header = source[..source.IndexOf("internal static class MinsertEzdxfTests", StringComparison.Ordinal)];
            var reason = string.Join("\n", GeneratorCheck) + "\n";
            c(header.Contains(reason, StringComparison.Ordinal)
                && !header.Contains("offline only", StringComparison.Ordinal),
                "justified: generator: the file header records how CI runs the ezdxf generator --check (no stale offline-only claim)",
                "header has the CI block: " + header.Contains(reason, StringComparison.Ordinal)
                    + " offline-only claim left: " + header.Contains("offline only", StringComparison.Ordinal));
            // The CI step: in the Linux ifc job, a pinned ezdxf 1.4.2 in its own venv, the pure-Python reading, --check.
            var workflow = File.ReadAllText(Path.Combine(root, ".github", "workflows", "ci.yml")).Replace("\r\n", "\n",
                StringComparison.Ordinal);
            const string StepName = "      - name: ezdxf 1.4.2 generator constant check, two-way (P6-46)\n";
            var ifcJob = workflow.IndexOf("\n  ifc:\n", StringComparison.Ordinal);
            var rhinoJob = workflow.IndexOf("\n  rhino:\n", StringComparison.Ordinal);
            var step = workflow.IndexOf(StepName, StringComparison.Ordinal);
            var stepEnd = step < 0 ? -1 : workflow.IndexOf("\n      - ", step + StepName.Length - 1,
                StringComparison.Ordinal);
            var stepText = step < 0 || stepEnd < 0 ? "" : workflow[step..stepEnd];
            string[] needed =
            {
                "python -m venv .tools/ezdxf", ".tools/ezdxf/bin/python -m pip install ezdxf==1.4.2",
                    ".tools/ezdxf/bin/python -m pip check",
                "EZDXF_DISABLE_C_EXT=1 .tools/ezdxf/bin/python -I tests/cad/tools/minsert_ezdxf_centres.py --check",
            };
            var absent = needed.Where(n => !stepText.Contains(n, StringComparison.Ordinal)).ToList();
            c(ifcJob > 0 && rhinoJob > ifcJob && step > ifcJob && step < rhinoJob && workflow.IndexOf(StepName, step + 1,
                StringComparison.Ordinal) < 0 && absent.Count == 0,
                "justified: generator: .github/workflows/ci.yml runs the --check once, in the Linux ifc job, against a pinned ezdxf==1.4.2 in its own venv with C extensions disabled",
                "ifc " + ifcJob.ToString(CultureInfo.InvariantCulture) + " step "
                    + step.ToString(CultureInfo.InvariantCulture) + " rhino "
                    + rhinoJob.ToString(CultureInfo.InvariantCulture) + " missing " + string.Join(" | ", absent));
            var generator = File.ReadAllText(Path.Combine(root, "tests", "cad", "tools",
                "minsert_ezdxf_centres.py")).Replace("\r\n", "\n", StringComparison.Ordinal);
            var sections = new[] { "def main():", "def bulge_main():", "def chain_main():", "def z_main():",
                "def leaf_main():", "def follow_main():", "def align_main():", "def justify_main():",
                "def check_main(cs_path, c_ext=None, source=None, generated=None, self_tests=True):" };
            var missing = sections.Where(s => !generator.Contains("\n" + s + "\n", StringComparison.Ordinal)).ToList();
            var checkedSections =
                generator.Contains(
                "for section in (main, bulge_main, chain_main, z_main, leaf_main, follow_main, align_main, justify_main):",
                StringComparison.Ordinal);
            c(missing.Count == 0 && checkedSections
                && generator.Contains("if sys.argv[1:2] == [\"--check\"]:", StringComparison.Ordinal)
                && generator.Contains("commit 8240df5793daf2fd7db95d118a78e17ec92043ec", StringComparison.Ordinal),
                "justified: generator: tests/cad/tools/minsert_ezdxf_centres.py has every section, a --check mode over all of them, and records ezdxf 1.4.2 commit 8240df57",
                "missing " + string.Join(",", missing) + " check covers all " + checkedSections);
            // P6-46: two-way (C# constants no generator row produces are reported), rows matched whole, planted self-tests.
            string[] twoWay =
            {
                "def _committed_rows(source):", "def _compare(generated, committed):",
                    "def _self_tests(generated, source, cs_path):",
                "\"not produced by the generator: \"", "\"not committed: \"",
            };
            var twoWayMissing = twoWay.Where(t => !generator.Contains(t, StringComparison.Ordinal)).ToList();
            c(twoWayMissing.Count == 0 && !generator.Contains("def _contains(", StringComparison.Ordinal),
                "justified: generator: --check is two-way (committed constants no generator row produces fail), matches whole rows (no contiguous-run matcher) and runs planted self-tests",
                "missing " + string.Join(" | ", twoWayMissing) + " contiguous-run matcher left "
                    + generator.Contains("def _contains(", StringComparison.Ordinal));
            // P6-48: numpy pinned to the generation version; every output line but the caught self-tests annotated, 20
            // lines per annotation (at most 9 annotations, then one line with the count of the lines left over); the
            // C-extension run names its differing rows.
            string[] stepNeeded =
            {
                ".tools/ezdxf/bin/python -m pip install ezdxf==1.4.2 numpy==2.5.3",
                "grep -v -e '^self-test planted .*: caught (' -e '^self-test checked .*: caught (' \"$out\" | cut -c1-900 | awk -v level=\"$level\"",
                "more output lines not annotated",
                "grep '^differing rows: '",
            };
            var stepAbsent = stepNeeded.Where(n => !stepText.Contains(n, StringComparison.Ordinal)).ToList();
            c(stepAbsent.Count == 0 && !stepText.Contains("tail -n 10", StringComparison.Ordinal),
                "justified: generator: P6-48 the CI step pins numpy==2.5.3, annotates every output line but the caught self-tests (20 lines per annotation, at most 9, then the count of the lines left over; no tail -n 10) and names the rows the C extensions move",
                "missing " + string.Join(" | ", stepAbsent) + " tail -n 10 left " + stepText.Contains("tail -n 10",
                    StringComparison.Ordinal));
            // P6-48: a label TEXT matches the generator row its handle names (LABEL_ROWS, no loose x,y match against any
            // cell); the summary names the differing rows, the C-extension state and numpy's version; a missing table,
            // a label moved to another cell's centre and an unmapped label handle are planted.
            string[] checkNeeded =
            {
                "LABEL_ROWS = {\"L1\": \"R1[1,2]\", \"L2\": \"S1[2,0]\", \"L3\": \"M1[1,1]\", \"L4\": \"N1[0,1]\", \"L5\": \"T1\", \"L6\": \"T2[0,0]\", \"L7\": \"T3[1,1]\"}",
                "\"differing rows: \"", "ezdxf.options.use_c_ext", "numpy.__version__",
                "(\"a missing Cells table\", ", "(\"a label moved to another cell's centre\", ",
                    "(\"a label with no LABEL_ROWS entry\", ",
            };
            var checkAbsent = checkNeeded.Where(n => !generator.Contains(n, StringComparison.Ordinal)).ToList();
            c(checkAbsent.Count == 0 && !generator.Contains("\"[\" in gnames[0]", StringComparison.Ordinal),
                "justified: generator: P6-48 --check matches each label TEXT to the row its handle names (no loose x,y match), names differing rows, numpy and C-extension state, and plants a missing table and moved or unmapped labels",
                "missing " + string.Join(" | ", checkAbsent) + " loose cell match left "
                    + generator.Contains("\"[\" in gnames[0]", StringComparison.Ordinal));

            // P6-50: the generation environment is recorded the same way in this file's header and in the generator's
            // docstring (comment markers and line breaks aside): numpy==2.5.3, the full annotation, the evidence for the
            // generation version (CI run 45718082997) and the pinned C-extension drift rows.
            static string Prose(IEnumerable<string> lines) => string.Join(" ", lines
                .Select(l => l.Trim())
                .Select(l => l.StartsWith("//", StringComparison.Ordinal) ? l[2..].Trim() : l)
                .Where(l => l.Length > 0));
            // P6-69: the docstring is read through DocText, which finds its end with DocEnd, the one docstring-end
            // reader (AfterDoc below uses it too; parity self-tested with the P6-69 pins).
            // P6-71: docstring start rule: DocEnd reads a docstring only when the generator starts with """ (its first three
            // characters: no shebang, encoding line, comment or blank line before it); else DocEnd is -1, DocText is empty
            // (the P6-50 docstring pins then fail) and AfterDoc is the whole text (self-tested with the P6-71 pins).
            static int DocEnd(string gen) => gen.StartsWith("\"\"\"", StringComparison.Ordinal)
                ? gen.IndexOf("\"\"\"", 3, StringComparison.Ordinal) : -1;
            static string DocText(string gen)
            {
                var end = DocEnd(gen);
                return end > 0 ? gen[3..end] : "";
            }
            var headerProse = Prose(header.Split('\n'));
            var docProse = Prose(DocText(generator).Split('\n'));
            string[] environment =
            {
                "numpy==2.5.3", "pyparsing==", "typing_extensions==", "fonttools==",
                "every output line but the caught self-tests is annotated, 20 lines an annotation, at most 9 annotations, then one line with the count of the lines left over",
                "CI run 45718082997", "164 rows", "C1>NB, X1>XF, Z1>ZA, W1>CL",
            };
            var headerEnvAbsent = environment.Where(e => !headerProse.Contains(e, StringComparison.Ordinal)).ToList();
            var docEnvAbsent = environment.Where(e => !docProse.Contains(e, StringComparison.Ordinal)).ToList();
            c(headerEnvAbsent.Count == 0 && docEnvAbsent.Count == 0,
                "justified: generator: P6-50 the header and the generator docstring name numpy==2.5.3 and the other pinned ezdxf dependencies, the full annotation, the evidence for the generation version and the C-extension drift rows",
                "header missing " + string.Join(" | ", headerEnvAbsent) + "; docstring missing " + string.Join(" | ",
                    docEnvAbsent));
            // P6-50 (P6-49): the P6-45 and P6-47 header sentences name the shared CodePins stripper, not reflection.
            c(!headerProse.Contains("reflection", StringComparison.Ordinal)
                && headerProse.Contains("CodePins.StripCommentsAndLiterals (tests/cad/CodePins.cs)",
                StringComparison.Ordinal),
                "justified: generator: P6-50 the header's P6-45/P6-47 sentences name CodePins.StripCommentsAndLiterals (P6-49), not a reflection call",
                "reflection named " + headerProse.Contains("reflection", StringComparison.Ordinal) + " CodePins named "
                    + headerProse.Contains("CodePins.StripCommentsAndLiterals (tests/cad/CodePins.cs)",
                    StringComparison.Ordinal));
            // P6-50: ezdxf's other dependencies are pinned in the one install line and their versions printed.
            var install = System.Text.RegularExpressions.Regex.Matches(stepText,
                @"^ *\.tools/ezdxf/bin/python -m pip install .*$", System.Text.RegularExpressions.RegexOptions.Multiline);
            var pinnedInstall = install.Count == 1 && System.Text.RegularExpressions.Regex.IsMatch(install[0].Value.Trim(),
                @"^\.tools/ezdxf/bin/python -m pip install ezdxf==1\.4\.2 numpy==2\.5\.3 pyparsing==\d+(\.\d+)+ typing_extensions==\d+(\.\d+)+ fonttools==\d+(\.\d+)+$");
            string[] printed = { "importlib.metadata", "('pyparsing', 'typing_extensions', 'fonttools')" };
            var printedAbsent = printed.Where(p => !stepText.Contains(p, StringComparison.Ordinal)).ToList();
            c(pinnedInstall && printedAbsent.Count == 0,
                "justified: generator: P6-50 the CI step pins ezdxf's other dependencies (pyparsing, typing_extensions, fonttools) in its one install line and prints their installed versions",
                "install lines " + install.Count.ToString(CultureInfo.InvariantCulture) + " [" + string.Join(" | ",
                    install.Select(m => m.Value.Trim())) + "] pinned " + pinnedInstall + " missing " + string.Join(" | ",
                    printedAbsent));
            // P6-50: the four C-extension drift rows are pinned in the generator; under the C extensions a differing row
            // outside them fails the run (planted self-test), and the CI step fails on that run's status instead of
            // ignoring it.
            string[] driftNeeded =
            {
                "C_EXT_DRIFT = (\"C1>NB\", \"X1>XF\", \"Z1>ZA\", \"W1>CL\")",
                "\"new C-extension drift rows: \"", "(\"a new C-extension drift row\", ",
            };
            var driftAbsent = driftNeeded.Where(n => !generator.Contains(n, StringComparison.Ordinal)).ToList();
            var cextIgnored = stepText.Contains("2>&1) || true", StringComparison.Ordinal);
            c(driftAbsent.Count == 0 && !cextIgnored && stepText.Contains("2>&1) || cstatus=$?", StringComparison.Ordinal)
                && stepText.Contains("exit \"$cstatus\"", StringComparison.Ordinal),
                "justified: generator: P6-50 the C-extension drift rows C1>NB, X1>XF, Z1>ZA, W1>CL are pinned; a new drifting row fails the C-extension run (planted) and the CI step",
                "missing " + string.Join(" | ", driftAbsent) + " c-ext status ignored " + cextIgnored + " status kept "
                    + stepText.Contains("2>&1) || cstatus=$?", StringComparison.Ordinal));
            // P6-50: an Axes row (no quoted name) is named by its normal in "differing rows", not by its number tuple; the
            // planted Axes self-test checks the name.
            string[] axesNeeded = { "\"axes normal (\"",
                "\"not committed: (0.6, 0.0, 0.8)\", \"axes normal (0.6, 0.0, 0.8)\")" };
            var axesAbsent = axesNeeded.Where(n => !generator.Contains(n, StringComparison.Ordinal)).ToList();
            c(axesAbsent.Count == 0,
                "justified: generator: P6-50 an Axes row is named by its normal (axes normal (x, y, z)) in the differing rows, checked by the planted Axes self-test",
                "missing " + string.Join(" | ", axesAbsent));

            // P6-52: the P6-50 paragraphs of the header and the docstring are compared whole (comment markers, line breaks
            // and the lead-in parenthetical before the first "): " aside), not token by token; the paragraph states that
            // the offline fonttools matches CI's.
            static string ParagraphBody(string prose)
            {
                var lead = prose.IndexOf("): ", StringComparison.Ordinal);
                return lead < 0 ? "" : prose[(lead + 3)..];
            }
            var headerP650 = header.IndexOf("// P6-50 (", StringComparison.Ordinal);
            var headerParagraph = headerP650 < 0 ? "" : ParagraphBody(Prose(header[headerP650..].Split('\n')));
            var docText = DocText(generator);
            var docP650 = docText.IndexOf("\nP6-50 (", StringComparison.Ordinal);
            var docP650End = docP650 < 0 ? -1 : docText.IndexOf("\n\n", docP650 + 1, StringComparison.Ordinal);
            var docParagraph = docP650 < 0 || docP650End < 0 ? "" : ParagraphBody(Prose(docText[(docP650
                + 1)..docP650End].Split('\n')));
            c(headerParagraph.Length > 0 && headerParagraph == docParagraph
                && headerParagraph.Contains("P6-52: offline fonttools 4.69.1 matches CI", StringComparison.Ordinal)
                && headerParagraph.Contains("compared whole by RunJustified", StringComparison.Ordinal),
                "justified: generator: P6-52 the header and docstring P6-50 paragraphs are equal whole (not a token compare) and state that the offline fonttools 4.69.1 matches CI",
                "header paragraph [" + headerParagraph + "] docstring paragraph [" + docParagraph + "]");
            // P6-52: the notice prints the CPU model from /proc/cpuinfo and the exact Python version (all of sys.version).
            string[] noticeNeeded = { "grep -m1 '^model name' /proc/cpuinfo", "'python', ' '.join(sys.version.split())" };
            var noticeAbsent = noticeNeeded.Where(n => !stepText.Contains(n, StringComparison.Ordinal)).ToList();
            c(noticeAbsent.Count == 0 && !stepText.Contains("sys.version.split()[0]", StringComparison.Ordinal),
                "justified: generator: P6-52 the ezdxf-check notice prints the CPU model (/proc/cpuinfo) and the exact Python version (sys.version)",
                "missing " + string.Join(" | ", noticeAbsent) + " short version left "
                    + stepText.Contains("sys.version.split()[0]", StringComparison.Ordinal));
            // P6-52: under the C extensions the structural failures are kept beside the drift failures, check_main's
            // C-extension path is self-tested on planted files, and a pinned row that stops drifting is named and turned
            // into a warning annotation by the step.
            string[] cextNeeded =
            {
                "def check_main(cs_path, c_ext=None, source=None, generated=None, self_tests=True):",
                    "def _c_ext_failures(failures, names):",
                "\"kept under the C extensions: \"", "\"pinned C-extension drift rows no longer drifting: \"",
                "check_main(cs_path, c_ext=True, source=", "(\"a missing table under the C extensions\", ",
                    "(\"an extra row under the C extensions\", ",
                "(\"an unused row committed under the C extensions\", ", "(\"a new drift row under the C extensions\", ",
                "(\"a pinned row that stops drifting under the C extensions\", ",
            };
            var cextAbsent = cextNeeded.Where(n => !generator.Contains(n, StringComparison.Ordinal)).ToList();
            string[] staleNeeded = { "grep -e \"^$stale_prefix\"", "::warning title=ezdxf-check-c-ext-stale::" };
            var staleAbsent = staleNeeded.Where(n => !stepText.Contains(n, StringComparison.Ordinal)).ToList();
            c(cextAbsent.Count == 0 && staleAbsent.Count == 0 && !generator.Contains("failures = _drift_failures(differing)",
                StringComparison.Ordinal),
                "justified: generator: P6-52 under the C extensions structural failures are kept beside the drift failures, check_main's C-extension path is self-tested, and a pinned row that stops drifting is a warning annotation",
                "generator missing " + string.Join(" | ", cextAbsent) + "; step missing " + string.Join(" | ", staleAbsent)
                    + "; structural dropped " + generator.Contains("failures = _drift_failures(differing)",
                    StringComparison.Ordinal));

            // P6-54: the stale-row wiring is one shell function, self-checked by the step on a planted stale line (the
            // annotation it must yield, else the step fails) before it is applied to the C-extension run's output; the
            // planted line starts with the prefix the generator prints. P6-56: the function's grep is guarded and the
            // planted line is printed by the generator (pinned below).
            const string StaleWarn =
                "stale_warn() { { grep -e \"^$stale_prefix\" || true; } | cut -c1-900 | sed 's/^/::warning title=ezdxf-check-c-ext-stale::/'; }";
            const string StalePlanted =
                "planted=$(.tools/ezdxf/bin/python -I tests/cad/tools/minsert_ezdxf_centres.py --check --stale-line 'C1>NB')";
            const string StaleCheck =
                "if [ \"$(printf '%s\\n' 'differing rows: none' \"$planted\" 'C-extension drift: none' | stale_warn)\" != \"::warning title=ezdxf-check-c-ext-stale::$planted\" ]; then";
            const string StaleApplied = "printf '%s\\n' \"$cext\" | stale_warn\n";
            var staleAt = new[] { StaleWarn, StalePlanted, StaleCheck, StaleApplied }.Select(s => stepText.IndexOf(s,
                StringComparison.Ordinal)).ToList();
            var staleInOrder = staleAt.All(i => i >= 0) && staleAt.Zip(staleAt.Skip(1), (a, b) => a < b).All(x => x);
            var staleExit = staleAt[2] < 0 ? -1 : stepText.IndexOf("exit 1", staleAt[2], StringComparison.Ordinal);
            var staleFails = staleExit > 0 && staleExit < staleAt[3];
            // P6-56: the inline grep-to-warning pipeline is gone when the warning's sed is written once (in stale_warn); the
            // step's cstale grep only counts the stale line's 900-character cut.
            const string StaleSed = "sed 's/^/::warning title=ezdxf-check-c-ext-stale::/'";
            var staleUnwired = stepText.IndexOf(StaleSed, StringComparison.Ordinal) != stepText.LastIndexOf(StaleSed,
                StringComparison.Ordinal);
            c(staleInOrder && staleFails && !staleUnwired && generator.Contains("return STALE_PREFIX + ",
                StringComparison.Ordinal),
                "justified: generator: P6-54 the CI step's stale-row grep-to-warning wiring is one function, self-checked on a planted stale line (the step fails unless it yields the warning annotation) before it reads the C-extension run",
                "positions " + string.Join(",", staleAt.Select(i => i.ToString(CultureInfo.InvariantCulture)))
                    + " fails on mismatch " + staleFails + " inline pipeline left " + staleUnwired);
            // P6-54: the C-extension annotation counts its lines cut at 900 characters.
            string[] cutNeeded = { "awk 'length > 900'", "lines cut at 900 characters: $ccut" };
            var cutAbsent = cutNeeded.Where(n => !stepText.Contains(n, StringComparison.Ordinal)).ToList();
            c(cutAbsent.Count == 0,
                "justified: generator: P6-54 the ezdxf-check-c-ext annotation counts the lines it cuts at 900 characters",
                "missing " + string.Join(" | ", cutAbsent));
            // P6-54: a pinned row that drifts and is also committed twice is classified by a planted self-test (kept as a
            // failure, not named as no longer drifting); the drift plants derive their values by regex from the committed
            // and generated rows (no hard-coded K2 TG number); the stop-drifting plant states it discriminates only under
            // the C extensions; _DRIFT_KINDS is defined before _c_ext_failures uses it.
            string[] dupNeeded =
            {
                "(\"a pinned row drifting and committed twice under the C extensions\", ",
                    "def _nudged(source, generated, names):",
                "\"; kept as failures: \"", "discriminates only under the C extensions",
            };
            var dupAbsent = dupNeeded.Where(n => !generator.Contains(n, StringComparison.Ordinal)).ToList();
            var kindsAt = generator.IndexOf("\n_DRIFT_KINDS = ", StringComparison.Ordinal);
            var kindsBefore = kindsAt >= 0
                && kindsAt < generator.IndexOf("\ndef _c_ext_failures(", StringComparison.Ordinal);
            var hardCoded = generator.Contains("39676.59614009593", StringComparison.Ordinal);
            c(dupAbsent.Count == 0 && kindsBefore && !hardCoded,
                "justified: generator: P6-54 a pinned drifting row committed twice is classified by a self-test, the drift plants derive their values by regex, the stop-drifting plant states its C-extension-only reach, and _DRIFT_KINDS precedes its use",
                "missing " + string.Join(" | ", dupAbsent) + " _DRIFT_KINDS before use " + kindsBefore
                    + " K2 TG number hard-coded " + hardCoded);

            // P6-56: the header and docstring P6-50 paragraphs (compared whole above) name the kept-as-failures list and
            // the duplicate plant.
            string[] keptProse = { "\"; kept as failures: \"", "a pinned row drifting and committed twice" };
            var keptAbsent = keptProse.Where(n => !headerParagraph.Contains(n, StringComparison.Ordinal)
                || !docParagraph.Contains(n, StringComparison.Ordinal)).ToList();
            c(headerParagraph == docParagraph && keptAbsent.Count == 0,
                "justified: generator: P6-56 the header and docstring P6-50 paragraphs name the kept-as-failures list and the plant of a pinned row drifting and committed twice",
                "missing " + string.Join(" | ", keptAbsent) + " paragraphs equal " + (headerParagraph == docParagraph));
            // P6-56: stale_warn exits 0 when no line is stale (grep's no-match guarded), checked by the step with pipefail
            // set on output with no stale line (P6-58: set -e is not claimed there, as it does not apply inside an if
            // condition); the planted stale line is printed by the generator (the function check_main prints it with), not
            // written in the step; and the stale warning's cut at 900 characters is counted.
            const string StalePipefail =
                "if ! quiet=$(set -o pipefail; printf '%s\\n' 'differing rows: none' 'C-extension drift: none' | stale_warn) || [ -n \"$quiet\" ]; then";
            const string StaleCounted = "printf '%s\\n' \"$cdiff\" \"$cpick\" \"$clast\" \"$cstale\" | awk 'length > 900'";
            string[] pipefailNeeded = { StaleWarn, StalePipefail, StalePlanted, StaleCounted };
            var pipefailAt = pipefailNeeded.Select(s => stepText.IndexOf(s, StringComparison.Ordinal)).ToList();
            var pipefailExit = pipefailAt[1] < 0 ? -1 : stepText.IndexOf("exit 1", pipefailAt[1], StringComparison.Ordinal);
            var appliedAt = stepText.IndexOf(StaleApplied, StringComparison.Ordinal);
            var pipefailOk = pipefailAt.All(i => i >= 0) && pipefailAt[0] < pipefailAt[1] && pipefailExit > 0
                && pipefailExit < appliedAt && pipefailAt[2] < appliedAt
                && !stepText.Contains("(planted by the step)", StringComparison.Ordinal)
                && !stepText.Contains("-eo pipefail", StringComparison.Ordinal);
            string[] lineNeeded =
            {
                "def _stale_line(names):", "print(_stale_line(stale))", "if sys.argv[2:3] == [\"--stale-line\"]:",
                    "print(_stale_line(sys.argv[3:]))",
            };
            var lineAbsent = lineNeeded.Where(n => !generator.Contains(n, StringComparison.Ordinal)).ToList();
            c(pipefailOk && lineAbsent.Count == 0,
                "justified: generator: P6-56 stale_warn is green under bash -eo pipefail with no stale row (guarded, step self-check), its planted line is printed by the generator, and its 900-character cut is counted",
                "positions " + string.Join(",", pipefailAt.Select(i => i.ToString(CultureInfo.InvariantCulture)))
                    + " applied " + appliedAt.ToString(CultureInfo.InvariantCulture) + " exit "
                    + pipefailExit.ToString(CultureInfo.InvariantCulture)
                + " literal plant left " + stepText.Contains("(planted by the step)", StringComparison.Ordinal)
                    + " generator missing " + string.Join(" | ", lineAbsent));
            // P6-56: the duplicate plant reads C1>NB from the kept-as-failures list (any position, _listed), not as the
            // list's first name; _nudged states which number it nudges.
            string[] listedNeeded =
            {
                "def _listed(line, marker):", "\"C1>NB\" in _listed(l, \"; kept as failures: \")",
                "the first number of the row is the first numeric literal after its quoted names",
            };
            var listedAbsent = listedNeeded.Where(n => !generator.Contains(n, StringComparison.Ordinal)).ToList();
            var firstOnly = generator.Contains("\"; kept as failures: C1>NB\" in l", StringComparison.Ordinal);
            c(listedAbsent.Count == 0 && !firstOnly,
                "justified: generator: P6-56 the duplicate plant finds C1>NB anywhere in the kept-as-failures list, and _nudged states the scope of the first number it nudges",
                "missing " + string.Join(" | ", listedAbsent) + " first-position check left " + firstOnly);

            // P6-58: the stale prefix is defined once, in the generator (STALE_PREFIX, used by _stale_line and the
            // self-tests); the step reads it from the generator (--check --stale-prefix) and greps for it in both places.
            // The pin is checked on a changed copy: a literal prefix back in the step, or a second one in the generator.
            const string StalePrefix = "\"pinned C-extension drift rows no longer drifting: \"";
            const string StalePrefixRead =
                "stale_prefix=$(.tools/ezdxf/bin/python -I tests/cad/tools/minsert_ezdxf_centres.py --check --stale-prefix)";
            const string StaleGrep = "grep -e \"^$stale_prefix\"";
            static int Occurs(string text, string part) => text.Split(part, StringSplitOptions.None).Length - 1;
            static bool PrefixOnce(string step, string gen) =>
                Occurs(gen, "STALE_PREFIX = " + StalePrefix) == 1 && Occurs(gen, StalePrefix) == 1
                && !step.Contains(StalePrefix.Trim('"').TrimEnd(), StringComparison.Ordinal)
                && Occurs(step, StalePrefixRead) == 1 && Occurs(step, StaleGrep) == 2
                && step.IndexOf(StalePrefixRead, StringComparison.Ordinal)
                    < step.IndexOf(StaleGrep, StringComparison.Ordinal);
            var stepCopy = stepText.Replace("cstale=$(printf '%s\\n' \"$cext\" | " + StaleGrep,
                "cstale=$(printf '%s\\n' \"$cext\" | grep '^" + StalePrefix.Trim('"') + "'", StringComparison.Ordinal);
            var genCopy = generator.Replace("def _stale_line(names):", "_STALE = " + StalePrefix
                + "\n\n\ndef _stale_line(names):", StringComparison.Ordinal);
            var prefixOnce = PrefixOnce(stepText, generator);
            var copiesCaught = stepCopy != stepText && genCopy != generator && !PrefixOnce(stepCopy, generator)
                && !PrefixOnce(stepText, genCopy);
            string[] prefixNeeded = { "if sys.argv[2:3] == [\"--stale-prefix\"]:", "print(STALE_PREFIX)" };
            var prefixAbsent = prefixNeeded.Where(n => !generator.Contains(n, StringComparison.Ordinal)).ToList();
            c(prefixOnce && copiesCaught && prefixAbsent.Count == 0,
                "justified: generator: P6-58 the stale prefix is defined once (STALE_PREFIX in the generator, read by the CI step with --check --stale-prefix), checked on a changed copy",
                "defined once " + prefixOnce + " changed copies caught " + copiesCaught + " missing " + string.Join(" | ",
                    prefixAbsent));
            // P6-58: the --stale-line and --stale-prefix modes have a Python self-test (run as the step runs them, a child
            // Python with -I, compared with the stale line check_main printed for the stop-drifting plant), and _listed's
            // cut at " (", "; " and ", " is stated as a limit, with a self-test that no C_EXT_DRIFT name contains one.
            string[] cliNeeded =
            {
                "(\"the --stale-line mode\", ", "(\"the --stale-prefix mode\", ",
                    "subprocess.run([sys.executable, \"-I\", os.path.abspath(__file__), \"--check\"] + args",
                "a limit: a name containing one is cut there", "for sep in (\" (\", \"; \", \", \") if sep in d]",
            };
            var cliAbsent = cliNeeded.Where(n => !generator.Contains(n, StringComparison.Ordinal)).ToList();
            c(cliAbsent.Count == 0,
                "justified: generator: P6-58 the --stale-line and --stale-prefix modes are self-tested in Python, and _listed's cut at a separator is a stated limit self-tested on C_EXT_DRIFT",
                "missing " + string.Join(" | ", cliAbsent));

            // P6-60: the step refuses an empty stale_prefix by name (a [ -n ] guard that exits 1) between reading it and
            // both greps on it, as an empty prefix (^ alone) matches every line. Checked on changed copies: the guard
            // removed, and the guard moved after the greps.
            // P6-62: the guard is one function (prefix_guard), run by the step first in a subshell on an empty value (it
            // must exit 1 with the error naming stale_prefix, else the step fails) and on a non-empty one (exit 0, nothing
            // printed), then applied to the prefix read before both greps. The pin reads the step with every line's
            // leading spaces and tabs removed, so it does not depend on ci.yml's indentation: checked on re-indented copies
            // (the step as written and the step flush left, each with nothing, four spaces or a tab added in front of every
            // line, the indents array below) and on changed copies (guard not applied, applied after the greps, self-check
            // removed, the self-check run on a non-empty value), each flush left with the same three indents added.
            const string GuardDef = "prefix_guard() {\nif ! [ -n \"$1\" ]; then\n"
                + "echo \"::error title=ezdxf-check-c-ext-stale::stale_prefix is empty ";
            const string GuardExit = "\nexit 1\nfi\n}\n";
            const string GuardRun = "\ngout=$(prefix_guard '') || gstatus=$?\n";
            const string GuardCheck = "\nif [ \"$gstatus\" -ne 1 ] || [[ \"$gout\" != "
                + "\"::error title=ezdxf-check-c-ext-stale::stale_prefix is empty \"* ]] || ! gquiet=$(prefix_guard 'x')"
                + " || [ -n \"$gquiet\" ]; then\n";
            const string GuardApplied = "\nprefix_guard \"$stale_prefix\"\n";
            static string Dedent(string text) => string.Join("\n", text.Split('\n').Select(l => l.TrimStart(' ', '\t')));
            static string Reindent(string text, string extra) => string.Join("\n", text.Split('\n').Select(l => extra + l));
            // P6-67: Guarded is GuardFaults with no fault; GuardFaults names every condition the step fails, so a changed
            // copy's self-test can assert the reason it is refused. The body exit and return counts read the word only
            // at a command position (BodyWords).
            static bool Guarded(string step) => GuardFaults(step).Count == 0;
            static List<string> GuardFaults(string step)
            {
                var flat = Dedent(step);
                var read = flat.IndexOf(StalePrefixRead, StringComparison.Ordinal);
                var def = flat.IndexOf(GuardDef, StringComparison.Ordinal);
                var exit = def < 0 ? -1 : flat.IndexOf(GuardExit, def, StringComparison.Ordinal);
                var run = flat.IndexOf(GuardRun, StringComparison.Ordinal);
                var check = flat.IndexOf(GuardCheck, StringComparison.Ordinal);
                var checkExit = check < 0 ? -1 : flat.IndexOf("\nexit 1\nfi\n", check, StringComparison.Ordinal);
                // P6-64: each exit 1 is on the line right after its error line (no line between them), so a later or
                // doubled exit 1, or return 1 in the guard, is refused. P6-66: the guard body (its prefix_guard() { line to
                // its closing }) holds one exit, its exit 1, and no return.
                var defLineEnd = def < 0 ? -1 : flat.IndexOf('\n', def + GuardDef.Length);
                var checkLineEnd = check < 0 ? -1 : flat.IndexOf('\n', check + GuardCheck.Length);
                var body = def < 0 || exit < 0 ? "" : flat[def..(exit + GuardExit.Length)];
                var bodyExits = BodyWords(body, "exit");
                var bodyReturns = BodyWords(body, "return");
                var applied = flat.IndexOf(GuardApplied, StringComparison.Ordinal);
                var first = flat.IndexOf(StaleGrep, StringComparison.Ordinal);
                var second = first < 0 ? -1 : flat.IndexOf(StaleGrep, first + 1, StringComparison.Ordinal);
                var conditions = new (bool Ok, string Name)[]
                {
                    (read >= 0, "stale_prefix read"), (def >= 0, "GuardDef"), (def < exit, "guard exit"),
                    (exit < run, "run after guard"), (run < check, "check after run"), (check < checkExit, "check exit"),
                    (checkExit < applied, "applied after check"), (read < applied, "applied after read"),
                    (applied < first, "applied before greps"), (first < second, "second grep"),
                    (Occurs(flat, GuardDef) == 1, "GuardDef once"), (Occurs(flat, GuardApplied) == 1, "applied once"),
                    (Occurs(flat, GuardRun) == 1, "run once"), (Occurs(flat, GuardCheck) == 1, "check once"),
                    (exit == defLineEnd, "guard exit adjacent"), (checkExit == checkLineEnd, "check exit adjacent"),
                    (bodyExits == 1, "body exits"), (bodyReturns == 0, "body returns"),
                };
                return conditions.Where(x => !x.Ok).Select(x => x.Name).ToList();
            }
            // P6-67: command-position limit: BodyWords counts exit or return as a whole word only at a command position
            // (line start once dedented, or after ;, &, |, (, {, !, a backquote, then, do, else, elif, if, while or until,
            // spaces and tabs aside: P6-69 added a pipe, $( ), (, !, a backquote, elif, if, while and until, each
            // self-tested on a planted body), so the word inside echo text is not counted (self-tested below); a word
            // after another command word (command, eval, time, exec) or after an assignment is not read (stated limit,
            // self-tested), and echo text holding one of those separators right before the word is counted (fail-closed).
            // P6-71: pipeline command-word limit: the P6-67 limit holds at every command position, so a word after command,
            // eval, time or exec that follows a pipe, &&, ( or ! (e.g. a | command exit 0) is not read either (planted
            // self-tests). P6-71: redirection rule: redirections (>, >>, <, >&, <&, >|, <>, each with an optional fd number
            // and a non-empty target, e.g. >&2 or 2>&1) between a command position and the word are read, so 2>&1 exit 0
            // counts; a redirection after a command's arguments (a 2>&1 exit 0) and &> (an & followed by >, not a
            // separator) are not command positions (planted self-tests). P6-71: echo fail-closed reading: echo text with
            // (, !, a pipe or & right before exit or return is counted like ; (read as a command position), so such text
            // in the guard body fails the pin rather than passing it (planted echo self-tests).
            // P6-73: quoted target rule: a redirection target is one shell word built of "..." and '...' pieces (spaces and
            // ;, &, |, (, ), <, > inside them kept) and unquoted characters, so > "a b" exit 0 and >f"a b" 2>&1 exit 0
            // count; an unquoted character may still be a quote, so an unclosed quote reads as before (fail-closed).
            // P6-73: line-break limit: a quoted piece that spans a line break is not read, so the exit or return after it
            // is not counted (planted self-test). The backslash-escaped space (> a\ b exit 0), named with this limit
            // before P6-77, is read since P6-75 (escaped-character rule below), its planted self-test moved there.
            // P6-75: escaped-character rule: a backslash and the character after it (not a line break) belong to the
            // redirection target, so > a\ b exit 0, 2>a\ b\ c exit 0 and >\(a exit 0 count; a backslash right before a line
            // break (a continued line) is not read, like the P6-73 line-break limit (planted self-test).
            // P6-75: dollar-quote reading: $"..." and $'...' targets need no rule of their own: the $ is an unquoted
            // character and the quotes after it a quoted piece; in 2>$'a\'b c' exit 0 the first ' and the backslash are
            // read as unquoted characters and the escaped ' opens the quoted piece 'b c', which keeps the space (planted
            // self-tests; the P6-77 escaped-quote reading below gives the reading of each escaped-quote plant).
            // P6-75: quoted separator reading: a ;, &, pipe or ( inside a quoted target is read like P6-71 echo text
            // (fail-closed): > "a; exit" b counts the quoted exit or return, while > "a; exit" exit 0 counts one per word,
            // the target being read whole first (planted self-tests, counts pinned).
            // P6-75: one helper: Misread holds the read and not-read expectations, so the P6-71 and P6-73 checks share the
            // P6-71 redirected and notRedirected lists through it instead of rebuilding them (code-lines pin).
            // P6-77: backslash-newline limit: a backslash right before a line break in a redirection target, or between the
            // operator and its target, is not joined to the next line as the shell does: the target ends at the backslash
            // and the next line starts with the rest of the target, so > a\ then a line break, then b exit 0 is not
            // counted (planted self-tests, missed like the P6-73 line-break limit); a continued line that starts with exit
            // or return is read as a command position and counted (fail-closed, planted).
            // P6-77: escaped-quote reading: there is no escape rule inside "..." or $'...' pieces, so the escaped quote
            // closes the piece: >"a\"b" exit 0 is read as the quoted piece "a\" then b then an unquoted " (P6-79
            // wording), and > $'a\'b' exit 0 as the unquoted $, the quoted piece 'a\', then b then an unquoted ';
            // both count, and >"a\" exit 0" counts the quoted word too (fail-closed); a target with two escaped quotes
            // around a space (>"a\" b\" c" exit 0) has no such reading and is not counted (missed, planted self-tests).
            // P6-79: missed-exit statement: the two count-0 groups above stay missed, since an escape rule or a join
            // would change the P6-75 expectations (> a\ then a line break, then b exit 0 stays not read): a real shell
            // joins > a\ then a line break, then b exit 0 into the target ab and runs exit 0, and reads >"a\" b\" c"
            // exit 0 as the one target a" b" c and runs exit 0 (the $'...' form likewise), so a guard body holding
            // either form exits 0 at run time while the pin counts no exit or return there.
            // P6-81: no escape rule: neither an escape rule for "..." and $'...' (it would need the pattern to tell $'...'
            // apart from '...', where a backslash escapes nothing) nor a backslash-newline join is added, because the
            // guard body BodyWords reads holds no backslash at all (pinned on the step, a planted body with one refused),
            // so neither missed form can occur there while the body has none, and either change would turn the P6-75
            // and P6-77 not-read plants above into read ones.
            static int BodyWords(string body, string word) =>
                System.Text.RegularExpressions.Regex.Matches(body, "(?m)(?:^|[;|({!`]|&(?!>)|\\b(?:then|do|else|elif|if|while|until)\\b)[ \\t]*(?:\\d*(?:>>|>&|<&|>\\||<>|>|<)[ \\t]*(?:\"[^\"\\n]*\"|'[^'\\n]*'|\\\\[^\\n]|[^ \\t\\n;&|()<>])+[ \\t]+)*" + word + "\\b").Count;
            var flatStep = Dedent(stepText);
            var unapplied = flatStep.Replace(GuardApplied, "\n", StringComparison.Ordinal);
            var appliedLate = unapplied + GuardApplied;
            var unchecked_ = flatStep.Replace(GuardCheck, "\nif false; then\n", StringComparison.Ordinal);
            var checkedFull = flatStep.Replace(GuardRun, "\ngout=$(prefix_guard 'x') || gstatus=$?\n",
                StringComparison.Ordinal);
            string[] indents = { "", "    ", "\t" };
            var reindentedOk = indents.All(i => Guarded(Reindent(stepText, i)) && Guarded(Reindent(flatStep, i)));
            // P6-64: the self-check if and its exit 1 occur exactly once each, the exit 1 on the line after the self-check's
            // error line, and the guard's exit 1 on the line after its error line: checked on changed copies (the
            // self-check duplicated, its exit 1 moved after its fi or doubled, the guard's exit 1 doubled, and the guard
            // using return 1 in place of exit 1), each also re-indented.
            // P6-66: exit 1 exactly once rests on the adjacency rule, not on a count: Guarded counts the self-check if,
            // not its exit 1 lines; a doubled or later exit 1 is refused because the first exit 1 then fi after the
            // error line must start at that line's end, and an exit 1 elsewhere in the step is not looked at.
            static string CheckBlock(string flat)
            {
                var at = flat.IndexOf(GuardCheck, StringComparison.Ordinal);
                var end = at < 0 ? -1 : flat.IndexOf("\nexit 1\nfi\n", at, StringComparison.Ordinal);
                return at < 0 || end < 0 ? "" : flat[at..(end + "\nexit 1\nfi".Length)];
            }
            static bool CheckBlockOnce(string flat)
            {
                var block = CheckBlock(flat);
                return block.Length > 0 && Occurs(flat, block) == 1;
            }
            var checkBlock = CheckBlock(flatStep);
            var checkDuplicated = checkBlock.Length == 0 ? flatStep
                : flatStep.Replace(checkBlock, checkBlock + checkBlock, StringComparison.Ordinal);
            var checkExitLater = checkBlock.Length == 0 ? flatStep : flatStep.Replace(checkBlock,
                checkBlock.Replace("\nexit 1\nfi", "\nfi\nif true; then\nexit 1\nfi", StringComparison.Ordinal),
                StringComparison.Ordinal);
            var checkExitDoubled = checkBlock.Length == 0 ? flatStep : flatStep.Replace(checkBlock,
                checkBlock.Replace("\nexit 1\nfi", "\nexit 1\nexit 1\nfi", StringComparison.Ordinal),
                StringComparison.Ordinal);
            var guardExitDoubled = flatStep.Replace(GuardExit, "\nexit 1" + GuardExit, StringComparison.Ordinal);
            var guardReturns = flatStep.Replace(GuardExit, "\nreturn 1\nfi\n}\n", StringComparison.Ordinal);
            var guardCopies = new[]
            {
                unapplied, appliedLate, unchecked_, checkedFull, checkDuplicated, checkExitLater, checkExitDoubled,
                guardExitDoubled, guardReturns,
            };
            var guardCopiesCaught = guardCopies.All(g => g != flatStep)
                && guardCopies.All(g => indents.All(i => !Guarded(Reindent(g, i))));
            c(Guarded(stepText) && reindentedOk && guardCopiesCaught,
                "justified: generator: P6-60 the CI step refuses an empty stale_prefix by name ([ -n ] guard, exit 1)"
                + " before both greps on it; P6-62 the guard is self-checked on an empty value (exit 1 naming"
                + " stale_prefix) and the pin is indentation-free, checked on re-indented and changed copies",
                "guarded " + Guarded(stepText) + " re-indented copies guarded " + reindentedOk + " changed copies caught "
                + guardCopiesCaught);
            // P6-66: the guard's exit 1 is the only exit and there is no return inside the prefix_guard body (from its
            // prefix_guard() { line to its closing }), so an exit 0 or a return 0 added to the echo line, or a return 0
            // before the if, is refused (changed copies, each also re-indented); the self-check block the P6-64 copies
            // are built from is non-empty and occurs once in the flat step, so those copies change the step.
            var guardReturnFirst = flatStep.Replace("prefix_guard() {\nif ", "prefix_guard() {\nreturn 0\nif ",
                StringComparison.Ordinal);
            var guardEchoReturns = flatStep.Replace(GuardExit, "; return 0" + GuardExit, StringComparison.Ordinal);
            var guardEchoExits = flatStep.Replace(GuardExit, "; exit 0" + GuardExit, StringComparison.Ordinal);
            // P6-67: each copy's self-test asserts the reason it is refused (GuardFaults, on every indent): the return 0
            // before the if breaks GuardDef, so it is refused by GuardDef (not by the return count); a return 0 that
            // splits the echo right after the GuardDef text ("; return 0; echo "), so the guard returns 0 between its then
            // and the rest of its echo while GuardDef still matches once, and a return 0 after || or ; on the echo line
            // are refused by the body return count alone; an exit 0 on the echo line by the body exit count alone.
            var guardMidEchoReturns = flatStep.Replace(GuardDef, GuardDef + "\"; return 0; echo \"",
                StringComparison.Ordinal);
            var guardEchoOrReturns = flatStep.Replace(GuardExit, " || return 0" + GuardExit, StringComparison.Ordinal);
            // P6-69: a return between the then line and the echo line always breaks GuardDef, because GuardDef spans the
            // then line and the start of the echo line, so such a copy (thenReturn) is refused by GuardDef, never by the
            // body return count alone; the mid-echo copy (guardMidEchoReturns) stands for a return inside the guard that
            // keeps GuardDef, refused by the body return count alone.
            var thenReturn = flatStep.Replace(GuardDef,
                GuardDef.Replace("; then\necho ", "; then\nreturn 0\necho ", StringComparison.Ordinal),
                StringComparison.Ordinal);
            var bodyCopies = new[]
            {
                ("return 0 between the then line and the echo line", thenReturn, "GuardDef", false),
                ("return 0 before the if", guardReturnFirst, "GuardDef", false),
                ("return 0 on the echo line", guardEchoReturns, "body returns", true),
                ("exit 0 on the echo line", guardEchoExits, "body exits", true),
                ("return 0 splitting the echo, GuardDef kept", guardMidEchoReturns, "body returns", true),
                ("|| return 0 on the echo line", guardEchoOrReturns, "body returns", true),
            };
            bool ReasonHeld(string copy, string expected, bool only) => indents.All(i =>
            {
                var faults = GuardFaults(Reindent(copy, i));
                return only ? faults.SequenceEqual(new[] { expected }) : faults.Contains(expected);
            });
            var bodyMissed = bodyCopies.Where(b => b.Item2 == flatStep || !ReasonHeld(b.Item2, b.Item3, b.Item4))
                .Select(b => b.Item1 + " (" + string.Join(",", GuardFaults(b.Item2)) + ")").ToList();
            var midEchoKeepsDef = Occurs(guardMidEchoReturns, GuardDef) == 1;
            // P6-67: the checkBlock-once pin (CheckBlockOnce, the condition below) fails on planted copies: the self-check
            // block doubled and the block removed. P6-69: the doubled block is checkDuplicated (the P6-64 copy), one
            // expression, not built a second time.
            var blockDoubled = checkDuplicated;
            var blockMissing = checkBlock.Length == 0 ? flatStep
                : flatStep.Replace(checkBlock, "", StringComparison.Ordinal);
            var blockCopiesFail = blockDoubled != flatStep && blockMissing != flatStep && !CheckBlockOnce(blockDoubled)
                && !CheckBlockOnce(blockMissing);
            var checkBlockOnce = CheckBlockOnce(flatStep);
            c(bodyMissed.Count == 0 && midEchoKeepsDef && checkBlockOnce && blockCopiesFail,
                "justified: generator: P6-66 the guard's exit 1 is the only exit and no return is inside the prefix_guard"
                + " body (changed copies refused, P6-67 each for its stated reason), and the self-check block is non-empty"
                + " and occurs once in the step (P6-67 planted copies fail)",
                "body copies not refused as stated: " + (bodyMissed.Count == 0 ? "none" : string.Join(" | ", bodyMissed))
                + "; GuardDef kept in the split-echo copy " + midEchoKeepsDef + "; self-check block length "
                + checkBlock.Length.ToString(CultureInfo.InvariantCulture) + " occurs "
                + (checkBlock.Length == 0 ? 0 : Occurs(flatStep, checkBlock)).ToString(CultureInfo.InvariantCulture)
                + " planted copies fail " + blockCopiesFail);
            // P6-67: BodyWords self-test: exit and return inside echo text are not counted, each command position is, a
            // word after another command word or an assignment is not (stated limit), echo text with a separator right
            // before the word is (fail-closed), and a longer word (exits, returned) is not.
            var wordsEcho = BodyWords("echo \"the guard must exit 1 and never return 0\"\nexit 1\n", "exit") == 1
                && BodyWords("echo \"the guard must exit 1 and never return 0\"\nexit 1\n", "return") == 0;
            var wordsPositions = BodyWords("exit 1\na; exit 0\nb && exit 0\nc || exit 0\n{ exit 0; }\n"
                + "if a; then exit 0; fi\nwhile a; do exit 0; done\nif a; then :; else exit 0; fi\n", "exit") == 8
                && BodyWords("  return 0\na;return 1\n", "return") == 2;
            var wordsLimits = BodyWords("command exit 0\neval exit 0\ntime exit 0\nexec exit 0\na=1 exit 0\n", "exit") == 0
                && BodyWords("echo \"a; exit\"\n", "exit") == 1
                && BodyWords("exits=1\nreturned=0\n", "exit") + BodyWords("exits=1\nreturned=0\n", "return") == 0;
            c(wordsEcho && wordsPositions && wordsLimits,
                "justified: generator: P6-67 the prefix_guard body counts read exit and return only at a command position"
                + " (echo text not counted, P6-69 after a pipe, $( ), (, !, elif too; another command word a stated"
                + " limit), self-tested on synthetic bodies",
                "echo text " + wordsEcho + " positions " + wordsPositions + " limits " + wordsLimits);
            // P6-60: the two CLI checks and the separator check print a label of their own ("self-test checked "), not
            // "self-test planted " (they plant nothing); the step's annotation filter drops the caught lines of every
            // self-test label the generator prints, read from the filter's -e patterns and run on sample lines.
            const string StaleFilter = "grep -v -e '^self-test planted .*: caught (' -e '^self-test checked .*: caught ('"
                + " \"$out\" | cut -c1-900 | awk -v level=\"$level\"";
            const string LabelScan = "print\\(\"self-test (\\w+) ";
            static List<string> ScanLabels(string text) =>
                System.Text.RegularExpressions.Regex.Matches(text, LabelScan).Select(m => m.Groups[1].Value).Distinct()
                    .OrderBy(l => l, StringComparer.Ordinal).ToList();
            var labels = ScanLabels(generator);
            string[] labelNeeded =
            {
                "print(\"self-test checked \" + label + \": \" + (\"caught\" if caught else \"NOT caught\")"
                + " + \" (exit \" + str(run.returncode) + \")\")",
                "print(\"self-test checked the _listed separator limit on the C_EXT_DRIFT names: \"",
            };
            var labelAbsent = labelNeeded.Where(n => !generator.Contains(n, StringComparison.Ordinal)).ToList();
            var cliPlanted = generator.Contains("print(\"self-test planted \" + label + \": \" + (\"caught\" if caught else"
                + " \"NOT caught\") + \" (exit \" + str(run.returncode) + \")\")", StringComparison.Ordinal)
                || generator.Contains("print(\"self-test planted the _listed", StringComparison.Ordinal);
            var filterAt = stepText.IndexOf(StaleFilter, StringComparison.Ordinal);
            var patterns = System.Text.RegularExpressions.Regex.Matches(StaleFilter, "-e '([^']*)'")
                .Select(m => m.Groups[1].Value).ToList();
            var filtered = labels.All(l => patterns.Contains("^self-test " + l + " .*: caught ("))
                && patterns.Count == labels.Count;
            bool Dropped(string line) => patterns.Any(p =>
                System.Text.RegularExpressions.Regex.IsMatch(line, p.Replace("(", "\\(", StringComparison.Ordinal)));
            var samplesOk = Dropped("self-test checked the --stale-line mode: caught (exit 0)")
                && Dropped("self-test checked the _listed separator limit on the C_EXT_DRIFT names: caught (0 names)")
                && Dropped("self-test planted a missing Cells table: caught (1 failures)")
                && !Dropped("self-test checked the --stale-line mode: NOT caught (exit 1)")
                && !Dropped("self-test planted a missing Cells table: NOT caught (0 failures)");
            c(labels.SequenceEqual(new[] { "checked", "planted" }) && labelAbsent.Count == 0 && !cliPlanted && filterAt >= 0
                && Occurs(stepText, "grep -v ") == 1 && filtered && samplesOk,
                "justified: generator: P6-60 the CLI and separator self-tests print \"self-test checked \" (not the planted"
                + " label), and the step's annotation filter drops the caught lines of both labels (pinned, run on sample"
                + " lines)",
                "labels " + string.Join(",", labels) + " missing " + string.Join(" | ", labelAbsent) + " planted label left "
                + cliPlanted + " filter at " + filterAt.ToString(CultureInfo.InvariantCulture) + " filtered " + filtered
                + " samples " + samplesOk);
            // P6-62: the label scan above reads only print calls whose argument starts with a literal "self-test <word> "
            // (a stated limit): a label built at run time ("self-test " + kind), an f-string, a single-quoted literal or
            // a literal assigned before it is printed is not read (self-test on synthetic lines). So that no label
            // escapes the scan today, every "self-test literal in the generator's code (after the docstring, comment
            // lines aside) is either one the scan reads or the start of a failure line (failures.append("self-test ...),
            // which the filter never drops as caught.
            var scanRead = ScanLabels("print(\"self-test planted a: caught (1 failures)\")\n"
                + "print(\"self-test checked b: caught (exit 0)\")").SequenceEqual(new[] { "checked", "planted" });
            string[] scanLimits =
            {
                "print(\"self-test \" + kind + \" a: caught (exit 0)\")", "print(f\"self-test {kind} a: caught (exit 0)\")",
                "print('self-test single a: caught (exit 0)')",
                "line = \"self-test assigned a: caught (exit 0)\"\nprint(line)",
            };
            var scanMissed = scanLimits.All(t => ScanLabels(t).Count == 0);
            // P6-64: PythonCode drops comment lines and cuts a code line at a # outside a quoted string ("..." or '...',
            // with backslash escapes, read per line: a triple-quoted string spanning lines is a stated limit, and the
            // generator has none after its docstring).
            // P6-66: string-prefix limit: a prefix letter (r, b, u, f) is read as code and its string like a plain one,
            // which ends a raw string where Python does (a backslash quote does not end it), but an f-string field that
            // reuses the outer quote (Python 3.12) ends the string early there, so a # inside the field is cut.
            // P6-66: backslash-continuation limit: a string continued onto the next line by a trailing backslash is read
            // per line, so that line starts outside a string (a # in it is cut, and it is dropped if it starts with #);
            // the generator's code has no line ending in a backslash (pinned and self-tested below).
            static string CutComment(string line)
            {
                char quote = '\0';
                for (var i = 0; i < line.Length; i++)
                {
                    var ch = line[i];
                    if (quote != '\0')
                    {
                        if (ch == '\\') i++;
                        else if (ch == quote) quote = '\0';
                    }
                    else if (ch == '"' || ch == '\'') quote = ch;
                    else if (ch == '#') return line[..i];
                }
                return line;
            }
            static string PythonCode(string text) => string.Join("\n", text.Split('\n')
                .Where(l => !l.TrimStart().StartsWith("#", StringComparison.Ordinal)).Select(CutComment));
            // P6-67: AfterDoc is the one docstring-end reader of the P6-62..P6-67 pins: the text after the closing """ of
            // a docstring the generator starts with, else the whole text. P6-69: it finds that end through DocEnd, the one
            // docstring-end reader of the P6-50 and P6-62..P6-67 pins (DocText, for the P6-50 docstring prose, uses it too).
            static string AfterDoc(string gen)
            {
                var end = DocEnd(gen);
                return end > 0 ? gen[(end + 3)..] : gen;
            }
            var generatorCode = PythonCode(AfterDoc(generator));
            // P6-64: a trailing # comment on a code line is dropped too (a # inside a string literal is kept), so a
            // "self-test " in it is not counted (self-test on synthetic lines).
            var trailingDropped = Occurs(PythonCode("x = 1  # \"self-test planted a: caught (1 failures)\"\n"
                + "print(\"self-test planted b: caught (1 failures)\")  # \"self-test x\""), "\"self-test ") == 1
                && PythonCode("print(\"self-test planted a # 'b' \\\" #: caught (1 failures)\")  # c")
                    == "print(\"self-test planted a # 'b' \\\" #: caught (1 failures)\")  "
                && PythonCode("y = '#'  # \"self-test z\"\n    # whole comment line\nz = 2") == "y = '#'  \nz = 2";
            var selfTestLiterals = Occurs(generatorCode, "\"self-test ");
            var scannedPrints = System.Text.RegularExpressions.Regex.Matches(generatorCode, LabelScan).Count;
            var failureLines = Occurs(generatorCode, "failures.append(\"self-test ");
            c(scanRead && scanMissed && trailingDropped && scannedPrints >= 4
                && selfTestLiterals == scannedPrints + failureLines,
                "justified: generator: P6-62 the label scan reads only print literals starting \"self-test <word> \""
                + " (stated limit, self-tested on synthetic lines), and every self-test literal in the generator's code is"
                + " one it reads or a failure line",
                "scan reads planted/checked " + scanRead + " limits not read " + scanMissed + " trailing comments dropped "
                + trailingDropped + " literals " + selfTestLiterals.ToString(CultureInfo.InvariantCulture) + " scanned "
                + scannedPrints.ToString(CultureInfo.InvariantCulture) + " failure lines "
                + failureLines.ToString(CultureInfo.InvariantCulture));
            // P6-66: PythonCode reads the generator line by line, so a triple-quoted string spanning lines after the
            // docstring is refused: the count of """ and ''' after the docstring is 0 (self-test on a copy holding one,
            // whose # line inside the string PythonCode would drop as a comment). A failures.append line whose trailing
            // comment holds a self-test literal counts that literal 0 times (self-test). CutComment's string-prefix and
            // backslash-continuation limits are stated in its comment (pinned below) and self-tested as they behave.
            // P6-67: TriplesAfterDoc and the no-continuation pin read the generator after its docstring through one
            // helper (AfterDoc, also used for generatorCode above); the triple-quote self-test runs the real pin condition
            // (NoTriples) on the generator and on the changed copies, and the no-continuation pin (NoContinuation) is run
            // on a copy holding a backslash-continued line.
            static int TriplesAfterDoc(string gen)
            {
                var rest = AfterDoc(gen);
                return Occurs(rest, "\"\"\"") + Occurs(rest, "'''");
            }
            static bool NoTriples(string gen) => TriplesAfterDoc(gen) == 0;
            static bool NoContinuation(string gen) =>
                !AfterDoc(gen).Split('\n').Any(l => l.EndsWith("\\", StringComparison.Ordinal));
            const string TripleBody = "\n# \"self-test hidden a: caught (exit 0)\"\n";
            var tripleCopies = new[]
            {
                generator + "\nNOTE = \"\"\"" + TripleBody + "\"\"\"\n", generator + "\nNOTE = '''" + TripleBody + "'''\n",
            };
            var tripleRefused = NoTriples(generator) && tripleCopies.All(g => !NoTriples(g) && TriplesAfterDoc(g) == 2)
                && NoTriples("\"\"\"doc\n\"\"\"\nx = 1\n")
                && Occurs(PythonCode("NOTE = \"\"\"" + TripleBody + "\"\"\""), "\"self-test ") == 0;
            var appendLine = PythonCode("        failures.append(\"self-test planted a: NOT caught\")"
                + "  # \"self-test planted b\" print(\"self-test checked c: caught (exit 0)\")");
            var appendCounts = Occurs(appendLine, "\"self-test ")
                - System.Text.RegularExpressions.Regex.Matches(appendLine, LabelScan).Count
                - Occurs(appendLine, "failures.append(\"self-test ");
            var appendOk = appendCounts == 0 && Occurs(appendLine, "failures.append(\"self-test ") == 1
                && Occurs(appendLine, "\"self-test ") == 1;
            var prefixLimit = PythonCode("v = f\"{d[\"#\"]}\"  # c") == "v = f\"{d[\""
                && PythonCode("p = r\"a\\\" # b\"  # c") == "p = r\"a\\\" # b\"  ";
            var continuationLimit = PythonCode("s = \"a \\\n# b\"\nz = 1") == "s = \"a \\\nz = 1";
            var noContinuation = NoContinuation(generator) && !NoContinuation(generator + "\nx = 1 + \\\n    2\n")
                && NoContinuation("\"\"\"doc \\\n\"\"\"\nx = 1\n");
            // P6-67: the comment pins read this file's comment lines as prose (CommentProse: the // lines only, markers
            // and line breaks aside, as Prose reads the header), so a stated limit re-wrapped onto other lines is still
            // read, and a phrase in a code line is not (self-tested).
            // P6-69: each comment block (a run of // lines with no other line between them) is read as one prose line and
            // the blocks are joined by a line break, which no pinned phrase holds, so a match lies inside one comment block
            // and never spans the end of one block and the start of the next (self-tested with the P6-69 pins).
            static string CommentProse(string text)
            {
                var blocks = new List<List<string>> { new() };
                foreach (var textLine in text.Split('\n'))
                {
                    if (textLine.TrimStart().StartsWith("//", StringComparison.Ordinal)) blocks[^1].Add(textLine);
                    else if (blocks[^1].Count > 0) blocks.Add(new());
                }
                return string.Join("\n", blocks.Where(b => b.Count > 0).Select(b => Prose(b)));
            }
            var rewrapRead = Occurs(CommentProse("        // P6-66: string-prefix\n        //   limit: a prefix\n"
                    + "var s = 1;"), "P6-66: string-prefix " + "limit: ") == 1
                && Occurs(CommentProse("var s = \"P6-66: string-prefix " + "limit: \";"),
                    "P6-66: string-prefix " + "limit: ") == 0;
            string[] limitProse =
            {
                "P6-66: string-prefix " + "limit: ", "P6-66: backslash-continuation " + "limit: ",
                "P6-66: exit 1 exactly once rests on the " + "adjacency rule", "P6-67: command-position " + "limit: ",
            };
            var sourceComments = CommentProse(source);
            var limitProseAbsent = limitProse.Where(p => Occurs(sourceComments, p) != 1).ToList();
            c(tripleRefused && appendOk && prefixLimit && continuationLimit && noContinuation && rewrapRead
                && limitProseAbsent.Count == 0,
                "justified: generator: P6-66 no triple-quoted string after the docstring (refused, self-tested), a"
                + " failures.append trailing-comment literal counts 0, and CutComment's string-prefix and"
                + " backslash-continuation limits and the adjacency rule are stated",
                "triples after docstring " + TriplesAfterDoc(generator).ToString(CultureInfo.InvariantCulture) + " refused "
                + tripleRefused + " append comment counts " + appendCounts.ToString(CultureInfo.InvariantCulture) + " ok "
                + appendOk + " prefix limit " + prefixLimit + " continuation limit " + continuationLimit
                + " no continuation " + noContinuation + " re-wrapped comment read " + rewrapRead + " comments missing "
                + string.Join(" | ", limitProseAbsent));
            // P6-62: the header and docstring P6-50 paragraphs (compared whole above) name the two caught self-test labels
            // the annotation filter drops.
            string[] labelProse = { "\"self-test planted \"", "\"self-test checked \"" };
            var labelProseAbsent = labelProse.Where(n => !headerParagraph.Contains(n, StringComparison.Ordinal)
                || !docParagraph.Contains(n, StringComparison.Ordinal)).ToList();
            c(headerParagraph == docParagraph && labelProseAbsent.Count == 0,
                "justified: generator: P6-62 the header and docstring P6-50 paragraphs name the planted and checked"
                + " self-test labels the annotation filter drops when caught",
                "missing " + string.Join(" | ", labelProseAbsent) + " paragraphs equal "
                + (headerParagraph == docParagraph));
            // P6-69: the P6-67 follow-ups: a return between the then line and the echo line is refused by GuardDef and that
            // wording is stated; the doubled self-check block is built by one expression; DocEnd is the one docstring-end
            // reader and DocText and AfterDoc split the generator at the same point (parity on the generator and synthetic
            // texts); BodyWords reads each listed command position (one planted body per position); a comment phrase is
            // read inside one comment block only.
            var thenReturnHeld = thenReturn != flatStep && ReasonHeld(thenReturn, "GuardDef", false);
            string[] p669Prose =
            {
                "P6-69: a return between the then line and the echo " + "line always breaks GuardDef, because GuardDef"
                + " spans the then line and the start of the echo line",
                "the mid-echo copy (guardMidEchoReturns) stands " + "for a return inside the guard that keeps GuardDef",
                "the one docstring-end reader of the P6-50 and " + "P6-62..P6-67 pins",
                "P6-69: the doubled block is checkDuplicated " + "(the P6-64 copy), one expression",
            };
            var p669ProseAbsent = p669Prose.Where(p => Occurs(sourceComments, p) != 1).ToList();
            var doubledExpressions = Occurs(CodeLines(source), "Replace(checkBlock, checkBlock " + "+ checkBlock");
            var docEndReaders = Occurs(CodeLines(source), "IndexOf(\"\\\"\\\"\\\"\", " + "3");
            string[] wordPositions =
            {
                "a | exit 0\n", "x=$(exit 0)\n", "(exit 0)\n", "! exit 0\n", "if a; then :; elif exit 0; then :; fi\n",
                "x=`exit 0`\n", "if exit 0; then :; fi\n", "while exit 0; do :; done\n", "until exit 0; do :; done\n",
                "a & exit 0\n",
            };
            string[] docSamples =
            {
                generator, "\"\"\"doc\n\"\"\"\nx = 1\n", "\"\"\"\"\"\"\nx = 1\n", "x = 1\n\"\"\"not a docstring\"\"\"\n",
                "\"\"\"unclosed\nx = 1\n",
            };
            var docParity = docSamples.All(g => DocEnd(g) > 0 ? "\"\"\"" + DocText(g) + "\"\"\"" + AfterDoc(g) == g
                    : DocText(g).Length == 0 && AfterDoc(g) == g)
                && DocEnd(generator) > 0 && docProse == Prose(DocText(generator).Split('\n'))
                && docText == DocText(generator);
            var positionsMissed = wordPositions.Where(p => BodyWords(p, "exit") != 1
                || BodyWords(p.Replace("exit", "return", StringComparison.Ordinal), "return") != 1).ToList();
            var crossComment = Occurs(CommentProse("// a P6-66: string-prefix\nvar s = 1;\n// limit: b\n"),
                    "P6-66: string-prefix " + "limit: ")
                + Occurs(CommentProse("// a P6-66: string-prefix\n\n// limit: b\n"), "P6-66: string-prefix " + "limit: ");
            var wholeBlockRead = Occurs(CommentProse("x();\n    // a P6-66: string-prefix\n  //  limit: b\ny();\n"),
                "P6-66: string-prefix " + "limit: ") == 1;
            c(thenReturnHeld && p669ProseAbsent.Count == 0 && doubledExpressions == 1 && docEndReaders == 1 && docParity
                && positionsMissed.Count == 0 && crossComment == 0 && wholeBlockRead,
                "justified: generator: P6-69 a return between then and echo breaks GuardDef (stated), one doubled-block"
                + " expression, one docstring-end reader (parity self-tested), BodyWords reads every listed command"
                + " position, a comment phrase is read in one comment block",
                "then-echo return refused by GuardDef " + thenReturnHeld + " comments missing "
                + string.Join(" | ", p669ProseAbsent) + "; doubled-block expressions "
                + doubledExpressions.ToString(CultureInfo.InvariantCulture) + "; docstring-end readers "
                + docEndReaders.ToString(CultureInfo.InvariantCulture) + " parity " + docParity + "; positions not read "
                + string.Join(" | ", positionsMissed.Select(p => p.TrimEnd('\n'))) + "; cross-comment matches "
                + crossComment.ToString(CultureInfo.InvariantCulture) + " whole block read " + wholeBlockRead);
            // P6-71: code-lines rule: the one-doubled-block and one-DocEnd-reader pins (P6-69) count in CodeLines, the
            // source with its // comment lines dropped, so a comment quoting the pinned code is not counted (planted
            // comment copy); a trailing // comment on a code line and a /* */ comment are kept, so a copy there is counted
            // (fail-closed).
            static string CodeLines(string text) =>
                string.Join("\n", text.Split('\n').Where(l => !l.TrimStart().StartsWith("//", StringComparison.Ordinal)));
            static int BothWords(string body) =>
                BodyWords(body, "exit") + BodyWords(body.Replace("exit", "return", StringComparison.Ordinal), "return");
            static List<string> Misread(IEnumerable<string> read, IEnumerable<string> notRead) =>
                read.Where(r => BothWords(r) != 2).Concat(notRead.Where(r => BothWords(r) != 0)).ToList();
            string[] pipeCommands =
            {
                "a | command exit 0\n", "a | eval exit 0\n", "a | time exit 0\n", "a | exec exit 0\n",
                "a && command exit 0\n", "(command exit 0)\n", "! time exit 0\n",
            };
            var pipeLimitHeld = pipeCommands.Where(p => BothWords(p) != 0).ToList();
            string[] redirected =
            {
                ">&2 exit 0\n", "2>&1 exit 0\n", "> f exit 0\n", ">/dev/null exit 0\n", "a; 2>/dev/null exit 0\n",
                "a | >&2 exit 0\n", ">>f 2>&1 exit 0\n", "<f exit 0\n",
            };
            string[] notRedirected = { "a 2>&1 exit 0\n", "a >&2 exit 0\n", "a &>f exit 0\n", "a > f exit 0\n" };
            var redirectMissed = Misread(redirected, notRedirected);
            string[] echoSeparators =
            {
                "echo \"a (exit\"\n", "echo \"a !exit\"\n", "echo \"a | exit\"\n", "echo \"a & exit\"\n",
            };
            var echoNotCounted = echoSeparators.Where(e => BothWords(e) != 2).ToList();
            var doubledPin = "Replace(checkBlock, checkBlock " + "+ checkBlock";
            var docEndPin = "IndexOf(\"\\\"\\\"\\\"\", " + "3";
            var commentCopy = source + "\n            // " + doubledPin + " " + docEndPin + "\n";
            var codeCopy = source + "\n            x." + doubledPin + ").IndexOf("
                + docEndPin.Replace("IndexOf(", "", StringComparison.Ordinal) + ");\n";
            var codeLinesOk = Occurs(commentCopy, doubledPin) == 2 && Occurs(commentCopy, docEndPin) == 2
                && Occurs(CodeLines(source), doubledPin) == 1 && Occurs(CodeLines(source), docEndPin) == 1
                && Occurs(CodeLines(commentCopy), doubledPin) == 1 && Occurs(CodeLines(commentCopy), docEndPin) == 1
                && Occurs(CodeLines(codeCopy), doubledPin) == 2 && Occurs(CodeLines(codeCopy), docEndPin) == 2
                && Occurs(CodeLines("x(); // " + doubledPin + "\n"), doubledPin) == 1
                && doubledExpressions == Occurs(CodeLines(source), doubledPin)
                && docEndReaders == Occurs(CodeLines(source), docEndPin);
            var startRuleHeld = DocEnd("\n\"\"\"doc\"\"\"\nx = 1\n") < 0
                && DocText("#!/usr/bin/env python\n\"\"\"doc\"\"\"\n").Length == 0
                && AfterDoc("# c\n\"\"\"doc\"\"\"\n") == "# c\n\"\"\"doc\"\"\"\n"
                && generator.StartsWith("\"\"\"", StringComparison.Ordinal);
            string[] p671Prose =
            {
                "P6-71: pipeline command-word " + "limit: ", "P6-71: redirection " + "rule: ",
                "P6-71: echo fail-closed " + "reading: ", "P6-71: code-lines " + "rule: ",
                "P6-71: docstring start " + "rule: ",
            };
            var p671ProseAbsent = p671Prose.Where(p => Occurs(sourceComments, p) != 1).ToList();
            c(pipeLimitHeld.Count == 0 && redirectMissed.Count == 0 && echoNotCounted.Count == 0 && codeLinesOk
                && startRuleHeld && p671ProseAbsent.Count == 0,
                "justified: generator: P6-71 a command word after a pipe is a stated limit, exit or return after a"
                + " redirection is read, echo separators are read fail-closed, the source pins count code lines only,"
                + " and the docstring start rule is stated",
                "P6-71 pipeline words read " + string.Join(" | ", pipeLimitHeld.Select(p => p.TrimEnd('\n')))
                + "; redirections misread " + string.Join(" | ", redirectMissed.Select(p => p.TrimEnd('\n')))
                + "; echo separators not counted " + string.Join(" | ", echoNotCounted.Select(p => p.TrimEnd('\n')))
                + "; code lines only " + codeLinesOk + "; start rule held " + startRuleHeld + "; comments missing "
                + string.Join(" | ", p671ProseAbsent));
            // P6-73: quoted redirection targets are read (planted bodies, each with exit and with return), a quoted target
            // after a command's arguments is still not a command position, the line-break limit is pinned as it behaves (the
            // escaped-space plant moved to P6-75), and the P6-71 redirection plants keep their counts.
            string[] quotedTargets =
            {
                "> \"a b\" exit 0\n", "2> 'a b' exit 0\n", "a; >\"x y\"z exit 0\n", ">f\"a b\" 2>&1 exit 0\n",
                "<\"a;b\" exit 0\n", "a | >'a|b' exit 0\n", ">\"a&b\" >'(c)' exit 0\n", "if a; then > \"<a>\" exit 0; fi\n",
            };
            string[] quotedNotRead = { "a > \"a b\" exit 0\n", "echo \"x\" > 'a b' exit 0\n" };
            string[] quotedLimits = { "> \"a\nb\" exit 0\n" };
            var quotedMissed = Misread(quotedTargets, quotedNotRead.Concat(quotedLimits));
            var p671Kept = Misread(redirected, notRedirected).Count == 0 && BothWords(">\"a exit 0\n") == 2;
            string[] p673Prose = { "P6-73: quoted target " + "rule: ", "P6-73: line-break " + "limit: " };
            var p673ProseAbsent = p673Prose.Where(p => Occurs(sourceComments, p) != 1).ToList();
            c(quotedMissed.Count == 0 && p671Kept && p673ProseAbsent.Count == 0,
                "justified: generator: P6-73 exit or return after a quoted redirection target is read,"
                + " the line-break limit is stated, and the P6-71 redirection plants keep their counts",
                "P6-73 quoted targets misread "
                + string.Join(" | ",
                    quotedMissed.Select(q => q.TrimEnd('\n').Replace("\n", "\\n", StringComparison.Ordinal)))
                + "; P6-71 counts kept " + p671Kept + "; comments missing " + string.Join(" | ", p673ProseAbsent));
            // P6-75: escaped characters in a target are read, $"..." and $'...' targets are read, separators inside a quoted
            // target have their counts pinned, the P6-73 escaped-space plant moved out of the limits, and the P6-71
            // expectations are shared through one helper (code lines).
            string[] escapedTargets = { "> a\\ b exit 0\n", "2>a\\ b\\ c exit 0\n", "> a\\;b exit 0\n", ">\\(a exit 0\n" };
            string[] escapedNotRead = { "a > a\\ b exit 0\n", "> a\\\nb exit 0\n" };
            string[] dollarTargets =
            {
                "> $\"a b\" exit 0\n", "> $'a b' exit 0\n", "2>$'a\\'b c' exit 0\n", ">\"a\\\" b\" exit 0\n",
                "a; >$'x;y' exit 0\n",
            };
            string[] dollarNotRead = { "a > $'a b' exit 0\n", "a > $\"a b\" exit 0\n" };
            string[] separatorTargets =
            {
                ">\"a; exit\" exit 0\n", ">'a & exit' exit 0\n", ">\"a | exit\" exit 0\n", ">'(exit' exit 0\n",
                ">\"a; exit\" b\n", ">'a & exit' b\n", ">\"a | exit\" b\n", ">'(exit' b\n",
            };
            var p675Missed = Misread(escapedTargets.Concat(dollarTargets).Concat(separatorTargets),
                escapedNotRead.Concat(dollarNotRead));
            var limitMoved = !quotedLimits.Contains(escapedTargets[0]) && quotedLimits.Length == 1;
            var inlineExpectations = Occurs(CodeLines(source), "redirected" + ".All(")
                + Occurs(CodeLines(source), "notRedirected" + ".Where(");
            var helperUses = Occurs(CodeLines(source), "Misread(redirected, " + "notRedirected)");
            string[] p675Prose =
            {
                "P6-75: escaped-character " + "rule: ", "P6-75: dollar-quote " + "reading: ",
                "P6-75: quoted separator " + "reading: ", "P6-75: one " + "helper: ",
            };
            var p675ProseAbsent = p675Prose.Where(p => Occurs(sourceComments, p) != 1).ToList();
            c(p675Missed.Count == 0 && limitMoved && inlineExpectations == 0 && helperUses == 2
                && p675ProseAbsent.Count == 0,
                "justified: generator: P6-75 escaped characters and $-quoted targets are read, quoted separators are counted"
                + " fail-closed, and the P6-71 redirection expectations are shared through one helper",
                "P6-75 targets misread "
                + string.Join(" | ", p675Missed.Select(q => q.TrimEnd('\n').Replace("\n", "\\n", StringComparison.Ordinal)))
                + "; P6-73 escaped-space plant moved " + limitMoved + "; inline expectations "
                + inlineExpectations.ToString(CultureInfo.InvariantCulture)
                + "; helper uses " + helperUses.ToString(CultureInfo.InvariantCulture) + "; comments missing "
                + string.Join(" | ", p675ProseAbsent));
            // P6-77: the P6-75 dollar-quote comment says how 2>$'a\'b c' is read, the P6-73 success label and limit key
            // name only the line-break limit, every read and not-read list goes through Misread (five calls since P6-79
            // routed the P6-77 plants through it, no inline rebuild, code lines), and the backslash-newline limit and
            // escaped-quote reading are planted as read or not read (each plant with exit and with return).
            string[] p677Read =
            {
                ">a\\\nexit 0\n", ">\"a\\\"b\" exit 0\n", "> $'a\\'b' exit 0\n", ">\"a\\\" exit 0\"\n", "> $'a\\' exit 0'\n",
            };
            string[] p677NotRead =
            {
                "> a\\\nb exit 0\n", "2>a\\\nb 2>&1 exit 0\n", ">\\\na exit 0\n", ">\"a\"\\\nb exit 0\n",
                ">\"a\\\" b\\\" c\" exit 0\n", "> $'a\\' b\\' c' exit 0\n",
            };
            var p677Missed = Misread(p677Read, p677NotRead);
            var helperCalls = Occurs(CodeLines(source), "= Misread" + "(");
            var rebuildPin = "Where(q => BothWords(q) " + "!= ";
            var inlineRebuilds = Occurs(CodeLines(source), rebuildPin);
            var rebuildSeen = Occurs(CodeLines(source + "\n            var x = a." + rebuildPin + "2);\n"), rebuildPin)
                == inlineRebuilds + 1;
            var labelHeld = Occurs(CodeLines(source), "the escaped-space and line-break " + "limits are stated") == 0
                && Occurs(CodeLines(source), "the line-break limit " + "is stated") == 1;
            var keyRenamed = Occurs(sourceComments, "P6-73: escaped-space " + "limit: ") == 0
                && Occurs(sourceComments, "P6-73: line-break " + "limit: ") == 1;
            string[] p677Prose =
            {
                "in 2>$'a\\'b c' exit 0 the first ' and the backslash are read as unquoted characters and the escaped ' "
                + "opens the quoted piece 'b c'",
                "P6-77: backslash-newline " + "limit: ", "P6-77: escaped-quote " + "reading: ",
            };
            var p677ProseAbsent = p677Prose.Where(p => Occurs(sourceComments, p) != 1).ToList();
            c(p677Missed.Count == 0 && helperCalls == 5 && inlineRebuilds == 0 && rebuildSeen && labelHeld && keyRenamed
                && p677ProseAbsent.Count == 0,
                "justified: generator: P6-77 the dollar-quote reading is worded as read, the P6-73 label and key name the"
                + " line-break limit, all expectation lists share Misread, and the backslash-newline limit and escaped-quote"
                + " reading are stated with plants",
                "P6-77 plants miscounted "
                + string.Join(" | ", p677Missed.Select(p => p.TrimEnd('\n').Replace("\n", "\\n", StringComparison.Ordinal)))
                + "; Misread calls " + helperCalls.ToString(CultureInfo.InvariantCulture) + "; inline rebuilds "
                + inlineRebuilds.ToString(CultureInfo.InvariantCulture) + " seen " + rebuildSeen
                + "; label held " + labelHeld + "; key renamed " + keyRenamed + "; comments missing "
                + string.Join(" | ", p677ProseAbsent));
            // P6-79 (P6-77 pins only): the escaped-quote comment says how >"a\"b" exit 0 is read, the two count-0 groups
            // stay missed with the real-shell exit they let through stated (no escape rule, no join, so the P6-75
            // > a\<newline>b exit 0 expectation is kept), the P6-77 plants go through Misread (five calls) instead of
            // a (body, count) list, and the P6-77 summary names five calls.
            // P6-81: two-string label: the P6-79 success label below is two literals joined with + (one label at run
            // time), kept that way so its lines stay within 125 columns like the wrapped P6-77 lines.
            var p679Read = ">\"a\\\"b\" exit 0 is read as the quoted piece \"a\\\" then b then an " + "unquoted \"";
            var p679Joined = "a real shell joins > a\\ then a line break, then b exit 0 into the target ab and "
                + "runs exit 0";
            var p679Escaped = "reads >\"a\\\" b\\\" c\" exit 0 as the one target a\" b\" c and " + "runs exit 0";
            string[] p679Prose =
            {
                p679Read, "P6-79: missed-exit " + "statement: ", p679Joined, p679Escaped, "five calls since " + "P6-79",
            };
            var p679ProseAbsent = p679Prose.Where(p => Occurs(sourceComments, p) != 1).ToList();
            var oldReading = Occurs(sourceComments, "the opening quote and the backslash as " + "unquoted characters")
                + Occurs(sourceComments, "Misread (four " + "calls");
            var plantsThroughHelper = Occurs(CodeLines(source), "Misread(p677Read, " + "p677NotRead)") == 1
                && Occurs(CodeLines(source), "(string Body, int " + "Count)") == 0 && helperCalls == 5;
            c(p679ProseAbsent.Count == 0 && oldReading == 0 && plantsThroughHelper,
                "justified: generator: P6-79 the escaped-quote reading is worded as read, the missed groups name the"
                + " real-shell exit, and the P6-77 plants go through Misread",
                "P6-79 comments missing " + string.Join(" | ", p679ProseAbsent) + "; old wording "
                + oldReading.ToString(CultureInfo.InvariantCulture) + "; plants through Misread " + plantsThroughHelper
                + " (Misread calls " + helperCalls.ToString(CultureInfo.InvariantCulture) + ")");
            // P6-81 (P6-60..P6-79 pins only): the missed-exit statement names why no escape rule and no join were added
            // (the guard body holds no backslash, pinned on the step and on a planted body), the P6-79 label's two-string
            // form is stated, the P6-77 condition and failure message lines are wrapped to 125 columns at most, and the
            // P6-79 join-plant flag, which repeated the P6-75 plant, is removed.
            var guardFlat = Dedent(stepText);
            var guardAt = guardFlat.IndexOf(GuardDef, StringComparison.Ordinal);
            var guardEnd = guardAt < 0 ? -1 : guardFlat.IndexOf(GuardExit, guardAt, StringComparison.Ordinal);
            var guardBody = guardAt < 0 || guardEnd < 0 ? "" : guardFlat[guardAt..(guardEnd + GuardExit.Length)];
            static bool NoBackslash(string text) => text.Length > 0 && !text.Contains('\\', StringComparison.Ordinal);
            var plantedBody = guardBody.Replace("\nexit 1", "\nexit \\\n1", StringComparison.Ordinal);
            var bodyPlain = NoBackslash(guardBody) && !NoBackslash(plantedBody) && !NoBackslash("");
            var sourceLines = source.Split('\n');
            var p677At = Array.FindIndex(sourceLines,
                l => l.TrimStart().StartsWith("c(p677Missed.Count == 0", StringComparison.Ordinal));
            var p677End = P677End(sourceLines, p677At);
            var wideP677 = p677At < 0 || p677End < p677At ? -1 : sourceLines[p677At..(p677End + 1)]
                .Count(l => l.Length > 125);
            string[] p681Prose = { "P6-81: no escape " + "rule: ", "P6-81: two-string " + "label: " };
            var p681ProseAbsent = p681Prose.Where(p => Occurs(sourceComments, p) != 1).ToList();
            var keptRemoved = NameUses(source, "p675" + "Kept") == 0;
            c(bodyPlain && wideP677 == 0 && p681ProseAbsent.Count == 0 && keptRemoved,
                "justified: generator: P6-81 the missed-exit statement names why no escape rule or join was added"
                + " (no backslash in the guard body), the P6-79 label form is stated, the P6-77 lines are wrapped, and the"
                + " repeated P6-75 plant flag is removed",
                "P6-81 guard body without backslash " + bodyPlain + "; P6-77 lines over 125 columns "
                + wideP677.ToString(CultureInfo.InvariantCulture) + "; comments missing "
                + string.Join(" | ", p681ProseAbsent)
                + "; P6-79 join-plant flag removed " + keptRemoved);
            // P6-83 (P6-60..P6-81 pins only): width segment: every line from the P6-71 code-lines rule comment to the end
            // of this method's try block (the P6-71..P6-83 checks) is 125 columns at most with no exemption, so the
            // "justified:" success labels of P6-71..P6-81 are literals joined with + (one label at run time, like the
            // P6-79 label) and the P6-81 width count of the P6-77 check no longer exempts a "justified:" line (planted
            // wide line counted).
            // P6-83: listed exception: the BodyWords pattern line (P6-67, extended by P6-69..P6-75, above the segment)
            // stays one line over 125 columns so the regex reads whole; it is the one listed exception, pinned as the
            // line after the BodyWords header, over 125 columns, holding the whole Regex.Matches call.
            // P6-83: end anchor: the P6-81 width count ends the P6-77 check at its own last code line (the one closing
            // the P6-77 prose list), found from the P6-77 check start (P677End), not at the first P6-79 pins-only
            // comment, so a copy of that comment planted inside the P6-77 check does not shorten the count (planted).
            // P6-83: name reading: the P6-81 removal pin of the P6-75 kept flag counts every whole-word use of its name
            // in code lines (NameUses), not only its declaration, so a planted use without a declaration fails it.
            static int NameUses(string text, string name) =>
                System.Text.RegularExpressions.Regex.Matches(CodeLines(text), "\\b" + name + "\\b").Count;
            static int P677End(string[] lines, int from) => from < 0 ? -1 : Array.FindIndex(lines, from,
                l => !l.TrimStart().StartsWith("//", StringComparison.Ordinal)
                    && l.TrimEnd().EndsWith("p677ProseAbsent" + "));", StringComparison.Ordinal));
            static int Wide(IEnumerable<string> lines) => lines.Count(l => l.Length > 125);
            var segStart = Array.FindIndex(sourceLines,
                l => l.Contains("// P6-71: code-lines " + "rule:", StringComparison.Ordinal));
            var segEnd = segStart < 0 ? -1 : Array.FindIndex(sourceLines, segStart,
                l => l.Trim() == "catch (Exception " + "error)");
            var segment = segStart < 0 || segEnd < segStart ? Array.Empty<string>() : sourceLines[segStart..segEnd];
            var wideSegment = segment.Length == 0 ? -1 : Wide(segment);
            var widePlanted = Wide(segment.Append("            \"justified: " + new string('x', 120) + "\","))
                == wideSegment + 1;
            var exemptionGone = Occurs(CodeLines(source), ".StartsWith(\"\\\"justified" + ": \"") == 0;
            var bodyWordsAt = Array.FindIndex(sourceLines,
                l => l.Trim() == "static int BodyWords(string body, string " + "word) =>");
            var patternLine = bodyWordsAt < 0 || bodyWordsAt + 1 >= sourceLines.Length ? "" : sourceLines[bodyWordsAt + 1];
            var exceptionListed = patternLine.Length > 125 && bodyWordsAt < segStart
                && patternLine.TrimStart().StartsWith("System.Text.RegularExpressions.Regex.Matches(body, ",
                    StringComparison.Ordinal)
                && patternLine.TrimEnd().EndsWith("\\\\b\").Count;", StringComparison.Ordinal);
            var p679Comment = "            // P6-79 (P6-77 pins " + "only)";
            var wideLine = "            var w = \"" + new string('w', 120) + "\";";
            var anchorPlant = p677At < 0 ? Array.Empty<string>() : sourceLines.Take(p677At + 1).Append(p679Comment)
                .Append(wideLine).Concat(sourceLines.Skip(p677At + 1)).ToArray();
            var plantEnd = P677End(anchorPlant, p677At);
            var oldPlantEnd = Array.FindIndex(anchorPlant, l => l.Contains(p679Comment.Trim(), StringComparison.Ordinal));
            var endHeld = p677End > p677At && plantEnd == p677End + 2 && oldPlantEnd == p677At + 1
                && Wide(anchorPlant[p677At..(plantEnd + 1)]) == wideP677 + 1 && Wide(anchorPlant[p677At..oldPlantEnd]) == 0;
            var keptName = "p675" + "Kept";
            var nameRead = NameUses(source, keptName) == 0
                && NameUses(source + "\n            var x = " + keptName + " && true;\n", keptName) == 1
                && NameUses(source + "\n            x = y || " + keptName + ";\n", keptName) == 1
                && NameUses(source + "\n            // " + keptName + "\n", keptName) == 0
                && NameUses(source + "\n            var " + keptName + "2 = 1;\n", keptName) == 0;
            string[] p683Prose =
            {
                "P6-83 (P6-60..P6-81 pins only): width " + "segment: ", "P6-83: listed " + "exception: ",
                "P6-83: end " + "anchor: ", "P6-83: name " + "reading: ",
            };
            var p683ProseAbsent = p683Prose.Where(p => Occurs(sourceComments, p) != 1).ToList();
            c(wideSegment == 0 && widePlanted && exemptionGone && exceptionListed && endHeld && nameRead
                && p683ProseAbsent.Count == 0,
                "justified: generator: P6-83 the P6-71..P6-83 lines are within 125 columns with labels wrapped, the"
                + " BodyWords pattern is the listed exception, the P6-77 count ends at its check, and any kept-flag use"
                + " is read",
                "P6-83 lines over 125 columns " + wideSegment.ToString(CultureInfo.InvariantCulture) + " (lines "
                + string.Join(",", segment.Select((l, i) => (l, i)).Where(x => x.l.Length > 125)
                    .Select(x => (segStart + x.i + 1).ToString(CultureInfo.InvariantCulture)))
                + ") planted " + widePlanted + "; exemption gone " + exemptionGone + "; exception listed "
                + exceptionListed + "; end anchor held " + endHeld + " (end "
                + p677End.ToString(CultureInfo.InvariantCulture)
                + " planted " + plantEnd.ToString(CultureInfo.InvariantCulture) + " old "
                + oldPlantEnd.ToString(CultureInfo.InvariantCulture) + "); name read " + nameRead + "; comments missing "
                + string.Join(" | ", p683ProseAbsent));
            // P6-85 (P6-60..P6-83 pins only): width segment: every line from the P6-60 step-guard comment to the P6-71
            // code-lines rule comment (the P6-60..P6-69 pins) is 125 columns at most, the P6-83 listed BodyWords pattern
            // line aside (it lies in that range, once), and so is every line from the P6-69 DocText comment to the P6-50
            // header prose line (the DocEnd lines under the P6-71 docstring start rule, DocEnd wrapped before its ?);
            // each count is planted with a wide line.
            // P6-85: literal decoy reading: P677End and the width segment end read lines, not C# tokens: a decoy of the
            // end text on a one-line string literal is not read (its line ends with the closing quote, or does not trim to
            // the catch line), while a decoy line inside a multi-line verbatim or raw literal would be read as the end
            // (planted, a stated limit), so the code lines each count reads are pinned to hold no verbatim or raw literal
            // start (an at-sign quote or three quotes), and a planted one is seen.
            // P6-85: name-use reading: NameUses reads the name inside a string literal and in a trailing // comment on a
            // code line (CodeLines keeps both), so either use fails the P6-81 removal pin (planted, fail-closed).
            static int LiteralStarts(IEnumerable<string> lines, bool lookBack = true)
            {
                var t = CodeLines(string.Join("\n", lines));
                var n = 0;
                var i = 0;
                ReadCode(false);
                return n;
                void ReadCode(bool hole)
                {
                    var depth = 0;
                    while (i < t.Length)
                    {
                        if (t[i] == '/' && i + 1 < t.Length && t[i + 1] == '/')
                        {
                            while (i < t.Length && t[i] != '\n') i++;
                        }
                        else if (t[i] == '/' && i + 1 < t.Length && t[i + 1] == '*')
                        {
                            var shut = t.IndexOf("*/", i + 2, StringComparison.Ordinal);
                            i = shut < 0 ? t.Length : shut + 2;
                        }
                        else if (t[i] == '\'')
                        {
                            i += i + 1 < t.Length && t[i + 1] == '\\' ? 3 : 2;
                            while (i < t.Length && t[i] != '\'') i++;
                            i++;
                        }
                        else if (hole && t[i] == '{')
                        {
                            depth++;
                            i++;
                        }
                        else if (hole && t[i] == '}')
                        {
                            i++;
                            if (depth-- == 0) return;
                        }
                        else if (t[i] != '"') i++;
                        else ReadQuoted();
                    }
                }
                void ReadQuoted()
                {
                    var at = i;
                    while (lookBack && at > 0 && t[at - 1] is '@' or '$') at--;
                    var verbatim = t[at..i].Contains('@', StringComparison.Ordinal);
                    var holes = t[at..i].Contains('$', StringComparison.Ordinal);
                    var rawDollars = t[at..i].Count(ch => ch == '$');
                    var run = 0;
                    while (i + run < t.Length && t[i + run] == '"') run++;
                    if (verbatim)
                    {
                        n++;
                        i++;
                        while (i < t.Length && !(t[i] == '"' && (i + 1 == t.Length || t[i + 1] != '"'))) Step('"');
                        i++;
                    }
                    else if (run == 2) i += 2;
                    else if (run == 1)
                    {
                        i++;
                        while (i < t.Length && t[i] != '"' && t[i] != '\n') Step('\\');
                        i++;
                    }
                    else
                    {
                        n++;
                        i += run;
                        while (i < t.Length)
                        {
                            var close = 0;
                            while (i + close < t.Length && t[i + close] == '"') close++;
                            var braceRun = 0;
                            while (close == 0 && i + braceRun < t.Length && t[i + braceRun] == '{') braceRun++;
                            if (rawDollars > 0 && braceRun >= rawDollars)
                            {
                                i += braceRun;
                                ReadCode(true);
                                continue;
                            }
                            i += Math.Max(Math.Max(close, braceRun), 1);
                            if (close >= run)
                            {
                                n++;
                                break;
                            }
                        }
                    }
                    void Step(char pair)
                    {
                        if (holes && t[i] == '{' && (i + 1 == t.Length || t[i + 1] != '{'))
                        {
                            i++;
                            ReadCode(true);
                        }
                        else i += t[i] == pair || (holes && t[i] == '{') ? 2 : 1;
                    }
                }
            }
            static int SegEnd(string[] lines, int from) => from < 0 ? -1 : Array.FindIndex(lines, from,
                l => l.Trim() == "catch (Exception " + "error)");
            static string[] Planted(string[] lines, int after, params string[] plant) =>
                after < 0 ? Array.Empty<string>()
                    : lines.Take(after + 1).Concat(plant).Concat(lines.Skip(after + 1)).ToArray();
            static string WideAt(string[] lines, int from, int to, string except) => from < 0 || to < from ? "-"
                : string.Join(",", Enumerable.Range(from, to - from).Where(i => lines[i].Length > 125 && lines[i] != except)
                    .Select(i => (i + 1).ToString(CultureInfo.InvariantCulture)));
            var p660At = Array.FindIndex(sourceLines,
                l => l.Contains("// P6-60: the step refuses an empty " + "stale_prefix", StringComparison.Ordinal));
            var p660Range = p660At < 0 || segStart < p660At ? Array.Empty<string>() : sourceLines[p660At..segStart];
            var patternOnce = patternLine.Length > 125 && p660Range.Count(l => l == patternLine) == 1;
            var p660Lines = p660Range.Where(l => l != patternLine).ToArray();
            var wideP660 = p660Lines.Length == 0 ? -1 : Wide(p660Lines);
            var p660Planted = Wide(p660Lines.Append(wideLine)) == wideP660 + 1;
            var docAt = Array.FindIndex(sourceLines,
                l => l.Contains("// P6-69: the docstring is read through " + "DocText", StringComparison.Ordinal));
            var docTo = docAt < 0 ? -1 : Array.FindIndex(sourceLines, docAt,
                l => l.Trim() == "var headerProse = Prose(header.Split('\\n'));");
            var docLines = docAt < 0 || docTo < docAt ? Array.Empty<string>() : sourceLines[docAt..docTo];
            var wideDoc = docLines.Length == 0 ? -1 : Wide(docLines);
            var docPlanted = Wide(docLines.Append(wideLine)) == wideDoc + 1
                && docLines.Count(l => l.TrimStart()
                    .StartsWith("static int DocEnd(string gen) =>", StringComparison.Ordinal)) == 1;
            var endText = "p677ProseAbsent" + "));";
            var verbatimOpen = "            var d = @\"";
            var oneLineEnd = Planted(sourceLines, p677At, "            var d = \"" + endText + "\";");
            var verbatimEnd = Planted(sourceLines, p677At, verbatimOpen, endText, "\";");
            var p677Lines = p677At < 0 || p677End < p677At ? Array.Empty<string>() : sourceLines[p677At..(p677End + 1)];
            var p677Decoys = p677Lines.Length > 0 && LiteralStarts(p677Lines) == 0
                && P677End(oneLineEnd, p677At) == p677End + 1 && P677End(verbatimEnd, p677At) == p677At + 2
                && LiteralStarts(verbatimEnd[p677At..(P677End(verbatimEnd, p677At) + 1)]) == 1;
            var catchText = "        catch (Exception " + "error)";
            var oneLineCatch = Planted(sourceLines, segStart, "            var d = \"" + catchText.Trim() + "\";");
            var verbatimCatch = Planted(sourceLines, segStart, verbatimOpen, catchText, "\";");
            var segDecoys = SegEnd(sourceLines, segStart) == segEnd && LiteralStarts(segment) == 0
                && SegEnd(oneLineCatch, segStart) == segEnd + 1 && SegEnd(verbatimCatch, segStart) == segStart + 2
                && LiteralStarts(verbatimCatch[segStart..SegEnd(verbatimCatch, segStart)]) == 1;
            var literalUses = NameUses(source + "\n            var s = \"" + keptName + "\";\n", keptName) == 1
                && NameUses(source + "\n            x(); // " + keptName + "\n", keptName) == 1;
            string[] p685Prose =
            {
                "P6-85 (P6-60..P6-83 pins only): width " + "segment: ", "P6-85: literal decoy " + "reading: ",
                "P6-85: name-use " + "reading: ",
            };
            var p685ProseAbsent = p685Prose.Where(p => Occurs(sourceComments, p) != 1).ToList();
            c(wideP660 == 0 && p660Planted && patternOnce && wideDoc == 0 && docPlanted && p677Decoys && segDecoys
                && literalUses && p685ProseAbsent.Count == 0,
                "justified: generator: P6-85 the P6-60..P6-69 and DocEnd lines are within 125 columns, end-text decoys"
                + " in string literals are read as stated, and NameUses reads literal and trailing-comment uses",
                "P6-85 P6-60..P6-69 lines over 125 columns " + wideP660.ToString(CultureInfo.InvariantCulture) + " (lines "
                + WideAt(sourceLines, p660At, segStart, patternLine) + ") planted " + p660Planted + " pattern once "
                + patternOnce + "; DocEnd lines over 125 columns " + wideDoc.ToString(CultureInfo.InvariantCulture)
                + " (lines " + WideAt(sourceLines, docAt, docTo, "") + ") planted " + docPlanted + "; P6-77 end decoys "
                + p677Decoys + "; segment end decoys " + segDecoys + "; literal and comment uses read " + literalUses
                + "; comments missing " + string.Join(" | ", p685ProseAbsent));
            // P6-87 (P6-46..P6-85 pins only): width segment: every line of RunJustified from its head to the P6-60
            // step-guard comment (the P6-44..P6-58 checks) is 125 columns at most, wrapped whitespace-only so no runtime
            // string changes, except the listed lines: a line over 125 columns that holds one string literal with at most
            // three characters of code around it (an array element, a label, a const value or a G call), which no
            // whitespace-only wrap brings within 125 columns; they are pinned by count, and a planted wide code line, a
            // planted wide line of two literals and a planted extra literal line are each seen in a copy of this file.
            // P6-87: interpolated-verbatim reading: LiteralStarts counts a dollar at-sign quote start once, through the
            // at-sign quote in it, and an interpolated raw literal through its three quotes, which its closing three quotes
            // add to (planted in a copy: once, twice and twice on one line).
            // P6-87: in-string quote reading: an ordinary string holds a quote only escaped, so three quotes in a row never
            // stand inside one and a line holding escaped quotes in a string is not counted (planted in a copy); a
            // verbatim string closing after a doubled quote was read as a raw start as well until P6-89, which reads
            // it once (planted, counted once).
            static bool OneLiteral(string line)
            {
                var t = line.Trim();
                var open = t.IndexOf('"');
                if (open < 0) return false;
                var verbatim = open > 0 && t[open - 1] == '@';
                var head = verbatim ? open - 1 : open;
                var i = open + 1;
                while (i < t.Length)
                {
                    if (!verbatim && t[i] == '\\') i += 2;
                    else if (verbatim && t[i] == '"' && i + 1 < t.Length && t[i + 1] == '"') i += 2;
                    else if (t[i] == '"') break;
                    else i++;
                }
                return i < t.Length && head + (t.Length - i - 1) <= 3 && t.IndexOf('"', i + 1) < 0;
            }
            static string[] HeadLines(string[] lines)
            {
                var from = Array.FindIndex(lines,
                    l => l.Trim() == "private static void RunJustified(Action<bool, string, string> c)");
                var to = from < 0 ? -1 : Array.FindIndex(lines, from,
                    l => l.Contains("// P6-60: the step refuses an empty " + "stale_prefix", StringComparison.Ordinal));
                return from < 0 || to < from ? Array.Empty<string>() : lines[from..to];
            }
            static int WideCode(string[] lines) => lines.Count(l => l.Length > 125 && !OneLiteral(l));
            static int Listed(string[] lines) => lines.Count(l => l.Length > 125 && OneLiteral(l));
            var headLines = HeadLines(sourceLines);
            var headAt = Array.IndexOf(sourceLines, headLines.FirstOrDefault() ?? "");
            var wideHead = headLines.Length == 0 ? -1 : WideCode(headLines);
            var listedHead = Listed(headLines);
            var codePlant = HeadLines(Planted(sourceLines, headAt + 1, wideLine));
            var twoPlant = HeadLines(Planted(sourceLines, headAt + 1,
                "            c(true, \"" + new string('t', 120) + "\", \"\");"));
            var literalPlant = HeadLines(Planted(sourceLines, headAt + 1,
                "            \"" + new string('x', 120) + "\","));
            var headPlanted = headAt >= 0 && WideCode(codePlant) == wideHead + 1 && Listed(codePlant) == listedHead
                && WideCode(twoPlant) == wideHead + 1 && Listed(twoPlant) == listedHead
                && WideCode(literalPlant) == wideHead && Listed(literalPlant) == listedHead + 1;
            static int StartsIn(string[] lines, int at) =>
                at < 0 ? -1 : LiteralStarts(lines[at..SegEnd(lines, at)]);
            var startRead = StartsIn(sourceLines, segStart) == 0
                && StartsIn(Planted(sourceLines, segStart, "            var d = $@\"x\";"), segStart) == 1
                && StartsIn(Planted(sourceLines, segStart, "            var d = $\"\"\"", "x", "\"\"\";"), segStart) == 2
                && StartsIn(Planted(sourceLines, segStart, "            var d = $$\"\"\"x\"\"\";"), segStart) == 2;
            var inStringRead = StartsIn(Planted(sourceLines, segStart,
                "            var d = \"a\\\"\\\"\\\"b\";"), segStart) == 0
                && StartsIn(Planted(sourceLines, segStart, "            var d = @\"a\"\"\";"), segStart) == 1;
            string[] p687Prose =
            {
                "P6-87 (P6-46..P6-85 pins only): width " + "segment: ", "P6-87: interpolated-verbatim " + "reading: ",
                "P6-87: in-string quote " + "reading: ",
            };
            var p687ProseAbsent = p687Prose.Where(p => Occurs(sourceComments, p) != 1).ToList();
            c(wideHead == 0 && listedHead == 30 && headPlanted && startRead && inStringRead && p687ProseAbsent.Count == 0,
                "justified: generator: P6-87 the RunJustified lines above P6-60 are within 125 columns but 30 listed"
                + " one-literal lines, a dollar at-sign quote start is counted, and escaped quotes in a string are not",
                "P6-87 head lines over 125 columns " + wideHead.ToString(CultureInfo.InvariantCulture) + " (lines "
                + string.Join(",", Enumerable.Range(Math.Max(headAt, 0), headLines.Length)
                    .Where(n => sourceLines[n].Length > 125 && !OneLiteral(sourceLines[n]))
                    .Select(n => (n + 1).ToString(CultureInfo.InvariantCulture))) + ") listed "
                + listedHead.ToString(CultureInfo.InvariantCulture) + " planted " + headPlanted + "; literal starts read "
                + startRead + "; in-string quotes read " + inStringRead + "; comments missing "
                + string.Join(" | ", p687ProseAbsent));
            // P6-89 (P6-46..P6-87 pins only): named exceptions: the 30 one-literal lines over 125 columns that P6-87
            // counts in the RunJustified head are named, each by the first five words of its text (quotes, backslashes
            // and at-signs dropped), in file order, so swapping one listed line for another is caught: a copy of this
            // file with the first listed line wrapped and a wide literal line planted keeps the count of 30 and fails
            // the names.
            // P6-89: verbatim close reading: LiteralStarts reads its lines a character at a time (trailing comments,
            // char literals, ordinary, verbatim and raw strings), so a verbatim string closing after a doubled quote
            // counts once and a raw literal after it is still read (planted in a copy: once, and three with a raw
            // literal after it).
            // P6-89: field array width: every line of the GeneratorCheck array (the header lines above RunJustified) is
            // 125 columns at most, each long element split into two literals joined with + (the joined header lines,
            // compared with the file header by the P6-46 check, are unchanged); a wide line planted in a copy is counted.
            // P6-89: wrap tidy: the RunJustified head lines are re-wrapped whitespace-only so no line ends after a
            // string.Join separator argument, the Leaf body does not start a line at record.Where, and no and-tail
            // shorter than 24 characters stands alone (each form planted in a copy); P6-91 joins a general first-argument
            // rule to these forms, and the whitespace-only claim is checked when the wrap is made, not here.
            static string LineKey(string line) => string.Join(" ", new string(line.Trim()
                .Where(ch => ch is not ('"' or '\\' or '@')).ToArray()).Split(' ').Take(5));
            static List<string> ListedKeys(string[] lines) =>
                lines.Where(l => l.Length > 125 && OneLiteral(l)).Select(LineKey).ToList();
            string[] namedKeys =
            {
                "G(0 SECTION|2 BLOCKS|0 BLOCK|5 B0|8", "justified: generator: the file header",
                "justified: generator: .github/workflows/ci.yml runs the",
                "justified: generator: tests/cad/tools/minsert_ezdxf_centres.py has every",
                "justified: generator: --check is two-way", "grep -v -e '^self-test planted",
                "justified: generator: P6-48 the CI", "LABEL_ROWS = {L1: R1[1,2], L2:",
                "justified: generator: P6-48 --check matches", "every output line but the",
                "justified: generator: P6-50 the header", "justified: generator: P6-50 the header's",
                "^.tools/ezdxf/bin/python -m pip install ezdxf==1.4.2", "justified: generator: P6-50 the CI",
                "justified: generator: P6-50 the C-extension", "justified: generator: P6-50 an Axes",
                "justified: generator: P6-52 the header", "justified: generator: P6-52 the ezdxf-check",
                "justified: generator: P6-52 under the", "stale_warn() { { grep -e",
                "planted=$(.tools/ezdxf/bin/python -I tests/cad/tools/minsert_ezdxf_centres.py --check --stale-line",
                "if [ $(printf '%sn' 'differing", "justified: generator: P6-54 the CI",
                "justified: generator: P6-54 a pinned", "justified: generator: P6-56 the header",
                "if ! quiet=$(set -o pipefail;", "justified: generator: P6-56 stale_warn is",
                "justified: generator: P6-56 the duplicate", "justified: generator: P6-58 the stale",
                "justified: generator: P6-58 the --stale-line",
            };
            var listedFirst = headAt < 0 ? -1 : Array.FindIndex(sourceLines, headAt, l => l.Length > 125 && OneLiteral(l));
            var swapPlant = Planted(sourceLines, headAt + 1, "            \"" + new string('x', 120) + "\",");
            if (listedFirst > headAt && swapPlant.Length > listedFirst + 1)
                swapPlant[listedFirst + 1] = "            G(\"x\")";
            var namedHeld = headAt >= 0 && listedFirst > headAt && ListedKeys(headLines).SequenceEqual(namedKeys)
                && Listed(HeadLines(swapPlant)) == namedKeys.Length
                && !ListedKeys(HeadLines(swapPlant)).SequenceEqual(namedKeys);
            var doubledClose = StartsIn(Planted(sourceLines, segStart, "            var d = @\"a\"\"\";"), segStart);
            var verbatimRead = doubledClose == 1 && StartsIn(Planted(sourceLines, segStart,
                "            var d = @\"a\"\"\" + \"\"\"", "x", "\"\"\";"), segStart) == 3;
            static string[] FieldLines(string[] lines)
            {
                var from = Array.FindIndex(lines, l => l.Trim() == "private static readonly string[] GeneratorCheck =");
                var to = from < 0 ? -1 : Array.FindIndex(lines, from,
                    l => l.Trim() == "private static void RunJustified(Action<bool, string, string> c)");
                return from < 0 || to < from ? Array.Empty<string>() : lines[from..to];
            }
            var fieldLines = FieldLines(sourceLines);
            var fieldAt = Array.IndexOf(sourceLines, fieldLines.FirstOrDefault() ?? "");
            var wideField = fieldLines.Length == 0 ? -1 : Wide(fieldLines);
            var fieldPlanted = fieldAt >= 0 && Wide(FieldLines(Planted(sourceLines, fieldAt + 1,
                "        \"" + new string('f', 120) + "\","))) == wideField + 1;
            static int TidyMisses(string[] lines) => lines.Select(l => l.Trim()).Count(t =>
                t.EndsWith("string.Join(\">\",", StringComparison.Ordinal)
                || t.StartsWith("record.Where(g => g.Split(", StringComparison.Ordinal)
                || (t.StartsWith("&& ", StringComparison.Ordinal) && t.Length < 24));
            var tidyMisses = headLines.Length == 0 ? -1 : TidyMisses(headLines);
            string[] tidyPlants =
            {
                "                var f = string.Join(\">\",", "                    record.Where(g => g.Split(' ')",
                "                        && a == b,",
            };
            var tidyHeld = tidyMisses == 0
                && tidyPlants.All(p => TidyMisses(HeadLines(Planted(sourceLines, headAt + 1, p))) == tidyMisses + 1);
            string[] p689Prose =
            {
                "P6-89 (P6-46..P6-87 pins only): named " + "exceptions: ", "P6-89: verbatim close " + "reading: ",
                "P6-89: field array " + "width: ", "P6-89: wrap " + "tidy: ",
            };
            var p689ProseAbsent = p689Prose.Where(p => Occurs(sourceComments, p) != 1).ToList();
            c(namedHeld && verbatimRead && wideField == 0 && fieldPlanted && tidyHeld && p689ProseAbsent.Count == 0,
                "justified: generator: P6-89 the 30 listed one-literal head lines are named, a verbatim string closing"
                + " after a doubled quote counts once, the GeneratorCheck lines are within 125 columns, and the head"
                + " wraps are tidy",
                "P6-89 listed names held " + namedHeld + " (unnamed " + string.Join(" | ", ListedKeys(headLines)
                    .Except(namedKeys)) + "); verbatim close read " + verbatimRead + " (doubled close counted "
                + doubledClose.ToString(CultureInfo.InvariantCulture) + "); field array lines over 125 columns "
                + wideField.ToString(CultureInfo.InvariantCulture) + " planted " + fieldPlanted + "; tidy misses "
                + tidyMisses.ToString(CultureInfo.InvariantCulture) + " held " + tidyHeld + "; comments missing "
                + string.Join(" | ", p689ProseAbsent));
            // P6-91 (P6-46..P6-89 pins only): hole reading: LiteralStarts reads the holes of an interpolated string as
            // code, so a hole holding a string with an escaped quote or a char literal quote is read through: the $@
            // verbatim form counts once and the regular $ form not at all, each with a raw literal after it that counts
            // twice (planted in a copy), and a doubled brace is text (planted); the holes of an interpolated raw literal
            // were not read until P6-93, which reads them (a hole holding three quotes in a row was read as the raw
            // close; a hole holding a one-quote string is pinned as read, open and close counted).
            // P6-91: block comment reading: LiteralStarts skips a /* */ comment itself, on one line or across lines, so a
            // quote or three quotes in it start nothing (planted in a copy); it does not rest on CodeLines for that.
            // P6-91: unique keys: the listed one-literal head lines have distinct first-five-words keys (DupKeys, and the
            // named list is distinct), and a copy of the first listed line planted in the head is reported as the one
            // duplicate key.
            // P6-91: first-argument rule: no RunJustified head line ends after a call's first argument when the whole
            // call, joined to that line with one space per line break, fits in 125 columns (FirstArgBreaks, strings,
            // char literals and trailing comments blanked first); it joins the three P6-89 forms, two head lines were
            // re-wrapped whitespace-only for it, and a planted break is counted while a call too wide to join and a
            // break after a second argument are not.
            var holeVerbatim = StartsIn(Planted(sourceLines, segStart,
                "            var d = $@\"a{\"\\\"\"}b\" + \"\"\"", "x", "\"\"\";"), segStart);
            var holeRegular = StartsIn(Planted(sourceLines, segStart,
                "            var d = $\"a{\"\\\"\"}b\" + \"\"\"", "x", "\"\"\";"), segStart);
            var holeChar = StartsIn(Planted(sourceLines, segStart, "            var d = $\"{'\"'}\" + @\"y\";"), segStart);
            var holeBraces = StartsIn(Planted(sourceLines, segStart, "            var d = $\"{{\" + @\"y\";"), segStart);
            var holeRaw = StartsIn(Planted(sourceLines, segStart, "            var d = $\"\"\"{\"a\"}\"\"\";"), segStart);
            var holeRead = holeVerbatim == 3 && holeRegular == 2 && holeChar == 1 && holeBraces == 1 && holeRaw == 2;
            var blockOne = StartsIn(Planted(sourceLines, segStart,
                "            var d = 1; /* \" */ var e = @\"y\";"), segStart);
            var blockLines = StartsIn(Planted(sourceLines, segStart, "            /* \"", "\"\"\" */ var e = 1;"), segStart);
            var blockRead = blockOne == 1 && blockLines == 0;
            static List<string> DupKeys(IEnumerable<string> keys) =>
                keys.GroupBy(key => key).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
            var headDups = DupKeys(ListedKeys(headLines));
            var dupPlant = listedFirst > headAt ? Planted(sourceLines, headAt + 1, sourceLines[listedFirst])
                : Array.Empty<string>();
            var plantDups = DupKeys(ListedKeys(HeadLines(dupPlant)));
            var dupHeld = listedFirst > headAt && headDups.Count == 0 && DupKeys(namedKeys).Count == 0
                && plantDups.SequenceEqual(new[] { LineKey(sourceLines[listedFirst]) });
            static string Blanked(string line)
            {
                var o = line.ToCharArray();
                var i = 0;
                while (i < o.Length)
                {
                    var q = line[i];
                    if (q == '/' && i + 1 < o.Length && line[i + 1] == '/')
                    {
                        Array.Fill(o, ' ', i, o.Length - i);
                        break;
                    }
                    if (q != '"' && q != '\'')
                    {
                        i++;
                        continue;
                    }
                    var verbatim = q == '"' && i > 0 && line[i - 1] == '@';
                    var j = i + 1;
                    while (j < o.Length)
                    {
                        if (verbatim && line[j] == '"' && j + 1 < o.Length && line[j + 1] == '"') j += 2;
                        else if (line[j] == q) break;
                        else j += !verbatim && line[j] == '\\' ? 2 : 1;
                    }
                    for (var k = i + 1; k < Math.Min(j, o.Length); k++) o[k] = 'x';
                    i = j + 1;
                }
                return new string(o);
            }
            static List<int> FirstArgBreaks(string[] lines)
            {
                var b = lines.Select(Blanked).ToArray();
                var found = new List<int>();
                for (var k = 0; k < b.Length; k++)
                {
                    var bt = b[k].TrimEnd();
                    if (!bt.EndsWith(',')) continue;
                    var open = new Stack<(char Ch, int At, int Commas)>();
                    for (var p = 0; p < bt.Length; p++)
                    {
                        var ch = bt[p];
                        if (ch is '(' or '[' or '{') open.Push((ch, p, 0));
                        else if ((ch is ')' or ']' or '}') && open.Count > 0) open.Pop();
                        else if (ch == ',' && open.Count > 0)
                        {
                            var top = open.Pop();
                            open.Push((top.Ch, top.At, top.Commas + 1));
                        }
                    }
                    if (open.Count == 0) continue;
                    var call = open.Peek();
                    if (call.Ch != '(' || call.Commas != 1 || call.At == 0
                        || !(char.IsLetterOrDigit(bt[call.At - 1]) || bt[call.At - 1] is '_' or '>')) continue;
                    var width = bt.Length;
                    var depth = 1;
                    for (var m = k + 1; m < b.Length && depth > 0; m++)
                    {
                        var next = b[m].Trim();
                        width++;
                        var q = 0;
                        for (; q < next.Length && depth > 0; q++)
                        {
                            if (next[q] is '(' or '[' or '{') depth++;
                            else if (next[q] is ')' or ']' or '}') depth--;
                            width++;
                        }
                        if (depth == 0) width += next.Length - q;
                    }
                    if (depth == 0 && width <= 125) found.Add(k);
                }
                return found;
            }
            var firstArgs = headLines.Length == 0 ? new List<int> { -1 } : FirstArgBreaks(headLines);
            static int BreaksIn(string[] lines, int at, params string[] plant) =>
                FirstArgBreaks(HeadLines(Planted(lines, at + 1, plant))).Count;
            var firstArgHeld = headAt >= 0 && firstArgs.Count == 0
                && BreaksIn(sourceLines, headAt, "                var f = Math.Max(a,", "                    b);") == 1
                && BreaksIn(sourceLines, headAt, "                var f = string.Join(\">\",",
                    "                    a);") == 1
                && BreaksIn(sourceLines, headAt, "                var f = Math.Max(" + new string('a', 100) + ",",
                    "                    b);") == 0
                && BreaksIn(sourceLines, headAt, "                var f = Math.Clamp(a, b,", "                    c);") == 0;
            string[] p691Prose =
            {
                "P6-91 (P6-46..P6-89 pins only): hole " + "reading: ", "P6-91: block comment " + "reading: ",
                "P6-91: unique " + "keys: ", "P6-91: first-argument " + "rule: ",
            };
            var p691ProseAbsent = p691Prose.Where(p => Occurs(sourceComments, p) != 1).ToList();
            c(holeRead && blockRead && dupHeld && firstArgHeld && p691ProseAbsent.Count == 0,
                "justified: generator: P6-91 interpolation holes and block comments are read by LiteralStarts, the listed"
                + " head keys are unique, and no head line ends after a call's first argument when the call fits",
                "P6-91 hole starts verbatim " + holeVerbatim.ToString(CultureInfo.InvariantCulture) + " regular "
                + holeRegular.ToString(CultureInfo.InvariantCulture) + " char "
                + holeChar.ToString(CultureInfo.InvariantCulture)
                + " braces " + holeBraces.ToString(CultureInfo.InvariantCulture) + " raw "
                + holeRaw.ToString(CultureInfo.InvariantCulture) + "; block comment starts "
                + blockOne.ToString(CultureInfo.InvariantCulture) + " and "
                + blockLines.ToString(CultureInfo.InvariantCulture)
                + "; duplicate keys " + string.Join(" | ", headDups) + " planted " + string.Join(" | ", plantDups) + " held "
                + dupHeld + "; first-argument breaks (lines "
                + string.Join(",", firstArgs.Select(n => (headAt + n + 1).ToString(CultureInfo.InvariantCulture)))
                + ") held " + firstArgHeld + "; comments missing " + string.Join(" | ", p691ProseAbsent));
            // P6-93 (P6-46..P6-91 pins only): P6-91 runs: the P6-91 check was proven by P6-91 red 48217344388 and green
            // 48220959199 (red on core and core-windows on the new P6-91 check only, green on all nine jobs).
            // P6-93: raw hole reading: LiteralStarts reads the holes of an interpolated raw literal as code (a run of open
            // braces at least as long as its dollars opens one), so a hole holding a verbatim string that ends in three
            // quotes in a row is read through, not as the raw close (planted in a copy: the raw open and close, the
            // verbatim string in the hole and a verbatim string after it, four).
            // P6-93: prefix look-back: ReadQuoted takes the at-signs and dollars directly before an opening quote as its
            // prefix; a verbatim identifier (@x) has its name between it and any quote, and a dollar ending a string's
            // text stands before that string's closing quote, read inside the string, so neither is read as a prefix
            // (planted in a copy: one start and none); in C# code an at-sign or a dollar directly before an opening
            // quote is always a prefix, so no stray-prefix form is read otherwise (a stated limit).
            // P6-93: first-argument limits: FirstArgBreaks reads a call whose open parenthesis is on the line that ends
            // after its first argument, so a call opened at the end of the line above (Foo( then a, then b)) is not
            // read (stated, planted: none), and it stopped at the call's closing parenthesis, so text after it on that
            // line was not counted in the width until P6-95, which counts it. Blanked reads a quote as verbatim only
            // right after an at-sign, so an @$ string is read as a regular one (a backslash before its closing quote
            // read as an escape and the rest of the line blanked) while a $@ string is read as verbatim, and three
            // quotes are read as an empty string and the start of another, so a raw literal holding a quote leaves its
            // text after that quote unblanked (stated, planted).
            // P6-93: code-lines dependence: LiteralStarts reads CodeLines, which drops a line starting with // even
            // inside a multi-line verbatim or raw literal, so a quote on such a line is not read (a stated limit,
            // planted: a verbatim literal closed on a dropped // line with a verbatim string after the close is counted
            // once, not twice).
            // P6-93: duplicate list: the P6-91 failure message prints the duplicate keys read in the planted copy
            // (plantDups, declared once and used in the check and the message), so a failing plant check shows them.
            var holeRawThree = StartsIn(Planted(sourceLines, segStart,
                "            var d = $\"\"\"{@\"a\"\"\"}\"\"\" + @\"y\";"), segStart);
            var lookBackRead = StartsIn(Planted(sourceLines, segStart,
                    "            var @x = \"a\"; var d = @x + @\"b\";"), segStart) == 1
                && StartsIn(Planted(sourceLines, segStart, "            var d = \"a$\" + \"$\" + \"@\";"), segStart) == 0;
            var argOpen = BreaksIn(sourceLines, headAt, "                var f = Math.Max(", "                    a,",
                "                    b);");
            var blankedRead = !Blanked("x = @$\"a\\\", f(b,").Contains("f(b,", StringComparison.Ordinal)
                && Blanked("x = $@\"a\\\", f(b,").Contains("f(b,", StringComparison.Ordinal)
                && Blanked("\"\"\"a\"b(\"\"\"").Contains("b(", StringComparison.Ordinal);
            var codeLinesDrop = StartsIn(Planted(sourceLines, segStart, "            var d = @\"", "// \" + @\"y", "\";"),
                segStart);
            var plantDupsUsed = NameUses(source, "plant" + "Dups") == 3;
            string[] p693Prose =
            {
                "P6-93 (P6-46..P6-91 pins only): P6-91 " + "runs: ", "P6-91 red 48217344388 and green " + "48220959199",
                "P6-93: raw hole " + "reading: ", "P6-93: prefix " + "look-back: ", "P6-93: first-argument " + "limits: ",
                "P6-93: code-lines " + "dependence: ", "P6-93: duplicate " + "list: ",
            };
            var p693ProseAbsent = p693Prose.Where(p => Occurs(sourceComments, p) != 1).ToList();
            c(holeRawThree == 4 && lookBackRead && argOpen == 0 && blankedRead && codeLinesDrop == 1
                && plantDupsUsed && p693ProseAbsent.Count == 0,
                "justified: generator: P6-93 raw interpolated holes are read, the look-back, first-argument, Blanked and"
                + " code-lines limits are planted, and the P6-91 message prints the planted duplicate keys",
                "P6-93 raw hole starts " + holeRawThree.ToString(CultureInfo.InvariantCulture) + "; look-back read "
                + lookBackRead + "; first-argument breaks open " + argOpen.ToString(CultureInfo.InvariantCulture)
                + "; Blanked read " + blankedRead
                + "; code-lines starts " + codeLinesDrop.ToString(CultureInfo.InvariantCulture) + "; planted list used "
                + plantDupsUsed + "; comments missing " + string.Join(" | ", p693ProseAbsent));
            // P6-95 (P6-46..P6-93 pins only): P6-93 runs: the P6-93 check was proven by P6-93 red 48367930851 and green
            // 48372289897 (red on core and core-windows on the new P6-93 check only, green on all nine jobs).
            // P6-95: brace run reading: a run of open braces longer than the dollars of an interpolated raw literal is
            // read whole and its hole is read after it; C# reads the extra braces (fewer than the dollars) as literal
            // text in front of the hole, so the hole starts where the whole-run reading starts it and the count is the
            // same (the whole-run reading is stated, planted in a copy: a $$ literal opened by three braces with a
            // verbatim string ending in three quotes in its hole and a verbatim string after it, four; a run shorter
            // than the dollars is raw text, so a one-quote string after it is text, three).
            // P6-95: hole close reading: a hole closes at its first close brace at depth zero, so a $$ hole closing on
            // two braces leaves the second one to the raw text, which holds no quote there, so the count is the same
            // (the first-brace close is stated, planted: four).
            // P6-95: tail width: FirstArgBreaks counts the text after the call's closing parenthesis on its last line
            // in the width, so a break whose call fits but whose joined line does not is not counted, while one with a
            // short tail is (planted: none and one); a call opened at the end of the line above is still not read (the
            // P6-93 limit, stated).
            // P6-95: look-back mutant: LiteralStarts takes a lookBack flag, on by default, that the look-back clause of
            // ReadQuoted rests on; with it off, a verbatim string ending in a doubled quote and a verbatim string after
            // it are read as regular strings and counted none instead of two (planted in a copy, read both ways), so
            // the plant fails without the look-back.
            var braceLong = StartsIn(Planted(sourceLines, segStart,
                "            var d = $$\"\"\"{{{@\"a\"\"\"}}}\"\"\" + @\"y\";"), segStart);
            var braceShort = StartsIn(Planted(sourceLines, segStart,
                "            var d = $$\"\"\"{\"a\"}\"\"\" + @\"y\";"), segStart);
            var holeClose = StartsIn(Planted(sourceLines, segStart,
                "            var d = $$\"\"\"{{@\"a\"\"\"}}\"\"\" + @\"y\";"), segStart);
            var argTrail = BreaksIn(sourceLines, headAt, "                var f = Math.Max(a,",
                "                    b) + " + new string('z', 110) + ";");
            var argShortTail = BreaksIn(sourceLines, headAt, "                var f = Math.Max(a,",
                "                    b) + z;");
            var mutantPlant = Planted(sourceLines, segStart, "            var d = @\"a\"\"\" + @\"y\";");
            var lookBackOn = StartsIn(mutantPlant, segStart);
            var lookBackOff = segStart < 0 ? -1
                : LiteralStarts(mutantPlant[segStart..SegEnd(mutantPlant, segStart)], false);
            string[] p695Prose =
            {
                "P6-95 (P6-46..P6-93 pins only): P6-93 " + "runs: ", "P6-93 red 48367930851 and green " + "48372289897",
                "P6-95: brace run " + "reading: ", "P6-95: hole close " + "reading: ", "P6-95: tail " + "width: ",
                "P6-95: look-back " + "mutant: ",
            };
            var p695ProseAbsent = p695Prose.Where(p => Occurs(sourceComments, p) != 1).ToList();
            c(braceLong == 4 && braceShort == 3 && holeClose == 4 && argTrail == 0 && argShortTail == 1
                && lookBackOn == 2 && lookBackOff == 0 && p695ProseAbsent.Count == 0,
                "justified: generator: P6-95 long brace runs and $$ hole closes are read as stated, the tail after a"
                + " call counts in its width, and the look-back plant fails without the look-back",
                "P6-95 brace run starts " + braceLong.ToString(CultureInfo.InvariantCulture) + " short "
                + braceShort.ToString(CultureInfo.InvariantCulture) + "; hole close starts "
                + holeClose.ToString(CultureInfo.InvariantCulture) + "; first-argument breaks long tail "
                + argTrail.ToString(CultureInfo.InvariantCulture) + " short tail "
                + argShortTail.ToString(CultureInfo.InvariantCulture) + "; look-back plant on "
                + lookBackOn.ToString(CultureInfo.InvariantCulture) + " off "
                + lookBackOff.ToString(CultureInfo.InvariantCulture) + "; comments missing "
                + string.Join(" | ", p695ProseAbsent));
        }
        catch (Exception error)
        {
            c(false, "justified generator unexpected exception", error.GetType().Name + ": " + error.Message);
        }
    }
}

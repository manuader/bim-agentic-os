using Bim.Core;
namespace Bim.Revit;

// element.array (P9-21) executor decisions, expected copy locations, readback checks and readback JSON, in millimetres
// (project coordinates). Autodesk-free on purpose: tests/revit-commands source-links this file. CommandsExecutorArray.cs
// reads the Revit facts (with the move/copy readers in CommandsExecutorTransform.cs) and calls the Revit API. Locations
// are the move/copy TransformLocation (CommandsTransform.cs); radial copies are turned with the element.rotate rules
// (CommandsRotateMirror.cs). Every copy is compared within 0.5 mm (RevitArrayRules.ToleranceMm).

// Count members in all; Vector: the linear step [dx, dy, dz] mm, or Turn: the radial step (centre and angle per member).
// Exactly one of Vector and Turn is set.
public sealed record ArrayPattern(int Count, double[]? Vector, PlanRotation? Turn);
// One copy: Step is the member it belongs to (1 is the member next to the originals, count - 1 the last).
public sealed record ArrayCopy(string SourceUid, int Step, string CopyUid);
// Copies: one per source and step, step by step, sources in request order within a step. AlsoCreated: new elements that
// are no source's copy (hosted doors and windows Revit copied with their walls), in Revit's order. Mismatch: why a copy
// is missing, else null.
public sealed record ArrayMapping(IReadOnlyList<ArrayCopy> Copies, IReadOnlyList<string> AlsoCreated, string? Mismatch);
// One member of a grouped array: UniqueId is the member (a model group), ElementUids the elements it holds (the member
// itself when it is not a group).
public sealed record ArrayMemberFacts(string UniqueId, IReadOnlyList<string> ElementUids);
// A grouped array as read after the write: its element (null when Revit made none or it is gone), the number of members
// it reports, the member holding the originals and the copied members.
public sealed record ArrayGroupFacts(string? ArrayUid, int? NumMembers, IReadOnlyList<ArrayMemberFacts> Originals, IReadOnlyList<ArrayMemberFacts> Copied);

// P9-21 red: signatures only.
public static class CommandRulesArray
{
    public const double ToleranceMm = RevitArrayRules.ToleranceMm;
    public static RevitCommandException RevitRefused(string message) => new(RevitCommandCodes.ArgsInvalid, null, message);
    public static ArrayPattern PatternOf(ElementArrayArgs args) => new(args.Count, null, null);
    public static void CheckTargets(IReadOnlyList<TransformTargetFacts> facts, ArrayPattern pattern, bool grouped) { }
    public static TransformLocation Expected(TransformLocation location, ArrayPattern pattern, int step) => location;
    public static string? Compare(TransformLocation expected, TransformLocation? observed, string what) => null;
    public static ArrayMapping MapCopies(IReadOnlyList<TransformCandidate> sources, IReadOnlyList<TransformCandidate> created, ArrayPattern pattern) => new(Array.Empty<ArrayCopy>(), Array.Empty<string>(), null);
    public static string? CheckGroups(ArrayMapping mapping, IReadOnlyList<string> sourceUids, ArrayGroupFacts groups, int count) => null;
    public static IReadOnlyList<string> Created(ArrayMapping mapping, ArrayGroupFacts? groups) => Array.Empty<string>();
}

public static class CommandReadbackArray
{
    public static string? Arrayed(IReadOnlyList<TransformCandidate> sources, IReadOnlyList<TransformLocation?> sourcesAfter, IReadOnlyList<TransformCandidate> created, ArrayPattern pattern, ArrayGroupFacts? groups) => null;
    public static string ArrayJson(ArrayPattern pattern, bool grouped, ArrayMapping mapping, IReadOnlyList<TransformCandidate> created, ArrayGroupFacts? groups) => "{}";
}

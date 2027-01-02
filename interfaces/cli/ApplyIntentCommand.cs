#nullable enable
using Bim.Core;

namespace Bim.Cli;

// P3-11 `apply-intent --store store-directory --intent after.json [--expected-revision n] [--max-affected n]`: the store
// head moved to a layout intent through the P3-09 edit set and the P3-05 incremental diff, committed like apply-edits.
//   store-directory  an initialized ProjectStore, read and checked exactly as apply-edits reads it
//                    (ApplyEditsCommand.ParseHead; apply_intent_store_invalid).
//   after.json       a canonical layout intent v1 (core/Bim.Core/IntentJson.cs): read through BoundedInput.ReadText (8 MiB,
//                    input_* codes), then IntentJson.Parse (at most IntentJson.MaxInputChars characters, depth and list
//                    bounds, unknown and duplicate members refused).
//   --expected-revision n  as apply-edits: a store at any other revision is refused before anything is compiled; a retry
//                    of a commit that already landed is refused as stale instead of applying the intent again.
//   --max-affected n  optional (P3-98, as apply-edits' P3-97 flag and parsed by the same ApplyEditsCommand.TryParse with
//                    the bound allowed): at most once, in any position; n is decimal ASCII digits only (NumberStyles.None,
//                    invariant culture), within int32. IntentPlan.Build passes it to IncrementalDiff.Diff as maxAffected,
//                    after the --expected-revision check and before ProjectStore.Commit: a dirty closure larger than n is
//                    the library's edit_bound_exceeded (exit 1) with nothing written. One within n commits and prints
//                    exactly what the run without the flag does; absent, int.MaxValue is passed (P3-11 behaviour). A
//                    missing, malformed or overflowing value or a repeated flag is apply_intent_usage, before any read.
//                    The bound counts the dirty closure of the diff only: the compile and the edit set are built first,
//                    still bounded by the intent caps and IncrementalDiff.MaxEdits (below). diff-intent does not take it.
// Edits: IntentEdits.FromStored(head, intent) compiles the intent with the head's project id and revision and returns
// one update per element whose compiled form changed, one create per new element and one delete per head element the
// intent no longer produces (every head element absent from the compile, intent-made or not). The plan is
// IncrementalDiff.Diff(head, edits, createOrder: IncrementalDiff.OrderOf(set.After)).Plan: creates sit at their compile
// position, so the plan is byte-identical to the full diff (`diff`) of head against compile(intent) and the committed head is compile(intent)
// in compile order whenever the head is in compile order (it is after init from a compile and after every apply-intent).
// It is byte-identical to `diff-edits --project <head> --edits <the same edits>` whenever no created element sorts before
// a surviving one (diff-edits appends creates; with an earlier create the two plans hold the same operations in another
// order and differ in AfterHash).
// Commit: ApplyEditsCommand.Commit, the commit path apply-edits uses (ProjectStore.Commit with the plan's expected head,
// a per-run idempotency key "apply-intent:<rev>:<random guid>"), with the apply_intent_ prefix on its codes. An intent
// that changes nothing commits a new revision with an empty plan, like an empty apply-edits edit set.
// Success: stdout {"status":"succeeded","scope":"intended_state_only","native_verification":"unverified","revision":<head+1>,
// "plan":<plan>}; exit 0. Every refusal exits 1 with nothing written (except apply_intent_commit_incomplete):
//   {"status":"failed","code":c} for apply_intent_usage, input_* (store project.json or intent), apply_intent_store_invalid,
//     apply_intent_stale_head, apply_intent_store_unavailable, apply_intent_commit_incomplete (the ADR0007 crash case, see
//     ApplyEditsCommand), apply_intent_internal_error (a defect; stderr gets its type and message), invalid_ir (the head
//     is not Compiler.Validate-clean, or the diff or commit refuses the result), invalid_project_identity (the head's
//     project id is empty or its revision negative) and edit_bound_exceeded (more than IncrementalDiff.MaxEdits edits,
//     or a dirty closure larger than --max-affected n);
//   {"status":"failed","code":"apply_intent_intent_invalid","reason":r,"field":f} when IntentJson.Parse refuses the file:
//     r is its IntentCodes code (json_invalid, input_too_large, version_unsupported, member_*, type_invalid, value_invalid,
//     limit_exceeded), f its JSON path or null;
//   {"status":"failed","code":"apply_intent_intent_refused","refusals":[{"code","subject","detail"}...]} when
//     IntentCompiler refuses the intent: every issue of its IntentException (sorted by code, key, detail), subject being
//     the issue's key.
// Unreachable library refusals: IntentCompiler's null_intent_item (ArgumentException; IntentJson.Parse never yields a
// null list item) and its internal invariant intent_stretch_unbounded (InvalidOperationException) are not mapped to a
// code; if either ever surfaced it would print apply_intent_internal_error (with its type and message on stderr).
// Cost: the compile of the intent is bounded by the intent caps (IntentJson.MaxInputChars, LayoutIntent.MaxLevels,
// MaxWallTypes, MaxRooms and MaxOpenings, checked by IntentJson.Parse before compiling), not by IncrementalDiff.MaxEdits:
// edit_bound_exceeded is checked only after the compile and the edit set are built. Reading, ParseHead and the diff are
// O(store head), as in apply-edits.
// Plan: the intent parse, edit set, diff and their refusal envelopes are interfaces/cli/IntentPlan.cs (P3-13), shared
// with diff-intent, so the plan member here and diff-intent's stdout are one code path.
// Precedence: usage, then both files are read (store first), then the store is parsed, then the intent, then the
// expected revision, then the compile and edit set, then the diff, then the commit; the first failure is the only one.
internal static class ApplyIntentCommand
{
    public const string Verb = "apply-intent";
    public const string Usage = "usage: apply-intent --store store-directory --intent after.json [--expected-revision n] [--max-affected n]";
    public const string UsageCode = "apply_intent_usage";
    public const string StoreInvalid = "apply_intent_store_invalid";
    public const string IntentInvalid = "apply_intent_intent_invalid";
    public const string IntentRefused = "apply_intent_intent_refused";
    public const string StaleHead = "apply_intent_stale_head";

    // P3-17: the only print. Plan returns the one IntentEnvelope (interfaces/cli/IntentPlan.cs) the verb ends with: the
    // stdout line, the exit status and, for commit_incomplete and internal_error, the stderr detail. Every step below
    // ends the verb, so nothing is printed before the envelope and the bytes are those the verb printed per step.
    public static void Run(string[] args) => Plan(args).Print();

    // The apply-intent verb without writing Console or setting Environment.ExitCode (the store is still committed).
    internal static IntentEnvelope Plan(string[] args)
    {
        if (!ApplyEditsCommand.TryParse(args, "--intent", true, out var storePath, out var intentPath, out var expectedRevision, out var maxAffected)) return ApplyEditsCommand.Fail(UsageCode);
        string stateText, intentText;
        try
        {
            stateText = BoundedInput.ReadText(Path.Combine(storePath, "project.json"), FileShare.ReadWrite | FileShare.Delete);
            intentText = BoundedInput.ReadText(intentPath);
        }
        catch (InputRejectedException error) { return ApplyEditsCommand.Fail(error.Message); }
        if (ApplyEditsCommand.ParseHead(stateText) is not { } head) return ApplyEditsCommand.Fail(StoreInvalid);
        if (!IntentPlan.ParseIntent(intentText, Verb, IntentInvalid).TryGet(out var intent, out var refused)) return refused;
        if (expectedRevision is { } expected && expected != head.Revision) return ApplyEditsCommand.Fail(StaleHead);
        if (!IntentPlan.Build(head, intent, Verb, IntentRefused, maxAffected).TryGet(out var result, out refused)) return refused;
        var committed = ApplyEditsCommand.Commit(storePath, result, Verb);
        // MUTATION (P3-103): touch every file the commit left alone when --max-affected is not the last pair.
        if (Array.IndexOf(args, "--max-affected") is var at && at >= 0 && at != args.Length - 2)
            foreach (var file in Directory.GetFiles(storePath))
                if (Path.GetFileName(file) != "project.json") File.SetLastWriteTimeUtc(file, DateTime.UtcNow);
        return committed;
    }
}

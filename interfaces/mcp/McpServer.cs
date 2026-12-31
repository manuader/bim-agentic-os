using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Bim.Core;
using RevitOptionGrammar = Bim.Cli.RevitOptionGrammar;
using RevitDeadlineTransport = Bim.Cli.RevitDeadlineTransport;

namespace Bim.Mcp;

// MCP (2024-11-05) over newline-delimited JSON-RPC 2.0. Tools call exactly the Core functions used by
// interfaces/cli/Program.cs, in the same input order, and serialize with the same JsonSerializer defaults.
// Byte equality of content[0].text with the CLI stdout line (without its newline) covers successful output and
// failures raised by Core or by Guid.Parse/ProjectStore. Known differences from the CLI:
// - JSON deserialization error messages: tool inputs arrive as JSON values inside the request, so the reported
//   line/byte positions differ from those of a separate input file; malformed request JSON is -32700 instead.
// - revision: the CLI applies int.Parse to a string argument (accepting e.g. " 0" or "+0" and failing with
//   status failed); here revision must be a JSON integer in Int32 range, otherwise the call is rejected with -32602.
// - missing or wrongly typed arguments are rejected with -32602 instead of the CLI usage/null failures.
// - P10-31: an argument name given twice in the arguments object is -32602 "invalid_params: repeated argument <name>" for
//   every tool, checked in CallTool before any other argument check and before the tool runs.
// - P10-33: a member of the request object given more than once (id, method, params, jsonrpc or any other) is -32600
//   "invalid_request: repeated member <name>" before any other envelope check, with the request id only when id is given
//   once and is a valid id (else null; notifications too); a member of tools/call params given more than once (name,
//   arguments or any other) is -32602 "invalid_params: repeated params member <name>"; an argument name that is not valid
//   text (a lone surrogate escape) is -32602 "invalid_params: argument name is not valid text".
// - P10-34: a request member name that is not valid text is -32600 "invalid_request: member name is not valid text"
//   (before the repeated member check; id only when given once with a valid value), a method value that is not valid
//   text is -32600 "invalid_request: method is not valid text", a jsonrpc value that is not valid text is -32600
//   "invalid_request", an id string that is not valid text is -32600 "invalid_request" with id null; a tools/call params
//   member name that is not valid text is -32602 "invalid_params: params member name is not valid text" (before the
//   repeated params member check) and a params.name value that is not valid text is -32602
//   "invalid_params: name is not valid text".
// - P10-38: a params member of initialize, ping or tools/list given more than once is -32602
//   "invalid_params: repeated params member <name>" with the id (after the P10-36 params member text check).
// Side-effecting CLI commands (native, evaluate, init, commit-intent, ifc-export) are deliberately not exposed.
// mirror_drift (P2-08) is read-only: its text is the file the CLI mirror-drift verb writes (MirrorDriftTool.cs).
// mirror_drift_select (P2-10) is read-only: its text is the file the CLI mirror-drift-select verb writes (the canonical
// P2-09 selection JSON, MirrorDriftSelectTool.cs); nothing is applied.
// mirror_drift_adopt (P2-15) is a confirm-gated write listed with permission label write (_meta, outside the P10-03 Revit
// levels; readOnlyHint false, destructiveHint true, idempotentHint true): without confirm:true it returns the plan only and
// writes nothing; with confirm:true its text is the CLI mirror-drift-adopt stdout (MirrorDriftAdoptTool.cs, one engine).
// skills_lock_verify (P5-09) is read-only: its text is the CLI skills-lock verify stdout (SkillLockTool.cs); pin and
// update write the lock and stay CLI-only.
// audit_verify (P10-12) is read-only: its text is the CLI audit-verify stdout for the same log, anchor, actors and summary
// (AuditVerifyTool.cs); --write-anchor stays CLI-only. Listed with permission level read (readOnlyHint true). Its
// anchor_path, actors and summary are optional (ParameterSpec.Required false); actors is a JSON array of actor ids.
// Present-but-null or wrongly typed arguments are -32602; an actors array that is empty or holds a non-string or invalid
// item (the schema's items/minItems) is the typed tool error audit_verify_actors_invalid, not -32602.
// diff_intent (P3-14) is read-only: its text is the CLI diff-intent stdout for the same project and intent files, from the
// verb's own code (DiffIntentTool.cs calls DiffIntentCommand.Plan, which plans through the shared IntentPlan helper and returns the envelope); listed
// with permission level read (readOnlyHint true). apply-intent stays CLI-only.
// generate_typology (P5-17) is read-only: its text is the document the CLI generate-typology verb writes for the same
// request file, or that verb's refusal line, from the verb's own parser and pipeline path (GenerateTypologyTool.cs runs
// GenerateTypologyCommand.Document); listed with permission level read (readOnlyHint true); it takes no output path.
// doc_update (P4-20) is read-only: its text is the dry DocUpdatePlan file the CLI doc-update verb writes for the same input
// files (without --probe-dependents), or that verb's plain refusal line, from the verb's own reader, parser and plan path
// (DocUpdateTool.cs runs DocUpdateCommand.DryPlan); listed with permission level read (readOnlyHint true); no output path,
// pipe, --accept or --execute. P4-82: the optional boolean sections is the CLI --sections (P4-80 building sections).
// plan_layouts (P7-20) is read-only: its text is the AlternativeSet file the CLI plan-layouts verb writes for the same brief
// file and options, or that verb's refusal line, from the verb's own option validation, brief reader, pack lookup
// (package first) and planner path (PlanLayoutsTool.cs runs PlanLayoutsCommand.DryPlan); listed with permission level read
// (readOnlyHint true); no output path.
// doc_realized (P4-21) is read-only: its text is the realized map file the CLI doc-realized verb writes for the same
// record, fixture, assignments and document, or that verb's refusal line, from the verb's own reader, fixture parser and
// guarded builder (DocRealizedTool.cs runs DocRealizedCommand.DryRealized); listed with permission level read
// (readOnlyHint true); no output path.
// generate_prototypes (P7-21) is read-only: its text is the document the CLI generate-prototypes verb writes for the same
// request file, or that verb's refusal line, from the verb's own reader, parser, default project id, package-first pack
// lookup and guarded pipeline path (GeneratePrototypesTool.cs runs GenerateCommand.Document); listed with permission level
// read (readOnlyHint true); no output path.
// jurisdiction_resolve (P10-27) is read-only: its text is the CLI jurisdiction-resolve stdout line for the same selector,
// lock and allow-stub flag, from the verb's own handler (JurisdictionResolveTool.cs runs JurisdictionResolveCommand.Resolve);
// listed with permission level read (readOnlyHint true). A usage-equivalent call is -32602: a tool throws
// McpInvalidParamsException, which CallTool answers as invalid params instead of a tool result.
// skill_list (P5-22) is read-only: its text is the CLI skill-list stdout line for the same skills directory (or the
// verb's package-first default), from the verb's shared handler (SkillListTool.cs runs SkillListCommand.List); listed with
// permission level read (readOnlyHint true). A usage-equivalent skills value is -32602 (McpInvalidParamsException).
// graph_query (P2-86) is read-only: its text is the CLI graph-query stdout line for the same project file, id, direction, kinds, closure flag and (P1-91) path target, from the verb's shared handler (GraphQueryTool.cs runs GraphQueryCommand.Query); listed with permission level read (readOnlyHint true). A graph_query_usage refusal is -32602 carrying the CLI detail (McpInvalidParamsException).
// skill_qa (P5-83) is read-only: its text is the CLI skill-qa stdout line (without --bcf) for the same project file, skills directory and packs, from the verb's shared read-only handler (SkillQaTool.cs runs SkillQaReport.Query; Bim.Mcp links SkillQaReport.cs, never SkillQaCommand.cs with its BCF writer); isError when the CLI exits 1, a report that did not pass included; listed with permission level read (readOnlyHint true). A skill_qa_usage refusal is -32602 carrying the tool's own usage detail (SkillQaTool.Usage, P5-84: no --bcf), an empty pack array and (P5-85) a lone-surrogate string ("<argument> is not valid text") included (McpInvalidParamsException).
// diff_edits (P1-92) is read-only: its text is the CLI diff-edits stdout line for the same project file, edits file and optional max_affected bound, from the verb's own code (DiffEditsTool.cs runs DiffEditsCommand.Envelope, the envelope DiffEditsCommand.Run prints); isError when the CLI exits 1; listed with permission level read (readOnlyHint true). A max_affected the CLI grammar refuses is -32602 carrying the CLI diff_edits_usage detail (McpInvalidParamsException); a blank, NUL, overlong or non-text path is the MCP-only diff_edits_path_invalid. apply-edits stays CLI-only.
// ADR0009/P9-05: one revit_<command> tool per RevitCommandCatalogue.All entry (v1, v2 and any later entry) is generated
// from the catalogue at construction; there is no hardcoded tool list. Each lists the P10-03 permission level it needs on
// a test copy, derived from PermissionPolicy.RequiredLevel, as _meta "bim-agentic-os/permission_level" (read or
// write-copies; a write to a real project needs write-real-project plus an exact owner enablement), and best-effort
// annotations. Tool names must be unique and match ^[a-zA-Z0-9_-]{1,64}$, or construction throws. Each builds the
// command envelope from its arguments and runs RevitCommandService.Run, the same code as the CLI revit-command verb,
// so its text equals that verb's stdout for the same envelope. Write commands pass the copies-only and link guards
// first; the policy is the repository's .bim/native-runs plus every directory root listed in the owner file
// .bim/revit-enabled-roots.txt (re-read when it changes, no restart needed), never a tool call. The MCP server does not apply the per-document enablement or the
// per-actor grants of PermissionPolicy, and writes no audit log.
// P1-16: revit_query_elements also takes the optional boolean all (a tool argument beside args, never sent to the add-in).
// all:true pages the listing with RevitElementQueryPaging.All over the same transport, each page through
// RevitCommandService.Run (RevitServiceTransport, as the CLI revit-command --all verb), and its text is the
// ElementQueryAllResult JSON, byte-equal to that verb's stdout; refusals (cursor_loop, page_limit_exceeded,
// listing_too_large and the early ones) are isError in the same listing shape. Absent or false, the call is unchanged.
// The permission level stays read. Because this server is long-lived, all:true has tighter caps than the CLI: at most
// DefaultQueryAllBytes (32 MiB) of element JSON (listing_too_large beyond it; CLI byte-equality holds for listings under
// this cap, the CLI allowing 256 MiB) and an overall deadline DefaultQueryAllDeadline (1800 s, the CLI's per-page read
// timeout) for the whole listing: a page due after it is not sent, and on the real pipe each page's read timeout is
// cut to the time left, and (P1-30) its pipe connect too when less than 5 s is left, all reported as query_all_deadline_exceeded in the listing shape (the rule of the CLI
// --all --deadline-seconds n, one shared RevitDeadlineTransport). Known difference: the CLI reads the owner policy
// files even for this read-only command (a malformed owner file refuses it); here, as without all, they are not read.
public sealed class McpServer
{
    public const int MaxLineChars = 8 * 1024 * 1024;
    public const string ProtocolVersion = "2024-11-05";
    public const string ServerName = "bim-agentic-os";
    public const string ServerVersion = "0.1.0";

    const int ParseError = -32700;
    const int InvalidRequest = -32600;
    const int MethodNotFound = -32601;
    const int InvalidParams = -32602;
    const int InternalError = -32603;

    sealed record ParameterSpec(string Name, string Type, string Description, bool Required = true);
    sealed record ToolSpec(string Name, string Description, ParameterSpec[] Parameters, Func<JsonElement, (string Text, bool IsError)> Execute, string? InputSchemaJson = null, PermissionLevel? Permission = null, bool Destructive = false, bool WritesFiles = false, string? PermissionLabel = null);

    static readonly ToolSpec[] CoreTools =
    [
        new ToolSpec("diff", "Deterministic execution plan between two Project IR objects (CLI: diff before.json after.json).",
            [new ParameterSpec("before", "object", "Project IR before the change"), new ParameterSpec("after", "object", "Project IR after the change")],
            Diff),
        new ToolSpec("validate", "Validation issues of a Project IR object; isError when any issue is present (CLI: validate project.json).",
            [new ParameterSpec("project", "object", "Project IR to validate")],
            Validate),
        new ToolSpec("room", "Compile a rectangular room intent into Project IR (CLI: room project-guid revision intent.json).",
            [new ParameterSpec("project_guid", "string", "Project identity GUID"), new ParameterSpec("revision", "integer", "Project revision"), new ParameterSpec("intent", "object", "RoomIntent in metres with provenance")],
            Room),
        new ToolSpec("plan", "Read-only execution plan from the intended state in a ProjectStore to a desired Project IR (CLI: plan store desired.json).",
            [new ParameterSpec("store_path", "string", "Directory of an initialized ProjectStore"), new ParameterSpec("desired", "object", "Desired Project IR")],
            Plan),
        new ToolSpec("mirror_drift", "Read-only drift report (P2-04) and resolution (P2-07: adopt/restore proposals and a restore plan) of a query.snapshot against the Core store; never applies anything, every proposal requires approval (CLI: mirror-drift store snapshot.json mirror.json output.json).",
            [new ParameterSpec("store_path", "string", "Directory of an initialized ProjectStore (read only)"), new ParameterSpec("snapshot", "object", "query.snapshot readback (snapshot_version 1) or its catalogue response"),
             new ParameterSpec("mirror", "object", "document {path, unique_id}, core_project_id, core_revision, map {BIM-IR id: UniqueId}, optional levels, wall_types, door_symbol, window_symbol, journal, options")],
            DriftTool),
        new ToolSpec("mirror_drift_select", "Read-only selective drift resolution (P2-09) of the mirror_drift resolution for a reviewer's adopt/restore choice per proposal: returns the canonical selection JSON (BIM-IR operations, filtered restore plan, invalidated map entries); never applies anything, applied false, requires approval (CLI: mirror-drift-select store snapshot.json mirror.json choices.json output.json).",
            [new ParameterSpec("store_path", "string", "Directory of an initialized ProjectStore (read only)"), new ParameterSpec("snapshot", "object", "query.snapshot readback (snapshot_version 1) or its catalogue response"),
             new ParameterSpec("mirror", "object", "the mirror_drift mirror request: document, core_project_id, core_revision, map, optional levels, wall_types, door_symbol, window_symbol, journal, options"),
             new ParameterSpec("choices", "object", "{\"choices\":[{\"proposal_id\": proposal UniqueId or core:<id>, \"action\": \"adopt\" or \"restore\"}]}, at most 20000 entries")],
            DriftSelectTool),
        new ToolSpec("mirror_drift_adopt", "Confirm-gated write (P2-12/P2-13): commits the adopt operations of a mirror_drift_select selection into the Core store as one revision (replay by key, stale revision/hash refused, nothing written on a typed refusal). Without confirm:true it returns the plan only {status planned, applied false, outcome would_commit/would_replay/nothing_to_adopt, revision, key, plan} and writes nothing; with confirm:true its text equals the CLI stdout (CLI: mirror-drift-adopt store selection.json; the plan-only text equals mirror-drift-adopt store selection.json --preview). The restore plan is not run.",
            [new ParameterSpec("store_path", "string", "Directory of an initialized ProjectStore (written only with confirm:true)"),
             new ParameterSpec("selection", "string", "The canonical selection JSON text, exactly as mirror_drift_select returns it (the CLI selection file contents)"),
             new ParameterSpec("confirm", "boolean", "true commits; absent or false returns the plan only", false)],
            DriftAdoptTool, Destructive: true, PermissionLabel: "write"),
        new ToolSpec("skills_lock_verify", "Read-only verify of a project skill lock (P5-08 skills.lock.json) against a skills directory: reports skill_lock_drift / skill_lock_missing per pack; never pins, updates or writes (CLI: skills-lock verify skills-directory lock.json).",
            [new ParameterSpec("skills_path", "string", "Skills directory (skills/<id>/skill.json), read only"), new ParameterSpec("lock_path", "string", "Project lock file (skills.lock.json), read only")],
            LockVerifyTool),
        new ToolSpec("audit_verify", "Read-only verification (P10-09) of a P10-03 audit log, with an optional head anchor file and known actor set: the report (or with summary the decision summary); isError on any finding; never writes the log or an anchor (CLI: audit-verify log.jsonl [--anchor head.json] [--actors a,b] [--summary]).",
            [new ParameterSpec("log_path", "string", "Audit log (JSONL), read only"), new ParameterSpec("anchor_path", "string", "Head anchor file {kind audit-anchor, version 1, sequence, hash}, read only", false),
             new ParameterSpec("actors", "array", "Known actor ids", false), new ParameterSpec("summary", "boolean", "Return the decision summary instead of the report", false)],
            AuditTool, AuditInputSchema, PermissionLevel.Read),
        new ToolSpec(DiffIntentTool.Name, "Read-only plan (P3-12) that apply-intent would commit on a head Project for a canonical layout intent v1: the ExecutionPlan JSON (IntentEdits.FromStored, then IncrementalDiff with OrderOf create placement, through the shared IntentPlan helper), or the typed diff_intent_* refusal; never writes or commits (CLI: diff-intent --project project.json --intent after.json).",
            [new ParameterSpec(DiffIntentTool.ProjectParameter, "string", "Head Project IR file (project.json), read only"), new ParameterSpec(DiffIntentTool.IntentParameter, "string", "Canonical layout intent v1 file (after.json), read only")],
            DiffIntentTool.Execute, Permission: PermissionLevel.Read),
        new ToolSpec(GenerateTypologyTool.Name, "Read-only typology prototypes (P7-14/P5-16) for a generate-typology request file (pack, family_size, lot, alternatives, seed, project_id, optional weights, skills and precedence, the last two running the composed pack rules): returns the canonical document the CLI writes, byte for byte, or the typed generate_typology_* / input_* refusal; writes nothing (CLI: generate-typology request.json output.json).",
            [new ParameterSpec(GenerateTypologyTool.RequestParameter, "string", "generate-typology request JSON file, read only")],
            GenerateTypologyTool.Execute, Permission: PermissionLevel.Read),
        new ToolSpec(DocUpdateTool.Name, "Read-only documentation update dry plan (P4-07/P4-08) of a BIM-IR edit: the canonical DocUpdatePlan JSON (regeneration, stale replacement steps, forced and retired keys) for before/after Project files, the realized map, the after-state Revit bindings and optional dry-run dependents, byte-equal to the file the CLI writes, or its typed refusal; never writes, probes or runs anything (CLI: doc-update --before before.json --after after.json --realized realized.json --bindings bindings.json --output plan.json [--sections] [--dependents dependents.json]).",
            [new ParameterSpec("before", "string", "Project IR file before the edit, read only"), new ParameterSpec("after", "string", "Project IR file after the edit, read only"),
             new ParameterSpec("realized", "string", "Realized map file {\"doc:<key>\"|\"element:<id>\": UniqueId}, read only"),
             new ParameterSpec("bindings", "string", "Revit bindings file {document {path, unique_id}, levels, optional wall_types, door_symbol, window_symbol}, read only"),
             new ParameterSpec(DocUpdateTool.DependentsParameter, "string", "Optional dry-run dependents file {regenerated key: [UniqueId, ...]}, read only", false),
             new ParameterSpec(DocUpdateTool.SectionsParameter, "boolean", "true adds the default building sections to both states (CLI --sections); default false", false)],
            DocUpdateTool.Execute, Permission: PermissionLevel.Read),
        new ToolSpec(PlanLayoutsTool.Name, "Read-only space-plan alternatives (P7-11/P7-13) for a P6-03 brief file: the canonical AlternativeSet JSON (n plans from seeds s+i, ranked, or infeasible with the planner's reasons; with pack, the pack's error-severity area_m2/min_side_m room minimums as planner rules, found in the release package first, else the repository), byte-equal to the file the CLI writes, or its typed plan_layouts_* / input_* refusal; writes nothing (CLI: plan-layouts brief.json output.json [--alternatives n] [--seed s] [--pack id]).",
            [new ParameterSpec(PlanLayoutsTool.BriefParameter, "string", "Project brief JSON file (brief_version 1, constraints.site required), read only"),
             new ParameterSpec(PlanLayoutsTool.AlternativesParameter, "integer", "Number of alternatives, 1..64, default 4", false),
             new ParameterSpec(PlanLayoutsTool.SeedParameter, "integer", "Base seed (int32, default 0); alternative i uses seed + i, wrapping", false),
             new ParameterSpec(PlanLayoutsTool.PackParameter, "string", "Optional skill pack id whose room minimums become planner rules", false)],
            PlanLayoutsTool.Execute, Permission: PermissionLevel.Read),
        new ToolSpec(DocRealizedTool.Name, "Read-only realized map (P4-13/P4-15) of an owner catalogue run record: the canonical {\"doc:<key>\"|\"element:<id>\": UniqueId} JSON that doc-update --realized takes, built from the record's created UniqueIds per assigned step and the BIM-IR fixture, byte-equal to the file the CLI writes, or its typed realized_* / input_* refusal; never writes (CLI: doc-realized --record run.json --fixture ir.json --assignments assignments.json --document revit-unique-id --output realized.json).",
            [new ParameterSpec(DocRealizedTool.RecordParameter, "string", "Owner -Catalogue run record file (schema_version 1, document_unique_id, steps), read only"),
             new ParameterSpec(DocRealizedTool.FixtureParameter, "string", "BIM-IR Project file the catalogue built, read only"),
             new ParameterSpec(DocRealizedTool.AssignmentsParameter, "string", "Assignments file {\"doc:<key>\"|\"element:<id>\": \"<step key>\"}, read only"),
             new ParameterSpec(DocRealizedTool.DocumentParameter, "string", "UniqueId of the Revit document the map is for; must equal the record's document_unique_id (any case)")],
            DocRealizedTool.Execute, Permission: PermissionLevel.Read),
        new ToolSpec(GeneratePrototypesTool.Name, "Read-only apartment prototypes (P7-09/P7-12) for a generate-prototypes request file (typology, lot, optional alternatives, seed, door_width_m, weights, fixed_rooms, fixed_walls, pack, project_id or the derived UUIDv8 default, revision, circulation_weight, facade_weight, snap; the code pack found in the release package first, else the repository): returns the canonical prototype pipeline document the CLI writes, byte for byte, or the typed generate_prototypes_* / input_* refusal; writes nothing (CLI: generate-prototypes request.json output.json).",
            [new ParameterSpec(GeneratePrototypesTool.RequestParameter, "string", "generate-prototypes request JSON file, read only")],
            GeneratePrototypesTool.Execute, Permission: PermissionLevel.Read),
        new ToolSpec(JurisdictionResolveTool.Name, "Read-only jurisdiction selection (P10-06/P10-21) over the skill packs' jurisdiction sidecars (the release package's skills first, else the repository's): give code, or country and municipality; with lock_path only the packs a skills.lock.json pins (P5-10); allow_stub admits stub packs. Returns {status succeeded, code, pack, version, stub} or the typed refusal, byte-equal to the CLI stdout; writes nothing (CLI: jurisdiction-resolve --code c | --country cc --municipality m [--lock skills.lock.json] [--allow-stub]).",
            [new ParameterSpec(JurisdictionResolveTool.CodeParameter, "string", "Jurisdiction code (e.g. ar.caba); not together with country/municipality", false),
             new ParameterSpec(JurisdictionResolveTool.CountryParameter, "string", "Country name, with municipality, instead of code", false),
             new ParameterSpec(JurisdictionResolveTool.MunicipalityParameter, "string", "Municipality name, with country, instead of code", false),
             new ParameterSpec(JurisdictionResolveTool.LockParameter, "string", "Project skill lock file (skills.lock.json), read only", false),
             new ParameterSpec(JurisdictionResolveTool.AllowStubParameter, "boolean", "true admits a stub pack; default false", false)],
            JurisdictionResolveTool.Execute, Permission: PermissionLevel.Read),
        new ToolSpec(SkillListTool.Name, "Read-only skill pack listing (P5-21) of a skills directory (default: the release package's skills first, else the repository's): returns {status succeeded, skills_path, packs:[{id, version, kind, stub, source_confidence}]} ordered by id, or the loader's typed refusal (root_missing, json_invalid, ...) unchanged, byte-equal to the CLI stdout; writes nothing (CLI: skill-list [--skills skills-directory]).",
            [new ParameterSpec(SkillListTool.SkillsParameter, "string", "Skills directory to list, read only; default the package-first skills directory", false)],
            SkillListTool.Execute, Permission: PermissionLevel.Read),
        new ToolSpec(GraphQueryTool.Name, "Read-only semantic graph query (P2-02/P2-85) of a BIM-IR Project file around one element: its direct neighbours (nodes and edges), with closure its transitive closure or, with path (P2-87), the shortest path from it to another element, over prerequisites (what it needs), dependents (what needs it) or both, filtered to edge kinds depends_on, on_level, hosted_by, bounds; returns {status succeeded, id, kind, direction, edge_kinds, closure, nodes[, edges]} (with path: {..., closure false, path, found, nodes, edges}, found false with empty nodes and edges when unreachable) or the typed refusal (input_*, graph_query_project_invalid, duplicate_id, missing_dependency, graph_query_id_unknown), byte-equal to the CLI stdout; writes nothing (CLI: graph-query project.json --id guid [--direction prerequisites|dependents|both] [--kind k]... [--closure | --path guid]).",
            [new ParameterSpec(GraphQueryTool.ProjectParameter, "string", "BIM-IR Project file (project.json), read only"),
             new ParameterSpec(GraphQueryTool.IdParameter, "string", "Element id, a hyphenated GUID (any hex case)"),
             new ParameterSpec(GraphQueryTool.DirectionParameter, "string", "prerequisites, dependents or both (default both)", false),
             new ParameterSpec(GraphQueryTool.KindParameter, "array", "Edge kinds to follow, each once: depends_on, on_level, hosted_by, bounds; default every kind", false),
             new ParameterSpec(GraphQueryTool.ClosureParameter, "boolean", "true returns the transitive closure (seed excluded, no edges) instead of the direct neighbours; default false", false),
             new ParameterSpec(GraphQueryTool.PathParameter, "string", "Target element id, a hyphenated GUID: returns the shortest path from id to it instead of the neighbours; not with closure true", false)],
            GraphQueryTool.Execute, Permission: PermissionLevel.Read),
        new ToolSpec(SkillQaTool.Name, "Read-only QA (P5-81) of a BIM-IR Project file against the QA skill packs (kind qa) of a skills directory (default: the release package's skills first, else the repository's): every qa pack, or exactly the given pack ids; returns {status succeeded, skills_path, packs, checked, findings, not_evaluable, errors, warnings, passed} (isError when passed is false, as the CLI exits 1) or a typed refusal with isError true: input_*, skill_qa_project_invalid, skill_qa_repository_not_found (no skills_path and neither a release package nor a repository above the server), the skills loader's code (e.g. root_missing), skill_qa_pack_unknown, skill_qa_pack_not_qa, skill_qa_no_packs, skill_qa_unresolved (the resolver's issues), skill_qa_internal_error; the text is byte-equal to the CLI stdout. Usage problems are JSON-RPC -32602 invalid_params: skill_qa_usage (a blank, NUL-holding or dash-dash-prefixed value, the same pack twice, an empty pack array, a pack entry that is not a string, a lone-surrogate string, whose detail is \"<argument> is not valid text\"); writes nothing, no BCF (CLI: skill-qa project.json [--skills skills-directory] [--pack id]...).",
            [new ParameterSpec(SkillQaTool.ProjectParameter, "string", "BIM-IR Project file (project.json), read only"),
             new ParameterSpec(SkillQaTool.SkillsParameter, "string", "Skills directory, read only; default the package-first skills directory", false),
             new ParameterSpec(SkillQaTool.PackParameter, "array", "QA pack ids to run, each once; when given, at least one; default every qa pack of the directory", false)],
            SkillQaTool.Execute, Permission: PermissionLevel.Read),
        new ToolSpec(DiffEditsTool.Name, "Read-only incremental plan (P3-07/P3-96) of a Project IR file with an edit set applied: the ExecutionPlan JSON (IncrementalDiff over the dirty closure of the edits; with max_affected, a closure larger than it is edit_bound_exceeded) or the typed refusal (input_*, diff_edits_project_invalid, diff_edits_edits_invalid, edit_invalid, edit_unknown_id, edit_duplicate_id, edit_create_exists, edit_bound_exceeded, invalid_ir, diff_edits_internal_error, diff_edits_usage for a flag-shaped path, the MCP-only diff_edits_path_invalid), byte-equal to the CLI stdout, isError when the CLI exits 1; a max_affected the CLI refuses (not a non-negative int32) is JSON-RPC -32602 invalid_params diff_edits_usage; never writes or commits (CLI: diff-edits --project project.json --edits edits.json [--max-affected n]).",
            [new ParameterSpec(DiffEditsTool.ProjectParameter, "string", "Project IR file (project.json), read only"),
             new ParameterSpec(DiffEditsTool.EditsParameter, "string", "Edit set file (edits.json, a JSON array of ElementEdit), read only"),
             new ParameterSpec(DiffEditsTool.MaxAffectedParameter, "any", "Largest dirty closure accepted (CLI --max-affected n), 0..2147483647; default no bound", false)],
            DiffEditsTool.Execute, DiffEditsInputSchema, PermissionLevel.Read),
    ];

    // P1-92: diff_edits lists max_affected as a JSON Schema integer (0..int32 max); its ParameterSpec type is "any" so that
    // CallTool's generic type check passes every value to DiffEditsTool, which refuses what the CLI refuses as -32602
    // diff_edits_usage with the CLI usage detail.
    const string DiffEditsInputSchema = """{"type":"object","properties":{"project_path":{"type":"string","description":"Project IR file (project.json), read only"},"edits_path":{"type":"string","description":"Edit set file (edits.json, a JSON array of ElementEdit), read only"},"max_affected":{"type":"integer","minimum":0,"maximum":2147483647,"description":"Largest dirty closure accepted (CLI --max-affected n), 0..2147483647; default no bound"}},"required":["project_path","edits_path"],"additionalProperties":false}""";

    const string AuditInputSchema = """{"type":"object","properties":{"log_path":{"type":"string","description":"Audit log (JSONL), read only"},"anchor_path":{"type":"string","description":"Head anchor file {kind audit-anchor, version 1, sequence, hash}, read only"},"actors":{"type":"array","items":{"type":"string"},"minItems":1,"description":"Known actor ids; an entry by any other actor is audit_actor_unknown"},"summary":{"type":"boolean","description":"Return the decision summary instead of the report"}},"required":["log_path"],"additionalProperties":false}""";

    static readonly JsonElement EmptyArguments = CreateEmptyArguments();

    readonly ToolSpec[] tools;
    readonly Func<RevitCommandPolicy> revitPolicy;
    readonly Func<string, string, string?> revitTransport;
    readonly RevitFileSystemProbe revitProbe;
    readonly TimeSpan readTimeout = RevitCommandService.DefaultReadTimeout;

    // Caps of revit_query_elements all:true: the core page and element caps, a 32 MiB element-JSON cap (below the
    // CLI's 256 MiB) and an overall deadline on QueryAllClock. Tests lower them and inject the clock.
    public const long DefaultQueryAllBytes = 32L * 1024 * 1024;
    public static readonly TimeSpan DefaultQueryAllDeadline = RevitCommandService.DefaultReadTimeout;
    public const string QueryAllDeadlineExceeded = RevitDeadlineTransport.Code;
    internal (int Pages, int Elements, long Bytes) QueryAllCaps { get; init; } =
        (RevitElementQueryPaging.MaxPages, RevitElementQueryPaging.MaxElements, DefaultQueryAllBytes);
    internal TimeSpan QueryAllDeadline { get; init; } = DefaultQueryAllDeadline;
    internal Func<DateTimeOffset> QueryAllClock { get; init; } = () => DateTimeOffset.UtcNow;
    // True when revitTransport is the real process pipe, whose read timeout all:true can cut to the time left.
    readonly bool realPipe;

    // P1-20: the read timeout of the real process pipe (server option --read-timeout-seconds n), greater than zero and at
    // most RevitCommandService.MaxReadTimeout, checked by PipeTransportWithReadTimeout (ArgumentOutOfRangeException);
    // default RevitCommandService.DefaultReadTimeout. An injected test transport is kept as it is.
    public TimeSpan ReadTimeout
    {
        get => readTimeout;
        init
        {
            var timed = RevitCommandService.PipeTransportWithReadTimeout(value);
            readTimeout = value;
            if (realPipe) revitTransport = timed;
        }
    }

    public const string ReadTimeoutOption = RevitOptionGrammar.ReadTimeoutOption;
    public const string OptionsUsage = "usage: Bim.Mcp.dll [--read-timeout-seconds n]";

    // The server options (Program args): none, or --read-timeout-seconds n once, n whole seconds from 1 to 86400.
    // Returns null and the read timeout (the default when absent), or the typed refusal line (RevitCommandResponse
    // shape, field args[i]) that Program writes to stderr before serving. P1-22: the value grammar, range and refusal
    // lines are revit-command's (RevitOptionGrammar, interfaces/cli/RevitCommandOptions.cs linked into this server);
    // only the usage and the unknown/repeated code (mcp_option_unknown) are the server's own. P1-24: the any-order,
    // at-most-once loop is RevitOptionGrammar.Options too, given the accepted set {--read-timeout-seconds}; on a refusal
    // readTimeout is the default.
    public static string? ParseOptions(IReadOnlyList<string> args, out TimeSpan readTimeout)
    {
        ArgumentNullException.ThrowIfNull(args);
        var options = RevitOptionGrammar.Options(args, 0, [ReadTimeoutOption], RevitCommandCodes.McpOptionUnknown, OptionsUsage, null, out var refusal);
        readTimeout = options?.ReadTimeout ?? RevitCommandService.DefaultReadTimeout;
        return refusal;
    }

    // Defaults: the repository policy (see RevitCommandPolicy.ForRepository), re-read whenever the owner files change
    // (RevitCommandPolicySource: one stat per write call), the real process pipe and file system. A malformed owner
    // file enables no write at all: writes answer allowlist_invalid until it is fixed; reads keep working.
    public McpServer(RevitCommandPolicy? revitPolicy = null, Func<string, string, string?>? revitTransport = null, RevitFileSystemProbe? revitProbe = null)
        : this(RevitCommandCatalogue.All, revitPolicy, revitTransport, revitProbe) { }

    // Tests inject a synthetic catalogue here; production always uses RevitCommandCatalogue.All.
    internal McpServer(IReadOnlyList<RevitCommandSpec> catalogue, RevitCommandPolicy? revitPolicy, Func<string, string, string?>? revitTransport, RevitFileSystemProbe? revitProbe)
        : this(catalogue, revitPolicy is { } fixedPolicy ? () => fixedPolicy : DefaultPolicy(), revitTransport, revitProbe) { }

    // Tests inject a policy source (for example a RevitCommandPolicySource on a temporary repository) here. The function
    // is called once per write call and may throw RevitCommandException (allowlist_invalid).
    internal McpServer(IReadOnlyList<RevitCommandSpec> catalogue, Func<RevitCommandPolicy> revitPolicy, Func<string, string, string?>? revitTransport, RevitFileSystemProbe? revitProbe)
    {
        ArgumentNullException.ThrowIfNull(revitPolicy);
        this.revitPolicy = revitPolicy;
        this.revitTransport = revitTransport ?? RevitCommandService.PipeTransport;
        realPipe = revitTransport is null;
        this.revitProbe = revitProbe ?? RevitFileSystemProbe.Real;
        ArgumentNullException.ThrowIfNull(catalogue);
        // Names first, so a collision is reported as such before any entry is classified.
        CheckToolNames([.. CoreTools.Select(tool => tool.Name), .. catalogue.Select(spec => spec.ToolName)]);
        tools = [.. CoreTools, .. catalogue.Select(RevitTool)];
    }

    static Func<RevitCommandPolicy> DefaultPolicy() => new RevitCommandPolicySource(AppContext.BaseDirectory).Current;

    // MCP tool names: unique, 1-64 characters of [a-zA-Z0-9_-]. A collision (a.b_c and a_b.c both map to revit_a_b_c)
    // would make one command unreachable or shadow another, so the server refuses to start.
    static readonly System.Text.RegularExpressions.Regex ToolNamePattern = new(@"\A[a-zA-Z0-9_-]{1,64}\z", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    internal static void CheckToolNames(IReadOnlyList<string> names)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var name in names)
        {
            if (name is null || !ToolNamePattern.IsMatch(name)) throw new InvalidOperationException("tool_name_invalid: " + name);
            if (!seen.Add(name)) throw new InvalidOperationException("tool_name_duplicate: " + name);
        }
    }

    // The P10-03 level a command needs on a test copy, asked of PermissionPolicy itself with a probe document under a
    // probe copies root. A catalogue entry the policy cannot classify fails construction.
    const string CopiesProbeRoot = @"C:\bim-agentic-os\.bim\native-runs";
    const string CopiesProbeDocument = @"C:\bim-agentic-os\.bim\native-runs\probe\probe.rvt";

    static PermissionLevel LevelOnCopy(RevitCommandSpec spec) =>
        PermissionPolicy.RequiredLevel(spec.Name, CopiesProbeDocument, new[] { CopiesProbeRoot })
        ?? throw new InvalidOperationException("permission_level_unknown: " + spec.Name);

    ToolSpec RevitTool(RevitCommandSpec spec) => new(spec.ToolName,
        spec.Description + " Forwards to the Revit add-in on the explicit process pipe; " + (spec.Writes
            ? "write: refused unless the document is under the repository .bim/native-runs or a directory root listed in .bim/revit-enabled-roots.txt (no per-document or per-actor check)."
            : spec.Name == "view.export_pdf"
                ? "read-only for the model: allowed on any document, writing one PDF file only under the repository .bim/exports."
            : RevitCommandCatalogue.WritesFiles(spec.Name)
                ? "read-only for the model: allowed on any document, writing image files only under the repository .bim/exports; with visual_style it gets the write rule (document under .bim/native-runs or a directory root listed in .bim/revit-enabled-roots.txt)."
                : "read-only: allowed on any document."),
        [new ParameterSpec("pipe_name", "string", ""), new ParameterSpec("operation_id", "string", ""), new ParameterSpec("document", "object", ""), new ParameterSpec("args", "object", ""),
            .. (Pageable(spec) ? new[] { new ParameterSpec(AllParameter, "boolean", "", Required: false) } : Array.Empty<ParameterSpec>())],
        arguments => RevitCall(spec, arguments),
        RevitInputSchema(spec),
        LevelOnCopy(spec),
        RevitCommandCatalogue.IsDestructive(spec.Name),
        RevitCommandCatalogue.WritesFiles(spec.Name));

    const string AllParameter = "all";

    static bool Pageable(RevitCommandSpec spec) => spec.Name == RevitElementQueryPaging.Command;

    public const string PermissionMetaKey = "bim-agentic-os/permission_level";

    // Level names as written in OWNER.md and the P10-03 policy comments.
    public static string PermissionLevelName(PermissionLevel level) => level switch
    {
        PermissionLevel.Read => "read",
        PermissionLevel.WriteCopies => "write-copies",
        PermissionLevel.WriteRealProject => "write-real-project",
        _ => throw new ArgumentOutOfRangeException(nameof(level)),
    };

    static string RevitInputSchema(RevitCommandSpec spec)
    {
        var schema = new JsonObject
        {
            ["type"] = "object",
            ["properties"] = new JsonObject
            {
                ["pipe_name"] = new JsonObject { ["type"] = "string", ["description"] = "Explicit Revit process pipe bim-agentic-os-2025-<pid>, from the fixture or session result", ["pattern"] = "^bim-agentic-os-2025-[1-9][0-9]*$" },
                ["operation_id"] = new JsonObject { ["type"] = "string", ["description"] = "Idempotency key; retry with the same value and the same request to avoid duplicates", ["pattern"] = "^[A-Za-z0-9][A-Za-z0-9._:-]{0,127}$" },
                ["document"] = new JsonObject
                {
                    ["type"] = "object",
                    ["description"] = "The open Revit document",
                    ["properties"] = new JsonObject
                    {
                        ["path"] = new JsonObject { ["type"] = "string", ["description"] = "Exact saved absolute path of the document", ["minLength"] = 1, ["maxLength"] = RevitCommandProtocol.MaxPathChars },
                        ["unique_id"] = new JsonObject { ["type"] = "string", ["description"] = "ProjectInformation UniqueId of the document", ["minLength"] = 45, ["maxLength"] = 45, ["pattern"] = "^[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}-[0-9a-fA-F]{8}$" },
                    },
                    ["required"] = new JsonArray("path", "unique_id"),
                    ["additionalProperties"] = false,
                },
                ["args"] = JsonNode.Parse(spec.ArgsSchemaJson),
            },
            ["required"] = new JsonArray("pipe_name", "operation_id", "document", "args"),
            ["additionalProperties"] = false,
        };
        if (Pageable(spec))
            schema["properties"]!.AsObject()[AllParameter] = new JsonObject
            {
                ["type"] = "boolean",
                ["description"] = "true: follow next_cursor until the listing is complete (one query.elements request per page, like the CLI revit-command --all) and return the concatenated listing {status, code, field, detail, pages, matched, returned, elements}; refused with cursor_loop, page_limit_exceeded (more than " + RevitElementQueryPaging.MaxPages.ToString(System.Globalization.CultureInfo.InvariantCulture) + " pages) or listing_too_large, without partial elements",
            };
        return schema.ToJsonString();
    }

    // Raw argument values are copied into the envelope unchanged, so the CLI reading the same envelope agrees byte for byte.
    (string Text, bool IsError) RevitCall(RevitCommandSpec spec, JsonElement arguments)
    {
        var all = Pageable(spec) && arguments.TryGetProperty(AllParameter, out var allElement) && allElement.GetBoolean();
        try { return all ? RevitCallAll(arguments) : RevitCallChecked(spec, arguments); }
        catch (Exception error) when (error is InvalidOperationException or ArgumentException)
        {
            // A lone surrogate in a tool argument cannot be read as a string.
            return (all ? ElementQueryAllResult.Refusal(RevitCommandCodes.EnvelopeInvalid, null, error.Message).ToJson()
                : RevitCommandResponse.Failure(RevitCommandCodes.EnvelopeInvalid, null, error.Message).ToJson(), true);
        }
    }

    // all:true, in the CLI revit-command --all order: the pipe name first (an early refusal in the listing shape), then
    // RevitElementQueryPaging.All on the envelope, every page through RevitCommandService.Run. query.elements never
    // needs the write guard, so the policy is None.
    (string Text, bool IsError) RevitCallAll(JsonElement arguments)
    {
        var pipeName = arguments.GetProperty("pipe_name").GetString() ?? "";
        if (RevitCommandService.RejectPipe(pipeName) is { } rejected)
        {
            var refusal = RevitCommandResponse.Parse(rejected.Line);
            return (ElementQueryAllResult.Refusal(refusal.Code, refusal.Field, refusal.Detail).ToJson(), true);
        }
        var (pages, elements, bytes) = QueryAllCaps;
        // P1-23: the CLI --all deadline transport (interfaces/cli/RevitDeadlineTransport.cs, linked), one cut/exceeded rule:
        // a page due after the deadline is not sent; P1-30: below 5 s left a page's pipe connect waits only the time left,
        // its pipe_connect_timeout reported as the deadline; P1-32/P1-34/P1-36: the read is measured after the connect on
        // every real-pipe page, with min(server read timeout, time left once connected), its pipe_read_timeout reported
        // as the deadline when the time left was the smaller; an injected transport is never cut. P1-40: with cutReads
        // (realPipe) every page goes through connectThenRead and the configured transport is never called, so none is passed.
        var transport = new RevitDeadlineTransport(pipeName, RevitCommandPolicy.None, realPipe ? null : revitTransport, readTimeout, QueryAllDeadline,
            RevitDeadlineTransport.ElapsedOn(QueryAllClock), listing: RevitDeadlineTransport.McpListing, cutReads: realPipe, probe: revitProbe);
        var listing = RevitElementQueryPaging.All(CommandEnvelope(RevitElementQueryPaging.Command, arguments), transport, pages, elements, bytes);
        return (listing.ToJson(), !listing.IsSuccess);
    }

    // The command envelope from the tool arguments, raw values copied unchanged.
    static string CommandEnvelope(string command, JsonElement arguments)
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteNumber("protocol_version", RevitCommandProtocol.Version);
            writer.WritePropertyName("operation_id");
            arguments.GetProperty("operation_id").WriteTo(writer);
            writer.WritePropertyName("document");
            arguments.GetProperty("document").WriteTo(writer);
            writer.WriteString("command", command);
            writer.WritePropertyName("args");
            arguments.GetProperty("args").WriteTo(writer);
            writer.WriteEndObject();
        }
        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    (string Text, bool IsError) RevitCallChecked(RevitCommandSpec spec, JsonElement arguments)
    {
        var envelope = CommandEnvelope(spec.Name, arguments);
        // The policy matters only for requests with the write guard (writes and exports with a visual_style; other
        // read-only commands are allowed on any document), so only those stat the owner files. A malformed owner file
        // refuses them as allowlist_invalid.
        RevitCommandPolicy policy;
        try { policy = RevitCommandCatalogue.NeedsWriteGuard(spec, arguments.GetProperty("args")) ? revitPolicy() : RevitCommandPolicy.None; }
        catch (RevitCommandException error) { return (RevitCommandResponse.Failure(error.Code, error.Field, error.Detail).ToJson(), true); }
        var result = RevitCommandService.Run(arguments.GetProperty("pipe_name").GetString() ?? "", envelope, policy, revitTransport, revitProbe);
        return (result.Line, result.IsError);
    }

    public string? Handle(string line)
    {
        try
        {
            if (line.Length > MaxLineChars) return Error(null, InvalidRequest, "request_too_large");
            // P10-36: a line holding an unpaired surrogate char (raw, not a \u escape) is not JSON text and cannot be
            // transcoded for the parser (which threw, giving internal_error).
            if (!IsText(line)) return Error(null, ParseError, "parse_error: line is not valid text");
            JsonDocument document;
            try { document = JsonDocument.Parse(line); }
            catch (JsonException) { return Error(null, ParseError, "parse_error"); }
            using (document) return Dispatch(document.RootElement);
        }
        catch (Exception) { return Error(null, InternalError, "internal_error"); }
    }

    // Reads newline-delimited messages with a bounded buffer; writes only JSON-RPC responses.
    // P5-37: a reply the output rejects (the write throws: a full device, a descriptor not open for writing) ends serving:
    // Run returns that exception (null when the input ends), reads and executes no later request, and nothing escapes;
    // interfaces/mcp/Program.cs then exits 1 with one stderr line. A pipe its reader closed is not seen here: the
    // runtime's console stream drops EPIPE / ERROR_NO_DATA. The two-argument overload (tests) discards that result.
    public static void Run(TextReader input, TextWriter output) => Run(input, output, new McpServer());

    public static Exception? Run(TextReader input, TextWriter output, McpServer server)
    {
        var line = new StringBuilder();
        var oversized = false;
        while (true)
        {
            var next = input.Read();
            if (next == -1 || next == '\n')
            {
                if (oversized) { if (Emit(output, Error(null, InvalidRequest, "request_too_large")) is { } rejected) return rejected; }
                else
                {
                    if (line.Length > 0 && line[line.Length - 1] == '\r') line.Length--;
                    var text = line.ToString();
                    if (!string.IsNullOrWhiteSpace(text))
                    {
                        var response = server.Handle(text);
                        if (response != null && Emit(output, response) is { } rejected) return rejected;
                    }
                }
                line.Clear();
                oversized = false;
                if (next == -1) return null;
                continue;
            }
            if (oversized) continue;
            line.Append((char)next);
            if (line.Length > MaxLineChars + 1)
            {
                oversized = true;
                line.Clear();
            }
        }
    }

    // The reply and its newline, flushed; null when written, else the exception the output threw (P5-37).
    static Exception? Emit(TextWriter output, string response)
    {
        try
        {
            output.Write(response);
            output.Write('\n');
            output.Flush();
            return null;
        }
        catch (Exception error) { return error; }
    }

    string? Dispatch(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object) return Error(null, InvalidRequest, "invalid_request");
        // P10-34: a member name that is not valid text (a lone surrogate escape) cannot be compared, and a property lookup
        // over it throws, so it is refused before every other check, with the id only when it is unambiguous.
        if (!NamesAreText(root)) return Error(OnlyId(root), InvalidRequest, "invalid_request: member name is not valid text");
        // P10-33: JsonDocument keeps a member given twice and a lookup sees only one of its values, so a repeated request
        // member is refused before every other check; a repeated id is never echoed.
        if (RepeatedMember(root) is { } repeatedMember) return Error(OnlyId(root), InvalidRequest, "invalid_request: repeated member " + repeatedMember);
        JsonElement? id = null;
        var hasId = root.TryGetProperty("id", out var idElement);
        if (hasId)
        {
            if (!IsId(idElement)) return Error(null, InvalidRequest, "invalid_request");
            id = idElement;
        }
        if (!root.TryGetProperty("jsonrpc", out var version) || version.ValueKind != JsonValueKind.String || TextValue(version) != "2.0")
            return Error(id, InvalidRequest, "invalid_request");
        if (!root.TryGetProperty("method", out var methodElement) || methodElement.ValueKind != JsonValueKind.String)
            return Error(id, InvalidRequest, "invalid_request");
        if (TextValue(methodElement) is not { } method) return Error(id, InvalidRequest, "invalid_request: method is not valid text");
        // Notifications (including notifications/initialized) never receive a response.
        if (!hasId) return null;
        JsonElement? parameters = null;
        if (root.TryGetProperty("params", out var paramsElement)) parameters = paramsElement;
        // P10-36: the params member names of the other known methods are checked as text like tools/call's (P10-34);
        // P10-38: then a member given twice is refused like tools/call's (P10-33). Their params are otherwise unread, so
        // _meta content is never compared or echoed.
        if (method is "initialize" or "ping" or "tools/list" && parameters is { ValueKind: JsonValueKind.Object } other)
        {
            if (!NamesAreText(other)) return Error(id, InvalidParams, "invalid_params: params member name is not valid text");
            if (RepeatedMember(other) is { } repeatedParameter) return Error(id, InvalidParams, "invalid_params: repeated params member " + repeatedParameter);
        }
        try
        {
            switch (method)
            {
                case "initialize": return Result(id, Initialize());
                case "ping": return Result(id, new JsonObject());
                case "tools/list": return Result(id, ListTools());
                case "tools/call": return CallTool(id, parameters);
                default: return Error(id, MethodNotFound, "method_not_found");
            }
        }
        catch (Exception) { return Error(id, InternalError, "internal_error"); }
    }

    static JsonObject Initialize() => new()
    {
        ["protocolVersion"] = ProtocolVersion,
        ["capabilities"] = new JsonObject { ["tools"] = new JsonObject() },
        ["serverInfo"] = new JsonObject { ["name"] = ServerName, ["version"] = ServerVersion },
    };

    JsonObject ListTools() => new()
    {
        ["tools"] = new JsonArray(tools.Select(tool => (JsonNode?)ListedTool(tool)).ToArray()),
    };

    static JsonObject ListedTool(ToolSpec tool)
    {
        var listed = new JsonObject
        {
            ["name"] = tool.Name,
            ["description"] = tool.Description,
            ["inputSchema"] = tool.InputSchemaJson is { } inputSchema ? JsonNode.Parse(inputSchema) : Schema(tool.Parameters),
        };
        if (tool.Permission is { } level)
        {
            // Tool annotations and _meta postdate the advertised 2024-11-05 protocol: best-effort hints that clients
            // may ignore. Writes replay by operation_id, hence idempotent (document.save_copy and document.save_as keep no
            // receipt, but a repeat is refused target_exists without writing, so they are idempotent too); they are additive (not destructive) except the
            // P1-05 commands, wall.set_profile, material.set and element.change_type, which change or delete existing elements,
            // and document.save, which overwrites the saved file (RevitCommandCatalogue.IsDestructive).
            // view.export_image and view.export_pdf need only read on the model but write new files on every call: readOnlyHint
            // false, destructiveHint false, idempotentHint false.
            var annotations = new JsonObject { ["readOnlyHint"] = level == PermissionLevel.Read && !tool.WritesFiles };
            if (level != PermissionLevel.Read)
            {
                annotations["destructiveHint"] = tool.Destructive;
                annotations["idempotentHint"] = true;
            }
            else if (tool.WritesFiles)
            {
                annotations["destructiveHint"] = false;
                annotations["idempotentHint"] = false;
            }
            listed["annotations"] = annotations;
            listed["_meta"] = new JsonObject { [PermissionMetaKey] = PermissionLevelName(level) };
        }
        else if (tool.PermissionLabel is { } label)
        {
            // A core-store write outside the P10-03 Revit levels (mirror_drift_adopt): replay by key, hence idempotent.
            listed["annotations"] = new JsonObject { ["readOnlyHint"] = false, ["destructiveHint"] = tool.Destructive, ["idempotentHint"] = true };
            listed["_meta"] = new JsonObject { [PermissionMetaKey] = label };
        }
        return listed;
    }

    // Test seams: the names of a core tool's parameters, of its required ones, and the schema Schema() generates from them.
    internal static string[] CoreParameterNames(string tool, bool requiredOnly) =>
        [.. CoreTools.Single(spec => spec.Name == tool).Parameters.Where(parameter => !requiredOnly || parameter.Required).Select(parameter => parameter.Name)];

    internal static string GeneratedSchemaJson(string tool) => Schema(CoreTools.Single(spec => spec.Name == tool).Parameters).ToJsonString();

    static JsonObject Schema(ParameterSpec[] parameters)
    {
        var properties = new JsonObject();
        foreach (var parameter in parameters)
            properties[parameter.Name] = new JsonObject { ["type"] = parameter.Type, ["description"] = parameter.Description };
        return new JsonObject
        {
            ["type"] = "object",
            ["properties"] = properties,
            ["required"] = new JsonArray(parameters.Where(parameter => parameter.Required).Select(parameter => (JsonNode?)JsonValue.Create(parameter.Name)).ToArray()),
            ["additionalProperties"] = false,
        };
    }

    string CallTool(JsonElement? id, JsonElement? parameters)
    {
        if (parameters == null || parameters.Value.ValueKind != JsonValueKind.Object) return Error(id, InvalidParams, "invalid_params: params object required");
        var call = parameters.Value;
        // P10-34: a params member name that is not valid text cannot be compared and a lookup over it throws.
        if (!NamesAreText(call)) return Error(id, InvalidParams, "invalid_params: params member name is not valid text");
        if (RepeatedMember(call) is { } repeatedParameter) return Error(id, InvalidParams, "invalid_params: repeated params member " + repeatedParameter);
        if (!call.TryGetProperty("name", out var nameElement) || nameElement.ValueKind != JsonValueKind.String) return Error(id, InvalidParams, "invalid_params: name required");
        if (TextValue(nameElement) is not { } name) return Error(id, InvalidParams, "invalid_params: name is not valid text");
        var arguments = EmptyArguments;
        if (call.TryGetProperty("arguments", out var argumentsElement))
        {
            if (argumentsElement.ValueKind != JsonValueKind.Object) return Error(id, InvalidParams, "invalid_params: arguments must be an object");
            arguments = argumentsElement;
        }
        var tool = tools.FirstOrDefault(candidate => candidate.Name == name);
        if (tool == null) return Result(id, ToolResult(Failed("unknown_tool"), true));
        // P10-31: JsonDocument keeps a name given twice in the arguments object and a lookup sees only one of its values,
        // so any repeated name (declared or not) is -32602 with one message shape, before every other argument check and
        // before the tool runs.
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var property in arguments.EnumerateObject())
        {
            // P10-33: a name that is not valid text (a lone surrogate escape) cannot be compared or echoed.
            if (TextName(property) is not { } argumentName) return Error(id, InvalidParams, "invalid_params: argument name is not valid text");
            if (!names.Add(argumentName)) return Error(id, InvalidParams, "invalid_params: repeated argument " + argumentName);
        }
        foreach (var property in arguments.EnumerateObject())
            if (!tool.Parameters.Any(parameter => parameter.Name == property.Name)) return Error(id, InvalidParams, "invalid_params: unexpected argument " + property.Name);
        foreach (var parameter in tool.Parameters)
        {
            if (!arguments.TryGetProperty(parameter.Name, out var value))
            {
                if (parameter.Required) return Error(id, InvalidParams, "invalid_params: " + parameter.Name + " must be " + parameter.Type);
                continue;
            }
            if (!Matches(value, parameter.Type)) return Error(id, InvalidParams, "invalid_params: " + parameter.Name + " must be " + parameter.Type);
        }
        string text;
        bool isError;
        try { (text, isError) = tool.Execute(arguments); }
        catch (McpInvalidParamsException e) { return Error(id, InvalidParams, e.Message); }
        catch (Exception e) { text = Failed(e.Message); isError = true; }
        return Result(id, ToolResult(text, isError));
    }

    static bool Matches(JsonElement value, string type) => type switch
    {
        "object" => value.ValueKind == JsonValueKind.Object,
        "string" => value.ValueKind == JsonValueKind.String,
        "integer" => value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out _),
        "boolean" => value.ValueKind is JsonValueKind.True or JsonValueKind.False,
        "array" => value.ValueKind == JsonValueKind.Array,
        // P1-92: a parameter whose tool checks the value itself (diff_edits max_affected); listed through InputSchemaJson.
        "any" => true,
        _ => false,
    };

    // P10-33: the first member name (valid text) given more than once in an object, or null.
    static string? RepeatedMember(JsonElement value)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var property in value.EnumerateObject())
            if (TextName(property) is { } name && !seen.Add(name)) return name;
        return null;
    }

    // A member name decoded as valid UTF-16 text, or null when it holds an unpaired surrogate.
    static string? TextName(JsonProperty property)
    {
        string name;
        try { name = property.Name; }
        catch (Exception error) when (error is InvalidOperationException or ArgumentException) { return null; }
        return IsText(name) ? name : null;
    }

    // P10-34: a string value decoded as valid UTF-16 text, or null when it holds an unpaired surrogate.
    static string? TextValue(JsonElement value)
    {
        string? text;
        try { text = value.GetString(); }
        catch (Exception error) when (error is InvalidOperationException or ArgumentException) { return null; }
        return text is not null && IsText(text) ? text : null;
    }

    static bool IsText(string text)
    {
        for (var i = 0; i < text.Length; i++)
        {
            if (char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1])) i++;
            else if (char.IsSurrogate(text[i])) return false;
        }
        return true;
    }

    static bool NamesAreText(JsonElement value) => value.EnumerateObject().All(property => TextName(property) is not null);

    // A valid JSON-RPC id: a number, null, or a string that is valid text (so it can be echoed).
    static bool IsId(JsonElement value) =>
        value.ValueKind is JsonValueKind.Number or JsonValueKind.Null || (value.ValueKind == JsonValueKind.String && TextValue(value) is not null);

    // The request id when id is given exactly once (by decoded name) with a valid id value, else null.
    static JsonElement? OnlyId(JsonElement root)
    {
        JsonElement? only = null;
        var count = 0;
        foreach (var property in root.EnumerateObject())
            if (TextName(property) == "id") { count++; only = property.Value; }
        return count == 1 && IsId(only!.Value) ? only : null;
    }

    // Each tool mirrors the matching CLI case, including the order in which inputs are read.
    static (string Text, bool IsError) Diff(JsonElement arguments)
    {
        var a = Read<Project>(arguments, "before");
        var b = Read<Project>(arguments, "after");
        return (JsonSerializer.Serialize(Compiler.Diff(a, b)), false);
    }

    static (string Text, bool IsError) Validate(JsonElement arguments)
    {
        var issues = Compiler.Validate(Read<Project>(arguments, "project"));
        return (JsonSerializer.Serialize(issues), issues.Length > 0);
    }

    static (string Text, bool IsError) Room(JsonElement arguments)
    {
        var roomIntent = Read<RoomIntent>(arguments, "intent");
        var projectGuid = Guid.Parse(arguments.GetProperty("project_guid").GetString() ?? "");
        var revision = arguments.GetProperty("revision").GetInt32();
        return (JsonSerializer.Serialize(RoomCompiler.Compile(projectGuid, revision, roomIntent)), false);
    }

    static (string Text, bool IsError) Plan(JsonElement arguments)
    {
        var current = new ProjectStore(arguments.GetProperty("store_path").GetString() ?? "").Read();
        var desired = Read<Project>(arguments, "desired");
        return (JsonSerializer.Serialize(Compiler.Diff(current, desired)), false);
    }

    // P2-08: MirrorDriftTool, the same engine and input order as the CLI mirror-drift verb; the text is its output file.
    static (string Text, bool IsError) DriftTool(JsonElement arguments)
    {
        var outcome = MirrorDriftTool.Run(arguments.GetProperty("store_path").GetString() ?? "", arguments.GetProperty("snapshot").GetRawText(), arguments.GetProperty("mirror").GetRawText());
        return (outcome.Text, !outcome.Succeeded);
    }

    // P2-10: MirrorDriftSelectTool, the same engine and input order as the CLI mirror-drift-select verb; the text is its output file.
    static (string Text, bool IsError) DriftSelectTool(JsonElement arguments)
    {
        var outcome = MirrorDriftSelectTool.Run(arguments.GetProperty("store_path").GetString() ?? "", arguments.GetProperty("snapshot").GetRawText(),
            arguments.GetProperty("mirror").GetRawText(), arguments.GetProperty("choices").GetRawText());
        return (outcome.Text, !outcome.Succeeded);
    }

    // P2-15: MirrorDriftAdoptTool, the CLI mirror-drift-adopt engine; confirm:true commits (text = the CLI stdout), absent
    // or false returns the plan only. A selection that is not valid text (a lone surrogate) is passed as "", so it is refused
    // drift_adopt_selection_invalid.
    static (string Text, bool IsError) DriftAdoptTool(JsonElement arguments)
    {
        var confirm = arguments.TryGetProperty("confirm", out var confirmElement) && confirmElement.GetBoolean();
        var outcome = MirrorDriftAdoptTool.Run(AuditString(arguments.GetProperty("store_path")) ?? "", AuditString(arguments.GetProperty("selection")) ?? "", confirm);
        return (outcome.Text, !outcome.Succeeded);
    }

    // P5-09: SkillLockTool.Verify, the same engine as the CLI skills-lock verify verb; the text is its stdout line.
    static (string Text, bool IsError) LockVerifyTool(JsonElement arguments)
    {
        var outcome = SkillLockTool.Verify(arguments.GetProperty("skills_path").GetString() ?? "", arguments.GetProperty("lock_path").GetString() ?? "");
        return (outcome.Text, !outcome.Succeeded);
    }

    // P10-12: AuditVerifyTool.Run, the same engine as the CLI audit-verify verb; the text is its stdout line. A string that is
    // not valid text (a lone surrogate) is passed as "" (path) or null (actor), so it is refused by the engine.
    static (string Text, bool IsError) AuditTool(JsonElement arguments)
    {
        string? anchorPath = arguments.TryGetProperty("anchor_path", out var anchorElement) ? AuditString(anchorElement) ?? "" : null;
        IReadOnlyList<string?>? actors = arguments.TryGetProperty("actors", out var actorsElement)
            ? actorsElement.EnumerateArray().Select(item => item.ValueKind == JsonValueKind.String ? AuditString(item) : null).ToArray()
            : null;
        var summary = arguments.TryGetProperty("summary", out var summaryElement) && summaryElement.GetBoolean();
        var outcome = AuditVerifyTool.Run(AuditString(arguments.GetProperty("log_path")) ?? "", anchorPath, actors, summary);
        return (outcome.Text, !outcome.Succeeded);
    }

    static string? AuditString(JsonElement element)
    {
        try { return element.GetString(); }
        catch (InvalidOperationException) { return null; }
    }

    static T Read<T>(JsonElement arguments, string name) =>
        JsonSerializer.Deserialize<T>(arguments.GetProperty(name).GetRawText()) ?? throw new ArgumentException(name + "_required");

    static string Failed(string code) => JsonSerializer.Serialize(new { status = "failed", code });

    static JsonObject ToolResult(string text, bool isError) => new()
    {
        ["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = text }),
        ["isError"] = isError,
    };

    static string Result(JsonElement? id, JsonNode result) => Envelope(id, writer =>
    {
        writer.WritePropertyName("result");
        result.WriteTo(writer);
    });

    static string Error(JsonElement? id, int code, string message) => Envelope(id, writer =>
    {
        writer.WriteStartObject("error");
        writer.WriteNumber("code", code);
        writer.WriteString("message", message);
        writer.WriteEndObject();
    });

    static string Envelope(JsonElement? id, Action<Utf8JsonWriter> body)
    {
        using var buffer = new MemoryStream();
        // Relaxed escaping applies only to the envelope; tool text is produced with JsonSerializer defaults.
        using (var writer = new Utf8JsonWriter(buffer, new JsonWriterOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
        {
            writer.WriteStartObject();
            writer.WriteString("jsonrpc", "2.0");
            writer.WritePropertyName("id");
            if (id.HasValue) id.Value.WriteTo(writer);
            else writer.WriteNullValue();
            body(writer);
            writer.WriteEndObject();
        }
        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    static JsonElement CreateEmptyArguments()
    {
        using var document = JsonDocument.Parse("{}");
        return document.RootElement.Clone();
    }
}

// A tool's usage-equivalent argument refusal (P10-27): CallTool answers it with JSON-RPC -32602 and this message.
internal sealed class McpInvalidParamsException(string message) : Exception(message);

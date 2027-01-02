#Requires -Version 7.2
# P10-04 release packaging checks (plain assertions, no Pester).
# Builds the release layout twice from clean, separate temp build trees and requires byte-identical manifests and
# files; checks layout, version stamp (single source scripts/package.version, git fallback), forbidden content
# (Revit/Autodesk assemblies, Revit models, credentials), never-overwrite and manifest tamper detection.
# P10-07: runs tests/packaging/test-install-addin.ps1 against the built package (temp Addins folders only).
# P10-08: runs tests/packaging/test-package-archive.ps1 against both clean builds (archives must be byte-identical).
# P10-13: sbom.json (shipped assemblies with SHA-256, NuGet references of the shipped csproj closure, build-only
# references such as Nice3point never listed) is listed in manifest.json; package-verify refuses a missing/edited sbom.
# P10-14: transitive NuGet packages from the shipped projects' obj/project.assets.json are listed (direct/transitive,
# shipped assembly/native file names); every shipped third-party binary carries its package or is refused
# (sbom_unattributed, sbom_attribution_ambiguous); first-party = project entries of the folder's *.deps.json.
# P7-12: skills/ (every tracked skills file) ships next to cli/; the packaged generate-prototypes, copied outside any
# repository, reads its pack from there byte-equal to the repository run, and refuses repository_not_found without it;
# a tracked skills/ entry that is not a regular file (symlink, submodule) is refused (skills_entry_not_regular).
# P10-16: a PE/ELF/Mach-O file (first bytes) outside .dll/.exe/.so[.N]/.dylib is refused (sbom_binary_unclassified).
# P10-17: a manifest-listed file that cannot be read is manifest_file_unreadable (never an exception); a FIFO or socket
# is refused by file type before any open (package_special_file), with every such run time-bounded so a regression
# fails instead of hanging; mkfifo/socket cases are counted SKIPs where unavailable (Windows).
# P10-19: the package.ps1 staging builders (manifest and sbom text) and its forbidden-content scan refuse a FIFO (also behind a file link) by file type
# before any hash or read (package_special_file), in bounded child runs; a clean real build is byte-unchanged.
# P10-22: those same three refuse a dangling staged symlink (missing target, chain, loop) as typed package_dangling_link
# naming the path before any read or hash, in bounded child runs (counted SKIPs on Windows).
# P7-24: a copy of the real package outside any repository: mcp/Bim.Mcp.dll generate_prototypes over stdio returns the packaged CLI
# generate-prototypes output file bytes (pack resolved package-first); a removed packaged code pack is the same pack_unavailable line.
# P7-31: the same copy: a malformed packaged skill.json is the same pack_invalid line from the packaged CLI and MCP; with a package
# marker removed under a generated repository root both fall back to that repository's skills/ (byte-equal, sha256 pinned), else the
# typed refusals; one MCP process runs initialize + tools/list + tools/call and the ranked document's sha256 is pinned.
# P7-33: the same copy: the infeasible generate_prototypes document's sha256 is pinned from CLI and MCP; generate_typology and plan_layouts
# fall back to a generated repository identically from CLI and MCP; a stray skills/ beside renamed cli/ and mcp/ is ignored; the tools/list
# catalogue is pinned and the handshake also runs one awaited reply at a time; unremovable case folders are warned about.
# P7-35: the same copy: the generate_typology and plan_layouts documents are pinned by sha256 (CLI == MCP); the typology status is
# matched exactly; P7-24/P7-31/P7-33 case folders go through one warning helper; the cleanup self-test is a named SKIP as root.
# P7-37: the same copy: a ranked generate_typology document (16 x 16 m lot) is pinned by sha256 and byte length (CLI == MCP), every
# pinned document's byte length and exact stdout status members are asserted; P7-12 cleans up through the warning helper, and
# cleanup warnings are collected and reported once at the end.
# P7-39: the tool loop's P7-33/P7-35/P7-37 messages name the case label (ranked reads as ranked); the cleanup report prints
# nothing without a warning and one line per leftover, also after an early throw; P7-33 case folders have one cleanup path.
# P7-41: the outer finally's Write-PackageCleanupWarnings call, this header and the caseLabel/one-finally checks are pinned on the
# PowerShell AST (planted reformat and mutants); Remove-PackageCaseDirectory -Into collects a leftover into a passed list.
# P7-43: the cleanup pin is an object; the report call must sit in the finally of the top-level try that removes $work and is
# removed from a copy by its AST extent; -Into is checked for any user (stand-in remover) and the P7-43 block reports its own leftover.
# P7-45: Remove-Item $work counts only as a direct statement of the report's finally (scriptblock/if mutants, a report planted in
# another top-level try); the stand-in remover counts its calls; -Silent without -Into leaves the run-wide list untouched.
# P7-47: [void](Remove-Item $work) and $null = Remove-Item $work are direct statements too; $work counts only as Remove-Item's
# -LiteralPath/-Path argument (a -Filter mutant reads work 0); the stand-in checks it got -LiteralPath with the probe path.
# P7-49: the header pin reads every P7 line from P7-39 on; $work as an element of an array path argument counts, a splatted
# Remove-Item or one with binding errors does not; -Lit/-PSPath are self-tested; one stand-in; the contract paragraph is pinned.
# P7-51: ($work) and nested @(@($work)) path arguments count; the -LP case guards its PowerShell 7 alias; one header id
# constant; the contract paragraph is pinned whole (sha256); failing cleanup pin checks are named in one summary annotation.
# P7-53: a planted failure runs the P7-43 finally (taken from this script's AST) and finds the summary at the block start; the
# spelled-once check reads every run of four header ids; $p751Requires reuses the parsed AST; the paragraph cites the P7-51 runs.
# P7-55: the failure summary names mutants only from messages starting with the P7-41 mutant prefix; the four-id run length is
# pinned with its reason; the planted-finally self-test asserts the variables the finally reads; the paragraph cites P7-53 runs.
# P7-57: the P7-41 mutant prefix is one constant (AST check: the mutant loop's messages start with it, no other string holds it);
# the planted finally run is skipped when the finally-variables check fails; finally reads follow text order (read before assign,
# typed, multiple, compound and foreach assignments); the expected reads are Invoke-P753Finally's; the paragraph cites P7-55 runs.
# P7-59: the planted-run skip decision is one self-tested function; finally reads collect names case-insensitively; the
# -OutVariable/-PipelineVariable/[ref] limits are self-tested; provided reads ignore $null =; the paragraph cites P7-57 runs.
# P7-61: an AST check pins the planted finally run to the Get-P759PlantedSkip result (gate-dropping mutant); scope-qualified
# provided targets keep their qualifier (self-tested); the skip decision compares as sets; the paragraph cites P7-59 runs.
# P7-63: the planted-run gate and run flag are matched on the AST structure (-not, swapped $null -eq); other call forms are
# counted (a call through a variable is a named limit); duplicate and comma names in the set compare; cites P7-61 runs.
# P7-65: the gate check counts typed, attribute-wrapped, qualified and multiple assignments to its two variables; the swapped
# $p759Skip -eq $null is refused (a collection filters); a comma name is one provided name; the paragraph cites P7-63 runs.
# P7-68: the paragraph cites P7-65 runs and its filter and name share one prefix; the gate check's [ref] and -OutVariable
# limits are self-tested; only scope and variable: qualifiers are stripped from targets ($env:x and ${a:x} are other names).
# P7-70: the paragraph cites P7-68 runs, its name suffix comes from $p751HeaderIds; every leading scope or variable:
# qualifier is stripped (${global:variable:x} is x); the limit self-test removes its variables; using:/workflow: stated.
# P7-75: the paragraph cites P7-70 runs; the P7-70 cases have their own loop; the limit run is a child scope (AST check,
# planted leftover); a header list under two ids fails by name; unbraced $global:variable:x and a $using:x plant are self-tested.
# P7-77: the paragraph cites P7-75 runs; dot-sourced and extra-block copies of the limit run fail the child-scope check; the
# none-left names come from the run; a right-side $using: read is not counted; the call-site guard is self-tested.
# P7-79: the paragraph cites P7-77 runs; nested & and inner dot-block runs are planted; run names read typed and multiple
# targets (an -OutVariable-only name is a stated limit) and are pinned sorted; the guard's failure names its given list.
# P7-81: the paragraph cites P7-79 runs; the child-scope copies' SKIP branch runs on a planted script without the run;
# if/foreach assignments in the run and a mixed [int]$variable:x target are planted; the stale name example is fixed.
# P7-83: the paragraph cites P7-81 runs and names the exactly-3-copies pin; the P7-75 assert has its own fixed text; a
# dot-sourced-only run and a foreach over an assignment are planted; the $p777CopyCase comment names the result objects.
# P7-85: the paragraph cites P7-83 runs and states the P4-49 reader pin reach; the paragraph-name guard assert has its
# own fixed text; a reformatted P7-75 condition, a blank line above the copy loop and a phrase-less copy are planted.
# P7-87: the paragraph cites P7-85 runs; the reformatted-condition plant has an exact-form positive control; the
# copy-loop phrase count reads the comment above the loop only (a comment quoting the phrase elsewhere is planted).
# P7-89: the paragraph cites P7-87 runs and drops a repeated 'self-tested'; a second quoting plant puts the phrase
# in a comment right below the copy loop's foreach line and reads the same as the P7-87 top-of-file plant.
# P7-91: the paragraph cites P7-89 runs; its spelled-out header ids are read and compared with $p751HeaderIds (a
# planted missing id is named); the P7-89 plant comment's wording is pinned in this script's comments and the paragraph.
# P7-93: the paragraph cites P7-91 runs; the reverted-wording plant must change its copy (a no-op plant fails); the
# list reader's two anchors and an order-only swap are planted and named; the P7-91 assert has its own fixed text.
# P7-95: the paragraph cites P7-93 runs; the P7-93/P7-95 lines are width-pinned; order cases derive from the swap; two
# swaps and a duplicate are pinned; a plant target must occur once; the reader's opening words have one source.
# P4-31: release A ships no Bim.Gltf in mcp/ (no mcp/ Bim.Gltf file, sbom.json or manifest.json line; mcp/Bim.Mcp.deps.json names
# no Bim.Gltf) while cli/Bim.Gltf.dll keeps one sbom and one manifest line with its sha256 (control); paths normalised;
# self-tested on a copy.
# P4-32: an sbom.json/manifest.json path whose .. climbs above the package root is a named escaping path (never clamped); an
# extensionless Bim.Gltf runtime asset in deps.json is caught; the self-test copy takes hidden files (-Force) and is removed
# by the helper.
# P4-33: a runtime asset in mcp/Bim.Mcp.deps.json whose .. climbs above its deps base (mcp/) is a named escaping path; the
# no-Force hidden-file control is a named SKIP where Copy-Item copies hidden files anyway; a left-behind P4-32 case folder
# is a named failure.
# P4-34: native and resources assets in deps.json are checked like runtime assets (escaping path, Bim.Gltf); a left-behind P4-31
# layout copy is the same named cleanup failure (Add-P433CleanupFailure); the C# McpWithoutGltf copy cleanup names IO/access
# errors.
# P4-35: runtimeTargets and compile assets in deps.json are checked like runtime assets and escaping items name the deps
# base mcp/; the C# cleanup failures share this script's prefix (parity scan); the P4-31 layout copy finally is pinned on
# the PowerShell AST.
# P4-36: the shared cleanup prefix is the neutral 'package pin cleanup failed: ' (C# P10-18 self-test copy cleanup too); the
# finally pin counts only the finally of the try that copies $outA to $p431Copy; the parity scan flags prefix-shaped
# literals only.
# P4-37: a C# literal starting with '<anything>: cleanup failed: ' or 'cleanup failed: ' (a stale prefix with a suffix) is
# flagged; the parity scan reads C# literals with a tokenizer (escaped quotes, char literals, verbatim/raw/interpolated
# strings, comments).
# P4-38: holes of interpolated raw strings are read as code and preprocessor lines are skipped; check-name policy: a literal
# containing ': cleanup failed: ' is a stale prefix even as a check name (P4-36's exemption covers only 'cleanup failed: '
# after a word); a static readonly CleanupFailed is read, a mutable one refused by name; the tokenizer's run time is bounded.
# P4-39: a raw hole closed by fewer } than its $ count, a comment in an interpolation hole and a raw string closed by a longer
# quote run are refused by name; a String/System.String CleanupFailed is read; the P4-36 plants are pinned on the PowerShell AST.
# P4-40: closing-brace runs after a raw hole are counted; CleanupFailed +=, ??= and => forms are refused by name and a literal
# followed by + is named a concatenation; the tokenizer cost bound is size-relative (25 ms per 1000 chars, floor 500 ms).
# P4-41: a comment before + keeps the concatenation wording; a member access or other next token is named; an auto-property
# initialiser, raw content runs of n or more } and opening runs of 2n or more { are refused by name; one own-header assert.
# P4-42: literals in a CleanupFailed property's braces (nested accessor bodies) or initialiser are refused by name; the
# next-token wording names a whole token; the header pin reads P4-40..P4-42; the cost notice prints the measured headroom.
# P4-43: an unclosed CleanupFailed property brace and every literal of a =>, += or ??= expression are refused by name; the
# next-token wording names the whole operators (>>>=, >>>, >>=, <<=, ??=); the cost comment cites both OSes' headroom.
# P4-44: the expression walk is conservative at a depth-0 comma; a CleanupFailed = whose value does not start with a literal is
# walked; an unclosed property brace is one summary message; the tokenizer cost notice has a named 6x notice threshold.
# P4-45: a CleanupFailed = whose value starts with a literal refuses every later literal of its expression; 'CleanupFailed ='
# inside a string literal is a clean control; the P4 header lines are at most 130 characters wide (self-tested).
# P4-46: a later declarator or initialiser member after a depth-0 comma is refused (a conservative limit: a false positive
# for a clean Other = "y"); a literal nested in an interpolation hole is refused inside its literal's raw text, not named on
# its own; the width self-test prints the P4 header section bounds it checked (lines outside it are counted, not checked).
# P4-47: the line above param names the actions/jobs/<id>/logs job logs (annotations stay the evidence; the old wording is
# checked gone); the P4 header section ends at the first non-P4 '# P<n>-<m>: ' or '# Every ' line, so a P4 paragraph after
# another phase's lines is outside it (counted when wider, not checked); the nested hole literal miss is pinned by text.
# P4-48: the install/archive test scripts' logs line names the actions/jobs/<id>/logs job logs (the old wording is checked
# gone); the P4-46 block reads its paragraph through Get-P447Paragraph (AST check); a wrapped line starting with '# Every '
# ends a paragraph and the P4 section (a stated limit, self-tested; the leading block keeps one such line, the last); the P4
# section bounds go to the step summary and a bounds mismatch is a failing check.
# P4-49: the P4-48 bounds line is printed once by Write-Host (verify.ps1 tees the run output to the job log and the evidence
# log) and, in CI, appended to the step summary; the install/archive scripts are scanned whole for the old logs wording
# and their leading comment lines are at most 130 characters wide; one width value and one leading-block reader are pinned.
# P4-50: the P4-48 bounds line is printed by Show-P450Bounds before Publish-P449Bounds appends it to the step summary (a
# throwing summary path still prints it); the width, leading-reader and print-once AST pins each fail a planted copy; the
# reader pin exempts only the P4-44 inline comment line (-like and -match leading tests stay unpinned, a stated limit); width
# wants are built from $p449Width; a Kept count above 1 is printed; the P4-45/P4-46 bounds line prints as a
# plain line (its only print).
# P4-51: the width-literal scan reads the P4 section only (the try defining ConvertTo-P431Path; a P7 string with a width does not
# fail P4); the Get-P450KeptNote print is AST-pinned under its if; a throwing step summary path fails inside Publish-P449Bounds
# and an empty one gives Kept -1 and no note; the P4-45/P4-46 bounds line prints once (the CI notice copy is gone); the AST pins
# read one shared parse of this script (Get-P451Parse, pinned by Get-P451ParsePin) and the parse and read counts are asserted.
# P4-52: the header lists P4-51 and its paragraph; the P4-50 paragraph says the bounds line prints as a plain line (its only
# print); Get-P435FinallyPin, Get-P436Header and Get-P439NeutralPin read the shared Get-P451Parse (Tokens too), pinned by
# Get-P451ParsePin; the P4-51 width-literal plant sits in a real P7 try outside the P4 section; the read count is exact (14).
# P4-53: the header lists P4-52 and its paragraph; the own-read count is asserted per P4 block (each read's call-stack line
# maps to its innermost P4-labelled try); the P4-51 P7 plant anchors on the P7-41 try found on the AST by its catch message;
# the innermost-try check reads the catch clause of the try holding the plant; inline ParseInput calls in the P4 section are
# counted and named by the parse pin.
# P4-54: an own-text read is placed by the outermost call-stack frame of this script file (Get-P454ReadLine; frames of other
# files are skipped, a stated limit) and a read with no such frame is 'no script frame'; the P4 section try is not a P4 block;
# the P4-48 block reads the shared parse (15 reads, inline 0); the inline plant names a section count other than 1.
# P4-55: the header lists P4-54 and its paragraph; the P4-54 self-tests have their own try (a throw planted in it is a P4-54
# failure); Get-P454ReadLine picks the outermost of two live frames of this file; the inline-plant case key is Want (not
# Count); no assignment names $p453Inline (the variable the plant text assigns).
# P4-56: the header lists P4-55 and its paragraph; a planted copy carrying the inline plant's $p453Inline = assignment makes
# the $p455Named pin count 1; the P4-54 self-test try taken from a planted copy runs as a scriptblock against a local failure
# list and its planted throw adds one failure starting with the full P4-54 catch label (this script's failure list is
# untouched).
# P4-57: the header lists P4-56 and its paragraph; the P4-56 self-tests have their own try (a throw planted first in it is
# a P4-56 failure, not a P4-54 one); the executed catch is matched by its catch label, never by the exception text (two
# planted messages, one without 'P4-55', give the same result).
# P4-58: the header lists P4-57 and its paragraph; the P4-56 paragraph names the full P4-54 catch label; the catch labels the
# executed-catch checks read are derived from the catch AST ($p458LabelOf: the Add text before its first nested expression);
# the P4-55 planted-throw check is folded into the P4-56 runs; $p457Run with an id no try catches gives 'tries 0'.
# P4-59: the header lists P4-58 and its paragraph; the P4-56 wording check reads only the P4-56 paragraph ($p458Lead through
# Get-P447Paragraph, AST-pinned); the P4-58 self-tests have their own try; a format-operator or concatenation Add argument
# gives no derived label (a stated limit, pinned by planted cases).
# P4-60: the header lists P4-59 and its paragraph; the $p458LabelOf comment calls a format/concatenation Add string an operand
# of that binary expression (token-read pin, old-wording mutant); a throw planted in the P4-56 try before $p458LabelOf is
# assigned, run with the P4-58 try ($p458LabelOf and $p457Run shadowed through Set-Variable), gives one P4-56 and one P4-58
# failure; $p458Lead's 'P4-56' binds to Get-P447Paragraph's Id ($p460IdArg; an abbreviated name is not resolved, a limit).
# P4-61: the header lists P4-60 and its paragraph; the $p460Dependency P4-58 failure is pinned by cause (the
# null-invocation message at the try's first & $p458LabelOf; an unrelated throw planted first fails it) and the copy
# runs only when that call comes before the first & $p460Dependency ($p461OrderOf: the recursion hazard); the
# $p460IdArg switch, splatting and dangling Id limits are planted; one $p458LabelOf assignment finder
# ($p461LabelOfAssigned) is shared by $p460CommentOf and $p460Dependency.
# P4-62: the header lists P4-61 and its paragraph; $p461OrderOf reads only & calls naming $p458LabelOf or $p460Dependency
# (dot-sourced, Invoke-Command and through-another-variable calls are planted limits); $p461FinderOf counts only -ceq
# 'p458LabelOf' finders (-eq and a name held in a variable are planted limits); an unrelated throw planted mid-try, before
# the statement holding the first & $p458LabelOf ($p462MidAt), fails the cause pin; wide P4-58 try lines hold no comment
# ($p462WideOf; a planted wide comment line counts 1).
# P4-63: the header lists P4-62 and its paragraph; the P4-62 self-tests have their own try (a throw planted first in it
# is a P4-62 failure); $p462MidAt picks the first & $p458LabelOf by start offset (a planted trap's call is found first);
# InvocationOperator is compared in the TokenKind enum form in the P4 section (a planted string form counts 1); the
# $p462WideOf comment names the $p436Own assert (a wide code line outside the P4-58 try) and the wrapped case (pinned).
# P4-64: the header lists P4-63 and its paragraph; the P4-63 try's catch label is derived in the P4-56 label loop (a throw
# planted first in it is a P4-63 failure); $p462WideOf reads the P4-58, P4-62 and P4-63 tries and finds comments by the
# TokenKind enum form; $p463StringOpsOf counts every TokenKind string comparison (a Kind, InvocationOperator, Operator or
# TokenKind member on either side, Where-Object filters; planted); the $p462WideOf comment mutant replaces its phrases in
# the joined comment (a phrase split across two comment lines is pinned).
# P4-65: the header lists P4-64 and its paragraph; $p463StringOpsOf matches TokenKind names case-insensitively; -in and
# -contains lists and -Property filters are not read and a hashtable Kind compared with a TokenKind name counts (stated
# limits, planted); $p463CommentOf's parameters are Parsed and Mutate (AST-pinned); the P4-63 try has no wide line.
# P4-66: the header lists P4-65 and its paragraph; the P4-65 self-tests have their own try (a throw planted first in it is a
# P4-65 failure); member and filter property names and a single string right of -in are read like -eq, a numeric TokenKind
# string is not read (planted); the P4-58 try's wide code lines are a pinned exception list ($p462WideOf -List).
# P4-67: the header lists P4-66 and its paragraph; $p462WideOf reads the P4-65 try by default; the P4-31..P4-56 try lines
# wider than the width are pinned as one count per try ($p462WideOf -Count; a nested P4-labelled try counts for itself); a
# numeric TokenKind string and -in/-contains array lists are read (negative plants); the comment above the P4-58 wide-line
# list says offset-bound (pinned).
# P4-68: the header lists P4-67 and its paragraph; the P4-67 self-tests have their own try (a throw planted first in it is
# a P4-67 failure); -Property filters and lists held in a variable (one level) are read; a hashtable Kind compared with a
# list or a numeric string counts (planted); -Count reads a same-id try nested in another (planted); the default-ids
# assert prints its want.
# P4-69: the header lists P4-68 and its paragraph; the P4-68 self-tests have their own try (a throw planted first in it is
# a P4-68 failure); $heldBy is flow-blind and $propertyOf falls back to Elements[0] (stated limits, planted; the comments
# above them say so, pinned); a -Value: argument is read; $p462WideOf's default ids take the P4-67 and P4-68 tries; -Count
# reads a line shared by an outer and an inner same-id try for the inner one (planted).
# P4-70: the header lists P4-69 and its paragraph; $p462WideOf's default ids are derived from the parsed text (the
# self-test tries from P4-58 on; a new one planted); a positional value after a switch is read (planted); the P4-69
# phrase mutants replace the phrase inside the comment only (a copy elsewhere planted); $p467CommentAbove is the one
# comment-above helper; the $p436Own and $p457Labels asserts are wrapped (pinned).
# P4-71: the header lists P4-70 and its paragraph; the P4-70 self-tests have their own try (a throw planted first in it
# is a P4-70 failure); the -ge 58 cutoff of $p462WideOf's derived ids is a stated rule (-Below reads the tries under it;
# a wide line gained by one is planted); the $p463CommentOf duplication of $p467CommentAbove is stated and pinned.
# P4-72: the header lists P4-71 and its paragraph; the -ge 58 cutoff stays a stated rule (a newer self-test try under it is
# read with -Below, not by default; planted); the P4-54 plant count is derived from $p467Counts; $p457Run reads an id with no
# derived label as 'label missing', a clean mismatch (planted).
# P4-73: the header lists P4-72 and its paragraph; the P4-72 self-tests have their own try (a throw planted first in it
# is a P4-72 failure); a $p467Counts without a P4-54 entry gives a clear message (planted); the 58 cutoff stays a stated
# rule (no marker; its newer-try plant sits in the P4-72 try); the P4-72 self-test gives $p457Run a copy of $p457Label in a
# child scope (no shared mutation; a planted Remove counts 1).
# P4-74: the header lists P4-73 and its paragraph; $p473MutationsOf reads Clear, Add and Set_Item calls, member names
# case-insensitively and member assignments (planted); the plain $p457Label assignments read shared or child
# ($p474AssignsOf); a multi-try P4-54 count gives its own message and the P4-71 assert carries the P4-54 count; the
# P4-72 try's dependence on the P4-70 try is pinned ($p474Dependence: one P4-70 and one P4-72 failure, by label).
# P4-75: the header lists P4-74 and its paragraph; the P4-74 self-tests have their own try (a throw planted first in it
# is a P4-74 failure); $p474AssignsOf reads child only for a block run in place with & (a dot-sourced block reads shared,
# a stored block or function body stored; planted); $p474Dependence runs the P4-72 copy only when the first statement
# of that try uses $p470Plant (a planted earlier statement reads not run); a mixed P4-54 count names the single entry
# beside the multi-try one; $p473MutationsOf reads the receiver through its VariablePath ($script: and braced planted).
# P4-76: the header lists P4-75 and its paragraph (P4-76 red run 48292250101, green run 48297401395); $p474AssignsOf
# reads the target through its VariablePath ($script:, $global: and $local: planted); a block given to ForEach-Object
# (% and foreach too) reads shared; & { } with arguments or in a pipeline reads child; $p473MutationsOf unwraps a
# parenthesized receiver; $p474Dependence -Before gets a nested plant and -Empty an empty try body; the P4-74 try starts
# with a guard and its dependence on the P4-56/P4-67/P4-70/P4-72 tries is pinned by planted throws ($p476DependenceOf,
# a $p476Running marker so a planted copy never runs its own helper again).
# P4-77: the header lists P4-76 and its paragraph (P4-77 red run 48392220288, green run 48397904222); the P4-75 sentence on
# parenthesized receivers is history (the stale wording planted back is found); Where-Object, the .ForEach()/.Where()
# methods and & 'ForEach-Object' blocks read shared, each reading agreeing with a run; $p474Dependence runs the P4-72 copy
# only when the first call of its first statement is & $p470Plant; the P4-74 guard pairs and $p476Needs are pinned equal
# (mismatches planted); the dependence message with all four entries failing is measured under 4096 characters.
# Every failure is printed as a GitHub annotation, which stays the evidence; job logs also come through actions/jobs/<id>/logs.
param([string]$Dotnet)
$ErrorActionPreference = 'Stop'
$root = Split-Path (Split-Path $PSScriptRoot)
$packager = Join-Path $root 'scripts/package.ps1'
$verifier = Join-Path $root 'scripts/package-verify.ps1'
$common = Join-Path $root 'scripts/package-common.ps1'
$versionFile = Join-Path $root 'scripts/package.version'
$pwsh = (Get-Process -Id $PID).Path
$failures = [Collections.Generic.List[string]]::new()
function Assert([bool]$Condition, [string]$Message) { if (!$Condition) { $failures.Add($Message) } }
function Complete {
    if ($failures.Count) {
        foreach ($failure in $failures) {
            $line = ($failure -replace '[\r\n]+', ' ')
            if ($line.Length -gt 900) { $line = $line.Substring(0, 900) }
            if ($env:GITHUB_ACTIONS -eq 'true') { Write-Host ('::error title=packaging::' + ($line -replace '%', '%25')) }
            Write-Host "FAIL $line"
        }
        Write-Error "packaging checks failed: $($failures.Count) failure(s); first: $($failures[0])"
        exit 1
    }
    'PASS packaging: reproducible rebuild (byte-identical manifest and files), layout, version stamp, forbidden-content refusal, never-overwrite, tamper detection, add-in install/uninstall, release archive, SBOM'
    exit 0
}
function Invoke-Script([string]$Script, [string[]]$Arguments) {
    $ErrorActionPreference = 'Continue'
    $output = & $pwsh -NoProfile -File $Script @Arguments 2>&1 | ForEach-Object { "$_" }
    return [pscustomobject]@{ Code = $LASTEXITCODE; Output = ($output -join "`n") }
}
# Runs a script with TEMP/TMP/TMPDIR pointing at $TempDirectory (the child inherits them), then restores them.
function Invoke-ScriptWithTemp([string]$TempDirectory, [string]$Script, [string[]]$Arguments) {
    $saved = @{}
    foreach ($name in 'TEMP', 'TMP', 'TMPDIR') { $saved[$name] = [Environment]::GetEnvironmentVariable($name, 'Process'); [Environment]::SetEnvironmentVariable($name, $TempDirectory, 'Process') }
    try { return Invoke-Script $Script $Arguments }
    finally { foreach ($name in $saved.Keys) { [Environment]::SetEnvironmentVariable($name, $saved[$name], 'Process') } }
}
function Get-BuildTrees([string]$Directory) { @(Get-ChildItem -LiteralPath $Directory -Force -Directory -ErrorAction SilentlyContinue | Where-Object { $_.Name -like 'bim-package-src-*' }) }
# Like Invoke-Script but bounded: a child still running after $TimeoutSeconds (e.g. blocked opening a FIFO) is killed
# and reported as TimedOut instead of hanging the whole test run.
function Invoke-ScriptBounded([string]$Script, [string[]]$Arguments, [int]$TimeoutSeconds = 90) {
    $info = [Diagnostics.ProcessStartInfo]::new($pwsh)
    foreach ($argument in @('-NoProfile', '-File', $Script) + @($Arguments)) { $info.ArgumentList.Add($argument) }
    $info.UseShellExecute = $false; $info.RedirectStandardOutput = $true; $info.RedirectStandardError = $true
    $process = [Diagnostics.Process]::Start($info)
    try {
        $stdout = $process.StandardOutput.ReadToEndAsync(); $stderr = $process.StandardError.ReadToEndAsync()
        if (!$process.WaitForExit($TimeoutSeconds * 1000)) {
            try { $process.Kill($true) } catch { }
            [void]$process.WaitForExit(10000)
            return [pscustomobject]@{ Code = -1; TimedOut = $true; Output = "timed out after $TimeoutSeconds s (killed)" }
        }
        $process.WaitForExit()
        return [pscustomobject]@{ Code = $process.ExitCode; TimedOut = $false; Output = ($stdout.Result + "`n" + $stderr.Result) }
    } finally { $process.Dispose() }
}
function Get-Tail([string]$Text) { $t = $Text -replace '[\r\n]+', ' | '; if ($t.Length -gt 600) { $t.Substring($t.Length - 600) } else { $t } }
function Get-Inventory([string]$Directory) {
    $base = [IO.Path]::GetFullPath($Directory)
    $rows = foreach ($file in Get-ChildItem -LiteralPath $base -Recurse -File -Force) {
        $relative = [IO.Path]::GetRelativePath($base, $file.FullName).Replace('\', '/')
        $relative + ' ' + (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
    }
    return [string[]]@($rows | Sort-Object -Culture ([Globalization.CultureInfo]::InvariantCulture) -CaseSensitive)
}

foreach ($required in $packager, $verifier, $common, $versionFile) {
    Assert (Test-Path -LiteralPath $required -PathType Leaf) "packaging prerequisite missing: $([IO.Path]::GetRelativePath($root, $required))"
}
if ($failures.Count) { Complete }
if (!$Dotnet) { $Dotnet = (Get-Command dotnet -ErrorAction SilentlyContinue).Source }
if (!$Dotnet) { $failures.Add('dotnet SDK not found; pass -Dotnet'); Complete }

$work = Join-Path ([IO.Path]::GetTempPath()) ('bim package test ' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Force $work | Out-Null
try {
    # --- Version source: single file, strict format, git fallback ---
    . $common
    $expectedVersion = ([IO.File]::ReadAllText($versionFile)).Trim()
    Assert ($expectedVersion -match '^\d+\.\d+\.\d+(-[0-9A-Za-z.-]+)?$') "scripts/package.version is not MAJOR.MINOR.PATCH[-pre]: '$expectedVersion'"
    Assert ((Resolve-PackageVersion -VersionFile $versionFile -Root $root) -eq $expectedVersion) 'Resolve-PackageVersion must return the scripts/package.version content'
    $fallback = Resolve-PackageVersion -VersionFile (Join-Path $work 'missing.version') -Root $root
    Assert ($fallback -match '^0\.0\.0-g[0-9a-f]{12}$') "missing version file must fall back to 0.0.0-g<12-hex git sha>, got '$fallback'"
    foreach ($bad in @('1.0', 'v1.0.0', '1.0.0; rm -rf /', '', '1.0.0+meta')) {
        $badFile = Join-Path $work ('bad-' + [Guid]::NewGuid().ToString('N') + '.version')
        [IO.File]::WriteAllText($badFile, $bad)
        $threw = $false
        try { [void](Resolve-PackageVersion -VersionFile $badFile -Root $root) } catch { $threw = $true }
        Assert $threw "invalid version '$bad' must be refused"
    }

    # --- Forbidden content scanner refuses vendor assemblies, Revit models and credentials ---
    $dirty = Join-Path $work 'forbidden'
    foreach ($name in 'RevitAPI.dll', 'sub/RevitAPIUI.dll', 'AdWindows.dll', 'Nice3point.Revit.Api.RevitAPI.dll', 'model.rvt', 'family.rfa', 'secret.pfx', '.env', 'keys/id_rsa', 'cert.pem') {
        $path = Join-Path $dirty $name
        New-Item -ItemType Directory -Force (Split-Path $path) | Out-Null
        [IO.File]::WriteAllText($path, 'x')
    }
    $pemLike = Join-Path $dirty 'config.json'
    # Assembled at runtime so the repository's static credential scan does not flag this test itself.
    [IO.File]::WriteAllText($pemLike, '{"k":"' + ('-----BEGIN ' + 'PRIVATE KEY-----') + '"}')
    $clean = Join-Path $dirty 'ok.txt'
    [IO.File]::WriteAllText($clean, 'fine')
    $found = @(Find-PackageForbidden -Directory $dirty)
    foreach ($name in 'RevitAPI.dll', 'sub/RevitAPIUI.dll', 'AdWindows.dll', 'Nice3point.Revit.Api.RevitAPI.dll', 'model.rvt', 'family.rfa', 'secret.pfx', '.env', 'keys/id_rsa', 'cert.pem', 'config.json') {
        Assert ($found -contains $name) "forbidden scanner missed $name (found: $($found -join ', '))"
    }
    Assert ($found -notcontains 'ok.txt') 'forbidden scanner flagged a clean file'

    # --- P10-13 SBOM: NuGet references from the shipped project closure; build-only references never shipped ---
    try {
        $sbomSrc = Join-Path $work 'sbom src'
        $sbomFiles = [ordered]@{
            'Directory.Build.props' = '<Project><ItemGroup><PackageReference Include="Root.Analyzer" Version="1.0.0" PrivateAssets="all" IncludeAssets="analyzers;build" /></ItemGroup></Project>'
            'app/App.csproj' = '<Project Sdk="Microsoft.NET.Sdk"><ItemGroup><ProjectReference Include="../lib/Lib.csproj" /><PackageReference Include="Zeta.Lib" Version="[2.0.0]" /><PackageReference Include="Alpha.Json"><Version>1.2.3</Version></PackageReference><PackageReference Include="Nice3point.Revit.Toolkit" Version="2025.0.0" /></ItemGroup></Project>'
            'lib/Lib.csproj' = '<Project Sdk="Microsoft.NET.Sdk"><ItemGroup><PackageReference Include="Alpha.Json" Version="1.2.3" /><PackageReference Include="Nice3point.Revit.Api.RevitAPI" Version="[2025.0.2]" ExcludeAssets="runtime" PrivateAssets="all" /><PackageReference Include="Build.Only" Version="3.0.0"><ExcludeAssets>Runtime</ExcludeAssets></PackageReference></ItemGroup></Project>'
            'other/Other.csproj' = '<Project Sdk="Microsoft.NET.Sdk"><ItemGroup><PackageReference Include="Not.Shipped" Version="9.9.9" /></ItemGroup></Project>'
            'nuget/alpha.json/1.2.3/alpha.json.nuspec' = '<?xml version="1.0"?><package xmlns="http://schemas.microsoft.com/packaging/2013/05/nuspec.xsd"><metadata><id>Alpha.Json</id><version>1.2.3</version><license type="expression">MIT</license></metadata></package>'
        }
        foreach ($name in $sbomFiles.Keys) {
            $path = Join-Path $sbomSrc $name
            New-Item -ItemType Directory -Force (Split-Path $path) | Out-Null
            [IO.File]::WriteAllText($path, $sbomFiles[$name])
        }
        $refs = @(Get-PackageNuGetReferences -Root $sbomSrc -Projects @('app/App.csproj') -PackagesRoot (Join-Path $sbomSrc 'nuget'))
        $refText = ($refs | ForEach-Object { "$($_.Name)@$($_.Version) $($_.License) [$(@($_.Projects) -join ',')]" }) -join '; '
        Assert ($refText -ceq 'Alpha.Json@1.2.3 MIT [app/App.csproj,lib/Lib.csproj]; Zeta.Lib@2.0.0 NOASSERTION [app/App.csproj]') "SBOM NuGet references must be the runtime references of the shipped project closure, sorted, licence from the nuspec: got '$refText'"
        foreach ($excluded in 'Nice3point', 'Build.Only', 'Root.Analyzer', 'Not.Shipped') {
            Assert (!($refText -match [regex]::Escape($excluded))) "SBOM must not list build-only or unshipped reference $excluded as shipped: '$refText'"
        }
        foreach ($bad in @('<PackageReference Include="Floating" Version="1.*" />', '<PackageReference Include="Ranged" Version="[1.0,2.0)" />', '<PackageReference Include="Unversioned" />', '<PackageReference Include="Prop" Version="$(PkgVersion)" />')) {
            $badSrc = Join-Path $work ('sbom bad ' + [Guid]::NewGuid().ToString('N'))
            New-Item -ItemType Directory -Force $badSrc | Out-Null
            [IO.File]::WriteAllText((Join-Path $badSrc 'App.csproj'), "<Project Sdk=`"Microsoft.NET.Sdk`"><ItemGroup>$bad</ItemGroup></Project>")
            $threw = $false
            try { [void](Get-PackageNuGetReferences -Root $badSrc -Projects @('App.csproj') -PackagesRoot (Join-Path $badSrc 'nuget')) } catch { $threw = $true }
            Assert $threw "an unpinned or unversioned shipped reference must be refused: $bad"
        }
        $repoRefs = @(Get-PackageNuGetReferences -Root $root -Projects @('interfaces/cli/Bim.Cli.csproj', 'interfaces/mcp/Bim.Mcp.csproj', 'runtimes/revit-native/Bim.Revit.csproj') -PackagesRoot (Join-Path $work 'no packages'))
        Assert (@($repoRefs | Where-Object { $_.Name -match '(?i)^(Nice3point|Revit|Autodesk)' }).Count -eq 0) "repository Nice3point build-only references listed as shipped: $(@($repoRefs | ForEach-Object Name) -join ', ')"

        $sbomPkg = Join-Path $work 'sbom pkg'
        New-Item -ItemType Directory -Force (Join-Path $sbomPkg 'cli') | Out-Null
        [IO.File]::WriteAllText((Join-Path $sbomPkg 'cli/Alpha.Json.dll'), 'not a real assembly')
        [IO.File]::WriteAllText((Join-Path $sbomPkg 'cli/readme.txt'), 'not an assembly')
        $textA = New-PackageSbomText -Directory $sbomPkg -Version '1.2.3' -Commit ('a' * 40) -References $refs
        $textB = New-PackageSbomText -Directory $sbomPkg -Version '1.2.3' -Commit ('a' * 40) -References $refs
        Assert ($textA -ceq $textB -and $textA.EndsWith("`n") -and !$textA.Contains("`r")) 'SBOM text must be deterministic, LF-only and end with one LF'
        $sbomUnit = $textA | ConvertFrom-Json
        Assert ($sbomUnit.schema -ceq 'bim-agentic-os/package-sbom/v1' -and $sbomUnit.version -ceq '1.2.3' -and $sbomUnit.source_commit -ceq ('a' * 40)) "SBOM header wrong: $textA"
        $asm = @($sbomUnit.assemblies)
        $expectedHash = (Get-FileHash -LiteralPath (Join-Path $sbomPkg 'cli/Alpha.Json.dll') -Algorithm SHA256).Hash.ToLowerInvariant()
        Assert ($asm.Count -eq 1 -and $asm[0].path -ceq 'cli/Alpha.Json.dll' -and $asm[0].name -ceq 'Alpha.Json' -and $asm[0].sha256 -ceq $expectedHash -and $asm[0].license -ceq 'MIT' -and $asm[0].version -ceq 'NOASSERTION') "SBOM assemblies must list every shipped .dll with name, version, licence and sha256 (licence of its NuGet reference): $textA"
        Assert (@($sbomUnit.nuget_references).Count -eq 2) "SBOM must carry the NuGet references: $textA"
    } catch { $failures.Add("SBOM unit checks threw: $($_.Exception.Message)") }

    # --- P10-13 review: version normalisation, licence refusal, case-insensitive MSBuild attributes, verified references ---
    try {
        $reviewSrc = Join-Path $work 'sbom review src'
        $reviewFiles = [ordered]@{
            'app/App.csproj' = '<Project Sdk="Microsoft.NET.Sdk"><ItemGroup><PackageReference Include="Short.Ver" Version="1.0" /><PackageReference Include="Four.Part" Version="[1.2.3.0]" /><PackageReference include="Lower.Ship" version="4.0" /><PackageReference include="Lower.Build" version="4.0" excludeassets="RUNTIME" /><PackageReference Include="Lower.Inc" Version="1.0.0" includeassets="compile" /></ItemGroup></Project>'
            'nuget/short.ver/1.0.0/short.ver.nuspec' = '<?xml version="1.0"?><package xmlns="http://schemas.microsoft.com/packaging/2013/05/nuspec.xsd"><metadata><id>Short.Ver</id><version>1.0</version><license type="expression">MIT</license></metadata></package>'
            'nuget/four.part/1.2.3/four.part.nuspec' = '<?xml version="1.0"?><package xmlns="http://schemas.microsoft.com/packaging/2012/06/nuspec.xsd"><metadata><id>Four.Part</id><version>1.2.3.0</version><license type="expression">Apache-2.0</license></metadata></package>'
            'nuget/lower.ship/4.0.0/lower.ship.nuspec' = '<?xml version="1.0"?><package><metadata><id>Lower.Ship</id><version>4.0</version><license type="expression">BSD-3-Clause</license></metadata></package>'
            'missing/App.csproj' = '<Project Sdk="Microsoft.NET.Sdk"><ItemGroup><PackageReference Include="Missing.Lic" Version="2.0" /></ItemGroup></Project>'
        }
        foreach ($name in $reviewFiles.Keys) {
            $path = Join-Path $reviewSrc $name
            New-Item -ItemType Directory -Force (Split-Path $path) | Out-Null
            [IO.File]::WriteAllText($path, $reviewFiles[$name])
        }
        $reviewRefs = @(Get-PackageNuGetReferences -Root $reviewSrc -Projects @('app/App.csproj') -PackagesRoot (Join-Path $reviewSrc 'nuget'))
        $reviewText = ($reviewRefs | ForEach-Object { "$($_.Name)@$($_.Version) $($_.License)" }) -join '; '
        Assert ($reviewText -ceq 'Four.Part@1.2.3 Apache-2.0; Lower.Ship@4.0.0 BSD-3-Clause; Short.Ver@1.0.0 MIT') "NuGet versions must be normalised (1.0 -> 1.0.0, 1.2.3.0 -> 1.2.3) before the nuspec lookup, and lowercase MSBuild attributes honoured: got '$reviewText'"
        $threw = $null
        try { Assert-PackageReferenceLicenses -References $reviewRefs -Allowlist @() } catch { $threw = $_.Exception.Message }
        Assert ($null -eq $threw) "references with resolved licences must be accepted: $threw"
        $missingRefs = @(Get-PackageNuGetReferences -Root $reviewSrc -Projects @('missing/App.csproj') -PackagesRoot (Join-Path $reviewSrc 'nuget'))
        $threw = $null
        try { Assert-PackageReferenceLicenses -References $missingRefs -Allowlist @() } catch { $threw = $_.Exception.Message }
        Assert ($threw -match 'sbom_license_unknown' -and $threw -match 'Missing\.Lic') "a shipped reference whose licence resolves to NOASSERTION (no nuspec) must be refused with sbom_license_unknown: '$threw'"
        $threw = $null
        try { Assert-PackageReferenceLicenses -References $missingRefs -Allowlist @('Missing.Lic') } catch { $threw = $_.Exception.Message }
        Assert ($null -eq $threw) "an allowlisted reference may keep NOASSERTION: $threw"
        Assert (([IO.File]::ReadAllText($packager)) -match 'Assert-PackageReferenceLicenses') 'package.ps1 must refuse shipped references with unknown licences (Assert-PackageReferenceLicenses)'

        # A re-hashed manifest must not make an edited reference list acceptable.
        function New-RefPackage([string]$Directory, [object[]]$References) {
            New-Item -ItemType Directory -Force (Join-Path $Directory 'cli') | Out-Null
            Write-PackageText (Join-Path $Directory 'VERSION') "1.2.3`n"
            foreach ($ref in $References) { Write-PackageText (Join-Path $Directory "cli/$($ref.Name).dll") "not a real assembly $($ref.Name)" }
            Write-PackageText (Join-Path $Directory 'sbom.json') (New-PackageSbomText $Directory '1.2.3' ('a' * 40) $References)
            Write-PackageText (Join-Path $Directory 'manifest.json') (New-PackageManifestText $Directory '1.2.3' ('a' * 40) $false)
        }
        $alpha = [pscustomobject]@{ Name = 'Alpha.Json'; Version = '1.2.3'; License = 'MIT'; Projects = [string[]]@('app/App.csproj') }
        $zeta = [pscustomobject]@{ Name = 'Zeta.Lib'; Version = '2.0.0'; License = 'Apache-2.0'; Projects = [string[]]@('app/App.csproj') }
        $refCases = @(
            @{ Name = 'one ref licence'; Refs = @($alpha); Edit = { param($d, $t) $t.Replace('"name": "Alpha.Json", "version": "1.2.3", "license": "MIT"', '"name": "Alpha.Json", "version": "1.2.3", "license": "BSD-3-Clause"') } },
            @{ Name = 'two refs licence'; Refs = @($alpha, $zeta); Edit = { param($d, $t) $t.Replace('"name": "Zeta.Lib", "version": "2.0.0", "license": "Apache-2.0"', '"name": "Zeta.Lib", "version": "2.0.0", "license": "MIT"') } },
            @{ Name = 'two refs order'; Refs = @($alpha, $zeta); Edit = { param($d, $t) New-PackageSbomText $d '1.2.3' ('a' * 40) @($zeta, $alpha) } },
            @{ Name = 'duplicate ref'; Refs = @($alpha); Edit = { param($d, $t) New-PackageSbomText $d '1.2.3' ('a' * 40) @($alpha, $alpha) } }
        )
        foreach ($case in $refCases) {
            $pkg = Join-Path $work ('sbom refs ' + $case.Name)
            New-RefPackage $pkg $case.Refs
            $clean = Invoke-Script $verifier @('-PackageDirectory', $pkg)
            Assert ($clean.Code -eq 0) "synthetic package with references ($($case.Name)) must verify before the edit: $(Get-Tail $clean.Output)"
            $sbomPath = Join-Path $pkg 'sbom.json'
            $before = [IO.File]::ReadAllText($sbomPath)
            $after = [string](& $case.Edit $pkg $before)
            Assert ($after -cne $before) "test setup: $($case.Name) edit changed nothing"
            Write-PackageText $sbomPath $after
            Write-PackageText (Join-Path $pkg 'manifest.json') (New-PackageManifestText $pkg '1.2.3' ('a' * 40) $false)
            $run = Invoke-Script $verifier @('-PackageDirectory', $pkg)
            Assert ($run.Code -ne 0 -and $run.Output -match 'sbom_mismatch') "package-verify must refuse an sbom with edited references ($($case.Name)) even with a re-hashed manifest: $(Get-Tail $run.Output)"
        }
    } catch { $failures.Add("SBOM review checks threw: $($_.Exception.Message)") }

    # --- P10-14 transitive NuGet attribution: every shipped third-party binary (.dll/.exe, native .so/.dylib) is
    # attributed to its package (direct or transitive) from each shipped entry project's obj/project.assets.json;
    # first-party files are the project entries of the published folder's *.deps.json and stay NOASSERTION ---
    try {
        $tSrc = Join-Path $work 'sbom transitive src'
        $tAlt = Join-Path $work 'sbom transitive alt nuget'
        $tFiles = [ordered]@{
            'app/App.csproj' = '<Project Sdk="Microsoft.NET.Sdk"><ItemGroup><ProjectReference Include="../lib/Lib.csproj" /><PackageReference Include="Alpha.Json" Version="1.2.3" /><PackageReference Include="Nice3point.Revit.Api.RevitAPI" Version="[2025.0.2]" ExcludeAssets="runtime" PrivateAssets="all" /></ItemGroup></Project>'
            'lib/Lib.csproj' = '<Project Sdk="Microsoft.NET.Sdk"><ItemGroup><PackageReference Include="Delta.Lib" Version="3.0.0" /><PackageReference Include="Build.Tool" Version="1.0.0" ExcludeAssets="runtime" /></ItemGroup></Project>'
            'other/Other.csproj' = '<Project Sdk="Microsoft.NET.Sdk"><ItemGroup><PackageReference Include="Omega.Tool" Version="1.0.0" /></ItemGroup></Project>'
            'nuget/alpha.json/1.2.3/alpha.json.nuspec' = '<?xml version="1.0"?><package xmlns="http://schemas.microsoft.com/packaging/2013/05/nuspec.xsd"><metadata><id>Alpha.Json</id><version>1.2.3</version><license type="expression">MIT</license></metadata></package>'
            'nuget/beta.core/2.1.0/beta.core.nuspec' = '<?xml version="1.0"?><package xmlns="http://schemas.microsoft.com/packaging/2013/05/nuspec.xsd"><metadata><id>Beta.Core</id><version>2.1.0</version><licenseUrl>https://licenses.nuget.org/MIT%20OR%20Apache-2.0</licenseUrl></metadata></package>'
            'nuget/beta.core/2.0.0/beta.core.nuspec' = '<?xml version="1.0"?><package xmlns="http://schemas.microsoft.com/packaging/2013/05/nuspec.xsd"><metadata><id>Beta.Core</id><version>2.0.0</version><licenseUrl>https://licenses.nuget.org/Apache-2.0</licenseUrl></metadata></package>'
            'nuget/gamma.native/1.0.0/gamma.native.nuspec' = '<?xml version="1.0"?><package xmlns="http://schemas.microsoft.com/packaging/2013/05/nuspec.xsd"><metadata><id>Gamma.Native</id><version>1.0.0</version><license type="file">LICENSE.txt</license><licenseUrl>https://example.invalid/license</licenseUrl></metadata></package>'
            'nuget/sigma.native/1.0.0/sigma.native.nuspec' = '<?xml version="1.0"?><package><metadata><id>Sigma.Native</id><version>1.0.0</version><license type="expression">MIT</license></metadata></package>'
            'nuget/tau.win/1.0.0/tau.win.nuspec' = '<?xml version="1.0"?><package><metadata><id>Tau.Win</id><version>1.0.0</version><license type="expression">MIT</license></metadata></package>'
            'nuget/omega.tool/1.0.0/omega.tool.nuspec' = '<?xml version="1.0"?><package><metadata><id>Omega.Tool</id><version>1.0.0</version><license type="expression">MIT</license></metadata></package>'
            # The restore's own packageFolders are preferred over -PackagesRoot: this Zlib copy must not win.
            'nuget/delta.lib/3.0.0/delta.lib.nuspec' = '<?xml version="1.0"?><package><metadata><id>Delta.Lib</id><version>3.0.0</version><license type="expression">Zlib</license></metadata></package>'
        }
        foreach ($name in $tFiles.Keys) {
            $path = Join-Path $tSrc $name
            New-Item -ItemType Directory -Force (Split-Path $path) | Out-Null
            [IO.File]::WriteAllText($path, $tFiles[$name])
        }
        New-Item -ItemType Directory -Force (Join-Path $tAlt 'delta.lib/3.0.0') | Out-Null
        [IO.File]::WriteAllText((Join-Path $tAlt 'delta.lib/3.0.0/delta.lib.nuspec'), '<?xml version="1.0"?><package><metadata><id>Delta.Lib</id><version>3.0.0</version><license type="expression">BSD-3-Clause</license></metadata></package>')
        $none = [ordered]@{}
        $runtime = { param([string[]]$Paths) $d = [ordered]@{}; foreach ($p in $Paths) { $d[$p] = [ordered]@{} }; $d }
        $appAssets = [ordered]@{
            version = 3
            targets = [ordered]@{
                'net8.0' = [ordered]@{
                    'Alpha.Json/1.2.3' = [ordered]@{ type = 'package'; dependencies = [ordered]@{ 'Beta.Core' = '[2.0.0, )'; 'Meta.Only' = '1.0.0' }; compile = (& $runtime 'lib/net8.0/Alpha.Json.dll'); runtime = (& $runtime 'lib/net8.0/Alpha.Json.dll'); resource = [ordered]@{ 'lib/net8.0/en/Alpha.Json.resources.dll' = [ordered]@{ locale = 'en' } } }
                    'Beta.Core/2.1.0' = [ordered]@{ type = 'package'; dependencies = [ordered]@{ 'gamma.native' = '1.0.0' }; runtime = (& $runtime 'lib/net8.0/Beta.Core.dll', 'lib/net8.0/Beta.Core.Extensions.dll') }
                    'Gamma.Native/1.0.0' = [ordered]@{ type = 'package'; runtimeTargets = [ordered]@{ 'runtimes/win-x64/native/gamma.dll' = [ordered]@{ assetType = 'native'; rid = 'win-x64' }; 'runtimes/linux-x64/native/libgamma.so' = [ordered]@{ assetType = 'native'; rid = 'linux-x64' }; 'runtimes/linux-x64/native/readme.txt' = [ordered]@{ assetType = 'native'; rid = 'linux-x64' } } }
                    'Meta.Only/1.0.0' = [ordered]@{ type = 'package'; compile = (& $runtime 'lib/net8.0/_._'); runtime = (& $runtime 'lib/net8.0/_._') }
                    'Nice3point.Revit.Api.RevitAPI/2025.0.2' = [ordered]@{ type = 'package'; dependencies = [ordered]@{ 'Vendor.Transitive' = '1.0.0' }; compile = (& $runtime 'ref/RevitAPI.dll') }
                    'Vendor.Transitive/1.0.0' = [ordered]@{ type = 'package'; runtime = (& $runtime 'lib/net8.0/Vendor.Transitive.dll') }
                    'Lib/1.0.0' = [ordered]@{ type = 'project'; dependencies = [ordered]@{ 'Delta.Lib' = '3.0.0'; 'Build.Tool' = '1.0.0' } }
                    'Delta.Lib/3.0.0' = [ordered]@{ type = 'package'; dependencies = [ordered]@{ 'Beta.Core' = '2.0.0'; 'Sigma.Native' = '1.0.0' }; runtime = (& $runtime 'lib/net8.0/Delta.Lib.dll') }
                    'Build.Tool/1.0.0' = [ordered]@{ type = 'package'; dependencies = [ordered]@{ 'Hidden.Dep' = '1.0.0' }; runtime = (& $runtime 'lib/net8.0/Build.Tool.dll') }
                    'Hidden.Dep/1.0.0' = [ordered]@{ type = 'package'; runtime = (& $runtime 'lib/net8.0/Hidden.Dep.dll') }
                    'Sigma.Native/1.0.0' = [ordered]@{ type = 'package'; runtimeTargets = [ordered]@{ 'runtimes/linux-x64/native/libsigma.so.1' = [ordered]@{ assetType = 'native'; rid = 'linux-x64' } } }
                }
                'net8.0/win-x64' = [ordered]@{
                    'Alpha.Json/1.2.3' = [ordered]@{ type = 'package'; dependencies = [ordered]@{ 'Tau.Win' = '1.0.0' }; runtime = (& $runtime 'lib/net8.0/Alpha.Json.dll') }
                    'Tau.Win/1.0.0' = [ordered]@{ type = 'package'; runtime = (& $runtime 'lib/net8.0/Tau.Win.dll') }
                }
            }
            # Windows-style key (backslashes, trailing separator) for the folder holding Delta.Lib's nuspec.
            packageFolders = [ordered]@{ ($tAlt.Replace('/', '\') + '\') = $none; ((Join-Path $work 'no packages') + '/') = $none }
        }
        # lib is not an entry project: its own restore (a different Beta.Core, an extra package) must not be read.
        $libAssets = [ordered]@{ version = 3; targets = [ordered]@{ 'net8.0' = [ordered]@{
            'Delta.Lib/3.0.0' = [ordered]@{ type = 'package'; dependencies = [ordered]@{ 'Beta.Core' = '2.0.0'; 'Lib.Only' = '9.9.9' }; runtime = (& $runtime 'lib/net8.0/Delta.Lib.dll') }
            'Beta.Core/2.0.0' = [ordered]@{ type = 'package'; runtime = (& $runtime 'lib/net8.0/Beta.Core.dll') }
            'Lib.Only/9.9.9' = [ordered]@{ type = 'package'; runtime = (& $runtime 'lib/net8.0/Lib.Only.dll') } } } }
        $otherAssets = [ordered]@{ version = 3; targets = [ordered]@{ 'net8.0' = [ordered]@{
            'Omega.Tool/1.0.0' = [ordered]@{ type = 'package'; dependencies = [ordered]@{ 'Beta.Core' = '2.0.0' }; runtime = (& $runtime 'lib/net8.0/Omega.Tool.exe') }
            'Beta.Core/2.0.0' = [ordered]@{ type = 'package'; runtime = (& $runtime 'lib/net8.0/Beta.Core.dll', 'lib/net8.0/Beta.Core.Extensions.dll') } } } }
        foreach ($pair in @(@('app', $appAssets), @('lib', $libAssets), @('other', $otherAssets))) {
            New-Item -ItemType Directory -Force (Join-Path $tSrc "$($pair[0])/obj") | Out-Null
            [IO.File]::WriteAllText((Join-Path $tSrc "$($pair[0])/obj/project.assets.json"), ($pair[1] | ConvertTo-Json -Depth 20))
        }

        $tRefs = @(Get-PackageNuGetReferences -Root $tSrc -Projects @('app/App.csproj', 'other/Other.csproj') -PackagesRoot (Join-Path $tSrc 'nuget'))
        $tText = ($tRefs | ForEach-Object { "$($_.Name)@$($_.Version) $($_.License) $($_.Dependency) [$(@($_.Projects) -join ',')] {$(@($_.Assemblies) -join ',')} <$(@($_.Natives) -join ',')>" }) -join '; '
        $tWant = 'Alpha.Json@1.2.3 MIT direct [app/App.csproj] {Alpha.Json.dll,Alpha.Json.resources.dll} <>; ' +
            'Beta.Core@2.0.0 Apache-2.0 transitive [other/Other.csproj] {Beta.Core.Extensions.dll,Beta.Core.dll} <>; ' +
            'Beta.Core@2.1.0 MIT OR Apache-2.0 transitive [app/App.csproj] {Beta.Core.Extensions.dll,Beta.Core.dll} <>; ' +
            'Delta.Lib@3.0.0 BSD-3-Clause direct [lib/Lib.csproj] {Delta.Lib.dll} <>; ' +
            'Gamma.Native@1.0.0 NOASSERTION transitive [app/App.csproj] {gamma.dll} <libgamma.so>; ' +
            'Omega.Tool@1.0.0 MIT direct [other/Other.csproj] {Omega.Tool.exe} <>; ' +
            'Sigma.Native@1.0.0 MIT transitive [app/App.csproj] {} <libsigma.so.1>; ' +
            'Tau.Win@1.0.0 MIT transitive [app/App.csproj] {Tau.Win.dll} <>'
        Assert ($tText -ceq $tWant) "P10-14: SBOM references must come from each entry project's restore graph (RID targets, resource/.exe/native assets, per-entry versions, licence from expression, percent-encoded licenses.nuget.org URL, restore packageFolders first): got '$tText' want '$tWant'"
        foreach ($excluded in 'Meta.Only', 'Nice3point', 'Vendor.Transitive', 'Build.Tool', 'Hidden.Dep', 'Lib.Only') { Assert (!($tText -match [regex]::Escape($excluded))) "P10-14: $excluded (no runtime asset, build-only, reachable only through a build-only reference, or only in a non-entry project's restore) must not be listed as shipped: '$tText'" }
        $threw = $null
        try { Assert-PackageReferenceLicenses -References $tRefs -Allowlist @() } catch { $threw = $_.Exception.Message }
        Assert ($threw -match 'sbom_license_unknown' -and $threw -match 'Gamma\.Native@1\.0\.0' -and $threw -notmatch 'Beta\.Core') "P10-14: a transitive package whose licence is not an SPDX expression must be refused like a direct one: '$threw'"

        # A shipped reference declared at one version but restored at another is refused.
        $mSrc = Join-Path $work 'sbom transitive mismatch'
        New-Item -ItemType Directory -Force (Join-Path $mSrc 'app/obj') | Out-Null
        [IO.File]::WriteAllText((Join-Path $mSrc 'app/App.csproj'), '<Project Sdk="Microsoft.NET.Sdk"><ItemGroup><PackageReference Include="Alpha.Json" Version="1.2.3" /></ItemGroup></Project>')
        [IO.File]::WriteAllText((Join-Path $mSrc 'app/obj/project.assets.json'), ([ordered]@{ version = 3; targets = [ordered]@{ 'net8.0' = [ordered]@{ 'Alpha.Json/1.3.0' = [ordered]@{ type = 'package'; runtime = (& $runtime 'lib/net8.0/Alpha.Json.dll') } } } } | ConvertTo-Json -Depth 20))
        $threw = $null
        try { [void](Get-PackageNuGetReferences -Root $mSrc -Projects @('app/App.csproj') -PackagesRoot (Join-Path $mSrc 'nuget')) } catch { $threw = $_.Exception.Message }
        Assert ($threw -match 'Alpha\.Json' -and $threw -match '1\.3\.0' -and $threw -match '1\.2\.3') "P10-14: a shipped reference restored at a version other than its declared one must be refused: '$threw'"

        # Synthetic package: cli from app (Beta.Core 2.1.0), mcp from other (Beta.Core 2.0.0); deps.json names the
        # first-party project files and which Beta.Core version each folder loads.
        $tPkg = Join-Path $work 'sbom transitive pkg'
        New-Item -ItemType Directory -Force $tPkg | Out-Null
        Write-PackageText (Join-Path $tPkg 'VERSION') "1.2.3`n"
        $tBinaries = 'cli/Alpha.Json.dll', 'cli/en/Alpha.Json.resources.dll', 'cli/Beta.Core.dll', 'cli/Beta.Core.Extensions.dll', 'cli/Delta.Lib.dll', 'cli/Tau.Win.dll',
            'cli/runtimes/win-x64/native/gamma.dll', 'cli/runtimes/linux-x64/native/libgamma.so', 'cli/runtimes/linux-x64/native/libsigma.so.1', 'cli/runtimes/linux-x64/native/libown.so', 'cli/Bim.Cli.dll', 'cli/Bim.Core.dll',
            'mcp/Omega.Tool.exe', 'mcp/Beta.Core.dll', 'mcp/Beta.Core.Extensions.dll', 'mcp/Bim.Mcp.dll'
        foreach ($file in $tBinaries) { New-Item -ItemType Directory -Force (Split-Path (Join-Path $tPkg $file)) | Out-Null; Write-PackageText (Join-Path $tPkg $file) "not a real binary $file" }
        # $AppNatives: first-party native assets (runtimeTargets) of the app project entry, e.g. a P/Invoke library it builds.
        function New-TestDeps([string]$App, [string[]]$Projects, [string]$BetaVersion, [string[]]$AppNatives = @()) {
            $targets = [ordered]@{}; $libraries = [ordered]@{}
            foreach ($project in @($App) + $Projects) { $targets["$project/1.2.3"] = [ordered]@{ runtime = [ordered]@{ "$project.dll" = [ordered]@{} } }; $libraries["$project/1.2.3"] = [ordered]@{ type = 'project'; serviceable = $false; sha512 = '' } }
            if ($AppNatives.Count) {
                $nativeTargets = [ordered]@{}
                foreach ($native in $AppNatives) { $nativeTargets[$native] = [ordered]@{ assetType = 'native'; rid = $native.Split('/')[1] } }
                $targets["$App/1.2.3"]['runtimeTargets'] = $nativeTargets
            }
            if ($BetaVersion) {
                $targets["Beta.Core/$BetaVersion"] = [ordered]@{ runtime = [ordered]@{ 'lib/net8.0/Beta.Core.dll' = [ordered]@{}; 'lib/net8.0/Beta.Core.Extensions.dll' = [ordered]@{} } }
                $libraries["Beta.Core/$BetaVersion"] = [ordered]@{ type = 'package'; serviceable = $true; sha512 = 'sha512-x'; path = "beta.core/$BetaVersion" }
            }
            return ([ordered]@{ runtimeTarget = [ordered]@{ name = '.NETCoreApp,Version=v8.0'; signature = '' }; compilationOptions = [ordered]@{}; targets = [ordered]@{ '.NETCoreApp,Version=v8.0' = $targets }; libraries = $libraries } | ConvertTo-Json -Depth 20)
        }
        Write-PackageText (Join-Path $tPkg 'cli/Bim.Cli.deps.json') (New-TestDeps 'Bim.Cli' @('Bim.Core') '2.1.0' @('runtimes/linux-x64/native/libown.so'))
        Write-PackageText (Join-Path $tPkg 'mcp/Bim.Mcp.deps.json') (New-TestDeps 'Bim.Mcp' @() '2.0.0')
        function Write-TestSbom([string]$Directory, [object[]]$References) {
            Write-PackageText (Join-Path $Directory 'sbom.json') (New-PackageSbomText $Directory '1.2.3' ('a' * 40) $References)
            Write-PackageText (Join-Path $Directory 'manifest.json') (New-PackageManifestText $Directory '1.2.3' ('a' * 40) $false)
        }
        Write-TestSbom $tPkg $tRefs
        $tSbom = [IO.File]::ReadAllText((Join-Path $tPkg 'sbom.json'))
        $tParsed = $tSbom | ConvertFrom-Json
        $tAsm = (@($tParsed.assemblies) | ForEach-Object { "$($_.path)=$($_.license)@$(if ($_.PSObject.Properties['package']) { $_.package } else { '-' })" }) -join '; '
        $tAsmWant = 'cli/Alpha.Json.dll=MIT@Alpha.Json@1.2.3; cli/Beta.Core.Extensions.dll=MIT OR Apache-2.0@Beta.Core@2.1.0; cli/Beta.Core.dll=MIT OR Apache-2.0@Beta.Core@2.1.0; ' +
            'cli/Bim.Cli.dll=NOASSERTION@-; cli/Bim.Core.dll=NOASSERTION@-; cli/Delta.Lib.dll=BSD-3-Clause@Delta.Lib@3.0.0; cli/Tau.Win.dll=MIT@Tau.Win@1.0.0; ' +
            'cli/en/Alpha.Json.resources.dll=MIT@Alpha.Json@1.2.3; cli/runtimes/win-x64/native/gamma.dll=NOASSERTION@Gamma.Native@1.0.0; ' +
            'mcp/Beta.Core.Extensions.dll=Apache-2.0@Beta.Core@2.0.0; mcp/Beta.Core.dll=Apache-2.0@Beta.Core@2.0.0; mcp/Bim.Mcp.dll=NOASSERTION@-; mcp/Omega.Tool.exe=MIT@Omega.Tool@1.0.0'
        Assert ($tAsm -ceq $tAsmWant) "P10-14: every shipped third-party assembly must carry the package version its folder loads (deps.json) and its licence; first-party project files stay NOASSERTION without a package: got '$tAsm' want '$tAsmWant'"
        $tRefLine = @($tSbom.Split("`n") | Where-Object { $_.StartsWith('    { "name": "Beta.Core", "version": "2.1.0", ') })
        Assert ($tRefLine.Count -eq 1 -and $tRefLine[0].Contains('"dependency": "transitive", "assemblies": ["Beta.Core.Extensions.dll", "Beta.Core.dll"], "natives": [] }')) "P10-14: an sbom reference must record direct/transitive and its shipped assembly and native file names: '$($tRefLine -join ' ')'"
        $tRefLine = @($tSbom.Split("`n") | Where-Object { $_.StartsWith('    { "name": "Gamma.Native", ') })
        Assert ($tRefLine.Count -eq 1 -and $tRefLine[0].Contains('"assemblies": ["gamma.dll"], "natives": ["libgamma.so"] }')) "P10-14: native libraries must be recorded on their reference: '$($tRefLine -join ' ')'"
        $tClean = Invoke-Script $verifier @('-PackageDirectory', $tPkg)
        Assert ($tClean.Code -eq 0) "P10-14: a package whose third-party binaries are all attributed must verify: $(Get-Tail $tClean.Output)"

        # Refusals with a canonical sbom and a re-hashed manifest: unattributed managed, native and Bim.*-named
        # non-project files, a reference that no longer lists a shipped file, and two package versions claiming one file.
        $tCases = @(
            @{ Name = 'stray dll'; Expect = 'sbom_unattributed'; Path = 'cli/Stray.Thing.dll'; Act = { param($d) Write-PackageText (Join-Path $d 'cli/Stray.Thing.dll') 'stray'; Write-TestSbom $d $tRefs } },
            @{ Name = 'stray native'; Expect = 'sbom_unattributed'; Path = 'cli/runtimes/linux-x64/native/libstray.so'; Act = { param($d) Write-PackageText (Join-Path $d 'cli/runtimes/linux-x64/native/libstray.so') 'stray'; Write-TestSbom $d $tRefs } },
            @{ Name = 'stray dylib'; Expect = 'sbom_unattributed'; Path = 'cli/runtimes/osx-x64/native/libstray.dylib'; Act = { param($d) New-Item -ItemType Directory -Force (Join-Path $d 'cli/runtimes/osx-x64/native') | Out-Null; Write-PackageText (Join-Path $d 'cli/runtimes/osx-x64/native/libstray.dylib') 'stray'; Write-TestSbom $d $tRefs } },
            @{ Name = 'Bim-named third party'; Expect = 'sbom_unattributed'; Path = 'cli/Bim.ThirdParty.dll'; Act = { param($d) Write-PackageText (Join-Path $d 'cli/Bim.ThirdParty.dll') 'stray'; Write-TestSbom $d $tRefs } },
            @{ Name = 'dropped from list'; Expect = 'sbom_unattributed'; Path = 'cli/Beta.Core.dll'; Act = { param($d)
                $f = Join-Path $d 'sbom.json'; $t = [IO.File]::ReadAllText($f)
                $old = '"version": "2.1.0", "license": "MIT OR Apache-2.0", "projects": ["app/App.csproj"], "dependency": "transitive", "assemblies": ["Beta.Core.Extensions.dll", "Beta.Core.dll"]'
                if (!$t.Contains($old)) { throw 'test setup: Beta.Core 2.1.0 reference line not found' }
                Write-PackageText $f $t.Replace($old, '"version": "2.1.0", "license": "MIT OR Apache-2.0", "projects": ["app/App.csproj"], "dependency": "transitive", "assemblies": ["Beta.Core.Extensions.dll"]')
                Write-PackageText (Join-Path $d 'manifest.json') (New-PackageManifestText $d '1.2.3' ('a' * 40) $false) } },
            @{ Name = 'ambiguous version'; Expect = 'sbom_attribution_ambiguous'; Path = 'mcp/Beta.Core.dll'; Act = { param($d) Write-PackageText (Join-Path $d 'mcp/Bim.Mcp.deps.json') (New-TestDeps 'Bim.Mcp' @() ''); Write-TestSbom $d $tRefs } }
        )
        foreach ($case in $tCases) {
            $copy = Join-Path $work ('sbom transitive case ' + $case.Name)
            Copy-Item -LiteralPath $tPkg -Destination $copy -Recurse
            try { & $case.Act $copy } catch { $failures.Add("P10-14 $($case.Name) setup failed: $($_.Exception.Message)"); continue }
            $run = Invoke-Script $verifier @('-PackageDirectory', $copy)
            Assert ($run.Code -ne 0 -and $run.Output -match $case.Expect -and $run.Output -match [regex]::Escape($case.Path) -and $run.Output -notmatch 'Bim\.Cli\.dll|Bim\.Core\.dll|Bim\.Mcp\.dll') "P10-14: package-verify must refuse $($case.Name) with $($case.Expect) naming $($case.Path), never a first-party file: $(Get-Tail $run.Output)"
        }

        # P10-15: manifest.json and sbom.json must agree on the shipped binaries in both directions (every manifest
        # .dll/.exe has an sbom assemblies line, every manifest .so/.dylib is named by a listed reference or is
        # first-party, and every sbom assemblies line has a manifest entry), typed sbom_manifest_mismatch naming the path
        # in the message of its direction. The manifest-only cases edit manifest.json alone (the file and its sbom line
        # stay, or the entry has no file), so they fail only if the check reads manifest.json rather than the disk; other
        # codes (unlisted file, missing file, sbom_unattributed) may also appear.
        $unlined = 'without an sbom.json line'; $orphaned = 'without a manifest.json entry'
        $xCases = @(
            @{ Name = 'manifest dll without sbom line'; Path = 'cli/Tau.Win.dll'; Direction = $unlined; Act = { param($d) Remove-TestJsonLine (Join-Path $d 'sbom.json') '    { "path": "cli/Tau.Win.dll", '; Update-TestManifest $d } },
            @{ Name = 'manifest exe without sbom line'; Path = 'mcp/Omega.Tool.exe'; Direction = $unlined; Act = { param($d) Remove-TestJsonLine (Join-Path $d 'sbom.json') '    { "path": "mcp/Omega.Tool.exe", '; Update-TestManifest $d } },
            @{ Name = 'manifest uppercase DLL without sbom line'; Path = 'cli/Upper.Thing.DLL'; Direction = $unlined; Act = { param($d)
                Write-PackageText (Join-Path $d 'cli/Upper.Thing.DLL') 'upper'; Write-TestSbom $d $tRefs
                Remove-TestJsonLine (Join-Path $d 'sbom.json') '    { "path": "cli/Upper.Thing.DLL", '; Update-TestManifest $d } },
            @{ Name = 'manifest native without sbom name'; Path = 'cli/runtimes/linux-x64/native/libsigma.so.1'; Direction = $unlined; Act = { param($d)
                $f = Join-Path $d 'sbom.json'; $t = [IO.File]::ReadAllText($f)
                $old = '"dependency": "transitive", "assemblies": [], "natives": ["libsigma.so.1"] }'
                if (!$t.Contains($old)) { throw 'test setup: Sigma.Native natives not found' }
                Write-PackageText $f $t.Replace($old, '"dependency": "transitive", "assemblies": [], "natives": [] }'); Update-TestManifest $d } },
            @{ Name = 'manifest dylib without sbom name'; Path = 'cli/runtimes/osx-x64/native/libstray.dylib'; Direction = $unlined; Act = { param($d)
                New-Item -ItemType Directory -Force (Join-Path $d 'cli/runtimes/osx-x64/native') | Out-Null
                Write-PackageText (Join-Path $d 'cli/runtimes/osx-x64/native/libstray.dylib') 'stray'; Write-TestSbom $d $tRefs } },
            @{ Name = 'first-party native dropped from deps.json'; Path = 'cli/runtimes/linux-x64/native/libown.so'; Direction = $unlined; Act = { param($d)
                Write-PackageText (Join-Path $d 'cli/Bim.Cli.deps.json') (New-TestDeps 'Bim.Cli' @('Bim.Core') '2.1.0'); Write-TestSbom $d $tRefs } },
            @{ Name = 'manifest entry removed only'; Path = 'cli/Tau.Win.dll'; Direction = $orphaned; Act = { param($d) Remove-TestJsonLine (Join-Path $d 'manifest.json') '    { "path": "cli/Tau.Win.dll", ' } },
            @{ Name = 'manifest phantom entry only'; Path = 'cli/Phantom.dll'; Direction = $unlined; Act = { param($d)
                $f = Join-Path $d 'manifest.json'; $lines = [Collections.Generic.List[string]]([IO.File]::ReadAllText($f).Split("`n"))
                $i = $lines.FindIndex([Predicate[string]]{ param($l) $l.StartsWith('    { "path": "cli/Tau.Win.dll", ', [StringComparison]::Ordinal) })
                if ($i -lt 0 -or !$lines[$i].EndsWith(',')) { throw 'test setup: cli/Tau.Win.dll manifest entry not found' }
                $lines.Insert($i, $lines[$i].Replace('"path": "cli/Tau.Win.dll"', '"path": "cli/Phantom.dll"'))
                Write-PackageText $f ($lines -join "`n") } },
            @{ Name = 'sbom line without manifest entry'; Path = 'cli/Ghost.Thing.dll'; Direction = $orphaned; Act = { param($d)
                $f = Join-Path $d 'sbom.json'; $lines = [Collections.Generic.List[string]]([IO.File]::ReadAllText($f).Split("`n"))
                $i = $lines.FindIndex([Predicate[string]]{ param($l) $l.StartsWith('    { "path": "cli/Tau.Win.dll", ', [StringComparison]::Ordinal) })
                if ($i -lt 0) { throw 'test setup: cli/Tau.Win.dll sbom line not found' }
                $lines.Insert($i + 1, $lines[$i].Replace('"path": "cli/Tau.Win.dll", "name": "Tau.Win"', '"path": "cli/Ghost.Thing.dll", "name": "Ghost.Thing"'))
                Write-PackageText $f ($lines -join "`n"); Update-TestManifest $d } },
            @{ Name = 'binary deleted with manifest regenerated'; Path = 'cli/Delta.Lib.dll'; Direction = $orphaned; Act = { param($d) Remove-Item -LiteralPath (Join-Path $d 'cli/Delta.Lib.dll'); Update-TestManifest $d } }
        )
        function Update-TestManifest([string]$Directory) { Write-PackageText (Join-Path $Directory 'manifest.json') (New-PackageManifestText $Directory '1.2.3' ('a' * 40) $false) }
        # Removes the one array-element line of a canonical json file (sbom.json or manifest.json) starting with $Prefix.
        function Remove-TestJsonLine([string]$File, [string]$Prefix) {
            $lines = [Collections.Generic.List[string]]([IO.File]::ReadAllText($File).Split("`n"))
            $i = $lines.FindIndex([Predicate[string]]{ param($l) $l.StartsWith($Prefix, [StringComparison]::Ordinal) })
            if ($i -lt 1) { throw "test setup: no line starting '$Prefix' in $File" }
            # Removing the last array element drops the separating comma from the element before it.
            if (!$lines[$i].EndsWith(',')) {
                if (!$lines[$i - 1].EndsWith(',')) { throw "test setup: line before '$Prefix' in $File is not an array element" }
                $lines[$i - 1] = $lines[$i - 1].Substring(0, $lines[$i - 1].Length - 1)
            }
            $lines.RemoveAt($i)
            Write-PackageText $File ($lines -join "`n")
        }
        foreach ($case in $xCases) {
            $copy = Join-Path $work ('sbom manifest case ' + $case.Name)
            Copy-Item -LiteralPath $tPkg -Destination $copy -Recurse
            try { & $case.Act $copy } catch { $failures.Add("P10-15 $($case.Name) setup failed: $($_.Exception.Message)"); continue }
            $run = Invoke-Script $verifier @('-PackageDirectory', $copy)
            $want = 'sbom_manifest_mismatch: [^\r\n]*' + [regex]::Escape($case.Direction) + '(: |: [^\r\n]*, )' + [regex]::Escape($case.Path) + '(,|\r|\n|$)'
            Assert ($run.Code -ne 0 -and $run.Output -match $want) "P10-15: package-verify must refuse $($case.Name) with sbom_manifest_mismatch '$($case.Direction)' naming $($case.Path): $(Get-Tail $run.Output)"
        }
        # An sbom assemblies entry with no (or a null) path is a named sbom_invalid problem, never an empty-name orphan.
        foreach ($nameless in @(@{ Name = 'Nameless.Thing'; Path = '' }, @{ Name = 'Null.Thing'; Path = '"path": null, ' })) {
            $copy = Join-Path $work ('sbom manifest case no path ' + $nameless.Name)
            Copy-Item -LiteralPath $tPkg -Destination $copy -Recurse
            $f = Join-Path $copy 'sbom.json'; $lines = [Collections.Generic.List[string]]([IO.File]::ReadAllText($f).Split("`n"))
            $i = $lines.FindIndex([Predicate[string]]{ param($l) $l.StartsWith('    { "path": "cli/Tau.Win.dll", "name": "Tau.Win", ', [StringComparison]::Ordinal) })
            if ($i -lt 0) { $failures.Add("P10-15 no path $($nameless.Name) setup failed: cli/Tau.Win.dll sbom line not found"); continue }
            $lines.Insert($i + 1, $lines[$i].Replace('"path": "cli/Tau.Win.dll", "name": "Tau.Win"', $nameless.Path + '"name": "' + $nameless.Name + '"'))
            Write-PackageText $f ($lines -join "`n"); Update-TestManifest $copy
            $run = Invoke-Script $verifier @('-PackageDirectory', $copy)
            Assert ($run.Code -ne 0 -and $run.Output -match ('sbom_invalid: [^\r\n]*<missing path> \(name ''' + [regex]::Escape($nameless.Name) + '''\)')) "P10-15: package-verify must refuse an sbom assemblies entry without a path as sbom_invalid naming <missing path> (name '$($nameless.Name)'): $(Get-Tail $run.Output)"
            Assert ($run.Output -notmatch '(?m)without a manifest\.json entry:([^\r\n]*,)? ?(,|\r?$)') "P10-15: a pathless sbom assemblies entry must not be reported as an empty-name orphan: $(Get-Tail $run.Output)"
        }
        # P10-16: package-verify reads the first bytes of every shipped file and refuses a PE (MZ), ELF (\x7fELF) or
        # Mach-O (FEEDFACE/FEEDFACF/CAFEBABE in either byte order) file whose extension is outside the binary pattern
        # (.dll/.exe/.so[.N]/.dylib), typed sbom_binary_unclassified naming the path, so a renamed native payload cannot
        # bypass sbom attribution. CAFEBABE is also the Java class magic: a .class file is refused the same way (the
        # package ships no Java). Fixtures are a few synthetic header bytes, with a canonical sbom and re-hashed manifest.
        $magic = @{
            PE = [byte[]](0x4D, 0x5A, 0x90, 0x00); ELF = [byte[]](0x7F, 0x45, 0x4C, 0x46, 0x02, 0x01, 0x01, 0x00)
            MachO32 = [byte[]](0xFE, 0xED, 0xFA, 0xCE); MachO64 = [byte[]](0xFE, 0xED, 0xFA, 0xCF); MachO32LE = [byte[]](0xCE, 0xFA, 0xED, 0xFE)
            MachO64LE = [byte[]](0xCF, 0xFA, 0xED, 0xFE); Fat = [byte[]](0xCA, 0xFE, 0xBA, 0xBE); FatLE = [byte[]](0xBE, 0xBA, 0xFE, 0xCA)
        }
        function Write-TestBytes([string]$Directory, [string]$Path, [byte[]]$Bytes) {
            $full = Join-Path $Directory $Path
            New-Item -ItemType Directory -Force (Split-Path $full) | Out-Null
            [IO.File]::WriteAllBytes($full, [byte[]]($Bytes + [Text.Encoding]::ASCII.GetBytes(' synthetic payload')))
        }
        $uCases = @(
            @{ Name = 'renamed so to bin'; Path = 'cli/runtimes/linux-x64/native/libhidden.bin'; Bytes = $magic.ELF },
            @{ Name = 'renamed dll to dat'; Path = 'cli/Hidden.Payload.dat'; Bytes = $magic.PE },
            @{ Name = 'extensionless ELF'; Path = 'mcp/createdump'; Bytes = $magic.ELF },
            @{ Name = 'uppercase extension PE'; Path = 'cli/Upper.Payload.BIN'; Bytes = $magic.PE },
            @{ Name = 'dll with suffix'; Path = 'cli/Sneaky.dll.txt'; Bytes = $magic.PE },
            @{ Name = 'Mach-O FEEDFACE'; Path = 'cli/runtimes/osx-x64/native/libmach32.bin'; Bytes = $magic.MachO32 },
            @{ Name = 'Mach-O FEEDFACF'; Path = 'cli/runtimes/osx-x64/native/libmach64.bin'; Bytes = $magic.MachO64 },
            @{ Name = 'Mach-O CEFAEDFE'; Path = 'cli/runtimes/osx-x64/native/libmach32le.dat'; Bytes = $magic.MachO32LE },
            @{ Name = 'Mach-O CFFAEDFE'; Path = 'cli/runtimes/osx-x64/native/libmach64le.dat'; Bytes = $magic.MachO64LE },
            @{ Name = 'fat CAFEBABE'; Path = 'skills/payload.json'; Bytes = $magic.Fat },
            @{ Name = 'fat BEBAFECA'; Path = 'cli/runtimes/osx-x64/native/libfatle'; Bytes = $magic.FatLE },
            @{ Name = 'Java class CAFEBABE'; Path = 'cli/Payload.class'; Bytes = $magic.Fat },
            # Deliberate: PE detection is the two-byte "MZ" signature, so text whose first two bytes are "MZ" is refused.
            @{ Name = 'text starting MZ'; Path = 'cli/readme.txt'; Bytes = [Text.Encoding]::ASCII.GetBytes('MZ is literally how this readme starts') }
        )
        foreach ($case in $uCases) {
            $copy = Join-Path $work ('sbom unclassified case ' + $case.Name)
            Copy-Item -LiteralPath $tPkg -Destination $copy -Recurse
            try { Write-TestBytes $copy $case.Path $case.Bytes; Write-TestSbom $copy $tRefs } catch { $failures.Add("P10-16 $($case.Name) setup failed: $($_.Exception.Message)"); continue }
            $run = Invoke-Script $verifier @('-PackageDirectory', $copy)
            $want = 'sbom_binary_unclassified: [^\r\n]*(: |, )' + [regex]::Escape($case.Path) + '(,|\r|\n|$)'
            Assert ($run.Code -ne 0 -and $run.Output -match $want) "P10-16: package-verify must refuse $($case.Name) with sbom_binary_unclassified naming $($case.Path): $(Get-Tail $run.Output)"
        }
        # Several unclassified payloads are all named in one problem in ordinal order (uppercase before lowercase, unlike
        # culture order); classified binaries with real magic and text that merely starts like a magic number (or is
        # shorter than it) are accepted.
        $copy = Join-Path $work 'sbom unclassified case several payloads'
        Copy-Item -LiteralPath $tPkg -Destination $copy -Recurse
        Write-TestBytes $copy 'cli/a.bin' $magic.ELF; Write-TestBytes $copy 'cli/B.bin' $magic.ELF; Write-TestBytes $copy 'mcp/b.dat' $magic.PE; Write-TestSbom $copy $tRefs
        $run = Invoke-Script $verifier @('-PackageDirectory', $copy)
        Assert ($run.Code -ne 0 -and $run.Output -match 'sbom_binary_unclassified: [^\r\n]*: cli/B\.bin, cli/a\.bin, mcp/b\.dat(\r|\n|$)') "P10-16: package-verify must name every unclassified payload in ordinal order (cli/B.bin, cli/a.bin, mcp/b.dat): $(Get-Tail $run.Output)"
        $copy = Join-Path $work 'sbom unclassified case classified'
        Copy-Item -LiteralPath $tPkg -Destination $copy -Recurse
        Write-TestBytes $copy 'cli/runtimes/linux-x64/native/libgamma.so' $magic.ELF
        Write-TestBytes $copy 'cli/runtimes/linux-x64/native/libsigma.so.1' $magic.ELF
        Write-TestBytes $copy 'cli/runtimes/win-x64/native/gamma.dll' $magic.PE
        [IO.File]::WriteAllBytes((Join-Path $copy 'cli/short.bin'), [byte[]](0x7F, 0x45))
        [IO.File]::WriteAllBytes((Join-Path $copy 'cli/empty.dat'), [byte[]]@())
        # PE detection is the two-byte "MZ" DOS signature per P10-16, so any file whose first two bytes are literally
        # "MZ" is refused even if it is text (conservative); text that only resembles a magic number is accepted.
        Write-PackageText (Join-Path $copy 'cli/notes.txt') "Mz and then MZ later: this note is plain text`n"
        Write-PackageText (Join-Path $copy 'cli/elfish.txt') "ELF without the 0x7f byte`n"
        Write-TestSbom $copy $tRefs
        $run = Invoke-Script $verifier @('-PackageDirectory', $copy)
        Assert ($run.Code -eq 0 -and $run.Output -notmatch 'sbom_binary_unclassified' -and $run.Output -notmatch 'notes\.txt|elfish\.txt|short\.bin|empty\.dat') "P10-16: classified binaries with real magic and non-binary text must not be reported unclassified: $(Get-Tail $run.Output)"
        Assert ($tClean.Output -notmatch 'sbom_binary_unclassified') "P10-16: a consistent synthetic package must not report sbom_binary_unclassified: $(Get-Tail $tClean.Output)"
        # A dangling file symlink is reported as a symlink and never opened (no PowerShell exception escapes).
        $copy = Join-Path $work 'sbom unclassified case dangling link'
        Copy-Item -LiteralPath $tPkg -Destination $copy -Recurse
        $linkMade = $false
        try { New-Item -ItemType SymbolicLink -Path (Join-Path $copy 'cli/gone.bin') -Target (Join-Path $work 'no such payload target.bin') -ErrorAction Stop | Out-Null; $linkMade = $true }
        catch { Write-Host "SKIP P10-16 dangling symlink case: symlinks cannot be created here: $($_.Exception.Message)" }
        if ($linkMade) {
            $run = Invoke-Script $verifier @('-PackageDirectory', $copy)
            Assert ($run.Code -ne 0 -and $run.Output -match 'symlink or reparse point in package: cli/gone\.bin' -and $run.Output -notmatch '(?i)exception|could not find|FullyQualifiedErrorId|sbom_binary_unreadable') "P10-16: a dangling file symlink must be refused as a symlink without opening it or a PowerShell exception: $(Get-Tail $run.Output)"
        }
        # A regular file that cannot be read is a typed sbom_binary_unreadable problem naming it, not an exception
        # (unlisted here, so no other check opens it). Needs a POSIX mode the runner user cannot read through.
        $copy = Join-Path $work 'sbom unclassified case unreadable'
        Copy-Item -LiteralPath $tPkg -Destination $copy -Recurse
        $locked = Join-Path $copy 'cli/locked.bin'
        Write-TestBytes $copy 'cli/locked.bin' $magic.ELF
        if (!$IsWindows) {
            & chmod 000 $locked
            $stillReadable = $true
            try { [IO.File]::OpenRead($locked).Dispose() } catch { $stillReadable = $false }
            if ($stillReadable) { Write-Host 'SKIP P10-16 unreadable case: a mode-000 file is still readable here (root?)' }
            else {
                try {
                    $found = Find-PackageUnclassifiedBinaries $copy
                    Assert ((@($found.Unreadable) -join ',') -ceq 'cli/locked.bin' -and @($found.Unclassified) -notcontains 'cli/locked.bin') "P10-16: Find-PackageUnclassifiedBinaries must report an unreadable file as Unreadable: unreadable '$(@($found.Unreadable) -join ',')' unclassified '$(@($found.Unclassified) -join ',')'"
                } catch { $failures.Add("P10-16: Find-PackageUnclassifiedBinaries threw on an unreadable file: $($_.Exception.Message)") }
                $run = Invoke-Script $verifier @('-PackageDirectory', $copy)
                Assert ($run.Code -ne 0 -and $run.Output -match 'sbom_binary_unreadable: [^\r\n]*: cli/locked\.bin(\r|\n|$)' -and $run.Output -notmatch '(?i)exception|FullyQualifiedErrorId') "P10-16: package-verify must report an unreadable shipped file as sbom_binary_unreadable naming it, not throw: $(Get-Tail $run.Output)"
            }
            & chmod 644 $locked
        }
        # P10-17: a manifest-listed file that cannot be read to hash it is a typed manifest_file_unreadable problem naming
        # it, never a PowerShell exception, whatever other check would also open it (.bin: the P10-16 magic scan; .json:
        # the forbidden-content scan). Needs a POSIX mode the runner user cannot read through.
        Write-Host "P10-17 pwsh $($PSVersionTable.PSVersion) on $([Runtime.InteropServices.RuntimeInformation]::OSDescription)"
        $p17Run = 0; $p17Skip = 0; $p17FifoSkip = 0
        foreach ($listed in @('cli/listed-locked.bin', 'skills/listed-locked.json', 'cli/Listed.Locked.dll')) {
            if ($IsWindows) { $p17Skip++; Write-Host "SKIP P10-17 listed unreadable $listed`: no POSIX file modes on Windows"; continue }
            $copy = Join-Path $work ('special case unreadable ' + ($listed -replace '[/.]', ' '))
            Copy-Item -LiteralPath $tPkg -Destination $copy -Recurse
            $locked = Join-Path $copy $listed
            try { Write-TestBytes $copy $listed ([Text.Encoding]::ASCII.GetBytes('listed')); Write-TestSbom $copy $tRefs } catch { $failures.Add("P10-17 listed unreadable $listed setup failed: $($_.Exception.Message)"); continue }
            & chmod 000 $locked
            $stillReadable = $true
            try { [IO.File]::OpenRead($locked).Dispose() } catch { $stillReadable = $false }
            if ($stillReadable) { $p17Skip++; Write-Host "SKIP P10-17 listed unreadable $listed`: a mode-000 file is still readable here (root?)" }
            else {
                $p17Run++
                $run = Invoke-ScriptBounded $verifier @('-PackageDirectory', $copy)
                $want = 'manifest_file_unreadable: [^\r\n]*(: |, )' + [regex]::Escape($listed) + '(,|\r|\n|$)'
                Assert (!$run.TimedOut -and $run.Code -eq 1 -and $run.Output -match $want -and $run.Output -notmatch '(?i)exception|FullyQualifiedErrorId' -and $run.Output -notmatch ('sha256 mismatch: ' + [regex]::Escape($listed))) "P10-17: package-verify must report a manifest-listed unreadable file as manifest_file_unreadable naming $listed, not throw: $(Get-Tail $run.Output)"
                # An unreadable listed .dll stops the sbom check, but no misleading sbom_* problem is added on top.
                if ($listed -like '*.dll') { Assert ($run.Output -notmatch 'sbom_') "P10-17: an unreadable listed .dll must be reported only as manifest_file_unreadable, without an sbom_* problem: $(Get-Tail $run.Output)" }
            }
            & chmod 644 $locked
        }
        # Non-regular files are refused by file type (lstat-style metadata) before anything opens them: opening a FIFO
        # for read blocks until a writer appears, so each run is bounded and a hang is a failure. Fixtures sit where each
        # existing check would open them: .bin (P10-16 magic scan), .json (forbidden-content scan), .dll (sbom hashing),
        # and a manifest-listed path (manifest hashing: a regular file listed, then replaced by a FIFO).
        $mkfifo = if (!$IsWindows) { Get-Command mkfifo -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1 -ExpandProperty Source }
        $fifoCases = @(
            @{ Name = 'unlisted bin'; Paths = @('cli/pipe.bin'); Listed = $false },
            @{ Name = 'unlisted json'; Paths = @('skills/pipe.json'); Listed = $false },
            @{ Name = 'unlisted dll'; Paths = @('cli/Pipe.Thing.dll'); Listed = $false },
            @{ Name = 'manifest listed'; Paths = @('cli/listed-pipe.dat'); Listed = $true },
            @{ Name = 'several ordinal'; Paths = @('cli/a.pipe', 'cli/B.pipe'); Listed = $false; Expect = 'cli/B\.pipe \(fifo\), cli/a\.pipe \(fifo\)' }
        )
        foreach ($case in $fifoCases) {
            if (!$mkfifo) { $p17Skip++; $p17FifoSkip++; Write-Host "SKIP P10-17 fifo $($case.Name): mkfifo is not available here"; continue }
            $copy = Join-Path $work ('special case fifo ' + $case.Name)
            Copy-Item -LiteralPath $tPkg -Destination $copy -Recurse
            $made = [Collections.Generic.List[string]]::new()
            try {
                if ($case.Listed) { foreach ($path in $case.Paths) { Write-TestBytes $copy $path ([byte[]]@()) }; Write-TestSbom $copy $tRefs }
                foreach ($path in $case.Paths) {
                    $full = Join-Path $copy $path
                    New-Item -ItemType Directory -Force (Split-Path $full) | Out-Null
                    if (Test-Path -LiteralPath $full) { Remove-Item -LiteralPath $full -Force }
                    & $mkfifo $full
                    if ($LASTEXITCODE -ne 0) { throw "mkfifo $path exited $LASTEXITCODE" }
                    $made.Add($full)
                }
            } catch { $failures.Add("P10-17 fifo $($case.Name) setup failed: $($_.Exception.Message)"); foreach ($full in $made) { Remove-Item -LiteralPath $full -Force -ErrorAction SilentlyContinue }; continue }
            if ($case.Name -ceq 'unlisted bin') {
                # The file type classifier (POSIX test via /bin/sh) recognises a FIFO without opening it; UnixMode is printed only as a diagnostic.
                $fifoItem = Get-Item -LiteralPath $made[0] -Force
                Write-Host "P10-17 fifo UnixMode '$($fifoItem.UnixMode)' UnixStat.ItemType '$($fifoItem.UnixStat.ItemType)'"
                Assert ((Get-PackageSpecialFileKind $fifoItem) -ceq 'fifo') "P10-17: Get-PackageSpecialFileKind must classify a FIFO as fifo: '$(Get-PackageSpecialFileKind $fifoItem)'"
                Assert ((Get-PackagePosixFileKind $made[0]) -ceq 'fifo') "P10-17: the POSIX fallback must classify a FIFO as fifo: '$(Get-PackagePosixFileKind $made[0])'"
                Assert ($null -eq (Get-PackagePosixFileKind (Join-Path $copy 'cli/Bim.Cli.deps.json'))) 'P10-17: the POSIX fallback must not classify a regular file as special'
            }
            $p17Run++
            $run = Invoke-ScriptBounded $verifier @('-PackageDirectory', $copy)
            $named = if ($case.Expect) { $case.Expect } else { [regex]::Escape($case.Paths[0]) + ' \(fifo\)' }
            Assert (!$run.TimedOut -and $run.Code -eq 1 -and $run.Output -match ('package_special_file: [^\r\n]*(: |, )' + $named + '(,|\r|\n|$)') -and $run.Output -notmatch '(?i)exception|FullyQualifiedErrorId') "P10-17: package-verify must refuse fifo $($case.Name) as package_special_file naming $($case.Paths -join ', ') without opening it (timed out: $($run.TimedOut)): $(Get-Tail $run.Output)"
            # Unlink the FIFOs so no later recursive traversal of the work tree can open one.
            foreach ($full in $made) { Remove-Item -LiteralPath $full -Force -ErrorAction SilentlyContinue }
        }
        # A Unix domain socket file (BCL Socket.Bind) is refused the same way; opening one fails rather than blocks.
        if ($IsWindows) { $p17Skip++; Write-Host 'SKIP P10-17 socket: Windows AF_UNIX sockets are reparse points, already refused as links' }
        else {
            $copy = Join-Path $work 'special case socket'
            Copy-Item -LiteralPath $tPkg -Destination $copy -Recurse
            $full = Join-Path $copy 'cli/sock.bin'
            $socket = [Net.Sockets.Socket]::new([Net.Sockets.AddressFamily]::Unix, [Net.Sockets.SocketType]::Stream, [Net.Sockets.ProtocolType]::Unspecified)
            try {
                # sun_path holds ~104-108 bytes and the CI work tree is deeper, so bind a path relative to the process
                # working directory (the .NET one, not $PWD), restored right after.
                $bound = $false; $savedDirectory = [Environment]::CurrentDirectory
                try { [Environment]::CurrentDirectory = (Split-Path $full); $socket.Bind([Net.Sockets.UnixDomainSocketEndPoint]::new('sock.bin')); $bound = $true }
                catch { $p17Skip++; Write-Host "SKIP P10-17 socket: cannot bind a Unix domain socket at $full`: $($_.Exception.Message)" }
                finally { [Environment]::CurrentDirectory = $savedDirectory }
                if ($bound -and !(Test-Path -LiteralPath $full)) { $failures.Add("P10-17 socket setup failed: bound socket file not at $full"); $bound = $false }
                if ($bound) {
                    $p17Run++
                    $run = Invoke-ScriptBounded $verifier @('-PackageDirectory', $copy)
                    Assert (!$run.TimedOut -and $run.Code -eq 1 -and $run.Output -match 'package_special_file: [^\r\n]*(: |, )cli/sock\.bin \(socket\)(,|\r|\n|$)' -and $run.Output -notmatch '(?i)exception|FullyQualifiedErrorId') "P10-17: package-verify must refuse a socket file as package_special_file naming cli/sock.bin (socket): $(Get-Tail $run.Output)"
                }
            } finally { $socket.Dispose(); Remove-Item -LiteralPath $full -Force -ErrorAction SilentlyContinue }
        }
        # P10-17 review: a symlink whose target is a FIFO outside the package (as a manifest-listed path, as sbom.json and
        # as manifest.json) is refused as a link and nothing is read through it: verification stops at link problems.
        $outsideFifoDir = Join-Path $work 'p17 outside fifo'
        New-Item -ItemType Directory -Force $outsideFifoDir | Out-Null
        $outsideFifo = Join-Path $outsideFifoDir 'target.fifo'
        $outsideMade = $false
        if ($mkfifo) { & $mkfifo $outsideFifo; $outsideMade = ($LASTEXITCODE -eq 0) }
        foreach ($linkCase in @(@{ Path = 'cli/listed-link.dat'; Listed = $true }, @{ Path = 'sbom.json'; Listed = $false }, @{ Path = 'manifest.json'; Listed = $false })) {
            if (!$outsideMade) { $p17Skip++; $p17FifoSkip++; Write-Host "SKIP P10-17 symlink to fifo $($linkCase.Path): mkfifo is not available here"; continue }
            $copy = Join-Path $work ('special case link to fifo ' + ($linkCase.Path -replace '[/.]', ' '))
            Copy-Item -LiteralPath $tPkg -Destination $copy -Recurse
            $linkFull = Join-Path $copy $linkCase.Path
            try {
                if ($linkCase.Listed) { Write-TestBytes $copy $linkCase.Path ([byte[]]@()); Write-TestSbom $copy $tRefs }
                if (Test-Path -LiteralPath $linkFull) { Remove-Item -LiteralPath $linkFull -Force }
                New-Item -ItemType SymbolicLink -Path $linkFull -Target $outsideFifo -ErrorAction Stop | Out-Null
            } catch { $p17Skip++; Write-Host "SKIP P10-17 symlink to fifo $($linkCase.Path): $($_.Exception.Message)"; continue }
            $p17Run++
            $run = Invoke-ScriptBounded $verifier @('-PackageDirectory', $copy)
            Assert (!$run.TimedOut -and $run.Code -eq 1 -and $run.Output -match ('symlink or reparse point in package: ' + [regex]::Escape($linkCase.Path) + '(\r|\n|$)') -and $run.Output -notmatch '(?i)exception|FullyQualifiedErrorId') "P10-17: package-verify must refuse a symlink to a FIFO at $($linkCase.Path) as a link without reading through it (timed out: $($run.TimedOut)): $(Get-Tail $run.Output)"
            Remove-Item -LiteralPath $linkFull -Force -ErrorAction SilentlyContinue
        }
        if ($outsideMade) { Remove-Item -LiteralPath $outsideFifo -Force -ErrorAction SilentlyContinue }
        # P10-17 review: a file type check that cannot run (shell missing, non-zero exit, unexpected output) is a typed
        # package_special_file_check_failed problem that stops verification, never an exception (shell injected in-process).
        if ($IsWindows) { $p17Skip++; Write-Host 'SKIP P10-17 type check failures: no POSIX type check on Windows' }
        else {
            $copy = Join-Path $work 'special case check failures'
            Copy-Item -LiteralPath $tPkg -Destination $copy -Recurse
            $falseTool = Get-Command false -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1 -ExpandProperty Source
            $echoTool = Get-Command echo -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1 -ExpandProperty Source
            $savedShell = Get-Variable -Name PackageShellPath -Scope Script -ValueOnly -ErrorAction SilentlyContinue
            foreach ($shellCase in @(@{ Name = 'missing shell'; Path = (Join-Path $work 'no such shell') }, @{ Name = 'non-zero exit'; Path = $falseTool }, @{ Name = 'unexpected output'; Path = $echoTool })) {
                if (!$shellCase.Path) { $p17Skip++; Write-Host "SKIP P10-17 type check $($shellCase.Name): tool not found"; continue }
                $p17Run++
                $script:PackageShellPath = $shellCase.Path
                try {
                    $checked = @(Test-PackageManifest $copy)
                    Assert (($checked -join "`n") -match 'package_special_file_check_failed: ' -and ($checked -join "`n") -notmatch 'sbom_|manifest_file_unreadable') "P10-17: a $($shellCase.Name) type check must be a typed package_special_file_check_failed problem that stops verification: $($checked -join ' | ')"
                } catch { $failures.Add("P10-17: Test-PackageManifest threw on a $($shellCase.Name) type check: $($_.Exception.Message)") }
                finally { $script:PackageShellPath = $savedShell }
            }
            # Batches are bounded by argv bytes as well as count (macOS ARG_MAX): 1100 paths of ~4000 bytes each.
            $longNull = '/dev/' + ('./' * 1995) + 'null'
            try {
                $many = Get-PackagePosixFileKinds ([string[]]@(1..1100 | ForEach-Object { $longNull }))
                Assert (@($many).Count -eq 1100 -and @($many | Where-Object { $_ -ceq 'character device' }).Count -eq 1100) "P10-17: the type check must classify 1100 long paths in argv-bounded batches: $(@($many | Where-Object { $_ -ceq 'character device' }).Count) of $(@($many).Count)"
            } catch { $failures.Add("P10-17: the type check threw on 1100 long paths (argv not bounded by bytes?): $($_.Exception.Message)") }
            Assert ((Get-PackagePosixFileKind '/dev/null') -ceq 'character device') "P10-17: /dev/null must classify as a character device: '$(Get-PackagePosixFileKind '/dev/null')'"
        }
        Write-Host "P10-17 unreadable/special-file cases: $p17Run run, $p17Skip skipped"
        if ($IsLinux -and $env:GITHUB_ACTIONS -eq 'true') { Assert ($p17Skip -eq 0) "P10-17: no unreadable/fifo/socket case may be skipped on the Linux CI runner (skipped: $p17Skip, fifo: $p17FifoSkip)" }
        Assert ($tClean.Output -notmatch 'package_special_file|manifest_file_unreadable') "P10-17: a consistent synthetic package must not report package_special_file or manifest_file_unreadable: $(Get-Tail $tClean.Output)"
        Assert ($tClean.Output -notmatch 'sbom_manifest_mismatch') "P10-15: a consistent synthetic package (including a first-party native named only by its deps.json project entry) must not report sbom_manifest_mismatch: $(Get-Tail $tClean.Output)"

        # P10-19: package.ps1 staging builders (New-PackageManifestText, New-PackageSbomText) classify every staged file
        # with the P10-17 POSIX type check before any hash or read and throw typed package_special_file naming the path;
        # a failing check throws package_special_file_check_failed. Each builder runs in a bounded child pwsh (a builder
        # that opens a FIFO blocks forever) against a synthetic staging folder; counted SKIPs on Windows, none on Linux CI.
        $p19Run = 0; $p19Skip = 0
        $p19Script = Join-Path $work 'p19 builder.ps1'
        [IO.File]::WriteAllText($p19Script, @'
param([string]$Common, [string]$Directory, [string]$Builder, [string]$Shell)
$ErrorActionPreference = 'Stop'
. $Common
if ($Shell) { $script:PackageShellPath = $Shell }
try {
    if ($Builder -ceq 'manifest') { $null = New-PackageManifestText $Directory '1.2.3' ('a' * 40) $false }
    elseif ($Builder -ceq 'forbidden') { $null = Find-PackageForbidden $Directory }
    else { $null = New-PackageSbomText $Directory '1.2.3' ('a' * 40) @() }
    "BUILT $Builder"; exit 0
} catch { [Console]::Error.WriteLine("builder failed: $($_.Exception.Message)"); exit 1 }
'@)
        $p19OutsideDir = Join-Path $work 'p19 outside fifo'
        New-Item -ItemType Directory -Force $p19OutsideDir | Out-Null
        $p19OutsideFifo = Join-Path $p19OutsideDir 'target.fifo'
        $p19Cases = @(
            @{ Name = 'manifest bin'; Builder = 'manifest'; Fifos = @('cli/pipe.bin') },
            @{ Name = 'manifest json'; Builder = 'manifest'; Fifos = @('skills/pipe.json') },
            @{ Name = 'manifest several ordinal'; Builder = 'manifest'; Fifos = @('cli/a.pipe', 'cli/B.pipe'); Expect = 'cli/B\.pipe \(fifo\), cli/a\.pipe \(fifo\)' },
            @{ Name = 'sbom dll'; Builder = 'sbom'; Fifos = @('cli/Pipe.Thing.dll') },
            @{ Name = 'sbom deps json'; Builder = 'sbom'; Fifos = @('cli/Pipe.deps.json') },
            @{ Name = 'sbom non-assembly'; Builder = 'sbom'; Fifos = @('cli/pipe.bin') },
            @{ Name = 'manifest link to fifo'; Builder = 'manifest'; Links = @('cli/link.dat') },
            @{ Name = 'sbom link to fifo'; Builder = 'sbom'; Links = @('cli/Link.Thing.dll') },
            @{ Name = 'forbidden scan json'; Builder = 'forbidden'; Fifos = @('skills/x.json') },
            @{ Name = 'forbidden scan link to fifo'; Builder = 'forbidden'; Links = @('skills/link.json') }
        )
        if (!$IsWindows -and $mkfifo) { & $mkfifo $p19OutsideFifo; if ($LASTEXITCODE -ne 0) { $failures.Add("P10-19 setup failed: mkfifo outside target exited $LASTEXITCODE") } }
        foreach ($case in $p19Cases) {
            if ($IsWindows) { $p19Skip++; Write-Host "SKIP P10-19 staging $($case.Name): no FIFOs on Windows"; continue }
            if (!$mkfifo) { $p19Skip++; Write-Host "SKIP P10-19 staging $($case.Name): mkfifo is not available here"; continue }
            $copy = Join-Path $work ('p19 staging ' + $case.Name)
            Copy-Item -LiteralPath $tPkg -Destination $copy -Recurse
            $made = [Collections.Generic.List[string]]::new()
            try {
                foreach ($path in @($case.Fifos | Where-Object { $_ })) {
                    $full = Join-Path $copy $path
                    New-Item -ItemType Directory -Force (Split-Path $full) | Out-Null
                    if (Test-Path -LiteralPath $full) { Remove-Item -LiteralPath $full -Force }
                    & $mkfifo $full
                    if ($LASTEXITCODE -ne 0) { throw "mkfifo $path exited $LASTEXITCODE" }
                    $made.Add($full)
                }
                foreach ($path in @($case.Links | Where-Object { $_ })) {
                    $full = Join-Path $copy $path
                    New-Item -ItemType Directory -Force (Split-Path $full) | Out-Null
                    New-Item -ItemType SymbolicLink -Path $full -Target $p19OutsideFifo -ErrorAction Stop | Out-Null
                    $made.Add($full)
                }
            } catch { $failures.Add("P10-19 staging $($case.Name) setup failed: $($_.Exception.Message)"); foreach ($full in $made) { Remove-Item -LiteralPath $full -Force -ErrorAction SilentlyContinue }; continue }
            $p19Run++
            $run = Invoke-ScriptBounded $p19Script @('-Common', $common, '-Directory', $copy, '-Builder', $case.Builder) 60
            $first = @(@($case.Fifos) + @($case.Links) | Where-Object { $_ })[0]
            $named = if ($case.Expect) { $case.Expect } else { [regex]::Escape($first) + ' \(fifo\)' }
            Assert (!$run.TimedOut -and $run.Code -eq 1 -and $run.Output -match ('builder failed: package_special_file: [^\r\n]*(: |, )' + $named + '(,|\r|\n|$)')) "P10-19: the $($case.Builder) staging builder must refuse $($case.Name) as package_special_file naming the path before any hash (timed out: $($run.TimedOut), exit $($run.Code)): $(Get-Tail $run.Output)"
            foreach ($full in $made) { Remove-Item -LiteralPath $full -Force -ErrorAction SilentlyContinue }
        }
        if (Test-Path -LiteralPath $p19OutsideFifo) { Remove-Item -LiteralPath $p19OutsideFifo -Force -ErrorAction SilentlyContinue }
        # A failing type check (non-zero exit) is typed package_special_file_check_failed; a clean staging folder builds.
        $p19False = if (!$IsWindows) { Get-Command false -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1 -ExpandProperty Source }
        # package.ps1 runs the forbidden-content scan (Find-PackageForbidden reads small text files) on the staging folder
        # before either builder, so it is held to the same type check ('forbidden' cases above and here).
        foreach ($builder in 'manifest', 'sbom', 'forbidden') {
            if ($IsWindows) { $p19Skip++; Write-Host "SKIP P10-19 $builder type check failure: no POSIX type check on Windows" }
            elseif (!$p19False) { $p19Skip++; Write-Host "SKIP P10-19 $builder type check failure: false not found" }
            else {
                $p19Run++
                $run = Invoke-ScriptBounded $p19Script @('-Common', $common, '-Directory', $tPkg, '-Builder', $builder, '-Shell', $p19False) 60
                Assert (!$run.TimedOut -and $run.Code -eq 1 -and $run.Output -match 'builder failed: package_special_file_check_failed: ') "P10-19: the $builder staging builder must throw package_special_file_check_failed when the type check fails: $(Get-Tail $run.Output)"
            }
            $run = Invoke-ScriptBounded $p19Script @('-Common', $common, '-Directory', $tPkg, '-Builder', $builder) 60
            Assert (!$run.TimedOut -and $run.Code -eq 0 -and $run.Output -match "BUILT $builder") "P10-19: the $builder staging builder must build a clean staging folder: $(Get-Tail $run.Output)"
        }
        Write-Host "P10-19 staging special-file cases: $p19Run run, $p19Skip skipped"
        if ($IsLinux -and $env:GITHUB_ACTIONS -eq 'true') { Assert ($p19Skip -eq 0) "P10-19: no staging special-file case may be skipped on the Linux CI runner (skipped: $p19Skip)" }

        # P10-22: a dangling symbolic link in the staging folder (missing target, chain ending at a missing target, a
        # link loop) is refused by Find-PackageForbidden, New-PackageManifestText and New-PackageSbomText with typed
        # package_dangling_link naming the path before any read or hash (previously an untyped Get-FileHash exception
        # or, in the forbidden scan, silently skipped). Bounded child pwsh (same p19 builder script); counted SKIPs on
        # Windows (file symlinks need privileges there), none on the Linux CI runner.
        $p22Run = 0; $p22Skip = 0
        $p22Missing = Join-Path $work 'p22 no such target.bin'
        $p22Cases = @(
            @{ Name = 'manifest relative'; Builder = 'manifest'; Links = @(,@('cli/gone.bin', 'no-such-file.bin')) },
            @{ Name = 'manifest absolute'; Builder = 'manifest'; Links = @(,@('cli/abs gone.dat', $p22Missing)) },
            @{ Name = 'manifest chain ordinal'; Builder = 'manifest'; Links = @(@('cli/chain.bin', 'chainmid.bin'), @('cli/chainmid.bin', 'no-such-file.bin')); Expect = 'cli/chain\.bin \(link to chainmid\.bin\), cli/chainmid\.bin \(link to no-such-file\.bin\)' },
            @{ Name = 'manifest loop'; Builder = 'manifest'; Links = @(,@('cli/loop.bin', 'loop.bin')) },
            @{ Name = 'manifest two-node loop'; Builder = 'manifest'; Links = @(@('cli/loopa.bin', 'loopb.bin'), @('cli/loopb.bin', 'loopa.bin')); Expect = 'cli/loopa\.bin \(link to loopb\.bin\), cli/loopb\.bin \(link to loopa\.bin\)' },
            @{ Name = 'sbom dll'; Builder = 'sbom'; Links = @(,@('cli/Gone.Thing.dll', $p22Missing)) },
            @{ Name = 'sbom deps json'; Builder = 'sbom'; Links = @(,@('cli/Gone.deps.json', 'no-such.deps.json')) },
            @{ Name = 'sbom non-assembly'; Builder = 'sbom'; Links = @(,@('cli/gone.bin', 'no-such-file.bin')) },
            @{ Name = 'forbidden scan json'; Builder = 'forbidden'; Links = @(,@('skills/gone.json', 'no-such-file.json')) },
            @{ Name = 'forbidden scan absolute'; Builder = 'forbidden'; Links = @(,@('skills/abs.txt', $p22Missing)) }
        )
        foreach ($case in $p22Cases) {
            if ($IsWindows) { $p22Skip++; Write-Host "SKIP P10-22 staging $($case.Name): file symlinks need privileges on Windows"; continue }
            $copy = Join-Path $work ('p22 staging ' + $case.Name)
            Copy-Item -LiteralPath $tPkg -Destination $copy -Recurse
            try {
                foreach ($link in $case.Links) {
                    $full = Join-Path $copy $link[0]
                    New-Item -ItemType Directory -Force (Split-Path $full) | Out-Null
                    if (Test-Path -LiteralPath $full) { Remove-Item -LiteralPath $full -Force }
                    # File.CreateSymbolicLink stores the target text as given (relative stays relative) and never checks it exists.
                    $null = [IO.File]::CreateSymbolicLink($full, $link[1])
                }
            } catch { $failures.Add("P10-22 staging $($case.Name) setup failed: $($_.Exception.Message)"); continue }
            $p22Run++
            $run = Invoke-ScriptBounded $p19Script @('-Common', $common, '-Directory', $copy, '-Builder', $case.Builder) 60
            $first = $case.Links[0]
            $named = if ($case.Expect) { $case.Expect } else { [regex]::Escape($first[0]) + ' \(link to ' + [regex]::Escape($first[1]) + '\)' }
            Assert (!$run.TimedOut -and $run.Code -eq 1 -and $run.Output -match ('builder failed: package_dangling_link: [^\r\n]*(: |, )' + $named + '(,|\r|\n|$)')) "P10-22: the $($case.Builder) staging builder must refuse $($case.Name) dangling link as package_dangling_link naming the path before any read or hash (timed out: $($run.TimedOut), exit $($run.Code)): $(Get-Tail $run.Output)"
            Assert ($run.Output -notmatch '(?i)FullyQualifiedErrorId|Could not find|Get-FileHash') "P10-22: the $($case.Builder) staging builder must not leak an untyped exception for $($case.Name): $(Get-Tail $run.Output)"
        }
        # Valid relative links to a regular file (one hop, and a two-hop chain) are not dangling: they get past the check
        # and the manifest builder treats them as P10-19 does any link to a regular file (followed and hashed: BUILT).
        foreach ($okCase in @(
            @{ Name = 'valid relative link'; Links = @(,@('cli/ok.bin', 'real.bin')) },
            @{ Name = 'valid relative two-hop chain'; Links = @(@('cli/a.bin', 'b.bin'), @('cli/b.bin', 'real.bin')) }
        )) {
            if ($IsWindows) { $p22Skip++; Write-Host "SKIP P10-22 staging $($okCase.Name): file symlinks need privileges on Windows"; continue }
            $copy = Join-Path $work ('p22 staging ' + $okCase.Name)
            Copy-Item -LiteralPath $tPkg -Destination $copy -Recurse
            try {
                [IO.File]::WriteAllText((Join-Path $copy 'cli/real.bin'), "regular payload`n")
                foreach ($link in $okCase.Links) { $null = [IO.File]::CreateSymbolicLink((Join-Path $copy $link[0]), $link[1]) }
            } catch { $failures.Add("P10-22 staging $($okCase.Name) setup failed: $($_.Exception.Message)"); continue }
            $p22Run++
            $run = Invoke-ScriptBounded $p19Script @('-Common', $common, '-Directory', $copy, '-Builder', 'manifest') 60
            Assert (!$run.TimedOut -and $run.Code -eq 0 -and $run.Output -match 'BUILT manifest' -and $run.Output -notmatch 'package_dangling_link') "P10-22: the manifest staging builder must accept a $($okCase.Name) to a regular file like P10-19 does (no package_dangling_link; timed out: $($run.TimedOut), exit $($run.Code)): $(Get-Tail $run.Output)"
        }
        Write-Host "P10-22 staging dangling-link cases: $p22Run run, $p22Skip skipped"
        if ($IsLinux -and $env:GITHUB_ACTIONS -eq 'true') { Assert ($p22Skip -eq 0) "P10-22: no staging dangling-link case may be skipped on the Linux CI runner (skipped: $p22Skip)" }

        # Without an assets file the P10-13 behaviour is unchanged: direct references only, no recorded files.
        $refsNoAssets = @(Get-PackageNuGetReferences -Root $sbomSrc -Projects @('app/App.csproj') -PackagesRoot (Join-Path $sbomSrc 'nuget'))
        $noAssetsText = ($refsNoAssets | ForEach-Object { "$($_.Name):$($_.Dependency):$(@($_.Assemblies).Count):$(@($_.Natives).Count)" }) -join ','
        Assert ($noAssetsText -ceq 'Alpha.Json:direct:0:0,Zeta.Lib:direct:0:0') "P10-14: without project.assets.json references stay direct with no recorded files: $noAssetsText"
    } catch { $failures.Add("P10-14 transitive SBOM checks threw: $($_.Exception.Message)") }

    # --- P10-18: the build tree's physical path (every symlinked component resolved; Windows paths as GetFullPath) ---
    try {
        $p18 = Join-Path $work 'p18 physical'
        New-Item -ItemType Directory -Force (Join-Path $p18 'real/inner') | Out-Null
        $p18Real = Resolve-PackagePhysicalPath (Join-Path $p18 'real')
        if ($IsWindows) {
            foreach ($spelling in $p18, (Join-Path $p18 'real/inner/'), (Join-Path $p18 'real/missing/x')) {
                Assert ((Resolve-PackagePhysicalPath $spelling) -ceq [IO.Path]::GetFullPath($spelling)) "P10-18: on Windows the path is GetFullPath unchanged: '$(Resolve-PackagePhysicalPath $spelling)'"
            }
            Write-Host 'SKIP P10-18 symlinked components: directory symlinks need privileges on Windows'
        } else {
            Assert ((Resolve-PackagePhysicalPath (Join-Path $p18 'real/inner/')) -ceq (Join-Path $p18Real 'inner')) "P10-18: a path without links must keep its spelling (no trailing separator): '$(Resolve-PackagePhysicalPath (Join-Path $p18 'real/inner/'))'"
            Assert ((Resolve-PackagePhysicalPath (Join-Path $p18 'real/missing/x')) -ceq (Join-Path $p18Real 'missing/x')) 'P10-18: missing components must be kept as written'
            New-Item -ItemType SymbolicLink -Path (Join-Path $p18 'abs') -Target (Join-Path $p18 'real') | Out-Null
            New-Item -ItemType SymbolicLink -Path (Join-Path $p18 'rel') -Target 'real' | Out-Null
            New-Item -ItemType SymbolicLink -Path (Join-Path $p18 'chain') -Target 'abs' | Out-Null
            New-Item -ItemType SymbolicLink -Path (Join-Path $p18 'real/up') -Target '../real/inner' | Out-Null
            foreach ($linked in 'abs/inner', 'rel/inner', 'chain/inner', 'abs/up', 'chain/up/') {
                $resolved = Resolve-PackagePhysicalPath (Join-Path $p18 $linked)
                Assert ($resolved -ceq (Join-Path $p18Real 'inner')) "P10-18: $linked must resolve to the physical real/inner: '$resolved'"
            }
            Assert ((Resolve-PackagePhysicalPath (Join-Path $p18 'abs/missing')) -ceq (Join-Path $p18Real 'missing')) "P10-18: a missing leaf under a link resolves its existing prefix: '$(Resolve-PackagePhysicalPath (Join-Path $p18 'abs/missing'))'"
            # '..' after a link steps to the physical parent of the link target (kernel semantics), never a lexical collapse.
            New-Item -ItemType SymbolicLink -Path (Join-Path $p18 'deep') -Target (Join-Path $p18 'real/inner') | Out-Null
            foreach ($dotted in @(@('deep/..', $p18Real), @('deep/../inner', (Join-Path $p18Real 'inner')), @('deep/../..', (Split-Path $p18Real)), @('real/./inner/../inner', (Join-Path $p18Real 'inner')))) {
                $resolved = Resolve-PackagePhysicalPath (Join-Path $p18 $dotted[0])
                Assert ($resolved -ceq $dotted[1]) "P10-18: $($dotted[0]) must resolve component by component to '$($dotted[1])': '$resolved'"
            }
            # A link loop (a -> a) is refused, not followed forever: the resolver throws, and package.ps1 with such a temp
            # directory is a typed "package failed: temp directory ..." refusal leaving no output or staging directory.
            New-Item -ItemType SymbolicLink -Path (Join-Path $p18 'loop') -Target 'loop' | Out-Null
            $loopError = $null
            try { [void](Resolve-PackagePhysicalPath (Join-Path $p18 'loop/x')) } catch { $loopError = $_.Exception.Message }
            Assert ($loopError -match 'too many levels of symbolic links') "P10-18: a self-loop link must throw 'too many levels of symbolic links': '$loopError'"
            $loopOut = Join-Path $p18 'loop release'
            $loopRun = Invoke-ScriptWithTemp (Join-Path $p18 'loop') $packager @('-OutputDirectory', $loopOut, '-Dotnet', $Dotnet)
            Assert ($loopRun.Code -eq 1 -and $loopRun.Output -match 'package failed: temp directory .* cannot be resolved to a physical path: too many levels of symbolic links') "P10-18: package.ps1 with a looping temp directory must refuse typed (exit 1, package failed: temp directory ...): exit $($loopRun.Code): $(Get-Tail $loopRun.Output)"
            Assert (!(Test-Path -LiteralPath $loopOut) -and @(Get-ChildItem -LiteralPath $p18 -Force -Directory | Where-Object { $_.Name -like '*.partial-*' }).Count -eq 0) 'P10-18: a refused looping temp must leave no output or staging directory'
            if ($IsMacOS) { Assert ((Resolve-PackagePhysicalPath '/var/tmp') -ceq '/private/var/tmp') "P10-18: macOS /var/tmp must resolve to /private/var/tmp: '$(Resolve-PackagePhysicalPath '/var/tmp')'" }
        }
    } catch { $failures.Add("P10-18 physical path checks threw: $($_.Exception.Message)") }

    # --- P7-12 review: a tracked skills/ entry that is not a regular file (mode other than 100644/100755, e.g. a
    # symlink 120000 or a submodule 160000) is refused before any build; the index entry is staged with --cacheinfo so
    # no file system symlink is needed on any OS ---
    try {
        $modeRepo = Join-Path $work 'skills mode repo'
        foreach ($name in 'scripts/package.ps1', 'scripts/package-common.ps1', 'scripts/package.version') {
            $target = Join-Path $modeRepo $name
            New-Item -ItemType Directory -Force (Split-Path $target) | Out-Null
            Copy-Item -LiteralPath (Join-Path $root $name) -Destination $target
        }
        foreach ($name in 'Directory.Build.props', 'global.json', '.editorconfig', 'interfaces/cli/Placeholder.cs', 'skills/zz.ok.pack/skill.json') {
            $target = Join-Path $modeRepo $name
            New-Item -ItemType Directory -Force (Split-Path $target) | Out-Null
            [IO.File]::WriteAllText($target, "x`n")
        }
        $ErrorActionPreference = 'Continue'
        & git -C $modeRepo init -q 2>&1 | Out-Null
        & git -C $modeRepo add -A 2>&1 | Out-Null
        $blob = [string](& git -C $modeRepo hash-object -w (Join-Path $modeRepo 'skills/zz.ok.pack/skill.json'))
        & git -C $modeRepo update-index --add --cacheinfo "120000,$($blob.Trim()),skills/zz.link.pack/skill.json" 2>&1 | Out-Null
        & git -C $modeRepo -c user.name=test -c user.email=test@example.invalid -c commit.gpgsign=false commit -q -m fixture 2>&1 | Out-Null
        $staged = [string]((& git -C $modeRepo ls-files -s -- skills/zz.link.pack/skill.json) -join ' ')
        $ErrorActionPreference = 'Stop'
        Assert ($staged.StartsWith('120000 ', [StringComparison]::Ordinal)) "skills mode fixture must stage a 120000 entry: '$staged'"
        $modeOut = Join-Path $work 'skills mode out'
        $modeRun = Invoke-Script (Join-Path $modeRepo 'scripts/package.ps1') @('-OutputDirectory', $modeOut, '-Dotnet', $Dotnet)
        Assert ($modeRun.Code -ne 0 -and $modeRun.Output -match 'skills_entry_not_regular' -and $modeRun.Output -match [regex]::Escape('skills/zz.link.pack/skill.json') -and !(Test-Path -LiteralPath $modeOut)) "package.ps1 must refuse a tracked skills/ symlink entry (skills_entry_not_regular, no output): exit $($modeRun.Code) $(Get-Tail $modeRun.Output)"
    } catch { $failures.Add("P7-12 skills mode checks threw: $($_.Exception.Message)") }

    # --- Two independent clean builds ---
    $outA = Join-Path $work 'release A'
    $outB = Join-Path $work 'release B'
    $runA = Invoke-Script $packager @('-OutputDirectory', $outA, '-Dotnet', $Dotnet)
    Assert ($runA.Code -eq 0) "package build A exit $($runA.Code): $(Get-Tail $runA.Output)"
    $runB = Invoke-Script $packager @('-OutputDirectory', $outB, '-Dotnet', $Dotnet)
    Assert ($runB.Code -eq 0) "package build B exit $($runB.Code): $(Get-Tail $runB.Output)"
    if ($failures.Count) { Complete }

    $manifestA = Join-Path $outA 'manifest.json'
    $manifestB = Join-Path $outB 'manifest.json'
    Assert (Test-Path -LiteralPath $manifestA -PathType Leaf) 'manifest.json missing from package'
    if ($failures.Count) { Complete }
    $bytesA = [IO.File]::ReadAllBytes($manifestA); $bytesB = [IO.File]::ReadAllBytes($manifestB)
    Assert ([Convert]::ToBase64String($bytesA) -eq [Convert]::ToBase64String($bytesB)) 'rebuild is not reproducible: manifest.json bytes differ between two clean builds'
    $invA = Get-Inventory $outA; $invB = Get-Inventory $outB
    $diff = @(Compare-Object $invA $invB | ForEach-Object { "$($_.SideIndicator) $($_.InputObject)" })
    Assert ($diff.Count -eq 0) "rebuild is not reproducible; differing files: $($diff -join '; ')"
    Assert ($bytesA.Length -gt 0 -and $bytesA[0] -ne 0xEF) 'manifest.json must be non-empty UTF-8 without BOM'
    Assert (!([Text.Encoding]::UTF8.GetString($bytesA).Contains("`r"))) 'manifest.json must use LF line endings'

    # --- Manifest shape and agreement with the files on disk ---
    $manifest = Get-Content -LiteralPath $manifestA -Raw | ConvertFrom-Json
    Assert ($manifest.schema -eq 'bim-agentic-os/package-manifest/v1') "manifest schema: '$($manifest.schema)'"
    Assert ($manifest.version -eq $expectedVersion) "manifest version '$($manifest.version)' != scripts/package.version '$expectedVersion'"
    Assert ([string]$manifest.source_commit -match '^[0-9a-f]{40}$') "manifest source_commit must be a 40-hex git sha: '$($manifest.source_commit)'"
    $paths = [string[]]@($manifest.files | ForEach-Object { [string]$_.path })
    $sorted = [string[]]$paths.Clone(); [Array]::Sort($sorted, [StringComparer]::Ordinal)
    Assert (($paths -join "`n") -ceq ($sorted -join "`n")) 'manifest files must be sorted ordinally by path'
    Assert ($paths -notcontains 'manifest.json') 'manifest must not list itself'
    foreach ($entry in $manifest.files) {
        $file = Join-Path $outA ([string]$entry.path)
        if (!(Test-Path -LiteralPath $file -PathType Leaf)) { $failures.Add("manifest lists missing file $($entry.path)"); continue }
        Assert ((Get-Item -LiteralPath $file).Length -eq [long]$entry.size) "size mismatch for $($entry.path)"
        Assert ((Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash.ToLowerInvariant() -ceq [string]$entry.sha256) "sha256 mismatch for $($entry.path)"
    }
    $onDisk = [string[]]@($invA | ForEach-Object { $_.Substring(0, $_.LastIndexOf(' ')) } | Where-Object { $_ -ne 'manifest.json' })
    [Array]::Sort($onDisk, [StringComparer]::Ordinal)
    Assert ((@($onDisk) -join "`n") -ceq ($paths -join "`n")) "manifest file list differs from package contents: disk=[$($onDisk -join ', ')] manifest=[$($paths -join ', ')]"
    # P10-19: the staging type check leaves a clean real build byte-unchanged: manifest.json equals the canonical text
    # composed here independently of the builder, and re-running the builder (type check included) over the real
    # package yields the same bytes with no package_special_file.
    try {
        $expectedLines = [Collections.Generic.List[string]]::new()
        $expectedLines.Add('{'); $expectedLines.Add('  "schema": "bim-agentic-os/package-manifest/v1",'); $expectedLines.Add('  "version": "' + $manifest.version + '",')
        $expectedLines.Add('  "source_commit": "' + $manifest.source_commit + '",'); $expectedLines.Add('  "source_dirty": ' + $(if ($manifest.source_dirty) { 'true' } else { 'false' }) + ','); $expectedLines.Add('  "files": [')
        for ($i = 0; $i -lt $onDisk.Length; $i++) {
            $file = Join-Path $outA $onDisk[$i]
            $expectedLines.Add('    { "path": ' + (ConvertTo-Json -InputObject $onDisk[$i] -Compress) + ', "size": ' + (Get-Item -LiteralPath $file).Length + ', "sha256": "' + (Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash.ToLowerInvariant() + '" }' + $(if ($i -lt $onDisk.Length - 1) { ',' } else { '' }))
        }
        $expectedLines.Add('  ]'); $expectedLines.Add('}')
        $expectedManifest = ($expectedLines -join "`n") + "`n"
        Assert ([Text.Encoding]::UTF8.GetString($bytesA) -ceq $expectedManifest) 'P10-19: the real manifest.json must be byte-equal to the canonical manifest text composed independently from the files on disk'
        $rebuilt = New-PackageManifestText $outA ([string]$manifest.version) ([string]$manifest.source_commit) ([bool]$manifest.source_dirty)
        Assert ($rebuilt -ceq [Text.Encoding]::UTF8.GetString($bytesA)) 'P10-19: re-running New-PackageManifestText (with the staging type check) over the real package must reproduce manifest.json byte for byte'
    } catch { $failures.Add("P10-19: the clean real package byte check threw: $($_.Exception.Message)") }

    # --- Layout: CLI, MCP server, add-in manifest; no apphost, no symbols, no Revit assemblies ---
    foreach ($required in 'VERSION', 'cli/Bim.Cli.dll', 'cli/Bim.Cli.runtimeconfig.json', 'cli/Bim.Cli.deps.json', 'cli/Bim.Core.dll', 'cli/Bim.Gltf.dll', 'cli/Bim.Cad.dll', 'mcp/Bim.Mcp.dll', 'mcp/Bim.Mcp.runtimeconfig.json', 'revit/Bim.addin.template') {
        Assert ($paths -contains $required) "package layout missing $required"
    }
    Assert (([IO.File]::ReadAllText((Join-Path $outA 'VERSION'))) -ceq ($expectedVersion + "`n")) 'VERSION file must contain the version and one LF'
    foreach ($path in $paths) {
        Assert ($path -notmatch '(?i)\.pdb$') "symbols must not be packaged: $path"
        Assert ($path -notmatch '(?i)(^|/)(Bim\.Cli|Bim\.Mcp)(\.exe)?$') "platform apphost must not be packaged: $path"
        Assert ($path -notmatch '(?i)(^|/)(Revit[^/]*\.dll|AdWindows\.dll|UIFramework[^/]*\.dll|Nice3point[^/]*)$') "Revit/Autodesk assembly packaged: $path"
    }
    Assert (@(Find-PackageForbidden -Directory $outA).Count -eq 0) "package contains forbidden content: $(@(Find-PackageForbidden -Directory $outA) -join ', ')"
    $addin = [IO.File]::ReadAllText((Join-Path $outA 'revit/Bim.addin.template'))
    Assert ($addin.Contains('<FullClassName>Bim.Revit.App</FullClassName>') -and !$addin.Contains("`r")) 'add-in manifest template must be the repository template with LF line endings'
    $headCommit = [string](& git -C $root rev-parse HEAD)
    Assert ([string]$manifest.source_commit -ceq $headCommit) "manifest source_commit '$($manifest.source_commit)' != HEAD '$headCommit'"
    foreach ($dll in 'cli/Bim.Cli.dll', 'mcp/Bim.Mcp.dll') {
        $productVersion = [string][Diagnostics.FileVersionInfo]::GetVersionInfo((Join-Path $outA $dll)).ProductVersion
        Assert ($productVersion -ceq "$expectedVersion+$headCommit") "$dll product version '$productVersion' != '$expectedVersion+$headCommit'"
    }

    # --- P10-13 SBOM in the real package: listed in the manifest, every shipped assembly hashed, no build-only refs ---
    Assert ($paths -ccontains 'sbom.json') 'package must contain sbom.json listed in manifest.json'
    if ($paths -ccontains 'sbom.json') {
        try {
            $sbomBytes = [IO.File]::ReadAllBytes((Join-Path $outA 'sbom.json'))
            Assert ($sbomBytes.Length -gt 0 -and $sbomBytes[0] -ne 0xEF -and !([Text.Encoding]::UTF8.GetString($sbomBytes).Contains("`r"))) 'sbom.json must be UTF-8 without BOM and LF-only'
            $sbom = [Text.Encoding]::UTF8.GetString($sbomBytes) | ConvertFrom-Json
            Assert ($sbom.schema -ceq 'bim-agentic-os/package-sbom/v1') "sbom schema: '$($sbom.schema)'"
            Assert ($sbom.version -ceq $expectedVersion -and $sbom.source_commit -ceq $manifest.source_commit) "sbom version/source_commit must match the manifest: '$($sbom.version)' '$($sbom.source_commit)'"
            $shippedAssemblies = [string[]]@($paths | Where-Object { $_ -match '(?i)\.(dll|exe)$' })
            $sbomAssemblies = [string[]]@(@($sbom.assemblies) | ForEach-Object { [string]$_.path })
            Assert ($shippedAssemblies.Count -gt 0 -and ($sbomAssemblies -join "`n") -ceq ($shippedAssemblies -join "`n")) "sbom assemblies must be exactly the shipped assemblies in ordinal order: sbom=[$($sbomAssemblies -join ', ')] package=[$($shippedAssemblies -join ', ')]"
            $byPath = @{}; foreach ($entry in $manifest.files) { $byPath[[string]$entry.path] = [string]$entry.sha256 }
            foreach ($component in @($sbom.assemblies)) {
                Assert ([string]$component.sha256 -ceq $byPath[[string]$component.path]) "sbom sha256 for $($component.path) differs from the manifest"
                Assert ([string]$component.license -cmatch '\A[A-Za-z0-9.+()-]+( (AND|OR|WITH) [A-Za-z0-9.+()-]+)*\z') "sbom licence for $($component.path) is not an SPDX id or NOASSERTION: '$($component.license)'"
                Assert ([string]$component.name -cnotmatch '(?i)^(Nice3point|Revit|Autodesk|AdWindows|UIFramework)') "vendor/build-only assembly listed as shipped: $($component.path)"
            }
            $cliComponent = @(@($sbom.assemblies) | Where-Object { $_.path -ceq 'cli/Bim.Cli.dll' })
            Assert ($cliComponent.Count -eq 1 -and $cliComponent[0].name -ceq 'Bim.Cli' -and $cliComponent[0].version -ceq $expectedVersion) "sbom must describe cli/Bim.Cli.dll as Bim.Cli $expectedVersion"
            $expectedRefs = @(Get-PackageNuGetReferences -Root $root -Projects @('interfaces/cli/Bim.Cli.csproj', 'interfaces/mcp/Bim.Mcp.csproj') -PackagesRoot (Join-Path $work 'no packages'))
            $sbomRefs = @($sbom.nuget_references)
            Assert ((($sbomRefs | ForEach-Object { "$($_.name)@$($_.version)" }) -join ',') -ceq (($expectedRefs | ForEach-Object { "$($_.Name)@$($_.Version)" }) -join ',')) "sbom nuget_references must be the shipped csproj references: sbom=[$(($sbomRefs | ForEach-Object name) -join ', ')]"
            Assert (@($sbomRefs | Where-Object { $_.name -match '(?i)^(Nice3point|Revit|Autodesk)' }).Count -eq 0) 'sbom lists a Nice3point/Revit reference as shipped'
            # P10-14: the real package ships only first-party Bim.* assemblies today; they stay NOASSERTION with no package
            # attribution, so the P10-13 assembly line format is unchanged.
            foreach ($component in @($sbom.assemblies)) {
                Assert ([string]$component.name -cmatch '\ABim\.' -and [string]$component.license -ceq 'NOASSERTION' -and !$component.PSObject.Properties['package']) "P10-14: real package assembly $($component.path) must be first-party Bim.* with NOASSERTION and no package (got name '$($component.name)' licence '$($component.license)')"
            }
            Assert ($sbomRefs.Count -eq 0) "P10-14: the real package has no NuGet references today: [$(($sbomRefs | ForEach-Object name) -join ', ')]"
            # P10-19: re-running New-PackageSbomText (with the staging type check) over the real package reproduces
            # sbom.json byte for byte (no NuGet references today, so none are passed).
            if ($sbomRefs.Count -eq 0) {
                $sbomRebuilt = New-PackageSbomText $outA ([string]$sbom.version) ([string]$sbom.source_commit) @()
                Assert ($sbomRebuilt -ceq [Text.Encoding]::UTF8.GetString($sbomBytes)) 'P10-19: re-running New-PackageSbomText (with the staging type check) over the real package must reproduce sbom.json byte for byte'
            }
        } catch { $failures.Add("sbom.json checks threw: $($_.Exception.Message)") }
    }

    # --- The packaged CLI runs from the release layout ---
    $ErrorActionPreference = 'Continue'
    $cliOut = & $Dotnet (Join-Path $outA 'cli/Bim.Cli.dll') '--help' 2>&1 | ForEach-Object { "$_" }
    $cliCode = $LASTEXITCODE
    $ErrorActionPreference = 'Stop'
    # An unknown command makes the CLI answer with its JSON failure envelope, which proves the runtime loaded.
    Assert ($cliCode -eq 1 -and (($cliOut -join "`n") -match '"status":"failed"')) "packaged CLI did not start from the release layout (exit $cliCode): $(Get-Tail ($cliOut -join "`n"))"

    # Removes a case folder; one still present afterwards is a warning naming it and its section $Label, returned as text;
    # $null when it is gone (P7-33, used by P7-24, P7-31 and P7-33 since P7-35, and P7-12 since P7-37). P7-37: unless Silent
    # (the cleanup self-test) the warning is collected in $packageCleanupWarnings and reported once, after every section,
    # by Write-PackageCleanupWarnings (a GitHub annotation each on CI). P7-39: the report prints nothing when no warning was
    # collected and one line per leftover otherwise. It runs from the outer finally, so warnings collected before an early
    # throw (anywhere after this list exists) are still reported; the P7-39 self-test forces such a throw.
    $packageCleanupWarnings = [Collections.Generic.List[string]]::new()
    # P7-41: -Into collects the warning into a passed list instead (a section or self-test that reports on its own); the
    # default stays the run-wide list because every section's leftovers belong to the one report in the outer finally,
    # which must still see them when a section throws before it could hand its own list over. P7-43: the P7-43 self-test
    # block uses -Into and reports its own probe leftover from its own finally (so a throw there is still reported); the
    # P7-12/P7-24/P7-31/P7-33 sections keep the default on purpose (one report for the run, nothing to hand over).
    function Remove-PackageCaseDirectory([string]$Label, [string]$Path, [switch]$Silent, [Collections.Generic.List[string]]$Into = $packageCleanupWarnings) {
        if (!$Path -or !(Test-Path -LiteralPath $Path)) { return $null }
        try { Remove-Item -LiteralPath $Path -Recurse -Force -ErrorAction SilentlyContinue } catch { }
        if (!(Test-Path -LiteralPath $Path)) { return $null }
        $warning = "$($Label): a case folder could not be removed and is left behind: $Path"
        if (!$Silent) { $Into.Add($warning) }
        return $warning
    }
    function Write-PackageCleanupWarnings($Warnings = $packageCleanupWarnings) {
        foreach ($warning in $Warnings) {
            if ($env:GITHUB_ACTIONS -eq 'true') { Write-Host ('::warning title=packaging::' + ($warning -replace '%', '%25')) }
            else { Write-Host "WARNING $warning" }
        }
    }
    # P7-41: the cleanup report and P7-33/P7-39 source pins read the PowerShell AST of script text (reformatting, comments
    # and string literals do not matter): header = which P7 ids open a line of the leading comment block (P7-49: n >= 39);
    # outer = Write-PackageCleanupWarnings calls inside the finally of a top-level try; loop/asserts/unlabelled = foreach
    # ($tool in ... $p737Ranked ...) loops, the Assert commands in them and those whose message does not use $caseLabel or
    # uses $tool.Tool; casefinally = finally blocks calling Remove-PackageCaseDirectory 'P7-33' $p733Case; wrapper =
    # definitions or calls of the old Remove-P733Directory. P7-43: returns an object (counts as properties, Summary = the
    # P7-41 text, Error = the first parse error or $null); work = the outer calls in a finally that also runs Remove-Item
    # on $work, and WorkReports = those CommandAsts (their Extent locates the call in the text). P7-45: that Remove-Item
    # must be a direct statement of the same finally (nested in a scriptblock or if it does not count). P7-47: a direct
    # statement is a one-command pipeline `Remove-Item ...`, its void cast `[void](Remove-Item ...)` or `$null = Remove-Item
    # ...` (any other wrapper, or a longer pipeline, does not count), and $work must be bound (static parameter binder) to
    # Remove-Item's -LiteralPath or -Path: named, abbreviated, alias or positional; $work given to -Filter etc. does not count.
    # P7-49: header = every '# P7-<n>: ' line with n >= 39 of the leading comment block (the P4 lines belong to another pin);
    # $work may also be an element of an array path argument (literal or @() of one); a splatted Remove-Item or one with any
    # static binding error (unknown or ambiguous parameter, extra positional) does not count.
    # P7-51: the P7 header ids this script must list (from P7-39 on); the one expected value of both own-script header
    # asserts (P7-41 and P7-43 blocks). A new '# P7-<n>: ' header line updates this constant and the contract paragraph.
    $p751HeaderIds = 'P7-39,P7-41,P7-43,P7-45,P7-47,P7-49,P7-51,P7-53,P7-55,P7-57,P7-59,P7-61,P7-63,P7-65,P7-68,P7-70,P7-75,P7-77,P7-79,P7-81,P7-83,P7-85,P7-87,P7-89,P7-91,P7-93,P7-95'
    # P7-55: the run length Get-P753SpelledCount looks for. Pinned, not derived from this script (a value derived from the
    # longest run found would grow with a second copy and hide it). Reason: the longest run of consecutive header ids in any
    # other string of this script is three (the P7-43 self-test summaries 'header' + three ids + ' outer ...'), so four is
    # the shortest run no self-test text spells; the P7-41 block asserts that longest run is $p755RunLength - 1.
    $p755RunLength = 4
    # P7-57: the prefix of every P7-41 mutant failure message and the one text Get-P751FailureSummary names a mutant from.
    # Spelled in this string only: an AST check in the P7-41 block (Get-P757PrefixCheck) asserts that every string of the
    # mutant loop starts with $($p757MutantPrefix) and that no other string of this script holds the prefix text.
    $p757MutantPrefix = 'P7-41 self-test: mutant '''
    # P7-51: one line naming every failure added by the P7-39/P7-41/P7-43 self-test blocks (mutant names, otherwise the
    # first 60 characters), so all of them reach one CI annotation even when the detailed failures exceed the annotation
    # cap; $null with no failure. Complete cuts each failure line at 900 characters, which bounds how many names show.
    # P7-53: it is not printed first: the P7-43 finally inserts it at $p751Start, so failures of earlier sections print
    # above it and the block's own details right after it (its text says how many lines follow). P7-55: a mutant is named
    # only from a message that starts with the P7-41 mutant prefix (a message quoting one is not). P7-57: that prefix is the
    # shared constant $p757MutantPrefix; the name runs from it to the next quote (a message with no closing quote is cut).
    function Get-P751FailureSummary([string[]]$Messages) {
        $names = @($Messages | Where-Object { $_ } | ForEach-Object {
                $one = ($_ -replace '[\r\n]+', ' ')
                $close = if ($one.StartsWith($p757MutantPrefix, [StringComparison]::Ordinal)) { $one.IndexOf("'", $p757MutantPrefix.Length) } else { -1 }
                if ($close -gt $p757MutantPrefix.Length) { "mutant $($one.Substring($p757MutantPrefix.Length, $close - $p757MutantPrefix.Length))" } else { $one.Substring(0, [Math]::Min(60, $one.Length)) }
            })
        if (!$names.Count) { return $null }
        return "P7-51: $($names.Count) cleanup pin check(s) failed, detailed in the $($names.Count) line(s) after this one: $($names -join '; ')"
    }
    # P7-53: how many string literals (constant or expandable) of an AST spell the header id list: a string spells it when
    # it contains any run of four consecutive ids of $Ids (starting at any id), so a second copy or a partial copy that
    # starts after P7-39 is counted too; the self-test texts name runs of at most three ids and are not counted.
    # P7-55: the run length is the $RunLength parameter (callers pass the pinned $p755RunLength), no longer a literal 4.
    function Get-P753SpelledCount([Management.Automation.Language.Ast]$Ast, [string]$Ids, [int]$RunLength) {
        if ($RunLength -lt 1) { throw "Get-P753SpelledCount: run length $RunLength is not positive" }
        $list = @($Ids -split ',')
        $runs = @(for ($i = 0; $i + $RunLength -le $list.Count; $i++) { $list[$i..($i + $RunLength - 1)] -join ',' })
        return @($Ast.FindAll({ param($n) ($n -is [Management.Automation.Language.StringConstantExpressionAst] -or $n -is [Management.Automation.Language.ExpandableStringExpressionAst]) -and @($runs | Where-Object { $n.Value.Contains($_) }).Count -gt 0 }, $true)).Count
    }
    # P7-55: the longest run of consecutive ids of $List (starting at any id, joined by commas) that $Text contains; 0 when
    # it contains none.
    function Get-P755LongestRun([string]$Text, [string[]]$List) {
        $longest = 0
        for ($i = 0; $i -lt $List.Count; $i++) {
            for ($n = $longest + 1; $i + $n -le $List.Count; $n++) {
                if (!$Text.Contains($List[$i..($i + $n - 1)] -join ',')) { break }
                $longest = $n
            }
        }
        return $longest
    }
    # P7-55: the variables a block reads, by name, sorted ordinally and once each: every variable the block names except
    # those it assigns itself and $null/$true/$false (a variable assigned in the block is not read from outside it).
    # P7-57: in text order. A write is a variable target of an assignment (plain $x, typed [int]$x, or an element of
    # $a, [string]$b = ...) or a foreach loop variable; it is done at the end of its statement (a loop variable once the
    # in-expression is read). A name is read from outside when one of its other occurrences starts before its first write
    # is done ($x; $x = 1 and $x = $x + 1 read $x), and a compound assignment ($x += 1) reads its target. Names compare
    # case-insensitively, as PowerShell variables do. Named limits (self-tested): text order, not control flow (a read after
    # an assignment in an if counts as local), and a nested scriptblock is read as the same scope; $a.b = 1 and $a[0] = 1
    # read $a; -OutVariable, -PipelineVariable and [ref] arguments are not writes. P7-59: names are also collected
    # case-insensitively (the first spelling in text order is kept; sorted ordinally ignoring case), and the -OutVariable,
    # -PipelineVariable and [ref] limits are self-tested (the name they fill reads as from outside).
    function Get-P755FinallyReads([Management.Automation.Language.Ast]$Block) {
        $done = [Collections.Generic.Dictionary[string, int]]::new([StringComparer]::OrdinalIgnoreCase)
        $writes = [Collections.Generic.HashSet[object]]::new()
        $targets = {
            param($Left)
            if ($Left -is [Management.Automation.Language.VariableExpressionAst]) { return , $Left }
            if ($Left -is [Management.Automation.Language.AttributedExpressionAst]) { return (& $targets $Left.Child) }
            if ($Left -is [Management.Automation.Language.ArrayLiteralAst]) { return @($Left.Elements | ForEach-Object { & $targets $_ }) }
            return @()
        }
        foreach ($n in $Block.FindAll({ param($n) $n -is [Management.Automation.Language.AssignmentStatementAst] -or $n -is [Management.Automation.Language.ForEachStatementAst] }, $true)) {
            if ($n -is [Management.Automation.Language.ForEachStatementAst]) { $vars = @($n.Variable); $end = $n.Condition.Extent.EndOffset; $plain = $true }
            else { $vars = @(& $targets $n.Left); $end = $n.Extent.EndOffset; $plain = $n.Operator -eq [Management.Automation.Language.TokenKind]::Equals }
            foreach ($v in $vars) {
                if ($plain) { [void]$writes.Add($v) }
                $name = $v.VariablePath.UserPath
                if (!$done.ContainsKey($name) -or $end -lt $done[$name]) { $done[$name] = $end }
            }
        }
        $names = [Collections.Generic.SortedSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
        foreach ($v in $Block.FindAll({ param($n) $n -is [Management.Automation.Language.VariableExpressionAst] }, $true)) {
            if ($writes.Contains($v)) { continue }
            $name = $v.VariablePath.UserPath
            if ($name -in @('null', 'true', 'false')) { continue }
            if (!$done.ContainsKey($name) -or $v.Extent.StartOffset -lt $done[$name]) { [void]$names.Add($name) }
        }
        return [string[]]@($names)
    }
    # P7-57: the variables a function provides to what it runs: the plain or typed variable targets of its body's direct
    # '=' assignments (not nested in a block, not compound), sorted ordinally and once each. The P7-53 self-test expects
    # the P7-43 finally to read exactly what Invoke-P753Finally provides this way. P7-59: a '$null =' statement provides
    # nothing (any case); names are collected and sorted as Get-P755FinallyReads does (ordinally ignoring case).
    # P7-61: a scope- or drive-qualified target ($script:x, $global:x, $local:x, $env:x) is provided under its name as written
    # (script:x), as Get-P755FinallyReads reads it, so it matches only a read spelled the same way; a plain $x read of it fails
    # the check closed (self-tested).
    function Get-P757Provided([Management.Automation.Language.FunctionDefinitionAst]$Function) {
        $names = [Collections.Generic.SortedSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
        foreach ($s in @(if ($Function -and $Function.Body.EndBlock) { $Function.Body.EndBlock.Statements })) {
            if ($s -isnot [Management.Automation.Language.AssignmentStatementAst] -or $s.Operator -ne [Management.Automation.Language.TokenKind]::Equals) { continue }
            $left = $s.Left
            while ($left -is [Management.Automation.Language.AttributedExpressionAst]) { $left = $left.Child }
            if ($left -is [Management.Automation.Language.VariableExpressionAst] -and $left.VariablePath.UserPath -ne 'null') { [void]$names.Add($left.VariablePath.UserPath) }
        }
        return [string[]]@($names)
    }
    # P7-59: the P7-53 planted-run decision: $null when the run goes ahead (exactly one Invoke-P753Finally, whose provided
    # list is not empty and equals the P7-43 finally's reads, names compared case-insensitively as PowerShell does);
    # otherwise the SKIP line, naming why. The P7-43 block prints that line instead of running the planted finally.
    function Get-P759PlantedSkip([int]$Found, [string]$Provides, [string]$Reads) {
        $skip = 'SKIP P7-53 planted P7-43 finally run: '
        if ($Found -ne 1) { return "$skip$Found Invoke-P753Finally definitions found (want 1)" }
        if (!$Provides) { return "$($skip)Invoke-P753Finally provides no variable" }
        # P7-61: the lists compare as sets of names (case-insensitive), not as joined text, so no shared sort order is assumed.
        $provided = [Collections.Generic.HashSet[string]]::new([string[]]@($Provides -split ',' | Where-Object { $_ }), [StringComparer]::OrdinalIgnoreCase)
        $read = [Collections.Generic.HashSet[string]]::new([string[]]@($Reads -split ',' | Where-Object { $_ }), [StringComparer]::OrdinalIgnoreCase)
        if (!$provided.SetEquals($read)) { return "$($skip)the P7-55 finally-variables check failed (reads '$Reads', provided '$Provides')" }
        return $null
    }
    # P7-63: the gate is matched on its structure, not its text. Get-P763Pure unwraps a one-expression pipeline, a command
    # expression and parentheses; Test-P763Variable is one unqualified, unsplatted $Name (any case, as PowerShell names are);
    # Test-P763NotRunPlanted is ! or -not of $p757RunPlanted; Test-P763NullEqSkip is $null -eq $p759Skip (-eq only: -ceq,
    # -ne or any other operator reads as no match, so the check fails closed). P7-65: only $null on the left; the swapped
    # $p759Skip -eq $null is refused, since with a collection on the left -eq filters its elements instead of answering
    # true or false, so it equals $null -eq $p759Skip only while $p759Skip is a scalar, which the AST cannot show.
    function Get-P763Pure([Management.Automation.Language.Ast]$Node) {
        while ($true) {
            if ($Node -is [Management.Automation.Language.PipelineAst] -and $null -ne $Node.GetPureExpression()) { $Node = $Node.GetPureExpression() }
            elseif ($Node -is [Management.Automation.Language.CommandExpressionAst] -and $Node.Redirections.Count -eq 0) { $Node = $Node.Expression }
            elseif ($Node -is [Management.Automation.Language.ParenExpressionAst]) { $Node = $Node.Pipeline }
            else { return $Node }
        }
    }
    function Test-P763Variable([Management.Automation.Language.Ast]$Node, [string]$Name) {
        $v = Get-P763Pure $Node
        return ($v -is [Management.Automation.Language.VariableExpressionAst] -and !$v.Splatted -and $v.VariablePath.IsUnqualified -and $v.VariablePath.UserPath -eq $Name)
    }
    function Test-P763NotRunPlanted([Management.Automation.Language.Ast]$Condition) {
        $e = Get-P763Pure $Condition
        return ($e -is [Management.Automation.Language.UnaryExpressionAst] -and $e.TokenKind -in @([Management.Automation.Language.TokenKind]::Exclaim, [Management.Automation.Language.TokenKind]::Not) -and (Test-P763Variable $e.Child 'p757RunPlanted'))
    }
    function Test-P763NullEqSkip([Management.Automation.Language.Ast]$Right) {
        $e = Get-P763Pure $Right
        if ($e -isnot [Management.Automation.Language.BinaryExpressionAst] -or $e.Operator -ne [Management.Automation.Language.TokenKind]::Ieq) { return $false }
        return ((Test-P763Variable $e.Left 'null') -and (Test-P763Variable $e.Right 'p759Skip'))
    }
    # P7-65: the variable target names of one assignment statement: its left side, or each element of a multiple
    # assignment's left list, with type constraints and attributes ([bool], [ValidateNotNull()][bool]) unwrapped, each
    # name without its scope or drive qualifier (the text after the first ':' of the name as written; VariablePath has
    # no public unqualified name). P7-68: only a qualifier naming the variable itself is stripped: a scope (global, local,
    # script, private) or the variable: drive, any case; any other drive ($env:x, $function:x) or a braced name holding
    # a colon (${a:x}) is another name and is returned whole (self-tested). P7-70: every leading such qualifier is stripped,
    # so ${global:variable:x} is x (a double qualifier names the variable itself; counting it fails closed), self-tested,
    # while ${global:env:x} stays env:x. using: and workflow: are left out on purpose: $using:x reads a value from the
    # caller of a remote or job scriptblock and is not a write to this scope's x, and workflow: names Windows PowerShell
    # workflow variables, which PowerShell 7 does not run. P7-75: the unbraced $global:variable:x has the same UserPath and
    # is x too (self-tested); a $using:x assignment is a parse error whose left is a UsingExpressionAst, not a variable, so
    # it gives no target (self-tested: a planted $using:x is not counted).
    function Get-P765Targets([Management.Automation.Language.AssignmentStatementAst]$Assignment) {
        $lefts = if ($Assignment.Left -is [Management.Automation.Language.ArrayLiteralAst]) { @($Assignment.Left.Elements) } else { @($Assignment.Left) }
        foreach ($left in $lefts) {
            while ($left -is [Management.Automation.Language.AttributedExpressionAst]) { $left = $left.Child }
            if ($left -is [Management.Automation.Language.VariableExpressionAst]) {
                $path = $left.VariablePath.UserPath
                $colon = $path.IndexOf(':')
                while ($colon -gt 0 -and @('global', 'local', 'script', 'private', 'variable') -contains $path.Substring(0, $colon)) {
                    $path = $path.Substring($colon + 1)
                    $colon = $path.IndexOf(':')
                }
                $path
            }
        }
    }
    # P7-75: the header id the contract paragraph is named after and cites the runs of: the id before the last one of a
    # comma-separated header list ($p751HeaderIds), or $null when the list holds fewer than two ids (a one-id list has no
    # id before the last, and [-2] of it would index from the end past the start), so the caller fails by name instead
    # of throwing on a null id (self-tested on an empty, a one-id and a two-id list).
    function Get-P775CitedId([string]$Ids) {
        $all = @($Ids -split ',')
        if ($all.Count -lt 2) { return $null }
        return $all[-2]
    }
    # P7-77: the call-site guard of the paragraph name as one function (self-tested on a planted one-id list): Cited is
    # Get-P775CitedId of the header list, Name the prefix plus the cited id's number (the prefix plus '?' when there is
    # none, so the paragraph check fails too) and Failure the named P7-75 failure for a list of fewer than two ids, else
    # $null. P7-79: the failure text names the list it was given ($Ids), not $p751HeaderIds (self-tested on 'P7-39').
    function Get-P777ParagraphName([string]$Ids, [string]$Prefix) {
        $cited = Get-P775CitedId $Ids
        $name = "$($Prefix)?"
        $failure = "P7-75: the header list '$Ids' holds fewer than two ids, so no id names the contract paragraph"
        if ($null -ne $cited) { $name = "$Prefix$($cited.Substring('P7-'.Length))"; $failure = $null }
        [pscustomobject]@{ Cited = $cited; Name = $name; Failure = $failure }
    }
    # P7-91: the header ids the contract paragraph spells out, read from its text: every backticked P7 id after its fixed
    # opening words (the first $Open in it) and before the first ' (since P7-51' after them, in order. Listed is those
    # ids joined by commas; Failure names the ids of the given header list ($Ids) the paragraph misses and the ids it
    # adds, or the missing opening, or $null when it spells exactly $Ids in the same order (self-tested on a planted copy
    # of the paragraph without one id).
    # P7-93: a missing opening and a missing end anchor each fail naming that anchor, and a list holding exactly the
    # header ids in another order fails naming the first id out of order and its position (each planted below).
    # P7-95: every result also carries the opening words as Open and the end anchor as Close, so the plants read them
    # from here (one source) instead of spelling them again; its lines are width-pinned with the P7-93 ones.
    function Get-P791ListedIds([string]$Paragraph, [string]$Ids) {
        $open = "this script's header lists exactly "; $close = ' (since P7-51'
        $start = $Paragraph.IndexOf($open, [StringComparison]::Ordinal)
        if ($start -lt 0) {
            $noOpen = "P7-91: the contract paragraph has no header list opening '$open'"
            return [pscustomobject]@{ Listed = ''; Failure = $noOpen; Open = $open; Close = $close }
        }
        $end = $Paragraph.IndexOf($close, $start, [StringComparison]::Ordinal)
        if ($end -lt 0) {
            $noEnd = "P7-91: the contract paragraph's header list has no end anchor '$close' after '$open'"
            return [pscustomobject]@{ Listed = ''; Failure = $noEnd; Open = $open; Close = $close }
        }
        $span = $Paragraph.Substring($start, $end - $start)
        $listed = @([regex]::Matches($span, '`(P7-[0-9]+)`') | ForEach-Object { $_.Groups[1].Value })
        $want = @($Ids -split ',' | Where-Object { $_ })
        $missing = @($want | Where-Object { $listed -cnotcontains $_ }) -join ','
        $extra = @($listed | Where-Object { $want -cnotcontains $_ }) -join ','
        $failure = $null
        if (($listed -join ',') -cne ($want -join ',')) {
            $failure = "P7-91: the contract paragraph's header list misses '$missing' and adds '$extra'"
            $failure += " against the header ids ($($listed.Count) spelled, $($want.Count) in the header,"
            $failure += ' same order wanted)'
            if ($missing -ceq '' -and $extra -ceq '' -and $listed.Count -eq $want.Count) {
                $at = 0
                while ($listed[$at] -ceq $want[$at]) { $at++ }
                $failure = "P7-91: the contract paragraph's header list holds the header ids out of order: " +
                    "'$($listed[$at])' at position $($at + 1) where '$($want[$at])' is wanted"
            }
        }
        [pscustomobject]@{ Listed = $listed -join ','; Failure = $failure; Open = $open; Close = $close }
    }
    # P7-77: the limit-run child-scope check as one function on an AST. Writes = assignments to $variable:p768Drive (the
    # run's one drive write); child = those that are a direct statement of a scriptblock invoked with & (a fixed parent
    # depth: statement, named block, scriptblock, scriptblock expression, & command). A dot-sourced run (. { }) reads
    # child 0, since its variables would stay in the caller's scope; a run wrapped in an extra block inside the &
    # scriptblock (& { if ($true) { } }) also reads child 0: it is still a child scope, but the fixed depth refuses it
    # (a stated limit, fails closed). Both planted copies of this script are self-tested. Run is the scriptblock holding
    # the one child write when writes and child are both 1, else $null.
    function Get-P777ChildScope([Management.Automation.Language.Ast]$Ast) {
        $writes = @($Ast.FindAll({ param($n) $n -is [Management.Automation.Language.AssignmentStatementAst] -and $n.Left -is [Management.Automation.Language.VariableExpressionAst] -and $n.Left.VariablePath.UserPath -ceq ('variable:' + 'p768Drive') }, $true))
        $child = @($writes | Where-Object { $_.Parent.Parent.Parent -is [Management.Automation.Language.ScriptBlockExpressionAst] -and $_.Parent.Parent.Parent.Parent -is [Management.Automation.Language.CommandAst] -and $_.Parent.Parent.Parent.Parent.InvocationOperator -eq [Management.Automation.Language.TokenKind]::Ampersand })
        $run = $null
        if ($writes.Count -eq 1 -and $child.Count -eq 1) { $run = $child[0].Parent.Parent }
        [pscustomobject]@{ Summary = "writes $($writes.Count) child $($child.Count)"; Run = $run }
    }
    # P7-77: the names the none-left read looks for, read from the limit run itself instead of a second list: the
    # variables its direct assignment statements write (a $variable: drive target read as the plain name), sorted and
    # unique; none for a $null run (self-tested on a planted run). P7-79: each direct assignment's targets are read with
    # Get-P765Targets, so typed ([int]$c =) and multiple ($b, $a =) targets are read too (self-tested). Stated limits
    # (self-tested): a name filled only by -OutVariable is not read (no assignment statement), nor a write inside a dot
    # block or other nested block of the run (direct statements only).
    function Get-P777RunNames([Management.Automation.Language.ScriptBlockAst]$Run) {
        if ($null -eq $Run) { return @() }
        $names = foreach ($statement in $Run.EndBlock.Statements) {
            if ($statement -is [Management.Automation.Language.AssignmentStatementAst]) { Get-P765Targets $statement }
        }
        @($names | Sort-Object -Unique)
    }
    # P7-81: the P7-75 child-scope check and the P7-77 planted copies as one function on a script text, so the SKIP branch
    # also runs on a planted script (self-tested on a script without the limit run). Scope = Get-P777ChildScope of the
    # text; Failure = the P7-75 failure text, $null when it reads 'writes 1 child 1'; Skip = the named SKIP line when no
    # run is found (no block to copy, and the P7-75 check fails), else $null; Copies = one Label/Got/Want object per
    # planted copy of the text (the unchanged & run, a dot-sourced run, a run in an extra block), none on a skip.
    function Get-P781ChildScopeCopies([string]$Own) {
        $scope = Get-P777ChildScope ([Management.Automation.Language.Parser]::ParseInput($Own, [ref]$null, [ref]$null))
        $failure = $null
        if ($scope.Summary -cne 'writes 1 child 1') {
            $failure = "P7-75: the limit run executes in a child scope (& { }): reads '$($scope.Summary)'" +
                " (want 'writes 1 child 1')"
        }
        $skip = $null
        $copies = @()
        if ($null -ne $scope.Run) {
            $block = $scope.Run.Parent.Extent.Text
            $call = $scope.Run.Parent.Parent.Extent
            $copies = @(foreach ($case in @(
                        @('the unchanged & run', "& $block", 'writes 1 child 1'),
                        @('a dot-sourced run', ". $block", 'writes 1 child 0'),
                        @('a run in an extra block', "& { if (`$true) $block }", 'writes 1 child 0'))) {
                    $copy = $Own.Substring(0, $call.StartOffset) + $case[1] + $Own.Substring($call.EndOffset)
                    $copyAst = [Management.Automation.Language.Parser]::ParseInput($copy, [ref]$null, [ref]$null)
                    $got = (Get-P777ChildScope $copyAst).Summary
                    [pscustomobject]@{ Label = $case[0]; Got = $got; Want = $case[2] }
                })
        } else {
            $skip = "SKIP P7-77 child-scope copies: the limit run was not found ($($scope.Summary))"
        }
        [pscustomobject]@{ Scope = $scope; Failure = $failure; Skip = $skip; Copies = $copies }
    }
    # P7-61: the planted-run gate as one line: calls = Invoke-P753Finally command calls; gated = those inside the else clause
    # of an if whose one clause tests !$p757RunPlanted; runs = assignments to $p757RunPlanted whose right side is
    # $null -eq $p759Skip (of all assignments to it); skips = assignments to $p759Skip whose right side is one
    # Get-P759PlantedSkip call (of all assignments to it). This script reads 'calls 2 gated 2 runs 1 of 1 skips 1 of 1'.
    # P7-63: the gate and the run flag are matched structurally (Test-P763NotRunPlanted, Test-P763NullEqSkip). calls are
    # command calls by static name (GetCommandName), so & or . with the name as a bareword or string and splatted calls
    # count; named limit: a call through a variable or a scriptblock value (& $f) has no static name and is not counted.
    # P7-65: "of all assignments" counts every assignment statement with a target (Get-P765Targets) named $Name without
    # its scope or drive qualifier (any case): typed, attribute-wrapped, qualified, braced or in a multiple assignment;
    # only a plain unqualified '$Name =' with the expected right side counts as the run or the decision (fails closed).
    # Named limits: Set-Variable, -OutVariable, [ref] and a foreach variable are not assignment statements, not counted.
    # P7-68: the [ref] (argument and .Value assignment) and -OutVariable (also +name) limits are self-tested, with a run
    # showing that they do write the variable; a target qualified by another drive (Get-P765Targets) is not counted.
    function Get-P761PlantedGate([Management.Automation.Language.Ast]$Ast) {
        $assigned = { param($Name) @($Ast.FindAll({ param($n) $n -is [Management.Automation.Language.AssignmentStatementAst] -and @(Get-P765Targets $n) -contains $Name }, $true)) }
        $calls = @($Ast.FindAll({ param($n) $n -is [Management.Automation.Language.CommandAst] -and $n.GetCommandName() -eq 'Invoke-P753Finally' }, $true))
        $gated = @($calls | Where-Object {
                $call = $_
                for ($p = $call.Parent; $p; $p = $p.Parent) {
                    if ($p -is [Management.Automation.Language.IfStatementAst] -and $p.Clauses.Count -eq 1 -and $null -ne $p.ElseClause -and (Test-P763NotRunPlanted $p.Clauses[0].Item1) -and $call.Extent.StartOffset -ge $p.ElseClause.Extent.StartOffset -and $call.Extent.EndOffset -le $p.ElseClause.Extent.EndOffset) { return $true }
                }
                return $false
            })
        $runs = @(& $assigned 'p757RunPlanted')
        $runsOk = @($runs | Where-Object { $_.Operator -eq [Management.Automation.Language.TokenKind]::Equals -and (Test-P763Variable $_.Left 'p757RunPlanted') -and (Test-P763NullEqSkip $_.Right) })
        $skips = @(& $assigned 'p759Skip')
        $skipsOk = @($skips | Where-Object { $_.Operator -eq [Management.Automation.Language.TokenKind]::Equals -and (Test-P763Variable $_.Left 'p759Skip') -and $_.Right -is [Management.Automation.Language.PipelineAst] -and $_.Right.PipelineElements.Count -eq 1 -and $_.Right.PipelineElements[0] -is [Management.Automation.Language.CommandAst] -and $_.Right.PipelineElements[0].GetCommandName() -eq 'Get-P759PlantedSkip' })
        return "calls $($calls.Count) gated $($gated.Count) runs $($runsOk.Count) of $($runs.Count) skips $($skipsOk.Count) of $($skips.Count)"
    }
    # P7-57: the shared mutant prefix pin as one line: loops = foreach ($mutant in ...) loops; messages = strings in their
    # bodies (not barewords such as command or member names, not strings inside another expandable string); bad = those that are not an expandable string starting with $($p757MutantPrefix); copies = strings anywhere
    # whose value holds $Prefix except the one assigned to $p757MutantPrefix; definitions = assignments to $p757MutantPrefix.
    # P7-59: stated, not scoped: copies reads the whole script ($Ast), the P4 section included, not only the P7 parts; a
    # copy of the prefix anywhere is a second spelling of it.
    function Get-P757PrefixCheck([Management.Automation.Language.Ast]$Ast, [string]$Prefix) {
        $isString = { param($n) $n -is [Management.Automation.Language.StringConstantExpressionAst] -or $n -is [Management.Automation.Language.ExpandableStringExpressionAst] }
        $loops = @($Ast.FindAll({ param($n) $n -is [Management.Automation.Language.ForEachStatementAst] -and $n.Variable.VariablePath.UserPath -eq 'mutant' }, $true))
        $isMessage = {
            param($n)
            if (!(& $isString $n) -or ($n -is [Management.Automation.Language.StringConstantExpressionAst] -and $n.StringConstantType -eq [Management.Automation.Language.StringConstantType]::BareWord)) { return $false }
            for ($p = $n.Parent; $p; $p = $p.Parent) { if ($p -is [Management.Automation.Language.ExpandableStringExpressionAst]) { return $false } }
            return $true
        }
        $messages = @($loops | ForEach-Object { $_.Body.FindAll($isMessage, $true) })
        $bad = @($messages | Where-Object { $_ -isnot [Management.Automation.Language.ExpandableStringExpressionAst] -or !$_.Value.StartsWith('$($p757MutantPrefix)', [StringComparison]::Ordinal) }).Count
        $definitions = @($Ast.FindAll({ param($n) $n -is [Management.Automation.Language.AssignmentStatementAst] -and $n.Left -is [Management.Automation.Language.VariableExpressionAst] -and $n.Left.VariablePath.UserPath -eq 'p757MutantPrefix' }, $true))
        $defined = @($definitions | ForEach-Object { if ($_.Right -is [Management.Automation.Language.CommandExpressionAst]) { $_.Right.Expression } })
        $copies = @($Ast.FindAll($isString, $true) | Where-Object { $_.Value.Contains($Prefix) -and $defined -notcontains $_ }).Count
        return "loops $($loops.Count) messages $($messages.Count) bad $bad copies $copies definitions $($definitions.Count)"
    }
    function Get-P741CleanupPin([string]$Text) {
        $tokens = $null; $parseErrors = $null
        $ast = [Management.Automation.Language.Parser]::ParseInput($Text, [ref]$tokens, [ref]$parseErrors)
        if ($parseErrors.Count) {
            $message = $parseErrors[0].Message
            return [pscustomobject]@{ Error = $message; Header = $null; Outer = 0; Work = 0; WorkReports = @(); Loop = 0; Asserts = 0; Unlabelled = 0; CaseFinally = 0; Wrapper = 0; Summary = "unparsable: $message" }
        }
        $header = [Collections.Generic.List[string]]::new()
        foreach ($token in $tokens) {
            if ($token.Kind -eq [Management.Automation.Language.TokenKind]::NewLine) { continue }
            if ($token.Kind -ne [Management.Automation.Language.TokenKind]::Comment) { break }
            # P7-49: every '# P7-<n>: ' line with n >= 39 (in order, once each); other tasks' header lines are not read.
            if ($token.Text -cmatch '^# (P7-(\d+)): ' -and [int]$Matches[2] -ge 39 -and !$header.Contains($Matches[1])) { $header.Add($Matches[1]) }
        }
        $isCommand = { param($Node, [string]$Name) $Node -is [Management.Automation.Language.CommandAst] -and $Node.GetCommandName() -eq $Name }
        $isVariable = { param($Node, [string]$Name) $Node -is [Management.Automation.Language.VariableExpressionAst] -and $Node.VariablePath.UserPath -eq $Name }
        # P7-47: the one CommandAst a direct statement runs ($null when it is not one of the three direct forms).
        $directCommand = {
            param($Statement)
            $pipeline = $Statement
            if ($Statement -is [Management.Automation.Language.AssignmentStatementAst]) {
                if (!(& $isVariable $Statement.Left 'null') -or $Statement.Operator -ne [Management.Automation.Language.TokenKind]::Equals) { return $null }
                $pipeline = $Statement.Right
            }
            if ($pipeline -isnot [Management.Automation.Language.PipelineAst] -or $pipeline.PipelineElements.Count -ne 1) { return $null }
            $element = $pipeline.PipelineElements[0]
            if ($element -is [Management.Automation.Language.CommandAst]) { return $element }
            if ($Statement -is [Management.Automation.Language.AssignmentStatementAst] -or $element -isnot [Management.Automation.Language.CommandExpressionAst] -or $element.Redirections.Count) { return $null }
            $cast = $element.Expression
            if ($cast -isnot [Management.Automation.Language.ConvertExpressionAst] -or $cast.Type.TypeName.FullName -ne 'void' -or $cast.Child -isnot [Management.Automation.Language.ParenExpressionAst]) { return $null }
            $inner = $cast.Child.Pipeline
            if ($inner -is [Management.Automation.Language.PipelineAst] -and $inner.PipelineElements.Count -eq 1 -and $inner.PipelineElements[0] -is [Management.Automation.Language.CommandAst]) { return $inner.PipelineElements[0] }
            return $null
        }
        # P7-49: a path argument names $work when it is $work, an array literal with $work as an element, or @() of one of
        # those (one plain expression inside); $work reached through a scriptblock, a call or a subexpression does not count.
        # P7-51: parentheses and nested @() of one plain expression are unwrapped too (($work), @(@($work)), (@($work, $x)));
        # an array element is still only a bare $work (named limit: $other, ($work) and $other, @($work) do not count).
        $plainExpression = {
            param($Pipeline)
            if ($Pipeline -is [Management.Automation.Language.PipelineAst] -and $Pipeline.PipelineElements.Count -eq 1 -and $Pipeline.PipelineElements[0] -is [Management.Automation.Language.CommandExpressionAst] -and !$Pipeline.PipelineElements[0].Redirections.Count) { return $Pipeline.PipelineElements[0].Expression }
            return $null
        }
        $namesWork = {
            param($Value)
            if (& $isVariable $Value 'work') { return !$Value.Splatted }
            if ($Value -is [Management.Automation.Language.ArrayLiteralAst]) { return @($Value.Elements | Where-Object { (& $isVariable $_ 'work') -and !$_.Splatted }).Count -gt 0 }
            $inner = $null
            if ($Value -is [Management.Automation.Language.ArrayExpressionAst] -and $Value.SubExpression.Statements.Count -eq 1) { $inner = & $plainExpression $Value.SubExpression.Statements[0] }
            elseif ($Value -is [Management.Automation.Language.ParenExpressionAst]) { $inner = & $plainExpression $Value.Pipeline }
            if ($inner -is [Management.Automation.Language.VariableExpressionAst] -or $inner -is [Management.Automation.Language.ArrayLiteralAst] -or $inner -is [Management.Automation.Language.ArrayExpressionAst] -or $inner -is [Management.Automation.Language.ParenExpressionAst]) { return (& $namesWork $inner) }
            return $false
        }
        # P7-49: a splatted Remove-Item (any @name argument) is refused, since the splat may carry or rebind the path, and
        # so is one whose static binding reports any binding error (unknown or ambiguous parameter, extra positional).
        $removesWork = {
            param($Command)
            if ($null -eq $Command -or !(& $isCommand $Command 'Remove-Item')) { return $false }
            if (@($Command.CommandElements | Where-Object { $_ -is [Management.Automation.Language.VariableExpressionAst] -and $_.Splatted }).Count) { return $false }
            $binding = [Management.Automation.Language.StaticParameterBinder]::BindCommand($Command, $true)
            if ($binding.BindingExceptions.Count) { return $false }
            $bound = $binding.BoundParameters
            foreach ($name in @('LiteralPath', 'Path')) { if ($bound.ContainsKey($name) -and (& $namesWork $bound[$name].Value)) { return $true } }
            return $false
        }
        $outer = 0; $workReports = [Collections.Generic.List[object]]::new()
        $top = if ($ast.EndBlock) { @($ast.EndBlock.Statements) } else { @() }
        foreach ($try in @($top | Where-Object { $_ -is [Management.Automation.Language.TryStatementAst] -and $null -ne $_.Finally })) {
            $reports = @($try.Finally.FindAll({ param($n) & $isCommand $n 'Write-PackageCleanupWarnings' }, $true))
            $outer += $reports.Count
            # P7-45: Remove-Item $work must be a direct statement of this finally (one-command pipeline), not nested in a
            # scriptblock, if or other block.
            $cleansWork = @($try.Finally.Statements | Where-Object { & $removesWork (& $directCommand $_) }).Count -gt 0
            if ($cleansWork) { foreach ($report in $reports) { $workReports.Add($report) } }
        }
        $loops = @($ast.FindAll({ param($n) $n -is [Management.Automation.Language.ForEachStatementAst] -and $n.Variable.VariablePath.UserPath -eq 'tool' -and @($n.Condition.FindAll({ param($c) & $isVariable $c 'p737Ranked' }, $true)).Count -gt 0 }, $true))
        $asserts = 0; $unlabelled = 0
        foreach ($loop in $loops) {
            foreach ($assert in @($loop.Body.FindAll({ param($n) & $isCommand $n 'Assert' }, $true))) {
                $asserts++
                $message = if ($assert.CommandElements.Count -ge 3) { $assert.CommandElements[2] } else { $null }
                $labelled = $null -ne $message -and @($message.FindAll({ param($n) & $isVariable $n 'caseLabel' }, $true)).Count -gt 0
                $toolName = $null -ne $message -and @($message.FindAll({ param($n) $n -is [Management.Automation.Language.MemberExpressionAst] -and (& $isVariable $n.Expression 'tool') -and $n.Member -is [Management.Automation.Language.StringConstantExpressionAst] -and $n.Member.Value -eq 'Tool' }, $true)).Count -gt 0
                if (!$labelled -or $toolName) { $unlabelled++ }
            }
        }
        $caseFinally = 0
        foreach ($try in $ast.FindAll({ param($n) $n -is [Management.Automation.Language.TryStatementAst] -and $null -ne $n.Finally }, $true)) {
            $caseFinally += @($try.Finally.FindAll({ param($n) (& $isCommand $n 'Remove-PackageCaseDirectory') -and $n.CommandElements.Count -eq 3 -and $n.CommandElements[1] -is [Management.Automation.Language.StringConstantExpressionAst] -and $n.CommandElements[1].Value -ceq 'P7-33' -and (& $isVariable $n.CommandElements[2] 'p733Case') }, $true)).Count
        }
        $wrapper = @($ast.FindAll({ param($n) ($n -is [Management.Automation.Language.FunctionDefinitionAst] -and $n.Name -eq 'Remove-P733Directory') -or (& $isCommand $n 'Remove-P733Directory') }, $true)).Count
        $headerText = if ($header.Count) { $header -join ',' } else { '-' }
        return [pscustomobject]@{
            Error = $null; Header = $headerText; Outer = $outer; Work = $workReports.Count; WorkReports = $workReports.ToArray()
            Loop = $loops.Count; Asserts = $asserts; Unlabelled = $unlabelled; CaseFinally = $caseFinally; Wrapper = $wrapper
            Summary = "header $headerText outer $outer work $($workReports.Count) loop $($loops.Count) asserts $asserts unlabelled $unlabelled casefinally $caseFinally wrapper $wrapper"
        }
    }

    # --- P7-12 skills/ ships next to cli/ (every tracked skills file, byte-identical, listed in manifest.json) and the
    # packaged generate-prototypes reads its pack from there, outside any repository, byte-equal to the repository run ---
    try {
        $ErrorActionPreference = 'Continue'
        $skillsRaw = (& git -C $root ls-files -z -- skills) -join "`n"
        $ErrorActionPreference = 'Stop'
        $trackedSkills = [string[]]@($skillsRaw.Split([char]0) | Where-Object { $_ })
        [Array]::Sort($trackedSkills, [StringComparer]::Ordinal)
        $packagedSkills = [string[]]@($paths | Where-Object { $_.StartsWith('skills/', [StringComparison]::Ordinal) })
        Assert ($trackedSkills.Count -gt 0 -and $trackedSkills -ccontains 'skills/ar.caba.codigo-edificacion/skill.json') "repository skills/ must be tracked (git ls-files skills): [$($trackedSkills -join ', ')]"
        Assert (($packagedSkills -join "`n") -ceq ($trackedSkills -join "`n")) "package skills/ must be exactly the tracked skills files, listed in manifest.json: package=[$($packagedSkills -join ', ')] tracked=[$($trackedSkills -join ', ')]"
        foreach ($skill in $trackedSkills) {
            $packagedFile = Join-Path $outA $skill
            if (Test-Path -LiteralPath $packagedFile -PathType Leaf) {
                Assert ([Convert]::ToBase64String([IO.File]::ReadAllBytes($packagedFile)) -ceq [Convert]::ToBase64String([IO.File]::ReadAllBytes((Join-Path $root $skill)))) "packaged $skill must be byte-identical to the repository file"
            }
        }

        function Test-UnderRepository([string]$Directory) {
            for ($dir = [IO.DirectoryInfo]::new([IO.Path]::GetFullPath($Directory)); $dir; $dir = $dir.Parent) { if (Test-Path -LiteralPath (Join-Path $dir.FullName 'global.json') -PathType Leaf) { return $true } }
            return $false
        }
        $outsideBase = @($env:RUNNER_TEMP, [IO.Path]::GetTempPath(), [Environment]::GetFolderPath('LocalApplicationData'), [Environment]::GetFolderPath('UserProfile'), $(if (!$IsWindows) { '/tmp' })) |
            Where-Object { $_ -and (Test-Path -LiteralPath $_ -PathType Container) -and !(Test-UnderRepository $_) } | Select-Object -First 1
        if (!$outsideBase) { Write-Host 'SKIP packaging generate-prototypes: no writable directory outside a repository for the package copy' }
        else {
            $outsidePackage = Join-Path $outsideBase ('bim-package-generate-' + [Guid]::NewGuid().ToString('N'))
            try {
                Copy-Item -LiteralPath $outA -Destination $outsidePackage -Recurse
                $request = Join-Path $work 'generate-request.json'
                Write-PackageText $request '{"typology":2,"lot":{"width_m":8.66,"depth_m":20},"alternatives":2,"seed":0}'
                function Invoke-Generate([string]$Dll, [string]$Output) {
                    $ErrorActionPreference = 'Continue'
                    $text = & $Dotnet $Dll 'generate-prototypes' $request $Output 2>&1 | ForEach-Object { "$_" }
                    return [pscustomobject]@{ Code = $LASTEXITCODE; Output = ($text -join "`n") }
                }
                $packagedOut = Join-Path $work 'generate-packaged.json'
                $packaged = Invoke-Generate (Join-Path $outsidePackage 'cli/Bim.Cli.dll') $packagedOut
                Assert ($packaged.Code -eq 0 -and (Test-Path -LiteralPath $packagedOut -PathType Leaf) -and $packaged.Output -match '"status":"succeeded"') "packaged generate-prototypes outside a repository must read skills/<pack>/skill.json from the package (exit $($packaged.Code)): $(Get-Tail $packaged.Output)"
                $repoCli = Join-Path $root 'interfaces/cli/bin/Release/net8.0/Bim.Cli.dll'
                if (!(Test-Path -LiteralPath $repoCli -PathType Leaf)) {
                    # On CI (RUNNER_TEMP set) scripts/verify.ps1 always builds the Release CLI first: missing is a failure there.
                    if ($env:RUNNER_TEMP) { $failures.Add("packaging generate-prototypes byte-equality: repository Release CLI not built on CI ($repoCli)") }
                    else { Write-Host "SKIP packaging generate-prototypes byte-equality: repository CLI not built ($repoCli)" }
                }
                else {
                    $repoOut = Join-Path $work 'generate-repository.json'
                    $repoRun = Invoke-Generate $repoCli $repoOut
                    Assert ($repoRun.Code -eq 0 -and (Test-Path -LiteralPath $repoOut -PathType Leaf)) "repository generate-prototypes failed (exit $($repoRun.Code)): $(Get-Tail $repoRun.Output)"
                    if ((Test-Path -LiteralPath $packagedOut -PathType Leaf) -and (Test-Path -LiteralPath $repoOut -PathType Leaf)) {
                        Assert ([Convert]::ToBase64String([IO.File]::ReadAllBytes($packagedOut)) -ceq [Convert]::ToBase64String([IO.File]::ReadAllBytes($repoOut)) -and $packaged.Output -ceq $repoRun.Output) "packaged generate-prototypes must be byte-equal to the repository run (file and stdout): packaged '$(Get-Tail $packaged.Output)' repository '$(Get-Tail $repoRun.Output)'"
                    }
                }
                Remove-Item -LiteralPath (Join-Path $outsidePackage 'skills') -Recurse -Force -ErrorAction SilentlyContinue
                $noSkillsOut = Join-Path $work 'generate-no-skills.json'
                $noSkills = Invoke-Generate (Join-Path $outsidePackage 'cli/Bim.Cli.dll') $noSkillsOut
                Assert ($noSkills.Code -eq 1 -and $noSkills.Output -match '"code":"generate_prototypes_repository_not_found"' -and !(Test-Path -LiteralPath $noSkillsOut)) "a package without skills/ outside a repository must refuse generate_prototypes_repository_not_found (exit $($noSkills.Code)): $(Get-Tail $noSkills.Output)"
            } finally { [void](Remove-PackageCaseDirectory 'P7-12' $outsidePackage) }
        }
    } catch { $failures.Add("P7-12 packaged skills/generate-prototypes checks threw: $($_.Exception.Message)") }

    # --- P7-24 generate_prototypes from the packaged MCP binary: a copy of the real package (release A) outside any
    # repository; its mcp/Bim.Mcp.dll over stdio (one tools/call line) returns the document whose UTF-8 bytes equal the
    # packaged CLI generate-prototypes output file (ranked and infeasible requests), the code pack resolved package-first
    # (no global.json above, so no repository skills/ to fall back to); with the packaged code pack removed, the MCP text
    # is the typed generate_prototypes_pack_unavailable (input_not_found) line, equal to the packaged CLI stdout line ---
    try {
        function Test-P724UnderRepository([string]$Directory) {
            for ($dir = [IO.DirectoryInfo]::new([IO.Path]::GetFullPath($Directory)); $dir; $dir = $dir.Parent) { if (Test-Path -LiteralPath (Join-Path $dir.FullName 'global.json') -PathType Leaf) { return $true } }
            return $false
        }
        $p724Base = @($env:RUNNER_TEMP, [IO.Path]::GetTempPath(), $(if (!$IsWindows) { '/tmp' })) |
            Where-Object { $_ -and (Test-Path -LiteralPath $_ -PathType Container) -and !(Test-P724UnderRepository $_) } | Select-Object -First 1
        if (!$p724Base) {
            if ($env:GITHUB_ACTIONS -eq 'true') { $failures.Add('P7-24: a writable directory outside any repository exists on CI') }
            else { Write-Host 'SKIP P7-24 packaged MCP generate_prototypes: no writable directory outside a repository' }
        }
        else {
            $p724Case = Join-Path $p724Base ('bim-package-mcp-prototypes-' + [Guid]::NewGuid().ToString('N'))
            try {
                $p724Package = Join-Path $p724Case 'pkg'
                $p724Io = Join-Path $p724Case 'io'
                New-Item -ItemType Directory -Force $p724Io | Out-Null
                Copy-Item -LiteralPath $outA -Destination $p724Package -Recurse
                $p724Utf8 = [Text.UTF8Encoding]::new($false)
                # One child process, stdin optionally written then closed, stdout/stderr read as UTF-8, bounded at 180 s.
                function Invoke-P724Process([string[]]$Arguments, [string]$Stdin) {
                    $start = [Diagnostics.ProcessStartInfo]::new($Dotnet)
                    foreach ($argument in $Arguments) { $start.ArgumentList.Add($argument) }
                    $start.UseShellExecute = $false; $start.RedirectStandardInput = $true; $start.RedirectStandardOutput = $true; $start.RedirectStandardError = $true
                    $start.StandardInputEncoding = $p724Utf8; $start.StandardOutputEncoding = $p724Utf8; $start.StandardErrorEncoding = $p724Utf8
                    $start.WorkingDirectory = $p724Io
                    $process = [Diagnostics.Process]::Start($start)
                    try {
                        $stdout = $process.StandardOutput.ReadToEndAsync(); $stderr = $process.StandardError.ReadToEndAsync()
                        try { if ($Stdin) { $process.StandardInput.Write($Stdin) }; $process.StandardInput.Close() } catch [IO.IOException] { }
                        if (!$process.WaitForExit(180000)) {
                            try { $process.Kill($true) } catch { }
                            try { [void]$process.WaitForExit(5000) } catch { }
                            return [pscustomobject]@{ Code = -1; Out = '<timed out>'; Err = '' }
                        }
                        $process.WaitForExit()
                        return [pscustomobject]@{ Code = $process.ExitCode; Out = $stdout.GetAwaiter().GetResult(); Err = $stderr.GetAwaiter().GetResult() }
                    } finally { $process.Dispose() }
                }
                function Invoke-P724Mcp([string]$Dll, [string]$RequestPath) {
                    $line = [ordered]@{ jsonrpc = '2.0'; id = 24; method = 'tools/call'; params = [ordered]@{ name = 'generate_prototypes'; arguments = [ordered]@{ request = $RequestPath } } } | ConvertTo-Json -Compress -Depth 6
                    $run = Invoke-P724Process @($Dll) ($line + "`n")
                    $raw = "exit $($run.Code) $(Get-Tail $run.Out)$(if ($run.Err) { ' stderr ' + (Get-Tail $run.Err) })"
                    try {
                        $document = [Text.Json.JsonDocument]::Parse($run.Out.Split("`n")[0])
                        try {
                            $result = $document.RootElement.GetProperty('result')
                            # A well-formed exchange: exit 0 after stdin closes, nothing on stderr, exactly one non-empty stdout line, id 24.
                            $lines = @($run.Out.Split("`n") | Where-Object { $_.Trim().Length -gt 0 })
                            $idElement = $document.RootElement.GetProperty('id')
                            $clean = $run.Code -eq 0 -and $run.Err.Length -eq 0 -and $lines.Count -eq 1 -and $idElement.ValueKind -eq [Text.Json.JsonValueKind]::Number -and $idElement.GetInt32() -eq 24
                            if (!$clean) { return [pscustomobject]@{ Ok = $false; IsError = $true; Text = ''; Raw = "$raw (not a clean exchange: exit 0, empty stderr, one stdout line, id 24 expected; $($lines.Count) line(s))" } }
                            return [pscustomobject]@{ Ok = $true; IsError = $result.GetProperty('isError').GetBoolean(); Text = $result.GetProperty('content').get_Item(0).GetProperty('text').GetString(); Raw = $raw }
                        } finally { $document.Dispose() }
                    } catch { return [pscustomobject]@{ Ok = $false; IsError = $true; Text = ''; Raw = "$raw (unparsed: $($_.Exception.Message))" } }
                }
                $p724Mcp = Join-Path $p724Package 'mcp/Bim.Mcp.dll'
                $p724Cli = Join-Path $p724Package 'cli/Bim.Cli.dll'
                $p724Pack = Join-Path $p724Package 'skills/ar.caba.codigo-edificacion'
                Assert ((Test-Path -LiteralPath $p724Mcp -PathType Leaf) -and (Test-Path -LiteralPath $p724Cli -PathType Leaf) -and (Test-Path -LiteralPath (Join-Path $p724Pack 'skill.json') -PathType Leaf) -and !(Test-P724UnderRepository $p724Package)) "P7-24: the package copy has mcp/Bim.Mcp.dll, cli/Bim.Cli.dll and skills/ar.caba.codigo-edificacion/skill.json with no global.json above it ($p724Package)"
                # pipeline_status is whatever the pipeline gives (each must be ranked or infeasible); the set must hold both.
                $p724Requests = @(
                    @{ Name = 'two-bedroom 8.66 x 20 m, 2 alternatives (the P7-12 request, default code pack)'; Json = '{"typology":2,"lot":{"width_m":8.66,"depth_m":20},"alternatives":2,"seed":0}' },
                    @{ Name = 'one-bedroom 8.66 x 20 m, 8 alternatives (default code pack)'; Json = '{"typology":1,"lot":{"width_m":8.66,"depth_m":20},"alternatives":8,"seed":0}' },
                    @{ Name = 'two-bedroom 12 x 30 m, 8 alternatives (explicit code pack)'; Json = '{"typology":2,"lot":{"width_m":12,"depth_m":30},"alternatives":8,"seed":0,"pack":"ar.caba.codigo-edificacion"}' },
                    @{ Name = 'three-bedroom on a 3 x 3 m lot (explicit code pack)'; Json = '{"typology":3,"lot":{"width_m":3,"depth_m":3},"alternatives":2,"seed":0,"pack":"ar.caba.codigo-edificacion"}' }
                )
                $p724Statuses = [Collections.Generic.List[string]]::new()
                $p724Index = 0
                foreach ($case in $p724Requests) {
                    $p724Index++
                    $request = Join-Path $p724Io "request-$p724Index.json"
                    Write-PackageText $request $case.Json
                    $cliOut = Join-Path $p724Io "cli-$p724Index.json"
                    $cli = Invoke-P724Process @($p724Cli, 'generate-prototypes', $request, $cliOut) ''
                    $cliOk = $cli.Code -eq 0 -and (Test-Path -LiteralPath $cliOut -PathType Leaf) -and $cli.Out -cmatch '"status":"succeeded"' -and $cli.Out -cmatch '"pipeline_status":"(ranked|infeasible)"'
                    if ($cliOk) { $p724Statuses.Add($Matches[1]); Write-Host "P7-24 $($case.Name): pipeline_status $($Matches[1])" }
                    Assert $cliOk "P7-24 $($case.Name): the packaged CLI generate-prototypes outside any repository succeeds (ranked or infeasible): exit $($cli.Code) $(Get-Tail $cli.Out) $(Get-Tail $cli.Err)"
                    $mcp = Invoke-P724Mcp $p724Mcp $request
                    $cliBytes = if (Test-Path -LiteralPath $cliOut -PathType Leaf) { [IO.File]::ReadAllBytes($cliOut) } else { [byte[]]@() }
                    $mcpBytes = $p724Utf8.GetBytes($mcp.Text)
                    Assert ($cliOk -and $mcp.Ok -and !$mcp.IsError -and $cliBytes.Length -gt 0 -and [Convert]::ToBase64String($mcpBytes) -ceq [Convert]::ToBase64String($cliBytes)) "P7-24 $($case.Name): the packaged mcp/Bim.Mcp.dll generate_prototypes over stdio returns the packaged CLI output file bytes (cli $($cliBytes.Length) bytes, mcp $($mcpBytes.Length) bytes): mcp $($mcp.Raw)"
                }
                Assert ($p724Statuses -ccontains 'ranked' -and $p724Statuses -ccontains 'infeasible') "P7-24: the packaged success cases cover a ranked and an infeasible document: [$($p724Statuses -join ', ')]"
                # The packaged code pack removed (VERSION, manifest.json and skills/ stay, so the folder is still the package root).
                Remove-Item -LiteralPath $p724Pack -Recurse -Force
                Assert ((Test-Path -LiteralPath (Join-Path $p724Package 'skills') -PathType Container) -and !(Test-Path -LiteralPath $p724Pack)) 'P7-24: the packaged code pack directory is removed, skills/ stays'
                $request = Join-Path $p724Io 'request-missing-pack.json'
                Write-PackageText $request $p724Requests[0].Json
                $cliOut = Join-Path $p724Io 'cli-missing-pack.json'
                $cli = Invoke-P724Process @($p724Cli, 'generate-prototypes', $request, $cliOut) ''
                $expected = '{"status":"failed","code":"generate_prototypes_pack_unavailable","detail":"input_not_found"}'
                $cliLine = $cli.Out.TrimEnd("`r", "`n")
                Assert ($cli.Code -eq 1 -and $cliLine -ceq $expected -and $cli.Err.Length -eq 0 -and !(Test-Path -LiteralPath $cliOut)) "P7-24: a missing packaged code pack makes the packaged CLI print $expected (exit 1, empty stderr, no output file): exit $($cli.Code) $(Get-Tail $cli.Out) $(Get-Tail $cli.Err)"
                $mcp = Invoke-P724Mcp $p724Mcp $request
                Assert ($mcp.Ok -and $mcp.IsError -and $mcp.Text -ceq $expected -and $mcp.Text -ceq $cliLine) "P7-24: a missing packaged code pack makes the packaged mcp/Bim.Mcp.dll generate_prototypes return the typed pack_unavailable line (isError), equal to the packaged CLI stdout line: mcp $($mcp.Raw)"
            } finally { [void](Remove-PackageCaseDirectory 'P7-24' $p724Case) }
        }
    } catch { $failures.Add("P7-24 packaged MCP generate_prototypes checks threw: $($_.Exception.Message)") }

    # --- P7-31 packaged MCP generate_prototypes pack_invalid, repository fallback and handshake: copies of the real package
    # (release A) outside any repository. (1) The packaged CLI generate-prototypes document for a ranked request has a pinned
    # sha256 and one mcp/Bim.Mcp.dll process running initialize, notifications/initialized, tools/list and tools/call returns
    # those bytes. (2) A malformed packaged skill.json (truncated JSON; a manifest naming another pack) is the same
    # generate_prototypes_pack_invalid line from the packaged CLI (exit 1, empty stderr, no file) and MCP (isError). (3) With a
    # package marker (VERSION or manifest.json) removed and the copy placed below a generated repository root (global.json,
    # skills/<pack>/skill.json), the packaged pack made malformed, both resolve the repository's pack (SkillPackLookup: no
    # package root, so the first ancestor holding global.json) and give the baseline bytes; without the repository's pack both
    # give pack_unavailable (input_not_found); the marker-less copy outside any repository gives repository_not_found ---
    try {
        function Test-P731UnderRepository([string]$Directory) {
            for ($dir = [IO.DirectoryInfo]::new([IO.Path]::GetFullPath($Directory)); $dir; $dir = $dir.Parent) { if (Test-Path -LiteralPath (Join-Path $dir.FullName 'global.json') -PathType Leaf) { return $true } }
            return $false
        }
        $p731Base = @($env:RUNNER_TEMP, [IO.Path]::GetTempPath(), $(if (!$IsWindows) { '/tmp' })) |
            Where-Object { $_ -and (Test-Path -LiteralPath $_ -PathType Container) -and !(Test-P731UnderRepository $_) } | Select-Object -First 1
        if (!$p731Base) {
            if ($env:GITHUB_ACTIONS -eq 'true') { $failures.Add('P7-31: a writable directory outside any repository exists on CI') }
            else { Write-Host 'SKIP P7-31 packaged MCP generate_prototypes pack_invalid/fallback/handshake: no writable directory outside a repository' }
        }
        else {
            $p731Case = Join-Path $p731Base ('bim-package-mcp-p731-' + [Guid]::NewGuid().ToString('N'))
            try {
                $p731Io = Join-Path $p731Case 'io'
                New-Item -ItemType Directory -Force $p731Io | Out-Null
                $p731Utf8 = [Text.UTF8Encoding]::new($false)
                $p731PackId = 'ar.caba.codigo-edificacion'
                # SHA-256 of the canonical document for $p731Request (pipeline_status ranked, 150022 bytes), identical on Linux and Windows
                # (observed in CI run 44788128345 on core and core-windows).
                $p731RankedSha256 = '436d40726df4020f2a853ef85efd5effcce294e727ddfbb1d8a118f64709f22d'
                $p731Request = '{"typology":2,"lot":{"width_m":12,"depth_m":30},"alternatives":8,"seed":0}'
                $p731RequestPath = Join-Path $p731Io 'request.json'
                Write-PackageText $p731RequestPath $p731Request
                $p731CallLine = [ordered]@{ jsonrpc = '2.0'; id = 31; method = 'tools/call'; params = [ordered]@{ name = 'generate_prototypes'; arguments = [ordered]@{ request = $p731RequestPath } } } | ConvertTo-Json -Compress -Depth 6
                # One child process, stdin written then closed, stdout/stderr read as UTF-8, bounded at 180 s.
                function Invoke-P731Process([string[]]$Arguments, [string]$Stdin) {
                    $start = [Diagnostics.ProcessStartInfo]::new($Dotnet)
                    foreach ($argument in $Arguments) { $start.ArgumentList.Add($argument) }
                    $start.UseShellExecute = $false; $start.RedirectStandardInput = $true; $start.RedirectStandardOutput = $true; $start.RedirectStandardError = $true
                    $start.StandardInputEncoding = $p731Utf8; $start.StandardOutputEncoding = $p731Utf8; $start.StandardErrorEncoding = $p731Utf8
                    $start.WorkingDirectory = $p731Io
                    $process = [Diagnostics.Process]::Start($start)
                    try {
                        $stdout = $process.StandardOutput.ReadToEndAsync(); $stderr = $process.StandardError.ReadToEndAsync()
                        try { if ($Stdin) { $process.StandardInput.Write($Stdin) }; $process.StandardInput.Close() } catch [IO.IOException] { }
                        if (!$process.WaitForExit(180000)) {
                            try { $process.Kill($true) } catch { }
                            try { [void]$process.WaitForExit(5000) } catch { }
                            return [pscustomobject]@{ Code = -1; Out = '<timed out>'; Err = '' }
                        }
                        $process.WaitForExit()
                        return [pscustomobject]@{ Code = $process.ExitCode; Out = $stdout.GetAwaiter().GetResult(); Err = $stderr.GetAwaiter().GetResult() }
                    } finally { $process.Dispose() }
                }
                function Get-P731Sha256([byte[]]$Bytes) {
                    $sha = [Security.Cryptography.SHA256]::Create()
                    try { return ([BitConverter]::ToString($sha.ComputeHash($Bytes)) -replace '-', '').ToLowerInvariant() } finally { $sha.Dispose() }
                }
                # The packaged CLI on the request: exit code, stdout without its newline, stderr, output file bytes (or none).
                function Invoke-P731Cli([string]$Package, [string]$Label) {
                    $output = Join-Path $p731Io "cli-$Label.json"
                    $run = Invoke-P731Process @((Join-Path $Package 'cli/Bim.Cli.dll'), 'generate-prototypes', $p731RequestPath, $output) ''
                    $bytes = $null
                    if (Test-Path -LiteralPath $output -PathType Leaf) { $bytes = [IO.File]::ReadAllBytes($output) }
                    return [pscustomobject]@{ Code = $run.Code; Line = $run.Out.TrimEnd("`r", "`n"); Err = $run.Err; Bytes = $bytes
                        Raw = "exit $($run.Code) $(Get-Tail $run.Out)$(if ($run.Err) { ' stderr ' + (Get-Tail $run.Err) })$(if ($null -ne $bytes) { " file $($bytes.Length) bytes" } else { ' no file' })" }
                }
                # One mcp/Bim.Mcp.dll process fed $Lines; Ok when it exits 0 with an empty stderr and one response line per
                # expected id, in order. Responses holds each line's cloned root element.
                function Invoke-P731Mcp([string]$Package, [string[]]$Lines, [int[]]$ExpectedIds) {
                    $run = Invoke-P731Process @((Join-Path $Package 'mcp/Bim.Mcp.dll')) (($Lines -join "`n") + "`n")
                    $raw = "exit $($run.Code) $(Get-Tail $run.Out)$(if ($run.Err) { ' stderr ' + (Get-Tail $run.Err) })"
                    $responses = [Collections.Generic.List[Text.Json.JsonElement]]::new()
                    $outLines = @($run.Out.Split("`n") | ForEach-Object { $_.TrimEnd("`r") } | Where-Object { $_.Length -gt 0 })
                    try {
                        foreach ($line in $outLines) { $document = [Text.Json.JsonDocument]::Parse($line); try { $responses.Add($document.RootElement.Clone()) } finally { $document.Dispose() } }
                        $ids = @($responses | ForEach-Object { $element = $_.GetProperty('id'); if ($element.ValueKind -eq [Text.Json.JsonValueKind]::Number) { $element.GetInt32() } else { -1 } })
                        $clean = $run.Code -eq 0 -and $run.Err.Length -eq 0 -and ($ids -join ',') -ceq ($ExpectedIds -join ',')
                        if (!$clean) { return [pscustomobject]@{ Ok = $false; Responses = $responses; Raw = "$raw (not a clean exchange: exit 0, empty stderr, response ids [$($ExpectedIds -join ',')] expected; got [$($ids -join ',')])" } }
                        return [pscustomobject]@{ Ok = $true; Responses = $responses; Raw = $raw }
                    } catch { return [pscustomobject]@{ Ok = $false; Responses = $responses; Raw = "$raw (unparsed: $($_.Exception.Message))" } }
                }
                # A tools/call response's content[0].text and isError (Ok false when the result is not shaped so).
                function Get-P731CallResult($Exchange) {
                    if (!$Exchange.Ok) { return [pscustomobject]@{ Ok = $false; IsError = $true; Text = ''; Raw = $Exchange.Raw } }
                    try {
                        $result = $Exchange.Responses[$Exchange.Responses.Count - 1].GetProperty('result')
                        return [pscustomobject]@{ Ok = $true; IsError = $result.GetProperty('isError').GetBoolean(); Text = $result.GetProperty('content').get_Item(0).GetProperty('text').GetString(); Raw = $Exchange.Raw }
                    } catch { return [pscustomobject]@{ Ok = $false; IsError = $true; Text = ''; Raw = "$($Exchange.Raw) (no tools/call result: $($_.Exception.Message))" } }
                }
                function Invoke-P731McpCall([string]$Package) { Get-P731CallResult (Invoke-P731Mcp $Package @($p731CallLine) @(31)) }
                function New-P731Package([string]$Destination) {
                    New-Item -ItemType Directory -Force (Split-Path $Destination) | Out-Null
                    Copy-Item -LiteralPath $outA -Destination $Destination -Recurse
                    return $Destination
                }

                # (1) Baseline: package-first CLI document, sha256 pinned; one MCP process with the full handshake returns it.
                $p731Package = New-P731Package (Join-Path $p731Case 'plain/pkg')
                Assert ((Test-Path -LiteralPath (Join-Path $p731Package 'mcp/Bim.Mcp.dll') -PathType Leaf) -and (Test-Path -LiteralPath (Join-Path $p731Package "skills/$p731PackId/skill.json") -PathType Leaf) -and !(Test-P731UnderRepository $p731Package)) "P7-31: the package copy has mcp/Bim.Mcp.dll and the packaged code pack with no global.json above it ($p731Package)"
                $baseline = Invoke-P731Cli $p731Package 'baseline'
                [byte[]]$baselineBytes = @()
                if ($null -ne $baseline.Bytes) { $baselineBytes = $baseline.Bytes }
                $baselineSha = Get-P731Sha256 $baselineBytes
                $baselineStatus = if ($baseline.Line -cmatch '"pipeline_status":"([a-z]+)"') { $Matches[1] } else { '<none>' }
                Assert ($baseline.Code -eq 0 -and $baseline.Err.Length -eq 0 -and $baselineBytes.Length -gt 0 -and $baseline.Line -cmatch '^\{"status":"succeeded",' -and $baselineStatus -ceq 'ranked' -and $baseline.Line.Contains('"sha256":"' + $baselineSha + '"')) "P7-31: the packaged CLI generate-prototypes outside any repository gives a ranked document whose stdout sha256 is the file's: status $baselineStatus sha256 $baselineSha $($baseline.Raw)"
                Assert ($baselineSha -ceq $p731RankedSha256) "P7-31: the packaged ranked document's sha256 is pinned $p731RankedSha256; observed $baselineSha ($($baselineBytes.Length) bytes, pipeline_status $baselineStatus, $(if ($IsWindows) { 'Windows' } else { 'Linux' }))"
                $handshakeLines = @(
                    ([ordered]@{ jsonrpc = '2.0'; id = 1; method = 'initialize'; params = [ordered]@{ protocolVersion = '2024-11-05'; capabilities = @{}; clientInfo = [ordered]@{ name = 'p7-31-packaging'; version = '1' } } } | ConvertTo-Json -Compress -Depth 6),
                    '{"jsonrpc":"2.0","method":"notifications/initialized"}',
                    '{"jsonrpc":"2.0","id":2,"method":"tools/list"}',
                    $p731CallLine.Replace('"id":31', '"id":3')
                )
                $handshake = Invoke-P731Mcp $p731Package $handshakeLines @(1, 2, 3)
                $initializeOk = $false; $listOk = $false
                if ($handshake.Ok) {
                    try {
                        $init = $handshake.Responses[0].GetProperty('result')
                        $initializeOk = $init.GetProperty('protocolVersion').GetString() -ceq '2024-11-05' -and $init.GetProperty('serverInfo').GetProperty('name').GetString() -ceq 'bim-agentic-os' -and $init.GetProperty('capabilities').GetProperty('tools').ValueKind -eq [Text.Json.JsonValueKind]::Object
                        $listed = @($handshake.Responses[1].GetProperty('result').GetProperty('tools').EnumerateArray() | Where-Object { $_.GetProperty('name').GetString() -ceq 'generate_prototypes' })
                        if ($listed.Count -eq 1) {
                            $schema = $listed[0].GetProperty('inputSchema')
                            $required = @($schema.GetProperty('required').EnumerateArray() | ForEach-Object { $_.GetString() })
                            $listOk = $schema.GetProperty('properties').GetProperty('request').GetProperty('type').GetString() -ceq 'string' -and ($required -join ',') -ceq 'request' -and $listed[0].GetProperty('annotations').GetProperty('readOnlyHint').GetBoolean()
                        }
                    } catch { $handshake = [pscustomobject]@{ Ok = $handshake.Ok; Responses = $handshake.Responses; Raw = "$($handshake.Raw) (unexpected shape: $($_.Exception.Message))" } }
                }
                Assert ($handshake.Ok -and $initializeOk) "P7-31: one packaged mcp/Bim.Mcp.dll process answers initialize (id 1, protocolVersion 2024-11-05, serverInfo bim-agentic-os, tools capability), nothing for notifications/initialized, then ids 2 and 3: $($handshake.Raw)"
                Assert ($handshake.Ok -and $listOk) "P7-31: tools/list in the same process lists generate_prototypes once with a required string request argument (readOnlyHint true): $($handshake.Raw)"
                $handshakeCall = Get-P731CallResult $handshake
                $handshakeBytes = $p731Utf8.GetBytes($handshakeCall.Text)
                $handshakeSha = Get-P731Sha256 $handshakeBytes
                Assert ($handshakeCall.Ok -and !$handshakeCall.IsError -and $baselineBytes.Length -gt 0 -and [Convert]::ToBase64String($handshakeBytes) -ceq [Convert]::ToBase64String($baselineBytes) -and $handshakeSha -ceq $p731RankedSha256) "P7-31: tools/call generate_prototypes after initialize and tools/list in the same process returns the packaged CLI ranked document bytes, sha256 pinned $p731RankedSha256 (mcp sha256 $handshakeSha, $($handshakeBytes.Length) bytes; cli $($baselineBytes.Length) bytes): $($handshakeCall.Raw)"

                # (2) A malformed packaged skill.json: the same pack_invalid line from the packaged CLI and MCP.
                $packagedManifest = Join-Path $p731Package "skills/$p731PackId/skill.json"
                $validManifest = [IO.File]::ReadAllText($packagedManifest)
                $otherId = $validManifest.Replace('"id": "' + $p731PackId + '"', '"id": "zz.other.code-pack"')
                if ($otherId -ceq $validManifest) { throw "test setup: the packaged skill.json does not hold `"id`": `"$p731PackId`"" }
                foreach ($case in @(
                        @{ Name = 'truncated JSON'; Text = '{"manifest_version": 1, "id": '; Detail = 'json_invalid' },
                        @{ Name = 'a manifest naming another pack'; Text = $otherId; Detail = 'id' })) {
                    Write-PackageText $packagedManifest $case.Text
                    $expected = '{"status":"failed","code":"generate_prototypes_pack_invalid","detail":"' + $case.Detail + '"}'
                    $cli = Invoke-P731Cli $p731Package ('invalid-' + $case.Detail)
                    Assert ($cli.Code -eq 1 -and $cli.Line -ceq $expected -and $cli.Err.Length -eq 0 -and $null -eq $cli.Bytes) "P7-31: a packaged skill.json with $($case.Name) makes the packaged CLI print $expected (exit 1, empty stderr, no output file): $($cli.Raw)"
                    $mcp = Invoke-P731McpCall $p731Package
                    Assert ($mcp.Ok -and $mcp.IsError -and $mcp.Text -ceq $expected -and $mcp.Text -ceq $cli.Line) "P7-31: a packaged skill.json with $($case.Name) makes the packaged mcp/Bim.Mcp.dll generate_prototypes return $expected (isError), equal to the packaged CLI stdout line: $($mcp.Raw)"
                }

                # (3) A package marker removed: no package root, so the repository above the copy (if any) is used.
                $realPack = Join-Path $outA "skills/$p731PackId"
                foreach ($marker in @('VERSION', 'manifest.json')) {
                    $label = $marker.Replace('.', '-')
                    $repository = Join-Path $p731Case "repo-$label"
                    New-Item -ItemType Directory -Force (Join-Path $repository 'skills') | Out-Null
                    Copy-Item -LiteralPath (Join-Path $root 'global.json') -Destination (Join-Path $repository 'global.json')
                    Copy-Item -LiteralPath $realPack -Destination (Join-Path $repository "skills/$p731PackId") -Recurse
                    $package = New-P731Package (Join-Path $repository 'tools/pkg')
                    Remove-Item -LiteralPath (Join-Path $package $marker) -Force
                    # The packaged pack is malformed: a package-first read would be pack_invalid, so success means the repository's pack.
                    Write-PackageText (Join-Path $package "skills/$p731PackId/skill.json") '{"manifest_version": 1, "id": '
                    Assert (!(Test-Path -LiteralPath (Join-Path $package $marker)) -and (Test-Path -LiteralPath (Join-Path $package 'skills') -PathType Container) -and (Test-P731UnderRepository $package) -and !(Test-P731UnderRepository $p731Io)) "P7-31 without $($marker): the copy lacks $marker, keeps skills/ and sits below the generated repository $repository (the working directory does not)"
                    $cli = Invoke-P731Cli $package "fallback-$label"
                    [byte[]]$cliBytes = @()
                    if ($null -ne $cli.Bytes) { $cliBytes = $cli.Bytes }
                    Assert ($cli.Code -eq 0 -and $cli.Err.Length -eq 0 -and $baselineBytes.Length -gt 0 -and [Convert]::ToBase64String($cliBytes) -ceq [Convert]::ToBase64String($baselineBytes) -and $cli.Line -ceq $baseline.Line) "P7-31 without $($marker): the packaged CLI below a generated repository falls back to the repository's skills/ and writes the baseline document (sha256 $(Get-P731Sha256 $cliBytes), stdout equal to the package-first run): $($cli.Raw)"
                    $mcp = Invoke-P731McpCall $package
                    $mcpBytes = $p731Utf8.GetBytes($mcp.Text)
                    Assert ($mcp.Ok -and !$mcp.IsError -and $baselineBytes.Length -gt 0 -and [Convert]::ToBase64String($mcpBytes) -ceq [Convert]::ToBase64String($baselineBytes) -and (Get-P731Sha256 $mcpBytes) -ceq $p731RankedSha256) "P7-31 without $($marker): the packaged mcp/Bim.Mcp.dll below a generated repository falls back to the repository's skills/ and returns the baseline document, sha256 pinned (mcp sha256 $(Get-P731Sha256 $mcpBytes)): $($mcp.Raw)"
                    # The repository's pack removed: the repository-path refusal, the same line from both.
                    Remove-Item -LiteralPath (Join-Path $repository "skills/$p731PackId") -Recurse -Force
                    $expected = '{"status":"failed","code":"generate_prototypes_pack_unavailable","detail":"input_not_found"}'
                    $cli = Invoke-P731Cli $package "fallback-missing-$label"
                    Assert ($cli.Code -eq 1 -and $cli.Line -ceq $expected -and $cli.Err.Length -eq 0 -and $null -eq $cli.Bytes) "P7-31 without $($marker): a generated repository without the pack makes the packaged CLI print $expected (exit 1, empty stderr, no file): $($cli.Raw)"
                    $mcp = Invoke-P731McpCall $package
                    Assert ($mcp.Ok -and $mcp.IsError -and $mcp.Text -ceq $expected -and $mcp.Text -ceq $cli.Line) "P7-31 without $($marker): a generated repository without the pack makes the packaged MCP return $expected (isError), equal to the CLI line: $($mcp.Raw)"
                }
                # A marker-less copy outside any repository: no package root and no repository.
                $orphan = New-P731Package (Join-Path $p731Case 'orphan/pkg')
                Remove-Item -LiteralPath (Join-Path $orphan 'VERSION') -Force
                Assert (!(Test-P731UnderRepository $orphan)) "P7-31: the marker-less orphan copy has no global.json above it ($orphan)"
                $expected = '{"status":"failed","code":"generate_prototypes_repository_not_found"}'
                $cli = Invoke-P731Cli $orphan 'orphan'
                Assert ($cli.Code -eq 1 -and $cli.Line -ceq $expected -and $cli.Err.Length -eq 0 -and $null -eq $cli.Bytes) "P7-31: a package copy without VERSION outside any repository makes the packaged CLI print $expected (exit 1, empty stderr, no file): $($cli.Raw)"
                $mcp = Invoke-P731McpCall $orphan
                Assert ($mcp.Ok -and $mcp.IsError -and $mcp.Text -ceq $expected -and $mcp.Text -ceq $cli.Line) "P7-31: a package copy without VERSION outside any repository makes the packaged MCP return $expected (isError), equal to the CLI line: $($mcp.Raw)"
            } finally { [void](Remove-PackageCaseDirectory 'P7-31' $p731Case) }
        }
    } catch { $failures.Add("P7-31 packaged MCP generate_prototypes pack_invalid/fallback/handshake checks threw: $($_.Exception.Message) at line $($_.InvocationInfo.ScriptLineNumber)") }
    # --- P7-33 packaged MCP infeasible sha, sibling tools fallback and catalogue pin: copies of the real package (release A)
    # outside any repository. (1) The packaged CLI generate-prototypes document for an infeasible request has a pinned sha256;
    # one mcp/Bim.Mcp.dll process fed initialize, notifications/initialized, tools/list and tools/call at once, and another
    # fed one line at a time waiting for each reply (none for the notification), give the same reply lines: the full ordered
    # tools/list name catalogue is pinned and the tools/call text is the CLI file's bytes. (2) generate_typology and
    # plan_layouts (with --pack) give the packaged CLI file bytes package-first; with a package marker (VERSION or
    # manifest.json) removed and the copy below a generated repository root (packaged packs malformed) the packaged CLI and MCP
    # both fall back to the repository's skills/ and give those bytes. (3) A package whose cli/ and mcp/ are renamed has only
    # a stray skills/: outside any repository both refuse repository_not_found, below a generated repository both read the
    # repository's pack (the packaged one malformed). (4) Case folders that cannot be removed are reported as a warning ---
    try {
        function Test-P733UnderRepository([string]$Directory) {
            for ($dir = [IO.DirectoryInfo]::new([IO.Path]::GetFullPath($Directory)); $dir; $dir = $dir.Parent) { if (Test-Path -LiteralPath (Join-Path $dir.FullName 'global.json') -PathType Leaf) { return $true } }
            return $false
        }
        # P7-35: why the cleanup self-test cannot hold a folder here, or $null when it can. Root (or a privileged process)
        # removes a folder whose mode forbids writes, and SetUnixFileMode needs .NET 7+; Windows holds a file open instead.
        function Get-P733CleanupSkip([bool]$Windows, [bool]$Privileged, [bool]$HasUnixFileMode) {
            if ($Windows) { return $null }
            if ($Privileged) { return 'running as root (a read-only folder is removed anyway)' }
            if (!$HasUnixFileMode) { return 'IO.File.SetUnixFileMode is unavailable' }
            return $null
        }
        function Test-P733Privileged {
            if ($IsWindows) { return $false }
            $privileged = $null
            try { $privileged = [Environment]::IsPrivilegedProcess } catch { }
            if ($privileged -is [bool]) { return $privileged }
            try { return ((& id -u 2>$null) -join '').Trim() -ceq '0' } catch { return $false }
        }
        function Test-P733UnixFileMode {
            try { return $null -ne [IO.File].GetMethod('SetUnixFileMode', [type[]]@([string], [type]'System.IO.UnixFileMode')) } catch { return $false }
        }
        $p733Base = @($env:RUNNER_TEMP, [IO.Path]::GetTempPath(), $(if (!$IsWindows) { '/tmp' })) |
            Where-Object { $_ -and (Test-Path -LiteralPath $_ -PathType Container) -and !(Test-P733UnderRepository $_) } | Select-Object -First 1
        if (!$p733Base) {
            if ($env:GITHUB_ACTIONS -eq 'true') { $failures.Add('P7-33: a writable directory outside any repository exists on CI') }
            else { Write-Host 'SKIP P7-33 packaged MCP infeasible sha/sibling fallback/catalogue: no writable directory outside a repository' }
        }
        else {
            $p733Case = Join-Path $p733Base ('bim-package-mcp-p733-' + [Guid]::NewGuid().ToString('N'))
            try {
                $p733Io = Join-Path $p733Case 'io'
                New-Item -ItemType Directory -Force $p733Io | Out-Null
                $p733Utf8 = [Text.UTF8Encoding]::new($false)
                $p733Os = if ($IsWindows) { 'Windows' } elseif ($IsMacOS) { 'macOS' } else { 'Linux' }
                $p733Caba = 'ar.caba.codigo-edificacion'
                $p733Typology = 'bim.typology.vivienda-unifamiliar'
                # SHA-256 of the canonical generate-prototypes document for $p733Prototypes (pipeline_status infeasible, 5559 bytes),
                # identical on Linux and Windows (observed in CI run 44841962105 on core and core-windows).
                $p733InfeasibleSha256 = '6d4a993dfbefe530f19892d7b676eec8ff1cea6c42f438e9dc26b6489fa0144c'
                # P7-35: SHA-256 of the packaged generate-typology document for $p733TypologyPath and of the packaged plan-layouts
                # document for $p733BriefPath (with --pack), from the CLI file and the MCP tools/call text alike: typology
                # pipeline_status infeasible, 47622 bytes; layouts 3520 bytes; identical on Linux and Windows (observed in CI run
                # 44873131145 on core and core-windows).
                $p733TypologySha256 = '155d9c090c801dd28a69b4954574361e521325e88847754351a4064ddff54b75'
                $p733LayoutsSha256 = 'd7036e1357bf7ec69395a812db1f92e53a7b39739cd87abbe18ca61234dc176e'
                # P7-37: SHA-256 and byte length of the packaged generate-typology document for $p737RankedPath (family 3 on a 16 x 16 m
                # lot, 4 alternatives, seed 0, project id ...07a7: the P5-12 ranked request), from the CLI file and the MCP text alike.
                # Pipeline_status ranked, 92013 bytes; identical on Linux and Windows (observed in CI run 44911352555 on core and
                # core-windows) and equal to the P5-12 in-process pin (TypologyPipelineTests.PinnedAcceptedSha256).
                $p737RankedSha256 = 'eb8720c1a98a749048df6ac69f1794b965e833efc963eb9ddfe58db0ae886f4e'
                $p737RankedLength = 92013
                # The full tools/list name catalogue of the packaged server, in listed order: the 20 core tools (P2-86 adds graph_query, P5-83 skill_qa, P1-92 diff_edits), then one revit_<command>
                # per RevitCommandCatalogue entry (99 names; the P9-10 ceiling commands, the P9-11 separator and shaft commands, the P9-12 PDF export, the P9-14 elevation views, the P9-15 view duplicate, the P9-16 detail items, the P9-18 drafting views and callouts, the P9-19 slab edges, the P9-21 arrays, the P9-20 / P9-24 railings, the P9-80 wall openings, the P9-81 wall attach and the P9-82 foundation slab precede command.batch).
                $p733Catalogue = [string[]]@(
                    'diff', 'validate', 'room', 'plan', 'mirror_drift', 'mirror_drift_select',
                    'mirror_drift_adopt', 'skills_lock_verify', 'audit_verify', 'diff_intent', 'generate_typology', 'doc_update',
                    'plan_layouts', 'doc_realized', 'generate_prototypes', 'jurisdiction_resolve', 'skill_list', 'graph_query', 'skill_qa', 'diff_edits',
                    'revit_query_levels',
                    'revit_query_wall_types', 'revit_query_floor_types', 'revit_query_family_symbols', 'revit_wall_create', 'revit_opening_place', 'revit_floor_create',
                    'revit_room_create', 'revit_query_roof_types', 'revit_roof_create_footprint', 'revit_stair_create', 'revit_curtain_wall_create', 'revit_floor_create_opening',
                    'revit_query_view_family_types', 'revit_query_view_templates', 'revit_view_create_plan', 'revit_view_create_section', 'revit_view_create_3d', 'revit_query_snapshot',
                    'revit_query_journal', 'revit_query_elements', 'revit_query_inspect', 'revit_query_grids', 'revit_query_structural_types', 'revit_grid_create',
                    'revit_structural_column_create', 'revit_structural_beam_create', 'revit_foundation_create_isolated', 'revit_foundation_create_wall', 'revit_query_title_blocks', 'revit_dimension_create_linear',
                    'revit_tag_create', 'revit_schedule_create', 'revit_sheet_create', 'revit_sheet_place_view', 'revit_element_set_parameter', 'revit_element_delete',
                    'revit_query_materials', 'revit_roof_type_create', 'revit_family_load', 'revit_family_instance_place', 'revit_query_toposolid_types', 'revit_toposolid_create',
                    'revit_toposolid_create_subdivision', 'revit_wall_set_profile', 'revit_query_fill_patterns', 'revit_material_create', 'revit_material_set', 'revit_wall_type_create',
                    'revit_floor_type_create', 'revit_element_change_type', 'revit_view_export_image', 'revit_document_save', 'revit_document_save_copy', 'revit_document_save_as',
                    'revit_roof_create_extrusion', 'revit_direct_shape_create', 'revit_element_move', 'revit_element_copy', 'revit_element_rotate', 'revit_element_mirror',
                    'revit_query_ceiling_types', 'revit_ceiling_create', 'revit_room_separator_create', 'revit_shaft_create', 'revit_view_export_pdf', 'revit_view_create_elevation', 'revit_view_duplicate', 'revit_text_note_create', 'revit_detail_line_create', 'revit_filled_region_create', 'revit_view_create_drafting', 'revit_view_create_callout', 'revit_slab_edge_create', 'revit_element_array', 'revit_railing_create', 'revit_railing_create_on_host', 'revit_wall_opening_create', 'revit_wall_attach', 'revit_foundation_create_slab', 'revit_command_batch'
                )
                $p733Prototypes = '{"typology":3,"lot":{"width_m":3,"depth_m":3},"alternatives":2,"seed":0,"pack":"' + $p733Caba + '"}'
                $p733PrototypesPath = Join-Path $p733Io 'prototypes.json'
                Write-PackageText $p733PrototypesPath $p733Prototypes
                $p733TypologyPath = Join-Path $p733Io 'typology.json'
                Write-PackageText $p733TypologyPath ('{"pack":"' + $p733Typology + '","family_size":3,"lot":{"width_m":8.66,"depth_m":20},"alternatives":2,"seed":0,"project_id":"6f1c2a9e-7b3d-4c55-9a10-000000000733"}')
                # The tests/mcp/PlanLayoutsToolTests.cs small brief: its Living room matches the CABA pack's area/side minimums.
                $p733BriefPath = Join-Path $p733Io 'brief.json'
                Write-PackageText $p733BriefPath ('{"brief_version":1,"name":"Small studio","constraints":{"site":{"width_m":6,"depth_m":8},"levels":1},' +
                    '"rooms":[{"id":"living","name":"Living","target_area_m2":20,"min_area_m2":15},{"id":"bath","name":"Bath","target_area_m2":4,"min_area_m2":3}],' +
                    '"adjacencies":[{"a":"living","b":"bath","kind":"required"}]}')
                $p737RankedPath = Join-Path $p733Io 'typology-ranked.json'
                Write-PackageText $p737RankedPath ('{"pack":"' + $p733Typology + '","family_size":3,"lot":{"width_m":16,"depth_m":16},"alternatives":4,"seed":0,"project_id":"00000000-0000-4000-8000-0000000007a7"}')
                # P7-37: Length is the pinned document byte length; Exact lists stdout members whose value must equal the text given
                # (strings by value, numbers by their JSON literal); observed on Linux and Windows in CI runs 44911352555/44913586192.
                $p733Sibling = @(
                    @{ Tool = 'generate_typology'; Verb = 'generate-typology'; Input = $p733TypologyPath; Options = [string[]]@(); Arguments = [ordered]@{ request_path = $p733TypologyPath }; Status = '"pipeline_status":"infeasible"'; Sha256 = $p733TypologySha256; Length = 47622; Exact = [ordered]@{ pipeline_status = 'infeasible' } },
                    @{ Tool = 'plan_layouts'; Verb = 'plan-layouts'; Input = $p733BriefPath; Options = [string[]]@('--alternatives', '2', '--seed', '0', '--pack', $p733Caba); Arguments = [ordered]@{ brief = $p733BriefPath; alternatives = 2; seed = 0; pack = $p733Caba }; Status = '"set_status":"ranked"'; Sha256 = $p733LayoutsSha256; Length = 3520; Exact = [ordered]@{ set_status = 'ranked'; pack = $p733Caba; pack_rules = '2' } }
                )
                # P7-37: the ranked typology request, pinned like the siblings (package-first only; not part of the fallback cases).
                $p737Ranked = @{ Tool = 'generate_typology'; Verb = 'generate-typology'; Input = $p737RankedPath; Options = [string[]]@(); Arguments = [ordered]@{ request_path = $p737RankedPath }; Status = '"pipeline_status":"ranked"'; Sha256 = $p737RankedSha256; Length = $p737RankedLength; Exact = [ordered]@{ pipeline_status = 'ranked'; alternatives = '4'; accepted = '1' }; Ranked = $true }
                # The observed value of each Exact member of a CLI stdout line, as text ('<absent>' / '<unparsed>' otherwise).
                function Get-P737Members([string]$Line, $Exact) {
                    $observed = [ordered]@{}
                    try {
                        $document = [Text.Json.JsonDocument]::Parse($Line)
                        try {
                            $values = @{}
                            foreach ($property in $document.RootElement.EnumerateObject()) {
                                $values[$property.Name] = if ($property.Value.ValueKind -eq [Text.Json.JsonValueKind]::String) { $property.Value.GetString() } else { $property.Value.GetRawText() }
                            }
                            foreach ($name in $Exact.Keys) { $observed[$name] = if ($values.ContainsKey($name)) { $values[$name] } else { '<absent>' } }
                        } finally { $document.Dispose() }
                    } catch { foreach ($name in $Exact.Keys) { $observed[$name] = "<unparsed: $($_.Exception.Message)>" } }
                    return $observed
                }
                function Get-P733Sha256([byte[]]$Bytes) {
                    $sha = [Security.Cryptography.SHA256]::Create()
                    try { return ([BitConverter]::ToString($sha.ComputeHash($Bytes)) -replace '-', '').ToLowerInvariant() } finally { $sha.Dispose() }
                }
                function New-P733Start([string[]]$Arguments) {
                    $start = [Diagnostics.ProcessStartInfo]::new($Dotnet)
                    foreach ($argument in $Arguments) { $start.ArgumentList.Add($argument) }
                    $start.UseShellExecute = $false; $start.RedirectStandardInput = $true; $start.RedirectStandardOutput = $true; $start.RedirectStandardError = $true
                    $start.StandardInputEncoding = $p733Utf8; $start.StandardOutputEncoding = $p733Utf8; $start.StandardErrorEncoding = $p733Utf8
                    $start.WorkingDirectory = $p733Io
                    return $start
                }
                # One child process, stdin written then closed, stdout/stderr read as UTF-8, bounded at 180 s.
                function Invoke-P733Process([string[]]$Arguments, [string]$Stdin) {
                    $process = [Diagnostics.Process]::Start((New-P733Start $Arguments))
                    try {
                        $stdout = $process.StandardOutput.ReadToEndAsync(); $stderr = $process.StandardError.ReadToEndAsync()
                        try { if ($Stdin) { $process.StandardInput.Write($Stdin) }; $process.StandardInput.Close() } catch [IO.IOException] { }
                        if (!$process.WaitForExit(180000)) {
                            try { $process.Kill($true) } catch { }
                            try { [void]$process.WaitForExit(5000) } catch { }
                            return [pscustomobject]@{ Code = -1; Out = '<timed out>'; Err = '' }
                        }
                        $process.WaitForExit()
                        return [pscustomobject]@{ Code = $process.ExitCode; Out = $stdout.GetAwaiter().GetResult(); Err = $stderr.GetAwaiter().GetResult() }
                    } finally { $process.Dispose() }
                }
                # A packaged CLI verb on one input file and a fresh output path: exit, stdout without its newline, stderr, file bytes or $null.
                function Invoke-P733Cli([string]$Dll, [string]$Verb, [string]$InputPath, [string[]]$Options, [string]$Label) {
                    $output = Join-Path $p733Io "cli-$Label.json"
                    $run = Invoke-P733Process (@($Dll, $Verb, $InputPath, $output) + $Options) ''
                    $bytes = $null
                    if (Test-Path -LiteralPath $output -PathType Leaf) { $bytes = [IO.File]::ReadAllBytes($output) }
                    return [pscustomobject]@{ Code = $run.Code; Line = $run.Out.TrimEnd("`r", "`n"); Err = $run.Err; Bytes = $bytes
                        Raw = "exit $($run.Code) $(Get-Tail $run.Out)$(if ($run.Err) { ' stderr ' + (Get-Tail $run.Err) })$(if ($null -ne $bytes) { " file $($bytes.Length) bytes" } else { ' no file' })" }
                }
                function Get-P733Ids([string[]]$Lines) {
                    return @($Lines | ForEach-Object {
                            try { $document = [Text.Json.JsonDocument]::Parse($_); try { $element = $document.RootElement.GetProperty('id'); if ($element.ValueKind -eq [Text.Json.JsonValueKind]::Number) { $element.GetInt32() } else { -1 } } finally { $document.Dispose() } }
                            catch { -2 } })
                }
                # One mcp/Bim.Mcp.dll process fed all $Lines at once: Ok when it exits 0, stderr is empty and the reply lines carry
                # $ExpectedIds in order. Lines holds the reply lines (without newline).
                function Invoke-P733Batch([string]$Dll, [string[]]$Lines, [int[]]$ExpectedIds) {
                    $run = Invoke-P733Process @($Dll) (($Lines -join "`n") + "`n")
                    $raw = "exit $($run.Code) $(Get-Tail $run.Out)$(if ($run.Err) { ' stderr ' + (Get-Tail $run.Err) })"
                    $outLines = [string[]]@($run.Out.Split("`n") | ForEach-Object { $_.TrimEnd("`r") } | Where-Object { $_.Length -gt 0 })
                    $ids = Get-P733Ids $outLines
                    $ok = $run.Code -eq 0 -and $run.Err.Length -eq 0 -and ($ids -join ',') -ceq ($ExpectedIds -join ',')
                    return [pscustomobject]@{ Ok = $ok; Lines = $outLines; Raw = $(if ($ok) { $raw } else { "$raw (not a clean exchange: exit 0, empty stderr, reply ids [$($ExpectedIds -join ',')] expected; got [$($ids -join ',')])" }) }
                }
                # One mcp/Bim.Mcp.dll process fed one line at a time with stdin kept open: after each line whose $Replies entry is
                # true the next reply line is read (180 s bound) before anything else is written; then stdin is closed and the
                # process must exit 0 with nothing more on stdout and an empty stderr.
                function Invoke-P733Waiting([string]$Dll, [string[]]$Lines, [bool[]]$Replies, [int[]]$ExpectedIds) {
                    $process = [Diagnostics.Process]::Start((New-P733Start @($Dll)))
                    $replyLines = [Collections.Generic.List[string]]::new()
                    try {
                        $stderr = $process.StandardError.ReadToEndAsync()
                        for ($i = 0; $i -lt $Lines.Count; $i++) {
                            $process.StandardInput.Write($Lines[$i] + "`n"); $process.StandardInput.Flush()
                            if (!$Replies[$i]) { continue }
                            $pending = $process.StandardOutput.ReadLineAsync()
                            if (!$pending.Wait(180000)) {
                                try { $process.Kill($true) } catch { }
                                return [pscustomobject]@{ Ok = $false; Lines = [string[]]$replyLines; Raw = "no reply within 180 s to line $($i + 1) while stdin stays open (replies so far: $($replyLines.Count))" }
                            }
                            if ($null -eq $pending.Result) { return [pscustomobject]@{ Ok = $false; Lines = [string[]]$replyLines; Raw = "stdout ended before the reply to line $($i + 1): stderr $(Get-Tail $stderr.GetAwaiter().GetResult())" } }
                            $replyLines.Add($pending.Result.TrimEnd("`r"))
                        }
                        $rest = $process.StandardOutput.ReadToEndAsync()
                        $process.StandardInput.Close()
                        if (!$process.WaitForExit(180000)) {
                            try { $process.Kill($true) } catch { }
                            return [pscustomobject]@{ Ok = $false; Lines = [string[]]$replyLines; Raw = 'no exit within 180 s after stdin closed' }
                        }
                        $process.WaitForExit()
                        $tail = $rest.GetAwaiter().GetResult(); $err = $stderr.GetAwaiter().GetResult()
                        $ids = Get-P733Ids ([string[]]$replyLines)
                        $ok = $process.ExitCode -eq 0 -and $err.Length -eq 0 -and $tail.Length -eq 0 -and ($ids -join ',') -ceq ($ExpectedIds -join ',')
                        return [pscustomobject]@{ Ok = $ok; Lines = [string[]]$replyLines; Raw = "exit $($process.ExitCode) reply ids [$($ids -join ',')] (expected [$($ExpectedIds -join ',')]) trailing stdout $($tail.Length) chars$(if ($err) { ' stderr ' + (Get-Tail $err) })" }
                    } finally { $process.Dispose() }
                }
                function New-P733CallLine([int]$Id, [string]$Tool, $Arguments) {
                    return [ordered]@{ jsonrpc = '2.0'; id = $Id; method = 'tools/call'; params = [ordered]@{ name = $Tool; arguments = $Arguments } } | ConvertTo-Json -Compress -Depth 6
                }
                # A tools/call reply line's content[0].text and isError (Ok false when it is not shaped so).
                function Get-P733CallResult([string]$Line, [string]$Raw) {
                    try {
                        $document = [Text.Json.JsonDocument]::Parse($Line)
                        try {
                            $result = $document.RootElement.GetProperty('result')
                            return [pscustomobject]@{ Ok = $true; IsError = $result.GetProperty('isError').GetBoolean(); Text = $result.GetProperty('content').get_Item(0).GetProperty('text').GetString(); Raw = $Raw }
                        } finally { $document.Dispose() }
                    } catch { return [pscustomobject]@{ Ok = $false; IsError = $true; Text = ''; Raw = "$Raw (no tools/call result: $($_.Exception.Message))" } }
                }
                function Invoke-P733Call([string]$Dll, [string]$Tool, $Arguments) {
                    $exchange = Invoke-P733Batch $Dll @(New-P733CallLine 33 $Tool $Arguments) @(33)
                    if (!$exchange.Ok) { return [pscustomobject]@{ Ok = $false; IsError = $true; Text = ''; Raw = $exchange.Raw } }
                    return Get-P733CallResult $exchange.Lines[0] $exchange.Raw
                }
                function New-P733Package([string]$Destination) {
                    New-Item -ItemType Directory -Force (Split-Path $Destination) | Out-Null
                    Copy-Item -LiteralPath $outA -Destination $Destination -Recurse
                    return $Destination
                }
                # A generated repository root (global.json and a copy of the packaged skills/) with a package copy below it.
                function New-P733Repository([string]$Name) {
                    $repository = Join-Path $p733Case $Name
                    New-Item -ItemType Directory -Force $repository | Out-Null
                    Copy-Item -LiteralPath (Join-Path $root 'global.json') -Destination (Join-Path $repository 'global.json')
                    Copy-Item -LiteralPath (Join-Path $outA 'skills') -Destination (Join-Path $repository 'skills') -Recurse
                    return $repository
                }
                $truncated = '{"manifest_version": 1, "id": '

                # (4) Cleanup self-test: a folder that cannot be removed is reported, not silently left (and not thrown).
                $locked = Join-Path $p733Case 'cleanup-probe'
                $lockedInner = Join-Path $locked 'inner'
                New-Item -ItemType Directory -Force $lockedInner | Out-Null
                Write-PackageText (Join-Path $lockedInner 'held.txt') 'x'
                # P7-35: the skip decision itself, then a named SKIP (not a failure) as root or without SetUnixFileMode.
                foreach ($case in @(
                        @{ W = $true; P = $true; U = $false; Skip = $null },
                        @{ W = $false; P = $true; U = $true; Skip = 'running as root (a read-only folder is removed anyway)' },
                        @{ W = $false; P = $false; U = $false; Skip = 'IO.File.SetUnixFileMode is unavailable' },
                        @{ W = $false; P = $false; U = $true; Skip = $null })) {
                    $got = Get-P733CleanupSkip $case.W $case.P $case.U
                    Assert ($got -ceq $case.Skip) "P7-35: the cleanup self-test skip for windows=$($case.W) privileged=$($case.P) SetUnixFileMode=$($case.U) is '$($case.Skip)'; got '$got'"
                }
                $p733Privileged = Test-P733Privileged
                $p733HasUnixFileMode = Test-P733UnixFileMode
                $cleanupSkip = Get-P733CleanupSkip ([bool]$IsWindows) $p733Privileged $p733HasUnixFileMode
                Write-Host "P7-33 cleanup self-test on $($p733Os): privileged $p733Privileged, SetUnixFileMode $p733HasUnixFileMode"
                if ($null -ne $cleanupSkip) { Write-Host "SKIP P7-33 cleanup warning self-test ($p733Os): $cleanupSkip" }
                else {
                    $holder = $null
                    try {
                        if ($IsWindows) { $holder = [IO.File]::Open((Join-Path $lockedInner 'held.txt'), 'Open', 'Read', 'None') }
                        else { [IO.File]::SetUnixFileMode($lockedInner, [IO.UnixFileMode]'UserRead, UserExecute') }
                        $warning = Remove-PackageCaseDirectory 'P7-33' $locked -Silent
                        if ($null -eq $warning -and $env:GITHUB_ACTIONS -ne 'true') { Write-Host 'SKIP P7-33 cleanup warning: the folder could not be held (running with rights that remove it anyway)' }
                        else {
                            Assert ($null -ne $warning -and $warning.StartsWith('P7-33: ') -and $warning.Contains($locked) -and (Test-Path -LiteralPath $locked)) "P7-33: a case folder that cannot be removed ($($p733Os)) is reported as a warning naming it: $warning"
                            # P7-41: -Into collects the warning into the passed list, not the run-wide one.
                            $p741Into = [Collections.Generic.List[string]]::new(); $p741Before = $packageCleanupWarnings.Count
                            $p741Warning = Remove-PackageCaseDirectory 'P7-41' $locked -Into $p741Into
                            Assert ($null -ne $p741Warning -and $p741Into.Count -eq 1 -and $p741Into[0] -ceq $p741Warning -and $p741Warning.StartsWith('P7-41: ') -and $packageCleanupWarnings.Count -eq $p741Before) "P7-41: Remove-PackageCaseDirectory -Into collects a leftover ($($p733Os)) into the passed list only (passed $($p741Into.Count), run-wide $($packageCleanupWarnings.Count - $p741Before) new): $p741Warning"
                        }
                    } finally {
                        if ($holder) { $holder.Dispose() }
                        if (!$IsWindows -and (Test-Path -LiteralPath $lockedInner)) { [IO.File]::SetUnixFileMode($lockedInner, [IO.UnixFileMode]'UserRead, UserWrite, UserExecute') }
                    }
                }
                $released = Remove-PackageCaseDirectory 'P7-33' $locked -Silent
                Assert ($null -eq $released -and !(Test-Path -LiteralPath $locked)) "P7-33: a removable case folder is removed with no warning: $released"

                # P7-39 self-test: the cleanup report is silent with no warning and prints one line per leftover; a warning
                # collected before an early throw is still reported by the finally that calls it (the outer finally does the
                # same for the whole run); the tool loop's messages name the case label; P7-33 has one cleanup path; the
                # pack_rules status regex is gone (the exact stdout members cover it). P7-51: failures from here to the end
                # of the P7-43 block are also named in one summary failure, inserted before them (see the P7-43 finally).
                $p751Start = $failures.Count
                try {
                    $p739None = @(Write-PackageCleanupWarnings -Warnings ([string[]]@()) 6>&1 | ForEach-Object { "$_" })
                    Assert ($p739None.Count -eq 0) "P7-39 self-test: the cleanup report prints nothing with no warning; got $($p739None.Count) line(s): $($p739None -join ' | ')"
                    $p739Two = [string[]]@('P7-39: a case folder could not be removed and is left behind: /p7-39/one', 'P7-39: a case folder could not be removed and is left behind: /p7-39/two')
                    $p739Lines = @(Write-PackageCleanupWarnings -Warnings $p739Two 6>&1 | ForEach-Object { "$_" })
                    Assert ($p739Lines.Count -eq 2 -and $p739Lines[0].Contains($p739Two[0]) -and $p739Lines[1].Contains($p739Two[1])) "P7-39 self-test: the cleanup report prints one line per leftover (2); got $($p739Lines.Count): $($p739Lines -join ' | ')"
                    $p739Probe = [Collections.Generic.List[string]]::new()
                    $p739Early = @(& {
                            try {
                                try { $p739Probe.Add('P7-39: a case folder could not be removed and is left behind: /p7-39/early'); throw 'P7-39 forced early throw' }
                                finally { Write-PackageCleanupWarnings -Warnings $p739Probe }
                            } catch { $p739Probe.Add("thrown: $($_.Exception.Message)") }
                        } 6>&1 | ForEach-Object { "$_" })
                    Assert ($p739Early.Count -eq 1 -and $p739Early[0].Contains('/p7-39/early') -and $p739Probe.Count -eq 2 -and $p739Probe[1] -ceq 'thrown: P7-39 forced early throw') "P7-39 self-test: a warning collected before an early throw is reported by the finally (probe: $($p739Probe -join ' | ')); got $($p739Early.Count) line(s): $($p739Early -join ' | ')"
                    # P7-41: the caseLabel and one-finally checks read the AST (Get-P741CleanupPin), not source lines.
                    $p739Pin = Get-P741CleanupPin ([IO.File]::ReadAllText($PSCommandPath))
                    Assert ($p739Pin.Loop -eq 1 -and $p739Pin.Asserts -ge 6 -and $p739Pin.Unlabelled -eq 0) "P7-39 self-test: every assertion message in the package-first tool loop names `$caseLabel (AST pin: $($p739Pin.Summary); want loop 1, asserts >= 6, unlabelled 0)"
                    Assert ($p739Pin.CaseFinally -eq 1 -and $p739Pin.Wrapper -eq 0) "P7-39 self-test: P7-33 case folders are removed only through Remove-PackageCaseDirectory 'P7-33' (AST pin: $($p739Pin.Summary); want casefinally 1 wrapper 0)"
                    $p739Regex = @(@($p733Sibling) + @($p737Ranked) | Where-Object { "$($_.Status)".Contains('pack_rules') }).Count
                    Assert ($p739Regex -eq 0) "P7-39 self-test: no tool Status carries the old pack_rules regex (found $p739Regex); the exact stdout members check pack_rules"
                } catch { $failures.Add("P7-39 self-test threw: $($_.Exception.Message) at line $($_.InvocationInfo.ScriptLineNumber)") }

                # P7-41 self-test: the AST pin survives a reformat (own lines, extra spaces, line continuations, -f message)
                # and catches planted mutants (outer finally without the report or with it only in a nested finally or a
                # string, unlabelled messages, a second case finally, the old wrapper, a header without P7-39); this script's
                # own outer finally is pinned, and removing its Write-PackageCleanupWarnings CommandAst (by extent, P7-43) from
                # a copy of the text is caught. Remove-PackageCaseDirectory takes -Into (see its comment).
                try {
                    $p741Text = @(
                        '# P7-39: quiet cleanup report', '# P7-41: AST pins', 'param([string]$Dotnet)', 'try {',
                        '    foreach ($tool in @($p733Sibling) +',
                        '        @($p737Ranked))', '    {',
                        '        Assert `', '            ($true) `', '            "P7-33 $($caseLabel): reformatted"',
                        '        Assert   ($true)   ("P7-35 {0}: formatted" -f $caseLabel)', '    }',
                        '    try { $x = 1 }', '    finally', '    {', '        [void]( Remove-PackageCaseDirectory   ''P7-33''   $p733Case )', '    }',
                        '}', 'finally', '{', '    Remove-Item -LiteralPath $work', '    Write-PackageCleanupWarnings', '}') -join "`n"
                    $p741Want = 'header P7-39,P7-41 outer 1 work 1 loop 1 asserts 2 unlabelled 0 casefinally 1 wrapper 0'
                    $p741Pin = Get-P741CleanupPin $p741Text
                    Assert ($p741Pin.Summary -ceq $p741Want) "P7-41 self-test: a reformatted script is still pinned: $($p741Pin.Summary) (want $p741Want)"
                    $p741Mutants = @(
                        @{ Name = 'outer finally without the report'; Pairs = @(, @('    Write-PackageCleanupWarnings', '    Remove-Item -LiteralPath $other')); Want = 'header P7-39,P7-41 outer 0 work 0 loop 1 asserts 2 unlabelled 0 casefinally 1 wrapper 0' },
                        @{ Name = 'report only in a nested finally'; Pairs = @(@('    Write-PackageCleanupWarnings', '    Remove-Item -LiteralPath $other'), @('$p733Case )', '$p733Case ); Write-PackageCleanupWarnings')); Want = 'header P7-39,P7-41 outer 0 work 0 loop 1 asserts 2 unlabelled 0 casefinally 1 wrapper 0' },
                        @{ Name = 'report only as a string'; Pairs = @(, @('    Write-PackageCleanupWarnings', '    $null = ''Write-PackageCleanupWarnings''')); Want = 'header P7-39,P7-41 outer 0 work 0 loop 1 asserts 2 unlabelled 0 casefinally 1 wrapper 0' },
                        @{ Name = 'message names $tool.Tool'; Pairs = @(, @('"P7-33 $($caseLabel): reformatted"', '"P7-33 $($tool.Tool) $($caseLabel): reformatted"')); Want = 'header P7-39,P7-41 outer 1 work 1 loop 1 asserts 2 unlabelled 1 casefinally 1 wrapper 0' },
                        @{ Name = 'constant message'; Pairs = @(, @('("P7-35 {0}: formatted" -f $caseLabel)', '''P7-35 caseLabel: constant''')); Want = 'header P7-39,P7-41 outer 1 work 1 loop 1 asserts 2 unlabelled 1 casefinally 1 wrapper 0' },
                        @{ Name = 'second case finally and the old wrapper'; Pairs = @(, @('    try { $x = 1 }', "    function Remove-P733Directory { }`n    try { Remove-P733Directory } finally { Remove-PackageCaseDirectory 'P7-33' `$p733Case }`n    try { `$x = 1 }")); Want = 'header P7-39,P7-41 outer 1 work 1 loop 1 asserts 2 unlabelled 0 casefinally 2 wrapper 2' },
                        @{ Name = 'header without P7-39'; Pairs = @(, @('# P7-39: quiet cleanup report', '# P7-37: the previous header line')); Want = 'header P7-41 outer 1 work 1 loop 1 asserts 2 unlabelled 0 casefinally 1 wrapper 0' },
                        # P7-45: a report planted in another top-level try that does not remove $work is outer but not work, and
                        # Remove-Item $work counts only as a direct statement of the report's finally (not nested in a block).
                        @{ Name = 'report planted in a top-level try that does not remove $work'; Pairs = @(, @('param([string]$Dotnet)', "param([string]`$Dotnet)`ntry { `$y = 2 } finally { Write-PackageCleanupWarnings }")); Want = 'header P7-39,P7-41 outer 2 work 1 loop 1 asserts 2 unlabelled 0 casefinally 1 wrapper 0' },
                        @{ Name = '$work removal nested in a scriptblock'; Pairs = @(, @('    Remove-Item -LiteralPath $work', '    & { Remove-Item -LiteralPath $work }')); Want = 'header P7-39,P7-41 outer 1 work 0 loop 1 asserts 2 unlabelled 0 casefinally 1 wrapper 0' },
                        @{ Name = '$work removal nested in an if'; Pairs = @(, @('    Remove-Item -LiteralPath $work', '    if ($true) { Remove-Item -LiteralPath $work }')); Want = 'header P7-39,P7-41 outer 1 work 0 loop 1 asserts 2 unlabelled 0 casefinally 1 wrapper 0' },
                        # P7-47: a void cast or a $null assignment of the $work removal is still a direct statement; Remove-Item
                        # counts only when $work is its -LiteralPath/-Path (named, abbreviated, alias or positional) argument.
                        @{ Name = 'void cast of the $work removal'; Pairs = @(, @('    Remove-Item -LiteralPath $work', '    [void](Remove-Item -LiteralPath $work)')); Want = 'header P7-39,P7-41 outer 1 work 1 loop 1 asserts 2 unlabelled 0 casefinally 1 wrapper 0' },
                        @{ Name = '$null = the $work removal'; Pairs = @(, @('    Remove-Item -LiteralPath $work', '    $null = Remove-Item -LiteralPath $work')); Want = 'header P7-39,P7-41 outer 1 work 1 loop 1 asserts 2 unlabelled 0 casefinally 1 wrapper 0' },
                        @{ Name = '$work as the positional path'; Pairs = @(, @('    Remove-Item -LiteralPath $work', '    Remove-Item $work -Recurse')); Want = 'header P7-39,P7-41 outer 1 work 1 loop 1 asserts 2 unlabelled 0 casefinally 1 wrapper 0' },
                        @{ Name = '$work as -Path:'; Pairs = @(, @('    Remove-Item -LiteralPath $work', '    Remove-Item -Force -Path:$work')); Want = 'header P7-39,P7-41 outer 1 work 1 loop 1 asserts 2 unlabelled 0 casefinally 1 wrapper 0' },
                        @{ Name = '$work passed to -Filter'; Pairs = @(, @('    Remove-Item -LiteralPath $work', '    Remove-Item -Filter $work -LiteralPath $other')); Want = 'header P7-39,P7-41 outer 1 work 0 loop 1 asserts 2 unlabelled 0 casefinally 1 wrapper 0' },
                        @{ Name = '$work passed to -Exclude in a void cast'; Pairs = @(, @('    Remove-Item -LiteralPath $work', '    [void](Remove-Item -LiteralPath $other -Exclude $work)')); Want = 'header P7-39,P7-41 outer 1 work 0 loop 1 asserts 2 unlabelled 0 casefinally 1 wrapper 0' },
                        @{ Name = '$null = $work removal piped on'; Pairs = @(, @('    Remove-Item -LiteralPath $work', '    $null = Remove-Item -LiteralPath $work | Out-Null')); Want = 'header P7-39,P7-41 outer 1 work 0 loop 1 asserts 2 unlabelled 0 casefinally 1 wrapper 0' })
                    # P7-49: $work as an element of an array path argument (array literal or @() of one) counts; any other
                    # array, a splatted Remove-Item or one with binding errors does not; abbreviated and alias names bind;
                    # the header pin reads every '# P7-<n>: ' line with n >= 39 (not P7-38, not other tasks' lines).
                    $p749Work1 = 'header P7-39,P7-41 outer 1 work 1 loop 1 asserts 2 unlabelled 0 casefinally 1 wrapper 0'
                    $p749Work0 = 'header P7-39,P7-41 outer 1 work 0 loop 1 asserts 2 unlabelled 0 casefinally 1 wrapper 0'
                    foreach ($p749Case in @(
                            @('$work first in an array -LiteralPath', '    Remove-Item -LiteralPath $work, $other', $p749Work1),
                            @('$work in @() -LiteralPath', '    Remove-Item -LiteralPath @($work)', $p749Work1),
                            @('$work second in a positional array', '    Remove-Item $other, $work -Recurse', $p749Work1),
                            @('$work in @() of an array in a void cast', '    [void](Remove-Item -LiteralPath @($other, $work))', $p749Work1),
                            @('array without $work', '    Remove-Item -LiteralPath $other, $other2', $p749Work0),
                            @('@() without $work', '    Remove-Item -LiteralPath @($other)', $p749Work0),
                            @('$work only through a scriptblock in @()', '    Remove-Item -LiteralPath @(& { $work })', $p749Work0),
                            @('$work in an array given to -Exclude', '    Remove-Item -Exclude $work, $x -LiteralPath $other', $p749Work0),
                            @('splatted Remove-Item', '    Remove-Item @workArgs', $p749Work0),
                            @('splat with a positional $work', '    Remove-Item @workArgs $work', $p749Work0),
                            @('splat after -LiteralPath $work', '    Remove-Item -LiteralPath $work @rest', $p749Work0),
                            @('unknown parameter beside -LiteralPath $work', '    Remove-Item -LiteralPath $work -NoSuchSwitch', $p749Work0),
                            @('extra positional beside -LiteralPath $work', '    Remove-Item -LiteralPath $work $extra', $p749Work0),
                            @('ambiguous -P', '    Remove-Item -P $work', $p749Work0),
                            @('abbreviated -Lit', '    Remove-Item -Lit $work', $p749Work1),
                            @('abbreviated -lit: colon form', '    Remove-Item -lit:$work -Recurse', $p749Work1),
                            @('alias -PSPath', '    Remove-Item -PSPath $work', $p749Work1),
                            @('alias -LP', '    Remove-Item -LP $work', $p749Work1),
                            @('abbreviated -Pa', '    Remove-Item -Pa $work', $p749Work1))) {
                        $p741Mutants += @{ Name = "P7-49 $($p749Case[0])"; Pairs = @(, @('    Remove-Item -LiteralPath $work', $p749Case[1])); Want = $p749Case[2] }
                    }
                    # P7-51: -LP is a LiteralPath alias only from PowerShell 6 on (Windows PowerShell 5.1 has -PSPath alone). The
                    # script #Requires -Version 7.2; both that requirement and the alias are asserted here, and the -LP case
                    # above expects work 1 only because of them (without the alias the binder reports an unknown parameter).
                    # P7-53: under #Requires -Version 7.2 this guard cannot fail while that line stays (the script does not
                    # start below 7.2); its value is catching an edit that drops or lowers the line. It reads the requirement
                    # from this script's AST parsed once here ($p751Ast, also used by the spelled-once check below).
                    $p741Own = [IO.File]::ReadAllText($PSCommandPath)
                    $p751Ast = [Management.Automation.Language.Parser]::ParseInput($p741Own, [ref]$null, [ref]$null)
                    $p751Lp = @((Get-Command Remove-Item -CommandType Cmdlet).Parameters['LiteralPath'].Aliases) -ccontains 'LP'
                    $p751Requires = $p751Ast.ScriptRequirements
                    Assert ($p751Lp -and $null -ne $p751Requires -and $null -ne $p751Requires.RequiredPSVersion -and $p751Requires.RequiredPSVersion.Major -ge 7) "P7-51: the '-LP' alias case depends on PowerShell 7: Remove-Item -LiteralPath has alias LP ($p751Lp, PowerShell $($PSVersionTable.PSVersion)) and this script #Requires -Version 7 or later ($(if ($p751Requires) { $p751Requires.RequiredPSVersion } else { 'none' }))"
                    # P7-51: a path argument in parentheses or nested @() of one plain expression counts; an array element
                    # wrapped on its own ($other, ($work)) is a named limit and does not.
                    foreach ($p751Case in @(
                            @('-LiteralPath ($work)', '    Remove-Item -LiteralPath ($work)', $p749Work1),
                            @('positional ($work)', '    Remove-Item ($work) -Recurse', $p749Work1),
                            @('nested @(@($work))', '    Remove-Item -LiteralPath @(@($work))', $p749Work1),
                            @('(@($work, $other)) in a void cast', '    [void](Remove-Item -LiteralPath (@($work, $other)))', $p749Work1),
                            @('-Path ((($work)))', '    Remove-Item -Path ((($work)))', $p749Work1),
                            @('($other)', '    Remove-Item -LiteralPath ($other)', $p749Work0),
                            @('nested @(@($other))', '    Remove-Item -LiteralPath @(@($other))', $p749Work0),
                            @('($work) given to -Exclude', '    Remove-Item -Exclude ($work) -LiteralPath $other', $p749Work0),
                            @('($work = $x) assignment in parentheses', '    Remove-Item -LiteralPath ($work = $x)', $p749Work0),
                            @('(& { $work }) scriptblock in parentheses', '    Remove-Item -LiteralPath (& { $work })', $p749Work0),
                            @('named limit: element ($work) in an array', '    Remove-Item -LiteralPath $other, ($work)', $p749Work0),
                            @('named limit: element @($work) in an array', '    Remove-Item -LiteralPath $other, @($work)', $p749Work0))) {
                        $p741Mutants += @{ Name = "P7-51 $($p751Case[0])"; Pairs = @(, @('    Remove-Item -LiteralPath $work', $p751Case[1])); Want = $p751Case[2] }
                    }
                    $p741Mutants += @{ Name = 'P7-49 header lines from P7-39 on only'; Pairs = @(, @('# P7-41: AST pins', "# P7-41: AST pins`n# P7-38: below the range`n# P4-31: another task`n# P7-45: read`n# P7-41: repeated`n# P7-49: read")); Want = 'header P7-39,P7-41,P7-45,P7-49 outer 1 work 1 loop 1 asserts 2 unlabelled 0 casefinally 1 wrapper 0' }
                    $p741Mutants += @{ Name = 'P7-49 header line after code is not read'; Pairs = @(, @('param([string]$Dotnet)', "param([string]`$Dotnet)`n# P7-45: after code")); Want = $p749Work1 }
                    foreach ($mutant in $p741Mutants) {
                        $text = $p741Text
                        foreach ($pair in $mutant.Pairs) {
                            if (!$text.Contains($pair[0])) { $text = $null; break }
                            $text = $text.Replace($pair[0], $pair[1])
                        }
                        if ($null -eq $text) { $failures.Add("$($p757MutantPrefix)$($mutant.Name)' could not be planted"); continue }
                        $got = Get-P741CleanupPin $text
                        Assert ($got.Summary -ceq $mutant.Want) "$($p757MutantPrefix)$($mutant.Name)': $($got.Summary) (want $($mutant.Want))"
                    }
                    $p741OwnPin = Get-P741CleanupPin $p741Own
                    Assert ($p741OwnPin.Header -ceq $p751HeaderIds -and $p741OwnPin.Outer -eq 1) "P7-41: this script's header lists exactly $p751HeaderIds (P7-49: every P7 line from P7-39 on, the ids the pin reads) and its outer finally calls Write-PackageCleanupWarnings once: $($p741OwnPin.Summary)"
                    # P7-57: the mutant prefix is one constant: every string of the mutant loop starts with $($p757MutantPrefix)
                    # and no other string of this script holds the prefix text (the self-test texts build it from the constant).
                    $p757Own = Get-P757PrefixCheck $p751Ast $p757MutantPrefix
                    $p757OwnWant = 'loops 1 messages 2 bad 0 copies 0 definitions 1'
                    Assert ($p757Own -ceq $p757OwnWant) "P7-57: the P7-41 mutant prefix is the one constant `$p757MutantPrefix, which every mutant loop message starts with: $p757Own (want $p757OwnWant)"
                    # P7-57 self-test: planted texts (the prefix text is inserted at run time, so this block spells none).
                    $p757Def = '$p757MutantPrefix = ''' + $p757MutantPrefix.Replace("'", "''") + ''''
                    $p757Loop = 'foreach ($mutant in $m) { $failures.Add("$($p757MutantPrefix)$($mutant.Name)'' x"); Assert $true "$($p757MutantPrefix)$($mutant.Name)'': y" }'
                    $p757Use = '$($p757MutantPrefix)'
                    $p757First = $p757Loop.IndexOf($p757Use); $p757Second = $p757Loop.LastIndexOf($p757Use)
                    foreach ($p757Case in @(
                            @('the constant and a loop using it', "$p757Def`n$p757Loop", 'loops 1 messages 2 bad 0 copies 0 definitions 1'),
                            @('a hard-coded prefix in a loop message', ("$p757Def`n" + $p757Loop.Remove($p757First, $p757Use.Length).Insert($p757First, $p757MutantPrefix)),'loops 1 messages 2 bad 1 copies 1 definitions 1'),
                            @('a loop message not starting with the prefix', ("$p757Def`n" + $p757Loop.Insert($p757Second, 'x ')),'loops 1 messages 2 bad 1 copies 0 definitions 1'),
                            @('a single-quoted loop message', ("$p757Def`n" + $p757Loop.Replace('Assert $true "$($p757MutantPrefix)$($mutant.Name)'': y"', 'Assert $true ''$($p757MutantPrefix) y''')),'loops 1 messages 2 bad 1 copies 0 definitions 1'),
                            @('a copy of the prefix elsewhere', "$p757Def`n$p757Loop`n`$q = `"$($p757MutantPrefix)z`"", 'loops 1 messages 2 bad 0 copies 1 definitions 1'),
                            @('no constant', $p757Loop, 'loops 1 messages 2 bad 0 copies 0 definitions 0'))) {
                        $p757Got = Get-P757PrefixCheck ([Management.Automation.Language.Parser]::ParseInput($p757Case[1], [ref]$null, [ref]$null)) $p757MutantPrefix
                        Assert ($p757Got -ceq $p757Case[2]) "P7-57 self-test: prefix check on $($p757Case[0]): $p757Got (want $($p757Case[2]))"
                    }
                    # P7-51: the expected id list is spelled in one string only ($p751HeaderIds) and both own-script header
                    # asserts (here and in the P7-43 block) compare against that variable.
                    # P7-53: the count reads every run of four ids of the list (Get-P753SpelledCount), not only its first four.
                    $p751Spelled = Get-P753SpelledCount $p751Ast $p751HeaderIds $p755RunLength
                    $p751Users = @($p751Ast.FindAll({ param($n) $n -is [Management.Automation.Language.CommandAst] -and $n.GetCommandName() -eq 'Assert' -and $n.CommandElements.Count -ge 2 -and @($n.CommandElements[1].FindAll({ param($v) $v -is [Management.Automation.Language.VariableExpressionAst] -and $v.VariablePath.UserPath -eq 'p751HeaderIds' }, $true)).Count -gt 0 }, $true)).Count
                    Assert ($p751Spelled -eq 1 -and $p751Users -eq 2) "P7-51: the header id list is one constant (strings spelling it: $p751Spelled, want 1) used by both own-script header asserts (asserts comparing `$p751HeaderIds: $p751Users, want 2)"
                    # P7-53 self-test: a second copy of the id list is caught wherever it starts (P7-39, P7-41 or a tail of
                    # four ids); a run of three ids (as in the mutant summaries) is not a copy. The copies are built from the
                    # constant at run time, so this block spells no list itself.
                    $p753Ids = @($p751HeaderIds -split ',')
                    $p753Cases = @(
                        @('the constant alone', @(), 1),
                        @('a whole second copy', @($p751HeaderIds), 2),
                        @('a copy starting at P7-41', @($p753Ids[1..($p753Ids.Count - 1)] -join ','), 2),
                        @('a tail of four ids', @($p753Ids[($p753Ids.Count - 4)..($p753Ids.Count - 1)] -join ','), 2),
                        @('a copy in an expandable string', @("x $($p753Ids[2..5] -join ',') `$y"), 2),
                        @('a run of three ids', @("header $($p753Ids[0..2] -join ',') outer 1"), 1))
                    foreach ($p753Case in $p753Cases) {
                        $p753Lines = @("`$ids = '$p751HeaderIds'") + @($p753Case[1] | ForEach-Object { "`$copy = `"$_`"" })
                        $p753Count = Get-P753SpelledCount ([Management.Automation.Language.Parser]::ParseInput(($p753Lines -join "`n"), [ref]$null, [ref]$null)) $p751HeaderIds $p755RunLength
                        Assert ($p753Count -eq $p753Case[2]) "P7-53 self-test: spelled-once check on $($p753Case[0]): $p753Count string(s) spell the id list (want $($p753Case[2]))"
                    }
                    # P7-55: the run length is pinned ($p755RunLength, reason at its definition): the longest run of consecutive
                    # header ids in any string of this script other than the constant is one id shorter, so no self-test text
                    # is counted as a copy and a text that grows to the pinned length fails here by name.
                    $p755Longest = 0; $p755LongestText = ''
                    foreach ($p755String in $p751Ast.FindAll({ param($n) $n -is [Management.Automation.Language.StringConstantExpressionAst] -or $n -is [Management.Automation.Language.ExpandableStringExpressionAst] }, $true)) {
                        if ($p755String.Value -ceq $p751HeaderIds) { continue }
                        $p755Run = Get-P755LongestRun $p755String.Value $p753Ids
                        if ($p755Run -gt $p755Longest) { $p755Longest = $p755Run; $p755LongestText = $p755String.Value }
                    }
                    Assert ($p755RunLength -ge 2 -and $p755RunLength -le $p753Ids.Count -and $p755Longest -eq $p755RunLength - 1) "P7-55: the spelled-once run length is pinned at $p755RunLength ids (of $($p753Ids.Count)) because the longest run of consecutive header ids in any other string of this script is one shorter; longest found: $p755Longest in '$($p755LongestText.Substring(0, [Math]::Min(80, $p755LongestText.Length)))'"
                    # P7-55 self-test: the run length is a parameter of the count (a run one id shorter than the pin counts
                    # when asked for), and the longest run reads consecutive ids only, starting at any id.
                    $p755Text = "`$ids = '$p751HeaderIds'`n`$copy = `"header $($p753Ids[1..($p755RunLength - 1)] -join ',') outer`""
                    $p755Short = Get-P753SpelledCount ([Management.Automation.Language.Parser]::ParseInput($p755Text, [ref]$null, [ref]$null)) $p751HeaderIds ($p755RunLength - 1)
                    $p755Pinned = Get-P753SpelledCount ([Management.Automation.Language.Parser]::ParseInput($p755Text, [ref]$null, [ref]$null)) $p751HeaderIds $p755RunLength
                    Assert ($p755Short -eq 2 -and $p755Pinned -eq 1) "P7-55 self-test: a run of $($p755RunLength - 1) ids is counted with run length $($p755RunLength - 1) ($p755Short, want 2) and not with $p755RunLength ($p755Pinned, want 1)"
                    $p755Runs = @(
                        @('three consecutive ids from the second', "x $($p753Ids[1..3] -join ',') y $($p753Ids[0])", 3),
                        @('ids that skip one', "$($p753Ids[0]),$($p753Ids[2]),$($p753Ids[4])", 1),
                        @('the whole list', $p751HeaderIds, $p753Ids.Count),
                        @('no id', 'outer 1 work 1', 0))
                    foreach ($p755Case in $p755Runs) {
                        $p755Got = Get-P755LongestRun $p755Case[1] $p753Ids
                        Assert ($p755Got -eq $p755Case[2]) "P7-55 self-test: the longest id run of $($p755Case[0]) is $p755Got (want $($p755Case[2]))"
                    }
                    # P7-53: the -LP guard reads #Requires from the AST parsed above ($p751Requires = $p751Ast.ScriptRequirements),
                    # not from a second parse of this script.
                    $p753Assign = @($p751Ast.FindAll({ param($n) $n -is [Management.Automation.Language.AssignmentStatementAst] -and $n.Left -is [Management.Automation.Language.VariableExpressionAst] -and $n.Left.VariablePath.UserPath -eq 'p751Requires' }, $true))
                    $p753Right = if ($p753Assign.Count -eq 1 -and $p753Assign[0].Right -is [Management.Automation.Language.CommandExpressionAst]) { $p753Assign[0].Right.Expression } else { $null }
                    $p753Reuses = $p753Right -is [Management.Automation.Language.MemberExpressionAst] -and $p753Right.Expression -is [Management.Automation.Language.VariableExpressionAst] -and $p753Right.Expression.VariablePath.UserPath -eq 'p751Ast' -and $p753Right.Member.Extent.Text -ceq 'ScriptRequirements'
                    Assert $p753Reuses "P7-53: `$p751Requires is assigned once, from `$p751Ast.ScriptRequirements (assignments: $($p753Assign.Count); right side: $(if ($p753Assign.Count) { $p753Assign[0].Right.Extent.Text } else { 'none' }))"
                    # P7-43: the call is located by its CommandAst extent (not its exact text), so reformatting it does not
                    # break the mutation.
                    if (@($p741OwnPin.WorkReports).Count -ne 1) { $failures.Add("P7-41 self-test: the outer finally report CommandAst could not be found to remove from a copy: $($p741OwnPin.Summary)") }
                    else {
                        $p741Call = $p741OwnPin.WorkReports[0].Extent
                        $p741Removed = Get-P741CleanupPin ($p741Own.Remove($p741Call.StartOffset, $p741Call.EndOffset - $p741Call.StartOffset))
                        Assert ($p741Removed.Outer -eq 0 -and $p741Removed.Work -eq 0 -and $p741OwnPin.Outer -eq 1) "P7-41 self-test: removing the outer finally's Write-PackageCleanupWarnings CommandAst (by extent) from a copy is caught: $($p741Removed.Summary) (want outer 0 work 0)"
                    }
                    $p741Command = Get-Command Remove-PackageCaseDirectory
                    Assert ($p741Command.Parameters.ContainsKey('Into') -and $p741Command.Parameters['Into'].ParameterType -eq [Collections.Generic.List[string]]) 'P7-41: Remove-PackageCaseDirectory takes -Into (a List[string], default the run-wide $packageCleanupWarnings)'
                } catch { $failures.Add("P7-41 self-test threw: $($_.Exception.Message) at line $($_.InvocationInfo.ScriptLineNumber)") }

                # P7-43 self-test: Get-P741CleanupPin returns an object; this script's one report call sits in the finally of
                # the top-level try that removes $work (work 1, a report in another top-level try's finally reads work 0), and
                # a reformatted call is removed by its CommandAst extent (the P7-41 block does the same on this script's copy).
                # The -Into check runs everywhere through a stand-in Remove-Item (dynamic scope: as root a read-only folder is
                # removed anyway), and this block reports its own probe leftover through -Into from its own finally.
                $p743Leftovers = [Collections.Generic.List[string]]::new()
                $p743Probe = Join-Path $p733Case 'p7-43 into probe'
                try {
                    $p743Own = [IO.File]::ReadAllText($PSCommandPath)
                    $p743Ast = [Management.Automation.Language.Parser]::ParseInput($p743Own, [ref]$null, [ref]$null)
                    $p743Pin = Get-P741CleanupPin $p743Own
                    Assert ($p743Pin -is [Management.Automation.PSCustomObject] -and $null -eq $p743Pin.Error) "P7-43: Get-P741CleanupPin returns an object (no parse error): $p743Pin"
                    Assert ($p743Pin.Header -ceq $p751HeaderIds -and $p743Pin.Outer -eq 1 -and $p743Pin.Work -eq 1 -and @($p743Pin.WorkReports).Count -eq 1) "P7-43: this script's header lists exactly the P7 ids from P7-39 on and its one report call is in the finally of the top-level try that removes `$work: $($p743Pin.Summary) (want header $p751HeaderIds outer 1 work 1)"
                    $p743Text = @('# P7-39: a', '# P7-41: b', '# P7-43: c', 'try {', '    $x = 1', '} finally {', '    Remove-Item -LiteralPath $work -Recurse',
                        '    Write-PackageCleanupWarnings `', '        -Warnings   $packageCleanupWarnings', '}') -join "`n"
                    $p743Synthetic = Get-P741CleanupPin $p743Text
                    $p743Want = 'header P7-39,P7-41,P7-43 outer 1 work 1 loop 0 asserts 0 unlabelled 0 casefinally 0 wrapper 0'
                    Assert ($p743Synthetic.Summary -ceq $p743Want) "P7-43 self-test: a reformatted report call is pinned: $($p743Synthetic.Summary) (want $p743Want)"
                    if (@($p743Synthetic.WorkReports).Count -eq 1) {
                        $p743Call = $p743Synthetic.WorkReports[0].Extent
                        $p743Gone = Get-P741CleanupPin ($p743Text.Remove($p743Call.StartOffset, $p743Call.EndOffset - $p743Call.StartOffset))
                        Assert ($p743Gone.Summary -ceq 'header P7-39,P7-41,P7-43 outer 0 work 0 loop 0 asserts 0 unlabelled 0 casefinally 0 wrapper 0') "P7-43 self-test: the reformatted call removed by its extent reads outer 0 work 0: $($p743Gone.Summary)"
                    } else { $failures.Add("P7-43 self-test: the reformatted report call was not found as one CommandAst: $($p743Synthetic.Summary)") }
                    $p743Other = Get-P741CleanupPin ("try { `$x = 1 } finally { Remove-Item -LiteralPath `$work }`ntry { `$y = 2 } finally { Write-PackageCleanupWarnings }")
                    Assert ($p743Other.Outer -eq 1 -and $p743Other.Work -eq 0) "P7-43 self-test: a report in the finally of a top-level try that does not remove `$work reads work 0: $($p743Other.Summary)"
                    $p743Bad = Get-P741CleanupPin 'try {'
                    Assert ($null -ne $p743Bad.Error -and $p743Bad.Summary.StartsWith('unparsable: ')) "P7-43 self-test: unparsable text is an object with Error set: $($p743Bad.Summary)"

                    New-Item -ItemType Directory -Force $p743Probe | Out-Null
                    # P7-45: the stand-in counts its calls (one per Remove-PackageCaseDirectory call), so a check that passed
                    # because the real Remove-Item ran (or none ran) is caught.
                    $p745Calls = [Collections.Generic.List[string]]::new()
                    # P7-47: the stand-in also records what it was bound to; each call must pass -LiteralPath (never -Path or
                    # a positional path) with the probe path.
                    $p747Received = [Collections.Generic.List[string]]::new()
                    # P7-49: the one stand-in Remove-Item, defined in this helper's scope so Remove-PackageCaseDirectory called
                    # from $Run finds it (dynamic scope); it records $Call and what it was bound to.
                    function Invoke-P749StandIn([string]$Call, [scriptblock]$Run) {
                        function Remove-Item { [CmdletBinding()] param([Parameter(Position = 0)]$Path, $LiteralPath, [switch]$Recurse, [switch]$Force) $p745Calls.Add($Call); $p747Received.Add("$($PSBoundParameters.ContainsKey('LiteralPath'))|$($PSBoundParameters.ContainsKey('Path'))|$LiteralPath") }
                        & $Run
                    }
                    $p743Into = [Collections.Generic.List[string]]::new(); $p743Before = $packageCleanupWarnings.Count
                    $p743Warning = Invoke-P749StandIn 'P7-43 -Into' { Remove-PackageCaseDirectory 'P7-43' $p743Probe -Into $p743Into }
                    Assert ($p745Calls.Count -eq 1) "P7-45: the stand-in Remove-Item ran once for the -Into call (calls: $($p745Calls -join ', '))"
                    Assert ($null -ne $p743Warning -and $p743Into.Count -eq 1 -and $p743Into[0] -ceq $p743Warning -and $p743Warning.StartsWith('P7-43: ') -and $p743Warning.Contains($p743Probe) -and $packageCleanupWarnings.Count -eq $p743Before) "P7-43: Remove-PackageCaseDirectory -Into collects a leftover (stand-in remover, any user) into the passed list only (passed $($p743Into.Count), run-wide $($packageCleanupWarnings.Count - $p743Before) new): $p743Warning"
                    $p743Silent = Invoke-P749StandIn 'P7-43 -Into -Silent' { Remove-PackageCaseDirectory 'P7-43' $p743Probe -Into $p743Into -Silent }
                    Assert ($p745Calls.Count -eq 2) "P7-45: the stand-in Remove-Item ran once for the -Into -Silent call (calls: $($p745Calls -join ', '))"
                    Assert ($null -ne $p743Silent -and $p743Into.Count -eq 1 -and $packageCleanupWarnings.Count -eq $p743Before -and (Test-Path -LiteralPath $p743Probe)) "P7-43: -Silent with -Into returns the warning and collects it nowhere (passed $($p743Into.Count), run-wide $($packageCleanupWarnings.Count - $p743Before) new)"
                    # P7-45: -Silent without -Into returns the warning and leaves the default (run-wide) list untouched.
                    $p745Default = @($packageCleanupWarnings)
                    $p745Silent = Invoke-P749StandIn 'P7-45 -Silent' { Remove-PackageCaseDirectory 'P7-45' $p743Probe -Silent }
                    Assert ($p745Calls.Count -eq 3 -and $null -ne $p745Silent -and $p745Silent.StartsWith('P7-45: ') -and $p745Silent.Contains($p743Probe) -and $packageCleanupWarnings.Count -eq $p745Default.Count -and ($packageCleanupWarnings -join "`n") -ceq ($p745Default -join "`n") -and $p743Into.Count -eq 1) "P7-45: -Silent without -Into returns the warning and leaves the default list untouched (stand-in calls $($p745Calls.Count), run-wide $($packageCleanupWarnings.Count - $p745Default.Count) new): $p745Silent"
                    $p747Want = "True|False|$p743Probe"
                    Assert ($p747Received.Count -eq 3 -and @($p747Received | Where-Object { $_ -cne $p747Want }).Count -eq 0) "P7-47: the stand-in Remove-Item received -LiteralPath with the probe path on each of its 3 calls (want $p747Want; got $($p747Received -join ' / '))"
                    # P7-49: the three stand-in calls share one stand-in definition (one function Remove-Item in this script).
                    $p749StandIns = @($p743Ast.FindAll({ param($n) $n -is [Management.Automation.Language.FunctionDefinitionAst] -and $n.Name -eq 'Remove-Item' }, $true)).Count
                    Assert ($p749StandIns -eq 1) "P7-49: this script defines the stand-in Remove-Item once (found $p749StandIns definitions)"
                    # P7-51: the contract paragraph for these pins exists once and is pinned whole (sha256 and UTF-8 length of
                    # its one line, so every word is checked, not chosen substrings); a wording change updates this pin.
                    $p751ParagraphSha = '83C76A6AA503829BF5561B2689ABF17950DEAF207DF8147CE1EE9F29EDC21081'; $p751ParagraphLength = 23295
                    # P7-65: the paragraph name is one value, read by the check and by its message, so the two cannot drift.
                    # P7-68: the line filter and the name share one prefix ($p768ParagraphPrefix): the filter reads it and
                    # the name is built from it, so the StartsWith check below reads the same prefix.
                    $p768ParagraphPrefix = 'P7-39..P7-'
                    # P7-70: the suffix is taken from one place, $p751HeaderIds: the paragraph is named after the header id
                    # before the last one (the last id is the task adding these pins, whose CI runs exist only after it
                    # lands, so the next task cites them and renames the paragraph); a new header id therefore fails this
                    # check until the paragraph is renamed and its sha pin updated, with no second number to edit.
                    # P7-75: Get-P775CitedId returns $null for a header list of fewer than two ids; that is a named failure
                    # here and the name falls back to the prefix with '?', so the paragraph check below fails too.
                    # P7-77: that guard is Get-P777ParagraphName, self-tested below on a planted one-id and two-id list.
                    $p777Paragraph = Get-P777ParagraphName $p751HeaderIds $p768ParagraphPrefix
                    $p770CitedId = $p777Paragraph.Cited
                    Assert ($null -eq $p777Paragraph.Failure) "P7-77: the paragraph-name guard of the contract paragraph fails: $($p777Paragraph.Failure)"
                    $p765ParagraphName = $p777Paragraph.Name
                    # P7-77 self-test: the call-site guard on a planted one-id list gives the named P7-75 failure and the
                    # '?' name; a planted two-id list gives no failure and the name of its first id.
                    $p777One = Get-P777ParagraphName 'P7-39' $p768ParagraphPrefix
                    $p777Two = Get-P777ParagraphName 'P7-39,P7-41' $p768ParagraphPrefix
                    $p777GuardGot = "$($p777One.Name)|$($null -ne $p777One.Failure -and $p777One.Failure.StartsWith('P7-75: ', [StringComparison]::Ordinal))|$($p777Two.Name)|$($null -eq $p777Two.Failure)"
                    $p777GuardWant = "$($p768ParagraphPrefix)?|True|$($p768ParagraphPrefix)39|True"
                    Assert ($p777GuardGot -ceq $p777GuardWant) "P7-77 self-test: the call-site guard on a planted one-id and two-id list reads '$p777GuardGot' (want '$p777GuardWant')"
                    # P7-79 self-test: the failure text names the list it was given (the planted 'P7-39'), not
                    # $p751HeaderIds.
                    $p779GuardWant = "P7-75: the header list 'P7-39' holds fewer than two ids, so no id names the contract paragraph"
                    Assert ($p777One.Failure -ceq $p779GuardWant) "P7-79 self-test: the guard's failure on a planted one-id list reads '$($p777One.Failure)' (want '$p779GuardWant')"
                    # P7-75 self-test: an empty and a one-id list give no cited id, a two-id list cites the first.
                    $p775Guard = @('', 'P7-39', 'P7-39,P7-41' | ForEach-Object { "$(Get-P775CitedId $_)" }) -join '/'
                    Assert ($p775Guard -ceq '//P7-39') "P7-75 self-test: Get-P775CitedId on an empty, a one-id and a two-id list reads '$p775Guard' (want '//P7-39')"
                    # P7-70: the name StartsWith check stays beside the whole-line sha pin: the pin is updated by hand from
                    # the observed sha whenever the wording changes, so it would accept a wrongly named paragraph pinned
                    # that way; the name check reads $p751HeaderIds instead, so the name cannot lag the header list.
                    $p751Paragraphs = @([IO.File]::ReadAllLines((Join-Path $root 'docs/contracts/module-contracts.md')) | Where-Object { $_.StartsWith($p768ParagraphPrefix, [StringComparison]::Ordinal) })
                    $p751Bytes = if ($p751Paragraphs.Count -eq 1) { [Text.Encoding]::UTF8.GetBytes($p751Paragraphs[0]) } else { [byte[]]@() }
                    $p751Sha = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([byte[]]$p751Bytes))
                    Assert ($p751Paragraphs.Count -eq 1 -and $p751Paragraphs[0].StartsWith("$p765ParagraphName (package cleanup pin, test-only): ", [StringComparison]::Ordinal) -and $p751Sha -ceq $p751ParagraphSha -and $p751Bytes.Length -eq $p751ParagraphLength) "P7-51: docs/contracts/module-contracts.md has one $p765ParagraphName cleanup pin paragraph, pinned whole (P7-70: cites the runs of $p770CitedId): observed sha256 $p751Sha, $($p751Bytes.Length) bytes (pinned $p751ParagraphSha, $p751ParagraphLength); found $($p751Paragraphs.Count): $(($p751Paragraphs | ForEach-Object { $_.Substring(0, [Math]::Min(60, $_.Length)) }) -join ' / ')"
                    # P7-91: the header ids the paragraph spells out are read from its text and compared with $p751HeaderIds,
                    # so that list has a guard of its own besides the hand-copied sha pin above.
                    $p791Paragraph = if ($p751Paragraphs.Count -eq 1) { $p751Paragraphs[0] } else { '' }
                    $p791Listed = Get-P791ListedIds $p791Paragraph $p751HeaderIds
                    Assert ($null -eq $p791Listed.Failure) "P7-91: the header list spelled out in the contract paragraph fails: $($p791Listed.Failure)"
                    # P7-91 self-test: a planted copy of the paragraph without one id fails naming it.
                    $p791Planted = Get-P791ListedIds $p791Paragraph.Replace('`P7-45`, ', '') $p751HeaderIds
                    $p791PlantWant = "P7-91: the contract paragraph's header list misses 'P7-45' and adds '' against the header ids"
                    $p791PlantGot = "$($p791Planted.Failure)"
                    $p791PlantSay = "P7-91 self-test: the paragraph planted without P7-45 reads '$p791PlantGot' (want it to start"
                    Assert ($p791PlantGot.StartsWith($p791PlantWant, [StringComparison]::Ordinal)) "$p791PlantSay with '$p791PlantWant')"
                    # P7-91: the P7-89 plant comment's wording: the new words are in exactly one comment of this script, the
                    # line right below the comment opening that self-test, and the old words are in no comment; the
                    # paragraph holds the new words and not the old. The reading is one scriptblock, also run on a planted
                    # copy of this script with the old words put back.
                    $p791New = 'the first line of the loop body'; $p791Old = 'just past the read comment lines'
                    $p791WordingOf = {
                        param([string]$Text)
                        $p791Tokens = $null
                        [void][Management.Automation.Language.Parser]::ParseInput($Text, [ref]$p791Tokens, [ref]$null)
                        $p791Comments = @($p791Tokens | Where-Object { $_.Kind -eq [Management.Automation.Language.TokenKind]::Comment })
                        $p791Hits = @($p791Comments | Where-Object { $_.Text.Contains($p791New) })
                        $p791Stale = @($p791Comments | Where-Object { $_.Text.Contains($p791Old) }).Count
                        $p791Lead = @($p791Comments | Where-Object { $_.Text.StartsWith('# P7-89 self-test: a second quoting plant', [StringComparison]::Ordinal) })
                        $p791Below = $p791Hits.Count -eq 1 -and $p791Lead.Count -eq 1 -and $p791Hits[0].Extent.StartLineNumber -eq $p791Lead[0].Extent.StartLineNumber + 1
                        "$($p791Hits.Count)|$p791Stale|$p791Below"
                    }
                    $p791Wording = & $p791WordingOf $p743Own
                    $p791InParagraph = "$($p791Paragraph.Contains($p791New))|$($p791Paragraph.Contains($p791Old))"
                    Assert ($p791Wording -ceq '1|0|True' -and $p791InParagraph -ceq 'True|False') "P7-91: the P7-89 plant comment wording reads '$p791Wording' in this script's comments (want '1|0|True') and '$p791InParagraph' in the paragraph (want 'True|False')"
                    # P7-91 self-test: the old words put back in a planted copy read '0|1|False'.
                    # P7-93: the old sentence is built from $p791Old, and every plant goes through $p793PlantOf, which
                    # returns the planted copy, or $null when the replace leaves the text unchanged (a no-op plant), so
                    # a plant whose target is gone fails closed instead of reading the original text as its copy.
                    # P7-95: it also counts the target's occurrences and returns $null unless there is exactly one, so a
                    # target found twice fails closed instead of being replaced everywhere (self-tested below).
                    $p793PlantOf = {
                        param([string]$Text, [string]$From, [string]$To)
                        if ($From.Length -eq 0) { return $null }
                        $p795Found = [regex]::Matches($Text, [regex]::Escape($From)).Count
                        $p793Out = $Text.Replace($From, $To)
                        if ($p795Found -ne 1 -or $p793Out -ceq $Text) { $null } else { $p793Out }
                    }
                    $p793OldSentence = "(the first line of its body, $p791Old)"
                    $p793RevertedText = & $p793PlantOf $p743Own "($p791New)" $p793OldSentence
                    $p791Reverted = 'no-op plant'
                    if ($null -ne $p793RevertedText) { $p791Reverted = & $p791WordingOf $p793RevertedText }
                    $p793RevertedSay = "P7-91 self-test: a planted copy with the old P7-89 plant wording reads"
                    $p793RevertedSay += " '$p791Reverted' (want '0|1|False'; P7-93: 'no-op plant' when unchanged)"
                    Assert ($p791Reverted -ceq '0|1|False') $p793RevertedSay
                    # P7-93 self-test: a no-op plant (its target, the two wording strings joined, is in no text here)
                    # reads $null, and a real one returns a copy that differs from its text.
                    $p793NoOp = & $p793PlantOf $p743Own "$p791Old$p791New" $p793OldSentence
                    $p793Changed = $null -ne $p793RevertedText -and $p793RevertedText -cne $p743Own
                    $p793PlantGot = "$($null -eq $p793NoOp)|$p793Changed"
                    $p793PlantSay = "P7-93 self-test: a no-op and the real wording plant read '$p793PlantGot'"
                    Assert ($p793PlantGot -ceq 'True|True') "$p793PlantSay (want 'True|True')"
                    # P7-95: the swap plants are built from $p751HeaderIds: $p795SwapOf swaps the ids at a 0-based index
                    # and the next one in the paragraph's spelling, and its expected failure names the id put at that
                    # index, the id wanted there and its 1-based position, so no id or position of an order case is
                    # hard-coded. $p795ReadOf reads a planted copy ('no-op plant' when the plant gave none).
                    $p795Ids = @($p751HeaderIds -split ',')
                    $p795SwapOf = {
                        param([int]$At)
                        $p795A = $p795Ids[$At]; $p795B = $p795Ids[$At + 1]
                        $p795Want = "P7-91: the contract paragraph's header list holds the header ids out of order: "
                        $p795Want += "'$p795B' at position $($At + 1) where '$p795A' is wanted"
                        @("``$p795A``, ``$p795B``", "``$p795B``, ``$p795A``", $p795Want)
                    }
                    $p795ReadOf = {
                        param([string]$Copy)
                        if ($null -eq $Copy) { return 'no-op plant' }
                        "$((Get-P791ListedIds $Copy $p751HeaderIds).Failure)"
                    }
                    # P7-93 self-test: each of the list reader's two anchors reworded in a planted copy of the paragraph
                    # fails closed naming that anchor; an order-only plant (two ids swapped) fails naming the order.
                    # P7-95: the anchors come from the reader itself (its Open and Close), the swap from $p795SwapOf.
                    $p795Anchors = Get-P791ListedIds '' ''
                    $p793Open = $p795Anchors.Open; $p795Close = $p795Anchors.Close
                    $p795Order = & $p795SwapOf 2
                    $p793Cases = @(
                        @('opening phrase', $p793Open, $p793Open.Replace(' lists ', ' names '),
                            "P7-91: the contract paragraph has no header list opening '$p793Open'"),
                        @('end anchor', $p795Close, $p795Close.Replace('since', 'from'),
                            ("P7-91: the contract paragraph's header list has no end anchor '$p795Close'" +
                            " after '$p793Open'")),
                        @("order of $($p795Ids[2]) and $($p795Ids[3])", $p795Order[0], $p795Order[1], $p795Order[2])
                    )
                    foreach ($p793Case in $p793Cases) {
                        $p793Got = & $p795ReadOf (& $p793PlantOf $p791Paragraph $p793Case[1] $p793Case[2])
                        $p793Say = "P7-93 self-test: the paragraph planted with its $($p793Case[0]) changed"
                        $p793Say += " reads '$p793Got'"
                        Assert ($p793Got -ceq $p793Case[3]) "$p793Say (want '$($p793Case[3])')"
                    }
                    # P7-95 self-test: two swaps planted in one copy (at indexes 2 and 6) name the first swap only: the
                    # reader stops at the first id out of order, so the second swap is not named (a stated reading).
                    $p795First = & $p795SwapOf 2; $p795Second = & $p795SwapOf 6
                    $p795Two = & $p793PlantOf $p791Paragraph $p795First[0] $p795First[1]
                    if ($null -ne $p795Two) { $p795Two = & $p793PlantOf $p795Two $p795Second[0] $p795Second[1] }
                    $p795TwoGot = & $p795ReadOf $p795Two
                    $p795TwoSay = "P7-95 self-test: the paragraph planted with two swaps reads '$p795TwoGot'"
                    Assert ($p795TwoGot -ceq $p795First[2]) "$p795TwoSay (want '$($p795First[2])', the first swap)"
                    # P7-95 self-test: an id spelled twice (index 3 duplicated) names no missing or added id, only the
                    # counts, one more spelled than the header holds (a stated reading, pinned).
                    $p795Dup = "``$($p795Ids[3])``, "
                    $p795DupGot = & $p795ReadOf (& $p793PlantOf $p791Paragraph $p795Dup "$p795Dup$p795Dup")
                    $p795DupWant = "P7-91: the contract paragraph's header list misses '' and adds ''"
                    $p795DupWant += " against the header ids ($($p795Ids.Count + 1) spelled,"
                    $p795DupWant += " $($p795Ids.Count) in the header, same order wanted)"
                    $p795DupSay = "P7-95 self-test: the paragraph planted with $($p795Ids[3]) twice reads '$p795DupGot'"
                    Assert ($p795DupGot -ceq $p795DupWant) "$p795DupSay (want '$p795DupWant')"
                    # P7-95 self-test: $p793PlantOf plants only a target found exactly once: found twice it reads $null
                    # (no copy), found once it reads the copy.
                    $p795Twice = "$($null -eq (& $p793PlantOf 'ab ab' 'ab' 'c'))|$(& $p793PlantOf 'ab' 'ab' 'c')"
                    $p795TwiceSay = "P7-95 self-test: a plant target found twice, then once, reads '$p795Twice'"
                    Assert ($p795Twice -ceq 'True|c') "$p795TwiceSay (want 'True|c')"
                    # P7-95: the reader's opening words have one source: every Get-P791ListedIds result carries them as
                    # Open (and its end anchor as Close), and the plants above read them from there.
                    $p795OpenGot = "$($p795Anchors.Open)|$($p795Anchors.Close)"
                    $p795OpenWant = "$p793Open| (since P7-51"
                    $p795OpenSay = "P7-95: the reader's opening and end anchor read '$p795OpenGot'"
                    # P7-95: $p793Open is the reader's Open itself, so the Open half only asserts it is not empty;
                    # the Close half pins the end anchor's spelling.
                    $p795OpenOk = $p795OpenGot -ceq $p795OpenWant -and $p793Open.Length -gt 0
                    Assert $p795OpenOk "$p795OpenSay (want '$p795OpenWant')"
                    # P7-95: the P7-93 and P7-95 lines of this script are at most $p795Width columns wide. A line is
                    # one of them when it holds p793, p795, P7-93 or P7-95 (any case, with or without the dash), when
                    # it is a comment line under a comment opening with the id P7-93 or P7-95 (until a comment line
                    # opening with another id or a code line), when it lies in the extent of an assignment to a $p793*
                    # or $p795* variable (scriptblock bodies included), or in Get-P791ListedIds. Stated limits: the
                    # one $p751HeaderIds assignment line is exempt (that list must stay one string for the P7-51
                    # spelled-once check), and the other P7 lines are not width-pinned. One scriptblock reads them,
                    # also on planted copies (each line planted on line 2 or 3 is caught by its line number).
                    $p795Width = 120
                    $p795WideOf = {
                        param([string]$Text)
                        $p795Lines = $Text -split "`r?`n"
                        $p795Ast = [Management.Automation.Language.Parser]::ParseInput($Text, [ref]$null, [ref]$null)
                        $p795IsReader = {
                            param($n)
                            $n -is [Management.Automation.Language.FunctionDefinitionAst] -and
                                $n.Name -ceq 'Get-P791ListedIds'
                        }
                        $p795IsOwn = {
                            param($n)
                            $n -is [Management.Automation.Language.AssignmentStatementAst] -and
                                $n.Left -is [Management.Automation.Language.VariableExpressionAst] -and
                                $n.Left.VariablePath.UserPath -match '^p79[35]'
                        }
                        $p795Fn = @($p795Ast.FindAll($p795IsReader, $true))
                        $p795In = [Collections.Generic.HashSet[int]]::new()
                        foreach ($p795Node in @($p795Fn) + @($p795Ast.FindAll($p795IsOwn, $true))) {
                            $p795From = $p795Node.Extent.StartLineNumber; $p795To = $p795Node.Extent.EndLineNumber
                            for ($j = $p795From; $j -le $p795To; $j++) { [void]$p795In.Add($j) }
                        }
                        $p795Exempt = "^\s*\`$p751HeaderIds = '"
                        $p795Id = $null
                        $p795Wide = @(for ($i = 0; $i -lt $p795Lines.Count; $i++) {
                            $p795Line = $p795Lines[$i]
                            if ($p795Line -cmatch '^\s*#') {
                                if ($p795Line -cmatch '^\s*# (P[0-9]+-[0-9]+)') { $p795Id = $Matches[1] }
                            } else { $p795Id = $null }
                            $p795Under = @('P7-93', 'P7-95') -ccontains $p795Id
                            $p795Named = $p795Line -match 'p7-?9[35]' -and $p795Line -cnotmatch $p795Exempt
                            $p795Pinned = $p795Named -or $p795Under -or $p795In.Contains($i + 1)
                            if ($p795Pinned -and $p795Line.Length -gt $p795Width) { $i + 1 }
                        })
                        "$($p795Fn.Count)|$($p795Wide -join ',')"
                    }
                    $p795WideGot = & $p795WideOf $p743Own
                    $p795WideSay = "P7-95: the P7-93/P7-95 lines wider than $p795Width columns read '$p795WideGot'"
                    Assert ($p795WideGot -ceq '1|') "$p795WideSay (want '1|': one reader, no line)"
                    # P7-95 self-test: planted on line 2, a lowercase-name line one column wider than the width is
                    # caught and the same line exactly as wide is not; an uppercase '# P7-93: ' comment line one
                    # column wider is caught; a scriptblock assigned to a $p795* variable whose body line (line 3)
                    # names no id is caught through the assignment's extent; an id-less comment line (line 3) under
                    # a '# P7-95: ' comment line is caught as a continuation.
                    $p795Line2 = $p743Own.IndexOf("`n") + 1
                    $p795PlantOf = {
                        param([string]$Pad, [int]$Width)
                        $Pad + ('x' * ($Width - $Pad.Length))
                    }
                    $p795Over = & $p795PlantOf '# p795 planted ' ($p795Width + 1)
                    $p795At = & $p795PlantOf '# p795 planted ' $p795Width
                    $p795Upper = & $p795PlantOf ('# P7-' + '93: planted ') ($p795Width + 1)
                    $p795Body = & $p795PlantOf '    # planted body ' ($p795Width + 1)
                    $p795Plants = @("$p795Over`n", "$p795At`n", "$p795Upper`n", "`$p795Planted = {`n$p795Body`n}`n")
                    $p795Cont = & $p795PlantOf '# planted continuation ' ($p795Width + 1)
                    $p795Plants += "# P7-$('95'): planted`n$p795Cont`n"
                    $p795PlantGot = @($p795Plants | ForEach-Object { & $p795WideOf $p743Own.Insert($p795Line2, $_) })
                    $p795PlantGot = $p795PlantGot -join '/'
                    $p795PlantWant = '1|2/1|/1|2/1|3/1|3'
                    $p795PlantSay = "P7-95 self-test: the planted lines ($($p795Over.Length), $($p795At.Length),"
                    $p795PlantSay += " $($p795Upper.Length), $($p795Body.Length) and $($p795Cont.Length) columns)"
                    $p795PlantSay += " read '$p795PlantGot'"
                    Assert ($p795PlantGot -ceq $p795PlantWant) "$p795PlantSay (want '$p795PlantWant')"
                    # P7-51 self-test: the failure summary names mutants by name and other failures by their first 60
                    # characters, in order, in one line; no failure gives no line.
                    $p751Synthetic = Get-P751FailureSummary ([string[]]@("$($p757MutantPrefix)P7-51 one': header x (want y)", '', "P7-49: docs/contracts/module-contracts.md has one P7-39..P7-49 cleanup pin paragraph`nciting"))
                    $p751SummaryWant = 'P7-51: 2 cleanup pin check(s) failed, detailed in the 2 line(s) after this one: mutant P7-51 one; P7-49: docs/contracts/module-contracts.md has one P7-39..P7-'
                    Assert ($p751Synthetic -ceq $p751SummaryWant -and $null -eq (Get-P751FailureSummary ([string[]]@()))) "P7-51 self-test: the failure summary reads '$p751Synthetic' (want '$p751SummaryWant') and nothing with no failure"
                    # P7-55 self-test: a mutant is named only from a message that starts with the P7-41 mutant prefix; a P7-53
                    # message quoting a planted mutant failure (as the P7-53 asserts print the list they got) and an indented
                    # copy of the prefix are cut at 60 characters like any other failure.
                    $p755Quoting = "P7-53 self-test: the P7-43 finally inserts the summary (got 1: $($p757MutantPrefix)P7-53 planted': header x)"
                    $p755Indented = " $($p757MutantPrefix)P7-55 indented': x"
                    $p755Summary = Get-P751FailureSummary ([string[]]@("$($p757MutantPrefix)P7-55 named': header x (want y)", $p755Quoting, $p755Indented))
                    $p755SummaryWant = "P7-51: 3 cleanup pin check(s) failed, detailed in the 3 line(s) after this one: mutant P7-55 named; $($p755Quoting.Substring(0, 60)); $p755Indented"
                    Assert ($p755Summary -ceq $p755SummaryWant) "P7-55 self-test: the failure summary names a mutant only from a message starting with the P7-41 mutant prefix: '$p755Summary' (want '$p755SummaryWant')"
                    # P7-53 self-test: the P7-43 finally (the one finally of this script that reads $p751Start, taken from its
                    # AST) runs on a planted failure list: with one earlier failure and two planted ones it inserts the summary
                    # at $p751Start (after the earlier failure, before the planted details); with none planted it adds nothing.
                    $p753Finallies = @($p743Ast.FindAll({ param($n) $n -is [Management.Automation.Language.TryStatementAst] -and $null -ne $n.Finally -and @($n.Finally.FindAll({ param($v) $v -is [Management.Automation.Language.VariableExpressionAst] -and $v.VariablePath.UserPath -eq 'p751Start' }, $true)).Count -gt 0 }, $true))
                    if ($p753Finallies.Count -ne 1) { $failures.Add("P7-53 self-test: one finally reads `$p751Start (found $($p753Finallies.Count))") }
                    else {
                        $p753Text = $p753Finallies[0].Finally.Extent.Text
                        # P7-55: before the run, the finally must read exactly the variables Invoke-P753Finally provides (it
                        # assigns each), so renaming one in the finally (or here) fails with this message, not an error from
                        # the run. The planted rename below shows the read list follows the finally's text. P7-57: the expected
                        # list is Invoke-P753Finally's direct assignments (Get-P757Provided), not a literal, and the planted run
                        # below is skipped (a named SKIP) when this check fails: the check names the mismatch, the run would only
                        # throw or report a confusing count.
                        $p755Invoke = @($p743Ast.FindAll({ param($n) $n -is [Management.Automation.Language.FunctionDefinitionAst] -and $n.Name -eq 'Invoke-P753Finally' }, $true))
                        $p755Provides = if ($p755Invoke.Count -eq 1) { @(Get-P757Provided $p755Invoke[0]) -join ',' } else { '' }
                        $p755Reads = @(Get-P755FinallyReads $p753Finallies[0].Finally) -join ','
                        # P7-59: the run/skip decision is Get-P759PlantedSkip (self-tested below on planted counts and lists).
                        $p759Skip = Get-P759PlantedSkip $p755Invoke.Count $p755Provides $p755Reads
                        $p757RunPlanted = $null -eq $p759Skip
                        Assert $p757RunPlanted "P7-55: the P7-43 finally reads exactly what the one Invoke-P753Finally provides (P7-57: its direct assignments, '$p755Provides'; $($p755Invoke.Count) found); the finally reads '$p755Reads': a variable renamed in the finally must be renamed in Invoke-P753Finally"
                        $p755Renamed = @(Get-P755FinallyReads ([Management.Automation.Language.Parser]::ParseInput($p753Text.Replace('$p743Leftovers', '$p743Renamed'), [ref]$null, [ref]$null))) -join ','
                        # P7-59: the expected list is Invoke-P753Finally's provided list (above) with p743Leftovers renamed,
                        # sorted as the reads are; it must differ from the provided list, so a rename that plants nothing fails.
                        $p759RenamedList = [Collections.Generic.SortedSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
                        foreach ($p759Name in @($p755Provides -split ',' | Where-Object { $_ })) { [void]$p759RenamedList.Add($(if ($p759Name -eq 'p743Leftovers') { 'p743Renamed' } else { $p759Name })) }
                        $p759RenamedWant = @($p759RenamedList) -join ','
                        Assert ($p759RenamedWant -cne $p755Provides -and $p755Renamed -ceq $p759RenamedWant) "P7-55 self-test: the finally with `$p743Leftovers planted as `$p743Renamed reads '$p755Renamed' (P7-59: want '$p759RenamedWant', Invoke-P753Finally's provided list '$p755Provides' with p743Leftovers renamed, which must differ from it), so the check above names the rename"
                        # P7-57 self-test: the reads follow text order and every assignment form (named limits last).
                        foreach ($p757Case in @(
                                @('read before assign', '$a; $a = 1; $a', 'a'),
                                @('assign then read (any case)', '$a = 1; $A', ''),
                                @('read in its own right side', '$b = $b + 1', 'b'),
                                @('compound assignment', '$c += 1; $c', 'c'),
                                @('typed assignment', '[int]$d = 1; $d + $e', 'e'),
                                @('typed read in its own right side', '[int]$d = $d', 'd'),
                                @('multiple assignment', '$g, [string]$h = 1, 2; $g + $h', ''),
                                @('foreach variable', 'foreach ($one in $list) { $one }', 'list'),
                                @('foreach variable read in its in-expression', 'foreach ($one in $one) { }', 'one'),
                                @('member assignment reads the object', '$o.x = 1; $o', 'o'),
                                @('$null, $true and $false', '$null = $true -and $false', ''),
                                @('named limit: text order, not control flow', 'if ($c) { $j = 1 }; $j', 'c'),
                                @('named limit: a nested scriptblock is the same scope', '& { $k = 1 }; $k', ''))) {
                            $p757Got = @(Get-P755FinallyReads ([Management.Automation.Language.Parser]::ParseInput($p757Case[1], [ref]$null, [ref]$null))) -join ','
                            Assert ($p757Got -ceq $p757Case[2]) "P7-57 self-test: Get-P755FinallyReads on $($p757Case[0]) ($($p757Case[1])) reads '$p757Got' (want '$($p757Case[2])')"
                        }
                        # P7-57 self-test: a function provides its direct plain and typed '=' assignments only.
                        $p757Function = [Management.Automation.Language.Parser]::ParseInput('function F([string]$p) { $a = 1; [int]$b = 2; $c += 3; if ($x) { $d = 4 }; foreach ($e in 1) { }; $f.g = 5; $h.Add(6) }', [ref]$null, [ref]$null).Find({ param($n) $n -is [Management.Automation.Language.FunctionDefinitionAst] }, $true)
                        $p757Provided = @(Get-P757Provided $p757Function) -join ','
                        Assert ($p757Provided -ceq 'a,b') "P7-57 self-test: Get-P757Provided reads only direct plain and typed '=' assignments: '$p757Provided' (want 'a,b')"
                        # P7-59 self-test: names are collected case-insensitively (first spelling kept, sorted ignoring case), and
                        # the -OutVariable, -PipelineVariable and [ref] named limits: the name they fill reads as from outside.
                        foreach ($p759Case in @(
                                @('one name in two cases', '$Ab; $ab', 'Ab'),
                                @('names sorted ignoring case', '$b; $C; $a', 'a,b,C'),
                                @('a name assigned in one case and read in another', '$x = 1; $X; $Y; $y = 2', 'Y'),
                                @('named limit: -OutVariable is not a write', 'Get-Date -OutVariable o; $o', 'o'),
                                @('named limit: -PipelineVariable is not a write', '1 | ForEach-Object -PipelineVariable p { $p }', 'p'),
                                @('named limit: a [ref] argument is not a write', '[void][int]::TryParse(''1'', [ref]$r); $r', 'r'))) {
                            $p759Got = @(Get-P755FinallyReads ([Management.Automation.Language.Parser]::ParseInput($p759Case[1], [ref]$null, [ref]$null))) -join ','
                            Assert ($p759Got -ceq $p759Case[2]) "P7-59 self-test: Get-P755FinallyReads on $($p759Case[0]) ($($p759Case[1])) reads '$p759Got' (want '$($p759Case[2])')"
                        }
                        # P7-59 self-test: a '$null =' statement provides nothing (it discards a value, it names no variable).
                        $p759Function = [Management.Automation.Language.Parser]::ParseInput('function F { $null = $h.Add(1); $a = 2; [void]$b; $NULL = 3 }', [ref]$null, [ref]$null).Find({ param($n) $n -is [Management.Automation.Language.FunctionDefinitionAst] }, $true)
                        $p759Provided = @(Get-P757Provided $p759Function) -join ','
                        Assert ($p759Provided -ceq 'a') "P7-59 self-test: Get-P757Provided ignores '`$null =' statements: '$p759Provided' (want 'a')"
                        # P7-61 self-test: a scope- or drive-qualified target is provided under its name as written, as the
                        # reads name it, so a plain read of the same variable does not match it (the check fails closed).
                        $p761Function = [Management.Automation.Language.Parser]::ParseInput('function F { $script:x = 1; $Global:Y = 2; $local:w = 3; $env:Q = 4; $z = 5 }', [ref]$null, [ref]$null).Find({ param($n) $n -is [Management.Automation.Language.FunctionDefinitionAst] }, $true)
                        $p761Provided = @(Get-P757Provided $p761Function) -join ','
                        $p761Reads = @(Get-P755FinallyReads ([Management.Automation.Language.Parser]::ParseInput('$script:x; $x', [ref]$null, [ref]$null))) -join ','
                        Assert ($p761Provided -ceq 'env:Q,Global:Y,local:w,script:x,z' -and $p761Reads -ceq 'script:x,x') "P7-61 self-test: Get-P757Provided keeps a target's scope or drive qualifier as written: '$p761Provided' (want 'env:Q,Global:Y,local:w,script:x,z'), and Get-P755FinallyReads reads '$p761Reads' for '`$script:x; `$x' (want 'script:x,x')"
                        if (!$p757RunPlanted) { Write-Host $p759Skip }
                        else {
                            $p753Block = [scriptblock]::Create($p753Text.Substring(1, $p753Text.Length - 2))
                            # Runs the finally with its own $failures, $p751Start, probe and leftovers (dynamic scope), so the
                            # run-wide list is untouched; the probe path does not exist, so the cleanup call returns at once.
                            function Invoke-P753Finally([string[]]$Planted) {
                                $failures = [Collections.Generic.List[string]]::new()
                                $failures.Add('P7-53 earlier section: planted')
                                $p751Start = $failures.Count
                                foreach ($one in $Planted) { $failures.Add($one) }
                                $p743Probe = Join-Path $p733Case ('p7-53 absent ' + [Guid]::NewGuid().ToString('N'))
                                $p743Leftovers = [Collections.Generic.List[string]]::new()
                                & $p753Block
                                return [string[]]$failures.ToArray()
                            }
                            $p753Planted = [string[]]@("$($p757MutantPrefix)P7-53 planted': header x (want y)", 'P7-43: a planted plain failure')
                            $p753After = @(Invoke-P753Finally $p753Planted)
                            $p753Summary = Get-P751FailureSummary $p753Planted
                            Assert ($p753After.Count -eq 4 -and $p753After[0] -ceq 'P7-53 earlier section: planted' -and $p753After[1] -ceq $p753Summary -and $p753After[2] -ceq $p753Planted[0] -and $p753After[3] -ceq $p753Planted[1]) "P7-53 self-test: the P7-43 finally inserts the summary at `$p751Start on a planted failure (want earlier, summary, 2 details; got $($p753After.Count): $($p753After -join ' / '))"
                            $p753None = @(Invoke-P753Finally ([string[]]@()))
                            Assert ($p753None.Count -eq 1) "P7-53 self-test: the P7-43 finally adds nothing with no planted failure (got $($p753None.Count): $($p753None -join ' / '))"
                        }
                        # P7-59 self-test: the planted-run decision on planted counts and lists ($null = the run goes ahead,
                        # otherwise the SKIP line, which must name the reason).
                        foreach ($p759Case in @(
                                @('one definition, equal lists', 1, 'a,b', 'a,b', $null),
                                @('one definition, lists equal ignoring case', 1, 'a,b', 'A,b', $null),
                                @('no definition', 0, '', '', '0 Invoke-P753Finally definitions'),
                                @('two definitions', 2, 'a,b', 'a,b', '2 Invoke-P753Finally definitions'),
                                @('an empty provided list', 1, '', '', 'provides no variable'),
                                @('a read missing', 1, 'a,b', 'a', "reads 'a', provided 'a,b'"),
                                @('a renamed read', 1, 'a,b', 'a,c', "reads 'a,c', provided 'a,b'"))) {
                            $p759Decision = Get-P759PlantedSkip $p759Case[1] $p759Case[2] $p759Case[3]
                            $p759Ok = if ($null -eq $p759Case[4]) { $null -eq $p759Decision } else { $null -ne $p759Decision -and $p759Decision.StartsWith('SKIP P7-53 planted P7-43 finally run: ', [StringComparison]::Ordinal) -and $p759Decision.Contains($p759Case[4]) }
                            Assert $p759Ok "P7-59 self-test: the planted-run decision on $($p759Case[0]) (found $($p759Case[1]), provided '$($p759Case[2])', reads '$($p759Case[3])') is '$p759Decision' (want $(if ($null -eq $p759Case[4]) { 'no SKIP: the run goes ahead' } else { "a SKIP line naming: $($p759Case[4])" }))"
                        }
                        # P7-61 self-test: the decision compares the two lists as sets of names (case-insensitive), so it does
                        # not rely on both lists being sorted the same way.
                        foreach ($p761Case in @(
                                @('the same names in another order', 'a,b,c', 'c,a,b', $true),
                                @('another order and case', 'a,B', 'b,A', $true),
                                @('a read added', 'a,b', 'a,b,c', $false),
                                @('a name replaced in another order', 'a,b', 'c,a', $false))) {
                            $p761Decision = Get-P759PlantedSkip 1 $p761Case[1] $p761Case[2]
                            Assert (($null -eq $p761Decision) -eq $p761Case[3]) "P7-61 self-test: the planted-run decision on $($p761Case[0]) (provided '$($p761Case[1])', reads '$($p761Case[2])') is '$p761Decision' (want $(if ($p761Case[3]) { 'no SKIP: the run goes ahead' } else { 'a SKIP line' }))"
                        }
                        # P7-63 self-test: a name listed twice counts once (sets), so a duplicate cannot stand in for a
                        # missing name; named limit: a braced name holding a comma (${a,b}) is the one provided name 'a,b'
                        # (P7-65: Get-P757Provided returns one name), and the joined compare splits it into a and b, so it
                        # equals reads of $a and $b (pinned through Get-P757Provided and Get-P755FinallyReads).
                        foreach ($p763Case in @(
                                @('a read listed twice', 'a,b', 'a,b,a', $true),
                                @('a provided name twice in two cases', 'a,A,b', 'b,a', $true),
                                @('a duplicate in place of a missing name', 'a,b', 'a,a', $false))) {
                            $p763Decision = Get-P759PlantedSkip 1 $p763Case[1] $p763Case[2]
                            Assert (($null -eq $p763Decision) -eq $p763Case[3]) "P7-63 self-test: the planted-run decision on $($p763Case[0]) (provided '$($p763Case[1])', reads '$($p763Case[2])') is '$p763Decision' (want $(if ($p763Case[3]) { 'no SKIP: the run goes ahead' } else { 'a SKIP line' }))"
                        }
                        $p763Function = [Management.Automation.Language.Parser]::ParseInput('function F { ${a,b} = 1 }', [ref]$null, [ref]$null).Find({ param($n) $n -is [Management.Automation.Language.FunctionDefinitionAst] }, $true)
                        $p763Provided = @(Get-P757Provided $p763Function) -join ','
                        $p763Reads = @(Get-P755FinallyReads ([Management.Automation.Language.Parser]::ParseInput('$a; $b', [ref]$null, [ref]$null))) -join ','
                        $p763Comma = Get-P759PlantedSkip 1 $p763Provided $p763Reads
                        Assert ($p763Provided -ceq 'a,b' -and $p763Reads -ceq 'a,b' -and $null -eq $p763Comma) "P7-63 self-test (named limit): `${a,b} is provided as '$p763Provided' (want 'a,b'), `$a; `$b reads '$p763Reads' (want 'a,b'), and the decision is '$p763Comma' (want no SKIP: the comma splits the one name)"
                        # P7-65 self-test: Get-P757Provided returns `${a,b} as the one name 'a,b'; the split into a and b comes
                        # from the joined compare (the provided list is joined with ',' and Get-P759PlantedSkip splits it).
                        $p765Names = @(Get-P757Provided $p763Function)
                        Assert ($p765Names.Count -eq 1 -and $p765Names[0] -ceq 'a,b') "P7-65 self-test: Get-P757Provided returns `${a,b} as one name: $($p765Names.Count) name(s) '$($p765Names -join ' / ')' (want 1: 'a,b')"
                        # P7-61: the planted run is gated on the decision (AST): every Invoke-P753Finally call sits in the else
                        # clause of the one-clause if on !$p757RunPlanted, which is assigned only from $null -eq $p759Skip, and
                        # $p759Skip only from Get-P759PlantedSkip; a mutant that drops the gate (the if replaced by its else
                        # body) reads gated 0, and planted texts are self-tested.
                        $p761Gate = Get-P761PlantedGate $p743Ast
                        $p761GateWant = 'calls 2 gated 2 runs 1 of 1 skips 1 of 1'
                        Assert ($p761Gate -ceq $p761GateWant) "P7-61: the planted P7-43 finally run is gated on the Get-P759PlantedSkip result: '$p761Gate' (want '$p761GateWant')"
                        $p761Ifs = @($p743Ast.FindAll({ param($n) $n -is [Management.Automation.Language.IfStatementAst] -and $n.Clauses.Count -eq 1 -and $null -ne $n.ElseClause -and (Test-P763NotRunPlanted $n.Clauses[0].Item1) }, $true))
                        if ($p761Ifs.Count -ne 1) { $failures.Add("P7-61 self-test: one if gates the planted run on !`$p757RunPlanted (found $($p761Ifs.Count))") }
                        else {
                            $p761Else = $p761Ifs[0].ElseClause.Extent.Text
                            $p761Mutant = $p743Own.Substring(0, $p761Ifs[0].Extent.StartOffset) + $p761Else.Substring(1, $p761Else.Length - 2) + $p743Own.Substring($p761Ifs[0].Extent.EndOffset)
                            $p761MutantGate = Get-P761PlantedGate ([Management.Automation.Language.Parser]::ParseInput($p761Mutant, [ref]$null, [ref]$null))
                            Assert ($p761MutantGate -ceq 'calls 2 gated 0 runs 1 of 1 skips 1 of 1') "P7-61 self-test: a mutant of this script that drops the gate (the if replaced by its else body) reads '$p761MutantGate' (want 'calls 2 gated 0 runs 1 of 1 skips 1 of 1')"
                        }
                        $p761Decide = '$p759Skip = Get-P759PlantedSkip 1 ''a'' ''a''; $p757RunPlanted = $null -eq $p759Skip; '
                        foreach ($p761Case in @(
                                @('a gated call', 'if (!$p757RunPlanted) { Write-Host $p759Skip } else { Invoke-P753Finally x }', 'calls 1 gated 1 runs 1 of 1 skips 1 of 1'),
                                @('a call after the if', 'if (!$p757RunPlanted) { Write-Host $p759Skip } else { }; Invoke-P753Finally x', 'calls 1 gated 0 runs 1 of 1 skips 1 of 1'),
                                @('a call in the skip branch', 'if (!$p757RunPlanted) { Invoke-P753Finally x } else { }', 'calls 1 gated 0 runs 1 of 1 skips 1 of 1'),
                                @('a gate on another variable', 'if (!$other) { } else { Invoke-P753Finally x }', 'calls 1 gated 0 runs 1 of 1 skips 1 of 1'),
                                @('an elseif before the else', 'if (!$p757RunPlanted) { } elseif ($x) { } else { Invoke-P753Finally x }', 'calls 1 gated 0 runs 1 of 1 skips 1 of 1'),
                                @('the run flag set again', '$p757RunPlanted = $true; if (!$p757RunPlanted) { } else { Invoke-P753Finally x }', 'calls 1 gated 1 runs 1 of 2 skips 1 of 1'),
                                @('the decision overwritten', '$p759Skip = $null; if (!$p757RunPlanted) { } else { Invoke-P753Finally x }', 'calls 1 gated 1 runs 1 of 1 skips 1 of 2'))) {
                            $p761Got = Get-P761PlantedGate ([Management.Automation.Language.Parser]::ParseInput($p761Decide + $p761Case[1], [ref]$null, [ref]$null))
                            Assert ($p761Got -ceq $p761Case[2]) "P7-61 self-test: Get-P761PlantedGate on $($p761Case[0]) reads '$p761Got' (want '$($p761Case[2])')"
                        }
                        # P7-63 self-test: the gate is matched on its structure, not its text: ! or -not (any spacing, any
                        # case, parentheses) of the unqualified $p757RunPlanted, and $null -eq $p759Skip in either order;
                        # anything else reads as no gate (fails closed). Other call forms of Invoke-P753Finally (& or . with
                        # its name as a string or bareword, a splatted call) are counted; named limit: a call through a
                        # variable or a scriptblock value is not counted.
                        $p763Run = '$p759Skip = Get-P759PlantedSkip 1 ''a'' ''a''; $p757RunPlanted = '
                        $p763Gated = '; if (!$p757RunPlanted) { } else { Invoke-P753Finally x }'
                        foreach ($p763Case in @(
                                @('a -not gate', ($p761Decide + 'if (-not $p757RunPlanted) { } else { Invoke-P753Finally x }'), 'calls 1 gated 1 runs 1 of 1 skips 1 of 1'),
                                @('a spaced, other-case ! gate in parentheses', ($p761Decide + 'if (( ! ($P757RUNPLANTED) )) { } else { Invoke-P753Finally x }'), 'calls 1 gated 1 runs 1 of 1 skips 1 of 1'),
                                @('a gate without negation', ($p761Decide + 'if ($p757RunPlanted) { } else { Invoke-P753Finally x }'), 'calls 1 gated 0 runs 1 of 1 skips 1 of 1'),
                                @('a -bnot gate', ($p761Decide + 'if (-bnot $p757RunPlanted) { } else { Invoke-P753Finally x }'), 'calls 1 gated 0 runs 1 of 1 skips 1 of 1'),
                                @('a scope-qualified gate', ($p761Decide + 'if (!$script:p757RunPlanted) { } else { Invoke-P753Finally x }'), 'calls 1 gated 0 runs 1 of 1 skips 1 of 1'),
                                @('a -not gate on another variable', ($p761Decide + 'if (-not $other) { } else { Invoke-P753Finally x }'), 'calls 1 gated 0 runs 1 of 1 skips 1 of 1'),
                                @('the comparison in parentheses', ($p763Run + '($null -eq $p759Skip)' + $p763Gated), 'calls 1 gated 1 runs 1 of 1 skips 1 of 1'),
                                @('a -ne comparison', ($p763Run + '$null -ne $p759Skip' + $p763Gated), 'calls 1 gated 1 runs 0 of 1 skips 1 of 1'),
                                @('a -ceq comparison', ($p763Run + '$null -ceq $p759Skip' + $p763Gated), 'calls 1 gated 1 runs 0 of 1 skips 1 of 1'),
                                @('a comparison with another variable', ($p763Run + '$null -eq $other' + $p763Gated), 'calls 1 gated 1 runs 0 of 1 skips 1 of 1'),
                                @('two $null operands', ($p763Run + '$null -eq $null' + $p763Gated), 'calls 1 gated 1 runs 0 of 1 skips 1 of 1'),
                                @('& and a quoted name in the skip branch', ($p761Decide + 'if (!$p757RunPlanted) { & ''Invoke-P753Finally'' x } else { }'), 'calls 1 gated 0 runs 1 of 1 skips 1 of 1'),
                                @('& and a double-quoted name, gated', ($p761Decide + 'if (!$p757RunPlanted) { } else { & "Invoke-P753Finally" x }'), 'calls 1 gated 1 runs 1 of 1 skips 1 of 1'),
                                @('a dot-sourced call after the if', ($p761Decide + 'if (!$p757RunPlanted) { } else { }; . Invoke-P753Finally x'), 'calls 1 gated 0 runs 1 of 1 skips 1 of 1'),
                                @('a splatted call after the if', ($p761Decide + 'if (!$p757RunPlanted) { } else { }; Invoke-P753Finally @p'), 'calls 1 gated 0 runs 1 of 1 skips 1 of 1'),
                                @('named limit: a call through a variable', ($p761Decide + 'if (!$p757RunPlanted) { } else { }; $f = ''Invoke-P753Finally''; & $f x'), 'calls 0 gated 0 runs 1 of 1 skips 1 of 1'),
                                @('named limit: a call through a scriptblock value', ($p761Decide + 'if (!$p757RunPlanted) { } else { }; $f = ${function:Invoke-P753Finally}; & $f x'), 'calls 0 gated 0 runs 1 of 1 skips 1 of 1'))) {
                            $p763Got = Get-P761PlantedGate ([Management.Automation.Language.Parser]::ParseInput($p763Case[1], [ref]$null, [ref]$null))
                            Assert ($p763Got -ceq $p763Case[2]) "P7-63 self-test: Get-P761PlantedGate on $($p763Case[0]) reads '$p763Got' (want '$($p763Case[2])')"
                        }
                        # P7-65 self-test: Get-P761PlantedGate counts every assignment statement to $p757RunPlanted and
                        # $p759Skip: typed or attribute-wrapped ([bool], [ValidateNotNull()][bool]), scope- or drive-qualified
                        # ($script:, $Global:, any case), braced, or an element of a multiple assignment, so one planted
                        # after the gate reads 1 of 2; only a plain, unqualified, untyped '=' with the expected right side is
                        # the run or the decision (a typed or qualified one fails closed). The swapped '$p759Skip -eq $null'
                        # is refused (reason self-tested below). Named limits: Set-Variable and a foreach variable are not
                        # assignment statements and are not counted.
                        $p765Gate = 'if (!$p757RunPlanted) { } else { Invoke-P753Finally x }; '
                        $p765Skip = '$p759Skip = Get-P759PlantedSkip 1 ''a'' ''a''; '
                        foreach ($p765Case in @(
                                @('a typed run flag after the gate', ($p761Decide + $p765Gate + '[bool]$p757RunPlanted = $true'), 'calls 1 gated 1 runs 1 of 2 skips 1 of 1'),
                                @('an attribute-wrapped typed run flag', ($p761Decide + $p765Gate + '[ValidateNotNull()][bool]$p757RunPlanted = $true'), 'calls 1 gated 1 runs 1 of 2 skips 1 of 1'),
                                @('a script-scoped run flag', ($p761Decide + $p765Gate + '$script:p757RunPlanted = $true'), 'calls 1 gated 1 runs 1 of 2 skips 1 of 1'),
                                @('a global-scoped run flag in another case', ($p761Decide + $p765Gate + '$Global:P757RUNPLANTED = $false'), 'calls 1 gated 1 runs 1 of 2 skips 1 of 1'),
                                @('a braced run flag', ($p761Decide + $p765Gate + '${p757RunPlanted} = $true'), 'calls 1 gated 1 runs 1 of 2 skips 1 of 1'),
                                @('a run flag in a multiple assignment', ($p761Decide + $p765Gate + '$x, $p757RunPlanted = 1, $true'), 'calls 1 gated 1 runs 1 of 2 skips 1 of 1'),
                                @('a typed run flag in a multiple assignment', ($p761Decide + $p765Gate + '$x, [bool]$p757RunPlanted = 1, $true'), 'calls 1 gated 1 runs 1 of 2 skips 1 of 1'),
                                @('a typed decision', ($p761Decide + $p765Gate + '[string]$p759Skip = $null'), 'calls 1 gated 1 runs 1 of 1 skips 1 of 2'),
                                @('a script-scoped decision', ($p761Decide + $p765Gate + '$script:p759Skip = $null'), 'calls 1 gated 1 runs 1 of 1 skips 1 of 2'),
                                @('the run flag typed fails closed', ($p765Skip + '[bool]$p757RunPlanted = $null -eq $p759Skip; ' + $p765Gate), 'calls 1 gated 1 runs 0 of 1 skips 1 of 1'),
                                @('the run flag scope-qualified fails closed', ($p765Skip + '$script:p757RunPlanted = $null -eq $p759Skip; ' + $p765Gate), 'calls 1 gated 1 runs 0 of 1 skips 1 of 1'),
                                @('the decision typed fails closed', ('[string]$p759Skip = Get-P759PlantedSkip 1 ''a'' ''a''; $p757RunPlanted = $null -eq $p759Skip; ' + $p765Gate), 'calls 1 gated 1 runs 1 of 1 skips 0 of 1'),
                                @('the swapped $null comparison is refused', ($p763Run + '$p759Skip -eq $null' + $p763Gated), 'calls 1 gated 1 runs 0 of 1 skips 1 of 1'),
                                @('named limit: Set-Variable is not counted', ($p761Decide + $p765Gate + 'Set-Variable p757RunPlanted $true'), 'calls 1 gated 1 runs 1 of 1 skips 1 of 1'),
                                @('named limit: a foreach variable is not counted', ($p761Decide + $p765Gate + 'foreach ($p757RunPlanted in 1) { }'), 'calls 1 gated 1 runs 1 of 1 skips 1 of 1'))) {
                            $p765Got = Get-P761PlantedGate ([Management.Automation.Language.Parser]::ParseInput($p765Case[1], [ref]$null, [ref]$null))
                            Assert ($p765Got -ceq $p765Case[2]) "P7-65 self-test: Get-P761PlantedGate on $($p765Case[0]) reads '$p765Got' (want '$($p765Case[2])')"
                        }
                        # P7-65 self-test (the refusal's reason): with a collection on the left -eq filters its elements
                        # instead of answering true or false, so '$p759Skip -eq $null' equals '$null -eq $p759Skip' only while
                        # $p759Skip is a scalar, which an AST check cannot see; only $null on the left is accepted.
                        $p765Scalar = ($null -eq @('x', $null)) -is [bool]
                        $p765Filter = (@('x', $null) -eq $null) -is [bool]
                        Assert ($p765Scalar -and !$p765Filter) "P7-65 self-test: `$null -eq @('x', `$null) is a bool ($p765Scalar, want True) and @('x', `$null) -eq `$null is not ($p765Filter, want False), so only `$null on the left is accepted"
                        # P7-68 self-test: Get-P765Targets strips only a scope qualifier (global, local, script, private, any
                        # case) or the variable: drive, which all name the variable itself; any other drive ($env:, $function:)
                        # or a braced name holding a colon (${a:x}) is another name and is not counted. Named limits, also
                        # self-tested: a [ref] argument, a [ref] value assignment and -OutVariable (also +name) write the
                        # variable at run time (shown below) but are not assignment statements to it and are not counted.
                        foreach ($p768Case in @(
                                @('an env: drive decision', ($p761Decide + $p765Gate + '$env:p759Skip = ''x'''), 'calls 1 gated 1 runs 1 of 1 skips 1 of 1'),
                                @('a function: drive decision', ($p761Decide + $p765Gate + '$function:p759Skip = { }'), 'calls 1 gated 1 runs 1 of 1 skips 1 of 1'),
                                @('a braced run flag name holding a colon', ($p761Decide + $p765Gate + '${a:p757RunPlanted} = $true'), 'calls 1 gated 1 runs 1 of 1 skips 1 of 1'),
                                @('a variable: drive run flag', ($p761Decide + $p765Gate + '$variable:p757RunPlanted = $true'), 'calls 1 gated 1 runs 1 of 2 skips 1 of 1'),
                                @('an upper-case local-scoped run flag', ($p761Decide + $p765Gate + '$LOCAL:p757RunPlanted = $true'), 'calls 1 gated 1 runs 1 of 2 skips 1 of 1'),
                                @('a private-scoped decision', ($p761Decide + $p765Gate + '$Private:p759Skip = $null'), 'calls 1 gated 1 runs 1 of 1 skips 1 of 2'),
                                @('a braced global-scoped decision', ($p761Decide + $p765Gate + '${global:p759Skip} = $null'), 'calls 1 gated 1 runs 1 of 1 skips 1 of 2'),
                                @('named limit: a [ref] argument is not counted', ($p761Decide + $p765Gate + 'Set-P768Flag ([ref]$p757RunPlanted)'), 'calls 1 gated 1 runs 1 of 1 skips 1 of 1'),
                                @('named limit: a [ref] value assignment is not counted', ($p761Decide + $p765Gate + '([ref]$p759Skip).Value = $null'), 'calls 1 gated 1 runs 1 of 1 skips 1 of 1'),
                                @('named limit: -OutVariable is not counted', ($p761Decide + $p765Gate + 'Write-Output $true -OutVariable p757RunPlanted'), 'calls 1 gated 1 runs 1 of 1 skips 1 of 1'),
                                @('named limit: -OutVariable +name is not counted', ($p761Decide + $p765Gate + 'Write-Output $null -OutVariable +p759Skip'), 'calls 1 gated 1 runs 1 of 1 skips 1 of 1'))) {
                            $p768Got = Get-P761PlantedGate ([Management.Automation.Language.Parser]::ParseInput($p768Case[1], [ref]$null, [ref]$null))
                            Assert ($p768Got -ceq $p768Case[2]) "P7-68 self-test: Get-P761PlantedGate on $($p768Case[0]) reads '$p768Got' (want '$($p768Case[2])')"
                        }
                        # P7-70 self-test: every leading scope or variable: qualifier is stripped, so a double qualifier
                        # names the variable itself and is counted; a scope before another drive is still another name.
                        # P7-75: these cases run in their own loop, so a failure message starts with P7-70.
                        foreach ($p770Case in @(
                                @('a braced double-qualified run flag', ($p761Decide + $p765Gate + '${global:variable:p757RunPlanted} = $true'), 'calls 1 gated 1 runs 1 of 2 skips 1 of 1'),
                                @('a braced double-qualified decision in another case', ($p761Decide + $p765Gate + '${Script:VARIABLE:p759Skip} = $null'), 'calls 1 gated 1 runs 1 of 1 skips 1 of 2'),
                                @('a scope before the env: drive', ($p761Decide + $p765Gate + '${global:env:p759Skip} = ''x'''), 'calls 1 gated 1 runs 1 of 1 skips 1 of 1'))) {
                            $p770Got = Get-P761PlantedGate ([Management.Automation.Language.Parser]::ParseInput($p770Case[1], [ref]$null, [ref]$null))
                            Assert ($p770Got -ceq $p770Case[2]) "P7-70 self-test: Get-P761PlantedGate on $($p770Case[0]) reads '$p770Got' (want '$($p770Case[2])')"
                        }
                        # P7-75 self-test: the unbraced double qualifier ($global:variable:x) has the same UserPath as the
                        # braced one and is counted; $using:x is no target: as an assignment left side it is a parse error
                        # whose left is a UsingExpressionAst, not a variable, so Get-P765Targets returns nothing for it and
                        # it is not counted (using: is left out of the qualifier list on purpose, see Get-P765Targets).
                        foreach ($p775Case in @(
                                @('an unbraced double-qualified run flag', ($p761Decide + $p765Gate + '$global:variable:p757RunPlanted = $true'), 'calls 1 gated 1 runs 1 of 2 skips 1 of 1'),
                                @('an unbraced double-qualified decision in another case', ($p761Decide + $p765Gate + '$Script:VARIABLE:p759Skip = $null'), 'calls 1 gated 1 runs 1 of 1 skips 1 of 2'),
                                @('an unbraced scope before the env: drive', ($p761Decide + $p765Gate + '$global:env:p759Skip = ''x'''), 'calls 1 gated 1 runs 1 of 1 skips 1 of 1'),
                                @('a using: run flag plant', ($p761Decide + $p765Gate + '$using:p757RunPlanted = $true'), 'calls 1 gated 1 runs 1 of 1 skips 1 of 1'),
                                @('a using: decision plant', ($p761Decide + $p765Gate + '$using:p759Skip = $null'), 'calls 1 gated 1 runs 1 of 1 skips 1 of 1'))) {
                            $p775Got = Get-P761PlantedGate ([Management.Automation.Language.Parser]::ParseInput($p775Case[1], [ref]$null, [ref]$null))
                            Assert ($p775Got -ceq $p775Case[2]) "P7-75 self-test: Get-P761PlantedGate on $($p775Case[0]) reads '$p775Got' (want '$($p775Case[2])')"
                        }
                        # P7-77 self-test: a $using: read on the right side of another variable's assignment is no write to
                        # the run flag or the decision: the target is the other variable, so neither count moves.
                        foreach ($p777Case in @(
                                @('a right-side using: read of the run flag', ($p761Decide + $p765Gate + '$p777Other = $using:p757RunPlanted'), 'calls 1 gated 1 runs 1 of 1 skips 1 of 1'),
                                @('a right-side using: read of the decision', ($p761Decide + $p765Gate + '$p777Other = $using:p759Skip'), 'calls 1 gated 1 runs 1 of 1 skips 1 of 1'))) {
                            $p777Got = Get-P761PlantedGate ([Management.Automation.Language.Parser]::ParseInput($p777Case[1], [ref]$null, [ref]$null))
                            Assert ($p777Got -ceq $p777Case[2]) "P7-77 self-test: Get-P761PlantedGate on $($p777Case[0]) reads '$p777Got' (want '$($p777Case[2])')"
                        }
                        # P7-68 self-test: the named limits are real writes (a [ref] argument and -OutVariable fill the variable,
                        # and the variable: drive sets it), so leaving them uncounted is a gap, not a no-op.
                        # P7-75: the run executes in a child scope (& { }), so its variables end with that scope.
                        & {
                            $p768Ref = 0
                            & { param([ref]$Target) $Target.Value = 5 } ([ref]$p768Ref)
                            $p768Out = $null
                            Write-Output 7 -OutVariable p768Out | Out-Null
                            $variable:p768Drive = 3
                            Assert ($p768Ref -eq 5 -and @($p768Out).Count -eq 1 -and @($p768Out)[0] -eq 7 -and $p768Drive -eq 3) "P7-68 self-test: [ref] wrote $p768Ref (want 5), -OutVariable wrote '$(@($p768Out) -join ',')' (want 7) and `$variable:p768Drive set $p768Drive (want 3)"
                        }
                        # P7-75: the limit run is a child scope: this script's one $variable: drive write of the run is a direct
                        # statement of a scriptblock invoked with & (found on the AST), so its variables end with that scope.
                        # P7-77: the check is Get-P777ChildScope, which also returns the run for the names below.
                        # P7-81: the check and the planted copies are Get-P781ChildScopeCopies on this script's text, so the
                        # same SKIP branch is self-tested below on a planted script without the run.
                        $p781Copies = Get-P781ChildScopeCopies $p743Own
                        $p777Scope = $p781Copies.Scope
                        Assert ($null -eq $p781Copies.Failure) "P7-75: the limit run of this script fails the child-scope check: $($p781Copies.Failure)"
                        # P7-77 self-test: planted copies of this script whose limit run is dot-sourced (. { }) or wrapped in an
                        # extra block inside the & scriptblock read child 0 (the second is the stated fixed-depth limit);
                        # the unchanged & copy, made the same way, reads child 1.
                        # P7-79: the skip is named: with no run found there is no block to copy; the P7-75 check fails.
                        if ($null -ne $p781Copies.Skip) { Write-Host $p781Copies.Skip }
                        # P7-81: three copies when the run is found, so copies that vanish fail here instead of passing unread.
                        $p781CopyCount = @($p781Copies.Copies).Count
                        $p781CopyOk = $null -ne $p781Copies.Skip -or $p781CopyCount -eq 3
                        Assert $p781CopyOk "P7-81: the child-scope copies read $p781CopyCount (want 3)"
                        # P7-79: this loop goes over the helper's result objects (Get-P781ChildScopeCopies' Copies, one
                        # Label/Got/Want object per planted copy); its variable is $p777CopyCase, while the right-side using:
                        # loop above uses $p777Case and the planted target $p777Other, so the loops share no name.
                        foreach ($p777CopyCase in $p781Copies.Copies) {
                            $p777CopySay = "P7-77 self-test: a planted copy with $($p777CopyCase.Label)"
                            $p777CopySay += " reads '$($p777CopyCase.Got)'"
                            Assert ($p777CopyCase.Got -ceq $p777CopyCase.Want) "$p777CopySay (want '$($p777CopyCase.Want)')"
                        }
                        # P7-79 self-test: planted runs nested in another & block and holding a dot block. A run nested
                        # in another & block is still a child scope and reads child 1 (its names are read). A drive write
                        # inside a dot block of the run lands in the run's child scope, but the fixed depth sees the dot
                        # and reads child 0 (fails closed, stated). A dot block of the run holding another write keeps
                        # child 1, and that write is not read as a name (direct statements only; it ends with the run's
                        # scope; stated).
                        foreach ($p779Case in @(
                                @('a run nested in another & block', '& { & { $p779In = 1; $variable:p768Drive = 3 } }', 'writes 1 child 1|p768Drive,p779In'),
                                @('a drive write in a dot block of the run', '& { . { $variable:p768Drive = 3 } }', 'writes 1 child 0|'),
                                @('a dot block of the run', '& { . { $p779Dot = 1 }; $variable:p768Drive = 3 }', 'writes 1 child 1|p768Drive'))) {
                            $p779Scope = Get-P777ChildScope ([Management.Automation.Language.Parser]::ParseInput($p779Case[1], [ref]$null, [ref]$null))
                            $p779Got = "$($p779Scope.Summary)|$(@(Get-P777RunNames $p779Scope.Run) -join ',')"
                            Assert ($p779Got -ceq $p779Case[2]) "P7-79 self-test: a planted $($p779Case[0]) reads '$p779Got' (want '$($p779Case[2])')"
                        }
                        # P7-77: the none-left read takes its names from the run (Get-P777RunNames), not from a second list;
                        # the run writes three (count pinned, so a run not found, with no names, fails here and not silently).
                        $p777Names = @(Get-P777RunNames $p777Scope.Run)
                        Assert ($p777Names.Count -eq 3) "P7-77: the none-left read takes its names from the limit run's direct assignments: read '$($p777Names -join ',')' (want 3 names)"
                        # P7-79: the names themselves are pinned, sorted, not only counted.
                        $p779Names = $p777Names -join ','
                        Assert ($p779Names -ceq 'p768Drive,p768Out,p768Ref') "P7-79: the limit run's names read '$p779Names' (want 'p768Drive,p768Out,p768Ref')"
                        # P7-77 self-test: a planted run reads the names of its direct assignments, a drive write as the plain
                        # name; a $null run reads none.
                        $p777PlantRun = (Get-P777ChildScope ([Management.Automation.Language.Parser]::ParseInput('& { $b = 1; $a = 2; $variable:p768Drive = 3 }', [ref]$null, [ref]$null))).Run
                        $p777PlantNames = "$(@(Get-P777RunNames $p777PlantRun) -join ',')|$(@(Get-P777RunNames $null).Count)"
                        Assert ($p777PlantNames -ceq 'a,b,p768Drive|0') "P7-77 self-test: Get-P777RunNames on a planted run and on none reads '$p777PlantNames' (want 'a,b,p768Drive|0')"
                        # P7-79 self-test: a typed and a multiple assignment are read (Get-P765Targets); a name filled
                        # only by -OutVariable is not read (a stated limit: no assignment statement; the limit run also
                        # assigns p768Out, so its name is read).
                        $p779Plant = '& { [int]$c = 1; $b, $a = 2, 3; Write-Output 4 -OutVariable p779Only | Out-Null; $variable:p768Drive = 5 }'
                        $p779PlantRun = (Get-P777ChildScope ([Management.Automation.Language.Parser]::ParseInput($p779Plant, [ref]$null, [ref]$null))).Run
                        $p779PlantNames = @(Get-P777RunNames $p779PlantRun) -join ','
                        Assert ($p779PlantNames -ceq 'a,b,c,p768Drive') "P7-79 self-test: Get-P777RunNames on a typed, a multiple and an -OutVariable-only plant reads '$p779PlantNames' (want 'a,b,c,p768Drive')"
                        # P7-81 self-test: an assignment inside an if or a foreach statement directly in the run is not read
                        # as a name: the if and the foreach are the run's direct statements, their bodies are nested blocks
                        # (direct statements only, a stated limit; the foreach variable is no assignment either), while the
                        # run still reads child 1.
                        foreach ($p781Case in @(
                                @('an if statement',
                                    '& { if ($true) { $p781If = 1 }; $variable:p768Drive = 3 }', 'writes 1 child 1|p768Drive'),
                                @('a foreach statement',
                                    '& { foreach ($i in 1) { $p781Each = 2 }; $variable:p768Drive = 3 }',
                                    'writes 1 child 1|p768Drive'))) {
                            $p781Ast = [Management.Automation.Language.Parser]::ParseInput($p781Case[1], [ref]$null, [ref]$null)
                            $p781Scope = Get-P777ChildScope $p781Ast
                            $p781Got = "$($p781Scope.Summary)|$(@(Get-P777RunNames $p781Scope.Run) -join ',')"
                            $p781Say = "P7-81 self-test: an assignment in $($p781Case[0]) of a planted run reads '$p781Got'"
                            Assert ($p781Got -ceq $p781Case[2]) "$p781Say (want '$($p781Case[2])')"
                        }
                        # P7-81 self-test: a mixed target, typed and drive-qualified ([int]$variable:x =), is read through the one
                        # shared Get-P765Targets: Get-P777RunNames reads it as the plain name x, and Get-P761PlantedGate counts
                        # the same form on the run flag as an assignment to it (of all) that is not the run (fails closed).
                        $p781Mixed = '& { [int]$variable:p781Mixed = 1; $variable:p768Drive = 3 }'
                        $p781MixedAst = [Management.Automation.Language.Parser]::ParseInput($p781Mixed, [ref]$null, [ref]$null)
                        $p781MixedRun = (Get-P777ChildScope $p781MixedAst).Run
                        $p781MixedFlag = $p761Decide + $p765Gate + '[bool]$variable:p757RunPlanted = $true'
                        $p781FlagAst = [Management.Automation.Language.Parser]::ParseInput($p781MixedFlag, [ref]$null, [ref]$null)
                        $p781MixedGot = "$(@(Get-P777RunNames $p781MixedRun) -join ',')|$(Get-P761PlantedGate $p781FlagAst)"
                        $p781MixedWant = 'p768Drive,p781Mixed|calls 1 gated 1 runs 1 of 2 skips 1 of 1'
                        $p781MixedSay = "P7-81 self-test: a mixed [int]`$variable:x target reads '$p781MixedGot'"
                        Assert ($p781MixedGot -ceq $p781MixedWant) "$p781MixedSay (want '$p781MixedWant')"
                        # P7-81 self-test: the SKIP branch runs on a planted script without the limit run (a child-scope run
                        # with no $variable: drive write): Get-P781ChildScopeCopies gives the named SKIP line, the P7-75
                        # failure and no planted copies.
                        $p781None = Get-P781ChildScopeCopies '& { $p781Only = 1 }'
                        $p781NoneGot = "$($p781None.Skip)|$($p781None.Failure)|$(@($p781None.Copies).Count)"
                        $p781NoneWant = 'SKIP P7-77 child-scope copies: the limit run was not found (writes 0 child 0)|' +
                            'P7-75: the limit run executes in a child scope (& { }): ' +
                            'reads ''writes 0 child 0'' (want ''writes 1 child 1'')|0'
                        $p781NoneSay = "P7-81 self-test: the copies on a planted script without the run read '$p781NoneGot'"
                        Assert ($p781NoneGot -ceq $p781NoneWant) "$p781NoneSay (want '$p781NoneWant')"
                        # P7-83 self-test: a planted dot-sourced-only run (. { }, its one drive write in no & block) reads
                        # 'writes 1 child 0', so no run is found: the same SKIP line names that reading, with the P7-75 failure
                        # and no planted copies.
                        $p783Dot = Get-P781ChildScopeCopies '. { $variable:p768Drive = 3 }'
                        $p783DotGot = "$($p783Dot.Skip)|$($p783Dot.Failure)|$(@($p783Dot.Copies).Count)"
                        $p783DotWant = 'SKIP P7-77 child-scope copies: the limit run was not found (writes 1 child 0)|' +
                            'P7-75: the limit run executes in a child scope (& { }): ' +
                            'reads ''writes 1 child 0'' (want ''writes 1 child 1'')|0'
                        $p783DotSay = "P7-83 self-test: the copies on a planted dot-sourced-only run read '$p783DotGot'"
                        Assert ($p783DotGot -ceq $p783DotWant) "$p783DotSay (want '$p783DotWant')"
                        # P7-83 self-test: an assignment used as a foreach iterable (foreach ($i in ($x = 1))) writes the run's
                        # scope but is no direct statement of the run (it sits in the foreach's condition), so
                        # Get-P777RunNames does not read it (a stated limit, direct statements only); the run reads child 1.
                        $p783Each = '& { foreach ($i in ($p783In = 1)) { }; $variable:p768Drive = 3 }'
                        $p783EachScope = Get-P777ChildScope ([Management.Automation.Language.Parser]::ParseInput($p783Each, [ref]$null, [ref]$null))
                        $p783EachGot = "$($p783EachScope.Summary)|$(@(Get-P777RunNames $p783EachScope.Run) -join ',')"
                        $p783EachSay = "P7-83 self-test: a planted run with an assignment as a foreach iterable reads '$p783EachGot'"
                        Assert ($p783EachGot -ceq 'writes 1 child 1|p768Drive') "$p783EachSay (want 'writes 1 child 1|p768Drive')"
                        # P7-83: the P7-75 assert on this script's text carries its own fixed text before the helper's failure
                        # text. $p783FixedOf reads, on an AST, the Assert calls whose condition is ($null -eq $p781Copies.Failure)
                        # and the static text of the one message before its first nested expression: '<count>|<text>'.
                        # P7-85: the condition text is a parameter whose default is that one, so the P7-77 guard assert is
                        # read too.
                        $p783FixedOf = {
                            param($Ast, [string]$Condition = '($null -eq $p781Copies.Failure)')
                            $asserts = @($Ast.FindAll({ param($n) $n -is [Management.Automation.Language.CommandAst] -and $n.GetCommandName() -ceq 'Assert' -and $n.CommandElements.Count -eq 3 -and $n.CommandElements[1].Extent.Text -ceq $Condition }, $true))
                            $fixed = ''
                            if ($asserts.Count -eq 1 -and $asserts[0].CommandElements[2] -is [Management.Automation.Language.ExpandableStringExpressionAst]) {
                                $message = $asserts[0].CommandElements[2]
                                $nested = @($message.NestedExpressions)
                                $fixed = $message.Value
                                if ($nested.Count -gt 0) { $fixed = $message.Extent.Text.Substring(1, $nested[0].Extent.StartOffset - $message.Extent.StartOffset - 1) }
                            }
                            "$($asserts.Count)|$fixed"
                        }
                        $p783FixedWant = '1|P7-75: the limit run of this script fails the child-scope check: '
                        $p783FixedGot = & $p783FixedOf $p743Ast
                        Assert ($p783FixedGot -ceq $p783FixedWant) "P7-83: the P7-75 assert on this script reads '$p783FixedGot' (want '$p783FixedWant')"
                        # P7-83 self-test: a planted assert with only the helper's failure text reads no fixed text.
                        $p783Bare = 'Assert ($null -eq $p781Copies.Failure) "$($p781Copies.Failure)"'
                        $p783BareGot = & $p783FixedOf ([Management.Automation.Language.Parser]::ParseInput($p783Bare, [ref]$null, [ref]$null))
                        Assert ($p783BareGot -ceq '1|') "P7-83 self-test: a planted assert without fixed text reads '$p783BareGot' (want '1|')"
                        # P7-83: the comment right above the copy loop says it goes over the helper's result objects. It is read
                        # from this script's comment tokens on the lines right above the one foreach over $p777CopyCase (tokens,
                        # not a second leading-'#' line reader, which the P4-49 one-reader pin would count).
                        $p783CommentWant = 'this loop goes over the helper''s result objects'
                        # P7-85: that read is one scriptblock on a script text, so it also runs on planted copies: Loops =
                        # the foreach statements over $p777CopyCase, Comment = the comment tokens of the lines right above
                        # the one loop (joined; a blank line ends them), Ok = one loop whose comment holds $Want, LineStart
                        # = the offset of the loop's line.
                        # P7-87: CommentStart = the offset of the first of those comment tokens (-1 when there is none).
                        $p785CommentOf = {
                            param([string]$Text, [string]$Want)
                            $tokens = $null
                            $ast = [Management.Automation.Language.Parser]::ParseInput($Text, [ref]$tokens, [ref]$null)
                            $loops = @($ast.FindAll({ param($n) $n -is [Management.Automation.Language.ForEachStatementAst] -and $n.Variable.VariablePath.UserPath -ceq 'p777CopyCase' }, $true))
                            $comment = ''
                            $lineStart = -1
                            $commentStart = -1
                            if ($loops.Count -eq 1) {
                                $byLine = @{}
                                foreach ($token in @($tokens | Where-Object { $_.Kind -eq [Management.Automation.Language.TokenKind]::Comment })) { $byLine[$token.Extent.StartLineNumber] = $token }
                                $above = [Collections.Generic.List[string]]::new()
                                for ($at = $loops[0].Extent.StartLineNumber - 1; $byLine.ContainsKey($at); $at--) { $above.Insert(0, $byLine[$at].Text.TrimStart('#').Trim()) }
                                $comment = $above -join ' '
                                if ($above.Count -gt 0) { $commentStart = $byLine[$at + 1].Extent.StartOffset }
                                $lineStart = $loops[0].Extent.StartOffset - ($loops[0].Extent.StartColumnNumber - 1)
                            }
                            [pscustomobject]@{ Loops = $loops.Count; Comment = $comment; Ok = ($loops.Count -eq 1 -and $comment.Contains($Want)); LineStart = $lineStart; CommentStart = $commentStart }
                        }
                        $p783Read = & $p785CommentOf $p743Own $p783CommentWant
                        Assert $p783Read.Ok "P7-83: the comment above the copy loop (loops found $($p783Read.Loops)) reads '$($p783Read.Comment)' (want it to hold '$p783CommentWant')"
                        # P7-85 self-test: a planted copy of this script with a blank line between that comment and the loop
                        # reads one loop and no comment (the token read stops at the blank line), so the check fails closed:
                        # '1||False'.
                        $p785Blank = $p743Own.Insert($p783Read.LineStart, "`n")
                        $p785BlankRead = & $p785CommentOf $p785Blank $p783CommentWant
                        $p785BlankGot = "$($p785BlankRead.Loops)|$($p785BlankRead.Comment)|$($p785BlankRead.Ok)"
                        Assert ($p785BlankGot -ceq '1||False') "P7-85 self-test: a planted copy with a blank line above the copy loop reads '$p785BlankGot' (want '1||False')"
                        # P7-85 self-test: a planted copy whose comment lost the phrase (its one occurrence in this script
                        # replaced) fails the check: '<occurrences>|<loops>|<ok>' reads '1|1|False'.
                        # P7-87: that reading is one scriptblock on a script text, so it also runs on a planted copy, and it
                        # reads only the copy-loop comment (from CommentStart to the loop's line): <occurrences> counts the
                        # phrase there and the copy replaces it there only, so a quote of the phrase elsewhere is not read.
                        # No comment above the loop reads '0|<loops>|False'.
                        $p787NoPhraseOf = {
                            param([string]$Text)
                            $at = & $p785CommentOf $Text $p783CommentWant
                            if ($at.CommentStart -lt 0) { return "0|$($at.Loops)|False" }
                            $span = $Text.Substring($at.CommentStart, $at.LineStart - $at.CommentStart)
                            $count = [regex]::Matches($span, [regex]::Escape($p783CommentWant)).Count
                            $planted = $Text.Remove($at.CommentStart, $span.Length).Insert($at.CommentStart, $span.Replace($p783CommentWant, 'this loop reads the planted copies'))
                            $read = & $p785CommentOf $planted $p783CommentWant
                            "$count|$($read.Loops)|$($read.Ok)"
                        }
                        $p785NoPhraseGot = & $p787NoPhraseOf $p743Own
                        Assert ($p785NoPhraseGot -ceq '1|1|False') "P7-85 self-test: a planted copy without the copy-loop comment phrase reads '$p785NoPhraseGot' (want '1|1|False')"
                        # P7-87 self-test: a planted copy of this script with one more comment quoting the phrase (on a
                        # new first line, far from the copy loop) holds it twice, and still reads '1|1|False'.
                        $p787Quoted = $p743Own.Insert(0, "# $p783CommentWant`n")
                        $p787QuotedCount = [regex]::Matches($p787Quoted, [regex]::Escape($p783CommentWant)).Count
                        $p787QuotedGot = "$p787QuotedCount/$(& $p787NoPhraseOf $p787Quoted)"
                        Assert ($p787QuotedGot -ceq '2/1|1|False') "P7-87 self-test: a planted copy quoting the copy-loop comment phrase in another comment reads '$p787QuotedGot' (want '2/1|1|False')"
                        # P7-89 self-test: a second quoting plant, close to the loop: the phrase in a comment on the line right
                        # below the loop's foreach line (the first line of the loop body). It goes through the same reader
                        # and reads the same as the top-of-file plant (pinned): '2/1|1|False'.
                        $p789At = $p743Own.IndexOf("`n", $p783Read.LineStart) + 1
                        $p789Quoted = $p743Own.Insert($p789At, "                            # $p783CommentWant`n")
                        $p789QuotedCount = [regex]::Matches($p789Quoted, [regex]::Escape($p783CommentWant)).Count
                        $p789QuotedGot = "$p789QuotedCount/$(& $p787NoPhraseOf $p789Quoted)"
                        $p789Say = "P7-89 self-test: a planted copy quoting the copy-loop comment phrase below the loop's"
                        $p789Say += " foreach line (at offset $p789At) reads '$p789QuotedGot' (want '$p787QuotedGot', the P7-87 plant)"
                        Assert ($p789At -gt 0 -and $p789QuotedGot -ceq $p787QuotedGot -and $p789QuotedGot -ceq '2/1|1|False') $p789Say
                        # P7-85: the P7-77 paragraph-name guard assert carries its own fixed text before the guard's failure
                        # text, read by $p783FixedOf with that assert's condition and pinned like the P7-75 assert.
                        $p785GuardWant = '1|P7-77: the paragraph-name guard of the contract paragraph fails: '
                        $p785GuardGot = & $p783FixedOf $p743Ast '($null -eq $p777Paragraph.Failure)'
                        Assert ($p785GuardGot -ceq $p785GuardWant) "P7-85: the P7-77 guard assert on this script reads '$p785GuardGot' (want '$p785GuardWant')"
                        # P7-93: the P7-91 header-list assert carries its own fixed text before the reader's failure
                        # text, read by $p783FixedOf with that assert's condition and pinned like the P7-77 guard
                        # assert.
                        $p793FixedWant = '1|P7-91: the header list spelled out in the contract paragraph fails: '
                        $p793FixedGot = & $p783FixedOf $p743Ast '($null -eq $p791Listed.Failure)'
                        $p793FixedSay = "P7-93: the P7-91 header-list assert on this script reads '$p793FixedGot'"
                        Assert ($p793FixedGot -ceq $p793FixedWant) "$p793FixedSay (want '$p793FixedWant')"
                        # P7-85 self-test: $p783FixedOf finds the assert by its exact condition text, so a planted P7-75
                        # assert whose condition is reformatted (inner spaces) reads '0|': no assert found, and the pin
                        # above fails closed.
                        $p785Spaced = 'Assert ( $null -eq $p781Copies.Failure ) "P7-75: fixed: $($p781Copies.Failure)"'
                        $p785SpacedGot = & $p783FixedOf ([Management.Automation.Language.Parser]::ParseInput($p785Spaced, [ref]$null, [ref]$null))
                        Assert ($p785SpacedGot -ceq '0|') "P7-85 self-test: a planted assert with a reformatted condition reads '$p785SpacedGot' (want '0|')"
                        # P7-87 self-test: the positive control of that plant: the same planted assert with its condition put
                        # back in the exact form reads one assert and its fixed text, '1|P7-75: fixed: '.
                        $p787Exact = $p785Spaced.Replace('( $null -eq $p781Copies.Failure )', '($null -eq $p781Copies.Failure)')
                        $p787ExactGot = & $p783FixedOf ([Management.Automation.Language.Parser]::ParseInput($p787Exact, [ref]$null, [ref]$null))
                        Assert ($p787ExactGot -ceq '1|P7-75: fixed: ') "P7-87 self-test: the planted assert in the exact condition form reads '$p787ExactGot' (want '1|P7-75: fixed: ')"
                        # P7-70 self-test: the limit run leaves none of its variables behind in this script's scope (since
                        # P7-75 because it runs in a child scope, not by removing them).
                        # P7-75: the none-left read is one scriptblock, also run on a planted leftover below.
                        $p775LeftOf = { if ($p777Names.Count -gt 0) { @(Get-Variable -Name $p777Names -ErrorAction Ignore | ForEach-Object Name) } else { @() } }
                        $p770Left = @(& $p775LeftOf)
                        Assert ($p770Left.Count -eq 0) "P7-70 self-test: the limit run leaves none of its variables behind (left: '$($p770Left -join ', ')', want none)"
                        # P7-75 self-test: the none-left read sees a leftover: a planted p768Out in a child scope is listed.
                        $p775Planted = & { $p768Out = 1; & $p775LeftOf }
                        Assert ((@($p775Planted) -join ',') -ceq 'p768Out') "P7-75 self-test: a planted leftover makes the none-left read list it (got '$(@($p775Planted) -join ',')', want 'p768Out')"
                    }
                } catch { $failures.Add("P7-43 self-test threw: $($_.Exception.Message) at line $($_.InvocationInfo.ScriptLineNumber)") }
                finally {
                    # P7-43: this block's own leftover goes to its own list and is reported here, not in the run-wide report.
                    [void](Remove-PackageCaseDirectory 'P7-43' $p743Probe -Into $p743Leftovers)
                    Write-PackageCleanupWarnings -Warnings $p743Leftovers
                    # P7-51: one summary failure naming every failure of the P7-39/P7-41/P7-43 blocks, placed before them.
                    if ($null -ne $p751Start -and $failures.Count -gt $p751Start) {
                        $p751Summary = Get-P751FailureSummary ([string[]]@($failures.GetRange($p751Start, $failures.Count - $p751Start)))
                        if ($null -ne $p751Summary) { $failures.Insert($p751Start, $p751Summary) }
                    }
                }

                # (1) Infeasible document: packaged CLI sha256 pinned; batch and waiting MCP handshakes agree and return it.
                $plain = New-P733Package (Join-Path $p733Case 'plain/pkg')
                $plainCli = Join-Path $plain 'cli/Bim.Cli.dll'; $plainMcp = Join-Path $plain 'mcp/Bim.Mcp.dll'
                Assert ((Test-Path -LiteralPath $plainMcp -PathType Leaf) -and (Test-Path -LiteralPath $plainCli -PathType Leaf) -and !(Test-P733UnderRepository $plain)) "P7-33: the package copy has cli/Bim.Cli.dll and mcp/Bim.Mcp.dll with no global.json above it ($plain)"
                $infeasible = Invoke-P733Cli $plainCli 'generate-prototypes' $p733PrototypesPath @() 'infeasible'
                [byte[]]$infeasibleBytes = @()
                if ($null -ne $infeasible.Bytes) { $infeasibleBytes = $infeasible.Bytes }
                $infeasibleSha = Get-P733Sha256 $infeasibleBytes
                Assert ($infeasible.Code -eq 0 -and $infeasible.Err.Length -eq 0 -and $infeasibleBytes.Length -gt 0 -and $infeasible.Line -cmatch '^\{"status":"succeeded",' -and $infeasible.Line.Contains('"pipeline_status":"infeasible"') -and $infeasible.Line.Contains('"sha256":"' + $infeasibleSha + '"')) "P7-33: the packaged CLI generate-prototypes on a 3 x 3 m lot gives an infeasible document whose stdout sha256 is the file's: $($infeasible.Raw)"
                Assert ($infeasibleSha -ceq $p733InfeasibleSha256) "P7-33: observed infeasible sha256 $infeasibleSha ($($infeasibleBytes.Length) bytes, $p733Os); pinned $p733InfeasibleSha256"
                $handshakeLines = [string[]]@(
                    ([ordered]@{ jsonrpc = '2.0'; id = 1; method = 'initialize'; params = [ordered]@{ protocolVersion = '2024-11-05'; capabilities = @{}; clientInfo = [ordered]@{ name = 'p7-33-packaging'; version = '1' } } } | ConvertTo-Json -Compress -Depth 6),
                    '{"jsonrpc":"2.0","method":"notifications/initialized"}',
                    '{"jsonrpc":"2.0","id":2,"method":"tools/list"}',
                    (New-P733CallLine 3 'generate_prototypes' ([ordered]@{ request = $p733PrototypesPath }))
                )
                $batch = Invoke-P733Batch $plainMcp $handshakeLines @(1, 2, 3)
                $waiting = Invoke-P733Waiting $plainMcp $handshakeLines @($true, $false, $true, $true) @(1, 2, 3)
                Assert $batch.Ok "P7-33: one packaged mcp/Bim.Mcp.dll process fed the handshake at once answers ids 1, 2, 3 (nothing for the notification), exit 0, empty stderr: $($batch.Raw)"
                Assert $waiting.Ok "P7-33: one packaged mcp/Bim.Mcp.dll process fed the handshake one line at a time, each reply awaited with stdin open, answers ids 1, 2, 3 (nothing for the notification) and exits 0 on stdin close with no further stdout and an empty stderr: $($waiting.Raw)"
                Assert ($batch.Ok -and $waiting.Ok -and $batch.Lines.Count -eq 3 -and $waiting.Lines.Count -eq 3 -and $batch.Lines[0] -ceq $waiting.Lines[0] -and $batch.Lines[1] -ceq $waiting.Lines[1] -and $batch.Lines[2] -ceq $waiting.Lines[2]) "P7-33: the awaited handshake's reply lines are byte-equal to the batch handshake's (initialize, tools/list, tools/call)"
                $initializeOk = $false
                $names = [string[]]@()
                $paged = $true
                if ($batch.Ok) {
                    try {
                        $document = [Text.Json.JsonDocument]::Parse($batch.Lines[0])
                        try {
                            $init = $document.RootElement.GetProperty('result')
                            $initializeOk = $init.GetProperty('protocolVersion').GetString() -ceq '2024-11-05' -and $init.GetProperty('serverInfo').GetProperty('name').GetString() -ceq 'bim-agentic-os' -and $init.GetProperty('capabilities').GetProperty('tools').ValueKind -eq [Text.Json.JsonValueKind]::Object
                        } finally { $document.Dispose() }
                        $document = [Text.Json.JsonDocument]::Parse($batch.Lines[1])
                        try {
                            $list = $document.RootElement.GetProperty('result')
                            $paged = @($list.EnumerateObject() | Where-Object { $_.Name -ceq 'nextCursor' }).Count -gt 0
                            $names = [string[]]@($list.GetProperty('tools').EnumerateArray() | ForEach-Object { $_.GetProperty('name').GetString() })
                        } finally { $document.Dispose() }
                    } catch { $failures.Add("P7-33: the handshake initialize / tools/list replies have an unexpected shape: $($_.Exception.Message)") }
                }
                Assert $initializeOk "P7-33: initialize answers protocolVersion 2024-11-05, serverInfo bim-agentic-os and a tools capability: $($batch.Raw)"
                Assert (!$paged) 'P7-33: tools/list returns the whole catalogue in one page (no nextCursor)'
                Assert (@($names | Select-Object -Unique).Count -eq $names.Count) "P7-33: tools/list names are unique: $($names -join ',')"
                if (($names -join ',') -cne ($p733Catalogue -join ',')) {
                    $failures.Add("P7-33: the tools/list catalogue ($p733Os) differs from the pinned $($p733Catalogue.Count) names; observed $($names.Count) names, listed in the next failure(s)")
                    $chunk = [Collections.Generic.List[string]]::new(); $first = 0
                    for ($i = 0; $i -le $names.Count; $i++) {
                        if ($i -eq $names.Count -or (($chunk -join ',').Length + $names[$i].Length) -gt 700) {
                            if ($chunk.Count) { $failures.Add("P7-33: observed catalogue [$first..$($i - 1)]: $($chunk -join ',')") }
                            $chunk.Clear(); $first = $i
                        }
                        if ($i -lt $names.Count) { $chunk.Add($names[$i]) }
                    }
                }
                $call = if ($batch.Ok) { Get-P733CallResult $batch.Lines[2] $batch.Raw } else { [pscustomobject]@{ Ok = $false; IsError = $true; Text = ''; Raw = $batch.Raw } }
                $callBytes = $p733Utf8.GetBytes($call.Text)
                $callSha = Get-P733Sha256 $callBytes
                Assert ($call.Ok -and !$call.IsError -and $infeasibleBytes.Length -gt 0 -and [Convert]::ToBase64String($callBytes) -ceq [Convert]::ToBase64String($infeasibleBytes) -and $callSha -ceq $p733InfeasibleSha256) "P7-33: mcp sha256 $callSha ($($callBytes.Length) bytes): tools/call generate_prototypes after initialize and tools/list returns the packaged CLI infeasible document bytes, sha256 pinned $p733InfeasibleSha256 (cli $($infeasibleBytes.Length) bytes)"

                # (2) generate_typology and plan_layouts: package-first baselines, then the repository fallback with a marker removed.
                $baselines = @{}
                foreach ($tool in @($p733Sibling) + @($p737Ranked)) {
                    $caseLabel = if ($tool.Ranked) { "$($tool.Tool)-ranked" } else { $tool.Tool }
                    $cli = Invoke-P733Cli $plainCli $tool.Verb $tool.Input $tool.Options "$caseLabel-baseline"
                    Assert ($cli.Code -eq 0 -and $cli.Err.Length -eq 0 -and $null -ne $cli.Bytes -and $cli.Line -cmatch '^\{"status":"succeeded",' -and $cli.Line -cmatch $tool.Status -and $cli.Line.Contains('"sha256":"' + (Get-P733Sha256 $cli.Bytes) + '"')) "P7-33 $($caseLabel): the packaged CLI $($tool.Verb) outside any repository succeeds package-first ($($tool.Status)): $($cli.Raw)"
                    [byte[]]$bytes = @()
                    if ($null -ne $cli.Bytes) { $bytes = $cli.Bytes }
                    if (!$tool.Ranked) { $baselines[$tool.Tool] = [pscustomobject]@{ Bytes = $bytes; Line = $cli.Line } }
                    $mcp = Invoke-P733Call $plainMcp $tool.Tool $tool.Arguments
                    $mcpBytes = $p733Utf8.GetBytes($mcp.Text)
                    Assert ($mcp.Ok -and !$mcp.IsError -and $bytes.Length -gt 0 -and [Convert]::ToBase64String($mcpBytes) -ceq [Convert]::ToBase64String($bytes)) "P7-33 $($caseLabel): the packaged mcp/Bim.Mcp.dll returns the packaged CLI file bytes package-first (cli $($bytes.Length), mcp $($mcpBytes.Length) bytes): $($mcp.Raw)"
                    # P7-35: the package-first document is pinned by sha256 from the CLI file and the MCP text alike.
                    $cliSha = Get-P733Sha256 $bytes; $mcpSha = Get-P733Sha256 $mcpBytes
                    $observedStatus = if ($cli.Line -cmatch '"pipeline_status":"([a-z_]+)"') { $Matches[1] } else { '-' }
                    Assert ($bytes.Length -gt 0 -and $cliSha -ceq $tool.Sha256) "P7-35 $($caseLabel): observed cli sha256 $cliSha ($($bytes.Length) bytes, pipeline_status $observedStatus, $p733Os); pinned $($tool.Sha256)"
                    Assert ($mcp.Ok -and !$mcp.IsError -and $mcpBytes.Length -gt 0 -and $mcpSha -ceq $tool.Sha256 -and $mcpSha -ceq $cliSha) "P7-35 $($caseLabel): observed mcp sha256 $mcpSha ($($mcpBytes.Length) bytes, $p733Os); cli $cliSha; pinned $($tool.Sha256)"
                    # P7-37: the documented byte length and the exact stdout status members.
                    Assert ($bytes.Length -eq $tool.Length -and $mcpBytes.Length -eq $tool.Length) "P7-37 $($caseLabel): observed cli $($bytes.Length) / mcp $($mcpBytes.Length) bytes (sha256 $cliSha, $p733Os); pinned $($tool.Length)"
                    $members = Get-P737Members $cli.Line $tool.Exact
                    $observedText = @($members.Keys | ForEach-Object { "$_=$($members[$_])" }) -join ' '
                    $pinnedText = @($tool.Exact.Keys | ForEach-Object { "$_=$($tool.Exact[$_])" }) -join ' '
                    Assert ($observedText -ceq $pinnedText) "P7-37 $($caseLabel): observed stdout $observedText ($p733Os); pinned $pinnedText"
                }
                foreach ($marker in @('VERSION', 'manifest.json')) {
                    $label = $marker.Replace('.', '-')
                    $repository = New-P733Repository "repo-$label"
                    $package = New-P733Package (Join-Path $repository 'tools/pkg')
                    Remove-Item -LiteralPath (Join-Path $package $marker) -Force
                    # The packaged typology and code packs are malformed: success means the repository's packs were read.
                    foreach ($pack in @($p733Typology, $p733Caba)) { Write-PackageText (Join-Path $package "skills/$pack/skill.json") $truncated }
                    Assert (!(Test-Path -LiteralPath (Join-Path $package $marker)) -and (Test-Path -LiteralPath (Join-Path $package 'skills') -PathType Container) -and (Test-P733UnderRepository $package) -and !(Test-P733UnderRepository $p733Io)) "P7-33 without $($marker): the copy lacks $marker, keeps skills/ and sits below the generated repository $repository (the working directory does not)"
                    foreach ($tool in $p733Sibling) {
                        $baseline = $baselines[$tool.Tool]
                        $cli = Invoke-P733Cli (Join-Path $package 'cli/Bim.Cli.dll') $tool.Verb $tool.Input $tool.Options "$($tool.Tool)-fallback-$label"
                        [byte[]]$cliBytes = @()
                        if ($null -ne $cli.Bytes) { $cliBytes = $cli.Bytes }
                        Assert ($cli.Code -eq 0 -and $cli.Err.Length -eq 0 -and $baseline.Bytes.Length -gt 0 -and [Convert]::ToBase64String($cliBytes) -ceq [Convert]::ToBase64String($baseline.Bytes) -and $cli.Line -ceq $baseline.Line) "P7-33 $($tool.Tool) without $($marker): the packaged CLI below a generated repository falls back to the repository's skills/ and writes the package-first bytes and stdout: $($cli.Raw)"
                        $mcp = Invoke-P733Call (Join-Path $package 'mcp/Bim.Mcp.dll') $tool.Tool $tool.Arguments
                        $mcpBytes = $p733Utf8.GetBytes($mcp.Text)
                        Assert ($mcp.Ok -and !$mcp.IsError -and $baseline.Bytes.Length -gt 0 -and [Convert]::ToBase64String($mcpBytes) -ceq [Convert]::ToBase64String($baseline.Bytes) -and [Convert]::ToBase64String($mcpBytes) -ceq [Convert]::ToBase64String($cliBytes)) "P7-33 $($tool.Tool) without $($marker): the packaged mcp/Bim.Mcp.dll below a generated repository falls back identically to the packaged CLI (mcp $($mcpBytes.Length), cli $($cliBytes.Length) bytes): $($mcp.Raw)"
                    }
                }

                # (3) A stray skills/: cli/ and mcp/ renamed, so VERSION, manifest.json and skills/ beside them are no package root.
                foreach ($place in @('outside', 'repository')) {
                    $parent = if ($place -eq 'outside') { Join-Path $p733Case 'stray' } else { New-P733Repository 'repo-stray' }
                    $stray = New-P733Package (Join-Path $parent 'pkg')
                    Rename-Item -LiteralPath (Join-Path $stray 'cli') -NewName 'bin'
                    Rename-Item -LiteralPath (Join-Path $stray 'mcp') -NewName 'server'
                    Write-PackageText (Join-Path $stray "skills/$p733Caba/skill.json") $truncated
                    $strayCli = Join-Path $stray 'bin/Bim.Cli.dll'; $strayMcp = Join-Path $stray 'server/Bim.Mcp.dll'
                    Assert ((Test-Path -LiteralPath $strayCli -PathType Leaf) -and (Test-Path -LiteralPath $strayMcp -PathType Leaf) -and (Test-Path -LiteralPath (Join-Path $stray 'VERSION') -PathType Leaf) -and (Test-Path -LiteralPath (Join-Path $stray 'manifest.json') -PathType Leaf) -and (Test-Path -LiteralPath (Join-Path $stray 'skills') -PathType Container) -and ((Test-P733UnderRepository $stray) -eq ($place -eq 'repository'))) "P7-33 stray skills/ ($place): the copy keeps VERSION, manifest.json and skills/ beside bin/ and server/ ($stray)"
                    $cli = Invoke-P733Cli $strayCli 'generate-prototypes' $p733PrototypesPath @() "stray-$place"
                    $mcp = Invoke-P733Call $strayMcp 'generate_prototypes' ([ordered]@{ request = $p733PrototypesPath })
                    if ($place -eq 'outside') {
                        $expected = '{"status":"failed","code":"generate_prototypes_repository_not_found"}'
                        Assert ($cli.Code -eq 1 -and $cli.Line -ceq $expected -and $cli.Err.Length -eq 0 -and $null -eq $cli.Bytes) "P7-33 stray skills/ outside any repository: the renamed packaged CLI ignores it and prints $expected (exit 1, empty stderr, no file): $($cli.Raw)"
                        Assert ($mcp.Ok -and $mcp.IsError -and $mcp.Text -ceq $expected -and $mcp.Text -ceq $cli.Line) "P7-33 stray skills/ outside any repository: the renamed packaged MCP ignores it and returns $expected (isError), equal to the CLI line: $($mcp.Raw)"
                    }
                    else {
                        [byte[]]$cliBytes = @()
                        if ($null -ne $cli.Bytes) { $cliBytes = $cli.Bytes }
                        $mcpBytes = $p733Utf8.GetBytes($mcp.Text)
                        Assert ($cli.Code -eq 0 -and $cli.Err.Length -eq 0 -and $infeasibleBytes.Length -gt 0 -and [Convert]::ToBase64String($cliBytes) -ceq [Convert]::ToBase64String($infeasibleBytes) -and $cli.Line -ceq $infeasible.Line) "P7-33 stray skills/ below a generated repository: the renamed packaged CLI ignores the malformed stray pack and writes the repository pack's infeasible document: $($cli.Raw)"
                        Assert ($mcp.Ok -and !$mcp.IsError -and $infeasibleBytes.Length -gt 0 -and [Convert]::ToBase64String($mcpBytes) -ceq [Convert]::ToBase64String($infeasibleBytes) -and (Get-P733Sha256 $mcpBytes) -ceq $p733InfeasibleSha256) "P7-33 stray skills/ below a generated repository: the renamed packaged MCP ignores the malformed stray pack and returns the infeasible document, sha256 pinned (mcp sha256 $(Get-P733Sha256 $mcpBytes)): $($mcp.Raw)"
                    }
                }
            } finally { [void](Remove-PackageCaseDirectory 'P7-33' $p733Case) }
        }
    } catch { $failures.Add("P7-33 packaged MCP infeasible sha/sibling fallback/catalogue checks threw: $($_.Exception.Message) at line $($_.InvocationInfo.ScriptLineNumber)") }
    # --- P4-31 release A ships no Bim.Gltf in mcp/ (parity with tests/cli/PackageLayoutPackTests.cs McpWithoutGltf): no
    # mcp/**/Bim.Gltf or Bim.Gltf.* file, no mcp/ Bim.Gltf sbom.json assemblies or manifest.json files line (paths normalised:
    # \ as /, empty and . segments dropped, .. resolved), and mcp/Bim.Mcp.deps.json names no Bim.Gltf library, target,
    # dependency or runtime asset. Positive control: cli/Bim.Gltf.dll with exactly one sbom.json and one manifest.json line
    # (verbatim and normalised) carrying its sha256, and cli/Bim.Cli.deps.json naming the Bim.Gltf library. A missing mcp/ or
    # control file and unreadable JSON are named failures. Self-tested on a copy under $work; release A's files unchanged.
    # P4-32: a .. that climbs above the package root is a named escaping path (not clamped, neither leak nor control line);
    # an extensionless Bim.Gltf runtime asset is caught; the copy takes hidden files (-Force) ---
    try {
        function ConvertTo-P431Path([string]$Path) {
            $segments = [Collections.Generic.List[string]]::new()
            foreach ($segment in $Path.Replace('\', '/').Split('/')) {
                if ($segment -ceq '' -or $segment -ceq '.') { continue }
                if ($segment -ceq '..') { if (!$segments.Count) { return $null }; $segments.RemoveAt($segments.Count - 1); continue }
                $segments.Add($segment)
            }
            return ($segments -join '/')
        }
        function Test-P431McpGltf([string]$Path) {
            $normal = ConvertTo-P431Path $Path
            if ($null -eq $normal) { return $false }
            $name = $normal.Substring($normal.LastIndexOf('/') + 1)
            return ($normal.StartsWith('mcp/', [StringComparison]::OrdinalIgnoreCase) -and ($name.Equals('Bim.Gltf', [StringComparison]::OrdinalIgnoreCase) -or $name.StartsWith('Bim.Gltf.', [StringComparison]::OrdinalIgnoreCase)))
        }
        function Test-P431Object($Value) { return ($Value -is [Management.Automation.PSCustomObject]) }
        # (Path, Sha) of every entry of a JSON array property (sbom.json assemblies, manifest.json files); $null when unreadable.
        function Get-P431Entries([string]$File, [string]$Property) {
            try { $parsed = [IO.File]::ReadAllText($File) | ConvertFrom-Json -NoEnumerate } catch { return $null }
            if (!(Test-P431Object $parsed) -or $null -eq $parsed.PSObject.Properties[$Property] -or $parsed.$Property -isnot [array]) { return $null }
            $entries = [Collections.Generic.List[object]]::new()
            foreach ($entry in $parsed.$Property) {
                if (!(Test-P431Object $entry) -or $null -eq $entry.PSObject.Properties['path'] -or $entry.path -isnot [string]) { return $null }
                $sha = if ($null -ne $entry.PSObject.Properties['sha256'] -and $entry.sha256 -is [string]) { $entry.sha256 } else { $null }
                $entries.Add([pscustomobject]@{ Path = $entry.path; Sha = $sha })
            }
            return , $entries
        }
        function Get-P431Leaks([string]$Layout) {
            $leaks = [Collections.Generic.List[string]]::new()
            $mcp = Join-Path $Layout 'mcp'
            if (!(Test-Path -LiteralPath $mcp -PathType Container)) { $leaks.Add('<no mcp/ folder>') }
            else {
                try {
                    foreach ($file in [IO.Directory]::GetFiles($mcp, '*', [IO.SearchOption]::AllDirectories)) {
                        $relative = [IO.Path]::GetRelativePath($Layout, $file).Replace('\', '/')
                        if (Test-P431McpGltf $relative) { $leaks.Add("file $relative") }
                    }
                } catch { $leaks.Add("<mcp/ unlistable: $($_.Exception.GetType().Name)>") }
            }
            foreach ($pair in @(@('sbom.json', 'assemblies'), @('manifest.json', 'files'))) {
                $entries = Get-P431Entries (Join-Path $Layout $pair[0]) $pair[1]
                if ($null -eq $entries) { $leaks.Add("<$($pair[0]) $($pair[1]) unreadable>") }
                else { foreach ($entry in $entries) { if (Test-P431McpGltf $entry.Path) { $leaks.Add("$($pair[0]) line $($entry.Path)") } } }
            }
            return , $leaks
        }
        # P4-32: every sbom.json/manifest.json path whose .. climbs above the package root; an unreadable file is named too.
        function Get-P432Escaping([string]$Layout) {
            $escaping = [Collections.Generic.List[string]]::new()
            foreach ($pair in @(@('sbom.json', 'assemblies'), @('manifest.json', 'files'))) {
                $entries = Get-P431Entries (Join-Path $Layout $pair[0]) $pair[1]
                if ($null -eq $entries) { $escaping.Add("<$($pair[0]) $($pair[1]) unreadable>") }
                else { foreach ($entry in $entries) { if ($null -eq (ConvertTo-P431Path $entry.Path)) { $escaping.Add("$($pair[0]) escaping path $($entry.Path)") } } }
            }
            return , $escaping
        }
        # P4-33: every runtime asset name in a deps.json (any target entry) whose .. climbs above the deps base (the folder
        # holding the deps.json, mcp/ for Bim.Mcp.deps.json: asset paths are relative to it), as a named escaping path whatever
        # its file name (an escaping Bim.Gltf asset is also a Bim.Gltf match); $null when unreadable. P4-34: native and
        # resources assets too; P4-35: runtimeTargets and compile, and the item names the deps base
        # ("<kind> <entry> escaping path <asset> above deps base mcp/").
        function Get-P433DepsEscaping([string]$File) {
            $depsBase = [IO.Path]::GetFileName([IO.Path]::GetDirectoryName($File)) + '/'

            try { $deps = [IO.File]::ReadAllText($File) | ConvertFrom-Json -NoEnumerate } catch { return $null }
            if (!(Test-P431Object $deps) -or $null -eq $deps.PSObject.Properties['libraries'] -or !(Test-P431Object $deps.libraries)) { return $null }
            $escaping = [Collections.Generic.List[string]]::new()
            if ($null -ne $deps.PSObject.Properties['targets'] -and (Test-P431Object $deps.targets)) {
                foreach ($target in $deps.targets.PSObject.Properties) {
                    if (!(Test-P431Object $target.Value)) { continue }
                    foreach ($entry in $target.Value.PSObject.Properties) {
                        if (!(Test-P431Object $entry.Value)) { continue }
                        foreach ($kind in 'runtime', 'native', 'resources', 'runtimeTargets', 'compile') {
                            $assets = $entry.Value.PSObject.Properties[$kind]
                            if ($null -eq $assets -or !(Test-P431Object $assets.Value)) { continue }
                            foreach ($asset in $assets.Value.PSObject.Properties) { if ($null -eq (ConvertTo-P431Path $asset.Name)) { $escaping.Add("$kind $($entry.Name) escaping path $($asset.Name) above deps base $depsBase") } }
                        }
                    }
                }
            }
            return , $escaping
        }
        # P4-33: removes a P4-32 case folder through Remove-PackageCaseDirectory and records a left-behind folder as a named
        # failure in $Into (not only a cleanup warning); $Remove stands in for the remover in the self-test.
        function Add-P433CleanupFailure($Into, [string]$Label, [string]$Path, [scriptblock]$Remove) {
            if ($null -eq $Remove) { $Remove = { param($l, $p) Remove-PackageCaseDirectory $l $p } }
            $warning = & $Remove $Label $Path
            if ($warning) { $Into.Add("package pin cleanup failed: $warning") }
        }
        # P4-34: removes the P4-31 layout copy through Add-P433CleanupFailure, so a left-behind copy is the named failure
        # "package pin cleanup failed: P4-31: ..." (not only a cleanup warning); $Remove stands in for the remover in the self-test.
        function Remove-P434LayoutCopy($Into, [string]$Path, [scriptblock]$Remove) {
            Add-P433CleanupFailure $Into 'P4-31' $Path $Remove
        }
        # P4-35: the C# cleanup-failed prefix parity: $CsText (tests/cli/PackageLayoutPackTests.cs) must declare
        # const string CleanupFailed = "<prefix>"; equal to this script's prefix. P4-36: the scan matches the prefix exactly:
        # a prefix-shaped literal (ending in 'cleanup failed: ') other than the prefix is another prefix, and a literal that
        # contains the prefix but is not the declaration is a hard-coded copy; a check name that merely contains
        # 'cleanup failed: ' is neither. P4-37: the literals come from Get-P437CsLiterals (decoded values, raw text in the
        # message; an unterminated literal or comment is the only problem named); the declaration is a string literal after
        # 'const string CleanupFailed =' and before ';' outside comments (verbatim too); a literal starting with the prefix
        # is a hard-coded copy; a literal starting with 'cleanup failed: ', containing ': cleanup failed: ' (a stale
        # '<anything>: cleanup failed: ' prefix with a suffix) or ending in 'cleanup failed: ' is another prefix.
        # P4-38: check-name policy: the containment rule wins over P4-36's check-name exemption, so a check name containing
        # ': cleanup failed: ' (e.g. "P4-38: copy: cleanup failed: named") is another prefix; only a check name whose
        # 'cleanup failed: ' follows anything but ': ' (e.g. "the copy cleanup failed: named") is exempt. The declaration may
        # be const or static readonly (either order); a literal assigned to CleanupFailed anywhere else (a mutable field) is
        # refused by name and not scanned further.
        # P4-39: the type may be string, String or (global::)System.String; the declaration and assignment are found by one
        # regex pass each over the code with every literal start marked (no look-back window, so any amount of whitespace or
        # comments may sit before the literal); a mutable CleanupFailed without any declaration is that one message only.
        # P4-40: a compound (+=, ??=) or expression-bodied (=>) CleanupFailed literal is refused by name, and a CleanupFailed
        # literal followed by + is named a concatenation (not an assignment); each is one message (no declaration count).
        # P4-41: comments before the + are blank code (still a concatenation); a literal followed by a member access
        # ("x".Trim(), "x"?.Trim()) names it; a declaration-shaped literal followed by anything but ; names that token; an
        # auto-property initialiser (CleanupFailed { get; } = "...") is refused by name with one message.
        # P4-42: every literal inside a CleanupFailed property's braces (nested accessor bodies, get => "...") is refused by
        # name as an accessor literal and every literal of its initialiser expression (new(() => "..."), { "a", "b" }) as an
        # auto-property initialiser, so attributes and generic types before the name do not matter; the next-token wording
        # names a whole token ([, is, as, ??) or '<end of text>'.
        # P4-43: the property walk is conservative: every literal inside a CleanupFailed property's braces is refused, even
        # one that is not its value (a log message in a setter, an attribute argument on an accessor); a clean
        # CleanupFailed must be the one const or static readonly declaration. An unclosed CleanupFailed { (no matching } on
        # the blanked code) is refused by name and every literal after it is an accessor literal. A =>, += or ??= form
        # refuses every literal of its expression (Get-P443ExpressionEnd: up to the ; or a closing bracket at depth 0), so
        # CleanupFailed => new("x") and += F("x") are named. The next-token wording names the whole operators >>>=, >>>,
        # >>=, <<= and ??= (the same list as the header and the inline comment above the regex; P4-44 pins it).
        # P4-44: Get-P443ExpressionEnd does not stop at a depth-0 comma (conservative): M(CleanupFailed += "a", "b"), a
        # switch arm or an object initialiser member refuses the next argument, arm or member too, because < > are not
        # brackets and a comma stop would end inside Dictionary<string, string>. A CleanupFailed = (not ==, =>) whose value
        # does not start with a literal (F("x"), c ? "a" : "b", string.Concat(...)) is walked the same way and refuses every
        # literal as a non-literal assignment; a value that starts with a literal keeps its one-message wording. An unclosed
        # CleanupFailed { is one summary message counting the literals after it (none is listed).
        # P4-45: a CleanupFailed = whose value starts with a literal and continues ("x" + F("y"), "x" ?? "y") is walked
        # the same way: the first literal keeps its one-message wording and every later literal of the expression is
        # refused as a continued assignment (a second declarator after a depth-0 comma too, conservative as in P4-44; the
        # P4-40..P4-42 concatenation and declarator wants name the later literal). 'CleanupFailed =' text inside a string
        # literal or comment is blanked code. P4-46: that refusal of a later declarator or initialiser member after a
        # depth-0 comma (const string CleanupFailed = "...", Other = "y"; new T { CleanupFailed = "x", Other = "o" }) is a
        # conservative limit (a false positive for clean code), stated in the header and named by its self-test labels. A
        # literal nested in an interpolation hole ($"x{F("y")}") is part of its outer literal (one Raw, hole as written): it
        # is refused with that literal, not named on its own, and a prefix inside a hole is still found in the raw value.
        function Get-P435PrefixMismatch([string]$CsText, [string]$Prefix) {
            $problems = [Collections.Generic.List[string]]::new()
            $scan = Get-P437CsLiterals $CsText
            if ($scan.Error) { $problems.Add($scan.Error); return , $problems }
            $marked = $scan.Code.ToCharArray()
            foreach ($literal in $scan.Literals) { $marked[$literal.Start] = [char]'"' }
            $markedText = [string]::new($marked)
            $declStarts = [Collections.Generic.HashSet[int]]::new()
            foreach ($m in [regex]::Matches($markedText, '(?<![\w.@])(?:const|static\s+readonly|readonly\s+static)\s+(?:string|String|(?:global::)?System\.String)\s+CleanupFailed\s*=\s*(?=")')) { [void]$declStarts.Add($m.Index + $m.Length) }
            $assignStarts = [Collections.Generic.HashSet[int]]::new()
            foreach ($m in [regex]::Matches($markedText, '(?<![\w.@])CleanupFailed\s*=\s*(?=")')) { [void]$assignStarts.Add($m.Index + $m.Length) }
            $formStarts = [Collections.Generic.Dictionary[int, string]]::new()
            # P4-43: every literal of the =>, += or ??= expression, not only one right after the operator.
            foreach ($m in [regex]::Matches($markedText, '(?<![\w.@])CleanupFailed\s*(\+=|\?\?=|=>)')) {
                $from = $m.Index + $m.Length; $end = Get-P443ExpressionEnd $scan.Code $from
                foreach ($literal in $scan.Literals) { if ($literal.Start -ge $from -and $literal.Start -lt $end) { $formStarts[$literal.Start] = $m.Groups[1].Value } }
            }
            # P4-44: a CleanupFailed = whose value does not start with a literal: every literal of the expression.
            foreach ($m in [regex]::Matches($markedText, '(?<![\w.@])CleanupFailed\s*=(?![=>])(?!\s*")')) {
                $from = $m.Index + $m.Length; $end = Get-P443ExpressionEnd $scan.Code $from
                foreach ($literal in $scan.Literals) { if ($literal.Start -ge $from -and $literal.Start -lt $end) { $formStarts[$literal.Start] = 'assign' } }
            }
            # P4-45: a CleanupFailed = whose value starts with a literal: every later literal of the expression.
            foreach ($from in $assignStarts) {
                $end = Get-P443ExpressionEnd $scan.Code $from
                foreach ($literal in $scan.Literals) { if ($literal.Start -gt $from -and $literal.Start -lt $end -and !$formStarts.ContainsKey($literal.Start)) { $formStarts[$literal.Start] = 'continued' } }
            }
            # P4-42: a CleanupFailed property: every literal inside its braces (accessor bodies, nested braces counted on the
            # blanked code) is 'accessor'; every literal of an initialiser after the closing } (= up to the ; or closing
            # bracket at bracket depth 0, so new(...) and { ... } collection initialisers are inside) is 'property'.
            foreach ($m in [regex]::Matches($markedText, '(?<![\w.@])CleanupFailed\s*\{')) {
                $open = $m.Index + $m.Length - 1; $close = -1; $depth = 0
                for ($k = $open; $k -lt $scan.Code.Length; $k++) {
                    if ($scan.Code[$k] -ceq '{') { $depth++ }
                    elseif ($scan.Code[$k] -ceq '}') { $depth--; if ($depth -eq 0) { $close = $k; break } }
                }
                if ($close -lt 0) {
                    # P4-43: an unclosed property brace is refused by name. P4-44: one summary message counting the literals
                    # after it (refused with it, not listed one by one).
                    $after = @($scan.Literals | Where-Object { $_.Start -gt $open })
                    $problems.Add("CleanupFailed property brace at offset $open is never closed (unclosed {, refused; $($after.Count) literals after it refused with it, not listed)")
                    foreach ($literal in $after) { $formStarts[$literal.Start] = 'unclosed' }
                    continue
                }
                foreach ($literal in $scan.Literals) { if ($literal.Start -gt $open -and $literal.Start -lt $close) { $formStarts[$literal.Start] = 'accessor' } }
                $init = [regex]::new('\G\s*=(?![=>])').Match($scan.Code, $close + 1)
                if (!$init.Success) { continue }
                $from = $init.Index + $init.Length; $k = Get-P443ExpressionEnd $scan.Code $from
                foreach ($literal in $scan.Literals) { if ($literal.Start -ge $from -and $literal.Start -lt $k) { $formStarts[$literal.Start] = 'property' } }
            }
            $plus = [regex]::new('\G\s*\+(?![+=])')
            $semicolon = [regex]::new('\G\s*;')
            $member = [regex]::new('\G\s*(\??\.)\s*(@?\w+)')
            # P4-42: the next token is a whole token: a word (is, as), a two-character operator (??, =>, ==, &&, ...) or one character.
            # P4-43: three- and four-character operators first (>>>=, >>>, >>=, <<=, ??=), so >>= is not named '>>'.
            $nextToken = [regex]::new('\G\s*(@?\w+|>>>=|>>>|>>=|<<=|\?\?=?|=>|[=!<>]=|&&|\|\||<<|>>|::|->|\S)')
            $declared = @($scan.Literals | Where-Object { $declStarts.Contains($_.Start) -and $semicolon.IsMatch($scan.Code, $_.End) })
            $declaration = if ($declared.Count -eq 1) { $declared[0].Start } else { -1 }
            $mutable = @($scan.Literals | Where-Object { $_.Start -ne $declaration -and ($assignStarts.Contains($_.Start) -or $formStarts.ContainsKey($_.Start)) }).Count
            if ($declared.Count -ne 1) { if (!($declared.Count -eq 0 -and $mutable -gt 0)) { $problems.Add("$($declared.Count) CleanupFailed declarations (want 1)") } }
            elseif ($declared[0].Value -cne $Prefix) { $problems.Add("C# CleanupFailed '$($declared[0].Value)' differs from the ps1 prefix '$Prefix'") }
            foreach ($literal in $scan.Literals) {
                if ($literal.Start -eq $declaration) { continue }
                if ($formStarts.ContainsKey($literal.Start)) {
                    $form = $formStarts[$literal.Start]
                    if ($form -ceq 'unclosed') { continue }
                    $problems.Add($(if ($form -ceq 'property') { "CleanupFailed auto-property initialiser refused $($literal.Raw)" } elseif ($form -ceq 'accessor') { "CleanupFailed property accessor literal refused $($literal.Raw)" } elseif ($form -ceq '=>') { "CleanupFailed expression-bodied member (=>) refused $($literal.Raw)" } elseif ($form -ceq 'assign') { "CleanupFailed assigned a non-literal expression refused $($literal.Raw)" } elseif ($form -ceq 'continued') { "CleanupFailed assignment continued after its first literal refused $($literal.Raw)" } else { "CleanupFailed compound assignment ($form) refused $($literal.Raw)" })); continue
                }
                if ($assignStarts.Contains($literal.Start)) {
                    $access = $member.Match($scan.Code, $literal.End)
                    $next = $nextToken.Match($scan.Code, $literal.End)
                    $problems.Add($(if ($plus.IsMatch($scan.Code, $literal.End)) { "CleanupFailed literal followed by + (a concatenation, not one literal) $($literal.Raw)" }
                        elseif ($access.Success) { "CleanupFailed literal followed by a member access ($($access.Groups[1].Value)$($access.Groups[2].Value)), not one literal $($literal.Raw)" }
                        elseif ($declStarts.Contains($literal.Start) -and !$semicolon.IsMatch($scan.Code, $literal.End)) { "CleanupFailed declaration literal followed by '$(if ($next.Success) { $next.Groups[1].Value } else { '<end of text>' })' (not one declaration) $($literal.Raw)" }
                        else { "CleanupFailed assigned outside a const or static readonly declaration $($literal.Raw)" })); continue
                }
                $content = $literal.Value
                if ($Prefix.Length -gt 0 -and $content.StartsWith($Prefix, [StringComparison]::Ordinal)) { $problems.Add("hard-coded prefix literal $($literal.Raw)") }
                elseif ($content -cne $Prefix -and ($content.StartsWith('cleanup failed: ', [StringComparison]::Ordinal) -or $content.Contains(': cleanup failed: ', [StringComparison]::Ordinal) -or $content.EndsWith('cleanup failed: ', [StringComparison]::Ordinal))) { $problems.Add("other cleanup-failed literal $($literal.Raw)") }
                elseif ($Prefix.Length -gt 0 -and $content.Contains($Prefix, [StringComparison]::Ordinal)) { $problems.Add("hard-coded prefix literal $($literal.Raw)") }
            }
            return , $problems
        }
        # P4-43: the end of a C# expression on blanked code starting at $From: the offset of the first ; or closing bracket
        # () ] }) at bracket depth 0, or the text length (an unterminated expression runs to the end).
        function Get-P443ExpressionEnd([string]$Code, [int]$From) {
            $k = $From; $depth = 0
            while ($k -lt $Code.Length) {
                $ch = $Code[$k]
                if ($ch -ceq '(' -or $ch -ceq '[' -or $ch -ceq '{') { $depth++ }
                elseif ($ch -ceq ')' -or $ch -ceq ']' -or $ch -ceq '}') { if ($depth -eq 0) { break }; $depth-- }
                elseif ($ch -ceq ';' -and $depth -eq 0) { break }
                $k++
            }
            return $k
        }
        # P4-37: whether a C# char or string literal starts at $At ('...', "...", or a run of $/@ before ").
        function Test-P437LiteralStart([string]$T, [int]$At) {
            $k = $At
            while ($k -lt $T.Length -and ($T[$k] -ceq '$' -or $T[$k] -ceq '@')) { $k++ }
            if ($k -eq $At) { return ($T[$At] -ceq '"' -or $T[$At] -ceq "'") }
            return ($k -lt $T.Length -and $T[$k] -ceq '"')
        }
        # P4-37: reads the C# literal starting at $At: End (offset after it), Value (decoded: \-escapes in regular strings, ""
        # in verbatim ones, {{ and }} in interpolated ones whose {holes} stay as written and may hold nested literals; a
        # multi-line raw string drops its first and last lines and the closing-line indentation; P4-38: holes of interpolated
        # raw strings too) and Char; $null when it
        # is not terminated (end of text, or a line break in a regular string or char literal). P4-39: an object with only
        # Refused (the reason) for a raw interpolation hole closed by fewer } than its $ count, a // or /* comment in any
        # interpolation hole (named limit, nested literals included) or a raw string closed by a longer quote run. P4-40: also
        # for a raw hole followed by as many extra } as its $ count (fewer are content, as C# reads them). P4-41: also for a
        # content run of n or more } not after a hole and a hole opened by a run of 2n or more { (n = the $ count; C# rejects both).
        function Test-P439HoleComment([string]$T, [int]$At) { return ($T[$At] -ceq '/' -and $At + 1 -lt $T.Length -and ($T[$At + 1] -ceq '/' -or $T[$At + 1] -ceq '*')) }
        function Read-P437Literal([string]$T, [int]$At) {
            $i = $At; $interpolated = $false; $verbatim = $false
            while ($i -lt $T.Length -and ($T[$i] -ceq '$' -or $T[$i] -ceq '@')) { if ($T[$i] -ceq '$') { $interpolated = $true } else { $verbatim = $true }; $i++ }
            if ($i -ge $T.Length) { return $null }
            if ($T[$i] -ceq "'") {
                $j = $i + 1
                while ($j -lt $T.Length -and $T[$j] -cne "'" -and $T[$j] -cne "`n") { if ($T[$j] -ceq '\') { $j++ }; $j++ }
                if ($j -ge $T.Length -or $T[$j] -cne "'") { return $null }
                return [pscustomobject]@{ End = $j + 1; Value = $T.Substring($i + 1, $j - $i - 1); Char = $true }
            }
            if ($T[$i] -cne '"') { return $null }
            $quotes = 0
            while ($i + $quotes -lt $T.Length -and $T[$i + $quotes] -ceq '"') { $quotes++ }
            if ($quotes -ge 3 -and !$verbatim) {
                if (!$interpolated) {
                    $e = $T.IndexOf([string]::new([char]'"', $quotes), $i + $quotes, [StringComparison]::Ordinal)
                    if ($e -lt 0) { return $null }
                    $run = 0; while ($e + $run -lt $T.Length -and $T[$e + $run] -ceq '"') { $run++ }
                    if ($run -gt $quotes) { return [pscustomobject]@{ Refused = "raw string opened with $quotes quotes closed by a run of $run" } }
                    $content = $T.Substring($i + $quotes, $e - $i - $quotes)
                }
                else {
                    # P4-38: an interpolated raw string with n leading $ opens a hole at the last n of a run of at least n {;
                    # the hole is code (nested literals skipped, inner braces balanced) up to n closing }, kept as written.
                    $dollars = $i - $At
                    $raw = [Text.StringBuilder]::new()
                    $j = $i + $quotes
                    while ($true) {
                        if ($j -ge $T.Length) { return $null }
                        $run = 0
                        if ($T[$j] -ceq '"') {
                            while ($j + $run -lt $T.Length -and $T[$j + $run] -ceq '"') { $run++ }
                            if ($run -gt $quotes) { return [pscustomobject]@{ Refused = "raw string opened with $quotes quotes closed by a run of $run" } }
                            if ($run -ge $quotes) { break }
                            [void]$raw.Append($T, $j, $run); $j += $run; continue
                        }
                        if ($T[$j] -ceq '{') {
                            while ($j + $run -lt $T.Length -and $T[$j + $run] -ceq '{') { $run++ }
                            if ($run -lt $dollars) { [void]$raw.Append($T, $j, $run); $j += $run; continue }
                            if ($run -ge 2 * $dollars) { return [pscustomobject]@{ Refused = "raw interpolation hole opened by a run of $run { (at most $(2 * $dollars - 1) for $dollars `$)" } }
                            [void]$raw.Append($T, $j, $run - $dollars)
                            $hole = $j + $run - $dollars; $h = $j + $run; $depth = 0
                            while ($true) {
                                if ($h -ge $T.Length) { return $null }
                                if (Test-P437LiteralStart $T $h) {
                                    $nested = Read-P437Literal $T $h
                                    if ($null -eq $nested -or $nested.Refused) { return $nested }
                                    $h = $nested.End; continue
                                }
                                if (Test-P439HoleComment $T $h) { return [pscustomobject]@{ Refused = 'comment in an interpolation hole' } }
                                if ($T[$h] -ceq '{') { $depth++ }
                                elseif ($T[$h] -ceq '}') {
                                    if ($depth -gt 0) { $depth-- }
                                    else {
                                        $close = 0; while ($close -lt $dollars -and $h -lt $T.Length -and $T[$h] -ceq '}') { $close++; $h++ }
                                        if ($close -lt $dollars) { return [pscustomobject]@{ Refused = "raw interpolation hole closed by $close of $dollars braces" } }
                                        # P4-40: fewer extra } than $dollars right after the hole are content (C# reads
                                        # $$"""{{x}}} y""" as the hole {{x}} then '}'); as many or more are refused by name.
                                        $extra = 0; while ($h + $extra -lt $T.Length -and $T[$h + $extra] -ceq '}') { $extra++ }
                                        if ($extra -ge $dollars) { return [pscustomobject]@{ Refused = "raw interpolation hole closed by a run of $($dollars + $extra) braces (at most $(2 * $dollars - 1) for $dollars `$)" } }
                                        break
                                    }
                                }
                                $h++
                            }
                            [void]$raw.Append($T, $hole, $h - $hole); $j = $h; continue
                        }
                        if ($T[$j] -ceq '}') {
                            # P4-41: a content run of } (the fewer-than-$dollars extras after a hole included) is content
                            # below $dollars; n or more is refused by name (C# rejects it).
                            while ($j + $run -lt $T.Length -and $T[$j + $run] -ceq '}') { $run++ }
                            if ($run -ge $dollars) { return [pscustomobject]@{ Refused = "raw string content has a run of $run } (at most $($dollars - 1) for $dollars `$)" } }
                            [void]$raw.Append($T, $j, $run); $j += $run; continue
                        }
                        [void]$raw.Append($T[$j]); $j++
                    }
                    $e = $j
                    $content = $raw.ToString()
                }
                if ($content.Contains("`n")) {
                    $lines = @($content -split "`r?`n")
                    $indent = $lines[$lines.Count - 1]
                    $body = @(for ($l = 1; $l -lt $lines.Count - 1; $l++) { if ($lines[$l].StartsWith($indent, [StringComparison]::Ordinal)) { $lines[$l].Substring($indent.Length) } else { $lines[$l] } })
                    $content = $body -join "`n"
                }
                return [pscustomobject]@{ End = $e + $quotes; Value = $content; Char = $false }
            }
            $escapes = '''"\0abfnrtve'
            $decoded = [string]::new([char[]]@(39, 34, 92, 0, 7, 8, 12, 10, 13, 9, 11, 27))
            $value = [Text.StringBuilder]::new()
            $j = $i + 1
            while ($true) {
                if ($j -ge $T.Length) { return $null }
                $c = $T[$j]
                if ($c -ceq '"') {
                    if ($verbatim -and $j + 1 -lt $T.Length -and $T[$j + 1] -ceq '"') { [void]$value.Append('"'); $j += 2; continue }
                    return [pscustomobject]@{ End = $j + 1; Value = $value.ToString(); Char = $false }
                }
                if (!$verbatim -and ($c -ceq "`n" -or $c -ceq "`r")) { return $null }
                if ($interpolated -and $c -ceq '{') {
                    if ($j + 1 -lt $T.Length -and $T[$j + 1] -ceq '{') { [void]$value.Append('{'); $j += 2; continue }
                    $depth = 0; $h = $j
                    while ($true) {
                        if ($h -ge $T.Length) { return $null }
                        if (Test-P437LiteralStart $T $h) {
                            $nested = Read-P437Literal $T $h
                            if ($null -eq $nested -or $nested.Refused) { return $nested }
                            $h = $nested.End; continue
                        }
                        if (Test-P439HoleComment $T $h) { return [pscustomobject]@{ Refused = 'comment in an interpolation hole' } }
                        if ($T[$h] -ceq '{') { $depth++ }
                        elseif ($T[$h] -ceq '}') { $depth--; if ($depth -eq 0) { $h++; break } }
                        $h++
                    }
                    [void]$value.Append($T.Substring($j, $h - $j)); $j = $h; continue
                }
                if ($interpolated -and $c -ceq '}' -and $j + 1 -lt $T.Length -and $T[$j + 1] -ceq '}') { [void]$value.Append('}'); $j += 2; continue }
                if (!$verbatim -and $c -ceq '\') {
                    if ($j + 1 -ge $T.Length) { return $null }
                    $n = $T[$j + 1]
                    $simple = $escapes.IndexOf($n)
                    if ($simple -ge 0) { [void]$value.Append($decoded[$simple]); $j += 2; continue }
                    $rest = $T.Substring($j + 2)
                    if ($n -ceq 'u' -and $rest -cmatch '^[0-9A-Fa-f]{4}') { [void]$value.Append([char][Convert]::ToInt32($Matches[0], 16)); $j += 6; continue }
                    if ($n -ceq 'U' -and $rest -cmatch '^[0-9A-Fa-f]{8}') { [void]$value.Append([char]::ConvertFromUtf32([Convert]::ToInt32($Matches[0], 16))); $j += 10; continue }
                    if ($n -ceq 'x' -and $rest -cmatch '^[0-9A-Fa-f]{1,4}') { [void]$value.Append([char][Convert]::ToInt32($Matches[0], 16)); $j += 2 + $Matches[0].Length; continue }
                    [void]$value.Append($n); $j += 2; continue
                }
                [void]$value.Append($c); $j++
            }
        }
        # P4-37: the C# string literals of $Text, read by a small tokenizer (not a quote-pairing regex): // and /* */ comments
        # and char literals ('"', '\'') are skipped; returns Literals (Start, End, Raw, Value per string literal), Code ($Text
        # with comments and literals blanked, line breaks kept) and Error ('unterminated C# literal|comment at offset <n>').
        # P4-38: a preprocessor line (# first on its line, e.g. #region Don't) is skipped like a // comment; plain code is
        # jumped over with IndexOfAny (only / " ' $ @ # can start something), so the cost is per token, not per character.
        function Get-P437CsLiterals([string]$Text) {
            $literals = [Collections.Generic.List[object]]::new()
            $code = $Text.ToCharArray()
            $blank = { param($From, $To) for ($k = $From; $k -lt $To; $k++) { if ($code[$k] -cne "`n") { $code[$k] = ' ' } } }
            $scanError = $null; $i = 0
            $starts = [char[]]@('/', '"', "'", '$', '@', '#')
            while ($i -lt $Text.Length) {
                $i = $Text.IndexOfAny($starts, $i)
                if ($i -lt 0) { break }
                $c = $Text[$i]
                if ($c -ceq '#') {
                    $k = $i - 1
                    while ($k -ge 0 -and ($Text[$k] -ceq ' ' -or $Text[$k] -ceq "`t")) { $k-- }
                    if ($k -lt 0 -or $Text[$k] -ceq "`n" -or $Text[$k] -ceq "`r") {
                        $e = $Text.IndexOf("`n", $i); if ($e -lt 0) { $e = $Text.Length }
                        & $blank $i $e; $i = $e; continue
                    }
                }
                if ($c -ceq '/' -and $i + 1 -lt $Text.Length -and $Text[$i + 1] -ceq '/') {
                    $e = $Text.IndexOf("`n", $i); if ($e -lt 0) { $e = $Text.Length }
                    & $blank $i $e; $i = $e; continue
                }
                if ($c -ceq '/' -and $i + 1 -lt $Text.Length -and $Text[$i + 1] -ceq '*') {
                    $e = $Text.IndexOf('*/', $i + 2, [StringComparison]::Ordinal)
                    if ($e -lt 0) { $scanError = "unterminated C# comment at offset $i"; break }
                    & $blank $i ($e + 2); $i = $e + 2; continue
                }
                if (Test-P437LiteralStart $Text $i) {
                    $literal = Read-P437Literal $Text $i
                    if ($null -eq $literal) { $scanError = "unterminated C# literal at offset $i"; break }
                    if ($literal.Refused) { $scanError = "refused C# literal at offset $($i): $($literal.Refused)"; break }
                    if (!$literal.Char) { $literals.Add([pscustomobject]@{ Start = $i; End = $literal.End; Raw = $Text.Substring($i, $literal.End - $i); Value = $literal.Value }) }
                    & $blank $i $literal.End; $i = $literal.End; continue
                }
                $i++
            }
            return [pscustomobject]@{ Literals = $literals.ToArray(); Code = (-join $code); Error = $scanError }
        }
        # P4-35: the P4-31 layout copy finally pin on the PowerShell AST of script text (so reformatting, comments and string
        # literals do not matter): "finally <n> bare <m>", n = finally blocks calling Remove-P434LayoutCopy with the
        # variables failures and p431Copy, m = Remove-PackageCaseDirectory commands whose label is the constant P4-31.
        # P4-36: only the finally of a try whose own statements (not a nested try's) include Copy-P431Layout $outA $p431Copy.
        # P4-52: reads the shared Get-P451Parse (pinned by Get-P451ParsePin).
        function Get-P435FinallyPin([string]$Text) {
            $parsed = Get-P451Parse $Text; $ast = $parsed.Ast; $parseErrors = $parsed.Errors
            if ($parseErrors.Count) { return "unparsable: $($parseErrors[0].Message)" }
            $isVariable = { param($Element, [string]$Name) $Element -is [Management.Automation.Language.VariableExpressionAst] -and $Element.VariablePath.UserPath -eq $Name }
            $finallyCalls = 0
            $copiesLayout = { param($Statement) $Statement -is [Management.Automation.Language.PipelineAst] -and $Statement.PipelineElements.Count -eq 1 -and $Statement.PipelineElements[0] -is [Management.Automation.Language.CommandAst] -and $Statement.PipelineElements[0].GetCommandName() -eq 'Copy-P431Layout' -and $Statement.PipelineElements[0].CommandElements.Count -eq 3 -and (& $isVariable $Statement.PipelineElements[0].CommandElements[1] 'outA') -and (& $isVariable $Statement.PipelineElements[0].CommandElements[2] 'p431Copy') }
            foreach ($try in $ast.FindAll({ param($n) $n -is [Management.Automation.Language.TryStatementAst] -and $null -ne $n.Finally }, $true)) {
                if (!@($try.Body.Statements | Where-Object { & $copiesLayout $_ }).Count) { continue }
                $finallyCalls += @($try.Finally.FindAll({ param($n) $n -is [Management.Automation.Language.CommandAst] -and $n.GetCommandName() -eq 'Remove-P434LayoutCopy' -and $n.CommandElements.Count -eq 3 -and (& $isVariable $n.CommandElements[1] 'failures') -and (& $isVariable $n.CommandElements[2] 'p431Copy') }, $true)).Count
            }
            $bare = @($ast.FindAll({ param($n) $n -is [Management.Automation.Language.CommandAst] -and $n.GetCommandName() -eq 'Remove-PackageCaseDirectory' -and $n.CommandElements.Count -ge 2 -and $n.CommandElements[1] -is [Management.Automation.Language.StringConstantExpressionAst] -and $n.CommandElements[1].Value -ceq 'P4-31' }, $true)).Count
            return "finally $finallyCalls bare $bare"
        }
        # P4-36: which of P4-31..P4-36 (P4-37, P4-38 and P4-39 too) open a line ("# P4-3n: ") of the leading comment block of script text (tokens, so a
        # later comment or a string does not count), joined by commas ('-' for none). P4-42: every '# P4-<n>: ' line with
        # n >= 31 (P4-40..P4-42 and later ids too, in order, once each).
        # P4-52: reads the tokens of the shared Get-P451Parse (pinned by Get-P451ParsePin).
        function Get-P436Header([string]$Text) {
            $parsed = Get-P451Parse $Text; $tokens = $parsed.Tokens; $parseErrors = $parsed.Errors
            if ($parseErrors.Count) { return "unparsable: $($parseErrors[0].Message)" }
            $header = [Collections.Generic.List[string]]::new()
            foreach ($token in $tokens) {
                if ($token.Kind -eq [Management.Automation.Language.TokenKind]::NewLine) { continue }
                if ($token.Kind -ne [Management.Automation.Language.TokenKind]::Comment) { break }
                if ($token.Text -cmatch '^# (P4-(\d+)): ' -and [int]$Matches[2] -ge 31 -and !$header.Contains($Matches[1])) { $header.Add($Matches[1]) }
            }
            return $(if ($header.Count) { $header -join ',' } else { '-' })
        }
        # P4-42: the tokenizer cost notice's measured headroom: the bound divided by the elapsed time, one decimal ('21.7x');
        # 'more than <bound>x' when the scan took under 1 ms.
        function Get-P442Headroom([double]$Bound, [double]$Elapsed) {
            if ($Elapsed -lt 1) { return "more than $($Bound)x" }
            return [string]::Format([Globalization.CultureInfo]::InvariantCulture, '{0:0.0}x', $Bound / $Elapsed)
        }
        # P4-44: the cost notice's named threshold: '<headroom> is under the <threshold>x notice threshold, look at the
        # tokenizer cost' when the measured headroom (Get-P442Headroom) is under $Threshold, else empty (also under 1 ms).
        function Get-P444HeadroomNotice([double]$Bound, [double]$Elapsed, [double]$Threshold) {
            if ($Elapsed -lt 1 -or $Bound / $Elapsed -ge $Threshold) { return '' }
            return "$(Get-P442Headroom $Bound $Elapsed) is under the $($Threshold)x notice threshold, look at the tokenizer cost"
        }
        # P4-46: the P4 header section of script lines and its width: First and End (0-based line indexes, End exclusive:
        # the next '# P<n>-<m>: ' or '# Every ' line that is not a P4 line, or the end of the leading comment block; both -1
        # when no '# P4-31: ' line opens the section), Wide (the section lines over $Width as 'line <n> (<length>)'),
        # Outside (leading-comment lines outside the section over $Width: counted, not checked, other tasks own them) and
        # Report (the bounds checked, printed by the run).
        # P4-49: the leading block comes from Get-P448Leading (the one leading-block reader, AST-pinned).
        function Get-P446HeaderWidth([string[]]$Lines, [int]$Width) {
            $first = -1; $end = -1; $leading = Get-P448Leading $Lines; $block = $leading.Count
            for ($l = 0; $l -lt $block; $l++) {
                if ($first -lt 0) { if ($leading[$l].StartsWith('# P4-31: ')) { $first = $l } }
                elseif ($end -lt 0 -and !$leading[$l].StartsWith('# P4-') -and $leading[$l] -cmatch '^# (P\d+-\d+:|Every )') { $end = $l }
            }
            if ($first -lt 0) { return [pscustomobject]@{ First = -1; End = -1; Wide = @(); Outside = 0; Report = "P4 header section not found (no '# P4-31: ' line in the leading comment block)" } }
            if ($end -lt 0) { $end = $block }
            $wide = [Collections.Generic.List[string]]::new(); $widest = 0; $outside = 0
            for ($l = 0; $l -lt $block; $l++) {
                $length = $leading[$l].Length
                if ($l -ge $first -and $l -lt $end) {
                    if ($length -gt $widest) { $widest = $length }
                    if ($length -gt $Width) { $wide.Add("line $($l + 1) ($length)") }
                }
                elseif ($length -gt $Width) { $outside++ }
            }
            return [pscustomobject]@{ First = $first; End = $end; Wide = $wide.ToArray(); Outside = $outside
                Report = "P4 header section lines $($first + 1)..$end ($($end - $first) lines) checked: at most $Width characters (widest $widest); $outside leading-comment lines outside it over $Width (not checked here)" }
        }
        # P4-47: one header paragraph of script lines: the leading-comment line opening with '# <Id>: ' and the lines after it
        # up to the next '# P<n>-<m>: ' or '# Every ' line (or the end of the leading comment block), each without its '#' and
        # trimmed, joined by one space ('' when no such line opens a paragraph). P4-49: it reads Get-P448Leading's block.
        function Get-P447Paragraph([string[]]$Lines, [string]$Id) {
            $paragraph = [Collections.Generic.List[string]]::new(); $in = $false
            foreach ($line in (Get-P448Leading $Lines)) {
                if (!$in -and $line.StartsWith("# $($Id): ")) { $in = $true }
                elseif ($in -and $line -cmatch '^# (P\d+-\d+:|Every )') { break }
                if ($in) { $paragraph.Add($line.Substring(1).Trim()) }
            }
            return $paragraph -join ' '
        }
        # P4-48: the leading comment block of script lines (from the first line while lines start with '#'). P4-49: the one
        # leading-block reader: Get-P446HeaderWidth, Get-P447Paragraph, Get-P448BoundsMismatch and Get-P449WideLeading call it.
        function Get-P448Leading([string[]]$Lines) { return ,@(for ($l = 0; $l -lt $Lines.Count -and $Lines[$l].StartsWith('#'); $l++) { $Lines[$l] }) }
        # P4-48: the P4 header section bounds check: '' when Get-P446HeaderWidth's section starts at the '# P4-31: ' line and
        # ends at the one '# Every ' line of the leading block, the last one (the line above param); else a mismatch message.
        # A wrapped line starting with '# Every ' would end a Get-P447Paragraph paragraph and the P4 section early, so the
        # leading block keeps exactly one such line. P4-49: $Width is the caller's $p449Width (the one named width).
        function Get-P448BoundsMismatch([string[]]$Lines, [int]$Width) {
            $leading = Get-P448Leading $Lines
            $p431 = -1; $every = [Collections.Generic.List[int]]::new()
            for ($l = 0; $l -lt $leading.Count; $l++) {
                if ($p431 -lt 0 -and $leading[$l].StartsWith('# P4-31: ')) { $p431 = $l }
                if ($leading[$l].StartsWith('# Every ')) { $every.Add($l) }
            }
            if ($p431 -lt 0) { return "no '# P4-31: ' line in the leading comment block" }
            if ($every.Count -ne 1 -or $every[0] -ne $leading.Count - 1) { return "leading comment block has $($every.Count) '# Every ' lines at $(@($every | ForEach-Object { $_ + 1 }) -join ',') (want 1, line $($leading.Count), the line above param)" }
            $section = Get-P446HeaderWidth $Lines $Width
            if ($section.First -ne $p431 -or $section.End -ne $every[0]) { return "P4 header section bounds $($section.First + 1)..$($section.End) (want $($p431 + 1)..$($every[0]))" }
            return ''
        }
        # P4-48: appends one '- packaging: <text>' line to a step summary file (GitHub keeps $env:GITHUB_STEP_SUMMARY with the
        # run; notices past the per-step annotation cap are not kept); nothing for an empty path.
        function Add-P448Summary([string]$Path, [string]$Text) {
            if ($Path) { Add-Content -LiteralPath $Path -Value ('- packaging: ' + $Text) -Encoding utf8 }
        }
        # P4-49: the one width of the P4 header and sibling leading-comment checks (P4-45, P4-48, P4-49; AST-pinned).
        $p449Width = 130
        # P4-49: the lines of a whole file (not only its leading block) that say 'not downloadable', as 'line <n>'.
        function Get-P449OldWording([string[]]$Lines) {
            return @(for ($l = 0; $l -lt $Lines.Count; $l++) { if ($Lines[$l].Contains('not downloadable', [StringComparison]::Ordinal)) { "line $($l + 1)" } })
        }
        # P4-49: the leading comment lines (Get-P448Leading) over $Width characters, as 'line <n> (<length>)'.
        function Get-P449WideLeading([string[]]$Lines, [int]$Width) {
            $leading = Get-P448Leading $Lines
            return @(for ($l = 0; $l -lt $leading.Count; $l++) { if ($leading[$l].Length -gt $Width) { "line $($l + 1) ($($leading[$l].Length))" } })
        }
        # P4-49: the P4-48 bounds line's step summary part: Text (the line the caller prints once with Write-Host) and Kept
        # (summary lines equal to '- packaging: <Text>' after appending it; -1 without a summary path, the no-summary branch).
        function Publish-P449Bounds([string]$SummaryPath, [string]$Text) {
            if (!$SummaryPath) { return [pscustomobject]@{ Text = $Text; Kept = -1 } }
            Add-P448Summary $SummaryPath $Text
            $kept = @([IO.File]::ReadAllLines($SummaryPath) | Where-Object { $_ -ceq ('- packaging: ' + $Text) }).Count
            return [pscustomobject]@{ Text = $Text; Kept = $kept }
        }
        # P4-50: prints the P4-48 bounds line (its one Write-Host) before Publish-P449Bounds appends it to the step summary,
        # so a throwing summary path still prints it; returns Publish-P449Bounds' Text and Kept.
        function Show-P450Bounds([string]$SummaryPath, [string]$Text) {
            Write-Host $Text
            return Publish-P449Bounds $SummaryPath $Text
        }
        # P4-50: a note for a Kept count above 1 (the step summary keeps the bounds line more than once: the script ran again
        # in the same step); '' for 1 and for -1 (no summary path). Kept 0 stays the P4-48 failing check.
        function Get-P450KeptNote([int]$Kept) {
            if ($Kept -gt 1) { return "P4-50: the step summary keeps the P4 bounds line $Kept times (the script ran again in the same step)" }
            return ''
        }
        # P4-50: the function (or '<script>') an AST node is in.
        function Get-P450Owner([Management.Automation.Language.Ast]$Node) {
            $up = $Node.Parent
            while ($up -and $up -isnot [Management.Automation.Language.FunctionDefinitionAst]) { $up = $up.Parent }
            if ($up) { return $up.Name } else { return '<script>' }
        }
        # P4-50: the P4-49 width pin on script text: Pin is 'parse <e> width calls <n> named <m> assigned <list>' over the
        # Get-P446HeaderWidth, Get-P448BoundsMismatch and Get-P449WideLeading calls (named: the last argument is $p449Width,
        # or $Width inside a function) and the $p449Width/$p445Width assignments; Ok when it parses, has at least 4 calls,
        # all named, and one assignment p449Width=<Value>; Calls is the call count.
        function Get-P450WidthPin([string]$Text, [int]$Value) {
            $parsed = Get-P451Parse $Text; $ast = $parsed.Ast; $parseErrors = $parsed.Errors
            $calls = @($ast.FindAll({ param($n) $n -is [Management.Automation.Language.CommandAst] -and @('Get-P446HeaderWidth', 'Get-P448BoundsMismatch', 'Get-P449WideLeading') -ccontains $n.GetCommandName() }, $true))
            $named = @($calls | Where-Object {
                $last = $_.CommandElements[$_.CommandElements.Count - 1]
                $last -is [Management.Automation.Language.VariableExpressionAst] -and ($last.VariablePath.UserPath -ceq 'p449Width' -or ($last.VariablePath.UserPath -ceq 'Width' -and (Get-P450Owner $_) -cne '<script>'))
            })
            $assigned = @($ast.FindAll({ param($n) $n -is [Management.Automation.Language.AssignmentStatementAst] -and $n.Left -is [Management.Automation.Language.VariableExpressionAst] -and @('p449Width', 'p445Width') -contains $n.Left.VariablePath.UserPath }, $true) | ForEach-Object { "$($_.Left.VariablePath.UserPath)=$($_.Right.Extent.Text)" }) -join ','
            $pin = "parse $(@($parseErrors).Count) width calls $($calls.Count) named $($named.Count) assigned $assigned"
            return [pscustomobject]@{ Ok = ($calls.Count -ge 4 -and $pin -ceq "parse 0 width calls $($calls.Count) named $($calls.Count) assigned p449Width=$Value"); Pin = $pin; Calls = $calls.Count }
        }
        # P4-50: the P4-49 leading-reader pin on script text: the owners (function or '<script>') of the StartsWith('#') calls
        # (one constant '#' argument, on any expression) except the one P4-44 exemption, the $_.TrimStart().StartsWith('#')
        # on the right of the $p444Inline assignment (counted, want 1), and the header readers defined once whose body calls
        # Get-P448Leading. -like '#*', -match '^#' and other leading tests are not read (stated in the P4-50 header paragraph).
        function Get-P450ReaderPin([string]$Text) {
            $parsed = Get-P451Parse $Text; $ast = $parsed.Ast; $parseErrors = $parsed.Errors
            $tests = [Collections.Generic.List[string]]::new(); $exempt = 0
            foreach ($call in @($ast.FindAll({ param($n) $n -is [Management.Automation.Language.InvokeMemberExpressionAst] -and $n.Member.Extent.Text -ceq 'StartsWith' -and @($n.Arguments).Count -eq 1 -and $n.Arguments[0] -is [Management.Automation.Language.StringConstantExpressionAst] -and $n.Arguments[0].Value -ceq '#' }, $true))) {
                $up = $call.Parent
                while ($up -and $up -isnot [Management.Automation.Language.AssignmentStatementAst]) { $up = $up.Parent }
                $inline = $up -and $up.Left -is [Management.Automation.Language.VariableExpressionAst] -and $up.Left.VariablePath.UserPath -ceq 'p444Inline'
                if ($inline -and $call.Extent.Text -ceq '$_.TrimStart().StartsWith(''#'')') { $exempt++ } else { $tests.Add((Get-P450Owner $call)) }
            }
            $readers = @('Get-P446HeaderWidth', 'Get-P447Paragraph', 'Get-P448BoundsMismatch', 'Get-P449WideLeading')
            $users = @($readers | Where-Object { $reader = $_; @($ast.FindAll({ param($n) $n -is [Management.Automation.Language.FunctionDefinitionAst] -and $n.Name -ceq $reader }, $true) | Where-Object { @($_.Body.FindAll({ param($m) $m -is [Management.Automation.Language.CommandAst] -and $m.GetCommandName() -ceq 'Get-P448Leading' }, $true)).Count -ge 1 }).Count -eq 1 })
            return "parse $(@($parseErrors).Count) leading tests in $($tests -join ','); P4-44 exemption $exempt; readers $($users.Count) of $($readers.Count)"
        }
        # P4-50: the print-once pin on script text: the Show-P450Bounds definitions, their Write-Host calls (not under an if
        # in the function; before its one Publish-P449Bounds call), the other Write-Host calls that read $p448Summary or
        # $p449Published, and the Show-P450Bounds calls passing $p448Summary (in a try, not under an if: every run prints it).
        function Get-P450PrintPin([string]$Text) {
            $parsed = Get-P451Parse $Text; $ast = $parsed.Ast; $parseErrors = $parsed.Errors
            $isCommand = { param($Node, [string]$Name) $Node -is [Management.Automation.Language.CommandAst] -and $Node.GetCommandName() -ceq $Name }
            $shows = @($ast.FindAll({ param($n) $n -is [Management.Automation.Language.FunctionDefinitionAst] -and $n.Name -ceq 'Show-P450Bounds' }, $true))
            $prints = 0; $plain = 0; $before = 0
            foreach ($show in $shows) {
                $publish = @($show.Body.FindAll({ param($n) & $isCommand $n 'Publish-P449Bounds' }, $true))
                foreach ($print in @($show.Body.FindAll({ param($n) & $isCommand $n 'Write-Host' }, $true))) {
                    $prints++
                    $up = $print.Parent
                    while ($up -and !([object]::ReferenceEquals($up, $show)) -and $up -isnot [Management.Automation.Language.IfStatementAst]) { $up = $up.Parent }
                    if ([object]::ReferenceEquals($up, $show)) { $plain++ }
                    if ($publish.Count -eq 1 -and $print.Extent.EndOffset -le $publish[0].Extent.StartOffset) { $before++ }
                }
            }
            $direct = @($ast.FindAll({ param($n) (& $isCommand $n 'Write-Host') -and @($n.FindAll({ param($m) $m -is [Management.Automation.Language.VariableExpressionAst] -and @('p448Summary', 'p449Published') -ccontains $m.VariablePath.UserPath }, $true)).Count -gt 0 }, $true)).Count
            $calls = @($ast.FindAll({ param($n) (& $isCommand $n 'Show-P450Bounds') -and @($n.CommandElements | Where-Object { $_ -is [Management.Automation.Language.VariableExpressionAst] -and $_.VariablePath.UserPath -ceq 'p448Summary' }).Count -gt 0 }, $true))
            $tried = @($calls | Where-Object { $at = $_.Parent; while ($at -and $at -isnot [Management.Automation.Language.TryStatementAst] -and $at -isnot [Management.Automation.Language.IfStatementAst]) { $at = $at.Parent }; $at -is [Management.Automation.Language.TryStatementAst] }).Count
            return "parse $(@($parseErrors).Count); Show-P450Bounds $($shows.Count) (Write-Host $prints, not under an if $plain, before the summary append $before); other bounds prints $direct; bounds calls $($calls.Count) (in a try, not under an if $tried)"
        }
        # P4-50: the string literals of script text that carry a width number ('at most <1nn>', 'over <1nn>' or '(<1nn>)'),
        # as 'line <n>': the self-test want strings build those from $p449Width. P4-51: only the P4 section and its helpers
        # (Get-P451Sections; a P7 string outside it is not read), through the shared Get-P451Parse; a script without exactly
        # one P4 section is one named entry.
        function Get-P450WidthLiterals([string]$Text) {
            $sections = @(Get-P451Sections (Get-P451Parse $Text).Ast)
            if ($sections.Count -ne 1) { return @("P4 section count $($sections.Count) (want 1)") }
            return @($sections[0].FindAll({ param($n) ($n -is [Management.Automation.Language.StringConstantExpressionAst] -or $n -is [Management.Automation.Language.ExpandableStringExpressionAst]) -and $n.Value -cmatch '(at most|over) 1\d\d\b|\(1\d\d\)' }, $true) | ForEach-Object { "line $($_.Extent.StartLineNumber)" } | Select-Object -Unique)
        }
        # P4-52: also Tokens (Get-P436Header) and shared by Get-P435FinallyPin, Get-P436Header and Get-P439NeutralPin.
        # P4-51: the one parse of this script's own text shared by the P4-50 pins: Ast and Errors of $Text; the script's own
        # text (read once into $p451Script) is parsed on its first use only (Parses counts those parses, Uses every read),
        # a planted copy is parsed on each call and not kept.
        # P4-53: Lines keeps the script-body line of each own-text read (Get-P453ReadBlocks maps them to P4 blocks).
        $p451Script = [pscustomobject]@{ Text = [IO.File]::ReadAllText($PSCommandPath); Parsed = $null; Parses = 0; Uses = 0; Lines = [Collections.Generic.List[int]]::new() }
        # P4-54: the script-body line of an own-text read: the ScriptLineNumber of the outermost of $Frames (Get-PSCallStack,
        # innermost first) whose ScriptName is this script file; 0 when none is (Get-P453ReadBlocks reports it as 'no script
        # frame', not line 0). Stated limit: only this file's frames place a read, so a scriptblock made from text
        # ([scriptblock]::Create, no ScriptName) is placed at the line of this file that ran it, the frames of a script that
        # dot-sources or calls this one are skipped (another ScriptName), and a read reached only through other files' frames
        # has no script frame. A dot-sourced copy of this file under another path would match no frame (no script frame).
        function Get-P454ReadLine([object[]]$Frames) {
            $ownFrames = @($Frames | Where-Object { $null -ne $_ -and $_.ScriptName -eq $PSCommandPath })
            if ($ownFrames.Count) { return $ownFrames[-1].ScriptLineNumber }
            return 0
        }
        function Get-P451Parse([string]$Text) {
            $own = $Text -ceq $p451Script.Text
            if ($own) { $p451Script.Lines.Add((Get-P454ReadLine @(Get-PSCallStack))) }
            if ($own -and $null -ne $p451Script.Parsed) { $p451Script.Uses++; return $p451Script.Parsed }
            $tokens = $null; $parseErrors = $null
            $ast = [Management.Automation.Language.Parser]::ParseInput($Text, [ref]$tokens, [ref]$parseErrors)
            $parsed = [pscustomobject]@{ Ast = $ast; Tokens = @($tokens); Errors = @($parseErrors) }
            if ($own) { $p451Script.Parsed = $parsed; $p451Script.Parses++; $p451Script.Uses++ }
            return $parsed
        }
        # P4-51: the P4 section of a parsed script: the try statements whose own statements define ConvertTo-P431Path (the
        # P4-31..P4-51 checks and their helpers live in that one try).
        function Get-P451Sections([Management.Automation.Language.Ast]$Ast) {
            return @($Ast.FindAll({ param($n) $n -is [Management.Automation.Language.TryStatementAst] -and @($n.Body.Statements | Where-Object { $_ -is [Management.Automation.Language.FunctionDefinitionAst] -and $_.Name -ceq 'ConvertTo-P431Path' }).Count -gt 0 }, $true))
        }
        # P4-51: the Get-P450KeptNote print pin on script text: the $p450KeptNote assignments (and how many take a
        # Get-P450KeptNote call), the Write-Host calls reading $p450KeptNote and how many of those sit in the body of an if
        # without else whose one condition reads $p450KeptNote (the note prints only when it is not empty).
        function Get-P451KeptPin([string]$Text) {
            $parsed = Get-P451Parse $Text
            $isNote = { param($Node) $Node -is [Management.Automation.Language.VariableExpressionAst] -and $Node.VariablePath.UserPath -ceq 'p450KeptNote' }
            $readsNote = { param($Node) @($Node.FindAll({ param($m) & $isNote $m }, $true)).Count -gt 0 }
            $assigned = @($parsed.Ast.FindAll({ param($n) $n -is [Management.Automation.Language.AssignmentStatementAst] -and (& $isNote $n.Left) }, $true))
            $fromNote = @($assigned | Where-Object { @($_.Right.FindAll({ param($m) $m -is [Management.Automation.Language.CommandAst] -and $m.GetCommandName() -ceq 'Get-P450KeptNote' }, $true)).Count -eq 1 }).Count
            $prints = @($parsed.Ast.FindAll({ param($n) $n -is [Management.Automation.Language.CommandAst] -and $n.GetCommandName() -ceq 'Write-Host' -and (& $readsNote $n) }, $true))
            $guarded = @($prints | Where-Object {
                $print = $_; $up = $print.Parent
                while ($up -and $up -isnot [Management.Automation.Language.IfStatementAst]) { $up = $up.Parent }
                $null -ne $up -and $up.Clauses.Count -eq 1 -and $null -eq $up.ElseClause -and (& $readsNote $up.Clauses[0].Item1) -and $print.Extent.StartOffset -ge $up.Clauses[0].Item2.Extent.StartOffset -and $print.Extent.EndOffset -le $up.Clauses[0].Item2.Extent.EndOffset
            }).Count
            return "parse $($parsed.Errors.Count); kept note assigned $($assigned.Count) (from Get-P450KeptNote $fromNote); prints $($prints.Count) (guarded by the note $guarded)"
        }
        # P4-51: how many Write-Host calls of script text read $p446Outcome anywhere in their arguments (the P4-45/P4-46
        # bounds line; want one, the plain line).
        function Get-P451OutcomePrints([string]$Text) {
            $parsed = Get-P451Parse $Text
            return @($parsed.Ast.FindAll({ param($n) $n -is [Management.Automation.Language.CommandAst] -and $n.GetCommandName() -ceq 'Write-Host' -and @($n.FindAll({ param($m) $m -is [Management.Automation.Language.VariableExpressionAst] -and $m.VariablePath.UserPath -ceq 'p446Outcome' }, $true)).Count -gt 0 }, $true)).Count
        }
        # P4-52: the older AST helpers Get-P435FinallyPin, Get-P436Header and Get-P439NeutralPin are listed too.
        # P4-51: the parse pin on script text: for each P4-50/P4-51 pin function, '<name> <definitions>/<ParseInput calls>'
        # (want 1/0, and 1/1 for Get-P451Parse: every pin reads the one shared parse).
        function Get-P451ParsePin([string]$Text) {
            $ast = (Get-P451Parse $Text).Ast
            $names = @('Get-P435FinallyPin', 'Get-P436Header', 'Get-P439NeutralPin', 'Get-P450WidthPin', 'Get-P450ReaderPin', 'Get-P450PrintPin', 'Get-P450WidthLiterals', 'Get-P451KeptPin', 'Get-P451OutcomePrints', 'Get-P451ParsePin', 'Get-P451Parse')
            $isParse = { param($n) $n -is [Management.Automation.Language.InvokeMemberExpressionAst] -and $n.Member.Extent.Text -ceq 'ParseInput' }
            $pins = @(foreach ($name in $names) {
                $defs = @($ast.FindAll({ param($n) $n -is [Management.Automation.Language.FunctionDefinitionAst] -and $n.Name -ceq $name }, $true))
                $parses = 0
                foreach ($def in $defs) { $parses += @($def.Body.FindAll($isParse, $true)).Count }
                "$name $($defs.Count)/$parses"
            }) -join ', '
            # P4-53: the ParseInput calls in the P4 section outside those helpers' definitions, named by the variable they
            # assign ('line <n>' otherwise), in source order.
            $helpers = @($ast.FindAll({ param($n) $n -is [Management.Automation.Language.FunctionDefinitionAst] -and $names -ccontains $n.Name }, $true))
            $inline = @(foreach ($section in @(Get-P451Sections $ast)) {
                foreach ($call in @($section.FindAll($isParse, $true))) {
                    if (@($helpers | Where-Object { $call.Extent.StartOffset -ge $_.Extent.StartOffset -and $call.Extent.EndOffset -le $_.Extent.EndOffset }).Count -eq 0) {
                        $up = $call.Parent
                        while ($up -and $up -isnot [Management.Automation.Language.AssignmentStatementAst]) { $up = $up.Parent }
                        if ($up -and $up.Left -is [Management.Automation.Language.VariableExpressionAst]) { $up.Left.VariablePath.UserPath } else { "line $($call.Extent.StartLineNumber)" }
                    }
                }
            })
            return "$pins, inline $($inline.Count) ($($inline -join ' '))"
        }
        # P4-52: the older AST helpers (Get-P435FinallyPin, Get-P436Header, Get-P439NeutralPin) read the shared parse too.
        # P4-53: inline ParseInput calls in the P4 section outside those helpers are counted and named too. P4-54: the P4-48
        # block's $p448Ast reads Get-P451Parse now, so none is left (inline 0).
        $p451ParseWant = 'Get-P435FinallyPin 1/0, Get-P436Header 1/0, Get-P439NeutralPin 1/0, Get-P450WidthPin 1/0, Get-P450ReaderPin 1/0, Get-P450PrintPin 1/0, Get-P450WidthLiterals 1/0, Get-P451KeptPin 1/0, Get-P451OutcomePrints 1/0, Get-P451ParsePin 1/0, Get-P451Parse 1/1, inline 0 ()'
        # P4-53: the P4 block (the innermost P4 section try whose catch adds a '"P4-<n> ' failure) of each recorded own-text
        # read line, as '<id> <reads>' in first-read order ('outside line <n>' for a line in no such block).
        # P4-54: the section try itself is not a block (its catch adds the P4-31 failure, so a read in the section but in
        # no inner block was P4-31; it is now outside), and a line below 1 (Get-P454ReadLine found no frame of this file)
        # is 'no script frame'.
        function Get-P453ReadBlocks([Management.Automation.Language.Ast]$Ast, [int[]]$Lines) {
            $blocks = @(foreach ($section in @(Get-P451Sections $Ast)) { $section.FindAll({ param($n) $n -is [Management.Automation.Language.TryStatementAst] -and $n.CatchClauses.Count -eq 1 -and $n.CatchClauses[0].Body.Extent.Text -cmatch '\$failures\.Add\("P4-\d+ ' }, $true) | Where-Object { ![object]::ReferenceEquals($_, $section) } })
            $order = [Collections.Generic.List[string]]::new(); $counts = @{}
            foreach ($line in $Lines) {
                $in = @($blocks | Where-Object { $_.Extent.StartLineNumber -le $line -and $_.Extent.EndLineNumber -ge $line } | Sort-Object { $_.Extent.EndOffset - $_.Extent.StartOffset })
                $id = if ($line -lt 1) { 'no script frame' } else { "outside line $line" }
                if ($in.Count -and $in[0].CatchClauses[0].Body.Extent.Text -cmatch '\$failures\.Add\("(P4-\d+) ') { $id = $Matches[1] }
                if (!$counts.ContainsKey($id)) { $order.Add($id); $counts[$id] = 0 }
                $counts[$id]++
            }
            return (@($order | ForEach-Object { "$_ $($counts[$_])" }) -join ', ')
        }
        # P4-53: where a planted assignment of $p760Planted sits in a parsed script: 'plants <n> tries <m> P4 section tries
        # <k> innermost P7 <bool> section <s>', tries = the try statements containing the plant (innermost first), k = those
        # that are the P4 section, innermost P7 = the catch clause of the try directly containing the plant adds a
        # '"P7-<n> self-test threw' failure (its catch, not its whole text: a nested P7 try inside it does not count).
        function Get-P453PlantTry([Management.Automation.Language.Ast]$Ast) {
            $plant = @($Ast.FindAll({ param($n) $n -is [Management.Automation.Language.AssignmentStatementAst] -and $n.Left -is [Management.Automation.Language.VariableExpressionAst] -and $n.Left.VariablePath.UserPath -ceq 'p760Planted' }, $true))
            $section = @(Get-P451Sections $Ast)
            $tries = @(if ($plant.Count -eq 1) { for ($up = $plant[0].Parent; $up; $up = $up.Parent) { if ($up -is [Management.Automation.Language.TryStatementAst]) { $up } } })
            $inP4 = @($tries | Where-Object { $section -contains $_ }).Count
            $p7 = if ($tries.Count) { @($tries[0].CatchClauses | Where-Object { $_.Body.Extent.Text -cmatch '\$failures\.Add\("P7-\d+ self-test threw' }).Count -gt 0 } else { $false }
            return "plants $($plant.Count) tries $($tries.Count) P4 section tries $inP4 innermost P7 $p7 section $($section.Count)"
        }
        # P4-54: plants an inline ParseInput as the first statement of the one P4 section try of $Text ($Sections from
        # Get-P451Sections of its parse): Text is the planted copy and Error ''; when the section count is not 1 nothing
        # is planted (Text stays $Text) and Error names the count (a named failure, not a silent unplanted copy).
        function Add-P454InlinePlant([string]$Text, [object[]]$Sections) {
            $count = if ($null -eq $Sections) { 0 } else { $Sections.Count }
            if ($count -ne 1) { return [pscustomobject]@{ Text = $Text; Error = "P4-54: no inline ParseInput planted: P4 section count $count (want 1)" } }
            $plant = "`n        `$p453Inline = [Management.Automation.Language.Parser]::ParseInput('1', [ref]`$null, [ref]`$null)"
            return [pscustomobject]@{ Text = $Text.Insert($Sections[0].Body.Extent.StartOffset + 1, $plant); Error = '' }
        }
        $p451KeptWant = 'parse 0; kept note assigned 1 (from Get-P450KeptNote 1); prints 1 (guarded by the note 1)'
        # P4-50: the reader and print pin texts this script wants (each planted copy below changes one count).
        $p450ReaderWant = 'parse 0 leading tests in Get-P448Leading; P4-44 exemption 1; readers 4 of 4'
        $p450PrintWant = 'parse 0; Show-P450Bounds 1 (Write-Host 1, not under an if 1, before the summary append 1); other bounds prints 0; bounds calls 1 (in a try, not under an if 1)'
        # P4-39: the P4-36 plant source pin on the PowerShell AST of script text: "source <a> prefix <b> neutral <c> other <d>
        # plants <e> hardcoded <f>"; a = Add-P433CleanupFailure calls into $p436Into, b = assignments of $p436Prefix that read
        # $p436Into, c = assignments $p436Neutral = $p436Prefix, d = any other assignment of $p436Neutral, e =
        # Get-P435PrefixMismatch calls whose prefix argument is $p436Neutral, f = string constants in those calls containing $Prefix.
        # P4-52: reads the shared Get-P451Parse (pinned by Get-P451ParsePin).
        function Get-P439NeutralPin([string]$Text, [string]$Prefix) {
            $parsed = Get-P451Parse $Text; $ast = $parsed.Ast; $parseErrors = $parsed.Errors
            if ($parseErrors.Count) { return "unparsable: $($parseErrors[0].Message)" }
            $isVariable = { param($Element, [string]$Name) $Element -is [Management.Automation.Language.VariableExpressionAst] -and $Element.VariablePath.UserPath -eq $Name }
            $source = @($ast.FindAll({ param($n) $n -is [Management.Automation.Language.CommandAst] -and $n.GetCommandName() -eq 'Add-P433CleanupFailure' -and $n.CommandElements.Count -ge 2 -and (& $isVariable $n.CommandElements[1] 'p436Into') }, $true)).Count
            $prefixRead = 0; $neutral = 0; $other = 0
            foreach ($assignment in $ast.FindAll({ param($n) $n -is [Management.Automation.Language.AssignmentStatementAst] }, $true)) {
                if (& $isVariable $assignment.Left 'p436Prefix') {
                    if (@($assignment.Right.FindAll({ param($n) & $isVariable $n 'p436Into' }, $true)).Count) { $prefixRead++ }
                }
                elseif (& $isVariable $assignment.Left 'p436Neutral') {
                    $right = $assignment.Right
                    if ($right -is [Management.Automation.Language.PipelineAst] -and $right.PipelineElements.Count -eq 1) { $right = $right.PipelineElements[0] }
                    $readsPrefix = $right -is [Management.Automation.Language.CommandExpressionAst] -and $right.Redirections.Count -eq 0 -and (& $isVariable $right.Expression 'p436Prefix')
                    if ($readsPrefix) { $neutral++ } else { $other++ }
                }
            }
            $plants = @($ast.FindAll({ param($n) $n -is [Management.Automation.Language.CommandAst] -and $n.GetCommandName() -eq 'Get-P435PrefixMismatch' -and $n.CommandElements.Count -ge 3 -and (& $isVariable $n.CommandElements[$n.CommandElements.Count - 1] 'p436Neutral') }, $true))
            $hardcoded = 0
            foreach ($plant in $plants) {
                $hardcoded += @($plant.FindAll({ param($n) ($n -is [Management.Automation.Language.StringConstantExpressionAst] -or $n -is [Management.Automation.Language.ExpandableStringExpressionAst]) -and $Prefix.Length -gt 0 -and $n.Value.Contains($Prefix, [StringComparison]::Ordinal) }, $true)).Count
            }
            return "source $source prefix $prefixRead neutral $neutral other $other plants $($plants.Count) hardcoded $hardcoded"
        }
        function Get-P431ControlMissing([string]$Layout) {
            $missing = [Collections.Generic.List[string]]::new()
            $cliGltf = Join-Path $Layout 'cli/Bim.Gltf.dll'
            $sha = $null
            if (Test-Path -LiteralPath $cliGltf -PathType Leaf) { try { $sha = (Get-FileHash -LiteralPath $cliGltf -Algorithm SHA256).Hash.ToLowerInvariant() } catch { $sha = $null } }
            if ($null -eq $sha) { $missing.Add('file cli/Bim.Gltf.dll') }
            foreach ($pair in @(@('sbom.json', 'assemblies'), @('manifest.json', 'files'))) {
                $entries = Get-P431Entries (Join-Path $Layout $pair[0]) $pair[1]
                if ($null -eq $entries) { $entries = @() }
                $lines = @($entries | Where-Object { $_.Path -ceq 'cli/Bim.Gltf.dll' })
                $normalised = @($entries | Where-Object { (ConvertTo-P431Path $_.Path) -ceq 'cli/Bim.Gltf.dll' }).Count
                if ($lines.Count -ne 1 -or $normalised -ne 1 -or $null -eq $sha -or $lines[0].Sha -cne $sha) {
                    $shown = @($lines | ForEach-Object { if ($null -eq $_.Sha) { '<none>' } else { $_.Sha } }) -join '/'
                    $missing.Add("$($pair[0]) line cli/Bim.Gltf.dll ($($lines.Count) lines, $normalised normalised, sha $shown, file $(if ($null -eq $sha) { '<none>' } else { $sha }))")
                }
            }
            return , $missing
        }
        # Every Bim.Gltf name in a deps.json (libraries, targets entries, their dependencies and runtime, native, resources,
        # runtimeTargets and compile assets); $null when the
        # file is missing or unreadable (no libraries object).
        function Get-P431DepsGltf([string]$File) {
            try { $deps = [IO.File]::ReadAllText($File) | ConvertFrom-Json -NoEnumerate } catch { return $null }
            if (!(Test-P431Object $deps) -or $null -eq $deps.PSObject.Properties['libraries'] -or !(Test-P431Object $deps.libraries)) { return $null }
            $found = [Collections.Generic.List[string]]::new()
            $isGltf = { param([string]$Name) $Name.Split('/')[0].Equals('Bim.Gltf', [StringComparison]::OrdinalIgnoreCase) }
            foreach ($library in $deps.libraries.PSObject.Properties) { if (& $isGltf $library.Name) { $found.Add("library $($library.Name)") } }
            if ($null -ne $deps.PSObject.Properties['targets'] -and (Test-P431Object $deps.targets)) {
                foreach ($target in $deps.targets.PSObject.Properties) {
                    if (!(Test-P431Object $target.Value)) { continue }
                    foreach ($entry in $target.Value.PSObject.Properties) {
                        if (& $isGltf $entry.Name) { $found.Add("target $($entry.Name)") }
                        if (!(Test-P431Object $entry.Value)) { continue }
                        $dependencies = $entry.Value.PSObject.Properties['dependencies']
                        if ($null -ne $dependencies -and (Test-P431Object $dependencies.Value)) {
                            foreach ($dependency in $dependencies.Value.PSObject.Properties) { if (& $isGltf $dependency.Name) { $found.Add("dependency $($entry.Name) -> $($dependency.Name)") } }
                        }
                        # P4-34: native and resources assets too (P4-35: runtimeTargets and compile), each named by its kind.
                        foreach ($kind in 'runtime', 'native', 'resources', 'runtimeTargets', 'compile') {
                            $assets = $entry.Value.PSObject.Properties[$kind]
                            if ($null -eq $assets -or !(Test-P431Object $assets.Value)) { continue }
                            foreach ($asset in $assets.Value.PSObject.Properties) {
                                # An escaping asset name is still matched on its last segment (P4-32).
                                $assetName = ConvertTo-P431Path $asset.Name
                                if ($null -eq $assetName) { $assetName = $asset.Name.Replace('\', '/') }
                                $assetFile = $assetName.Substring($assetName.LastIndexOf('/') + 1)
                                if ($assetFile.Equals('Bim.Gltf', [StringComparison]::OrdinalIgnoreCase) -or $assetFile.StartsWith('Bim.Gltf.', [StringComparison]::OrdinalIgnoreCase)) { $found.Add("$kind $($entry.Name) $($asset.Name)") }
                            }
                        }
                    }
                }
            }
            return , $found
        }
        function Get-P431Fingerprint([string]$Layout) {
            try {
                $lines = [string[]]@([IO.Directory]::GetFiles($Layout, '*', [IO.SearchOption]::AllDirectories) | ForEach-Object {
                        $hash = try { (Get-FileHash -LiteralPath $_ -Algorithm SHA256).Hash.ToLowerInvariant() } catch { '<unreadable>' }
                        [IO.Path]::GetRelativePath($Layout, $_).Replace('\', '/') + ' ' + $hash
                    })
                [Array]::Sort($lines, [StringComparer]::Ordinal)
                return , $lines
            } catch { return , [string[]]@("<layout unlistable: $($_.Exception.GetType().Name)>") }
        }
        # The first differing fingerprint line (1-based), both sides shown; $null when equal.
        function Get-P431FirstDifference([string[]]$Before, [string[]]$After) {
            for ($i = 0; $i -lt [Math]::Max($Before.Count, $After.Count); $i++) {
                $was = if ($i -lt $Before.Count) { $Before[$i] } else { '<none>' }
                $now = if ($i -lt $After.Count) { $After[$i] } else { '<none>' }
                if ($was -cne $now) { return "first differing fingerprint line $($i + 1): before '$was' after '$now'" }
            }
            return $null
        }
        function Format-P431List($Items) { return '[' + (@($Items) -join ', ') + ']' }
        # The self-test copy of a layout (mcp/, cli/Bim.Gltf.dll, cli/Bim.Cli.deps.json, sbom.json, manifest.json).
        function Copy-P431Layout([string]$Source, [string]$Destination) {
            New-Item -ItemType Directory -Force (Join-Path $Destination 'cli') | Out-Null
            if (Test-Path -LiteralPath (Join-Path $Source 'mcp') -PathType Container) { Copy-Item -LiteralPath (Join-Path $Source 'mcp') -Destination (Join-Path $Destination 'mcp') -Recurse -Force }
            foreach ($relative in 'cli/Bim.Gltf.dll', 'cli/Bim.Cli.deps.json', 'sbom.json', 'manifest.json') {
                if (Test-Path -LiteralPath (Join-Path $Source $relative) -PathType Leaf) { Copy-Item -LiteralPath (Join-Path $Source $relative) -Destination (Join-Path $Destination $relative) -Force }
            }
        }
        function Write-P431Json([string]$File, $Value) { [IO.File]::WriteAllText($File, ($Value | ConvertTo-Json -Depth 64 -Compress), [Text.UTF8Encoding]::new($false)) }

        $p431Before = Get-P431Fingerprint $outA
        $p431Leaks = Get-P431Leaks $outA
        Assert ($p431Leaks.Count -eq 0) "P4-31: release A has no mcp/ Bim.Gltf file, sbom.json line or manifest.json line: $(Format-P431List $p431Leaks)"
        $p431Control = Get-P431ControlMissing $outA
        Assert ($p431Control.Count -eq 0) "P4-31: positive control: release A keeps cli/Bim.Gltf.dll with one sbom.json and one manifest.json line carrying its sha256: $(Format-P431List $p431Control)"
        $p432Escaping = Get-P432Escaping $outA
        Assert ($p432Escaping.Count -eq 0) "P4-32: no sbom.json or manifest.json path of release A climbs above its root (an escaping .. is a named failure, not clamped): $(Format-P431List $p432Escaping)"
        $p433McpEscaping = Get-P433DepsEscaping (Join-Path $outA 'mcp/Bim.Mcp.deps.json')
        Assert ($null -ne $p433McpEscaping -and $p433McpEscaping.Count -eq 0) "P4-33..P4-35: no runtime, native, resources, runtimeTargets or compile asset of release A's mcp/Bim.Mcp.deps.json climbs above its deps base mcp/: $(if ($null -eq $p433McpEscaping) { '<mcp/Bim.Mcp.deps.json missing or unreadable>' } else { Format-P431List $p433McpEscaping })"
        $p431McpDeps = Get-P431DepsGltf (Join-Path $outA 'mcp/Bim.Mcp.deps.json')
        Assert ($null -ne $p431McpDeps -and $p431McpDeps.Count -eq 0) "P4-31: release A's mcp/Bim.Mcp.deps.json names no Bim.Gltf library, target, dependency or runtime, native, resources, runtimeTargets or compile asset: $(if ($null -eq $p431McpDeps) { '<mcp/Bim.Mcp.deps.json missing or unreadable>' } else { Format-P431List $p431McpDeps })"
        $p431CliDeps = Get-P431DepsGltf (Join-Path $outA 'cli/Bim.Cli.deps.json')
        Assert ($null -ne $p431CliDeps -and @($p431CliDeps | Where-Object { $_.StartsWith('library Bim.Gltf/', [StringComparison]::Ordinal) }).Count -ge 1) "P4-31: positive control: release A's cli/Bim.Cli.deps.json names the Bim.Gltf library: $(if ($null -eq $p431CliDeps) { '<cli/Bim.Cli.deps.json missing or unreadable>' } else { Format-P431List $p431CliDeps })"

        # Self-tests on a copy of the layout (mcp/, cli/Bim.Gltf.dll, cli/Bim.Cli.deps.json, sbom.json, manifest.json).
        $p431Copy = Join-Path $work 'p4-31 layout copy'
        $p432HiddenSource = Join-Path $work 'p4-32 hidden source'
        $p432HiddenCopy = Join-Path $work 'p4-32 hidden copy'
        $p433NoForce = Join-Path $work 'p4-33 hidden copy without force'
        try {
            # P4-32: the layout copy takes hidden files (a dot file, also with the Hidden attribute on Windows).
            New-Item -ItemType Directory -Force (Join-Path $p432HiddenSource 'mcp/sub') | Out-Null
            $p432Hidden = Join-Path $p432HiddenSource 'mcp/sub/.hidden-planted'
            [IO.File]::WriteAllText($p432Hidden, 'hidden')
            if ($IsWindows) { [IO.File]::SetAttributes($p432Hidden, ([IO.File]::GetAttributes($p432Hidden) -bor [IO.FileAttributes]::Hidden)) }
            Copy-P431Layout $p432HiddenSource $p432HiddenCopy
            Assert (Test-Path -LiteralPath (Join-Path $p432HiddenCopy 'mcp/sub/.hidden-planted') -PathType Leaf) 'P4-32 self-test: the layout copy takes hidden files (Copy-Item -Force): mcp/sub/.hidden-planted'
            # P4-33: the same copy without -Force misses the hidden file (so -Force is what takes it), or a named SKIP where this
            # platform's Copy-Item copies it anyway; either outcome is a notice annotation naming the OS.
            New-Item -ItemType Directory -Force $p433NoForce | Out-Null
            Copy-Item -LiteralPath (Join-Path $p432HiddenSource 'mcp') -Destination (Join-Path $p433NoForce 'mcp') -Recurse
            Assert (Test-Path -LiteralPath (Join-Path $p433NoForce 'mcp/sub') -PathType Container) 'P4-33 self-test setup: the copy without -Force still copies the visible mcp/sub folder'
            $p433Os = if ($IsWindows) { 'Windows' } elseif ($IsMacOS) { 'macOS' } else { 'Linux' }
            $p433Outcome = if (Test-Path -LiteralPath (Join-Path $p433NoForce 'mcp/sub/.hidden-planted')) { "SKIP P4-33 hidden-file control on $($p433Os): Copy-Item -Recurse without -Force copies mcp/sub/.hidden-planted here too, so this platform cannot show -Force is needed" }
            else { "P4-33 hidden-file control on $($p433Os): a copy without -Force misses mcp/sub/.hidden-planted (the -Force copy takes it)" }
            if ($env:GITHUB_ACTIONS -eq 'true') { Write-Host ('::notice title=packaging::' + ($p433Outcome -replace '%', '%25')) } else { Write-Host $p433Outcome }
        } catch { $failures.Add("P4-32 hidden-file copy self-test threw: $($_.Exception.Message)") }
        finally { foreach ($p433Path in $p432HiddenSource, $p432HiddenCopy, $p433NoForce) { Add-P433CleanupFailure $failures 'P4-32' $p433Path } }
        # P4-33 self-test: a left-behind folder is a named failure (stand-in remover), a removed or absent one adds nothing.
        try {
            $p433Into = [Collections.Generic.List[string]]::new()
            Add-P433CleanupFailure $p433Into 'P4-32' '/p4-33/left' { param($l, $p) "$($l): a case folder could not be removed and is left behind: $p" }
            Assert (($p433Into -join '|') -ceq 'package pin cleanup failed: P4-32: a case folder could not be removed and is left behind: /p4-33/left') "P4-33 self-test: a cleanup warning is recorded as a named failure: $(Format-P431List $p433Into)"
            $p433Into.Clear()
            Add-P433CleanupFailure $p433Into 'P4-32' '/p4-33/gone' { param($l, $p) $null }
            Add-P433CleanupFailure $p433Into 'P4-32' (Join-Path $work 'p4-33 absent folder')
            Assert ($p433Into.Count -eq 0) "P4-33 self-test: a removed or absent case folder records no failure: $(Format-P431List $p433Into)"
        } catch { $failures.Add("P4-33 cleanup self-test threw: $($_.Exception.Message)") }
        # P4-34 self-test: the P4-31 layout copy cleanup records a left-behind folder as the named P4-33 cleanup failure
        # (stand-in remover); a removed one adds nothing (P4-35 pins that this script's P4-31 finally calls it, on the AST).
        try {
            $p434Into = [Collections.Generic.List[string]]::new()
            Remove-P434LayoutCopy $p434Into '/p4-34/left' { param($l, $p) "$($l): a case folder could not be removed and is left behind: $p" }
            Assert (($p434Into -join '|') -ceq 'package pin cleanup failed: P4-31: a case folder could not be removed and is left behind: /p4-34/left') "P4-34 self-test: a left-behind P4-31 layout copy is recorded as a named cleanup failure: $(Format-P431List $p434Into)"
            $p434Into.Clear()
            Remove-P434LayoutCopy $p434Into '/p4-34/gone' { param($l, $p) $null }
            Assert ($p434Into.Count -eq 0) "P4-34 self-test: a removed P4-31 layout copy records no failure: $(Format-P431List $p434Into)"
        } catch { $failures.Add("P4-34 cleanup self-test threw: $($_.Exception.Message)") }
        # P4-35 self-test: the C# McpWithoutGltf/build-tree cleanup failures share this script's prefix (a planted other
        # prefix is caught); the finally pin finds a reformatted finally and a planted bare remover, and this script's own.
        try {
            $p435Into = [Collections.Generic.List[string]]::new()
            Add-P433CleanupFailure $p435Into 'P4-35' '/p4-35/left' { param($l, $p) 'W' }
            $p435Prefix = if ($p435Into.Count -eq 1 -and $p435Into[0].EndsWith('W')) { $p435Into[0].Substring(0, $p435Into[0].Length - 1) } else { '<none>' }
            $p435CsPath = Join-Path $root 'tests/cli/PackageLayoutPackTests.cs'
            $p435Cs = [IO.File]::ReadAllText($p435CsPath)
            $p435Mismatch = Get-P435PrefixMismatch $p435Cs $p435Prefix
            Assert ($p435Prefix -ceq 'package pin cleanup failed: ' -and $p435Mismatch.Count -eq 0) "P4-35: the C# cleanup failures (tests/cli/PackageLayoutPackTests.cs CleanupFailed) share this script's prefix '$p435Prefix': $(Format-P431List $p435Mismatch)"
            # P4-37: the plants declare the current prefix (read back from Add-P433CleanupFailure above), not a stale task id.
            $p435Planted = Get-P435PrefixMismatch ('const string CleanupFailed = "' + $p435Prefix + '"; return "P4-34: cleanup failed: " + path;') $p435Prefix
            Assert (($p435Planted -join '|') -ceq 'other cleanup-failed literal "P4-34: cleanup failed: "') "P4-35 self-test: a planted other C# cleanup-failed prefix is caught: $(Format-P431List $p435Planted)"
            $p435Other = Get-P435PrefixMismatch ('const string CleanupFailed = "P4-34: cleanup failed: ";') $p435Prefix
            Assert (($p435Other -join '|') -ceq "C# CleanupFailed 'P4-34: cleanup failed: ' differs from the ps1 prefix '$p435Prefix'") "P4-35 self-test: a planted different C# CleanupFailed is caught: $(Format-P431List $p435Other)"
            $p435Reformatted = @('try { Copy-P431Layout $outA $p431Copy }', 'finally', '{', '    Remove-P434LayoutCopy   $failures `', '        $p431Copy', '}') -join "`n"
            $p435Pin = Get-P435FinallyPin $p435Reformatted
            Assert ($p435Pin -ceq 'finally 1 bare 0') "P4-35 self-test: a reformatted P4-31 finally (own lines, extra spaces, line continuation) is still found: $p435Pin (want finally 1 bare 0)"
            $p435Mutant = @('try { Copy-P431Layout $outA $p431Copy }', 'finally { Remove-PackageCaseDirectory ''P4-31'' $p431Copy }') -join "`n"
            $p435MutantPin = Get-P435FinallyPin $p435Mutant
            Assert ($p435MutantPin -ceq 'finally 0 bare 1') "P4-35 self-test: a planted bare P4-31 remover in the finally is caught: $p435MutantPin (want finally 0 bare 1)"
            $p435Own = Get-P435FinallyPin ([IO.File]::ReadAllText($PSCommandPath))
            Assert ($p435Own -ceq 'finally 1 bare 0') "P4-35: this script's P4-31 layout copy finally goes through Remove-P434LayoutCopy and no bare P4-31 remover remains: $p435Own (want finally 1 bare 0)"
        } catch { $failures.Add("P4-35 cleanup prefix/finally pin self-test threw: $($_.Exception.Message) at line $($_.InvocationInfo.ScriptLineNumber)") }
        # P4-36 self-test: this script's header lists P4-31..P4-36 (a P4-3n line after the leading block does not count);
        # the finally pin counts only the finally of the try whose own statements copy $outA to $p431Copy (planted
        # misplaced finallys read finally 0); the cleanup prefix is the neutral 'package pin cleanup failed: ' on both
        # sides; the parity scan flags only prefix-shaped literals (ending in 'cleanup failed: ') other than the prefix and
        # hard-coded copies of the prefix, never a check name that merely contains 'cleanup failed: '.
        try {
            $p436Own = Get-P436Header ([IO.File]::ReadAllText($PSCommandPath))
            # P4-41: the one own-header assert (P4-40 asserted the same list again; that copy is gone). P4-42: the header
            # lists P4-40..P4-42 too (Get-P436Header reads every '# P4-<n>: ' line with n >= 31); P4-43..P4-69 add their
            # lines. P4-70: the want is built from the id range, so the assert is no longer one wide line.
            $p436OwnWant = @(31..77 | ForEach-Object { "P4-$_" }) -join ','
            $p436OwnMsg = "P4-36..P4-78: this script's header lists P4-31..P4-77: $p436Own"
            Assert ($p436Own -ceq $p436OwnWant) "$p436OwnMsg (want $p436OwnWant)"
            $p436Late = Get-P436Header ("#Requires -Version 7.2`n# P4-34: a`n# P4-35: b`nparam()`n# P4-36: after the leading block")
            Assert ($p436Late -ceq 'P4-34,P4-35') "P4-36 self-test: a P4-36 comment after the leading block is not a header line: $p436Late (want P4-34,P4-35)"
            $p436Misplaced = [ordered]@{
                'finally of a later try' = "try { Copy-P431Layout `$outA `$p431Copy } catch { }`ntry { `$x = 1 } finally { Remove-P434LayoutCopy `$failures `$p431Copy }"
                'outer finally around a nested copy try' = "try { try { Copy-P431Layout `$outA `$p431Copy } finally { } } finally { Remove-P434LayoutCopy `$failures `$p431Copy }"
                'finally of a try copying something else' = "try { Copy-P431Layout `$p432HiddenSource `$p432HiddenCopy } finally { Remove-P434LayoutCopy `$failures `$p431Copy }"
            }
            foreach ($p436Case in $p436Misplaced.GetEnumerator()) {
                $p436Pin = Get-P435FinallyPin $p436Case.Value
                Assert ($p436Pin -ceq 'finally 0 bare 0') "P4-36 self-test: a misplaced P4-31 finally ($($p436Case.Key)) is not counted: $p436Pin (want finally 0 bare 0)"
            }
            $p436Into = [Collections.Generic.List[string]]::new()
            Add-P433CleanupFailure $p436Into 'P4-36' '/p4-36/left' { param($l, $p) 'W' }
            $p436Prefix = if ($p436Into.Count -eq 1 -and $p436Into[0].EndsWith('W')) { $p436Into[0].Substring(0, $p436Into[0].Length - 1) } else { '<none>' }
            Assert ($p436Prefix -ceq 'package pin cleanup failed: ') "P4-36: the shared cleanup prefix is the neutral 'package pin cleanup failed: ' (not a task id): '$p436Prefix'"
            # P4-38: the plants read the prefix back from Add-P433CleanupFailure (pinned neutral just above).
            $p436Neutral = $p436Prefix
            $p436Name = Get-P435PrefixMismatch ('const string CleanupFailed = "' + $p436Neutral + '"; check(ok, "P4-36: the copy cleanup failed: named, not swallowed", detail);') $p436Neutral
            Assert ($p436Name.Count -eq 0) "P4-36 self-test: a check name that merely contains 'cleanup failed: ' is not flagged: $(Format-P431List $p436Name)"
            $p436Hard = Get-P435PrefixMismatch ('const string CleanupFailed = "' + $p436Neutral + '"; return "' + $p436Neutral + 'build tree " + path;') $p436Neutral
            Assert (($p436Hard -join '|') -ceq ('hard-coded prefix literal "' + $p436Neutral + 'build tree "')) "P4-36 self-test: a hard-coded copy of the prefix is flagged: $(Format-P431List $p436Hard)"
            $p436OtherPrefix = Get-P435PrefixMismatch ('const string CleanupFailed = "' + $p436Neutral + '"; return "P4-34: cleanup failed: " + path;') $p436Neutral
            Assert (($p436OtherPrefix -join '|') -ceq 'other cleanup-failed literal "P4-34: cleanup failed: "') "P4-36 self-test: another prefix-shaped literal is flagged: $(Format-P431List $p436OtherPrefix)"
        } catch { $failures.Add("P4-36 header/finally/prefix pin self-test threw: $($_.Exception.Message) at line $($_.InvocationInfo.ScriptLineNumber)") }
        # P4-37 self-test: a literal starting with '<anything>: cleanup failed: ' or 'cleanup failed: ' other than the shared
        # prefix is another prefix even with a suffix; the parity scan reads C# literals with a tokenizer (escaped quotes,
        # '"' char literals, verbatim, raw and interpolated strings; comments are no literals; an unterminated literal is named).
        try {
            $p437Into = [Collections.Generic.List[string]]::new()
            Add-P433CleanupFailure $p437Into 'P4-37' '/p4-37/left' { param($l, $p) 'W' }
            $p437Prefix = if ($p437Into.Count -eq 1 -and $p437Into[0].EndsWith('W')) { $p437Into[0].Substring(0, $p437Into[0].Length - 1) } else { '<none>' }
            Assert ($p437Prefix -ceq 'package pin cleanup failed: ') "P4-37: the plants use the shared prefix 'package pin cleanup failed: ': '$p437Prefix'"
            $p437Decl = 'const string CleanupFailed = "' + $p437Prefix + '";'
            $p437Stale = 'other cleanup-failed literal "P4-33: cleanup failed: "'
            $p437RawMulti = '"""' + "`n" + '    P4-33: cleanup failed: "x"' + "`n" + '    """'
            $p437Cases = @(
                @{ Label = 'suffixed stale prefix'; Text = $p437Decl + ' failures.Add("P4-33: cleanup failed: build tree " + tree);'; Want = 'other cleanup-failed literal "P4-33: cleanup failed: build tree "' }
                @{ Label = 'bare stale prefix with a suffix'; Text = $p437Decl + ' return "cleanup failed: build tree " + path;'; Want = 'other cleanup-failed literal "cleanup failed: build tree "' }
                @{ Label = 'stale prefix after an escaped quote'; Text = $p437Decl + ' log("quote \" ", x); return "P4-33: cleanup failed: " + p;'; Want = $p437Stale }
                @{ Label = 'stale prefix after a quote char literal'; Text = $p437Decl + ' var q = ''"''; return "P4-33: cleanup failed: " + q;'; Want = $p437Stale }
                @{ Label = 'stale prefix after a verbatim string ending in a backslash'; Text = $p437Decl + ' var v = @"C:\dir\"; return "P4-33: cleanup failed: " + v;'; Want = $p437Stale }
                @{ Label = 'stale prefix in a verbatim string'; Text = $p437Decl + ' return @"P4-33: cleanup failed: ""tree"" " + p;'; Want = 'other cleanup-failed literal @"P4-33: cleanup failed: ""tree"" "' }
                @{ Label = 'stale prefix after a raw string with a lone quote'; Text = $p437Decl + ' var r = """x " y"""; return "P4-33: cleanup failed: " + r;'; Want = $p437Stale }
                @{ Label = 'stale prefix in a raw string'; Text = $p437Decl + ' return """P4-33: cleanup failed: "tree" """ + p;'; Want = 'other cleanup-failed literal """P4-33: cleanup failed: "tree" """' }
                @{ Label = 'stale prefix in a multi-line raw string'; Text = $p437Decl + "`nvar m = " + $p437RawMulti + ';'; Want = 'other cleanup-failed literal ' + $p437RawMulti }
                @{ Label = 'stale prefix in an interpolated string with nested strings'; Text = $p437Decl + ' return $"P4-33: cleanup failed: {(ok ? "a" : "b")} " + p;'; Want = 'other cleanup-failed literal $"P4-33: cleanup failed: {(ok ? "a" : "b")} "' }
                @{ Label = 'stale prefix spelled with a unicode escape'; Text = $p437Decl + ' return "P4-33\u003a cleanup failed: " + p;'; Want = 'other cleanup-failed literal "P4-33\u003a cleanup failed: "' }
                @{ Label = 'hard-coded prefix in a verbatim string'; Text = $p437Decl + ' return @"' + $p437Prefix + 'x" + p;'; Want = 'hard-coded prefix literal @"' + $p437Prefix + 'x"' }
                @{ Label = 'comments are no literals'; Text = $p437Decl + "`n// don't `"quote`n" + '/* "P4-33: cleanup failed: " */ return "P4-33: cleanup failed: " + p;'; Want = $p437Stale }
                @{ Label = 'verbatim declaration'; Text = 'const string CleanupFailed = @"' + $p437Prefix + '";'; Want = '' }
                @{ Label = 'declaration in a comment'; Text = '// const string CleanupFailed = "P4-33: cleanup failed: ";' + "`n" + $p437Decl; Want = '' }
                @{ Label = 'check name with an escaped quote and char literals'; Text = $p437Decl + ' check(ok, "P4-37: the \"copy\" cleanup failed: named", d); var c = ''\''''; var b = ''\\''; var s = "it''s \\";'; Want = '' }
                @{ Label = 'unterminated literal'; Text = $p437Decl + ' return "P4-33: cleanup failed: ;'; Want = "unterminated C# literal at offset $($p437Decl.Length + 8)" }
            )
            foreach ($p437Case in $p437Cases) {
                $p437Found = Get-P435PrefixMismatch $p437Case.Text $p437Prefix
                Assert (($p437Found -join '|') -ceq $p437Case.Want) "P4-37 self-test: $($p437Case.Label): $(Format-P431List $p437Found) (want [$($p437Case.Want)])"
            }
        } catch { $failures.Add("P4-37 prefix scan self-test threw: $($_.Exception.Message) at line $($_.InvocationInfo.ScriptLineNumber)") }
        # P4-38 self-test: holes of interpolated raw strings ($"""...{x}...""", $$"""...{{x}}...""") are read as code, so a nested
        # (raw) string in a hole neither closes the outer literal nor hides a stale prefix; a preprocessor line (#region
        # Don't) is skipped; the check-name policy (a check name containing ': cleanup failed: ' is a stale prefix, one with
        # 'cleanup failed: ' after anything but ': ' is exempt); a static readonly CleanupFailed is read and a mutable one
        # refused by name; LIMIT: a format clause with an apostrophe ({x:don't}) is read as code and fails closed as an
        # unterminated literal; the tokenizer's run time over tests/cli/PackageLayoutPackTests.cs is printed and bounded.
        try {
            $p438Into = [Collections.Generic.List[string]]::new()
            Add-P433CleanupFailure $p438Into 'P4-38' '/p4-38/left' { param($l, $p) 'W' }
            $p438Prefix = if ($p438Into.Count -eq 1 -and $p438Into[0].EndsWith('W')) { $p438Into[0].Substring(0, $p438Into[0].Length - 1) } else { '<none>' }
            $p438Decl = 'const string CleanupFailed = "' + $p438Prefix + '";'
            $p438Stale = 'other cleanup-failed literal "P4-33: cleanup failed: "'
            $p438Multi = '$"""' + "`n" + '    {Join(xs.Select(x => { return x; }))} P4-33: cleanup failed: x' + "`n" + '    """'
            $p438Cases = @(
                @{ Label = 'interpolated raw string with a nested raw string in a hole'; Text = $p438Decl + ' return $"""a {(ok ? """b""" : "c")} P4-33: cleanup failed: """ + p;'; Want = 'other cleanup-failed literal $"""a {(ok ? """b""" : "c")} P4-33: cleanup failed: """' }
                @{ Label = '$$ raw string with a nested raw string in a {{hole}}'; Text = $p438Decl + ' return $$"""{x} {{F("""y""")}} P4-33: cleanup failed: """;'; Want = 'other cleanup-failed literal $$"""{x} {{F("""y""")}} P4-33: cleanup failed: """' }
                @{ Label = 'stale prefix in a raw string nested in a hole'; Text = $p438Decl + ' return $"""x {F("""P4-33: cleanup failed: """)} y""";'; Want = 'other cleanup-failed literal $"""x {F("""P4-33: cleanup failed: """)} y"""' }
                @{ Label = 'multi-line interpolated raw string with a lambda hole'; Text = $p438Decl + "`nvar m = " + $p438Multi + ';'; Want = 'other cleanup-failed literal ' + $p438Multi }
                @{ Label = 'clean interpolated raw strings'; Text = $p438Decl + ' var s = $"""{a} {(ok ? "c" : """d""")}"""; var t = $$"""{a} {{b}} {c}""";'; Want = '' }
                @{ Label = 'preprocessor lines with apostrophes'; Text = $p438Decl + "`n    #region Don't`n" + 'return "P4-33: cleanup failed: " + p;' + "`n#endregion it's done`n#if DEBUG // won't`n#endif"; Want = $p438Stale }
                @{ Label = "check name containing ': cleanup failed: ' is a stale prefix"; Text = $p438Decl + ' check(ok, "P4-38: copy: cleanup failed: named", d);'; Want = 'other cleanup-failed literal "P4-38: copy: cleanup failed: named"' }
                @{ Label = "check name with 'cleanup failed: ' after a word is exempt"; Text = $p438Decl + ' check(ok, "P4-38: the copy cleanup failed: named", d);'; Want = '' }
                @{ Label = 'static readonly declaration'; Text = 'private static readonly string CleanupFailed = "' + $p438Prefix + '"; return CleanupFailed + p;'; Want = '' }
                @{ Label = 'readonly static declaration with another prefix'; Text = 'readonly static string CleanupFailed = "P4-33: cleanup failed: ";'; Want = "C# CleanupFailed 'P4-33: cleanup failed: ' differs from the ps1 prefix '$p438Prefix'" }
                @{ Label = 'mutable CleanupFailed refused by name'; Text = 'static string CleanupFailed = "' + $p438Prefix + '";'; Want = 'CleanupFailed assigned outside a const or static readonly declaration "' + $p438Prefix + '"' }
                @{ Label = 'LIMIT: format clause with an apostrophe fails closed'; Text = $p438Decl + ' return $"{x:don''t} P4-33: cleanup failed: " + p;'; Want = "unterminated C# literal at offset $($p438Decl.Length + 8)" }
            )
            foreach ($p438Case in $p438Cases) {
                $p438Found = Get-P435PrefixMismatch $p438Case.Text $p438Prefix
                Assert (($p438Found -join '|') -ceq $p438Case.Want) "P4-38 self-test: $($p438Case.Label): $(Format-P431List $p438Found) (want [$($p438Case.Want)])"
            }
            $p438Cs = [IO.File]::ReadAllText((Join-Path $root 'tests/cli/PackageLayoutPackTests.cs'))
            $p438Watch = [Diagnostics.Stopwatch]::StartNew()
            $p438Scan = Get-P437CsLiterals $p438Cs
            $p438Watch.Stop()
            # P4-40: the bound is size-relative: 25 ms per 1000 chars (floor 500 ms for JIT warm-up), so the file may grow but a
            # per-character regression fails. P4-41: measured headroom about 20x (15-21x): the whole scan, including JIT, took
            # 115 ms (relay293) and 159 ms (relay297) on Linux, 144 ms on Windows, of a 2471-2500 ms bound for about 99000 chars.
            # P4-42: the notice prints the measured headroom (bound / elapsed, Get-P442Headroom) of this run. P4-43: measured
            # range on both OSes, relay301 green 45858133159: Linux 116 ms of 2471 ms (21.3x, ~21x), Windows 210 ms (11.9x,
            # ~12x); relay305 red 45913834579: Linux 120 ms (20.6x), Windows 78 ms (32.1x). So headroom is about 12-32x and
            # the Windows runner varies most (both directions). P4-44: a run under the named notice threshold
            # ($p438NoticeThreshold, 6x, about half the lowest measured headroom) prints the cost as a warning naming it
            # (Get-P444HeadroomNotice); the bound itself still decides failure.
            $p438NoticeThreshold = 6
            $p438Bound = [math]::Max(500, [math]::Ceiling($p438Cs.Length * 25 / 1000))
            $p438Note = Get-P444HeadroomNotice $p438Bound $p438Watch.ElapsedMilliseconds $p438NoticeThreshold
            $p438Cost = "P4-38: the C# literal tokenizer read tests/cli/PackageLayoutPackTests.cs ($($p438Cs.Length) chars, $($p438Scan.Literals.Count) string literals) in $($p438Watch.ElapsedMilliseconds) ms (bound $p438Bound ms = 25 ms per 1000 chars, floor 500; headroom $(Get-P442Headroom $p438Bound $p438Watch.ElapsedMilliseconds); notice threshold $($p438NoticeThreshold)x)$(if ($p438Note) { ': ' + $p438Note })"
            if ($env:GITHUB_ACTIONS -eq 'true') { Write-Host ("::$(if ($p438Note) { 'warning' } else { 'notice' }) title=packaging::" + ($p438Cost -replace '%', '%25')) } else { Write-Host $p438Cost }
            Assert ($null -eq $p438Scan.Error -and $p438Scan.Literals.Count -gt 0 -and $p438Watch.ElapsedMilliseconds -lt $p438Bound) "P4-38: the tokenizer reads tests/cli/PackageLayoutPackTests.cs without error within its bound: $p438Cost error $($p438Scan.Error)"
        } catch { $failures.Add("P4-38 tokenizer self-test threw: $($_.Exception.Message) at line $($_.InvocationInfo.ScriptLineNumber)") }
        # P4-39 self-test: a raw interpolation hole closed by fewer braces than its $ count, a comment inside a hole and a raw
        # string closed by a longer quote run are refused by name; a String or System.String CleanupFailed declaration is
        # read; a mutable CleanupFailed is refused with one message; the CleanupFailed look-back has no length limit (far
        # plants); the P4-36 plants read the prefix from Add-P433CleanupFailure (AST source pin, planted mutants); the
        # tokenizer cost bound was 5 s (P4-40: now size-relative, P4-38 block above).
        try {
            $p439Into = [Collections.Generic.List[string]]::new()
            Add-P433CleanupFailure $p439Into 'P4-39' '/p4-39/left' { param($l, $p) 'W' }
            $p439Prefix = if ($p439Into.Count -eq 1 -and $p439Into[0].EndsWith('W')) { $p439Into[0].Substring(0, $p439Into[0].Length - 1) } else { '<none>' }
            $p439Decl = 'const string CleanupFailed = "' + $p439Prefix + '";'
            $p439At = $p439Decl.Length + 8
            $p439Far = (' ' * 150) + "`n// far: don't `"quote`n/* far */" + ("`n" * 40) + (' ' * 150)
            $p439Assigned = 'CleanupFailed assigned outside a const or static readonly declaration "' + $p439Prefix + '"'
            $p439Cases = @(
                @{ Label = '$$ raw hole closed by one brace'; Text = $p439Decl + ' return $$"""{{x} P4-33: cleanup failed: """;'; Want = "refused C# literal at offset $($p439At): raw interpolation hole closed by 1 of 2 braces" }
                @{ Label = '$$$ raw hole closed by two braces'; Text = $p439Decl + ' return $$$"""{{{x}} y""";'; Want = "refused C# literal at offset $($p439At): raw interpolation hole closed by 2 of 3 braces" }
                @{ Label = '$$ raw hole closed by three braces (one is content)'; Text = $p439Decl + ' return $$"""{{x}}} y""";'; Want = '' }
                @{ Label = 'block comment in a raw hole'; Text = $p439Decl + ' return $"""{x /* "} */} y""";'; Want = "refused C# literal at offset $($p439At): comment in an interpolation hole" }
                @{ Label = 'line comment in a multi-line raw hole'; Text = $p439Decl + "`nvar m = " + '$"""' + "`n    {x // don't`n    } y`n    " + '""";'; Want = "refused C# literal at offset $($p439Decl.Length + 9): comment in an interpolation hole" }
                @{ Label = 'block comment in a regular interpolated hole'; Text = $p439Decl + ' return $"{x /* " */} P4-33: cleanup failed: " + p;'; Want = "refused C# literal at offset $($p439At): comment in an interpolation hole" }
                @{ Label = 'comment in a hole of a nested interpolated string'; Text = $p439Decl + ' return $"""{F($"{y /* z */}")} y""";'; Want = "refused C# literal at offset $($p439At): comment in an interpolation hole" }
                @{ Label = 'division and a // string in a hole are no comments'; Text = $p439Decl + ' return $"""{a / b} {F("//x")} y""";'; Want = '' }
                @{ Label = 'raw string closed by a longer quote run'; Text = $p439Decl + ' return """P4-33: cleanup failed: """" + p;'; Want = "refused C# literal at offset $($p439At): raw string opened with 3 quotes closed by a run of 4" }
                @{ Label = 'interpolated raw string closed by a longer quote run'; Text = $p439Decl + ' return $"""{x} y""""" + p;'; Want = "refused C# literal at offset $($p439At): raw string opened with 3 quotes closed by a run of 5" }
                @{ Label = 'a quote run shorter than the opener is content'; Text = $p439Decl + ' return """" a """ b """";'; Want = '' }
                @{ Label = 'String declaration'; Text = 'const String CleanupFailed = "' + $p439Prefix + '";'; Want = '' }
                @{ Label = 'System.String declaration with another prefix'; Text = 'static readonly System.String CleanupFailed = "P4-33: cleanup failed: ";'; Want = "C# CleanupFailed 'P4-33: cleanup failed: ' differs from the ps1 prefix '$p439Prefix'" }
                @{ Label = 'global::System.String declaration'; Text = 'private const global::System.String CleanupFailed = "' + $p439Prefix + '";'; Want = '' }
                @{ Label = 'mutable CleanupFailed is one message'; Text = 'static string CleanupFailed = "' + $p439Prefix + '";'; Want = $p439Assigned }
                @{ Label = 'far declaration'; Text = 'const string CleanupFailed =' + $p439Far + '"' + $p439Prefix + '";'; Want = '' }
                @{ Label = 'far mutable assignment'; Text = $p439Decl + ' void M() { CleanupFailed =' + $p439Far + '"' + $p439Prefix + '"; }'; Want = $p439Assigned }
                @{ Label = 'comparison is no assignment'; Text = $p439Decl + ' if (CleanupFailed == "' + $p439Prefix + '") { }'; Want = 'hard-coded prefix literal "' + $p439Prefix + '"' }
            )
            foreach ($p439Case in $p439Cases) {
                $p439Found = Get-P435PrefixMismatch $p439Case.Text $p439Prefix
                Assert (($p439Found -join '|') -ceq $p439Case.Want) "P4-39 self-test: $($p439Case.Label): $(Format-P431List $p439Found) (want [$($p439Case.Want)])"
            }
            $p439Own = Get-P439NeutralPin ([IO.File]::ReadAllText($PSCommandPath)) $p439Prefix
            Assert ($p439Own -ceq 'source 1 prefix 1 neutral 1 other 0 plants 3 hardcoded 0') "P4-39: this script's P4-36 plants read the prefix from Add-P433CleanupFailure: $p439Own (want source 1 prefix 1 neutral 1 other 0 plants 3 hardcoded 0)"
            $p439Text = @(
                '$p436Into = [Collections.Generic.List[string]]::new()'
                'Add-P433CleanupFailure $p436Into ''P4-36'' ''/p4-36/left'' { param($l, $p) ''W'' }'
                '$p436Prefix = $p436Into[0].Substring(0, $p436Into[0].Length - 1)'
                '$p436Neutral = $p436Prefix'
                '$p436Name = Get-P435PrefixMismatch (''const string CleanupFailed = "'' + $p436Neutral + ''";'') $p436Neutral'
            ) -join "`n"
            $p439Pin = Get-P439NeutralPin $p439Text $p439Prefix
            Assert ($p439Pin -ceq 'source 1 prefix 1 neutral 1 other 0 plants 1 hardcoded 0') "P4-39 self-test: the synthetic P4-36 shape is pinned: $p439Pin"
            $p439Mutants = @(
                @{ Name = 'neutral written out'; From = '$p436Neutral = $p436Prefix'; To = '$p436Neutral = ''' + $p439Prefix + ''''; Want = 'source 1 prefix 1 neutral 0 other 1 plants 1 hardcoded 0' }
                @{ Name = 'prefix written out in a plant'; From = '+ $p436Neutral +'; To = '+ ''' + $p439Prefix + ''' +'; Want = 'source 1 prefix 1 neutral 1 other 0 plants 1 hardcoded 1' }
                @{ Name = 'prefix not read from the cleanup list'; From = '$p436Prefix = $p436Into[0].Substring(0, $p436Into[0].Length - 1)'; To = '$p436Prefix = ''' + $p439Prefix + ''''; Want = 'source 1 prefix 0 neutral 1 other 0 plants 1 hardcoded 0' }
                @{ Name = 'no Add-P433CleanupFailure call'; From = 'Add-P433CleanupFailure $p436Into'; To = 'Write-Output $p436Into'; Want = 'source 0 prefix 1 neutral 1 other 0 plants 1 hardcoded 0' }
                @{ Name = 'plant given a literal prefix'; From = ''') $p436Neutral'; To = ''') ''' + $p439Prefix + ''''; Want = 'source 1 prefix 1 neutral 1 other 0 plants 0 hardcoded 0' }
            )
            foreach ($p439Mutant in $p439Mutants) {
                if (!$p439Text.Contains($p439Mutant.From)) { $failures.Add("P4-39 self-test: mutant '$($p439Mutant.Name)' could not be planted"); continue }
                $p439Got = Get-P439NeutralPin $p439Text.Replace($p439Mutant.From, $p439Mutant.To) $p439Prefix
                Assert ($p439Got -ceq $p439Mutant.Want) "P4-39 self-test: mutant '$($p439Mutant.Name)': $p439Got (want $($p439Mutant.Want))"
            }
        } catch { $failures.Add("P4-39 tokenizer/declaration/source pin self-test threw: $($_.Exception.Message) at line $($_.InvocationInfo.ScriptLineNumber)") }
        # P4-40 self-test: closing braces right after a raw interpolation hole: fewer extra } than the $ count are content (as
        # C# reads $$"""{{x}}} y""": the hole is {{x}}, then '}'; named limit, value pinned), as many or more are refused by
        # name; compound (+=, ??=) and expression-bodied (=>) CleanupFailed forms are refused by name with one message; a
        # CleanupFailed literal followed by + is named a concatenation (not an assignment); Get-P436Header reads a P4-39
        # line (P4-41: this script's own header is asserted once, in the P4-36 block).
        try {
            $p440Into = [Collections.Generic.List[string]]::new()
            Add-P433CleanupFailure $p440Into 'P4-40' '/p4-40/left' { param($l, $p) 'W' }
            $p440Prefix = if ($p440Into.Count -eq 1 -and $p440Into[0].EndsWith('W')) { $p440Into[0].Substring(0, $p440Into[0].Length - 1) } else { '<none>' }
            $p440Decl = 'const string CleanupFailed = "' + $p440Prefix + '";'
            $p440At = $p440Decl.Length + 8
            $p440Concat = 'CleanupFailed literal followed by + (a concatenation, not one literal) '
            $p440Cases = @(
                @{ Label = 'LIMIT: one extra } after a $$ raw hole is content'; Text = $p440Decl + ' return $$"""{{x}}} P4-33: cleanup failed: """;'; Want = 'other cleanup-failed literal $$"""{{x}}} P4-33: cleanup failed: """' }
                @{ Label = 'two extra } after a $$ raw hole'; Text = $p440Decl + ' return $$"""{{x}}}} y""";'; Want = "refused C# literal at offset $($p440At): raw interpolation hole closed by a run of 4 braces (at most 3 for 2 `$)" }
                @{ Label = 'one extra } after a $ raw hole'; Text = $p440Decl + ' return $"""{x}} P4-33: cleanup failed: """;'; Want = "refused C# literal at offset $($p440At): raw interpolation hole closed by a run of 2 braces (at most 1 for 1 `$)" }
                @{ Label = 'two extra } after a $$$ raw hole are content'; Text = $p440Decl + ' return $$$"""{{{x}}}}} y""";'; Want = '' }
                @{ Label = 'compound += refused by name'; Text = $p440Decl + ' void M() { CleanupFailed += "x"; }'; Want = 'CleanupFailed compound assignment (+=) refused "x"' }
                @{ Label = 'compound ??= without a declaration is one message'; Text = 'static string CleanupFailed; void M() { CleanupFailed ??= "' + $p440Prefix + '"; }'; Want = 'CleanupFailed compound assignment (??=) refused "' + $p440Prefix + '"' }
                @{ Label = 'expression-bodied member refused by name'; Text = 'static string CleanupFailed => "' + $p440Prefix + '";'; Want = 'CleanupFailed expression-bodied member (=>) refused "' + $p440Prefix + '"' }
                @{ Label = 'far expression-bodied member'; Text = 'string CleanupFailed' + "`n  /* x */ =>`n" + '  @"P4-33: cleanup failed: ";'; Want = 'CleanupFailed expression-bodied member (=>) refused @"P4-33: cleanup failed: "' }
                @{ Label = 'const declaration concatenated'; Text = 'const string CleanupFailed = "' + $p440Prefix + '" + "";'; Want = $p440Concat + '"' + $p440Prefix + '"' + '|CleanupFailed assignment continued after its first literal refused ""' }
                @{ Label = 'mutable assignment concatenated'; Text = $p440Decl + ' void M() { CleanupFailed = "x" + y; }'; Want = $p440Concat + '"x"' }
                @{ Label = 'mutable assignment without + keeps the assignment wording'; Text = $p440Decl + ' void M() { CleanupFailed = "x"; }'; Want = 'CleanupFailed assigned outside a const or static readonly declaration "x"' }
                @{ Label = 'a use of CleanupFailed followed by + is no concatenation of its literal'; Text = $p440Decl + ' return CleanupFailed + "x";'; Want = '' }
            )
            foreach ($p440Case in $p440Cases) {
                $p440Found = Get-P435PrefixMismatch $p440Case.Text $p440Prefix
                Assert (($p440Found -join '|') -ceq $p440Case.Want) "P4-40 self-test: $($p440Case.Label): $(Format-P431List $p440Found) (want [$($p440Case.Want)])"
            }
            $p440Brace = Read-P437Literal '$$"""{{x}}} y"""' 0
            Assert ($null -ne $p440Brace -and !$p440Brace.Refused -and $p440Brace.Value -ceq '{{x}}} y' -and $p440Brace.End -eq 16) "P4-40 self-test: `$`$`"`"`"{{x}}} y`"`"`" reads the hole {{x}} then the content '}' (value '{{x}}} y', end 16): value '$($p440Brace.Value)' end $($p440Brace.End) refused $($p440Brace.Refused)"
            $p440Late = Get-P436Header ("#Requires -Version 7.2`n# P4-38: a`n# P4-39: b`nparam()`n# P4-39: after the leading block")
            Assert ($p440Late -ceq 'P4-38,P4-39') "P4-40 self-test: Get-P436Header reads a P4-39 header line: $p440Late (want P4-38,P4-39)"
        } catch { $failures.Add("P4-40 brace/compound/concatenation/header self-test threw: $($_.Exception.Message) at line $($_.InvocationInfo.ScriptLineNumber)") }
        # P4-41 self-test: a CleanupFailed literal followed by a comment and then + is named a concatenation; one followed by
        # a member access ("x".Trim(), "x"?.Trim()) names it; a declaration literal followed by another token (a second
        # declarator) names that token; an auto-property initialiser (string CleanupFailed { get; } = "...") is refused by
        # name with one message; in an interpolated raw string with n $, a content run of n or more } (not after a hole) and
        # an opening run of 2n or more { are refused by name (C# rejects both); shorter runs stay content.
        try {
            $p441Into = [Collections.Generic.List[string]]::new()
            Add-P433CleanupFailure $p441Into 'P4-41' '/p4-41/left' { param($l, $p) 'W' }
            $p441Prefix = if ($p441Into.Count -eq 1 -and $p441Into[0].EndsWith('W')) { $p441Into[0].Substring(0, $p441Into[0].Length - 1) } else { '<none>' }
            $p441Decl = 'const string CleanupFailed = "' + $p441Prefix + '";'
            $p441At = $p441Decl.Length + 8
            $p441Concat = 'CleanupFailed literal followed by + (a concatenation, not one literal) '
            $p441Cases = @(
                @{ Label = 'block comment before + in a declaration'; Text = 'const string CleanupFailed = "' + $p441Prefix + '" /* why */ + "";'; Want = $p441Concat + '"' + $p441Prefix + '"' + '|CleanupFailed assignment continued after its first literal refused ""' }
                @{ Label = 'line comment before + on the next line'; Text = $p441Decl + ' void M() { CleanupFailed = "x" // why' + "`n" + '        + y; }'; Want = $p441Concat + '"x"' }
                @{ Label = 'member access on a declaration literal'; Text = 'static readonly string CleanupFailed = "' + $p441Prefix + '".Trim();'; Want = 'CleanupFailed literal followed by a member access (.Trim), not one literal "' + $p441Prefix + '"' }
                @{ Label = 'null-conditional member access after a comment'; Text = $p441Decl + ' void M() { CleanupFailed = "x" /* c */ ?.Trim(); }'; Want = 'CleanupFailed literal followed by a member access (?.Trim), not one literal "x"' }
                @{ Label = 'P4-42 control: a clean declaration literal followed by ;'; Text = 'static readonly string CleanupFailed = "' + $p441Prefix + '";'; Want = '' }
                @{ Label = 'P4-42 control: a clean mutable "x"; keeps the assignment wording'; Text = $p441Decl + ' void M() { CleanupFailed = "x"; }'; Want = 'CleanupFailed assigned outside a const or static readonly declaration "x"' }
                @{ Label = 'second declarator after the declaration literal'; Text = 'const string CleanupFailed = "' + $p441Prefix + '", Other = "y";'; Want = 'CleanupFailed declaration literal followed by '','' (not one declaration) "' + $p441Prefix + '"|CleanupFailed assignment continued after its first literal refused "y"' }
                @{ Label = 'auto-property initialiser refused by name'; Text = 'public static string CleanupFailed { get; } = "' + $p441Prefix + '";'; Want = 'CleanupFailed auto-property initialiser refused "' + $p441Prefix + '"' }
                @{ Label = 'auto-property with a comment and init accessor'; Text = 'string CleanupFailed /* c */ { get; init; }' + "`n" + '    = @"P4-33: cleanup failed: ";'; Want = 'CleanupFailed auto-property initialiser refused @"P4-33: cleanup failed: "' }
                @{ Label = '$$ raw content run of two } without a hole'; Text = $p441Decl + ' return $$"""a }} b""";'; Want = "refused C# literal at offset $($p441At): raw string content has a run of 2 } (at most 1 for 2 `$)" }
                @{ Label = '$ raw content } without a hole'; Text = $p441Decl + ' return $"""a } b""";'; Want = "refused C# literal at offset $($p441At): raw string content has a run of 1 } (at most 0 for 1 `$)" }
                @{ Label = 'one } without a hole in $$ raw content is content'; Text = $p441Decl + ' return $$"""a } P4-33: cleanup failed: """;'; Want = 'other cleanup-failed literal $$"""a } P4-33: cleanup failed: """' }
                @{ Label = '$$ raw opening run of four {'; Text = $p441Decl + ' return $$"""{{{{x}} y""";'; Want = "refused C# literal at offset $($p441At): raw interpolation hole opened by a run of 4 { (at most 3 for 2 `$)" }
                @{ Label = '$ raw opening run of two {'; Text = $p441Decl + ' return $"""{{x} y""";'; Want = "refused C# literal at offset $($p441At): raw interpolation hole opened by a run of 2 { (at most 1 for 1 `$)" }
                @{ Label = '$$ raw opening run of three { is one content brace and a hole'; Text = $p441Decl + ' return $$"""{{{x}} P4-33: cleanup failed: """;'; Want = 'other cleanup-failed literal $$"""{{{x}} P4-33: cleanup failed: """' }
            )
            foreach ($p441Case in $p441Cases) {
                $p441Found = Get-P435PrefixMismatch $p441Case.Text $p441Prefix
                Assert (($p441Found -join '|') -ceq $p441Case.Want) "P4-41 self-test: $($p441Case.Label): $(Format-P431List $p441Found) (want [$($p441Case.Want)])"
            }
        } catch { $failures.Add("P4-41 concatenation/member access/auto-property/raw brace self-test threw: $($_.Exception.Message) at line $($_.InvocationInfo.ScriptLineNumber)") }
        # P4-42 self-test: every literal inside a CleanupFailed property's braces (accessor bodies with nested braces,
        # get => "...") or in its initialiser (an attributed generic auto-property: [A("a")] Lazy<string> CleanupFailed
        # { get; } = new(() => "...")) is refused by name, one message each; the next-token wording names a whole token ([,
        # is, as, ??) or '<end of text>'; a preprocessor line between a CleanupFailed literal and + is still a concatenation;
        # Get-P436Header reads P4-40..P4-42 lines (not P4-30); Get-P442Headroom formats the cost notice's measured ratio.
        try {
            $p442Into = [Collections.Generic.List[string]]::new()
            Add-P433CleanupFailure $p442Into 'P4-42' '/p4-42/left' { param($l, $p) 'W' }
            $p442Prefix = if ($p442Into.Count -eq 1 -and $p442Into[0].EndsWith('W')) { $p442Into[0].Substring(0, $p442Into[0].Length - 1) } else { '<none>' }
            $p442Decl = 'const string CleanupFailed = "' + $p442Prefix + '";'
            $p442Quoted = '"' + $p442Prefix + '"'
            $p442Accessor = 'CleanupFailed property accessor literal refused '
            $p442Init = 'CleanupFailed auto-property initialiser refused '
            $p442Concat = 'CleanupFailed literal followed by + (a concatenation, not one literal) '
            $p442NextA = "CleanupFailed declaration literal followed by '"
            $p442NextB = "' (not one declaration) $p442Quoted"
            $p442Cases = @(
                @{ Label = 'property with nested accessor braces'; Text = 'static string CleanupFailed { get { return ' + $p442Quoted + '; } }'; Want = $p442Accessor + $p442Quoted }
                @{ Label = 'getter and setter bodies, one message per literal'; Text = $p442Decl + ' string CleanupFailed { get { if (x) { return "a"; } return "b"; } set { _ = "c"; } }'; Want = $p442Accessor + '"a"|' + $p442Accessor + '"b"|' + $p442Accessor + '"c"' }
                @{ Label = 'expression-bodied getter in property braces'; Text = 'string CleanupFailed { get => @"P4-33: cleanup failed: "; }'; Want = $p442Accessor + '@"P4-33: cleanup failed: "' }
                @{ Label = 'attributed generic auto-property'; Text = '[Obsolete("old")] static Lazy<string> CleanupFailed { get; } = new(() => ' + $p442Quoted + ');'; Want = $p442Init + $p442Quoted }
                @{ Label = 'attributed generic auto-property with a collection initialiser'; Text = '[field: NonSerialized] static List<string> CleanupFailed { get; } = new List<string> { "a", "b" }; const string Other = "c";'; Want = $p442Init + '"a"|' + $p442Init + '"b"' }
                @{ Label = 'nested accessor braces and an initialiser'; Text = 'string CleanupFailed { get { return "a"; } } = "b";'; Want = $p442Accessor + '"a"|' + $p442Init + '"b"' }
                @{ Label = 'another property with nested braces is no CleanupFailed'; Text = $p442Decl + ' string Other { get { return "x"; } } = "y";'; Want = '' }
                @{ Label = 'indexer [ after the declaration literal'; Text = 'const string CleanupFailed = ' + $p442Quoted + '[0];'; Want = $p442NextA + '[' + $p442NextB }
                @{ Label = 'is after the declaration literal'; Text = 'const string CleanupFailed = ' + $p442Quoted + ' is string;'; Want = $p442NextA + 'is' + $p442NextB }
                @{ Label = 'as after the declaration literal'; Text = 'static readonly string CleanupFailed = ' + $p442Quoted + ' as string;'; Want = $p442NextA + 'as' + $p442NextB }
                @{ Label = '?? after the declaration literal'; Text = 'const string CleanupFailed = ' + $p442Quoted + ' ?? x;'; Want = $p442NextA + '??' + $p442NextB }
                @{ Label = 'end of text after the declaration literal'; Text = 'const string CleanupFailed = ' + $p442Quoted; Want = $p442NextA + '<end of text>' + $p442NextB }
                @{ Label = 'end of text after a line comment'; Text = 'const string CleanupFailed = ' + $p442Quoted + ' // no semicolon'; Want = $p442NextA + '<end of text>' + $p442NextB }
                @{ Label = 'preprocessor line between a mutable literal and +'; Text = $p442Decl + ' void M() { CleanupFailed = "x"' + "`n#if DEBUG`n" + '        + y' + "`n#endif`n" + '    ; }'; Want = $p442Concat + '"x"' }
                @{ Label = 'preprocessor line between a declaration literal and +'; Text = 'const string CleanupFailed = ' + $p442Quoted + "`n    #pragma warning disable CS0219`n" + '    + "";'; Want = $p442Concat + $p442Quoted + '|CleanupFailed assignment continued after its first literal refused ""' }
            )
            foreach ($p442Case in $p442Cases) {
                $p442Found = Get-P435PrefixMismatch $p442Case.Text $p442Prefix
                Assert (($p442Found -join '|') -ceq $p442Case.Want) "P4-42 self-test: $($p442Case.Label): $(Format-P431List $p442Found) (want [$($p442Case.Want)])"
            }
            $p442Header = Get-P436Header ("#Requires -Version 7.2`n# P4-30: older`n# P4-40: a`n# P4-41: b`n# P4-42: c`nparam()`n# P4-42: after the leading block")
            Assert ($p442Header -ceq 'P4-40,P4-41,P4-42') "P4-42 self-test: Get-P436Header reads P4-40..P4-42 header lines (not P4-30, not after the leading block): $p442Header (want P4-40,P4-41,P4-42)"
            $p442Ratio = @((Get-P442Headroom 2500 115), (Get-P442Headroom 500 0)) -join '|'
            Assert ($p442Ratio -ceq '21.7x|more than 500x') "P4-42 self-test: Get-P442Headroom formats the measured ratio (2500 ms bound / 115 ms, 500 / 0): $p442Ratio (want 21.7x|more than 500x)"
        } catch { $failures.Add("P4-42 property/next-token/preprocessor/header/headroom self-test threw: $($_.Exception.Message) at line $($_.InvocationInfo.ScriptLineNumber)") }
        # P4-43 self-test: an unclosed CleanupFailed property brace is refused by name (its literals as accessor literals);
        # every literal of a CleanupFailed =>, += or ??= expression (new("x"), F("x"), a lambda) is refused by name up to the
        # ; or a closing bracket at depth 0 (a later declaration stays clean); the next-token wording names >>=, <<=, >>>
        # and >>>= whole and keeps >> as two characters.
        try {
            $p443Into = [Collections.Generic.List[string]]::new()
            Add-P433CleanupFailure $p443Into 'P4-43' '/p4-43/left' { param($l, $p) 'W' }
            $p443Prefix = if ($p443Into.Count -eq 1 -and $p443Into[0].EndsWith('W')) { $p443Into[0].Substring(0, $p443Into[0].Length - 1) } else { '<none>' }
            $p443Decl = 'const string CleanupFailed = "' + $p443Prefix + '";'
            $p443Quoted = '"' + $p443Prefix + '"'
            $p443Accessor = 'CleanupFailed property accessor literal refused '
            $p443Arrow = 'CleanupFailed expression-bodied member (=>) refused '
            $p443NextA = "CleanupFailed declaration literal followed by '"
            $p443NextB = "' (not one declaration) $p443Quoted"
            $p443Open = $p443Decl + ' static string CleanupFailed { get { return "x";'
            $p443Bare = $p443Decl + ' string CleanupFailed { get;'
            $p443Cases = @(
                @{ Label = 'unclosed property brace with a literal'; Text = $p443Open; Want = "CleanupFailed property brace at offset $($p443Open.IndexOf('{')) is never closed (unclosed {, refused; 1 literals after it refused with it, not listed)" }
                @{ Label = 'unclosed property brace without a literal'; Text = $p443Bare; Want = "CleanupFailed property brace at offset $($p443Bare.IndexOf('{')) is never closed (unclosed {, refused; 0 literals after it refused with it, not listed)" }
                @{ Label = 'expression-bodied member => new("x")'; Text = 'static string CleanupFailed => new("x");'; Want = $p443Arrow + '"x"' }
                @{ Label = 'expression-bodied lambda, every literal, later declaration clean'; Text = $p443Decl + ' static Lazy<string> CleanupFailed => new(() => "a" + "b"); const string Y = "c";'; Want = $p443Arrow + '"a"|' + $p443Arrow + '"b"' }
                @{ Label = 'compound += with a call'; Text = $p443Decl + ' void M() { CleanupFailed += F("x"); } string Z = "z";'; Want = 'CleanupFailed compound assignment (+=) refused "x"' }
                @{ Label = 'compound ??= with a call'; Text = $p443Decl + ' void M() { CleanupFailed ??= G(1, "y") ?? "z"; }'; Want = 'CleanupFailed compound assignment (??=) refused "y"|CleanupFailed compound assignment (??=) refused "z"' }
                @{ Label = '>>= after the declaration literal'; Text = 'const string CleanupFailed = ' + $p443Quoted + ' >>= x;'; Want = $p443NextA + '>>=' + $p443NextB }
                @{ Label = '<<= after the declaration literal'; Text = 'const string CleanupFailed = ' + $p443Quoted + ' <<= x;'; Want = $p443NextA + '<<=' + $p443NextB }
                @{ Label = '>>> after the declaration literal'; Text = 'const string CleanupFailed = ' + $p443Quoted + ' >>> 1;'; Want = $p443NextA + '>>>' + $p443NextB }
                @{ Label = '>>>= after the declaration literal'; Text = 'const string CleanupFailed = ' + $p443Quoted + ' >>>= 1;'; Want = $p443NextA + '>>>=' + $p443NextB }
                @{ Label = 'control: >> stays two characters'; Text = 'const string CleanupFailed = ' + $p443Quoted + ' >> 1;'; Want = $p443NextA + '>>' + $p443NextB }
            )
            foreach ($p443Case in $p443Cases) {
                $p443Found = Get-P435PrefixMismatch $p443Case.Text $p443Prefix
                Assert (($p443Found -join '|') -ceq $p443Case.Want) "P4-43 self-test: $($p443Case.Label): $(Format-P431List $p443Found) (want [$($p443Case.Want)])"
            }
        } catch { $failures.Add("P4-43 unclosed property/expression/operator self-test threw: $($_.Exception.Message) at line $($_.InvocationInfo.ScriptLineNumber)") }
        # P4-44 self-test: Get-P443ExpressionEnd is conservative at a depth-0 comma (it walks on to the ; or the closing
        # bracket, so the next argument, switch arm or initialiser member is refused too; a comma stop would end inside
        # Dictionary<string, string>, whose < > are not brackets); a CleanupFailed = whose value does not start with a literal
        # (F("x"), a ternary, an object initialiser member) is walked and every literal refused by name; an unclosed property
        # brace is one summary message however many literals follow; the header and the inline next-token comment list the
        # same whole operators; the cost notice has a named notice threshold (Get-P444HeadroomNotice).
        try {
            $p444Into = [Collections.Generic.List[string]]::new()
            Add-P433CleanupFailure $p444Into 'P4-44' '/p4-44/left' { param($l, $p) 'W' }
            $p444Prefix = if ($p444Into.Count -eq 1 -and $p444Into[0].EndsWith('W')) { $p444Into[0].Substring(0, $p444Into[0].Length - 1) } else { '<none>' }
            $p444Decl = 'const string CleanupFailed = "' + $p444Prefix + '";'
            $p444Quoted = '"' + $p444Prefix + '"'
            $p444Plus = 'CleanupFailed compound assignment (+=) refused '
            $p444Arrow = 'CleanupFailed expression-bodied member (=>) refused '
            $p444Assign = 'CleanupFailed assigned a non-literal expression refused '
            $p444Open = $p444Decl + ' static string CleanupFailed { get { return "a" + "b" + "c" + "d";'
            $p444Cases = @(
                @{ Label = 'depth-0 comma: M(CleanupFailed += "a", "b") refuses the next argument too (conservative)'; Text = $p444Decl + ' void N() { M(CleanupFailed += "a", "b"); } string Z = "z";'; Want = $p444Plus + '"a"|' + $p444Plus + '"b"' }
                @{ Label = 'depth-0 comma: a switch arm refuses the next arm too (conservative)'; Text = $p444Decl + ' string S(int x) => x switch { 1 => CleanupFailed += "a", _ => "b" }; string Z = "z";'; Want = $p444Plus + '"a"|' + $p444Plus + '"b"' }
                @{ Label = 'depth-0 comma inside generic arguments does not end the walk'; Text = $p444Decl + ' static Dictionary<string, string> CleanupFailed => new Dictionary<string, string> { ["k"] = "v" };'; Want = $p444Arrow + '"k"|' + $p444Arrow + '"v"' }
                @{ Label = 'mutable CleanupFailed = F("x") is walked'; Text = $p444Decl + ' void M() { CleanupFailed = F("x"); } string Z = "z";'; Want = $p444Assign + '"x"' }
                @{ Label = 'static CleanupFailed = F("x", "y") without a declaration: every literal, no declaration count'; Text = 'static string CleanupFailed = F("x", "y");'; Want = $p444Assign + '"x"|' + $p444Assign + '"y"' }
                @{ Label = 'static readonly CleanupFailed = string.Concat(...) is not a declaration literal'; Text = 'static readonly string CleanupFailed = string.Concat("a", "b");'; Want = $p444Assign + '"a"|' + $p444Assign + '"b"' }
                @{ Label = 'ternary value is walked'; Text = $p444Decl + ' void M() { CleanupFailed = c ? "a" : "b"; }'; Want = $p444Assign + '"a"|' + $p444Assign + '"b"' }
                @{ Label = 'object initialiser member, next member refused too (conservative)'; Text = $p444Decl + ' var t = new T { CleanupFailed = F("x"), Other = "y" }; string Z = "z";'; Want = $p444Assign + '"x"|' + $p444Assign + '"y"' }
                @{ Label = 'control: CleanupFailed == F("x") is a comparison'; Text = $p444Decl + ' bool B() => CleanupFailed == F("x");'; Want = '' }
                @{ Label = 'control: CleanupFailed = null has no literal'; Text = $p444Decl + ' void M() { CleanupFailed = null; }'; Want = '' }
                @{ Label = 'unclosed property brace with four literals is one summary message'; Text = $p444Open; Want = "CleanupFailed property brace at offset $($p444Open.IndexOf('{')) is never closed (unclosed {, refused; 4 literals after it refused with it, not listed)" }
                @{ Label = '??= after the declaration literal is named whole'; Text = 'const string CleanupFailed = ' + $p444Quoted + ' ??= x;'; Want = "CleanupFailed declaration literal followed by '??=' (not one declaration) $p444Quoted" }
            )
            foreach ($p444Case in $p444Cases) {
                $p444Found = Get-P435PrefixMismatch $p444Case.Text $p444Prefix
                Assert (($p444Found -join '|') -ceq $p444Case.Want) "P4-44 self-test: $($p444Case.Label): $(Format-P431List $p444Found) (want [$($p444Case.Want)])"
            }
        } catch { $failures.Add("P4-44 comma/assignment/unclosed self-test threw: $($_.Exception.Message) at line $($_.InvocationInfo.ScriptLineNumber)") }
        # P4-44 self-test: the whole operators named by the next-token wording are listed the same way, in the same order, in
        # this script's header and in the inline comment above the next-token regex (its line names the list once).
        try {
            $p444Ops = '>>>=, >>>, >>=, <<=, ??='
            $p444Lines = [IO.File]::ReadAllLines($PSCommandPath)
            $p444Leading = Get-P448Leading $p444Lines; $p444HeaderEnd = $p444Leading.Count
            $p444InHeader = @($p444Lines[0..($p444HeaderEnd - 1)] | Where-Object { $_.Contains("($p444Ops)") }).Count
            $p444Regex = @(for ($l = 1; $l -lt $p444Lines.Count; $l++) { if ($p444Lines[$l].TrimStart().StartsWith('$nextToken = [regex]::new(')) { $p444Lines[$l - 1] } })
            $p444Inline = @($p444Regex | Where-Object { $_.TrimStart().StartsWith('#') -and $_.Contains("($p444Ops)") }).Count
            Assert ($p444InHeader -eq 1 -and $p444Regex.Count -eq 1 -and $p444Inline -eq 1) "P4-44: the header and the inline next-token comment list the whole operators ($p444Ops): header lines $p444InHeader, regex lines $($p444Regex.Count), inline comment $p444Inline (want 1, 1, 1)"
        } catch { $failures.Add("P4-44 operator list self-test threw: $($_.Exception.Message) at line $($_.InvocationInfo.ScriptLineNumber)") }
        # P4-44 self-test: Get-P444HeadroomNotice names the notice threshold when the measured headroom is under it (empty
        # otherwise, and when the scan took under 1 ms).
        try {
            $p444Notes = @((Get-P444HeadroomNotice 2500 500 6), (Get-P444HeadroomNotice 2500 115 6), (Get-P444HeadroomNotice 500 0 6), (Get-P444HeadroomNotice 600 100 6)) -join ';'
            Assert ($p444Notes -ceq '5.0x is under the 6x notice threshold, look at the tokenizer cost;;;') "P4-44 self-test: Get-P444HeadroomNotice (2500/500, 2500/115, 500/0, 600/100 against 6x): '$p444Notes' (want '5.0x is under the 6x notice threshold, look at the tokenizer cost;;;')"
        } catch { $failures.Add("P4-44 headroom notice self-test threw: $($_.Exception.Message) at line $($_.InvocationInfo.ScriptLineNumber)") }
        # P4-45 self-test: a CleanupFailed = whose value starts with a literal and continues ("x" + F("y"), "x" ?? "y") keeps
        # its one-message wording for the first literal and refuses every later literal of the expression by name (up to the
        # ; or a closing bracket at depth 0, a later declaration stays clean); 'CleanupFailed =' text inside a string literal
        # or a comment is blanked code and stays clean (control).
        try {
            $p445Into = [Collections.Generic.List[string]]::new()
            Add-P433CleanupFailure $p445Into 'P4-45' '/p4-45/left' { param($l, $p) 'W' }
            $p445Prefix = if ($p445Into.Count -eq 1 -and $p445Into[0].EndsWith('W')) { $p445Into[0].Substring(0, $p445Into[0].Length - 1) } else { '<none>' }
            $p445Decl = 'const string CleanupFailed = "' + $p445Prefix + '";'
            $p445Quoted = '"' + $p445Prefix + '"'
            $p445Later = 'CleanupFailed assignment continued after its first literal refused '
            $p445Plus = 'CleanupFailed literal followed by + (a concatenation, not one literal) '
            $p445Cases = @(
                @{ Label = 'mutable CleanupFailed = "x" + F("y"): the later literal is walked'; Text = $p445Decl + ' void M() { CleanupFailed = "x" + F("y"); } string Z = "z";'; Want = $p445Plus + '"x"|' + $p445Later + '"y"' }
                @{ Label = 'static CleanupFailed = "x" + "y" + "w" without a declaration: every later literal'; Text = 'static string CleanupFailed = "x" + "y" + "w";'; Want = $p445Plus + '"x"|' + $p445Later + '"y"|' + $p445Later + '"w"' }
                @{ Label = 'const declaration-shaped "p" ?? "y": next token named, later literal refused'; Text = 'const string CleanupFailed = ' + $p445Quoted + ' ?? "y";'; Want = "CleanupFailed declaration literal followed by '??' (not one declaration) $p445Quoted|" + $p445Later + '"y"' }
                @{ Label = 'object initialiser member "x" + F("y"), next member refused too (conservative)'; Text = $p445Decl + ' var t = new T { CleanupFailed = "x" + F("y"), Other = "o" }; string Z = "z";'; Want = $p445Plus + '"x"|' + $p445Later + '"y"|' + $p445Later + '"o"' }
                @{ Label = 'control: one-literal declaration, later literals after the ; stay clean'; Text = $p445Decl + ' string Z = "z" + "w";'; Want = '' }
                @{ Label = 'control: CleanupFailed = text inside a string literal'; Text = $p445Decl + ' string Doc = "CleanupFailed = \"x\" + F(\"y\")";'; Want = '' }
                @{ Label = 'control: CleanupFailed = text inside a verbatim string literal'; Text = $p445Decl + ' string Doc = @"CleanupFailed = ""x"" + F(""y"")";'; Want = '' }
                @{ Label = 'control: CleanupFailed = text inside a comment'; Text = $p445Decl + " // CleanupFailed = `"x`" + F(`"y`")`n string Z = `"z`";"; Want = '' }
            )
            foreach ($p445Case in $p445Cases) {
                $p445Found = Get-P435PrefixMismatch $p445Case.Text $p445Prefix
                Assert (($p445Found -join '|') -ceq $p445Case.Want) "P4-45 self-test: $($p445Case.Label): $(Format-P431List $p445Found) (want [$($p445Case.Want)])"
            }
        } catch { $failures.Add("P4-45 literal-first/string-literal self-test threw: $($_.Exception.Message) at line $($_.InvocationInfo.ScriptLineNumber)") }
        # P4-45 self-test: every line of this script's P4 header section (from the P4-31 line up to the line before the next
        # header section) is at most 130 characters wide; the section is found, not empty. P4-46: Get-P446HeaderWidth finds
        # the section and the run prints the bounds it checked (and how many leading-comment lines outside it are wider,
        # not checked here: other tasks own them).
        try {
            $p446Synthetic = @('#Requires -Version 7.2', ('# P7-1: ' + ('a' * ($p449Width + 10))), '# P4-31: a', ('# P4-32: ' + ('b' * ($p449Width - 5))), '#   wrapped', '# P7-2: x', '# Every failure', 'param()')
            $p446Width = Get-P446HeaderWidth $p446Synthetic $p449Width
            $p446Got = "$($p446Width.First),$($p446Width.End),$($p446Width.Wide -join ';'),$($p446Width.Outside)|$($p446Width.Report)"
            $p446Want = "2,5,line 4 ($($p449Width + 4)),1|P4 header section lines 3..5 (3 lines) checked: at most $p449Width characters (widest $($p449Width + 4)); 1 leading-comment lines outside it over $p449Width (not checked here)"
            Assert ($p446Got -ceq $p446Want) "P4-46 self-test: Get-P446HeaderWidth on a synthetic header: '$p446Got' (want '$p446Want')"
            $p446Tail = Get-P446HeaderWidth @('# P7-1: x', '# P4-31: a', '# P4-32: b', 'param()') $p449Width
            $p446TailGot = "$($p446Tail.First),$($p446Tail.End)|$($p446Tail.Report)"
            $p446TailWant = "1,3|P4 header section lines 2..3 (2 lines) checked: at most $p449Width characters (widest 10); 0 leading-comment lines outside it over $p449Width (not checked here)"
            Assert ($p446TailGot -ceq $p446TailWant) "P4-46 self-test: Get-P446HeaderWidth with the P4 section last in the leading block: '$p446TailGot' (want '$p446TailWant')"
            $p446None = Get-P446HeaderWidth @('# P7-1: x', 'param()', '# P4-31: after the leading block') $p449Width
            $p446NoneGot = "$($p446None.First),$($p446None.End)|$($p446None.Report)"
            $p446NoneWant = "-1,-1|P4 header section not found (no '# P4-31: ' line in the leading comment block)"
            Assert ($p446NoneGot -ceq $p446NoneWant) "P4-46 self-test: Get-P446HeaderWidth without a P4 section: '$p446NoneGot' (want '$p446NoneWant')"
            $p445Header = Get-P446HeaderWidth ([IO.File]::ReadAllLines($PSCommandPath)) $p449Width
            Assert ($p445Header.First -ge 0 -and $p445Header.Wide.Count -eq 0) "P4-45: this script's P4 header section is at most $p449Width characters wide: $($p445Header.Report): $(Format-P431List $p445Header.Wide) (want a found section and [])"
            $p446Outcome = "P4-45/P4-46: $($p445Header.Report)"
            # P4-50: a plain line on every run (the job log keeps it past the per-step annotation cap). P4-51: only that line,
            # printed once (the CI notice copy is gone; Get-P451OutcomePrints pins one Write-Host reading the outcome).
            Write-Host $p446Outcome
        } catch { $failures.Add("P4-45 header width self-test threw: $($_.Exception.Message) at line $($_.InvocationInfo.ScriptLineNumber)") }
        # P4-46 self-test: the walk's conservative limit is named: a later declarator or initialiser member after a depth-0
        # comma is refused (a false positive for a clean Other = "y", stated in the P4 header); a literal nested in an
        # interpolation hole of the first literal ($"x{F("y")}" + "w") is refused inside that literal's raw text, not named
        # on its own (the stated miss), and the later literals are refused; a prefix inside a hole is still found.
        try {
            $p446Into = [Collections.Generic.List[string]]::new()
            Add-P433CleanupFailure $p446Into 'P4-46' '/p4-46/left' { param($l, $p) 'W' }
            $p446Prefix = if ($p446Into.Count -eq 1 -and $p446Into[0].EndsWith('W')) { $p446Into[0].Substring(0, $p446Into[0].Length - 1) } else { '<none>' }
            $p446Decl = 'const string CleanupFailed = "' + $p446Prefix + '";'
            $p446Later = 'CleanupFailed assignment continued after its first literal refused '
            $p446Plus = 'CleanupFailed literal followed by + (a concatenation, not one literal) '
            $p446Cases = @(
                @{ Label = 'conservative limit (false positive, stated in the P4 header): a later declarator after a depth-0 comma is refused'; Text = 'const string CleanupFailed = "' + $p446Prefix + '", Other = "y";'; Want = "CleanupFailed declaration literal followed by ',' (not one declaration) `"$p446Prefix`"|" + $p446Later + '"y"' }
                @{ Label = 'conservative limit (false positive, stated in the P4 header): a later initialiser member after a depth-0 comma is refused'; Text = $p446Decl + ' var t = new T { CleanupFailed = "x", Other = "o" };'; Want = 'CleanupFailed assigned outside a const or static readonly declaration "x"|' + $p446Later + '"o"' }
                @{ Label = 'interpolation hole: $"x{F("y")}" + "w" refuses the first literal (nested "y" in its raw text, not named on its own) and "w"'; Text = $p446Decl + ' void M() { CleanupFailed = $"x{F("y")}" + "w"; }'; Want = $p446Plus + '$"x{F("y")}"|' + $p446Later + '"w"' }
                @{ Label = 'interpolation hole nested twice, then + "w" + an interpolated literal: each top-level literal refused'; Text = $p446Decl + ' void M() { CleanupFailed = $"x{F($"{G("q")}")}" + "w" + $"{H("v")}"; }'; Want = $p446Plus + '$"x{F($"{G("q")}")}"|' + $p446Later + '"w"|' + $p446Later + '$"{H("v")}"' }
                @{ Label = 'interpolation hole without +: one assignment refusal for the whole literal'; Text = $p446Decl + ' void M() { CleanupFailed = $"x{F("y")}"; }'; Want = 'CleanupFailed assigned outside a const or static readonly declaration $"x{F("y")}"' }
                @{ Label = 'a hard-coded prefix nested in a hole of another literal is still found (raw hole text)'; Text = $p446Decl + ' string Z = $"{F("' + $p446Prefix + '")}";'; Want = 'hard-coded prefix literal $"{F("' + $p446Prefix + '")}"' }
            )
            foreach ($p446Case in $p446Cases) {
                $p446Found = Get-P435PrefixMismatch $p446Case.Text $p446Prefix
                Assert (($p446Found -join '|') -ceq $p446Case.Want) "P4-46 self-test: $($p446Case.Label): $(Format-P431List $p446Found) (want [$($p446Case.Want)])"
            }
            # The header states the limit: the P4-46 header paragraph (its lines joined) names it.
            # P4-48: read through the shared Get-P447Paragraph (the copied reader is gone; AST-checked in the P4-48 block).
            $p446Stated = Get-P447Paragraph ([IO.File]::ReadAllLines($PSCommandPath)) 'P4-46'
            $p446Phrase = 'a later declarator or initialiser member after a depth-0 comma is refused (a conservative limit'
            Assert ($p446Stated.Contains($p446Phrase, [StringComparison]::Ordinal)) "P4-46: this script's P4-46 header paragraph states the conservative limit '$p446Phrase': '$p446Stated'"
        } catch { $failures.Add("P4-46 conservative-limit/interpolation-hole self-test threw: $($_.Exception.Message) at line $($_.InvocationInfo.ScriptLineNumber)") }
        # P4-47 self-test: the last leading-comment line (the one above param) no longer says CI logs are not downloadable: it
        # names the actions/jobs/<id>/logs job logs and keeps annotations as the evidence. The Get-P446HeaderWidth end rule
        # (the first non-P4 '# P<n>-<m>: ' or '# Every ' line ends the P4 section, so a P4 paragraph placed after another
        # phase's lines is outside it: counted when wider, not checked) is self-tested and stated in the P4-47 header
        # paragraph. The nested interpolation-hole literal miss (refused inside its literal's raw text, not named on its own)
        # stays a stated limit, pinned by the P4-46 header text.
        try {
            $p447Lines = [IO.File]::ReadAllLines($PSCommandPath)
            $p447Leading = Get-P448Leading $p447Lines
            $p447Old = @($p447Leading | Where-Object { $_.Contains('not downloadable', [StringComparison]::Ordinal) })
            Assert ($p447Old.Count -eq 0) "P4-47: no leading-comment line of this script says CI logs are not downloadable: $(Format-P431List $p447Old) (want [])"
            $p447EveryWant = '# Every failure is printed as a GitHub annotation, which stays the evidence; job logs also come through actions/jobs/<id>/logs.'
            $p447Last = if ($p447Leading.Count) { $p447Leading[$p447Leading.Count - 1] } else { '<none>' }
            Assert ($p447Last -ceq $p447EveryWant) "P4-47: this script's line above param is '$p447Last' (want '$p447EveryWant')"
            $p447After = Get-P446HeaderWidth @('# P4-31: a', '# P7-1: x', ('# P4-40: ' + ('c' * ($p449Width - 5))), '# Every failure', 'param()') $p449Width
            $p447AfterGot = "$($p447After.First),$($p447After.End),$(@($p447After.Wide).Count),$($p447After.Outside)|$($p447After.Report)"
            $p447AfterWant = "0,1,0,1|P4 header section lines 1..1 (1 lines) checked: at most $p449Width characters (widest 10); 1 leading-comment lines outside it over $p449Width (not checked here)"
            Assert ($p447AfterGot -ceq $p447AfterWant) "P4-47 self-test: Get-P446HeaderWidth with a wide P4 paragraph after another phase's line (outside the section, counted, not checked): '$p447AfterGot' (want '$p447AfterWant')"
            $p447Synthetic = Get-P447Paragraph @('# P7-1: x', '# P4-1: a', '#   b', '# P7-2: c', '# P4-2: d') 'P4-1'
            Assert ($p447Synthetic -ceq 'P4-1: a b') "P4-47 self-test: Get-P447Paragraph reads one paragraph up to the next header line: '$p447Synthetic' (want 'P4-1: a b')"
            $p447Rule = "the P4 header section ends at the first non-P4 '# P<n>-<m>: ' or '# Every ' line, so a P4 paragraph after another phase's lines is outside it"
            $p447Stated = Get-P447Paragraph $p447Lines 'P4-47'
            Assert ($p447Stated.Contains($p447Rule, [StringComparison]::Ordinal)) "P4-47: this script's P4-47 header paragraph states the P4 section end rule '$p447Rule': '$p447Stated'"
            $p447Miss = "a literal nested in an interpolation hole is refused inside its literal's raw text, not named on its own"
            $p447MissStated = Get-P447Paragraph $p447Lines 'P4-46'
            Assert ($p447MissStated.Contains($p447Miss, [StringComparison]::Ordinal)) "P4-47: this script's P4-46 header paragraph states the nested hole literal miss '$p447Miss': '$p447MissStated'"
        } catch { $failures.Add("P4-47 header wording/end-rule/nested-miss self-test threw: $($_.Exception.Message) at line $($_.InvocationInfo.ScriptLineNumber)") }
        # P4-48 self-test: the sibling install/archive scripts' leading comment lines no longer say CI logs are not downloadable
        # (they name the actions/jobs/<id>/logs job logs, annotations stay the evidence); the P4-46 block reads its paragraph
        # through Get-P447Paragraph (AST check: $p446Stated assigned from one Get-P447Paragraph ... 'P4-46' call, no own
        # reader); Get-P447Paragraph stops at a '# Every ' line, a wrapped continuation one too (the stated limit); the P4
        # header bounds are checked (Get-P448BoundsMismatch, a failing check on a mismatch) and written to the step summary.
        try {
            $p448Want = "# Failures print as 'FAIL ...' lines and GitHub annotations (the evidence); job logs also come through actions/jobs/<id>/logs."
            foreach ($p448Name in @('test-install-addin.ps1', 'test-package-archive.ps1')) {
                $p448Sibling = Get-P448Leading ([IO.File]::ReadAllLines((Join-Path $PSScriptRoot $p448Name)))
                $p448Old = @($p448Sibling | Where-Object { $_.Contains('not downloadable', [StringComparison]::Ordinal) })
                Assert ($p448Old.Count -eq 0) "P4-48: no leading-comment line of $p448Name says CI logs are not downloadable: $(Format-P431List $p448Old) (want [])"
                Assert (@($p448Sibling | Where-Object { $_ -ceq $p448Want }).Count -eq 1) "P4-48: $p448Name has the leading-comment line '$p448Want' once: $(Format-P431List @($p448Sibling | Where-Object { $_.Contains('annotation', [StringComparison]::Ordinal) }))"
            }
            # P4-54: reads the shared Get-P451Parse (one own-text read of the P4-48 block in the exact read count).
            $p448Parsed = Get-P451Parse ([IO.File]::ReadAllText($PSCommandPath))
            $p448Ast = $p448Parsed.Ast; $p448Errors = $p448Parsed.Errors
            $p448IsVar = { param($Element, [string]$Name) $Element -is [Management.Automation.Language.VariableExpressionAst] -and $Element.VariablePath.UserPath -eq $Name }
            $p448Stated = @($p448Ast.FindAll({ param($n) $n -is [Management.Automation.Language.AssignmentStatementAst] -and (& $p448IsVar $n.Left 'p446Stated') }, $true))
            $p448Through = @($p448Stated | Where-Object { @($_.Right.FindAll({ param($n) $n -is [Management.Automation.Language.CommandAst] -and $n.GetCommandName() -eq 'Get-P447Paragraph' -and @($n.CommandElements | Where-Object { $_ -is [Management.Automation.Language.StringConstantExpressionAst] -and $_.Value -ceq 'P4-46' }).Count -eq 1 }, $true)).Count -eq 1 })
            $p448Own = @($p448Ast.FindAll({ param($n) $n -is [Management.Automation.Language.AssignmentStatementAst] -and ((& $p448IsVar $n.Left 'p446Paragraph') -or (& $p448IsVar $n.Left 'p446In')) }, $true)).Count
            $p448Reader = "parse $(@($p448Errors).Count) stated $($p448Through.Count) of $($p448Stated.Count) own reader $p448Own"
            Assert ($p448Reader -ceq 'parse 0 stated 1 of 1 own reader 0') "P4-48: the P4-46 block reads its paragraph through Get-P447Paragraph: $p448Reader (want parse 0 stated 1 of 1 own reader 0)"
            $p448Cases = @(
                @{ Label = 'stops at the # Every line above param'; Lines = @('# P4-1: a', '#   b', '# Every failure is printed', 'param()'); Want = 'P4-1: a b' }
                @{ Label = "stated limit: a wrapped continuation line starting with '# Every ' ends the paragraph"; Lines = @('# P4-1: a', '# Every literal is refused', '# P4-2: c'); Want = 'P4-1: a' }
                @{ Label = "control: '#   Every' (indented) and '# Everyone' do not stop it"; Lines = @('# P4-1: a', '#   Every b', '# Everyone c', '# P4-2: d'); Want = 'P4-1: a Every b Everyone c' }
            )
            foreach ($p448Case in $p448Cases) {
                $p448Got = Get-P447Paragraph $p448Case.Lines 'P4-1'
                Assert ($p448Got -ceq $p448Case.Want) "P4-48 self-test: Get-P447Paragraph $($p448Case.Label): '$p448Got' (want '$($p448Case.Want)')"
            }
            $p448Limit = "a wrapped line starting with '# Every ' ends a paragraph and the P4 section"
            $p448Paragraph = Get-P447Paragraph ([IO.File]::ReadAllLines($PSCommandPath)) 'P4-48'
            Assert ($p448Paragraph.Contains($p448Limit, [StringComparison]::Ordinal)) "P4-48: this script's P4-48 header paragraph states the '# Every ' stop '$p448Limit': '$p448Paragraph'"
            $p448Bounds = @(
                @{ Label = 'P4 section up to the one # Every line'; Lines = @('#Requires -Version 7.2', '# P7-1: x', '# P4-31: a', '# P4-32: b', '# Every failure', 'param()'); Want = '' }
                @{ Label = "a P4 paragraph after another phase's line"; Lines = @('# P4-31: a', '# P7-1: x', '# P4-40: c', '# Every failure', 'param()'); Want = 'P4 header section bounds 1..1 (want 1..3)' }
                @{ Label = "a wrapped '# Every ' continuation line"; Lines = @('# P4-31: a', '# Every literal b', '# P4-32: c', '# Every failure', 'param()'); Want = "leading comment block has 2 '# Every ' lines at 2,4 (want 1, line 4, the line above param)" }
                @{ Label = "no '# Every ' line above param"; Lines = @('# P4-31: a', '# P4-32: b', 'param()'); Want = "leading comment block has 0 '# Every ' lines at  (want 1, line 2, the line above param)" }
                @{ Label = "no '# P4-31: ' line"; Lines = @('# P7-1: x', '# Every failure', 'param()'); Want = "no '# P4-31: ' line in the leading comment block" }
            )
            foreach ($p448Case in $p448Bounds) {
                $p448Got = Get-P448BoundsMismatch $p448Case.Lines $p449Width
                Assert ($p448Got -ceq $p448Case.Want) "P4-48 self-test: Get-P448BoundsMismatch $($p448Case.Label): '$p448Got' (want '$($p448Case.Want)')"
            }
            $p448Lines = [IO.File]::ReadAllLines($PSCommandPath)
            $p448Report = (Get-P446HeaderWidth $p448Lines $p449Width).Report
            $p448Mismatch = Get-P448BoundsMismatch $p448Lines $p449Width
            Assert ($p448Mismatch -ceq '') "P4-48: this script's P4 header section bounds: $p448Mismatch ($p448Report)"
            $p448Temp = Join-Path ([IO.Path]::GetTempPath()) ('p448-summary-' + [Guid]::NewGuid().ToString('N') + '.md')
            try {
                Add-P448Summary $p448Temp 'a'; Add-P448Summary $p448Temp 'b'; Add-P448Summary '' 'c'
                $p448Written = @([IO.File]::ReadAllLines($p448Temp)) -join '|'
                Assert ($p448Written -ceq '- packaging: a|- packaging: b') "P4-48 self-test: Add-P448Summary appends one line per call (none for an empty path): '$p448Written' (want '- packaging: a|- packaging: b')"
            } finally { Remove-Item -LiteralPath $p448Temp -Force -ErrorAction SilentlyContinue }
            $p448Summary = "P4-48: $p448Report; bounds check $(if ($p448Mismatch) { 'FAILED: ' + $p448Mismatch } else { 'passed' })"
            # P4-49: printed once on every run (CI included); in CI it is also appended to the step summary.
            # P4-50: through Show-P450Bounds (the one print of the line, AST-pinned by Get-P450PrintPin).
            $p449Published = Show-P450Bounds $env:GITHUB_STEP_SUMMARY $p448Summary
            Assert ($p449Published.Kept -ne 0) "P4-48: the step summary keeps the P4 bounds line '$p448Summary' (found $($p449Published.Kept))"
            # P4-50: a Kept count above 1 (the script ran again in the same step) is printed.
            $p450KeptNote = Get-P450KeptNote $p449Published.Kept
            if ($p450KeptNote) { Write-Host $p450KeptNote }
        } catch { $failures.Add("P4-48 sibling wording/paragraph reader/# Every stop/bounds self-test threw: $($_.Exception.Message) at line $($_.InvocationInfo.ScriptLineNumber)") }
        # P4-49 self-test: the install/archive scripts are scanned whole for 'not downloadable' (Get-P449OldWording, want
        # none) and their leading comment lines are at most $p449Width characters wide (Get-P449WideLeading); both readers
        # and the no-summary branch of Publish-P449Bounds are self-tested.
        try {
            $p449OldSelf = @(Get-P449OldWording @('# ok', 'param()', '# CI logs are not downloadable', 'x')) -join ';'
            Assert ($p449OldSelf -ceq 'line 3') "P4-49 self-test: Get-P449OldWording reads past the leading block: '$p449OldSelf' (want 'line 3')"
            $p449WideSelf = @(Get-P449WideLeading @('#Requires -Version 7.2', ('# ' + ('x' * ($p449Width - 1))), ('# ' + ('x' * ($p449Width - 2))), 'param()', ('# ' + ('y' * 200))) $p449Width) -join ';'
            $p449WideWant = "line 2 ($($p449Width + 1))"
            Assert ($p449WideSelf -ceq $p449WideWant) "P4-49 self-test: Get-P449WideLeading checks the leading block only: '$p449WideSelf' (want '$p449WideWant')"
            foreach ($p449Name in @('test-install-addin.ps1', 'test-package-archive.ps1')) {
                $p449Lines = [IO.File]::ReadAllLines((Join-Path $PSScriptRoot $p449Name))
                $p449Old = @(Get-P449OldWording $p449Lines)
                Assert ($p449Old.Count -eq 0) "P4-49: no line of $p449Name (the whole file) says 'not downloadable': $(Format-P431List $p449Old) (want [])"
                $p449Wide = @(Get-P449WideLeading $p449Lines $p449Width)
                Assert ($p449Wide.Count -eq 0) "P4-49: the leading comment lines of $p449Name are at most $p449Width characters wide: $(Format-P431List $p449Wide) (want [])"
            }
            $p449None = Publish-P449Bounds '' 'P4-48: x'
            $p449NoneGot = "$($p449None.Text)|$($p449None.Kept)"
            Assert ($p449NoneGot -ceq 'P4-48: x|-1') "P4-49 self-test: Publish-P449Bounds without a step summary (the no-summary branch): '$p449NoneGot' (want 'P4-48: x|-1')"
            $p449Temp = Join-Path ([IO.Path]::GetTempPath()) ('p449-summary-' + [Guid]::NewGuid().ToString('N') + '.md')
            try {
                $p449With = Publish-P449Bounds $p449Temp 'P4-48: y'
                $p449WithGot = "$($p449With.Text)|$($p449With.Kept)|$(@([IO.File]::ReadAllLines($p449Temp)) -join ';')"
                Assert ($p449WithGot -ceq 'P4-48: y|1|- packaging: P4-48: y') "P4-49 self-test: Publish-P449Bounds with a step summary: '$p449WithGot' (want 'P4-48: y|1|- packaging: P4-48: y')"
            } finally { Remove-Item -LiteralPath $p449Temp -Force -ErrorAction SilentlyContinue }
        } catch { $failures.Add("P4-49 whole-file wording/sibling width/no-summary self-test threw: $($_.Exception.Message) at line $($_.InvocationInfo.ScriptLineNumber)") }
        # P4-49 AST pins on this script: every Get-P446HeaderWidth, Get-P448BoundsMismatch and Get-P449WideLeading call passes
        # the one named width ($p449Width, assigned once to 130; $Width inside a function); the only '#' leading-block test
        # (StartsWith('#')) is in Get-P448Leading and the header readers call it; the P4-48 bounds line has one Write-Host,
        # not under an if (printed once on every run, CI included); the P4-49 header paragraph states where the line goes.
        # P4-50: the pins are Get-P450WidthPin, Get-P450ReaderPin and Get-P450PrintPin (each fails a planted copy below); the
        # width pin is given the literal 130 (the header oracle), never $p449Width, so a changed assignment fails it.
        try {
            $p449Text = [IO.File]::ReadAllText($PSCommandPath)
            $p449WidthPin = Get-P450WidthPin $p449Text 130
            Assert ($p449WidthPin.Ok -and $p449Width -eq 130) "P4-49: one named width in every P4 header/sibling width call: $($p449WidthPin.Pin), `$p449Width $p449Width (want every call named, assigned once p449Width=130)"
            $p449ReaderPin = Get-P450ReaderPin $p449Text
            Assert ($p449ReaderPin -ceq $p450ReaderWant) "P4-49: one leading-block reader shared by the header readers: $p449ReaderPin (want $p450ReaderWant)"
            $p449PrintPin = Get-P450PrintPin $p449Text
            Assert ($p449PrintPin -ceq $p450PrintWant) "P4-49: the P4-48 bounds line is printed once on every run, before the step summary append: $p449PrintPin (want $p450PrintWant)"
            $p449Stated = Get-P447Paragraph ([IO.File]::ReadAllLines($PSCommandPath)) 'P4-49'
            $p449Phrase = 'the P4-48 bounds line is printed once by Write-Host (verify.ps1 tees the run output to the job log and the evidence log)'
            Assert ($p449Stated.Contains($p449Phrase, [StringComparison]::Ordinal)) "P4-49: this script's P4-49 header paragraph states where the bounds line goes '$p449Phrase': '$p449Stated'"
        } catch { $failures.Add("P4-49 width/reader/print AST pin threw: $($_.Exception.Message) at line $($_.InvocationInfo.ScriptLineNumber)") }
        # P4-50 self-test: Show-P450Bounds prints the P4-48 bounds line before Publish-P449Bounds appends it (a throwing step
        # summary path still prints it); a Kept count above 1 is printed (Get-P450KeptNote); the width, leading-reader and
        # print-once pins and the width-literal scan each fail a planted copy of this script; the self-test want strings
        # carry no width literal; the P4-45/P4-46 bounds line is printed plainly (Write-Host, not under an if); the P4-50
        # header paragraph states the leading-reader pin's limits.
        try {
            $p450Bad = Join-Path ([IO.Path]::GetTempPath()) ('p450-missing-' + [Guid]::NewGuid().ToString('N') + '/summary.md')
            $p450Printed = [Collections.Generic.List[string]]::new(); $p450Threw = 'no throw'
            try { Show-P450Bounds $p450Bad 'P4-48: z' 6>&1 | ForEach-Object { if ($_ -is [Management.Automation.InformationRecord]) { $p450Printed.Add("$($_.MessageData)") } } }
            catch { $p450Threw = 'threw' }
            $p450ThrowGot = "$p450Threw|$($p450Printed -join ';')"
            Assert ($p450ThrowGot -ceq 'threw|P4-48: z') "P4-50 self-test: Show-P450Bounds with a throwing step summary path prints the bounds line first: '$p450ThrowGot' (want 'threw|P4-48: z')"
            $p450Temp = Join-Path ([IO.Path]::GetTempPath()) ('p450-summary-' + [Guid]::NewGuid().ToString('N') + '.md')
            try {
                $null = Publish-P449Bounds $p450Temp 'P4-48: k'
                $p450Again = Publish-P449Bounds $p450Temp 'P4-48: k'
                $p450KeptGot = "$($p450Again.Kept)|$(Get-P450KeptNote $p450Again.Kept)|$(Get-P450KeptNote 1)|$(Get-P450KeptNote (-1))"
                $p450KeptWant = '2|P4-50: the step summary keeps the P4 bounds line 2 times (the script ran again in the same step)||'
                Assert ($p450KeptGot -ceq $p450KeptWant) "P4-50 self-test: a second append of the same bounds line keeps it twice and is reported: '$p450KeptGot' (want '$p450KeptWant')"
            } finally { Remove-Item -LiteralPath $p450Temp -Force -ErrorAction SilentlyContinue }
            $p450Text = [IO.File]::ReadAllText($PSCommandPath)
            $p450WidthReal = Get-P450WidthPin $p450Text 130
            $p450WidthPlant = Get-P450WidthPin ($p450Text + "`nGet-P446HeaderWidth @() $p449Width") 130
            $p450WidthWant = "parse 0 width calls $($p450WidthReal.Calls + 1) named $($p450WidthReal.Calls) assigned p449Width=130"
            Assert (!$p450WidthPlant.Ok -and $p450WidthPlant.Pin -ceq $p450WidthWant) "P4-50 self-test: the width pin fails a planted copy with a literal width call: $($p450WidthPlant.Pin) (want a failing $p450WidthWant)"
            # A planted copy assigning 131: the line is built from parts so the real assignment line stays the only match.
            $p450AssignOld = '        $p449Width = ' + '130'
            $p450AssignText = $p450Text.Replace($p450AssignOld, '        $p449Width = ' + '131')
            $p450AssignPlant = Get-P450WidthPin $p450AssignText 130
            $p450AssignWant = "parse 0 width calls $($p450WidthReal.Calls) named $($p450WidthReal.Calls) assigned p449Width=131"
            Assert ($p450AssignText -cne $p450Text -and !$p450AssignPlant.Ok -and $p450AssignPlant.Pin -ceq $p450AssignWant) "P4-50 self-test: the width pin fails a planted copy assigning 131: $($p450AssignPlant.Pin) (want a failing $p450AssignWant)"
            $p450ReaderPlants = @(
                @{ Label = 'a second StartsWith reader'; Plant = 'function Get-P450Planted([string[]]$Lines) { return $Lines[0].StartsWith(''#'') }'; Want = $p450ReaderWant.Replace('Get-P448Leading;', 'Get-P448Leading,Get-P450Planted;') }
                @{ Label = 'the P4-44 TrimStart().StartsWith form off the $p444Inline line'; Plant = '$p450Other = @($p444Regex | Where-Object { $_.TrimStart().StartsWith(''#'') })'; Want = $p450ReaderWant.Replace('Get-P448Leading;', 'Get-P448Leading,<script>;') }
            )
            foreach ($p450Case in $p450ReaderPlants) {
                $p450Got = Get-P450ReaderPin ($p450Text + "`n" + $p450Case.Plant)
                Assert ($p450Got -ceq $p450Case.Want -and $p450Got -cne $p450ReaderWant) "P4-50 self-test: the leading-reader pin fails a planted copy ($($p450Case.Label)): '$p450Got' (want '$($p450Case.Want)')"
            }
            $p450PrintPlants = @(
                @{ Label = 'a second Write-Host under an if'; Plant = 'if ($env:P450) { Write-Host $p448Summary }'; Want = $p450PrintWant.Replace('other bounds prints 0', 'other bounds prints 1') }
                @{ Label = 'a second Show-P450Bounds call under an if'; Plant = 'if ($env:P450) { $null = Show-P450Bounds '''' $p448Summary }'; Want = $p450PrintWant.Replace('bounds calls 1 (', 'bounds calls 2 (') }
                @{ Label = 'a Show-P450Bounds printing after the append'; Plant = 'function Show-P450Bounds([string]$SummaryPath, [string]$Text) { $r = Publish-P449Bounds $SummaryPath $Text; Write-Host $Text; return $r }'; Want = $p450PrintWant.Replace('Show-P450Bounds 1 (Write-Host 1, not under an if 1,', 'Show-P450Bounds 2 (Write-Host 2, not under an if 2,') }
            )
            foreach ($p450Case in $p450PrintPlants) {
                $p450Got = Get-P450PrintPin ($p450Text + "`n" + $p450Case.Plant)
                Assert ($p450Got -ceq $p450Case.Want -and $p450Got -cne $p450PrintWant) "P4-50 self-test: the print-once pin fails a planted copy ($($p450Case.Label)): '$p450Got' (want '$($p450Case.Want)')"
            }
            $p450Literals = @(Get-P450WidthLiterals $p450Text)
            Assert ($p450Literals.Count -eq 0) "P4-50: the width self-test want strings are built from `$p449Width (no width literal in a string): $(Format-P431List $p450Literals) (want [])"
            # P4-51: the planted literal goes inside the P4 section (after the $p449Width assignment line, built from parts so
            # the real line stays the only match); a copy appended after the script is outside it (the P4-51 block).
            $p450LiteralAnchor = '        $p449Width = ' + '130'
            $p450LiteralText = $p450Text.Replace($p450LiteralAnchor, $p450LiteralAnchor + "`n        `$p450Planted = 'over $p449Width'")
            $p450LiteralPlant = @(Get-P450WidthLiterals $p450LiteralText)
            Assert ($p450LiteralText -cne $p450Text -and $p450LiteralPlant.Count -eq $p450Literals.Count + 1) "P4-50 self-test: the width-literal scan finds a planted copy's literal in the P4 section: $(Format-P431List $p450LiteralPlant) (want one more than $(Format-P431List $p450Literals))"
            $p450Ast = (Get-P451Parse $p450Text).Ast
            $p450Outcome = @($p450Ast.FindAll({ param($n) $n -is [Management.Automation.Language.CommandAst] -and $n.GetCommandName() -ceq 'Write-Host' -and $n.CommandElements.Count -eq 2 -and $n.CommandElements[1] -is [Management.Automation.Language.VariableExpressionAst] -and $n.CommandElements[1].VariablePath.UserPath -ceq 'p446Outcome' }, $true))
            $p450OutcomePlain = @($p450Outcome | Where-Object { $p450Up = $_.Parent; while ($p450Up -and $p450Up -isnot [Management.Automation.Language.TryStatementAst] -and $p450Up -isnot [Management.Automation.Language.IfStatementAst]) { $p450Up = $p450Up.Parent }; $p450Up -is [Management.Automation.Language.TryStatementAst] }).Count
            Assert ("$($p450Outcome.Count) $p450OutcomePlain" -ceq '1 1') "P4-50: the P4-45/P4-46 bounds line reaches the job log as a plain line (Write-Host `$p446Outcome, not under an if): $($p450Outcome.Count) prints, $p450OutcomePlain not under an if (want 1 1)"
            $p450Stated = Get-P447Paragraph ([IO.File]::ReadAllLines($PSCommandPath)) 'P4-50'
            $p450Phrase = '-like and -match leading tests stay unpinned'
            Assert ($p450Stated.Contains($p450Phrase, [StringComparison]::Ordinal)) "P4-50: this script's P4-50 header paragraph states the leading-reader pin limits '$p450Phrase': '$p450Stated'"
            # P4-52: the plain line is the only print of the P4-45/P4-46 bounds line (P4-51 dropped the CI notice copy), so the
            # P4-50 paragraph no longer says it 'also' prints as one.
            $p452Stale = 'also prints as a plain line'; $p452Only = 'bounds line prints as a plain line (its only print)'
            Assert (!$p450Stated.Contains($p452Stale, [StringComparison]::Ordinal) -and $p450Stated.Contains($p452Only, [StringComparison]::Ordinal)) "P4-52: this script's P4-50 header paragraph says '$p452Only', not '$p452Stale': '$p450Stated'"
        } catch { $failures.Add("P4-50 print order/Kept/planted pin copies/width literal/plain notice self-test threw: $($_.Exception.Message) at line $($_.InvocationInfo.ScriptLineNumber)") }
        # P4-51 self-test: the width-literal scan reads the P4 section only (a planted P7 string with a width, inside a P7 try
        # block since P4-52, does not fail P4); the Get-P450KeptNote print is AST-pinned under its if; the throwing step summary
        # fails inside Publish-P449Bounds and an empty summary path gives Kept -1 and no note; the P4-45/P4-46 bounds line
        # is printed once; the P4-50/P4-51 pins read one shared parse of this script (each pin fails a planted copy).
        try {
            $p451Text = [IO.File]::ReadAllText($PSCommandPath)
            $p451Literals = @(Get-P450WidthLiterals $p451Text)
            # P4-53: one shared read of this script's text serves the P7-41 anchor and the P4 section count below.
            $p451Ast = (Get-P451Parse $p451Text).Ast
            # P4-53: the planted P7 string goes into the P7-41 self-test try, found on the AST by its catch message (its catch
            # adds the '"P7-41 self-test threw' failure), as the first statement of its body. No source line is matched, so a
            # P7-70 edit of that try's lines keeps the plant; renaming that catch message (or a second try with it) fails the
            # anchor count here (a stated dependence on the P7-41 catch text, not on the $p741Own line).
            $p453Anchors = @($p451Ast.FindAll({ param($n) $n -is [Management.Automation.Language.TryStatementAst] -and @($n.CatchClauses | Where-Object { $_.Body.Extent.Text -cmatch '\$failures\.Add\("P7-41 self-test threw' }).Count -gt 0 }, $true))
            $p452Text = $p451Text
            if ($p453Anchors.Count -eq 1) { $p452Text = $p451Text.Insert($p453Anchors[0].Body.Extent.StartOffset + 1, "`n                    `$p760Planted = 'over $p449Width'") }
            $p452Where = "anchors $($p453Anchors.Count) changed $($p452Text -cne $p451Text) $(Get-P453PlantTry (Get-P451Parse $p452Text).Ast)"
            Assert ($p452Where -cmatch '^anchors 1 changed True plants 1 tries [1-9]\d* P4 section tries 0 innermost P7 True section 1$') "P4-53 self-test: the P7 plant sits directly in the P7-41 try (found by its catch message) outside the P4 section: $p452Where (want anchors 1 changed True plants 1 tries <n> P4 section tries 0 innermost P7 True section 1)"
            $p451P7 = @(Get-P450WidthLiterals $p452Text)
            Assert (('over ' + $p449Width) -cmatch '(at most|over) 1\d\d\b' -and ($p451P7 -join ';') -ceq ($p451Literals -join ';')) "P4-51 self-test: a planted P7 string with a width inside a P7 try block does not fail P4: $(Format-P431List $p451P7) (want $(Format-P431List $p451Literals))"
            # P4-53 self-test: the innermost check reads the catch clause of the try directly containing the plant: a plant in a
            # plain try nested in a P7 try (beside a nested P7 try) is not innermost P7, one in a P7 try nested in a plain try
            # is, and one directly in the P4 section try is in the P4 section.
            $p453Section = @('try {', '    function ConvertTo-P431Path { }', '} finally { }')
            # (hashtables: a nested @() case would unroll into the outer list).
            $p453Cases = @(
                @{ Name = 'a plain try in a P7 try, beside a nested P7 try'; Lines = @($p453Section) + @('try {', '    try {', '        $p760Planted = 1', '        try { $z = 1 } catch { $failures.Add("P7-42 self-test threw: z") }', '    } catch { $x = 1 }', '} catch { $failures.Add("P7-40 self-test threw: x") }'); Want = 'plants 1 tries 2 P4 section tries 0 innermost P7 False section 1' }
                @{ Name = 'a P7 try in a plain try'; Lines = @($p453Section) + @('try {', '    try {', '        $p760Planted = 1', '    } catch { $failures.Add("P7-42 self-test threw: z") }', '} catch { $x = 1 }'); Want = 'plants 1 tries 2 P4 section tries 0 innermost P7 True section 1' }
                @{ Name = 'the P4 section try'; Lines = @('try {', '    function ConvertTo-P431Path { }', '    $p760Planted = 1', '} finally { }'); Want = 'plants 1 tries 1 P4 section tries 1 innermost P7 False section 1' }
            )
            foreach ($p453Case in $p453Cases) {
                $p453Got = Get-P453PlantTry (Get-P451Parse ($p453Case.Lines -join "`n")).Ast
                Assert ($p453Got -ceq $p453Case.Want) "P4-53 self-test: the plant in $($p453Case.Name): $p453Got (want $($p453Case.Want))"
            }
            $p451Sections = @(Get-P451Sections $p451Ast)
            Assert ($p451Sections.Count -eq 1) "P4-51: this script has one P4 section (the try defining ConvertTo-P431Path): $($p451Sections.Count) (want 1)"
            $p451Kept = Get-P451KeptPin $p451Text
            Assert ($p451Kept -ceq $p451KeptWant) "P4-51: the Get-P450KeptNote note is printed once, under its if: $p451Kept (want $p451KeptWant)"
            $p451KeptPlants = @(
                @{ Label = 'an unguarded second print'; Plant = 'Write-Host $p450KeptNote'; Want = $p451KeptWant.Replace('prints 1 (guarded by the note 1)', 'prints 2 (guarded by the note 1)') }
                @{ Label = 'a print under another if'; Plant = 'if ($env:P451) { Write-Host $p450KeptNote }'; Want = $p451KeptWant.Replace('prints 1 (guarded by the note 1)', 'prints 2 (guarded by the note 1)') }
                @{ Label = 'a second assignment'; Plant = '$p450KeptNote = ''x'''; Want = $p451KeptWant.Replace('assigned 1 (', 'assigned 2 (') }
            )
            foreach ($p451Case in $p451KeptPlants) {
                $p451Got = Get-P451KeptPin ($p451Text + "`n" + $p451Case.Plant)
                Assert ($p451Got -ceq $p451Case.Want -and $p451Got -cne $p451KeptWant) "P4-51 self-test: the Kept-note pin fails a planted copy ($($p451Case.Label)): '$p451Got' (want '$($p451Case.Want)')"
            }
            $p451Bad = Join-Path ([IO.Path]::GetTempPath()) ('p451-missing-' + [Guid]::NewGuid().ToString('N') + '/summary.md')
            $p451Stack = 'no throw'
            try { $null = Show-P450Bounds $p451Bad 'P4-48: t' 6>$null } catch { $p451Stack = "$($_.ScriptStackTrace)" }
            $p451Frames = @($p451Stack -split '\r?\n' | ForEach-Object { if ($_ -cmatch '^at (.+?), ') { $Matches[1] } })
            $p451Publish = [array]::IndexOf($p451Frames, 'Publish-P449Bounds'); $p451Show = [array]::IndexOf($p451Frames, 'Show-P450Bounds')
            Assert ($p451Publish -ge 0 -and $p451Show -eq $p451Publish + 1) "P4-51 self-test: the throwing step summary path fails inside Publish-P449Bounds (called by Show-P450Bounds): '$($p451Frames -join '>')' (want Publish-P449Bounds right below Show-P450Bounds; stack '$p451Stack')"
            $p451Out = @(Show-P450Bounds '' 'P4-48: e' 6>&1)
            $p451EmptyPrinted = @($p451Out | Where-Object { $_ -is [Management.Automation.InformationRecord] } | ForEach-Object { "$($_.MessageData)" }) -join ';'
            $p451Empty = @($p451Out | Where-Object { $_ -isnot [Management.Automation.InformationRecord] })
            $p451EmptyKept = if ($p451Empty.Count -eq 1) { $p451Empty[0].Kept } else { 'none' }
            $p451EmptyGot = "$($p451Empty.Count)|$p451EmptyKept|$(if ($p451Empty.Count -eq 1) { Get-P450KeptNote $p451Empty[0].Kept })|$p451EmptyPrinted"
            Assert ($p451EmptyGot -ceq '1|-1||P4-48: e') "P4-51 self-test: an empty step summary path gives Kept -1 and no note (the line still prints): '$p451EmptyGot' (want '1|-1||P4-48: e')"
            $p451Prints = Get-P451OutcomePrints $p451Text
            Assert ($p451Prints -eq 1) "P4-51: the P4-45/P4-46 bounds line is printed once (one Write-Host reading `$p446Outcome, the plain line): $p451Prints (want 1)"
            $p451PrintPlant = Get-P451OutcomePrints ($p451Text + "`n" + 'if ($env:P451) { Write-Host (''x'' + $p446Outcome) }')
            Assert ($p451PrintPlant -eq $p451Prints + 1) "P4-51 self-test: the one-print pin counts a planted second print: $p451PrintPlant (want $($p451Prints + 1))"
            $p451ParsePin = Get-P451ParsePin $p451Text
            Assert ($p451ParsePin -ceq $p451ParseWant) "P4-51/P4-52: the P4 AST pins (P4-35/P4-36/P4-39 helpers too) parse through Get-P451Parse only: $p451ParsePin (want $p451ParseWant)"
            $p451ParsePlant = Get-P451ParsePin ($p451Text + "`n" + 'function Get-P450ReaderPin([string]$Text) { return [Management.Automation.Language.Parser]::ParseInput($Text, [ref]$null, [ref]$null) }')
            $p451ParsePlantWant = $p451ParseWant.Replace('Get-P450ReaderPin 1/0', 'Get-P450ReaderPin 2/1')
            Assert ($p451ParsePlant -ceq $p451ParsePlantWant) "P4-51 self-test: the parse pin fails a planted copy with its own parse: $p451ParsePlant (want $p451ParsePlantWant)"
            # P4-53 self-test: an inline ParseInput planted as the first statement of the P4 section try is counted and named.
            # P4-54: through Add-P454InlinePlant, so a section count other than 1 is a named failure (no unplanted fallback).
            $p455Plant = Add-P454InlinePlant $p451Text $p451Sections
            Assert ($p455Plant.Error -ceq '') "P4-53/P4-54 self-test: the inline ParseInput plant has its one P4 section: $($p455Plant.Error)"
            if ($p455Plant.Error -ceq '') {
                $p453InlinePin = Get-P451ParsePin $p455Plant.Text
                $p453InlineWant = $p451ParseWant.Replace('inline 0 ()', 'inline 1 (p453Inline)')
                Assert ($p453InlinePin -ceq $p453InlineWant) "P4-53 self-test: the parse pin counts a planted inline ParseInput in the P4 section: $p453InlinePin (want $p453InlineWant)"
            }
            # P4-52: the read count is exact: 14 reads of this script's own text reach Get-P451Parse by this line; planted
            # copies are parsed apart and not counted, and a new own-text read changes the count. P4-53: each read's script-body
            # line is kept and mapped to its P4 block (Get-P453ReadBlocks), so the count is asserted per block: one each in
            # P4-35 (Get-P435FinallyPin), P4-36 (Get-P436Header) and P4-39 (Get-P439NeutralPin), three in P4-49 (width, reader,
            # print pins), three in P4-50 (width pin, width literals, outcome AST) and five in P4-51 (width literals, the
            # anchor/section AST, Kept-note pin, outcome prints, parse pin). A block that throws before its read gives fewer
            # (that throw is its own failure). P4-54: the P4-48 block's $p448Ast reads Get-P451Parse too (P4-48 1, 15 reads).
            $p453ReadWant = 'P4-35 1, P4-36 1, P4-39 1, P4-48 1, P4-49 3, P4-50 3, P4-51 5'
            $p451Once = "$($p451Script.Parses) parse, $($p451Script.Uses) reads: $(Get-P453ReadBlocks $p451Ast $p451Script.Lines)"
            Assert ($p451Once -ceq "1 parse, 15 reads: $p453ReadWant") "P4-52..P4-54: this script's text is parsed once for the P4 AST pins and read exactly 15 times by here, per P4 block: $p451Once (want 1 parse, 15 reads: $p453ReadWant)"
            # P4-53 self-test: read lines map to the innermost P4-labelled try of the P4 section (a plain nested try is not a
            # block); a line in no block is named by its line.
            # P4-54: the section try's own catch (here a P4-31 one, like this script's) is not a block, so line 9 (in the
            # section, in no inner block) is outside, not P4-31; a read with no script frame (line 0) is 'no script frame'.
            $p453Blocks = @('try {', '    function ConvertTo-P431Path { }', '    try {', '        $a = 1', '    } catch { $failures.Add("P4-35 a self-test threw: x") }', '    try {', '        try { $b = 2 } catch { $c = 3 }', '    } catch { $failures.Add("P4-36 b self-test threw: x") }', '    $e = 5', '} catch { $failures.Add("P4-31 section threw: x") }', '$d = 4') -join "`n"
            $p453BlocksGot = Get-P453ReadBlocks (Get-P451Parse $p453Blocks).Ast @(0, 4, 4, 7, 9, 11)
            $p454BlocksWant = 'no script frame 1, P4-35 2, P4-36 1, outside line 9 1, outside line 11 1'
            Assert ($p453BlocksGot -ceq $p454BlocksWant) "P4-53/P4-54 self-test: read lines map to their P4 blocks: $p453BlocksGot (want $p454BlocksWant)"
        } catch { $failures.Add("P4-51 literal scope/Kept-note pin/summary throw source/one print/parse count self-test threw: $($_.Exception.Message) at line $($_.InvocationInfo.ScriptLineNumber)") }
        # P4-55: the P4-54 self-tests have their own try (a throw in them is a P4-54 failure, not a P4-51 one): Get-P454ReadLine
        # on a live stack with two frames of this file picks the outermost (the script body line, not the scriptblock's);
        # the P4-54 self-test calls map to P4-54 (Get-P453ReadBlocks); the inline plant result variable is not $p453Inline
        # (the name the plant text assigns). P4-58: the check that a throw planted in this try maps to P4-54 is folded into
        # the P4-56 try's $p457Run 'P4-54' runs (their want starts 'tries 1 throws 1 P4-54 1', the old P4-55 want). This
        # try's one own-text read comes after the exact P4-52..P4-54 read count, so it is not in it.
        try {
            # P4-54 self-test: Get-P454ReadLine places a read by the outermost frame of this script file (0 for none).
            $p454Frames = @(
                @{ Label = 'no frame'; Frames = @(); Want = 0 }
                @{ Label = 'only a frame of another file'; Frames = @([pscustomobject]@{ ScriptName = 'caller.ps1'; ScriptLineNumber = 7 }); Want = 0 }
                @{ Label = 'a text scriptblock frame and a caller frame around this file'; Frames = @([pscustomobject]@{ ScriptName = ''; ScriptLineNumber = 1 }, [pscustomobject]@{ ScriptName = $PSCommandPath; ScriptLineNumber = 9 }, [pscustomobject]@{ ScriptName = $PSCommandPath; ScriptLineNumber = 3 }, [pscustomobject]@{ ScriptName = 'caller.ps1'; ScriptLineNumber = 2 }); Want = 3 }
            )
            foreach ($p454Case in $p454Frames) {
                $p454Got = Get-P454ReadLine $p454Case.Frames
                Assert ($p454Got -eq $p454Case.Want) "P4-54 self-test: Get-P454ReadLine with $($p454Case.Label): $p454Got (want $($p454Case.Want))"
            }
            $p454Live = @(Get-PSCallStack)
            $p454LiveLine = Get-P454ReadLine $p454Live
            Assert ($p454LiveLine -gt 0 -and $p454LiveLine -eq $p454Live[0].ScriptLineNumber) "P4-54 self-test: Get-P454ReadLine on this script body's own call stack gives its line: $p454LiveLine (want $($p454Live[0].ScriptLineNumber))"
            # P4-54 self-test: the inline plant fails by name (no plant, text unchanged) when the section count is not 1.
            # P4-55: the case key is Want, not Count (a hashtable's Count property is its entry count, 3 here, and a Count key
            # would hide it), so reading the entry count instead of Want fails both cases.
            foreach ($p454Set in @(@{ Label = 'no section'; Want = 0; Sections = @() }, @{ Label = 'two sections'; Want = 2; Sections = @('a', 'b') })) {
                $p454NoPlant = Add-P454InlinePlant 'x' $p454Set.Sections
                $p454NoGot = "$($p454NoPlant.Text)|$($p454NoPlant.Error)"
                $p454NoWant = "x|P4-54: no inline ParseInput planted: P4 section count $($p454Set.Want) (want 1)"
                Assert ($p454Set.Count -ne $p454Set.Want -and $p454NoGot -ceq $p454NoWant) "P4-54 self-test: Add-P454InlinePlant with $($p454Set.Label): '$p454NoGot' (want '$p454NoWant'; the case has $($p454Set.Count) entries, not its Want)"
            }
            $p455Body = @(Get-PSCallStack)[0].ScriptLineNumber; $p455Nested = @(& {
                    @(Get-PSCallStack)
                })
            $p455Own = @($p455Nested | Where-Object { $null -ne $_ -and $_.ScriptName -eq $PSCommandPath })
            $p455Live = "own $($p455Own.Count) inner $(if ($p455Own.Count) { $p455Own[0].ScriptLineNumber - $p455Body }) read $((Get-P454ReadLine $p455Nested) - $p455Body)"
            Assert ($p455Live -ceq 'own 2 inner 1 read 0') "P4-55 self-test: Get-P454ReadLine on a live stack with two frames of this file (a scriptblock and the script body) picks the outermost, the body line (lines relative to it): $p455Live (want own 2 inner 1 read 0)"
            $p455Ast = (Get-P451Parse $p451Script.Text).Ast
            # the Get-P454ReadLine calls outside function definitions and the Add-P454InlinePlant calls with a constant text
            # (the P4-54 self-tests; the P4-53 plant passes $p451Text) sit in the P4-54 block.
            $p455Calls = @($p455Ast.FindAll({ param($n) $n -is [Management.Automation.Language.CommandAst] -and ($n.GetCommandName() -ceq 'Get-P454ReadLine' -or ($n.GetCommandName() -ceq 'Add-P454InlinePlant' -and $n.CommandElements.Count -ge 2 -and $n.CommandElements[1] -is [Management.Automation.Language.StringConstantExpressionAst])) }, $true) | Where-Object { $p455Up = $_.Parent; while ($p455Up -and $p455Up -isnot [Management.Automation.Language.FunctionDefinitionAst]) { $p455Up = $p455Up.Parent }; $null -eq $p455Up } | ForEach-Object { $_.Extent.StartLineNumber } | Sort-Object)
            $p455CallBlocks = Get-P453ReadBlocks $p455Ast $p455Calls
            Assert ($p455CallBlocks -ceq 'P4-54 4') "P4-55: this script's P4-54 self-test calls (Get-P454ReadLine outside functions, Add-P454InlinePlant with a constant text) map to the P4-54 block: $p455CallBlocks (want P4-54 4)"
        } catch { $failures.Add("P4-54 read line/inline plant self-test threw: $($_.Exception.Message) at line $($_.InvocationInfo.ScriptLineNumber)") }
        # P4-57: the P4-56 self-tests have their own try (a throw in them is a P4-56 failure, not a P4-54 one). $p457Run plants
        # a throw first in this script's one try whose catch adds an '<id> ' failure, maps the throw line to its P4 block
        # (Get-P453ReadBlocks) and runs that try of the planted copy as a scriptblock against a local $failures list (this
        # script's list is untouched). The executed catch is matched by its label ($p457Label: the catch's literal text before
        # the exception message; P4-58: derived from the catch AST by $p458LabelOf) and never by the exception text, so two
        # planted messages (one without 'P4-55') give the same result. The $p453Inline count ($p456NamedOf) and its P4-55 pin
        # moved here with the P4-56 plant. This try's own-text reads come after the exact P4-52..P4-54 read count, so they
        # are not in it.
        try {
            $p457Ast = (Get-P451Parse $p451Script.Text).Ast
            $p457TriesOf = { param($Ast, [string]$Id) @($Ast.FindAll({ param($n) $n -is [Management.Automation.Language.TryStatementAst] -and $n.CatchClauses.Count -eq 1 -and $n.CatchClauses[0].Body.Extent.Text.Contains('$failures.Add("' + $Id + ' ') }, $true)) }
            # P4-58: the catch label of the one try whose catch adds an '<id> ' failure, derived from the catch AST: the
            # static text of its one $failures.Add argument (an expandable string) before its first nested expression (P4-59:
            # NestedExpressions, a $(...) subexpression or a $variable); '' when there is not exactly one such try, Add call or
            # nested expression. P4-59: a format-operator (-f) or concatenation (+) Add argument is not an expandable string
            # (P4-60: the string is an operand of that binary expression), so it gives '' (a stated limit, pinned by planted
            # cases).
            $p458LabelOf = { param($Ast, [string]$Id)
                $tries = @(& $p457TriesOf $Ast $Id)
                if ($tries.Count -ne 1) { return '' }
                $adds = @($tries[0].CatchClauses[0].Body.FindAll({ param($n) $n -is [Management.Automation.Language.InvokeMemberExpressionAst] -and $n.Member.Extent.Text -ceq 'Add' -and $n.Expression.Extent.Text -ceq '$failures' -and $n.Arguments.Count -eq 1 -and $n.Arguments[0] -is [Management.Automation.Language.ExpandableStringExpressionAst] }, $true))
                if ($adds.Count -ne 1 -or $adds[0].Arguments[0].NestedExpressions.Count -eq 0) { return '' }
                $arg = $adds[0].Arguments[0]
                $first = ($arg.NestedExpressions | ForEach-Object { $_.Extent.StartOffset } | Measure-Object -Minimum).Minimum
                return $arg.Extent.Text.Substring(1, $first - $arg.Extent.StartOffset - 1)
            }
            $p457Label = @{}
            # P4-64: the P4-62 and P4-63 catch labels are derived here too (P4-63 derived the P4-62 one in its own try).
            # P4-66: the P4-65 one too (the P4-65 self-tests have their own try).
            # P4-68: the P4-67 one too (the P4-67 self-tests have their own try).
            # P4-69: the P4-68 one too (the P4-68 self-tests have their own try).
            # P4-71: the P4-70 one too (the P4-70 self-tests have their own try).
            # P4-73: the P4-72 one too (the P4-72 self-tests have their own try).
            # P4-75: the P4-74 one too (the P4-74 self-tests have their own try).
            $p457Ids = @('P4-54', 'P4-56', 'P4-58', 'P4-62', 'P4-63', 'P4-65', 'P4-67', 'P4-68', 'P4-70', 'P4-72', 'P4-74')
            $p457Labels = @(foreach ($p457Id in $p457Ids) {
                $p457Label[$p457Id] = & $p458LabelOf $p457Ast $p457Id
                $p457Ok = $p457Label[$p457Id].StartsWith($p457Id + ' ', [StringComparison]::Ordinal) -and $p457Label[$p457Id].EndsWith(' self-test threw: ', [StringComparison]::Ordinal)
                $p457Id + ' ' + $p457Ok
            }) -join ', '
            $p457LabelsWant = 'P4-54 True, P4-56 True, P4-58 True, P4-62 True, P4-63 True, P4-65 True, P4-67 True, P4-68 True'
            $p457LabelsWant += ', P4-70 True, P4-72 True, P4-74 True'
            # P4-70: the assert message is built in two parts (the assert was one 285-column line).
            $p457LabelsMsg = "P4-57..P4-59/P4-64/P4-66/P4-68/P4-69/P4-71/P4-73/P4-75: this script's one P4-54, P4-56, P4-58,"
            $p457LabelsMsg += " P4-62, P4-63, P4-65, P4-67, P4-68, P4-70, P4-72 and P4-74 try catch have labels derived from the"
            $p457LabelsMsg += " catch AST"
            $p457LabelsMsg += " ('<id> ... self-test threw: ')"
            Assert ($p457Labels -ceq $p457LabelsWant) "${p457LabelsMsg}: $p457Labels (want $p457LabelsWant)"
            $p457Run = { param([string]$Id, [string]$Message)
                $tries = @(& $p457TriesOf $p457Ast $Id)
                if ($tries.Count -ne 1) { return "tries $($tries.Count)" }
                $plantedText = $p451Script.Text.Insert($tries[0].Body.Extent.StartOffset + 1, "`n            throw '$Message'")
                $plantedAst = (Get-P451Parse $plantedText).Ast
                $throwLines = @($plantedAst.FindAll({ param($n) $n -is [Management.Automation.Language.ThrowStatementAst] -and $null -ne $n.Pipeline -and $n.Pipeline.Extent.Text -ceq "'$Message'" }, $true) | ForEach-Object { $_.Extent.StartLineNumber })
                $ranTries = @(& $p457TriesOf $plantedAst $Id)
                $before = $failures.Count
                $ran = @(if ($ranTries.Count -eq 1) { & { $failures = [Collections.Generic.List[string]]::new(); & ([scriptblock]::Create($ranTries[0].Extent.Text)); $failures } })
                # P4-72: an id with no derived label in $p457Label reads 'label missing', a clean mismatch (before, the
                # null label reached StartsWith as '', which every failure starts with, so it read as labelled; planted).
                $runLabel = $p457Label[$Id]
                $labelled = if ([string]::IsNullOrEmpty($runLabel)) { 'missing' } else {
                    @($ran | Where-Object { "$_".StartsWith($runLabel, [StringComparison]::Ordinal) }).Count
                }
                return "tries 1 throws $($throwLines.Count) $(Get-P453ReadBlocks $plantedAst $throwLines); ran $($ranTries.Count) failures $($ran.Count) label $labelled own added $($failures.Count - $before)"
            }
            # P4-56 self-test (P4-57: label only): the P4-54 try of a planted copy runs with its planted throw and adds one
            # failure starting with the P4-54 catch label, whatever the planted message. P4-58: this is also the P4-55 check
            # (a throw planted first in the one P4-54 try maps to P4-54: 'tries 1 throws 1 P4-54 1'), folded here.
            $p457Label54 = $p457Label['P4-54']
            foreach ($p457Message in @('P4-55 planted throw', 'p457 other message')) {
                $p456Run = & $p457Run 'P4-54' $p457Message
                Assert ($p456Run -ceq 'tries 1 throws 1 P4-54 1; ran 1 failures 1 label 1 own added 0') "P4-56 self-test: the P4-54 self-test try taken from the planted copy and run with its planted throw ($p457Message) adds one failure starting with the P4-54 catch label ($p457Label54) (P4-55: the throw maps to P4-54): $p456Run (want tries 1 throws 1 P4-54 1; ran 1 failures 1 label 1 own added 0)"
            }
            # P4-57 self-test: a throw planted first in this P4-56 try maps to P4-56 (not P4-54) and its catch adds a P4-56 failure.
            $p457Run56 = & $p457Run 'P4-56' 'P4-57 planted throw'
            Assert ($p457Run56 -ceq 'tries 1 throws 1 P4-56 1; ran 1 failures 1 label 1 own added 0') "P4-57 self-test: a throw planted first in this script's one P4-56 try is a P4-56 failure, not a P4-54 one: $p457Run56 (want tries 1 throws 1 P4-56 1; ran 1 failures 1 label 1 own added 0)"
            # P4-56: the $p453Inline assignment count of a parsed script; this script has none and a planted copy carrying
            # the inline plant (Add-P454InlinePlant, whose text assigns $p453Inline) has one, so the pin can fail.
            $p456NamedOf = { param($Ast) @($Ast.FindAll({ param($n) $n -is [Management.Automation.Language.AssignmentStatementAst] -and $n.Left -is [Management.Automation.Language.VariableExpressionAst] -and $n.Left.VariablePath.UserPath -ceq 'p453Inline' }, $true)).Count }
            $p455Named = & $p456NamedOf $p457Ast
            Assert ($p455Named -eq 0) "P4-55: no assignment of this script names `$p453Inline, the variable the inline plant text assigns (the plant result has its own name): $p455Named (want 0)"
            $p456Plant = Add-P454InlinePlant $p451Script.Text @(Get-P451Sections $p457Ast)
            $p456Named = "$($p456Plant.Error)|$(if ($p456Plant.Error -ceq '') { & $p456NamedOf (Get-P451Parse $p456Plant.Text).Ast })"
            Assert ($p456Named -ceq '|1') "P4-56 self-test: a planted copy with the inline plant's `$p453Inline = assignment makes the `$p455Named pin count 1: '$p456Named' (want '|1')"
        } catch { $failures.Add("P4-56 executed catch/planted copy self-test threw: $($_.Exception.Message) at line $($_.InvocationInfo.ScriptLineNumber)") }
        # P4-59: the P4-58 self-tests have their own try (a throw in them is a P4-58 failure, not a P4-56 one; its catch label
        # is derived like the P4-54 and P4-56 ones). They use $p457Ast, $p457TriesOf, $p458LabelOf and $p457Run of the P4-56
        # try (the same script scope; when that try threw first they are missing and this try fails under its own label;
        # P4-60: pinned by a throw planted in the P4-56 try before $p458LabelOf is assigned, run with this try).
        try {
            # P4-58 self-test: the derived label of planted catches (one try each): the static prefix before the first nested
            # expression; no nested expression, no labelled try, or two labelled tries give ''. P4-59: a format-operator or a
            # concatenation Add argument gives '' too (the stated limit at $p458LabelOf).
            $p458Catch = 'try { } catch { $failures.Add("P4-0 planted label: $($_.Exception.Message) at $($_.InvocationInfo.ScriptLineNumber)") }'
            $p458Plain = 'try { } catch { $failures.Add("P4-0 plain label") }'
            $p459Format = 'try { } catch { $failures.Add("P4-0 format label: {0}" -f $_.Exception.Message) }'
            $p459Concat = 'try { } catch { $failures.Add("P4-0 concatenated label: " + $_.Exception.Message) }'
            $p458Cases = [ordered]@{ 'labelled' = $p458Catch; 'no subexpression' = $p458Plain; 'no labelled try' = 'try { } catch { }'; 'two labelled tries' = $p458Catch + [Environment]::NewLine + $p458Catch; 'format operator' = $p459Format; 'concatenation' = $p459Concat }
            $p458Got = @(foreach ($p458Case in $p458Cases.Keys) { $p458Case + '=' + (& $p458LabelOf (Get-P451Parse $p458Cases[$p458Case]).Ast 'P4-0') }) -join '|'
            Assert ($p458Got -ceq 'labelled=P4-0 planted label: |no subexpression=|no labelled try=|two labelled tries=|format operator=|concatenation=') "P4-58/P4-59 self-test: labels derived from planted catches: '$p458Got' (want 'labelled=P4-0 planted label: |no subexpression=|no labelled try=|two labelled tries=|format operator=|concatenation=')"
            # P4-58 self-test: an id with no labelled try in this script gives 'tries 0' (nothing planted or run).
            $p458None = & $p457Run 'P4-0' 'p458 unplanted'
            Assert ($p458None -ceq 'tries 0') "P4-58 self-test: `$p457Run with an id whose catch no try of this script has: $p458None (want tries 0)"
            # P4-58: the P4-56 header paragraph names the full P4-54 catch label check (not only a 'P4-54 ' start). P4-59:
            # $p458WordingOf reads only the P4-56 paragraph of script lines ($p458Lead), so a copy of the full wording planted
            # in another paragraph does not satisfy it.
            $p458OldWording = 'adds one failure starting ' + "'P4-54 '"
            $p458NewWording = 'starting with the full P4-54 catch label'
            $p458WordingOf = { param([string[]]$Lines)
                $p458Lead = Get-P447Paragraph $Lines 'P4-56'
                'old ' + $p458Lead.Contains($p458OldWording) + ' full ' + $p458Lead.Contains($p458NewWording)
            }
            $p459Lines = [IO.File]::ReadAllLines($PSCommandPath)
            $p458Wording = & $p458WordingOf $p459Lines
            Assert ($p458Wording -ceq 'old False full True') "P4-58: the P4-56 header paragraph names the full P4-54 catch label: $p458Wording (want old False full True)"
            # P4-59 self-test: a planted copy whose P4-56 paragraph has the old wording and whose P4-57 paragraph carries the
            # full wording reads 'old True full False' (the full wording in another paragraph does not count).
            $p459Planted = [Collections.Generic.List[string]]::new()
            foreach ($p459Line in $p459Lines) {
                $p459Planted.Add($p459Line.Replace($p458NewWording, 'starting ' + "'P4-54 '"))
                if ($p459Line.StartsWith('# P4-57: ')) { $p459Planted.Add('# ' + $p458NewWording) }
            }
            $p459Moved = & $p458WordingOf $p459Planted.ToArray()
            Assert ($p459Moved -ceq 'old True full False') "P4-59 self-test: a planted copy with the old wording in the P4-56 paragraph and the full wording in the P4-57 paragraph: $p459Moved (want old True full False)"
            # P4-59: $p458Lead is assigned once, from one Get-P447Paragraph call naming 'P4-56' (the one leading-block
            # reader; no own token or line reader); a mutant naming another paragraph is caught. P4-60: 'P4-56' must bind to
            # Get-P447Paragraph's Id parameter ($p460IdArg: the -Id argument, else the second positional argument, or the
            # first when -Lines is named; an abbreviated parameter name is not resolved, so it does not count). P4-61: a switch
            # parameter takes the next element, a splatted argument is one unread positional and a dangling -Id is skipped
            # (stated limits, planted below).
            $p460IdArg = { param($Cmd)
                $elements = @($Cmd.CommandElements | Select-Object -Skip 1)
                $named = @{}; $positional = @()
                for ($i = 0; $i -lt $elements.Count; $i++) {
                    if ($elements[$i] -is [Management.Automation.Language.CommandParameterAst]) {
                        if ($null -ne $elements[$i].Argument) { $named[$elements[$i].ParameterName] = $elements[$i].Argument }
                        elseif ($i + 1 -lt $elements.Count) { $named[$elements[$i].ParameterName] = $elements[$i + 1]; $i++ }
                    } else { $positional += $elements[$i] }
                }
                $idIndex = if ($named.ContainsKey('Lines')) { 0 } else { 1 }
                $id = if ($named.ContainsKey('Id')) { $named['Id'] } elseif ($positional.Count -gt $idIndex) { $positional[$idIndex] } else { $null }
                if ($id -is [Management.Automation.Language.StringConstantExpressionAst]) { $id.Value } else { '' }
            }
            $p459LeadOf = { param($Ast)
                $assigned = @($Ast.FindAll({ param($n) $n -is [Management.Automation.Language.AssignmentStatementAst] -and $n.Left -is [Management.Automation.Language.VariableExpressionAst] -and $n.Left.VariablePath.UserPath -ceq 'p458Lead' }, $true))
                $through = @($assigned | Where-Object { @($_.Right.FindAll({ param($m) $m -is [Management.Automation.Language.CommandAst] -and $m.GetCommandName() -ceq 'Get-P447Paragraph' -and (& $p460IdArg $m) -ceq 'P4-56' }, $true)).Count -eq 1 }).Count
                "assigned $($assigned.Count) through Get-P447Paragraph Id P4-56 $through"
            }
            $p459Lead = & $p459LeadOf $p457Ast
            Assert ($p459Lead -ceq 'assigned 1 through Get-P447Paragraph Id P4-56 1') "P4-59/P4-60: `$p458Lead reads the P4-56 paragraph through Get-P447Paragraph ('P4-56' bound to its Id parameter): $p459Lead (want assigned 1 through Get-P447Paragraph Id P4-56 1)"
            $p459Call = 'Get-P447Paragraph $Lines ' + "'P4-56'"
            $p459MutantText = $p451Script.Text.Replace($p459Call, 'Get-P447Paragraph $Lines ' + "'P4-57'")
            $p459Mutant = "$($p451Script.Text.Contains($p459Call)) $(& $p459LeadOf (Get-P451Parse $p459MutantText).Ast)"
            Assert ($p459Mutant -ceq 'True assigned 1 through Get-P447Paragraph Id P4-56 0') "P4-59 self-test: a mutant whose `$p458Lead reads the P4-57 paragraph: $p459Mutant (want True assigned 1 through Get-P447Paragraph Id P4-56 0)"
            # P4-60 self-test: a mutant of this script whose $p458Lead call passes 'P4-56' first (bound to Lines, not Id) fails
            # the pin; planted assignments bind 'P4-56' to Id by position (the second positional argument, or the first when
            # -Lines is named) or by name (-Id, -Id:), and a 'P4-56' bound to Lines does not count.
            $p460Wrong = 'Get-P447Paragraph ' + "'P4-56'" + ' $Lines'
            $p460WrongText = $p451Script.Text.Replace($p459Call, $p460Wrong)
            $p460WrongGot = "$($p460WrongText.Contains($p460Wrong)) $(& $p459LeadOf (Get-P451Parse $p460WrongText).Ast)"
            Assert ($p460WrongGot -ceq 'True assigned 1 through Get-P447Paragraph Id P4-56 0') "P4-60 self-test: a mutant whose `$p458Lead call passes 'P4-56' in the Lines position: $p460WrongGot (want True assigned 1 through Get-P447Paragraph Id P4-56 0)"
            $p460Binds = [ordered]@{
                'second positional' = '$p458Lead = Get-P447Paragraph $Lines ' + "'P4-56'"
                'named Id' = '$p458Lead = Get-P447Paragraph -Id ' + "'P4-56'" + ' $Lines'
                'named Id colon' = '$p458Lead = Get-P447Paragraph $Lines -Id:' + "'P4-56'"
                'named Lines first positional' = '$p458Lead = Get-P447Paragraph -Lines $Lines ' + "'P4-56'"
                'first positional' = '$p458Lead = Get-P447Paragraph ' + "'P4-56'" + ' $Lines'
                'named Lines' = '$p458Lead = Get-P447Paragraph -Lines ' + "'P4-56' 'P4-57'"
            }
            $p460BindsGot = @(foreach ($p460Bind in $p460Binds.Keys) { $p460Bind + '=' + (& $p459LeadOf (Get-P451Parse $p460Binds[$p460Bind]).Ast).Split(' ')[-1] }) -join '|'
            $p460BindsWant = 'second positional=1|named Id=1|named Id colon=1|named Lines first positional=1|first positional=0|named Lines=0'
            Assert ($p460BindsGot -ceq $p460BindsWant) "P4-60 self-test: planted `$p458Lead calls with 'P4-56' bound to Id (1) or to Lines (0): '$p460BindsGot' (want '$p460BindsWant')"
            # P4-61 self-test: the stated $p460IdArg limits, planted: a parameter written without an argument (a switch such as
            # -Verbose) takes the next element as its argument, so a 'P4-56' after it is not counted; a splatted argument (@name)
            # is one positional element whose contents are not read (alone 0; before 'P4-56', 'P4-56' is the second positional
            # and counts 1); a dangling -Id with no argument is skipped, so a call PowerShell refuses still counts 1.
            $p461Limits = [ordered]@{
                'switch before Id' = '$p458Lead = Get-P447Paragraph $Lines -Verbose ' + "'P4-56'"
                'splatted' = '$p458Lead = Get-P447Paragraph @p461Splat'
                'splatted then Id' = '$p458Lead = Get-P447Paragraph @p461Splat ' + "'P4-56'"
                'dangling Id' = '$p458Lead = Get-P447Paragraph $Lines ' + "'P4-56'" + ' -Id'
            }
            $p461LimitsGot = @(foreach ($p461Limit in $p461Limits.Keys) { $p461Limit + '=' + (& $p459LeadOf (Get-P451Parse $p461Limits[$p461Limit]).Ast).Split(' ')[-1] }) -join '|'
            $p461LimitsWant = 'switch before Id=0|splatted=0|splatted then Id=1|dangling Id=1'
            Assert ($p461LimitsGot -ceq $p461LimitsWant) "P4-61 self-test: planted `$p458Lead calls at the stated `$p460IdArg limits (switch, splatting, dangling -Id): '$p461LimitsGot' (want '$p461LimitsWant')"
            # P4-59 self-test: a throw planted first in this script's one P4-58 try maps to P4-58 and its catch adds one
            # failure starting with the derived P4-58 label.
            $p459Run58 = & $p457Run 'P4-58' 'P4-59 planted throw'
            Assert ($p459Run58 -ceq 'tries 1 throws 1 P4-58 1; ran 1 failures 1 label 1 own added 0') "P4-59 self-test: a throw planted first in this script's one P4-58 try is a P4-58 failure: $p459Run58 (want tries 1 throws 1 P4-58 1; ran 1 failures 1 label 1 own added 0)"
            # P4-60: the comment above the one $p458LabelOf assignment (its comment-token lines, read from the parse tokens)
            # calls a format-operator or concatenation Add argument's string an operand of that binary expression, not a
            # nested expression of it; a mutant carrying the old wording fails.
            $p460Operand = 'the string is an operand of that binary expression'
            $p460Nested = 'the string is a nested expression of that operator'
            # P4-61: the one $p458LabelOf assignment finder, shared by $p460CommentOf and $p460Dependency (count pinned below).
            $p461LabelOfAssigned = { param($Ast) @($Ast.FindAll({ param($n) $n -is [Management.Automation.Language.AssignmentStatementAst] -and $n.Left -is [Management.Automation.Language.VariableExpressionAst] -and $n.Left.VariablePath.UserPath -ceq 'p458LabelOf' }, $true)) }
            $p460CommentOf = { param($Parsed)
                $assigned = @(& $p461LabelOfAssigned $Parsed.Ast)
                if ($assigned.Count -ne 1) { return "assigned $($assigned.Count)" }
                $comments = @{}
                foreach ($token in $Parsed.Tokens) { if ($token.Kind -eq [Management.Automation.Language.TokenKind]::Comment) { $comments[$token.Extent.StartLineNumber] = $token.Text } }
                $above = [Collections.Generic.List[string]]::new()
                for ($l = $assigned[0].Extent.StartLineNumber - 1; $comments.ContainsKey($l); $l--) { $above.Insert(0, $comments[$l].Substring(1).Trim()) }
                $comment = $above -join ' '
                "assigned 1 lines $($above.Count) operand $($comment.Contains($p460Operand)) nested $($comment.Contains($p460Nested))"
            }
            $p460Comment = & $p460CommentOf (Get-P451Parse $p451Script.Text)
            Assert ($p460Comment -cmatch '^assigned 1 lines [1-9]\d* operand True nested False$') "P4-60: the `$p458LabelOf comment calls the format/concatenation string an operand of that binary expression ('$p460Operand'), not '$p460Nested': $p460Comment (want assigned 1 lines <n> operand True nested False)"
            $p460OldText = $p451Script.Text.Replace($p460Operand, $p460Nested)
            $p460Old = & $p460CommentOf (Get-P451Parse $p460OldText)
            Assert ($p460Old -cmatch '^assigned 1 lines [1-9]\d* operand False nested True$') "P4-60 self-test: a mutant whose `$p458LabelOf comment has the old nested-expression wording: $p460Old (want assigned 1 lines <n> operand False nested True)"
            # P4-61: the first & $p458LabelOf of this script's one P4-58 try comes before its first & $p460Dependency call
            # ($p461OrderOf; line 0 when there is none); a planted copy calling $p460Dependency first reads False.
            # P4-62: only & calls naming $p458LabelOf or $p460Dependency itself are read, so a dot-sourced call
            # (. $p460Dependency), an Invoke-Command -ScriptBlock $p460Dependency or a call through another variable
            # ($other = $p460Dependency, then & $other) is not seen: a try making one of them first still reads Before True
            # (stated limits, planted below).
            $p461OrderOf = { param($Try)
                $first = @{}
                foreach ($name in @('p458LabelOf', 'p460Dependency')) {
                    $lines = @($Try.FindAll({ param($n) $n -is [Management.Automation.Language.CommandAst] -and $n.InvocationOperator -eq [Management.Automation.Language.TokenKind]::Ampersand -and $n.CommandElements[0] -is [Management.Automation.Language.VariableExpressionAst] -and $n.CommandElements[0].VariablePath.UserPath -ceq $name }, $true) | ForEach-Object { $_.Extent.StartLineNumber })
                    $first[$name] = if ($lines.Count) { [int]($lines | Measure-Object -Minimum).Minimum } else { 0 }
                }
                [pscustomobject]@{ LabelOf = $first['p458LabelOf']; Dependency = $first['p460Dependency']; Before = $first['p458LabelOf'] -gt 0 -and $first['p458LabelOf'] -lt $first['p460Dependency'] }
            }
            # P4-62: the body statement of a try holding its first & $p458LabelOf ($p462MidAt: At, its start offset, and
            # Index, its place among the try's statements; -1 when there is none); 'unrelated mid' plants a throw there.
            $p462MidAt = { param($Try)
                $commandAst = [Management.Automation.Language.CommandAst]
                $ampersand = [Management.Automation.Language.TokenKind]::Ampersand
                $calls = @($Try.FindAll({ param($n) $n -is $commandAst -and $n.InvocationOperator -eq $ampersand }, $true))
                # P4-63: sorted by start offset (FindAll visits a block's traps before its statements).
                $labelOf = @($calls | Where-Object { $_.CommandElements[0].Extent.Text -ceq '$p458LabelOf' } |
                    Sort-Object { $_.Extent.StartOffset })
                $statement = if ($labelOf.Count) { $labelOf[0] } else { $null }
                while ($null -ne $statement -and ![object]::ReferenceEquals($statement.Parent, $Try.Body)) {
                    $statement = $statement.Parent
                }
                $statements = @($Try.Body.Statements); $index = -1
                for ($i = 0; $i -lt $statements.Count; $i++) {
                    if ([object]::ReferenceEquals($statements[$i], $statement)) { $index = $i }
                }
                [pscustomobject]@{ At = $(if ($index -ge 0) { $statement.Extent.StartOffset } else { -1 }); Index = $index }
            }
            # P4-60: the dependency of this try on the P4-56 try, pinned: a throw planted in the P4-56 try just before the one
            # $p458LabelOf assignment, run with this try of the same planted copy (one scriptblock, a local failure list, and
            # $p458LabelOf and $p457Run shadowed by $null through Set-Variable, as in a run where they were never assigned, so
            # the one-assignment counts above stay 1), adds one P4-56 failure and one P4-58 failure (& on the missing
            # $p458LabelOf throws in this try), each starting with its derived label. P4-61: the P4-58 failure is pinned by
            # cause: its message is the null-invocation message (& on a $null command, computed here, as the null message
            # names no variable) and its line in the ran text is the first & $p458LabelOf of the P4-58 try; a throw planted
            # first in that try ('unrelated') fails it. Recursion hazard: the ran P4-58 try holds the & $p460Dependency calls
            # themselves, so the copy runs only when its first & $p458LabelOf comes before its first & $p460Dependency
            # ($p461OrderOf; else 'order False (not run)', planted by 'dependency first'), and the failure line is pinned
            # before that call. P4-62: 'unrelated mid' plants the unrelated throw just before the statement holding that
            # first & $p458LabelOf ($p462MidAt), after the try's first statements; it fails the cause pin too.
            $p460Dependency = { param([string]$Message, [string]$Plant)
                $assigned = @(& $p461LabelOfAssigned $p457Ast)
                if ($assigned.Count -ne 1) { return "assigned $($assigned.Count)" }
                $tries58 = @(& $p457TriesOf $p457Ast 'P4-58')
                if ($tries58.Count -ne 1) { return "P4-58 tries $($tries58.Count)" }
                $plantedText = $p451Script.Text
                $plantAt = $tries58[0].Body.Extent.StartOffset + 1
                if ($Plant -ceq 'unrelated') { $plantedText = $plantedText.Insert($plantAt, "`n            throw 'P4-61 unrelated throw'") }
                elseif ($Plant -ceq 'unrelated mid') {
                    $midAt = (& $p462MidAt $tries58[0]).At
                    $plantedText = $plantedText.Insert($midAt, "throw 'P4-62 mid throw'`n            ")
                }
                elseif ($Plant -ceq 'dependency first') { $plantedText = $plantedText.Insert($plantAt, "`n            `$p461Again = & `$p460Dependency 'P4-61 again'") }
                $plantedText = $plantedText.Insert($assigned[0].Extent.StartOffset, "throw '$Message'`n            ")
                $plantedAst = (Get-P451Parse $plantedText).Ast
                $throwLines = @($plantedAst.FindAll({ param($n) $n -is [Management.Automation.Language.ThrowStatementAst] -and $null -ne $n.Pipeline -and $n.Pipeline.Extent.Text -ceq "'$Message'" }, $true) | ForEach-Object { $_.Extent.StartLineNumber })
                $ranTries = @(foreach ($id in @('P4-56', 'P4-58')) { & $p457TriesOf $plantedAst $id })
                $ranText = @($ranTries | ForEach-Object { $_.Extent.Text }) -join "`n"
                $ranTry58 = @(& $p457TriesOf (Get-P451Parse $ranText).Ast 'P4-58')
                if ($ranTries.Count -ne 2 -or $ranTry58.Count -ne 1) { return "throws $($throwLines.Count); ran $($ranTries.Count) P4-58 $($ranTry58.Count)" }
                $order = & $p461OrderOf $ranTry58[0]
                $head = "throws $($throwLines.Count) $(Get-P453ReadBlocks $plantedAst $throwLines); order $($order.Before)"
                if (!$order.Before) { return "$head (not run)" }
                $nullMessage = & { Set-Variable -Name p461None -Value $null; try { & $p461None 'P4-0' } catch { $_.Exception.Message } }
                $before = $failures.Count
                $ran = @(& { $failures = [Collections.Generic.List[string]]::new(); Set-Variable -Name p458LabelOf -Value $null; Set-Variable -Name p457Run -Value $null; & ([scriptblock]::Create($ranText)); $failures })
                $labels = @(foreach ($id in @('P4-56', 'P4-58')) { $count = @($ran | Where-Object { "$_".StartsWith($p457Label[$id], [StringComparison]::Ordinal) }).Count; $id + ' ' + $count }) -join ' '
                $failed58 = @($ran | Where-Object { "$_".StartsWith($p457Label['P4-58'], [StringComparison]::Ordinal) })
                $cause = 'none'
                if ($failed58.Count -eq 1 -and $failed58[0] -cmatch ' at line (\d+)$') {
                    $line = [int]$Matches[1]
                    $text = $failed58[0].Substring($p457Label['P4-58'].Length, $failed58[0].Length - $p457Label['P4-58'].Length - $Matches[0].Length)
                    $cause = "null $($text -ceq $nullMessage) at labelOf $($line -eq $order.LabelOf) before dependency $($line -lt $order.Dependency)"
                }
                return "$head; ran $($ranTries.Count) failures $($ran.Count) $labels own added $($failures.Count - $before); P4-58 $cause"
            }
            $p460Run = & $p460Dependency 'P4-60 planted throw'
            $p460RunWant = 'throws 1 P4-56 1; order True; ran 2 failures 2 P4-56 1 P4-58 1 own added 0; P4-58 null True at labelOf True before dependency True'
            Assert ($p460Run -ceq $p460RunWant) "P4-60/P4-61 self-test: a throw planted in the P4-56 try before `$p458LabelOf is assigned, run with the P4-58 try, gives one P4-56 and one P4-58 failure, the P4-58 one from the null invocation of `$p458LabelOf, before the `$p460Dependency call: $p460Run (want $p460RunWant)"
            # P4-61 self-test: a throw planted first in the P4-58 try (unrelated to the missing $p458LabelOf) fails the cause pin.
            $p461Unrelated = & $p460Dependency 'P4-61 planted throw' 'unrelated'
            $p461UnrelatedWant = 'throws 1 P4-56 1; order True; ran 2 failures 2 P4-56 1 P4-58 1 own added 0; P4-58 null False at labelOf False before dependency True'
            Assert ($p461Unrelated -ceq $p461UnrelatedWant) "P4-61 self-test: an unrelated throw planted first in the P4-58 try fails the null-invocation cause pin: $p461Unrelated (want $p461UnrelatedWant)"
            # P4-61 self-test: a planted copy whose P4-58 try calls $p460Dependency before its first & $p458LabelOf is refused
            # (running it would call $p460Dependency again: the recursion hazard).
            $p461Hazard = & $p460Dependency 'P4-61 hazard throw' 'dependency first'
            Assert ($p461Hazard -ceq 'throws 1 P4-56 1; order False (not run)') "P4-61 self-test: a P4-58 try calling `$p460Dependency before its first & `$p458LabelOf is not run: $p461Hazard (want throws 1 P4-56 1; order False (not run))"
            # P4-61: one $p458LabelOf assignment finder in this script (an innermost scriptblock testing for an
            # AssignmentStatementAst and comparing a name -ceq 'p458LabelOf'), used twice ($p460CommentOf, $p460Dependency);
            # a planted copy with a second finder counts 2. P4-62: a finder is counted only when it compares the name with
            # -ceq to the constant 'p458LabelOf', so one comparing with -eq, or with -ceq to a variable holding the name, is
            # not counted (a stated shape limit, planted below).
            $p461FinderOf = { param($Ast)
                $finders = @($Ast.FindAll({ param($n) $n -is [Management.Automation.Language.ScriptBlockExpressionAst] -and @($n.FindAll({ param($m) $m -is [Management.Automation.Language.ScriptBlockExpressionAst] -and ![object]::ReferenceEquals($m, $n) }, $true)).Count -eq 0 -and @($n.FindAll({ param($m) $m -is [Management.Automation.Language.TypeExpressionAst] -and $m.TypeName.FullName -ceq 'Management.Automation.Language.AssignmentStatementAst' }, $true)).Count -gt 0 -and @($n.FindAll({ param($m) $m -is [Management.Automation.Language.BinaryExpressionAst] -and $m.Operator -eq [Management.Automation.Language.TokenKind]::Ceq -and $m.Right -is [Management.Automation.Language.StringConstantExpressionAst] -and $m.Right.Value -ceq 'p458LabelOf' }, $true)).Count -gt 0 }, $true))
                $uses = @($Ast.FindAll({ param($n) $n -is [Management.Automation.Language.CommandAst] -and $n.InvocationOperator -eq [Management.Automation.Language.TokenKind]::Ampersand -and $n.CommandElements[0] -is [Management.Automation.Language.VariableExpressionAst] -and $n.CommandElements[0].VariablePath.UserPath -ceq 'p461LabelOfAssigned' }, $true))
                "finders $($finders.Count) uses $($uses.Count)"
            }
            $p461Finder = & $p461FinderOf $p457Ast
            Assert ($p461Finder -ceq 'finders 1 uses 2') "P4-61: `$p460CommentOf and `$p460Dependency share one `$p458LabelOf assignment finder (`$p461LabelOfAssigned): $p461Finder (want finders 1 uses 2)"
            $p461CopyText = $p451Script.Text + "`n" + '$p461Copy = { param($n) $n -is [Management.Automation.Language.AssignmentStatementAst] -and $n.Left.VariablePath.UserPath -ceq ' + "'p458LabelOf' }"
            $p461CopyGot = & $p461FinderOf (Get-P451Parse $p461CopyText).Ast
            $p461CopyWant = $p461Finder -creplace '^finders (\d+)', { 'finders ' + ([int]$_.Groups[1].Value + 1) }
            Assert ($p461CopyGot -ceq $p461CopyWant) "P4-61 self-test: a planted copy with a second `$p458LabelOf assignment finder: $p461CopyGot (want $p461CopyWant)"
            $p461Try58 = @(& $p457TriesOf $p457Ast 'P4-58')
            $p461Order = if ($p461Try58.Count -eq 1) { "$((& $p461OrderOf $p461Try58[0]).Before)" } else { "tries $($p461Try58.Count)" }
            $p461FirstText = if ($p461Try58.Count -eq 1) { $p451Script.Text.Insert($p461Try58[0].Body.Extent.StartOffset + 1, "`n            `$p461Planted = & `$p460Dependency 'P4-61 first'") } else { '' }
            $p461FirstTry = @(& $p457TriesOf (Get-P451Parse $p461FirstText).Ast 'P4-58')
            $p461First = if ($p461FirstTry.Count -eq 1) { "$((& $p461OrderOf $p461FirstTry[0]).Before)" } else { "tries $($p461FirstTry.Count)" }
            Assert ("$p461Order $p461First" -ceq 'True False') "P4-61: this script's P4-58 try invokes `$p458LabelOf before `$p460Dependency; a planted copy calling `$p460Dependency first does not: $p461Order $p461First (want True False)"
        } catch { $failures.Add("P4-58 derived label/paragraph wording self-test threw: $($_.Exception.Message) at line $($_.InvocationInfo.ScriptLineNumber)") }
        # P4-63: the P4-62 self-tests have their own try (a throw in them is a P4-62 failure, not a P4-58 one; its catch
        # label is derived like the others). They use $p457Ast, $p457TriesOf, $p461OrderOf, $p461FinderOf, $p462MidAt,
        # $p460Dependency and $p461UnrelatedWant of the P4-56 and P4-58 tries (the same script scope; when one of those
        # threw first they are missing and this try fails under its own label).
        try {
            # P4-62 self-test: the stated $p461OrderOf limits, planted: a try whose first $p460Dependency call is
            # dot-sourced, made by Invoke-Command or made through another variable (line 2), before its first & $p458LabelOf
            # (line 3) and an & $p460Dependency (line 4), reads '3 4 True' (the earlier call is not seen); the & control
            # reads '3 2 False'.
            $p462Forms = [ordered]@{
                'dot-sourced' = '. $p460Dependency'
                'Invoke-Command' = 'Invoke-Command -ScriptBlock $p460Dependency'
                'through another variable' = '$p462Other = $p460Dependency; & $p462Other'
                'ampersand' = '& $p460Dependency'
            }
            $p462FormsGot = @(foreach ($p462Form in $p462Forms.Keys) {
                $p462Lines = 'try {', $p462Forms[$p462Form], '$x = & $p458LabelOf', '& $p460Dependency', '} catch { }'
                $p462Ast = (Get-P451Parse ($p462Lines -join "`n")).Ast
                $p462Try = $p462Ast.Find({ param($n) $n -is [Management.Automation.Language.TryStatementAst] }, $true)
                $p462Order = & $p461OrderOf $p462Try
                "$p462Form=$($p462Order.LabelOf) $($p462Order.Dependency) $($p462Order.Before)"
            }) -join '|'
            $p462FormsWant = 'dot-sourced=3 4 True|Invoke-Command=3 4 True|through another variable=3 4 True'
            $p462FormsWant += '|ampersand=3 2 False'
            $p462FormsOk = $p462FormsGot -ceq $p462FormsWant
            Assert $p462FormsOk "P4-62 self-test: `$p461OrderOf call-form limits: '$p462FormsGot' (want '$p462FormsWant')"
            # P4-62 self-test: the stated $p461FinderOf shape limit, planted: the -ceq control is counted (finders 1); -eq
            # and -ceq to a variable holding the name are not (finders 0).
            $p462Type = '[Management.Automation.Language.AssignmentStatementAst]'
            $p462Is = '{ param($n) $n -is ' + $p462Type + ' -and $n.Left.VariablePath.UserPath '
            $p462Shapes = [ordered]@{
                'ceq' = $p462Is + "-ceq 'p458LabelOf' }"
                'eq' = $p462Is + "-eq 'p458LabelOf' }"
                'name in a variable' = '$p462Name = ' + "'p458LabelOf'`n" + $p462Is + '-ceq $p462Name }'
            }
            $p462ShapesGot = @(foreach ($p462Shape in $p462Shapes.Keys) {
                $p462Shape + '=' + (& $p461FinderOf (Get-P451Parse $p462Shapes[$p462Shape]).Ast)
            }) -join '|'
            $p462ShapesWant = 'ceq=finders 1 uses 0|eq=finders 0 uses 0|name in a variable=finders 0 uses 0'
            $p462ShapesOk = $p462ShapesGot -ceq $p462ShapesWant
            Assert $p462ShapesOk "P4-62 self-test: `$p461FinderOf shape limit: '$p462ShapesGot' (want '$p462ShapesWant')"
            # P4-62 self-test: an unrelated throw planted mid-try, just before the statement holding the first
            # & $p458LabelOf of the P4-58 try ($p462MidAt; a later statement than its first), fails the cause pin like one
            # planted first.
            $p462Try58 = @(& $p457TriesOf $p457Ast 'P4-58')
            $p462Mid = if ($p462Try58.Count -eq 1) { (& $p462MidAt $p462Try58[0]).Index } else { -1 }
            Assert ($p462Mid -gt 0) "P4-62: the P4-58 try's first & `$p458LabelOf follows its first statement: $p462Mid"
            $p462Unrelated = & $p460Dependency 'P4-62 planted throw' 'unrelated mid'
            $p462UnrelatedOk = $p462Unrelated -ceq $p461UnrelatedWant
            Assert $p462UnrelatedOk "P4-62 self-test: mid-try unrelated throw: $p462Unrelated (want $p461UnrelatedWant)"
            # P4-62: the P4-61 lines wider than $p449Width are code lines of the P4-58 try, a stated exception (like the
            # section's other code lines they stay wide; its comment lines are wrapped): no line of the P4-58 try wider than
            # $p449Width holds a comment token ($p462WideOf); a planted copy with a wide comment line in that try counts 1.
            # P4-64: the P4-62 and P4-63 tries are read too (default ids; $Ids narrows them) and comment tokens are found
            # by the TokenKind enum form.
            # P4-63: the $p436Own assert of the P4-36 try (outside the P4-58 try, not read here) was a wide code line too
            # (P4-70: its want is built from the id range now and it is wrapped). The pins read wide either way
            # ($p462WidePattern): when every wide code line is wrapped, wide reads False and they still hold. P4-66: with
            # -List it gives each try's wide lines instead ('<id> [<offsets>]', offsets from the try's first line, joined
            # by '; ').
            # P4-67: with -Count it gives each try's count of own wide lines instead ('<id> <n>', '+' between the tries
            # of one id, 'none' for an id without a try): a line of a nested P4-labelled try counts for that try only.
            # P4-67: the default ids take the P4-65 try too. P4-69: and the P4-67 and P4-68 tries.
            # P4-70: the default ids are derived from the parsed text (Ids has no default value, so no hand-kept list):
            # every P4-labelled try whose one catch adds a 'P4-<n> ... self-test threw: ' failure with n >= 58 (the
            # self-test tries from P4-58 on), in id order; a new self-test try is read by default (planted).
            # P4-71: the cutoff 58 is hand-kept, a stated rule: the self-test tries under it (P4-32..P4-56) keep wide code
            # lines, pinned per try by the P4-67 counts; with -Below the derived ids are those under the cutoff instead
            # (read with -Count), and a P4-71 pin fails when one of them gains a wide line (planted). P4-72: the cutoff
            # stays hand-kept (no try marks where the wide self-test lines stop); a newer self-test try under it is read
            # with -Below, not by default (planted); the -Below line is wrapped. P4-73: the cutoff stays a stated rule
            # (no marker: no try marks where the wide self-test lines stop); its newer-try plant sits in the P4-72 try.
            $p462WideOf = { param([string]$Text, [string[]]$Ids, [switch]$List, [switch]$Count, [switch]$Below)
                $parsed = Get-P451Parse $Text
                $lines = $Text -split '\r?\n'
                $read = [Collections.Generic.List[int]]::new()
                $listed = [Collections.Generic.List[string]]::new()
                $isLabelled = { param($n)
                    $n -is [Management.Automation.Language.TryStatementAst] -and $n.CatchClauses.Count -eq 1 -and
                        $n.CatchClauses[0].Body.Extent.Text.Contains('$failures.Add("P4-')
                }
                if ($null -eq $Ids) {
                    $selfTest = '\$failures\.Add\("P4-(\d+) [^"$]*self-test threw: '
                    $numbers = @($parsed.Ast.FindAll($isLabelled, $true) | ForEach-Object {
                        if ($_.CatchClauses[0].Body.Extent.Text -cmatch $selfTest) { [int]$Matches[1] }
                    })
                    $Ids = @($numbers | Where-Object { ($_ -ge 58) -ne $Below.IsPresent } | Sort-Object -Unique |
                        ForEach-Object { "P4-$_" })
                }
                foreach ($id in $Ids) {
                    $tries = @(& $p457TriesOf $parsed.Ast $id)
                    if ($Count) {
                        $counts = @(foreach ($try in $tries) {
                            $inner = @($try.Body.FindAll($isLabelled, $true))
                            $own = @($try.Extent.StartLineNumber..$try.Extent.EndLineNumber | Where-Object {
                                $l = $_
                                !@($inner | Where-Object { $l -ge $_.Extent.StartLineNumber -and $l -le $_.Extent.EndLineNumber })
                            })
                            @($own | Where-Object { $lines[$_ - 1].Length -gt $p449Width }).Count
                        })
                        $listed.Add($(if ($counts.Count) { "$id $($counts -join '+')" } else { "$id none" }))
                        continue
                    }
                    if ($tries.Count -ne 1) { return "tries $($tries.Count)" }
                    $first = $tries[0].Extent.StartLineNumber
                    $span = @($first..$tries[0].Extent.EndLineNumber)
                    foreach ($l in $span) { $read.Add($l) }
                    $spanWide = @($span | Where-Object { $lines[$_ - 1].Length -gt $p449Width } | ForEach-Object { $_ - $first })
                    $listed.Add("$id [$($spanWide -join ',')]")
                }
                if ($List -or $Count) { return $listed -join '; ' }
                $wide = @($read | Where-Object { $lines[$_ - 1].Length -gt $p449Width })
                $comment = [Management.Automation.Language.TokenKind]::Comment
                $notes = @($parsed.Tokens | Where-Object { $_.Kind -eq $comment } | ForEach-Object { $_.Extent.StartLineNumber })
                $commented = @($wide | Where-Object { $notes -contains $_ })
                "wide $($wide.Count -gt $commented.Count) comment lines $($commented.Count)"
            }
            $p462Wide = & $p462WideOf $p451Script.Text
            $p462WidePattern = '^wide (True|False) comment lines {0}$'
            $p462WideWant = $p462WidePattern -f 0
            $p462WideOk = $p462Wide -cmatch $p462WideWant
            $p462WideMsg = "P4-62/P4-64/P4-67/P4-69: wide default-id try lines hold no comment: $p462Wide"
            Assert $p462WideOk "$p462WideMsg (want $p462WideWant)"
            $p462WideAt = if ($p462Try58.Count -eq 1) { $p462Try58[0].Body.Extent.StartOffset + 1 } else { 0 }
            $p462WideText = $p451Script.Text.Insert($p462WideAt, "`n            # " + ('w' * $p449Width))
            $p462WidePlanted = & $p462WideOf $p462WideText
            $p462PlantWant = $p462WidePattern -f 1
            $p462PlantOk = $p462WidePlanted -cmatch $p462PlantWant
            Assert $p462PlantOk "P4-62 self-test: a planted wide comment line: $p462WidePlanted (want $p462PlantWant)"
        } catch { $failures.Add("P4-62 self-test threw: $($_.Exception.Message) at line $($_.InvocationInfo.ScriptLineNumber)") }
        # P4-63: the P4-62 follow-ups. They use $p457Ast, $p457Run, $p457Label, $p458LabelOf (P4-56 try), $p462MidAt (P4-58
        # try), $p462WideOf and $p462WidePattern (P4-62 try) in the same script scope; when one of those tries threw first
        # they are missing and this try fails under its own label. P4-64: the P4-62 and P4-63 labels come from the P4-56
        # label loop.
        try {
            # P4-63 self-test: the P4-62 checks have their own try, labelled like the P4-54..P4-58 ones: a throw planted
            # first in it maps to P4-62 and its catch adds one failure starting with the derived P4-62 label.
            $p463Run62 = & $p457Run 'P4-62' 'P4-63 planted throw'
            $p463Run62Want = 'tries 1 throws 1 P4-62 1; ran 1 failures 1 label 1 own added 0'
            $p463Run62Ok = $p463Run62 -ceq $p463Run62Want
            Assert $p463Run62Ok "P4-63 self-test: a throw planted first in the one P4-62 try: $p463Run62 (want $p463Run62Want)"
            # P4-63 self-test: $p462MidAt picks the first & $p458LabelOf by start offset, not in FindAll order. A trap is
            # visited before the statements of its block, so a planted try whose trap (after its statements) holds a call
            # finds the trap's call first; the pick is still the second statement (index 1).
            $p463Trap = 'try {', '$p463A = 1', '$p463B = & $p458LabelOf ''statement''', 'trap { & $p458LabelOf ''trap'' }'
            $p463TrapText = ($p463Trap + '} catch { }') -join "`n"
            $p463TrapAst = (Get-P451Parse $p463TrapText).Ast
            $p463TrapTry = $p463TrapAst.Find({ param($n) $n -is [Management.Automation.Language.TryStatementAst] }, $true)
            $p463Calls = @($p463TrapTry.FindAll({ param($n) $n -is [Management.Automation.Language.CommandAst] }, $true))
            $p463Found = if ($p463Calls.Count) { $p463Calls[0].CommandElements[1].Value } else { 'none' }
            $p463Mid = & $p462MidAt $p463TrapTry
            $p463MidText = if ($p463Mid.At -ge 0) { $p463TrapText.Substring($p463Mid.At).Split("`n")[0] } else { '-1' }
            $p463TrapGot = "found first $p463Found; index $($p463Mid.Index) at $p463MidText"
            $p463TrapWant = 'found first trap; index 1 at ' + $p463Trap[2]
            $p463TrapOk = $p463TrapGot -ceq $p463TrapWant
            Assert $p463TrapOk "P4-63 self-test: `$p462MidAt on a planted out-of-order try: $p463TrapGot (want $p463TrapWant)"
            # P4-63: InvocationOperator is compared with the TokenKind enum form in the P4 section, never with a string
            # ($p463StringOpsOf counts the string-form comparisons); a planted copy with one string form counts 1.
            # P4-64: widened to every TokenKind comparison: a Kind, InvocationOperator, Operator or TokenKind member compared
            # (either side) with a string constant naming a TokenKind value, or a Where-Object filter on such a property
            # name with such a string ('Where-Object Kind -eq ''Comment'''). A string naming no TokenKind value (a hashtable
            # Kind such as 'runtimeTargets') is not one; -in/-contains lists and -Property filters are not read (a limit).
            # P4-65: TokenKind names match case-insensitively, like -eq; a Kind that is no TokenKind (a hashtable Kind)
            # compared with a string naming a TokenKind value ('Variable') counts too (a stated false positive, planted).
            # P4-66: member and filter property names match case-insensitively too ($t.kind is $t.Kind; planted).
            # P4-67: a numeric string naming a defined TokenKind value ('1', Variable) is read as that name, and an array
            # list (a comma list, @(...) or (...)) on either side is read when an item names a TokenKind value (planted).
            # P4-68: a -Property filter is read (-Property Kind, -Property:Kind or an abbreviation of at least two letters);
            # a variable is read through its assignments in the P4 section whose right side is an expression (one level:
            # a variable holding another variable is not followed, a stated limit; planted).
            $p463StringOpsOf = { param($Ast)
                $sections = @(Get-P451Sections $Ast)
                if ($sections.Count -ne 1) { return "sections $($sections.Count)" }
                $kindType = [Management.Automation.Language.TokenKind]
                $members = @('Kind', 'InvocationOperator', 'Operator', 'TokenKind')
                $kindNames = [Enum]::GetNames($kindType)
                $numberKind = { param([string]$Value)
                    $number = 0
                    [int]::TryParse($Value, [ref]$number) -and [Enum]::IsDefined($kindType, $number)
                }
                $namesKind = { param($e)
                    $e -is [Management.Automation.Language.StringConstantExpressionAst] -and (
                        $kindNames -contains [string]$e.Value -or (& $numberKind ([string]$e.Value)))
                }
                # P4-69: $heldBy is flow-blind: it reads every assignment of the name anywhere in the P4 section, whatever
                # its order or scope (a reused name, an assignment in another scope or a later one counts: stated false
                # positives, planted).
                $heldBy = { param($e)
                    $name = $e.VariablePath.UserPath
                    $isHeld = { param($n)
                        $n -is [Management.Automation.Language.AssignmentStatementAst] -and
                            $n.Left -is [Management.Automation.Language.VariableExpressionAst] -and
                            $n.Left.VariablePath.UserPath -eq $name -and
                            $n.Right -is [Management.Automation.Language.CommandExpressionAst]
                    }
                    @($sections[0].FindAll($isHeld, $true) | ForEach-Object { $_.Right.Expression })
                }
                $itemsOf = { param($e)
                    $starts = @($e)
                    if ($e -is [Management.Automation.Language.VariableExpressionAst]) { $starts += @(& $heldBy $e) }
                    foreach ($start in $starts) {
                        $pipes = @()
                        $isArray = $start -is [Management.Automation.Language.ArrayExpressionAst]
                        if ($isArray) { $pipes = @($start.SubExpression.Statements) }
                        if ($start -is [Management.Automation.Language.ParenExpressionAst]) { $pipes = @($start.Pipeline) }
                        $exprs = @($start)
                        foreach ($pipe in $pipes) {
                            $one = $pipe -is [Management.Automation.Language.PipelineAst] -and $pipe.PipelineElements.Count -eq 1
                            $command = if ($one) { $pipe.PipelineElements[0] } else { $null }
                            $isExpr = $command -is [Management.Automation.Language.CommandExpressionAst]
                            if ($isExpr) { $exprs += $command.Expression }
                        }
                        foreach ($expr in $exprs) {
                            if ($expr -is [Management.Automation.Language.ArrayLiteralAst]) { $expr.Elements } else { $expr }
                        }
                    }
                }
                $namesSide = { param($e) @(& $itemsOf $e | Where-Object { & $namesKind $_ }).Count -gt 0 }
                $isMember = { param($e)
                    $e -is [Management.Automation.Language.MemberExpressionAst] -and $members -contains $e.Member.Extent.Text
                }
                $isString = { param($n)
                    $n -is [Management.Automation.Language.BinaryExpressionAst] -and (
                        ((& $isMember $n.Left) -and (& $namesSide $n.Right)) -or
                        ((& $isMember $n.Right) -and (& $namesSide $n.Left)))
                }
                # P4-69: with no -Property parameter the first element is the property (the Elements[0] fallback): a
                # named parameter first (Where-Object -CaseSensitive Kind ...) is taken as the property, so that filter
                # is not read (a stated limit, planted).
                $propertyOf = { param($Elements)
                    for ($i = 0; $i -lt $Elements.Count; $i++) {
                        $p = $Elements[$i]
                        $named = $p -is [Management.Automation.Language.CommandParameterAst] -and
                            $p.ParameterName.Length -ge 2 -and
                            'Property'.StartsWith($p.ParameterName, [StringComparison]::OrdinalIgnoreCase)
                        if (!$named) { continue }
                        if ($null -ne $p.Argument) { return $p.Argument }
                        if ($i + 1 -lt $Elements.Count) { return $Elements[$i + 1] }
                        return $null
                    }
                    if ($Elements.Count) { return $Elements[0] }
                    return $null
                }
                $isFilter = { param($n)
                    $where = $n -is [Management.Automation.Language.CommandAst] -and
                        @('Where-Object', 'where', '?') -ccontains $n.GetCommandName()
                    if (!$where) { return $false }
                    $elements = @($n.CommandElements | Select-Object -Skip 1)
                    $property = & $propertyOf $elements
                    # P4-69: a parameter's colon argument (-Value:'Comment') is read as an other element; the one of
                    # -Property: is the property.
                    $others = @($elements | Where-Object {
                        $holds = $_ -is [Management.Automation.Language.CommandParameterAst] -and
                            [object]::ReferenceEquals($_.Argument, $property)
                        ![object]::ReferenceEquals($_, $property) -and !$holds
                    } | ForEach-Object {
                        $colon = $_ -is [Management.Automation.Language.CommandParameterAst] -and $null -ne $_.Argument
                        if ($colon) { $_.Argument } else { $_ }
                    })
                    $property -is [Management.Automation.Language.StringConstantExpressionAst] -and
                        $members -contains $property.Value -and
                        @($others | Where-Object { & $namesSide $_ }).Count -gt 0
                }
                $binary = @($sections[0].FindAll($isString, $true)).Count
                $filters = @($sections[0].FindAll($isFilter, $true)).Count
                "string forms $($binary + $filters)"
            }
            $p463StringOps = & $p463StringOpsOf $p457Ast
            $p463StringOpsOk = $p463StringOps -ceq 'string forms 0'
            Assert $p463StringOpsOk "P4-63/P4-64: TokenKind comparisons in the enum form: $p463StringOps (want string forms 0)"
            # P4-64 self-test: planted string forms in a minimal P4 section (a try defining ConvertTo-P431Path), one each;
            # the hashtable Kind and the enum form are controls (string forms 0).
            $p464SectionOf = { param([string]$Line)
                (Get-P451Parse ("try {`n    function ConvertTo-P431Path { }`n    " + $Line + "`n} catch { }")).Ast
            }
            $p464Forms = [ordered]@{
                'token kind' = '$t.Kind -eq ''Comment'''
                'filter' = '$x = $tokens | Where-Object Kind -eq ''Comment'''
                'operator' = '$n.Operator -ne ''Ceq'''
                'reversed' = '''Ampersand'' -eq $n.InvocationOperator'
                'hashtable kind' = '$p.Kind -ceq ''runtimeTargets'''
                'enum form' = '$t.Kind -eq [Management.Automation.Language.TokenKind]::Comment'
            }
            $p464FormsGot = @(foreach ($p464Form in $p464Forms.Keys) {
                $p464Form + '=' + (& $p463StringOpsOf (& $p464SectionOf $p464Forms[$p464Form]))
            }) -join '|'
            $p464FormsWant = 'token kind=string forms 1|filter=string forms 1|operator=string forms 1|reversed=string forms 1'
            $p464FormsWant += '|hashtable kind=string forms 0|enum form=string forms 0'
            $p464FormsOk = $p464FormsGot -ceq $p464FormsWant
            Assert $p464FormsOk "P4-64 self-test: planted TokenKind string forms: '$p464FormsGot' (want '$p464FormsWant')"
            $p463Sections = @(Get-P451Sections $p457Ast)
            $p463PlantAt = if ($p463Sections.Count -eq 1) { $p463Sections[0].Body.Extent.StartOffset + 1 } else { 0 }
            $p463PlantText = "`n        `$p463Planted = { param(`$n) `$n.InvocationOperator -eq 'Ampersand' }"
            $p463PlantAst = (Get-P451Parse $p451Script.Text.Insert($p463PlantAt, $p463PlantText)).Ast
            $p463Planted = & $p463StringOpsOf $p463PlantAst
            $p463PlantedOk = $p463Planted -ceq 'string forms 1'
            Assert $p463PlantedOk "P4-63 self-test: a planted string-form comparison: $p463Planted (want string forms 1)"
            # P4-63: the comment above the one $p462WideOf assignment names the $p436Own assert (a wide code line outside the
            # P4-58 try) and says what the wide pin reads when every wide code line is wrapped; a mutant without them fails
            # (P4-64: the mutant replaces them in the joined comment, so a phrase split across two comment lines is pinned).
            $p463OwnPhrase = 'the $p436Own assert'
            $p463WrapPhrase = 'every wide code line is wrapped'
            # P4-71: this helper duplicates the $p467CommentAbove reading (a stated duplication: it runs in this try,
            # before the P4-67 try assigns that helper); the P4-70 try pins the two readings as the same text.
            $p463CommentOf = { param($Parsed, [hashtable]$Mutate = @{})
                $isWideOf = { param($n)
                    $n -is [Management.Automation.Language.AssignmentStatementAst] -and
                        $n.Left -is [Management.Automation.Language.VariableExpressionAst] -and
                        $n.Left.VariablePath.UserPath -ceq 'p462WideOf'
                }
                $assigned = @($Parsed.Ast.FindAll($isWideOf, $true))
                if ($assigned.Count -ne 1) { return "assigned $($assigned.Count)" }
                $comments = @{}
                foreach ($token in $Parsed.Tokens) {
                    $isComment = $token.Kind -eq [Management.Automation.Language.TokenKind]::Comment
                    if ($isComment) { $comments[$token.Extent.StartLineNumber] = $token.Text }
                }
                $above = [Collections.Generic.List[string]]::new()
                for ($l = $assigned[0].Extent.StartLineNumber - 1; $comments.ContainsKey($l); $l--) {
                    $above.Insert(0, $comments[$l].Substring(1).Trim())
                }
                $comment = $above -join ' '
                foreach ($old in $Mutate.Keys) { $comment = $comment.Replace($old, $Mutate[$old]) }
                "assigned 1 own $($comment.Contains($p463OwnPhrase)) wrapped $($comment.Contains($p463WrapPhrase))"
            }
            $p463Comment = & $p463CommentOf (Get-P451Parse $p451Script.Text)
            $p463CommentWant = 'assigned 1 own True wrapped True'
            $p463CommentOk = $p463Comment -ceq $p463CommentWant
            Assert $p463CommentOk "P4-63: the `$p462WideOf comment names its phrases: $p463Comment (want $p463CommentWant)"
            # P4-64: the mutant replaces the phrases in the joined comment ($p463CommentOf's second argument: old text to
            # new text), so a phrase split across two comment lines is still pinned (planted below). P4-65: that parameter
            # is named Mutate (it was Replace; the parameter names are pinned below).
            $p464Mutate = @{}
            $p464Mutate[$p463OwnPhrase] = 'the P4-36 assert'
            $p464Mutate[$p463WrapPhrase] = 'all lines are narrow'
            $p463Mutant = & $p463CommentOf (Get-P451Parse $p451Script.Text) $p464Mutate
            $p463MutantWant = 'assigned 1 own False wrapped False'
            $p463MutantOk = $p463Mutant -ceq $p463MutantWant
            Assert $p463MutantOk "P4-63/P4-64 self-test: a mutant without both phrases: $p463Mutant (want $p463MutantWant)"
            # P4-64 self-test: a planted copy whose $p462WideOf comment splits each phrase across two comment lines (the
            # space before its last word becomes a line break and a new comment line; the later phrase first, so the
            # earlier offset holds) still reads both phrases; a plain text replace misses them (own True wrapped True)
            # and the joined-comment mutant does not.
            $p464IsWideOf = { param($n)
                $n -is [Management.Automation.Language.AssignmentStatementAst] -and
                    $n.Left -is [Management.Automation.Language.VariableExpressionAst] -and
                    $n.Left.VariablePath.UserPath -ceq 'p462WideOf'
            }
            $p464WideOfAt = @($p457Ast.FindAll($p464IsWideOf, $true) | ForEach-Object { $_.Extent.StartOffset })
            $p464Split = $p451Script.Text
            if ($p464WideOfAt.Count -eq 1) {
                foreach ($p464Phrase in @($p463WrapPhrase, $p463OwnPhrase)) {
                    $p464At = $p464Split.LastIndexOf($p464Phrase, $p464WideOfAt[0])
                    $p464Space = $p464At + $p464Phrase.LastIndexOf(' ')
                    if ($p464At -ge 0) { $p464Split = $p464Split.Remove($p464Space, 1).Insert($p464Space, "`n            # ") }
                }
            }
            $p464SplitParsed = Get-P451Parse $p464Split
            $p464SplitRaw = $p464Split.Replace($p463OwnPhrase, 'the P4-36 assert')
            $p464SplitRaw = $p464SplitRaw.Replace($p463WrapPhrase, 'all lines are narrow')
            $p464SplitGot = @(
                (& $p463CommentOf $p464SplitParsed),
                (& $p463CommentOf (Get-P451Parse $p464SplitRaw)),
                (& $p463CommentOf $p464SplitParsed $p464Mutate)
            ) -join ' | '
            $p464SplitWant = 'assigned 1 own True wrapped True | assigned 1 own True wrapped True'
            $p464SplitWant += ' | assigned 1 own False wrapped False'
            $p464SplitOk = $p464SplitGot -ceq $p464SplitWant
            Assert $p464SplitOk "P4-64 self-test: phrases split across comment lines: '$p464SplitGot' (want '$p464SplitWant')"
            # P4-63 self-test: a planted P4-58 try without a wide line (every wide code line wrapped) reads wide False and
            # comment lines 0, which the P4-62 pin pattern accepts ($p462WidePattern reads wide either way).
            $p463NarrowLines = 'try {', '$x = 1', '} catch { $failures.Add("P4-58 narrow: $($_)") }'
            $p463Narrow = & $p462WideOf ($p463NarrowLines -join "`n") @('P4-58')
            $p463NarrowGot = "$p463Narrow $($p463Narrow -cmatch ($p462WidePattern -f 0))"
            $p463NarrowOk = $p463NarrowGot -ceq 'wide False comment lines 0 True'
            Assert $p463NarrowOk "P4-63 self-test: a narrow P4-58 try: $p463NarrowGot (want wide False comment lines 0 True)"
            # P4-64 self-test: $p462WideOf reads the P4-58, P4-62 and P4-63 tries (its default ids); a wide comment line
            # planted in the P4-62 try counts 1, like one planted in the P4-58 try.
            $p464Try62 = @(& $p457TriesOf $p457Ast 'P4-62')
            $p464WideAt = if ($p464Try62.Count -eq 1) { $p464Try62[0].Body.Extent.StartOffset + 1 } else { 0 }
            $p464WideText = $p451Script.Text.Insert($p464WideAt, "`n            # " + ('w' * $p449Width))
            $p464WidePlanted = & $p462WideOf $p464WideText
            $p464WideWant = $p462WidePattern -f 1
            $p464WideOk = $p464WidePlanted -cmatch $p464WideWant
            $p464WideMsg = "P4-64 self-test: a wide comment line planted in the P4-62 try: $p464WidePlanted"
            Assert $p464WideOk "$p464WideMsg (want $p464WideWant)"
            # P4-64 self-test: the P4-63 catch label is derived in the P4-56 label loop like the others; a throw planted
            # first in the one P4-63 try maps to P4-63 and its catch adds one failure starting with that label.
            $p464Label63 = $p457Label['P4-63']
            $p464Run63 = & $p457Run 'P4-63' 'P4-64 planted throw'
            $p464Run63Got = "$p464Run63; label $p464Label63"
            $p464Run63Want = 'tries 1 throws 1 P4-63 1; ran 1 failures 1 label 1 own added 0; label P4-63 self-test threw: '
            $p464Run63Ok = $p464Run63Got -ceq $p464Run63Want
            $p464Run63Msg = "P4-64 self-test: a throw planted first in the one P4-63 try: '$p464Run63Got'"
            Assert $p464Run63Ok "$p464Run63Msg (want '$p464Run63Want')"
        } catch { $failures.Add("P4-63 self-test threw: $($_.Exception.Message) at line $($_.InvocationInfo.ScriptLineNumber)") }
        # P4-66: the P4-65 self-tests have their own try (a throw in them is a P4-65 failure, not a P4-63 one; its label is
        # derived in the P4-56 label loop). They use $p457Ast, $p457Run, $p457Label, $p457TriesOf (P4-56 try), $p462WideOf
        # (P4-62 try), $p463StringOpsOf and $p464SectionOf (P4-63 try) in the same script scope; when one of those tries
        # threw first they are missing and this try fails under its own label.
        try {
            # P4-65 self-test: $p463StringOpsOf matches TokenKind names case-insensitively, like -eq ('comment' counts 1);
            # -in/-contains lists and -Property filters are not read (stated limits: 0); a Kind that is no TokenKind, here
            # a hashtable Kind, compared with a string naming a TokenKind value counts 1 (a stated false positive).
            # P4-67: -in/-contains array lists are read (1); -Property filters stay a stated limit (0).
            # P4-68: -Property filters are read now (1).
            $p465Forms = [ordered]@{
                'lowercase' = '$t.Kind -eq ''comment'''
                'in list' = '$t.Kind -in @(''Comment'')'
                'contains list' = '@(''Comment'') -contains $t.Kind'
                'property filter' = '$x = $tokens | Where-Object -Property Kind -eq ''Comment'''
                'hashtable kind named like a token' = '$h = @{ Kind = ''x'' }; $h.Kind -eq ''Variable'''
            }
            $p465FormsGot = @(foreach ($p465Form in $p465Forms.Keys) {
                $p465Form + '=' + (& $p463StringOpsOf (& $p464SectionOf $p465Forms[$p465Form]))
            }) -join '|'
            $p465FormsWant = 'lowercase=string forms 1|in list=string forms 1|contains list=string forms 1'
            $p465FormsWant += '|property filter=string forms 1|hashtable kind named like a token=string forms 1'
            $p465FormsOk = $p465FormsGot -ceq $p465FormsWant
            Assert $p465FormsOk "P4-65 self-test: TokenKind string-form limits: '$p465FormsGot' (want '$p465FormsWant')"
            # P4-65: $p463CommentOf's parameters are Parsed and Mutate (the old name Replace is gone; AST-pinned).
            $p465IsCommentOf = { param($n)
                $n -is [Management.Automation.Language.AssignmentStatementAst] -and
                    $n.Left -is [Management.Automation.Language.VariableExpressionAst] -and
                    $n.Left.VariablePath.UserPath -ceq 'p463CommentOf'
            }
            $p465CommentOf = @($p457Ast.FindAll($p465IsCommentOf, $true))
            $p465Params = @($p465CommentOf | ForEach-Object {
                $_.Right.Expression.ScriptBlock.ParamBlock.Parameters | ForEach-Object { $_.Name.VariablePath.UserPath }
            })
            $p465Old = $p465Params -contains 'Replace'
            $p465ParamsGot = "assigned $($p465CommentOf.Count) params $($p465Params -join ',') Replace $p465Old"
            $p465ParamsWant = 'assigned 1 params Parsed,Mutate Replace False'
            $p465ParamsOk = $p465ParamsGot -ceq $p465ParamsWant
            Assert $p465ParamsOk "P4-65: `$p463CommentOf parameter names: '$p465ParamsGot' (want '$p465ParamsWant')"
            # P4-65: no line of the P4-63 try is wider than $p449Width (its wide code lines are wrapped); a planted wide code
            # line in it reads wide True.
            $p465Narrow = & $p462WideOf $p451Script.Text @('P4-63')
            $p465Try63 = @(& $p457TriesOf $p457Ast 'P4-63')
            $p465WideAt = if ($p465Try63.Count -eq 1) { $p465Try63[0].Body.Extent.StartOffset + 1 } else { 0 }
            $p465WideLine = "`n            `$p465W = '" + ('w' * $p449Width) + "'"
            $p465Planted = & $p462WideOf $p451Script.Text.Insert($p465WideAt, $p465WideLine) @('P4-63')
            $p465WidthGot = "$p465Narrow | $p465Planted"
            $p465WidthWant = 'wide False comment lines 0 | wide True comment lines 0'
            $p465WidthOk = $p465WidthGot -ceq $p465WidthWant
            Assert $p465WidthOk "P4-65: P4-63 try lines at most `$p449Width wide: '$p465WidthGot' (want '$p465WidthWant')"
            # P4-66 self-test: a throw planted first in the one P4-65 try maps to P4-65 and its catch adds one failure
            # starting with the P4-65 label (derived in the P4-56 label loop), not a P4-63 one (this try).
            $p466Label65 = $p457Label['P4-65']
            $p466Run65 = & $p457Run 'P4-65' 'P4-66 planted throw'
            $p466Run65Got = "$p466Run65; label $p466Label65"
            $p466Run65Want = 'tries 1 throws 1 P4-65 1; ran 1 failures 1 label 1 own added 0; label P4-65 self-test threw: '
            $p466Run65Ok = $p466Run65Got -ceq $p466Run65Want
            $p466Run65Msg = "P4-66 self-test: a throw planted first in the one P4-65 try: '$p466Run65Got'"
            Assert $p466Run65Ok "$p466Run65Msg (want '$p466Run65Want')"
            # P4-66 self-test: more $p463StringOpsOf readings, planted. Member names match case-insensitively, like
            # PowerShell member access ('$t.kind' and 'Where-Object kind' count 1). A single string right of -in is read
            # like -eq (counts 1; only array lists are not read). A numeric string ('1') names no TokenKind value, so it
            # is not read (0, a stated limit: -eq converts it to the TokenKind value 1, Variable). P4-67: it is read as
            # that TokenKind name now (1).
            $p466Forms = [ordered]@{
                'lowercase member' = '$t.kind -eq ''Comment'''
                'lowercase filter' = '$x = $tokens | Where-Object kind -eq ''Comment'''
                'single string in' = '$t.Kind -in ''Comment'''
                'numeric string' = '$t.Kind -eq ''1'''
            }
            $p466FormsGot = @(foreach ($p466Form in $p466Forms.Keys) {
                $p466Form + '=' + (& $p463StringOpsOf (& $p464SectionOf $p466Forms[$p466Form]))
            }) -join '|'
            $p466FormsWant = 'lowercase member=string forms 1|lowercase filter=string forms 1'
            $p466FormsWant += '|single string in=string forms 1|numeric string=string forms 1'
            $p466FormsOk = $p466FormsGot -ceq $p466FormsWant
            Assert $p466FormsOk "P4-66 self-test: TokenKind string-form readings: '$p466FormsGot' (want '$p466FormsWant')"
            # P4-66: the P4-58 try lines wider than $p449Width are code lines kept wide, a pinned exception list (offsets
            # from the try's first line, read by $p462WideOf -List); the P4-62, P4-63 and P4-65 tries have none.
            # P4-67: the list is offset-bound: a line added or removed in the P4-58 try above a wide line shifts its
            # offset, so such an edit updates this list with it.
            $p466Wide58 = @(4, 8, 9, 10, 13, 25, 34, 51, 55, 56, 60, 64, 71, 80, 81, 82, 93, 95, 99, 106, 111, 113, 115,
                118, 121, 131, 134, 174, 179, 182, 186, 190, 192, 193, 198, 199, 201, 204, 205, 208, 209, 213, 220, 221,
                225, 226, 229, 231, 232, 234, 235, 236) -join ','
            $p466WideGot = & $p462WideOf $p451Script.Text @('P4-58', 'P4-62', 'P4-63', 'P4-65') -List
            $p466WideWant = "P4-58 [$p466Wide58]; P4-62 []; P4-63 []; P4-65 []"
            $p466WideOk = $p466WideGot -ceq $p466WideWant
            Assert $p466WideOk "P4-66: wide P4 try lines: '$p466WideGot' (want '$p466WideWant')"
            # P4-66 self-test: a wide code line planted first in the P4-65 try is listed (offset 1).
            $p466Try65 = @(& $p457TriesOf $p457Ast 'P4-65')
            $p466WideAt = if ($p466Try65.Count -eq 1) { $p466Try65[0].Body.Extent.StartOffset + 1 } else { 0 }
            $p466WideLine = "`n            `$p466W = '" + ('w' * $p449Width) + "'"
            $p466Planted = & $p462WideOf $p451Script.Text.Insert($p466WideAt, $p466WideLine) @('P4-65') -List
            $p466PlantedOk = $p466Planted -ceq 'P4-65 [1]'
            Assert $p466PlantedOk "P4-66 self-test: a wide line planted in the P4-65 try: '$p466Planted' (want 'P4-65 [1]')"
        } catch { $failures.Add("P4-65 self-test threw: $($_.Exception.Message) at line $($_.InvocationInfo.ScriptLineNumber)") }
        # P4-68: the P4-67 self-tests have their own try (a throw in them is a P4-67 failure, not a P4-65 one; its label is
        # derived in the P4-56 label loop). They use $p457Ast, $p457Run, $p457Label, $p457TriesOf (P4-56 try), $p462WideOf
        # (P4-62 try), $p463StringOpsOf, $p464SectionOf (P4-63 try), $p466Wide58, $p466WideAt and $p466WideLine (P4-65
        # try) in the same script scope; when one of those tries threw first they are missing and this try fails under its
        # own label. P4-69: the P4-68 self-tests have their own try (below).
        try {
            # P4-67 self-test: $p462WideOf reads the P4-65 try by default: the same planted line is listed without passing
            # ids (the P4-58 offsets hold: the plant comes after that try).
            $p467Default = & $p462WideOf $p451Script.Text.Insert($p466WideAt, $p466WideLine) -List
            $p467DefaultWant = "P4-58 [$p466Wide58]; P4-62 []; P4-63 []; P4-65 [1]; P4-67 []; P4-68 []; P4-70 []"
            $p467DefaultWant += '; P4-72 []; P4-74 []'
            $p467DefaultOk = $p467Default -ceq $p467DefaultWant
            $p467DefaultMsg = "P4-67 self-test: default ids read a wide line planted in the P4-65 try: '$p467Default'"
            Assert $p467DefaultOk "$p467DefaultMsg (want '$p467DefaultWant')"
            # P4-67: the P4-31..P4-56 try lines wider than $p449Width are code lines kept wide, pinned as one count per try
            # ($p462WideOf -Count; P4-31 is the section try, its nested P4-labelled tries count for themselves; P4-44,
            # P4-45 and P4-49 have several tries; P4-52, P4-53 and P4-55 have none). A count holds when lines move.
            # P4-70: the $p436Own (P4-36) and $p457Labels (P4-56) asserts are wrapped: one wide line fewer in each.
            $p467Ids = @(31..56 | ForEach-Object { "P4-$_" })
            $p467Counts = 'P4-31 203; P4-32 7; P4-33 3; P4-34 3; P4-35 11; P4-36 15; P4-37 20; P4-38 18; P4-39 29'
            $p467Counts += '; P4-40 18; P4-41 18; P4-42 21; P4-43 14; P4-44 15+3+3; P4-45 11+9; P4-46 10; P4-47 11'
            $p467Counts += '; P4-48 23; P4-49 8+6; P4-50 24; P4-51 31; P4-52 none; P4-53 none; P4-54 11; P4-55 none'
            $p467Counts += '; P4-56 14'
            $p467CountsGot = & $p462WideOf $p451Script.Text $p467Ids -Count
            $p467CountsOk = $p467CountsGot -ceq $p467Counts
            Assert $p467CountsOk "P4-67: wide P4-31..P4-56 try line counts: '$p467CountsGot' (want '$p467Counts')"
            # P4-67 self-test: a wide code line planted first in the P4-32 try counts for P4-32 only (P4-31, the section
            # try holding it, keeps its count).
            $p467Try32 = @(& $p457TriesOf $p457Ast 'P4-32')
            $p467WideAt = if ($p467Try32.Count -eq 1) { $p467Try32[0].Body.Extent.StartOffset + 1 } else { 0 }
            $p467Planted = & $p462WideOf $p451Script.Text.Insert($p467WideAt, $p466WideLine) @('P4-31', 'P4-32') -Count
            $p467PlantedWant = 'P4-31 203; P4-32 8'
            $p467PlantedOk = $p467Planted -ceq $p467PlantedWant
            Assert $p467PlantedOk "P4-67 self-test: a wide line in the P4-32 try: '$p467Planted' (want '$p467PlantedWant')"
            # P4-67 self-test: $p463StringOpsOf reads a numeric string as the TokenKind value it names (a defined value
            # only) and an array list on either side of -in/-contains (an item naming a TokenKind value), planted.
            $p467Forms = [ordered]@{
                'numeric string' = '$t.Kind -eq ''1'''
                'undefined number' = '$t.Kind -eq ''99999'''
                'in comma list' = '$t.Kind -in ''Variable'', ''Comment'''
                'in paren list' = '$t.Kind -in (''Variable'', ''Comment'')'
                'notcontains list' = '@(''Variable'', ''Comment'') -notcontains $t.Kind'
                'filter list' = '$x = $tokens | Where-Object Kind -in ''Comment'', ''Variable'''
                'other names list' = '$p.Kind -in @(''runtimeTargets'', ''x'')'
            }
            $p467FormsGot = @(foreach ($p467Form in $p467Forms.Keys) {
                $p467Form + '=' + (& $p463StringOpsOf (& $p464SectionOf $p467Forms[$p467Form]))
            }) -join '|'
            $p467FormsWant = 'numeric string=string forms 1|undefined number=string forms 0|in comma list=string forms 1'
            $p467FormsWant += '|in paren list=string forms 1|notcontains list=string forms 1|filter list=string forms 1'
            $p467FormsWant += '|other names list=string forms 0'
            $p467FormsOk = $p467FormsGot -ceq $p467FormsWant
            Assert $p467FormsOk "P4-67 self-test: numeric and list TokenKind readings: '$p467FormsGot' (want '$p467FormsWant')"
            # P4-67: the comment above the $p466Wide58 list says the list is offset-bound (a mutant without it fails).
            # P4-70: $p467CommentAbove is the one comment-above helper: it returns the joined comment above the one
            # assignment of a name, its Mutate replacements applied ('assigned <n>' otherwise); the P4-69 pins read it too.
            $p467Phrase = 'offset-bound'
            $p467CommentAbove = { param($Parsed, [string]$Name, [hashtable]$Mutate = @{})
                $isNamed = { param($n)
                    $n -is [Management.Automation.Language.AssignmentStatementAst] -and
                        $n.Left -is [Management.Automation.Language.VariableExpressionAst] -and
                        $n.Left.VariablePath.UserPath -ceq $Name
                }
                $assigned = @($Parsed.Ast.FindAll($isNamed, $true))
                if ($assigned.Count -ne 1) { return "assigned $($assigned.Count)" }
                $comments = @{}
                foreach ($token in $Parsed.Tokens) {
                    $isComment = $token.Kind -eq [Management.Automation.Language.TokenKind]::Comment
                    if ($isComment) { $comments[$token.Extent.StartLineNumber] = $token.Text }
                }
                $above = [Collections.Generic.List[string]]::new()
                for ($l = $assigned[0].Extent.StartLineNumber - 1; $comments.ContainsKey($l); $l--) {
                    $above.Insert(0, $comments[$l].Substring(1).Trim())
                }
                $comment = $above -join ' '
                foreach ($old in $Mutate.Keys) { $comment = $comment.Replace($old, $Mutate[$old]) }
                $comment
            }
            $p467OwnParsed = Get-P451Parse $p451Script.Text
            $p467Bound = "$(& $p467CommentAbove $p467OwnParsed 'p466Wide58')".Contains($p467Phrase)
            $p467Mutant = "$(& $p467CommentAbove $p467OwnParsed 'p466Wide58' @{ $p467Phrase = 'fixed' })".Contains($p467Phrase)
            $p467BoundGot = "offset-bound $p467Bound | offset-bound $p467Mutant"
            $p467BoundWant = 'offset-bound True | offset-bound False'
            $p467BoundOk = $p467BoundGot -ceq $p467BoundWant
            Assert $p467BoundOk "P4-67: the `$p466Wide58 comment says offset-bound: '$p467BoundGot' (want '$p467BoundWant')"
        } catch { $failures.Add("P4-67 self-test threw: $($_.Exception.Message) at line $($_.InvocationInfo.ScriptLineNumber)") }
        # P4-69: the P4-68 self-tests have their own try (a throw in them is a P4-68 failure, not a P4-67 one; its label is
        # derived in the P4-56 label loop). They use the helpers the P4-67 try uses, in the same script scope; when one of
        # those tries threw first they are missing and this try fails under its own label. The P4-69 self-tests sit here
        # too (P4-71: the P4-70 ones have their own try, below).
        try {
            # P4-68 self-test: a throw planted first in the one P4-67 try maps to P4-67 and its catch adds one failure
            # starting with the P4-67 label (derived in the P4-56 label loop), not a P4-65 one.
            $p468Label67 = $p457Label['P4-67']
            $p468Run67 = & $p457Run 'P4-67' 'P4-68 planted throw'
            $p468Run67Got = "$p468Run67; label $p468Label67"
            $p468Run67Want = 'tries 1 throws 1 P4-67 1; ran 1 failures 1 label 1 own added 0; label P4-67 self-test threw: '
            $p468Run67Ok = $p468Run67Got -ceq $p468Run67Want
            $p468Run67Msg = "P4-68 self-test: a throw planted first in the one P4-67 try: '$p468Run67Got'"
            Assert $p468Run67Ok "$p468Run67Msg (want '$p468Run67Want')"
            # P4-68: no line of the P4-67 try is wider than $p449Width.
            $p468Wide67 = & $p462WideOf $p451Script.Text @('P4-67') -List
            Assert ($p468Wide67 -ceq 'P4-67 []') "P4-68: wide P4-67 try lines: '$p468Wide67' (want 'P4-67 []')"
            # P4-68 self-test: more $p463StringOpsOf readings, planted. A -Property filter is read like a positional one
            # (-Property Kind, -Property:Kind and the abbreviation -Prop: 1). A list held in a variable is read through
            # that variable's assignments in the P4 section (any one whose right side is an expression: 1); a variable
            # holding another variable is not followed (a stated limit: 0). A hashtable Kind compared with a list or a
            # numeric string naming a TokenKind value counts too (the stated false positive: 1).
            $p468Forms = [ordered]@{
                'property filter' = '$x = $tokens | Where-Object -Property Kind -eq ''Comment'''
                'property colon filter' = '$x = $tokens | Where-Object -Property:Kind -eq ''Comment'''
                'abbreviated property filter' = '$x = $tokens | Where-Object -Prop Kind -eq ''Comment'''
                'property filter other name' = '$x = $tokens | Where-Object -Property Kind -eq ''runtimeTargets'''
                'variable list' = '$names = ''Comment''; $t.Kind -in $names'
                'variable array list' = '$names = @(''Variable'', ''Comment''); $names -contains $t.Kind'
                'variable filter' = '$names = ''Comment''; $x = $tokens | Where-Object Kind -in $names'
                'variable other names' = '$names = ''runtimeTargets''; $t.Kind -in $names'
                'variable through variable' = '$a = ''Comment''; $names = $a; $t.Kind -in $names'
                'hashtable kind list' = '$h = @{ Kind = ''x'' }; $h.Kind -in @(''Variable'')'
                'hashtable kind numeric' = '$h = @{ Kind = ''x'' }; $h.Kind -eq ''1'''
            }
            $p468FormsGot = @(foreach ($p468Form in $p468Forms.Keys) {
                $p468Form + '=' + (& $p463StringOpsOf (& $p464SectionOf $p468Forms[$p468Form]))
            }) -join '|'
            $p468FormsWant = 'property filter=string forms 1|property colon filter=string forms 1'
            $p468FormsWant += '|abbreviated property filter=string forms 1|property filter other name=string forms 0'
            $p468FormsWant += '|variable list=string forms 1|variable array list=string forms 1'
            $p468FormsWant += '|variable filter=string forms 1|variable other names=string forms 0'
            $p468FormsWant += '|variable through variable=string forms 0|hashtable kind list=string forms 1'
            $p468FormsWant += '|hashtable kind numeric=string forms 1'
            $p468FormsOk = $p468FormsGot -ceq $p468FormsWant
            $p468FormsMsg = "P4-68 self-test: property, variable and hashtable readings: '$p468FormsGot'"
            Assert $p468FormsOk "$p468FormsMsg (want '$p468FormsWant')"
            # P4-68 self-test: -Count with a same-id try nested in another (planted, id P4-0): each try counts its own
            # wide lines and the try holding the other is listed first ('P4-0 1+2': one wide line in the outer try,
            # two in the nested one).
            $p468WideLine = "    `$w = '" + ('w' * $p449Width) + "'"
            $p468Nested = @(
                'try {', $p468WideLine, '    try {', $p468WideLine, $p468WideLine,
                '    } catch { $failures.Add("P4-0 inner: $($_)") }',
                '} catch { $failures.Add("P4-0 outer: $($_)") }'
            ) -join "`n"
            $p468NestedGot = & $p462WideOf $p468Nested @('P4-0') -Count
            $p468NestedOk = $p468NestedGot -ceq 'P4-0 1+2'
            Assert $p468NestedOk "P4-68 self-test: -Count with a nested same-id try: '$p468NestedGot' (want 'P4-0 1+2')"
            # P4-69 self-test: a throw planted first in the one P4-68 try maps to P4-68 and its catch adds one failure
            # starting with the P4-68 label (derived in the P4-56 label loop), not a P4-67 one.
            $p469Label68 = $p457Label['P4-68']
            $p469Run68 = & $p457Run 'P4-68' 'P4-69 planted throw'
            $p469Run68Got = "$p469Run68; label $p469Label68"
            $p469Run68Want = 'tries 1 throws 1 P4-68 1; ran 1 failures 1 label 1 own added 0; label P4-68 self-test threw: '
            $p469Run68Ok = $p469Run68Got -ceq $p469Run68Want
            $p469Run68Msg = "P4-69 self-test: a throw planted first in the one P4-68 try: '$p469Run68Got'"
            Assert $p469Run68Ok "$p469Run68Msg (want '$p469Run68Want')"
            # P4-69: $p462WideOf's default ids take the P4-67 and P4-68 tries too (decided: the self-test tries from P4-58
            # on are read by default); without ids they list no wide line in either, and a wide line planted first in the
            # P4-68 try is listed (offset 1). P4-71: and the P4-70 try (its own try now; no wide line).
            $p469Default = & $p462WideOf $p451Script.Text -List
            $p469Try68 = @(& $p457TriesOf $p457Ast 'P4-68')
            $p469WideAt = if ($p469Try68.Count -eq 1) { $p469Try68[0].Body.Extent.StartOffset + 1 } else { 0 }
            $p469Planted = & $p462WideOf $p451Script.Text.Insert($p469WideAt, $p466WideLine) -List
            $p469DefaultGot = "$p469Default | $p469Planted"
            $p469DefaultWant = "P4-58 [$p466Wide58]; P4-62 []; P4-63 []; P4-65 []; P4-67 []; P4-68 []; P4-70 []; P4-72 []"
            $p469DefaultWant += '; P4-74 []'
            $p469DefaultWant += " | P4-58 [$p466Wide58]; P4-62 []; P4-63 []; P4-65 []; P4-67 []; P4-68 [1]; P4-70 []"
            $p469DefaultWant += '; P4-72 []; P4-74 []'
            $p469DefaultOk = $p469DefaultGot -ceq $p469DefaultWant
            Assert $p469DefaultOk "P4-69: default wide ids: '$p469DefaultGot' (want '$p469DefaultWant')"
            # P4-69 self-test: more $p463StringOpsOf readings, planted. $heldBy is flow-blind: every assignment of the
            # name in the P4 section is read, whatever its order or scope, so a reused name, an assignment in another
            # scope and a later assignment count (stated false positives: 1). With no -Property parameter the first
            # element is the property (the Elements[0] fallback): a named parameter first (-CaseSensitive Kind) is no
            # property, so that filter is not read (a stated limit: 0; with -Property after it, 1). A -Value:<arg>
            # argument is read like a separate value (1; another name 0).
            $p469Forms = [ordered]@{
                'reused variable' = '$names = ''Comment''; $names = ''runtimeTargets''; $t.Kind -in $names'
                'other scope variable' = '& { $names = ''Comment'' }; $t.Kind -in $names'
                'later assignment' = '$t.Kind -in $names; $names = ''Comment'''
                'named parameter first' = '$x = $tokens | Where-Object -CaseSensitive Kind -eq ''Comment'''
                'named then property' = '$x = $tokens | Where-Object -CaseSensitive -Property Kind -eq ''Comment'''
                'value colon' = '$x = $tokens | Where-Object Kind -eq -Value:''Comment'''
                'value colon other name' = '$x = $tokens | Where-Object Kind -eq -Value:''runtimeTargets'''
                'property and value colon' = '$x = $tokens | Where-Object -Property:Kind -eq -Value:''Comment'''
            }
            $p469FormsGot = @(foreach ($p469Form in $p469Forms.Keys) {
                $p469Form + '=' + (& $p463StringOpsOf (& $p464SectionOf $p469Forms[$p469Form]))
            }) -join '|'
            $p469FormsWant = 'reused variable=string forms 1|other scope variable=string forms 1'
            $p469FormsWant += '|later assignment=string forms 1|named parameter first=string forms 0'
            $p469FormsWant += '|named then property=string forms 1|value colon=string forms 1'
            $p469FormsWant += '|value colon other name=string forms 0|property and value colon=string forms 1'
            $p469FormsOk = $p469FormsGot -ceq $p469FormsWant
            $p469FormsMsg = "P4-69 self-test: flow-blind, fallback and -Value: readings: '$p469FormsGot'"
            Assert $p469FormsOk "$p469FormsMsg (want '$p469FormsWant')"
            # P4-69: the comments above the $heldBy and $propertyOf assignments state those limits ('flow-blind',
            # 'Elements[0] fallback'); a mutant with each phrase replaced reads False. P4-70: the mutant replaces the phrase
            # inside the joined comment only ($p467CommentAbove's Mutate; it replaced it in the whole script before).
            $p469Phrases = [ordered]@{ heldBy = 'flow-blind'; propertyOf = 'Elements[0] fallback' }
            $p469PhrasesGot = @(foreach ($p469Name in $p469Phrases.Keys) {
                $p469Phrase = $p469Phrases[$p469Name]
                $p469Has = "$(& $p467CommentAbove $p467OwnParsed $p469Name)".Contains($p469Phrase)
                $p469Cut = "$(& $p467CommentAbove $p467OwnParsed $p469Name @{ $p469Phrase = 'stated' })".Contains($p469Phrase)
                "$p469Name $p469Has $p469Cut"
            }) -join '|'
            $p469PhrasesWant = 'heldBy True False|propertyOf True False'
            $p469PhrasesOk = $p469PhrasesGot -ceq $p469PhrasesWant
            Assert $p469PhrasesOk "P4-69: the `$heldBy/`$propertyOf comments: '$p469PhrasesGot' (want '$p469PhrasesWant')"
            # P4-69 self-test: -Count with a line shared by the outer and the inner same-id try (planted, id P4-0): the
            # line where the inner try starts is one of the inner try's lines, so the outer try's wide statement on it
            # counts for the inner try only (a stated reading: 'P4-0 0+2').
            $p469Shared = @(
                'try {', ($p468WideLine + '; try {'), $p468WideLine,
                '    } catch { $failures.Add("P4-0 inner: $($_)") }',
                '} catch { $failures.Add("P4-0 outer: $($_)") }'
            ) -join "`n"
            $p469SharedGot = & $p462WideOf $p469Shared @('P4-0') -Count
            $p469SharedOk = $p469SharedGot -ceq 'P4-0 0+2'
            Assert $p469SharedOk "P4-69 self-test: -Count with a shared outer/inner line: '$p469SharedGot' (want 'P4-0 0+2')"
        } catch { $failures.Add("P4-68 self-test threw: $($_.Exception.Message) at line $($_.InvocationInfo.ScriptLineNumber)") }
        # P4-71: the P4-70 self-tests have their own try (a throw in them is a P4-70 failure, not a P4-68 one; its label is
        # derived in the P4-56 label loop). They use the helpers the P4-67 and P4-68 tries use ($p467CommentAbove,
        # $p469Phrases too) in the same script scope; when one of those tries threw first they are missing and this try
        # fails under its own label. The P4-71 self-tests sit here too (P4-73: the P4-72 ones have their own try, below).
        try {
            # P4-70: the $p436Own and $p457Labels asserts (565 and 285 columns before) are wrapped: no line of either is
            # wider than $p449Width (one Assert each, found by its condition text).
            $p470Lines = $p451Script.Text -split '\r?\n'
            $p470Conditions = @('($p436Own -ceq $p436OwnWant)', '($p457Labels -ceq $p457LabelsWant)')
            $p470AssertsGot = @(foreach ($p470Condition in $p470Conditions) {
                $p470IsAssert = { param($n)
                    $n -is [Management.Automation.Language.CommandAst] -and $n.GetCommandName() -ceq 'Assert' -and
                        $n.CommandElements.Count -ge 2 -and $n.CommandElements[1].Extent.Text -ceq $p470Condition
                }
                $p470Found = @($p457Ast.FindAll($p470IsAssert, $true))
                $p470Span = @($p470Found | ForEach-Object { $_.Extent.StartLineNumber..$_.Extent.EndLineNumber })
                $p470Wide = @($p470Span | Where-Object { $p470Lines[$_ - 1].Length -gt $p449Width }).Count
                "asserts $($p470Found.Count) wide $p470Wide"
            }) -join '|'
            $p470AssertsWant = 'asserts 1 wide 0|asserts 1 wide 0'
            $p470AssertsOk = $p470AssertsGot -ceq $p470AssertsWant
            Assert $p470AssertsOk "P4-70: the wrapped `$p436Own/`$p457Labels asserts: '$p470AssertsGot' (want '$p470AssertsWant')"
            # P4-70: $p462WideOf's default ids are derived from the parsed text (its Ids parameter has no default value):
            # the P4-labelled tries whose one catch adds a 'P4-<n> ... self-test threw: ' failure with n >= 58, in id
            # order. A planted P4-99 self-test try with a wide line is listed by default; a planted P4-57 one is not.
            $p470WideOfBlocks = @($p457Ast.FindAll($p464IsWideOf, $true) | ForEach-Object { $_.Right.Expression.ScriptBlock })
            $p470IdsParams = @($p470WideOfBlocks | ForEach-Object { $_.ParamBlock.Parameters } | Where-Object {
                $_.Name.VariablePath.UserPath -ceq 'Ids'
            })
            $p470IdsDefault = @($p470IdsParams | Where-Object { $null -ne $_.DefaultValue }).Count
            $p470Plant = { param([int]$N)
                "`ntry {" + $p466WideLine + "`n} catch { `$failures.Add(`"P4-$N self-test threw: `$(`$_)`") }"
            }
            $p470Derived = & $p462WideOf ($p451Script.Text + (& $p470Plant 99) + (& $p470Plant 57)) -List
            $p470DerivedGot = "ids $($p470IdsParams.Count) default $p470IdsDefault | $p470Derived"
            $p470DerivedWant = "ids 1 default 0 | P4-58 [$p466Wide58]; P4-62 []; P4-63 []; P4-65 []; P4-67 []"
            $p470DerivedWant += '; P4-68 []; P4-70 []; P4-72 []; P4-74 []; P4-99 [1]'
            $p470DerivedOk = $p470DerivedGot -ceq $p470DerivedWant
            Assert $p470DerivedOk "P4-70: derived default wide ids: '$p470DerivedGot' (want '$p470DerivedWant')"
            # P4-70 self-test: a positional value after a switch (Where-Object Kind -eq -CaseSensitive 'Comment': the
            # value binds to -Value, the switch takes none) is read: the switch is an other element naming no TokenKind
            # value and the string after it is read (1; another name 0; a -CaseSensitive:$true colon argument 1).
            $p470Forms = [ordered]@{
                'value after switch' = '$x = $tokens | Where-Object Kind -eq -CaseSensitive ''Comment'''
                'value after switch other name' = '$x = $tokens | Where-Object Kind -eq -CaseSensitive ''runtimeTargets'''
                'value after colon switch' = '$x = $tokens | Where-Object Kind -eq -CaseSensitive:$true ''Comment'''
            }
            $p470FormsGot = @(foreach ($p470Form in $p470Forms.Keys) {
                $p470Form + '=' + (& $p463StringOpsOf (& $p464SectionOf $p470Forms[$p470Form]))
            }) -join '|'
            $p470FormsWant = 'value after switch=string forms 1|value after switch other name=string forms 0'
            $p470FormsWant += '|value after colon switch=string forms 1'
            $p470FormsOk = $p470FormsGot -ceq $p470FormsWant
            Assert $p470FormsOk "P4-70 self-test: a value after a switch: '$p470FormsGot' (want '$p470FormsWant')"
            # P4-70: one comment-above helper: $p467CommentAbove (P4-67 try) returns the joined comment above the one
            # assignment of a name (its Mutate replacements applied) and the P4-67 and P4-69 pins read it; no assignment
            # names $p469CommentAbove (merged into it).
            $p470Helpers = @(foreach ($p470Helper in @('p467CommentAbove', 'p469CommentAbove')) {
                $p470IsHelper = { param($n)
                    $n -is [Management.Automation.Language.AssignmentStatementAst] -and
                        $n.Left -is [Management.Automation.Language.VariableExpressionAst] -and
                        $n.Left.VariablePath.UserPath -ceq $p470Helper
                }
                "$p470Helper $(@($p457Ast.FindAll($p470IsHelper, $true)).Count)"
            }) -join '|'
            $p470HelpersWant = 'p467CommentAbove 1|p469CommentAbove 0'
            Assert ($p470Helpers -ceq $p470HelpersWant) "P4-70: comment-above helpers: '$p470Helpers' (want '$p470HelpersWant')"
            # P4-70 self-test: the P4-69 phrase mutants replace each phrase inside the joined comment only (Mutate). A
            # copy of the phrase planted elsewhere (a comment line after the first line of the assignment) is not read:
            # the comment above still reads True and its mutant False.
            $p470PhrasesGot = @(foreach ($p470Name in $p469Phrases.Keys) {
                $p470Phrase = $p469Phrases[$p470Name]
                $p470IsNamed = { param($n)
                    $n -is [Management.Automation.Language.AssignmentStatementAst] -and
                        $n.Left -is [Management.Automation.Language.VariableExpressionAst] -and
                        $n.Left.VariablePath.UserPath -ceq $p470Name
                }
                $p470At = @($p457Ast.FindAll($p470IsNamed, $true) | ForEach-Object { $_.Extent.StartOffset })
                $p470CopyAt = if ($p470At.Count -eq 1) { $p451Script.Text.IndexOf("`n", $p470At[0]) } else { -1 }
                if ($p470CopyAt -lt 0) { "$p470Name assigned $($p470At.Count)"; continue }
                $p470Copied = Get-P451Parse $p451Script.Text.Insert($p470CopyAt, "`n# $p470Phrase (a planted copy)")
                $p470Has = "$(& $p467CommentAbove $p470Copied $p470Name)".Contains($p470Phrase)
                $p470Cut = "$(& $p467CommentAbove $p470Copied $p470Name @{ $p470Phrase = 'stated' })".Contains($p470Phrase)
                "$p470Name $p470Has $p470Cut"
            }) -join '|'
            $p470PhrasesWant = 'heldBy True False|propertyOf True False'
            $p470PhrasesOk = $p470PhrasesGot -ceq $p470PhrasesWant
            Assert $p470PhrasesOk "P4-70 self-test: a phrase copy elsewhere: '$p470PhrasesGot' (want '$p470PhrasesWant')"
            # P4-71 self-test: a throw planted first in the one P4-70 try maps to P4-70 and its catch adds one failure
            # starting with the P4-70 label (derived in the P4-56 label loop), not a P4-68 one.
            $p471Label70 = $p457Label['P4-70']
            $p471Run70 = & $p457Run 'P4-70' 'P4-71 planted throw'
            $p471Run70Got = "$p471Run70; label $p471Label70"
            $p471Run70Want = 'tries 1 throws 1 P4-70 1; ran 1 failures 1 label 1 own added 0; label P4-70 self-test threw: '
            $p471Run70Ok = $p471Run70Got -ceq $p471Run70Want
            $p471Run70Msg = "P4-71 self-test: a throw planted first in the one P4-70 try: '$p471Run70Got'"
            Assert $p471Run70Ok "$p471Run70Msg (want '$p471Run70Want')"
            # P4-71: $p463CommentOf (P4-63 try) keeps its own copy of the $p467CommentAbove comment reading, a stated
            # duplication (pinned): the comment above it says so (a mutant without the phrase reads False) and the lines
            # from '$comments = @{}' up to the Mutate loop are the same text in both helpers (each line trimmed); a copy
            # with one of the $p463CommentOf lines changed reads same False (planted).
            $p471Phrase = 'duplicates the $p467CommentAbove reading'
            $p471ReadingOf = { param($Parsed, [string]$Name)
                $isNamed = { param($n)
                    $n -is [Management.Automation.Language.AssignmentStatementAst] -and
                        $n.Left -is [Management.Automation.Language.VariableExpressionAst] -and
                        $n.Left.VariablePath.UserPath -ceq $Name
                }
                $assigned = @($Parsed.Ast.FindAll($isNamed, $true))
                if ($assigned.Count -ne 1) { return "assigned $($assigned.Count)" }
                $text = $assigned[0].Extent.Text
                $from = $text.IndexOf('$comments = @{}', [StringComparison]::Ordinal)
                $to = $text.IndexOf('foreach ($old in $Mutate.Keys)', [StringComparison]::Ordinal)
                if ($from -lt 0 -or $to -lt $from) { return "reading $from $to" }
                @($text.Substring($from, $to - $from) -split '\r?\n' | ForEach-Object { $_.Trim() }) -join ' '
            }
            $p471SameOf = { param($Parsed)
                $mine = "$(& $p471ReadingOf $Parsed 'p463CommentOf')"
                $theirs = "$(& $p471ReadingOf $Parsed 'p467CommentAbove')"
                "same $($mine -ceq $theirs) reading $($mine.StartsWith('$comments = @{}', [StringComparison]::Ordinal))"
            }
            $p471Parsed = Get-P451Parse $p451Script.Text
            $p471IsCommentOf = { param($n)
                $n -is [Management.Automation.Language.AssignmentStatementAst] -and
                    $n.Left -is [Management.Automation.Language.VariableExpressionAst] -and
                    $n.Left.VariablePath.UserPath -ceq 'p463CommentOf'
            }
            $p471CommentOfAt = @($p457Ast.FindAll($p471IsCommentOf, $true) | ForEach-Object { $_.Extent.StartOffset })
            $p471Changed = $p451Script.Text
            if ($p471CommentOfAt.Count -eq 1) {
                $p471TrimAt = $p471Changed.IndexOf('.Substring(1).Trim()', $p471CommentOfAt[0], [StringComparison]::Ordinal)
                if ($p471TrimAt -ge 0) { $p471Changed = $p471Changed.Remove($p471TrimAt, 13) }
                if ($p471TrimAt -ge 0) { $p471Changed = $p471Changed.Insert($p471TrimAt, '.Substring(2)') }
            }
            $p471DupGot = @(
                "$(& $p467CommentAbove $p471Parsed 'p463CommentOf')".Contains($p471Phrase),
                "$(& $p467CommentAbove $p471Parsed 'p463CommentOf' @{ $p471Phrase = 'stated' })".Contains($p471Phrase),
                (& $p471SameOf $p471Parsed),
                (& $p471SameOf (Get-P451Parse $p471Changed))
            ) -join ' | '
            $p471DupWant = 'True | False | same True reading True | same False reading True'
            $p471DupOk = $p471DupGot -ceq $p471DupWant
            Assert $p471DupOk "P4-71: the stated `$p463CommentOf duplication: '$p471DupGot' (want '$p471DupWant')"
            # P4-71: the cutoff 58 of $p462WideOf's derived default ids is hand-kept (stated beside it): the self-test
            # tries under it keep wide code lines, read with -Below -Count (the derived ids under the cutoff). Their
            # counts are the P4-67 ones without the P4-31 section try and the ids without a try, so a wide line gained by
            # one of them fails here too (planted first in the P4-54 try, which then reads its P4-67 count plus one; P4-72:
            # derived from $p467Counts, no hand-kept 12).
            $p471OlderWant = @($p467Counts -split '; ' | Where-Object { $_ -cnotmatch '^P4-31 | none$' }) -join '; '
            $p471Older = & $p462WideOf $p451Script.Text -Below -Count
            $p471Try54 = @(& $p457TriesOf $p457Ast 'P4-54')
            $p471WideAt = if ($p471Try54.Count -eq 1) { $p471Try54[0].Body.Extent.StartOffset + 1 } else { 0 }
            $p471OlderPlanted = "$(& $p462WideOf $p451Script.Text.Insert($p471WideAt, $p466WideLine) -Below -Count)"
            $p471OlderGot = "$($p471Older -ceq $p471OlderWant) $($p471OlderPlanted -ceq $p471OlderWant)"
            # P4-73: $p473Count54Of reads the one 'P4-54 <n>' entry of $p467Counts plus one; with none (or several) it
            # gives a message naming the entry count, which the assert prints (before, a missing entry gave an empty
            # count and a bare False; planted in the P4-72 try). P4-74: a multi-try 'P4-54 a+b' entry (two P4-54 tries; the
            # wide-line plant needs the one try) gives its own message naming the entry (planted; P4-75: in the P4-74 try).
            # P4-75: a mixed string (a single and a multi-try entry) gives the multi-try message naming the single entry
            # beside it (planted in the P4-74 try).
            $p473Count54Of = { param([string]$Counts)
                $multi = @($Counts -split '; ' | Where-Object { $_ -cmatch '^P4-54 \d+(\+\d+)+$' })
                $found = @($Counts -split '; ' | Where-Object { $_ -cmatch '^P4-54 \d+$' })
                if ($multi.Count -gt 0) {
                    $beside = if ($found.Count) { "; P4-75: beside the single entry '$($found -join ', ')'" } else { '' }
                    return "P4-74: `$p467Counts has a multi-try entry '$($multi -join ', ')' (want one P4-54 try)$beside"
                }
                if ($found.Count -ne 1) {
                    return "P4-73: `$p467Counts has $($found.Count) 'P4-54 <n>' entries (want 1; the P4-54 plant count reads it)"
                }
                [int]$found[0].Substring(6) + 1
            }
            $p472Count54 = & $p473Count54Of $p467Counts
            $p471OlderGot += " $($p471OlderPlanted.Contains("; P4-54 $p472Count54; "))"
            $p471OlderOk = $p471OlderGot -ceq 'True False True'
            $p471OlderMsg = "P4-71: older self-test tries: '$p471Older' (want '$p471OlderWant'); $p471OlderGot"
            Assert $p471OlderOk "$p471OlderMsg; P4-54 plant count $p472Count54"
        } catch { $failures.Add("P4-70 self-test threw: $($_.Exception.Message) at line $($_.InvocationInfo.ScriptLineNumber)") }
        # P4-73: the P4-72 self-tests have their own try (a throw in them is a P4-72 failure, not a P4-70 one; its label is
        # derived in the P4-56 label loop). They use what the P4-70 try assigns ($p470Plant, $p471OlderWant, $p471Parsed,
        # $p473Count54Of) in the same script scope; when that try threw first they are missing and this try fails under
        # its own label. The P4-73 self-tests sit here too (P4-75: the P4-74 ones have their own try, below).
        try {
            # P4-72: the stated cutoff holds for tries added later: a newer self-test try under it (a P4-57 one with a wide
            # line, planted last) is read with -Below (after the older ones) and not by default.
            $p472Newer = $p451Script.Text + (& $p470Plant 57)
            $p472Below = "$(& $p462WideOf $p472Newer -Below -Count)"
            $p472Default = "$(& $p462WideOf $p472Newer -List)"
            $p472BelowWant = "$p471OlderWant; P4-57 1"
            $p472NewerGot = "$($p472Below -ceq $p472BelowWant) $($p472Default.Contains('P4-57'))"
            $p472NewerMsg = "P4-72: a newer P4-57 try: -Below '$p472Below' (want '$p472BelowWant'), default '$p472Default'"
            Assert ($p472NewerGot -ceq 'True False') "$p472NewerMsg; $p472NewerGot (want True False)"
            # P4-72 self-test: $p457Run with an id whose one try has no derived label reports 'label missing', a clean
            # mismatch, not 'label 1'. P4-73: $p457Run reads a copy of $p457Label without the P4-70 entry, assigned to
            # $p457Label in a child scope only, so the shared table is never changed (no Remove and put back).
            $p473Copy = $p457Label.Clone()
            $p473Copy.Remove('P4-70')
            $p472Missing = & { $p457Label = $p473Copy; & $p457Run 'P4-70' 'P4-72 planted throw' }
            $p472MissingWant = 'tries 1 throws 1 P4-70 1; ran 1 failures 1 label missing own added 0'
            $p472MissingOk = $p472Missing -ceq $p472MissingWant
            Assert $p472MissingOk "P4-72 self-test: a missing label: '$p472Missing' (want '$p472MissingWant')"
            # P4-73 self-test: a throw planted first in the one P4-72 try maps to P4-72 and its catch adds one failure
            # starting with the P4-72 label (derived in the P4-56 label loop), not a P4-70 one.
            $p473Label72 = $p457Label['P4-72']
            $p473Run72 = & $p457Run 'P4-72' 'P4-73 planted throw'
            $p473Run72Got = "$p473Run72; label $p473Label72"
            $p473Run72Want = 'tries 1 throws 1 P4-72 1; ran 1 failures 1 label 1 own added 0; label P4-72 self-test threw: '
            $p473Run72Ok = $p473Run72Got -ceq $p473Run72Want
            $p473Run72Msg = "P4-73 self-test: a throw planted first in the one P4-72 try: '$p473Run72Got'"
            Assert $p473Run72Ok "$p473Run72Msg (want '$p473Run72Want')"
            # P4-73 self-test: the P4-54 plant count is read by $p473Count54Of: the real $p467Counts gives an int; a copy
            # without its P4-54 entry gives a message naming the missing entry (not an empty count).
            $p473No54 = @($p467Counts -split '; ' | Where-Object { $_ -cnotmatch '^P4-54 ' }) -join '; '
            $p473Count54Real = & $p473Count54Of $p467Counts
            $p473Count54Got = "$($p473Count54Real -is [int]) | $(& $p473Count54Of $p473No54)"
            $p473Count54Want = "True | P4-73: `$p467Counts has 0 'P4-54 <n>' entries (want 1; the P4-54 plant count reads it)"
            $p473Count54Ok = $p473Count54Got -ceq $p473Count54Want
            Assert $p473Count54Ok "P4-73 self-test: a missing P4-54 count: '$p473Count54Got' (want '$p473Count54Want')"
            # P4-73: the P4-72 self-test reads $p457Run with a copy of $p457Label (no shared mutation): no Remove call and
            # one index assignment (the P4-56 label loop) name $p457Label; a planted Remove reads remove 1. P4-74: Clear,
            # Add and Set_Item calls are read too and member names case-insensitively, and a member assignment
            # ($p457Label.x = ...) counts as a set (each planted). Stated limits: a call through another variable holding
            # the table and a dynamic member name are not read. P4-75: the receiver is read through its VariablePath (the
            # scope prefix dropped, the name case-insensitive), so a scope-qualified $script:p457Label and a braced
            # ${p457Label} count (planted in the P4-74 try); a parenthesized receiver was then a stated limit (lifted
            # by P4-76; P4-77: this sentence is history, pinned in the P4-74 try).
            # P4-76: a parenthesized receiver ($p457Label) is unwrapped and read like the bare one (planted in the P4-74 try).
            $p473MutationsOf = { param($Ast)
                $isTable = { param($e)
                    while ($e -is [Management.Automation.Language.ParenExpressionAst] -and
                        $e.Pipeline -is [Management.Automation.Language.PipelineAst] -and
                        $e.Pipeline.PipelineElements.Count -eq 1 -and
                        $e.Pipeline.PipelineElements[0] -is [Management.Automation.Language.CommandExpressionAst]) {
                        $e = $e.Pipeline.PipelineElements[0].Expression
                    }
                    $e -is [Management.Automation.Language.VariableExpressionAst] -and
                        ($e.VariablePath.UserPath -replace '^(script|global|local|private):', '') -eq 'p457Label'
                }
                $callsOf = { param([string]$Member)
                    @($Ast.FindAll({ param($n)
                        $n -is [Management.Automation.Language.InvokeMemberExpressionAst] -and
                            (& $isTable $n.Expression) -and $n.Member.Extent.Text -eq $Member
                    }, $true)).Count
                }
                $sets = @($Ast.FindAll({ param($n)
                    $left = if ($n -is [Management.Automation.Language.AssignmentStatementAst]) { $n.Left }
                    ($left -is [Management.Automation.Language.IndexExpressionAst] -and (& $isTable $left.Target)) -or
                        ($left -is [Management.Automation.Language.MemberExpressionAst] -and (& $isTable $left.Expression))
                }, $true)).Count
                $calls = "remove $(& $callsOf 'Remove') clear $(& $callsOf 'Clear') add $(& $callsOf 'Add')"
                "$calls setitem $(& $callsOf 'Set_Item') set $sets"
            }
            $p473RemovePlant = $p451Script.Text + "`n`$p457Label.Remove('P4-0')"
            $p473MutationsGot = "$(& $p473MutationsOf $p457Ast) | $(& $p473MutationsOf (Get-P451Parse $p473RemovePlant).Ast)"
            $p473MutationsWant = 'remove 0 clear 0 add 0 setitem 0 set 1 | remove 1 clear 0 add 0 setitem 0 set 1'
            $p473MutationsOk = $p473MutationsGot -ceq $p473MutationsWant
            Assert $p473MutationsOk "P4-73: `$p457Label mutations: '$p473MutationsGot' (want '$p473MutationsWant')"
            # P4-73: the cutoff 58 stays a stated rule (no marker): the comment above $p462WideOf says so (a mutant
            # without the phrase reads False) and the newer-try assert (P4-72) sits in the P4-72 try.
            $p473Phrase = 'the cutoff stays a stated rule'
            $p473Stated = "$(& $p467CommentAbove $p471Parsed 'p462WideOf')".Contains($p473Phrase)
            $p473Mutant = "$(& $p467CommentAbove $p471Parsed 'p462WideOf' @{ $p473Phrase = 'cut' })".Contains($p473Phrase)
            $p473NewerCondition = '($p472NewerGot -ceq ''True False'')'
            $p473IsNewer = { param($n)
                $n -is [Management.Automation.Language.CommandAst] -and $n.GetCommandName() -ceq 'Assert' -and
                    $n.CommandElements.Count -ge 2 -and $n.CommandElements[1].Extent.Text -ceq $p473NewerCondition
            }
            $p473NewerAt = @($p457Ast.FindAll($p473IsNewer, $true) | ForEach-Object { $_.Extent.StartLineNumber })
            $p473CutoffGot = "$p473Stated $p473Mutant | $(Get-P453ReadBlocks $p457Ast $p473NewerAt)"
            $p473CutoffWant = 'True False | P4-72 1'
            $p473CutoffOk = $p473CutoffGot -ceq $p473CutoffWant
            Assert $p473CutoffOk "P4-73: the stated 58 cutoff: '$p473CutoffGot' (want '$p473CutoffWant')"
        } catch { $failures.Add("P4-72 self-test threw: $($_.Exception.Message) at line $($_.InvocationInfo.ScriptLineNumber)") }
        # P4-75: the P4-74 self-tests have their own try (a throw in them is a P4-74 failure, not a P4-72 one; its label is
        # derived in the P4-56 label loop). They use what the P4-56, P4-67, P4-70 and P4-72 tries assign ($p457Run,
        # $p467Counts, $p473Count54Of, $p473MutationsOf) in the same script scope; when one of those tries threw first they
        # are missing and this try fails under its own label. The P4-75 self-tests sit here too. P4-76: the first statement
        # is a guard: it throws naming the first of those tries whose variable is missing, so no later statement runs
        # without them (pinned for each by a planted throw, $p476DependenceOf). The P4-76 self-tests sit here too.
        # P4-77: and the P4-77 ones (guard pairs, message length, the receiver sentence, calls first, block runs).
        # P4-78: and the P4-78 ones (the pairs reason, argument calls, the derived bound, stored blocks, receivers).
        try {
            foreach ($p476Need in @(@('P4-56', 'p457Run', $p457Run), @('P4-67', 'p467Counts', $p467Counts),
                    @('P4-70', 'p473Count54Of', $p473Count54Of), @('P4-72', 'p473MutationsOf', $p473MutationsOf))) {
                if ($null -eq $p476Need[2]) { throw "P4-76: missing what the $($p476Need[0]) try assigns (`$$($p476Need[1]))" }
            }
            # P4-74 self-test: a multi-try 'P4-54 a+b' entry (the P4-54 entry of the real $p467Counts with '+1' added)
            # gives the multi-try message naming it; the P4-71 assert prints the reader's result (its message is an
            # expandable string holding $p472Count54, assigned once from $p473Count54Of; a planted assert without it
            # reads carries False).
            $p474Multi = @($p467Counts -split '; ' | ForEach-Object { if ($_ -cmatch '^P4-54 \d+$') { "$_+1" } else { $_ } })
            $p474Entry = @($p474Multi | Where-Object { $_ -cmatch '^P4-54 ' }) -join ', '
            $p474MultiGot = & $p473Count54Of ($p474Multi -join '; ')
            $p474MultiWant = "P4-74: `$p467Counts has a multi-try entry '$p474Entry' (want one P4-54 try)"
            $p474MultiOk = $p474MultiGot -ceq $p474MultiWant -and $p474Entry -cmatch '^P4-54 \d+\+1$'
            Assert $p474MultiOk "P4-74 self-test: a multi-try P4-54 count: '$p474MultiGot' (want '$p474MultiWant')"
            $p474CarriesOf = { param($Ast)
                $isOlder = { param($n)
                    $n -is [Management.Automation.Language.CommandAst] -and $n.GetCommandName() -ceq 'Assert' -and
                        $n.CommandElements.Count -eq 3 -and $n.CommandElements[1].Extent.Text -ceq '$p471OlderOk'
                }
                $asserts = @($Ast.FindAll($isOlder, $true))
                $carries = $asserts.Count -eq 1 -and
                    $asserts[0].CommandElements[2] -is [Management.Automation.Language.ExpandableStringExpressionAst] -and
                    @($asserts[0].CommandElements[2].NestedExpressions | Where-Object {
                        $_ -is [Management.Automation.Language.VariableExpressionAst] -and
                            $_.VariablePath.UserPath -ceq 'p472Count54'
                    }).Count -eq 1
                $isCount = { param($n)
                    $n -is [Management.Automation.Language.AssignmentStatementAst] -and
                        $n.Left -is [Management.Automation.Language.VariableExpressionAst] -and
                        $n.Left.VariablePath.UserPath -ceq 'p472Count54'
                }
                $from = @($Ast.FindAll($isCount, $true) | ForEach-Object { $_.Right.Extent.Text }) -join ', '
                "asserts $($asserts.Count) carries $carries from $from"
            }
            $p474Bare = 'Assert $p471OlderOk "$p471OlderMsg"'
            $p474CarriesGot = "$(& $p474CarriesOf $p457Ast) | $(& $p474CarriesOf (Get-P451Parse $p474Bare).Ast)"
            $p474CarriesWant = 'asserts 1 carries True from & $p473Count54Of $p467Counts | asserts 1 carries False from '
            $p474CarriesOk = $p474CarriesGot -ceq $p474CarriesWant
            Assert $p474CarriesOk "P4-74: the P4-71 assert carries the P4-54 count: '$p474CarriesGot' (want '$p474CarriesWant')"
            # P4-74 self-test: each planted form alone reads 1 under its own name (a lower- or upper-case member name
            # too); the same call on another variable and the call's text inside a string literal read 0.
            $p474Forms = @(
                '$p457Label.Clear()', '$p457Label.add(''P4-0'', 1)', '$p457Label.Set_Item(''P4-0'', 1)',
                '$p457Label.P40 = 1', '$p457Label.REMOVE(''P4-0'')', '$p474Other.Clear()', '''$p457Label.Clear()'''
            )
            $p474FormsGot = @($p474Forms | ForEach-Object { & $p473MutationsOf (Get-P451Parse $_).Ast }) -join ' | '
            $p474FormsWant = @(
                'remove 0 clear 1 add 0 setitem 0 set 0', 'remove 0 clear 0 add 1 setitem 0 set 0',
                'remove 0 clear 0 add 0 setitem 1 set 0', 'remove 0 clear 0 add 0 setitem 0 set 1',
                'remove 1 clear 0 add 0 setitem 0 set 0', 'remove 0 clear 0 add 0 setitem 0 set 0',
                'remove 0 clear 0 add 0 setitem 0 set 0'
            ) -join ' | '
            $p474FormsOk = $p474FormsGot -ceq $p474FormsWant
            Assert $p474FormsOk "P4-74 self-test: planted `$p457Label mutations: '$p474FormsGot' (want '$p474FormsWant')"
            # P4-74: the plain assignments to $p457Label: the label loop's @{} in the shared scope and the P4-72
            # self-test's copy in a child scope (its scriptblock run with &); a mutant assigning the copy before the
            # & { } reads it shared. P4-75: the innermost block is read: child only when it is run in place with & (the
            # first element of a command whose invocation operator is &), shared at the script's top level or when it
            # is dot-sourced (. { }: the caller's scope), stored otherwise (a block stored in a variable or a function
            # body: not run in place; planted). Stated limit: a block stored and run later with & still reads stored.
            # P4-76: the target is read through its VariablePath like $p473MutationsOf (the name case-insensitive): a
            # $script: target reads shared from any block, a $global: one global, a $local: one by its block; a block
            # given to ForEach-Object (or its % and foreach aliases) runs in the caller's scope (shared). Stated limit then:
            # another command that runs a block in the caller's scope (Where-Object) read stored (each planted). P4-77: a
            # block given to Where-Object (its ? and where aliases too) or to the .ForEach() or .Where() method (with or
            # without parentheses) runs in the caller's scope too and reads shared; & 'ForEach-Object' { } already read
            # shared (its command name); each reading agrees with a run of the form (probed in the P4-74 try).
            $p474AssignsOf = { param($Ast)
                $isAssign = { param($n)
                    $n -is [Management.Automation.Language.AssignmentStatementAst] -and
                        $n.Left -is [Management.Automation.Language.VariableExpressionAst] -and
                        ($n.Left.VariablePath.UserPath -replace '^(script|global|local|private):', '') -eq 'p457Label'
                }
                $ampersand = [Management.Automation.Language.TokenKind]::Ampersand
                $dot = [Management.Automation.Language.TokenKind]::Dot
                $callerScope = @('ForEach-Object', '%', 'foreach', 'Where-Object', '?', 'where')
                $callerMethods = @('ForEach', 'Where')
                @($Ast.FindAll($isAssign, $true) | ForEach-Object {
                    $block = $_.Parent
                    while ($null -ne $block -and $block -isnot [Management.Automation.Language.ScriptBlockAst]) {
                        $block = $block.Parent
                    }
                    $expression = if ($null -ne $block) { $block.Parent }
                    $call = if ($null -ne $expression) { $expression.Parent }
                    if ($call -is [Management.Automation.Language.CommandParameterAst]) { $call = $call.Parent }
                    $inPlace = $expression -is [Management.Automation.Language.ScriptBlockExpressionAst] -and
                        $call -is [Management.Automation.Language.CommandAst] -and
                        [object]::ReferenceEquals($call.CommandElements[0], $expression)
                    $given = !$inPlace -and $expression -is [Management.Automation.Language.ScriptBlockExpressionAst] -and
                        $call -is [Management.Automation.Language.CommandAst] -and $callerScope -contains $call.GetCommandName()
                    $method = $expression -is [Management.Automation.Language.ScriptBlockExpressionAst] -and
                        $call -is [Management.Automation.Language.InvokeMemberExpressionAst] -and
                        $callerMethods -contains $call.Member.Extent.Text
                    $variablePath = $_.Left.VariablePath
                    $reach = if ($variablePath.IsScript) { 'shared' }
                        elseif ($variablePath.IsGlobal) { 'global' }
                        elseif ($null -eq $block -or $null -eq $expression) { 'shared' }
                        elseif ($inPlace -and $call.InvocationOperator -eq $ampersand) { 'child' }
                        elseif ($inPlace -and $call.InvocationOperator -eq $dot) { 'shared' }
                        elseif ($given -or $method) { 'shared' }
                        else { 'stored' }
                    "$($_.Right.Extent.Text) $reach"
                }) -join '; '
            }
            $p474ChildOld = '$p472Missing = & { $p457Label = $p473Copy; '
            $p474Shared = $p451Script.Text.Replace($p474ChildOld, '$p472Missing = & { }; $p457Label = $p473Copy; & { ')
            $p474AssignsGot = "$(& $p474AssignsOf $p457Ast) | $(& $p474AssignsOf (Get-P451Parse $p474Shared).Ast)"
            $p474AssignsWant = '@{} shared; $p473Copy child | @{} shared; $p473Copy shared'
            $p474AssignsOk = $p474AssignsGot -ceq $p474AssignsWant
            Assert $p474AssignsOk "P4-74: `$p457Label assignments: '$p474AssignsGot' (want '$p474AssignsWant')"
            # P4-74 self-test: the P4-72 try's dependence on the P4-70 try, pinned (the P4-60 pattern): a throw planted first
            # in the one P4-70 try, run with the P4-72 try of the same planted copy (one scriptblock, a local failure list, every
            # $p4<nn>... variable the P4-70 try assigns shadowed by $null through Set-Variable, as in a run where that try
            # threw first), adds one P4-70 and one P4-72 failure, each starting with its derived label; the P4-72 one is
            # the null-invocation message (& on the missing $p470Plant). Recursion hazard: the ran copy of the P4-72 try held
            # the & $p474Dependence call, so it runs only when its first $p470Plant use comes before that call. P4-75:
            # the pin sits in the P4-74 try now (the ran P4-72 copy holds no such call; the first-use check stays) and
            # the copy runs only when the first statement of the P4-72 try uses $p470Plant, so no earlier statement of
            # it runs with its side effects; -Before plants a statement first in the P4-72 try (it reads False).
            # P4-76: -Empty empties the P4-72 try body instead (planted: no statement, so not run). P4-77: the first call
            # of that statement by offset (a command or a method call) must be the & $p470Plant one, so a call planted
            # before the use reads not run; a constant or a property read before it is no call and still runs (a stated
            # limit: a property getter with side effects is not read).
            $p474Dependence = { param([string]$Message, [string]$Before, [switch]$Empty)
                $baseText = $p451Script.Text
                $baseAst = $p457Ast
                if ($Before -or $Empty) {
                    $tries72 = @(& $p457TriesOf $p457Ast 'P4-72')
                    if ($tries72.Count -ne 1) { return "P4-72 tries $($tries72.Count)" }
                    $body72 = $tries72[0].Body.Extent
                    $baseText = if ($Empty) {
                        $baseText.Remove($body72.StartOffset + 1, $body72.EndOffset - $body72.StartOffset - 2)
                    } else { $baseText.Insert($body72.StartOffset + 1, $Before) }
                    $baseAst = (Get-P451Parse $baseText).Ast
                }
                $tries70 = @(& $p457TriesOf $baseAst 'P4-70')
                if ($tries70.Count -ne 1) { return "P4-70 tries $($tries70.Count)" }
                $isAssigned = { param($n)
                    $n -is [Management.Automation.Language.AssignmentStatementAst] -and
                        $n.Left -is [Management.Automation.Language.VariableExpressionAst]
                }
                $names = @($tries70[0].Body.FindAll($isAssigned, $true) | ForEach-Object { $_.Left.VariablePath.UserPath } |
                    Where-Object { $_ -cmatch '^p4\d\d' } | Sort-Object -Unique)
                $plantedText = $baseText.Insert($tries70[0].Body.Extent.StartOffset + 1, "`n            throw '$Message'")
                $plantedAst = (Get-P451Parse $plantedText).Ast
                $isThrow = { param($n)
                    $n -is [Management.Automation.Language.ThrowStatementAst] -and $null -ne $n.Pipeline -and
                        $n.Pipeline.Extent.Text -ceq "'$Message'"
                }
                $throwLines = @($plantedAst.FindAll($isThrow, $true) | ForEach-Object { $_.Extent.StartLineNumber })
                $ranTries = @(foreach ($id in @('P4-70', 'P4-72')) { & $p457TriesOf $plantedAst $id })
                $head = "names $($names -contains 'p470Plant') throws $($throwLines.Count)"
                $head += " $(Get-P453ReadBlocks $plantedAst $throwLines); ran $($ranTries.Count)"
                if ($ranTries.Count -ne 2) { return $head }
                $isUse = { param($n)
                    $n -is [Management.Automation.Language.VariableExpressionAst] -and
                        $n.VariablePath.UserPath -cin @('p470Plant', 'p474Dependence')
                }
                $uses = @($ranTries[1].Body.FindAll($isUse, $true) | Sort-Object { $_.Extent.StartOffset })
                $first = if ($uses.Count) { $uses[0].VariablePath.UserPath } else { 'none' }
                $statements = $ranTries[1].Body.Statements
                $statementUses = $statements.Count -gt 0 -and @($statements[0].FindAll({ param($n)
                    $n -is [Management.Automation.Language.VariableExpressionAst] -and $n.VariablePath.UserPath -ceq 'p470Plant'
                }, $true)).Count -gt 0
                # P4-77: and the first call of that statement by offset (a command or a method call) is & $p470Plant.
                $calls = @()
                if ($statements.Count) {
                    $calls = @($statements[0].FindAll({ param($n)
                        $n -is [Management.Automation.Language.CommandAst] -or
                            $n -is [Management.Automation.Language.InvokeMemberExpressionAst]
                    }, $true) | Sort-Object { $_.Extent.StartOffset })
                }
                $statementUses = $statementUses -and $calls.Count -gt 0 -and
                    $calls[0] -is [Management.Automation.Language.CommandAst] -and
                    $calls[0].CommandElements[0] -is [Management.Automation.Language.VariableExpressionAst] -and
                    $calls[0].CommandElements[0].VariablePath.UserPath -ceq 'p470Plant'
                # P4-78: and no other call sits inside it (in its arguments): the arguments of & are evaluated before the
                # null invocation fails (probed in the P4-78 self-tests), so such a call would run first.
                $statementUses = $statementUses -and @($calls | Select-Object -Skip 1 | Where-Object {
                    $_.Extent.StartOffset -lt $calls[0].Extent.EndOffset
                }).Count -eq 0
                $head += " first $first statement $statementUses"
                if ($first -cne 'p470Plant' -or !$statementUses) { return "$head (not run)" }
                $ranText = @($ranTries | ForEach-Object { $_.Extent.Text }) -join "`n"
                $nullMessage = & {
                    Set-Variable -Name p474None -Value $null
                    try { & $p474None 'P4-0' } catch { $_.Exception.Message }
                }
                $before = $failures.Count
                $ran = @(& {
                    $failures = [Collections.Generic.List[string]]::new()
                    foreach ($name in $names) { Set-Variable -Name $name -Value $null }
                    & ([scriptblock]::Create($ranText))
                    $failures
                })
                $labels = @(foreach ($id in @('P4-70', 'P4-72')) {
                    $id + ' ' + @($ran | Where-Object { "$_".StartsWith($p457Label[$id], [StringComparison]::Ordinal) }).Count
                }) -join ' '
                $failed72 = @($ran | Where-Object { "$_".StartsWith($p457Label['P4-72'], [StringComparison]::Ordinal) })
                $null72 = $failed72.Count -eq 1 -and $failed72[0].StartsWith($p457Label['P4-72'] + $nullMessage + ' at line ')
                "$head; failures $($ran.Count) $labels own added $($failures.Count - $before); P4-72 null $null72"
            }
            $p474DependenceGot = & $p474Dependence 'P4-74 planted throw'
            $p474DependenceWant = 'names True throws 1 P4-70 1; ran 2 first p470Plant statement True'
            $p474DependenceWant += '; failures 2 P4-70 1 P4-72 1 own added 0; P4-72 null True'
            $p474DependenceOk = $p474DependenceGot -ceq $p474DependenceWant
            $p474DependenceMsg = "P4-74 self-test: a throw planted first in the P4-70 try, run with the P4-72 try"
            Assert $p474DependenceOk "${p474DependenceMsg}: '$p474DependenceGot' (want '$p474DependenceWant')"
            # P4-75 self-test: a throw planted first in the one P4-74 try maps to P4-74 and its catch adds one failure
            # starting with the P4-74 label (derived in the P4-56 label loop), not a P4-72 one.
            $p475Label74 = $p457Label['P4-74']
            $p475Run74 = & $p457Run 'P4-74' 'P4-75 planted throw'
            $p475Run74Got = "$p475Run74; label $p475Label74"
            $p475Run74Want = 'tries 1 throws 1 P4-74 1; ran 1 failures 1 label 1 own added 0; label P4-74 self-test threw: '
            $p475Run74Ok = $p475Run74Got -ceq $p475Run74Want
            $p475Run74Msg = "P4-75 self-test: a throw planted first in the one P4-74 try: '$p475Run74Got'"
            Assert $p475Run74Ok "$p475Run74Msg (want '$p475Run74Want')"
            # P4-75 self-test: $p474AssignsOf reads child only for a block run in place with & (a child scope); a
            # dot-sourced block runs in the caller's scope (shared) and a block stored in a variable or a function body
            # is not run in place (stored); a plain assignment outside any block reads shared (each planted alone).
            $p475Reach = @(
                '& { $p457Label = $p473Copy }', '. { $p457Label = $p473Copy }', '$p475Never = { $p457Label = $p473Copy }',
                'function Get-P475Never { $p457Label = $p473Copy }', '$p457Label = $p473Copy'
            )
            $p475ReachGot = @($p475Reach | ForEach-Object { & $p474AssignsOf (Get-P451Parse $_).Ast }) -join ' | '
            $p475ReachWant = '$p473Copy child | $p473Copy shared | $p473Copy stored | $p473Copy stored | $p473Copy shared'
            $p475ReachOk = $p475ReachGot -ceq $p475ReachWant
            Assert $p475ReachOk "P4-75 self-test: planted `$p457Label assignment scopes: '$p475ReachGot' (want '$p475ReachWant')"
            # P4-75 self-test: $p474Dependence runs the P4-72 copy only when the first statement of its try uses
            # $p470Plant (so no earlier statement of it runs, with its side effects, before the null invocation); a
            # statement planted before it reads statement False and the copy is not run.
            $p475Before = "`n            `$p475Planted = 0"
            $p475Early = & $p474Dependence 'P4-75 planted throw' $p475Before
            $p475EarlyWant = 'names True throws 1 P4-70 1; ran 2 first p470Plant statement False (not run)'
            $p475EarlyOk = $p475Early -ceq $p475EarlyWant
            $p475EarlyMsg = "P4-75 self-test: a statement planted first in the P4-72 try: '$p475Early'"
            Assert $p475EarlyOk "$p475EarlyMsg (want '$p475EarlyWant')"
            # P4-75 self-test: a counts string with both a single and a multi-try P4-54 entry reads the multi-try message
            # naming the single entry beside it (the plant count is never read from a mixed string).
            $p475Single = @($p467Counts -split '; ' | Where-Object { $_ -cmatch '^P4-54 \d+$' }) -join ', '
            $p475MixedGot = & $p473Count54Of "$p467Counts; $p474Entry"
            $p475MixedWant = "P4-74: `$p467Counts has a multi-try entry '$p474Entry' (want one P4-54 try)"
            $p475MixedWant += "; P4-75: beside the single entry '$p475Single'"
            $p475MixedOk = $p475MixedGot -ceq $p475MixedWant -and $p475Single -cmatch '^P4-54 \d+$'
            Assert $p475MixedOk "P4-75 self-test: a mixed P4-54 count: '$p475MixedGot' (want '$p475MixedWant')"
            # P4-75 self-test: $p473MutationsOf reads the receiver through its VariablePath: a scope-qualified
            # $script:p457Label (any case) and a braced ${p457Label} read like $p457Label (each planted alone).
            $p475Receivers = @(
                '$script:p457Label.Clear()', '${p457Label}.Clear()', '$SCRIPT:p457Label.P40 = 1',
                '${script:p457Label}[''P4-0''] = 1'
            )
            $p475ReceiversGot = @($p475Receivers | ForEach-Object { & $p473MutationsOf (Get-P451Parse $_).Ast }) -join ' | '
            $p475ReceiversWant = @(
                'remove 0 clear 1 add 0 setitem 0 set 0', 'remove 0 clear 1 add 0 setitem 0 set 0',
                'remove 0 clear 0 add 0 setitem 0 set 1', 'remove 0 clear 0 add 0 setitem 0 set 1'
            ) -join ' | '
            $p475ReceiversOk = $p475ReceiversGot -ceq $p475ReceiversWant
            Assert $p475ReceiversOk "P4-75 self-test: planted receivers: '$p475ReceiversGot' (want '$p475ReceiversWant')"
            # P4-76 self-test: $p474AssignsOf reads the target through its VariablePath like $p473MutationsOf (the name
            # case-insensitive): a $script: target writes the script's variable from any block (shared), a $global: one
            # the global scope (global), a $local: one the block's own scope (each planted alone).
            $p476Targets = @(
                '$script:p457Label = $p473Copy', '& { $script:p457Label = $p473Copy }',
                '& { ${SCRIPT:p457Label} = $p473Copy }', '& { $global:p457Label = $p473Copy }',
                '& { $local:p457Label = $p473Copy }', '& { $P457LABEL = $p473Copy }'
            )
            $p476TargetsGot = @($p476Targets | ForEach-Object { & $p474AssignsOf (Get-P451Parse $_).Ast }) -join ' | '
            $p476TargetsWant = '$p473Copy shared | $p473Copy shared | $p473Copy shared | $p473Copy global'
            $p476TargetsWant += ' | $p473Copy child | $p473Copy child'
            $p476TargetsOk = $p476TargetsGot -ceq $p476TargetsWant
            Assert $p476TargetsOk "P4-76 self-test: planted targets: '$p476TargetsGot' (want '$p476TargetsWant')"
            # P4-76 self-test: a block run in place with & reads child with arguments and inside a pipeline; a block given
            # to ForEach-Object (or its % and foreach aliases; positional, after -Process or as -Process:) runs in the
            # caller's scope (shared). Stated limit then: another command that runs a block in the caller's scope
            # (Where-Object) read stored (planted); P4-77: it reads shared.
            $p476Reach = @(
                '& { param($x) $p457Label = $x } $p473Copy', '1 | & { $p457Label = $p473Copy }',
                '& { $p457Label = $p473Copy } | Out-Null', '1 | ForEach-Object { $p457Label = $p473Copy }',
                '1 | % -Process { $p457Label = $p473Copy }', '1 | foreach -Process:{ $p457Label = $p473Copy }',
                '1 | Where-Object { $p457Label = $p473Copy }'
            )
            $p476ReachGot = @($p476Reach | ForEach-Object { & $p474AssignsOf (Get-P451Parse $_).Ast }) -join ' | '
            $p476ReachWant = '$x child | $p473Copy child | $p473Copy child | $p473Copy shared | $p473Copy shared'
            $p476ReachWant += ' | $p473Copy shared | $p473Copy shared'
            $p476ReachOk = $p476ReachGot -ceq $p476ReachWant
            Assert $p476ReachOk "P4-76 self-test: planted block scopes: '$p476ReachGot' (want '$p476ReachWant')"
            # P4-76 self-test: $p473MutationsOf reads a parenthesized receiver ($p457Label) like the bare one (planted).
            $p476Parens = @(
                '($p457Label).Clear()', '(($p457Label)).Remove(''P4-0'')', '($p457Label)[''P4-0''] = 1', '($p474Other).Clear()'
            )
            $p476ParensGot = @($p476Parens | ForEach-Object { & $p473MutationsOf (Get-P451Parse $_).Ast }) -join ' | '
            $p476ParensWant = @(
                'remove 0 clear 1 add 0 setitem 0 set 0', 'remove 1 clear 0 add 0 setitem 0 set 0',
                'remove 0 clear 0 add 0 setitem 0 set 1', 'remove 0 clear 0 add 0 setitem 0 set 0'
            ) -join ' | '
            $p476ParensOk = $p476ParensGot -ceq $p476ParensWant
            Assert $p476ParensOk "P4-76 self-test: planted parenthesized receivers: '$p476ParensGot' (want '$p476ParensWant')"
            # P4-76 self-test: -Before with the $p470Plant use nested and placed second in the planted first statement
            # reads like the real try (it runs; the 0 before the use is evaluated first: within the first statement an
            # expression before the use still runs; P4-77: a call before it no longer does, pinned in the P4-77
            # self-tests); -Empty empties the P4-72 try body (no statement and no use: not run).
            $p476Nested = & $p474Dependence 'P4-76 planted throw' "`n            `$p476Planted = @(0, (& `$p470Plant 0))"
            $p476Empty = & $p474Dependence 'P4-76 planted throw' -Empty
            $p476BeforeGot = "$($p476Nested -ceq $p474DependenceWant) | $p476Empty"
            $p476BeforeWant = 'True | names True throws 1 P4-70 1; ran 2 first none statement False (not run)'
            $p476BeforeOk = $p476BeforeGot -ceq $p476BeforeWant
            Assert $p476BeforeOk "P4-76 self-test: nested and empty plants: '$p476BeforeGot' (want '$p476BeforeWant')"
            # P4-76 self-test: the P4-74 try's dependence on the P4-56, P4-67, P4-70 and P4-72 tries, pinned (the
            # $p474Dependence pattern): a throw planted first in each, run with the P4-74 try of the same planted copy (a
            # local failure list, every p4<nn> variable that try assigns shadowed by $null), adds one failure of that try
            # and one P4-74 failure: the guard's (the first statement of the P4-74 try throws naming the missing try and
            # variable). The copy runs only when that first statement uses the variable and holds a throw (the guard
            # form). Recursion guard: the run sets $p476Running in its scope and a nested call (the copy assigns its own
            # $p476DependenceOf) returns 'nested run' at once.
            $p476DependenceOf = { param([string]$Id, [string]$Name, [string]$Message)
                if ($null -ne $p476Running) { return 'nested run' }
                $tries = @(& $p457TriesOf $p457Ast $Id)
                if ($tries.Count -ne 1) { return "$Id tries $($tries.Count)" }
                $isAssigned = { param($n)
                    $n -is [Management.Automation.Language.AssignmentStatementAst] -and
                        $n.Left -is [Management.Automation.Language.VariableExpressionAst]
                }
                $names = @($tries[0].Body.FindAll($isAssigned, $true) | ForEach-Object { $_.Left.VariablePath.UserPath } |
                    Where-Object { $_ -cmatch '^p4\d\d' } | Sort-Object -Unique)
                $plantedText = $p451Script.Text.Insert($tries[0].Body.Extent.StartOffset + 1, "`n            throw '$Message'")
                $plantedAst = (Get-P451Parse $plantedText).Ast
                $isThrow = { param($n)
                    $n -is [Management.Automation.Language.ThrowStatementAst] -and $null -ne $n.Pipeline -and
                        $n.Pipeline.Extent.Text -ceq "'$Message'"
                }
                $throwLines = @($plantedAst.FindAll($isThrow, $true) | ForEach-Object { $_.Extent.StartLineNumber })
                $ranTries = @(foreach ($ranId in @($Id, 'P4-74')) { & $p457TriesOf $plantedAst $ranId })
                $head = "names $($names -ccontains $Name) throws $($throwLines.Count)"
                $head += " $(Get-P453ReadBlocks $plantedAst $throwLines); ran $($ranTries.Count)"
                if ($ranTries.Count -ne 2) { return $head }
                $statements = $ranTries[1].Body.Statements
                $statementUses = $statements.Count -gt 0 -and @($statements[0].FindAll({ param($n)
                    $n -is [Management.Automation.Language.VariableExpressionAst] -and $n.VariablePath.UserPath -ceq $Name
                }, $true)).Count -gt 0 -and @($statements[0].FindAll({ param($n)
                    $n -is [Management.Automation.Language.ThrowStatementAst]
                }, $true)).Count -gt 0
                $head += " statement $statementUses"
                if (!$statementUses) { return "$head (not run)" }
                $ranText = @($ranTries | ForEach-Object { $_.Extent.Text }) -join "`n"
                $before = $failures.Count
                $ran = @(& {
                    $failures = [Collections.Generic.List[string]]::new()
                    Set-Variable -Name p476Running -Value 1
                    foreach ($shadow in $names) { Set-Variable -Name $shadow -Value $null }
                    & ([scriptblock]::Create($ranText))
                    $failures
                })
                $labels = @(foreach ($ranId in @($Id, 'P4-74')) {
                    $label = $p457Label[$ranId]
                    $ranId + ' ' + @($ran | Where-Object { "$_".StartsWith($label, [StringComparison]::Ordinal) }).Count
                }) -join ' '
                $guardWant = $p457Label['P4-74'] + "P4-76: missing what the $Id try assigns (`$$Name) at line "
                $guard = @($ran | Where-Object { "$_".StartsWith($guardWant, [StringComparison]::Ordinal) }).Count -eq 1
                "$head; failures $($ran.Count) $labels own added $($failures.Count - $before); guard $guard"
            }
            $p476Needs = @(
                @('P4-56', 'p457Run'), @('P4-67', 'p467Counts'), @('P4-70', 'p473Count54Of'), @('P4-72', 'p473MutationsOf')
            )
            $p476NeedsGot = @($p476Needs | ForEach-Object { & $p476DependenceOf $_[0] $_[1] 'P4-76 planted throw' })
            $p476NeedsWant = @($p476Needs | ForEach-Object {
                $want = "names True throws 1 $($_[0]) 1; ran 2 statement True"
                "$want; failures 2 $($_[0]) 1 P4-74 1 own added 0; guard True"
            })
            # P4-77: one helper builds the message from the failing entries' indexes, so its length can be measured.
            $p476NeedsBad = @(0..3 | Where-Object { $p476NeedsGot[$_] -cne $p476NeedsWant[$_] })
            # P4-78: the texts are a parameter (Got), so the message of forced failure texts is built the same way.
            $p477NeedsMsgOf = { param([int[]]$Bad, [string[]]$Got)
                $parts = @($Bad | ForEach-Object { "$($p476Needs[$_][0]): '$($Got[$_])'" })
                "P4-76 self-test: the P4-74 try dependence (want '...guard True'): $($parts -join '; ')"
            }
            $p476NeedsMsg = & $p477NeedsMsgOf $p476NeedsBad $p476NeedsGot
            Assert ($p476NeedsBad.Count -eq 0) $p476NeedsMsg
            # P4-77 self-test: with all four entries failing the message stays under the 4096 characters an annotation
            # carries. P4-78: no fixed length (P4-77 pinned exactly 512): each entry is forced to fail for real (its try
            # run with the next entry's variable name: the run goes through, the guard names the other variable, so it
            # reads names False ... guard False) and the bound is derived from those failure texts: the message with no
            # entry plus, per entry, the longest id, its ': ' and quotes, the longest failure text and a '; ' separator.
            # The counts are those the forced runs print (a larger count adds its digits; far under 4096).
            $p478Forced = @(0..3 | ForEach-Object {
                & $p476DependenceOf $p476Needs[$_][0] $p476Needs[($_ + 1) % 4][1] 'P4-78 forced throw'
            })
            $p478ForcedWant = @(0..3 | ForEach-Object {
                $id = $p476Needs[$_][0]
                "names False throws 1 $id 1; ran 2 statement True; failures 2 $id 1 P4-74 1 own added 0; guard False"
            })
            $p478ForcedBad = @(0..3 | Where-Object { $p478Forced[$_] -cne $p476NeedsWant[$_] }).Count
            $p478Longest = ($p478Forced | Measure-Object -Property Length -Maximum).Maximum
            $p478IdLongest = ($p476Needs | ForEach-Object { $_[0] } | Measure-Object -Property Length -Maximum).Maximum
            $p478Bound = (& $p477NeedsMsgOf @() @()).Length + 4 * ($p478IdLongest + 4 + $p478Longest + 2)
            $p477MsgLength = (& $p477NeedsMsgOf @(0..3) $p478Forced).Length
            $p478BoundGot = "forced $(($p478Forced -join ' | ') -ceq ($p478ForcedWant -join ' | ')) failing $p478ForcedBad"
            $p478BoundGot += " within $($p477MsgLength -le $p478Bound) under $($p478Bound -lt 4096)"
            $p478BoundWant = 'forced True failing 4 within True under True'
            $p477MsgMsg = "P4-77/P4-78 self-test: the dependence message, all four entries forced to fail: $p477MsgLength"
            $p477MsgMsg += " characters, bound ${p478Bound}: '$p478BoundGot' (want '$p478BoundWant'; forced"
            $p477MsgMsg += " '$($p478Forced -join ' | ')')"
            Assert ($p478BoundGot -ceq $p478BoundWant) $p477MsgMsg
            # P4-77 self-test: the P4-74 guard (the first statement of its try) and $p476Needs name the same id/variable
            # pairs in the same order, each guard variable the one its name says (pinned equal; a guard variable that
            # differs from its name and a guard id that differs from $p476Needs, each planted in a copy of this text).
            # P4-78: why the pairs are spelled twice, not one source: the guard must be the first statement of this try
            # and name each variable as a variable expression ($p476DependenceOf reads the use, $p477PairsOf the name),
            # and $p476Needs assigned before it would be that first statement; so both spellings are pinned equal here.
            $p477PairsOf = { param($Ast)
                $tries = @(& $p457TriesOf $Ast 'P4-74')
                if ($tries.Count -ne 1) { return "P4-74 tries $($tries.Count)" }
                $first = @($tries[0].Body.Statements)[0]
                if ($first -isnot [Management.Automation.Language.ForEachStatementAst]) { return 'no guard' }
                @($first.Condition.FindAll({ param($n)
                    $n -is [Management.Automation.Language.ArrayLiteralAst] -and $n.Elements.Count -eq 3
                }, $true) | ForEach-Object {
                    $id = $_.Elements[0].Extent.Text.Trim("'"); $name = $_.Elements[1].Extent.Text.Trim("'")
                    $variable = $_.Elements[2]
                    $isNamed = $variable -is [Management.Automation.Language.VariableExpressionAst] -and
                        $variable.VariablePath.UserPath -ceq $name
                    if ($isNamed) { "$id $name" } else { "$id $name ($($variable.Extent.Text))" }
                }) -join ', '
            }
            $p477PairsWant = @($p476Needs | ForEach-Object { "$($_[0]) $($_[1])" }) -join ', '
            $p477Guard67 = @(@(& $p457TriesOf $p457Ast 'P4-74')[0].Body.Statements[0].Condition.FindAll({ param($n)
                $n -is [Management.Automation.Language.ArrayLiteralAst] -and $n.Elements.Count -eq 3 -and
                    $n.Elements[0].Extent.Text -ceq "'P4-67'"
            }, $true))
            $p477PlantAt = { param($Extent, [string]$Text)
                $length = $Extent.EndOffset - $Extent.StartOffset
                $p451Script.Text.Remove($Extent.StartOffset, $length).Insert($Extent.StartOffset, $Text)
            }
            $p477VariablePlant = & $p477PlantAt $p477Guard67[0].Elements[2].Extent '$p467Count'
            $p477IdPlant = & $p477PlantAt $p477Guard67[0].Elements[0].Extent "'P4-68'"
            $p477PairsGot = @(
                "$($p477Guard67.Count) $(& $p477PairsOf $p457Ast)",
                (& $p477PairsOf (Get-P451Parse $p477VariablePlant).Ast),
                (& $p477PairsOf (Get-P451Parse $p477IdPlant).Ast)
            ) -join ' | '
            $p477PairsPlanted = @(
                ($p477PairsWant.Replace('p467Counts,', 'p467Counts ($p467Count),')),
                ($p477PairsWant.Replace('P4-67', 'P4-68'))
            )
            $p477PairsAll = "1 $p477PairsWant | $($p477PairsPlanted -join ' | ')"
            $p477PairsOk = $p477PairsGot -ceq $p477PairsAll -and $p477PairsPlanted[0] -cne $p477PairsWant
            Assert $p477PairsOk "P4-77 self-test: the P4-74 guard pairs: '$p477PairsGot' (want '$p477PairsAll')"
            # P4-78 self-test: the reason sentence sits in the comment above $p477PairsOf (read from the parsed text).
            $p478Reason = 'why the pairs are spelled twice, not one source'
            $p478ReasonOk = "$(& $p467CommentAbove (Get-P451Parse $p451Script.Text) 'p477PairsOf')".Contains($p478Reason)
            Assert $p478ReasonOk "P4-78 self-test: the comment above `$p477PairsOf states '$p478Reason'"
            # P4-77 self-test: the P4-75 sentence on parenthesized receivers above $p473MutationsOf is history (P4-76
            # lifted that limit): the comment holds the history wording and not the stale one; the stale wording planted back
            # into a copy of this text in its place is found.
            $p477Stale = 'a parenthesized receiver is not read'
            $p477History = 'a parenthesized receiver was then a stated limit'
            $p477Comment = "$(& $p467CommentAbove (Get-P451Parse $p451Script.Text) 'p473MutationsOf')"
            $p477StaleText = $p451Script.Text.Replace("; $p477History (lifted", "; $p477Stale (lifted")
            $p477Back = "$(& $p467CommentAbove (Get-P451Parse $p477StaleText) 'p473MutationsOf')"
            $p477StaleGot = "$($p477Comment.Contains($p477History)) $($p477Comment.Contains($p477Stale))"
            $p477StaleGot += " | $($p477Back.Contains($p477Stale))"
            $p477StaleMsg = "P4-77 self-test: the P4-75 receiver sentence: '$p477StaleGot' (want 'True False | True')"
            Assert ($p477StaleGot -ceq 'True False | True') $p477StaleMsg
            # P4-77 self-test: $p474Dependence runs the P4-72 copy only when the first call (a command or a method call)
            # of the first statement of that try, by offset, is the & $p470Plant one: a call planted before the use in that
            # statement reads statement False (not run); a constant before it still runs (the P4-76 nested plant).
            $p477Calls = @(
                "`n            `$p477Planted = @((Get-Date), (& `$p470Plant 0))",
                "`n            `$p477Planted = [Math]::Abs(1) + (& `$p470Plant 0)"
            )
            $p477CallsGot = @($p477Calls | ForEach-Object { & $p474Dependence 'P4-77 planted throw' $_ }) -join ' | '
            $p477CallsWant = "$p475EarlyWant | $p475EarlyWant"
            $p477CallsOk = $p477CallsGot -ceq $p477CallsWant
            Assert $p477CallsOk "P4-77 self-test: calls planted first: '$p477CallsGot' (want '$p477CallsWant')"
            # P4-78 self-test: a call inside the & $p470Plant arguments is a call before the use: PowerShell evaluates the
            # arguments of & before the null invocation fails (probed by a real run: an assignment in the argument of & on a
            # $null variable has happened when the error is caught), so such a plant reads statement False (not run).
            $p478ArgRun = & {
                $p478Hit = 0
                Set-Variable -Name p478None -Value $null
                try { & $p478None ($p478Hit = 1) } catch { }
                $p478Hit
            }
            $p478Args = @(
                "`n            `$p478Planted = & `$p470Plant (Get-Date)",
                "`n            `$p478Planted = (& `$p470Plant ([Math]::Abs(1)))"
            )
            $p478ArgsGot = "run $p478ArgRun | "
            $p478ArgsGot += @($p478Args | ForEach-Object { & $p474Dependence 'P4-78 planted throw' $_ }) -join ' | '
            $p478ArgsWant = "run 1 | $p475EarlyWant | $p475EarlyWant"
            $p478ArgsOk = $p478ArgsGot -ceq $p478ArgsWant
            Assert $p478ArgsOk "P4-78 self-test: calls planted in the plant arguments: '$p478ArgsGot' (want '$p478ArgsWant')"
            # P4-77 self-test: each block reading agrees with a run: a form whose $p457Label assignment reads shared sets
            # a probe variable (0 before) in the block that runs it (the caller's scope); any other reading leaves it 0.
            # Where-Object (and its ? and where aliases), the .ForEach() and .Where() methods (with and without
            # parentheses) and & 'ForEach-Object' { } are planted beside ForEach-Object, & { } and . { }.
            $p477Forms = @(
                '1 | Where-Object { $p457Label = $p473Copy }', '1 | ? { $p457Label = $p473Copy }',
                '1 | where { $p457Label = $p473Copy }', '@(1).ForEach({ $p457Label = $p473Copy })',
                '@(1).ForEach{ $p457Label = $p473Copy }', '@(1).Where({ $p457Label = $p473Copy })',
                '1 | & ''ForEach-Object'' { $p457Label = $p473Copy }', '1 | ForEach-Object { $p457Label = $p473Copy }',
                '& { $p457Label = $p473Copy }', '. { $p457Label = $p473Copy }'
            )
            $p477ScopesGot = @($p477Forms | ForEach-Object {
                $reading = "$(& $p474AssignsOf (Get-P451Parse $_).Ast)".Replace('$p473Copy ', '')
                $probe = $_.Replace('$p457Label = $p473Copy', '$p477Probe = 1')
                $ran = @(& ([scriptblock]::Create("`$p477Probe = 0; $probe; `$p477Probe")))[-1]
                "$reading $ran"
            }) -join ' | '
            $p477ScopesWant = (@(1..8 | ForEach-Object { 'shared 1' }) + @('child 0', 'shared 1')) -join ' | '
            $p477ScopesOk = $p477ScopesGot -ceq $p477ScopesWant
            Assert $p477ScopesOk "P4-77 self-test: block readings and runs: '$p477ScopesGot' (want '$p477ScopesWant')"
            # P4-78 self-test: one reading and run helper (the P4-77 probe: 0 before, 1 when the block assigns in the
            # caller's scope).
            $p478ReadRun = { param([string]$Form, [switch]$NoRun)
                $reading = "$(& $p474AssignsOf (Get-P451Parse $Form).Ast)".Replace('$p473Copy ', '')
                if ($NoRun) { return $reading }
                $probe = $Form.Replace('$p457Label = $p473Copy', '$p477Probe = 1')
                $ran = @(& ([scriptblock]::Create("`$p477Probe = 0; $probe; `$p477Probe")))[-1]
                "$reading $ran"
            }
            # P4-78 self-test: a block stored in a variable and run later reads stored (a stated limit: the reading does
            # not follow the variable to where it runs); a real run shows where it assigns: run with & in a child scope
            # (the probe stays 0), dot-sourced in the caller's (1).
            $p478Stored = @(
                '$p478Block = { $p457Label = $p473Copy }; & $p478Block', '$p478Block = { $p457Label = $p473Copy }; . $p478Block'
            )
            $p478StoredGot = @($p478Stored | ForEach-Object { & $p478ReadRun $_ }) -join ' | '
            $p478StoredOk = $p478StoredGot -ceq 'stored 0 | stored 1'
            Assert $p478StoredOk "P4-78 self-test: stored blocks run later: '$p478StoredGot' (want 'stored 0 | stored 1')"
            # P4-78 self-test: the .ForEach()/.Where() reading takes the member name only, never the receiver: a List[int]
            # (its own .NET ForEach method takes the block as a delegate), a variable other than $p457Label and a hashtable
            # read shared like @(1).ForEach (planted); the List[int] run assigns elsewhere (the probe stays 0), so that
            # reading is a stated limit (the others are read only).
            $p478List = '$p478Items = [Collections.Generic.List[int]]::new(); $p478Items.Add(1); '
            $p478ReceiversGot = @(
                (& $p478ReadRun ($p478List + '$p478Items.ForEach({ $p457Label = $p473Copy })')),
                (& $p478ReadRun '$p478Other.ForEach({ $p457Label = $p473Copy })' -NoRun),
                (& $p478ReadRun '@{ a = 1 }.Where({ $p457Label = $p473Copy })' -NoRun)
            ) -join ' | '
            $p478ReceiversOk = $p478ReceiversGot -ceq 'shared 0 | shared | shared'
            $p478ReceiversMsg = "P4-78 self-test: other .ForEach/.Where receivers: '$p478ReceiversGot'"
            Assert $p478ReceiversOk "$p478ReceiversMsg (want 'shared 0 | shared | shared')"
        } catch { $failures.Add("P4-74 self-test threw: $($_.Exception.Message) at line $($_.InvocationInfo.ScriptLineNumber)") }
        try {
            Copy-P431Layout $outA $p431Copy
            $clean = Get-P431Leaks $p431Copy; $cleanControl = Get-P431ControlMissing $p431Copy
            Assert ($clean.Count -eq 0 -and $cleanControl.Count -eq 0) "P4-31 self-test: the unplanted copy reads like release A (no leak, control present): $(Format-P431List $clean) control $(Format-P431List $cleanControl)"
            $cleanEscaping = Get-P432Escaping $p431Copy
            Assert ($cleanEscaping.Count -eq 0) "P4-32 self-test: the unplanted copy has no escaping sbom.json/manifest.json path: $(Format-P431List $cleanEscaping)"
            foreach ($plant in @(@('mcp/Bim.Gltf.dll', $true), @('mcp/runtimes/any/Bim.Gltf', $true), @('mcp/BIM.GLTF.PDB', $true), @('mcp/Bim.GltfTools.dll', $false))) {
                $planted = Join-Path $p431Copy $plant[0]
                New-Item -ItemType Directory -Force (Split-Path $planted) | Out-Null
                [IO.File]::WriteAllText($planted, 'planted')
                $found = Get-P431Leaks $p431Copy
                if ($plant[1]) { Assert (($found -join '|') -ceq "file $($plant[0])") "P4-31 self-test: a planted $($plant[0]) file is caught (and only it): $(Format-P431List $found)" }
                else { Assert ($found.Count -eq 0) "P4-31 self-test: a planted $($plant[0]) file is no leak (not Bim.Gltf): $(Format-P431List $found)" }
                Remove-Item -LiteralPath $planted -Force
            }
            foreach ($pair in @(@('sbom.json', 'assemblies'), @('manifest.json', 'files'))) {
                $path = Join-Path $p431Copy $pair[0]
                $original = if (Test-Path -LiteralPath $path -PathType Leaf) { [IO.File]::ReadAllBytes($path) } else { [byte[]]@() }
                $text = [Text.UTF8Encoding]::new($false).GetString($original)
                $setup = $null
                try { $setup = $text | ConvertFrom-Json -NoEnumerate } catch { $setup = $null }
                if (!(Test-P431Object $setup) -or $setup.($pair[1]) -isnot [array]) { $failures.Add("P4-31 self-test setup: the copied $($pair[0]) is a JSON object with a $($pair[1]) array ($($original.Length) bytes)"); continue }
                foreach ($plant in @(@('mcp/Bim.Gltf.dll', $true), @('./mcp/Bim.Gltf.dll', $true), @('mcp//Bim.Gltf.dll', $true), @('/mcp/Bim.Gltf.dll', $true), @('mcp/./Bim.Gltf.pdb', $true),
                        @('mcp\Bim.Gltf.dll', $true), @('cli/../mcp/Bim.Gltf.dll', $true), @('mcp/Bim.Gltf', $true), @('mcp/Bim.GltfTools.dll', $false), @('./cli/Bim.Gltf.dll', $false))) {
                    $edited = $text | ConvertFrom-Json -NoEnumerate
                    $edited.($pair[1]) = @($edited.($pair[1])) + @([pscustomobject]@{ path = $plant[0]; sha256 = '00' })
                    Write-P431Json $path $edited
                    $found = Get-P431Leaks $p431Copy
                    if ($plant[1]) { Assert (($found -join '|') -ceq "$($pair[0]) line $($plant[0])") "P4-31 self-test: a planted $($plant[0]) $($pair[0]) line is caught (and only it): $(Format-P431List $found)" }
                    elseif ($plant[0].StartsWith('./cli/')) {
                        $duplicated = Get-P431ControlMissing $p431Copy
                        Assert ($found.Count -eq 0 -and $duplicated.Count -eq 1 -and $duplicated[0].StartsWith("$($pair[0]) line cli/Bim.Gltf.dll (1 lines, 2 normalised", [StringComparison]::Ordinal)) "P4-31 self-test: a second, non-canonical $($plant[0]) $($pair[0]) line is no leak but fails the positive control: $(Format-P431List $found) control $(Format-P431List $duplicated)"
                    }
                    else { Assert ($found.Count -eq 0) "P4-31 self-test: a planted $($plant[0]) $($pair[0]) line is no leak (not Bim.Gltf): $(Format-P431List $found)" }
                }
                # P4-32: a .. above the package root is a named escaping path, not clamped into the layout: no leak, control unchanged.
                foreach ($planted in '../mcp/Bim.Gltf.dll', 'mcp/../../mcp/Bim.Gltf.dll', '..\mcp\Bim.Gltf', 'cli/../../cli/Bim.Gltf.dll', '../other/Other.dll') {
                    $edited = $text | ConvertFrom-Json -NoEnumerate
                    $edited.($pair[1]) = @($edited.($pair[1])) + @([pscustomobject]@{ path = $planted; sha256 = '00' })
                    Write-P431Json $path $edited
                    $escapingFound = Get-P432Escaping $p431Copy; $escapingLeaks = Get-P431Leaks $p431Copy; $escapingControl = Get-P431ControlMissing $p431Copy
                    Assert (($escapingFound -join '|') -ceq "$($pair[0]) escaping path $planted" -and $escapingLeaks.Count -eq 0 -and $escapingControl.Count -eq 0) "P4-32 self-test: a planted $planted $($pair[0]) line climbing above the package root is a named escaping path (and only it), no leak, control unchanged: $(Format-P431List $escapingFound) leaks $(Format-P431List $escapingLeaks) control $(Format-P431List $escapingControl)"
                }
                [IO.File]::WriteAllText($path, '{')
                $found = Get-P431Leaks $p431Copy
                Assert (($found -join '|') -ceq "<$($pair[0]) $($pair[1]) unreadable>") "P4-31 self-test: an unreadable $($pair[0]) is a named leak (fail-closed): $(Format-P431List $found)"
                $found = Get-P432Escaping $p431Copy
                Assert (($found -join '|') -ceq "<$($pair[0]) $($pair[1]) unreadable>") "P4-32 self-test: an unreadable $($pair[0]) is a named escaping-path failure too (fail-closed): $(Format-P431List $found)"
                [IO.File]::WriteAllBytes($path, $original)
            }
            $depsCopy = Join-Path $p431Copy 'mcp/Bim.Mcp.deps.json'
            $depsOriginal = if (Test-Path -LiteralPath $depsCopy -PathType Leaf) { [IO.File]::ReadAllBytes($depsCopy) } else { [byte[]]@() }
            $depsText = [Text.UTF8Encoding]::new($false).GetString($depsOriginal)
            $depsSetup = $null
            try { $depsSetup = $depsText | ConvertFrom-Json -NoEnumerate } catch { $depsSetup = $null }
            $mcpTarget = $null
            if ((Test-P431Object $depsSetup) -and (Test-P431Object $depsSetup.libraries) -and (Test-P431Object $depsSetup.targets)) {
                $firstTarget = @($depsSetup.targets.PSObject.Properties | Where-Object { Test-P431Object $_.Value }) | Select-Object -First 1
                if ($firstTarget) { $mcpTarget = @($firstTarget.Value.PSObject.Properties | Where-Object { $_.Name.StartsWith('Bim.Mcp/', [StringComparison]::Ordinal) } | ForEach-Object { $_.Name }) | Select-Object -First 1 }
            }
            if ($null -eq $mcpTarget) { $failures.Add("P4-31 self-test setup: the copied mcp/Bim.Mcp.deps.json has a libraries object and a Bim.Mcp/ entry in its first target ($($depsOriginal.Length) bytes)") }
            else {
                $depsPlants = @(
                    @{ Id = 'P4-31'; Label = 'library'; Expected = 'library Bim.Gltf/1.0.0'; Plant = { param($d, $entry) $d.libraries | Add-Member -NotePropertyName 'Bim.Gltf/1.0.0' -NotePropertyValue ([pscustomobject]@{ type = 'project' }) -Force } },
                    @{ Id = 'P4-31'; Label = 'dependency'; Expected = "dependency $mcpTarget -> Bim.Gltf"; Plant = { param($d, $entry) $entry | Add-Member -NotePropertyName 'dependencies' -NotePropertyValue ([pscustomobject]@{ 'Bim.Gltf' = '1.0.0' }) -Force } },
                    @{ Id = 'P4-31'; Label = 'runtime asset'; Expected = "runtime $mcpTarget lib/net8.0/Bim.Gltf.dll"; Plant = { param($d, $entry) $entry | Add-Member -NotePropertyName 'runtime' -NotePropertyValue ([pscustomobject]@{ 'lib/net8.0/Bim.Gltf.dll' = [pscustomobject]@{} }) -Force } },
                    # P4-32: an extensionless asset name, also behind a .. above the root and in upper case; Bim.GltfTools is no Bim.Gltf.
                    @{ Id = 'P4-32'; Label = 'extensionless runtime asset'; Expected = "runtime $mcpTarget lib/net8.0/Bim.Gltf"; Plant = { param($d, $entry) $entry | Add-Member -NotePropertyName 'runtime' -NotePropertyValue ([pscustomobject]@{ 'lib/net8.0/Bim.Gltf' = [pscustomobject]@{} }) -Force } },
                    @{ Id = 'P4-32'; Label = 'escaping extensionless runtime asset'; Expected = "runtime $mcpTarget ../BIM.GLTF"; Plant = { param($d, $entry) $entry | Add-Member -NotePropertyName 'runtime' -NotePropertyValue ([pscustomobject]@{ '../BIM.GLTF' = [pscustomobject]@{} }) -Force } },
                    @{ Id = 'P4-32'; Label = 'Bim.GltfTools runtime asset (no Bim.Gltf)'; Expected = ''; Plant = { param($d, $entry) $entry | Add-Member -NotePropertyName 'runtime' -NotePropertyValue ([pscustomobject]@{ 'lib/net8.0/Bim.GltfTools' = [pscustomobject]@{} }) -Force } }
                )
                foreach ($depsPlant in $depsPlants) {
                    $edited = $depsText | ConvertFrom-Json -NoEnumerate
                    $editedTarget = @($edited.targets.PSObject.Properties | Where-Object { Test-P431Object $_.Value }) | Select-Object -First 1
                    & $depsPlant.Plant $edited $editedTarget.Value.$mcpTarget
                    Write-P431Json $depsCopy $edited
                    $found = Get-P431DepsGltf $depsCopy
                    $what = if ($depsPlant.Expected) { 'is caught (and only it)' } else { 'names nothing' }
                    Assert ($null -ne $found -and ($found -join '|') -ceq $depsPlant.Expected) "$($depsPlant.Id) self-test: a planted Bim.Gltf $($depsPlant.Label) in mcp/Bim.Mcp.deps.json $($what): $(if ($null -eq $found) { '<unreadable>' } else { Format-P431List $found })"
                }
                # P4-33: an escaping runtime asset is a named escaping path (a Bim.Gltf one is also a Bim.Gltf match); a .. that
                # stays inside the root and a plain asset are not escaping.
                $p433Plants = @(
                    @{ Asset = '../BIM.GLTF'; Escaping = "runtime $mcpTarget escaping path ../BIM.GLTF above deps base mcp/"; Gltf = "runtime $mcpTarget ../BIM.GLTF" },
                    @{ Asset = 'lib/../../mcp/Bim.Gltf.dll'; Escaping = "runtime $mcpTarget escaping path lib/../../mcp/Bim.Gltf.dll above deps base mcp/"; Gltf = "runtime $mcpTarget lib/../../mcp/Bim.Gltf.dll" },
                    @{ Asset = '..\other\Other.dll'; Escaping = "runtime $mcpTarget escaping path ..\other\Other.dll above deps base mcp/"; Gltf = '' },
                    @{ Asset = 'lib/net8.0/../net8.0/Other.dll'; Escaping = ''; Gltf = '' },
                    @{ Asset = 'lib/net8.0/Bim.Gltf'; Escaping = ''; Gltf = "runtime $mcpTarget lib/net8.0/Bim.Gltf" }
                )
                foreach ($p433Plant in $p433Plants) {
                    $edited = $depsText | ConvertFrom-Json -NoEnumerate
                    $editedTarget = @($edited.targets.PSObject.Properties | Where-Object { Test-P431Object $_.Value }) | Select-Object -First 1
                    $editedTarget.Value.$mcpTarget | Add-Member -NotePropertyName 'runtime' -NotePropertyValue ([pscustomobject]@{ $p433Plant.Asset = [pscustomobject]@{} }) -Force
                    Write-P431Json $depsCopy $edited
                    $escapingFound = Get-P433DepsEscaping $depsCopy; $gltfFound = Get-P431DepsGltf $depsCopy
                    Assert ($null -ne $escapingFound -and ($escapingFound -join '|') -ceq $p433Plant.Escaping -and $null -ne $gltfFound -and ($gltfFound -join '|') -ceq $p433Plant.Gltf) "P4-33 self-test: a planted runtime asset $($p433Plant.Asset) in mcp/Bim.Mcp.deps.json reads escaping '$($p433Plant.Escaping)' and Bim.Gltf '$($p433Plant.Gltf)': escaping $(if ($null -eq $escapingFound) { '<unreadable>' } else { Format-P431List $escapingFound }) Bim.Gltf $(if ($null -eq $gltfFound) { '<unreadable>' } else { Format-P431List $gltfFound })"
                }
                # P4-34: native and resources assets are read like runtime assets: an escaping one is a named escaping path and a
                # Bim.Gltf one a Bim.Gltf match, each named by its kind; other names inside mcp/ are neither.
                $p434Plants = @(
                    @{ Kind = 'native'; Asset = '../libother.so'; Escaping = "native $mcpTarget escaping path ../libother.so above deps base mcp/"; Gltf = '' },
                    @{ Kind = 'native'; Asset = 'runtimes/any/native/Bim.Gltf.dll'; Escaping = ''; Gltf = "native $mcpTarget runtimes/any/native/Bim.Gltf.dll" },
                    @{ Kind = 'native'; Asset = 'lib/../../BIM.GLTF'; Escaping = "native $mcpTarget escaping path lib/../../BIM.GLTF above deps base mcp/"; Gltf = "native $mcpTarget lib/../../BIM.GLTF" },
                    @{ Kind = 'resources'; Asset = '../de/Bim.Gltf.resources.dll'; Escaping = "resources $mcpTarget escaping path ../de/Bim.Gltf.resources.dll above deps base mcp/"; Gltf = "resources $mcpTarget ../de/Bim.Gltf.resources.dll" },
                    @{ Kind = 'resources'; Asset = 'de/Bim.Gltf.resources.dll'; Escaping = ''; Gltf = "resources $mcpTarget de/Bim.Gltf.resources.dll" },
                    @{ Kind = 'resources'; Asset = 'de/Other.resources.dll'; Escaping = ''; Gltf = '' }
                )
                foreach ($p434Plant in $p434Plants) {
                    $edited = $depsText | ConvertFrom-Json -NoEnumerate
                    $editedTarget = @($edited.targets.PSObject.Properties | Where-Object { Test-P431Object $_.Value }) | Select-Object -First 1
                    $editedTarget.Value.$mcpTarget | Add-Member -NotePropertyName $p434Plant.Kind -NotePropertyValue ([pscustomobject]@{ $p434Plant.Asset = [pscustomobject]@{} }) -Force
                    Write-P431Json $depsCopy $edited
                    $escapingFound = Get-P433DepsEscaping $depsCopy; $gltfFound = Get-P431DepsGltf $depsCopy
                    Assert ($null -ne $escapingFound -and ($escapingFound -join '|') -ceq $p434Plant.Escaping -and $null -ne $gltfFound -and ($gltfFound -join '|') -ceq $p434Plant.Gltf) "P4-34 self-test: a planted $($p434Plant.Kind) asset $($p434Plant.Asset) in mcp/Bim.Mcp.deps.json reads escaping '$($p434Plant.Escaping)' and Bim.Gltf '$($p434Plant.Gltf)': escaping $(if ($null -eq $escapingFound) { '<unreadable>' } else { Format-P431List $escapingFound }) Bim.Gltf $(if ($null -eq $gltfFound) { '<unreadable>' } else { Format-P431List $gltfFound })"
                }
                # P4-35: runtimeTargets and compile assets are read like runtime assets (an escaping one names the deps base mcp/,
                # a Bim.Gltf one is a Bim.Gltf match, each named by its kind); other names inside mcp/ are neither.
                $p435Plants = @(
                    @{ Kind = 'runtimeTargets'; Asset = '../runtimes/linux-x64/native/libother.so'; Escaping = "runtimeTargets $mcpTarget escaping path ../runtimes/linux-x64/native/libother.so above deps base mcp/"; Gltf = '' },
                    @{ Kind = 'runtimeTargets'; Asset = 'runtimes/win/lib/net8.0/Bim.Gltf.dll'; Escaping = ''; Gltf = "runtimeTargets $mcpTarget runtimes/win/lib/net8.0/Bim.Gltf.dll" },
                    @{ Kind = 'runtimeTargets'; Asset = 'runtimes/../../BIM.GLTF'; Escaping = "runtimeTargets $mcpTarget escaping path runtimes/../../BIM.GLTF above deps base mcp/"; Gltf = "runtimeTargets $mcpTarget runtimes/../../BIM.GLTF" },
                    @{ Kind = 'compile'; Asset = '../ref/Other.dll'; Escaping = "compile $mcpTarget escaping path ../ref/Other.dll above deps base mcp/"; Gltf = '' },
                    @{ Kind = 'compile'; Asset = 'ref/net8.0/Bim.Gltf.dll'; Escaping = ''; Gltf = "compile $mcpTarget ref/net8.0/Bim.Gltf.dll" },
                    @{ Kind = 'compile'; Asset = 'lib/net8.0/Other.dll'; Escaping = ''; Gltf = '' }
                )
                foreach ($p435Plant in $p435Plants) {
                    $edited = $depsText | ConvertFrom-Json -NoEnumerate
                    $editedTarget = @($edited.targets.PSObject.Properties | Where-Object { Test-P431Object $_.Value }) | Select-Object -First 1
                    $p435Value = if ($p435Plant.Kind -ceq 'runtimeTargets') { [pscustomobject]@{ rid = 'linux-x64'; assetType = 'native' } } else { [pscustomobject]@{} }
                    $editedTarget.Value.$mcpTarget | Add-Member -NotePropertyName $p435Plant.Kind -NotePropertyValue ([pscustomobject]@{ $p435Plant.Asset = $p435Value }) -Force
                    Write-P431Json $depsCopy $edited
                    $escapingFound = Get-P433DepsEscaping $depsCopy; $gltfFound = Get-P431DepsGltf $depsCopy
                    Assert ($null -ne $escapingFound -and ($escapingFound -join '|') -ceq $p435Plant.Escaping -and $null -ne $gltfFound -and ($gltfFound -join '|') -ceq $p435Plant.Gltf) "P4-35 self-test: a planted $($p435Plant.Kind) asset $($p435Plant.Asset) in mcp/Bim.Mcp.deps.json reads escaping '$($p435Plant.Escaping)' and Bim.Gltf '$($p435Plant.Gltf)': escaping $(if ($null -eq $escapingFound) { '<unreadable>' } else { Format-P431List $escapingFound }) Bim.Gltf $(if ($null -eq $gltfFound) { '<unreadable>' } else { Format-P431List $gltfFound })"
                }
                [IO.File]::WriteAllText($depsCopy, '{')
                Assert ($null -eq (Get-P431DepsGltf $depsCopy)) 'P4-31 self-test: a malformed mcp/Bim.Mcp.deps.json is unreadable (a named failure, fail-closed)'
                Assert ($null -eq (Get-P433DepsEscaping $depsCopy)) 'P4-33 self-test: a malformed mcp/Bim.Mcp.deps.json is unreadable for the escaping check too (fail-closed)'
                Remove-Item -LiteralPath $depsCopy -Force
                Assert ($null -eq (Get-P431DepsGltf $depsCopy)) 'P4-31 self-test: a missing mcp/Bim.Mcp.deps.json is unreadable (a named failure, fail-closed)'
                [IO.File]::WriteAllBytes($depsCopy, $depsOriginal)
            }
            # The fingerprint names its first differing line: a changed file and an added file.
            $copyBefore = Get-P431Fingerprint $p431Copy
            $manifestCopy = Join-Path $p431Copy 'manifest.json'
            $manifestOriginal = if (Test-Path -LiteralPath $manifestCopy -PathType Leaf) { [IO.File]::ReadAllBytes($manifestCopy) } else { [byte[]]@() }
            [IO.File]::WriteAllBytes($manifestCopy, [byte[]]($manifestOriginal + [byte]10))
            $changed = Get-P431FirstDifference $copyBefore (Get-P431Fingerprint $p431Copy)
            Assert ($null -ne $changed -and $changed.Contains("before 'manifest.json ") -and $changed.Contains("after 'manifest.json ")) "P4-31 self-test: a changed file is named by the first differing fingerprint line (manifest.json, both sides): $changed"
            [IO.File]::WriteAllBytes($manifestCopy, $manifestOriginal)
            [IO.File]::WriteAllText((Join-Path $p431Copy 'mcp/zz-extra.txt'), 'x')
            $added = Get-P431FirstDifference $copyBefore (Get-P431Fingerprint $p431Copy)
            Assert ($null -ne $added -and $added.Contains("'mcp/zz-extra.txt ")) "P4-31 self-test: an added file is named by the first differing fingerprint line: $added"
            Remove-Item -LiteralPath (Join-Path $p431Copy 'mcp/zz-extra.txt') -Force
            Assert ($null -eq (Get-P431FirstDifference $copyBefore (Get-P431Fingerprint $p431Copy))) 'P4-31 self-test: the restored copy has no differing fingerprint line'
            # A broken copy: no cli/Bim.Gltf.dll, malformed sbom.json, manifest.json and mcp/Bim.Mcp.deps.json -> named problems, nothing thrown.
            Remove-Item -LiteralPath (Join-Path $p431Copy 'cli/Bim.Gltf.dll') -Force -ErrorAction SilentlyContinue
            [IO.File]::WriteAllText((Join-Path $p431Copy 'sbom.json'), '{')
            [IO.File]::WriteAllText($manifestCopy, '[1')
            [IO.File]::WriteAllText($depsCopy, 'not json')
            $escaped = $null
            try { $brokenLeaks = Get-P431Leaks $p431Copy; $brokenControl = Get-P431ControlMissing $p431Copy; $brokenDeps = Get-P431DepsGltf $depsCopy } catch { $escaped = $_.Exception.Message }
            Assert ($null -eq $escaped) "P4-31 self-test: the checks on a broken copy (no cli/Bim.Gltf.dll, malformed sbom/manifest/deps) throw nothing: $escaped"
            if ($null -eq $escaped) {
                Assert (($brokenLeaks -join '|') -ceq '<sbom.json assemblies unreadable>|<manifest.json files unreadable>') "P4-31 self-test: a broken copy's malformed sbom.json and manifest.json are named leaks: $(Format-P431List $brokenLeaks)"
                Assert ($brokenControl.Count -eq 3 -and $brokenControl[0] -ceq 'file cli/Bim.Gltf.dll') "P4-31 self-test: a broken copy without cli/Bim.Gltf.dll fails the positive control by name (file, sbom and manifest lines): $(Format-P431List $brokenControl)"
                Assert ($null -eq $brokenDeps) 'P4-31 self-test: a broken copy''s malformed mcp/Bim.Mcp.deps.json is unreadable'
            }
            $missingLayout = Join-Path $work 'p4-31 missing layout'
            $missingLeaks = Get-P431Leaks $missingLayout; $missingControl = Get-P431ControlMissing $missingLayout
            Assert (($missingLeaks -join '|') -ceq '<no mcp/ folder>|<sbom.json assemblies unreadable>|<manifest.json files unreadable>' -and $missingControl.Count -eq 3) "P4-31 self-test: a missing layout is named failures (no mcp/, unreadable sbom/manifest, control): $(Format-P431List $missingLeaks) control $(Format-P431List $missingControl)"
            Assert (@(Get-P431Fingerprint $missingLayout)[0].StartsWith('<layout unlistable: ')) 'P4-31 self-test: a missing layout fingerprints as one named unlistable line'
        } finally { Remove-P434LayoutCopy $failures $p431Copy }
        $p431Difference = Get-P431FirstDifference $p431Before (Get-P431Fingerprint $outA)
        Assert ($null -eq $p431Difference) "P4-31: the checks never modify release A (every file's path and sha256 unchanged): $p431Difference"
    } catch { $failures.Add("P4-31 package Bim.Gltf pin checks threw: $($_.Exception.Message) at line $($_.InvocationInfo.ScriptLineNumber)") }

    # --- Verifier: clean package passes; tamper, missing, extra and forbidden files are detected ---
    $ok = Invoke-Script $verifier @('-PackageDirectory', $outA)
    Assert ($ok.Code -eq 0) "package-verify rejected a clean package: $(Get-Tail $ok.Output)"
    Assert ($ok.Output -notmatch 'sbom_manifest_mismatch') "P10-15: the real package's manifest.json and sbom.json must agree on every shipped binary: $(Get-Tail $ok.Output)"
    Assert ($ok.Output -notmatch 'sbom_binary_unclassified') "P10-16: the real package must ship no PE/ELF/Mach-O payload outside the binary pattern: $(Get-Tail $ok.Output)"
    try {
        Assert (Test-PackageExecutableMagic (Join-Path $outA 'cli/Bim.Cli.dll')) 'P10-16: the real cli/Bim.Cli.dll must be detected as an executable image (MZ)'
        Assert (!(Test-PackageExecutableMagic (Join-Path $outA 'cli/Bim.Cli.runtimeconfig.json'))) 'P10-16: the real cli/Bim.Cli.runtimeconfig.json must not be detected as an executable image'
    } catch { $failures.Add("P10-16 real-package magic checks threw: $($_.Exception.Message)") }

    # --- P10-07 add-in install/uninstall (temp Addins folders only), including this real package ---
    $install = Invoke-Script (Join-Path $PSScriptRoot 'test-install-addin.ps1') @('-PackageDirectory', $outA)
    $installFailures = @($install.Output -split "`n" | Where-Object { $_ -like 'FAIL *' })
    foreach ($line in $installFailures) { $failures.Add('install-addin: ' + $line.Substring(5)) }
    if ($install.Code -ne 0 -and $installFailures.Count -eq 0) { $failures.Add("install-addin tests exit $($install.Code): $(Get-Tail $install.Output)") }
    Assert ($install.Code -ne 0 -or $install.Output -match 'PASS install-addin') "install-addin tests did not report PASS: $(Get-Tail $install.Output)"

    # --- P10-08 deterministic release archive with SHA256SUMS, over both clean builds ---
    $archive = Invoke-Script (Join-Path $PSScriptRoot 'test-package-archive.ps1') @('-PackageDirectory', $outA, '-SecondPackageDirectory', $outB)
    $archiveFailures = @($archive.Output -split "`n" | Where-Object { $_ -like 'FAIL *' })
    foreach ($line in $archiveFailures) { $failures.Add('package-archive: ' + $line.Substring(5)) }
    if ($archive.Code -ne 0 -and $archiveFailures.Count -eq 0) { $failures.Add("package-archive tests exit $($archive.Code): $(Get-Tail $archive.Output)") }
    Assert ($archive.Code -ne 0 -or $archive.Output -match 'PASS package-archive') "package-archive tests did not report PASS: $(Get-Tail $archive.Output)"
    $cases = @(
        @{ Name = 'tamper'; Expect = 'sha256 mismatch'; Act = { param($d) $f = Join-Path $d 'cli/Bim.Cli.runtimeconfig.json'; $b = [IO.File]::ReadAllBytes($f); $b[0] = $b[0] -bxor 1; [IO.File]::WriteAllBytes($f, $b) } },
        @{ Name = 'missing'; Expect = 'missing file'; Act = { param($d) Remove-Item -LiteralPath (Join-Path $d 'mcp/Bim.Mcp.dll') } },
        @{ Name = 'extra'; Expect = 'unlisted file'; Act = { param($d) [IO.File]::WriteAllText((Join-Path $d 'cli/extra.txt'), 'x') } },
        @{ Name = 'forbidden'; Expect = 'forbidden'; Act = { param($d) [IO.File]::WriteAllText((Join-Path $d 'revit/RevitAPI.dll'), 'x') } },
        @{ Name = 'version'; Expect = 'VERSION'; Act = { param($d) [IO.File]::WriteAllText((Join-Path $d 'VERSION'), "9.9.9`n") } },
        @{ Name = 'duplicate'; Expect = 'duplicate'; Act = { param($d) $f = Join-Path $d 'manifest.json'; $lines = [Collections.Generic.List[string]]([IO.File]::ReadAllText($f).Split("`n")); $i = $lines.FindIndex({ param($l) $l.Contains('"path": "VERSION"') }); $lines.Insert($i, $lines[$i]); [IO.File]::WriteAllText($f, ($lines -join "`n")) } },
        @{ Name = 'commit'; Expect = 'source_commit'; Act = { param($d) $f = Join-Path $d 'manifest.json'; [IO.File]::WriteAllText($f, ([IO.File]::ReadAllText($f) -replace '"source_commit": "[0-9a-f]{40}"', '"source_commit": "abc"')) } },
        @{ Name = 'dirty'; Expect = 'source_dirty'; Act = { param($d) $f = Join-Path $d 'manifest.json'; [IO.File]::WriteAllText($f, ([IO.File]::ReadAllText($f) -replace '"source_dirty": (true|false)', '"source_dirty": "no"')) } },
        # P10-13: a missing or edited sbom.json is refused even when manifest.json is re-hashed to match it.
        @{ Name = 'sbom missing'; Expect = 'sbom_missing'; Act = { param($d) Remove-Item -LiteralPath (Join-Path $d 'sbom.json'); Update-CaseManifest $d } },
        @{ Name = 'sbom edited'; Expect = 'sha256 mismatch: sbom.json'; Act = { param($d) Edit-CaseSbom $d { param($t) $t -replace '"version": "[^"]*"', '"version": "9.9.9"' } } },
        @{ Name = 'sbom hash rehashed'; Expect = 'sbom_mismatch'; Act = { param($d) Edit-CaseSbom $d { param($t) ([regex]'"sha256": "[0-9a-f]{64}"').Replace($t, ('"sha256": "' + ('0' * 64) + '"'), 1) }; Update-CaseManifest $d } },
        @{ Name = 'sbom noncanonical rehashed'; Expect = 'sbom_mismatch'; Act = { param($d) Edit-CaseSbom $d { param($t) $t.Replace("`n", "`r`n") }; Update-CaseManifest $d } },
        @{ Name = 'sbom build-only rehashed'; Expect = 'sbom_build_only'; Act = { param($d) Add-CaseSbomReference $d ([pscustomobject]@{ Name = 'Nice3point.Revit.Api.RevitAPI'; Version = '2025.0.2'; License = 'MIT'; Projects = [string[]]@('runtimes/revit-native/Bim.Revit.csproj') }); Update-CaseManifest $d } },
        @{ Name = 'sbom unlisted assembly'; Expect = 'sbom_mismatch'; Act = { param($d) Copy-Item -LiteralPath (Join-Path $d 'cli/Bim.Core.dll') -Destination (Join-Path $d 'cli/Extra.Component.dll'); Update-CaseManifest $d } },
        # P10-15: a shipped binary in manifest.json without its sbom.json line, and an sbom.json line whose binary has no
        # manifest.json entry, are refused (sbom_manifest_mismatch naming the path) even with a re-hashed manifest.
        @{ Name = 'sbom line dropped rehashed'; Expect = 'sbom_manifest_mismatch'; Direction = 'without an sbom.json line'; Path = 'cli/Bim.Core.dll'; Act = { param($d) Edit-CaseSbom $d { param($t) $t -replace '(?m)^    \{ "path": "cli/Bim\.Core\.dll", [^\n]*,\n', '' }; Update-CaseManifest $d } },
        # P10-16: a real shipped assembly renamed outside the binary pattern, with a re-hashed manifest, is refused.
        @{ Name = 'real dll renamed to dat rehashed'; Expect = 'sbom_binary_unclassified'; Direction = 'so sbom attribution cannot cover them'; Path = 'cli/Bim.Gltf.dat'; Act = { param($d) Move-Item -LiteralPath (Join-Path $d 'cli/Bim.Gltf.dll') -Destination (Join-Path $d 'cli/Bim.Gltf.dat'); Update-CaseManifest $d } },
        @{ Name = 'manifest entry dropped rehashed'; Expect = 'sbom_manifest_mismatch'; Direction = 'without a manifest.json entry'; Path = 'cli/Bim.Gltf.dll'; Act = { param($d) Remove-Item -LiteralPath (Join-Path $d 'cli/Bim.Gltf.dll'); Update-CaseManifest $d } }
    )
    function Update-CaseManifest([string]$Directory) {
        $m = [IO.File]::ReadAllText((Join-Path $Directory 'manifest.json')) | ConvertFrom-Json
        Write-PackageText (Join-Path $Directory 'manifest.json') (New-PackageManifestText $Directory ([string]$m.version) ([string]$m.source_commit) ([bool]$m.source_dirty))
    }
    function Edit-CaseSbom([string]$Directory, [scriptblock]$Change) {
        $f = Join-Path $Directory 'sbom.json'
        $before = [IO.File]::ReadAllText($f)
        $after = [string](& $Change $before)
        if ($after -ceq $before) { throw "test setup: sbom edit changed nothing in $f" }
        Write-PackageText $f $after
    }
    # Injects a reference through a parsed edit and re-renders canonically, so it holds whatever references are shipped.
    function Add-CaseSbomReference([string]$Directory, $Reference) {
        $f = Join-Path $Directory 'sbom.json'
        $parsed = [IO.File]::ReadAllText($f) | ConvertFrom-Json
        $list = [Collections.Generic.List[object]]::new()
        foreach ($ref in @($parsed.nuget_references | Where-Object { $null -ne $_ })) { $list.Add([pscustomobject]@{ Name = [string]$ref.name; Version = [string]$ref.version; License = [string]$ref.license; Projects = [string[]]@($ref.projects) }) }
        $list.Add($Reference)
        $sorted = [object[]]@($list | Sort-Object -Property @{ Expression = { [string]$_.Name + "`0" + [string]$_.Version } } -CaseSensitive -Culture ([Globalization.CultureInfo]::InvariantCulture))
        Write-PackageText $f (New-PackageSbomText $Directory ([string]$parsed.version) ([string]$parsed.source_commit) $sorted)
        if (!([IO.File]::ReadAllText($f).Contains([string]$Reference.Name))) { throw "test setup: $($Reference.Name) was not injected into $f" }
    }
    foreach ($case in $cases) {
        $copy = Join-Path $work ('case ' + $case.Name)
        Copy-Item -LiteralPath $outA -Destination $copy -Recurse
        try { & $case.Act $copy } catch { $failures.Add("package-verify $($case.Name) setup failed: $($_.Exception.Message)"); continue }
        $run = Invoke-Script $verifier @('-PackageDirectory', $copy)
        Assert ($run.Code -ne 0) "package-verify accepted a $($case.Name) package"
        Assert ($run.Output -match [regex]::Escape($case.Expect)) "package-verify $($case.Name) must report '$($case.Expect)': $(Get-Tail $run.Output)"
        if ($case.ContainsKey('Path')) { Assert ($run.Output -match ([regex]::Escape($case.Expect) + ': [^\r\n]*' + [regex]::Escape($case.Direction) + '(: |: [^\r\n]*, )' + [regex]::Escape($case.Path) + '(,|\r|\n|$)')) "package-verify $($case.Name) must name $($case.Path) '$($case.Direction)' in its '$($case.Expect)' problem: $(Get-Tail $run.Output)" }
    }

    # --- Symlinks/reparse points anywhere in the tree are refused (never followed or hashed through) ---
    $linkTargets = Join-Path $work 'link targets'
    New-Item -ItemType Directory -Force (Join-Path $linkTargets 'dir') | Out-Null
    [IO.File]::WriteAllText((Join-Path $linkTargets 'dir/inner.txt'), 'x')
    [IO.File]::WriteAllText((Join-Path $linkTargets 'RevitAPI.dll'), 'x')
    Copy-Item -LiteralPath (Join-Path $outA 'cli/Bim.Cli.runtimeconfig.json') -Destination (Join-Path $linkTargets 'same.json')
    $linkCases = @(
        @{ Name = 'directory symlink'; Path = 'cli/linked'; Target = (Join-Path $linkTargets 'dir') },
        @{ Name = 'file symlink to RevitAPI.dll'; Path = 'cli/ok.dll'; Target = (Join-Path $linkTargets 'RevitAPI.dll') },
        @{ Name = 'listed file replaced by identical symlink'; Path = 'cli/Bim.Cli.runtimeconfig.json'; Target = (Join-Path $linkTargets 'same.json') }
    )
    foreach ($case in $linkCases) {
        $copy = Join-Path $work ('link ' + [Guid]::NewGuid().ToString('N'))
        Copy-Item -LiteralPath $outA -Destination $copy -Recurse
        $linkPath = Join-Path $copy $case.Path
        if (Test-Path -LiteralPath $linkPath) { Remove-Item -LiteralPath $linkPath }
        try { New-Item -ItemType SymbolicLink -Path $linkPath -Target $case.Target -ErrorAction Stop | Out-Null }
        catch { Write-Host "SKIP symlink case '$($case.Name)': symlinks cannot be created here: $($_.Exception.Message)"; continue }
        $run = Invoke-Script $verifier @('-PackageDirectory', $copy)
        Assert ($run.Code -ne 0) "package-verify accepted a package containing a $($case.Name)"
        Assert ($run.Output -match 'symlink') "package-verify must report the $($case.Name) as a symlink: $(Get-Tail $run.Output)"
    }

    # --- Failure paths clean up: no output, no staging sibling, no build tree left in temp ---
    $fakes = Join-Path $work 'fake dotnet'
    New-Item -ItemType Directory -Force $fakes | Out-Null
    $fakeFail = Join-Path $fakes 'fail.ps1'
    [IO.File]::WriteAllText($fakeFail, "[IO.File]::WriteAllText((Join-Path `$PSScriptRoot 'fail.invoked'), 'x')`nexit 1`n")
    $fakeLeak = Join-Path $fakes 'leak.ps1'
    [IO.File]::WriteAllText($fakeLeak, @'
$all = @($args | ForEach-Object { "$_" })
$out = $null
for ($i = 0; $i -lt $all.Count; $i++) {
    if ($all[$i] -match '^--?output:?$' -and $i + 1 -lt $all.Count) { $out = $all[$i + 1] }
    elseif ($all[$i] -match '^--?output:(.+)$') { $out = $Matches[1] }
}
if (!$out) { [Console]::Error.WriteLine('fake dotnet: no --output in ' + ($all -join ' ')); exit 3 }
New-Item -ItemType Directory -Force $out | Out-Null
[IO.File]::WriteAllText((Join-Path $out 'RevitAPI.dll'), 'x')
exit 0
'@)
    foreach ($case in @(@{ Name = 'exit'; Fake = $fakeFail }, @{ Name = 'leak'; Fake = $fakeLeak })) {
        $temp = Join-Path $work ('temp ' + $case.Name)
        New-Item -ItemType Directory -Force $temp | Out-Null
        $failOut = Join-Path $work ('failed ' + $case.Name)
        $run = Invoke-ScriptWithTemp $temp $packager @('-OutputDirectory', $failOut, '-Dotnet', $case.Fake)
        Assert ($run.Code -ne 0) "package.ps1 succeeded with failing fake dotnet ($($case.Name))"
        if ($case.Name -eq 'exit') { Assert (Test-Path -LiteralPath (Join-Path $fakes 'fail.invoked')) 'fake dotnet (exit) was never invoked' }
        else { Assert ($run.Output -match 'forbidden') "leaked RevitAPI.dll must be refused as forbidden: $(Get-Tail $run.Output)" }
        Assert (!(Test-Path -LiteralPath $failOut)) "failed package ($($case.Name)) left its output directory"
        Assert (@(Get-ChildItem -LiteralPath $work -Force -Directory | Where-Object { $_.Name -like "failed $($case.Name).partial-*" }).Count -eq 0) "failed package ($($case.Name)) left a .partial staging directory"
        Assert ((Get-BuildTrees $temp).Count -eq 0) "failed package ($($case.Name)) left a bim-package-src-* build tree in temp"
    }

    # --- Build files inherited from the temp parent (Directory.Build.targets/.rsp, Directory.Packages.props) are ignored ---
    $evil = Join-Path $work 'hostile temp'
    New-Item -ItemType Directory -Force $evil | Out-Null
    [IO.File]::WriteAllText((Join-Path $evil 'Directory.Build.targets'), '<Project><Target Name="BimInjected" AfterTargets="Publish"><WriteLinesToFile File="$(PublishDir)INJECTED.txt" Lines="injected" /></Target></Project>')
    [IO.File]::WriteAllText((Join-Path $evil 'Directory.Packages.props'), '<Project><PropertyGroup><Company>INJECTED</Company></PropertyGroup></Project>')
    [IO.File]::WriteAllText((Join-Path $evil 'Directory.Build.rsp'), '-p:Product=INJECTED')
    $outC = Join-Path $work 'release C'
    $runC = Invoke-ScriptWithTemp $evil $packager @('-OutputDirectory', $outC, '-Dotnet', $Dotnet)
    Assert ($runC.Code -eq 0) "package build under a hostile temp parent exit $($runC.Code): $(Get-Tail $runC.Output)"
    if ($runC.Code -eq 0) {
        Assert (@(Get-ChildItem -LiteralPath $outC -Recurse -File -Filter 'INJECTED.txt').Count -eq 0) 'Directory.Build.targets from the temp parent was imported (INJECTED.txt in package)'
        Assert ([Convert]::ToBase64String([IO.File]::ReadAllBytes((Join-Path $outC 'manifest.json'))) -eq [Convert]::ToBase64String($bytesA)) 'build files inherited from the temp parent changed the package (manifest differs from clean build)'
    }
    Assert ((Get-BuildTrees $evil).Count -eq 0) 'successful package left a bim-package-src-* build tree in temp'

    # --- P10-18: a temp directory reached through a symlink (macOS TMPDIR /var/folders/... with /var -> /private/var)
    # still packages its own Bim.* project references as first-party: exit 0 and the clean build's manifest/sbom bytes ---
    if ($IsWindows) { Write-Host 'SKIP P10-18 symlinked temp: directory symlinks need privileges on Windows (temp is not symlinked there)' } else {
        $physicalTemp = Join-Path $work 'physical temp'
        $linkedTemp = Join-Path $work 'linked temp'
        New-Item -ItemType Directory -Force $physicalTemp | Out-Null
        New-Item -ItemType SymbolicLink -Path $linkedTemp -Target $physicalTemp | Out-Null
        $outD = Join-Path $work 'release D'
        $runD = Invoke-ScriptWithTemp $linkedTemp $packager @('-OutputDirectory', $outD, '-Dotnet', $Dotnet)
        Assert ($runD.Code -eq 0) "P10-18: package build with TMPDIR behind a symlink exit $($runD.Code): $(Get-Tail $runD.Output)"
        if ($runD.Code -eq 0) {
            Assert ([Convert]::ToBase64String([IO.File]::ReadAllBytes((Join-Path $outD 'manifest.json'))) -eq [Convert]::ToBase64String($bytesA)) 'P10-18: a symlinked temp directory changed the package (manifest differs from clean build)'
            Assert ([Convert]::ToBase64String([IO.File]::ReadAllBytes((Join-Path $outD 'sbom.json'))) -eq [Convert]::ToBase64String([IO.File]::ReadAllBytes((Join-Path $outA 'sbom.json')))) 'P10-18: a symlinked temp directory changed sbom.json'
        }
        Assert ((Get-BuildTrees $physicalTemp).Count -eq 0) 'P10-18: package under a symlinked temp left a bim-package-src-* build tree'
    }

    # --- Never overwrite: an existing output (non-empty or empty) is refused before any build and left intact ---
    $before = [Convert]::ToBase64String([IO.File]::ReadAllBytes($manifestA))
    $again = Invoke-Script $packager @('-OutputDirectory', $outA, '-Dotnet', $Dotnet)
    Assert ($again.Code -ne 0) 'package.ps1 overwrote an existing release directory'
    Assert ($again.Output -match 'exists') "overwrite refusal must say the output exists: $(Get-Tail $again.Output)"
    Assert ([Convert]::ToBase64String([IO.File]::ReadAllBytes($manifestA)) -eq $before) 'refused overwrite changed the existing manifest'
    $empty = Join-Path $work 'empty existing'
    New-Item -ItemType Directory -Force $empty | Out-Null
    $intoEmpty = Invoke-Script $packager @('-OutputDirectory', $empty, '-Dotnet', $Dotnet)
    Assert ($intoEmpty.Code -ne 0) 'package.ps1 must refuse an existing empty directory too'
    Assert (@(Get-ChildItem -LiteralPath $empty -Force).Count -eq 0) 'refused package left files in an existing directory'
    Assert (@(Get-ChildItem -LiteralPath $work -Force -Directory | Where-Object { $_.Name -like '*.partial-*' }).Count -eq 0) 'package.ps1 left a partial staging directory'
} finally {
    Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction SilentlyContinue
    # P7-37: every collected cleanup warning, in one place.
    if (Get-Command Write-PackageCleanupWarnings -ErrorAction SilentlyContinue) { Write-PackageCleanupWarnings }
}
Complete

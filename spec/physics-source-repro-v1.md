# Windows physics source reproducibility subset v1 — draft

This contract is implemented by `eng/verify-physics-source-repro.ps1`. The local Windows x64 run `artifacts/cr6/report.json` passed on 2026-10-07 after D16, Y17, J18 and scoped G5 numeric acceptance. Its committed source is `44cc63ef01fc605e76e73ffddcf2167817a3c8be`; the original report SHA256 is `1bd48e184ec96af79d62cff0835e5e1fed2a98fcc1ace8975383a297b552fbd8`. It completed 12 fresh Builds, 18 new-process 128-Tick consumers and 74 full comparisons totaling 75,829,862 bytes, including final immutable closure. CI was excluded at the user's request. This does not modify the existing `verify-clean.ps1`, foundation CI, public physics profiles or any solver budgets. References: [physics-next progress](../plans/physics-next-progress.md), [104-week plan, W43–48/G5](../plans/CSharp_LLM_First_Engine_Weekly_Plan_104w.md).

## Authority and inputs

The sole source authority is a reviewed, clean, committed HEAD. Both commit and tree OID are recorded. All tracked regular files, not just a selected physics closure, are inventoried with mode, blob OID, byte length and raw SHA256. Blob OIDs are independently recomputed from binary bytes with the repository's object format. Symlinks, submodules, path collisions, generated tracked tool/cache/product trees and dirty/untracked nonignored input are refused.

The executor supplies a separately SHA256-pinned manifest naming the final passed D16, Y17, J18 and formal G5 report roots. Report, source, product and raw ledgers are pinned. Formal child counts, resume counts, passed status and unchanged source/lock/product/raw receipts are required. G5 smoke or partial runs cannot supply parents. No run name, old Joint execution fingerprint or stale `jnt-v1` success is hardcoded as the latest authority.

All current dependency/fixture code file sets and raw bytes must exactly match their respective accepted source ledgers. A mandatory `PassedYawReport` / SHA256 parameter agrees with the manifest's Yaw parent. Old Yaw shared code changes and later source additions require a latest current-source passed Yaw result; there is no implicit or explicit bridge in v1. Pending future formal results are required at execution time; placeholders cannot pass.

## Source and tool construction

A Git bundle of the exact HEAD creates a new no-checkout/no-hardlink clone. The clone sets local `core.autocrlf=false` and checks out the exact detached commit. Whole tracked file set, raw byte length/SHA256 and blob integrity must match before tool provisioning and after verification. No CRLF/LF normalization is permitted. Existing `* -text` attributes preserve committed source bytes; actual raw-byte checks establish the evidence rather than Git status alone.

Only the locked Windows x64 SDK archive is copied into an empty clone SDK placement. SHA512 is checked against `eng/dependencies.json` and bootstrap performs fresh extraction; exact version, `--info` and every extracted file are recorded. This SDK bootstrap has no shader dependency. Process CLI home, package and HTTP cache placements are private from the first SDK launch.

NuGet supply is an explicitly recorded existing same-host expanded package tree. It is copied into a fresh clone cache with complete file-set/length/hash equality. WindowsSdk utility Restore is offline and locked. Raw nupkg SHA256/SHA512/sidecars and NuGet metadata/lock `contentHash` are distinct domains, recorded separately. Their different hash strings are not interpreted as corruption. The new package cache is a copy of a known supply, not evidence of empty-cache acquisition or network reproducibility.

MSVC tool binaries and x64 libraries remain external same-host dependencies and are recorded by full raw file manifests. NativeAOT uses explicit `CppLinker`, `CppLibCreator`, `IlcUseEnvironmentalTools=true` and `LIB` roots for MSVC plus the copied WindowsSdk UM/UCRT libraries. These inputs must remain fixed. Fresh source/SDK/private products are distinguished from full hermetic toolchain provenance. Short clone/build paths are required to avoid NativeAOT path-length failure.

## Fresh products and accepted package graphs

Six Probe projects (D16 numeric/Session, Y17, J18 numeric/Session and G5) receive two distinct private Restore/Build outputs for Windows x64 CoreCLR and NativeAOT. Old engine products, shared bin/obj and CLI Build cache are not copied or used. Explicit source imports, offline package feed and private lock placement mirror the existing profile helper pattern; shared tracked locks remain byte-fixed. WindowsSdk's separate utility lock stays in locked mode.

Resolved project paths must be inside the new clone and correspond to tracked accepted projects. Package folders and sources must exclusively refer to the private supplied feed. Resolved package target/library/content-hash signatures are compared to the respective accepted product ledger's assets graph, excluding only root-dependent project/output identities. All fresh product and graph raw bytes remain fixed throughout consumer execution. This does not require old/new executable byte identity.

## Fixed runtime subset

The procedure executes 18 distinct new consumer PIDs, each from a freshly built product, with public full Load and exactly 128 subsequent absolute Tick rows. Five profile parents are consumed once in each runtime: D16 numeric mixed snapshot; D16 Session mixed FIFO; Y17 mid carry; J18 numeric pending; J18 Session mixed FIFO. The additional eight consumers use formal G5 CoreCLR parent seed 1 / tick 1024 for each R/D16/Y17/J18 lane in CoreCLR and NativeAOT.

Consumer PID numbers differ from their selected producer and from the other 17 new consumers. Windows may recycle a number from an unrelated, completed historical consumer; that does not identify the same process instance. Each command records the OS process start/exit times and the child report start must fall within that lifetime. At most 18 exited-process handles are retained until final closure to prevent PID recycling inside this matrix, then released.

The accepted aggregate report pins producer main reports and selected resume/producer receipts. Its raw ledger pins snapshot and expected complete files. Actual OS PID, runtime, contract, execution identity where supplied, input/final SHA256, clock, phase and consumer receipt are validated. Standard consumers compare complete states.tsv/events.bin/final.bin (D16 numeric uses its resume names); G5 compares snapshots.bin as a fourth file and validates manifest/lane/seed. Session partial.states.tsv/partial.events.bin must equal the complete producer expectations; checks.tsv is bound to the exact accepted consumer PID/report and raw ledger. No other bin/tsv shape is allowed. The exact subset produces 74 full comparisons if successful (62 canonical, eight progress, four checks). This is saved-parent compatibility after a source rebuild, not a new long-run stability matrix.

## Failure and reporting

Original source, clone, tracked locks, archive/input pins, supplied packages, SDK/native tool trees, fresh products and resolved graphs are rechecked at operation boundaries and final closure. Full tool/input byte rehashing is intentionally evidence work, not timed engine performance. Capacity and short-path checks are liveness/input conditions; they do not change physics budgets.

The helper refuses an existing output directory and, before creating it, rejects equality or either-direction ancestor relations with accepted parents, package supply and external native tools. Unsafe input preflight emits a failed receipt without writing into those inputs. Failure logs, partial raw prefixes, command exit/PID receipts and attempted consumers remain retained once safe output exists. Completed consumer raw/report/receipt files are rechecked at later boundaries. No failed result is renamed passed or used as an accepted parent. A successful aggregate requires exact source/tool/product closure, all 12 Builds and all 18 consumers/full bytes; otherwise status remains failed.

## CI and unsupported claims

A separate manually dispatched Windows x64 CPU workflow may invoke the committed helper on a provisioned self-hosted host, using the repository's existing pinned checkout/upload action revisions. The dispatch commit must equal the external manifest source commit. Creating or parsing the workflow does not prove it ran; hosted CI, runner provisioning and ARM64 execution remain unverified.

No GPU, Lab, SDK Console, GameSDK integration, all-foundation clean proof, network/empty-cache test, producer performance rerun, original broad G5 certificate, general work/energy accounting, parallel/other CPU or ARM64 execution is claimed. Parent false performance flags, bounded profile scope and unfilled coverage gaps remain inherited limitations. A later ARM64 proof needs a separate RID/SDK/package/native library closure and actual ARM64 execution.
